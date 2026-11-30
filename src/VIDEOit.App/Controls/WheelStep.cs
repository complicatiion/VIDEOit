using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;

namespace VIDEOit.App.Controls;

/// <summary>Mouse wheel over a slider changes its value by <c>Step</c> (Ctrl: a fifth of it) – no dragging needed.</summary>
public static class WheelStep
{
    public static readonly AttachedProperty<double> StepProperty = AvaloniaProperty.RegisterAttached<Slider, double>("Step", typeof(WheelStep));

    static WheelStep()
    {
        StepProperty.Changed.AddClassHandler<Slider>((slider, e) =>
        {
            slider.PointerWheelChanged -= OnWheel;
            if (e.NewValue is double step && step > 0)
            {
                slider.PointerWheelChanged += OnWheel;
            }
        });
    }

    public static double GetStep(Slider s) => s.GetValue(StepProperty);

    public static void SetStep(Slider s, double value) => s.SetValue(StepProperty, value);

    private static void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (sender is not Slider slider || !slider.IsEffectivelyEnabled || e.Delta.Y == 0)
        {
            return;
        }

        var step = GetStep(slider);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            step = Math.Max(step / 5, 1);
        }

        slider.Value = Math.Clamp(slider.Value + Math.Sign(e.Delta.Y) * step, slider.Minimum, slider.Maximum);
        e.Handled = true;
    }
}

/// <summary>"+5", "0", "-3" for slider values.</summary>
public sealed class SignedConverter : IValueConverter
{
    public static readonly SignedConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d ? (Math.Round(d, 1) > 0 ? "+" : "") + Math.Round(d, 1).ToString("0.#", culture) : value?.ToString();

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
