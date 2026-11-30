using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VIDEOit.Core.Media;

namespace VIDEOit.App.Controls;

/// <summary>
/// Seek bar of the player: played part in the accent color, chapter marks, a knob on hover/drag and a time pill above the mouse.
/// Dragging seeks fast to keyframes (throttled), releasing seeks frame exact. While dragging, the bar ignores position updates
/// from the player, so the knob stays under the mouse.
/// </summary>
public sealed class SeekBar : Control, Avalonia.Rendering.ICustomHitTest
{
    /// <summary>Extra grab area above and below the control (into the existing spacing): the thin bar is easy to hit.</summary>
    public const double GrabExtra = 6;

    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<SeekBar, double>(nameof(Duration));
    public static readonly StyledProperty<double> PositionProperty = AvaloniaProperty.Register<SeekBar, double>(nameof(Position));
    public static readonly StyledProperty<IReadOnlyList<double>?> MarksProperty = AvaloniaProperty.Register<SeekBar, IReadOnlyList<double>?>(nameof(Marks));
    public static readonly StyledProperty<bool> ShowPreviewProperty = AvaloniaProperty.Register<SeekBar, bool>(nameof(ShowPreview), true);
    public static readonly StyledProperty<IImage?> PreviewImageProperty = AvaloniaProperty.Register<SeekBar, IImage?>(nameof(PreviewImage));

    private const double TrackHeight = 4;
    private const double TrackHeightHover = 6;
    private bool _hover;
    private bool _dragging;
    private double _hoverX;
    private double _dragPosition;
    private long _lastDragSeek;

    static SeekBar()
    {
        AffectsRender<SeekBar>(DurationProperty, PositionProperty, MarksProperty, PreviewImageProperty);
        FocusableProperty.OverrideDefaultValue<SeekBar>(false);
        CursorProperty.OverrideDefaultValue<SeekBar>(new Cursor(StandardCursorType.Hand));
    }

    public SeekBar()
    {
        Height = 24;
        ClipToBounds = false;
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public double Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    /// <summary>Chapter start times (seconds).</summary>
    public IReadOnlyList<double>? Marks
    {
        get => GetValue(MarksProperty);
        set => SetValue(MarksProperty, value);
    }

    public bool ShowPreview
    {
        get => GetValue(ShowPreviewProperty);
        set => SetValue(ShowPreviewProperty, value);
    }

    /// <summary>Frame under the mouse (set by the window from the hover preview); null = time pill only.</summary>
    public IImage? PreviewImage
    {
        get => GetValue(PreviewImageProperty);
        set => SetValue(PreviewImageProperty, value);
    }

    /// <summary>Time under the mouse while hovering or dragging; null when the mouse leaves.</summary>
    public event Action<double?>? HoverTimeChanged;

    public bool IsDragging => _dragging;

    /// <summary>Seek to seconds; final = mouse released (frame exact), otherwise while dragging (keyframes).</summary>
    public event Action<double, bool>? SeekRequested;

    private double Left => 8;

    private double Usable => Math.Max(1, Bounds.Width - 16);

    private double TimeAt(double x) => Duration <= 0 ? 0 : Math.Clamp((x - Left) / Usable, 0, 1) * Duration;

    private double XAt(double time) => Left + (Duration <= 0 ? 0 : Math.Clamp(time / Duration, 0, 1) * Usable);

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
        if (!_dragging)
        {
            HoverTimeChanged?.Invoke(null);
        }

        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _hoverX = e.GetPosition(this).X;
        if (Duration > 0)
        {
            HoverTimeChanged?.Invoke(TimeAt(_hoverX));
        }

        if (_dragging)
        {
            _dragPosition = TimeAt(_hoverX);
            // Keyframe seeks at most every 80 ms while dragging (network shares, large files).
            var now = Environment.TickCount64;
            if (now - _lastDragSeek > 80)
            {
                _lastDragSeek = now;
                SeekRequested?.Invoke(_dragPosition, false);
            }
        }

        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Duration <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        _hoverX = e.GetPosition(this).X;
        _dragPosition = TimeAt(_hoverX);
        _lastDragSeek = Environment.TickCount64;
        e.Pointer.Capture(this);
        SeekRequested?.Invoke(_dragPosition, false);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        e.Pointer.Capture(null);
        _dragPosition = TimeAt(e.GetPosition(this).X);
        SeekRequested?.Invoke(_dragPosition, true);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragging)
        {
            _dragging = false;
            SeekRequested?.Invoke(_dragPosition, true);
            InvalidateVisual();
        }
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    /// <summary>
    /// The whole height of the control plus <see cref="GrabExtra"/> above and below counts – not only the few drawn pixels of the
    /// bar. Only the horizontal position decides the time.
    /// </summary>
    public bool HitTest(Point point) =>
        IsEffectivelyVisible && point.X >= 0 && point.X <= Bounds.Width && point.Y >= -GrabExtra && point.Y <= Bounds.Height + GrabExtra;

