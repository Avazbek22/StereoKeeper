using StereoKeeper.App;
using StereoKeeper.Localization;

namespace StereoKeeper.Gui.ViewModels;

/// <summary>
/// The fixed labels of the panel in the current language. A new instance replaces the old one on
/// a language change, which refreshes every label binding at once.
/// </summary>
public sealed class UiText
{
    public UiText()
        : this(PackageIdentity.IsPackaged)
    {
    }

    /// <param name="isStoreApp">
    /// The Microsoft Store build: Windows keeps its settings and log in the package folder and
    /// deletes them on uninstall, so the help must not tell the user to delete them by hand.
    /// </param>
    internal UiText(bool isStoreApp)
    {
        HelpSections =
        [
            Section("why"),
            Section("fix"),
            Section("auto"),
            Section("hard"),
            Section("choose"),
            Section("monoInUse"),
            Section("dropout"),
            Section("mic"),
            Section("paused"),
            Section("micGone"),
            Section("headphones"),
            Section("privacy"),
            Section("undo"),
            Section("safety"),
            new(
                Text.Get("gui.help.details.title"),
                Text.Get(isStoreApp ? "gui.help.details.storeBody" : "gui.help.details.body"),
                IsAside: true)
        ];
    }

    private static HelpSection Section(string name)
        => new(Text.Get($"gui.help.{name}.title"), Text.Get($"gui.help.{name}.body"));

    public string AppTitle { get; } = "StereoKeeper";
    public string Settings { get; } = Text.Get("gui.settings");
    public string Back { get; } = Text.Get("gui.back");
    public string AdminRequired { get; } = Text.Get("gui.adminRequired");

    public string HardTitle { get; } = Text.Get("gui.hardCard.title");
    public string AutoTitle { get; } = Text.Get("gui.autoCard.title");

    public string StepsTitle { get; } = Text.Get("gui.steps.title");
    public string MicTitle { get; } = Text.Get("gui.mic.title");
    public string MicRecording { get; } = Text.Get("gui.mic.recording");
    public string MicDefault { get; } = Text.Get("gui.mic.default");
    public string Change { get; } = Text.Get("gui.action.change");
    public string CopyReport { get; } = Text.Get("gui.copyReport");

    public string Version { get; } = Text.Format("gui.version", AppInfo.AppDisplayVersion);
    public string VersionNumber { get; } = AppInfo.AppDisplayVersion;
    public string Help { get; } = Text.Get("gui.help");
    public string Support { get; } = Text.Get("gui.support");

    public string General { get; } = Text.Get("gui.settings.general");
    public string Autostart { get; } = Text.Get("gui.settings.autostart");
    public string AutostartDescription { get; } = Text.Get("gui.settings.autostartDesc");
    public string Language { get; } = Text.Get("gui.settings.language");
    public string LanguageDescription { get; } = Text.Format("gui.settings.languageDesc", AppLanguageCatalog.All.Count);
    public string Hotkey { get; } = Text.Get("gui.settings.hotkey");
    public string HotkeyDescription { get; } = Text.Get("gui.settings.hotkeyDesc");
    public string HotkeyNone { get; } = Text.Get("gui.settings.hotkeyNone");
    public string HotkeyRecording { get; } = Text.Get("gui.settings.hotkeyRecording");
    public string HotkeyUnavailable { get; } = Text.Get("gui.settings.hotkeyUnavailable");
    public string HotkeyClear { get; } = Text.Get("gui.settings.hotkeyClear");
    public string Notifications { get; } = Text.Get("gui.settings.notifications");
    public string NotifyCall { get; } = Text.Get("gui.settings.notifyCall");
    public string NotifyMic { get; } = Text.Get("gui.settings.notifyMic");
    public string NotifyMicDescription { get; } = Text.Get("gui.settings.notifyMicDesc");
    public string NotifyRestored { get; } = Text.Get("gui.settings.notifyRestored");
    public string NotifyRestoredDescription { get; } = Text.Get("gui.settings.notifyRestoredDesc");
    public string About { get; } = Text.Get("gui.settings.about");
    public string VersionLabel { get; } = Text.Get("gui.settings.version");
    public string Diagnostics { get; } = Text.Get("gui.settings.diagnostics");
    public string DiagnosticsDescription { get; } = Text.Get("gui.settings.diagnosticsDesc");
    public string SourceCode { get; } = Text.Get("gui.settings.source");
    public string SupportProject { get; } = Text.Get("gui.settings.support");
    public string Quit { get; } = Text.Get("gui.settings.quit");

    public string HelpTitle { get; } = Text.Get("gui.help.title");
    public IReadOnlyList<HelpSection> HelpSections { get; }
}

/// <summary>A help card; an aside (technical details) is drawn quieter than the main answers.</summary>
public sealed record HelpSection(string Title, string Body, bool IsAside = false);
