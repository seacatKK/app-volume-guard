namespace VolumeGuard.Guard;

/// <summary>每个应用允许工具做什么。</summary>
public enum AppControlMode
{
    /// <summary>完整自动平衡：偏低提升、偏高降低。</summary>
    Auto,

    /// <summary>只压低：超过上限才降，低于下限不提升。</summary>
    LimitOnly,

    /// <summary>固定音量：不自动写入，保留用户当前百分比。</summary>
    Fixed,

    /// <summary>关闭：不监控、不调节。</summary>
    Off,
}
