using System.Collections.Generic;
using VolumeGuard.Guard;

namespace VolumeGuard.App.ViewModels;

/// <summary>应用行“控制模式”下拉框的选项。</summary>
public sealed class ModeOption
{
    private ModeOption(AppControlMode mode, string name)
    {
        Mode = mode;
        Name = name;
    }

    public AppControlMode Mode { get; }
    public string Name { get; }

    public static IReadOnlyList<ModeOption> All { get; } = new[]
    {
        new ModeOption(AppControlMode.Auto, "自动"),
        new ModeOption(AppControlMode.LimitOnly, "只压低"),
        new ModeOption(AppControlMode.Fixed, "固定"),
        new ModeOption(AppControlMode.Off, "关闭"),
    };
}
