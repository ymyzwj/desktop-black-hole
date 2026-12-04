namespace DesktopBlackHole.Core.Recycle;

/// <summary>
/// 回收站投递口。实现只能把文件送进回收站，不能永久删除，失败时也不能改走直接删除。
/// 界面与扫描器应调用 <see cref="RecycleBinGateway"/>，由网关决定哪些路径可以到达这里。
/// </summary>
public interface IRecycleBin
{
    ShellRecycleResult SendToRecycleBin(IReadOnlyList<string> fullPaths);
}
