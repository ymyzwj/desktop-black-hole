using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DesktopBlackHole.Core.Absorb;

namespace DesktopBlackHole.App;

/// <summary>
/// 在叠加层里播放螺旋吸入。有 Dispatcher 时会泵一轮短动画，再让协调器弹出确认框。
/// 只改变画面，不移动文件。
/// </summary>
public sealed class WpfSuctionPlaybackHost : ISuctionPlaybackHost
{
    private const double OrbSize = 28;

    private Canvas? _canvas;
    private Ellipse? _orb;
    private TextBlock? _label;

    public void Attach(Canvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        _canvas = canvas;
        _orb ??= CreateOrb();
        _label ??= new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(255, 208, 150)),
            FontSize = 12,
            IsHitTestVisible = false,
        };
        if (!canvas.Children.Contains(_orb))
        {
            canvas.Children.Add(_orb);
        }

        if (!canvas.Children.Contains(_label))
        {
            canvas.Children.Add(_label);
        }

        Hide();
    }

    public bool TryAnimate(SuctionCue cue, TimeSpan duration, Action<double> tick, Action completed)
    {
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentNullException.ThrowIfNull(tick);
        ArgumentNullException.ThrowIfNull(completed);
        if (_canvas is null || _orb is null || _label is null || duration <= TimeSpan.Zero)
        {
            return false;
        }

        var dispatcher = _canvas.Dispatcher;
        if (dispatcher.HasShutdownStarted)
        {
            return false;
        }

        if (!dispatcher.CheckAccess())
        {
            return dispatcher.Invoke(() => TryAnimate(cue, duration, tick, completed));
        }

        _label.Text = FileName(cue.Label);
        Show();
        Place(SpiralSuctionPath.Evaluate(cue, 0));
        tick(0);

        var clock = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            var t = Math.Min(clock.Elapsed / duration, 1);
            Place(SpiralSuctionPath.Evaluate(cue, t));
            tick(t);
            if (t >= 1 && handler is not null)
            {
                CompositionTarget.Rendering -= handler;
                Hide();
                completed();
                frame.Continue = false;
            }
        };
        CompositionTarget.Rendering += handler;
        Dispatcher.PushFrame(frame);
        return true;
    }

    private void Place(SpiralSuctionPath.Pose pose)
    {
        if (_orb is null || _label is null)
        {
            return;
        }

        var size = OrbSize * pose.Scale;
        _orb.Width = size;
        _orb.Height = size;
        Canvas.SetLeft(_orb, pose.X - size / 2);
        Canvas.SetTop(_orb, pose.Y - size / 2);
        _label.Opacity = Math.Max(0, pose.Scale);
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_label, pose.X - _label.DesiredSize.Width / 2);
        Canvas.SetTop(_label, pose.Y + size / 2 + 2);
    }

    private void Show()
    {
        if (_orb is not null)
        {
            _orb.Visibility = Visibility.Visible;
        }

        if (_label is not null)
        {
            _label.Visibility = Visibility.Visible;
        }
    }

    private void Hide()
    {
        if (_orb is not null)
        {
            _orb.Visibility = Visibility.Collapsed;
        }

        if (_label is not null)
        {
            _label.Visibility = Visibility.Collapsed;
        }
    }

    private static Ellipse CreateOrb()
    {
        var fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromRgb(255, 244, 220), 0),
                new GradientStop(Color.FromRgb(255, 138, 40), 0.45),
                new GradientStop(Color.FromArgb(0, 255, 106, 0), 1),
            },
        };
        return new Ellipse
        {
            Width = OrbSize,
            Height = OrbSize,
            Fill = fill,
            IsHitTestVisible = false,
        };
    }

    private static string FileName(string label)
    {
        var slash = Math.Max(label.LastIndexOf('\\'), label.LastIndexOf('/'));
        return slash >= 0 ? label[(slash + 1)..] : label;
    }
}
