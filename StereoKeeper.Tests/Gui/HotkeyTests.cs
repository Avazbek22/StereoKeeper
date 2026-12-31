using Avalonia.Input;
using StereoKeeper.Gui.Model;
using StereoKeeper.Gui.Services;
using StereoKeeper.Gui.ViewModels;
using Xunit;
using static StereoKeeper.Tests.Gui.Fixtures;

namespace StereoKeeper.Tests.Gui;

public sealed class HotkeyBindingTests
{
    [Theory]
    [InlineData("Ctrl+Alt+S", HotkeyModifiers.Control | HotkeyModifiers.Alt, (uint)'S', "Ctrl+Alt+S")]
    [InlineData("ctrl + shift + f9", HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x78u, "Ctrl+Shift+F9")]
    [InlineData("Win+Alt+0", HotkeyModifiers.Alt | HotkeyModifiers.Win, (uint)'0', "Alt+Win+0")]
    [InlineData("Control+Space", HotkeyModifiers.Control, 0x20u, "Ctrl+Space")]
    public void ValidStringsParseAndFormatCanonically(string raw, HotkeyModifiers modifiers, uint virtualKey, string expected)
    {
        Assert.True(HotkeyBinding.TryParse(raw, out var binding));
        Assert.Equal(modifiers, binding.Modifiers);
        Assert.Equal(virtualKey, binding.VirtualKey);
        Assert.Equal(expected, binding.Format());
        Assert.Equal((uint)modifiers | HotkeyBinding.NoRepeatFlag, binding.NativeModifiers);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("S")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+UnknownKey")]
    [InlineData("Hyper+S")]
    public void InvalidStringsAreRejected(string? raw)
    {
        Assert.False(HotkeyBinding.TryParse(raw, out _));
    }

    [Fact]
    public void AvaloniaKeyInputRequiresModifierAndSupportedKey()
    {
        Assert.Null(HotkeyBinding.FromKeyInput(Key.S, KeyModifiers.None));
        Assert.Null(HotkeyBinding.FromKeyInput(Key.LeftCtrl, KeyModifiers.Control));

        var binding = HotkeyBinding.FromKeyInput(Key.R, KeyModifiers.Control | KeyModifiers.Alt);
        Assert.NotNull(binding);
        Assert.Equal("Ctrl+Alt+R", binding.Value.Format());
    }
}

[Collection(PanelTests.Name)]
public sealed class HotkeyPanelTests
{
    [Fact]
    public Task SavedHotkeyRegistersOnStartupAndTriggersRestoreWhenPressed() => Ui.RunAsync(async () =>
    {
        var auto = new FakeAutoStereo();
        var hotkey = new FakeGlobalHotkey();
        var harness = new PanelHarness { Auto = auto, Hotkey = hotkey };
        harness.Settings.Save(new GuiSettings { AutoStereo = false, RestoreHotkey = "Ctrl+Alt+S" });
        var panel = harness.Create(CallMode("Discord"));

        Assert.True(panel.HasHotkeySetting);
        Assert.Equal("Ctrl+Alt+S", panel.HotkeyDisplayText);
        Assert.True(panel.CanClearHotkey);
        Assert.Equal("Ctrl+Alt+S", hotkey.Registered?.Format());

        hotkey.Press();
        await Task.Yield();

        Assert.Equal(1, auto.RestoreCalls);
        Assert.Empty(harness.Runner.Calls);
    });

    [Fact]
    public Task CapturingAndApplyingAHotkeySavesAndRegistersIt() => Ui.RunAsync(() =>
    {
        var hotkey = new FakeGlobalHotkey();
        var harness = new PanelHarness { Hotkey = hotkey };
        var panel = harness.Create(Stereo());

        Assert.Equal("Off", panel.HotkeyDisplayText);
        Assert.False(panel.CanClearHotkey);

        panel.BeginHotkeyCaptureCommand.Execute(null);
        Assert.True(panel.IsRecordingHotkey);
        Assert.Equal("Press keys…", panel.HotkeyDisplayText);

        var binding = HotkeyBinding.FromKeyInput(Key.F8, KeyModifiers.Control | KeyModifiers.Shift)!.Value;
        Assert.True(panel.ApplyHotkey(binding));

        Assert.False(panel.IsRecordingHotkey);
        Assert.Equal("Ctrl+Shift+F8", panel.HotkeyDisplayText);
        Assert.Equal("Ctrl+Shift+F8", harness.Settings.Stored.RestoreHotkey);
        Assert.Equal(binding, hotkey.Registered);
        Assert.True(panel.CanClearHotkey);
    });

    [Fact]
    public Task ConflictingHotkeyShowsWarningAndKeepsPreviousBinding() => Ui.RunAsync(() =>
    {
        var hotkey = new FakeGlobalHotkey();
        var harness = new PanelHarness { Hotkey = hotkey };
        harness.Settings.Save(new GuiSettings { RestoreHotkey = "Ctrl+Alt+S" });
        var panel = harness.Create(Stereo());

        hotkey.RejectNext = true;
        var conflict = HotkeyBinding.FromKeyInput(Key.S, KeyModifiers.Control | KeyModifiers.Shift)!.Value;
        Assert.False(panel.ApplyHotkey(conflict));

        Assert.Equal("Already used by another app", panel.HotkeyCaption);
        Assert.Equal("Ctrl+Alt+S", panel.HotkeyDisplayText);
        Assert.Equal("Ctrl+Alt+S", hotkey.Registered?.Format());
        Assert.Equal("Ctrl+Alt+S", harness.Settings.Stored.RestoreHotkey);
    });

    [Fact]
    public Task ClearingHotkeyUnregistersAndPersistsNull() => Ui.RunAsync(() =>
    {
        var hotkey = new FakeGlobalHotkey();
        var harness = new PanelHarness { Hotkey = hotkey };
        harness.Settings.Save(new GuiSettings { RestoreHotkey = "Ctrl+Alt+S" });
        var panel = harness.Create(Stereo());

        panel.ClearHotkeyCommand.Execute(null);

        Assert.Null(hotkey.Registered);
        Assert.Null(harness.Settings.Stored.RestoreHotkey);
        Assert.Equal("Off", panel.HotkeyDisplayText);
        Assert.False(panel.CanClearHotkey);
    });

    [Fact]
    public Task LeavingSettingsOrHidingPanelCancelsHotkeyCapture() => Ui.RunAsync(() =>
    {
        var hotkey = new FakeGlobalHotkey();
        var harness = new PanelHarness { Hotkey = hotkey };
        var panel = harness.Create(Stereo());

        panel.Page = FlyoutPage.Settings;
        panel.BeginHotkeyCaptureCommand.Execute(null);
        Assert.True(panel.IsRecordingHotkey);

        panel.Page = FlyoutPage.Main;
        Assert.False(panel.IsRecordingHotkey);

        panel.Page = FlyoutPage.Settings;
        panel.BeginHotkeyCaptureCommand.Execute(null);
        panel.OnHidden();
        Assert.False(panel.IsRecordingHotkey);
    });
}
