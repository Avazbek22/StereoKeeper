using System.Globalization;
using StereoKeeper.App;
using StereoKeeper.Core;
using StereoKeeper.Gui.Model;

namespace StereoKeeper.Gui.Services;

/// <summary>What the automatic restore is doing, as the panel shows it.</summary>
public enum AutoStereoState
{
    /// <summary>Turned off by the user.</summary>
    Off,

    /// <summary>On, nothing to do right now.</summary>
    Idle,

    /// <summary>An app is using the headset microphone; stereo comes back once it is done.</summary>
    Waiting,

    /// <summary>The microphone was released; the restore starts at <see cref="AutoStereoSnapshot.Until"/>.</summary>
    Countdown,

    /// <summary>A restore it started is running.</summary>
    Restoring,

    /// <summary>Paused until <see cref="AutoStereoSnapshot.Until"/>; see <see cref="AutoStereoSnapshot.PauseReason"/>.</summary>
    Paused,

    /// <summary>These headphones cannot be restored without administrator rights.</summary>
    Unsupported,

    /// <summary>The headset microphone did not come back after a restore; the user has to reconnect the headphones.</summary>
    NeedsReconnecting
}

/// <param name="Apps">The apps that used the microphone last, when known.</param>
/// <param name="Until">The end of the countdown or the pause (UTC).</param>
/// <param name="Since">When the running restore started (UTC).</param>
/// <param name="LastRestored">When stereo last came back automatically (UTC).</param>
/// <param name="LastError">Why the last restore failed, for the report.</param>
public sealed record AutoStereoSnapshot(
    AutoStereoState State,
    IReadOnlyList<string> Apps,
    DateTime? Until = null,
    DateTime? Since = null,
    AutoStereoPauseReason PauseReason = AutoStereoPauseReason.None,
    DateTime? LastRestored = null,
    string? LastError = null)
{
    public static AutoStereoSnapshot Off { get; } = new(AutoStereoState.Off, []);
}

/// <summary>The automatic restore as the panel sees it. Used on the UI thread only.</summary>
public interface IAutoStereo
{
    bool Enabled { get; set; }

    AutoStereoSnapshot Snapshot { get; }

    /// <summary>
    /// The last restore found that these headphones cannot be restored without administrator
    /// rights; the panel then offers the old restart right away.
    /// </summary>
    bool KnownUnsupported { get; }

    /// <summary>The snapshot changed.</summary>
    event EventHandler? Changed;

    /// <summary>Stereo came back automatically.</summary>
    event EventHandler<HandsFreeReconnectResult>? Restored;

    /// <summary>The automatic restore paused itself (reported once per pause).</summary>
    event EventHandler<AutoStereoDecision>? Paused;

    /// <summary>The headset microphone did not come back even after the repeated requests.</summary>
    event EventHandler<HandsFreeReconnectResult>? HeadphonesNeedReconnecting;

    /// <summary>These headphones cannot be restored automatically (reported once per time it is turned on).</summary>
    event EventHandler<HandsFreeReconnectResult>? Unsupported;

    /// <summary>Brings back stereo now, without administrator rights (the "Restore stereo" button).</summary>
    Task<HandsFreeReconnectResult> RestoreNowAsync();
}

/// <summary>
/// Runs the automatic restore: every status check goes to <see cref="AutoStereoPolicy"/>, and the
/// Hands-Free reconnect it asks for runs on a background thread, without administrator rights.
/// </summary>
/// <remarks>
/// <para>
/// Lives on the UI thread: <see cref="OnStatus"/> is called with the status updates the monitor
/// posts there, and the results come back to the thread that started the work. Only one reconnect
/// runs at a time, including the one the user starts with <see cref="RestoreNowAsync"/>.
/// </para>
/// <para>
/// Recordings that start and end between two checks are reported by <see cref="IMicrophoneActivity"/>.
/// Whatever did not come back after a reconnect (the headset microphone, or the stereo connection
/// of a headset that dropped it too) is asked for again a few times, even if the mode was turned
/// off meanwhile; if it still does not come back, <see cref="HeadphonesNeedReconnecting"/> tells the
/// UI that the user has to reconnect the headphones.
/// </para>
/// </remarks>
public sealed class AutoStereoController : IAutoStereo
{
    private static readonly TimeSpan HungAfter = TimeSpan.FromMinutes(2);

