using DesktopBlackHole.Core.Recycle;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 量子清理面板的台词。第一版是固定对白，后续可换成真正的对话模块。
/// Welcome 和 AfterScan 保持原样；其余是对话节奏需要的额外台词，给了默认实现，旧实现不必改。
/// </summary>
public interface ICleanupNarrator
{
    string Welcome { get; }

    string AfterScan(CleanupReviewList review);

    /// <summary>正在回复状态的小标题。</summary>
    string ThinkingTitle => "正在回复";

    /// <summary>正在回复状态的副标题。</summary>
    string ThinkingDetail => "正在理解你的意思...";

    /// <summary>用户选定磁盘后的气泡。盘符要去掉末尾反斜杠：C:\ → C:。</summary>
    string DriveSelected(string driveRoot, bool isSystemDrive) =>
        "已选择 " + driveRoot.TrimEnd('\\') + (isSystemDrive ? "（系统盘）" : "（数据盘）")
        + "。接下来想怎么清理？";

    /// <summary>开始扫描前的说明。只承诺临时文件，不夸大成整盘扫描。</summary>
    string Scanning(string driveRoot) =>
        "好的，这就给 " + driveRoot.TrimEnd('\\')
        + " 做一次扫描，先看临时文件，看看能提议哪些。清出清单后，要你确认才会送进回收站。";

    /// <summary>确认后的结果说明。</summary>
    string AfterCommit(RecycleOutcome outcome) =>
        outcome.Sent
            ? "已送入回收站，共 " + outcome.SentPaths.Count + " 项。回收站里还能还原，没有永久删除。"
            : "这次没有送进回收站：" + outcome.Message;
}
