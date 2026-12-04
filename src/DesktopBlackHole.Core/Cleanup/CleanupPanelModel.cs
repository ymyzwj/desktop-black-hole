using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 量子清理面板的状态。界面只负责绑定和按钮，删除决策在这里和会话里。
/// 对话记录同时保留成可读的 Transcript 和供列表绑定的结构化消息。
/// </summary>
public sealed class CleanupPanelModel : INotifyPropertyChanged
{
    private const int MaxMessages = 40;

    private readonly QuantumCleanupSession _session;
    private readonly ICleanupNarrator _narrator;
    private readonly IRecycleBin _sink;
    private readonly HashSet<string> _narratedDrives = new(StringComparer.OrdinalIgnoreCase);
    private string? _selectedDrive;
    private string _lastOutcomeMessage = string.Empty;
    private bool _isBusy;
    private string _busyTitle = string.Empty;
    private string _busyDetail = string.Empty;
    private CleanupChatLine? _statusLine;

    public CleanupPanelModel(
        IDriveQuery drives,
        QuantumCleanupSession session,
        ICleanupNarrator narrator,
        IRecycleBin sink)
    {
        ArgumentNullException.ThrowIfNull(drives);
        _session = session;
        _narrator = narrator;
        _sink = sink;
        Drives = drives.GetFixedDrives();
        _selectedDrive = Drives.FirstOrDefault(drive => drive.IsSystemDrive)?.Root
            ?? Drives.FirstOrDefault()?.Root;
        AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, _narrator.Welcome));
        if (Drives.Count == 0)
        {
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "没有找到可用的固定磁盘。"));
        }
    }

    public IReadOnlyList<DriveChoice> Drives { get; }

    public ObservableCollection<CleanupRow> Rows { get; } = [];

    /// <summary>聊天面板绑定的结构化消息；Transcript 是它的可读拼接版。</summary>
    public ObservableCollection<CleanupChatLine> Messages { get; } = [];

    public string? SelectedDrive
    {
        get => _selectedDrive;
        set
        {
            if (string.Equals(_selectedDrive, value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _selectedDrive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedDriveDescription));
            OnPropertyChanged(nameof(CanScan));
            OnPropertyChanged(nameof(CanChooseAllOrdinary));
            OnPropertyChanged(nameof(CanCommit));
        }
    }

    /// <summary>例如 C:（系统盘）或 D:（数据盘），只用于显示。</summary>
    public string SelectedDriveDescription
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SelectedDrive))
            {
                return "还没有选择磁盘";
            }

            var drive = Drives.FirstOrDefault(item =>
                string.Equals(item.Root, SelectedDrive, StringComparison.OrdinalIgnoreCase));
            var kind = drive?.IsSystemDrive == true ? "（系统盘）" : "（数据盘）";
            return SelectedDrive.TrimEnd('\\') + kind;
        }
    }

    public CleanupReviewList? Review => _session.LastReview;

    public bool IsSystemDrive => Review?.IsSystemDrive == true;

    /// <summary>系统盘不提供“全选”，避免一次勾走整份列表。</summary>
    public bool CanChooseAllOrdinary => !_isBusy
        && Review is { IsSystemDrive: false, Items.Count: > 0 }
        && string.Equals(_selectedDrive, Review.DriveRoot, StringComparison.OrdinalIgnoreCase);

    public bool IsBusy => _isBusy;

    public bool IsNotBusy => !_isBusy;

    public bool CanScan => !_isBusy && !string.IsNullOrWhiteSpace(SelectedDrive);

    /// <summary>扫描期间先别确认；换盘后也要先重新扫描，避免把上一块盘的旧清单送出去。</summary>
    public bool CanCommit => !_isBusy
        && Rows.Count > 0
        && string.Equals(_selectedDrive, Review?.DriveRoot, StringComparison.OrdinalIgnoreCase);

    public string BusyTitle
    {
        get => _busyTitle;
        private set
        {
            if (_busyTitle == value)
            {
                return;
            }

            _busyTitle = value;
            OnPropertyChanged();
        }
    }

    public string BusyDetail
    {
        get => _busyDetail;
        private set
        {
            if (_busyDetail == value)
            {
                return;
            }

            _busyDetail = value;
            OnPropertyChanged();
        }
    }

    public string CandidateSummary => Review is null ? "尚未扫描" : "共 " + Review.Items.Count + " 项";

    public bool ShowEmptyHint => Rows.Count == 0;

    public string Transcript => string.Join("\n\n", Messages.Select(FormatTranscriptLine));

    public string LastOutcomeMessage
    {
        get => _lastOutcomeMessage;
        private set
        {
            _lastOutcomeMessage = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>同步扫描，单元测试和旧调用方直接可用，不依赖 Dispatcher。</summary>
    public void Scan()
    {
        EnsureDriveSelectedMessage();
        BeginBusy();
        try
        {
            ScanCore();
        }
        finally
        {
            EndBusy();
        }
    }

    /// <summary>窗口用。先让“正在回复”画出来，再走与 <see cref="Scan"/> 相同的核心流程。</summary>
    public async Task ScanAsync()
    {
        if (IsBusy)
        {
            return;
        }

        EnsureDriveSelectedMessage();
        BeginBusy();
        try
        {
            await Task.Yield();
            ScanCore();
        }
        finally
        {
            EndBusy();
        }
    }

    public void ChooseAllOrdinary()
    {
        if (!CanChooseAllOrdinary)
        {
            return;
        }

        foreach (var row in Rows)
        {
            if (row.Risk == PathRisk.Ordinary)
            {
                row.IsChosen = true;
            }
        }
    }

    public void ClearChosen()
    {
        foreach (var row in Rows)
        {
            row.IsChosen = false;
        }
    }

    public RecycleOutcome CommitChosen()
    {
        var chosen = Rows.Where(row => row.IsChosen).Select(row => row.FullPath).ToArray();
        if (chosen.Length == 0)
        {
            LastOutcomeMessage = "还没有勾选任何一项";
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "还没有勾选任何一项。"));
            return RecycleOutcome.Refused(LastOutcomeMessage);
        }

        var outcome = _session.Commit(chosen, userConfirmed: true, _sink);
        LastOutcomeMessage = outcome.Message;
        AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, _narrator.AfterCommit(outcome)));
        if (outcome.Blocked.Count > 0)
        {
            AddMessage(new CleanupChatLine(
                CleanupSpeaker.Quantum,
                "有 " + outcome.Blocked.Count + " 项被留下，没有动它们。"));
        }

        if (outcome.Sent)
        {
            Scan();
        }

        return outcome;
    }

    private void ScanCore()
    {
        Rows.Clear();
        var driveRoot = SelectedDrive;
        if (string.IsNullOrWhiteSpace(driveRoot))
        {
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "先选一块盘。"));
            NotifyReview();
            return;
        }

        AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, _narrator.Scanning(driveRoot)));

        try
        {
            var review = _session.Scan(driveRoot);
            foreach (var item in review.Items)
            {
                var chosen = !review.IsSystemDrive && item.Assessment.Risk == PathRisk.Ordinary;
                Rows.Add(new CleanupRow(item, chosen));
            }

            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, _narrator.AfterScan(review)));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or OperationCanceledException)
        {
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "没能扫描。" + ex.Message));
        }

        NotifyReview();
    }

    /// <summary>每次换盘或第一次扫描时补一条用户选择气泡；同一块盘不重复加。</summary>
    private void EnsureDriveSelectedMessage()
    {
        if (string.IsNullOrWhiteSpace(SelectedDrive))
        {
            return;
        }

        var key = SelectedDrive.TrimEnd('\\');
        if (!_narratedDrives.Add(key))
        {
            return;
        }

        var drive = Drives.FirstOrDefault(item =>
            string.Equals(item.Root, SelectedDrive, StringComparison.OrdinalIgnoreCase));
        AddMessage(new CleanupChatLine(
            CleanupSpeaker.User,
            _narrator.DriveSelected(SelectedDrive, drive?.IsSystemDrive == true)));
    }

    private void BeginBusy()
    {
        if (_isBusy)
        {
            return;
        }

        _isBusy = true;
        BusyTitle = _narrator.ThinkingTitle;
        BusyDetail = _narrator.ThinkingDetail;
        _statusLine = new CleanupChatLine(CleanupSpeaker.Status, BusyDetail, BusyTitle);
        AddMessage(_statusLine);
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsNotBusy));
        OnPropertyChanged(nameof(CanScan));
        OnPropertyChanged(nameof(CanChooseAllOrdinary));
        OnPropertyChanged(nameof(CanCommit));
    }

    private void EndBusy()
    {
        if (_statusLine is not null)
        {
            Messages.Remove(_statusLine);
            _statusLine = null;
            OnPropertyChanged(nameof(Transcript));
        }

        _isBusy = false;
        BusyTitle = string.Empty;
        BusyDetail = string.Empty;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsNotBusy));
        OnPropertyChanged(nameof(CanScan));
        OnPropertyChanged(nameof(CanChooseAllOrdinary));
        OnPropertyChanged(nameof(CanCommit));
    }

    private void NotifyReview()
    {
        OnPropertyChanged(nameof(Review));
        OnPropertyChanged(nameof(IsSystemDrive));
        OnPropertyChanged(nameof(CanChooseAllOrdinary));
        OnPropertyChanged(nameof(CanCommit));
        OnPropertyChanged(nameof(CandidateSummary));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    private void AddMessage(CleanupChatLine message)
    {
        Messages.Add(message);
        while (Messages.Count > MaxMessages)
        {
            Messages.RemoveAt(0);
        }

        OnPropertyChanged(nameof(Transcript));
    }

    private static string FormatTranscriptLine(CleanupChatLine line)
    {
        return line.Speaker switch
        {
            CleanupSpeaker.User => "你：" + line.Text,
            CleanupSpeaker.Status => line.SpeakerLabel + "：" + line.Text,
            _ => "量子：" + line.Text,
        };
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
