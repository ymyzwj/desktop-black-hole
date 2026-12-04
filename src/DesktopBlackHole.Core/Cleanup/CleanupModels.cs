using System.ComponentModel;
using System.Runtime.CompilerServices;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Cleanup;

public sealed record CleanupScanRequest(string DriveRoot, ISystemLayout Layout);

public sealed record CleanupCandidate(
    string FullPath,
    long? SizeBytes,
    string Category,
    PathAssessment Assessment);

public sealed record CleanupReviewList(
    string DriveRoot,
    bool IsSystemDrive,
    bool RequiresExplicitReview,
    IReadOnlyList<CleanupCandidate> Items);

public sealed record DriveChoice(string Root, string Label, bool IsSystemDrive);

/// <summary>量子清理列表中的一行。勾选状态只存在于界面模型，确认时才变成审阅列表。</summary>
public sealed class CleanupRow : INotifyPropertyChanged
{
    private bool _isChosen;

    public CleanupRow(CleanupCandidate candidate, bool chosen)
    {
        Candidate = candidate;
        _isChosen = chosen;
    }

    public CleanupCandidate Candidate { get; }

    public string FullPath => Candidate.FullPath;

    public string Category => Candidate.Category;

    public PathRisk Risk => Candidate.Assessment.Risk;

    public string Display
    {
        get
        {
            var risk = Risk == PathRisk.NeedsReview ? "需审阅" : "可回收";
            var size = Candidate.SizeBytes is long bytes ? "  " + FormatSize(bytes) : string.Empty;
            return risk + "  " + Category + size + "\n" + FullPath;
        }
    }

    public bool IsChosen
    {
        get => _isChosen;
        set
        {
            if (_isChosen == value)
            {
                return;
            }

            _isChosen = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes + " B";
        }

        if (bytes < 1024 * 1024)
        {
            return (bytes / 1024.0).ToString("0.#") + " KB";
        }

        return (bytes / 1024.0 / 1024.0).ToString("0.#") + " MB";
    }
}
