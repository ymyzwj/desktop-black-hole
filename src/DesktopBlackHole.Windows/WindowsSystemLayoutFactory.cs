using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Windows;

/// <summary>从当前 Windows 环境读取系统目录。不要在扫描结果里手写这些路径。</summary>
public static class WindowsSystemLayoutFactory
{
    public static SystemLayout Detect()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windows))
        {
            throw new InvalidOperationException("只能在 Windows 上读取系统目录。");
        }

        var drive = Path.GetPathRoot(windows);
        if (string.IsNullOrWhiteSpace(drive))
        {
            throw new InvalidOperationException("无法确定系统盘。");
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (string.IsNullOrWhiteSpace(programFilesX86))
        {
            programFilesX86 = programFiles;
        }

        return SystemLayout.Create(
            drive,
            windows,
            programFiles,
            programFilesX86,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.GetTempPath());
    }
}
