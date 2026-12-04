using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopBlackHole.App;

/// <summary>
/// 预解 NASA 3D 自转黑洞无缝循环 GIF（纯黑背景、94 帧）。
/// 启动时一次性缩放到 320×320 并合成完整帧，播放期零解码、零分配、零 CPU 卡顿。
/// </summary>
internal sealed class NasaGifLoopPlayer
{
    public const int OutputSize = 320;
    public const double PlaybackFps = 18.0;

    private readonly byte[][] _frames;
    private int _currentIndex = -1;

    private NasaGifLoopPlayer(byte[][] frames)
    {
        _frames = frames;
    }

    public int Width => OutputSize;

    public int Height => OutputSize;

    public int Stride => OutputSize * 4;

    public byte[] Pixels => _frames[Math.Clamp(_currentIndex, 0, _frames.Length - 1)];

    public static NasaGifLoopPlayer? TryOpen(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            var decoder = new GifBitmapDecoder(
                stream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            var fullWidth = decoder.Frames[0].PixelWidth;
            var fullHeight = decoder.Frames[0].PixelHeight;
            if (fullWidth <= 0 || fullHeight <= 0)
            {
                return null;
            }

            var frames = new List<byte[]>(decoder.Frames.Count);
            var stride = OutputSize * 4;

            // 维护完整画布以正确处理 GIF 局部更新帧，再统一裁掉外圈多余黑边并缩放到 OutputSize。
            var canvas = new RenderTargetBitmap(fullWidth, fullHeight, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();

            // NASA 800×800 图外圈留了约 10% 纯黑边，裁成中心 84% 正方形让吸积盘饱满舒展。
            var cropMarginX = (int)Math.Round(fullWidth * 0.08);
            var cropMarginY = (int)Math.Round(fullHeight * 0.08);
            var cropW = Math.Max(1, fullWidth - cropMarginX * 2);
            var cropH = Math.Max(1, fullHeight - cropMarginY * 2);
            var cropRect = new Int32Rect(cropMarginX, cropMarginY, cropW, cropH);

            foreach (var rawFrame in decoder.Frames)
            {
                var left = GetMetadataInt(rawFrame.Metadata as BitmapMetadata, "/imgdesc/Left");
                var top = GetMetadataInt(rawFrame.Metadata as BitmapMetadata, "/imgdesc/Top");
                var width = GetMetadataInt(rawFrame.Metadata as BitmapMetadata, "/imgdesc/Width");
                var height = GetMetadataInt(rawFrame.Metadata as BitmapMetadata, "/imgdesc/Height");
                if (width <= 0)
                {
                    width = rawFrame.PixelWidth;
                }

                if (height <= 0)
                {
                    height = rawFrame.PixelHeight;
                }

                using (var dc = visual.RenderOpen())
                {
                    dc.DrawImage(rawFrame, new Rect(left, top, width, height));
                }

                canvas.Render(visual);

                var cropped = new CroppedBitmap(canvas, cropRect);
                var scaled = new TransformedBitmap(
                    cropped,
                    new ScaleTransform(OutputSize / (double)cropW, OutputSize / (double)cropH));
                var converted = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);

                var pixels = new byte[stride * OutputSize];
                converted.CopyPixels(pixels, stride, 0);
                frames.Add(pixels);
            }

            if (frames.Count == 0)
            {
                return null;
            }

            var player = new NasaGifLoopPlayer([.. frames]);
            player._currentIndex = 0;
            return player;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public bool TryPresent(TimeSpan elapsed, out bool changed)
    {
        changed = false;
        if (_frames.Length == 0)
        {
            return false;
        }

        var rawIndex = (int)Math.Floor(Math.Max(0, elapsed.TotalSeconds) * PlaybackFps);
        var index = rawIndex % _frames.Length;
        if (index != _currentIndex)
        {
            _currentIndex = index;
            changed = true;
        }

        return true;
    }

    private static int GetMetadataInt(BitmapMetadata? meta, string query)
    {
        if (meta is null)
        {
            return 0;
        }

        try
        {
            if (meta.ContainsQuery(query))
            {
                var value = meta.GetQuery(query);
                if (value is ushort u16)
                {
                    return u16;
                }

                if (value is int i32)
                {
                    return i32;
                }
            }
        }
        catch (Exception)
        {
        }

        return 0;
    }
}
