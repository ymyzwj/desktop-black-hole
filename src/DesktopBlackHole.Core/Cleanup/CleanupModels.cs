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

public sealed record DriveChoice(string Root, string Label, bool IsSystemDrive)
{
    /// <summary>界面显示用的盘符，去掉根目录末尾的反斜杠：C:\ → C:。</summary>
    public string DisplayRoot => Root.TrimEnd('\\');

    /// <summary>下拉框里的显示名，例如 C: · 系统盘。</summary>
    public string DisplayName => DisplayRoot + (IsSystemDrive ? " · 系统盘" : " · 数据盘");
}

/// <summary>对话里的说话人。状态行用于「正在回复 / 正在理解你的意思...」。</summary>
public enum CleanupSpeaker
{
    /// <summary>量子清理助手。</summary>
    Quantum = 0,

    /// <summary>用户。</summary>
    User = 1,

    /// <summary>临时的思考状态，扫描结束就移除。</summary>
    Status = 2,
}

/// <summary>
/// 量子清理面板的一条对话消息。只读记录，新增或移除交给界面模型的消息集合。
/// </summary>
public sealed record CleanupChatLine(CleanupSpeaker Speaker, string Text, string? StatusTitle = null)
{
    public string SpeakerLabel => Speaker switch
    {
        CleanupSpeaker.Quantum => "量子",
        CleanupSpeaker.User => "你",
        _ => string.IsNullOrWhiteSpace(StatusTitle) ? "正在回复" : StatusTitle,
    };

    public bool IsAssistant => Speaker == CleanupSpeaker.Quantum;

    public bool IsUser => Speaker == CleanupSpeaker.User;

    public bool IsStatus => Speaker == CleanupSpeaker.Status;
}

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

    public bool IsNeedsReview => Risk == PathRisk.NeedsReview;

    public string RiskLabel => IsNeedsReview ? "需审阅" : "可回收";

    public string FileName
    {
        get
        {
            var name = WindowsPath.FileName(FullPath);
            return string.IsNullOrEmpty(name) ? FullPath : name;
        }
    }

    public string SizeLabel => Candidate.SizeBytes is long bytes ? FormatBytes(bytes) : "大小未知";

    public string Display => RiskLabel + "  " + Category + (Candidate.SizeBytes is long bytes ? "  " + FormatBytes(bytes) : string.Empty)
        + "\n" + FullPath;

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

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        if (bytes < 1024)
        {
            return bytes + " B";
        }

        if (bytes < 1024L * 1024)
        {
            return (bytes / 1024.0).ToString("0.#") + " KB";
        }

        if (bytes < 1024L * 1024 * 1024)
        {
            return (bytes / 1024.0 / 1024.0).ToString("0.#") + " MB";
        }

        return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.##") + " GB";
    }
}
