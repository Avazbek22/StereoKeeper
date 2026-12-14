namespace StereoKeeper.Core;

/// <summary>What the auto mode should do after a status check.</summary>
public enum AutoStereoAction
{
    /// <summary>Nothing to do: the microphone is in use, stereo is already back, or the mode is off.</summary>
    None,

    /// <summary>An app used the headset microphone and released it a while ago: bring back stereo now.</summary>
    Restore,

    /// <summary>
    /// The mode paused itself, for example because an app takes the microphone again right after
    /// every restore. Reported once per pause, so the UI can say why.
    /// </summary>
    Paused
}

public enum AutoStereoPauseReason
{
    None,

    /// <summary>An app keeps taking the headset microphone again right after stereo comes back.</summary>
    MicrophoneTakenAgain,

    /// <summary>Restoring failed several times in a row.</summary>
    RestoreFailing
}

public sealed record AutoStereoDecision(
    AutoStereoAction Action,
    AutoStereoPauseReason PauseReason = AutoStereoPauseReason.None,
    IReadOnlyList<string>? Apps = null)
{
    public static AutoStereoDecision None { get; } = new(AutoStereoAction.None);
}

/// <summary>
/// Decides when the auto mode brings back stereo. It acts only after an app has used the headset
/// microphone and nobody has used it for <see cref="Grace"/>, so short pauses (push-to-talk,
/// dictation between phrases) never cause a restore, and it never acts while the microphone is in
/// use, because Windows would switch straight back to Hands-Free.
/// </summary>
/// <remarks>
/// Pure logic with an explicit clock, called on every status check. Not thread-safe: the caller
/// owns one instance on one thread.
/// </remarks>
public sealed class AutoStereoPolicy
{
    private readonly Queue<DateTime> _quickRetakes = new();
    private bool _microphoneWasUsed;
    private DateTime? _releasedAt;
    private DateTime? _lastRestoreAt;
    private bool _retakeCounted;
    private IReadOnlyList<string> _lastApps = [];
    private DateTime? _pausedUntil;
    private bool _pauseReported;
    private AutoStereoPauseReason _pauseReason;
    private int _failures;
    private DateTime? _notBefore;
    private bool _restoring;

