using DesktopBlackHole.Core.Lens;

namespace DesktopBlackHole.App;

/// <summary>与 HLSL 相同的 CPU 透镜（爱因斯坦/史瓦西弯曲 + 克尔拖拽 + 吸积盘自转）。没有 D3D 设备时使用。</summary>
internal static class SoftwareLensRenderer
{
    private const float FrameDragStrength = 0.34f;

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
        var safeWarp = MathF.Max(warpRadius, 1e-5f);
        var safeHorizon = MathF.Max(eventHorizon, 1e-5f);
        var safeAspect = MathF.Max(aspect, 1e-6f);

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

                var fade = 1f - LensUvWarp.Smoothstep(warpRadius * 0.88f, warpRadius, r);
                var horizonEdge = LensUvWarp.Smoothstep(eventHorizon - 0.006f, eventHorizon + 0.006f, r);
                float b = 0, g = 0, red = 0, a = 1f - horizonEdge;

                if (hasScene && horizonEdge > 0.001f)
                {
                    var bent = LensUvWarp.DistortUv(u, v, centerU, centerV, eventHorizon, warpRadius, strength, aspect);
                    var bdx = (bent.U - centerU) * aspect;
                    var bdy = bent.V - centerV;
                    var span = MathF.Max(warpRadius - safeHorizon, 1e-5f);
                    var envelope = 1f - LensUvWarp.Smoothstep(0f, 1f, Math.Clamp((r - safeHorizon) / span, 0f, 1f));
                    var dragAngle = strength * FrameDragStrength * MathF.Pow(safeHorizon / MathF.Max(r, safeHorizon), 2.3f) * envelope;
                    var ds = MathF.Sin(dragAngle);
                    var dc = MathF.Cos(dragAngle);
                    var dragU = centerU + (bdx * dc - bdy * ds) / safeAspect;
                    var dragV = centerV + (bdx * ds + bdy * dc);

                    SampleBilinear(scene!, width, height, sceneStride, dragU, dragV, out var sb, out var sg, out var sr, out _);
                    var gravityShade = Lerp(0.28f, 1f, LensUvWarp.Smoothstep(eventHorizon, eventHorizon * 1.42f, r));
                    red = sr * gravityShade * horizonEdge;
                    g = sg * gravityShade * horizonEdge;
                    b = sb * gravityShade * horizonEdge;
                    a = MathF.Max(a, fade);
                }

                var ang = MathF.Atan2(dy, dx);
                var photonDist = (r - eventHorizon * 1.04f) / MathF.Max(eventHorizon * 0.085f, 1e-4f);
                var photonAlpha = MathF.Exp(-photonDist * photonDist) * 0.52f * (0.65f + 0.35f * MathF.Sin(ang - time * 1.85f)) * fade;
                red = MathF.Min(1f, red + 1f * photonAlpha);
                g = MathF.Min(1f, g + 0.78f * photonAlpha);
                b = MathF.Min(1f, b + 0.42f * photonAlpha);
                a = MathF.Max(a, photonAlpha);

                if (hasAccretion)
                {
                    var diskU = 0.5f + dx / safeWarp * 0.5f;
                    var diskV = 0.5f + dy / safeWarp * 0.5f;
                    if (diskU >= 0f && diskU <= 1f && diskV >= 0f && diskV <= 1f)
                    {
                        SampleBilinear(accretion!, accretionWidth, accretionHeight, accretionStride, diskU, diskV, out var db, out var dg, out var dr, out var da);
                        da = LensUvWarp.KeyGreenAlpha(dr, dg, db, da);
                        LensUvWarp.DespillGreen(ref dr, ref dg, ref db);
                        var shimmer = 0.92f + 0.14f * MathF.Sin(ang * 2f - time * 2.6f + r * 26f);
                        dr = MathF.Min(1f, dr * shimmer);
                        dg = MathF.Min(1f, dg * shimmer);
                        db = MathF.Min(1f, db * shimmer);
                        var diskAlpha = da * fade;
                        red = Lerp(red, dr, diskAlpha);
                        g = Lerp(g, dg, diskAlpha);
                        b = Lerp(b, db, diskAlpha);
                        a = MathF.Max(a, diskAlpha);
                    }
                }
                else if (horizonEdge > 0.001f)
                {
                    ProceduralDisk(r, dx, dy, eventHorizon, warpRadius, time, out var db, out var dg, out var dr, out var da);
                    var diskAlpha = da * fade * horizonEdge;
                    red = Lerp(red, dr, diskAlpha);
                    g = Lerp(g, dg, diskAlpha);
                    b = Lerp(b, db, diskAlpha);
                    a = MathF.Max(a, diskAlpha);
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
        var diskOuter = Lerp(eventHorizon, warpRadius, 0.68f);
        var ring = LensUvWarp.Smoothstep(diskInner - 0.01f, diskInner + 0.015f, r) *
                   (1f - LensUvWarp.Smoothstep(diskOuter - 0.03f, diskOuter, r));
        var ang = MathF.Atan2(dy, dx);
        var swirl = 0.5f + 0.5f * MathF.Sin(ang * 3f - time * 2.2f + r * 42f);
        var doppler = 0.45f + 0.55f * Math.Clamp(0.5f + 0.5f * MathF.Sin(ang - time * 0.9f), 0f, 1f);
        red = 1f;
        g = Lerp(0.35f, 0.82f, swirl);
        b = Lerp(0.05f, 0.40f, swirl);
        var boost = 1.4f + doppler;
        red *= boost;
        g *= boost;
        b *= boost;
        var photon = 1f - LensUvWarp.Smoothstep(0f, 0.03f, MathF.Abs(r - eventHorizon * 1.03f));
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
