using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;

namespace VIDEOit.App.Controls;

/// <summary>
/// Short hint in a small accent card with an X: closing it hides this hint for good (<c>DismissedHints</c> in the settings);
/// "Show hints" off hides all of them; Settings → "Show hints again" brings them back.
/// </summary>
public sealed class HintCard : Border
{
    public static readonly StyledProperty<string?> HintIdProperty =
        AvaloniaProperty.Register<HintCard, string?>(nameof(HintId));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<HintCard, string?>(nameof(Text));

    private readonly TextBlock _text;

    public HintCard()
    {
        Classes.Add("hintcard");
        _text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        _text.Classes.Add("small");
        var icon = new PathIcon { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
        icon.Classes.Add("accent");
        if (Application.Current?.TryFindResource("IconInformationOutline", out var info) == true && info is Geometry g)
        {
            icon.Data = g;
        }

        var close = new Button { VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(2) };
        close.Classes.Add("hintclose");
        if (Application.Current?.TryFindResource("IconClose", out var x) == true && x is Geometry xg)
        {
            close.Content = new PathIcon { Data = xg, Width = 10, Height = 10 };
        }

        ToolTip.SetTip(close, Loc.T("TipHintClose"));
        close.Click += (_, _) => Dismiss();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        grid.Children.Add(icon);
        Grid.SetColumn(_text, 1);
        grid.Children.Add(_text);
        Grid.SetColumn(close, 2);
        grid.Children.Add(close);
        Child = grid;
    }

    public string? HintId { get => GetValue(HintIdProperty); set => SetValue(HintIdProperty, value); }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>True when the hint is switched off (globally or this one).</summary>
    public static bool IsHidden(string? id)
    {
        var s = AppServices.Settings;
        return !s.ShowHints || (id is not null && Dismissed(s.DismissedHints).Contains(id));
    }

    internal static HashSet<string> Dismissed(string? list) =>
        new((list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    private void Dismiss()
    {
        if (HintId is { } id)
        {
            var set = Dismissed(AppServices.Settings.DismissedHints);
            set.Add(id);
            AppServices.Settings.DismissedHints = string.Join(',', set.Order(StringComparer.OrdinalIgnoreCase));
            AppServices.SaveSettings();
        }

        IsVisible = false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            _text.Text = change.NewValue as string;
        }
        else if (change.Property == HintIdProperty)
        {
            IsVisible = !IsHidden(HintId);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        IsVisible = !IsHidden(HintId);
        AppServices.SettingsChanged += Update;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        AppServices.SettingsChanged -= Update;
    }

    private void Update() => IsVisible = !IsHidden(HintId);
}
