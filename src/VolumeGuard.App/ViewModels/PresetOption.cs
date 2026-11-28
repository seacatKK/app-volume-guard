namespace VolumeGuard.App.ViewModels;

/// <summary>应用行下拉框里的一个选项：空 Id 表示跟随默认预设。</summary>
public sealed class PresetOption
{
    public PresetOption(string id, string name, string rangeText)
    {
        Id = id;
        Name = name;
        RangeText = rangeText;
    }

    public string Id { get; }
    public string Name { get; }
    public string RangeText { get; }
}
