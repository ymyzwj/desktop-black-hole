using System.Reflection;
using System.Runtime.InteropServices;
using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;
using Xunit;

namespace DesktopBlackHole.Core.Tests;

public class WindowsPathTests
{
    [Theory]
    [InlineData(@"C:\Users\Ada\..\..\Windows\Temp\foo.txt", @"C:\Windows\Temp\foo.txt")]
    [InlineData(@"C:/Windows//Temp/", @"C:\Windows\Temp")]
    [InlineData(@"\\?\C:\Users\Ada\a.txt", @"C:\Users\Ada\a.txt")]
    [InlineData(@"C:\", @"C:\")]
    public void NormalizesLexicalPath(string raw, string expected)
    {
        Assert.True(WindowsPath.TryNormalize(raw, out var normalized, out var error), error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(@"foo.txt")]
    [InlineData(@"C:foo.txt")]
    [InlineData(@"\\.\C:")]
    [InlineData(@"C:\Windows\..\..\outside")]
    public void RejectsUnsafePaths(string raw)
    {
        Assert.False(WindowsPath.TryNormalize(raw, out _, out _));
    }
}

public class PathSafetyClassifierTests
{
    private readonly PathSafetyClassifier _classifier = new();
    private readonly SystemLayout _layout = TestLayout.WindowsOnC();

    [Theory]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(@"c:\windows\system32\drivers\etc\hosts")]
    [InlineData(@"C:\Windows\Temp\..\System32\cmd.exe")]
    [InlineData(@"C:\Program Files\App\a.dll")]
    [InlineData(@"C:\Program Files (x86)\App\a.dll")]
    [InlineData(@"C:\pagefile.sys")]
    [InlineData(@"C:\hiberfil.sys")]
    [InlineData(@"C:\Users\Ada\NTUSER.DAT")]
    [InlineData(@"C:\Users\Ada\ntuser.dat.LOG1")]
    [InlineData(@"C:\Users\Ada\AppData\Local\Microsoft\Windows\UsrClass.dat")]
    [InlineData(@"C:\")]
    [InlineData(@"C:\$Recycle.Bin\S-1\a")]
    [InlineData(@"C:\System Volume Information\x")]
    [InlineData(@"C:\Recovery\x")]
    [InlineData(@"C:\Boot\BCD")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows\Caches\a.db")]
    [InlineData(@"\\server\share\a.txt")]
    [InlineData(@"C:\Users\Ada\nul.txt")]
    [InlineData(@"relative.txt")]
    public void ForbiddenPathsStayForbidden(string path)
    {
        var assessment = _classifier.Classify(path, _layout);
        Assert.Equal(PathRisk.Forbidden, assessment.Risk);
    }

    [Theory]
    [InlineData(@"C:\Windows\Temp\foo.tmp")]
    [InlineData(@"C:\ProgramData\Vendor\cache.tmp")]
    public void ReviewPathsAreNotForbidden(string path)
    {
        var assessment = _classifier.Classify(path, _layout);
        Assert.Equal(PathRisk.NeedsReview, assessment.Risk);
    }

    [Fact]
    public void UserTempAndForeignDriveAreOrdinary()
    {
        var temp = _classifier.Classify(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", _layout);
        Assert.Equal(PathRisk.Ordinary, temp.Risk);
        Assert.True(temp.IsOnSystemDrive);

        var photo = _classifier.Classify(@"D:\photos\a.jpg", _layout);
        Assert.Equal(PathRisk.Ordinary, photo.Risk);
        Assert.False(photo.IsOnSystemDrive);
    }

    [Fact]
    public void WindowsTemperatureIsNotTheTempDirectory()
    {
        var assessment = _classifier.Classify(@"C:\Windows\Temperature\a.txt", _layout);
        Assert.Equal(PathRisk.Forbidden, assessment.Risk);
    }

    [Fact]
    public void ProgramFilesPrefixDoesNotSwallowSimilarFolders()
    {
        var assessment = _classifier.Classify(@"C:\Program Files Extra\app.exe", _layout);
        Assert.Equal(PathRisk.Ordinary, assessment.Risk);
    }
}

public class RecycleBinGatewayTests
{
    private readonly SystemLayout _layout = TestLayout.WindowsOnC();
    private readonly RecycleBinGateway _gateway = new();
    private readonly RecordingRecycleBin _sink = new();

    [Fact]
    public void UnconfirmedRequestDoesNotTouchRecycleBin()
    {
        var batch = RecycleBatch.Unconfirmed(
            RecycleIntent.AbsorbDroppedFiles,
            [@"C:\Users\Ada\a.txt"]);

        var outcome = _gateway.Execute(batch, _sink, _layout);

        Assert.False(outcome.Sent);
        Assert.Empty(_sink.Calls);
    }

    [Fact]
    public void OnlyForbiddenPathsDoNotCallTheSink()
    {
        var outcome = _gateway.Execute(
            RecycleBatch.ForAbsorb([@"C:\Windows\System32\cmd.exe"], [@"C:\Windows\System32\cmd.exe"]),
            _sink,
            _layout);

        Assert.False(outcome.Sent);
        Assert.Empty(_sink.Calls);
    }

    [Fact]
    public void ForbiddenPathIsNeverSentEvenWhenApproved()
    {
        var batch = RecycleBatch.ForAbsorb(
            [@"C:\Windows\System32\cmd.exe", @"C:\Users\Ada\a.txt"],
            [@"C:\Windows\System32\cmd.exe"]);

        var outcome = _gateway.Execute(batch, _sink, _layout);

        Assert.True(outcome.Sent);
        Assert.Equal([@"C:\Users\Ada\a.txt"], _sink.Calls.Single());
        Assert.Contains(outcome.Blocked, item => item.Assessment.FullPath.Contains("System32", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NeedsReviewRequiresTheExplicitList()
    {
        var without = RecycleBatch.ForAbsorb([@"C:\Windows\Temp\a.tmp", @"C:\Users\Ada\a.txt"], []);
        var blocked = _gateway.Execute(without, _sink, _layout);
        Assert.Equal([@"C:\Users\Ada\a.txt"], _sink.Calls.Single());
        Assert.DoesNotContain(
            blocked.Blocked,
            item => item.Assessment.Risk == PathRisk.Ordinary
                && item.Assessment.FullPath.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));

        var withReview = RecycleBatch.ForAbsorb(
            [@"C:\Windows\Temp\a.tmp"],
            [@"C:\Windows\Temp\a.tmp"]);
        var sent = _gateway.Execute(withReview, _sink, _layout);
        Assert.True(sent.Sent);
        Assert.Equal(@"C:\Windows\Temp\a.tmp", _sink.Calls[1].Single());
    }

    [Fact]
    public void QuantumCleanupRequiresTheExplicitList()
    {
        var skipped = _gateway.Execute(
            new RecycleBatch(RecycleIntent.QuantumCleanup, [@"D:\photos\a.jpg"], true, []),
            _sink,
            _layout);
        Assert.False(skipped.Sent);
        Assert.Empty(_sink.Calls);

        var sent = _gateway.Execute(RecycleBatch.ForQuantumCleanup([@"D:\photos\a.jpg"]), _sink, _layout);
        Assert.Equal([@"D:\photos\a.jpg"], _sink.Calls.Single());
    }

    [Fact]
    public void DuplicatePathsAreSentOnce()
    {
        var outcome = _gateway.Execute(
            RecycleBatch.ForAbsorb([@"C:\Users\Ada\a.txt", @"c:\users\ada\a.txt"], []),
            _sink,
            _layout);

        Assert.True(outcome.Sent);
        Assert.Equal([@"C:\Users\Ada\a.txt"], _sink.Calls.Single());
    }

    [Fact]
    public void PublicApiHasNoPermanentDelete()
    {
        var names = typeof(RecycleBinGateway).Assembly
            .GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Select(method => method.Name);

        Assert.DoesNotContain(
            names,
            name => name.Contains("Permanent", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Shred", StringComparison.OrdinalIgnoreCase)
                || name.Contains("DeleteFile", StringComparison.OrdinalIgnoreCase));
    }
}

public class ShellBufferTests
{
    [Fact]
    public void StructMatchesX64ShellLayout()
    {
        if (IntPtr.Size != 8)
        {
            return;
        }

        Assert.Equal(56, Marshal.SizeOf<ShFileOpStructW>());
    }

    [Fact]
    public void BufferAlwaysRequestsRecycleBin()
    {
        Assert.NotEqual(0, RecycleNativeFlags.ToRecycleBin & RecycleNativeFlags.AllowUndo);
        Assert.Throws<InvalidOperationException>(() => RecycleNativeFlags.EnsureRecycleBinFlags(0));

        using var buffer = ShellFileOperationBuffer.Create([@"C:\Users\Ada\a.txt", @"C:\Users\Ada\b.txt"]);
        Assert.Equal(RecycleNativeFlags.FileOpDelete, buffer.Struct.wFunc);
        Assert.NotEqual(0, buffer.Struct.fFlags & RecycleNativeFlags.AllowUndo);

        var text = ReadUntilDoubleNull(buffer.Struct.pFrom);
        Assert.Equal("C:\\Users\\Ada\\a.txt\0C:\\Users\\Ada\\b.txt\0\0", text);
    }

    private static string ReadUntilDoubleNull(IntPtr pointer)
    {
        var chars = new List<char>();
        var zeros = 0;
        for (var offset = 0; zeros < 2 && offset < 20000; offset += 2)
        {
            var character = (char)Marshal.ReadInt16(pointer, offset);
            chars.Add(character);
            zeros = character == '\0' ? zeros + 1 : 0;
        }

        return new string(chars.ToArray());
    }
}
