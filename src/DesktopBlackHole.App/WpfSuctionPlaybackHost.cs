using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using DesktopBlackHole.Core.Absorb;

namespace DesktopBlackHole.App;

/// <summary>
/// 在叠加层里播放真实文件图标的螺旋拉丝（潮汐面条化）+ 金色火花尾迹 + 吞噬冲击波光环吸入动画。
/// 只改变画面，不移动或删除任何文件。
/// </summary>
public sealed class WpfSuctionPlaybackHost : ISuctionPlaybackHost
{
    private const double IconBaseSize = 40;
    private const int SparkCount = 12;
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;

    private Canvas? _canvas;
    private Grid? _iconCard;
    private Image? _fileIcon;
    private Ellipse? _fallbackOrb;
    private ScaleTransform? _stretchTransform;
    private RotateTransform? _rotateTransform;
    private TextBlock? _label;
    private Ellipse? _shockwave;
    private readonly List<Ellipse> _sparks = [];

    public void Attach(Canvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        _canvas = canvas;

        if (_shockwave is null)
        {
            _shockwave = new Ellipse
            {
                Width = 10,
                Height = 10,
                Stroke = new SolidColorBrush(Color.FromRgb(255, 224, 150)),
                StrokeThickness = 2.5,
                Fill = Brushes.Transparent,
                IsHitTestVisible = false,
            };
            canvas.Children.Add(_shockwave);
        }

        if (_sparks.Count == 0)
        {
            for (var i = 0; i < SparkCount; i++)
            {
                var spark = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = CreateSparkBrush(),
                    IsHitTestVisible = false,
                };
                _sparks.Add(spark);
                canvas.Children.Add(spark);
            }
        }

        if (_iconCard is null)
        {
            _fallbackOrb = CreateOrb();
            _fileIcon = new Image
            {
                Width = IconBaseSize,
                Height = IconBaseSize,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false,
            };
            _stretchTransform = new ScaleTransform(1, 1);
            _rotateTransform = new RotateTransform(0);
            var group = new TransformGroup();
            group.Children.Add(_stretchTransform);
            group.Children.Add(_rotateTransform);

            _iconCard = new Grid
            {
                Width = IconBaseSize + 14,
                Height = IconBaseSize + 14,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = group,
                IsHitTestVisible = false,
            };
            _iconCard.Children.Add(_fallbackOrb);
            _iconCard.Children.Add(_fileIcon);
            canvas.Children.Add(_iconCard);
        }

