using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopBlackHole.Core.Assets;
using DesktopBlackHole.Core.Lens;
using DesktopBlackHole.Core.Overlay;
using DesktopBlackHole.Windows;

namespace DesktopBlackHole.App;

/// <summary>
/// 把壁纸和附近图标弯进 <c>LensHost</c> 的真正透镜。优先走 D3D11 着色器，没有设备时用同一套公式做 CPU 呈现。
/// 不会删除或移动任何文件。
/// </summary>
public sealed class SceneGravitationalLens : IGravitationalLens, IDisposable
{
    private readonly string _contentRoot;
    private readonly D3DLensRenderer? _d3d;
    private Panel? _host;
    private Window? _window;
    private Image? _image;
    private WriteableBitmap? _bitmap;
    private byte[]? _pixels;
    private byte[]? _scene;
    private byte[]? _accretion;
    private int _accretionWidth;
    private int _accretionHeight;
    private int _accretionStride;
    private int _pixelWidth;
    private int _pixelHeight;
    private int _stride;
    private bool _assetsLoaded;
    private bool _hasFreshCapture;
    private bool _hasAttemptedCapture;
    private TimeSpan _lastCaptureElapsed;
    private int _captureX;
    private int _captureY;
    private byte[]? _captureScratch;
    private readonly List<LoopFrame> _loopFrames = [];
    private double _loopFps = AccretionDiskLocator.DefaultFramesPerSecond;
    private int _loopIndex = -1;
    private AccretionDiskLoopPlayer? _player;

    public SceneGravitationalLens(string? contentRoot = null)
    {
        _contentRoot = contentRoot ?? AppContext.BaseDirectory;
        var shader = System.IO.Path.Combine(_contentRoot, "shaders", "GravitationalLens.hlsl");
        _d3d = D3DLensRenderer.TryCreate(shader);
    }

    public LensParameters Parameters { get; } = new();

