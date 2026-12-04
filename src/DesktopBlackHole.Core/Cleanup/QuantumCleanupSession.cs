using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 量子清理会话：选盘、扫描、拿到审阅列表，用户确认后才送入回收站。
/// 只能提交本次扫描里出现过的路径。系统盘同样必须逐项列出，不能只丢一个盘符进来。
/// </summary>
public sealed class QuantumCleanupSession
{
    private readonly ISystemLayout _layout;
    private readonly IReadOnlyList<ICleanupScanner> _scanners;
    private readonly RecycleBinGateway _gateway;
    private readonly PathSafetyClassifier _classifier;
    private CleanupReviewList? _last;

    public QuantumCleanupSession(
        ISystemLayout layout,
        IEnumerable<ICleanupScanner> scanners,
        RecycleBinGateway gateway,
        PathSafetyClassifier? classifier = null)
    {
        _layout = layout;
        _scanners = scanners.ToArray();
        _gateway = gateway;
        _classifier = classifier ?? new PathSafetyClassifier();
    }

    public CleanupReviewList? LastReview => _last;

    public CleanupReviewList Scan(string driveRoot, CancellationToken cancellationToken = default)
    {
        if (!WindowsPath.TryNormalize(driveRoot, out var root, out var error) || !WindowsPath.IsDriveRoot(root))
        {
            throw new ArgumentException(error ?? "需要磁盘根目录，例如 C:\\", nameof(driveRoot));
        }

        var request = new CleanupScanRequest(root, _layout);
        var items = new List<CleanupCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var scanner in _scanners)
        {
            foreach (var item in scanner.Scan(request, cancellationToken))
            {
                var assessment = _classifier.Classify(item.FullPath, _layout);
                if (assessment.Risk == PathRisk.Forbidden)
                {
                    continue;
                }

                if (!WindowsPath.SameDrive(assessment.FullPath, root))
                {
                    continue;
                }

                if (!seen.Add(assessment.FullPath))
                {
                    continue;
                }

                items.Add(new CleanupCandidate(assessment.FullPath, item.SizeBytes, item.Category, assessment));
            }
        }

        items.Sort((left, right) => (right.SizeBytes ?? 0).CompareTo(left.SizeBytes ?? 0));
        var isSystemDrive = string.Equals(root, _layout.SystemDriveRoot, StringComparison.OrdinalIgnoreCase);
        _last = new CleanupReviewList(root, isSystemDrive, RequiresExplicitReview: true, items);
        return _last;
    }

    public RecycleOutcome Commit(
        IReadOnlyCollection<string> approvedPaths,
        bool userConfirmed,
        IRecycleBin sink)
    {
        if (_last is null)
        {
            return RecycleOutcome.Refused("尚未扫描，不能清理");
        }

        var scanned = new HashSet<string>(
            _last.Items.Select(item => item.Assessment.FullPath),
            StringComparer.OrdinalIgnoreCase);
        var approved = new List<string>();
        foreach (var raw in approvedPaths)
        {
            if (!WindowsPath.TryNormalize(raw, out var full, out _))
            {
                continue;
            }

            if (scanned.Contains(full))
            {
                approved.Add(full);
            }
        }

        if (!userConfirmed)
        {
            return _gateway.Execute(
                RecycleBatch.Unconfirmed(RecycleIntent.QuantumCleanup, approved),
                sink,
                _layout);
        }

        return _gateway.Execute(RecycleBatch.ForQuantumCleanup(approved), sink, _layout);
    }
}
