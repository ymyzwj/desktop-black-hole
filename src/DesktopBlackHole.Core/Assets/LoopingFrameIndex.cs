namespace DesktopBlackHole.Core.Assets;

/// <summary>按已过去的时间和帧率取循环帧下标。时间小于 0 时回到第 0 帧。</summary>
public static class LoopingFrameIndex
{
    public static int At(TimeSpan elapsed, int frameCount, double framesPerSecond)
    {
        if (frameCount <= 0
            || framesPerSecond <= 0
            || double.IsNaN(framesPerSecond)
            || double.IsInfinity(framesPerSecond))
        {
            return 0;
        }

        if (frameCount == 1)
        {
            return 0;
        }

        var seconds = Math.Max(0, elapsed.TotalSeconds);
        if (double.IsNaN(seconds) || double.IsInfinity(seconds))
        {
            return 0;
        }

        var frames = seconds * framesPerSecond;
        var index = (int)(Math.Floor(frames + 1e-9) % frameCount);
        return index < 0 ? 0 : index;
    }
}
