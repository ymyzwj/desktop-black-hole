namespace DesktopBlackHole.Core.Cleanup;

public readonly record struct FileEntry(string FullPath, long Length);

/// <summary>只读文件枚举。扫描器不得通过它删除文件。</summary>
public interface IFileCatalog
{
    bool DirectoryExists(string fullPath);

    IEnumerable<FileEntry> EnumerateFiles(
        string directory,
        int maxDepth,
        int maxCount,
        CancellationToken cancellationToken);
}
