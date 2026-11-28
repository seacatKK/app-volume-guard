using VolumeGuard.Audio;

namespace VolumeGuard.Guard;

public enum AppStatus
{
    InBand,
    Low,
    LowPending,
    High,
    LimitOk,
    LimitPending,
    Fixed,
    Off,
    Silent,
    Muted,
    Disabled,
    Paused,
    BoostLimited,
    CutLimited,
    NoMeter,
}

public sealed class AppView
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    public uint ProcessId { get; init; }
    public int SessionCount { get; init; }

    public bool Enabled { get; init; }
    public bool Active { get; init; }
    public bool Muted { get; init; }

    /// <summary>每个应用的控制模式。</summary>
    public AppControlMode Mode { get; init; } = AppControlMode.Auto;

    /// <summary>当前会话音量（0..1）。</summary>
    public double Volume { get; init; }

    /// <summary>刚采样的实际输出电平。</summary>
    public double LevelDb { get; init; }

    /// <summary>短时平均后的实际输出电平。</summary>
    public double AvgDb { get; init; }

    /// <summary>声源电平（不含会话音量）。</summary>
    public double SourceDb { get; init; }

    public double BandMinDb { get; init; }
    public double BandMaxDb { get; init; }

    /// <summary>实际生效的预设 Id / 名称。</summary>
    public string PresetId { get; init; } = "";
    public string PresetName { get; init; } = "";

    /// <summary>用户为该应用单独指定的预设 Id；空表示跟随默认预设。</summary>
    public string SelectedPresetId { get; init; } = "";

    public AppStatus Status { get; init; }
    public string StatusText => Status switch
    {
        AppStatus.InBand => "达标",
        AppStatus.Low => "偏小 · 提升中",
        AppStatus.LowPending => "偏小 · 确认中",
        AppStatus.High => "偏大 · 降低中",
        AppStatus.LimitOk => "限幅 · 未超上限",
        AppStatus.LimitPending => "偏大 · 确认中",
        AppStatus.Fixed => "固定 · 不自动调",
        AppStatus.Off => "已关闭",
        AppStatus.Silent => "静音",
        AppStatus.Muted => "已静音",
        AppStatus.Disabled => "未启用",
        AppStatus.Paused => "已暂停",
        AppStatus.BoostLimited => "偏小 · 已达上限",
        AppStatus.CutLimited => "偏大 · 已达下限",
        _ => "无峰值表",
    };

    public string VolumeText => $"{Volume * 100:F0}%";

    /// <summary>是否贴在上限（100%）附近。</summary>
    public bool AtMaxVolume => Volume >= 0.999;
}

public sealed class GuardSnapshot
{
    public List<AppView> Apps { get; } = new();
    public string DeviceName { get; set; } = "";
    public string? Error { get; set; }
    public bool Auto { get; set; }
    public string? LastAction { get; set; }
    public long NowMs { get; set; }
}

/// <summary>
/// 自动音量平衡的核心：
///   · 用会话峰值表测“声源电平”（不受该应用音量影响）
///   · 实际输出 = 声源 × 我们写入的会话音量
///   · 短时（默认 1.2s）取平均，落在目标区间内就不动；偏小则提升音量，偏大则降低
///   · 每次最多改变 MaxStepDb，避免听感上的跳变；音量上限 100%，下限 1%
/// </summary>
public sealed class VolumeGuardService : IDisposable
{
    private const double BandToleranceDb = 0.8;

    private readonly AudioEngine _audio = new();
    private readonly Dictionary<string, AppRuntime> _runtimes = new(StringComparer.OrdinalIgnoreCase);
    private readonly GuardSettings _settings;
    private readonly List<string> _displayOrder = new();
    private long _lastSortMs;
    private const long SortIntervalMs = 3000;

