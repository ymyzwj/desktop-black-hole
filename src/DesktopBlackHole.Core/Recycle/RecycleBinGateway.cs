using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Recycle;

/// <summary>
/// 唯一应被界面调用的回收入口。未确认、未审阅或系统关键路径不会到达 <see cref="IRecycleBin"/>。
/// </summary>
public sealed class RecycleBinGateway
{
    private readonly PathSafetyClassifier _classifier;

    public RecycleBinGateway(PathSafetyClassifier? classifier = null)
    {
        _classifier = classifier ?? new PathSafetyClassifier();
    }

    public RecyclePlan Plan(RecycleBatch batch, ISystemLayout layout)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(layout);

        var accepted = new List<PathAssessment>();
        var blocked = new List<BlockedPath>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in batch.Paths)
        {
            var assessment = _classifier.Classify(raw, layout);
            if (assessment.Risk != PathRisk.Forbidden && !seen.Add(assessment.FullPath))
            {
                continue;
            }

            if (assessment.Risk == PathRisk.Forbidden)
            {
                blocked.Add(new BlockedPath(assessment, assessment.Reason));
                continue;
            }

            if (!batch.UserConfirmed)
            {
                blocked.Add(new BlockedPath(assessment, "尚未确认，不会送入回收站"));
                continue;
            }

            var needsList = batch.Intent == RecycleIntent.QuantumCleanup
                || assessment.Risk == PathRisk.NeedsReview;
            if (needsList && !IsExplicitlyApproved(batch, assessment.FullPath))
            {
                blocked.Add(new BlockedPath(assessment, "未出现在显式审阅列表中"));
                continue;
            }

            accepted.Add(assessment);
        }

        var canExecute = batch.UserConfirmed && accepted.Count > 0;
        string? blockReason = canExecute
            ? null
            : batch.UserConfirmed ? "没有可送入回收站的路径" : "需要确认后才能送入回收站";

        return new RecyclePlan(accepted, blocked, canExecute, blockReason);
    }

    public RecycleOutcome Execute(RecycleBatch batch, IRecycleBin sink, ISystemLayout layout)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var plan = Plan(batch, layout);
        if (!plan.CanExecute)
        {
            return new RecycleOutcome(
                false,
                Array.Empty<string>(),
                plan.Blocked,
                null,
                plan.BlockReason ?? "未执行");
        }

        var paths = plan.Accepted.Select(item => item.FullPath).ToArray();
        var native = sink.SendToRecycleBin(paths);
        var sent = native.NativeCode == 0 && !native.Aborted;
        return new RecycleOutcome(
            sent,
            sent ? paths : Array.Empty<string>(),
            plan.Blocked,
            native.NativeCode,
            sent ? "已送入回收站" : native.Message);
    }

    private static bool IsExplicitlyApproved(RecycleBatch batch, string normalized)
    {
        foreach (var raw in batch.ExplicitlyApprovedPaths)
        {
            if (WindowsPath.TryNormalize(raw, out var full, out _)
                && string.Equals(full, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
