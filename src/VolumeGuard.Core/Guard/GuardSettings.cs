using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VolumeGuard.Guard;

/// <summary>用户可调的规则参数，持久化到磁盘。</summary>
public sealed class GuardSettings
{
    public const int CurrentVersion = 3;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>
    /// 旧版单一区间；仅用于迁移老配置。新版按 <see cref="Presets"/> 和
    /// <see cref="AppPresets"/> 取每个应用实际使用的区间。
    /// </summary>
    public double MinDb { get; set; } = -28;

    /// <summary>旧版单一区间上限；仅用于迁移老配置。</summary>
    public double MaxDb { get; set; } = -18;

    /// <summary>用户定义的区间预设。</summary>
    public List<RangePreset> Presets { get; set; } = CreateDefaultPresets();

    /// <summary>没有单独指定预设的应用使用这个默认预设。</summary>
    public string DefaultPresetId { get; set; } = "standard";

    /// <summary>应用 Key → 预设 Id；没有记录表示跟随默认预设。</summary>
    public Dictionary<string, string> AppPresets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>应用 Key → 控制模式；没有记录表示 Auto。</summary>
    public Dictionary<string, string> AppModes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>求平均用的短时窗口（秒）。</summary>
    public double WindowSeconds { get; set; } = 1.2;

    /// <summary>调节周期（毫秒）。</summary>
    public int ControlIntervalMs { get; set; } = 250;

    /// <summary>低于此声源电平视为静音，不做提升。</summary>
    public double SilenceGateDb { get; set; } = -55;

    /// <summary>每个调节周期最多改变多少 dB，限制听感上的突变。</summary>
    public double MaxStepDb { get; set; } = 2.5;

    /// <summary>低于下限持续多少秒后才开始提升音量；短暂无声不重置计时。</summary>
    public double LowVolumeHoldSeconds { get; set; } = 3.0;

    public bool StartMonitoring { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool RestoreOnExit { get; set; } = true;

    /// <summary>旧版按应用记录是否参与；只用于迁移到 <see cref="AppModes"/>。</summary>
    public Dictionary<string, bool> EnabledApps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static string? _writeDirectory;
    private static readonly object DirLock = new();

    /// <summary>
    /// 配置目录。按顺序选择第一个可写位置：
    /// VOLUMEGUARD_DATA → exe 同目录 VolumeGuardData → %APPDATA%\VolumeGuard → %TEMP%\VolumeGuard。
    /// 这样在受限环境（AppData 不可写）里也能把设置保存下来。
    /// </summary>
    public static string Directory
    {
        get
        {
            if (_writeDirectory != null) return _writeDirectory;
            lock (DirLock)
            {
                return _writeDirectory ??= ResolveWriteDirectory();
            }
        }
    }

    public static string FilePath => Path.Combine(Directory, "settings.json");

    /// <summary>探针/测试时关闭自动保存，避免污染真实配置。</summary>
    [JsonIgnore]
    public bool AutoSave { get; set; } = true;

    public bool IsAppEnabled(string key) =>
        !EnabledApps.TryGetValue(key, out bool enabled) || enabled;

    public void SetAppEnabled(string key, bool enabled) => EnabledApps[key] = enabled;

    public AppControlMode GetAppMode(string key)
    {
        if (AppModes.TryGetValue(key, out string? raw) &&
            Enum.TryParse(raw, ignoreCase: true, out AppControlMode mode))
        {
            return mode;
        }
        return AppControlMode.Auto;
    }

    public void SetAppMode(string key, AppControlMode mode)
    {
        if (mode == AppControlMode.Auto)
            AppModes.Remove(key);
        else
            AppModes[key] = mode.ToString();
    }

    public void Normalize()
    {
        if (Presets == null || Presets.Count == 0)
            Presets = CreateDefaultPresets();

        // 版本 1 → 2：老版本只有一个 MinDb/MaxDb，把自定义区间保留成“默认”预设。
        if (Version < 2)
        {
            bool custom = Math.Abs(MinDb + 28) > 0.01 || Math.Abs(MaxDb + 18) > 0.01;
            if (custom)
            {
                var legacy = Presets.FirstOrDefault(p => p.Id == "legacy");
                if (legacy == null)
                {
                    legacy = new RangePreset { Id = "legacy", Name = "默认" };
                    Presets.Insert(0, legacy);
                }
                legacy.MinDb = MinDb;
                legacy.MaxDb = MaxDb;
                DefaultPresetId = legacy.Id;
            }
        }

        // 版本 2 → 3：原来的单应用开关迁移成控制模式；关闭的记为 Off，其余 Auto。
        AppModes ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        EnabledApps ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (Version < 3)
        {
            foreach (var kv in EnabledApps)
            {
                if (!kv.Value)
                    AppModes[kv.Key] = AppControlMode.Off.ToString();
            }
        }
        Version = CurrentVersion;

        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Presets.Count; i++)
        {
            var p = Presets[i] ??= new RangePreset();
            if (string.IsNullOrWhiteSpace(p.Id) || !usedIds.Add(p.Id))
            {
                p.Id = Guid.NewGuid().ToString("N");
                usedIds.Add(p.Id);
            }
            if (string.IsNullOrWhiteSpace(p.Name))
                p.Name = $"预设 {i + 1}";
            p.Normalize();
        }

        if (string.IsNullOrWhiteSpace(DefaultPresetId) ||
            !Presets.Any(p => p.Id == DefaultPresetId))
        {
            DefaultPresetId = Presets[0].Id;
        }

        AppPresets ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in AppPresets
                     .Where(kv => !Presets.Any(p => p.Id == kv.Value))
                     .Select(kv => kv.Key)
                     .ToList())
        {
            AppPresets.Remove(key);
        }

