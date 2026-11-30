using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using VIDEOit.Core.Settings;
using VIDEOit.Platform.Windows.Native;

namespace VIDEOit.App.Services;

/// <summary>
/// Theme (Dark default, Light, System) and accent color (VIDEOit blue #3B82F6 or the Windows accent). The accent tokens are
/// computed for the active theme with contrast checks: marks/borders ≥ 3:1 against the background, white text on filled buttons
/// ≥ 4.5:1 – otherwise dark text (a yellow Windows accent stays readable).
/// </summary>
public static class ThemeService
{
    public static readonly Color Brand = Color.Parse("#3B82F6");

    private static readonly List<WeakReference<Window>> Windows = [];
    private static bool _hooked;

    public static void Apply()
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var settings = AppServices.Settings;
        app.RequestedThemeVariant = settings.Theme switch
        {
            ThemeModes.Light or ThemeModes.MicaLight => ThemeVariant.Light,
            ThemeModes.System => ThemeVariant.Default,
            _ => ThemeVariant.Dark
        };
        ApplyMicaResources(app);

        if (!_hooked)
        {
            _hooked = true;
            app.ActualThemeVariantChanged += (_, _) => UpdateAccent();
            if (app.PlatformSettings is { } platform)
            {
                platform.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(UpdateAccent);
            }
        }

