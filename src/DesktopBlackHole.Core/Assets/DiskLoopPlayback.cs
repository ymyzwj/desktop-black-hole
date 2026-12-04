namespace DesktopBlackHole.Core.Assets;

/// <summary>
/// 循环播放的时间轴。片尾一小段溶回第 0 帧，硬切就不会跳。
/// </summary>
public readonly record struct DiskLoopPose(int FrameIndex, float BlendToStart);

public static class DiskLoopPlayback
{
    /// <summary>首尾不对齐时，用这么长时间交叉溶解回开头。</summary>
    public const double SeamSeconds = 0.4;

    public static DiskLoopPose At(
        TimeSpan elapsed,
        int frameCount,
        double framesPerSecond,
        double seamSeconds = SeamSeconds)
    {
        if (frameCount <= 1
            || framesPerSecond <= 0
            || double.IsNaN(framesPerSecond)
            || double.IsInfinity(framesPerSecond))
        {
            return new DiskLoopPose(0, 0f);
        }

        var duration = frameCount / framesPerSecond;
        var fade = seamSeconds;
        if (double.IsNaN(fade) || double.IsInfinity(fade) || fade < 0)
        {
            fade = 0;
        }

        if (fade > duration * 0.5)
        {
            fade = duration * 0.5;
        }

        var time = elapsed.TotalSeconds;
        if (double.IsNaN(time) || double.IsInfinity(time) || time < 0)
        {
            time = 0;
        }

        time %= duration;
        var index = (int)Math.Floor(time * framesPerSecond + 1e-9);
        if (index >= frameCount)
        {
            index = frameCount - 1;
        }

        if (index < 0)
        {
            index = 0;
        }

        if (fade <= 1e-6)
        {
            return new DiskLoopPose(index, 0f);
        }

        var seamStart = duration - fade;
        if (time < seamStart)
        {
            return new DiskLoopPose(index, 0f);
        }

        var blend = (float)((time - seamStart) / fade);
        if (blend < 0f)
        {
            blend = 0f;
        }
        else if (blend > 1f)
        {
            blend = 1f;
        }

        var smooth = blend * blend * (3f - 2f * blend);
        return new DiskLoopPose(index, smooth);
    }
}
