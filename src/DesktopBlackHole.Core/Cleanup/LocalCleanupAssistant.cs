using System.Text;
using System.Text.RegularExpressions;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 无需 API Key 即可开箱运行的本地智能助手：支持自然语言选盘扫描、按分类筛选、大文件/空间占用分析与安全解答。
/// </summary>
public sealed class LocalCleanupAssistant : ICleanupAssistant
{
    private static readonly Regex DrivePattern = new(@"(?<![A-Za-z])([A-Za-z])\s*(?::|：|盘)", RegexOptions.Compiled);

    public string ModeLabel => "本地智能模式";

    public Task<CleanupAssistantReply> ReplyAsync(
        string userMessage,
        CleanupAssistantContext context,
        CancellationToken cancellationToken = default)
    {
        var text = (userMessage ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return Task.FromResult(new CleanupAssistantReply("你想先扫哪块盘？可以说「扫 C 盘」「分析清单」「只看大文件」或「怎么还原」。"));
        }

        var lower = text.ToLowerInvariant();

        // 1. 安全与还原疑问
        if (ContainsAny(lower, "永久", "粉碎", "还原", "恢复", "安全", "误删", "回收站"))
        {
            return Task.FromResult(new CleanupAssistantReply(
                "所有清理都只走 Windows 回收站（FOF_ALLOWUNDO），没有永久删除入口；删错随时可以去回收站右键「还原」。系统关键目录会被自动拦截，系统盘也不会替你预选或提供全选。"));
        }

        // 2. 清空勾选
        if (ContainsAny(lower, "清空勾选", "取消勾选", "全不选", "都不选", "取消选择"))
        {
            return Task.FromResult(new CleanupAssistantReply("已帮你取消所有勾选。", ClearSelection: true));
        }

        // 3. 检测是否指定了盘符或要求扫描
        var matchedDrive = FindMentionedDrive(text, context.Drives);
        var wantsScan = ContainsAny(lower, "扫描", "扫一下", "扫一扫", "扫", "清理", "查一下", "看看", "scan");
        var wantsFilter = DetectCategoryFilter(lower, context.Rows);

        if (matchedDrive is not null && (wantsScan || !string.Equals(matchedDrive.Root, context.SelectedDrive, StringComparison.OrdinalIgnoreCase)))
        {
            var note = matchedDrive.IsSystemDrive
                ? "系统盘会跳过关键目录且不预选，扫完请逐项勾选。"
                : "这是数据盘，大文件与安装包也不会自动勾选，扫完再由你决定。";
            return Task.FromResult(new CleanupAssistantReply(
                $"好的，切到 {matchedDrive.DisplayName} 并开始扫描。{note}",
                SwitchDriveRoot: matchedDrive.Root,
                TriggerScan: true,
                FilterCategory: wantsFilter));
        }

        if (wantsScan && string.IsNullOrWhiteSpace(context.SelectedDrive))
        {
            var defaultDrive = context.Drives.FirstOrDefault(d => d.IsSystemDrive) ?? context.Drives.FirstOrDefault();
            if (defaultDrive is not null)
            {
                return Task.FromResult(new CleanupAssistantReply(
                    $"你还没选盘，我先帮你切到 {defaultDrive.DisplayName} 扫描看看。",
                    SwitchDriveRoot: defaultDrive.Root,
                    TriggerScan: true,
                    FilterCategory: wantsFilter));
            }
        }

        if (wantsScan && !ContainsAny(lower, "分析", "总结", "哪些", "推荐", "建议"))
        {
            return Task.FromResult(new CleanupAssistantReply(
                $"这就重新扫描 {context.SelectedDrive?.TrimEnd('\\')}，稍等片刻。",
                TriggerScan: true,
                FilterCategory: wantsFilter));
        }

        // 4. 分类筛选
        if (wantsFilter is not null && !ContainsAny(lower, "分析", "总结", "哪些", "推荐"))
        {
            var label = wantsFilter == CleanupPanelModel.AllCategory ? "全部候选项" : $"「{wantsFilter}」";
            return Task.FromResult(new CleanupAssistantReply(
                $"已帮你把下方清单筛选为 {label}。",
                FilterCategory: wantsFilter));
        }

        // 5. 分析当前清单 / 哪些可以安全删 / 最大的文件
        if (context.LastReview is null)
        {
            return Task.FromResult(new CleanupAssistantReply(
                "当前还没有扫描结果。你可以直接对我说「扫 C 盘」或「扫 D 盘」，也可以在下方下拉框选好磁盘点扫描。"));
        }

        return Task.FromResult(new CleanupAssistantReply(
            BuildAnalysis(context, wantsFilter),
            FilterCategory: wantsFilter));
    }

