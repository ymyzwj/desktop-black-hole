namespace DesktopBlackHole.Core.Absorb;

/// <summary>占位动画：不绘制，立即完成。吸入表现由后续模块替换。</summary>
public sealed class ImmediateSuctionAnimation : ISuctionAnimation
{
    public bool IsPlaying { get; private set; }

    public event EventHandler? Completed;

    public void Play(SuctionCue cue)
    {
        ArgumentNullException.ThrowIfNull(cue);
        IsPlaying = false;
        Completed?.Invoke(this, EventArgs.Empty);
    }
}
