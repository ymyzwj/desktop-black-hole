using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Absorb;

/// <summary>
/// 拖入或靠近黑洞后的确认。返回 null 表示取消。
/// 协调器会丢掉不在原始请求里的路径。
/// </summary>
public interface IAbsorbConfirmation
{
    RecycleBatch? Confirm(IReadOnlyList<PathAssessment> assessments);
}
