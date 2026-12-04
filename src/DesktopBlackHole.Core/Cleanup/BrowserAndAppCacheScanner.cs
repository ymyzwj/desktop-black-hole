using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 扫描常见浏览器缓存、应用崩溃转储与开发工具缓存。只提议候选项，不执行删除。
/// </summary>
public sealed class BrowserAndAppCacheScanner : ICleanupScanner
{
    public const int MaxFilesPerRoot = 120;
    public const int MaxDepth = 3;

    private readonly IFileCatalog _catalog;
    private readonly PathSafetyClassifier _classifier;

    public BrowserAndAppCacheScanner(IFileCatalog catalog, PathSafetyClassifier? classifier = null)
    {
        _catalog = catalog;
        _classifier = classifier ?? new PathSafetyClassifier();
    }

    public string Id => "browser-and-app-cache";

    public IReadOnlyList<CleanupCandidate> Scan(CleanupScanRequest request, CancellationToken cancellationToken)
    {
        var results = new List<CleanupCandidate>();
        var local = request.Layout.LocalAppData;

        ConsiderNested(request, local, ["Google", "Chrome", "User Data", "Default", "Cache", "Cache_Data"], "浏览器缓存", results, cancellationToken);
        ConsiderNested(request, local, ["Google", "Chrome", "User Data", "Default", "Code Cache"], "浏览器缓存", results, cancellationToken);
        ConsiderNested(request, local, ["Microsoft", "Edge", "User Data", "Default", "Cache", "Cache_Data"], "浏览器缓存", results, cancellationToken);
        ConsiderNested(request, local, ["Microsoft", "Edge", "User Data", "Default", "Code Cache"], "浏览器缓存", results, cancellationToken);
        ConsiderNested(request, local, ["CrashDumps"], "崩溃转储", results, cancellationToken);
        ConsiderNested(request, local, ["D3DSCache"], "显卡着色器缓存", results, cancellationToken);
        ConsiderNested(request, local, ["pip", "cache"], "开发缓存", results, cancellationToken);
        ConsiderNested(request, local, ["npm-cache"], "开发缓存", results, cancellationToken);

        return results;
    }

    private void ConsiderNested(
        CleanupScanRequest request,
        string rootDir,
        string[] segments,
        string category,
        List<CleanupCandidate> results,
        CancellationToken cancellationToken)
    {
        if (!WindowsPath.TryNormalize(rootDir, out var current, out _))
        {
            return;
        }

        foreach (var seg in segments)
        {
            current = WindowsPath.Join(current, seg);
        }

        if (!WindowsPath.SameDrive(current, request.DriveRoot) || !_catalog.DirectoryExists(current))
        {
            return;
        }

        foreach (var file in _catalog.EnumerateFiles(current, MaxDepth, MaxFilesPerRoot, cancellationToken))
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