    private static string BuildAnalysis(CleanupAssistantContext context, string? focusCategory)
    {
        var rows = context.Rows;
        if (rows.Count == 0)
        {
            return $"当前 {context.SelectedDrive?.TrimEnd('\\')} 没有扫出可提议的文件。可以换一块盘再试试。";
        }

        var totalBytes = rows.Sum(r => r.Candidate.SizeBytes ?? 0);
        var byCategory = rows
            .GroupBy(r => r.Category)
            .Select(g => new { Name = g.Key, Count = g.Count(), Bytes = g.Sum(x => x.Candidate.SizeBytes ?? 0) })
            .OrderByDescending(g => g.Bytes)
            .ToList();

        var sb = new StringBuilder();
        sb.Append($"当前共找到 {rows.Count} 项，合计 {CleanupRow.FormatBytes(totalBytes)}：");
        foreach (var group in byCategory.Take(4))
        {
            sb.Append($"\n• {group.Name}：{group.Count} 项（{CleanupRow.FormatBytes(group.Bytes)}）");
        }

        var topFiles = rows
            .Where(r => focusCategory is null || focusCategory == CleanupPanelModel.AllCategory || r.Category == focusCategory)
            .OrderByDescending(r => r.Candidate.SizeBytes ?? 0)
            .Take(3)
            .ToList();

        if (topFiles.Count > 0)
        {
            sb.Append("\n\n体积最大的前几项：");
            foreach (var item in topFiles)
            {
                sb.Append($"\n• {item.FileName}（{item.SizeLabel}，{item.Category}/{item.RiskLabel}）");
            }
        }

        var reviewCount = rows.Count(r => r.Risk == PathRisk.NeedsReview);
        if (reviewCount > 0)
        {
            sb.Append($"\n\n建议：优先清理「用户临时文件」「浏览器缓存」「开发缓存」；标为「需审阅」的 {reviewCount} 项及大文件/安装包请点右侧「定位」确认后再勾。");
        }
        else
        {
            sb.Append("\n\n建议：缓存与临时文件通常可放心勾选回收；大文件与安装包建议点「定位」确认不需要后再勾。");
        }

        return sb.ToString();
    }

    private static DriveChoice? FindMentionedDrive(string text, IReadOnlyList<DriveChoice> drives)
    {
        if (text.Contains("系统盘", StringComparison.OrdinalIgnoreCase))
        {
            return drives.FirstOrDefault(d => d.IsSystemDrive);
        }

        if (text.Contains("数据盘", StringComparison.OrdinalIgnoreCase))
        {
            return drives.FirstOrDefault(d => !d.IsSystemDrive);
        }

        var match = DrivePattern.Match(text);
        if (match.Success)
        {
            var letter = char.ToUpperInvariant(match.Groups[1].Value[0]);
            var root = letter + ":\\";
            return drives.FirstOrDefault(d => string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    private static string? DetectCategoryFilter(string lower, IReadOnlyList<CleanupRow> rows)
    {
        if (ContainsAny(lower, "全部", "所有分类", "显示全部", "all"))
        {
            return CleanupPanelModel.AllCategory;
        }

        if (ContainsAny(lower, "大文件", "最大", "占空间", "large"))
        {
            return MatchExistingCategory(rows, "大文件") ?? "大文件";
        }

        if (ContainsAny(lower, "浏览器", "chrome", "edge", "缓存", "cache"))
        {
            return MatchExistingCategory(rows, "缓存") ?? "浏览器缓存";
        }

        if (ContainsAny(lower, "安装包", "下载", "exe", "msi", "压缩包"))
        {
            return MatchExistingCategory(rows, "下载") ?? "下载安装包";
        }

        if (ContainsAny(lower, "临时", "temp"))
        {
            return MatchExistingCategory(rows, "临时") ?? "用户临时文件";
        }

        return null;
    }

    private static string? MatchExistingCategory(IReadOnlyList<CleanupRow> rows, string keyword)
    {
        return rows
            .Select(r => r.Category)
            .FirstOrDefault(c => c.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsAny(string text, params string[] keywords)
    {
        foreach (var keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
