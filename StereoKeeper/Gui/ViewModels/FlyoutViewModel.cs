using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Media;
using StereoKeeper.App;
using StereoKeeper.Core;
using StereoKeeper.Gui.Controls;
using StereoKeeper.Gui.Model;
using StereoKeeper.Gui.Services;
using StereoKeeper.Localization;

namespace StereoKeeper.Gui.ViewModels;

public enum FlyoutPage
{
    Main,
    Settings,
    Help
}

/// <summary>What the panel shows on top of the live status.</summary>
public enum FlyoutMode
{
    Live,
    AwaitingPermission,
    Working,
    Done,
    RebootRequired,
    Failed
}

public enum ContextKind
{
    Steps,
    MicFree,
    MicBusy,
    MicOff,
    MicNone,
    MicUnknown,
    Info
}

public sealed record AppItem(string Name)
{
    public string Initial { get; } = string.IsNullOrEmpty(Name)
        ? "?"
        : StringInfo.GetNextTextElement(Name).ToUpper(CultureInfo.CurrentCulture);
}

public sealed record LanguageOption(AppLanguage Language, string NativeName, bool IsCurrent);

/// <summary>Tray icon look: the colour of the status dot and the tooltip text.</summary>
public sealed record TrayState(Tone? Dot, string Tooltip);

public sealed class FlyoutViewModel : ObservableObject
{
    private static readonly TimeSpan NoticeDuration = TimeSpan.FromSeconds(6);

    /// <summary>A setting that does not apply right now.</summary>
    private const double DimmedOpacity = 0.5;

    /// <summary>The same notification is not repeated sooner (an app opening and closing the microphone).</summary>
    private static readonly TimeSpan RepeatNotificationAfter = TimeSpan.FromMinutes(1);

    private readonly IOperationRunner _runner;
    private readonly IAutostart _autostart;
    private readonly IGuiSettingsStore _settingsStore;
    private readonly IShell _shell;
    private readonly IDiagnosticsSource? _diagnostics;
    private readonly IAutoStereo? _auto;
    private readonly IGlobalHotkey? _hotkey;
    private readonly GuiSettings _settings;
    private readonly SynchronizationContext? _ui;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private UiText _text = new();
    private LiveStatus _status = LiveStatus.Loading;
    private FlyoutPage _page;
    private FlyoutPage _helpReturnPage;
    private FlyoutMode _mode;
    private OperationSteps? _steps;

    /// <summary>The running or finished operation is the restore without administrator rights.</summary>
    private bool _quick;
    private QuickRestoreSteps? _quickSteps;
    private QuickRestoreSteps? _autoSteps;
    private string? _stateNotice;

    /// <summary>The headphones' name from the last check that saw them.</summary>
    private string? _lastDeviceName;
    private string? _autoReport;
    private ToggleReport? _report;
    private string? _failure;
    private TimeSpan _operationStart;
    private string? _notice;
    private long _noticeVersion;
    private bool _copied;
    private bool _collectingDiagnostics;
    private bool _diagnosticsCopied;
    private (string Title, string Body, TimeSpan At)? _lastNotification;
    private Func<Task>? _primaryAction;
    private bool _autostartEnabled;
    private IReadOnlyList<LanguageOption> _languages = [];
    private HotkeyBinding? _hotkeyBinding;
    private bool _isRecordingHotkey;
    private bool _hotkeyUnavailable;

    public FlyoutViewModel(
        IOperationRunner runner,
        IAutostart autostart,
        IGuiSettingsStore settingsStore,
        IShell shell,
        IDiagnosticsSource? diagnostics = null,
        IAutoStereo? autoStereo = null,
        IGlobalHotkey? hotkey = null)
    {
        _runner = runner;
        _autostart = autostart;
        _settingsStore = settingsStore;
        _shell = shell;
        _diagnostics = diagnostics;
        _auto = autoStereo;
        _hotkey = hotkey;
        _settings = settingsStore.Load();
        _ui = SynchronizationContext.Current;
        _autostartEnabled = autostart.IsEnabled;
        _languages = BuildLanguages();

        PrimaryCommand = new RelayCommand(() => _ = _primaryAction?.Invoke());
        ToggleHardCommand = new RelayCommand(() => _ = ToggleHardAsync(), () => HardSwitchEnabled);
        ToggleAutoCommand = new RelayCommand(ToggleAuto, () => AutoSwitchEnabled);
        SoftResetCommand = new RelayCommand(
            () => _ = RestoreStereoAsync(),
            () => !IsBusy && !AutoRestoring && (_status.HasServices || CanRestoreQuietly));
        ShowSettingsCommand = new RelayCommand(() => Page = FlyoutPage.Settings);
        ShowHelpCommand = new RelayCommand(() =>
        {
            _helpReturnPage = Page == FlyoutPage.Help ? _helpReturnPage : Page;
            Page = FlyoutPage.Help;
        });
        BackCommand = new RelayCommand(() => Page = Page == FlyoutPage.Help ? _helpReturnPage : FlyoutPage.Main);
        OpenSupportCommand = new RelayCommand(() => _shell.OpenUrl(AppInfo.SupportUrl));
        OpenSourceCommand = new RelayCommand(() => _shell.OpenUrl(GitHubUrl));
        OpenSoundSettingsCommand = new RelayCommand(_shell.OpenSoundRecordingSettings);
        OpenBluetoothSettingsCommand = new RelayCommand(_shell.OpenBluetoothSettings);
        CopyReportCommand = new RelayCommand(() => _ = CopyReportAsync());
        CopyDiagnosticsCommand = new RelayCommand(
            () => _ = CopyDiagnosticsAsync(),
            () => _diagnostics is not null && !_collectingDiagnostics);
        QuitCommand = new RelayCommand(_shell.Quit);
        SelectLanguageCommand = new RelayCommand(parameter =>
        {
            if (parameter is LanguageOption option)
                SetLanguage(option.Language);
        });
        BeginHotkeyCaptureCommand = new RelayCommand(BeginHotkeyCapture, () => _hotkey is not null);
        ClearHotkeyCommand = new RelayCommand(ClearHotkey, () => CanClearHotkey);

        if (_hotkey is not null)
        {
            if (HotkeyBinding.TryParse(_settings.RestoreHotkey, out var savedHotkey))
            {
                _hotkeyBinding = savedHotkey;
                _hotkeyUnavailable = !_hotkey.TryRegister(savedHotkey);
            }

            _hotkey.Pressed += (_, _) => OnHotkeyPressed();
        }

        if (_auto is not null)
        {
            _auto.Enabled = _settings.AutoStereo ?? true;
            _auto.Changed += (_, _) => OnAutoChanged();
            _auto.Restored += (_, _) => OnAutoRestored();
            _auto.Paused += (_, decision) => OnAutoPaused(decision);
            _auto.HeadphonesNeedReconnecting += (_, _) => Notify(
                Text.Get("gui.notify.micMissing.title"), Text.Get("gui.notify.micMissing.body"));
            _auto.Unsupported += (_, _) => Notify(
                Text.Get("gui.notify.unsupported.title"), Text.Get("gui.notify.unsupported.body"));
        }

        Refresh();
    }

