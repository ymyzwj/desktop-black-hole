using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopBlackHole.Core.Absorb;
using DesktopBlackHole.Core.Cleanup;
using DesktopBlackHole.Core.Lens;
using DesktopBlackHole.Core.Overlay;
using DesktopBlackHole.Windows;

namespace DesktopBlackHole.App;

/// <summary>
/// 透明置顶叠加层。事件视界外返回 HTTRANSPARENT，点击落到桌面；圆内可以拖动和接收文件。
/// </summary>
public partial class OverlayWindow : Window
{
    private const int WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const int HtClient = 1;

    private readonly BlackHoleGeometry _geometry;
    private readonly IGravitationalLens _lens;
    private readonly AbsorbCoordinator _absorb;
    private readonly CleanupPanelModel _panel;
    private readonly HttpLlmCleanupAssistant? _assistant;
    private readonly ClickThroughController _clickThrough = new();
    private readonly DispatcherTimer _frame;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly OverlayDrift _drift = OverlayDrift.CreateDefault();
    private TimeSpan _lastDriftTime;
    private double _strengthCurrent = 1.0;

    private IntPtr _hwnd;
    private HwndSource? _source;
    private bool _dragging;
    private bool _menuOpen;
    private bool _fileHovering;
    private bool _absorbing;
    private bool _inFrame;
    private Point _dragStartScreen;
    private double _originLeft;
    private double _originTop;
    private QuantumCleanupWindow? _cleanup;

