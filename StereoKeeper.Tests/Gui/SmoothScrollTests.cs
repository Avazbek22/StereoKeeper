using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StereoKeeper.Gui;
using StereoKeeper.Gui.Controls;
using StereoKeeper.Gui.Services;
using Xunit;
using static StereoKeeper.Tests.Gui.Fixtures;

namespace StereoKeeper.Tests.Gui;

public sealed class SmoothScrollTests
{
    [Fact]
    public Task AWheelNotchGlidesToItsTarget() => Ui.RunAsync(() =>
    {
        var (window, scroll) = OpenOverflowingPanel();

        window.MouseWheel(Center(scroll, window), new Vector(0, -1));
        Frames(1);
        var first = scroll.Offset.Y;
        Frames(40);

        Assert.InRange(first, 0.1, SmoothScroll.Step - 0.1);
        Assert.Equal(Math.Min(SmoothScroll.Step, Max(scroll)), scroll.Offset.Y, 3);
        window.Close();
    });

    [Fact]
    public Task TheGlideStopsAtTheEnd() => Ui.RunAsync(() =>
    {
        var (window, scroll) = OpenOverflowingPanel();

        for (var notch = 0; notch < 10; notch++)
            window.MouseWheel(Center(scroll, window), new Vector(0, -1));
        Frames(60);

        Assert.Equal(Max(scroll), scroll.Offset.Y, 3);

        for (var notch = 0; notch < 10; notch++)
            window.MouseWheel(Center(scroll, window), new Vector(0, 1));
        Frames(60);

        Assert.Equal(0, scroll.Offset.Y, 3);
        window.Close();
    });

    [Fact]
    public Task MovingTheContentOtherwiseStopsTheGlide() => Ui.RunAsync(() =>
    {
        var (window, scroll) = OpenOverflowingPanel();

        window.MouseWheel(Center(scroll, window), new Vector(0, -1));
        Frames(1);
        scroll.Offset = scroll.Offset.WithY(0);
        Frames(40);

        Assert.Equal(0, scroll.Offset.Y, 3);
        window.Close();
    });

    [Fact]
    public Task TheThumbCanBeGrabbedAcrossTheWholeStripAndDragged() => Ui.RunAsync(() =>
    {
        var (window, scroll) = OpenOverflowingPanel();
        var (bar, thumb) = Parts(scroll);

        // The left edge of the strip, well outside the thin visible bar.
        var grab = thumb.TranslatePoint(new Point(1, thumb.Bounds.Height / 2), window)!.Value;
        window.MouseMove(grab);
        window.MouseDown(grab, MouseButton.Left);
        Frames(15);

        // Dragged far to the left of the strip: the bar stays wide while it is held.
        window.MouseMove(grab + new Point(-150, 60));
        Frames(15);
        var whileDragged = Bar(thumb).Bounds.Width;
        window.MouseUp(grab + new Point(-150, 60), MouseButton.Left);
        Frames(15);

        Assert.True(scroll.Offset.Y > 0, "Dragging the thumb should scroll.");
        Assert.Equal(8, whileDragged, 1);
        Assert.True(bar.Bounds.Width >= 14);
        window.Close();
    });

    [Fact]
    public Task HoveringTheStripWidensTheBar() => Ui.RunAsync(() =>
    {
        var (window, scroll) = OpenOverflowingPanel();
        var (bar, thumb) = Parts(scroll);
        var before = Bar(thumb).Bounds.Width;

        window.MouseMove(bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height - 4), window)!.Value);
        Frames(20);

        Assert.Equal(4, before, 1);
        Assert.Equal(8, Bar(thumb).Bounds.Width, 1);
        window.Close();
    });

    [Fact]
    public Task AClickBelowTheThumbPagesDown() => Ui.RunAsync(() =>
    {
        var (window, scroll) = OpenOverflowingPanel();
        var (bar, _) = Parts(scroll);

        var below = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height - 3), window)!.Value;
        window.MouseMove(below);
        window.MouseDown(below, MouseButton.Left);
        window.MouseUp(below, MouseButton.Left);
        Frames(10);

        Assert.True(scroll.Offset.Y > 0, "A click on the track below the thumb should scroll down.");
        window.Close();
    });

    private static (ScrollBar Bar, Thumb Thumb) Parts(ScrollViewer scroll)
    {
        var bar = scroll.GetVisualDescendants().OfType<ScrollBar>().First(candidate => candidate.Orientation == Orientation.Vertical);
        return (bar, bar.GetVisualDescendants().OfType<Thumb>().Single());
    }

    private static Border Bar(Thumb thumb) => thumb.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "bar");

    /// <summary>The call state with automatic restore is taller than the panel.</summary>
    private static (FlyoutWindow Window, ScrollViewer Scroll) OpenOverflowingPanel()
    {
        var harness = new PanelHarness { Auto = new FakeAutoStereo() };
        harness.Settings.Save(new GuiSettings { AutoStereo = true });
        var window = new FlyoutWindow { DataContext = harness.Create(CallMode("Discord", "Google Chrome")) };
        window.Show();
        Frames(30);
        var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().First(candidate => candidate.IsEffectivelyVisible);
        Assert.True(Max(scroll) > 0, "The panel should overflow for this test.");
        return (window, scroll);
    }

    private static double Max(ScrollViewer scroll) => scroll.Extent.Height - scroll.Viewport.Height;

    private static Point Center(ScrollViewer scroll, Window window)
        => scroll.TranslatePoint(new Point(scroll.Bounds.Width / 2, scroll.Bounds.Height / 2), window)!.Value;

    private static void Frames(int count)
    {
        for (var tick = 0; tick < count; tick++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(16);
        }
    }
}
