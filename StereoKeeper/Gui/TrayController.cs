using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using StereoKeeper.App;
using StereoKeeper.Core;
using StereoKeeper.Gui.Model;
using StereoKeeper.Gui.Services;
using StereoKeeper.Gui.Tray;
using StereoKeeper.Gui.ViewModels;
using StereoKeeper.Localization;
using StereoKeeper.Windows;

namespace StereoKeeper.Gui;

/// <summary>Wires the tray icon, the panel, the status monitor and the single-instance signal together.</summary>
public sealed class TrayController : IShell, IDisposable
{
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(350);

    internal const int MenuOpen = 1;
    internal const int MenuFix = 2;
    internal const int MenuAuto = 3;
    internal const int MenuHard = 4;
    internal const int MenuSettings = 5;
    internal const int MenuHelp = 6;
    internal const int MenuExit = 7;

    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;
    private readonly FlyoutViewModel _viewModel;
    private readonly FlyoutWindow _window;
    private readonly NotifyIcon _icon;
    private readonly StatusMonitor _monitor;
    private readonly AutoStereoController _autoStereo;
    private readonly WindowsMicrophoneActivity _microphoneActivity;
    private readonly DispatcherTimer _ticker;
    private bool _disposed;

    public TrayController(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        _lifetime = lifetime;

        var executablePath = Environment.ProcessPath ?? AppInfo.AppName + ".exe";
        var engine = new ToggleEngine();
        IOperationRunner runner = AdminHelper.IsAdministrator()
            ? new InProcessOperationRunner(engine)
            : new ElevatedOperationRunner(executablePath);

        var autostart = CreateAutostart(executablePath);

        // The controller asks the panel whether it is busy, and the panel shows the controller.
        FlyoutViewModel? panel = null;
        _microphoneActivity = new WindowsMicrophoneActivity();
        _autoStereo = new AutoStereoController(
            new HandsFreeReconnector(new WindowsHandsFreeLinks()),
            _microphoneActivity,
            () => panel?.IsBusy == true);
        _viewModel = panel = new FlyoutViewModel(
            runner, autostart, new FileGuiSettingsStore(), this, new EngineDiagnosticsSource(engine), _autoStereo);
        _monitor = new StatusMonitor(new EngineStatusSource(engine), OnStatus)
        {
            WantsFrequentChecks = () => _autoStereo.WantsFrequentChecks
        };
        _autoStereo.RestoreFinished += (_, _) => _monitor.RefreshNow();

        // A recording that starts or stops is checked at once instead of at the next interval.
        _microphoneActivity.Changed += (_, _) => _monitor.RefreshNow();
        _window = new FlyoutWindow { DataContext = _viewModel };
        _window.PanelHidden += (_, _) =>
        {
            _monitor.PanelVisible = false;
            _viewModel.OnHidden();
        };

        _icon = new NotifyIcon();
        _icon.Activated += (_, anchor) => TogglePanel(anchor);
        _icon.ContextMenuRequested += (_, point) => ShowMenu(point);
        _icon.BalloonClicked += (_, _) => ShowPanel();
        _icon.ThemeChanged += (_, _) => UpdateIcon(_viewModel.TrayState);
        _icon.SetBalloonIcon(TrayIconRenderer.RenderNotificationPng(64), 64);

        _viewModel.TrayStateChanged += (_, state) => UpdateIcon(state);
        _viewModel.NotificationRequested += (_, notification) =>
        {
            if (!_window.IsShown)
                _icon.ShowNotification(notification.Title, notification.Body);
        };

        _ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => _viewModel.Tick());
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FlyoutViewModel.Mode) or nameof(FlyoutViewModel.NeedsTicking) or "")
                _ticker.IsEnabled = _viewModel.NeedsTicking;
        };

        _viewModel.StatusRefreshRequested += (_, _) => _monitor.RefreshNow();

        UpdateIcon(_viewModel.TrayState);
    }

    private void OnStatus(LiveStatus status)
    {
        // The automatic restore goes first, so the panel shows what it decided about this status.
        try
        {
            _autoStereo.OnStatus(status);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            CrashLog.Write("Auto stereo: handling a status update failed", exception);
        }

        _viewModel.ApplyStatus(status);
    }

    public void Start(bool showPanel, SingleInstance? instance)
    {
        _monitor.Start();
        instance?.Listen(() => Dispatcher.UIThread.Post(() => ShowPanel()));

        if (showPanel)
            ShowPanel();
    }

    public void ShowPanel(FlyoutPage page = FlyoutPage.Main)
    {
        // A second launch may still be signalled while the app is exiting.
        if (_disposed)
            return;

        if (page != FlyoutPage.Main)
            _viewModel.Page = page;

        _window.ShowPanel(_icon.GetIconRect());
        _monitor.PanelVisible = true;
        _monitor.RefreshNow();
    }

    private void TogglePanel(PixelRect? anchor)
    {
        if (_window.IsShown)
        {
            _window.HideAnimated();
            return;
        }

        // Clicking the icon while the panel is open first deactivates (hides) it; don't reopen.
        if (DateTime.UtcNow - _window.LastHiddenUtc < ReopenGuard)
            return;

        _window.ShowPanel(anchor);
        _monitor.PanelVisible = true;
        _monitor.RefreshNow();
    }

    internal static List<TrayMenuItem> BuildMenuItems(FlyoutViewModel viewModel)
    {
        var items = new List<TrayMenuItem>
        {
            new(MenuOpen, Text.Get("gui.tray.open"), IsDefault: true),
            TrayMenuItem.Separator,
            new(MenuFix, Text.Get("gui.action.fix"), Enabled: viewModel.SoftResetCommand.CanExecute(null))
        };

        if (viewModel.HasAutoSwitch)
        {
            items.Add(new TrayMenuItem(
                MenuAuto,
                Text.Get("gui.autoCard.title"),
                Enabled: viewModel.ToggleAutoCommand.CanExecute(null),
                Checked: viewModel.AutoSwitchOn));
        }

        items.Add(new TrayMenuItem(
            MenuHard,
            Text.Get("gui.hardCard.title"),
            Enabled: !viewModel.IsBusy && viewModel.HardSwitchEnabled,
            Checked: viewModel.Status.HardModeActive));
        items.Add(TrayMenuItem.Separator);
        items.Add(new TrayMenuItem(MenuSettings, Text.Get("gui.settings")));
        items.Add(new TrayMenuItem(MenuHelp, Text.Get("gui.help")));
        items.Add(TrayMenuItem.Separator);
        items.Add(new TrayMenuItem(MenuExit, Text.Get("gui.tray.exit")));
        return items;
    }

    private void ShowMenu(PixelPoint point)
    {
        var items = BuildMenuItems(_viewModel);

        switch (_icon.ShowMenu(items, point))
        {
            case MenuOpen:
                ShowPanel();
                break;
            case MenuFix:
                ShowPanel();
                _viewModel.SoftResetCommand.Execute(null);
                break;
            case MenuAuto:
                _viewModel.ToggleAutoCommand.Execute(null);
                break;
            case MenuHard:
                ShowPanel();
                _viewModel.ToggleHardCommand.Execute(null);
                break;
            case MenuSettings:
                ShowPanel(FlyoutPage.Settings);
                break;
            case MenuHelp:
                _viewModel.ShowHelpCommand.Execute(null);
                ShowPanel();
                break;
            case MenuExit:
                Quit();
                break;
        }
    }

    /// <summary>The Store build starts through its package's startup task, the portable exe through the Run key.</summary>
    private static IAutostart CreateAutostart(string executablePath)
    {
        if (PackageIdentity.IsPackaged)
            return new StartupTaskAutostart();

        var registry = new RegistryAutostart(executablePath);
        registry.RefreshPath();
        return registry;
    }

    private void UpdateIcon(TrayState state)
    {
        if (_disposed)
            return;

        try
        {
            var size = TrayIconRenderer.SmallIconSize;
            Color? dot = state.Dot is { } tone ? Palette.ToneColor(tone) : null;
            _icon.Update(TrayIconRenderer.RenderPng(size, dot), size, state.Tooltip);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Keep the previous icon; the next status change tries again.
            CrashLog.Write("Updating the tray icon failed", exception);
        }
    }

    // ----- IShell -----

    public void OpenUrl(string url) => ShellCommands.OpenUrl(url);

    public void OpenBluetoothSettings()
    {
        _window.HideAnimated();
        ShellCommands.OpenBluetoothSettings();
    }

    public void OpenSoundRecordingSettings()
    {
        _window.HideAnimated();
        ShellCommands.OpenSoundRecordingSettings();
    }

    public async Task CopyTextAsync(string text)
    {
        if (_window.Clipboard is not { } clipboard)
            return;

        // Another app may hold the clipboard open for a moment; try a few times.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await clipboard.SetTextAsync(text);
                return;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException && attempt < 3)
            {
                await Task.Delay(120);
            }
        }
    }

    public void Quit()
    {
        Dispose();
        _lifetime.Shutdown();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _ticker.Stop();
        _monitor.Dispose();
        _microphoneActivity.Dispose();
        _icon.Dispose();
        _window.Close();
    }
}
