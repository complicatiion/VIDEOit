using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using VIDEOit.App.ViewModels;

namespace VIDEOit.App.Views;

/// <summary>Gallery page: tile size follows the window width (columns), rows are virtualised.</summary>
public partial class GalleryView : UserControl
{
    public const double Spacing = 12;
    private Vector _keepOffset;

    public static readonly StyledProperty<double> TileWidthProperty = AvaloniaProperty.Register<GalleryView, double>(nameof(TileWidth), 220);

    public static readonly StyledProperty<double> ThumbHeightProperty = AvaloniaProperty.Register<GalleryView, double>(nameof(ThumbHeight), 124);

    /// <summary>Summed sideways wheel deltas for one back / forward step (a precision touchpad swipe is several small steps).</summary>
    public const double SwipeThreshold = 3.0;

    public GalleryView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, (_, e) => _modifiers = e.KeyModifiers, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, OnGalleryKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        RowList.SizeChanged += (_, e) => Layout(e.NewSize.Width);
        // Ctrl+wheel and touchpad pinch (Windows sends it as Ctrl+wheel): tile size.
        AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) && DataContext is GalleryViewModel vm)
            {
                vm.TileSize += e.Delta.Y * 20;
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Two fingers sideways on the touchpad (or the tilt wheel): folder back / forward, like a browser. One gesture = one step:
        // the sideways deltas are summed up, after a step the gesture is spent until the fingers rest for a moment.
        var swipe = 0.0;
        var swipeSpent = false;
        var lastSwipe = DateTime.MinValue;
        AddHandler(PointerWheelChangedEvent, async (_, e) =>
        {
            if (e.Handled || DataContext is not GalleryViewModel vm || Math.Abs(e.Delta.X) <= Math.Abs(e.Delta.Y))
            {
                return;
            }

            e.Handled = true;
            var now = DateTime.UtcNow;
            if ((now - lastSwipe).TotalMilliseconds > 350)
            {
                swipe = 0;
                swipeSpent = false;
            }

            lastSwipe = now;
            swipe += e.Delta.X;
            if (swipeSpent || Math.Abs(swipe) < SwipeThreshold)
            {
                return;
            }

            swipeSpent = true;
            // Fingers to the right (positive X) = back, to the left = forward.
            await (swipe > 0 ? vm.BackCommand : vm.ForwardCommand).ExecuteAsync(null);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Mouse back / forward buttons: folder back / forward.
        AddHandler(PointerPressedEvent, async (_, e) =>
        {
            if (DataContext is not GalleryViewModel vm)
            {
                return;
            }

            var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
            if (kind is Avalonia.Input.PointerUpdateKind.XButton1Pressed or Avalonia.Input.PointerUpdateKind.XButton2Pressed)
            {
                e.Handled = true;
                await (kind == Avalonia.Input.PointerUpdateKind.XButton1Pressed ? vm.BackCommand : vm.ForwardCommand).ExecuteAsync(null);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Touch screen pinch: tile size relative to the size at the start of the gesture.
        GestureRecognizers.Add(new Avalonia.Input.PinchGestureRecognizer());
        double? pinchStart = null;
        AddHandler(Avalonia.Input.Gestures.PinchEvent, (_, e) =>
        {
            if (DataContext is GalleryViewModel vm)
            {
                pinchStart ??= vm.TileSize;
                vm.TileSize = pinchStart.Value * e.Scale;
                e.Handled = true;
            }
        });
        AddHandler(Avalonia.Input.Gestures.PinchEndedEvent, (_, _) => pinchStart = null);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is GalleryViewModel vm)
            {
                // The saved tile size applies at once (the first layout may have run before the view model was there).
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Layout(RowList.Bounds.Width), Avalonia.Threading.DispatcherPriority.Loaded);
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(GalleryViewModel.TileSize))
                    {
                        Layout(RowList.Bounds.Width);
                    }
                    else if (e.PropertyName == nameof(GalleryViewModel.HasSelection))
                    {
                        // While selecting, all check boxes show (style "UserControl.selecting").
                        Classes.Set("selecting", vm.HasSelection);
                    }
                };
                vm.RowsRebuilt += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (Scroller is { } sv)
                    {
                        sv.Offset = _keepOffset;
                    }
                }, Avalonia.Threading.DispatcherPriority.Loaded);
                vm.Rows.CollectionChanged += (_, _) =>
                {
                    if (Scroller is { } sv && sv.Offset != default)
                    {
                        _keepOffset = sv.Offset;
                    }
                };
            }
        };
    }

    private Avalonia.Input.KeyModifiers _modifiers;

    /// <summary>Tile click: Ctrl/Shift select (modifiers of the last pointer press or key), else open.</summary>
    private async void OnTileClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: GalleryItem item } && DataContext is GalleryViewModel vm)
        {
            var m = _modifiers;
            _modifiers = default;
            await vm.ClickAsync(item, m.HasFlag(Avalonia.Input.KeyModifiers.Control), m.HasFlag(Avalonia.Input.KeyModifiers.Shift));
        }
    }

    /// <summary>
    /// Keys of the gallery: arrows move between tiles (rows by the column count), Enter opens, Space selects, Ctrl+A all,
    /// Delete to the recycle bin, F2 renames. Esc (clear the selection) runs through the window.
    /// </summary>
    private async void OnGalleryKey(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (DataContext is not GalleryViewModel vm || e.Source is TextBox)
        {
            return;
        }

        _modifiers = e.KeyModifiers;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var item = focused?.DataContext as GalleryItem;
        var items = vm.Items;
        var index = item is null ? -1 : IndexOf(items, item);
        var ctrl = e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control);
        switch (e.Key)
        {
            case Avalonia.Input.Key.Left or Avalonia.Input.Key.Right or Avalonia.Input.Key.Up or Avalonia.Input.Key.Down when items.Count > 0:
            {
                var step = e.Key switch
                {
                    Avalonia.Input.Key.Left => -1,
                    Avalonia.Input.Key.Right => 1,
                    Avalonia.Input.Key.Up => -vm.Columns,
                    _ => vm.Columns
                };
                var next = index < 0 ? 0 : Math.Clamp(index + step, 0, items.Count - 1);
                FocusItem(vm, items[next]);
                if (e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift) && items[next].IsVideo)
                {
                    vm.SelectRange(items[next], true);
                }

                e.Handled = true;
                break;
            }
            case Avalonia.Input.Key.A when ctrl:
                vm.SelectAll();
                e.Handled = true;
                break;
            case Avalonia.Input.Key.Space when item is not null:
                vm.ToggleSelect(item);
                e.Handled = true;
                break;
            case Avalonia.Input.Key.Delete when item is not null || vm.HasSelection:
                e.Handled = true;
                await vm.DeleteSelectionAsync(item);
                break;
            case Avalonia.Input.Key.F2 when item is not null:
                e.Handled = true;
                await vm.RenameCommand.ExecuteAsync(item);
                break;
        }
    }

    private static int IndexOf(IReadOnlyList<GalleryItem> items, GalleryItem item)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], item))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Scrolls the row into view and gives its tile the keyboard focus.</summary>
    private void FocusItem(GalleryViewModel vm, GalleryItem item)
    {
        var row = IndexOf(vm.Items, item) / Math.Max(1, vm.Columns);
        RowList.ScrollIntoView(row);
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var tile = RowList.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.Classes.Contains("gallerytile") && ReferenceEquals(b.DataContext, item));
            tile?.Focus(Avalonia.Input.NavigationMethod.Directional);
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private ScrollViewer? Scroller => RowList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();

    public double TileWidth
    {
        get => GetValue(TileWidthProperty);
        set => SetValue(TileWidthProperty, value);
    }

    public double ThumbHeight
    {
        get => GetValue(ThumbHeightProperty);
        set => SetValue(ThumbHeightProperty, value);
    }

    private void Layout(double width)
    {
        // Room for the scroll bar; every tile has its spacing on the right.
        var minTile = (DataContext as GalleryViewModel)?.TileSize ?? 210;
        var usable = Math.Max(minTile, width - 24);
        var columns = Math.Max(1, (int)(usable / (minTile + Spacing)));
        TileWidth = Math.Floor(usable / columns - Spacing);
        ThumbHeight = Math.Round((TileWidth - 12) * 9 / 16);
        (DataContext as GalleryViewModel)?.SetColumns(columns);
    }
}
