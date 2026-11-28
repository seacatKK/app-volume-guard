using System.Runtime.InteropServices;
using System.Text;

namespace VolumeGuard.Audio;

/// <summary>排查用：列出所有输出设备及其上的音频会话。</summary>
public static class AudioDiagnostics
{
    public static string Dump()
    {
        var sb = new StringBuilder();
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        sb.AppendLine("默认设备：");
        foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
        {
            try
            {
                en.GetDefaultAudioEndpoint(EDataFlow.Render, role, out var dev);
                dev.GetId(out string id);
                sb.AppendLine($"  {role}: {id}");
            }
            catch (Exception ex) { sb.AppendLine($"  {role}: 无 ({ex.Message})"); }
        }

        sb.AppendLine("所有输出端点：");
        en.EnumAudioEndpoints(EDataFlow.Render, 1, out var col);
        col.GetCount(out int count);
        for (int i = 0; i < count; i++)
        {
            col.Item(i, out var dev);
            dev.GetId(out string id);
            dev.GetState(out uint state);
            sb.AppendLine($"  [{i}] {id} state={state}");
            try
            {
                var iid = AudioIids.IAudioSessionManager2;
                dev.Activate(ref iid, CLSCTX.All, IntPtr.Zero, out var obj);
                var mgr = (IAudioSessionManager2)obj;
                mgr.GetSessionEnumerator(out var sessions);
                sessions.GetCount(out int sn);
                sb.AppendLine($"       会话数={sn}");
                for (int k = 0; k < sn; k++)
                {
                    try
                    {
                        sessions.GetSession(k, out var ctl);
                        var c2 = ctl as IAudioSessionControl2;
                        var st = AudioSessionState.Expired;
                        uint pid = 0;
                        string sid = "";
                        c2?.GetState(out st);
                        c2?.GetProcessId(out pid);
                        int sys = c2?.IsSystemSoundsSession() ?? -1;
                        if (c2 != null && c2.GetSessionInstanceIdentifier(out IntPtr sidPtr) == 0 &&
                            sidPtr != IntPtr.Zero)
                        {
                            sid = Marshal.PtrToStringUni(sidPtr) ?? "";
                            Marshal.FreeCoTaskMem(sidPtr);
                        }
                        sb.AppendLine($"         - state={st} pid={pid} sys={sys} id={sid}");
                    }
                    catch (Exception ex) { sb.AppendLine("         ! " + ex.Message); }
                }
            }
            catch (Exception ex) { sb.AppendLine("      激活失败: " + ex.Message); }
        }
        return sb.ToString();
    }
}
