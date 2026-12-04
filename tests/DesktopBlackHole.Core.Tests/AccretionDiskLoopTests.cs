using DesktopBlackHole.Core.Assets;
using Xunit;

namespace DesktopBlackHole.Core.Tests;

public class AccretionDiskLoopTests
{
    [Fact]
    public void FindReturnsEmptyWhenTheFolderIsMissing()
    {
        var root = NewRoot();
        try
        {
            var found = AccretionDiskLocator.Find(root);
            Assert.Null(found.StillPath);
            Assert.Null(found.VideoPath);
            Assert.Null(found.LoopVideoPath);
            Assert.Empty(found.LoopFramePaths);
            Assert.Equal(AccretionDiskLocator.DefaultFramesPerSecond, found.FramesPerSecond);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FindPrefersTheLoopDirectoryAndKeepsTheStillAndVideo()
    {
        var root = NewRoot();
        try
        {
            var dir = Path.Combine(root, "assets", "accretion-disk");
            var loop = Path.Combine(dir, "loop");
            Directory.CreateDirectory(loop);
            File.WriteAllBytes(Path.Combine(dir, "disk.png"), [1]);
            File.WriteAllBytes(Path.Combine(dir, "disk.webm"), [2]);
            File.WriteAllBytes(Path.Combine(dir, "notes.png"), [3]);
            File.WriteAllBytes(Path.Combine(loop, "002.png"), [4]);
            File.WriteAllBytes(Path.Combine(loop, "001.png"), [5]);
            File.WriteAllText(Path.Combine(dir, "loop.fps"), "24\n");

            var found = AccretionDiskLocator.Find(root);
            Assert.Equal(Path.Combine(dir, "disk.png"), found.StillPath);
            Assert.Equal(Path.Combine(dir, "disk.webm"), found.VideoPath);
            Assert.Equal(24, found.FramesPerSecond);
            Assert.Equal(
                [
                    Path.Combine(loop, "001.png"),
                    Path.Combine(loop, "002.png"),
                ],
                found.LoopFramePaths);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FindUsesNumberedDiskFramesWhenTheLoopFolderIsEmpty()
    {
        var root = NewRoot();
        try
        {
            var dir = Path.Combine(root, "assets", "accretion-disk");
            Directory.CreateDirectory(Path.Combine(dir, "loop"));
            File.WriteAllBytes(Path.Combine(dir, "disk.png"), [1]);
            File.WriteAllBytes(Path.Combine(dir, "disk-02.png"), [2]);
            File.WriteAllBytes(Path.Combine(dir, "disk-01.webp"), [3]);
            File.WriteAllBytes(Path.Combine(dir, "other.png"), [4]);

            var found = AccretionDiskLocator.Find(root);
            Assert.Equal(
                [
                    Path.Combine(dir, "disk-01.webp"),
                    Path.Combine(dir, "disk-02.png"),
                ],
                found.LoopFramePaths);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InvalidFpsFileFallsBackToDefault()
    {
        var root = NewRoot();
        try
        {
            var dir = Path.Combine(root, "assets", "accretion-disk");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "loop.fps"), "nope");
            Assert.Equal(AccretionDiskLocator.DefaultFramesPerSecond, AccretionDiskLocator.Find(root).FramesPerSecond);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FindKeepsTheOfficialLoopVideoBesideTheStill()
    {
        var root = NewRoot();
        try
        {
            var dir = Path.Combine(root, "assets", "accretion-disk");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "disk.png"), [1]);
            File.WriteAllBytes(Path.Combine(dir, "disk-loop.mp4"), [2]);
            File.WriteAllBytes(Path.Combine(dir, "disk.webm"), [3]);

            var found = AccretionDiskLocator.Find(root);
            Assert.Equal(Path.Combine(dir, "disk.png"), found.StillPath);
            Assert.Equal(Path.Combine(dir, "disk.webm"), found.VideoPath);
            Assert.Equal(Path.Combine(dir, "disk-loop.mp4"), found.LoopVideoPath);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void OfficialClipIsPresentAndNotAFrameDump()
    {
        var root = RepoRoot();
        var video = Path.Combine(root, "assets", "accretion-disk", "disk-loop.mp4");
        var info = new FileInfo(video);
        Assert.True(info.Exists);
        Assert.InRange(info.Length, 1_000_000, 20_000_000);
        var dumpedFrames = Directory.EnumerateFiles(Path.Combine(root, "assets", "accretion-disk", "loop"))
            .Where(path => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(dumpedFrames);
    }

    [Fact]
    public void DollyScaleGrowsAndTheEndsShareOneSilhouette()
    {
        var opening = DiskLoopFraming.At(0, DiskLoopFraming.OfficialFrameCount);
        var middle = DiskLoopFraming.At(94, DiskLoopFraming.OfficialFrameCount);
        var closing = DiskLoopFraming.At(187, DiskLoopFraming.OfficialFrameCount);
        Assert.Equal(1f, opening.Scale, 3);
        Assert.Equal(0.5f, opening.CenterX, 5);
        Assert.InRange(middle.Scale, opening.Scale + 0.2f, closing.Scale - 0.2f);
        Assert.InRange(closing.Scale, 1.6f, 1.7f);

        const float half = 0.28704f;
        var outputEdge = 0.5f - half;
        DiskLoopFraming.MapToSource(0.5f, outputEdge, opening.Scale, opening.CenterX, opening.CenterY, out _, out var openSource);
        DiskLoopFraming.MapToSource(0.5f, outputEdge, closing.Scale, closing.CenterX, closing.CenterY, out _, out var closeSource);
        Assert.Equal(opening.CenterY - half * opening.Scale, openSource, 3);
        Assert.Equal(closing.CenterY - half * closing.Scale, closeSource, 3);
        Assert.True(closeSource < openSource);
    }

    [Fact]
    public void SeamDissolvesIntoTheOpeningFrame()
    {
        const int frames = 188;
        const double fps = 24;
        var duration = frames / fps;
        var early = DiskLoopPlayback.At(TimeSpan.FromSeconds(1), frames, fps);
        Assert.Equal(24, early.FrameIndex);
        Assert.Equal(0f, early.BlendToStart);

        var before = DiskLoopPlayback.At(TimeSpan.FromSeconds(duration - DiskLoopPlayback.SeamSeconds - 0.02), frames, fps);
        Assert.Equal(0f, before.BlendToStart);

        var inside = DiskLoopPlayback.At(TimeSpan.FromSeconds(duration - DiskLoopPlayback.SeamSeconds * 0.5), frames, fps);
        Assert.InRange(inside.BlendToStart, 0.4f, 0.6f);

        var ending = DiskLoopPlayback.At(TimeSpan.FromSeconds(duration - 0.000_001), frames, fps);
        Assert.Equal(frames - 1, ending.FrameIndex);
        Assert.True(ending.BlendToStart > 0.95f);

        var restart = DiskLoopPlayback.At(TimeSpan.FromSeconds(8), frames, fps);
        Assert.Equal(4, restart.FrameIndex);
        Assert.Equal(0f, restart.BlendToStart);
        Assert.Equal(0, DiskLoopPlayback.At(TimeSpan.FromSeconds(-1), frames, fps).FrameIndex);
    }

    [Fact]
    public void NormalizeShrinksADollyAndFillsTheOutsideWithGreen()
    {
        const int size = 21;
        var source = new byte[size * size * 4];
        for (var i = 0; i < source.Length; i += 4)
        {
            source[i] = 0;
            source[i + 1] = 0;
            source[i + 2] = 255;
            source[i + 3] = 255;
        }

        var destination = new byte[size * size * 4];
        AccretionDiskCompositor.Normalize(source, size, size, size * 4, 8f, 0.5f, 0.5f, destination, size, size, size * 4);
        AssertPixel(destination, size, 0, 0, 0, 255, 0, 255);
        AssertPixel(destination, size, 10, 10, 0, 0, 255, 255);

        AccretionDiskCompositor.Normalize(source, size, size, size * 4, 1f, 0.5f, 0.5f, destination, size, size, size * 4);
        AssertPixel(destination, size, 0, 0, 0, 0, 255, 255);

        var from = new byte[] { 0, 0, 0, 255 };
        var toward = new byte[] { 0, 100, 0, 255 };
        var mixed = new byte[4];
        AccretionDiskCompositor.Lerp(from, toward, 0.5f, mixed);
        Assert.Equal(50, mixed[1]);
        Assert.Equal(255, mixed[3]);
    }

    [Theory]
    [InlineData(0, 3, 30, 0)]
    [InlineData(0.04, 3, 30, 1)]
    [InlineData(0.08, 3, 30, 2)]
    [InlineData(1, 3, 30, 0)]
    [InlineData(0.1, 3, 30, 0)]
    [InlineData(-0.1, 4, 30, 0)]
    [InlineData(1.5, 1, 24, 0)]
    [InlineData(0.5, 8, 0, 0)]
    [InlineData(0.4, 0, 30, 0)]
    public void LoopIndexWrapsAround(double seconds, int frameCount, double fps, int expected)
    {
        Assert.Equal(expected, LoopingFrameIndex.At(TimeSpan.FromSeconds(seconds), frameCount, fps));
    }

    private static void AssertPixel(byte[] pixels, int width, int x, int y, byte b, byte g, byte r, byte a)
    {
        var i = (y * width + x) * 4;
        Assert.Equal(b, pixels[i]);
        Assert.Equal(g, pixels[i + 1]);
        Assert.Equal(r, pixels[i + 2]);
        Assert.Equal(a, pixels[i + 3]);
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "dbh-loop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DesktopBlackHole.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
