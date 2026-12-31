using StereoKeeper.Gui;
using StereoKeeper.Gui.Services;
using Xunit;
using static StereoKeeper.Tests.Gui.Fixtures;

namespace StereoKeeper.Tests.Gui;

[Collection(PanelTests.Name)]
public sealed class TrayMenuTests
{
    [Fact]
    public Task AutoStereoItemReflectsEnabledAndCheckedState() => Ui.RunAsync(() =>
    {
        var auto = new FakeAutoStereo();
        var harness = new PanelHarness { Auto = auto };
        harness.Settings.Save(new GuiSettings { AutoStereo = true });
        var panel = harness.Create(Stereo());

        var onItem = Assert.Single(TrayController.BuildMenuItems(panel), item => item.Id == TrayController.MenuAuto);
        Assert.Equal("Restore stereo automatically", onItem.Text);
        Assert.True(onItem.Enabled);
        Assert.True(onItem.Checked);

        panel.ToggleAutoCommand.Execute(null);

        var offItem = Assert.Single(TrayController.BuildMenuItems(panel), item => item.Id == TrayController.MenuAuto);
        Assert.True(offItem.Enabled);
        Assert.False(offItem.Checked);
    });

    [Fact]
    public Task AutoStereoItemIsDisabledWhileAlwaysStereoIsOn() => Ui.RunAsync(() =>
    {
        var auto = new FakeAutoStereo();
        var harness = new PanelHarness { Auto = auto };
        harness.Settings.Save(new GuiSettings { AutoStereo = true });
        var panel = harness.Create(Hard());

        var item = Assert.Single(TrayController.BuildMenuItems(panel), entry => entry.Id == TrayController.MenuAuto);
        Assert.False(item.Enabled);
    });

    [Fact]
    public Task AutoStereoItemIsDisabledWhileAutoRestoreIsRunning() => Ui.RunAsync(() =>
    {
        var auto = new FakeAutoStereo();
        var harness = new PanelHarness { Auto = auto };
        harness.Settings.Save(new GuiSettings { AutoStereo = true });
        var panel = harness.Create(Stereo());

        auto.Set(new AutoStereoSnapshot(AutoStereoState.Restoring, [], Since: DateTime.UtcNow));

        var item = Assert.Single(TrayController.BuildMenuItems(panel), entry => entry.Id == TrayController.MenuAuto);
        Assert.False(item.Enabled);
    });

    [Fact]
    public Task AutoStereoItemIsOmittedWithoutAutoStereoController() => Ui.RunAsync(() =>
    {
        var harness = new PanelHarness();
        var panel = harness.Create(Stereo());

        Assert.DoesNotContain(TrayController.BuildMenuItems(panel), item => item.Id == TrayController.MenuAuto);
    });
}
