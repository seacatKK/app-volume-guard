using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using VolumeGuard.App.UI;
using VolumeGuard.Guard;
using Application = System.Windows.Application;

namespace VolumeGuard.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly VolumeGuardService _service;
    private readonly GuardSettings _settings;
    private readonly DispatcherTimer _saveTimer;
    private GuardSnapshot? _snap;
    private string _summaryText = "正在启动…";
    private string _footerText = "";
    private string _deviceText = "";
    private RangePreset? _selectedPreset;
    private double _lastBandMin = double.NaN;
    private double _lastBandMax = double.NaN;
    private string? _notice;
    private long _noticeUntil;

    public MainViewModel(VolumeGuardService service, GuardSettings settings)
    {
        _service = service;
        _settings = settings;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            _settings.Save();
        };

        EnableAllCommand = new RelayCommand(() => SetAll(AppControlMode.Auto));
        DisableAllCommand = new RelayCommand(() => SetAll(AppControlMode.Off));
        ResetAllCommand = new RelayCommand(() => _service.RestoreAll("已重置全部应用", includeAll: true));
        OpenSettingsCommand = new RelayCommand(() => ((App)Application.Current).OpenSettings());
        ManagePresetsCommand = new RelayCommand(() => ((App)Application.Current).OpenPresetManager());

        RefreshPresets();
    }

    public ObservableCollection<AppRowViewModel> Apps { get; } = new();
    public ObservableCollection<RangePreset> Presets { get; } = new();
    public ObservableCollection<PresetOption> PresetOptions { get; } = new();

    public RangePreset? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (value == null || ReferenceEquals(_selectedPreset, value)) return;
            _selectedPreset = value;
            OnPropertyChanged();
            NotifyBand();
            OnPropertyChanged(nameof(DefaultPresetName));
        }
    }

    public string DefaultPresetName => _settings.GetDefaultPreset().Name;

    public bool Auto
    {
        get => _service.AutoAdjust;
        set
        {
            if (_service.AutoAdjust == value) return;
            _service.SetAuto(value);
            _settings.StartMonitoring = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SummaryText));
            AutoChanged?.Invoke();
        }
    }

    public double MinDb
    {
        get => _selectedPreset?.MinDb ?? _settings.GetDefaultPreset().MinDb;
        set
        {
            if (_selectedPreset == null) return;
            double v = Math.Round(value * 2) / 2;
            if (Math.Abs(v - _selectedPreset.MinDb) < 0.001) return;
            _selectedPreset.MinDb = v;
            if (_selectedPreset.MaxDb - _selectedPreset.MinDb < 2)
                _selectedPreset.MaxDb = _selectedPreset.MinDb + 2;
            _selectedPreset.Normalize();
            NotifyBand();
            SaveDebounced();
        }
    }

    public double MaxDb
    {
        get => _selectedPreset?.MaxDb ?? _settings.GetDefaultPreset().MaxDb;
        set
        {
            if (_selectedPreset == null) return;
            double v = Math.Round(value * 2) / 2;
            if (Math.Abs(v - _selectedPreset.MaxDb) < 0.001) return;
            _selectedPreset.MaxDb = v;
            if (_selectedPreset.MaxDb - _selectedPreset.MinDb < 2)
                _selectedPreset.MinDb = _selectedPreset.MaxDb - 2;
            _selectedPreset.Normalize();
            NotifyBand();
            SaveDebounced();
        }
    }

    public string BandText => _selectedPreset == null
        ? "—"
        : $"{_selectedPreset.MinDb:F0} … {_selectedPreset.MaxDb:F0} dB";

    public bool TrayFallbackActive { get; set; }

    public string SummaryText { get => _summaryText; private set => Set(ref _summaryText, value); }
    public string FooterText { get => _footerText; private set => Set(ref _footerText, value); }
    public string DeviceText { get => _deviceText; private set => Set(ref _deviceText, value); }
    public bool HasApps => Apps.Count > 0;

    public ICommand EnableAllCommand { get; }
    public ICommand DisableAllCommand { get; }
    public ICommand ResetAllCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand ManagePresetsCommand { get; }

    public event Action? AutoChanged;

    public void Tick()
    {
        var snap = _service.Poll();
        _snap = snap;

        if (Auto != snap.Auto)
        {
            OnPropertyChanged(nameof(Auto));
            AutoChanged?.Invoke();
        }

        SyncBandFromSettings();
        UpdateApps(snap);

        SummaryText = BuildSummary(snap);
        if (_notice != null && Environment.TickCount64 < _noticeUntil)
        {
            FooterText = _notice;
        }
        else
        {
            _notice = null;
            string closeHint = _settings.CloseToTray ? "关闭窗口缩到托盘" : "关闭窗口退出程序";
            FooterText = TrayFallbackActive
                ? "托盘图标不可用：关闭窗口会最小化到任务栏 · Ctrl+Alt+Shift+V 打开"
                : snap.LastAction == null
                    ? closeHint + " · 按 Ctrl+Alt+Shift+V 随时打开"
                    : "最近 · " + snap.LastAction;
        }
        DeviceText = snap.Error ?? snap.DeviceName;
    }

    public void NotifyAutoChanged()
    {
        OnPropertyChanged(nameof(Auto));
        OnPropertyChanged(nameof(SummaryText));
    }

    /// <summary>底部临时提示（托盘降级等情况），优先于普通提示显示 30 秒。</summary>
    public void SetNotice(string text)
    {
        _notice = text;
        _noticeUntil = Environment.TickCount64 + 30_000;
        FooterText = text;
    }

    public void SyncFromSettings()
    {
        SyncBandFromSettings();
        OnPropertyChanged(nameof(SummaryText));
    }

    private void SyncBandFromSettings()
    {
        if (_selectedPreset == null) return;
        if (Math.Abs(_lastBandMin - _selectedPreset.MinDb) < 0.001 &&
            Math.Abs(_lastBandMax - _selectedPreset.MaxDb) < 0.001) return;
        _lastBandMin = _selectedPreset.MinDb;
        _lastBandMax = _selectedPreset.MaxDb;
        OnPropertyChanged(nameof(MinDb));
        OnPropertyChanged(nameof(MaxDb));
        OnPropertyChanged(nameof(BandText));
    }

    private string BuildSummary(GuardSnapshot snap)
    {
        if (snap.Apps.Count == 0)
            return snap.Auto ? "等待应用开始播放声音…" : "监控已暂停";

        int enabled = snap.Apps.Count(a => a.Mode is AppControlMode.Auto or AppControlMode.LimitOnly);
        int normal = snap.Apps.Count(a => a.Status is AppStatus.InBand or AppStatus.LimitOk);
        string state = snap.Auto ? "正在监控" : "监控已暂停";
        return $"{state} · {enabled} 个应用参与 · {normal} 个正常 · {snap.DeviceName}";
    }

    private void UpdateApps(GuardSnapshot snap)
    {
        int before = Apps.Count;
        var wanted = snap.Apps.Select(a => a.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 先移除已经退出的应用，保留现有行的控件状态，避免整表重建闪烁
        for (int i = Apps.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(Apps[i].Key)) Apps.RemoveAt(i);
        }

        var byKey = Apps.ToDictionary(a => a.Key, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < snap.Apps.Count; i++)
        {
            var a = snap.Apps[i];
            if (!byKey.TryGetValue(a.Key, out var row))
            {
                row = new AppRowViewModel(
                    a,
                    PresetOptions,
                    SetAppMode,
                    key => _service.ResetApp(key),
                    SetAppPreset);
                byKey[a.Key] = row;
                Apps.Insert(i, row);
            }
            else
            {
                int current = Apps.IndexOf(row);
                if (current != i) Apps.Move(current, i);
            }
            row.Update(a);
        }

        if (Apps.Count != before) OnPropertyChanged(nameof(HasApps));
    }

    private void SetAppMode(string key, AppControlMode mode) => _service.SetAppMode(key, mode);

    private void SetAll(AppControlMode mode)
    {
        if (_snap == null) return;
        foreach (var a in _snap.Apps) _service.SetAppMode(a.Key, mode);
    }

    private void SetAppPreset(string key, string? presetId)
    {
        _settings.SetAppPreset(key, presetId);
        _settings.Save();
    }

    private void NotifyBand()
    {
        _lastBandMin = _selectedPreset?.MinDb ?? double.NaN;
        _lastBandMax = _selectedPreset?.MaxDb ?? double.NaN;
        OnPropertyChanged(nameof(MinDb));
        OnPropertyChanged(nameof(MaxDb));
        OnPropertyChanged(nameof(BandText));
    }

    /// <summary>预设管理窗口关闭后调用：重建下拉项和每个应用行，不改变默认预设。</summary>
    public void RefreshPresets()
    {
        string? keepId = _selectedPreset?.Id;
        _settings.Normalize();

        Presets.Clear();
        foreach (var p in _settings.Presets) Presets.Add(p);

        _selectedPreset = Presets.FirstOrDefault(p => p.Id == keepId)
                          ?? Presets.FirstOrDefault(p => p.Id == _settings.DefaultPresetId)
                          ?? Presets.FirstOrDefault();
        NotifyBand();
        OnPropertyChanged(nameof(SelectedPreset));
        OnPropertyChanged(nameof(DefaultPresetName));

        RebuildPresetOptions();

        if (_snap != null)
        {
            Apps.Clear();
            UpdateApps(_snap);
        }
        else
        {
            Apps.Clear();
            OnPropertyChanged(nameof(HasApps));
        }
    }

    private void RebuildPresetOptions()
    {
        PresetOptions.Clear();
        var def = _settings.GetDefaultPreset();
        PresetOptions.Add(new PresetOption(
            "",
            "跟随默认",
            $"{def.Name} · {def.MinDb:F0} … {def.MaxDb:F0} dB"));
        foreach (var p in _settings.Presets)
        {
            PresetOptions.Add(new PresetOption(
                p.Id,
                p.Name,
                $"{p.MinDb:F0} … {p.MaxDb:F0} dB"));
        }
    }

    private void SaveDebounced()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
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