    public override void Render(DrawingContext context)
    {
        // Transparent fill: the full height of the control is hit-testable everywhere (also for older hit testing paths).
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var cy = Bounds.Height / 2;
        var active = _hover || _dragging;
        var th = active ? TrackHeightHover : TrackHeight;
        var track = new Rect(Left, cy - th / 2, Usable, th);
        var accent = Brush("BrushAccent", Brushes.DodgerBlue);
        var rail = Brush("BrushSeekRail", new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)));
        context.DrawRectangle(rail, null, track, th / 2, th / 2);

        var shown = _dragging ? _dragPosition : Position;
        var x = XAt(shown);
        if (Duration > 0)
        {
            context.DrawRectangle(accent, null, new Rect(Left, track.Y, Math.Max(0, x - Left), th), th / 2, th / 2);
        }

        // Chapter marks: small gaps in the bar.
        if (Marks is { Count: > 0 } marks && Duration > 0)
        {
            var gap = Brush("BrushSeekMark", new SolidColorBrush(Color.FromArgb(200, 20, 20, 22)));
            foreach (var m in marks)
            {
                if (m <= 0.5 || m >= Duration - 0.5)
                {
                    continue;
                }

                var mx = XAt(m);
                context.DrawRectangle(gap, null, new Rect(mx - 1, track.Y - 1, 2, th + 2));
            }
        }

        if (active && Duration > 0)
        {
            var r = 7.0;
            context.DrawEllipse(Brushes.White, new Pen(accent, 2), new Point(x, cy), r, r);
        }

        // Time under the mouse: a pill above the bar (drawn outside the control's bounds).
        if (ShowPreview && active && Duration > 0)
        {
            var time = _dragging ? _dragPosition : TimeAt(_hoverX);
            var text = new FormattedText(TimeFormat.Format(time, Duration >= 3600), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 12, Brush("BrushTextPrimary", Brushes.White));
            var w = text.Width + 16;
            var h = text.Height + 8;
            var px = Math.Clamp((_dragging ? x : _hoverX) - w / 2, 0, Math.Max(0, Bounds.Width - w));
            var pill = new Rect(px, cy - th / 2 - h - 10, w, h);
            context.DrawRectangle(Brush("BrushPanel", Brushes.Black), new Pen(Brush("BrushBorder", Brushes.Gray), 1), pill, 6, 6);
            context.DrawText(text, new Point(pill.X + 8, pill.Y + 4));

            // Frame preview above the time pill.
            if (PreviewImage is { } image && image.Size.Width > 0)
            {
                var iw = image.Size.Width;
                var ih = image.Size.Height;
                var ix = Math.Clamp((_dragging ? x : _hoverX) - iw / 2, 0, Math.Max(0, Bounds.Width - iw));
                var frame = new Rect(ix, pill.Y - ih - 6, iw, ih);
                using (context.PushClip(new RoundedRect(frame, 6)))
                {
                    context.DrawImage(image, new Rect(image.Size), frame);
                }

                context.DrawRectangle(null, new Pen(Brush("BrushBorder", Brushes.Gray), 1), frame, 6, 6);
            }
        }
    }
}
