using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 扫描用户 Downloads 目录中的安装包、未完成下载文件与大体积压缩包。只提议不删除。
/// </summary>
public sealed class DownloadsInstallerScanner : ICleanupScanner
{
    public const int MaxFiles = 100;
    public const int MaxDepth = 2;
    public const long LargeArchiveMinBytes = 50L * 1024 * 1024;

    private static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle", ".cab", ".tmp", ".crdownload", ".part",
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".iso", ".tar", ".gz",
    };

    private readonly IFileCatalog _catalog;
    private readonly PathSafetyClassifier _classifier;

    public DownloadsInstallerScanner(IFileCatalog catalog, PathSafetyClassifier? classifier = null)
    {
        _catalog = catalog;
        _classifier = classifier ?? new PathSafetyClassifier();
    }

    public string Id => "downloads-installers";

    public IReadOnlyList<CleanupCandidate> Scan(CleanupScanRequest request, CancellationToken cancellationToken)
    {
        var results = new List<CleanupCandidate>();
        if (!WindowsPath.TryNormalize(request.Layout.UserProfile, out var profile, out _))
        {
            return results;
        }

        var downloads = WindowsPath.Join(profile, "Downloads");
        if (!WindowsPath.SameDrive(downloads, request.DriveRoot) || !_catalog.DirectoryExists(downloads))
        {
            return results;
        }

        foreach (var file in _catalog.EnumerateFiles(downloads, MaxDepth, MaxFiles * 3, cancellationToken))
        {
            if (results.Count >= MaxFiles)
            {
                break;
            }

            var ext = Path.GetExtension(file.FullPath);
            string? category = null;
            if (InstallerExtensions.Contains(ext))
            {
                category = "下载安装包";
            }
            else if (ArchiveExtensions.Contains(ext) && file.Length >= LargeArchiveMinBytes)
            {
                category = "下载大压缩包";
            }

            if (category is null)
            {
                continue;
            }

            var assessment = _classifier.Classify(file.FullPath, request.Layout);
            if (assessment.Risk == PathRisk.Forbidden)
            {
                continue;
            }

            results.Add(new CleanupCandidate(assessment.FullPath, file.Length, category, assessment));
        }

        return results;
    }
}
