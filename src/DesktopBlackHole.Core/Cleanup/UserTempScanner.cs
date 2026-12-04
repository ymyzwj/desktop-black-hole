using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 第一版扫描器只提议临时文件，不遍历整块磁盘。
/// 用户临时目录标为普通项；Windows\Temp 标为需审阅。系统关键路径由会话丢弃。
/// </summary>
public sealed class UserTempScanner : ICleanupScanner
{
    public const int MaxFilesPerRoot = 200;

    public const int MaxDepth = 4;

    private readonly IFileCatalog _catalog;
    private readonly PathSafetyClassifier _classifier;

    public UserTempScanner(IFileCatalog catalog, PathSafetyClassifier? classifier = null)
    {
        _catalog = catalog;
        _classifier = classifier ?? new PathSafetyClassifier();
    }

    public string Id => "user-temp";

    public IReadOnlyList<CleanupCandidate> Scan(CleanupScanRequest request, CancellationToken cancellationToken)
    {
        var results = new List<CleanupCandidate>();
        Consider(request, request.Layout.TempPath, "用户临时文件", results, cancellationToken);
        var windowsTemp = WindowsPath.Join(request.Layout.WindowsDirectory, "Temp");
        Consider(request, windowsTemp, "Windows 临时文件", results, cancellationToken);
        return results;
    }

    private void Consider(
        CleanupScanRequest request,
        string directory,
        string category,
        List<CleanupCandidate> results,
        CancellationToken cancellationToken)
    {
        if (!WindowsPath.TryNormalize(directory, out var dir, out _))
        {
            return;
        }

        if (!WindowsPath.SameDrive(dir, request.DriveRoot) || !_catalog.DirectoryExists(dir))
        {
            return;
        }

        foreach (var file in _catalog.EnumerateFiles(dir, MaxDepth, MaxFilesPerRoot, cancellationToken))
        {
            var assessment = _classifier.Classify(file.FullPath, request.Layout);
            if (assessment.Risk == PathRisk.Forbidden)
            {
                continue;
            }

            results.Add(new CleanupCandidate(assessment.FullPath, file.Length, category, assessment));
        }
    }
}