        if (_label is null)
        {
            _label = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(255, 224, 168)),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                IsHitTestVisible = false,
            };
            canvas.Children.Add(_label);
        }

        Hide();
    }

    public bool TryAnimate(SuctionCue cue, TimeSpan duration, Action<double> tick, Action completed)
    {
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentNullException.ThrowIfNull(tick);
        ArgumentNullException.ThrowIfNull(completed);
        if (_canvas is null || _iconCard is null || _label is null || duration <= TimeSpan.Zero)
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

        // 稍微拉长动画到至少 580ms，让真实文件图标的螺旋拉丝和吞噬光环看得更清楚。
        var effectiveDuration = duration < TimeSpan.FromMilliseconds(580)
            ? TimeSpan.FromMilliseconds(580)
            : duration;

        if (_fileIcon is not null)
        {
            var iconSource = TryExtractShellIcon(cue.Label);
            _fileIcon.Source = iconSource;
            _fileIcon.Visibility = iconSource is not null ? Visibility.Visible : Visibility.Collapsed;
        }

        _label.Text = FileName(cue.Label);
        Show();
        RenderFrame(cue, 0);
        tick(0);

        var clock = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            var t = Math.Min(clock.Elapsed / effectiveDuration, 1.0);
            RenderFrame(cue, t);
            tick(t);
            if (t >= 1.0 && handler is not null)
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

    private void RenderFrame(SuctionCue cue, double t)
    {
        if (_iconCard is null || _label is null || _stretchTransform is null || _rotateTransform is null)
        {
            return;
        }

        // 前 84% 是文件图标螺旋加速拉丝吸入，最后 16% 留给视界吞噬冲击波光环收尾。
        var spiralT = Math.Min(t / 0.84, 1.0);
        var pose = SpiralSuctionPath.Evaluate(cue, spiralT);
        var nextPose = SpiralSuctionPath.Evaluate(cue, Math.Min(spiralT + 0.02, 1.0));
        var tangentAngle = Math.Atan2(nextPose.Y - pose.Y, nextPose.X - pose.X) * 180.0 / Math.PI;

        // 潮汐面条化：靠近黑洞中心时沿轨迹方向拉长、垂直方向压扁，最后坍缩消失。
        var spaghettify = Math.Sin(spiralT * Math.PI);
        var collapse = 1.0 - Math.Pow(spiralT, 3.2);
        var scaleX = Math.Max(0.04, (0.95 + spaghettify * 1.35) * Math.Max(0.18, collapse));
        var scaleY = Math.Max(0.03, (0.95 - spaghettify * 0.62) * Math.Max(0.10, collapse));

        _stretchTransform.ScaleX = scaleX;
        _stretchTransform.ScaleY = scaleY;
        _rotateTransform.Angle = tangentAngle;
        _iconCard.Opacity = spiralT >= 0.99 ? 0 : Math.Clamp(1.0 - Math.Pow(spiralT, 4.0), 0, 1);

        Canvas.SetLeft(_iconCard, pose.X - _iconCard.Width / 2);
        Canvas.SetTop(_iconCard, pose.Y - _iconCard.Height / 2);

        _label.Opacity = Math.Clamp(1.0 - spiralT * 1.45, 0, 1);
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_label, pose.X - _label.DesiredSize.Width / 2);
        Canvas.SetTop(_label, pose.Y + 24);

        // 尾随螺旋轨道的金色等离子体火花粒子
        for (var i = 0; i < _sparks.Count; i++)
        {
            var spark = _sparks[i];
            var lag = (i + 1) * 0.042;
            var st = Math.Clamp((t - lag * 0.55) / 0.88, 0.0, 1.0);
            if (t < lag * 0.45 || st >= 0.99)
            {
                spark.Opacity = 0;
                continue;
            }

            var sp = SpiralSuctionPath.Evaluate(cue, st);
            var jitterAngle = i * 2.1 + t * 9.0;
            var jitterRadius = (1.0 - st) * (4.0 + (i % 3) * 3.5);
            var sx = sp.X + Math.Cos(jitterAngle) * jitterRadius;
            var sy = sp.Y + Math.Sin(jitterAngle) * jitterRadius;
            var size = (4.0 + (SparkCount - i) * 0.45) * (1.0 - st * 0.65);
            spark.Width = size;
            spark.Height = size;
            spark.Opacity = Math.Clamp((1.0 - st) * 0.95, 0, 1);
            Canvas.SetLeft(spark, sx - size / 2);
            Canvas.SetTop(spark, sy - size / 2);
        }

        // 吞噬瞬间在黑洞中心绽放一圈金色能量冲击波
        if (_shockwave is not null)
        {
            if (t < 0.68)
            {
                _shockwave.Opacity = 0;
            }
            else
            {
                var wt = Math.Clamp((t - 0.68) / 0.32, 0.0, 1.0);
                var eased = 1.0 - Math.Pow(1.0 - wt, 2.4);
                var radius = 16.0 + eased * 66.0;
                _shockwave.Width = radius * 2;
                _shockwave.Height = radius * 2;
                _shockwave.StrokeThickness = Math.Max(0.8, 3.2 * (1.0 - wt));
                _shockwave.Opacity = Math.Clamp((1.0 - wt) * 0.9, 0, 1);
                Canvas.SetLeft(_shockwave, cue.HoleCenterX - radius);
                Canvas.SetTop(_shockwave, cue.HoleCenterY - radius);
            }
        }
    }

    private void Show()
    {
        if (_iconCard is not null)
        {
            _iconCard.Visibility = Visibility.Visible;
        }

        if (_label is not null)
        {
            _label.Visibility = Visibility.Visible;
        }

        if (_shockwave is not null)
        {
            _shockwave.Visibility = Visibility.Visible;
        }

        foreach (var spark in _sparks)
        {
            spark.Visibility = Visibility.Visible;
        }
    }

    private void Hide()
    {
        if (_iconCard is not null)
        {
            _iconCard.Visibility = Visibility.Collapsed;
        }

        if (_label is not null)
        {
            _label.Visibility = Visibility.Collapsed;
        }

        if (_shockwave is not null)
        {
            _shockwave.Visibility = Visibility.Collapsed;
        }

        foreach (var spark in _sparks)
        {
            spark.Visibility = Visibility.Collapsed;
        }
    }

    private static BitmapSource? TryExtractShellIcon(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var info = new ShFileInfo();
            var result = SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight((int)IconBaseSize, (int)IconBaseSize));
                source.Freeze();
                return source;
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Ellipse CreateOrb()
    {
        var fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(200, 255, 240, 200), 0),
                new GradientStop(Color.FromArgb(145, 255, 140, 42), 0.55),
                new GradientStop(Color.FromArgb(0, 255, 100, 0), 1),
            },
        };
        return new Ellipse
        {
            Width = IconBaseSize + 14,
            Height = IconBaseSize + 14,
            Fill = fill,
            IsHitTestVisible = false,
        };
    }

    private static Brush CreateSparkBrush()
    {
        var fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromRgb(255, 248, 224), 0),
                new GradientStop(Color.FromRgb(255, 162, 54), 0.55),
                new GradientStop(Color.FromArgb(0, 255, 96, 0), 1),
            },
        };
        fill.Freeze();
        return fill;
    }

    private static string FileName(string label)
    {
        var slash = Math.Max(label.LastIndexOf('\\'), label.LastIndexOf('/'));
        return slash >= 0 ? label[(slash + 1)..] : label;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath,
        uint dwFileAttributes,
        ref ShFileInfo psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