        foreach (string key in AppModes
                     .Where(kv => !Enum.TryParse(kv.Value, ignoreCase: true, out AppControlMode _))
                     .Select(kv => kv.Key)
                     .ToList())
        {
            AppModes.Remove(key);
        }

        var def = GetDefaultPreset();
        MinDb = def.MinDb;
        MaxDb = def.MaxDb;

        WindowSeconds = Math.Clamp(WindowSeconds, 0.4, 5);
        ControlIntervalMs = Math.Clamp(ControlIntervalMs, 100, 1000);
        SilenceGateDb = Math.Clamp(SilenceGateDb, -90, -30);
        MaxStepDb = Math.Clamp(MaxStepDb, 0.5, 8);
        LowVolumeHoldSeconds = Math.Clamp(LowVolumeHoldSeconds, 0.5, 15);
        EnabledApps ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    }

    public static List<RangePreset> CreateDefaultPresets() => new()
    {
        new RangePreset { Id = "soft", Name = "轻声", MinDb = -40, MaxDb = -30 },
        new RangePreset { Id = "standard", Name = "标准", MinDb = -28, MaxDb = -18 },
        new RangePreset { Id = "loud", Name = "响亮", MinDb = -20, MaxDb = -12 },
    };

    public RangePreset GetDefaultPreset() =>
        Presets.FirstOrDefault(p => p.Id == DefaultPresetId) ?? Presets[0];

    public string? GetAppPresetId(string key) =>
        AppPresets.TryGetValue(key, out string? id) &&
        Presets.Any(p => p.Id == id)
            ? id
            : null;

    public RangePreset GetPresetForApp(string key) =>
        GetAppPresetId(key) is { } id
            ? Presets.First(p => p.Id == id)
            : GetDefaultPreset();

    public void SetAppPreset(string key, string? presetId)
    {
        if (string.IsNullOrEmpty(presetId) ||
            !Presets.Any(p => p.Id == presetId))
        {
            AppPresets.Remove(key);
        }
        else
        {
            AppPresets[key] = presetId;
        }
    }

    public void RemovePreset(RangePreset preset)
    {
        if (Presets.Count <= 1) return;
        Presets.Remove(preset);

        foreach (string key in AppPresets
                     .Where(kv => kv.Value == preset.Id)
                     .Select(kv => kv.Key)
                     .ToList())
        {
            AppPresets.Remove(key);
        }

        if (DefaultPresetId == preset.Id)
            DefaultPresetId = Presets[0].Id;
        Normalize();
    }

    public GuardSettings Clone()
    {
        var s = (GuardSettings)MemberwiseClone();
        s.EnabledApps = new Dictionary<string, bool>(EnabledApps, StringComparer.OrdinalIgnoreCase);
        s.AppPresets = new Dictionary<string, string>(AppPresets, StringComparer.OrdinalIgnoreCase);
        s.AppModes = new Dictionary<string, string>(AppModes, StringComparer.OrdinalIgnoreCase);
        s.Presets = Presets.Select(p => p.Clone()).ToList();
        return s;
    }

    private static IEnumerable<string> CandidateDirectories()
    {
        string? custom = Environment.GetEnvironmentVariable("VOLUMEGUARD_DATA");
        if (!string.IsNullOrWhiteSpace(custom)) yield return custom!;

        yield return Path.Combine(AppContext.BaseDirectory, "VolumeGuardData");

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrEmpty(appData))
            yield return Path.Combine(appData, "VolumeGuard");

        yield return Path.Combine(Path.GetTempPath(), "VolumeGuard");
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            System.IO.Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write-test");
            File.WriteAllText(probe, "1");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveWriteDirectory()
    {
        foreach (string dir in CandidateDirectories())
        {
            if (CanWrite(dir)) return dir;
        }
        return Path.GetTempPath();
    }

    public static GuardSettings Load()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        string primary = FilePath;

        var files = new List<string> { primary };
        foreach (string dir in CandidateDirectories())
        {
            string file = Path.Combine(dir, "settings.json");
            if (!files.Exists(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase)))
                files.Add(file);
        }

        GuardSettings? loaded = null;
        string? loadedFrom = null;
        bool migrated = false;
        foreach (string file in files)
        {
            try
            {
                if (!File.Exists(file)) continue;
                var s = JsonSerializer.Deserialize<GuardSettings>(File.ReadAllText(file), options);
                if (s == null) continue;
                migrated = s.Version < CurrentVersion;
                s.Normalize();
                loaded = s;
                loadedFrom = file;
                break;
            }
            catch
            {
                // 文件损坏就继续找下一个候选位置
            }
        }

        if (loaded == null)
        {
            loaded = new GuardSettings();
            loaded.Normalize();
        }

        if (loadedFrom == null || migrated ||
            !string.Equals(loadedFrom, primary, StringComparison.OrdinalIgnoreCase))
        {
            // 首次运行、老版本迁移，或把旧位置（例如 AppData）的设置迁移到当前可写位置
            loaded.Save();
        }

        return loaded;
    }

    /// <summary>写入配置；返回是否至少有一个位置写成功。</summary>
    public bool Save()
    {
        if (!AutoSave) return true;
        Normalize();

        string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        foreach (string dir in CandidateDirectories())
        {
            try
            {
                System.IO.Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "settings.json");
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, file, overwrite: true);
                _writeDirectory = dir;
                return true;
            }
            catch
            {
                // 换下一个位置
            }
        }
        return false;
    }
}
