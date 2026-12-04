using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 发现占用空间较大的文件（默认 >= 50 MB）。
/// 系统盘只查安全用户目录（Downloads/Desktop/Videos），不碰系统目录；数据盘扫描浅层用户目录并过滤禁止路径。
/// </summary>
public sealed class LargeFileScanner : ICleanupScanner
{
    public const long DefaultMinBytes = 50L * 1024 * 1024;
    public const int MaxCandidates = 80;
    public const int MaxScanEntries = 800;
    public const int MaxDepth = 3;

    private readonly IFileCatalog _catalog;
    private readonly PathSafetyClassifier _classifier;
    private readonly long _minBytes;

    public LargeFileScanner(
        IFileCatalog catalog,
        PathSafetyClassifier? classifier = null,
        long minBytes = DefaultMinBytes)
    {
        _catalog = catalog;
        _classifier = classifier ?? new PathSafetyClassifier();
        _minBytes = Math.Max(1024 * 1024, minBytes);
    }

    public string Id => "large-files";

    public IReadOnlyList<CleanupCandidate> Scan(CleanupScanRequest request, CancellationToken cancellationToken)
    {
        var results = new List<CleanupCandidate>();
        var isSystemDrive = WindowsPath.SameDrive(request.DriveRoot, request.Layout.SystemDriveRoot);

        if (isSystemDrive)
        {
            if (WindowsPath.TryNormalize(request.Layout.UserProfile, out var profile, out _))
            {
                foreach (var folder in new[] { "Downloads", "Videos", "Desktop" })
                {
                    ScanRoot(request, WindowsPath.Join(profile, folder), results, cancellationToken);
                }
            }
        }
        else
        {
            ScanRoot(request, request.DriveRoot, results, cancellationToken);
        }

        return results;
    }

    private void ScanRoot(
        CleanupScanRequest request,
        string rootDir,
        List<CleanupCandidate> results,
        CancellationToken cancellationToken)
    {
        if (results.Count >= MaxCandidates
            || !WindowsPath.SameDrive(rootDir, request.DriveRoot)
            || !_catalog.DirectoryExists(rootDir))
        {
            return;
        }

        foreach (var file in _catalog.EnumerateFiles(rootDir, MaxDepth, MaxScanEntries, cancellationToken))
        {
            if (results.Count >= MaxCandidates)
            {
                break;
            }

            if (file.Length < _minBytes)
            {
                continue;
            }

            var assessment = _classifier.Classify(file.FullPath, request.Layout);
            if (assessment.Risk == PathRisk.Forbidden)
            {
                continue;
            }

            results.Add(new CleanupCandidate(assessment.FullPath, file.Length, "大文件", assessment));
        }
    }
}
