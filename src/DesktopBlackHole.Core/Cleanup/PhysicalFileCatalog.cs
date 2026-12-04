namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 真实磁盘枚举。跳过重解析点，避免临时目录里的联接把扫描带进系统目录。
/// </summary>
public sealed class PhysicalFileCatalog : IFileCatalog
{
    public bool DirectoryExists(string fullPath)
    {
        return Directory.Exists(fullPath);
    }

    public IEnumerable<FileEntry> EnumerateFiles(
        string directory,
        int maxDepth,
        int maxCount,
        CancellationToken cancellationToken)
    {
        if (maxCount <= 0)
        {
            yield break;
        }

        var yielded = 0;
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((directory, 0));

        while (queue.Count > 0 && yielded < maxCount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Dequeue();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsReparsePoint(file))
                {
                    continue;
                }

                if (yielded >= maxCount)
                {
                    yield break;
                }

                long length = 0;
                try
                {
                    length = new FileInfo(file).Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    length = 0;
                }

                yielded++;
                yield return new FileEntry(file, length);
            }

            if (depth >= maxDepth)
            {
                continue;
            }

            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var child in children)
            {
                if (IsReparsePoint(child))
                {
                    continue;
                }

                queue.Enqueue((child, depth + 1));
            }
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            // LinkTarget 能识别符号链接；ReparsePoint 覆盖 Windows 联接。两者都跳过，避免扫出临时目录。
            var info = new DirectoryInfo(path);
            if (info.LinkTarget is not null)
            {
                return true;
            }

            return (info.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
