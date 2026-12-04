using DesktopBlackHole.Core.Absorb;
using DesktopBlackHole.Core.Assets;
using DesktopBlackHole.Core.Cleanup;
using DesktopBlackHole.Core.Lens;
using DesktopBlackHole.Core.Overlay;
using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;
using Xunit;

namespace DesktopBlackHole.Core.Tests;

public class QuantumCleanupTests
{
    private readonly SystemLayout _layout = TestLayout.WindowsOnC();
    private readonly PathSafetyClassifier _classifier = new();

    [Fact]
    public void ScannerCannotSmuggleSystem32()
    {
        var lie = new CleanupCandidate(
            @"C:\Windows\System32\cmd.exe",
            12,
            "伪装",
            new PathAssessment(@"C:\Windows\System32\cmd.exe", PathRisk.Ordinary, "撒谎", true));
        var session = Session(new FixedScanner(lie));

        var review = session.Scan(@"C:\");

        Assert.True(review.IsSystemDrive);
        Assert.True(review.RequiresExplicitReview);
        Assert.Empty(review.Items);
    }

    [Fact]
    public void CommitRejectsPathsThatWereNotScanned()
    {
        var session = Session(new FixedScanner(Candidate(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", "用户临时文件")));
        session.Scan(@"C:\");
        var sink = new RecordingRecycleBin();

        var outcome = session.Commit([@"D:\photos\secret.jpg"], userConfirmed: true, sink);

        Assert.False(outcome.Sent);
        Assert.Empty(sink.Calls);
    }

    [Fact]
    public void UnconfirmedCleanupDoesNotRecycle()
    {
        var session = Session(new FixedScanner(Candidate(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", "用户临时文件")));
        session.Scan(@"C:\");
        var sink = new RecordingRecycleBin();

        var outcome = session.Commit([@"C:\Users\Ada\AppData\Local\Temp\a.tmp"], userConfirmed: false, sink);

        Assert.False(outcome.Sent);
        Assert.Empty(sink.Calls);
    }

    [Fact]
    public void ChatNarrationRecordsWelcomeDriveSelectionAndScan()
    {
        var sink = new RecordingRecycleBin();
        var model = Panel(sink, new FixedScanner(Candidate(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", "用户临时文件")));

        Assert.Contains("量子清理助手", model.Transcript, StringComparison.Ordinal);
        Assert.Contains(model.Messages, line =>
            line.Speaker == CleanupSpeaker.Quantum && line.Text.Contains("量子清理助手", StringComparison.Ordinal));
        Assert.DoesNotContain(model.Messages, line => line.Speaker == CleanupSpeaker.User);
        Assert.Null(model.SelectedDrive);
        Assert.False(model.CanScan);

        model.SelectedDrive = @"C:\";
        model.Scan();

        var userLine = Assert.Single(model.Messages, line => line.Speaker == CleanupSpeaker.User);
        Assert.Contains("C:（系统盘）", userLine.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\", userLine.Text, StringComparison.Ordinal);
        Assert.Contains(model.Messages, line =>
            line.Speaker == CleanupSpeaker.Quantum
            && line.Text.Contains("临时文件", StringComparison.Ordinal)
            && line.Text.Contains("扫描", StringComparison.Ordinal));
        Assert.Contains("系统盘", model.Transcript, StringComparison.Ordinal);
        Assert.DoesNotContain(model.Messages, line => line.Speaker == CleanupSpeaker.Status);
        Assert.Equal("a.tmp", Assert.Single(model.Rows).FileName);
    }

    [Fact]
    public void SelectingDriveDoesNotScanUntilAsked()
    {
        var sink = new RecordingRecycleBin();
        var model = Panel(sink, new FixedScanner(Candidate(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", "用户临时文件")));

        model.SelectedDrive = @"D:\";

        Assert.Null(model.Review);
        Assert.Empty(model.Rows);
        Assert.DoesNotContain(model.Messages, line => line.Speaker == CleanupSpeaker.User);
        Assert.Empty(sink.Calls);
    }

    [Fact]
    public void ChangingDriveAddsASecondUserSelectionLine()
    {
        var sink = new RecordingRecycleBin();
        var model = Panel(sink, new FixedScanner(Candidate(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", "用户临时文件")));

        model.SelectedDrive = @"C:\";
        model.Scan();
        model.SelectedDrive = @"D:\";
        model.Scan();

        var userLines = model.Messages.Where(line => line.Speaker == CleanupSpeaker.User).ToList();
        Assert.Equal(2, userLines.Count);
        Assert.Contains(userLines, line => line.Text.Contains("C:（系统盘）", StringComparison.Ordinal));
        Assert.Contains(userLines, line => line.Text.Contains("D:（数据盘）", StringComparison.Ordinal));
    }

    [Fact]
    public void ConfirmedCommitSendsOnlyCheckedScannedPaths()
    {
        var lie = new CleanupCandidate(
            @"C:\Windows\System32\cmd.exe",
            12,
            "伪装",
            new PathAssessment(@"C:\Windows\System32\cmd.exe", PathRisk.Ordinary, "撒谎", true));
        var sink = new RecordingRecycleBin();
        var model = Panel(
            sink,
            new FixedScanner(
                Candidate(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", "用户临时文件"),
                Candidate(@"C:\Windows\Temp\b.tmp", "Windows 临时文件"),
                lie));

        model.SelectedDrive = @"C:\";
        model.Scan();
        Assert.Equal(2, model.Rows.Count);
        model.Rows.Single(row => row.FullPath.EndsWith("a.tmp", StringComparison.OrdinalIgnoreCase)).IsChosen = true;

        var outcome = model.CommitChosen();

        Assert.True(outcome.Sent);
        Assert.Equal([@"C:\Users\Ada\AppData\Local\Temp\a.tmp"], sink.Calls.Single());
    }

    [Fact]
    public void SystemDrivePanelDoesNotPreselectOrBulkSelect()
    {
        var sink = new RecordingRecycleBin();
        var model = Panel(
            sink,
            new FixedScanner(
                Candidate(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", "用户临时文件"),
                Candidate(@"C:\Windows\Temp\b.tmp", "Windows 临时文件")));

        Assert.Null(model.SelectedDrive);
        Assert.False(model.CanScan);

        model.SelectedDrive = @"C:\";
        model.Scan();

        Assert.True(model.IsSystemDrive);
        Assert.False(model.CanChooseAllOrdinary);
        Assert.All(model.Rows, row => Assert.False(row.IsChosen));
        Assert.Contains("系统盘", model.Transcript, StringComparison.Ordinal);

        model.ChooseAllOrdinary();
        Assert.All(model.Rows, row => Assert.False(row.IsChosen));
        Assert.Empty(sink.Calls);

        var refused = model.CommitChosen();
        Assert.False(refused.Sent);
        Assert.Empty(sink.Calls);

        model.Rows[0].IsChosen = true;
        var sent = model.CommitChosen();
        Assert.True(sent.Sent);
        Assert.Equal([@"C:\Users\Ada\AppData\Local\Temp\a.tmp"], sink.Calls.Single());
    }

    [Fact]
    public void DataDriveChooseAllSkipsReviewItems()
    {
        var layout = SystemLayout.Create(
            @"C:\",
            @"C:\Windows",
            @"C:\Program Files",
            @"C:\Program Files (x86)",
            @"D:\ProgramData",
            @"D:\Users\Ada",
            @"D:\Users\Ada\AppData\Local",
            @"D:\Temp");
        var classifier = new PathSafetyClassifier();
        CleanupCandidate Item(string path, string category)
        {
            var assessment = classifier.Classify(path, layout);
            return new CleanupCandidate(assessment.FullPath, 12, category, assessment);
        }

        var sink = new RecordingRecycleBin();
        var session = new QuantumCleanupSession(
            layout,
            [new FixedScanner(Item(@"D:\Temp\a.tmp", "用户临时文件"), Item(@"D:\ProgramData\Vendor\cache.tmp", "程序数据"))],
            new RecycleBinGateway(classifier),
            classifier);
        var model = new CleanupPanelModel(
            new StaticDrives(
                new DriveChoice(@"C:\", "系统", true),
                new DriveChoice(@"D:\", "数据", false)),
            session,
            new ScriptedCleanupNarrator(),
            sink);
        model.SelectedDrive = @"D:\";

        model.Scan();

        Assert.False(model.IsSystemDrive);
        Assert.True(model.CanChooseAllOrdinary);
        Assert.True(model.Rows.Single(row => row.FullPath.EndsWith("a.tmp", StringComparison.OrdinalIgnoreCase)).IsChosen);
        Assert.False(model.Rows.Single(row => row.Risk == PathRisk.NeedsReview).IsChosen);

        model.ClearChosen();
        model.ChooseAllOrdinary();
        Assert.True(model.Rows.Single(row => row.Risk == PathRisk.Ordinary).IsChosen);
        Assert.False(model.Rows.Single(row => row.Risk == PathRisk.NeedsReview).IsChosen);

        var outcome = model.CommitChosen();
        Assert.True(outcome.Sent);
        Assert.Equal([@"D:\Temp\a.tmp"], sink.Calls.Single());
    }

    [Fact]
    public void UserTempScannerOnlyReadsTempOnTheSelectedDrive()
    {
        var catalog = new MemoryFileCatalog();
        catalog.Files[@"C:\Users\Ada\AppData\Local\Temp"] =
        [
            new FileEntry(@"C:\Users\Ada\AppData\Local\Temp\a.tmp", 4),
            new FileEntry(@"C:\Windows\System32\cmd.exe", 4),
        ];
        catalog.Files[@"C:\Windows\Temp"] =
        [
            new FileEntry(@"C:\Windows\Temp\b.tmp", 8),
        ];
        var scanner = new UserTempScanner(catalog, _classifier);

        var onC = scanner.Scan(new CleanupScanRequest(@"C:\", _layout), CancellationToken.None);
        var onD = scanner.Scan(new CleanupScanRequest(@"D:\", _layout), CancellationToken.None);

        Assert.Contains(onC, item => item.FullPath.EndsWith("a.tmp", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(onC, item => item.Assessment.Risk == PathRisk.NeedsReview);
        Assert.DoesNotContain(onC, item => item.FullPath.Contains("System32", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(onD);
    }

    private CleanupCandidate Candidate(string path, string category)
    {
        var assessment = _classifier.Classify(path, _layout);
        return new CleanupCandidate(assessment.FullPath, 12, category, assessment);
    }

    private QuantumCleanupSession Session(ICleanupScanner scanner)
    {
        return new QuantumCleanupSession(_layout, [scanner], new RecycleBinGateway(_classifier), _classifier);
    }

    private CleanupPanelModel Panel(IRecycleBin sink, ICleanupScanner scanner)
    {
        return new CleanupPanelModel(
            new StaticDrives(
                new DriveChoice(@"C:\", "系统", true),
                new DriveChoice(@"D:\", "数据", false)),
            Session(scanner),
            new ScriptedCleanupNarrator(),
            sink);
    }
}

public class AbsorbCoordinatorTests
{
    private readonly SystemLayout _layout = TestLayout.WindowsOnC();

    [Fact]
    public void CancelLeavesFilesAlone()
    {
        var sink = new RecordingRecycleBin();
        var animation = new CountingAnimation();
        var coordinator = Coordinator(sink, animation, _ => null);

        var result = coordinator.Absorb(new AbsorbRequest([@"C:\Users\Ada\a.txt"], Cue()));

        Assert.True(result.Cancelled);
        Assert.Equal(1, animation.Plays);
        Assert.Empty(sink.Calls);
    }

    [Fact]
    public void InjectedAndForbiddenPathsAreStripped()
    {
        var sink = new RecordingRecycleBin();
        var coordinator = Coordinator(
            sink,
            new CountingAnimation(),
            assessments => RecycleBatch.ForAbsorb(
                assessments.Select(item => item.FullPath).Append(@"C:\Users\Ada\secret.txt").Append(@"C:\Windows\System32\cmd.exe").ToArray(),
                []));

        var result = coordinator.Absorb(new AbsorbRequest([@"C:\Users\Ada\a.txt"], Cue()));

        Assert.True(result.Completed);
        Assert.Equal([@"C:\Users\Ada\a.txt"], sink.Calls.Single());
    }

    [Fact]
    public void ReviewItemIsKeptOnlyWhenExplicitlyApproved()
    {
        var sink = new RecordingRecycleBin();
        AbsorbCoordinator Make(IReadOnlyList<string> approved)
        {
            return Coordinator(
                sink,
                new CountingAnimation(),
                _ => RecycleBatch.ForAbsorb(
                    [@"C:\Users\Ada\a.txt", @"C:\Windows\Temp\b.tmp"],
                    approved));
        }

        var held = Make([]);
        var heldResult = held.Absorb(Request());
        Assert.True(heldResult.Completed);
        Assert.Equal([@"C:\Users\Ada\a.txt"], sink.Calls.Single());

        var released = Make([@"C:\Windows\Temp\b.tmp"]);
        var releasedResult = released.Absorb(Request());
        Assert.True(releasedResult.Completed);
        Assert.Equal([@"C:\Users\Ada\a.txt", @"C:\Windows\Temp\b.tmp"], sink.Calls[1]);
    }

    [Fact]
    public void WrongIntentDoesNotRecycle()
    {
        var sink = new RecordingRecycleBin();
        var coordinator = Coordinator(
            sink,
            new CountingAnimation(),
            _ => new RecycleBatch(RecycleIntent.QuantumCleanup, [@"C:\Users\Ada\a.txt"], true, [@"C:\Users\Ada\a.txt"]));

        var result = coordinator.Absorb(Request());

        Assert.True(result.Cancelled);
        Assert.Empty(sink.Calls);
    }

    private AbsorbCoordinator Coordinator(
        IRecycleBin sink,
        ISuctionAnimation animation,
        Func<IReadOnlyList<PathAssessment>, RecycleBatch?> confirm)
    {
        return new AbsorbCoordinator(
            new PathSafetyClassifier(),
            new RecycleBinGateway(),
            sink,
            _layout,
            animation,
            new DelegateConfirmation(confirm));
    }

    private static AbsorbRequest Request()
    {
        return new AbsorbRequest([@"C:\Users\Ada\a.txt", @"C:\Windows\Temp\b.tmp"], Cue());
    }

    private static SuctionCue Cue()
    {
        return new SuctionCue("a.txt", 10, 10, 80, 80);
    }

    private sealed class DelegateConfirmation : IAbsorbConfirmation
    {
        private readonly Func<IReadOnlyList<PathAssessment>, RecycleBatch?> _confirm;

        public DelegateConfirmation(Func<IReadOnlyList<PathAssessment>, RecycleBatch?> confirm)
        {
            _confirm = confirm;
        }

        public RecycleBatch? Confirm(IReadOnlyList<PathAssessment> assessments)
        {
            return _confirm(assessments);
        }
    }

    private sealed class CountingAnimation : ISuctionAnimation
    {
        public int Plays { get; private set; }

        public bool IsPlaying => false;

        public event EventHandler? Completed;

        public void Play(SuctionCue cue)
        {
            Plays++;
            Completed?.Invoke(this, EventArgs.Empty);
        }
    }
}

public class OverlayAndAssetTests
{
    [Fact]
    public void HitTestUsesTheEventHorizon()
    {
        Assert.True(OverlayHitTest.IsInsideEventHorizon(3, 4, 0, 0, 5));
        Assert.True(OverlayHitTest.IsInsideEventHorizon(0, 5, 0, 0, 5));
        Assert.False(OverlayHitTest.IsInsideEventHorizon(0, 5.1, 0, 0, 5));
    }

    [Fact]
    public void InteractiveRadiusCoversTheVisibleDisk()
    {
        var geometry = BlackHoleGeometry.Default;
        var center = geometry.Center;
        var disk = geometry.InteractiveRadius;
        Assert.True(OverlayHitTest.IsInsideEventHorizon(center + disk, center, center, center, disk));
        Assert.False(OverlayHitTest.IsInsideEventHorizon(center + disk + 1, center, center, center, disk));
        Assert.False(OverlayHitTest.IsInsideEventHorizon(center + disk, center, center, center, geometry.EventHorizonRadius));
    }

    [Fact]
    public void DiskUvIsUnchangedAtTimeZeroAndRotatesAQuarterTurn()
    {
        var still = LensUvWarp.RotateDiskUv(1f, 0.5f, 0f);
        Assert.Equal(1f, still.U, 5);
        Assert.Equal(0.5f, still.V, 5);

        var quarter = (float)(Math.PI / 2 / LensUvWarp.DiskSpinRadiansPerSecond);
        var spun = LensUvWarp.RotateDiskUv(1f, 0.5f, quarter);
        Assert.Equal(0.5f, spun.U, 4);
        Assert.Equal(1f, spun.V, 4);
    }

    [Fact]
    public void ClickThroughStaysOffWhileDraggingOrMenuIsOpen()
    {
        var controller = new ClickThroughController();

        Assert.True(controller.Update(pointerInsideHorizon: false, dragging: false, menuOpen: false));
        Assert.False(controller.Update(pointerInsideHorizon: true, dragging: false, menuOpen: false));
        Assert.False(controller.Update(pointerInsideHorizon: false, dragging: true, menuOpen: false));
        Assert.False(controller.Update(pointerInsideHorizon: false, dragging: false, menuOpen: true));
    }

    [Fact]
    public void MissingArtIsReportedWithoutThrowing()
    {
        var root = Path.Combine(Path.GetTempPath(), "dbh-assets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var missing = AssetCatalog.Missing(root);
            Assert.Equal(2, missing.Count);

            var hole = Path.Combine(root, "assets", "black-hole");
            Directory.CreateDirectory(hole);
            File.WriteAllBytes(Path.Combine(hole, "event-horizon.png"), [1, 2, 3]);
            Assert.DoesNotContain(AssetCatalog.Missing(root), slot => slot.Id == "black-hole");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}

public class PhysicalFileCatalogTests
{
    [Fact]
    public void EnumerateHonorsDepthCountAndSkipsLinks()
    {
        var parent = Path.Combine(Path.GetTempPath(), "dbh-files-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(parent, "root");
        var sub = Path.Combine(root, "sub");
        var outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(sub);
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(root, "a.txt"), "a");
        File.WriteAllText(Path.Combine(sub, "b.txt"), "b");
        File.WriteAllText(Path.Combine(outside, "c.txt"), "c");
        File.WriteAllText(Path.Combine(parent, "target.txt"), "t");

        var catalog = new PhysicalFileCatalog();
        try
        {
            var topOnly = Names(catalog, root, maxDepth: 0, maxCount: 20);
            Assert.Contains("a.txt", topOnly);
            Assert.DoesNotContain("b.txt", topOnly);

            var one = catalog.EnumerateFiles(root, 3, 1, CancellationToken.None).ToArray();
            Assert.Single(one);

            Directory.CreateSymbolicLink(Path.Combine(root, "link"), outside);
            File.CreateSymbolicLink(Path.Combine(root, "file-link.txt"), Path.Combine(parent, "target.txt"));

            var walked = Names(catalog, root, maxDepth: 4, maxCount: 20);
            Assert.Contains("a.txt", walked);
            Assert.Contains("b.txt", walked);
            Assert.DoesNotContain("c.txt", walked);
            Assert.DoesNotContain("file-link.txt", walked);
            Assert.DoesNotContain("target.txt", walked);
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

    private static HashSet<string> Names(PhysicalFileCatalog catalog, string root, int maxDepth, int maxCount)
    {
        return catalog.EnumerateFiles(root, maxDepth, maxCount, CancellationToken.None)
            .Select(file => Path.GetFileName(file.FullPath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