    private sealed class AppRuntime
    {
        public readonly Queue<(long Ms, double Energy)> Window = new();
        public double EnergySum;
        public double SourceRms;
        public double AvgDb = -96;
        public double CurrentVolume = 1;
        public double LastSetVolume = -1;
        public double OriginalVolume = 1;
        public bool HasOriginal;
        public long LastControlMs;
        public long LastSeenMs;
        public long LastAudibleMs;
        public long LowAccumMs;
        public long HighAccumMs;
        public long LastSoundMs;
        public long LastActivityMs;
        public double SoundScore;
        public double BandMinDb = -28;
        public double BandMaxDb = -18;
        public AppControlMode Mode = AppControlMode.Auto;
        public AppStatus Status = AppStatus.InBand;
        public bool Enabled = true;
    }

    public VolumeGuardService(GuardSettings settings)
    {
        _settings = settings;
        _settings.Normalize();
        AutoAdjust = settings.StartMonitoring;
    }

    public GuardSettings Settings => _settings;
    public bool AutoAdjust { get; private set; }
    public string DeviceName => _audio.DeviceName;
    public string? Error => _audio.Error;
    public string? LastAction { get; private set; }

    public event Action<string>? Log;

    public void SetAuto(bool on)
    {
        if (AutoAdjust == on) return;
        AutoAdjust = on;
        if (!on)
        {
            RestoreAll("暂停监控，已恢复原音量");
            foreach (var rt in _runtimes.Values)
            {
                rt.Status = rt.Mode switch
                {
                    AppControlMode.Fixed => AppStatus.Fixed,
                    AppControlMode.Off => AppStatus.Off,
                    _ => AppStatus.Paused,
                };
            }
        }
        else
        {
            Log?.Invoke("开始监控");
        }
    }

    public void SetAppMode(string key, AppControlMode mode)
    {
        _settings.SetAppMode(key, mode);
        if (_runtimes.TryGetValue(key, out var rt))
        {
            var old = rt.Mode;
            rt.Mode = mode;
            rt.LowAccumMs = 0;
            rt.HighAccumMs = 0;

            // 从固定/关闭切回自动时，把当前音量当成新的“原始音量”，
            // 这样退出时不会跳回更早的旧值。
            if (mode is AppControlMode.Auto or AppControlMode.LimitOnly &&
                old is AppControlMode.Fixed or AppControlMode.Off)
            {
                rt.OriginalVolume = rt.CurrentVolume;
                rt.LastSetVolume = rt.CurrentVolume;
            }

            rt.Status = mode switch
            {
                AppControlMode.Fixed => AppStatus.Fixed,
                AppControlMode.Off => AppStatus.Off,
                AppControlMode.LimitOnly => AppStatus.LimitOk,
                _ => AppStatus.InBand,
            };
            Log?.Invoke($"{NameOf(key)} 模式：{ModeName(mode)}");
        }
        _settings.Save();
    }

    /// <summary>恢复某个应用在本次监控开始前的音量。</summary>
    public void ResetApp(string key)
    {
        RestoreApp(key);
        if (_runtimes.TryGetValue(key, out var rt))
        {
            rt.Window.Clear();
            rt.EnergySum = 0;
            rt.SourceRms = 0;
            rt.AvgDb = -96;
        }
        Log?.Invoke($"{NameOf(key)} 已重置音量");
    }

    public void RestoreAll(string? reason = null, bool includeAll = false)
    {
        foreach (var kv in _runtimes)
        {
            if (includeAll ||
                kv.Value.Mode is AppControlMode.Auto or AppControlMode.LimitOnly)
            {
                RestoreApp(kv.Key);
            }
        }
        if (reason != null)
        {
            LastAction = reason;
            Log?.Invoke(reason);
        }
    }

    private void RestoreApp(string key)
    {
        if (!_runtimes.TryGetValue(key, out var rt) || !rt.HasOriginal) return;
        _audio.ApplyVolume(key, rt.OriginalVolume);
        rt.CurrentVolume = rt.OriginalVolume;
        rt.LastSetVolume = rt.OriginalVolume;
    }

