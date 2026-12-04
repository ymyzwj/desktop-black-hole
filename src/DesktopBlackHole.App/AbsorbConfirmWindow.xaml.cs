using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;

namespace DesktopBlackHole.App;

public partial class AbsorbConfirmWindow : Window
{
    private readonly List<CheckBox> _boxes = [];

    public AbsorbConfirmWindow(IReadOnlyList<PathAssessment> assessments)
    {
        InitializeComponent();
        BuildRows(assessments);
    }

    public RecycleBatch? Decision { get; private set; }

    private void BuildRows(IReadOnlyList<PathAssessment> assessments)
    {
        var sendable = 0;
        foreach (var assessment in assessments)
        {
            if (assessment.Risk == PathRisk.Forbidden)
            {
                Rows.Children.Add(new TextBlock
                {
                    Text = "已拒绝  " + assessment.Reason + "\n" + assessment.FullPath,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(255, 120, 96)),
                    Margin = new Thickness(0, 4, 0, 4),
                });
                continue;
            }

            sendable++;
            var box = new CheckBox
            {
                Content = new TextBlock
                {
                    Text = (assessment.Risk == PathRisk.NeedsReview ? "需审阅  " : "可回收  ")
                        + assessment.Reason + "\n" + assessment.FullPath,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 360,
                },
                Tag = assessment,
                IsChecked = assessment.Risk == PathRisk.Ordinary,
                Foreground = new SolidColorBrush(Color.FromRgb(244, 230, 212)),
                Margin = new Thickness(0, 4, 0, 4),
            };
            _boxes.Add(box);
            Rows.Children.Add(box);
        }

        Hint.Text = sendable == 0
            ? "这些路径都不能送入回收站。"
            : "确认后才会送入回收站。需要审阅的项目默认不勾选。";
        ConfirmButton.IsEnabled = sendable > 0;
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        var paths = new List<string>();
        var approved = new List<string>();
        foreach (var box in _boxes)
        {
            if (box.IsChecked != true || box.Tag is not PathAssessment assessment)
            {
                continue;
            }

            paths.Add(assessment.FullPath);
            if (assessment.Risk == PathRisk.NeedsReview)
            {
                approved.Add(assessment.FullPath);
            }
        }

        if (paths.Count == 0)
        {
            Hint.Text = "还没有勾选任何一项。";
            return;
        }

        Decision = RecycleBatch.ForAbsorb(paths, approved);
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    private void DragWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