    public const string GitHubUrl = "https://github.com/Avazbek22/StereoKeeper";

    /// <summary>Raised on the UI thread when the status warrants a Windows notification.</summary>
    public event EventHandler<(string Title, string Body)>? NotificationRequested;

    /// <summary>Raised on the UI thread whenever the tray icon or its tooltip should change.</summary>
    public event EventHandler<TrayState>? TrayStateChanged;

    /// <summary>Raised after the user picked another language.</summary>
    public event EventHandler? LanguageChanged;

    public RelayCommand PrimaryCommand { get; }
    public RelayCommand ToggleHardCommand { get; }
    public RelayCommand ToggleAutoCommand { get; }
    public RelayCommand SoftResetCommand { get; }
    public RelayCommand ShowSettingsCommand { get; }
    public RelayCommand ShowHelpCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand OpenSupportCommand { get; }
    public RelayCommand OpenSourceCommand { get; }
    public RelayCommand OpenSoundSettingsCommand { get; }
    public RelayCommand OpenBluetoothSettingsCommand { get; }
    public RelayCommand CopyReportCommand { get; }
    public RelayCommand CopyDiagnosticsCommand { get; }
    public RelayCommand QuitCommand { get; }
    public RelayCommand SelectLanguageCommand { get; }
    public RelayCommand BeginHotkeyCaptureCommand { get; }
    public RelayCommand ClearHotkeyCommand { get; }

    public UiText L
    {
        get => _text;
        private set => SetProperty(ref _text, value);
    }

    public LiveStatus Status => _status;

