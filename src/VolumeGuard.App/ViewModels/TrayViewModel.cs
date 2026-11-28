using System.Windows;
using System.Windows.Input;
using VolumeGuard.App.UI;

namespace VolumeGuard.App.ViewModels;

/// <summary>托盘右键菜单的命令集合，DataContext 在 App.xaml 的 TaskbarIcon 上。</summary>
public sealed class TrayViewModel
{
    private static App CurrentApp => (App)Application.Current;

    public ICommand ShowWindowCommand { get; } = new RelayCommand(() => CurrentApp.ShowMain());

    public ICommand HideWindowCommand { get; } = new RelayCommand(() => CurrentApp.HideMain());

    public ICommand ToggleAutoCommand { get; } = new RelayCommand(() => CurrentApp.ToggleAutoFromTray());

    public ICommand ExitCommand { get; } = new RelayCommand(() => CurrentApp.ExitApp());
}
