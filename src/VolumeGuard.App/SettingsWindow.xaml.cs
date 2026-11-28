using System;
using System.Windows;
using System.Windows.Input;
using VolumeGuard.Guard;

namespace VolumeGuard.App;

public partial class SettingsWindow : Window
{
    private readonly GuardSettings _s;
    private bool _loading = true;

    public SettingsWindow(GuardSettings settings)
    {
        _s = settings;
        InitializeComponent();

        WindowSlider.Value = _s.WindowSeconds;
        PeriodSlider.Value = _s.ControlIntervalMs;
        StepSlider.Value = _s.MaxStepDb;
        LowHoldSlider.Value = _s.LowVolumeHoldSeconds;
        GateSlider.Value = _s.SilenceGateDb;
        RestoreChk.IsChecked = _s.RestoreOnExit;
        TrayChk.IsChecked = _s.CloseToTray;
        AutostartChk.IsChecked = Autostart.IsEnabled();

        _loading = false;
        UpdateLabels();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { }
    }

    private void WindowSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.WindowSeconds = Math.Round(e.NewValue, 1);
        Save();
    }

    private void PeriodSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.ControlIntervalMs = (int)Math.Round(e.NewValue / 50.0) * 50;
        Save();
    }

    private void StepSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.MaxStepDb = Math.Round(e.NewValue, 1);
        Save();
    }

    private void LowHoldSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.LowVolumeHoldSeconds = Math.Round(e.NewValue, 1);
        Save();
    }

    private void GateSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.SilenceGateDb = Math.Round(e.NewValue, 0);
        Save();
    }

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.RestoreOnExit = RestoreChk.IsChecked == true;
        _s.CloseToTray = TrayChk.IsChecked == true;
        _s.Save();
    }

    private void Autostart_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool want = AutostartChk.IsChecked == true;
        if (!Autostart.Set(want))
        {
            MessageBox.Show("无法写入开机启动项，可能被安全软件或系统策略拦截。\r\n" +
                            "程序本身不受影响，仍可手动运行。",
                "VolumeGuard", MessageBoxButton.OK, MessageBoxImage.Warning);
            _loading = true;
            AutostartChk.IsChecked = Autostart.IsEnabled();
            _loading = false;
        }
    }

    private void Defaults_Click(object sender, RoutedEventArgs e)
    {
        var d = new GuardSettings();
        _s.WindowSeconds = d.WindowSeconds;
        _s.ControlIntervalMs = d.ControlIntervalMs;
        _s.MaxStepDb = d.MaxStepDb;
        _s.LowVolumeHoldSeconds = d.LowVolumeHoldSeconds;
        _s.SilenceGateDb = d.SilenceGateDb;
        _s.RestoreOnExit = d.RestoreOnExit;
        _s.CloseToTray = d.CloseToTray;

        _loading = true;
        WindowSlider.Value = _s.WindowSeconds;
        PeriodSlider.Value = _s.ControlIntervalMs;
        StepSlider.Value = _s.MaxStepDb;
        LowHoldSlider.Value = _s.LowVolumeHoldSeconds;
        GateSlider.Value = _s.SilenceGateDb;
        RestoreChk.IsChecked = _s.RestoreOnExit;
        TrayChk.IsChecked = _s.CloseToTray;
        _loading = false;

        Save();
    }

    private void Save()
    {
        _s.Normalize();
        _s.Save();
        UpdateLabels();
    }

    private void UpdateLabels()
    {
        WindowValue.Text = $"{_s.WindowSeconds:F1} 秒";
        PeriodValue.Text = $"{_s.ControlIntervalMs} ms";
        StepValue.Text = $"{_s.MaxStepDb:F1} dB";
        LowHoldValue.Text = $"{_s.LowVolumeHoldSeconds:F1} 秒";
        GateValue.Text = $"{_s.SilenceGateDb:F0} dB";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        // 关闭设置窗口时再落一次盘，避免最后一项改动只停留在内存里
        _s.Save();
        base.OnClosed(e);
    }
}
