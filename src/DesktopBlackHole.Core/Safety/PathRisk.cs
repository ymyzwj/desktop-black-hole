namespace DesktopBlackHole.Core.Safety;

/// <summary>
/// 路径能否进入回收站流程。禁止项即使确认也不会送出。
/// </summary>
public enum PathRisk
{
    /// <summary>普通路径。用户确认后可以送入回收站。</summary>
    Ordinary = 0,

    /// <summary>可以清理，但必须出现在显式审阅列表里。</summary>
    NeedsReview = 1,

    /// <summary>系统关键路径。拒绝送入回收站。</summary>
    Forbidden = 2,
}
