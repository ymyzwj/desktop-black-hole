namespace DesktopBlackHole.Core.Overlay;

/// <summary>让黑洞在屏幕上缓慢自行漂移，碰到边缘折返。拖动或菜单打开时由调用方暂停。</summary>
public sealed class OverlayDrift
{
    public readonly record struct Bounds(double Left, double Top, double Right, double Bottom);

    public readonly record struct Step(double Left, double Top);

    public OverlayDrift(double velocityX, double velocityY)
    {
        VelocityX = velocityX;
        VelocityY = velocityY;
    }

    /// <summary>大约每秒 30 像素的斜向缓移。</summary>
    public static OverlayDrift CreateDefault() => new(24, 18);

    public double VelocityX { get; private set; }

    public double VelocityY { get; private set; }

    public Step Advance(
        double left,
        double top,
        double width,
        double height,
        double horizonRadius,
        Bounds screen,
        TimeSpan elapsed,
        bool paused)
    {
        if (paused
            || elapsed <= TimeSpan.Zero
            || width <= 0
            || height <= 0
            || horizonRadius < 0
            || double.IsNaN(horizonRadius)
            || double.IsInfinity(horizonRadius))
        {
            return new Step(left, top);
        }

        var seconds = elapsed.TotalSeconds;
        if (double.IsNaN(seconds) || double.IsInfinity(seconds))
        {
            return new Step(left, top);
        }

        var centerX = left + width / 2;
        var centerY = top + height / 2;
        var minX = screen.Left + horizonRadius;
        var maxX = screen.Right - horizonRadius;
        var minY = screen.Top + horizonRadius;
        var maxY = screen.Bottom - horizonRadius;
        if (minX > maxX)
        {
            minX = maxX = (screen.Left + screen.Right) / 2;
        }

        if (minY > maxY)
        {
            minY = maxY = (screen.Top + screen.Bottom) / 2;
        }

        centerX += VelocityX * seconds;
        centerY += VelocityY * seconds;

        if (centerX <= minX)
        {
            centerX = minX;
            if (VelocityX < 0)
            {
                VelocityX = -VelocityX;
            }
        }
        else if (centerX >= maxX)
        {
            centerX = maxX;
            if (VelocityX > 0)
            {
                VelocityX = -VelocityX;
            }
        }

        if (centerY <= minY)
        {
            centerY = minY;
            if (VelocityY < 0)
            {
                VelocityY = -VelocityY;
            }
        }
        else if (centerY >= maxY)
        {
            centerY = maxY;
            if (VelocityY > 0)
            {
                VelocityY = -VelocityY;
            }
        }

        return new Step(centerX - width / 2, centerY - height / 2);
    }
}
