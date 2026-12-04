namespace DesktopBlackHole.Core.Assets;

/// <summary>吸积盘静帧、循环视频、循环帧和预留的 webm 路径。视频解不开时退回循环帧或静帧。</summary>
public sealed record AccretionDiskAssets(
    string? StillPath,
    string? VideoPath,
    IReadOnlyList<string> LoopFramePaths,
    double FramesPerSecond,
    string? LoopVideoPath = null);

public static class AccretionDiskLocator
{
    public const string RelativeDirectory = "assets/accretion-disk";
    public const string StillFileName = "disk.png";
    public const string VideoFileName = "disk.webm";
    public const string LoopVideoFileName = "disk-loop.mp4";
    public const string LoopDirectoryName = "loop";
    public const string FpsFileName = "loop.fps";
    public const double DefaultFramesPerSecond = 30;

    public static AccretionDiskAssets Find(string contentRoot)
    {
        ArgumentNullException.ThrowIfNull(contentRoot);
        var dir = Path.Combine(contentRoot, "assets", "accretion-disk");
        var still = Path.Combine(dir, StillFileName);
        var video = Path.Combine(dir, VideoFileName);
        var loopVideo = Path.Combine(dir, LoopVideoFileName);
        return new AccretionDiskAssets(
            File.Exists(still) ? still : null,
            File.Exists(video) ? video : null,
            ListLoopFrames(dir),
            ReadFramesPerSecond(dir),
            File.Exists(loopVideo) ? loopVideo : null);
    }

    private static IReadOnlyList<string> ListLoopFrames(string dir)
    {
        var loopDir = Path.Combine(dir, LoopDirectoryName);
        if (Directory.Exists(loopDir))
        {
            var fromLoop = EnumerateFrames(loopDir, numberedDiskPrefix: false);
            if (fromLoop.Count > 0)
            {
                return fromLoop;
            }
        }

        if (!Directory.Exists(dir))
        {
            return [];
        }

        return EnumerateFrames(dir, numberedDiskPrefix: true);
    }

    private static IReadOnlyList<string> EnumerateFrames(string directory, bool numberedDiskPrefix)
    {
        return Directory.EnumerateFiles(directory)
            .Where(path => IsFrame(path, numberedDiskPrefix))
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsFrame(string path, bool numberedDiskPrefix)
    {
        var ext = Path.GetExtension(path);
        if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
            && !ext.Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!numberedDiskPrefix)
        {
            return true;
        }

        var name = Path.GetFileName(path);
        return name.StartsWith("disk-", StringComparison.OrdinalIgnoreCase);
    }

    private static double ReadFramesPerSecond(string dir)
    {
        var path = Path.Combine(dir, FpsFileName);
        if (!File.Exists(path))
        {
            return DefaultFramesPerSecond;
        }

        try
        {
            var text = File.ReadAllText(path).Trim();
            if (double.TryParse(
                    text,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var fps)
                && fps > 0
                && !double.IsNaN(fps)
                && !double.IsInfinity(fps))
            {
                return fps;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return DefaultFramesPerSecond;
    }
}
