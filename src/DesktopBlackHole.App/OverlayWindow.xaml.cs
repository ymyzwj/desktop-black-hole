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
/// 透明置顶叠加层。可见吸积盘外返回 HTTRANSPARENT，点击落到桌面；盘内可以拖动、右键和接收文件。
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
    private readonly ClickThroughController _clickThrough = new();
    private readonly DispatcherTimer _frame;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly OverlayDrift _drift = OverlayDrift.CreateDefault();
    private TimeSpan _lastDriftTime;

    private IntPtr _hwnd;
    private HwndSource? _source;
    private bool _dragging;
    private bool _menuOpen;
    private int _holdMotion;
    private Point _dragStartScreen;
    private double _originLeft;
    private double _originTop;
    private QuantumCleanupWindow? _cleanup;

    public OverlayWindow(
        BlackHoleGeometry geometry,
        IGravitationalLens lens,
        AbsorbCoordinator absorb,
        CleanupPanelModel panel)
    {
        _geometry = geometry;
        _lens = lens;
        _absorb = absorb;
        _panel = panel;
        InitializeComponent();
        Width = geometry.OverlaySize;
        Height = geometry.OverlaySize;
        InteractiveHit.Width = geometry.InteractiveRadius * 2;
        InteractiveHit.Height = geometry.InteractiveRadius * 2;

        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;

        _frame = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _frame.Tick += OnFrame;
        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => _frame.Stop();
    }

    /// <summary>把透镜和吸入动画接到画面层，并藏起占位椭圆。命中测试认可见吸积盘。</summary>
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
            _geometry.InteractiveRadius);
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
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        ApplyDrift();
        _lens.Parameters.CenterX = ActualWidth / 2;
        _lens.Parameters.CenterY = ActualHeight / 2;
        _lens.Parameters.EventHorizonRadius = _geometry.EventHorizonRadius;
        _lens.Parameters.WarpRadius = _geometry.WarpRadius;
        var suppressCloak = _dragging
            || _menuOpen
            || _holdMotion > 0
            || _cleanup is { IsVisible: true }
            || LayeredWindowNative.IsAnyMouseButtonDown();
        _lens.Render(new LensRenderContext(
            (int)ActualWidth,
            (int)ActualHeight,
            _clock.Elapsed,
            allowBackgroundCapture: !suppressCloak));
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
        // PointToScreen 是物理像素，Left/Top 是 DIP。150% 下不除掉缩放，窗口会比鼠标跑得快。
        var dpi = VisualTreeHelper.GetDpi(this);
        var moved = OverlayDpi.ApplyDragDelta(
            _originLeft,
            _originTop,
            _dragStartScreen.X,
            _dragStartScreen.Y,
            now.X,
            now.Y,
            dpi.DpiScaleX,
            dpi.DpiScaleY);
        Left = moved.Left;
        Top = moved.Top;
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
        if (!Inside(e.GetPosition(this)))
        {
            return;
        }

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
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (!Inside(position))
        {
            return;
        }

        var cue = new SuctionCue(files[0], position.X, position.Y, ActualWidth / 2, ActualHeight / 2);
        // 吸入动画和确认框都跑在嵌套消息循环里，这段时间停住漂移，也不要藏窗。
        _holdMotion++;
        try
        {
            var result = _absorb.Absorb(new AbsorbRequest(files, cue));
            if (!result.Cancelled && result.Outcome is { Sent: false } outcome)
            {
                MessageBox.Show(this, outcome.Message, "桌面黑洞", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        finally
        {
            _holdMotion--;
        }
    }

    private void OpenCleanup()
    {
        if (_cleanup is { IsVisible: true })
        {
            _cleanup.Activate();
            return;
        }

        _cleanup = new QuantumCleanupWindow(_panel)
        {
            Owner = this,
        };
        _cleanup.Show();
    }

    private bool Inside(Point position)
    {
        return OverlayHitTest.IsInsideEventHorizon(
            position.X,
            position.Y,
            ActualWidth / 2,
            ActualHeight / 2,
            _geometry.InteractiveRadius);
    }

    private void ApplyDrift()
    {
        var now = _clock.Elapsed;
        var elapsed = now - _lastDriftTime;
        _lastDriftTime = now;
        var paused = _dragging || _menuOpen || _holdMotion > 0 || _cleanup is { IsVisible: true };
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
            _geometry.InteractiveRadius,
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
