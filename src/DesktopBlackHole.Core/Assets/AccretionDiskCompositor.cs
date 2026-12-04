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

        var maxSrcX = sourceWidth - 1;
        var maxSrcY = sourceHeight - 1;
        var invDestW = 1f / destinationWidth;
        var invDestH = 1f / destinationHeight;

        for (var y = 0; y < destinationHeight; y++)
        {
            var destV = (y + 0.5f) * invDestH;
            var sourceV = centerY + (destV - 0.5f) * scale;
            var row = y * destinationStride;
            if (row + destinationWidth * 4 > destination.Length)
            {
                return;
            }

            if (sourceV < 0f || sourceV > 1f)
            {
                for (var x = 0; x < destinationWidth; x++)
                {
                    WriteGreen(destination, row + x * 4);
                }

                continue;
            }

            var sy = sourceV * maxSrcY;
            var y0 = Math.Clamp((int)MathF.Floor(sy), 0, maxSrcY);
            var y1 = Math.Min(y0 + 1, maxSrcY);
            var fy = sy - y0;
            var srcRow0 = y0 * sourceStride;
            var srcRow1 = y1 * sourceStride;

            for (var x = 0; x < destinationWidth; x++)
            {
                var destU = (x + 0.5f) * invDestW;
                var sourceU = centerX + (destU - 0.5f) * scale;
                var offset = row + x * 4;

                if (sourceU < 0f || sourceU > 1f)
                {
                    WriteGreen(destination, offset);
                    continue;
                }

                var sx = sourceU * maxSrcX;
                var x0 = Math.Clamp((int)MathF.Floor(sx), 0, maxSrcX);
                var x1 = Math.Min(x0 + 1, maxSrcX);
                var fx = sx - x0;
                var i00 = srcRow0 + x0 * 4;
                var i10 = srcRow0 + x1 * 4;
                var i01 = srcRow1 + x0 * 4;
                var i11 = srcRow1 + x1 * 4;
                if (i11 + 3 >= source.Length || i00 < 0)
                {
                    WriteGreen(destination, offset);
                    continue;
                }

                for (var channel = 0; channel < 4; channel++)
                {
                    var top = source[i00 + channel] + (source[i10 + channel] - source[i00 + channel]) * fx;
                    var bottom = source[i01 + channel] + (source[i11 + channel] - source[i01 + channel]) * fx;
                    var value = top + (bottom - top) * fy;
                    destination[offset + channel] = (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
                }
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

    private static void WriteGreen(Span<byte> destination, int offset)
    {
        destination[offset] = 0;
        destination[offset + 1] = 255;
        destination[offset + 2] = 0;
        destination[offset + 3] = 255;
    }
}
