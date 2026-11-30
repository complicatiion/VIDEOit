using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VIDEOit.App.Localization;
using VIDEOit.App.Services;
using VIDEOit.Core.Audio;

namespace VIDEOit.App.ViewModels;

/// <summary>One equalizer band (10-band view).</summary>
public sealed partial class BandItem(EqualizerViewModel owner, int index) : ObservableObject
{
    public int Index { get; } = index;

    public string Label { get; } = AudioEffects.Frequencies[index] >= 1000
        ? (AudioEffects.Frequencies[index] / 1000).ToString(CultureInfo.InvariantCulture) + "k"
        : AudioEffects.Frequencies[index].ToString(CultureInfo.InvariantCulture);

    public double Gain
    {
        get => owner.Effects.Gains[Index];
        set
        {
            value = Math.Round(Math.Clamp(value, AudioEffects.MinGain, AudioEffects.MaxGain), 1);
            if (Math.Abs(owner.Effects.Gains[Index] - value) < 0.01)
            {
                return;
            }

            owner.Effects.Gains[Index] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GainText));
            owner.OnGainsChanged(this);
        }
    }

    public string GainText => (Gain > 0 ? "+" : "") + Gain.ToString("0.#", CultureInfo.CurrentCulture);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Gain));
        OnPropertyChanged(nameof(GainText));
    }
}

/// <summary>
/// Sound flyout: equalizer (3 sliders or 10 bands), presets, night mode. All windows share the settings; changes go live into
/// the audio chain of libmpv (filter commands, no rebuild) and are saved shortly after the last change.
/// </summary>
public sealed partial class EqualizerViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly DispatcherTimer _save;
    private bool _syncing;

    public EqualizerViewModel(MainViewModel main)
    {
        _main = main;
        var s = AppServices.Settings;
        Effects = new AudioEffects
        {
            EqualizerOn = s.EqualizerOn, Gains = AudioEffects.ParseGains(s.EqualizerGains), NightMode = s.NightMode, Limiter = s.VolumeLimiter
        };
        Bands = new ObservableCollection<BandItem>(Enumerable.Range(0, AudioEffects.Frequencies.Length).Select(i => new BandItem(this, i)));
        Presets = [.. EqualizerPresets.All.Select(p => new LocChoice<string>(p, "Eq" + p)), new LocChoice<string>(EqualizerPresets.Custom, "EqCustom")];
        _preset = Presets.First(p => p.Value == EqualizerPresets.Match(Effects.Gains));
        _save = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Save());
    }

    public AudioEffects Effects { get; }

    public ObservableCollection<BandItem> Bands { get; }

    public IReadOnlyList<LocChoice<string>> Presets { get; }

    public bool IsOn
    {
        get => Effects.EqualizerOn;
        set
        {
            if (Effects.EqualizerOn == value)
            {
                return;
            }

            Effects.EqualizerOn = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsActive));
            Changed();
        }
    }

    public bool NightMode
    {
        get => Effects.NightMode;
        set
        {
            if (Effects.NightMode == value)
            {
                return;
            }

            Effects.NightMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsActive));
            Changed();
        }
    }

    public bool Advanced
    {
        get => AppServices.Settings.EqualizerAdvanced;
        set
        {
            AppServices.Settings.EqualizerAdvanced = value;
            OnPropertyChanged();
            _save.Stop();
            _save.Start();
        }
    }

    /// <summary>Equalizer or night mode change the sound – the button shows an accent dot.</summary>
    public bool IsActive => Effects.EqualizerActive || Effects.NightMode;

    [ObservableProperty]
    private LocChoice<string>? _preset;

    partial void OnPresetChanged(LocChoice<string>? value)
    {
        if (_syncing || value is null || value.Value == EqualizerPresets.Custom)
        {
            return;
        }

        var gains = EqualizerPresets.Gains(value.Value);
        Array.Copy(gains, Effects.Gains, gains.Length);
        if (!Effects.EqualizerOn)
        {
            Effects.EqualizerOn = true;
            OnPropertyChanged(nameof(IsOn));
        }

        RefreshSliders();
        Changed();
    }

    public double Low
    {
        get => Math.Round(Effects.GroupGain(0), 1);
        set => SetGroup(0, value);
    }

    public double Mid
    {
        get => Math.Round(Effects.GroupGain(1), 1);
        set => SetGroup(1, value);
    }

    public double High
    {
        get => Math.Round(Effects.GroupGain(2), 1);
        set => SetGroup(2, value);
    }

    private void SetGroup(int group, double value)
    {
        if (Math.Abs(Effects.GroupGain(group) - value) < 0.05)
        {
            return;
        }

        Effects.SetGroupGain(group, value);
        RefreshSliders();
        SyncPreset();
        Changed();
    }

    internal void OnGainsChanged(BandItem band)
    {
        OnPropertyChanged(nameof(Low));
        OnPropertyChanged(nameof(Mid));
        OnPropertyChanged(nameof(High));
        SyncPreset();
        Changed();
    }

    private void SyncPreset()
    {
        _syncing = true;
        Preset = Presets.First(p => p.Value == EqualizerPresets.Match(Effects.Gains));
        _syncing = false;
    }

    private void RefreshSliders()
    {
        foreach (var b in Bands)
        {
            b.Refresh();
        }

        OnPropertyChanged(nameof(Low));
        OnPropertyChanged(nameof(Mid));
        OnPropertyChanged(nameof(High));
    }

    [RelayCommand]
    private void Reset()
    {
        Array.Clear(Effects.Gains);
        NightMode = false;
        RefreshSliders();
        SyncPreset();
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsActive));
        _main.ApplyAudio();
        _save.Stop();
        _save.Start();
    }

    /// <summary>Settings of another window arrived: take them over without writing them back.</summary>
    public void Reload()
    {
        var s = AppServices.Settings;
        Effects.EqualizerOn = s.EqualizerOn;
        Effects.NightMode = s.NightMode;
        Effects.Limiter = s.VolumeLimiter;
        var gains = AudioEffects.ParseGains(s.EqualizerGains);
        Array.Copy(gains, Effects.Gains, gains.Length);
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(NightMode));
        OnPropertyChanged(nameof(Advanced));
        RefreshSliders();
        SyncPreset();
        OnPropertyChanged(nameof(IsActive));
    }

    private void Save()
    {
        _save.Stop();
        var s = AppServices.Settings;
        s.EqualizerOn = Effects.EqualizerOn;
        s.NightMode = Effects.NightMode;
        s.EqualizerGains = AudioEffects.FormatGains(Effects.Gains);
        AppServices.SaveSettings();
    }

    public string Title => Loc.T("EqTitle");
}
