using CommunityToolkit.Mvvm.ComponentModel;
using VIDEOit.App.Localization;

namespace VIDEOit.App.ViewModels;

/// <summary>Anything a combo box shows: label and an optional tag (language code for the flags).</summary>
public interface IChoice
{
    string Label { get; }

    string? Tag { get; }
}

/// <summary>
/// Combo box entry whose label follows the UI language. The list itself is never replaced on a language switch – replacing
/// ItemsSource would reset the selection and bounce values between view and view model.
/// </summary>
public sealed class LocChoice<T> : ObservableObject, IChoice
{
    private readonly string? _key;
    private readonly string? _fixed;

    public LocChoice(T value, string key, bool localized = true)
    {
        Value = value;
        if (localized)
        {
            _key = key;
            Loc.LanguageChanged += () => OnPropertyChanged(nameof(Label));
        }
        else
        {
            _fixed = key;
        }
    }

    public T Value { get; }

    /// <summary>Value as text (language code for the flag icons).</summary>
    public string? Tag => Value?.ToString();

    public string Label => _fixed ?? Loc.T(_key!);
}
