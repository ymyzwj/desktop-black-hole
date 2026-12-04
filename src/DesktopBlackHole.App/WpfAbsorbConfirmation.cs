using System.Windows;
using DesktopBlackHole.Core.Absorb;
using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.App;

public sealed class WpfAbsorbConfirmation : IAbsorbConfirmation
{
    public RecycleBatch? Confirm(IReadOnlyList<PathAssessment> assessments)
    {
        var window = new AbsorbConfirmWindow(assessments);
        if (Application.Current?.MainWindow is { IsVisible: true } owner)
        {
            window.Owner = owner;
        }

        return window.ShowDialog() == true ? window.Decision : null;
    }
}
