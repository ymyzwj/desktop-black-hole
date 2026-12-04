using System.Runtime.InteropServices;

namespace DesktopBlackHole.Windows;

/// <summary>
/// 截取叠加层背后的桌面（壁纸和附近图标）。不要对叠加层设置 <c>WDA_EXCLUDEFROMCAPTURE</c>，
/// 否则 BitBlt 会把这块打成黑；背后画面由 <see cref="TryCaptureBehindWindow"/> 暂时藏窗截取。
/// </summary>
public static class DesktopScreenCapture
{
    private const uint SourceCopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const uint SourceCopyWithLayers = SourceCopy | CaptureBlt;
    private const uint BiRgb = 0;
    private const int DwmwaCloak = 13;
    private const uint WdaNone = 0x00000000;
    private const uint WdaExcludeFromCapture = 0x00000011;

    /// <summary>
    /// 配合 DXGI Desktop Duplication 使用：将窗口从 DWM 捕获流中剔除，捕获方直接看到背后真实桌面，
    /// 不再需要每帧藏窗闪烁。注意仅在 DXGI 路径开启，GDI BitBlt 路径应关闭（否则会打黑）。
    /// </summary>
    public static bool TrySetExcludeFromCapture(IntPtr hwnd, bool exclude)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return SetWindowDisplayAffinity(hwnd, exclude ? WdaExcludeFromCapture : WdaNone);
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

    /// <summary>
    /// 返回窗口在屏幕上的物理像素矩形，供 GDI 截屏使用。不要用 WPF 的 DIP 坐标去 BitBlt。
    /// </summary>
    public static bool TryGetWindowScreenRect(IntPtr hwnd, out int x, out int y, out int width, out int height)
    {
        x = 0;
        y = 0;
        width = 1;
        height = 1;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        x = rect.Left;
        y = rect.Top;
        width = Math.Max(1, rect.Right - rect.Left);
        height = Math.Max(1, rect.Bottom - rect.Top);
        return true;
    }

    /// <summary>
    /// 截取叠加层背后的画面。先把窗口从 DWM 合成里藏起来，再拷屏，避免 <c>WDA_EXCLUDEFROMCAPTURE</c> 把这块打成黑，也避免把透镜自己再吃进去。
    /// </summary>
    public static bool TryCaptureBehindWindow(IntPtr hwnd, int screenX, int screenY, int width, int height, byte[] buffer, int stride)
    {
        if (hwnd == IntPtr.Zero)
        {
            return TryCaptureBgra(screenX, screenY, width, height, buffer, stride);
        }

        var cloaked = TrySetCloaked(hwnd, true);
        try
        {
            if (cloaked)
            {
                DwmFlushSafe();
            }

            return TryCaptureBgra(screenX, screenY, width, height, buffer, stride);
        }
        finally
        {
            if (cloaked)
            {
                // 取消隐藏后交给 DWM 下一个 VSync 呈现即可，无需再同步阻塞等待第二次 DwmFlush。
                TrySetCloaked(hwnd, false);
            }
        }
    }

    private static bool TrySetCloaked(IntPtr hwnd, bool cloak)
    {
        try
        {
            var value = cloak ? 1 : 0;
            return DwmSetWindowAttribute(hwnd, DwmwaCloak, ref value, sizeof(int)) == 0;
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

    private static void DwmFlushSafe()
    {
        try
        {
            _ = DwmFlush();
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    /// <summary>
    /// 把屏幕矩形写成顶向下的 BGRA。缓冲区至少需要 <paramref name="height"/> * <paramref name="stride"/> 字节。
    /// </summary>
    public static bool TryCaptureBgra(int screenX, int screenY, int width, int height, byte[] buffer, int stride)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (width <= 0 || height <= 0 || stride < width * 4 || buffer.Length < stride * height)
        {
            return false;
        }

        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
        {
            return false;
        }

        var memory = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var previous = IntPtr.Zero;
        try
        {
            memory = CreateCompatibleDC(screen);
            bitmap = CreateCompatibleBitmap(screen, width, height);
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero)
            {
                return false;
            }

            previous = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, screen, screenX, screenY, SourceCopyWithLayers))
            {
                return false;
            }

            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = BiRgb,
                },
            };

            var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                var written = GetDIBits(memory, bitmap, 0, (uint)height, handle.AddrOfPinnedObject(), ref info, 0);
                return written == height;
            }
            finally
            {
                handle.Free();
            }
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
            if (previous != IntPtr.Zero && memory != IntPtr.Zero)
            {
                SelectObject(memory, previous);
            }

            if (bitmap != IntPtr.Zero)
            {
                DeleteObject(bitmap);
            }

            if (memory != IntPtr.Zero)
            {
                DeleteDC(memory);
            }

            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint UnusedColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(
        IntPtr destination,
        int x,
        int y,
        int width,
        int height,
        IntPtr source,
        int sourceX,
        int sourceY,
        uint raster);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc,
        IntPtr bitmap,
        uint startScan,
        uint scanLines,
        IntPtr bits,
        ref BitmapInfo info,
        uint usage);
}