    public FlyoutMode Mode
    {
        get => _mode;
        private set
        {
            if (SetProperty(ref _mode, value))
            {
                ToggleHardCommand.NotifyCanExecuteChanged();
                ToggleAutoCommand.NotifyCanExecuteChanged();
                SoftResetCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(NeedsTicking));
            }
        }
    }

    public bool IsBusy => Mode is FlyoutMode.AwaitingPermission or FlyoutMode.Working;

    public FlyoutPage Page
    {
        get => _page;
        set
        {
            if (SetProperty(ref _page, value))
            {
                if (value != FlyoutPage.Settings)
                    CancelHotkeyCapture();
                ResetDiagnosticsCopied();
                OnPropertyChanged(nameof(IsMainPage));
                OnPropertyChanged(nameof(IsSettingsPage));
                OnPropertyChanged(nameof(IsHelpPage));
            }
        }
    }

    public bool IsMainPage => Page == FlyoutPage.Main;
    public bool IsSettingsPage => Page == FlyoutPage.Settings;
    public bool IsHelpPage => Page == FlyoutPage.Help;

    // ----- Device card -----
    public bool HasDevice { get; private set; }
    public string DeviceTitle { get; private set; } = "";
    public string DeviceSubtitle { get; private set; } = "";
    public bool HasChip { get; private set; }
    public string ChipText { get; private set; } = "";
    public IBrush ChipForeground { get; private set; } = Palette.Foreground(Tone.Muted);
    public IBrush ChipBackground { get; private set; } = Palette.ChipBackground(Tone.Muted);

    // ----- Ring -----
    public double RingValue { get; private set; }
    public IBrush RingBrush { get; private set; } = Palette.Ring(Tone.Muted);
    public IBrush RingIconBrush { get; private set; } = Palette.Foreground(Tone.Muted);
    public Geometry? RingIcon { get; private set; }
    public bool HasRingIcon => RingIcon is not null;

    /// <summary>Elapsed seconds while an operation runs; every other state shows only the icon.</summary>
    public string CenterText { get; private set; } = "";

    public string Title { get; private set; } = "";
    public string Description { get; private set; } = "";

    // ----- Primary button -----
    public bool HasPrimary { get; private set; }
    public string PrimaryText { get; private set; } = "";
    public bool PrimaryIsMain { get; private set; }
    public bool PrimaryShowsShield { get; private set; }

    public bool HasNotice => (_notice ?? _stateNotice) is not null;
    public string Notice => _notice ?? _stateNotice ?? "";

    // ----- Hard mode switch -----
    public bool HardSwitchOn { get; private set; }

    /// <summary>Says whether Windows is changed right now and how to undo it.</summary>
    public string HardCaption { get; private set; } = "";
    public IBrush HardCaptionBrush { get; private set; } = Palette.Foreground(Tone.Muted);
    public bool HardSwitchEnabled => !IsBusy && !AutoRestoring && _status.HasServices && _status.Phase is not HeadsetPhase.Unavailable;

    // ----- Automatic restore switch -----
    public bool HasAutoSwitch => _auto is not null;
    public bool AutoSwitchOn => _auto?.Enabled ?? false;

    /// <summary>Not needed while Always stereo is on: there is no call mode to leave.</summary>
    public bool AutoSwitchEnabled => _auto is not null && !IsBusy && !AutoRestoring && !_status.HardModeActive;

    /// <summary>Dimmed while Always stereo makes it pointless; a busy panel only disables the switch.</summary>
    public double AutoRowOpacity => _status.HardModeActive ? DimmedOpacity : 1;

    public string AutoCaption { get; private set; } = "";
    public IBrush AutoCaptionBrush { get; private set; } = Palette.Foreground(Tone.Muted);

    /// <summary>The automatic restore is on and has something to do (Always stereo is off).</summary>
    private bool AutoActive => _auto is { Enabled: true } && !_status.HardModeActive;

    private AutoStereoSnapshot? AutoSnapshot => AutoActive ? _auto!.Snapshot : null;

    private bool AutoRestoring => AutoSnapshot?.State == AutoStereoState.Restoring;

    /// <summary>The restore without administrator rights is possible for these headphones.</summary>
    private bool CanRestoreQuietly => _auto is { KnownUnsupported: false } && !_status.HardModeActive;

    /// <summary>The panel shows a countdown or progress that moves by itself: tick it.</summary>
    public bool NeedsTicking => Mode == FlyoutMode.Working ||
                                AutoSnapshot?.State is AutoStereoState.Countdown or AutoStereoState.Restoring;

    // ----- Context card -----
    public ContextKind Context { get; private set; }
    public bool IsStepsContext => Context is ContextKind.Steps;
    public bool IsMicContext => Context is not (ContextKind.Steps or ContextKind.Info);
    public bool IsInfoContext => Context is ContextKind.Info;
    public ObservableCollection<StepItem> Steps { get; } = [];

    public Geometry MicIcon { get; private set; } = Icons.Mic;
    public IBrush MicIconBrush { get; private set; } = Palette.Foreground(Tone.Light);
    public string MicStatusText { get; private set; } = "";
    public IBrush MicStatusBrush { get; private set; } = Palette.Foreground(Tone.Muted);
    public string MicDescription { get; private set; } = "";
    public bool HasMicDescription => MicDescription.Length > 0;
    public IReadOnlyList<AppItem> MicApps { get; private set; } = [];
    public bool HasMicApps => MicApps.Count > 0;
    public bool ShowDefaultMicrophone { get; private set; }

    /// <summary>When stereo last came back automatically, at the bottom of the microphone card.</summary>
    public bool HasLastRestored { get; private set; }
    public string LastRestoredText { get; private set; } = "";

    public string InfoTitle { get; private set; } = "";
    public IBrush InfoTitleBrush { get; private set; } = Palette.Foreground(Tone.Amber);
    public IReadOnlyList<string> InfoLines { get; private set; } = [];
    public bool CanCopyReport { get; private set; }
    public string CopyReportText => _copied ? Text.Get("gui.copied") : L.CopyReport;

    // ----- Settings -----
    public bool CanCopyDiagnostics => _diagnostics is not null;
    public string DiagnosticsText => _diagnosticsCopied ? Text.Get("gui.settings.diagnosticsCopied") : L.Diagnostics;

    public bool AutostartEnabled
    {
        get => _autostartEnabled;
        set
        {
            if (value != _autostartEnabled)
                _ = _autostart.TrySetEnabled(value);

            // Re-read: the registry is the truth (for example, a policy may block the write).
            _autostartEnabled = _autostart.IsEnabled;
            OnPropertyChanged();
        }
    }

    public bool NotifyCallMode
    {
        get => _settings.NotifyCallMode;
        set
        {
            if (_settings.NotifyCallMode == value)
                return;

            _settings.NotifyCallMode = value;
            _settingsStore.Save(_settings);
            OnPropertyChanged();
        }
    }

    public bool NotifyStereoRestored
    {
        get => _settings.NotifyStereoRestored;
        set
        {
            if (_settings.NotifyStereoRestored == value)
                return;

            _settings.NotifyStereoRestored = value;
            _settingsStore.Save(_settings);
            OnPropertyChanged();
        }
    }

    /// <summary>"Switched to mono" is not sent while stereo comes back by itself.</summary>
    public bool NotifyCallAvailable => !AutoActive;

    public double NotifyCallOpacity => NotifyCallAvailable ? 1 : DimmedOpacity;

    public string NotifyCallCaption => Text.Get(NotifyCallAvailable ? "gui.settings.notifyCallDesc" : "gui.settings.notifyCallAuto");

    public bool NotifyMicrophone
    {
        get => _settings.NotifyMicrophone;
        set
        {
            if (_settings.NotifyMicrophone == value)
                return;

            _settings.NotifyMicrophone = value;
            _settingsStore.Save(_settings);
            OnPropertyChanged();
        }
    }

    public string CurrentLanguageName { get; private set; } = Text.CurrentLanguageDefinition.NativeName;

    public IReadOnlyList<LanguageOption> Languages => _languages;

    public bool HasHotkeySetting => _hotkey is not null;

    public bool IsRecordingHotkey => _isRecordingHotkey;

    public bool CanClearHotkey => _hotkey is not null && _hotkeyBinding is not null && !_isRecordingHotkey;

    public string HotkeyDisplayText => _isRecordingHotkey
        ? L.HotkeyRecording
        : _hotkeyBinding is { } binding
            ? binding.Format()
            : L.HotkeyNone;

    public string HotkeyCaption => _hotkeyUnavailable ? L.HotkeyUnavailable : L.HotkeyDescription;

    public IBrush HotkeyCaptionBrush => Palette.Foreground(_hotkeyUnavailable ? Tone.Amber : Tone.Muted);

    private static List<LanguageOption> BuildLanguages() => AppLanguageCatalog.All
        .Select(definition => new LanguageOption(
            definition.Language,
            definition.NativeName,
            definition.Language == Text.CurrentLanguage))
        .ToList();

    public TrayState TrayState { get; private set; } = new(null, "StereoKeeper");

    /// <summary>Applies a fresh status check. Call on the UI thread.</summary>
    public void ApplyStatus(LiveStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        // Most checks bring no news: leave the UI alone instead of re-binding every few seconds.
        if (status.IsEquivalentTo(_status))
        {
            _status = status;
            return;
        }

        var previous = _status;
        _status = status;
        OnPropertyChanged(nameof(Status));
        ToggleHardCommand.NotifyCanExecuteChanged();
        SoftResetCommand.NotifyCanExecuteChanged();

        if (Mode == FlyoutMode.Live)
            RaiseNotifications(previous, status);

        Refresh();
    }

    /// <summary>The panel was hidden: a finished result has been seen, show live status next time.</summary>
    public void OnHidden()
    {
        CancelHotkeyCapture();
        _autostartEnabled = _autostart.IsEnabled;

        if (Mode == FlyoutMode.Done)
            Mode = FlyoutMode.Live;

        // Like the system flyouts, the panel always reopens on its main page.
        Page = FlyoutPage.Main;

        Refresh();
    }

    /// <summary>Advances the working state (elapsed time, ring). Called by a UI timer while busy.</summary>
    public void Tick()
    {
        if (NeedsTicking)
            Refresh();
    }

    public Task RunAsync(OperationKind operation) => RunOperationAsync(operation);

    public void SetLanguage(AppLanguage language)
    {
        if (language == Text.CurrentLanguage)
            return;

        Text.SetLanguage(language);
        _languages = BuildLanguages();
        CurrentLanguageName = Text.CurrentLanguageDefinition.NativeName;
        L = new UiText();
        OnPropertyChanged(nameof(CurrentLanguageName));
        OnPropertyChanged(nameof(Languages));
        OnPropertyChanged(nameof(CopyReportText));
        OnPropertyChanged(nameof(DiagnosticsText));
        NotifyHotkeyChanged();
        Refresh();
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Applies a newly captured global shortcut and persists it if Windows accepts it.</summary>
    public bool ApplyHotkey(HotkeyBinding binding)
    {
        if (_hotkey is null || !binding.IsValid)
            return false;

        _isRecordingHotkey = false;
        if (_hotkey.TryRegister(binding))
        {
            _hotkeyBinding = binding;
            _hotkeyUnavailable = false;
            _settings.RestoreHotkey = binding.Format();
            _settingsStore.Save(_settings);
            NotifyHotkeyChanged();
            return true;
        }

        // Windows rejected the new shortcut (another app owns it); keep the previous one active.
        _hotkeyUnavailable = true;
        if (_hotkeyBinding is { } previous)
            _ = _hotkey.TryRegister(previous);
        NotifyHotkeyChanged();
        return false;
    }

    public void CancelHotkeyCapture()
    {
        if (!_isRecordingHotkey)
            return;

        _isRecordingHotkey = false;
        NotifyHotkeyChanged();
    }

    private void BeginHotkeyCapture()
    {
        if (_hotkey is null)
            return;

        _isRecordingHotkey = true;
        _hotkeyUnavailable = false;
        NotifyHotkeyChanged();
    }

    private void ClearHotkey()
    {
        if (_hotkey is null)
            return;

        _isRecordingHotkey = false;
        _hotkeyUnavailable = false;
        _hotkeyBinding = null;
        _ = _hotkey.TryRegister(null);
        _settings.RestoreHotkey = null;
        _settingsStore.Save(_settings);
        NotifyHotkeyChanged();
    }

    private void OnHotkeyPressed()
    {
        if (SoftResetCommand.CanExecute(null))
            SoftResetCommand.Execute(null);
    }

    private void NotifyHotkeyChanged()
    {
        ClearHotkeyCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsRecordingHotkey));
        OnPropertyChanged(nameof(CanClearHotkey));
        OnPropertyChanged(nameof(HotkeyDisplayText));
        OnPropertyChanged(nameof(HotkeyCaption));
        OnPropertyChanged(nameof(HotkeyCaptionBrush));
    }

    /// <summary>The "Restore stereo" button: without administrator rights when the headphones allow it.</summary>
    private Task RestoreStereoAsync()
        => CanRestoreQuietly ? RunQuickRestoreAsync() : RunOperationAsync(OperationKind.Soft);

    private void ToggleAuto()
    {
        if (_auto is null || !AutoSwitchEnabled)
            return;

        _auto.Enabled = !_auto.Enabled;
        _settings.AutoStereo = _auto.Enabled;
        _settingsStore.Save(_settings);
        Refresh();
    }

    private async Task RunQuickRestoreAsync()
    {
        if (IsBusy || _auto is null)
            return;

        _steps = null;
        _quick = true;
        _report = null;
        _failure = null;
        _copied = false;
        ClearNotice();
        _quickSteps = new QuickRestoreSteps();
        ShowSteps(_quickSteps.Items);
        _operationStart = _clock.Elapsed;
        Mode = FlyoutMode.Working;
        Refresh();

        HandsFreeReconnectResult result;
        try
        {
            result = await _auto.RestoreNowAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = new HandsFreeReconnectResult(HandsFreeReconnectStatus.Failed, [], TimeSpan.Zero, exception.Message);
        }

        switch (result.Status)
        {
            case HandsFreeReconnectStatus.Reconnected:
                _quickSteps.Complete();

                // With the automatic restore on, the panel simply shows the live status again.
                Mode = AutoActive ? FlyoutMode.Live : FlyoutMode.Done;
                break;

            case HandsFreeReconnectStatus.NotSupported:
            case HandsFreeReconnectStatus.NoHandsFree:
                // These headphones need the old way: restarting the services, with permission.
                _quick = false;
                Mode = FlyoutMode.Live;
                await RunOperationAsync(OperationKind.Soft).ConfigureAwait(true);
                return;

            default:
                _failure = result.Error ?? Text.Get("service.unknownError");
                Mode = FlyoutMode.Failed;
                break;
        }

        Refresh();
        StatusRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ShowSteps(IEnumerable<StepItem> items)
    {
        Steps.Clear();
        foreach (var item in items)
            Steps.Add(item);
    }

    private void OnAutoChanged()
    {
        ToggleHardCommand.NotifyCanExecuteChanged();
        ToggleAutoCommand.NotifyCanExecuteChanged();
        SoftResetCommand.NotifyCanExecuteChanged();
        Refresh();
    }

    private void OnAutoRestored()
    {
        if (_settings.NotifyStereoRestored)
            Notify(Text.Get("gui.notify.restored.title"), Text.Get("gui.notify.restored.body"));
    }

    private void OnAutoPaused(AutoStereoDecision decision)
    {
        if (decision.PauseReason == AutoStereoPauseReason.RestoreFailing)
        {
            Notify(Text.Get("gui.notify.autoFailing.title"), Text.Get("gui.notify.autoFailing.body"));
            return;
        }

        var apps = decision.Apps?.ToList() ?? [];
        Notify(Text.Get("gui.notify.autoPaused.title"), apps.Count == 0
            ? Text.Get("gui.notify.autoPaused.bodyNone")
            : FormatApps("gui.notify.autoPaused.body", "gui.notify.autoPaused.body.many", apps));
    }

    private Task ToggleHardAsync()
        => RunOperationAsync(_status.HardModeActive ? OperationKind.Restore : OperationKind.Hard);

    private async Task RunOperationAsync(OperationKind operation)
    {
        if (IsBusy)
            return;

        _steps = new OperationSteps(operation, _status.Services);
        _quick = false;
        _report = null;
        _failure = null;
        _copied = false;
        ClearNotice();
        Steps.Clear();
        foreach (var item in _steps.Items)
            Steps.Add(item);

        _steps.Items.CollectionChanged += OnStepsChanged;
        Mode = FlyoutMode.AwaitingPermission;
        Refresh();

        var steps = _steps;
        OperationOutcome outcome;
        try
        {
            outcome = await _runner.RunAsync(
                operation,
                operationEvent => Post(() =>
                {
                    steps.Apply(operationEvent, _clock.Elapsed);
                    Refresh();
                }),
                () => Post(() =>
                {
                    _operationStart = _clock.Elapsed;
                    steps.Begin(_clock.Elapsed);
                    Mode = FlyoutMode.Working;
                    Refresh();
                })).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            outcome = OperationOutcome.Failed(exception.Message);
        }

        // Progress callbacks are posted; let the ones already queued run before the result.
        await Task.Yield();

        steps.Items.CollectionChanged -= OnStepsChanged;

        switch (outcome.Kind)
        {
            case OperationOutcomeKind.Cancelled:
                Mode = FlyoutMode.Live;
                ShowNotice(Text.Get("gui.uacCancelled"));
                break;

            case OperationOutcomeKind.Failed:
                _failure = outcome.Error;
                Mode = FlyoutMode.Failed;
                break;

            default:
                steps.Complete(_clock.Elapsed);
                _report = outcome.Report;
                Mode = _report!.RebootRequired ? FlyoutMode.RebootRequired
                    : !_report.Success ? FlyoutMode.Failed
                    : operation == OperationKind.Hard ? FlyoutMode.Live
                    : FlyoutMode.Done;
                break;
        }

        Refresh();
        StatusRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised when the live status should be checked right away (after an operation).</summary>
    public event EventHandler? StatusRefreshRequested;

    private void OnStepsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_steps is null)
            return;

        Steps.Clear();
        foreach (var item in _steps.Items)
            Steps.Add(item);
    }

    private Task DismissResultAsync()
    {
        Mode = FlyoutMode.Live;
        _report = null;
        _failure = null;
        Refresh();
        return Task.CompletedTask;
    }

    private async Task CopyReportAsync()
    {
        var text = _report?.ToPrettyText() ?? _failure ?? _autoReport;
        if (string.IsNullOrWhiteSpace(text))
            return;

        try
        {
            await _shell.CopyTextAsync(text).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The clipboard stayed locked by another app; the button simply does not confirm.
            CrashLog.Write("Copying the report failed", exception);
            return;
        }

        _copied = true;
        OnPropertyChanged(nameof(CopyReportText));
    }

    internal async Task CopyDiagnosticsAsync()
    {
        if (_diagnostics is null || _collectingDiagnostics)
            return;

        _collectingDiagnostics = true;
        CopyDiagnosticsCommand.NotifyCanExecuteChanged();
        try
        {
            // Reads the services, the microphones and the log: keep it off the UI thread.
            var text = await Task.Run(_diagnostics.Collect).ConfigureAwait(true);
            await _shell.CopyTextAsync(text).ConfigureAwait(true);
            _diagnosticsCopied = true;
            OnPropertyChanged(nameof(DiagnosticsText));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The row simply does not confirm; the reason is in the log.
            CrashLog.Write("Copying the diagnostics failed", exception);
        }
        finally
        {
            _collectingDiagnostics = false;
            CopyDiagnosticsCommand.NotifyCanExecuteChanged();
        }
    }

    private void ResetDiagnosticsCopied()
    {
        if (!_diagnosticsCopied)
            return;

        _diagnosticsCopied = false;
        OnPropertyChanged(nameof(DiagnosticsText));
    }

    private void Notify(string title, string body)
    {
        var now = _clock.Elapsed;
        if (_lastNotification is { } last &&
            last.Title == title &&
            last.Body == body &&
            now - last.At < RepeatNotificationAfter)
        {
            return;
        }

        _lastNotification = (title, body, now);
        NotificationRequested?.Invoke(this, (title, body));
    }

    private void ShowNotice(string text)
    {
        _notice = text;
        var version = ++_noticeVersion;
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(Notice));

        _ = Task.Delay(NoticeDuration).ContinueWith(
            _ => Post(() =>
            {
                if (_noticeVersion == version)
                    ClearNotice();
            }),
            TaskScheduler.Default);
    }

    private void ClearNotice()
    {
        if (_notice is null)
            return;

        _notice = null;
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(Notice));
    }

    private void Post(Action action)
    {
        if (_ui is null)
            action();
        else
            _ui.Post(_ => action(), null);
    }

    private void RaiseNotifications(LiveStatus previous, LiveStatus current)
    {
        var apps = AppNames(current);

        if (current.Phase == HeadsetPhase.CallMode &&
            previous.Phase is HeadsetPhase.Stereo or HeadsetPhase.NoHeadset)
        {
            // Stereo comes back by itself: "switched to mono" would only be noise.
            var autoHandlesIt = AutoActive && _auto!.Snapshot.State is not
                (AutoStereoState.Paused or AutoStereoState.Unsupported or AutoStereoState.NeedsReconnecting);

            if (_settings.NotifyCallMode && !autoHandlesIt)
            {
                Notify(Text.Get("gui.notify.call.title"),
                    _settings.NotifyMicrophone && apps.Count > 0
                        ? FormatApps("gui.notify.call.bodyApps", "gui.notify.call.bodyApps.many", apps)
                        : Text.Get("gui.notify.call.body"));
            }
            else if (_settings.NotifyMicrophone && apps.Count > 0)
            {
                Notify(Text.Get("gui.notify.mic.title"),
                    FormatApps("gui.notify.mic.body", "gui.notify.mic.body.many", apps));
            }

            return;
        }

        if (current.Phase == HeadsetPhase.CallMode &&
            previous.Phase == HeadsetPhase.CallMode &&
            _settings.NotifyMicrophone)
        {
            var before = previous.Microphone?.BluetoothApps.Select(app => app.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            var added = current.Microphone!.BluetoothApps
                .Select(app => app.Name)
                .Where(name => !before.Contains(name))
                .ToList();
            if (added.Count > 0)
            {
                Notify(Text.Get("gui.notify.mic.title"),
                    FormatApps("gui.notify.mic.body", "gui.notify.mic.body.many", added));
            }
        }
    }

    private static List<string> AppNames(LiveStatus status)
        => status.Microphone is { } microphone ? AppNames(microphone.BluetoothApps) : [];

    private static List<string> AppNames(IEnumerable<MicrophoneApp> apps)
        => apps.Select(app => app.Name).ToList();

    /// <summary>
    /// Fills a sentence about apps, picking the singular or plural wording so that the verb agrees
    /// ("Discord is using...", "Discord and Zoom are using...").
    /// </summary>
    private static string FormatApps(string singleKey, string manyKey, List<string> apps)
    {
        if (apps.Count <= 1)
            return Text.Format(singleKey, apps.Count == 1 ? apps[0] : "");

        var list = Text.Format("gui.list.last", string.Join(", ", apps.Take(apps.Count - 1)), apps[^1]);
        return Text.Format(manyKey, list);
    }

    /// <summary>Recomputes every derived property from the status and the mode.</summary>
    private void Refresh()
    {
        var status = _status;
        var now = _clock.Elapsed;

        // Device card. A restore without permission briefly disconnects the headphones' call mode, and
        // a check in that moment may not see them: keep their name instead of "No headphones".
        if (status.DeviceName is not null)
            _lastDeviceName = status.DeviceName;
        var restoringQuietly = (_quick && Mode == FlyoutMode.Working) || AutoRestoring;
        var deviceName = status.DeviceName ?? (restoringQuietly ? _lastDeviceName : null);
        HasDevice = deviceName is not null;
        DeviceTitle = deviceName ?? (status.Phase == HeadsetPhase.Loading
            ? Text.Get("gui.device.checking")
            : Text.Get("gui.device.none"));
        DeviceSubtitle = HasDevice ? Text.Get("gui.device.connected") : Text.Get("gui.device.noneHint");
        if (status.Phase == HeadsetPhase.Loading)
            DeviceSubtitle = "";

        var view = Mode switch
        {
            FlyoutMode.AwaitingPermission => AwaitingView(),
            FlyoutMode.Working => WorkingView(now),
            FlyoutMode.Done => DoneView(),
            FlyoutMode.RebootRequired => RebootView(),
            FlyoutMode.Failed => FailedView(),
            _ => LiveView(status)
        };

        HasChip = view.Chip is not null;
        ChipText = view.Chip ?? "";
        ChipForeground = Palette.Foreground(view.ChipTone);
        ChipBackground = Palette.ChipBackground(view.ChipTone);

        RingValue = view.Ring;
        RingBrush = Palette.Ring(view.RingTone);
        RingIconBrush = Palette.Foreground(view.RingTone == Tone.Red ? Tone.Red : view.RingTone);
        RingIcon = view.Icon;
        CenterText = view.Center;
        Title = view.Title;
        Description = view.Description;

        _stateNotice = view.Notice;
        HasPrimary = view.Primary is not null;
        PrimaryText = view.Primary?.Text ?? "";
        PrimaryIsMain = view.Primary?.Main ?? false;
        PrimaryShowsShield = view.Primary?.Shield ?? false;
        _primaryAction = view.Primary?.Action;

        HardSwitchOn = Mode switch
        {
            FlyoutMode.AwaitingPermission or FlyoutMode.Working => _steps?.Operation == OperationKind.Restore,
            _ => status.HardModeActive
        };
        HardCaption = Text.Get(HardSwitchOn ? "gui.hardCard.on" : "gui.hardCard.off");
        HardCaptionBrush = Palette.Foreground(HardSwitchOn ? Tone.Amber : Tone.Muted);
        (AutoCaption, var autoTone) = AutoCaptionFor(status);
        AutoCaptionBrush = Palette.Foreground(autoTone);

        // Keep the same list objects when nothing changed, so the item views are not rebuilt.
        var previousApps = MicApps;
        var previousLines = InfoLines;
        BuildContext(status, view);
        if (!ReferenceEquals(MicApps, previousApps) && MicApps.SequenceEqual(previousApps))
            MicApps = previousApps;
        if (!ReferenceEquals(InfoLines, previousLines) && InfoLines.SequenceEqual(previousLines))
            InfoLines = previousLines;
        UpdateTray(status);
        OnAllPropertiesChanged();
    }

    private void BuildContext(LiveStatus status, StateView view)
    {
        MicApps = [];
        ShowDefaultMicrophone = false;
        HasLastRestored = false;
        MicDescription = "";
        InfoLines = [];
        CanCopyReport = false;
        _autoReport = null;

        if (Mode is FlyoutMode.AwaitingPermission or FlyoutMode.Working || view.ShowsSteps)
        {
            Context = ContextKind.Steps;
            return;
        }

        if (view.Info is { } info)
        {
            Context = ContextKind.Info;
            InfoTitle = Text.Get(info.TitleKey);
            InfoTitleBrush = Palette.Foreground(info.Tone);
            InfoLines = info.Lines;
            _autoReport = info.Report;
            CanCopyReport = info.Report is not null;
            return;
        }

        if (Mode == FlyoutMode.RebootRequired && _report is { } rebootReport)
        {
            Context = ContextKind.Info;
            InfoTitle = Text.Get("gui.reboot.what");
            InfoTitleBrush = Palette.Foreground(Tone.Amber);
            InfoLines = ReportLines(rebootReport, "[WARN] ", 3);
            CanCopyReport = true;
            return;
        }

        if (Mode == FlyoutMode.Failed)
        {
            Context = ContextKind.Info;
            InfoTitle = Text.Get("gui.failed.what");
            InfoTitleBrush = Palette.Foreground(Tone.Red);
            InfoLines = _report is { } failedReport
                ? ReportLines(failedReport, "[ERROR] ", 3)
                : [_failure ?? Text.Get("service.unknownError")];
            CanCopyReport = true;
            return;
        }

        var microphone = status.Microphone;
        if (AutoSnapshot?.LastRestored is { } restored)
        {
            HasLastRestored = true;
            LastRestoredText = Text.Format("gui.auto.lastRestored", Time(restored));
        }

        MicIcon = Icons.Mic;
        MicIconBrush = Palette.Foreground(Tone.Light);

        if (status.Phase == HeadsetPhase.Hard)
        {
            Context = ContextKind.MicOff;
            MicIcon = Icons.MicOff;
            SetMicStatus("gui.mic.off", Tone.Muted);
            MicDescription = Text.Get("gui.mic.off.desc");
            return;
        }

        if (microphone is null || microphone.Verdict == MicrophoneVerdict.Unavailable)
        {
            Context = ContextKind.MicUnknown;
            SetMicStatus("gui.mic.unknown", Tone.Muted);
            MicDescription = status.Phase == HeadsetPhase.Loading
                ? Text.Get("gui.device.checking")
                : Text.Format("gui.mic.unknown.desc", microphone?.Error ?? Text.Get("service.unknownError"));
            return;
        }

        ShowDefaultMicrophone = microphone.DefaultBluetoothMicrophone is not null;

        switch (microphone.Verdict)
        {
            case MicrophoneVerdict.InUse:
                Context = ContextKind.MicBusy;
                MicIconBrush = Palette.Foreground(Tone.Red);
                SetMicStatus("gui.mic.busy", Tone.Red);
                MicApps = microphone.BluetoothApps.Take(3).Select(app => new AppItem(app.Name)).ToList();
                MicDescription = AutoSnapshot?.State == AutoStereoState.Waiting
                    ? FormatApps("gui.mic.busy.hintAuto", "gui.mic.busy.hintAuto.many", AppNames(microphone.BluetoothApps))
                    : FormatApps("gui.mic.busy.hint", "gui.mic.busy.hint.many", AppNames(microphone.BluetoothApps));
                break;

            case MicrophoneVerdict.Idle:
                Context = ContextKind.MicFree;
                SetMicStatus("gui.mic.free", Tone.Green);
                MicDescription = microphone.OtherApps.Count > 0
                    ? FormatApps("gui.mic.free.other", "gui.mic.free.other.many", AppNames(microphone.OtherApps))
                    : Text.Get("gui.mic.free.desc");
                break;

            default:
                Context = ContextKind.MicNone;
                SetMicStatus("gui.mic.none", Tone.Muted);
                MicDescription = Text.Get(status.DeviceName is null ? "gui.mic.none.noHeadset" : "gui.mic.none.desc");
                break;
        }
    }

    private void SetMicStatus(string key, Tone tone)
    {
        MicStatusText = Text.Get(key);
        MicStatusBrush = Palette.Foreground(tone);
    }

    private static List<string> ReportLines(ToggleReport report, string prefix, int max)
    {
        var lines = report.Lines
            .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line[prefix.Length..])
            .Distinct(StringComparer.Ordinal)
            .Take(max)
            .ToList();

        return lines.Count > 0 ? lines : [report.Title];
    }

    private void UpdateTray(LiveStatus status)
    {
        var (dot, key) = Mode switch
        {
            FlyoutMode.AwaitingPermission or FlyoutMode.Working => ((Tone?)Tone.Red, "gui.tooltip.working"),
            FlyoutMode.RebootRequired => (Tone.Amber, "gui.tooltip.reboot"),
            _ when AutoRestoring => (Tone.Red, "gui.tooltip.working"),
            _ => status.Phase switch
            {
                HeadsetPhase.Stereo => (Tone.Green, "gui.tooltip.stereo"),
                HeadsetPhase.CallMode => (Tone.Red, "gui.tooltip.call"),
                HeadsetPhase.Hard => (Tone.Light, "gui.tooltip.hard"),
                HeadsetPhase.Hung => (Tone.Amber, "gui.tooltip.hung"),
                HeadsetPhase.Loading => (null, "gui.tooltip.loading"),
                HeadsetPhase.ServicesMissing => (null, "gui.tooltip.missing"),
                HeadsetPhase.Unavailable => (Tone.Amber, "gui.tooltip.unavailable"),
                _ => (null, "gui.tooltip.none")
            }
        };

        var state = new TrayState(dot, $"StereoKeeper — {Text.Get(key)}");
        if (state != TrayState)
        {
            TrayState = state;
            TrayStateChanged?.Invoke(this, state);
        }
    }

    // ----- Views of each state -----

    private sealed record PrimaryButton(string Text, bool Main, bool Shield, Func<Task> Action);

    /// <summary>The "what happened" card instead of the microphone; <paramref name="Report"/> enables copying.</summary>
    private sealed record InfoCard(string TitleKey, Tone Tone, IReadOnlyList<string> Lines, string? Report);

    private sealed record StateView(
        string? Chip,
        Tone ChipTone,
        Tone RingTone,
        double Ring,
        Geometry? Icon,
        string Center,
        string Title,
        string Description,
        PrimaryButton? Primary,
        string? Notice = null,
        InfoCard? Info = null,
        bool ShowsSteps = false);

    /// <summary>"Restore stereo": without permission when the headphones allow it, otherwise the old restart.</summary>
    private PrimaryButton FixButton() => CanRestoreQuietly
        ? new PrimaryButton(Text.Get("gui.action.fix"), Main: true, Shield: false, RunQuickRestoreAsync)
        : new PrimaryButton(Text.Get("gui.action.fix"), Main: true, Shield: true, () => RunOperationAsync(OperationKind.Soft));

    /// <summary>Restarts the headphone services; Windows asks for permission.</summary>
    private PrimaryButton RestartButton(bool main) => new(
        Text.Get("gui.action.restart"),
        main,
        Shield: true,
        () => RunOperationAsync(OperationKind.Soft));

    private StateView LiveView(LiveStatus status)
    {
        if (!AutoRestoring)
            _autoSteps = null;

        if (AutoSnapshot is { } auto && status.Phase is not (HeadsetPhase.Hard or HeadsetPhase.Loading))
        {
            if (auto.State == AutoStereoState.Restoring)
                return AutoRestoringView(auto);

            if (auto.State == AutoStereoState.NeedsReconnecting && status.Phase != HeadsetPhase.CallMode)
                return MicrophoneMissingView(auto);

            if (status.Phase == HeadsetPhase.CallMode)
                return AutoCallView(status, auto);

            // The microphone is free, but the headphones are still in call mode until the restore:
            // the countdown and a failing restore are shown instead of "Sound is good".
            if (status.Phase == HeadsetPhase.Stereo &&
                (auto.State == AutoStereoState.Countdown ||
                 auto.State == AutoStereoState.Paused && auto.PauseReason == AutoStereoPauseReason.RestoreFailing))
                return AutoCallView(status, auto);
        }

        switch (status.Phase)
        {
            case HeadsetPhase.Stereo:
                return new StateView(
                    Text.Get("gui.chip.stereo"), Tone.Green, Tone.Green, 1, Icons.Check, "",
                    Text.Get("gui.stereo.title"), Text.Get("gui.stereo.desc"),
                    RestartButton(main: false));

            case HeadsetPhase.CallMode:
                return new StateView(
                    Text.Get("gui.chip.call"), Tone.Red, Tone.Red, 1, Icons.Mic, "",
                    Text.Get("gui.call.title"),
                    CallDescription(status),
                    FixButton());

            case HeadsetPhase.Hard:
                return new StateView(
                    Text.Get("gui.chip.hard"), Tone.Light, Tone.Light, 1, Icons.Lock, "",
                    Text.Get("gui.hard.title"), Text.Get("gui.hard.desc"),
                    null);

            case HeadsetPhase.Hung:
                return new StateView(
                    Text.Get("gui.chip.hung"), Tone.Amber, Tone.Amber, 1, Icons.Alert, "",
                    Text.Get("gui.hung.title"), Text.Get("gui.hung.desc"),
                    RestartButton(main: true));

            case HeadsetPhase.ServicesMissing:
                // Nothing is wrong: without call mode the sound simply stays in stereo.
                return new StateView(
                    Text.Get("gui.chip.missing"), Tone.Muted, Tone.Muted, 0, Icons.Check, "",
                    Text.Get("gui.missing.title"), Text.Get("gui.missing.desc"),
                    null);

            case HeadsetPhase.Unavailable:
                return new StateView(
                    Text.Get("gui.chip.unavailable"), Tone.Amber, Tone.Amber, 1, Icons.Alert, "",
                    Text.Get("gui.unavailable.title"),
                    Text.Format("gui.unavailable.desc", status.Error ?? Text.Get("service.unknownError")),
                    null);

            case HeadsetPhase.Loading:
                return new StateView(
                    null, Tone.Muted, Tone.Muted, 0, Icons.Headphones, "",
                    Text.Get("gui.loading.title"), "",
                    null);

            default:
                return new StateView(
                    null, Tone.Muted, Tone.Muted, 0, Icons.Bluetooth, "",
                    Text.Get("gui.none.title"), Text.Get("gui.none.desc"),
                    RestartButton(main: false));
        }
    }

    private static string CallDescription(LiveStatus status)
    {
        var apps = AppNames(status);
        return apps.Count == 0
            ? Text.Get("gui.call.descNone")
            : FormatApps("gui.call.desc", "gui.call.desc.many", apps);
    }

    /// <summary>Call mode while the automatic restore is on: what it is doing about it.</summary>
    private StateView AutoCallView(LiveStatus status, AutoStereoSnapshot auto)
    {
        var apps = AppNames(status);
        StateView Call(string description, PrimaryButton? button, string? notice = null) => new(
            Text.Get("gui.chip.call"), Tone.Red, Tone.Red, 1, Icons.Mic, "",
            Text.Get("gui.call.title"), description, button, notice);

        switch (auto.State)
        {
            case AutoStereoState.Waiting:
                // No button: it would cut the recording, and the app would switch call mode right back on.
                return Call(apps.Count == 0
                    ? Text.Get("gui.call.descAutoNone")
                    : FormatApps("gui.call.descAuto", "gui.call.descAuto.many", apps), null);

            case AutoStereoState.Countdown:
            {
                var left = (auto.Until ?? DateTime.UtcNow) - DateTime.UtcNow;
                if (left < TimeSpan.Zero)
                    left = TimeSpan.Zero;
                var seconds = Math.Max(1, (int)Math.Ceiling(left.TotalSeconds));
                return new StateView(
                    Text.Get("gui.chip.call"), Tone.Red, Tone.Red, Math.Clamp(left / CountdownLength, 0, 1), null,
                    Text.Format("gui.ring.seconds", seconds),
                    Text.Get("gui.auto.countdown.title"), Text.Format("gui.auto.countdown.desc", seconds),
                    null);
            }

            case AutoStereoState.Paused when auto.PauseReason == AutoStereoPauseReason.RestoreFailing:
                return new StateView(
                    Text.Get("gui.chip.error"), Tone.Red, Tone.Red, 1, Icons.Pause, "",
                    Text.Get("gui.auto.failing.title"),
                    Text.Format("gui.auto.failing.desc", Time(auto.Until)),
                    RestartButton(main: true),
                    Info: new InfoCard(
                        "gui.failed.what", Tone.Red,
                        [Text.Get("gui.auto.failing.info"), Text.Get("gui.auto.failing.next")],
                        auto.LastError ?? Text.Get("gui.auto.failing.info")));

            case AutoStereoState.Paused:
            {
                var taken = auto.Apps.ToList();
                return Call(
                    taken.Count == 0
                        ? Text.Format("gui.auto.retake.descNone", Time(auto.Until))
                        : Text.Format(taken.Count == 1 ? "gui.auto.retake.desc" : "gui.auto.retake.desc.many", List(taken), Time(auto.Until)),
                    FixButton(),
                    taken.Count == 0
                        ? Text.Get("gui.auto.retake.noticeNone")
                        : FormatApps("gui.auto.retake.notice", "gui.auto.retake.notice.many", taken));
            }

            case AutoStereoState.Unsupported:
                return Call(Text.Get("gui.call.descUnsupported"), FixButton());

            default:
                // On, but it saw no app release the microphone (for example, call mode was on before
                // it was turned on): the button does it.
                return Call(CallDescription(status), FixButton());
        }
    }

    /// <summary>The automatic restore is running: the same look as the button's restore.</summary>
    private StateView AutoRestoringView(AutoStereoSnapshot auto)
    {
        var elapsed = DateTime.UtcNow - (auto.Since ?? DateTime.UtcNow);
        if (_autoSteps is null)
        {
            _autoSteps = new QuickRestoreSteps();
            if (Mode == FlyoutMode.Live)
                ShowSteps(_autoSteps.Items);
        }

        _autoSteps.Advance(elapsed);
        return new StateView(
            Text.Get("gui.chip.working"), Tone.Red, Tone.Red, QuickRestoreSteps.Progress(elapsed), null, Seconds(elapsed),
            Text.Get("gui.working.soft"), Text.Get("gui.working.quick"),
            null,
            ShowsSteps: true);
    }

    private StateView MicrophoneMissingView(AutoStereoSnapshot auto) => new(
        Text.Get("gui.chip.noMic"), Tone.Red, Tone.Red, 1, Icons.MicOff, "",
        Text.Get("gui.auto.micMissing.title"), Text.Get("gui.auto.micMissing.desc"),
        new PrimaryButton(Text.Get("gui.action.bluetoothSettings"), Main: true, Shield: false, () =>
        {
            _shell.OpenBluetoothSettings();
            return Task.CompletedTask;
        }),
        Info: new InfoCard(
            "gui.reboot.what", Tone.Red,
            [Text.Get("gui.auto.micMissing.info"), Text.Get("gui.auto.micMissing.fix")],
            auto.LastError ?? Text.Get("gui.auto.micMissing.info")));

    private (string Text, Tone Tone) AutoCaptionFor(LiveStatus status)
    {
        if (_auto is null)
            return ("", Tone.Muted);

        if (status.HardModeActive)
            return (Text.Get("gui.autoCard.hardOn"), Tone.Muted);

        if (!_auto.Enabled)
            return (Text.Get("gui.autoCard.off"), Tone.Muted);

        var auto = _auto.Snapshot;
        return auto.State switch
        {
            AutoStereoState.Waiting => (auto.Apps.Count == 0
                ? Text.Get("gui.autoCard.waitingNone")
                : Text.Format(auto.Apps.Count == 1 ? "gui.autoCard.waiting" : "gui.autoCard.waiting.many", List(auto.Apps.ToList())), Tone.Amber),
            AutoStereoState.Countdown or AutoStereoState.Restoring => (Text.Get("gui.autoCard.restoring"), Tone.Amber),
            AutoStereoState.Paused => (Text.Format("gui.autoCard.paused", Time(auto.Until)),
                auto.PauseReason == AutoStereoPauseReason.RestoreFailing ? Tone.Red : Tone.Amber),
            AutoStereoState.Unsupported => (Text.Get("gui.autoCard.unsupported"), Tone.Amber),
            _ => (Text.Get("gui.autoCard.on"), Tone.Muted)
        };
    }

    /// <summary>How long the automatic restore waits after the microphone is released.</summary>
    private static readonly TimeSpan CountdownLength = new AutoStereoPolicy().Grace;

    /// <summary>A clock time in the panel's language, for example "14:52" or "2:52 PM".</summary>
    private static string Time(DateTime? utc)
        => (utc ?? DateTime.UtcNow).ToLocalTime().ToString("t", Text.CurrentLanguageDefinition.Culture);

    private static string List(List<string> apps)
        => apps.Count <= 1
            ? apps.FirstOrDefault() ?? ""
            : Text.Format("gui.list.last", string.Join(", ", apps.Take(apps.Count - 1)), apps[^1]);

    private string OperationTitle() => Text.Get(_quick ? "gui.working.soft" : _steps?.Operation switch
    {
        OperationKind.Hard => "gui.working.hard",
        OperationKind.Restore => "gui.working.restore",
        _ => "gui.working.soft"
    });

    private StateView AwaitingView() => new(
        Text.Get("gui.chip.working"), Tone.Red, Tone.Red, 0, Icons.Shield, "",
        OperationTitle(), Text.Get("gui.working.uac"),
        null);

    private StateView WorkingView(TimeSpan now)
    {
        var elapsed = now - _operationStart;
        if (_quick && _quickSteps is { } quick)
        {
            quick.Advance(elapsed);
            return new StateView(
                Text.Get("gui.chip.working"), Tone.Red, Tone.Red, QuickRestoreSteps.Progress(elapsed), null, Seconds(elapsed),
                OperationTitle(), Text.Get("gui.working.quickManual"),
                null);
        }

        var progress = _steps?.EstimateProgress(now) ?? 0;
        return new StateView(
            Text.Get("gui.chip.working"), Tone.Red, Tone.Red, progress, null, Seconds(elapsed),
            OperationTitle(),
            _steps?.Active?.Detail ?? Text.Get("gui.working.finishing"),
            null);
    }

    private StateView DoneView()
    {
        var restore = !_quick && _steps?.Operation == OperationKind.Restore;
        var stillMono = !restore && _status.Phase == HeadsetPhase.CallMode;
        var title = restore ? "gui.done.restore.title"
            : stillMono ? "gui.done.soft.busyTitle"
            : "gui.done.soft.title";
        var description = restore
            ? Text.Get("gui.done.restore.desc")
            : stillMono
                ? FormatApps("gui.done.soft.micBusy", "gui.done.soft.micBusy.many", AppNames(_status))
                : Text.Get(_quick ? "gui.done.quick.desc" : "gui.done.soft.desc");

        // The restart ran, but an app took the microphone again: no green tick for a mono result.
        var tone = stillMono ? Tone.Amber : Tone.Green;
        return new StateView(
            Text.Get("gui.chip.done"), tone, tone, 1, stillMono ? Icons.Mic : Icons.Check, "",
            Text.Get(title),
            description,
            new PrimaryButton(Text.Get("gui.action.close"), Main: false, Shield: false, DismissResultAsync));
    }

    private StateView RebootView() => new(
        Text.Get("gui.chip.reboot"), Tone.Amber, Tone.Amber, 1, Icons.Restart, "",
        Text.Get("gui.reboot.title"),
        Text.Get(_steps?.Operation switch
        {
            OperationKind.Hard => "gui.reboot.hard",
            OperationKind.Restore => "gui.reboot.restore",
            _ => "gui.reboot.soft"
        }),
        new PrimaryButton(Text.Get("gui.action.gotIt"), Main: false, Shield: false, DismissResultAsync));

    private StateView FailedView()
    {
        if (_quick)
        {
            // The restore without permission did not work: offer the old restart, which asks for it.
            return new StateView(
                Text.Get("gui.chip.error"), Tone.Red, Tone.Red, 1, Icons.Alert, "",
                Text.Get("gui.failed.soft"),
                Text.Get("gui.failed.quick"),
                RestartButton(main: true));
        }

        var titleKey = _steps?.Operation switch
        {
            OperationKind.Hard => "gui.failed.hard",
            OperationKind.Restore => "gui.failed.restore",
            _ => "gui.failed.soft"
        };

        return new StateView(
            Text.Get("gui.chip.error"), Tone.Red, Tone.Red, 1, Icons.Alert, "",
            Text.Get(titleKey),
            Text.Get("gui.failed.desc"),
            new PrimaryButton(Text.Get("gui.action.close"), Main: false, Shield: false, DismissResultAsync));
    }

    private static string Seconds(TimeSpan elapsed)
        => Text.Format("gui.ring.seconds", Math.Max(1, (int)Math.Round(elapsed.TotalSeconds)));
}