    public OverlayWindow(
        BlackHoleGeometry geometry,
        IGravitationalLens lens,
        AbsorbCoordinator absorb,
        CleanupPanelModel panel,
        HttpLlmCleanupAssistant? assistant = null)
    {
        _geometry = geometry;
        _lens = lens;
        _absorb = absorb;
        _panel = panel;
        _assistant = assistant;
        InitializeComponent();
        Width = geometry.OverlaySize;
        Height = geometry.OverlaySize;

        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;

        // 用 Background 优先级驱动渲染，确保鼠标点击、拖拽、右键菜单和文件投放永远优先响应、不被渲染饿死。
        _frame = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(22),
        };
        _frame.Tick += OnFrame;
        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => _frame.Stop();
    }

    /// <summary>把透镜和吸入动画接到画面层，并藏起占位椭圆。命中测试仍只认事件视界。</summary>
    public void BindPresentation(SceneGravitationalLens lens, WpfSuctionPlaybackHost suction)
    {
        ArgumentNullException.ThrowIfNull(lens);
        ArgumentNullException.ThrowIfNull(suction);
        lens.Attach(LensHost, this);
        suction.Attach(SuctionHost);
        PlaceholderDisk.Visibility = Visibility.Collapsed;
        PlaceholderHorizon.Visibility = Visibility.Collapsed;
        PlaceholderLabel.Visibility = Visibility.Collapsed;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        LayeredWindowNative.ApplyOverlayStyles(_hwnd);
        // 不要设置 WDA_EXCLUDEFROMCAPTURE：BitBlt 会把这块打成黑，藏窗失败时透镜会变成黑块。
        // 背后桌面由 TryCaptureBehindWindow 暂时藏起窗口再截。
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(HitTestHook);
        _frame.Start();
    }

    private IntPtr HitTestHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmNcHitTest || _hwnd == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        if (!LayeredWindowNative.TryGetCursorPos(out var pixelX, out var pixelY))
        {
            return IntPtr.Zero;
        }

        var local = ScreenPixelToLocal(pixelX, pixelY);
        var inside = OverlayHitTest.IsInsideEventHorizon(
            local.X,
            local.Y,
            ActualWidth / 2,
            ActualHeight / 2,
            InteractiveRadius);
        // 子元素都关了命中，透明背景默认也会再返回 HTTRANSPARENT。
        // 圆内必须明确返回 HTCLIENT，鼠标消息才会进窗口。
        if (!_clickThrough.Update(inside, _dragging, _menuOpen))
        {
            handled = true;
            return new IntPtr(HtClient);
        }

        handled = true;
        return new IntPtr(HtTransparent);
    }

    private Point ScreenPixelToLocal(int pixelX, int pixelY)
    {
        // GetCursorPos 和 PointFromScreen 都用物理像素，这里不能再做 TransformFromDevice，
        // 否则在 125%/150% 缩放下命中区域会整体偏移，事件视界也会被当成穿透。
        return PointFromScreen(new Point(pixelX, pixelY));
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (_inFrame || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        _inFrame = true;
        try
        {
            var now = _clock.Elapsed;
            ApplyDrift();
            var targetStrength = (_fileHovering || _absorbing) ? 1.75 : 1.0;
            _strengthCurrent += (targetStrength - _strengthCurrent) * 0.22;
            _lens.Parameters.CenterX = ActualWidth / 2;
            _lens.Parameters.CenterY = ActualHeight / 2;
            _lens.Parameters.EventHorizonRadius = _geometry.EventHorizonRadius;
            _lens.Parameters.WarpRadius = Math.Min(ActualWidth, ActualHeight) / 2;
            _lens.Parameters.Strength = _strengthCurrent;
            _lens.Render(new LensRenderContext((int)Math.Round(ActualWidth), (int)Math.Round(ActualHeight), now));
        }
        finally
        {
            _inFrame = false;
        }
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(this);
        if (!Inside(position))
        {
            return;
        }

        _dragging = true;
        _dragStartScreen = PointToScreen(position);
        _originLeft = Left;
        _originTop = Top;
        CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var now = PointToScreen(e.GetPosition(this));
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        Left = _originLeft + (now.X - _dragStartScreen.X) / scaleX;
        Top = _originTop + (now.Y - _dragStartScreen.Y) / scaleY;
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        ReleaseMouseCapture();
        ClampIntoView();
    }

    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu
        {
            Background = new SolidColorBrush(Color.FromRgb(20, 14, 10)),
            Foreground = new SolidColorBrush(Color.FromRgb(244, 230, 212)),
        };
        menu.Items.Add(MakeItem("量子清理", (_, _) => OpenCleanup()));
        menu.Items.Add(MakeItem("退出", (_, _) => Close()));
        menu.Closed += (_, _) => _menuOpen = false;
        _menuOpen = true;
        menu.PlacementTarget = this;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!Inside(e.GetPosition(this)))
        {
            return;
        }

        OpenCleanup();
    }

    private void OnPreviewDragOver(object sender, DragEventArgs e)
    {
        var hasFiles = e.Data.GetDataPresent(DataFormats.FileDrop);
        _fileHovering = hasFiles;
        e.Effects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        _fileHovering = false;
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        _fileHovering = false;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        var centerX = ActualWidth / 2;
        var centerY = ActualHeight / 2;
        var position = e.GetPosition(this);
        var dx = position.X - centerX;
        var dy = position.Y - centerY;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        // 如果直接松手在正中心，把吸入起点推到外圈吸积盘沿，保证能看到完整的螺旋拉丝吸入轨迹。
        var launchRadius = Math.Min(ActualWidth, ActualHeight) * 0.40;
        double startX;
        double startY;
        if (dist < launchRadius * 0.65)
        {
            var angle = dist > 1 ? Math.Atan2(dy, dx) : -0.65;
            startX = centerX + Math.Cos(angle) * launchRadius;
            startY = centerY + Math.Sin(angle) * launchRadius;
        }
        else
        {
            startX = position.X;
            startY = position.Y;
        }

        var cue = new SuctionCue(files[0], startX, startY, centerX, centerY);
        _absorbing = true;
        AbsorbResult result;
        try
        {
            result = _absorb.Absorb(new AbsorbRequest(files, cue));
        }
        finally
        {
            _absorbing = false;
        }

        if (!result.Cancelled && result.Outcome is { Sent: false } outcome)
        {
            MessageBox.Show(this, outcome.Message, "桌面黑洞", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenCleanup()
    {
        if (_cleanup is { IsVisible: true })
        {
            _cleanup.Activate();
            return;
        }

        _cleanup = new QuantumCleanupWindow(_panel, _assistant)
        {
            Owner = this,
        };
        _cleanup.Show();
    }

    private double InteractiveRadius => _geometry.EventHorizonRadius * 1.35;

    private bool Inside(Point position)
    {
        return OverlayHitTest.IsInsideEventHorizon(
            position.X,
            position.Y,
            ActualWidth / 2,
            ActualHeight / 2,
            InteractiveRadius);
    }

    private void ApplyDrift()
    {
        var now = _clock.Elapsed;
        var elapsed = now - _lastDriftTime;
        _lastDriftTime = now;
        var paused = _dragging || _menuOpen || _fileHovering || _absorbing || _cleanup is { IsVisible: true };
        if (paused)
        {
            return;
        }

        if (elapsed > TimeSpan.FromMilliseconds(250))
        {
            elapsed = TimeSpan.FromMilliseconds(33);
        }

        var area = SystemParameters.WorkArea;
        var step = _drift.Advance(
            Left,
            Top,
            ActualWidth,
            ActualHeight,
            _geometry.EventHorizonRadius,
            new OverlayDrift.Bounds(area.Left, area.Top, area.Right, area.Bottom),
            elapsed,
            paused: false);
        Left = step.Left;
        Top = step.Top;
    }

    private void ClampIntoView()
    {
        var screenLeft = SystemParameters.VirtualScreenLeft;
        var screenTop = SystemParameters.VirtualScreenTop;
        var screenRight = screenLeft + SystemParameters.VirtualScreenWidth;
        var screenBottom = screenTop + SystemParameters.VirtualScreenHeight;
        var centerX = Left + ActualWidth / 2;
        var centerY = Top + ActualHeight / 2;
        if (centerX < screenLeft)
        {
            Left += screenLeft - centerX;
        }

        if (centerX > screenRight)
        {
            Left -= centerX - screenRight;
        }

        if (centerY < screenTop)
        {
            Top += screenTop - centerY;
        }

        if (centerY > screenBottom)
        {
            Top -= centerY - screenBottom;
        }
    }

    private static MenuItem MakeItem(string text, RoutedEventHandler click)
    {
        var item = new MenuItem { Header = text };
        item.Click += click;
        return item;
    }
}
