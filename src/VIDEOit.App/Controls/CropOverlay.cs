using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VIDEOit.Core.Editing;

namespace VIDEOit.App.Controls;

/// <summary>
/// Crop frame over the video: drag inside to move, the 8 handles to resize, outside to draw a new frame. Works in normalized
/// coordinates of the picture as shown (<see cref="PictureAspect"/> = width/height on screen); the edit panel converts them
/// into source pixels.
/// </summary>
public sealed class CropOverlay : Control
{
    public static readonly StyledProperty<NormRect> RectProperty =
        AvaloniaProperty.Register<CropOverlay, NormRect>(nameof(Rect), NormRect.Full, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<double> PictureAspectProperty = AvaloniaProperty.Register<CropOverlay, double>(nameof(PictureAspect), 16.0 / 9);

    /// <summary>Fixed aspect of the frame on screen (0 = free).</summary>
    public static readonly StyledProperty<double> LockedAspectProperty = AvaloniaProperty.Register<CropOverlay, double>(nameof(LockedAspect));

    private enum Grip { None, Move, Draw, L, T, R, B, TL, TR, BL, BR }

    private const double HandleSize = 10;
    private Grip _grip;
    private Point _start;
    private NormRect _startRect;

    static CropOverlay()
    {
        AffectsRender<CropOverlay>(RectProperty, PictureAspectProperty);
        FocusableProperty.OverrideDefaultValue<CropOverlay>(false);
    }

    public NormRect Rect
    {
        get => GetValue(RectProperty);
        set => SetValue(RectProperty, value);
    }

    public double PictureAspect
    {
        get => GetValue(PictureAspectProperty);
        set => SetValue(PictureAspectProperty, value);
    }

    public double LockedAspect
    {
        get => GetValue(LockedAspectProperty);
        set => SetValue(LockedAspectProperty, value);
    }

    /// <summary>Where the picture is drawn inside the control (letterboxed like the video).</summary>
    private Rect Picture
    {
        get
        {
            var b = Bounds;
            var aspect = PictureAspect > 0 ? PictureAspect : 16.0 / 9;
            var w = b.Width;
            var h = w / aspect;
            if (h > b.Height)
            {
                h = b.Height;
                w = h * aspect;
            }

            return new Rect((b.Width - w) / 2, (b.Height - h) / 2, w, h);
        }
    }

    private Rect ToScreen(NormRect r)
    {
        var p = Picture;
        return new Rect(p.X + r.X * p.Width, p.Y + r.Y * p.Height, r.Width * p.Width, r.Height * p.Height);
    }

    public override void Render(DrawingContext context)
    {
        // Transparent background: the whole control takes the pointer (drawing a new frame outside the old one).
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var p = Picture;
        var r = ToScreen(Rect);
        var dim = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        // Darken outside the frame (four bands).
        context.FillRectangle(dim, new Rect(p.X, p.Y, p.Width, Math.Max(0, r.Y - p.Y)));
        context.FillRectangle(dim, new Rect(p.X, r.Bottom, p.Width, Math.Max(0, p.Bottom - r.Bottom)));
        context.FillRectangle(dim, new Rect(p.X, r.Y, Math.Max(0, r.X - p.X), r.Height));
        context.FillRectangle(dim, new Rect(r.Right, r.Y, Math.Max(0, p.Right - r.Right), r.Height));

        var accent = Application.Current?.FindResource("BrushAccent") as IBrush ?? Brushes.White;
        var thin = new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 1);
        for (var i = 1; i <= 2; i++)
        {
            var x = r.X + r.Width * i / 3;
            var y = r.Y + r.Height * i / 3;
            context.DrawLine(thin, new Point(x, r.Y), new Point(x, r.Bottom));
            context.DrawLine(thin, new Point(r.X, y), new Point(r.Right, y));
        }

        context.DrawRectangle(null, new Pen(accent, 2), r);
        foreach (var (point, _) in Handles(r))
        {
            context.DrawRectangle(Brushes.White, new Pen(accent, 1.5), new Rect(point.X - HandleSize / 2, point.Y - HandleSize / 2, HandleSize, HandleSize), 2, 2);
        }
    }

    private static IEnumerable<(Point, Grip)> Handles(Rect r)
    {
        var cx = r.X + r.Width / 2;
        var cy = r.Y + r.Height / 2;
        yield return (r.TopLeft, Grip.TL);
        yield return (new Point(cx, r.Y), Grip.T);
        yield return (r.TopRight, Grip.TR);
        yield return (new Point(r.Right, cy), Grip.R);
        yield return (r.BottomRight, Grip.BR);
        yield return (new Point(cx, r.Bottom), Grip.B);
        yield return (r.BottomLeft, Grip.BL);
        yield return (new Point(r.X, cy), Grip.L);
    }