    /// <summary>How long the microphone must stay free before stereo is brought back.</summary>
    public TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>The microphone taken again this soon after a restore counts as a quick retake.</summary>
    public TimeSpan QuickRetake { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>This many quick retakes within <see cref="RetakeWindow"/> pause the mode.</summary>
    public int MaxQuickRetakes { get; init; } = 3;

    public TimeSpan RetakeWindow { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Failed restores in a row that pause the mode.</summary>
    public int MaxFailures { get; init; } = 3;

    public TimeSpan PauseDuration { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>The wait before the first retry of a failed restore; it grows with each failure.</summary>
    public TimeSpan FailureBackOff { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>True while a restore that this policy asked for is still running.</summary>
    public bool IsRestoring => _restoring;

    public bool IsPaused(DateTime now) => _pausedUntil is { } until && now < until;

    public AutoStereoPauseReason PauseReason => _pauseReason;

    /// <summary>The apps that used the microphone last, when known.</summary>
    public IReadOnlyList<string> LastApps => _lastApps;

    /// <summary>When the current pause ends, if the mode is paused.</summary>
    public DateTime? PausedUntil => _pausedUntil;

    /// <summary>
    /// When the restore that is being waited for will start: the microphone was released and
    /// nobody took it since. Null while it is in use, before any use, and during a restore.
    /// </summary>
    public DateTime? RestoreDueAt
    {
        get
        {
            if (_restoring || !_microphoneWasUsed || _releasedAt is not { } releasedAt)
                return null;

            var due = releasedAt + Grace;
            return _notBefore is { } notBefore && notBefore > due ? notBefore : due;
        }
    }

    /// <summary>
    /// True from the moment an app is seen using the microphone until the restore starts (and
    /// while a failed restore waits for its retry): the caller should check more often than usual,
    /// so the release is noticed quickly and stereo comes back on time.
    /// </summary>
    public bool WantsFrequentChecks => _microphoneWasUsed && !_restoring;

    /// <param name="now">The current time (UTC).</param>
    /// <param name="microphone">The latest microphone diagnosis, or <c>null</c> when unknown.</param>
    /// <param name="hardModeActive">Always stereo is on: there is no Hands-Free to leave.</param>
    /// <param name="usedSinceLastCheck">
    /// An app recorded from the headset microphone since the previous check, even if it is free now
    /// (<see cref="IMicrophoneActivity"/>): treated as a use that just ended.
    /// </param>
    public AutoStereoDecision Observe(DateTime now, MicrophoneDiagnosis? microphone, bool hardModeActive, bool usedSinceLastCheck = false)
    {
        // Our own restore removes and re-adds the headset microphone; those checks mean nothing.
        if (_restoring)
            return AutoStereoDecision.None;

        if (hardModeActive)
        {
            ResetSession();
            return AutoStereoDecision.None;
        }

        var verdict = microphone?.Verdict ?? MicrophoneVerdict.Unavailable;
        switch (verdict)
        {
            case MicrophoneVerdict.InUse:
            case MicrophoneVerdict.Idle when usedSinceLastCheck:
                // A short recording between two checks counts like one seen in progress: the
                // grace period starts now.
                OnInUse(now, microphone!);
                break;

            case MicrophoneVerdict.NoBluetoothMicrophone:
                // The headset disconnected or has no Hands-Free: nothing is stuck.
                ResetSession();
                break;
        }

        if (IsPaused(now))
        {
            if (_pauseReported)
                return AutoStereoDecision.None;

            _pauseReported = true;
            return new AutoStereoDecision(AutoStereoAction.Paused, _pauseReason, _lastApps);
        }

        if (_pausedUntil is not null)
        {
            // The pause is over: start fresh.
            _pausedUntil = null;
            _pauseReason = AutoStereoPauseReason.None;
            _pauseReported = false;
        }

        // Unknown state: never act on a guess, and keep what was seen so far.
        return verdict == MicrophoneVerdict.Idle ? OnIdle(now) : AutoStereoDecision.None;
    }

    /// <summary>The caller started the restore that <see cref="Observe"/> asked for.</summary>
    public void RestoreStarted(DateTime now)
    {
        _restoring = true;
        _lastRestoreAt = now;
        _retakeCounted = false;
        ResetSession();
    }

    /// <summary>
    /// The restore finished. A failure is retried after a back-off, without waiting for the
    /// microphone to be used again (the headset is still in Hands-Free); repeated failures pause
    /// the mode.
    /// </summary>
    /// <param name="canRetry">
    /// False when trying again cannot help (the driver does not support the requests): the next
    /// attempt then waits for the next time an app uses the microphone.
    /// </param>
    public void RestoreFinished(DateTime now, bool succeeded, bool canRetry = true)
    {
        _restoring = false;

        if (succeeded)
        {
            _failures = 0;
            _notBefore = null;
            return;
        }

        _failures++;
        if (_failures >= MaxFailures)
        {
            _failures = 0;
            _notBefore = null;
            Pause(now, AutoStereoPauseReason.RestoreFailing);
            return;
        }

        // 30 s, then 60 s: a broken driver is not hammered.
        _notBefore = now + FailureBackOff * _failures;

        if (canRetry)
        {
            // Armed as if the microphone had been released a grace period ago: the retry follows
            // as soon as the back-off ends, unless an app takes the microphone meanwhile.
            _microphoneWasUsed = true;
            _releasedAt = now - Grace;
        }
    }

    /// <summary>Clears every pause and back-off, for example when the user turns the mode on again.</summary>
    public void Reset()
    {
        ResetSession();
        _quickRetakes.Clear();
        _lastRestoreAt = null;
        _retakeCounted = false;
        _pausedUntil = null;
        _pauseReported = false;
        _pauseReason = AutoStereoPauseReason.None;
        _failures = 0;
        _notBefore = null;
        _restoring = false;
    }

    private void OnInUse(DateTime now, MicrophoneDiagnosis microphone)
    {
        _microphoneWasUsed = true;
        _releasedAt = null;

        // A use noticed only through an event names no app; keep the last known names then.
        if (microphone.BluetoothApps.Count > 0)
            _lastApps = microphone.BluetoothApps.Select(app => app.Name).ToList();

        if (_retakeCounted || _lastRestoreAt is not { } restoredAt || now - restoredAt > QuickRetake)
            return;

        // Taken again right after a restore: maybe an app that reopens the microphone whenever it
        // reappears. Count each restore at most once.
        _retakeCounted = true;
        _quickRetakes.Enqueue(now);
        while (_quickRetakes.Count > 0 && now - _quickRetakes.Peek() > RetakeWindow)
            _quickRetakes.Dequeue();

        if (_quickRetakes.Count >= MaxQuickRetakes)
        {
            _quickRetakes.Clear();
            Pause(now, AutoStereoPauseReason.MicrophoneTakenAgain);
        }
    }

    private AutoStereoDecision OnIdle(DateTime now)
    {
        if (!_microphoneWasUsed)
            return AutoStereoDecision.None;

        _releasedAt ??= now;
        if (now - _releasedAt < Grace)
            return AutoStereoDecision.None;

        if (_notBefore is { } notBefore && now < notBefore)
            return AutoStereoDecision.None;

        return new AutoStereoDecision(AutoStereoAction.Restore, Apps: _lastApps);
    }

    private void Pause(DateTime now, AutoStereoPauseReason reason)
    {
        _pausedUntil = now + PauseDuration;
        _pauseReason = reason;
        _pauseReported = false;
        ResetSession();
    }

    private void ResetSession()
    {
        _microphoneWasUsed = false;
        _releasedAt = null;
    }
}
