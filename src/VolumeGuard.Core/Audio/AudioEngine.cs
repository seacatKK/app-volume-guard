using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace VolumeGuard.Audio;

/// <summary>一个应用（按可执行文件归组）当前的声音快照。</summary>
public sealed class AppReading
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    public uint ProcessId { get; init; }
    public int SessionCount { get; init; }

    /// <summary>实际输出电平（0..1）：会话峰值 × 会话音量。</summary>
    public double Peak { get; init; }

    /// <summary>声源电平（0..1）：峰值表读数，不受会话音量影响。</summary>
    public double SourcePeak { get; init; }

    /// <summary>当前会话音量（0..1）。</summary>
    public double Volume { get; init; }

    public bool Muted { get; init; }
    public bool Active { get; init; }
    public bool HasMeter { get; init; }

    /// <summary>这一轮读取里发现用户手动改过音量。</summary>
    public bool UserChanged { get; init; }
}

/// <summary>
/// WASAPI 会话管理器：枚举应用会话、读取峰值、写入音量。
/// 注意：会话的 IAudioMeterInformation 测的是“音量前”的声源电平，
/// 因此实际输出 = 峰值 × 会话音量，由调用方计算。
/// 所有调用都在创建它的线程上进行（UI 线程 / 控制台主线程）。
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _device;
    private IAudioSessionManager2? _manager;

    private readonly Dictionary<string, SessionHandle> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<SessionHandle>> _groups = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, ProcessInfoCache> _processCache = new();

    private long _lastRefreshMs;
    private long _lastVolumeReadMs;
    private long _lastDeviceAttemptMs = -100_000;

    public string DeviceName { get; private set; } = "默认输出设备";
    public string? Error { get; private set; }

    private sealed class ProcessInfoCache
    {
        public string Name = "";
        public string? Path;
        public bool Exists;
        public long AtMs;
    }

    private sealed class SessionHandle
    {
        public string InstanceId = "";
        public uint ProcessId;
        public string AppKey = "";
        public string ProcessName = "";
        public string? ProcessPath;
        public IAudioSessionControl2 Control = null!;
        public ISimpleAudioVolume VolumeControl = null!;
        public IAudioMeterInformation? Meter;
        public AudioSessionState State;
        public float Peak;
        public double Volume;
        public bool Muted;
        public double AppliedVolume = -1;
        public bool UserChanged;
        public long LastSeenMs;
    }

    // ── 设备与会话枚举 ────────────────────────────────────────────────────────

    private void EnsureManager(long nowMs)
    {
        if (_manager != null) return;
        if (nowMs - _lastDeviceAttemptMs < 2000) return;
        _lastDeviceAttemptMs = nowMs;
        try
        {
            _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            _enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var device);
            var iid = AudioIids.IAudioSessionManager2;
            device.Activate(ref iid, CLSCTX.All, IntPtr.Zero, out var obj);
            _device = device;
            _manager = (IAudioSessionManager2)obj;
            DeviceName = "系统默认输出";
            Error = null;
        }
        catch (Exception ex)
        {
            _manager = null;
            DeviceName = "未找到音频输出设备";
            Error = "无法访问默认音频输出设备：" + ex.Message;
        }
    }

    private void RefreshSessions(long nowMs)
    {
        EnsureManager(nowMs);
        if (_manager == null) return;

        IAudioSessionEnumerator? enumerator = null;
        try
        {
            _manager.GetSessionEnumerator(out enumerator);
            enumerator.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                try
                {
                    enumerator.GetSession(i, out IAudioSessionControl ctl);
                    if (ctl is not IAudioSessionControl2 ctl2) continue;
                    ctl2.GetState(out var state);
                    if (state == AudioSessionState.Expired) continue;
                    if (ctl2.GetProcessId(out uint pid) != 0 || pid == 0) continue;
                    // 系统提示音（登录音、错误提示）不参与自动调节
                    if (ctl2.IsSystemSoundsSession() == 0) continue;
                    if (ctl2.GetSessionInstanceIdentifier(out IntPtr sidPtr) != 0 ||
                        sidPtr == IntPtr.Zero) continue;
                    string instanceId = Marshal.PtrToStringUni(sidPtr) ?? "";
                    Marshal.FreeCoTaskMem(sidPtr);
                    if (string.IsNullOrEmpty(instanceId)) continue;

                    var (name, path, exists) = ResolveProcess(pid, nowMs);
                    // 进程已退出，或者只能拿到 PID、连进程名都解析不出来：
                    // 这类会话通常是僵尸会话，不要让它占用列表。
                    if (!exists || name.StartsWith("PID ", StringComparison.Ordinal))
                    {
                        _sessions.Remove(instanceId);
                        continue;
                    }

                    string appKey = !string.IsNullOrEmpty(path)
                        ? path!.ToLowerInvariant()
                        : ("pid:" + name.ToLowerInvariant());

                    if (!_sessions.TryGetValue(instanceId, out var handle))
                    {
                        var volume = (ISimpleAudioVolume)ctl;
                        IAudioMeterInformation? meter = null;
                        try { meter = ctl as IAudioMeterInformation; } catch { /* 某些会话没有峰值表 */ }
                        volume.GetMasterVolume(out float v);
                        volume.GetMute(out bool muted);
                        handle = new SessionHandle
                        {
                            InstanceId = instanceId,
                            ProcessId = pid,
                            AppKey = appKey,
                            ProcessName = name,
                            ProcessPath = path,
                            Control = ctl2,
                            VolumeControl = volume,
                            Meter = meter,
                            State = state,
                            Volume = v,
                            Muted = muted,
                            LastSeenMs = nowMs,
                        };
                        _sessions[instanceId] = handle;
                    }
                    else
                    {
                        handle.Control = ctl2;
                        try { handle.VolumeControl = (ISimpleAudioVolume)ctl; } catch { }
                        if (handle.Meter == null)
                        {
                            try { handle.Meter = ctl as IAudioMeterInformation; } catch { }
                        }
                        handle.State = state;
                        handle.LastSeenMs = nowMs;
                        if (handle.ProcessId != pid)
                        {
                            handle.ProcessId = pid;
                            handle.ProcessName = name;
                            handle.ProcessPath = path;
                            handle.AppKey = appKey;
                        }
                    }
                }
                catch (COMException) { /* 会话在枚举过程中消失 */ }
                catch (InvalidCastException) { }
            }
        }
        catch (Exception ex)
        {
            Error = "音频会话枚举失败：" + ex.Message;
            ResetManager();
        }
        finally
        {
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }

        var dead = _sessions.Values.Where(s => nowMs - s.LastSeenMs > 3000).Select(s => s.InstanceId).ToList();
        foreach (var id in dead) _sessions.Remove(id);

        RebuildGroups();
    }

    private void RebuildGroups()
    {
        _groups.Clear();
        foreach (var s in _sessions.Values)
        {
            if (s.State == AudioSessionState.Expired) continue;
            if (!_groups.TryGetValue(s.AppKey, out var list))
            {
                list = new List<SessionHandle>();
                _groups[s.AppKey] = list;
            }
            list.Add(s);
        }
    }

    private void ResetManager()
    {
        _manager = null;
        if (_device != null)
        {
            try { Marshal.ReleaseComObject(_device); } catch { }
            _device = null;
        }
    }

    private (string name, string? path, bool exists) ResolveProcess(uint pid, long nowMs)
    {
        if (_processCache.TryGetValue(pid, out var cached) && nowMs - cached.AtMs < 2000)
            return (cached.Name, cached.Path, cached.Exists);

        string name = "PID " + pid;
        string? path = null;
        bool exists = false;

        IntPtr h = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero)
        {
            // 5 = 拒绝访问：进程还在，只是受保护/权限不足；87 = 参数无效：进程已退出。
            int error = Marshal.GetLastWin32Error();
            exists = error == 5;
            if (exists)
            {
                try
                {
                    using var p = Process.GetProcessById((int)pid);
                    if (p.HasExited)
                    {
                        exists = false;
                    }
                    else
                    {
                        name = p.ProcessName;
                    }
                }
                catch (ArgumentException)
                {
                    exists = false;
                }
                catch (InvalidOperationException)
                {
                    exists = false;
                }
                catch
                {
                    // 受保护进程取不到详情，但 OpenProcess 的拒绝访问说明它仍存在
                }
            }
        }
        else
        {
            try
            {
                path = QueryImagePath(h);
                if (!string.IsNullOrEmpty(path))
                {
                    var fileName = System.IO.Path.GetFileNameWithoutExtension(path);
                    if (!string.IsNullOrEmpty(fileName)) name = fileName!;
                }
                exists = true;
            }
            finally
            {
                CloseHandle(h);
            }
        }

        _processCache[pid] = new ProcessInfoCache
        {
            Name = name,
            Path = path,
            Exists = exists,
            AtMs = nowMs,
        };
        return (name, path, exists);
    }

    private static string? QueryImagePath(IntPtr h)
    {
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            if (QueryFullProcessImageName(h, 0, sb, ref size)) return sb.ToString(0, size);
        }
        catch
        {
            // 进程刚好退出或路径读取失败
        }
        return null;
    }

    // ── 读 ───────────────────────────────────────────────────────────────────

    /// <summary>必要时刷新会话列表（1 秒一次）。</summary>
    public void RefreshIfDue(long nowMs)
    {
        if (nowMs - _lastRefreshMs < 1000) return;
        _lastRefreshMs = nowMs;
        // 输出设备可能被拔掉/切换，定期重建 manager
        if (nowMs - _lastDeviceAttemptMs > 5000)
            ResetManager();
        RefreshSessions(nowMs);
    }

    /// <summary>读取所有会话的峰值；每 200ms 顺带同步一次音量，识别用户手动改动。</summary>
    public List<AppReading> ReadLevels(long nowMs)
    {
        bool readVolumes = nowMs - _lastVolumeReadMs >= 200;
        if (readVolumes) _lastVolumeReadMs = nowMs;

        foreach (var s in _sessions.Values)
        {
            float peak = 0;
            if (s.Meter != null)
            {
                try
                {
                    if (s.Meter.GetPeakValue(out float p) == 0) peak = p;
                }
                catch (COMException) { s.Meter = null; }
            }
            s.Peak = peak;

            if (!readVolumes) continue;
            try
            {
                s.VolumeControl.GetMasterVolume(out float vol);
                s.VolumeControl.GetMute(out bool mute);
                s.Volume = vol;
                s.Muted = mute;

                if (s.AppliedVolume >= 0 && !mute && Math.Abs(vol - s.AppliedVolume) > 0.02)
                {
                    // 和我们上次写入的明显不同 → 用户自己动过滑块
                    s.UserChanged = true;
                    s.AppliedVolume = -1;
                }
            }
            catch (COMException) { }
        }

        var result = new List<AppReading>(_groups.Count);
        foreach (var (key, list) in _groups)
        {
            double outEnergy = 0, srcEnergy = 0, volumeSum = 0;
            bool anyActive = false, allMuted = true, anyMeter = false, userChanged = false;
            int count = 0;
            foreach (var s in list)
            {
                if (s.State == AudioSessionState.Expired) continue;
                count++;
                srcEnergy += (double)s.Peak * s.Peak;
                double eff = s.Muted ? 0 : s.Peak * s.Volume;
                outEnergy += eff * eff;
                volumeSum += s.Volume;
                allMuted &= s.Muted;
                anyActive |= s.State == AudioSessionState.Active;
                anyMeter |= s.Meter != null;
                userChanged |= s.UserChanged;
                s.UserChanged = false;
            }
            if (count == 0) continue;
            var first = list[0];
            result.Add(new AppReading
            {
                Key = key,
                Name = first.ProcessName,
                Path = first.ProcessPath,
                ProcessId = first.ProcessId,
                SessionCount = count,
                Peak = Math.Min(1.0, Math.Sqrt(outEnergy)),
                SourcePeak = Math.Min(1.0, Math.Sqrt(srcEnergy)),
                Volume = volumeSum / count,
                Muted = allMuted,
                Active = anyActive,
                HasMeter = anyMeter,
                UserChanged = userChanged,
            });
        }
        return result;
    }

    // ── 写 ───────────────────────────────────────────────────────────────────

    /// <summary>把某个应用所有会话的音量设为同一值（0..1）。</summary>
    public void ApplyVolume(string appKey, double volume)
    {
        if (!_groups.TryGetValue(appKey, out var list)) return;
        float target = (float)Math.Clamp(volume, 0.01, 1.0);
        var ctx = Guid.Empty;
        foreach (var s in list)
        {
            if (s.State == AudioSessionState.Expired) continue;
            if (Math.Abs(target - s.AppliedVolume) < 0.0008 && Math.Abs(target - s.Volume) < 0.0008)
                continue;
            try
            {
                s.VolumeControl.SetMasterVolume(target, ref ctx);
                s.AppliedVolume = target;
                s.Volume = target;
            }
            catch (COMException) { }
        }
    }

    public void Dispose()
    {
        _sessions.Clear();
        ResetManager();
    }

    // ── Win32 ────────────────────────────────────────────────────────────────

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr handle, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
