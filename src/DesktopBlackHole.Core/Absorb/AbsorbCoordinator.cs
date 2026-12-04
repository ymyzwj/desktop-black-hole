using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.Core.Absorb;

/// <summary>
/// 吸入流程：播放动画（仅视觉）、向用户确认、再经回收站网关送出。
/// 用户取消时不会调用回收站。
/// </summary>
public sealed class AbsorbCoordinator
{
    private readonly PathSafetyClassifier _classifier;
    private readonly RecycleBinGateway _gateway;
    private readonly IRecycleBin _sink;
    private readonly ISystemLayout _layout;
    private readonly ISuctionAnimation _animation;
    private readonly IAbsorbConfirmation _confirmation;

    public AbsorbCoordinator(
        PathSafetyClassifier classifier,
        RecycleBinGateway gateway,
        IRecycleBin sink,
        ISystemLayout layout,
        ISuctionAnimation animation,
        IAbsorbConfirmation confirmation)
    {
        _classifier = classifier;
        _gateway = gateway;
        _sink = sink;
        _layout = layout;
        _animation = animation;
        _confirmation = confirmation;
    }

    public AbsorbResult Absorb(AbsorbRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Paths.Count == 0)
        {
            return AbsorbResult.NothingToDo();
        }

        if (request.Cue is not null)
        {
            _animation.Play(request.Cue);
        }

        var assessments = request.Paths.Select(path => _classifier.Classify(path, _layout)).ToArray();
        var decision = _confirmation.Confirm(assessments);
        if (decision is null || !decision.UserConfirmed || decision.Intent != RecycleIntent.AbsorbDroppedFiles)
        {
            return AbsorbResult.CancelledByUser();
        }

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assessment in assessments)
        {
            if (assessment.FullPath.Length > 0)
            {
                allowed.Add(assessment.FullPath);
            }
        }

        var paths = FilterToRequest(decision.Paths, allowed);
        var approved = FilterToRequest(decision.ExplicitlyApprovedPaths, allowed);
        var batch = new RecycleBatch(RecycleIntent.AbsorbDroppedFiles, paths, true, approved);
        var outcome = _gateway.Execute(batch, _sink, _layout);
        return new AbsorbResult(outcome.Sent, false, outcome);
    }

    private static List<string> FilterToRequest(IReadOnlyList<string> paths, HashSet<string> allowed)
    {
        var kept = new List<string>();
        foreach (var raw in paths)
        {
            if (WindowsPath.TryNormalize(raw, out var full, out _) && allowed.Contains(full))
            {
                kept.Add(full);
            }
        }

        return kept;
    }
}
