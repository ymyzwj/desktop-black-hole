using DesktopBlackHole.Core.Cleanup;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Windows;

/// <summary>只列出已就绪的固定磁盘。网络盘不进量子清理，避免回收站不可用时变成直接删除。</summary>
public sealed class WindowsDriveQuery : IDriveQuery
{
    private readonly ISystemLayout _layout;

    public WindowsDriveQuery(ISystemLayout layout)
    {
        _layout = layout;
    }

    public IReadOnlyList<DriveChoice> GetFixedDrives()
    {
        var list = new List<DriveChoice>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                if (!WindowsPath.TryNormalize(drive.Name, out var root, out _) || !WindowsPath.IsDriveRoot(root))
                {
                    continue;
                }

                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? root
                    : drive.VolumeLabel + " (" + root + ")";
                var isSystem = string.Equals(root, _layout.SystemDriveRoot, StringComparison.OrdinalIgnoreCase);
                list.Add(new DriveChoice(root, label, isSystem));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
        }

        return list;
    }
}