    public void Attach(Panel host, Window window)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(window);
        _host = host;
        _window = window;
        _image ??= new Image
        {
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
        };
        if (!host.Children.Contains(_image))
        {
            host.Children.Add(_image);
        }
    }

    public void Render(LensRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_host is null || _window is null || _image is null || context.ViewportWidth <= 0 || context.ViewportHeight <= 0)
        {
            return;
        }

        EnsureAssets();
        ApplyLoopFrame(context.Elapsed);
        var pixelSize = PixelSize(_window, context.ViewportWidth, context.ViewportHeight);
        EnsureBitmap(pixelSize.Width, pixelSize.Height, pixelSize.DpiX, pixelSize.DpiY);
        if (_bitmap is null || _pixels is null)
        {
            return;
        }

        var captured = TryCaptureScene(_window, pixelSize.Width, pixelSize.Height, context.Elapsed, context.AllowBackgroundCapture);
        // 参数在 DIP 里写，渲染目标是物理像素。先按同一比例放大，再除以物理宽高，中心才仍是 0.5。
        var physical = LensUvWarp.ScaleToPhysicalPixels(
            Parameters,
            context.ViewportWidth,
            context.ViewportHeight,
            pixelSize.Width,
            pixelSize.Height);
        var constants = LensConstants.From(
            physical,
            pixelSize.Width,
            pixelSize.Height,
            _accretion is not null,
            captured,
            (float)context.Elapsed.TotalSeconds);

        var drawn = _d3d is not null && _d3d.TryRender(
            _pixels,
            pixelSize.Width,
            pixelSize.Height,
            _stride,
            captured ? _scene : null,
            _stride,
            _accretion,
            _accretionWidth,
            _accretionHeight,
            _accretionStride,
            constants);

        if (!drawn)
        {
            SoftwareLensRenderer.Render(
                _pixels,
                pixelSize.Width,
                pixelSize.Height,
                _stride,
                captured ? _scene : null,
                _stride,
                _accretion,
                _accretionWidth,
                _accretionHeight,
                _accretionStride,
                constants.HoleCenterU,
                constants.HoleCenterV,
                constants.EventHorizon,
                constants.WarpRadius,
                constants.Strength,
                constants.Aspect,
                constants.Time);
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, pixelSize.Width, pixelSize.Height), _pixels, _stride, 0);
    }

    public void Dispose()
    {
        _player?.Dispose();
        _d3d?.Dispose();
    }

    private bool TryCaptureScene(Window window, int width, int height, TimeSpan elapsed, bool allowBackgroundCapture)
    {
        var hwnd = new WindowInteropHelper(window).Handle;

        if (_scene is null || _scene.Length < _stride * height)
        {
            _scene = new byte[_stride * height];
            _hasFreshCapture = false;
            _hasAttemptedCapture = false;
        }

        // GetWindowRect 是物理像素，和 BitBlt 一致。PointToScreen 在部分缩放下会偏，造成透镜对错壁纸。
        int x;
        int y;
        if (hwnd != IntPtr.Zero && DesktopScreenCapture.TryGetWindowScreenRect(hwnd, out x, out y, out var captureWidth, out var captureHeight))
        {
            if (captureWidth != width || captureHeight != height)
            {
                // 仍按位图尺寸截；偏差一像素时宁愿对准左上角。
            }
        }
        else
        {
            var topLeft = window.PointToScreen(new Point(0, 0));
            x = (int)Math.Round(topLeft.X);
            y = (int)Math.Round(topLeft.Y);
        }

        var moved = _hasFreshCapture && Math.Abs(x - _captureX) + Math.Abs(y - _captureY) >= 4;
        TimeSpan? since = _hasAttemptedCapture ? elapsed - _lastCaptureElapsed : null;
        if (!BackgroundCapturePolicy.ShouldRefresh(_hasFreshCapture, since, !allowBackgroundCapture, moved))
        {
            return _hasFreshCapture;
        }

        if (_captureScratch is null || _captureScratch.Length < _stride * height)
        {
            _captureScratch = new byte[_stride * height];
        }

        // 不用 WDA_EXCLUDEFROMCAPTURE：BitBlt 会把排除区域打成黑块。
        // 藏窗只在这一下发生，失败也先记下时间，避免每帧重试把窗口打闪。
        _hasAttemptedCapture = true;
        _lastCaptureElapsed = elapsed;
        var captured = DesktopScreenCapture.TryCaptureBehindWindow(hwnd, x, y, width, height, _captureScratch, _stride);
        if (!captured || _scene is null)
        {
            return _hasFreshCapture;
        }

        Buffer.BlockCopy(_captureScratch, 0, _scene, 0, _stride * height);
        _captureX = x;
        _captureY = y;
        _hasFreshCapture = true;
        return true;
    }

    private void EnsureBitmap(int width, int height, double dpiX, double dpiY)
    {
        if (_bitmap is not null && _pixelWidth == width && _pixelHeight == height)
        {
            return;
        }

        _pixelWidth = width;
        _pixelHeight = height;
        _stride = width * 4;
        _pixels = new byte[_stride * height];
        _scene = new byte[_stride * height];
        _hasFreshCapture = false;
        _hasAttemptedCapture = false;
        _bitmap = new WriteableBitmap(width, height, dpiX, dpiY, PixelFormats.Pbgra32, null);
        if (_image is not null)
        {
            _image.Source = _bitmap;
        }
    }

    private void EnsureAssets()
    {
        if (_assetsLoaded)
        {
            return;
        }

        _assetsLoaded = true;
        foreach (var slot in AssetCatalog.Slots)
        {
            if (slot.Id != "accretion-disk" && slot.Id != "black-hole")
            {
                continue;
            }

            var path = System.IO.Path.Combine(_contentRoot, slot.RelativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (!System.IO.File.Exists(path))
            {
                continue;
            }

            if (TryLoadBgra(path, out var pixels, out var width, out var height, out var stride))
            {
                if (slot.Id == "accretion-disk" || _accretion is null)
                {
                    _accretion = pixels;
                    _accretionWidth = width;
                    _accretionHeight = height;
                    _accretionStride = stride;
                }
            }
        }

        var disk = AccretionDiskLocator.Find(_contentRoot);
        _loopFps = disk.FramesPerSecond;
        // 官方 mp4 逐帧解码。打不开时才把 loop/ 整段读进来；没有帧就留着上面的静帧。
        _player = AccretionDiskLoopPlayer.TryOpen(disk.LoopVideoPath);
        if (_player is not null)
        {
            return;
        }

        foreach (var path in disk.LoopFramePaths)
        {
            if (TryLoadBgra(path, out var pixels, out var width, out var height, out var stride))
            {
                _loopFrames.Add(new LoopFrame(pixels, width, height, stride));
            }
        }
    }

    private void ApplyLoopFrame(TimeSpan elapsed)
    {
        if (_player is not null)
        {
            if (_player.TryPresent(elapsed))
            {
                _accretion = _player.Pixels;
                _accretionWidth = _player.Width;
                _accretionHeight = _player.Height;
                _accretionStride = _player.Stride;
            }

            return;
        }

        if (_loopFrames.Count == 0)
        {
            return;
        }

        var index = LoopingFrameIndex.At(elapsed, _loopFrames.Count, _loopFps);
        if (index == _loopIndex)
        {
            return;
        }

        _loopIndex = index;
        var frame = _loopFrames[index];
        _accretion = frame.Pixels;
        _accretionWidth = frame.Width;
        _accretionHeight = frame.Height;
        _accretionStride = frame.Stride;
    }

    private static bool TryLoadBgra(string path, out byte[] pixels, out int width, out int height, out int stride)
    {
        pixels = [];
        width = 0;
        height = 0;
        stride = 0;
        try
        {
            var source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.UriSource = new Uri(path, UriKind.Absolute);
            source.EndInit();
            source.Freeze();
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            width = converted.PixelWidth;
            height = converted.PixelHeight;
            stride = width * 4;
            pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);
            return width > 0 && height > 0;
        }
        catch (Exception)
        {
            pixels = [];
            width = 0;
            height = 0;
            stride = 0;
            return false;
        }
    }

    private static (int Width, int Height, double DpiX, double DpiY) PixelSize(Window window, int viewportWidth, int viewportHeight)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var width = Math.Max(1, (int)Math.Round(viewportWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Round(viewportHeight * dpi.DpiScaleY));
        return (width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY);
    }

    private readonly record struct LoopFrame(byte[] Pixels, int Width, int Height, int Stride);
}
