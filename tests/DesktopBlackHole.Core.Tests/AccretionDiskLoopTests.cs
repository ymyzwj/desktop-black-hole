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

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "dbh-loop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
