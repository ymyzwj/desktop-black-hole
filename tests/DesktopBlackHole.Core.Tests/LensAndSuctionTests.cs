using DesktopBlackHole.Core.Absorb;
using DesktopBlackHole.Core.Lens;
using Xunit;

namespace DesktopBlackHole.Core.Tests;

public class LensUvWarpTests
{
    private const float CenterU = 0.5f;
    private const float CenterV = 0.5f;
    private const float EventHorizon = 0.15f;
    private const float WarpRadius = 0.5f;

    [Fact]
    public void StrengthZeroLeavesUvUnchanged()
    {
        var points = new (float U, float V)[] { (0.1f, 0.1f), (0.5f, 0.5f), (0.62f, 0.48f), (0.9f, 0.2f) };
        foreach (var (u, v) in points)
        {
            var bent = LensUvWarp.DistortUv(u, v, CenterU, CenterV, EventHorizon, WarpRadius, 0, 1);
            Assert.Equal(u, bent.U);
            Assert.Equal(v, bent.V);
        }
    }

    [Fact]
    public void OutsideWarpRadiusLeavesUvUnchanged()
    {
        const float u = 0.5f;
        const float v = 0.5f + 0.51f;
        var bent = LensUvWarp.DistortUv(u, v, CenterU, CenterV, EventHorizon, WarpRadius, 1, 1);
        Assert.Equal(u, bent.U);
        Assert.Equal(v, bent.V);
    }

    [Fact]
    public void InsideEventHorizonLeavesUvUnchanged()
    {
        var bent = LensUvWarp.DistortUv(0.5f, 0.5f + 0.05f, CenterU, CenterV, EventHorizon, WarpRadius, 1, 1);
        Assert.Equal(0.5f, bent.U);
        Assert.Equal(0.55f, bent.V);
    }

    [Fact]
    public void DefaultStrengthPullsSampleTowardTheCenter()
    {
        const float u = 0.5f;
        const float v = 0.5f + 0.25f;
        var bent = LensUvWarp.DistortUv(u, v, CenterU, CenterV, EventHorizon, WarpRadius, 1, 1);
        var original = LensUvWarp.Radius(u, v, CenterU, CenterV, 1);
        var sampled = LensUvWarp.Radius(bent.U, bent.V, CenterU, CenterV, 1);
        Assert.InRange(sampled, EventHorizon, original - 0.01f);
        Assert.Equal(u, bent.U, 3);
        Assert.True(bent.V < v);
    }

    [Fact]
    public void AspectKeepsTheEventHorizonCircularInPixels()
    {
        var parameters = new LensParameters
        {
            CenterX = 400,
            CenterY = 200,
            EventHorizonRadius = 50,
            WarpRadius = 180,
            Strength = 1,
        };
        LensUvWarp.ToShaderParameters(parameters, 800, 400, out var cu, out var cv, out var horizon, out var warp, out var strength, out var aspect);
        Assert.Equal(0.5f, cu);
        Assert.Equal(0.5f, cv);
        Assert.Equal(2f, aspect);
        Assert.Equal(0.125f, horizon);
        Assert.Equal(0.45f, warp);
        Assert.Equal(1f, strength);

        Assert.Equal(horizon, LensUvWarp.Radius(450f / 800f, 0.5f, cu, cv, aspect), 4);
        Assert.Equal(horizon, LensUvWarp.Radius(0.5f, 250f / 400f, cu, cv, aspect), 4);
    }

    [Fact]
    public void ScaleToPhysicalPixelsKeepsTheCenterAtHalfUnderDpiScaling()
    {
        var dip = new LensParameters
        {
            CenterX = 70,
            CenterY = 70,
            EventHorizonRadius = 24,
            WarpRadius = 70,
            Strength = 1,
        };

        LensUvWarp.ToShaderParameters(dip, 210, 210, out var wrongU, out var wrongV, out var wrongHorizon, out _, out _, out _);
        Assert.Equal(1f / 3f, wrongU, 5);
        Assert.Equal(1f / 3f, wrongV, 5);

        var physical = LensUvWarp.ScaleToPhysicalPixels(dip, 140, 140, 210, 210);
        LensUvWarp.ToShaderParameters(physical, 210, 210, out var cu, out var cv, out var horizon, out var warp, out _, out _);
        Assert.Equal(0.5f, cu, 5);
        Assert.Equal(0.5f, cv, 5);
        Assert.Equal(24f / 140f, horizon, 5);
        Assert.Equal(0.5f, warp, 5);
        Assert.True(wrongHorizon < horizon);
    }

    [Fact]
    public void LensEdgeFadesBeforeTheWindowBoundary()
    {
        Assert.Equal(1f, LensUvWarp.EdgeFade(0f, 1f));
        Assert.Equal(1f, LensUvWarp.EdgeFade(LensUvWarp.EdgeFadeStart, 1f));
        Assert.Equal(0f, LensUvWarp.EdgeFade(1f, 1f));
        Assert.Equal(0f, LensUvWarp.EdgeFade(1.2f, 1f));
        var mid = LensUvWarp.EdgeFade((LensUvWarp.EdgeFadeStart + 1f) / 2f, 1f);
        Assert.InRange(mid, 0.2f, 0.8f);
        Assert.True(LensUvWarp.EdgeFadeStart < 0.85f);
        Assert.True(LensUvWarp.EdgeFade(0.9f, 1f) < 1f);
    }

