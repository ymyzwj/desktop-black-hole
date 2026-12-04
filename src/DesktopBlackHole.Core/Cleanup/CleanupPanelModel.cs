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
    public const string AllCategory = "全部";
    private const int MaxMessages = 60;

    private readonly QuantumCleanupSession _session;
    private readonly ICleanupNarrator _narrator;
    private readonly IRecycleBin _sink;
    private readonly ICleanupAssistant _assistant;
    private readonly HashSet<string> _narratedDrives = new(StringComparer.OrdinalIgnoreCase);
    private string? _selectedDrive;
    private string _selectedCategory = AllCategory;
    private string _lastOutcomeMessage = string.Empty;
    private bool _isBusy;
    private string _busyTitle = string.Empty;
    private string _busyDetail = string.Empty;
    private CleanupChatLine? _statusLine;

    public CleanupPanelModel(
        IDriveQuery drives,
        QuantumCleanupSession session,
        ICleanupNarrator narrator,
        IRecycleBin sink,
        ICleanupAssistant? assistant = null)
    {
        ArgumentNullException.ThrowIfNull(drives);
        _session = session;
        _narrator = narrator;
        _sink = sink;
        _assistant = assistant ?? new LocalCleanupAssistant();
        Drives = drives.GetFixedDrives();
        Categories.Add(AllCategory);
        // 系统盘不预选：打开面板时不选任何盘，由用户点选后再扫描。
        AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, _narrator.Welcome));
        if (Drives.Count == 0)
        {
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "没有找到可用的固定磁盘。"));
        }
    }

    public IReadOnlyList<DriveChoice> Drives { get; }

    public ObservableCollection<CleanupRow> Rows { get; } = [];

    /// <summary>按当前分类筛选后在列表里显示的行。</summary>
    public ObservableCollection<CleanupRow> VisibleRows { get; } = [];

    /// <summary>当前扫描结果中可用的分类筛选标签。</summary>
    public ObservableCollection<string> Categories { get; } = [];

    /// <summary>聊天面板绑定的结构化消息；Transcript 是它的可读拼接版。</summary>
    public ObservableCollection<CleanupChatLine> Messages { get; } = [];

    public string AssistantModeLabel => _assistant.ModeLabel;

    public void NotifyAssistantModeChanged()
    {
        OnPropertyChanged(nameof(AssistantModeLabel));
    }

    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? AllCategory : value;
            if (string.Equals(_selectedCategory, next, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _selectedCategory = next;
            RebuildVisibleRows();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowEmptyHint));
        }
    }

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

    public int ChosenCount => Rows.Count(row => row.IsChosen);

    public long ChosenSizeBytes => Rows.Where(row => row.IsChosen).Sum(row => row.Candidate.SizeBytes ?? 0);

    public long TotalSizeBytes => Rows.Sum(row => row.Candidate.SizeBytes ?? 0);

    public string SelectionSummary => ChosenCount == 0
        ? "未勾选任何文件"
        : $"已选 {ChosenCount} 项 · 可释放 {CleanupRow.FormatBytes(ChosenSizeBytes)}";

    public string CommitButtonText => ChosenCount == 0
        ? "确认送入回收站"
        : $"确认送入回收站 ({ChosenCount})";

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

    public string CandidateSummary => Review is null
        ? "尚未扫描"
        : $"共 {Review.Items.Count} 项 · {CleanupRow.FormatBytes(TotalSizeBytes)}";

    public bool ShowEmptyHint => VisibleRows.Count == 0;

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

    /// <summary>窗口用。先让“正在回复”画出来，再把磁盘扫描放到后台线程，避免卡住 UI。</summary>
    public async Task ScanAsync(CancellationToken cancellationToken = default)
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
            await ScanCoreAsync(cancellationToken);
        }
        finally
        {
            EndBusy();
        }
    }

    /// <summary>量子对话入口：接收用户自然语言，经本地助手或大模型给出解释与安全操作建议（绝不自动删除）。</summary>
    public async Task SendUserMessageAsync(string rawMessage, CancellationToken cancellationToken = default)
    {
        var text = (rawMessage ?? string.Empty).Trim();
        if (text.Length == 0 || IsBusy)
        {
            return;
        }

        AddMessage(new CleanupChatLine(CleanupSpeaker.User, text));
        var history = Messages
            .Where(m => m.Speaker is CleanupSpeaker.User or CleanupSpeaker.Quantum)
            .TakeLast(13)
            .SkipLast(1)
            .ToArray();
        BeginBusy();
        CleanupAssistantReply reply;
        try
        {
            await Task.Yield();
            var context = new CleanupAssistantContext(
                SelectedDrive,
                Drives,
                Review,
                Rows.ToArray(),
                SelectedCategory,
                history);
            reply = await _assistant.ReplyAsync(text, context, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            reply = new CleanupAssistantReply("刚才助手响应失败：" + ex.Message + "。你可以直接选盘扫描或稍后再试。");
        }
        finally
        {
            EndBusy();
        }

        if (!string.IsNullOrWhiteSpace(reply.Message))
        {
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, reply.Message));
        }

        if (reply.ClearSelection)
        {
            ClearChosen();
        }

        if (!string.IsNullOrWhiteSpace(reply.SwitchDriveRoot)
            && Drives.Any(d => string.Equals(d.Root, reply.SwitchDriveRoot, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedDrive = reply.SwitchDriveRoot;
        }

        if (reply.TriggerScan && !string.IsNullOrWhiteSpace(SelectedDrive))
        {
            await ScanAsync(cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(reply.FilterCategory))
        {
            var matched = Categories.FirstOrDefault(c =>
                string.Equals(c, reply.FilterCategory, StringComparison.OrdinalIgnoreCase))
                ?? Categories.FirstOrDefault(c =>
                    c.Contains(reply.FilterCategory, StringComparison.OrdinalIgnoreCase));
            SelectedCategory = matched ?? AllCategory;
        }
    }

    public void ChooseAllOrdinary()
    {
        if (!CanChooseAllOrdinary)
        {
            return;
        }

        foreach (var row in VisibleRows)
        {
            if (row.Risk == PathRisk.Ordinary && !IsManualReviewCategory(row.Category))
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
        var chosenBytes = ChosenSizeBytes;
        if (chosen.Length == 0)
        {
            LastOutcomeMessage = "还没有勾选任何一项";
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "还没有勾选任何一项。"));
            return RecycleOutcome.Refused(LastOutcomeMessage);
        }

        var outcome = _session.Commit(chosen, userConfirmed: true, _sink);
        LastOutcomeMessage = outcome.Sent
            ? $"{outcome.Message}（释放 {CleanupRow.FormatBytes(chosenBytes)}）"
            : outcome.Message;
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

    /// <summary>窗口用异步提交，把回收站调用和后续重扫放到后台，避免界面假死。</summary>
    public async Task<RecycleOutcome> CommitChosenAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return RecycleOutcome.Refused("正在处理中，请稍候");
        }

        var chosen = Rows.Where(row => row.IsChosen).Select(row => row.FullPath).ToArray();
        var chosenBytes = ChosenSizeBytes;
        if (chosen.Length == 0)
        {
            LastOutcomeMessage = "还没有勾选任何一项";
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "还没有勾选任何一项。"));
            return RecycleOutcome.Refused(LastOutcomeMessage);
        }

        BeginBusy();
        try
        {
            await Task.Yield();
            var outcome = await Task.Run(() => _session.Commit(chosen, userConfirmed: true, _sink), cancellationToken);
            LastOutcomeMessage = outcome.Sent
                ? $"{outcome.Message}（释放 {CleanupRow.FormatBytes(chosenBytes)}）"
                : outcome.Message;
            AddMessage(new CleanupChatLine(
                CleanupSpeaker.Quantum,
                outcome.Sent
                    ? $"{_narrator.AfterCommit(outcome)} 本次释放约 {CleanupRow.FormatBytes(chosenBytes)}。"
                    : _narrator.AfterCommit(outcome)));
            if (outcome.Blocked.Count > 0)
            {
                AddMessage(new CleanupChatLine(
                    CleanupSpeaker.Quantum,
                    "有 " + outcome.Blocked.Count + " 项被留下，没有动它们。"));
            }

            if (outcome.Sent)
            {
                await ScanCoreAsync(cancellationToken);
            }

            return outcome;
        }
        finally
        {
            EndBusy();
        }
    }

    private void ScanCore()
    {
        ClearRows();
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
            PopulateReview(review);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or OperationCanceledException)
        {
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "没能扫描。" + ex.Message));
        }

        NotifyReview();
    }

    private async Task ScanCoreAsync(CancellationToken cancellationToken)
    {
        ClearRows();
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
            var review = await Task.Run(() => _session.Scan(driveRoot, cancellationToken), cancellationToken);
            PopulateReview(review);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or OperationCanceledException)
        {
            AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, "没能扫描。" + ex.Message));
        }

        NotifyReview();
    }

    private void ClearRows()
    {
        foreach (var row in Rows)
        {
            row.PropertyChanged -= OnRowPropertyChanged;
        }

        Rows.Clear();
        VisibleRows.Clear();
        Categories.Clear();
        Categories.Add(AllCategory);
        _selectedCategory = AllCategory;
        OnPropertyChanged(nameof(SelectedCategory));
    }

    private void PopulateReview(CleanupReviewList review)
    {
        var seenCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { AllCategory };
        foreach (var item in review.Items)
        {
            // 系统盘永不预选；数据盘仅预选临时/缓存普通项，大文件与下载安装包必须由用户手动勾选。
            var chosen = !review.IsSystemDrive
                && item.Assessment.Risk == PathRisk.Ordinary
                && !IsManualReviewCategory(item.Category);
            var row = new CleanupRow(item, chosen);
            row.PropertyChanged += OnRowPropertyChanged;
            Rows.Add(row);
            if (seenCategories.Add(item.Category))
            {
                Categories.Add(item.Category);
            }
        }

        RebuildVisibleRows();
        AddMessage(new CleanupChatLine(CleanupSpeaker.Quantum, _narrator.AfterScan(review)));
    }

    private void RebuildVisibleRows()
    {
        VisibleRows.Clear();
        foreach (var row in Rows)
        {
            if (string.Equals(_selectedCategory, AllCategory, StringComparison.OrdinalIgnoreCase)
                || string.Equals(row.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase))
            {
                VisibleRows.Add(row);
            }
        }
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CleanupRow.IsChosen))
        {
            NotifySelection();
        }
    }

    private static bool IsManualReviewCategory(string category)
    {
        return category.StartsWith("大文件", StringComparison.OrdinalIgnoreCase)
            || category.StartsWith("下载", StringComparison.OrdinalIgnoreCase);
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
        OnPropertyChanged(nameof(TotalSizeBytes));
        OnPropertyChanged(nameof(ShowEmptyHint));
        NotifySelection();
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(ChosenCount));
        OnPropertyChanged(nameof(ChosenSizeBytes));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(CommitButtonText));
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
