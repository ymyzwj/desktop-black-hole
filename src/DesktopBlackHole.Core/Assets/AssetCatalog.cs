namespace DesktopBlackHole.Core.Assets;

/// <summary>后续美术文件的约定路径。缺失时程序仍可启动，占位椭圆不依赖这些文件。</summary>
public sealed record AssetSlot(string Id, string RelativePath, bool IsDirectory, string Purpose);

public static class AssetCatalog
{
    public static IReadOnlyList<AssetSlot> Slots { get; } =
    [
        new("black-hole", "assets/black-hole/event-horizon.png", false, "事件视界透明 PNG"),
        new("accretion-disk", "assets/accretion-disk/disk.png", false, "吸积盘静帧。同目录的 loop/*.png 或 disk-*.png 会循环播放；disk.webm 留给抽出循环帧。"),
        new("warp-reference", "assets/warp-reference", true, "弯曲效果参考图，运行时不加载"),
    ];

    public static IReadOnlyList<AssetSlot> Missing(string contentRoot)
    {
        ArgumentNullException.ThrowIfNull(contentRoot);
        var missing = new List<AssetSlot>();
        foreach (var slot in Slots)
        {
            if (slot.IsDirectory)
            {
                continue;
            }

            var path = Path.Combine(contentRoot, slot.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                missing.Add(slot);
            }
        }

        return missing;
    }
}
