namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 量子清理的提议来源。新扫描器只返回候选，不删除。
/// 会话会重新分类，并丢掉系统关键路径。
/// </summary>
public interface ICleanupScanner
{
    string Id { get; }

    IReadOnlyList<CleanupCandidate> Scan(CleanupScanRequest request, CancellationToken cancellationToken);
}