        UpdateAccent();
    }

    private static Avalonia.Markup.Xaml.Styling.StyleInclude? _motion;

    /// <summary>Smooth transitions on/off: setting "Animations", reduced in remote sessions.</summary>
    public static bool MotionEnabled => AppServices.Settings.Animations && !AppServices.ReduceEffects && !SafeMode.IsOn;

    public static void ApplyMotion()
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        if (MotionEnabled)
        {
            if (_motion is null)
            {
                _motion = new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://VIDEOit/"))
                {
                    Source = new Uri("avares://VIDEOit/Theme/Motion.axaml")
                };
            }

            if (!app.Styles.Contains(_motion))
            {
                app.Styles.Add(_motion);
            }
        }
        else if (_motion is not null)
        {
            app.Styles.Remove(_motion);
        }
    }

    public static bool IsDark => Application.Current?.ActualThemeVariant != ThemeVariant.Light;

    private static void UpdateAccent()
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var dark = IsDark;
        Color baseColor = Brand;
        var useWindows = AppServices.Settings.UseWindowsAccent && app.PlatformSettings is not null;
        if (useWindows)
        {
            baseColor = app.PlatformSettings!.GetColorValues().AccentColor1;
        }

        var tokens = useWindows ? Derive(baseColor, dark) : BrandTokens(dark);
        var r = app.Resources;
        r["ColorAccent"] = tokens.Mark;
        r["BrushAccent"] = new SolidColorBrush(tokens.Mark);
        r["BrushAccentText"] = new SolidColorBrush(tokens.Text);
        r["BrushAccentFill"] = new SolidColorBrush(tokens.Fill);
        r["BrushAccentFillHover"] = new SolidColorBrush(tokens.Hover);
        r["BrushAccentFillPressed"] = new SolidColorBrush(tokens.Pressed);
        r["BrushOnAccent"] = new SolidColorBrush(tokens.OnFill);
        r["BrushAccentSoft"] = new SolidColorBrush(tokens.Soft);
        r["BrushAccentSelection"] = new SolidColorBrush(Color.FromArgb(dark ? (byte)70 : (byte)50, tokens.Mark.R, tokens.Mark.G, tokens.Mark.B));

        // Fluent controls (check boxes, radio buttons, sliders, toggle switches, selection) use the palette accent.
        foreach (var style in app.Styles)
        {
            if (style is FluentTheme fluent)
            {
                if (fluent.Palettes.TryGetValue(ThemeVariant.Dark, out var darkPalette))
                {
                    darkPalette.Accent = useWindows ? Derive(baseColor, true).Mark : BrandTokens(true).Mark;
                }

                if (fluent.Palettes.TryGetValue(ThemeVariant.Light, out var lightPalette))
                {
                    lightPalette.Accent = useWindows ? Derive(baseColor, false).Fill : BrandTokens(false).Fill;
                }
            }
        }

        RefreshTitleBars();
    }

    private readonly record struct AccentTokens(Color Mark, Color Text, Color Fill, Color Hover, Color Pressed, Color OnFill, Color Soft);

    private static AccentTokens BrandTokens(bool dark) => dark
        ? new AccentTokens(
            Color.Parse("#3B82F6"), Color.Parse("#60A5FA"), Color.Parse("#2563EB"), Color.Parse("#3B82F6"), Color.Parse("#1D4ED8"),
            Colors.White, Color.Parse("#1E2A44"))
        : new AccentTokens(
            Color.Parse("#2563EB"), Color.Parse("#1D4ED8"), Color.Parse("#2563EB"), Color.Parse("#1D4ED8"), Color.Parse("#1E40AF"),
            Colors.White, Color.Parse("#DBEAFE"));

    /// <summary>Accent tokens for any color (Windows accent).</summary>
    private static AccentTokens Derive(Color c, bool dark)
    {
        var background = dark ? Color.Parse("#202020") : Colors.White;
        var mark = c;
        for (var i = 0; i < 12 && Contrast(mark, background) < 3.0; i++)
        {
            mark = dark ? Mix(mark, Colors.White, 0.12) : Mix(mark, Colors.Black, 0.12);
        }

        var text = mark;
        for (var i = 0; i < 12 && Contrast(text, background) < 4.5; i++)
        {
            text = dark ? Mix(text, Colors.White, 0.1) : Mix(text, Colors.Black, 0.1);
        }

        var fill = c;
        var onFill = Contrast(Colors.White, fill) >= 4.5 ? Colors.White : Color.Parse("#111111");
        var hover = dark ? Mix(fill, Colors.White, 0.1) : Mix(fill, Colors.Black, 0.1);
        var pressed = dark ? Mix(fill, Colors.Black, 0.15) : Mix(fill, Colors.Black, 0.2);
        var soft = Mix(background, c, dark ? 0.2 : 0.15);
        return new AccentTokens(mark, text, fill, hover, pressed, onFill, soft);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    public static double Contrast(Color a, Color b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    // ------------------------------------------------------------------------------------------------ title bars

    /// <summary>Dark/light native frame (caption buttons, border) matching the theme.</summary>
    public static void Track(Window window)
    {
        Windows.Add(new WeakReference<Window>(window));
        window.Opened += (_, _) => ColorFrame(window);
        window.ActualThemeVariantChanged += (_, _) => ColorFrame(window);
    }

    public static void RefreshFrames() => RefreshTitleBars();

    private static void RefreshTitleBars()
    {
        Windows.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var reference in Windows)
        {
            if (reference.TryGetTarget(out var window) && window.IsVisible)
            {
                ColorFrame(window);
            }
        }
    }

    /// <summary>A Mica design is chosen.</summary>
    public static bool MicaRequested => AppServices.Settings.Theme is ThemeModes.MicaDark or ThemeModes.MicaLight;

    /// <summary>Mica can be shown: Windows 11 and a local session (Windows switches the material off in RDP/ICA).</summary>
    public static bool MicaAvailable => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && !AppServices.IsRemoteSession;

    /// <summary>Mica is shown: a Mica design, Windows 11 local session and the switch "transparency effects" (off by default).</summary>
    public static bool IsMica => MicaRequested && MicaAvailable && AppServices.Settings.TransparencyEffects;

    private static readonly string[] MicaKeys = ["BrushBar", "BrushCanvas", "BrushPanel", "BrushSurface"];

    /// <summary>
    /// Mica: bars become transparent and surfaces translucent so the material shows through; the video stays black. Without Mica
    /// the overrides are removed and the normal dark/light colours apply.
    /// </summary>
    private static void ApplyMicaResources(Application app)
    {
        foreach (var key in MicaKeys)
        {
            app.Resources.Remove(key);
        }

        if (IsMica)
        {
            var dark = AppServices.Settings.Theme == ThemeModes.MicaDark;
            app.Resources["BrushBar"] = new SolidColorBrush(Colors.Transparent);
            app.Resources["BrushCanvas"] = new SolidColorBrush(dark ? Color.FromArgb(0x40, 0x19, 0x19, 0x19) : Color.FromArgb(0x50, 0xF2, 0xF2, 0xF3));
            app.Resources["BrushPanel"] = new SolidColorBrush(dark ? Color.FromArgb(0xB4, 0x24, 0x24, 0x26) : Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF));
            app.Resources["BrushSurface"] = new SolidColorBrush(dark ? Color.FromArgb(0xA0, 0x2C, 0x2C, 0x2F) : Color.FromArgb(0xB4, 0xEE, 0xEE, 0xF1));
        }

        Windows.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var reference in Windows)
        {
            if (reference.TryGetTarget(out var window))
            {
                ApplyMaterial(window);
            }
        }
    }

    private static Style? _tooltipDelay;

    /// <summary>
    /// Tooltips: on/off (inherited by everything in the window, popups included) and the delay before they appear (default
    /// 1.5 s, so they do not pop up while the mouse only passes by).
    /// </summary>
    public static void ApplyTooltips(Window window)
    {
        var s = AppServices.Settings;
        ToolTip.SetServiceEnabled(window, s.ShowTooltips);
        if (ToolTip.ShowDelayProperty.Inherits)
        {
            ToolTip.SetShowDelay(window, s.TooltipDelay);
            return;
        }

        // Not inherited in this Avalonia version: one style for all controls of the application.
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        if (_tooltipDelay is not null)
        {
            app.Styles.Remove(_tooltipDelay);
        }

        _tooltipDelay = new Style(x => x.Is<Control>()) { Setters = { new Setter(ToolTip.ShowDelayProperty, s.TooltipDelay) } };
        app.Styles.Add(_tooltipDelay);
    }

    /// <summary>Window part of Mica: transparency hint and a transparent window background.</summary>
    public static void ApplyMaterial(Window window)
    {
        if (window.Classes.Contains("dialog"))
        {
            return;
        }

        if (IsMica)
        {
            window.TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None];
            window.Background = Brushes.Transparent;
        }
        else
        {
            window.TransparencyLevelHint = [WindowTransparencyLevel.None];
            window.ClearValue(TemplatedControl.BackgroundProperty);
        }
    }

    private static void ColorFrame(Window window)
    {
        ApplyMaterial(window);
        if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle()?.Handle is not { } hwnd)
        {
            return;
        }

        var dark = window.ActualThemeVariant != ThemeVariant.Light;
        var caption = window.TryFindResource("ColorBar", window.ActualThemeVariant, out var value) && value is Color c
            ? (c.R << 16) | (c.G << 8) | c.B
            : dark ? 0x202020 : 0xFAFAFA;
        var text = dark ? 0xF2F2F2 : 0x1A1A1C;
        DwmTitleBar.Apply(hwnd, caption, text, dark, IsMica);
    }
}
