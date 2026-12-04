namespace DesktopBlackHole.Core.Absorb;

/// <summary>
/// 文件被吸入黑洞的动画。替换本接口即可接入队友的吸入表现。
/// 实现不得删除或移动真实文件；取消确认后文件必须还在原地。
/// </summary>
public interface ISuctionAnimation
{
    bool IsPlaying { get; }

    /// <summary>可以同步立刻完成。协调器不会等 Completed 才去询问确认。</summary>
    void Play(SuctionCue cue);

    event EventHandler? Completed;
}
