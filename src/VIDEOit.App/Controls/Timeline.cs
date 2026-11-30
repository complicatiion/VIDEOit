using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VIDEOit.App.ViewModels;
using VIDEOit.Core.Media;

namespace VIDEOit.App.Controls;

/// <summary>
/// Trim timeline: a strip of thumbnails, removed parts darkened and hatched, cut markers (drag to move), the playhead and a time
/// pill under the mouse. Click seeks, dragging seeks continuously, right-click asks the window for the context menu
/// (scissors here, start/end point, remove/restore part, remove cut).
/// </summary>
public sealed class Timeline : Control
{
    public static readonly StyledProperty<TrimViewModel?> TrimProperty = AvaloniaProperty.Register<Timeline, TrimViewModel?>(nameof(Trim));
    public static readonly StyledProperty<double> PositionProperty = AvaloniaProperty.Register<Timeline, double>(nameof(Position));

    private const double Pad = 8;
    private const double CutHit = 6;
    private TrimViewModel? _attached;
    private bool _hover;
    private double _hoverX;
    private int _dragCut = -1;
    private bool _scrubbing;
    private long _lastScrub;
    private int _requested;

    static Timeline()
    {
        AffectsRender<Timeline>(PositionProperty, TrimProperty);
        FocusableProperty.OverrideDefaultValue<Timeline>(false);
    }

    public Timeline()
    {
        Height = 72;
        ClipToBounds = false;
    }

    public TrimViewModel? Trim
    {
        get => GetValue(TrimProperty);
        set => SetValue(TrimProperty, value);
    }

    public double Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    /// <summary>Seek request (seconds, final = released).</summary>
    public event Action<double, bool>? SeekRequested;

    /// <summary>Right-click: time under the mouse and the cut under the mouse (-1 = none).</summary>
    public event Action<double, int>? MenuRequested;

    public bool IsBusy => _dragCut >= 0 || _scrubbing;

    private double Duration => Trim?.Duration ?? 0;

    private Rect Strip => new(Pad, 14, Math.Max(1, Bounds.Width - 2 * Pad), Math.Max(1, Bounds.Height - 22));

    private double TimeAt(double x) => Duration <= 0 ? 0 : Math.Clamp((x - Strip.X) / Strip.Width, 0, 1) * Duration;

