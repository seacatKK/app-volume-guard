using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using VolumeGuard.App.UI;
using VolumeGuard.Guard;

namespace VolumeGuard.App.ViewModels;

public sealed class AppRowViewModel : INotifyPropertyChanged
{
    private static readonly Dictionary<AppStatus, (Brush Bar, Brush Bg, Brush Fg)> Palette = BuildPalette();

    private readonly Action<string, AppControlMode> _setMode;
    private readonly Action<string, string?> _setPreset;
    private readonly IReadOnlyList<PresetOption> _presetOptions;
    private bool _suppressPreset;
    private bool _suppressMode;

    private string _name = "";
    private string _subText = "";
    private string _statusText = "";
    private string _volumeText = "";
    private string _dbText = "";
    private double _levelDb = -96, _avgDb = -96, _bandMin = -28, _bandMax = -18;
    private PresetOption? _selectedPreset;
    private ModeOption _selectedMode = ModeOption.All[0];
    private Brush _barBrush = Brushes.Gray;
    private Brush _statusBg = Brushes.Transparent;
    private Brush _statusFg = Brushes.Gray;

    public AppRowViewModel(
        AppView view,
        IReadOnlyList<PresetOption> presetOptions,
        Action<string, AppControlMode> setMode,
        Action<string> reset,
        Action<string, string?> setPreset)
    {
        Key = view.Key;
        _setMode = setMode;
        _setPreset = setPreset;
        _presetOptions = presetOptions;
        Icon = IconCache.Get(view.Path, view.Name);
        ResetCommand = new RelayCommand(_ => reset(Key));
        Update(view);
    }

    public string Key { get; }
    public ImageSource Icon { get; }
    public ICommand ResetCommand { get; }
    public IReadOnlyList<PresetOption> PresetOptions => _presetOptions;
    public IReadOnlyList<ModeOption> Modes => ModeOption.All;

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string SubText { get => _subText; private set => Set(ref _subText, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string VolumeText { get => _volumeText; private set => Set(ref _volumeText, value); }
    public string DbText { get => _dbText; private set => Set(ref _dbText, value); }
    public double LevelDb { get => _levelDb; private set => Set(ref _levelDb, value); }
    public double AvgDb { get => _avgDb; private set => Set(ref _avgDb, value); }
    public double BandMinDb { get => _bandMin; private set => Set(ref _bandMin, value); }
    public double BandMaxDb { get => _bandMax; private set => Set(ref _bandMax, value); }
    public Brush BarBrush { get => _barBrush; private set => Set(ref _barBrush, value); }
    public Brush StatusBg { get => _statusBg; private set => Set(ref _statusBg, value); }
    public Brush StatusFg { get => _statusFg; private set => Set(ref _statusFg, value); }

    public ModeOption SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (value == null || ReferenceEquals(_selectedMode, value)) return;
            _selectedMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PresetEnabled));
            OnPropertyChanged(nameof(ControlMode));
            if (!_suppressMode) _setMode(Key, value.Mode);
        }
    }

    public bool PresetEnabled =>
        _selectedMode.Mode is AppControlMode.Auto or AppControlMode.LimitOnly;

    public AppControlMode ControlMode => _selectedMode.Mode;

    public PresetOption? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (value == null || ReferenceEquals(_selectedPreset, value)) return;
            _selectedPreset = value;
            OnPropertyChanged();
            if (!_suppressPreset) _setPreset(Key, value.Id);
        }
    }

    public void Update(AppView v)
    {
        Name = v.Name;
        SubText = $"PID {v.ProcessId}" +
                  (v.SessionCount > 1 ? $" · {v.SessionCount} 个会话" : "") +
                  (v.Muted ? " · 已静音" : "");
        StatusText = v.StatusText;
        VolumeText = $"{v.Volume * 100:F0}%";
        DbText = v.AvgDb <= -90 ? "—" : $"{v.AvgDb:F0} dB";
        LevelDb = v.LevelDb;
        AvgDb = v.AvgDb;
        BandMinDb = v.BandMinDb;
        BandMaxDb = v.BandMaxDb;

        var mode = Modes.FirstOrDefault(m => m.Mode == v.Mode) ?? Modes[0];
        if (!ReferenceEquals(mode, _selectedMode))
        {
            _suppressMode = true;
            SelectedMode = mode;
            _suppressMode = false;
        }

        string explicitId = v.SelectedPresetId ?? "";
        var option = _presetOptions.FirstOrDefault(o => o.Id == explicitId)
                     ?? _presetOptions.FirstOrDefault();
        if (option != null && !ReferenceEquals(option, _selectedPreset))
        {
            _suppressPreset = true;
            SelectedPreset = option;
            _suppressPreset = false;
        }

        var (bar, bg, fg) = Palette[v.Status];
        BarBrush = bar;
        StatusBg = bg;
        StatusFg = fg;
    }

    private static Dictionary<AppStatus, (Brush, Brush, Brush)> BuildPalette()
    {
        static Brush B(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        static Brush Bg(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(Color.FromArgb(0x22, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        var green = "#4ADE80";
        var amber = "#FBBF24";
        var red = "#F87171";
        var orange = "#FB923C";
        var slate = "#64748B";
        var dark = "#7C8799";
        var violet = "#A78BFA";

        return new Dictionary<AppStatus, (Brush, Brush, Brush)>
        {
            [AppStatus.InBand] = (B(green), Bg(green), B(green)),
            [AppStatus.Low] = (B(amber), Bg(amber), B(amber)),
            [AppStatus.LowPending] = (B(amber), Bg(amber), B(amber)),
            [AppStatus.High] = (B(red), Bg(red), B(red)),
            [AppStatus.LimitOk] = (B(green), Bg(green), B(green)),
            [AppStatus.LimitPending] = (B(amber), Bg(amber), B(amber)),
            [AppStatus.Fixed] = (B(slate), Bg(slate), B(slate)),
            [AppStatus.Off] = (B(dark), Bg(dark), B(dark)),
            [AppStatus.BoostLimited] = (B(orange), Bg(orange), B(orange)),
            [AppStatus.CutLimited] = (B(orange), Bg(orange), B(orange)),
            [AppStatus.Silent] = (B(slate), Bg(slate), B(slate)),
            [AppStatus.Muted] = (B(slate), Bg(slate), B(slate)),
            [AppStatus.Disabled] = (B(dark), Bg(dark), B(dark)),
            [AppStatus.Paused] = (B(slate), Bg(slate), B(slate)),
            [AppStatus.NoMeter] = (B(violet), Bg(violet), B(violet)),
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
