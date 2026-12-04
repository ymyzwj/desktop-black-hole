namespace DesktopBlackHole.Core.Cleanup;

public sealed record CleanupAssistantContext(
    string? SelectedDrive,
    IReadOnlyList<DriveChoice> Drives,
    CleanupReviewList? LastReview,
    IReadOnlyList<CleanupRow> Rows,
    string SelectedCategory,
    IReadOnlyList<CleanupChatLine>? History = null);

/// <summary>
/// 助手回复与安全 UI 建议。刻意不提供任何删除/提交字段，确保 AI 绝无越权删除文件的入口。
/// </summary>
public sealed record CleanupAssistantReply(
    string Message,
    string? SwitchDriveRoot = null,
    bool TriggerScan = false,
    string? FilterCategory = null,
    bool ClearSelection = false);

public interface ICleanupAssistant
{
    string ModeLabel { get; }

    Task<CleanupAssistantReply> ReplyAsync(
        string userMessage,
        CleanupAssistantContext context,
        CancellationToken cancellationToken = default);
}
