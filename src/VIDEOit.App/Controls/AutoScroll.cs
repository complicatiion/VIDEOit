using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace VIDEOit.App.Controls;

/// <summary>
/// Scrolling with the pressed mouse wheel, like in web browsers: middle click, then move the mouse up or down – the further away,
/// the faster. A second click (any button) or releasing after a drag ends it. Attached to every ScrollViewer by a style.
/// </summary>
public static class AutoScroll
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(AutoScroll));

    private sealed class State
    {
        public Point Origin;
        public Point Current;
        public bool Moved;
        public DispatcherTimer? Timer;
        public Cursor? PreviousCursor;
        public IPointer? Pointer;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, State> States = new();

    static AutoScroll()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>((viewer, e) =>
        {
            if (e.NewValue is true)
            {
                viewer.AddHandler(InputElement.PointerPressedEvent, OnPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                viewer.AddHandler(InputElement.PointerReleasedEvent, OnReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                viewer.AddHandler(InputElement.PointerMovedEvent, OnMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                viewer.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Stop(viewer));
            }
        });
    }

    public static bool GetIsEnabled(ScrollViewer v) => v.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ScrollViewer v, bool value) => v.SetValue(IsEnabledProperty, value);

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ScrollViewer viewer)
        {
            return;
        }

        if (States.TryGetValue(viewer, out var running) && running.Timer is not null)
        {
            // Any click ends a running auto-scroll.
            Stop(viewer);
            e.Handled = true;
            return;
        }

        var point = e.GetCurrentPoint(viewer);
        if (!point.Properties.IsMiddleButtonPressed || viewer.Extent.Height <= viewer.Viewport.Height + 1)
        {
            return;
        }

        var state = States.GetOrCreateValue(viewer);
        state.Origin = state.Current = point.Position;
        state.Moved = false;
        state.PreviousCursor = viewer.Cursor;
        viewer.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        e.Pointer.Capture(viewer);
        state.Pointer = e.Pointer;
        state.Timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick(viewer, state));
        state.Timer.Start();
        e.Handled = true;
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (sender is ScrollViewer viewer && States.TryGetValue(viewer, out var state) && state.Timer is not null)
        {
            state.Current = e.GetPosition(viewer);
            if (Math.Abs(state.Current.Y - state.Origin.Y) > 12)
            {
                state.Moved = true;
            }
        }
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Pressed, dragged, released: ends. Only clicked: keeps scrolling until the next click.
        if (sender is ScrollViewer viewer && e.InitialPressMouseButton == MouseButton.Middle && States.TryGetValue(viewer, out var state) &&
            state.Timer is not null && state.Moved)
        {
            Stop(viewer);
            e.Handled = true;
        }
    }

    private static void Tick(ScrollViewer viewer, State state)
    {
        var distance = state.Current.Y - state.Origin.Y;
        if (Math.Abs(distance) < 8)
        {
            return;
        }

        // Speed grows with the distance (pixels per frame).
        var speed = Math.Sign(distance) * Math.Min(80, Math.Pow((Math.Abs(distance) - 8) / 10, 1.4));
        var max = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
        viewer.Offset = viewer.Offset.WithY(Math.Clamp(viewer.Offset.Y + speed, 0, max));
    }

    private static void Stop(ScrollViewer viewer)
    {
        if (!States.TryGetValue(viewer, out var state) || state.Timer is null)
        {
            return;
        }

        state.Timer.Stop();
        state.Timer = null;
        state.Pointer?.Capture(null);
        state.Pointer = null;
        viewer.Cursor = state.PreviousCursor;
    }
}
