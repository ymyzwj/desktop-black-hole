using DesktopBlackHole.Core.Lens;

namespace DesktopBlackHole.App;

/// <summary>与 HLSL 相同的 CPU 透镜。没有 D3D 设备时使用，也便于在这台 Linux 构建机上编过。</summary>
internal static class SoftwareLensRenderer
{
    public static void Render(
        byte[] destination,
        int width,
        int height,
        int destStride,
        byte[]? scene,
        int sceneStride,
        byte[]? accretion,
        int accretionWidth,
        int accretionHeight,
        int accretionStride,
        float centerU,
        float centerV,
        float eventHorizon,
        float warpRadius,
        float strength,
        float aspect,
        float time)
    {
        var hasScene = scene is { Length: > 0 } && sceneStride >= width * 4;
        var hasAccretion = accretion is { Length: > 0 } && accretionWidth > 0 && accretionHeight > 0;

        Parallel.For(0, height, y =>
        {
            var v = (y + 0.5f) / height;
            var destRow = y * destStride;
            for (var x = 0; x < width; x++)
            {
                var u = (x + 0.5f) / width;
                var dx = (u - centerU) * aspect;
                var dy = v - centerV;
                var r = MathF.Sqrt(dx * dx + dy * dy);
                var offset = destRow + x * 4;

                if (r >= warpRadius)
                {
                    Write(destination, offset, 0, 0, 0, 0);
                    continue;
                }

                var fade = 1f - LensUvWarp.Smoothstep(warpRadius * 0.92f, warpRadius, r);
                float b = 0, g = 0, red = 0, a = fade;

                if (r < eventHorizon)
                {
                    Write(destination, offset, 0, 0, 0, 255);
                    continue;
                }

                if (hasScene)
                {
                    var bent = LensUvWarp.DistortUv(u, v, centerU, centerV, eventHorizon, warpRadius, strength, aspect);
                    SampleBilinear(scene!, width, height, sceneStride, bent.U, bent.V, out b, out g, out red, out _);
                    a = fade;
                }

                if (hasAccretion)
                {
                    var diskU = 0.5f + dx / MathF.Max(warpRadius, 1e-5f) * 0.5f;
                    var diskV = 0.5f + dy / MathF.Max(warpRadius, 1e-5f) * 0.5f;
                    var spun = LensUvWarp.RotateDiskUv(diskU, diskV, time);
                    SampleBilinear(accretion!, accretionWidth, accretionHeight, accretionStride, spun.U, spun.V, out var db, out var dg, out var dr, out var da);
                    da = LensUvWarp.KeyGreenAlpha(dr, dg, db, da);
                    LensUvWarp.DespillGreen(ref dr, ref dg, ref db);
                    red = Lerp(red, dr, da);
                    g = Lerp(g, dg, da);
                    b = Lerp(b, db, da);
                    a = MathF.Max(a, da * fade);
                }
                else
                {
                    ProceduralDisk(r, dx, dy, eventHorizon, warpRadius, time, out var db, out var dg, out var dr, out var da);
                    red = Lerp(red, dr, da);
                    g = Lerp(g, dg, da);
                    b = Lerp(b, db, da);
                    a = MathF.Max(a, da * fade);
                }

                // 预乘 alpha，写入 Pbgra32。
                Write(destination, offset, b * a, g * a, red * a, a);
            }
        });
    }

    private static void ProceduralDisk(
        float r,
        float dx,
        float dy,
        float eventHorizon,
        float warpRadius,
        float time,
        out float b,
        out float g,
        out float red,
        out float a)
    {
        var diskInner = eventHorizon * 1.02f;
        var diskOuter = Lerp(eventHorizon, warpRadius, 0.62f);
        var ring = LensUvWarp.Smoothstep(diskInner - 0.01f, diskInner + 0.015f, r) *
                   (1f - LensUvWarp.Smoothstep(diskOuter - 0.02f, diskOuter, r));
        var ang = MathF.Atan2(dy, dx);
        var swirl = 0.5f + 0.5f * MathF.Sin(ang * 3f + time * 1.6f + r * 40f);
        var doppler = 0.45f + 0.55f * Math.Clamp(0.5f + 0.5f * MathF.Sin(ang + time * 0.4f), 0f, 1f);
        red = Lerp(1f, 1f, swirl);
        g = Lerp(0.35f, 0.82f, swirl);
        b = Lerp(0.05f, 0.40f, swirl);
        var boost = 1.4f + doppler;
        red *= boost;
        g *= boost;
        b *= boost;
        var photon = 1f - LensUvWarp.Smoothstep(0f, 0.03f, MathF.Abs(r - eventHorizon * 1.02f));
        red += 1f * photon * 0.8f;
        g += 0.85f * photon * 0.8f;
        b += 0.55f * photon * 0.8f;
        a = MathF.Max(ring * 0.95f, photon * 0.8f);
    }

    private static void SampleBilinear(
        byte[] source,
        int width,
        int height,
        int stride,
        float u,
        float v,
        out float b,
        out float g,
        out float r,
        out float a)
    {
        u = Math.Clamp(u, 0f, 1f) * (width - 1);
        v = Math.Clamp(v, 0f, 1f) * (height - 1);
        var x0 = (int)MathF.Floor(u);
        var y0 = (int)MathF.Floor(v);
        var x1 = Math.Min(x0 + 1, width - 1);
        var y1 = Math.Min(y0 + 1, height - 1);
        var fx = u - x0;
        var fy = v - y0;
        Read(source, stride, x0, y0, out var b00, out var g00, out var r00, out var a00);
        Read(source, stride, x1, y0, out var b10, out var g10, out var r10, out var a10);
        Read(source, stride, x0, y1, out var b01, out var g01, out var r01, out var a01);
        Read(source, stride, x1, y1, out var b11, out var g11, out var r11, out var a11);
        b = Lerp(Lerp(b00, b10, fx), Lerp(b01, b11, fx), fy);
        g = Lerp(Lerp(g00, g10, fx), Lerp(g01, g11, fx), fy);
        r = Lerp(Lerp(r00, r10, fx), Lerp(r01, r11, fx), fy);
        a = Lerp(Lerp(a00, a10, fx), Lerp(a01, a11, fx), fy);
    }

    private static void Read(byte[] source, int stride, int x, int y, out float b, out float g, out float r, out float a)
    {
        var i = y * stride + x * 4;
        b = source[i] / 255f;
        g = source[i + 1] / 255f;
        r = source[i + 2] / 255f;
        a = source[i + 3] / 255f;
    }

    private static void Write(byte[] dest, int offset, float b, float g, float r, float a)
    {
        dest[offset] = ToByte(b);
        dest[offset + 1] = ToByte(g);
        dest[offset + 2] = ToByte(r);
        dest[offset + 3] = ToByte(a);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);
}
