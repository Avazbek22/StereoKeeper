using StereoKeeper.App;
using StereoKeeper.Core;
using StereoKeeper.Gui;
using StereoKeeper.Gui.Controls;
using StereoKeeper.Gui.Model;
using StereoKeeper.Gui.Services;
using StereoKeeper.Gui.ViewModels;
using StereoKeeper.Localization;
using Xunit;
using static StereoKeeper.Tests.Gui.Fixtures;

namespace StereoKeeper.Tests.Gui;

[Collection(PanelTests.Name)]
public sealed class FlyoutViewModelTests
{
    private const string HandsFree = "Bluetooth Hands-Free Service (HFP)";

    [Fact]
    public Task StartsWithAQuietLoadingState() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create();

        Assert.Equal(FlyoutMode.Live, panel.Mode);
        Assert.Equal("Checking your headphones…", panel.Title);
        Assert.False(panel.HasPrimary);
        Assert.False(panel.HardSwitchEnabled);
        Assert.Equal("StereoKeeper — checking…", panel.TrayState.Tooltip);
    });

    [Fact]
    public Task NoHeadsetWaitsAndStillOffersARestart() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create(Empty());

        Assert.False(panel.HasDevice);
        Assert.Equal("No headphones connected", panel.Title);
        Assert.True(panel.HasRingIcon);
        Assert.Empty(panel.CenterText);
        Assert.Equal("Restart headphone audio", panel.PrimaryText);
        Assert.False(panel.PrimaryIsMain);
        Assert.Equal(ContextKind.MicNone, panel.Context);
        Assert.Equal("Connect your headphones to see which apps are using their mic.", panel.MicDescription);
        Assert.Null(panel.TrayState.Dot);
    });

    [Fact]
    public Task StereoShowsTheHeadsetAndAFreeMicrophone() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create(Stereo());

        Assert.Equal(HeadsetName, panel.DeviceTitle);
        Assert.Equal("Stereo", panel.ChipText);
        Assert.Equal("Sound is good", panel.Title);
        Assert.Equal(ContextKind.MicFree, panel.Context);
        Assert.True(panel.ShowDefaultMicrophone);
        Assert.Equal(Tone.Green, panel.TrayState.Dot);
        Assert.True(panel.HasRingIcon);
        Assert.Empty(panel.CenterText);
        Assert.False(panel.HardSwitchOn);
        Assert.StartsWith("Off. Windows is set up exactly as it would be without StereoKeeper.", panel.HardCaption, StringComparison.Ordinal);
    });

    [Fact]
    public Task CallModeNamesTheAppsAndMakesTheFixTheMainAction() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create(CallMode("Discord", "Google Chrome"));

        Assert.Equal("Mono", panel.ChipText);
        Assert.Equal("Headphones in call mode", panel.Title);
        Assert.Equal("Discord and Google Chrome are using your headphone mic, so sound is mono and muffled.", panel.Description);
        Assert.Equal("Close Discord and Google Chrome or pick a different mic in them, or sound will switch back to mono.", panel.MicDescription);
        Assert.Equal("Restore stereo", panel.PrimaryText);
        Assert.True(panel.PrimaryIsMain);
        Assert.True(panel.PrimaryShowsShield);
        Assert.Equal(ContextKind.MicBusy, panel.Context);
        Assert.Equal(["Discord", "Google Chrome"], panel.MicApps.Select(app => app.Name));
        Assert.Equal(["D", "G"], panel.MicApps.Select(app => app.Initial));
        Assert.Equal(Tone.Red, panel.TrayState.Dot);
    });

    [Theory]
    [InlineData(AppLanguage.English, "Discord is using", "Discord, Google Chrome and Zoom are using")]
    [InlineData(AppLanguage.Russian, "Discord использует", "Discord, Google Chrome и Zoom используют")]
    public Task VerbAgreesWithTheNumberOfApps(AppLanguage language, string one, string many) => Ui.RunAsync(() =>
    {
        Text.SetLanguage(language);
        try
        {
            var single = new PanelHarness().Create(CallMode("Discord"));
            var several = new PanelHarness().Create(CallMode("Discord", "Google Chrome", "Zoom"));

            Assert.Contains(one, single.Description, StringComparison.Ordinal);
            Assert.Contains(many, several.Description, StringComparison.Ordinal);
        }
        finally
        {
            Text.SetLanguage(AppLanguage.English);
        }
    });

    [Fact]
    public Task HardModeHasNoFixButtonAndShowsTheMicrophoneAsOff() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create(Hard());

        Assert.True(panel.HardSwitchOn);
        Assert.True(panel.HardSwitchEnabled);
        Assert.False(panel.HasPrimary);
        Assert.Equal(ContextKind.MicOff, panel.Context);
        Assert.Equal("off", panel.MicStatusText);
        Assert.StartsWith("On. Your headphone mic is disabled.", panel.HardCaption, StringComparison.Ordinal);
    });

    [Fact]
    public Task HungSoundIsExplainedAndFixable() => Ui.RunAsync(() =>
    {
        var services = new List<ServiceSnapshot> { Service("BthHFSrv"), Service("BTAGService", ServiceRunState.StopPending) };
        var panel = new PanelHarness().Create(LiveStatus.Evaluate(services, IdleHeadset(), new HashSet<string> { "BTAGService" }));

        Assert.Equal("Headphone audio is stuck", panel.Title);
        Assert.Equal("Windows stopped responding while switching headphone modes. The button below safely restarts everything.", panel.Description);
        Assert.True(panel.PrimaryIsMain);
        Assert.Equal(Tone.Amber, panel.TrayState.Dot);
    });

    [Fact]
    public Task MissingServicesDisableEveryAction() => Ui.RunAsync(() =>
    {
        var services = new List<ServiceSnapshot> { Service("BthHFSrv", exists: false), Service("BTAGService", exists: false) };
        var panel = new PanelHarness().Create(LiveStatus.Evaluate(services, NoHeadset()));

        Assert.False(panel.HasPrimary);
        Assert.False(panel.HardSwitchEnabled);
        Assert.False(panel.SoftResetCommand.CanExecute(null));
    });

    [Fact]
    public Task WaitingForUacKeepsThePanelBusyAndShowsThePlan() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Runner.PassesUac = false;
        harness.Runner.HoldUntilReleased = true;
        var panel = harness.Create(CallMode("Discord"));

        var run = panel.RunAsync(OperationKind.Soft);

        Assert.Equal(FlyoutMode.AwaitingPermission, panel.Mode);
        Assert.True(panel.IsBusy);
        Assert.True(panel.HasRingIcon);
        Assert.Empty(panel.CenterText);
        Assert.Equal("Click Yes in the Windows prompt.", panel.Description);
        Assert.Equal(ContextKind.Steps, panel.Context);
        Assert.Equal(5, panel.Steps.Count);
        Assert.All(panel.Steps, step => Assert.True(step.IsPending));
        Assert.False(panel.HardSwitchEnabled);
        Assert.False(panel.SoftResetCommand.CanExecute(null));
        Assert.Equal("StereoKeeper — working…", panel.TrayState.Tooltip);

        harness.Runner.Outcome = OperationOutcome.Cancelled;
        harness.Runner.Release();
        await run;
    });

    [Fact]
    public Task DecliningUacGoesBackToTheLiveStatusWithANotice() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Runner.PassesUac = false;
        harness.Runner.Outcome = OperationOutcome.Cancelled;
        var panel = harness.Create(CallMode("Discord"));

        await panel.RunAsync(OperationKind.Soft);

        Assert.Equal(FlyoutMode.Live, panel.Mode);
        Assert.Equal("Headphones in call mode", panel.Title);
        Assert.True(panel.HasNotice);
        Assert.Equal("Canceled: you chose No in the Windows prompt. Nothing was changed.", panel.Notice);
    });

    [Fact]
    public Task ProgressDrivesTheChecklistTheRingAndTheDescription() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Runner.HoldUntilReleased = true;
        harness.Runner.Events.Add(new OperationEvent(OperationEventKind.Step, "", Step: OperationStep.Stopping, Service: HandsFree));
        harness.Runner.Events.Add(new OperationEvent(
            OperationEventKind.Waiting, "", TimeSpan.FromSeconds(2), OperationStep.WaitingStop, HandsFree));
        var panel = harness.Create(CallMode("Discord"));

        var run = panel.RunAsync(OperationKind.Soft);
        await Task.Yield();

        Assert.Equal(FlyoutMode.Working, panel.Mode);
        Assert.True(panel.Steps[0].IsActive);
        Assert.Equal("Waiting for Windows · 2 s", panel.Description);
        Assert.False(panel.HasRingIcon);
        Assert.Matches(@"^\d+ s$", panel.CenterText);
        Assert.InRange(panel.RingValue, 0, 0.2);

        harness.Runner.Release();
        await run;

        Assert.Equal(FlyoutMode.Done, panel.Mode);
        Assert.All(panel.Steps, step => Assert.True(step.IsDone));
    });

    [Fact]
    public Task SuccessfulFixShowsDoneUntilClosed() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        var panel = harness.Create(CallMode("Discord"));
        var refreshRequests = 0;
        panel.StatusRefreshRequested += (_, _) => refreshRequests++;

        await panel.RunAsync(OperationKind.Soft);
        panel.ApplyStatus(Stereo());

        Assert.Equal(FlyoutMode.Done, panel.Mode);
        Assert.Equal("Stereo restored", panel.Title);
        Assert.Equal("This was a one-time restart. No Windows settings were changed, so there’s nothing to undo.", panel.Description);
        Assert.Equal("Close", panel.PrimaryText);
        Assert.Equal(1, refreshRequests);

        panel.PrimaryCommand.Execute(null);

        Assert.Equal(FlyoutMode.Live, panel.Mode);
        Assert.Equal("Sound is good", panel.Title);
    });

    [Fact]
    public Task FixThatCannotWinAgainstARecordingAppSaysSo() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        var panel = harness.Create(CallMode("Discord"));

        await panel.RunAsync(OperationKind.Soft);

        Assert.Equal(FlyoutMode.Done, panel.Mode);
        Assert.Equal("Still mono", panel.Title);
        Assert.Same(Icons.Mic, panel.RingIcon);
        Assert.Contains("Discord is still using your headphone mic", panel.Description, StringComparison.Ordinal);
    });

    [Fact]
    public Task HidingThePanelDismissesAFinishedResult() => Ui.RunAsync(async () =>
    {
        var panel = new PanelHarness().Create(Stereo());
        await panel.RunAsync(OperationKind.Soft);

        panel.OnHidden();

        Assert.Equal(FlyoutMode.Live, panel.Mode);
    });

    [Fact]
    public Task RebootRequiredExplainsWhyAndOffersTheReport() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Runner.Outcome = OperationOutcome.Completed(Report(
            true,
            rebootRequired: true,
            "[OK] Startup type set to Disabled.",
            "[WARN] Bluetooth Audio Gateway (HFP) is still running.",
            "[WARN] Restart Windows to finish."));
        var panel = harness.Create(Stereo());

        panel.ToggleHardCommand.Execute(null);
        await Task.Yield();
        await Task.Yield();

        Assert.Equal([OperationKind.Hard], harness.Runner.Calls);
        Assert.Equal(FlyoutMode.RebootRequired, panel.Mode);
        Assert.Equal("Restart required", panel.Title);
        Assert.Equal("Call mode is already blocked. Restart your PC to finish turning on “Always stereo”.", panel.Description);
        Assert.Equal(ContextKind.Info, panel.Context);
        Assert.Equal(["Bluetooth Audio Gateway (HFP) is still running.", "Restart Windows to finish."], panel.InfoLines);
        Assert.True(panel.CanCopyReport);
        Assert.Equal(Tone.Amber, panel.TrayState.Dot);
    });

    [Fact]
    public Task FailedOperationShowsTheErrorsAndCopiesTheFullReport() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Runner.Outcome = OperationOutcome.Completed(Report(false, false, "[ERROR] BthHFSrv did not stop within 60 s."));
        var panel = harness.Create(CallMode("Discord"));

        await panel.RunAsync(OperationKind.Soft);

        Assert.Equal(FlyoutMode.Failed, panel.Mode);
        Assert.Equal("Couldn’t restore stereo", panel.Title);
        Assert.Equal(["BthHFSrv did not stop within 60 s."], panel.InfoLines);
        Assert.Equal("Copy report", panel.CopyReportText);

        panel.CopyReportCommand.Execute(null);
        await Task.Yield();

        Assert.Contains("BthHFSrv did not stop within 60 s.", harness.Shell.Clipboard, StringComparison.Ordinal);
        Assert.Equal("Copied", panel.CopyReportText);
    });

    [Fact]
    public Task WorkerThatCouldNotStartIsAFailureWithItsMessage() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Runner.PassesUac = false;
        harness.Runner.Outcome = OperationOutcome.Failed("The file is not a valid application.");
        var panel = harness.Create(Hard());

        await panel.RunAsync(OperationKind.Restore);

        Assert.Equal(FlyoutMode.Failed, panel.Mode);
        Assert.Equal("Couldn’t undo changes", panel.Title);
        Assert.Equal(["The file is not a valid application."], panel.InfoLines);
    });

    [Fact]
    public Task RunnerExceptionIsShownInsteadOfCrashing() => Ui.RunAsync(async () =>
    {
        var panel = new FlyoutViewModel(new ThrowingRunner(), new FakeAutostart(), new MemorySettingsStore(), new FakeShell());
        panel.ApplyStatus(Stereo());

        await panel.RunAsync(OperationKind.Soft);

        Assert.Equal(FlyoutMode.Failed, panel.Mode);
        Assert.Equal(["pipe broke"], panel.InfoLines);
    });

    [Fact]
    public Task HardSwitchTurnsHardModeOffWhenItIsOn() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        var panel = harness.Create(Hard());

        panel.ToggleHardCommand.Execute(null);
        await Task.Yield();
        await Task.Yield();

        Assert.Equal([OperationKind.Restore], harness.Runner.Calls);
        Assert.Equal(FlyoutMode.Done, panel.Mode);
        Assert.Equal("All changes undone", panel.Title);
    });

    [Fact]
    public Task SecondOperationIsIgnoredWhileOneRuns() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Runner.HoldUntilReleased = true;
        var panel = harness.Create(Stereo());

        var first = panel.RunAsync(OperationKind.Soft);
        await panel.RunAsync(OperationKind.Hard);
        harness.Runner.Release();
        await first;

        Assert.Equal([OperationKind.Soft], harness.Runner.Calls);
    });

    [Fact]
    public Task SwitchToCallModeRaisesOneNotificationNamingTheApp() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create(Stereo());
        var notifications = new List<(string Title, string Body)>();
        panel.NotificationRequested += (_, notification) => notifications.Add(notification);

        panel.ApplyStatus(CallMode("Discord"));
        panel.ApplyStatus(CallMode("Discord"));

        var notification = Assert.Single(notifications);
        Assert.Equal("Switched to mono", notification.Title);
        Assert.Equal("Discord is using your headphone mic, so your headphones are in call mode.", notification.Body);
    });

    [Fact]
    public Task AppJoiningAnOngoingCallIsReported() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create(CallMode("Discord"));
        var notifications = new List<(string Title, string Body)>();
        panel.NotificationRequested += (_, notification) => notifications.Add(notification);

        panel.ApplyStatus(CallMode("Discord", "Zoom"));

        var notification = Assert.Single(notifications);
        Assert.Equal("Zoom started recording from your headphone mic.", notification.Body);
    });

    [Fact]
    public Task NotificationsFollowTheSettings() => Ui.RunAsync(() =>
    {
        var harness = new PanelHarness();
        var panel = harness.Create(Stereo());
        var notifications = new List<(string Title, string Body)>();
        panel.NotificationRequested += (_, notification) => notifications.Add(notification);

        panel.NotifyCallMode = false;
        panel.ApplyStatus(CallMode("Discord"));
        panel.NotifyMicrophone = false;
        panel.ApplyStatus(Stereo());
        panel.ApplyStatus(CallMode("Zoom"));

        var notification = Assert.Single(notifications);
        Assert.Equal("Headphone mic in use", notification.Title);
        Assert.False(harness.Settings.Stored.NotifyCallMode);
        Assert.False(harness.Settings.Stored.NotifyMicrophone);
        Assert.Equal(2, harness.Settings.Saves);
    });

    [Fact]
    public Task NoNotificationsWhileAnOperationRuns() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Runner.HoldUntilReleased = true;
        var panel = harness.Create(Stereo());
        var notifications = 0;
        panel.NotificationRequested += (_, _) => notifications++;

        var run = panel.RunAsync(OperationKind.Soft);
        panel.ApplyStatus(CallMode("Discord"));
        harness.Runner.Release();
        await run;

        Assert.Equal(0, notifications);
    });

    [Fact]
    public Task AutostartSwitchShowsWhatTheRegistryReallyHolds() => Ui.RunAsync(() =>
    {
        var harness = new PanelHarness();
        var panel = harness.Create(Stereo());

        panel.AutostartEnabled = true;
        Assert.True(panel.AutostartEnabled);

        harness.Autostart.Blocked = true;
        panel.AutostartEnabled = false;

        Assert.True(panel.AutostartEnabled);
        Assert.Equal([true, false], harness.Autostart.Requests);
    });

    [Fact]
    public Task HelpReturnsToThePageItWasOpenedFrom() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create(Stereo());

        panel.ShowSettingsCommand.Execute(null);
        panel.ShowHelpCommand.Execute(null);
        Assert.True(panel.IsHelpPage);

        panel.BackCommand.Execute(null);
        Assert.True(panel.IsSettingsPage);

        panel.BackCommand.Execute(null);
        Assert.True(panel.IsMainPage);

        panel.ShowHelpCommand.Execute(null);
        panel.BackCommand.Execute(null);
        Assert.True(panel.IsMainPage);
    });

    [Fact]
    public Task ReopenedPanelStartsOnTheMainPage() => Ui.RunAsync(() =>
    {
        var panel = new PanelHarness().Create(Stereo());
        panel.ShowSettingsCommand.Execute(null);

        panel.OnHidden();

        Assert.True(panel.IsMainPage);
    });

    [Fact]
    public Task LinksAndQuitGoThroughTheShell() => Ui.RunAsync(() =>
    {
        var harness = new PanelHarness();
        var panel = harness.Create(CallMode("Discord"));

        panel.OpenSourceCommand.Execute(null);
        panel.OpenSupportCommand.Execute(null);
        panel.OpenSoundSettingsCommand.Execute(null);
        panel.QuitCommand.Execute(null);

        Assert.Equal([FlyoutViewModel.GitHubUrl, AppInfo.SupportUrl], harness.Shell.OpenedUrls);
        Assert.Equal(1, harness.Shell.SoundSettingsOpened);
        Assert.True(harness.Shell.QuitRequested);
    });

    [Fact]
    public Task LanguageSwitchRelabelsThePanelAtOnce() => Ui.RunAsync(() =>
    {
        try
        {
            var panel = new PanelHarness().Create(CallMode("Discord"));
            var languageChanges = 0;
            panel.LanguageChanged += (_, _) => languageChanges++;

            panel.SelectLanguageCommand.Execute(panel.Languages.Single(option => option.Language == AppLanguage.Russian));

            Assert.Equal("Настройки", panel.L.Settings);
            Assert.Equal("Наушники в режиме звонка", panel.Title);
            Assert.Equal("Вернуть стерео", panel.PrimaryText);
            Assert.StartsWith("Выключено: Windows настроена так же, как без StereoKeeper.", panel.HardCaption, StringComparison.Ordinal);
            Assert.Equal("Русский", panel.CurrentLanguageName);
            Assert.True(panel.Languages.Single(option => option.Language == AppLanguage.Russian).IsCurrent);
            Assert.Equal(1, languageChanges);
        }
        finally
        {
            Text.SetLanguage(AppLanguage.English);
        }
    });

    [Fact]
    public Task SettingsCopyTheDiagnosticsForTheDeveloper() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Diagnostics.Report = "StereoKeeper v3.0\nWindows: Windows 11 Pro";
        var panel = harness.Create(Stereo());
        panel.ShowSettingsCommand.Execute(null);

        Assert.True(panel.CanCopyDiagnostics);
        Assert.Equal("Copy diagnostic info", panel.DiagnosticsText);

        await panel.CopyDiagnosticsAsync();

        Assert.Equal("StereoKeeper v3.0\nWindows: Windows 11 Pro", harness.Shell.Clipboard);
        Assert.Equal("Copied. Paste it into your message", panel.DiagnosticsText);
        Assert.True(panel.CopyDiagnosticsCommand.CanExecute(null));

        panel.BackCommand.Execute(null);

        Assert.Equal("Copy diagnostic info", panel.DiagnosticsText);
    });

    [Fact]
    public Task DiagnosticsThatCannotBeCollectedAreNotConfirmed() => Ui.RunAsync(async () =>
    {
        var harness = new PanelHarness();
        harness.Diagnostics.Failure = new IOException("access denied");
        var panel = harness.Create(Stereo());

        await panel.CopyDiagnosticsAsync();

        Assert.Null(harness.Shell.Clipboard);
        Assert.Equal("Copy diagnostic info", panel.DiagnosticsText);
        Assert.True(panel.CopyDiagnosticsCommand.CanExecute(null));
    });

    [Fact]
    public Task WithoutADiagnosticsSourceTheRowIsHidden() => Ui.RunAsync(() =>
    {
        var panel = new FlyoutViewModel(new ThrowingRunner(), new FakeAutostart(), new MemorySettingsStore(), new FakeShell());

        Assert.False(panel.CanCopyDiagnostics);
        Assert.False(panel.CopyDiagnosticsCommand.CanExecute(null));
    });

    private sealed class ThrowingRunner : IOperationRunner
    {
        public Task<OperationOutcome> RunAsync(
            OperationKind operation,
            Action<OperationEvent> onEvent,
            Action? onElevated = null,
            CancellationToken cancellationToken = default)
            => throw new IOException("pipe broke");
    }
}
