using System.Runtime.InteropServices;

namespace DesktopBlackHole.Windows;

/// <summary>
/// 基于 Windows Magnification API 的零闪烁背景捕获。
/// 通过 <c>MagSetWindowFilterList(MW_FILTERMODE_EXCLUDE)</c> 由 DWM 原生排除叠加层自身，
/// 直接抓取背后的实时壁纸、桌面图标和窗口，无需藏窗、无 <c>DwmFlush</c>、彻底零闪烁。
/// </summary>
public sealed class MagnifierScreenCapture : IDisposable
{
    private const uint WsChild = 0x40000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsPopup = 0x80000000;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExNoActivate = 0x08000000;
    private const uint LwaAlpha = 0x00000002;
    private const int MwFilterModeExclude = 0;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    private IntPtr _hostHwnd;
    private IntPtr _magHwnd;
    private IntPtr _excludedHwnd;
    private int _width;
    private int _height;
    private bool _initialized;
    private bool _disposed;

    // 保持委托存活，防止 GC 回收传给原生层的回调指针。
    private readonly MagImageScalingCallback _callback;

    private byte[]? _targetBuffer;
    private int _targetWidth;
    private int _targetHeight;
    private int _targetStride;
    private bool _callbackReceived;

    private MagnifierScreenCapture()
    {
        _callback = OnImageScaling;
    }

    public bool IsAvailable => _initialized && !_disposed && _magHwnd != IntPtr.Zero;

    public static MagnifierScreenCapture? TryCreate(int initialWidth, int initialHeight)
    {
        var capture = new MagnifierScreenCapture();
        if (!capture.Initialize(Math.Max(1, initialWidth), Math.Max(1, initialHeight)))
        {
            capture.Dispose();
            return null;
        }

        return capture;
    }

    public bool TryCaptureExcluding(
        IntPtr excludeHwnd,
        int screenX,
        int screenY,
        int width,
        int height,
        byte[] destinationBgra,
        int destStride)
    {
        if (!IsAvailable
            || width <= 0
            || height <= 0
            || destStride < width * 4
            || destinationBgra.Length < destStride * height)
        {
            return false;
        }

        try
        {
            EnsureSize(width, height);
            if (excludeHwnd != IntPtr.Zero && excludeHwnd != _excludedHwnd)
            {
                var handle = excludeHwnd;
                if (!MagSetWindowFilterList(_magHwnd, MwFilterModeExclude, 1, ref handle))
                {
                    return false;
                }

                _excludedHwnd = excludeHwnd;
            }

            _targetBuffer = destinationBgra;
            _targetWidth = width;
            _targetHeight = height;
            _targetStride = destStride;
            _callbackReceived = false;

            var rect = new NativeRect
            {
                Left = screenX,
                Top = screenY,
                Right = screenX + width,
                Bottom = screenY + height,
            };

            if (!MagSetWindowSource(_magHwnd, rect))
            {
                return false;
            }

            return _callbackReceived;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            _targetBuffer = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_magHwnd != IntPtr.Zero)
        {
            try
            {
                MagSetImageScalingCallback(_magHwnd, null);
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }

            DestroyWindow(_magHwnd);
            _magHwnd = IntPtr.Zero;
        }

        if (_hostHwnd != IntPtr.Zero)
        {
            DestroyWindow(_hostHwnd);
            _hostHwnd = IntPtr.Zero;
        }

        if (_initialized)
        {
            try
            {
                MagUninitialize();
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }

            _initialized = false;
        }
    }

    private bool Initialize(int width, int height)
    {
        try
        {
            if (!MagInitialize())
            {
                return false;
            }

            _initialized = true;
            _hostHwnd = CreateWindowExW(
                WsExLayered | WsExToolWindow | WsExTransparent | WsExNoActivate,
                "Static",
                string.Empty,
                WsPopup,
                0,
                0,
                width,
                height,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero);
            if (_hostHwnd == IntPtr.Zero)
            {
                return false;
            }

            // 完全透明不可见，不会在屏幕上显示任何东西。
            SetLayeredWindowAttributes(_hostHwnd, 0, 0, LwaAlpha);

            _magHwnd = CreateWindowExW(
                0,
                "Magnifier",
                string.Empty,
                WsChild | WsVisible,
                0,
                0,
                width,
                height,
                _hostHwnd,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero);
            if (_magHwnd == IntPtr.Zero)
            {
                return false;
            }

            if (!MagSetImageScalingCallback(_magHwnd, _callback))
            {
                return false;
            }

            _width = width;
            _height = height;
            return true;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    private void EnsureSize(int width, int height)
    {
        if (_width == width && _height == height)
        {
            return;
        }

        SetWindowPos(_hostHwnd, IntPtr.Zero, 0, 0, width, height, SwpNoMove | SwpNoZOrder | SwpNoActivate);
        SetWindowPos(_magHwnd, IntPtr.Zero, 0, 0, width, height, SwpNoMove | SwpNoZOrder | SwpNoActivate);
        _width = width;
        _height = height;
    }

    private bool OnImageScaling(
        IntPtr hwnd,
        IntPtr srcdata,
        MagImageHeader srcheader,
        IntPtr destdata,
        MagImageHeader destheader,
        NativeRect unclipped,
        NativeRect clipped,
        IntPtr dirty)
    {
        var buffer = _targetBuffer;
        if (buffer is null || srcdata == IntPtr.Zero || srcheader.Width == 0 || srcheader.Height == 0)
        {
            return true;
        }

        var copyWidth = Math.Min(_targetWidth, (int)srcheader.Width);
        var copyHeight = Math.Min(_targetHeight, (int)srcheader.Height);
        var srcStride = (int)srcheader.Stride;
        if (copyWidth <= 0 || copyHeight <= 0 || srcStride < copyWidth * 4)
        {
            return true;
        }

        var rowBytes = copyWidth * 4;

        // Windows Magnification API 回调实际像素布局为标准 32 位 BGRA，直接拷贝并置满不透明度，避免红蓝反转。
        for (var y = 0; y < copyHeight; y++)
        {
            var srcRow = IntPtr.Add(srcdata, y * srcStride);
            var dstOffset = y * _targetStride;
            Marshal.Copy(srcRow, buffer, dstOffset, rowBytes);
            var end = dstOffset + rowBytes;
            for (var i = dstOffset + 3; i < end; i += 4)
            {
                buffer[i] = 255;
            }
        }

        _callbackReceived = true;
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MagImageHeader
    {
        public uint Width;
        public uint Height;
        public Guid Format;
        public uint Stride;
        public uint Offset;
        public UIntPtr CbSize;
    }

    private delegate bool MagImageScalingCallback(
        IntPtr hwnd,
        IntPtr srcdata,
        MagImageHeader srcheader,
        IntPtr destdata,
        MagImageHeader destheader,
        NativeRect unclipped,
        NativeRect clipped,
        IntPtr dirty);

    [DllImport("magnification.dll", SetLastError = true)]
    private static extern bool MagInitialize();

    [DllImport("magnification.dll", SetLastError = true)]
    private static extern bool MagUninitialize();

    [DllImport("magnification.dll", SetLastError = true)]
    private static extern bool MagSetWindowSource(IntPtr hwnd, NativeRect rect);

    [DllImport("magnification.dll", SetLastError = true)]
    private static extern bool MagSetWindowFilterList(IntPtr hwnd, int dwFilterMode, int count, ref IntPtr pHWND);

    [DllImport("magnification.dll", SetLastError = true)]
    private static extern bool MagSetImageScalingCallback(IntPtr hwnd, MagImageScalingCallback? callback);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);
}
