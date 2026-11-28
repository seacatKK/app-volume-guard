using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using VolumeGuard.App.ViewModels;
using VolumeGuard.Guard;
using Application = System.Windows.Application;

namespace VolumeGuard.App;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer;
    private readonly GuardSettings _settings;

    public MainWindow(VolumeGuardService service, GuardSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        ViewModel = new MainViewModel(service, settings);
        DataContext = ViewModel;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => ViewModel.Tick();
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    public MainViewModel ViewModel { get; }

    /// <summary>由 App 在真正退出时置 true，绕过“关闭到托盘”。</summary>
    public bool AllowClose { get; set; }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { /* 拖动被系统取消 */ }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Settings_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).OpenSettings();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (AllowClose)
        {
            base.OnClosing(e);
            return;
        }

        var app = (App)Application.Current;

        if (!_settings.CloseToTray)
        {
            // 不能在本窗口的 Closing 事件里再次 Close()（WPF 会抛
            // “窗口关闭期间无法调用 Close”），因此取消这次关闭，等事件结束后再退出。
            e.Cancel = true;
            Dispatcher.BeginInvoke(new Action(app.ExitApp));
            return;
        }

        if (app.TrayAvailable && app.TrayVisible)
        {
            e.Cancel = true;
            Hide();
            app.ShowTrayHint();
            return;
        }

        // 托盘图标没加上，或者被 Windows 11 收进了 ^ 隐藏区：
        // 不要隐藏窗口，否则用户会找不到入口。改为最小化到任务栏，并在底部说明原因。
        e.Cancel = true;
        app.NotifyTrayFallback(app.TrayAvailable);
        WindowState = WindowState.Minimized;
    }
}
