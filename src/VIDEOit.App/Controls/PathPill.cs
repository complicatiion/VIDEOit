using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using System.Windows.Input;

namespace VIDEOit.App.Controls;

/// <summary>
/// A path in a pill: label, icon and the path text. Paths that do not fit scroll slowly back and forth while the pointer is
/// over the pill (no permanent marquee – calmer, and cheaper in remote sessions). Click opens the folder, right-click copies.
/// </summary>
public class PathPill : TemplatedControl
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<PathPill, string?>(nameof(Label));

    public static readonly StyledProperty<string?> PathProperty = AvaloniaProperty.Register<PathPill, string?>(nameof(Path));

    public static readonly StyledProperty<double> ScrollOffsetProperty = AvaloniaProperty.Register<PathPill, double>(nameof(ScrollOffset));

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? Path
    {
        get => GetValue(PathProperty);
        set => SetValue(PathProperty, value);
    }

    /// <summary>Horizontal offset of the text (negative = scrolled left).</summary>
    public double ScrollOffset
    {
        get => GetValue(ScrollOffsetProperty);
        set => SetValue(ScrollOffsetProperty, value);
    }

    public static readonly StyledProperty<ICommand?> OpenCommandProperty = AvaloniaProperty.Register<PathPill, ICommand?>(nameof(OpenCommand));

    public static readonly StyledProperty<ICommand?> CopyCommandProperty = AvaloniaProperty.Register<PathPill, ICommand?>(nameof(CopyCommand));

    /// <summary>Left click (parameter: the path).</summary>
    public ICommand? OpenCommand
    {
        get => GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    /// <summary>Right click (parameter: the path).</summary>
    public ICommand? CopyCommand
    {
        get => GetValue(CopyCommandProperty);
        set => SetValue(CopyCommandProperty, value);
    }

    private DispatcherTimer? _timer;
    private double _direction = -1;
    private int _pause;
    private Control? _text;
    private Control? _viewport;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _text = e.NameScope.Find<Control>("PART_Text");
        _viewport = e.NameScope.Find<Control>("PART_Viewport");
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        if (_text is null || _viewport is null || _text.Bounds.Width <= _viewport.Bounds.Width + 1)
        {
            return;
        }

        _direction = -1;
        _pause = 25;
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, Tick);
        _timer.Start();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _timer?.Stop();
        ScrollOffset = 0;
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_text is null || _viewport is null)
        {
            return;
        }

        if (_pause > 0)
        {
            _pause--;
            return;
        }

        var max = Math.Max(0, _text.Bounds.Width - _viewport.Bounds.Width);
        var next = ScrollOffset + _direction * 0.8;
        if (next <= -max || next >= 0)
        {
            next = Math.Clamp(next, -max, 0);
            _direction = -_direction;
            _pause = 45;
        }

        ScrollOffset = next;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (Path is not { Length: > 0 } path)
        {
            return;
        }

        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            CopyCommand?.Execute(path);
        }
        else if (e.InitialPressMouseButton == MouseButton.Left)
        {
            OpenCommand?.Execute(path);
        }
    }
}
