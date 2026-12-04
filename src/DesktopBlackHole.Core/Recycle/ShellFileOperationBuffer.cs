using System.Runtime.InteropServices;
using System.Text;

namespace DesktopBlackHole.Core.Recycle;

/// <summary>
/// x64 上 SHFILEOPSTRUCTW 的显式布局。尺寸由测试锁定，避免标志错位后变成永久删除。
/// 指针宽度不同的进程不使用这份固定偏移。
/// </summary>
[StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Size = 56)]
public struct ShFileOpStructW
{
    [FieldOffset(0)]
    public IntPtr hwnd;

    [FieldOffset(8)]
    public uint wFunc;

    [FieldOffset(16)]
    public IntPtr pFrom;

    [FieldOffset(24)]
    public IntPtr pTo;

    [FieldOffset(32)]
    public ushort fFlags;

    [FieldOffset(36)]
    public int fAnyOperationsAborted;

    [FieldOffset(40)]
    public IntPtr hNameMappings;

    [FieldOffset(48)]
    public IntPtr lpszProgressTitle;
}

/// <summary>
/// 构造只含“送入回收站”标志的 SHFileOperation 缓冲。没有永久删除的构造入口。
/// </summary>
public sealed class ShellFileOperationBuffer : IDisposable
{
    private readonly IntPtr _pathList;
    private bool _disposed;

    private ShellFileOperationBuffer(IntPtr pathList, ShFileOpStructW operation)
    {
        _pathList = pathList;
        Struct = operation;
    }

    public ShFileOpStructW Struct;

    public static ShellFileOperationBuffer Create(IReadOnlyList<string> fullPaths)
    {
        if (IntPtr.Size != 8)
        {
            throw new PlatformNotSupportedException("回收站调用目前只支持 64 位进程。");
        }

        if (fullPaths is null || fullPaths.Count == 0)
        {
            throw new ArgumentException("没有路径", nameof(fullPaths));
        }

        var flags = RecycleNativeFlags.ToRecycleBin;
        RecycleNativeFlags.EnsureRecycleBinFlags(flags);

        var builder = new StringBuilder();
        foreach (var path in fullPaths)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Contains('\0'))
            {
                throw new ArgumentException("路径无效", nameof(fullPaths));
            }

            builder.Append(path);
            builder.Append('\0');
        }

        builder.Append('\0');
        var pathList = Marshal.StringToHGlobalUni(builder.ToString());
        var operation = new ShFileOpStructW
        {
            hwnd = IntPtr.Zero,
            wFunc = RecycleNativeFlags.FileOpDelete,
            pFrom = pathList,
            pTo = IntPtr.Zero,
            fFlags = flags,
            fAnyOperationsAborted = 0,
            hNameMappings = IntPtr.Zero,
            lpszProgressTitle = IntPtr.Zero,
        };

        return new ShellFileOperationBuffer(pathList, operation);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_pathList != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_pathList);
        }
    }
}