    public GuardSnapshot Poll()
    {
        long now = Environment.TickCount64;
        _audio.RefreshIfDue(now);
        var readings = _audio.ReadLevels(now);

        long windowMs = (long)(_settings.WindowSeconds * 1000);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in readings)
        {
            seen.Add(r.Key);
            if (!_runtimes.TryGetValue(r.Key, out var rt))
            {
                rt = new AppRuntime
                {
                    CurrentVolume = r.Volume,
                    OriginalVolume = r.Volume,
                    HasOriginal = true,
                    LastControlMs = now - _settings.ControlIntervalMs,
                    LastActivityMs = now,
                    Mode = _settings.GetAppMode(r.Key),
                };
                _runtimes[r.Key] = rt;
            }
            rt.LastSeenMs = now;

            if (r.UserChanged)
            {
                // 用户自己动了滑块：把他设定的值当成新的“原始音量”
                rt.OriginalVolume = r.Volume;
                rt.LastSetVolume = r.Volume;
                rt.CurrentVolume = r.Volume;
            }
            else if (rt.LastSetVolume < 0)
            {
                rt.CurrentVolume = r.Volume;
                rt.OriginalVolume = r.Volume;
            }

            // 短时窗口：对“声源电平”求能量平均（与音量无关，因此换音量不会引入反馈滞后）
            double energy = r.SourcePeak * r.SourcePeak;
            rt.Window.Enqueue((now, energy));
            rt.EnergySum += energy;
            while (rt.Window.Count > 0 && now - rt.Window.Peek().Ms > windowMs)
                rt.EnergySum -= rt.Window.Dequeue().Energy;
            rt.SourceRms = rt.Window.Count > 0
                ? Math.Sqrt(Math.Max(0, rt.EnergySum / rt.Window.Count))
                : 0;

            // 最近发声活跃度：持续发声加分，安静时按 8 秒时间常数衰减。
            // 只用于列表排序，不参与音量控制。
            long activityElapsed = now - rt.LastActivityMs;
            if (activityElapsed > 0)
            {
                rt.SoundScore *= Math.Exp(-activityElapsed / 8000.0);
                rt.LastActivityMs = now;
            }
            if (!r.Muted && Db(rt.SourceRms) >= _settings.SilenceGateDb)
            {
                rt.SoundScore = Math.Min(60, rt.SoundScore + Math.Min(1.0, activityElapsed / 1000.0));
                rt.LastSoundMs = now;
            }

            if (now - rt.LastControlMs >= _settings.ControlIntervalMs)
            {
                rt.LastControlMs = now;
                Control(r, rt, now);
            }

            rt.AvgDb = Db(rt.SourceRms) + Db(rt.CurrentVolume);
        }

        // 进程消失后保留 10 分钟状态（短时间内重开可延续）
        foreach (var key in _runtimes.Where(kv => now - kv.Value.LastSeenMs > 600_000).Select(kv => kv.Key).ToList())
            _runtimes.Remove(key);

        if (now - _lastSortMs >= SortIntervalMs)
            UpdateDisplayOrder(readings, now);

        var snap = new GuardSnapshot
        {
            DeviceName = _audio.DeviceName,
            Error = _audio.Error,
            Auto = AutoAdjust,
            LastAction = LastAction,
            NowMs = now,
        };

        foreach (var r in readings)
        {
            var rt = _runtimes[r.Key];
            var preset = _settings.GetPresetForApp(r.Key);
            snap.Apps.Add(new AppView
            {
                Key = r.Key,
                Name = r.Name,
                Path = r.Path,
                ProcessId = r.ProcessId,
                SessionCount = r.SessionCount,
                Enabled = rt.Mode is AppControlMode.Auto or AppControlMode.LimitOnly,
                Mode = rt.Mode,
                Active = r.Active,
                Muted = r.Muted,
                Volume = rt.CurrentVolume,
                LevelDb = Db(r.SourcePeak) + Db(rt.CurrentVolume),
                AvgDb = rt.AvgDb,
                SourceDb = Db(rt.SourceRms),
                BandMinDb = preset.MinDb,
                BandMaxDb = preset.MaxDb,
                PresetId = preset.Id,
                PresetName = preset.Name,
                SelectedPresetId = _settings.GetAppPresetId(r.Key) ?? "",
                Status = rt.Status,
            });
        }