    private readonly AutoStereoPolicy _policy;
    private readonly IHandsFreeReconnector _reconnector;
    private readonly IMicrophoneActivity? _activity;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<bool> _isBusy;
    private readonly Action<string> _log;
    private volatile bool _wantsFrequentChecks;
    private bool _enabled;
    private DateTime? _missingRetryAt;
    private int _missingRetries;
    private DateTime _runningSince;
    private bool _hangLogged;
    private bool _unsupportedReported;
    private bool _knownUnsupported;
    private bool _needsReconnecting;
    private bool _automaticRunning;
    private DateTime? _lastRestored;
    private string? _lastError;
    private string? _deviceName;
    private LiveStatus? _lastStatus;
    private AutoStereoSnapshot _snapshot = AutoStereoSnapshot.Off;

    public AutoStereoController(IHandsFreeReconnector reconnector, IMicrophoneActivity? activity, Func<bool> isBusy)
        : this(new AutoStereoPolicy(), reconnector, activity, () => DateTime.UtcNow, isBusy, message => CrashLog.Write(message))
    {
    }

    internal AutoStereoController(
        AutoStereoPolicy policy,
        IHandsFreeReconnector reconnector,
        IMicrophoneActivity? activity,
        Func<DateTime> utcNow,
        Func<bool> isBusy,
        Action<string> log)
    {
        _policy = policy;
        _reconnector = reconnector;
        _activity = activity;
        _utcNow = utcNow;
        _isBusy = isBusy;
        _log = log;
    }