    private double XAt(double t) => Strip.X + (Duration <= 0 ? 0 : Math.Clamp(t / Duration, 0, 1) * Strip.Width);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TrimProperty)
        {
            if (_attached is not null)
            {
                _attached.DocumentChanged -= InvalidateVisual;
            }

            _attached = Trim;
            _requested = 0;
            if (_attached is not null)
            {
                _attached.DocumentChanged += InvalidateVisual;
                RequestThumbnails();
            }
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        RequestThumbnails();
    }

    private void RequestThumbnails()
    {
        if (Trim is null || Bounds.Width < 50)
        {
            return;
        }

        // One picture per ~110 px of strip; only asked again when the count really changes (window resized).
        var count = Math.Clamp((int)Math.Round(Strip.Width / 110), 2, 60);
        if (count != _requested)
        {
            _requested = count;
            Trim.RequestThumbnails(count);
        }
    }

    private int CutAt(double x)
    {
        if (Trim is null)
        {
            return -1;
        }

        var cuts = Trim.Document.Cuts;
        var best = -1;
        var bestDistance = CutHit;
        for (var i = 0; i < cuts.Count; i++)
        {
            var d = Math.Abs(XAt(cuts[i]) - x);
            if (d <= bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }

        return best;
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _hover = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = false;
        Cursor = Cursor.Default;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _hoverX = e.GetPosition(this).X;
        if (_dragCut >= 0 && Trim is { } trim)
        {
            trim.Document.MoveCut(_dragCut, TimeAt(_hoverX), record: false);
            Scrub(trim.Document.Cuts[_dragCut], false);
        }
        else if (_scrubbing)
        {
            Scrub(TimeAt(_hoverX), false);
        }
        else
        {
            Cursor = CutAt(_hoverX) >= 0 ? new Cursor(StandardCursorType.SizeWestEast) : new Cursor(StandardCursorType.Hand);
        }

        InvalidateVisual();
    }

    private void Scrub(double time, bool final)
    {
        var now = Environment.TickCount64;
        if (final || now - _lastScrub > 80)
        {
            _lastScrub = now;
            SeekRequested?.Invoke(time, final);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Trim is not { } trim || Duration <= 0)
        {
            return;
        }

        var point = e.GetCurrentPoint(this);
        var x = point.Position.X;
        if (point.Properties.IsRightButtonPressed)
        {
            MenuRequested?.Invoke(TimeAt(x), CutAt(x));
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var cut = CutAt(x);
        if (cut >= 0)
        {
            _dragCut = cut;
            trim.Document.BeginChange();
        }
        else
        {
            _scrubbing = true;
            Scrub(TimeAt(x), false);
        }

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragCut >= 0 && Trim is { } trim && _dragCut < trim.Document.Cuts.Count)
        {
            Scrub(trim.Document.Cuts[_dragCut], true);
        }
        else if (_scrubbing)
        {
            Scrub(TimeAt(e.GetPosition(this).X), true);
        }

        _dragCut = -1;
        _scrubbing = false;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragCut = -1;
        _scrubbing = false;
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    public override void Render(DrawingContext context)
    {
        if (Trim is not { } trim || Duration <= 0)
        {
            return;
        }

        var strip = Strip;
        var accent = Brush("BrushAccent", Brushes.DodgerBlue);
        context.DrawRectangle(Brush("BrushSurface", Brushes.DimGray), null, strip, 6, 6);

        // Thumbnails, each scaled to fill its share of the strip (cropped to the strip's height ratio).
        using (context.PushClip(new RoundedRect(strip, 6)))
        {
            var thumbs = trim.Thumbnails;
            if (thumbs.Count > 0)
            {
                var w = strip.Width / thumbs.Count;
                for (var i = 0; i < thumbs.Count; i++)
                {
                    var image = thumbs[i].Image;
                    var cell = new Rect(strip.X + i * w, strip.Y, w, strip.Height);
                    var size = image.Size;
                    var scale = Math.Max(cell.Width / size.Width, cell.Height / size.Height);
                    var src = new Rect((size.Width - cell.Width / scale) / 2, (size.Height - cell.Height / scale) / 2, cell.Width / scale, cell.Height / scale);
                    context.DrawImage(image, src, cell);
                }
            }

            // Removed parts: darkened and hatched, so they read as "gone" in both themes.
            var shade = new SolidColorBrush(Color.FromArgb(185, 12, 12, 14));
            var hatch = new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 1);
            foreach (var s in trim.Document.Segments)
            {
                if (s.Keep)
                {
                    continue;
                }

                var r = new Rect(XAt(s.Start), strip.Y, Math.Max(1, XAt(s.End) - XAt(s.Start)), strip.Height);
                context.DrawRectangle(shade, null, r);
                using (context.PushClip(r))
                {
                    for (var hx = r.X - strip.Height; hx < r.Right; hx += 8)
                    {
                        context.DrawLine(hatch, new Point(hx, r.Bottom), new Point(hx + strip.Height, r.Y));
                    }
                }
            }
        }

        // Kept parts: accent frame above and below.
        foreach (var (start, end) in trim.Document.KeptRanges)
        {
            var r = new Rect(XAt(start), strip.Y, Math.Max(1, XAt(end) - XAt(start)), strip.Height);
            context.DrawRectangle(null, new Pen(accent, 2), r.Deflate(1), 5, 5);
        }

        // Cuts: white line with a small tab on top (the drag handle).
        var cutPen = new Pen(Brushes.White, 2);
        var tab = Brush("BrushTextPrimary", Brushes.White);
        for (var i = 0; i < trim.Document.Cuts.Count; i++)
        {
            var x = XAt(trim.Document.Cuts[i]);
            var active = i == _dragCut || (_hover && _dragCut < 0 && CutAt(_hoverX) == i);
            context.DrawLine(cutPen, new Point(x, strip.Y - 4), new Point(x, strip.Bottom + 4));
            context.DrawRectangle(active ? accent : tab, null, new Rect(x - 5, strip.Y - 12, 10, 9), 2, 2);
        }

        // Playhead.
        var px = XAt(Position);
        context.DrawLine(new Pen(accent, 2), new Point(px, strip.Y - 6), new Point(px, strip.Bottom + 6));
        context.DrawEllipse(accent, null, new Point(px, strip.Bottom + 6), 4, 4);

        // Time under the mouse.
        if (_hover || _dragCut >= 0 || _scrubbing)
        {
            var time = _dragCut >= 0 && _dragCut < trim.Document.Cuts.Count ? trim.Document.Cuts[_dragCut] : TimeAt(_hoverX);
            var x = XAt(time);
            context.DrawLine(new Pen(Brush("BrushTextSecondary", Brushes.Gray), 1), new Point(x, strip.Y), new Point(x, strip.Bottom));
            var text = new FormattedText(TimeFormat.FormatShortPrecise(time), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 11, Brush("BrushTextPrimary", Brushes.White));
            var w = text.Width + 12;
            var pill = new Rect(Math.Clamp(x - w / 2, 0, Math.Max(0, Bounds.Width - w)), strip.Y - 34, w, text.Height + 6);
            context.DrawRectangle(Brush("BrushPanel", Brushes.Black), new Pen(Brush("BrushBorder", Brushes.Gray), 1), pill, 6, 6);
            context.DrawText(text, new Point(pill.X + 6, pill.Y + 3));
        }
    }
}