        snap.Apps.Sort((a, b) =>
        {
            int c = b.Enabled.CompareTo(a.Enabled);
            if (c != 0) return c;
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        // “已达上限”这类提示在应用重新回到区间后就不该继续挂着
        if (LastAction != null && LastAction.Contains("无法继续") &&
            !snap.Apps.Any(a => a.Status is AppStatus.BoostLimited or AppStatus.CutLimited))
        {
            LastAction = null;
        }

        ApplyDisplayOrder(snap);
        return snap;
    }

    /// <summary>每 3 秒按“最近发声活跃度”重排一次，避免列表每帧跳动。</summary>
    private void UpdateDisplayOrder(List<AppReading> readings, long now)
    {
        _lastSortMs = now;
        _displayOrder.Clear();

        foreach (var r in readings
                     .OrderByDescending(r => _runtimes.TryGetValue(r.Key, out var rt) ? rt.SoundScore : 0)
                     .ThenByDescending(r => _runtimes.TryGetValue(r.Key, out var rt) ? rt.LastSoundMs : 0)
                     .ThenByDescending(r => _runtimes.TryGetValue(r.Key, out var rt) &&
                                            rt.Mode is AppControlMode.Auto or AppControlMode.LimitOnly)
                     .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            _displayOrder.Add(r.Key);
        }
    }

    private void ApplyDisplayOrder(GuardSnapshot snap)
    {
        if (_displayOrder.Count == 0) return;

        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _displayOrder.Count; i++)
            index[_displayOrder[i]] = i;

        snap.Apps.Sort((a, b) =>
        {
            int ia = index.TryGetValue(a.Key, out int i1) ? i1 : int.MaxValue;
            int ib = index.TryGetValue(b.Key, out int i2) ? i2 : int.MaxValue;
            if (ia != ib) return ia.CompareTo(ib);
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
    }

    private void Control(AppReading r, AppRuntime rt, long now)
    {
        if (rt.Mode == AppControlMode.Off)
        {
            rt.LowAccumMs = 0;
            rt.HighAccumMs = 0;
            rt.Status = AppStatus.Off;
            return;
        }
        if (rt.Mode == AppControlMode.Fixed)
        {
            rt.LowAccumMs = 0;
            rt.HighAccumMs = 0;
            rt.Status = AppStatus.Fixed;
            return;
        }
        if (!AutoAdjust)
        {
            rt.LowAccumMs = 0;
            rt.HighAccumMs = 0;
            rt.Status = AppStatus.Paused;
            return;
        }
        if (r.Muted)
        {
            rt.LowAccumMs = 0;
            rt.HighAccumMs = 0;
            rt.Status = AppStatus.Muted;
            return;
        }
        if (!r.HasMeter)
        {
            rt.LowAccumMs = 0;
            rt.HighAccumMs = 0;
            rt.Status = AppStatus.NoMeter;
            return;
        }

        var preset = _settings.GetPresetForApp(r.Key);
        double bandMin = preset.MinDb;
        double bandMax = preset.MaxDb;

        // 预设或默认预设被改动后，重新开始“低音确认”的累计
        if (Math.Abs(rt.BandMinDb - bandMin) > 0.001 ||
            Math.Abs(rt.BandMaxDb - bandMax) > 0.001)
        {
            rt.BandMinDb = bandMin;
            rt.BandMaxDb = bandMax;
            rt.LowAccumMs = 0;
            rt.HighAccumMs = 0;
        }

        double srcDb = Db(rt.SourceRms);
        long holdMs = (long)(_settings.LowVolumeHoldSeconds * 1000);

        // 短暂无声不应重置“偏小”的累计时间；只有安静超过一个确认周期才清零
        if (srcDb < _settings.SilenceGateDb)
        {
            if (rt.LowAccumMs > 0 && now - rt.LastAudibleMs > Math.Max(holdMs, 1000))
                rt.LowAccumMs = 0;
            rt.HighAccumMs = 0;
            rt.Status = AppStatus.Silent;
            return;
        }

        rt.LastAudibleMs = now;
        double volDb = Db(rt.CurrentVolume);
        double effDb = srcDb + volDb;

        bool limitOnly = rt.Mode == AppControlMode.LimitOnly;
        bool tooQuiet;
        double targetDb;
        double maxStepDb;

        if (limitOnly)
        {
            // 只压低：只关心上限；低于上限时不做任何提升。
            if (effDb <= bandMax + BandToleranceDb)
            {
                rt.LowAccumMs = 0;
                rt.HighAccumMs = 0;
                rt.Status = AppStatus.LimitOk;
                return;
            }

            rt.HighAccumMs = Math.Min(LimitHighHoldMs,
                rt.HighAccumMs + _settings.ControlIntervalMs);
            if (rt.HighAccumMs < LimitHighHoldMs)
            {
                rt.Status = AppStatus.LimitPending;
                return;
            }

            tooQuiet = false;
            targetDb = bandMax;
            maxStepDb = Math.Min(_settings.MaxStepDb, 1.5);
        }
        else
        {
            if (effDb >= bandMin - BandToleranceDb && effDb <= bandMax + BandToleranceDb)
            {
                rt.LowAccumMs = 0;
                rt.HighAccumMs = 0;
                rt.Status = AppStatus.InBand;
                return;
            }

            tooQuiet = effDb < bandMin;
            if (!tooQuiet)
            {
                rt.LowAccumMs = 0;
            }
            else
            {
                // 只有“有声且低于下限”的控制周期才累计；短暂静音不累计也不清零
                rt.LowAccumMs = Math.Min(holdMs, rt.LowAccumMs + _settings.ControlIntervalMs);
                if (rt.LowAccumMs < holdMs)
                {
                    rt.Status = AppStatus.LowPending;
                    return;
                }
            }

            targetDb = tooQuiet ? bandMin : bandMax;
            maxStepDb = _settings.MaxStepDb;
        }

        // 目标音量（dB）：让“声源 + 音量”正好落在区间边缘
        double desiredVolDb = targetDb - srcDb;
        double desiredVol = Math.Pow(10, desiredVolDb / 20.0);
        bool atCeiling = desiredVol > 1.0;
        bool atFloor = desiredVol < 0.01;
        desiredVol = Math.Clamp(desiredVol, 0.01, 1.0);

        // 每周期最多走 MaxStepDb，避免瞬变；限幅模式再收紧到 1.5 dB
        double delta = Math.Clamp(Db(desiredVol) - volDb, -maxStepDb, maxStepDb);
        double newVolDb = volDb + delta;
        double newVol = Math.Clamp(Math.Pow(10, newVolDb / 20.0), 0.01, 1.0);

        if (Math.Abs(Db(newVol) - volDb) > 0.02)
        {
            _audio.ApplyVolume(r.Key, newVol);
            rt.CurrentVolume = newVol;
            rt.LastSetVolume = newVol;
        }

        bool nowAtCeiling = newVol >= 0.999;
        bool nowAtFloor = newVol <= 0.0101;

        if (limitOnly)
            rt.Status = atFloor && nowAtFloor ? AppStatus.CutLimited : AppStatus.High;
        else if (tooQuiet)
            rt.Status = atCeiling && nowAtCeiling ? AppStatus.BoostLimited : AppStatus.Low;
        else
            rt.Status = atFloor && nowAtFloor ? AppStatus.CutLimited : AppStatus.High;

        if (rt.Status is AppStatus.BoostLimited or AppStatus.CutLimited)
        {
            string msg = rt.Status == AppStatus.BoostLimited
                ? $"{r.Name} 无法继续提升：音量已到 100%"
                : $"{r.Name} 无法继续降低：音量已到下限";
            if (LastAction != msg)
            {
                LastAction = msg;
                Log?.Invoke(msg);
            }
        }
    }

    private const long LimitHighHoldMs = 1500;

    private static string ModeName(AppControlMode mode) => mode switch
    {
        AppControlMode.LimitOnly => "只压低",
        AppControlMode.Fixed => "固定音量",
        AppControlMode.Off => "关闭",
        _ => "自动平衡",
    };

    private static string NameOf(string key) => System.IO.Path.GetFileNameWithoutExtension(key);

    public static double Db(double amplitude) =>
        amplitude <= 1e-9 ? -96 : 20 * Math.Log10(amplitude);

    public void Dispose() => _audio.Dispose();
}
