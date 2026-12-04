namespace DesktopBlackHole.Core.Absorb;

/// <summary>
/// 可在测试里逐步推进的吸入时钟。若返回 true，则必须在动画结束时调用 <paramref name="completed"/>。
/// 没有调度器时，<see cref="SpiralSuctionAnimation.Play"/> 会同步完成。
/// </summary>
public interface ISuctionPlaybackHost
{
    bool TryAnimate(SuctionCue cue, TimeSpan duration, Action<double> tick, Action completed);
}

/// <summary>
/// 从投放点螺旋进入黑洞的吸入动画。只做视觉表现，不移动、删除或回收文件。
/// 没有 <see cref="ISuctionPlaybackHost"/> 时，<see cref="Play"/> 立即完成，以满足协调器与测试。
/// </summary>
public sealed class SpiralSuctionAnimation : ISuctionAnimation
{
    private readonly ISuctionPlaybackHost? _host;
    private readonly TimeSpan _duration;
    private SuctionCue? _cue;
    private TimeSpan _elapsed;

    public SpiralSuctionAnimation(ISuctionPlaybackHost? host = null, TimeSpan? duration = null)
    {
        _host = host;
        _duration = duration ?? SpiralSuctionPath.DefaultDuration;
        if (_duration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }
    }

    public bool IsPlaying { get; private set; }

    public SpiralSuctionPath.Pose CurrentPose { get; private set; }

    public event EventHandler? Completed;

    /// <summary>开始一段动画但不自动推进，便于测试 <see cref="IsPlaying"/> 状态。</summary>
    public void Begin(SuctionCue cue)
    {
        ArgumentNullException.ThrowIfNull(cue);
        if (IsPlaying)
        {
            Finish();
        }

        _cue = cue;
        _elapsed = TimeSpan.Zero;
        IsPlaying = true;
        UpdatePose(0);
    }

    /// <summary>由测试推进时钟。返回是否仍在播放。</summary>
    public bool Advance(TimeSpan delta)
    {
        if (!IsPlaying || _cue is null)
        {
            return false;
        }

        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta));
        }

        if (_duration <= TimeSpan.Zero)
        {
            UpdatePose(1);
            Finish();
            return false;
        }

        _elapsed += delta;
        var t = Math.Min(_elapsed / _duration, 1);
        UpdatePose(t);
        if (t >= 1)
        {
            Finish();
            return false;
        }

        return true;
    }

    public void Play(SuctionCue cue)
    {
        ArgumentNullException.ThrowIfNull(cue);
        Begin(cue);
        if (_duration <= TimeSpan.Zero)
        {
            UpdatePose(1);
            Finish();
            return;
        }

        if (_host is not null && _host.TryAnimate(cue, _duration, UpdatePose, Finish))
        {
            return;
        }

        UpdatePose(1);
        Finish();
    }

    private void UpdatePose(double t)
    {
        if (_cue is null)
        {
            return;
        }

        CurrentPose = SpiralSuctionPath.Evaluate(_cue, t);
    }

    private void Finish()
    {
        if (!IsPlaying)
        {
            return;
        }

        IsPlaying = false;
        Completed?.Invoke(this, EventArgs.Empty);
    }
}
