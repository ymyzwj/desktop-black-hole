namespace DesktopBlackHole.Core.Safety;

/// <summary>已经规范化的系统目录布局。</summary>
public sealed class SystemLayout : ISystemLayout
{
    private SystemLayout(
        string systemDriveRoot,
        string windowsDirectory,
        string programFiles,
        string programFilesX86,
        string programData,
        string userProfile,
        string localAppData,
        string tempPath)
    {
        SystemDriveRoot = systemDriveRoot;
        WindowsDirectory = windowsDirectory;
        ProgramFiles = programFiles;
        ProgramFilesX86 = programFilesX86;
        ProgramData = programData;
        UserProfile = userProfile;
        LocalAppData = localAppData;
        TempPath = tempPath;
    }

    public string SystemDriveRoot { get; }

    public string WindowsDirectory { get; }

    public string ProgramFiles { get; }

    public string ProgramFilesX86 { get; }

    public string ProgramData { get; }

    public string UserProfile { get; }

    public string LocalAppData { get; }

    public string TempPath { get; }

    public static SystemLayout Create(
        string systemDriveRoot,
        string windowsDirectory,
        string programFiles,
        string programFilesX86,
        string programData,
        string userProfile,
        string localAppData,
        string tempPath)
    {
        var drive = Require(systemDriveRoot, nameof(systemDriveRoot));
        if (!WindowsPath.IsDriveRoot(drive))
        {
            throw new ArgumentException("系统盘必须是磁盘根，例如 C:\\", nameof(systemDriveRoot));
        }

        var windows = Require(windowsDirectory, nameof(windowsDirectory));
        var files = Require(programFiles, nameof(programFiles));
        var filesX86 = string.IsNullOrWhiteSpace(programFilesX86)
            ? files
            : Require(programFilesX86, nameof(programFilesX86));

        return new SystemLayout(
            drive,
            windows,
            files,
            filesX86,
            Require(programData, nameof(programData)),
            Require(userProfile, nameof(userProfile)),
            Require(localAppData, nameof(localAppData)),
            Require(tempPath, nameof(tempPath)));
    }

    private static string Require(string path, string name)
    {
        if (!WindowsPath.TryNormalize(path, out var normalized, out var error))
        {
            throw new ArgumentException(error, name);
        }

        return normalized;
    }
}
