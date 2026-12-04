using DesktopBlackHole.Core.Recycle;

namespace DesktopBlackHole.Core.Absorb;

/// <summary>吸入动画的起点。动画模块只做表现，不移动文件。</summary>
public sealed record SuctionCue(
    string Label,
    double StartX,
    double StartY,
    double HoleCenterX,
    double HoleCenterY);

public sealed record AbsorbRequest(IReadOnlyList<string> Paths, SuctionCue? Cue);

public sealed record AbsorbResult(bool Completed, bool Cancelled, RecycleOutcome? Outcome)
{
    public static AbsorbResult NothingToDo()
    {
        return new AbsorbResult(false, false, null);
    }

    public static AbsorbResult CancelledByUser()
    {
        return new AbsorbResult(false, true, null);
    }
}
