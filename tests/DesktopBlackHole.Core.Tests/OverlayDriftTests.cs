using DesktopBlackHole.Core.Overlay;
using Xunit;

namespace DesktopBlackHole.Core.Tests;

public class OverlayDriftTests
{
    private static readonly OverlayDrift.Bounds Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void DefaultGeometryIsSmallerThanTheOriginalOverlay()
    {
        Assert.Equal(140, BlackHoleGeometry.Default.OverlaySize);
        Assert.Equal(24, BlackHoleGeometry.Default.EventHorizonRadius);
        Assert.Equal(70, BlackHoleGeometry.Default.Center);
        Assert.Equal(140 * 0.44, BlackHoleGeometry.Default.InteractiveRadius);
        Assert.True(BlackHoleGeometry.Default.InteractiveRadius > BlackHoleGeometry.Default.EventHorizonRadius);
        Assert.True(BlackHoleGeometry.Default.InteractiveRadius < BlackHoleGeometry.Default.WarpRadius);
        Assert.True(BlackHoleGeometry.Default.WarpRadius < BlackHoleGeometry.Default.Center);
        Assert.Equal(140 * BlackHoleGeometry.WarpRadiusFactor, BlackHoleGeometry.Default.WarpRadius);
    }

    [Fact]
    public void BackgroundCaptureDoesNotRefreshEveryFrameOrWhileSuppressed()
    {
        Assert.True(BackgroundCapturePolicy.ShouldRefresh(false, null, suppressCloak: false, contentMoved: false));
        Assert.False(BackgroundCapturePolicy.ShouldRefresh(false, null, suppressCloak: true, contentMoved: true));
        Assert.False(BackgroundCapturePolicy.ShouldRefresh(true, TimeSpan.FromMilliseconds(33), false, true));
        Assert.True(BackgroundCapturePolicy.ShouldRefresh(true, BackgroundCapturePolicy.RefreshInterval, false, true));
        Assert.False(BackgroundCapturePolicy.ShouldRefresh(true, BackgroundCapturePolicy.RefreshInterval, false, false));
        Assert.True(BackgroundCapturePolicy.ShouldRefresh(true, BackgroundCapturePolicy.IdleRefreshInterval, false, false));
    }

    [Fact]
    public void PausedOrZeroTimeLeavesTheWindowStill()
    {
        var drift = new OverlayDrift(24, 18);
        var paused = drift.Advance(100, 200, 360, 360, 54, Screen, TimeSpan.FromMilliseconds(33), paused: true);
        Assert.Equal(100, paused.Left);
        Assert.Equal(200, paused.Top);
        Assert.Equal(24, drift.VelocityX);

        var zero = drift.Advance(100, 200, 360, 360, 54, Screen, TimeSpan.Zero, paused: false);
        Assert.Equal(100, zero.Left);
        Assert.Equal(200, zero.Top);
    }

    [Fact]
    public void MovesByVelocityTimesElapsed()
    {
        var drift = new OverlayDrift(30, -20);
        var step = drift.Advance(100, 200, 360, 360, 54, Screen, TimeSpan.FromSeconds(0.5), paused: false);
        Assert.Equal(115, step.Left);
        Assert.Equal(190, step.Top);
    }

    [Fact]
    public void BouncesBackWhenTheHorizonHitsAScreenEdge()
    {
        var drift = new OverlayDrift(-40, 0);
        // 视界半径 54，左缘最小圆心是 54，窗口左边是 54 - 180 = -126。
        var step = drift.Advance(-120, 200, 360, 360, 54, Screen, TimeSpan.FromSeconds(1), paused: false);
        Assert.Equal(-126, step.Left);
        Assert.Equal(40, drift.VelocityX);

        drift = new OverlayDrift(40, 0);
        step = drift.Advance(1920 - 180 - 50, 200, 360, 360, 54, Screen, TimeSpan.FromSeconds(1), paused: false);
        Assert.Equal(1920 - 54 - 180, step.Left);
        Assert.Equal(-40, drift.VelocityX);

        drift = new OverlayDrift(0, -40);
        step = drift.Advance(100, -120, 360, 360, 54, Screen, TimeSpan.FromSeconds(1), paused: false);
        Assert.Equal(-126, step.Top);
        Assert.Equal(40, drift.VelocityY);

        drift = new OverlayDrift(0, 40);
        step = drift.Advance(100, 1080 - 180 - 50, 360, 360, 54, Screen, TimeSpan.FromSeconds(1), paused: false);
        Assert.Equal(1080 - 54 - 180, step.Top);
        Assert.Equal(-40, drift.VelocityY);
    }

    [Fact]
    public void DragDeltaConvertsPhysicalPixelsBackToDip()
    {
        var atHundred = OverlayDpi.ApplyDragDelta(10, 20, 0, 0, 100, 50, 1, 1);
        Assert.Equal(110, atHundred.Left);
        Assert.Equal(70, atHundred.Top);

        var atOneFifty = OverlayDpi.ApplyDragDelta(10, 20, 0, 0, 150, 75, 1.5, 1.5);
        Assert.Equal(110, atOneFifty.Left);
        Assert.Equal(70, atOneFifty.Top);
    }
}
