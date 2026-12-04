namespace DesktopBlackHole.Core.Overlay;

/// <summary>叠加层尺寸。事件视界是接收拖拽和投放的圆，外面的区域留给透镜画面并穿透点击。</summary>
public sealed record BlackHoleGeometry(double OverlaySize, double EventHorizonRadius)
{
    public static BlackHoleGeometry Default { get; } = new(360, 54);

    public double Center => OverlaySize / 2;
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
