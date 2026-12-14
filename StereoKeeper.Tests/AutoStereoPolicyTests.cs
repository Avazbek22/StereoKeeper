using StereoKeeper.Core;
using Xunit;

namespace StereoKeeper.Tests;

public sealed class AutoStereoPolicyTests
{
    private static readonly DateTime Start = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CaptureDevice Headset = new("headset", "Headset (WALKER WBT-93)", true, true, true);

    private readonly AutoStereoPolicy _policy = new();
    private DateTime _now = Start;

    [Fact]
    public void NothingHappensWhileNobodyHasUsedTheMicrophone()
    {
        for (var i = 0; i < 10; i++)
            Assert.Equal(AutoStereoAction.None, Release().Action);
    }

    [Fact]
    public void NothingHappensWhileTheMicrophoneIsInUse()
    {
        for (var i = 0; i < 10; i++)
            Assert.Equal(AutoStereoAction.None, Step(InUse("Voice typing"), seconds: 5).Action);
    }

    [Fact]
    public void StereoComesBackOnlyAfterTheMicrophoneStaysFreeForTheGracePeriod()
    {
        Step(InUse("Voice typing"));

        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 1).Action);
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 2).Action);

        var decision = Step(Idle(), seconds: 2);

        Assert.Equal(AutoStereoAction.Restore, decision.Action);
        Assert.Equal(["Voice typing"], decision.Apps);
    }

    [Fact]
    public void ShortPausesBetweenPhrasesDoNotTriggerARestore()
    {
        Step(InUse("Voice typing"));

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 2).Action);
            Assert.Equal(AutoStereoAction.None, Step(InUse("Voice typing"), seconds: 1).Action);
        }
    }

    [Fact]
    public void OneReleaseLeadsToOneRestore()
    {
        Step(InUse("Discord"));
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
        Restored();

        for (var i = 0; i < 10; i++)
            Assert.Equal(AutoStereoAction.None, Release().Action);
    }

    [Fact]
    public void ChecksDuringTheRestoreAreIgnored()
    {
        Step(InUse("Discord"));
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
        _policy.RestoreStarted(_now);

        // The restore removes and re-adds the headset microphone.
        Assert.Equal(AutoStereoAction.None, Step(NoMicrophone(), seconds: 1).Action);
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 10).Action);
        Assert.True(_policy.IsRestoring);
    }

    [Fact]
    public void AlwaysStereoTurnsTheAutomaticRestoreOff()
    {
        Step(InUse("Discord"));

        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 10, hardMode: true).Action);
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 10).Action);
    }

    [Fact]
    public void AHeadsetThatDisconnectsIsNotRestored()
    {
        Step(InUse("Discord"));
        Step(NoMicrophone(), seconds: 2);

        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 10).Action);
    }

    [Fact]
    public void AnUnknownMicrophoneStateNeverTriggersARestore()
    {
        Step(InUse("Discord"));

        for (var i = 0; i < 5; i++)
            Assert.Equal(AutoStereoAction.None, Step(null, seconds: 10).Action);

        // Once the state is known again, the release still counts.
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 1).Action);
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
    }

    [Fact]
    public void RegularUseWithLongerGapsIsNeverPaused()
    {
        for (var i = 0; i < 20; i++)
        {
            Step(InUse("Voice typing"), seconds: 30);
            Assert.Equal(AutoStereoAction.Restore, Release().Action);
            Restored();
        }
    }

    [Fact]
    public void AnAppThatTakesTheMicrophoneRightAfterEveryRestorePausesTheModeOnce()
    {
        AutoStereoDecision? paused = null;
        for (var i = 0; i < 3; i++)
        {
            Step(InUse("Discord"), seconds: 2);
            Assert.Equal(AutoStereoAction.Restore, Release().Action);
            Restored();

            paused = Step(InUse("Discord"), seconds: 2);
        }

        Assert.Equal(AutoStereoAction.Paused, paused!.Action);
        Assert.Equal(AutoStereoPauseReason.MicrophoneTakenAgain, paused.PauseReason);
        Assert.Equal(["Discord"], paused.Apps);

        // Reported once, and no restore while paused.
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 10).Action);
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 60).Action);
        Assert.True(_policy.IsPaused(_now));
    }

    [Fact]
    public void ThePauseEndsByItself()
    {
        for (var i = 0; i < 3; i++)
        {
            Step(InUse("Discord"), seconds: 2);
            Release();
            Restored();
            Step(InUse("Discord"), seconds: 2);
        }

        Step(Idle(), seconds: 11 * 60);
        Assert.False(_policy.IsPaused(_now));

        Step(InUse("Discord"), seconds: 30);
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
    }

    [Fact]
    public void AFailedRestoreIsRetriedAfterABackOffWithoutAnyNewMicrophoneUse()
    {
        Step(InUse("Voice typing"));
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
        Restored(succeeded: false);

        // The headset is still in Hands-Free: the retry comes by itself, but not before 30 s.
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 1).Action);
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 27).Action);
        Assert.True(_policy.WantsFrequentChecks);
        Assert.Equal(AutoStereoAction.Restore, Step(Idle(), seconds: 2).Action);
        Restored(succeeded: false);

        // The second back-off is longer.
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 50).Action);
        Assert.Equal(AutoStereoAction.Restore, Step(Idle(), seconds: 10).Action);
        Restored(succeeded: true);

        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 60).Action);
        Assert.False(_policy.WantsFrequentChecks);
    }

    [Fact]
    public void RepeatedFailuresPauseTheMode()
    {
        Step(InUse("Spotify"));
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
        Restored(succeeded: false);

        Assert.Equal(AutoStereoAction.Restore, Step(Idle(), seconds: 30).Action);
        Restored(succeeded: false);

        Assert.Equal(AutoStereoAction.Restore, Step(Idle(), seconds: 60).Action);
        Restored(succeeded: false);

        var decision = Step(Idle(), seconds: 1);
        Assert.Equal(AutoStereoAction.Paused, decision.Action);
        Assert.Equal(AutoStereoPauseReason.RestoreFailing, decision.PauseReason);

        // No more attempts until somebody uses the microphone again after the pause.
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 700).Action);
        Assert.False(_policy.WantsFrequentChecks);
    }

    [Fact]
    public void AMicrophoneTakenDuringTheBackOffWaitsForItsRelease()
    {
        Step(InUse("Discord"));
        Release();
        Restored(succeeded: false);

        Step(InUse("Discord"), seconds: 20);
        Assert.Equal(AutoStereoAction.None, Step(InUse("Discord"), seconds: 20).Action);

        // Released after the back-off: the usual grace period applies.
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
    }

    [Fact]
    public void ARestoreThatCannotWorkIsNotRetriedUntilTheNextUse()
    {
        Step(InUse("Discord"));
        Release();
        _policy.RestoreStarted(_now);
        _policy.RestoreFinished(_now, succeeded: false, canRetry: false);

        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 120).Action);

        Step(InUse("Discord"), seconds: 1);
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
    }

    [Fact]
    public void AHeadsetThatGoesAwayAfterAFailedRestoreIsNotRetried()
    {
        Step(InUse("Discord"));
        Release();
        Restored(succeeded: false);

        Step(NoMicrophone(), seconds: 5);

        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 60).Action);
    }

    [Fact]
    public void ResetClearsAPause()
    {
        for (var i = 0; i < 3; i++)
        {
            Step(InUse("Discord"), seconds: 2);
            Release();
            Restored();
            Step(InUse("Discord"), seconds: 2);
        }

        _policy.Reset();

        Assert.False(_policy.IsPaused(_now));
        Step(InUse("Discord"), seconds: 1);
        Assert.Equal(AutoStereoAction.Restore, Release().Action);
    }

    [Fact]
    public void ARecordingSeenOnlyThroughAnEventStartsTheGracePeriod()
    {
        Assert.Equal(AutoStereoAction.None, _policy.Observe(_now, Idle(), hardModeActive: false, usedSinceLastCheck: true).Action);
        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 3).Action);
        Assert.Equal(AutoStereoAction.Restore, Step(Idle(), seconds: 1).Action);
    }

    [Fact]
    public void ARecordingEventWithoutAHeadsetMicrophoneIsIgnored()
    {
        _policy.Observe(_now, NoMicrophone(), hardModeActive: false, usedSinceLastCheck: true);
        _policy.Observe(_now, null, hardModeActive: false, usedSinceLastCheck: true);

        Assert.Equal(AutoStereoAction.None, Step(Idle(), seconds: 10).Action);
    }

    [Fact]
    public void FrequentChecksAreWantedOnlyBetweenAMicrophoneUseAndTheRestore()
    {
        Assert.False(_policy.WantsFrequentChecks);

        Step(InUse("Discord"));
        Assert.True(_policy.WantsFrequentChecks);

        Assert.Equal(AutoStereoAction.Restore, Release().Action);
        _policy.RestoreStarted(_now);
        Assert.False(_policy.WantsFrequentChecks);

        _policy.RestoreFinished(_now, succeeded: true);
        Assert.False(_policy.WantsFrequentChecks);
    }

    private AutoStereoDecision Step(MicrophoneDiagnosis? microphone, double seconds = 0, bool hardMode = false)
    {
        _now += TimeSpan.FromSeconds(seconds);
        return _policy.Observe(_now, microphone, hardMode);
    }

    /// <summary>The first free check starts the grace period; the next one, 4 s later, ends it.</summary>
    private AutoStereoDecision Release()
    {
        Assert.NotEqual(AutoStereoAction.Restore, Step(Idle(), seconds: 1).Action);
        return Step(Idle(), seconds: 4);
    }

    private void Restored(bool succeeded = true)
    {
        _policy.RestoreStarted(_now);
        _now += TimeSpan.FromSeconds(1);
        _policy.RestoreFinished(_now, succeeded);
    }

    private static MicrophoneDiagnosis InUse(string app)
        => new(MicrophoneVerdict.InUse, [Headset], [new MicrophoneApp(app, null, [42], [Headset.Name])], [], null);

    private static MicrophoneDiagnosis Idle()
        => new(MicrophoneVerdict.Idle, [Headset], [], [], null);

    private static MicrophoneDiagnosis NoMicrophone()
        => new(MicrophoneVerdict.NoBluetoothMicrophone, [], [], [], null);
}