    /// <summary>The waits before each new request for what did not come back.</summary>
    internal static IReadOnlyList<TimeSpan> MissingRetryDelays { get; } =
        [TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120)];

    /// <summary>A restore finished, successfully or not; the status should be checked again.</summary>
    public event EventHandler<HandsFreeReconnectResult>? RestoreFinished;

    public event EventHandler? Changed;

    public event EventHandler<HandsFreeReconnectResult>? Restored;

    public event EventHandler<AutoStereoDecision>? Paused;

    public event EventHandler<HandsFreeReconnectResult>? HeadphonesNeedReconnecting;

    public event EventHandler<HandsFreeReconnectResult>? Unsupported;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            _policy.Reset();
            _wantsFrequentChecks = false;
            _unsupportedReported = false;
            if (!value)
                _activity?.Watch([]);

            _log(value ? "Auto stereo: on" : "Auto stereo: off");
            UpdateSnapshot();
        }
    }

    public AutoStereoSnapshot Snapshot => _snapshot;

    public bool KnownUnsupported => _knownUnsupported;

    /// <summary>
    /// True between a microphone use and the restore: the monitor then checks as often as with
    /// the panel open, so stereo comes back within seconds. Safe to read from any thread.
    /// </summary>
    public bool WantsFrequentChecks => _wantsFrequentChecks;

    /// <summary>The reconnect in progress, if any (tests wait for it).</summary>
    internal Task? CurrentRestore { get; private set; }

    private bool Running => CurrentRestore is { IsCompleted: false };

    public void OnStatus(LiveStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        var now = _utcNow();
        _lastStatus = status;
        ForgetHeadsetFacts(status);
        LogIfHung(now);
        ReconnectMissingIfDue(now);

        if (_enabled)
            Observe(now, status);

        UpdateSnapshot();
    }

    public async Task<HandsFreeReconnectResult> RestoreNowAsync()
    {
        // One reconnect at a time: a running one (automatic or a retry) finishes first.
        while (CurrentRestore is { IsCompleted: false } running)
            await running;

        var now = _utcNow();
        var restore = RunAsync(_reconnector.Reconnect, "the restore failed");
        StartedRunning(now);
        CurrentRestore = restore;
        UpdateSnapshot();

        var result = await restore;
        AfterReconnect();
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"Restore stereo: {result.Status} in {result.Duration.TotalSeconds:0.0} s ({string.Join(", ", result.Microphones)}){(result.Error is null ? "" : ": " + result.Error)}"));

        if (result.Status == HandsFreeReconnectStatus.NotSupported)
            _knownUnsupported = true;

        if (result.Status == HandsFreeReconnectStatus.Reconnected)
        {
            // The user fixed it by hand: a pause or a back-off has no reason to stay.
            _policy.Reset();
            _lastError = null;
        }

        ScheduleMissingRetries();
        UpdateSnapshot();
        RestoreFinished?.Invoke(this, result);
        return result;
    }

    private void Observe(DateTime now, LiveStatus status)
    {
        _activity?.Watch(HeadsetMicrophones(status));

        // Activity during a reconnect is the reconnect itself.
        var usedSinceLastCheck = _activity?.TakeActivity() == true && !Running;

        var decision = _policy.Observe(now, status.Microphone, status.HardModeActive, usedSinceLastCheck);
        switch (decision.Action)
        {
            // Not started now means asked again on the next check: the policy stays armed.
            case AutoStereoAction.Restore when !_isBusy() && !Running:
                CurrentRestore = RestoreAsync(now, decision, HeadsetMicrophones(status).Count > 0);
                break;

            case AutoStereoAction.Paused:
                _log($"Auto stereo: paused ({decision.PauseReason}; {Apps(decision)})");
                Paused?.Invoke(this, decision);
                break;
        }

        _wantsFrequentChecks = _policy.WantsFrequentChecks;
    }

    private async Task RestoreAsync(DateTime now, AutoStereoDecision decision, bool headsetMicrophonePresent)
    {
        _policy.RestoreStarted(now);
        _wantsFrequentChecks = false;
        _automaticRunning = true;
        StartedRunning(now);
        UpdateSnapshot();

        HandsFreeReconnectResult result;
        try
        {
            result = await RunAsync(_reconnector.Reconnect, "the restore failed");
        }
        finally
        {
            _automaticRunning = false;
        }

        AfterReconnect();

        // NoHandsFree: the headset went away meanwhile, or there is nothing this mode can do for it.
        var succeeded = result.Status is HandsFreeReconnectStatus.Reconnected or HandsFreeReconnectStatus.NoHandsFree;
        var canRetry = result.Status != HandsFreeReconnectStatus.NotSupported;
        _policy.RestoreFinished(_utcNow(), succeeded, canRetry);
        _wantsFrequentChecks = _enabled && _policy.WantsFrequentChecks;
        _lastError = succeeded ? null : result.Error ?? result.Status.ToString();

        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"Auto stereo: {result.Status} in {result.Duration.TotalSeconds:0.0} s after {Apps(decision)} released the microphone ({string.Join(", ", result.Microphones)}){(result.Error is null ? "" : ": " + result.Error)}"));

        var unsupported = result.Status == HandsFreeReconnectStatus.NotSupported ||
                          (result.Status == HandsFreeReconnectStatus.NoHandsFree && headsetMicrophonePresent);
        if (unsupported)
            _knownUnsupported = true;

        if (unsupported && !_unsupportedReported)
        {
            _unsupportedReported = true;
            _log("Auto stereo: these headphones cannot be restored automatically (mono only, or the driver lacks the Bluetooth audio requests)");
            UpdateSnapshot();
            Unsupported?.Invoke(this, result);
        }

        if (result.Status == HandsFreeReconnectStatus.Reconnected)
        {
            _lastRestored = _utcNow();
            UpdateSnapshot();
            Restored?.Invoke(this, result);
        }

        ScheduleMissingRetries();
        UpdateSnapshot();
        RestoreFinished?.Invoke(this, result);
    }

    private void ScheduleMissingRetries()
    {
        if (_reconnector.HasMissingMicrophones && _missingRetryAt is null)
        {
            _missingRetries = 0;
            _missingRetryAt = _utcNow() + MissingRetryDelays[0];
        }
    }

    private void ReconnectMissingIfDue(DateTime now)
    {
        if (_missingRetryAt is not { } due || now < due || Running || _isBusy())
            return;

        _missingRetryAt = null;
        StartedRunning(now);
        CurrentRestore = ReconnectMissingAsync();
    }

    private async Task ReconnectMissingAsync()
    {
        var result = await RunAsync(_reconnector.ReconnectMissing, "asking again for the headphones failed");
        AfterReconnect();
        _missingRetries++;
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"Auto stereo: asked again for the headphones ({_missingRetries}/{MissingRetryDelays.Count}): {result.Status} in {result.Duration.TotalSeconds:0.0} s ({string.Join(", ", result.Microphones)}){(result.Error is null ? "" : ": " + result.Error)}"));

        if (!_reconnector.HasMissingMicrophones)
        {
            _missingRetries = 0;
            UpdateSnapshot();
            RestoreFinished?.Invoke(this, result);
            return;
        }

        if (_missingRetries < MissingRetryDelays.Count)
        {
            _missingRetryAt = _utcNow() + MissingRetryDelays[_missingRetries];
            return;
        }

        _missingRetries = 0;
        _reconnector.ForgetMissingMicrophones();
        _needsReconnecting = true;
        _lastError = result.Error;
        _log("Auto stereo: the headphones did not come back; they need to be reconnected");
        UpdateSnapshot();
        HeadphonesNeedReconnecting?.Invoke(this, result);
    }

    /// <summary>What was learned about the headset stops being true once it changes or comes back.</summary>
    private void ForgetHeadsetFacts(LiveStatus status)
    {
        if (!string.Equals(status.DeviceName, _deviceName, StringComparison.Ordinal))
        {
            _deviceName = status.DeviceName;
            _knownUnsupported = false;
            _unsupportedReported = false;
            _needsReconnecting = false;
        }

        // The microphone is back (the user reconnected the headphones).
        if (_needsReconnecting && HeadsetMicrophones(status).Count > 0)
            _needsReconnecting = false;
    }

    private void UpdateSnapshot()
    {
        var snapshot = BuildSnapshot();
        if (snapshot.Equals(_snapshot) || SameContent(snapshot, _snapshot))
            return;

        _snapshot = snapshot;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private AutoStereoSnapshot BuildSnapshot()
    {
        if (!_enabled)
            return AutoStereoSnapshot.Off;

        var now = _utcNow();
        IReadOnlyList<string> apps = _lastStatus?.Microphone?.BluetoothApps.Select(app => app.Name).ToList() ?? [];
        if (apps.Count == 0)
            apps = _policy.LastApps;

        if (_needsReconnecting)
            return new AutoStereoSnapshot(AutoStereoState.NeedsReconnecting, apps, LastRestored: _lastRestored, LastError: _lastError);

        if (_automaticRunning)
            return new AutoStereoSnapshot(AutoStereoState.Restoring, apps, Since: _runningSince, LastRestored: _lastRestored);

        if (_policy.IsPaused(now))
        {
            return new AutoStereoSnapshot(
                AutoStereoState.Paused, apps, _policy.PausedUntil, PauseReason: _policy.PauseReason,
                LastRestored: _lastRestored, LastError: _lastError);
        }

        if (_unsupportedReported)
            return new AutoStereoSnapshot(AutoStereoState.Unsupported, apps, LastRestored: _lastRestored);

        if (_lastStatus?.Microphone?.Verdict == MicrophoneVerdict.InUse)
            return new AutoStereoSnapshot(AutoStereoState.Waiting, apps, LastRestored: _lastRestored);

        if (_policy.RestoreDueAt is { } due)
            return new AutoStereoSnapshot(AutoStereoState.Countdown, apps, due, LastRestored: _lastRestored);

        return new AutoStereoSnapshot(AutoStereoState.Idle, apps, LastRestored: _lastRestored);
    }

    private static bool SameContent(AutoStereoSnapshot first, AutoStereoSnapshot second)
        => first.State == second.State &&
           first.Until == second.Until &&
           first.Since == second.Since &&
           first.PauseReason == second.PauseReason &&
           first.LastRestored == second.LastRestored &&
           first.LastError == second.LastError &&
           first.Apps.SequenceEqual(second.Apps, StringComparer.Ordinal);

    private void StartedRunning(DateTime now)
    {
        _runningSince = now;
        _hangLogged = false;
    }

    /// <summary>The microphone was removed and re-added: old subscriptions are dead, and what they saw was us.</summary>
    private void AfterReconnect()
    {
        _activity?.TakeActivity();
        _activity?.Reset();
    }

    /// <summary>
    /// A Windows call that never returns cannot be cancelled; the mode then waits for it rather than
    /// starting a second reconnect. This at least leaves a trace in the log.
    /// </summary>
    private void LogIfHung(DateTime now)
    {
        if (!Running || _hangLogged || now - _runningSince < HungAfter)
            return;

        _hangLogged = true;
        _log("Auto stereo: a reconnect has been running for over 2 minutes; Windows Audio or the headset driver does not respond");
    }

    /// <summary>Runs a blocking reconnector call on a background thread; resumes on the caller's thread.</summary>
    private static async Task<HandsFreeReconnectResult> RunAsync(Func<HandsFreeReconnectResult> work, string failure)
    {
        try
        {
            return await Task.Run(work);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            CrashLog.Write("Auto stereo: " + failure, exception);
            return new HandsFreeReconnectResult(HandsFreeReconnectStatus.Failed, [], TimeSpan.Zero, exception.Message);
        }
    }

    private static List<string> HeadsetMicrophones(LiveStatus status)
        => status.Microphone?.BluetoothMicrophones.Select(microphone => microphone.Id).ToList() ?? [];

    private static string Apps(AutoStereoDecision decision)
        => decision.Apps is { Count: > 0 } apps ? string.Join(", ", apps) : "an app";
}
