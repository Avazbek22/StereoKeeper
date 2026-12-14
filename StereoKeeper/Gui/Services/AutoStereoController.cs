using System.Globalization;
using StereoKeeper.App;
using StereoKeeper.Core;
using StereoKeeper.Gui.Model;

namespace StereoKeeper.Gui.Services;

/// <summary>
/// Runs the auto mode: every status check goes to <see cref="AutoStereoPolicy"/>, and the Hands-Free
/// reconnect it asks for runs on a background thread, without administrator rights.
/// </summary>
/// <remarks>
/// <para>
/// Lives on the UI thread: <see cref="OnStatus"/> is called with the status updates the monitor
/// posts there, and the results come back to the thread that started the work. Only one reconnect
/// runs at a time.
/// </para>
/// <para>
/// Recordings that start and end between two checks are reported by <see cref="IMicrophoneActivity"/>.
/// Whatever did not come back after a reconnect (the headset microphone, or the stereo connection
/// of a headset that dropped it too) is asked for again a few times, even if the mode was turned
/// off meanwhile; if it still does not come back, <see cref="HeadphonesNeedReconnecting"/> tells the
/// UI that the user has to reconnect the headphones.
/// </para>
/// </remarks>
public sealed class AutoStereoController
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

    /// <summary>The mode paused itself; see <see cref="AutoStereoDecision.PauseReason"/>.</summary>
    public event EventHandler<AutoStereoDecision>? Paused;

    /// <summary>
    /// The headset microphone or the stereo connection did not come back even after the repeated
    /// requests: the user has to turn the headphones off and on (or reconnect them in Settings).
    /// </summary>
    public event EventHandler<HandsFreeReconnectResult>? HeadphonesNeedReconnecting;

    /// <summary>
    /// A headset microphone was used, but the mode can do nothing for it: a mono-only headset, or a
    /// driver without the Bluetooth audio requests. Raised once per time the mode is turned on.
    /// </summary>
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
        }
    }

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
        LogIfHung(now);
        ReconnectMissingIfDue(now);

        if (!_enabled)
            return;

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
        StartedRunning(now);

        var result = await RunAsync(_reconnector.Reconnect, "the restore failed");
        AfterReconnect();

        // NoHandsFree: the headset went away meanwhile, or there is nothing this mode can do for it.
        var succeeded = result.Status is HandsFreeReconnectStatus.Reconnected or HandsFreeReconnectStatus.NoHandsFree;
        var canRetry = result.Status != HandsFreeReconnectStatus.NotSupported;
        _policy.RestoreFinished(_utcNow(), succeeded, canRetry);
        _wantsFrequentChecks = _enabled && _policy.WantsFrequentChecks;

        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"Auto stereo: {result.Status} in {result.Duration.TotalSeconds:0.0} s after {Apps(decision)} released the microphone ({string.Join(", ", result.Microphones)}){(result.Error is null ? "" : ": " + result.Error)}"));

        var unsupported = result.Status == HandsFreeReconnectStatus.NotSupported ||
                          (result.Status == HandsFreeReconnectStatus.NoHandsFree && headsetMicrophonePresent);
        if (unsupported && !_unsupportedReported)
        {
            _unsupportedReported = true;
            _log("Auto stereo: these headphones cannot be restored automatically (mono only, or the driver lacks the Bluetooth audio requests)");
            Unsupported?.Invoke(this, result);
        }

        if (_reconnector.HasMissingMicrophones && _missingRetryAt is null)
        {
            _missingRetries = 0;
            _missingRetryAt = _utcNow() + MissingRetryDelays[0];
        }

        RestoreFinished?.Invoke(this, result);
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
        _log("Auto stereo: the headphones did not come back; they need to be reconnected");
        HeadphonesNeedReconnecting?.Invoke(this, result);
    }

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
