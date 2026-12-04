using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Recycle;

/// <summary>回收意图。量子清理始终要求逐项列表；拖入黑洞的是另一条确认路径。</summary>
public enum RecycleIntent
{
    AbsorbDroppedFiles = 0,
    QuantumCleanup = 1,
}

/// <summary>
/// 一次回收请求。构造它不会删除任何文件。
/// 量子清理的 <see cref="Paths"/> 必须就是用户勾选的审阅列表。
/// </summary>
public sealed class RecycleBatch
{
    public RecycleBatch(
        RecycleIntent intent,
        IReadOnlyList<string> paths,
        bool userConfirmed,
        IReadOnlyList<string> explicitlyApprovedPaths)
    {
        Intent = intent;
        Paths = paths ?? throw new ArgumentNullException(nameof(paths));
        UserConfirmed = userConfirmed;
        ExplicitlyApprovedPaths = explicitlyApprovedPaths ?? throw new ArgumentNullException(nameof(explicitlyApprovedPaths));
    }

    public RecycleIntent Intent { get; }

    public IReadOnlyList<string> Paths { get; }

    public bool UserConfirmed { get; }

    public IReadOnlyList<string> ExplicitlyApprovedPaths { get; }

    public static RecycleBatch ForAbsorb(IReadOnlyList<string> paths, IReadOnlyList<string> explicitlyApproved)
    {
        return new RecycleBatch(RecycleIntent.AbsorbDroppedFiles, paths, true, explicitlyApproved);
    }

    public static RecycleBatch ForQuantumCleanup(IReadOnlyList<string> explicitlyApproved)
    {
        return new RecycleBatch(RecycleIntent.QuantumCleanup, explicitlyApproved, true, explicitlyApproved);
    }

    public static RecycleBatch Unconfirmed(RecycleIntent intent, IReadOnlyList<string> paths)
    {
        return new RecycleBatch(intent, paths, false, Array.Empty<string>());
    }
}

public sealed record BlockedPath(PathAssessment Assessment, string Reason);

public sealed class RecyclePlan
{
    public RecyclePlan(
        IReadOnlyList<PathAssessment> accepted,
        IReadOnlyList<BlockedPath> blocked,
        bool canExecute,
        string? blockReason)
    {
        Accepted = accepted;
        Blocked = blocked;
        CanExecute = canExecute;
        BlockReason = blockReason;
    }

    public IReadOnlyList<PathAssessment> Accepted { get; }

    public IReadOnlyList<BlockedPath> Blocked { get; }

    public bool CanExecute { get; }

    public string? BlockReason { get; }
}

public sealed record ShellRecycleResult(int NativeCode, bool Aborted, string Message);

/// <summary>网关执行结果。Sent 为 false 时文件应仍留在原地，或仅有已成功进入回收站的较早批次。</summary>
public sealed record RecycleOutcome(
    bool Sent,
    IReadOnlyList<string> SentPaths,
    IReadOnlyList<BlockedPath> Blocked,
    int? NativeCode,
    string Message)
{
    public static RecycleOutcome Refused(string message)
    {
        return new RecycleOutcome(false, Array.Empty<string>(), Array.Empty<BlockedPath>(), null, message);
    }
}
