namespace DesktopBlackHole.Core.Safety;

/// <summary>单条路径的安全判定。FullPath 已规范化；判定失败时保留调用方原文。</summary>
public sealed record PathAssessment(
    string FullPath,
    PathRisk Risk,
    string Reason,
    bool IsOnSystemDrive);
