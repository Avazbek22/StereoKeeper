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
/// Lives on the UI thread: <see cref="OnStatus"/> is called with the status updates the monitor
/// posts there, and the results come back to the thread that started the work. Only one
/// reconnect runs at a time. A headset microphone that did not come back after a reconnect is
/// asked for again a few times, even if the mode was turned off meanwhile; if it still does not
/// come back, <see cref="MicrophoneNotBack"/> tells the UI that the headphones need reconnecting.
/// </remarks>
public sealed class AutoStereoController
{
    private readonly AutoStereoPolicy _policy;
    private readonly IHandsFreeReconnector _reconnector;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<bool> _isBusy;
    private readonly Action<string> _log;
    private volatile bool _wantsFrequentChecks;
    private bool _enabled;
    private DateTime? _missingRetryAt;
    private int _missingRetries;

    public AutoStereoController(IHandsFreeReconnector reconnector, Func<bool> isBusy)
        : this(new AutoStereoPolicy(), reconnector, () => DateTime.UtcNow, isBusy, message => CrashLog.Write(message))
    {
    }

    internal AutoStereoController(
        AutoStereoPolicy policy,
        IHandsFreeReconnector reconnector,
        Func<DateTime> utcNow,
        Func<bool> isBusy,
        Action<string> log)
    {
        _policy = policy;
        _reconnector = reconnector;
        _utcNow = utcNow;
        _isBusy = isBusy;
        _log = log;
    }

    /// <summary>The waits before each new request for a headset microphone that did not come back.</summary>
    internal static IReadOnlyList<TimeSpan> MissingRetryDelays { get; } =
        [TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120)];

    /// <summary>A restore finished, successfully or not; the status should be checked again.</summary>
    public event EventHandler<HandsFreeReconnectResult>? RestoreFinished;

    /// <summary>The mode paused itself; see <see cref="AutoStereoDecision.PauseReason"/>.</summary>
    public event EventHandler<AutoStereoDecision>? Paused;

    /// <summary>
    /// The headset microphone did not come back even after the repeated requests: the user has to
    /// turn the headphones off and on (or reconnect them in Bluetooth settings).
    /// </summary>
    public event EventHandler<HandsFreeReconnectResult>? MicrophoneNotBack;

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
        ReconnectMissingIfDue(now);

        if (!_enabled)
            return;

        var decision = _policy.Observe(now, status.Microphone, status.HardModeActive);
        switch (decision.Action)
        {
            // Not started now means asked again on the next check: the policy stays armed.
            case AutoStereoAction.Restore when !_isBusy() && !Running:
                CurrentRestore = RestoreAsync(now, decision);
                break;

            case AutoStereoAction.Paused:
                _log($"Auto stereo: paused ({decision.PauseReason}; {Apps(decision)})");
                Paused?.Invoke(this, decision);
                break;
        }

        _wantsFrequentChecks = _policy.WantsFrequentChecks;
    }

    private async Task RestoreAsync(DateTime now, AutoStereoDecision decision)
    {
        _policy.RestoreStarted(now);
        _wantsFrequentChecks = false;

        var result = await RunAsync(_reconnector.Reconnect, "the restore failed");

        // NoHandsFree: the headset went away meanwhile; there is nothing left to fix.
        var succeeded = result.Status is HandsFreeReconnectStatus.Reconnected or HandsFreeReconnectStatus.NoHandsFree;
        _policy.RestoreFinished(_utcNow(), succeeded, canRetry: result.Status != HandsFreeReconnectStatus.NotSupported);
        _wantsFrequentChecks = _enabled && _policy.WantsFrequentChecks;

        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"Auto stereo: {result.Status} in {result.Duration.TotalSeconds:0.0} s after {Apps(decision)} released the microphone ({string.Join(", ", result.Microphones)}){(result.Error is null ? "" : ": " + result.Error)}"));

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
        CurrentRestore = ReconnectMissingAsync();
    }

    private async Task ReconnectMissingAsync()
    {
        var result = await RunAsync(_reconnector.ReconnectMissing, "asking again for the headset microphone failed");
        _missingRetries++;
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"Auto stereo: asked again for the headset microphone ({_missingRetries}/{MissingRetryDelays.Count}): {result.Status} in {result.Duration.TotalSeconds:0.0} s ({string.Join(", ", result.Microphones)})"));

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
        _log("Auto stereo: the headset microphone did not come back; the headphones need to be reconnected");
        MicrophoneNotBack?.Invoke(this, result);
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

    private static string Apps(AutoStereoDecision decision)
        => decision.Apps is { Count: > 0 } apps ? string.Join(", ", apps) : "an app";
}
