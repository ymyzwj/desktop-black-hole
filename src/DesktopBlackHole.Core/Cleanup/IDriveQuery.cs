namespace DesktopBlackHole.Core.Cleanup;

/// <summary>量子清理可选的磁盘。实现应只返回固定磁盘，跳过网络盘。</summary>
public interface IDriveQuery
{
    IReadOnlyList<DriveChoice> GetFixedDrives();
}