    [Theory]
    [InlineData(0, 1, 0, 1, 0)]
    [InlineData(0.01f, 0.98f, 0.03f, 1, 0)]
    [InlineData(1f, 0.4f, 0.1f, 1, 1)]
    [InlineData(0, 1, 0, 0, 0)]
    public void GreenScreenKeyRemovesFlowBackdrop(float r, float g, float b, float sourceAlpha, float expected)
    {
        Assert.Equal(expected, LensUvWarp.KeyGreenAlpha(r, g, b, sourceAlpha), 5);
    }

    [Fact]
    public void GreenScreenKeySoftensFringeAndDespills()
    {
        var mid = LensUvWarp.KeyGreenAlpha(0.25f, 0.55f, 0.20f, 1f);
        Assert.InRange(mid, 0.05f, 0.95f);

        var red = 0.25f;
        var green = 0.55f;
        var blue = 0.20f;
        LensUvWarp.DespillGreen(ref red, ref green, ref blue);
        Assert.Equal(0.25f, red, 5);
        Assert.Equal(0.25f, green, 5);
        Assert.Equal(0.20f, blue, 5);
    }
}

public class SpiralSuctionTests
{
    private static SuctionCue Cue()
    {
        return new SuctionCue("C:\\Users\\Ada\\a.txt", 10, 10, 80, 80);
    }

    [Fact]
    public void PathStartsAtTheCueAndEndsAtTheHole()
    {
        var cue = Cue();
        var start = SpiralSuctionPath.Evaluate(cue, 0);
        var end = SpiralSuctionPath.Evaluate(cue, 1);
        Assert.Equal(cue.StartX, start.X, 5);
        Assert.Equal(cue.StartY, start.Y, 5);
        Assert.Equal(1, start.Scale, 5);
        Assert.Equal(cue.HoleCenterX, end.X, 5);
        Assert.Equal(cue.HoleCenterY, end.Y, 5);
        Assert.True(end.Scale < 0.2);
    }

    [Fact]
    public void MidpointLeavesTheStraightLine()
    {
        var cue = Cue();
        var mid = SpiralSuctionPath.Evaluate(cue, 0.45);
        var straightX = (cue.StartX + cue.HoleCenterX) / 2;
        var straightY = (cue.StartY + cue.HoleCenterY) / 2;
        var toLine = Math.Abs((mid.X - straightX) + (mid.Y - straightY));
        Assert.True(toLine > 5);
        var toHole = Math.Sqrt(Math.Pow(mid.X - cue.HoleCenterX, 2) + Math.Pow(mid.Y - cue.HoleCenterY, 2));
        var startRadius = Math.Sqrt(Math.Pow(cue.StartX - cue.HoleCenterX, 2) + Math.Pow(cue.StartY - cue.HoleCenterY, 2));
        Assert.InRange(toHole, 1, startRadius - 1);
    }

    [Fact]
    public void PlayWithoutHostCompletesSynchronously()
    {
        var animation = new SpiralSuctionAnimation();
        var completions = 0;
        animation.Completed += (_, _) => completions++;

        animation.Play(Cue());

        Assert.False(animation.IsPlaying);
        Assert.Equal(1, completions);
        Assert.Equal(80, animation.CurrentPose.X, 5);
        Assert.Equal(80, animation.CurrentPose.Y, 5);
    }

    [Fact]
    public void BeginAndAdvanceTrackIsPlayingAndCompleted()
    {
        var animation = new SpiralSuctionAnimation(duration: TimeSpan.FromMilliseconds(100));
        var completions = 0;
        animation.Completed += (_, _) => completions++;

        animation.Begin(Cue());
        Assert.True(animation.IsPlaying);
        Assert.Equal(0, completions);
        Assert.Equal(10, animation.CurrentPose.X, 5);

        Assert.True(animation.Advance(TimeSpan.FromMilliseconds(40)));
        Assert.True(animation.IsPlaying);
        Assert.Equal(0, completions);
        Assert.NotEqual(10, animation.CurrentPose.X, 1);

        Assert.False(animation.Advance(TimeSpan.FromMilliseconds(80)));
        Assert.False(animation.IsPlaying);
        Assert.Equal(1, completions);
        Assert.Equal(80, animation.CurrentPose.X, 5);
    }

    [Fact]
    public void ImmediateSuctionAnimationStillCompletesWithoutDrawing()
    {
        var animation = new ImmediateSuctionAnimation();
        var completions = 0;
        animation.Completed += (_, _) => completions++;

        animation.Play(Cue());

        Assert.False(animation.IsPlaying);
        Assert.Equal(1, completions);
    }
}
