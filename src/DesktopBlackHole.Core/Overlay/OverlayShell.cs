namespace DesktopBlackHole.Core.Overlay;

/// <summary>叠加层尺寸。事件视界是黑洞本体；可点范围覆盖可见吸积盘，再外面的区域留给透镜并穿透点击。</summary>
public sealed record BlackHoleGeometry(double OverlaySize, double EventHorizonRadius)
{
    public static BlackHoleGeometry Default { get; } = new(140, 24);

    public double Center => OverlaySize / 2;

    /// <summary>可点、可拖、可右键的半径，覆盖可见吸积盘，略小于弯曲半径以免挡住盘外桌面。</summary>
    public double InteractiveRadius => OverlaySize * 0.44;
}

public static class OverlayHitTest
{
    public static bool IsInsideEventHorizon(double x, double y, double centerX, double centerY, double radius)
    {
        if (radius < 0 || double.IsNaN(radius) || double.IsInfinity(radius))
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        var dx = x - centerX;
        var dy = y - centerY;
        return dx * dx + dy * dy <= radius * radius;
    }
}

/// <summary>
/// 决定叠加层这一下点击是否交给桌面。拖拽或右键菜单打开时保持捕获，避免操作中途穿透。
/// </summary>
public sealed class ClickThroughController
{
    public bool ClickThroughEnabled { get; private set; } = true;

    public bool Update(bool pointerInsideHorizon, bool dragging, bool menuOpen)
    {
        var capture = pointerInsideHorizon || dragging || menuOpen;
        ClickThroughEnabled = !capture;
        return ClickThroughEnabled;
    }
}


/// <summary>
/// 拖动位移换算。PointToScreen 返回物理像素，WPF 的 Left/Top 是 DIP，
/// 150% 缩放下如果直接相加，鼠标移 100 窗口会飞出 150。
/// </summary>
public static class OverlayDpi
{
    public static (double Left, double Top) ApplyDragDelta(
        double originLeft,
        double originTop,
        double startScreenX,
        double startScreenY,
        double nowScreenX,
        double nowScreenY,
        double dpiScaleX,
        double dpiScaleY)
    {
        var scaleX = dpiScaleX <= 0 ? 1 : dpiScaleX;
        var scaleY = dpiScaleY <= 0 ? 1 : dpiScaleY;
        return (
            originLeft + (nowScreenX - startScreenX) / scaleX,
            originTop + (nowScreenY - startScreenY) / scaleY);
    }
}
