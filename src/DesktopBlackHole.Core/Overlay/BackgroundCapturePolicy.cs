namespace DesktopBlackHole.Core.Overlay;

/// <summary>
/// 背景截屏不能每帧把窗口藏起来。移动时按较低频率刷新，静止时更疏，鼠标按下时绝不藏窗。
/// </summary>
public static class BackgroundCapturePolicy
{
    /// <summary>窗口挪动后，最快也要隔这么久才再藏一次。</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(800);

    /// <summary>位置没变时，壁纸偶尔才需要更新，避免静止的黑洞自己一闪一闪。</summary>
    public static readonly TimeSpan IdleRefreshInterval = TimeSpan.FromMilliseconds(2500);

    public static bool ShouldRefresh(bool hasCapture, TimeSpan? sinceLastAttempt, bool suppressCloak, bool contentMoved)
    {
        if (suppressCloak)
        {
            return false;
        }

        if (sinceLastAttempt is null)
        {
            return true;
        }

        var elapsed = sinceLastAttempt.Value;
        var ms = elapsed.TotalMilliseconds;
        if (double.IsNaN(ms) || double.IsInfinity(ms) || ms < 0)
        {
            return false;
        }

        if (!hasCapture || contentMoved)
        {
            return elapsed >= RefreshInterval;
        }

        return elapsed >= IdleRefreshInterval;
    }
}
