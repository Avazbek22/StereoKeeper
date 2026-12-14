using StereoKeeper.Core;
using StereoKeeper.Gui.Model;
using StereoKeeper.Gui.Services;
using Xunit;

namespace StereoKeeper.Tests.Gui;

public sealed class AutoStereoControllerTests : IDisposable
{
    private static readonly CaptureDevice Headset = new("headset", "Headset (WALKER WBT-93)", true, true, true);
    private static readonly ServiceSnapshot Running = new("BTAGService", "Bluetooth Audio Gateway (HFP)", true, true, ServiceRunState.Running, ServiceStartType.Manual, 3, null);
    private static readonly ServiceSnapshot Disabled = Running with { StartType = ServiceStartType.Disabled, RunState = ServiceRunState.Stopped, NativeStartValue = 4 };

    private readonly FakeReconnector _reconnector = new();
    private readonly FakeActivity _activity = new();
    private readonly List<string> _log = [];
    private DateTime _now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
    private bool _busy;

    public void Dispose() => _activity.Dispose();

    [Fact]
    public async Task TheModeIsOffUntilEnabled()
    {
        var controller = Controller(enabled: false);

        await ReleaseAfterUse(controller);

        Assert.Equal(0, _reconnector.Calls);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task StereoComesBackAfterTheMicrophoneIsReleased()
    {
        var controller = Controller();
        HandsFreeReconnectResult? finished = null;
        controller.RestoreFinished += (_, result) => finished = result;

        await ReleaseAfterUse(controller);

        Assert.Equal(1, _reconnector.Calls);
        Assert.Equal(HandsFreeReconnectStatus.Reconnected, finished?.Status);
        Assert.Contains(_log, line => line.Contains("Reconnected", StringComparison.Ordinal) &&
                                      line.Contains("Voice typing", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARestoreWaitsWhileAnOperationRuns()
    {
        var controller = Controller();
        _busy = true;

        await ReleaseAfterUse(controller);
        Assert.Equal(0, _reconnector.Calls);

        _busy = false;
        await Check(controller, Idle(), seconds: 2);

        Assert.Equal(1, _reconnector.Calls);
    }

    [Fact]
    public async Task AlwaysStereoNeedsNoRestore()
    {
        var controller = Controller();

        await Check(controller, InUse(), seconds: 1, Disabled);
        await Check(controller, Idle(), seconds: 1, Disabled);
        await Check(controller, Idle(), seconds: 10, Disabled);

        Assert.Equal(0, _reconnector.Calls);
    }

    [Fact]
    public async Task AFailingReconnectorIsLoggedAndDoesNotThrow()
    {
        var controller = Controller();
        _reconnector.Throw = true;

        await ReleaseAfterUse(controller);

        Assert.Equal(1, _reconnector.Calls);
        Assert.Contains(_log, line => line.Contains("Failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FrequentChecksAreWantedOnlyWhileWaitingForARestore()
    {
        var controller = Controller();
        Assert.False(controller.WantsFrequentChecks);

        await Check(controller, InUse(), seconds: 1);
        Assert.True(controller.WantsFrequentChecks);

        await Check(controller, Idle(), seconds: 1);
        await Check(controller, Idle(), seconds: 5);
        Assert.False(controller.WantsFrequentChecks);
    }

    [Fact]
    public async Task AFailedRestoreIsRetriedByItselfAfterTheBackOff()
    {
        var controller = Controller();
        _reconnector.Status = HandsFreeReconnectStatus.Failed;

        await ReleaseAfterUse(controller);
        Assert.Equal(1, _reconnector.Calls);

        _reconnector.Status = HandsFreeReconnectStatus.Reconnected;
        await Check(controller, Idle(), seconds: 10);
        Assert.Equal(1, _reconnector.Calls);

        await Check(controller, Idle(), seconds: 25);
        Assert.Equal(2, _reconnector.Calls);
    }

    [Fact]
    public async Task ARestoreNeverStartsWhileThePreviousOneRuns()
    {
        var controller = Controller();
        using var gate = new ManualResetEventSlim(false);
        _reconnector.Gate = gate;

        Feed(controller, InUse(), seconds: 1);
        Feed(controller, Idle(), seconds: 1);
        Feed(controller, Idle(), seconds: 5);
        var first = controller.CurrentRestore;
        Assert.NotNull(first);

        // Turning the mode off and on resets the policy, which asks for a restore again.
        controller.Enabled = false;
        controller.Enabled = true;
        Feed(controller, InUse(), seconds: 1);
        Feed(controller, Idle(), seconds: 1);
        Feed(controller, Idle(), seconds: 5);

        Assert.Same(first, controller.CurrentRestore);
        gate.Set();
        await first;
        Assert.Equal(1, _reconnector.Calls);
    }

    [Fact]
    public async Task AMissingMicrophoneIsAskedForAgainAfterThirtySeconds()
    {
        var controller = Controller();
        _reconnector.LeaveMissing = true;
        _reconnector.MissingComesBackAfter = 1;

        await ReleaseAfterUse(controller);
        await Check(controller, NoMicrophone(), seconds: 20);
        Assert.Equal(0, _reconnector.MissingCalls);

        await Check(controller, NoMicrophone(), seconds: 11);

        Assert.Equal(1, _reconnector.MissingCalls);
        Assert.False(_reconnector.HasMissingMicrophones);
        Assert.Contains(_log, line => line.Contains("asked again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMicrophoneThatNeverComesBackIsReportedAfterThreeRequests()
    {
        var controller = Controller();
        _reconnector.LeaveMissing = true;
        var reports = 0;
        controller.HeadphonesNeedReconnecting += (_, _) => reports++;

        await ReleaseAfterUse(controller);
        await Check(controller, NoMicrophone(), seconds: 31);
        Assert.Equal(1, _reconnector.MissingCalls);

        await Check(controller, NoMicrophone(), seconds: 59);
        Assert.Equal(1, _reconnector.MissingCalls);
        await Check(controller, NoMicrophone(), seconds: 2);
        Assert.Equal(2, _reconnector.MissingCalls);

        await Check(controller, NoMicrophone(), seconds: 121);
        Assert.Equal(3, _reconnector.MissingCalls);
        Assert.Equal(1, reports);
        Assert.True(_reconnector.Forgotten);

        await Check(controller, NoMicrophone(), seconds: 600);
        Assert.Equal(3, _reconnector.MissingCalls);
    }

    [Fact]
    public async Task TheMissingMicrophoneIsAskedForEvenAfterTheModeIsTurnedOff()
    {
        var controller = Controller();
        _reconnector.LeaveMissing = true;
        _reconnector.MissingComesBackAfter = 1;

        await ReleaseAfterUse(controller);
        controller.Enabled = false;
        await Check(controller, NoMicrophone(), seconds: 31);

        Assert.Equal(1, _reconnector.MissingCalls);
        Assert.False(_reconnector.HasMissingMicrophones);
    }

    [Fact]
    public async Task ARecordingBetweenTwoChecksStillBringsBackStereo()
    {
        var controller = Controller();
        await Check(controller, Idle(), seconds: 1);

        // Voice typing recorded for a second between two checks; no check saw it in use.
        _activity.Record();
        await Check(controller, Idle(), seconds: 3);
        Assert.Equal(0, _reconnector.Calls);

        await Check(controller, Idle(), seconds: 4);
        Assert.Equal(1, _reconnector.Calls);
    }

    [Fact]
    public async Task ActivityCausedByTheReconnectItselfIsIgnored()
    {
        var controller = Controller();
        _reconnector.OnReconnect = _activity.Record;

        await ReleaseAfterUse(controller);
        Assert.Equal(1, _activity.Resets);

        await Check(controller, Idle(), seconds: 1);
        await Check(controller, Idle(), seconds: 10);
        Assert.Equal(1, _reconnector.Calls);
    }

    [Fact]
    public async Task OnlyTheHeadsetMicrophonesAreWatchedAndOnlyWhileTheModeIsOn()
    {
        var controller = Controller();

        await Check(controller, Idle(), seconds: 1);
        Assert.Equal([Headset.Id], _activity.Watched);

        controller.Enabled = false;
        Assert.Empty(_activity.Watched);
    }

    [Fact]
    public async Task HeadphonesTheModeCannotHelpAreReportedOnce()
    {
        var controller = Controller();
        _reconnector.Status = HandsFreeReconnectStatus.NoHandsFree;
        var reports = 0;
        controller.Unsupported += (_, _) => reports++;

        await ReleaseAfterUse(controller);
        await ReleaseAfterUse(controller);

        Assert.Equal(2, _reconnector.Calls);
        Assert.Equal(1, reports);
    }

    [Fact]
    public async Task AReconnectThatNeverReturnsIsLoggedOnceAndBlocksNothingElse()
    {
        var controller = Controller();
        using var gate = new ManualResetEventSlim(false);
        _reconnector.Gate = gate;

        Feed(controller, InUse(), seconds: 1);
        Feed(controller, Idle(), seconds: 1);
        Feed(controller, Idle(), seconds: 5);
        var restore = controller.CurrentRestore!;

        Feed(controller, Idle(), seconds: 60);
        Assert.DoesNotContain(_log, line => line.Contains("over 2 minutes", StringComparison.Ordinal));

        Feed(controller, Idle(), seconds: 61);
        Feed(controller, Idle(), seconds: 30);
        Assert.Single(_log, line => line.Contains("over 2 minutes", StringComparison.Ordinal));

        gate.Set();
        await restore;
        Assert.Equal(1, _reconnector.Calls);
    }

    private void Feed(AutoStereoController controller, MicrophoneDiagnosis microphone, double seconds)
    {
        _now += TimeSpan.FromSeconds(seconds);
        controller.OnStatus(LiveStatus.Evaluate([Running], microphone));
    }

    private AutoStereoController Controller(bool enabled = true)
    {
        var controller = new AutoStereoController(new AutoStereoPolicy(), _reconnector, _activity, () => _now, () => _busy, _log.Add);
        if (enabled)
        {
            controller.Enabled = true;
            _log.Clear();
        }

        return controller;
    }

    private async Task ReleaseAfterUse(AutoStereoController controller)
    {
        await Check(controller, InUse(), seconds: 1);
        await Check(controller, Idle(), seconds: 1);
        await Check(controller, Idle(), seconds: 5);
    }

    private async Task Check(AutoStereoController controller, MicrophoneDiagnosis microphone, double seconds, ServiceSnapshot? service = null)
    {
        _now += TimeSpan.FromSeconds(seconds);
        controller.OnStatus(LiveStatus.Evaluate([service ?? Running], microphone));
        if (controller.CurrentRestore is { } restore)
            await restore;
    }

    private static MicrophoneDiagnosis InUse()
        => new(MicrophoneVerdict.InUse, [Headset], [new MicrophoneApp("Voice typing", null, [42], [Headset.Name])], [], null);

    private static MicrophoneDiagnosis Idle()
        => new(MicrophoneVerdict.Idle, [Headset], [], [], null);

    private static MicrophoneDiagnosis NoMicrophone()
        => new(MicrophoneVerdict.NoBluetoothMicrophone, [], [], [], null);

    private sealed class FakeActivity : IMicrophoneActivity
    {
        private int _active;

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public List<string> Watched { get; private set; } = [];
        public int Resets { get; private set; }

        /// <summary>An app records for a moment (any thread).</summary>
        public void Record() => Interlocked.Exchange(ref _active, 1);

        public void Watch(IReadOnlyCollection<string> endpointIds) => Watched = [.. endpointIds];

        public bool TakeActivity() => Interlocked.Exchange(ref _active, 0) != 0;

        public void Reset() => Resets++;

        public void Dispose()
        {
        }
    }

    private sealed class FakeReconnector : IHandsFreeReconnector
    {
        private int _calls;
        private int _missingCalls;
        private volatile bool _missing;

        public int Calls => Volatile.Read(ref _calls);
        public int MissingCalls => Volatile.Read(ref _missingCalls);
        public bool Throw { get; set; }
        public HandsFreeReconnectStatus Status { get; set; } = HandsFreeReconnectStatus.Reconnected;

        /// <summary>The reconnect leaves the headset microphone missing.</summary>
        public bool LeaveMissing { get; set; }

        /// <summary>The asking-again call (1-based) after which the microphone is back.</summary>
        public int MissingComesBackAfter { get; set; } = int.MaxValue;

        public ManualResetEventSlim? Gate { get; set; }
        public bool Forgotten { get; private set; }
        public bool HasMissingMicrophones => _missing;

        /// <summary>Runs inside the reconnect, on its background thread.</summary>
        public Action? OnReconnect { get; set; }

        public HandsFreeReconnectResult Reconnect()
        {
            Interlocked.Increment(ref _calls);
            Gate?.Wait(TimeSpan.FromSeconds(10));
            OnReconnect?.Invoke();
            if (Throw)
                throw new InvalidOperationException("Windows Audio failed.");

            if (LeaveMissing)
            {
                _missing = true;
                return Result(HandsFreeReconnectStatus.Failed);
            }

            return Result(Status);
        }

        public HandsFreeReconnectResult ReconnectMissing()
        {
            if (Interlocked.Increment(ref _missingCalls) < MissingComesBackAfter)
                return Result(HandsFreeReconnectStatus.Failed);

            _missing = false;
            return Result(HandsFreeReconnectStatus.Reconnected);
        }

        public void ForgetMissingMicrophones()
        {
            _missing = false;
            Forgotten = true;
        }

        private static HandsFreeReconnectResult Result(HandsFreeReconnectStatus status)
            => new(status, ["Headset (WALKER WBT-93)"], TimeSpan.FromSeconds(2));
    }
}
