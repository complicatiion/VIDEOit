using Avalonia;
using Avalonia.Controls;

namespace VIDEOit.App.Controls;

/// <summary>
/// Three children: left, centre, right. The centre child is centred on the whole width – not on the space between the sides –
/// and only moves aside (or shrinks) when it would overlap one of them. The sides always get their full size.
/// </summary>
public sealed class CenteredBar : Panel
{
    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<CenteredBar, double>(nameof(Gap), 10);

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    private (Control? Left, Control? Centre, Control? Right) Parts() =>
        (Children.Count > 0 ? Children[0] : null, Children.Count > 1 ? Children[1] : null, Children.Count > 2 ? Children[2] : null);

    protected override Size MeasureOverride(Size availableSize)
    {
        var (left, centre, right) = Parts();
        left?.Measure(availableSize);
        right?.Measure(availableSize);
        var sides = (left?.DesiredSize.Width ?? 0) + (right?.DesiredSize.Width ?? 0) + 2 * Gap;
        var room = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : Math.Max(0, availableSize.Width - sides);
        centre?.Measure(new Size(room, availableSize.Height));
        var height = Math.Max(left?.DesiredSize.Height ?? 0, Math.Max(right?.DesiredSize.Height ?? 0, centre?.DesiredSize.Height ?? 0));
        var width = double.IsInfinity(availableSize.Width) ? sides + (centre?.DesiredSize.Width ?? 0) : availableSize.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (left, centre, right) = Parts();
        var lw = left?.DesiredSize.Width ?? 0;
        var rw = right?.DesiredSize.Width ?? 0;
        left?.Arrange(new Rect(0, 0, lw, finalSize.Height));
        right?.Arrange(new Rect(Math.Max(lw, finalSize.Width - rw), 0, rw, finalSize.Height));
        if (centre is not null)
        {
            var min = lw + Gap;
            var max = finalSize.Width - rw - Gap;
            var cw = Math.Min(centre.DesiredSize.Width, Math.Max(0, max - min));
            var x = Math.Clamp((finalSize.Width - cw) / 2, min, Math.Max(min, max - cw));
            centre.Arrange(new Rect(x, 0, cw, finalSize.Height));
        }

        return finalSize;
    }
}
