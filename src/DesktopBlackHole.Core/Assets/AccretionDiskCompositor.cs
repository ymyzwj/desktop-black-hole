namespace DesktopBlackHole.Core.Assets;

/// <summary>
/// 把一帧绿幕吸积盘缩放到固定剪影，并在接缝处和开头帧做混合。
/// 输出仍是不透明的 <c>#00FF00</c> 绿幕，交给现有的抠像，不预抠成透明图。
/// </summary>
public static class AccretionDiskCompositor
{
    public static void Normalize(
        ReadOnlySpan<byte> source,
        int sourceWidth,
        int sourceHeight,
        int sourceStride,
        float scale,
        float centerX,
        float centerY,
        Span<byte> destination,
        int destinationWidth,
        int destinationHeight,
        int destinationStride)
    {
        if (sourceWidth <= 1
            || sourceHeight <= 1
            || destinationWidth <= 0
            || destinationHeight <= 0
            || sourceStride < sourceWidth * 4
            || destinationStride < destinationWidth * 4)
        {
            return;
        }

        if (scale < 1e-3f || float.IsNaN(scale) || float.IsInfinity(scale))
        {
            scale = 1f;
        }

        if (float.IsNaN(centerX) || float.IsInfinity(centerX))
        {
            centerX = 0.5f;
        }

        if (float.IsNaN(centerY) || float.IsInfinity(centerY))
        {
            centerY = 0.5f;
        }

        for (var y = 0; y < destinationHeight; y++)
        {
            var destV = (y + 0.5f) / destinationHeight;
            DiskLoopFraming.MapToSource(0.5f, destV, scale, centerX, centerY, out _, out var sourceV);
            var row = y * destinationStride;
            for (var x = 0; x < destinationWidth; x++)
            {
                var destU = (x + 0.5f) / destinationWidth;
                DiskLoopFraming.MapToSource(destU, 0.5f, scale, centerX, centerY, out var sourceU, out _);
                var offset = row + x * 4;
                if ((uint)offset + 3 >= (uint)destination.Length)
                {
                    return;
                }

                if (sourceU < 0f || sourceV < 0f || sourceU > 1f || sourceV > 1f)
                {
                    WriteGreen(destination, offset);
                    continue;
                }

                SampleBilinear(source, sourceWidth, sourceHeight, sourceStride, sourceU, sourceV, destination, offset);
            }
        }
    }

    public static void Lerp(ReadOnlySpan<byte> from, ReadOnlySpan<byte> toward, float amount, Span<byte> destination)
    {
        var count = Math.Min(destination.Length, Math.Min(from.Length, toward.Length));
        var blend = Math.Clamp(amount, 0f, 1f);
        for (var i = 0; i < count; i++)
        {
            destination[i] = (byte)(from[i] + (toward[i] - from[i]) * blend);
        }
    }

    private static void SampleBilinear(
        ReadOnlySpan<byte> source,
        int width,
        int height,
        int stride,
        float u,
        float v,
        Span<byte> destination,
        int offset)
    {
        var x = u * (width - 1);
        var y = v * (height - 1);
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var x1 = Math.Min(x0 + 1, width - 1);
        var y1 = Math.Min(y0 + 1, height - 1);
        if (x0 < 0)
        {
            x0 = 0;
        }

        if (y0 < 0)
        {
            y0 = 0;
        }

        if (x0 >= width)
        {
            x0 = width - 1;
        }

        if (y0 >= height)
        {
            y0 = height - 1;
        }

        var fx = x - x0;
        var fy = y - y0;
        var i00 = y0 * stride + x0 * 4;
        var i10 = y0 * stride + x1 * 4;
        var i01 = y1 * stride + x0 * 4;
        var i11 = y1 * stride + x1 * 4;
        if (i11 + 3 >= source.Length || i00 < 0)
        {
            WriteGreen(destination, offset);
            return;
        }

        for (var channel = 0; channel < 4; channel++)
        {
            var top = source[i00 + channel] + (source[i10 + channel] - source[i00 + channel]) * fx;
            var bottom = source[i01 + channel] + (source[i11 + channel] - source[i01 + channel]) * fx;
            var value = top + (bottom - top) * fy;
            destination[offset + channel] = (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
        }
    }

    private static void WriteGreen(Span<byte> destination, int offset)
    {
        destination[offset] = 0;
        destination[offset + 1] = 255;
        destination[offset + 2] = 0;
        destination[offset + 3] = 255;
    }
}