    private Grip HitTest(Point point)
    {
        var r = ToScreen(Rect);
        foreach (var (h, grip) in Handles(r))
        {
            if (Math.Abs(point.X - h.X) <= HandleSize && Math.Abs(point.Y - h.Y) <= HandleSize)
            {
                return grip;
            }
        }

        return r.Contains(point) ? Grip.Move : Picture.Contains(point) ? Grip.Draw : Grip.None;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_grip == Grip.None)
        {
            Cursor = new Cursor(HitTest(point) switch
            {
                Grip.Move => StandardCursorType.SizeAll,
                Grip.L or Grip.R => StandardCursorType.SizeWestEast,
                Grip.T or Grip.B => StandardCursorType.SizeNorthSouth,
                Grip.TL or Grip.BR => StandardCursorType.TopLeftCorner,
                Grip.TR or Grip.BL => StandardCursorType.TopRightCorner,
                Grip.Draw => StandardCursorType.Cross,
                _ => StandardCursorType.Arrow
            });
            return;
        }

        var p = Picture;
        if (p.Width <= 0 || p.Height <= 0)
        {
            return;
        }

        var dx = (point.X - _start.X) / p.Width;
        var dy = (point.Y - _start.Y) / p.Height;
        var s = _startRect;
        double left = s.X, top = s.Y, right = s.Right, bottom = s.Bottom;
        switch (_grip)
        {
            case Grip.Move:
                var moved = new NormRect(s.X + dx, s.Y + dy, s.Width, s.Height).Clamp();
                Rect = moved;
                e.Handled = true;
                return;
            case Grip.Draw:
                var nx = (_start.X - p.X) / p.Width;
                var ny = (_start.Y - p.Y) / p.Height;
                var cx = (point.X - p.X) / p.Width;
                var cy = (point.Y - p.Y) / p.Height;
                left = Math.Min(nx, cx);
                right = Math.Max(nx, cx);
                top = Math.Min(ny, cy);
                bottom = Math.Max(ny, cy);
                break;
            default:
                if (_grip is Grip.L or Grip.TL or Grip.BL)
                {
                    left = Math.Min(s.X + dx, right - 0.02);
                }

                if (_grip is Grip.R or Grip.TR or Grip.BR)
                {
                    right = Math.Max(s.Right + dx, left + 0.02);
                }

                if (_grip is Grip.T or Grip.TL or Grip.TR)
                {
                    top = Math.Min(s.Y + dy, bottom - 0.02);
                }

                if (_grip is Grip.B or Grip.BL or Grip.BR)
                {
                    bottom = Math.Max(s.Bottom + dy, top + 0.02);
                }

                break;
        }

        left = Math.Clamp(left, 0, 1);
        top = Math.Clamp(top, 0, 1);
        right = Math.Clamp(right, 0, 1);
        bottom = Math.Clamp(bottom, 0, 1);
        var rect = new NormRect(left, top, Math.Max(0.02, right - left), Math.Max(0.02, bottom - top));
        if (LockedAspect > 0)
        {
            rect = Lock(rect);
        }

        Rect = rect.Clamp();
        e.Handled = true;
    }

    /// <summary>Keeps the locked aspect: the dragged side decides, the opposite side stays where it is.</summary>
    private NormRect Lock(NormRect r)
    {
        var aspect = PictureAspect > 0 ? PictureAspect : 16.0 / 9;
        // In normalized units: width/height on screen = (w * aspect) / h.
        var vertical = _grip is Grip.T or Grip.B;
        double w = r.Width, h = r.Height;
        if (vertical)
        {
            w = h * LockedAspect / aspect;
        }
        else
        {
            h = w * aspect / LockedAspect;
        }

        if (w > 1)
        {
            w = 1;
            h = w * aspect / LockedAspect;
        }

        if (h > 1)
        {
            h = 1;
            w = h * LockedAspect / aspect;
        }

        var x = _grip is Grip.L or Grip.TL or Grip.BL ? r.Right - w : r.X;
        var y = _grip is Grip.T or Grip.TL or Grip.TR ? r.Bottom - h : r.Y;
        return new NormRect(x, y, w, h);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _start = e.GetPosition(this);
        _grip = HitTest(_start);
        _startRect = Rect;
        if (_grip != Grip.None)
        {
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_grip != Grip.None)
        {
            _grip = Grip.None;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }
}
