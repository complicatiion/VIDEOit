using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using VIDEOit.App.Services;

namespace VIDEOit.App.Controls;

/// <summary>Round (i) in the accent colour; the text is shown as tooltip. Hidden when "Show hints" is off.</summary>
public class HintIcon : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<HintIcon, string?>(nameof(Text));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    static HintIcon()
    {
        TextProperty.Changed.AddClassHandler<HintIcon>((h, e) => ToolTip.SetTip(h, e.NewValue));
    }

    public HintIcon()
    {
        IsVisible = AppServices.Settings.ShowHints;
        ToolTip.SetShowDelay(this, 150);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        IsVisible = AppServices.Settings.ShowHints;
        AppServices.SettingsChanged += Update;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        AppServices.SettingsChanged -= Update;
    }

    private void Update() => IsVisible = AppServices.Settings.ShowHints;
}
