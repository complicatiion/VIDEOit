using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VIDEOit.App.Controls;

/// <summary>Flat 2D flags for the language list (drawn, no emoji – Windows does not render flag emoji).</summary>
public class FlagIcon : Control
{
    public static readonly StyledProperty<string?> CodeProperty =
        AvaloniaProperty.Register<FlagIcon, string?>(nameof(Code));

    static FlagIcon()
    {
        AffectsRender<FlagIcon>(CodeProperty);
    }

    public FlagIcon()
    {
        Width = 22;
        Height = 15;
    }

    public string? Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    private static readonly IBrush Black = new SolidColorBrush(Color.Parse("#000000"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#DD0000"));
    private static readonly IBrush Gold = new SolidColorBrush(Color.Parse("#FFCE00"));
    private static readonly IBrush Navy = new SolidColorBrush(Color.Parse("#012169"));
    private static readonly IBrush White = Brushes.White;
    private static readonly IBrush UkRed = new SolidColorBrush(Color.Parse("#C8102E"));

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var clip = new RoundedRect(new Rect(0, 0, w, h), 2);
        if (Code == "auto")
        {
            DrawGlobe(context, w, h);
            return;
        }

        using (context.PushClip(clip))
        {
            switch (Code)
            {
                case "auto":
                    break;
                case "de":
                    context.FillRectangle(Black, new Rect(0, 0, w, h / 3));
                    context.FillRectangle(Red, new Rect(0, h / 3, w, h / 3 + 0.5));
                    context.FillRectangle(Gold, new Rect(0, 2 * h / 3, w, h / 3 + 0.5));
                    break;
                default:
                    DrawUnionJack(context, w, h);
                    break;
            }
        }
    }

    /// <summary>"Auto": a simple globe in the text color instead of a flag.</summary>
    private void DrawGlobe(DrawingContext c, double w, double h)
    {
        var brush = (this.FindResource("BrushTextSecondary") as IBrush) ?? Brushes.Gray;
        var pen = new Pen(brush, 1.2);
        var r = h / 2 - 0.6;
        var center = new Point(w / 2, h / 2);
        c.DrawEllipse(null, pen, center, r, r);
        c.DrawEllipse(null, pen, center, r * 0.45, r);
        c.DrawLine(pen, new Point(center.X - r, center.Y), new Point(center.X + r, center.Y));
    }

    private static void DrawUnionJack(DrawingContext c, double w, double h)
    {
        c.FillRectangle(Navy, new Rect(0, 0, w, h));
        var unit = h / 30; // the flag is 60 × 30 units
        var diagonal = new Pen(White, 6 * unit);
        c.DrawLine(diagonal, new Point(0, 0), new Point(w, h));
        c.DrawLine(diagonal, new Point(w, 0), new Point(0, h));
        var red = new Pen(UkRed, 2 * unit);
        c.DrawLine(red, new Point(0, 0), new Point(w, h));
        c.DrawLine(red, new Point(w, 0), new Point(0, h));
        c.FillRectangle(White, new Rect(w / 2 - 5 * unit, 0, 10 * unit, h));
        c.FillRectangle(White, new Rect(0, h / 2 - 5 * unit, w, 10 * unit));
        c.FillRectangle(UkRed, new Rect(w / 2 - 3 * unit, 0, 6 * unit, h));
        c.FillRectangle(UkRed, new Rect(0, h / 2 - 3 * unit, w, 6 * unit));
    }
}
