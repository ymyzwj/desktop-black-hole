namespace DesktopBlackHole.Core.Cleanup;

public sealed class ScriptedCleanupNarrator : ICleanupNarrator
{
    public string Welcome =>
        "黑洞：要清理哪块盘？我这次只看临时文件，而且只在你确认后送进回收站。系统盘必须逐项勾选，我不会自动收走。";

    public string AfterScan(CleanupReviewList review)
    {
        if (review.Items.Count == 0)
        {
            return "黑洞：这块盘上没有我敢提议的临时文件。";
        }

        if (review.IsSystemDrive)
        {
            return "黑洞：找到 " + review.Items.Count
                + " 项。这是系统盘，列表里的每一项都要你亲自勾选，确认后才进入回收站。";
        }

        return "黑洞：找到 " + review.Items.Count
            + " 项。勾选后确认，我会送进回收站，不会直接粉碎。";
    }
}
