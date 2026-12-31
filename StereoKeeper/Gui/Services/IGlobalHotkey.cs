using StereoKeeper.Gui.Model;

namespace StereoKeeper.Gui.Services;

/// <summary>Registers a single optional system-wide keyboard shortcut for restoring stereo.</summary>
public interface IGlobalHotkey
{
    /// <summary>Raised on the UI thread when the registered shortcut is pressed.</summary>
    event EventHandler? Pressed;

    /// <summary>
    /// Registers <paramref name="binding"/>, replacing any previous shortcut. Passing <c>null</c>
    /// unregisters the current shortcut and returns <c>true</c>. Returns <c>false</c> when Windows
    /// rejects the shortcut (typically because another app already owns it).
    /// </summary>
    bool TryRegister(HotkeyBinding? binding);
}
