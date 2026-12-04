using DesktopBlackHole.Core.Recycle;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 第一版脚本台词。语气按对话面板写，安全边界不交给大模型自由发挥。
/// </summary>
public sealed class ScriptedCleanupNarrator : ICleanupNarrator
{
    public string Welcome =>
        "你好，我是黑洞的量子清理助手，先选要清理的磁盘，系统盘一般最值得先看；选好后我再给你清理方案。清单确认后才会吸入。";

    public string ThinkingTitle => "正在回复";

    public string ThinkingDetail => "正在理解你的意思...";

    public string DriveSelected(string driveRoot, bool isSystemDrive)
    {
        return "已选择 " + driveRoot.TrimEnd('\\') + (isSystemDrive ? "（系统盘）" : "（数据盘）")
            + "。接下来想怎么清理？";
    }

    public string Scanning(string driveRoot)
    {
        return "好的，这就给 " + driveRoot.TrimEnd('\\')
            + " 做一次扫描，先看临时文件，看看能提议哪些。清出清单后，要你确认才会送进回收站。";
    }

    public string AfterScan(CleanupReviewList review)
    {
        if (review.Items.Count == 0)
        {
            return "扫描完了，这块盘上没有我敢提议的临时文件。";
        }

        if (review.IsSystemDrive)
        {
            return "扫描完了，找到 " + review.Items.Count
                + " 项。这是系统盘，我不会替你预选，也没有「全选」；每一项都要你亲自勾选，确认后才进入回收站。";
        }

        return "扫描完了，找到 " + review.Items.Count
            + " 项。普通项可以先替你勾上，需审阅的仍要你自己点；确认后才送进回收站，不会直接粉碎。";
    }

    public string AfterCommit(RecycleOutcome outcome)
    {
        if (outcome.Sent)
        {
            return "已送入回收站，共 " + outcome.SentPaths.Count
                + " 项。回收站里还能还原，没有永久删除。";
        }

        return "这次没有送进回收站：" + outcome.Message;
    }
}
