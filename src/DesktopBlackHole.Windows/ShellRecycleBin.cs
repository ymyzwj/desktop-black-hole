using System.Runtime.InteropServices;
using DesktopBlackHole.Core.Recycle;

namespace DesktopBlackHole.Windows;

/// <summary>
/// 通过 SHFileOperationW 把文件送入回收站。标志由 <see cref="ShellFileOperationBuffer"/> 固定为 FOF_ALLOWUNDO。
/// 失败时停止，不会改用永久删除。
/// </summary>
public sealed class ShellRecycleBin : IRecycleBin
{
    public ShellRecycleResult SendToRecycleBin(IReadOnlyList<string> fullPaths)
    {
        if (fullPaths is null || fullPaths.Count == 0)
        {
            return new ShellRecycleResult(0, false, "没有路径");
        }

        var done = 0;
        foreach (var chunk in Chunk(fullPaths))
        {
            var result = SendChunk(chunk);
            if (result.NativeCode != 0 || result.Aborted)
            {
                var prefix = done == 0 ? string.Empty : "前面的批次已进入回收站。";
                return new ShellRecycleResult(result.NativeCode, true, prefix + result.Message);
            }

            done += chunk.Count;
        }

        return new ShellRecycleResult(0, false, "已送入回收站");
    }

    private static ShellRecycleResult SendChunk(IReadOnlyList<string> chunk)
    {
        using var buffer = ShellFileOperationBuffer.Create(chunk);
        var code = SHFileOperationW(ref buffer.Struct);
        var aborted = buffer.Struct.fAnyOperationsAborted != 0;
        if (code == 0 && !aborted)
        {
            return new ShellRecycleResult(0, false, "已送入回收站");
        }

        return new ShellRecycleResult(
            code,
            aborted,
            "回收站操作失败，文件仍保留。错误码 " + code + "。不会改为永久删除。");
    }

    private static IEnumerable<List<string>> Chunk(IReadOnlyList<string> paths)
    {
        var chunk = new List<string>();
        var chars = 0;
        foreach (var path in paths)
        {
            if (chunk.Count >= 40 || (chunk.Count > 0 && chars + path.Length > 16000))
            {
                yield return chunk;
                chunk = [];
                chars = 0;
            }

            chunk.Add(path);
            chars += path.Length + 1;
        }

        if (chunk.Count > 0)
        {
            yield return chunk;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW", SetLastError = true)]
    private static extern int SHFileOperationW(ref ShFileOpStructW fileOp);
}
