using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopBlackHole.Core.Assets;
using DesktopBlackHole.Core.Lens;
using DesktopBlackHole.Windows;

namespace DesktopBlackHole.App;

/// <summary>
/// 把壁纸和附近图标弯进 <c>LensHost</c> 的真正透镜。优先走 D3D11 着色器，没有设备时用同一套公式做 CPU 呈现。
/// 不会删除或移动任何文件。
/// </summary>
public sealed class SceneGravitationalLens : IGravitationalLens, IDisposable
{
    private const int SceneCacheMargin = 80;
    private static readonly TimeSpan SceneRefreshInterval = TimeSpan.FromMilliseconds(1200);
    private const string NasaLoopGifName = "nasa-blackhole-loop.gif";

    private readonly string _contentRoot;
    private readonly D3DLensRenderer? _d3d;
    private MagnifierScreenCapture? _magnifier;
    private bool _magnifierAttempted;
    private Panel? _host;
    private Window? _window;
    private Image? _image;
    private WriteableBitmap? _bitmap;
    private byte[]? _pixels;
    private byte[]? _scene;
    private byte[]? _sceneCache;
    private int _sceneCacheX;
    private int _sceneCacheY;
    private int _sceneCacheWidth;
    private int _sceneCacheHeight;
    private int _sceneCacheStride;
    private TimeSpan _lastCaptureElapsed = TimeSpan.MinValue;
    private bool _hasSceneCache;
    private bool _captureExcluded;
    private byte[]? _accretion;
    private int _accretionWidth;
    private int _accretionHeight;
    private int _accretionStride;
    private bool _accretionDirty;
    private bool _isBlackBackdrop;
    private int _pixelWidth;
    private int _pixelHeight;
    private int _stride;
    private bool _assetsLoaded;
    private readonly List<LoopFrame> _loopFrames = [];
    private double _loopFps = AccretionDiskLocator.DefaultFramesPerSecond;
    private int _loopIndex = -1;
    private NasaGifLoopPlayer? _nasaGif;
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

        var hwnd = new WindowInteropHelper(_window).Handle;
        var screenOrigin = GetWindowScreenOrigin(_window, hwnd);
        var captured = TryCaptureCachedScene(_window, hwnd, screenOrigin.X, screenOrigin.Y, pixelSize.Width, pixelSize.Height, context.Elapsed);

