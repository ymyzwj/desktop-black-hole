namespace DesktopBlackHole.Core.Recycle;

/// <summary>
/// Shell 删除标志。本程序只使用带 FOF_ALLOWUNDO 的组合，因此操作进入回收站而不是永久删除。
/// </summary>
public static class RecycleNativeFlags
{
    public const ushort AllowUndo = 0x0040;

    public const ushort NoConfirmation = 0x0010;

    public const ushort NoErrorUi = 0x0400;

    public const ushort Silent = 0x0004;

    /// <summary>FO_DELETE。仅与 <see cref="ToRecycleBin"/> 一起使用。</summary>
    public const uint FileOpDelete = 3;

    public static ushort ToRecycleBin => (ushort)(AllowUndo | NoConfirmation | NoErrorUi | Silent);

    public static void EnsureRecycleBinFlags(ushort flags)
    {
        if ((flags & AllowUndo) == 0)
        {
            throw new InvalidOperationException("禁止永久删除：送入回收站时必须带上 FOF_ALLOWUNDO。");
        }
    }
}
