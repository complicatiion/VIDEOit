using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using VIDEOit.Core.Settings;

namespace VIDEOit.App.Controls;

/// <summary>
/// Corner choice as a picture: a small monitor with a round selector in each corner (kiosk logo, picture in picture start).
/// The chosen corner is filled with the accent colour; click a corner to choose it. Value: <see cref="Corners"/>.
/// </summary>
public sealed class CornerPicker : Control
{
    public static readonly StyledProperty<string> CornerProperty =
        AvaloniaProperty.Register<CornerPicker, string>(nameof(Corner), Corners.BottomRight, defaultBindingMode: BindingMode.TwoWay);

    private const double Dot = 9;
    private const double Inset = 14;

    static CornerPicker()
    {
        AffectsRender<CornerPicker>(CornerProperty, IsEnabledProperty);
        FocusableProperty.OverrideDefaultValue<CornerPicker>(true);
    }

    public CornerPicker()
    {
        Height = 120;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public string Corner
    {
        get => GetValue(CornerProperty);
        set => SetValue(CornerProperty, value);
    }

    /// <summary>Screen of the monitor (without the stand).</summary>
    private Rect ScreenRect => new(2, 2, Math.Max(0, Bounds.Width - 4), Math.Max(0, Bounds.Height - 26));

    private Point Centre(string corner)
    {
        var r = ScreenRect;
        var left = corner is Corners.TopLeft or Corners.BottomLeft;
        var top = corner is Corners.TopLeft or Corners.TopRight;
        return new Point(left ? r.X + Inset : r.Right - Inset, top ? r.Y + Inset : r.Bottom - Inset);
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : fallback;

    public override void Render(DrawingContext context)
    {
        var r = ScreenRect;
        if (r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        var border = new Pen(Brush("BrushBorder", Brushes.Gray), 1.5);
        var surface = Brush("BrushSurface", Brushes.DimGray);
        var accent = Brush("BrushAccent", Brushes.DodgerBlue);
        using (context.PushOpacity(IsEnabled ? 1 : 0.45))
        {
            // Monitor: screen, neck, foot.
            context.DrawRectangle(surface, border, r, 8, 8);
            var cx = r.Center.X;
            context.DrawRectangle(border.Brush, null, new Rect(cx - 4, r.Bottom, 8, 10));
            context.DrawRectangle(border.Brush, null, new Rect(cx - 30, r.Bottom + 10, 60, 4), 2, 2);

            // The chosen corner: a small "logo" area next to the dot.
            foreach (var corner in Corners.All)
            {
                var c = Centre(corner);
                var chosen = corner == Corner;
                if (chosen)
                {
                    var left = corner is Corners.TopLeft or Corners.BottomLeft;
                    var top = corner is Corners.TopLeft or Corners.TopRight;
                    var area = new Rect(left ? r.X + 4 : r.Right - 4 - r.Width * 0.32, top ? r.Y + 4 : r.Bottom - 4 - r.Height * 0.32,
                        r.Width * 0.32, r.Height * 0.32);
                    context.DrawRectangle(accent is ISolidColorBrush sb ? new SolidColorBrush(sb.Color, 0.18) : accent, null, area, 5, 5);
                }

                context.DrawEllipse(chosen ? accent : Brushes.Transparent, new Pen(chosen ? accent : border.Brush, 1.5), c, Dot, Dot);
                if (chosen)
                {
                    context.DrawEllipse(Brushes.White, null, c, 3, 3);
                }
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsEnabled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // The nearest corner of the screen wins (the whole quarter is clickable, not only the dot).
        var p = e.GetPosition(this);
        var r = ScreenRect;
        var left = p.X < r.Center.X;
        var top = p.Y < r.Center.Y;
        Corner = (left, top) switch
        {
            (true, true) => Corners.TopLeft,
            (false, true) => Corners.TopRight,
            (true, false) => Corners.BottomLeft,
            _ => Corners.BottomRight
        };
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var c = Corner;
        var left = c is Corners.TopLeft or Corners.BottomLeft;
        var top = c is Corners.TopLeft or Corners.TopRight;
        switch (e.Key)
        {
            case Key.Left: left = true; break;
            case Key.Right: left = false; break;
            case Key.Up: top = true; break;
            case Key.Down: top = false; break;
            default: return;
        }

        Corner = (left, top) switch
        {
            (true, true) => Corners.TopLeft,
            (false, true) => Corners.TopRight,
            (true, false) => Corners.BottomLeft,
            _ => Corners.BottomRight
        };
        e.Handled = true;
    }
}
