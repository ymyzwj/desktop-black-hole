namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 量子清理面板的台词。第一版是固定对白，后续可换成真正的对话模块。
/// </summary>
public interface ICleanupNarrator
{
    string Welcome { get; }

    string AfterScan(CleanupReviewList review);
}
