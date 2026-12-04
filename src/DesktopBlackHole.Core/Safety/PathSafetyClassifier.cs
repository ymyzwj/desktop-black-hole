namespace DesktopBlackHole.Core.Safety;

/// <summary>
/// 判断路径能否进入回收站。这里没有删除动作。
/// 系统关键路径一律 <see cref="PathRisk.Forbidden"/>，确认也不能放行。
/// </summary>
public sealed class PathSafetyClassifier
{
    private static readonly string[] CriticalFileNames =
    [
        "pagefile.sys",
        "hiberfil.sys",
        "swapfile.sys",
        "bootmgr",
        "bootnxt",
        "ntuser.dat",
        "ntuser.ini",
        "usrclass.dat",
    ];

    private static readonly string[] ReservedDevices =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    private static readonly string[] WindowsCriticalChildren =
    [
        "System32",
        "SysWOW64",
        "WinSxS",
        "servicing",
        "Fonts",
        "SystemApps",
        "assembly",
        "Microsoft.NET",
        "Boot",
        "Resources",
        "Sysnative",
    ];

    public PathAssessment Classify(string? path, ISystemLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (!WindowsPath.TryNormalize(path, out var full, out var error))
        {
            return new PathAssessment(path?.Trim() ?? string.Empty, PathRisk.Forbidden, error ?? "路径无效", false);
        }

        var onSystemDrive = WindowsPath.SameDrive(full, layout.SystemDriveRoot);
        var risk = ClassifyNormalized(full, layout, out var reason);
        return new PathAssessment(full, risk, reason, onSystemDrive);
    }

    private static PathRisk ClassifyNormalized(string full, ISystemLayout layout, out string reason)
    {
        if (WindowsPath.IsUnc(full))
        {
            reason = "网络路径不保证进入回收站，已拒绝";
            return PathRisk.Forbidden;
        }

        if (WindowsPath.IsDriveRoot(full))
        {
            reason = "不允许回收磁盘根目录";
            return PathRisk.Forbidden;
        }

        var name = WindowsPath.FileName(full);
        if (IsCriticalFileName(name))
        {
            reason = "系统关键文件，已拒绝";
            return PathRisk.Forbidden;
        }

        if (IsReservedDeviceName(name))
        {
            reason = "保留设备名，已拒绝";
            return PathRisk.Forbidden;
        }

        if (IsReservedDirectory(full, out reason))
        {
            return PathRisk.Forbidden;
        }

        foreach (var child in WindowsCriticalChildren)
        {
            var dir = WindowsPath.Join(layout.WindowsDirectory, child);
            if (WindowsPath.IsUnderOrEqual(full, dir))
            {
                reason = "系统关键目录，已拒绝";
                return PathRisk.Forbidden;
            }
        }

        var windowsTemp = WindowsPath.Join(layout.WindowsDirectory, "Temp");
        if (WindowsPath.IsUnderOrEqual(full, windowsTemp))
        {
            reason = "Windows 临时目录，必须显式审阅";
            return PathRisk.NeedsReview;
        }

        if (WindowsPath.IsUnderOrEqual(full, layout.WindowsDirectory))
        {
            reason = "Windows 目录，已拒绝";
            return PathRisk.Forbidden;
        }

        if (WindowsPath.IsUnderOrEqual(full, layout.ProgramFiles)
            || WindowsPath.IsUnderOrEqual(full, layout.ProgramFilesX86))
        {
            reason = "程序安装目录，已拒绝";
            return PathRisk.Forbidden;
        }

        var programDataWindows = WindowsPath.Join(
            WindowsPath.Join(layout.ProgramData, "Microsoft"),
            "Windows");
        if (WindowsPath.IsUnderOrEqual(full, programDataWindows))
        {
            reason = "Windows 程序数据，已拒绝";
            return PathRisk.Forbidden;
        }

        if (WindowsPath.IsUnderOrEqual(full, layout.ProgramData))
        {
            reason = "程序数据目录，必须显式审阅";
            return PathRisk.NeedsReview;
        }

        reason = "普通路径，确认后可送入回收站";
        return PathRisk.Ordinary;
    }

    private static bool IsReservedDirectory(string full, out string reason)
    {
        var drive = WindowsPath.DriveRoot(full);
        if (drive is null)
        {
            reason = "无法识别磁盘";
            return true;
        }

        string[] names = ["$Recycle.Bin", "System Volume Information", "Recovery", "Config.Msi", "Boot", "EFI"];
        foreach (var name in names)
        {
            if (WindowsPath.IsUnderOrEqual(full, drive + name))
            {
                reason = "系统保留目录，已拒绝";
                return true;
            }
        }

        reason = string.Empty;
        return false;
    }

    private static bool IsCriticalFileName(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        foreach (var critical in CriticalFileNames)
        {
            if (name.Equals(critical, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return name.StartsWith("ntuser.dat.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("usrclass.dat.", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReservedDeviceName(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        var baseName = name;
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            baseName = name[..dot];
        }

        foreach (var reserved in ReservedDevices)
        {
            if (baseName.Equals(reserved, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
