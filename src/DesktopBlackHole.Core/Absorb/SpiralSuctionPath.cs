namespace DesktopBlackHole.Core.Absorb;

/// <summary>把投放点螺旋送进黑洞中心的轨迹。只计算坐标，不移动文件。</summary>
public static class SpiralSuctionPath
{
    public const double DefaultTurns = 2.25;

    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMilliseconds(520);

    public readonly record struct Pose(double X, double Y, double Scale);

    public static Pose Evaluate(SuctionCue cue, double t, double turns = DefaultTurns)
    {
        ArgumentNullException.ThrowIfNull(cue);
        return Evaluate(cue.StartX, cue.StartY, cue.HoleCenterX, cue.HoleCenterY, t, turns);
    }

    public static Pose Evaluate(
        double startX,
        double startY,
        double holeCenterX,
        double holeCenterY,
        double t,
        double turns = DefaultTurns)
    {
        var clamped = Math.Clamp(t, 0, 1);
        var ease = clamped * clamped * (3 - 2 * clamped);
        var dx = startX - holeCenterX;
        var dy = startY - holeCenterY;
        var radius = Math.Sqrt(dx * dx + dy * dy);
        var angle = Math.Atan2(dy, dx) + turns * 2 * Math.PI * ease;
        var remain = radius * (1 - ease);
        return new Pose(
            holeCenterX + remain * Math.Cos(angle),
            holeCenterY + remain * Math.Sin(angle),
            1 - 0.88 * ease);
    }
}
