using StereoKeeper.App;
using StereoKeeper.Core;
using StereoKeeper.Gui;
using StereoKeeper.Gui.Controls;
using StereoKeeper.Gui.Model;
using StereoKeeper.Gui.Services;
using StereoKeeper.Gui.ViewModels;
using Xunit;
using static StereoKeeper.Tests.Gui.Fixtures;

namespace StereoKeeper.Tests.Gui;

[Collection(PanelTests.Name)]
public sealed class AutoStereoPanelTests
{
    private static (PanelHarness Harness, FakeAutoStereo Auto) Harness(bool? setting = true)
    {
        var auto = new FakeAutoStereo();
        var harness = new PanelHarness { Auto = auto };
        harness.Settings.Save(new GuiSettings { AutoStereo = setting });
        return (harness, auto);
    }

    [Fact]
    public Task WithoutAChoiceTheSwitchStartsOn() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness(setting: null);
        var panel = harness.Create(Stereo());

        Assert.True(auto.Enabled);
        Assert.True(panel.HasAutoSwitch);
        Assert.True(panel.AutoSwitchOn);
        Assert.StartsWith("On. Stereo comes back on its own", panel.AutoCaption, StringComparison.Ordinal);
    });

    [Fact]
    public Task TheSwitchIsSavedAndTurnsTheModeOff() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        var panel = harness.Create(Stereo());

        panel.ToggleAutoCommand.Execute(null);

        Assert.False(auto.Enabled);
        Assert.False(harness.Settings.Stored.AutoStereo);
        Assert.Equal("Off. You’ll need to press “Restore stereo” each time.", panel.AutoCaption);
    });

    [Fact]
    public Task AlwaysStereoMakesTheSwitchPointless() => Ui.RunAsync(() =>
    {
        var (harness, _) = Harness();
        var panel = harness.Create(Hard());

        Assert.False(panel.AutoSwitchEnabled);
        Assert.Equal("Not needed while “Always stereo” is on", panel.AutoCaption);
    });

    [Fact]
    public Task WhileAnAppRecordsThereIsNothingToPress() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        auto.Enabled = true;
        auto.Set(new AutoStereoSnapshot(AutoStereoState.Waiting, ["Discord"]));
        var panel = harness.Create(CallMode("Discord"));

        Assert.Equal("Headphones in call mode", panel.Title);
        Assert.Equal("Discord is using your headphone mic, so sound is mono and muffled. Stereo will come back when it’s done.", panel.Description);
        Assert.False(panel.HasPrimary);
        Assert.Equal("Waiting for Discord to stop using the mic", panel.AutoCaption);
        Assert.Equal("Want stereo during calls too? Pick a different mic in Discord.", panel.MicDescription);
    });

    [Fact]
    public Task AfterTheMicIsReleasedACountdownIsShown() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        auto.Enabled = true;
        auto.Set(new AutoStereoSnapshot(AutoStereoState.Countdown, ["Discord"], Until: DateTime.UtcNow.AddSeconds(2.5)));
        var panel = harness.Create(Stereo());

        Assert.Equal("Mic is free", panel.Title);
        Assert.Equal("3 s", panel.CenterText);
        Assert.Equal("Restoring stereo in 3 s, unless the mic is needed again.", panel.Description);
        Assert.False(panel.HasPrimary);
        Assert.True(panel.NeedsTicking);
    });

    [Fact]
    public Task AnAutomaticRestoreShowsItsSteps() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        auto.Enabled = true;
        auto.Set(new AutoStereoSnapshot(AutoStereoState.Restoring, [], Since: DateTime.UtcNow));
        var panel = harness.Create(Stereo());

        Assert.Equal("Restoring stereo", panel.Title);
        Assert.Equal(ContextKind.Steps, panel.Context);
        Assert.Equal(3, panel.Steps.Count);
        Assert.Equal("Leaving call mode", panel.Steps[0].Title);
        Assert.False(panel.HardSwitchEnabled);
    });

    [Fact]
    public Task TheHeadphonesKeepTheirNameWhileTheyReconnect() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        var panel = harness.Create(Stereo());
        var name = panel.DeviceTitle;

        // The restore drops the call mode for a moment, and a check sees no headphones.
        auto.Set(new AutoStereoSnapshot(AutoStereoState.Restoring, [], Since: DateTime.UtcNow));
        panel.ApplyStatus(Empty());

        Assert.True(panel.HasDevice);
        Assert.Equal(name, panel.DeviceTitle);

        auto.Set(new AutoStereoSnapshot(AutoStereoState.Idle, []));

        Assert.False(panel.HasDevice);
    });

    [Fact]
    public Task AnAppThatKeepsTakingTheMicIsNamed() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        auto.Enabled = true;
        auto.Set(new AutoStereoSnapshot(
            AutoStereoState.Paused, ["Cortana"], Until: DateTime.UtcNow.AddMinutes(10),
            PauseReason: AutoStereoPauseReason.MicrophoneTakenAgain));
        var panel = harness.Create(CallMode("Cortana"));

        Assert.StartsWith("Cortana grabs the mic right after every restore", panel.Description, StringComparison.Ordinal);
        Assert.Equal("Close Cortana or pick a different mic in it.", panel.Notice);
        Assert.Equal("Restore stereo", panel.PrimaryText);
        Assert.False(panel.PrimaryShowsShield);
    });

    [Fact]
    public Task RepeatedFailuresOfferTheRestartWithPermission() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        auto.Enabled = true;
        auto.Set(new AutoStereoSnapshot(
            AutoStereoState.Paused, [], Until: DateTime.UtcNow.AddMinutes(10),
            PauseReason: AutoStereoPauseReason.RestoreFailing, LastError: "The driver did not answer."));
        var panel = harness.Create(Stereo());

        Assert.Equal("Couldn’t restore stereo", panel.Title);
        Assert.Same(Icons.Pause, panel.RingIcon);
        Assert.Equal("Restart headphone audio", panel.PrimaryText);
        Assert.True(panel.PrimaryShowsShield);
        Assert.Equal(ContextKind.Info, panel.Context);
        Assert.True(panel.CanCopyReport);
    });

    [Fact]
    public Task AMissingMicSendsTheUserToBluetoothSettings() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        auto.Enabled = true;
        auto.Set(new AutoStereoSnapshot(AutoStereoState.NeedsReconnecting, []));
        var panel = harness.Create(Stereo());

        Assert.Equal("Headphone mic didn’t come back", panel.Title);
        Assert.Equal("Open Bluetooth settings", panel.PrimaryText);

        panel.PrimaryCommand.Execute(null);

        Assert.Equal(1, harness.Shell.BluetoothSettingsOpened);
    });

    [Fact]
    public Task RestoreStereoNeedsNoPermissionWhenTheHeadphonesAllowIt() => Ui.RunAsync(async () =>
    {
        var (harness, auto) = Harness(setting: false);
        var panel = harness.Create(CallMode("Discord"));

        Assert.Equal("Restore stereo", panel.PrimaryText);
        Assert.False(panel.PrimaryShowsShield);

        panel.PrimaryCommand.Execute(null);
        await Task.Yield();

        Assert.Equal(1, auto.RestoreCalls);
        Assert.Empty(harness.Runner.Calls);

        // Discord let go of the microphone, so stereo stays.
        panel.ApplyStatus(Stereo());
        Assert.Equal(FlyoutMode.Done, panel.Mode);
        Assert.Equal("Stereo restored", panel.Title);
        Assert.Equal("No Windows settings were changed, so there’s nothing to undo. Your mic still works.", panel.Description);
    });

    [Fact]
    public Task UnsupportedHeadphonesFallBackToTheRestart() => Ui.RunAsync(async () =>
    {
        var (harness, auto) = Harness(setting: false);
        auto.NextResult = HandsFreeReconnectStatus.NotSupported;
        var panel = harness.Create(CallMode("Discord"));

        panel.PrimaryCommand.Execute(null);
        await Task.Yield();

        Assert.Equal(1, auto.RestoreCalls);
        Assert.Equal([OperationKind.Soft], harness.Runner.Calls);
    });

    [Fact]
    public Task KnownUnsupportedHeadphonesAskForPermissionRightAway() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness(setting: false);
        auto.KnownUnsupported = true;
        var panel = harness.Create(CallMode("Discord"));

        Assert.True(panel.PrimaryShowsShield);
    });

    [Fact]
    public Task AFailedQuickRestoreOffersTheRestart() => Ui.RunAsync(async () =>
    {
        var (harness, auto) = Harness(setting: false);
        auto.NextResult = HandsFreeReconnectStatus.Failed;
        var panel = harness.Create(CallMode("Discord"));

        panel.PrimaryCommand.Execute(null);
        await Task.Yield();

        Assert.Equal(FlyoutMode.Failed, panel.Mode);
        Assert.Equal("Restart headphone audio", panel.PrimaryText);
        Assert.True(panel.PrimaryShowsShield);
    });

    [Fact]
    public Task CallModeIsNotAnnouncedWhileStereoComesBackByItself() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        var panel = harness.Create(Stereo());
        var notifications = new List<(string Title, string Body)>();
        panel.NotificationRequested += (_, notification) => notifications.Add(notification);

        auto.Set(new AutoStereoSnapshot(AutoStereoState.Waiting, ["Discord"]));
        panel.ApplyStatus(CallMode("Discord"));

        Assert.DoesNotContain(notifications, notification => notification.Title == "Switched to mono");
        Assert.False(panel.NotifyCallAvailable);
        Assert.Equal("Not needed while stereo is restored automatically", panel.NotifyCallCaption);
    });

    [Fact]
    public Task ProblemsAreAlwaysAnnouncedAndRestoresOnlyWhenAsked() => Ui.RunAsync(() =>
    {
        var (harness, auto) = Harness();
        var panel = harness.Create(Stereo());
        var notifications = new List<(string Title, string Body)>();
        panel.NotificationRequested += (_, notification) => notifications.Add(notification);

        auto.RaiseRestored();
        auto.RaisePaused(new AutoStereoDecision(AutoStereoAction.Paused, AutoStereoPauseReason.MicrophoneTakenAgain, ["Cortana"]));
        auto.RaiseNeedsReconnecting();
        auto.RaiseUnsupported();

        Assert.Equal(
            ["Automatic restore paused", "Headphone mic didn’t come back", "Automatic restore not supported"],
            notifications.Select(notification => notification.Title));

        panel.NotifyStereoRestored = true;
        auto.RaiseRestored();

        Assert.Equal("Stereo restored", notifications[^1].Title);
        Assert.True(harness.Settings.Stored.NotifyStereoRestored);
    });
}
