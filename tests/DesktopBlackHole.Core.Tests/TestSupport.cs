using DesktopBlackHole.Core.Cleanup;
using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Tests;

internal static class TestLayout
{
    public static SystemLayout WindowsOnC()
    {
        return SystemLayout.Create(
            @"C:\",
            @"C:\Windows",
            @"C:\Program Files",
            @"C:\Program Files (x86)",
            @"C:\ProgramData",
            @"C:\Users\Ada",
            @"C:\Users\Ada\AppData\Local",
            @"C:\Users\Ada\AppData\Local\Temp");
    }
}

internal sealed class RecordingRecycleBin : IRecycleBin
{
    public List<string[]> Calls { get; } = [];

    public ShellRecycleResult SendToRecycleBin(IReadOnlyList<string> fullPaths)
    {
        Calls.Add(fullPaths.ToArray());
        return new ShellRecycleResult(0, false, "ok");
    }
}

internal sealed class MemoryFileCatalog : IFileCatalog
{
    public Dictionary<string, List<FileEntry>> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool DirectoryExists(string fullPath)
    {
        return Files.ContainsKey(fullPath);
    }

    public IEnumerable<FileEntry> EnumerateFiles(
        string directory,
        int maxDepth,
        int maxCount,
        CancellationToken cancellationToken)
    {
        if (!Files.TryGetValue(directory, out var list))
        {
            yield break;
        }

        var count = 0;
        foreach (var file in list)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count >= maxCount)
            {
                yield break;
            }

            count++;
            yield return file;
        }
    }
}

internal sealed class StaticDrives : IDriveQuery
{
    public StaticDrives(params DriveChoice[] drives)
    {
        Drives = drives;
    }

    public IReadOnlyList<DriveChoice> Drives { get; }

    public IReadOnlyList<DriveChoice> GetFixedDrives()
    {
        return Drives;
    }
}

internal sealed class FixedScanner : ICleanupScanner
{
    public FixedScanner(params CleanupCandidate[] items)
    {
        Items = items;
    }

    public string Id => "fixed";

    public IReadOnlyList<CleanupCandidate> Items { get; }

    public IReadOnlyList<CleanupCandidate> Scan(CleanupScanRequest request, CancellationToken cancellationToken)
    {
        return Items;
    }
}
