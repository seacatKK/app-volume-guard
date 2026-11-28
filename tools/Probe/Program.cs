using System.Globalization;
using VolumeGuard.Audio;
using VolumeGuard.Guard;

Console.OutputEncoding = System.Text.Encoding.UTF8;

int ArgIndex(string name) => Array.IndexOf(args, name);

if (args.Contains("--diag"))
{
    Console.WriteLine(AudioDiagnostics.Dump());
    return;
}

if (ArgIndex("--setvol") >= 0)
{
    // 用法：--setvol ffplay 40  —— 把匹配的应用音量直接设为 40%
    string match = args[ArgIndex("--setvol") + 1];
    double percent = double.Parse(args[ArgIndex("--setvol") + 2], CultureInfo.InvariantCulture);
    var e = new AudioEngine();
    for (int i = 0; i < 20; i++)
    {
        long now = Environment.TickCount64;
        e.RefreshIfDue(now);
        var list = e.ReadLevels(now);
        foreach (var a in list.Where(x => x.Name.Contains(match, StringComparison.OrdinalIgnoreCase)))
        {
            e.ApplyVolume(a.Key, percent / 100.0);
            Console.WriteLine($"设置 {a.Name} → {percent:F0}%");
        }
        Thread.Sleep(100);
        if (i > 3) break;
    }
    // 再观察 1 秒
    for (int i = 0; i < 5; i++)
    {
        long now = Environment.TickCount64;
        var list = e.ReadLevels(now);
        foreach (var a in list.Where(x => x.Name.Contains(match, StringComparison.OrdinalIgnoreCase)))
            Console.WriteLine($"  音量={a.Volume * 100:F0}% 输出={VolumeGuardService.Db(a.Peak):F1} dB 声源={VolumeGuardService.Db(a.SourcePeak):F1} dB");
        Thread.Sleep(200);
    }
    return;
}

if (ArgIndex("--watch") >= 0)
{
    double seconds = 10;
    int wi = ArgIndex("--watch");
    if (wi + 1 < args.Length && double.TryParse(args[wi + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec))
        seconds = sec;

    var settings = new GuardSettings { AutoSave = false, StartMonitoring = false };
    settings.Normalize();
    using var service = new VolumeGuardService(settings);

    Console.WriteLine("=== 列表监控（只读，不调音量） ===");
    long t0 = Environment.TickCount64;
    long lastPrint = 0;
    while (Environment.TickCount64 - t0 < seconds * 1000)
    {
        var snap = service.Poll();
        long now = Environment.TickCount64;
        if (now - lastPrint >= 1000)
        {
            lastPrint = now;
            Console.WriteLine($"t={(now - t0) / 1000.0,5:F1}s  " +
                string.Join(" | ", snap.Apps.Select(a => $"{a.Name}({a.Mode})")));
        }
        Thread.Sleep(50);
    }
    Console.WriteLine("done");
    return;
}

if (ArgIndex("--auto") >= 0)
{
    double seconds = 15;
    int ai = ArgIndex("--auto");
    if (ai + 1 < args.Length && double.TryParse(args[ai + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec))
        seconds = sec;

    var settings = new GuardSettings { AutoSave = false, StartMonitoring = true };
    int bi = ArgIndex("--band");
    if (bi >= 0)
    {
        var parts = args[bi + 1].Split(',');
        double min = double.Parse(parts[0], CultureInfo.InvariantCulture);
        double max = double.Parse(parts[1], CultureInfo.InvariantCulture);
        settings.Presets = new System.Collections.Generic.List<RangePreset>
        {
            new RangePreset { Id = "probe", Name = "测试", MinDb = min, MaxDb = max },
        };
        settings.DefaultPresetId = "probe";
    }
    settings.Normalize();
    var probeBand = settings.GetDefaultPreset();

    string? only = ArgIndex("--only") >= 0 ? args[ArgIndex("--only") + 1] : null;

    var service = new VolumeGuardService(settings);
    service.Log += m => Console.WriteLine("  [log] " + m);
    Console.WriteLine($"=== 自动调节测试 区间=[{probeBand.MinDb:F0},{probeBand.MaxDb:F0}]dB 窗口={settings.WindowSeconds:F1}s 只调={only ?? "全部"} ===");

    long t0 = Environment.TickCount64;
    long lastPrint = 0;
    while (Environment.TickCount64 - t0 < seconds * 1000)
    {
        var snap = service.Poll();
        if (only != null)
        {
            foreach (var a in snap.Apps)
                if (a.Enabled && !a.Name.Contains(only, StringComparison.OrdinalIgnoreCase))
                    service.SetAppMode(a.Key, AppControlMode.Off);
        }
        long now = Environment.TickCount64;
        if (now - lastPrint >= 250)
        {
            lastPrint = now;
            var target = snap.Apps.FirstOrDefault(a => only == null || a.Name.Contains(only, StringComparison.OrdinalIgnoreCase));
            if (target != null)
                Console.WriteLine($"t={(now - t0) / 1000.0,5:F1}s {target.Name,-12} 状态={target.StatusText,-10} 音量={target.Volume * 100,5:F0}% 平均输出={target.AvgDb,6:F1}dB 声源={target.SourceDb,6:F1}dB");
            else
                Console.WriteLine($"t={(now - t0) / 1000.0,5:F1}s (没有匹配的应用) 设备={snap.DeviceName}");
        }
        Thread.Sleep(50);
    }
    service.RestoreAll("测试结束，恢复原音量");
    Console.WriteLine("done");
    return;
}

// 默认：列出 6 秒的电平
var engine = new AudioEngine();
Console.WriteLine("=== VolumeGuard 探针 ===");
long start = Environment.TickCount64;
long last = 0;
while (Environment.TickCount64 - start < 6000)
{
    long now = Environment.TickCount64;
    engine.RefreshIfDue(now);
    var apps = engine.ReadLevels(now);
    if (now - last >= 500)
    {
        last = now;
        Console.WriteLine($"[{now - start,5}ms] 设备={engine.DeviceName} 应用={apps.Count} 错误={engine.Error ?? "-"}");
        foreach (var a in apps.OrderByDescending(x => x.Peak))
        {
            double outDb = VolumeGuardService.Db(a.Peak);
            double srcDb = VolumeGuardService.Db(a.SourcePeak);
            Console.WriteLine($"    {a.Name,-18} pid={a.ProcessId,-6} 会话={a.SessionCount} 输出={outDb,7:F1}dB 声源={srcDb,7:F1}dB 音量={a.Volume * 100,4:F0}% mute={a.Muted} meter={a.HasMeter}");
        }
    }
    Thread.Sleep(50);
}
Console.WriteLine("done");
