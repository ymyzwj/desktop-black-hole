using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

/// <summary>
/// 量子清理面板的状态。界面只负责绑定和按钮，删除决策在这里和会话里。
/// </summary>
public sealed class CleanupPanelModel : INotifyPropertyChanged
{
    private readonly QuantumCleanupSession _session;
    private readonly ICleanupNarrator _narrator;
    private readonly IRecycleBin _sink;
    private readonly List<string> _lines = [];
    private string? _selectedDrive;
    private string _lastOutcomeMessage = string.Empty;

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
        AddLine(_narrator.Welcome);
        if (Drives.Count == 0)
        {
            AddLine("黑洞：没有找到可用的固定磁盘。");
        }
    }

    public IReadOnlyList<DriveChoice> Drives { get; }

    public ObservableCollection<CleanupRow> Rows { get; } = [];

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
        }
    }

    public CleanupReviewList? Review => _session.LastReview;

    public bool IsSystemDrive => Review?.IsSystemDrive == true;

    /// <summary>系统盘不提供“全选”，避免一次勾走整份列表。</summary>
    public bool CanChooseAllOrdinary => Review is { IsSystemDrive: false, Items.Count: > 0 };

    public string Transcript => string.Join("\n\n", _lines);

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

    public void Scan()
    {
        Rows.Clear();
        if (string.IsNullOrWhiteSpace(SelectedDrive))
        {
            AddLine("黑洞：先选一块盘。");
            NotifyReview();
            return;
        }

        try
        {
            var review = _session.Scan(SelectedDrive);
            foreach (var item in review.Items)
            {
                var chosen = !review.IsSystemDrive && item.Assessment.Risk == PathRisk.Ordinary;
                Rows.Add(new CleanupRow(item, chosen));
            }

            AddLine(_narrator.AfterScan(review));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or OperationCanceledException)
        {
            AddLine("黑洞：没能扫描。" + ex.Message);
        }

        NotifyReview();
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
            AddLine("黑洞：还没有勾选任何一项。");
            return RecycleOutcome.Refused(LastOutcomeMessage);
        }

        var outcome = _session.Commit(chosen, userConfirmed: true, _sink);
        LastOutcomeMessage = outcome.Message;
        AddLine("黑洞：" + outcome.Message);
        if (outcome.Blocked.Count > 0)
        {
            AddLine("黑洞：有 " + outcome.Blocked.Count + " 项被留下，没有动它们。");
        }

        if (outcome.Sent)
        {
            Scan();
        }

        return outcome;
    }

    private void NotifyReview()
    {
        OnPropertyChanged(nameof(Review));
        OnPropertyChanged(nameof(IsSystemDrive));
        OnPropertyChanged(nameof(CanChooseAllOrdinary));
    }

    private void AddLine(string line)
    {
        _lines.Add(line);
        while (_lines.Count > 12)
        {
            _lines.RemoveAt(0);
        }

        OnPropertyChanged(nameof(Transcript));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