        // Parameters 使用 WPF DIP 坐标，这里必须用同单位的 ViewportWidth/Height 归一化，
        // 否则在 125%/150%/200% 缩放下黑洞会偏向左上并缩小，与命中圆错位。
        var constants = LensConstants.From(
            Parameters,
            context.ViewportWidth,
            context.ViewportHeight,
            _accretion is not null,
            captured,
            (float)context.Elapsed.TotalSeconds,
            _isBlackBackdrop);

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
            constants,
            _accretionDirty,
            sceneAlreadyOnGpu: false);
        if (drawn)
        {
            _accretionDirty = false;
        }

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
        _magnifier?.Dispose();
        _magnifier = null;
        _player?.Dispose();
        _d3d?.Dispose();
    }

    private bool TryCaptureViaMagnifierInto(IntPtr hwnd, int x, int y, int width, int height, byte[] buffer, int stride)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (!_magnifierAttempted)
        {
            _magnifierAttempted = true;
            _magnifier = MagnifierScreenCapture.TryCreate(width, height);
        }

        if (_magnifier is null || !_magnifier.IsAvailable)
        {
            return false;
        }

        // Magnification API 不需要 WDA_EXCLUDEFROMCAPTURE，确保关掉避免冲突。
        if (_captureExcluded)
        {
            DesktopScreenCapture.TrySetExcludeFromCapture(hwnd, false);
            _captureExcluded = false;
        }

        return _magnifier.TryCaptureExcluding(hwnd, x, y, width, height, buffer, stride);
    }

    private static (int X, int Y) GetWindowScreenOrigin(Window window, IntPtr hwnd)
    {
        // GetWindowRect 是物理像素，和 Magnification / BitBlt 一致。PointToScreen 在部分缩放下会偏，造成透镜对错壁纸。
        if (hwnd != IntPtr.Zero && DesktopScreenCapture.TryGetWindowScreenRect(hwnd, out var x, out var y, out _, out _))
        {
            return (x, y);
        }

        var topLeft = window.PointToScreen(new Point(0, 0));
        return ((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y));
    }

    private bool TryCaptureCachedScene(Window window, IntPtr hwnd, int x, int y, int width, int height, TimeSpan elapsed)
    {
        if (_scene is null || _scene.Length < _stride * height)
        {
            _scene = new byte[_stride * height];
        }

        // 缓存窗口周围带 +80px 余量的背景（优先用零闪烁 Magnification API），
        // 98% 的帧直接从内存裁切（<0.05ms），彻底避免 UI 线程被同步截屏占满导致拖不动和右键无反应。
        var insideCache = _hasSceneCache
            && _sceneCache is not null
            && x >= _sceneCacheX
            && y >= _sceneCacheY
            && x + width <= _sceneCacheX + _sceneCacheWidth
            && y + height <= _sceneCacheY + _sceneCacheHeight;
        var cacheFresh = _lastCaptureElapsed != TimeSpan.MinValue
            && (elapsed - _lastCaptureElapsed) < SceneRefreshInterval;

        if (!insideCache || !cacheFresh)
        {
            var cacheX = x - SceneCacheMargin;
            var cacheY = y - SceneCacheMargin;
            var cacheWidth = width + SceneCacheMargin * 2;
            var cacheHeight = height + SceneCacheMargin * 2;
            var cacheStride = cacheWidth * 4;
            var requiredBytes = cacheStride * cacheHeight;
            if (_sceneCache is null || _sceneCache.Length < requiredBytes)
            {
                _sceneCache = new byte[requiredBytes];
            }

            var ok = TryCaptureViaMagnifierInto(hwnd, cacheX, cacheY, cacheWidth, cacheHeight, _sceneCache, cacheStride);
            if (!ok)
            {
                if (_captureExcluded && hwnd != IntPtr.Zero)
                {
                    DesktopScreenCapture.TrySetExcludeFromCapture(hwnd, false);
                    _captureExcluded = false;
                }

                ok = DesktopScreenCapture.TryCaptureBehindWindow(hwnd, cacheX, cacheY, cacheWidth, cacheHeight, _sceneCache, cacheStride);
            }

            if (ok)
            {
                _sceneCacheX = cacheX;
                _sceneCacheY = cacheY;
                _sceneCacheWidth = cacheWidth;
                _sceneCacheHeight = cacheHeight;
                _sceneCacheStride = cacheStride;
                _lastCaptureElapsed = elapsed;
                _hasSceneCache = true;
                insideCache = true;
            }
            else if (!insideCache)
            {
                return false;
            }
        }

        var offsetX = x - _sceneCacheX;
        var offsetY = y - _sceneCacheY;
        var rowBytes = width * 4;
        for (var row = 0; row < height; row++)
        {
            var srcOffset = (offsetY + row) * _sceneCacheStride + offsetX * 4;
            Buffer.BlockCopy(_sceneCache!, srcOffset, _scene, row * _stride, rowBytes);
        }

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
                    _accretionDirty = true;
                }
            }
        }

        // 优先加载 NASA 官方公有领域 3D 自转黑洞无缝循环（纯黑背景，无绿边、零运行时解码负担）。
        var nasaGifPath = System.IO.Path.Combine(_contentRoot, "assets", "accretion-disk", NasaLoopGifName);
        _nasaGif = NasaGifLoopPlayer.TryOpen(nasaGifPath);
        if (_nasaGif is not null)
        {
            _isBlackBackdrop = true;
            _accretion = _nasaGif.Pixels;
            _accretionWidth = _nasaGif.Width;
            _accretionHeight = _nasaGif.Height;
            _accretionStride = _nasaGif.Stride;
            _accretionDirty = true;
            return;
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
        if (_nasaGif is not null)
        {
            if (_nasaGif.TryPresent(elapsed, out var changed))
            {
                if (changed || !ReferenceEquals(_accretion, _nasaGif.Pixels))
                {
                    _accretion = _nasaGif.Pixels;
                    _accretionWidth = _nasaGif.Width;
                    _accretionHeight = _nasaGif.Height;
                    _accretionStride = _nasaGif.Stride;
                    _accretionDirty = true;
                }
            }

            return;
        }

        if (_player is not null)
        {
            if (_player.TryPresent(elapsed, out var changed))
            {
                if (changed || !ReferenceEquals(_accretion, _player.Pixels))
                {
                    _accretion = _player.Pixels;
                    _accretionWidth = _player.Width;
                    _accretionHeight = _player.Height;
                    _accretionStride = _player.Stride;
                    _accretionDirty = true;
                }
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
        _accretionDirty = true;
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
