using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace StereoKeeper.Gui.Controls;

/// <summary>
/// Makes the mouse wheel glide instead of jumping: each notch moves the target, and the offset eases
/// towards it on every rendered frame. Dragging the scroll bar, the keyboard or a page click stop the
/// glide at once, so the two never fight.
/// </summary>
public static class SmoothScroll
{
    /// <summary>Distance of one wheel notch, DIPs.</summary>
    internal const double Step = 64;

    /// <summary>Time constant of the easing: about 95 % of the way after three of these.</summary>
    private const double TimeConstantSeconds = 0.06;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(SmoothScroll));

    private static readonly ConditionalWeakTable<ScrollViewer, Glide> Glides = new();

    static SmoothScroll()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(ScrollViewer scrollViewer) => scrollViewer.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ScrollViewer scrollViewer, bool value) => scrollViewer.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(ScrollViewer scrollViewer, AvaloniaPropertyChangedEventArgs e)
    {
        scrollViewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnWheel);
        scrollViewer.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
        scrollViewer.RemoveHandler(InputElement.KeyDownEvent, OnPressed);

        if (e.NewValue is true)
        {
            scrollViewer.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
            scrollViewer.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            scrollViewer.AddHandler(InputElement.KeyDownEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        }
    }

    private static void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        // Shift and Ctrl mean horizontal scrolling or zoom elsewhere; keep the default for them.
        if (sender is not ScrollViewer scrollViewer || e.Delta.Y == 0 || e.KeyModifiers != KeyModifiers.None)
            return;

        var max = MaxOffset(scrollViewer);
        if (max <= 0 || InsideScrollableChild(scrollViewer, e.Source as Visual))
            return;

        var glide = Glides.GetOrCreateValue(scrollViewer);
        if (!glide.Running)
            glide.Target = scrollViewer.Offset.Y;

        glide.Target = Math.Clamp(glide.Target - (e.Delta.Y * Step), 0, max);
        e.Handled = true;

        if (glide.Running)
            return;

        var topLevel = TopLevel.GetTopLevel(scrollViewer);
        if (topLevel is null)
        {
            scrollViewer.Offset = scrollViewer.Offset.WithY(glide.Target);
            return;
        }

        glide.Running = true;
        glide.LastSet = scrollViewer.Offset.Y;
        glide.LastFrame = null;
        topLevel.RequestAnimationFrame(time => Frame(scrollViewer, topLevel, glide, time));
    }

    private static void OnPressed(object? sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer scrollViewer && Glides.TryGetValue(scrollViewer, out var glide))
            glide.Running = false;
    }

    private static void Frame(ScrollViewer scrollViewer, TopLevel topLevel, Glide glide, TimeSpan time)
    {
        if (!glide.Running)
            return;

        var current = scrollViewer.Offset.Y;

        // Something else moved the content (the thumb, the keyboard, a page click): let it win.
        if (Math.Abs(current - glide.LastSet) > 1)
        {
            glide.Running = false;
            return;
        }

        // The content may have shrunk since the wheel set the target.
        glide.Target = Math.Clamp(glide.Target, 0, MaxOffset(scrollViewer));

        var elapsed = glide.LastFrame is { } last ? (time - last).TotalSeconds : 1.0 / 60;
        glide.LastFrame = time;
        var share = 1 - Math.Exp(-Math.Clamp(elapsed, 0, 0.1) / TimeConstantSeconds);

        var remaining = glide.Target - current;
        var next = Math.Abs(remaining) < 0.5 ? glide.Target : current + (remaining * share);
        scrollViewer.Offset = scrollViewer.Offset.WithY(next);
        glide.LastSet = scrollViewer.Offset.Y;

        if (next == glide.Target)
        {
            glide.Running = false;
            return;
        }

        topLevel.RequestAnimationFrame(frameTime => Frame(scrollViewer, topLevel, glide, frameTime));
    }

    private static double MaxOffset(ScrollViewer scrollViewer)
        => Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);

    /// <summary>
    /// The wheel tunnels through this viewer first; a list inside it that can scroll itself gets the
    /// wheel instead, as it would without the glide.
    /// </summary>
    private static bool InsideScrollableChild(ScrollViewer scrollViewer, Visual? source)
    {
        for (var visual = source; visual is not null && visual != scrollViewer; visual = visual.GetVisualParent())
        {
            if (visual is ScrollViewer inner && MaxOffset(inner) > 0)
                return true;
        }

        return false;
    }

    private sealed class Glide
    {
        public double Target { get; set; }
        public double LastSet { get; set; }
        public TimeSpan? LastFrame { get; set; }
        public bool Running { get; set; }
    }
}
