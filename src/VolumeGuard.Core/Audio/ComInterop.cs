using System.Runtime.InteropServices;

namespace VolumeGuard.Audio;

// ─────────────────────────────────────────────────────────────────────────────
// WASAPI 最小互操作层（手写，不依赖 NAudio / CSCore 等第三方包）
// 只用三件事：
//   1. 枚举默认输出设备上的“音频会话”（每个会话通常对应一个应用的音频流）
//   2. 读会话的峰值表 IAudioMeterInformation（决定“现在有多响”）
//   3. 写会话音量 ISimpleAudioVolume（决定“调多大”）
// ─────────────────────────────────────────────────────────────────────────────

internal enum EDataFlow
{
    Render = 0,
    Capture = 1,
    All = 2,
}

internal enum ERole
{
    Console = 0,
    Multimedia = 1,
    Communications = 2,
}

[Flags]
internal enum CLSCTX : uint
{
    InprocServer = 0x1,
    InprocHandler = 0x2,
    LocalServer = 0x4,
    RemoteServer = 0x10,
    All = InprocServer | InprocHandler | LocalServer | RemoteServer,
}

internal enum AudioSessionState
{
    Inactive = 0,
    Active = 1,
    Expired = 2,
}

internal static class AudioIids
{
    public static readonly Guid IAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
}

[ComImport]
[Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorComObject
{
}

[ComImport]
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    void EnumAudioEndpoints(EDataFlow dataFlow, uint stateMask, out IMMDeviceCollection devices);

    void GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);

    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

    void RegisterEndpointNotificationCallback(IntPtr client);

    void UnregisterEndpointNotificationCallback(IntPtr client);
}

[ComImport]
[Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    void GetCount(out int count);

    void Item(int index, out IMMDevice device);
}

[ComImport]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    void Activate(ref Guid iid, CLSCTX clsCtx, IntPtr activationParams,
        [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);

    void OpenPropertyStore(uint access, out IntPtr properties);

    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

    void GetState(out uint state);
}

[ComImport]
[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    void GetAudioSessionControl(ref Guid audioSessionGuid, uint streamFlags,
        out IAudioSessionControl sessionControl);

    void GetSimpleAudioVolume(ref Guid audioSessionGuid, uint streamFlags,
        out ISimpleAudioVolume audioVolume);

    void GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);

    void RegisterSessionNotification(IntPtr sessionNotification);

    void UnregisterSessionNotification(IntPtr sessionNotification);

    void RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId,
        IntPtr duckNotification);

    void UnregisterDuckNotification(IntPtr duckNotification);
}

[ComImport]
[Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    void GetCount(out int sessionCount);

    void GetSession(int sessionIndex, out IAudioSessionControl session);
}

[ComImport]
[Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl
{
    void GetState(out AudioSessionState state);

    void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);

    void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid eventContext);

    void GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);

    void SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid eventContext);

    void GetGroupingParam(out Guid groupingParam);

    void SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);

    void RegisterAudioSessionNotification(IntPtr newNotifications);

    void UnregisterAudioSessionNotification(IntPtr newNotifications);
}

[ComImport]
[Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    // ── IAudioSessionControl 的 9 个槽位（必须逐个列出，不能靠接口继承）──
    void GetState(out AudioSessionState state);

    void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);

    void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid eventContext);

    void GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);

    void SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid eventContext);

    void GetGroupingParam(out Guid groupingParam);

    void SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);

    void RegisterAudioSessionNotification(IntPtr newNotifications);

    void UnregisterAudioSessionNotification(IntPtr newNotifications);

    // ── IAudioSessionControl2 ──
    [PreserveSig]
    int GetSessionIdentifier(out IntPtr sessionId);

    [PreserveSig]
    int GetSessionInstanceIdentifier(out IntPtr sessionInstanceId);

    [PreserveSig]
    int GetProcessId(out uint processId);

    [PreserveSig]
    int IsSystemSoundsSession();

    [PreserveSig]
    int SetDuckingPreference(bool optOut);
}

[ComImport]
[Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    void SetMasterVolume(float level, ref Guid eventContext);

    void GetMasterVolume(out float level);

    void SetMute(bool mute, ref Guid eventContext);

    void GetMute(out bool mute);
}

[ComImport]
[Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig]
    int GetPeakValue(out float peak);

    [PreserveSig]
    int GetMeteringChannelCount(out int channelCount);

    [PreserveSig]
    int GetChannelsPeakValues(int channelCount, [Out] float[] peakValues);

    [PreserveSig]
    int QueryHardwareSupport(out int hardwareSupportMask);
}
