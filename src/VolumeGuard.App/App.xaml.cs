using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using VolumeGuard.Guard;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace VolumeGuard.App;

public partial class App : Application
{
    private const int SwRestore = 9;
    private const string ShowEventName = @"Local\VolumeGuard.ShowWindow";
    private const string MutexName = @"Local\VolumeGuard_SingleInstance";
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x5647;
    private const uint ModAlt = 0x1;
    private const uint ModControl = 0x2;
    private const uint ModShift = 0x4;
    private const uint VkV = 0x56;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier id, out Rect rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returned);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private HwndSource? _hotkeySource;
    private IntPtr _hotkeyHwnd;
    private bool _hotkeyRegistered;
    private int _integrityRid;
    private bool _exiting;
    private bool _trayHintShown;
    private bool _trayFallbackShown;

    public GuardSettings Settings { get; private set; } = null!;
    public VolumeGuardService Service { get; private set; } = null!;
    public new MainWindow MainWindow { get; private set; } = null!;

    private TaskbarIcon? _trayIcon;

    /// <summary>托盘图标是否真的加上了。加不上时关闭窗口会退化为最小化到任务栏。</summary>
    public bool TrayAvailable => _trayIcon != null && _trayIcon.IsCreated;

    /// <summary>当前进程是否以低完整性（沙箱）运行。低权限下 Windows 会拒绝托盘图标。</summary>
    public bool IsLowIntegrity => _integrityRid > 0 && _integrityRid < 0x2000;

    /// <summary>图标是否真的显示在任务栏可见区域（false = 被 Windows 收进 ^ 隐藏区）。</summary>
    public bool TrayVisible
    {
        get
        {
            if (_trayIcon is not { IsCreated: true }) return false;
            try
            {
                var tray = _trayIcon.TrayIcon;
                if (tray == null) return false;
                var id = new NotifyIconIdentifier
                {
                    cbSize = Marshal.SizeOf<NotifyIconIdentifier>(),
                    hWnd = tray.WindowHandle,
                    uID = 0,
                    guidItem = tray.Id,
                };
                if (Shell_NotifyIconGetRect(ref id, out Rect rect) != 0) return false;
                return rect.Right > rect.Left && rect.Bottom > rect.Top;
            }
            catch
            {
                return false;
            }
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _mutex = new Mutex(true, MutexName, out bool created);
        if (!created)
        {
            // 第二次启动：把已经在运行的实例叫出来（托盘图标找不到时的兜底入口）
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
            }
            catch
            {
                MessageBox.Show("音量平衡已经在运行，但没能唤出它的窗口。\r\n" +
                                "请在任务栏找一下，或按 Ctrl+Alt+Shift+V。",
                    "VolumeGuard", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var listener = new Thread(() =>
        {
            while (true)
            {
                try { _showEvent.WaitOne(); }
                catch { return; }
                try { Dispatcher.BeginInvoke(new Action(ShowMain)); }
                catch { return; }
            }
        })
        {
            IsBackground = true,
            Name = "VolumeGuard.ShowWindowListener",
        };
        listener.Start();

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        Settings = GuardSettings.Load();
        Service = new VolumeGuardService(Settings);
        _integrityRid = GetIntegrityRid();

        Log($"启动 pid={Environment.ProcessId} session={Process.GetCurrentProcess().SessionId} " +
            $"user={Environment.UserName} integrity=0x{_integrityRid:X} " +
            $"shell=0x{FindWindow("Shell_TrayWnd", null):X}");

        MainWindow = new MainWindow(Service, Settings);
        MainWindow.Show();

        RegisterHotkey();
        CreateTray();
        SessionEnding += (_, _) => ExitApp();
    }

    private void RegisterHotkey()
    {
        try
        {
            _hotkeyHwnd = new WindowInteropHelper(MainWindow).Handle;
            _hotkeySource = HwndSource.FromHwnd(_hotkeyHwnd);
            _hotkeySource?.AddHook(HotkeyWndProc);
            _hotkeyRegistered = RegisterHotKey(_hotkeyHwnd, HotkeyId,
                ModControl | ModAlt | ModShift, VkV);
            Log($"热键注册：{_hotkeyRegistered}");
        }
        catch (Exception ex)
        {
            Log("热键注册失败：" + ex);
        }
    }

    private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            ShowMain();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void CreateTray()
    {
        try
        {
            _trayIcon = (TaskbarIcon)FindResource("Taskbar");
            if (_trayIcon.ContextMenu != null)
                _trayIcon.ContextMenu.DataContext = _trayIcon.DataContext;
        }
        catch (Exception ex)
        {
            _trayIcon = null;
            Log("托盘初始化失败：" + ex);
            return;
        }

        TryCreateTrayIcon();

        if (!TrayAvailable)
        {
            if (IsLowIntegrity)
            {
                // 低权限（沙箱）进程会被 Windows 的 UIPI 拦住，无法把图标加进中/高完整性的 Explorer
                MainWindow.ViewModel.TrayFallbackActive = true;
                MainWindow.ViewModel.SetNotice(
                    "低权限运行，系统拒绝托盘图标。请用程序目录的“以管理员身份运行.cmd”启动。");
                return;
            }

            // 开机自启时 Explorer 可能还没准备好；H.NotifyIcon 的 ForceCreate 失败会抛异常
            var retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            int attempts = 0;
            retry.Tick += (_, _) =>
            {
                attempts++;
                TryCreateTrayIcon();
                if (TrayAvailable || attempts >= 6)
                {
                    retry.Stop();
                    if (!TrayAvailable)
                    {
                        MainWindow.ViewModel.TrayFallbackActive = true;
                        MainWindow.ViewModel.SetNotice(
                            "系统托盘不可用（Shell_NotifyIcon 被拒绝）。窗口会保留在任务栏；" +
                            "Ctrl+Alt+Shift+V 可随时打开。");
                    }
                }
            };
            retry.Start();
        }
    }

    private void TryCreateTrayIcon()
    {
        if (_trayIcon == null) return;
        try
        {
            Log($"托盘图标句柄={_trayIcon.TrayIcon.Icon}");
            _trayIcon.ForceCreate(false);
        }
        catch (Exception ex)
        {
            Log("ForceCreate 失败：" + ex.Message);
        }
        Log($"H.NotifyIcon IsCreated={_trayIcon.IsCreated} IconSource={_trayIcon.IconSource?.GetType().Name ?? "null"}");
    }

    public void ToggleAutoFromTray()
    {
        bool on = !Service.AutoAdjust;
        Service.SetAuto(on);
        Settings.StartMonitoring = on;
        Settings.Save();
        MainWindow.ViewModel.NotifyAutoChanged();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log("未处理异常：" + e.Exception);
        MessageBox.Show("出了点问题，已记录日志：\r\n" + e.Exception.Message,
            "VolumeGuard", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static int GetIntegrityRid()
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x8, out token)) return -1;
            GetTokenInformation(token, 25, IntPtr.Zero, 0, out int length);
            IntPtr buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (!GetTokenInformation(token, 25, buffer, length, out length)) return -2;
                IntPtr sid = Marshal.ReadIntPtr(buffer);
                byte count = Marshal.ReadByte(sid, 1);
                return count > 0 ? Marshal.ReadInt32(sid, 8 + 4 * (count - 1)) : -3;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            if (token != IntPtr.Zero) CloseHandle(token);
        }
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(GuardSettings.Directory);
            File.AppendAllText(Path.Combine(GuardSettings.Directory, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\r\n");
        }
        catch { }
    }

    // ── 窗口/托盘 ────────────────────────────────────────────────────────────

    public void ShowMain()
    {
        if (MainWindow == null) return;
        MainWindow.Show();
        try
        {
            // 托盘不可用时的降级路径会用 Win32 SW_MINIMIZE 最小化，
            // 这时 WPF 的 WindowState 仍是 Normal，只设 Normal 唤不回来。
            ShowWindow(new WindowInteropHelper(MainWindow).Handle, SwRestore);
        }
        catch { }
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    public void ShowTrayHint()
    {
        if (_trayHintShown) return;
        _trayHintShown = true;
        try
        {
            _trayIcon?.ShowNotification("音量平衡",
                "已最小化到托盘。如果任务栏上看不到图标，请点右下角 ^ 展开隐藏图标；" +
                "也可以按 Ctrl+Alt+Shift+V 随时打开主界面。",
                NotificationIcon.Info);
        }
        catch
        {
            // 通知被系统关闭时忽略
        }
    }

    public void HideMain()
    {
        if (MainWindow != null) MainWindow.Hide();
    }

    /// <summary>托盘图标不可用/被隐藏时，关闭窗口不隐藏，改为最小化并说明原因。</summary>
    public void NotifyTrayFallback(bool iconAdded)
    {
        string reason = iconAdded
            ? "托盘图标在 ^ 隐藏区；关闭窗口已改为最小化到任务栏"
            : "系统不允许创建托盘图标；关闭窗口已改为最小化到任务栏";

        MainWindow.ViewModel.TrayFallbackActive = true;
        MainWindow.ViewModel.SetNotice(reason + "。Ctrl+Alt+Shift+V 可随时打开。");

        if (!_trayFallbackShown)
        {
            _trayFallbackShown = true;
            Log("托盘降级：" + reason);
        }
    }

    public void OpenSettings()
    {
        var w = new SettingsWindow(Settings) { Owner = MainWindow };
        w.ShowDialog();
        MainWindow.ViewModel.SyncFromSettings();
    }

    public void OpenPresetManager()
    {
        var w = new PresetManagerWindow(Settings) { Owner = MainWindow };
        w.ShowDialog();
        MainWindow.ViewModel.RefreshPresets();
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            if (Settings.RestoreOnExit) Service.RestoreAll();
        }
        catch { }
        try { Settings.Save(); } catch { }
        Service.Dispose();

        try { _trayIcon?.Dispose(); } catch { }
        _trayIcon = null;

        try
        {
            if (_hotkeyRegistered) UnregisterHotKey(_hotkeyHwnd, HotkeyId);
            _hotkeySource?.RemoveHook(HotkeyWndProc);
        }
        catch { }
        _hotkeyRegistered = false;

        try { _showEvent?.Dispose(); } catch { }
        _showEvent = null;

        if (MainWindow != null)
        {
            MainWindow.AllowClose = true;
            MainWindow.Close();
        }
        Shutdown();
    }
}
