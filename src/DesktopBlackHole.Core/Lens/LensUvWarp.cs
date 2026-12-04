namespace DesktopBlackHole.Core.Lens;

/// <summary>
/// 与 <c>GravitationalLens.hlsl</c> 中 <c>DistortUv</c> 相同的爱因斯坦/史瓦西引力透镜弯曲公式。
/// 结合弱场 1/r 爱因斯坦偏折与近视界对数强场压缩，半径按视口高度归一化，并用 aspect 保持圆形。
/// </summary>
public static class LensUvWarp
{
    /// <summary>弱场爱因斯坦 1/r 偏折强度系数。</summary>
    public const float EinsteinScale = 0.85f;

    /// <summary>近光子球史瓦西强场对数压缩系数。</summary>
    public const float StrongFieldScale = 0.28f;

    /// <summary>近视界对数项软化偏置，避免 r → eventHorizon 发散。</summary>
    public const float StrongFieldSoftening = 0.16f;

    /// <summary>最大径向拉扯比例上限，防止光线穿过奇点反转撕裂。</summary>
    public const float MaxPullRatio = 0.92f;

    /// <summary>兼容旧常量引用。</summary>
    public const float HorizonSoftening = 0.18f;

    /// <summary>兼容旧常量引用。</summary>
    public const float PullScale = 0.9f;

    /// <summary>兼容旧常量引用。</summary>
    public const float WarpFalloffStart = 0.85f;

    public readonly record struct Uv(float U, float V);

    public static void ToShaderParameters(
        LensParameters parameters,
        int viewportWidth,
        int viewportHeight,
        out float centerU,
        out float centerV,
        out float eventHorizon,
        out float warpRadius,
        out float strength,
        out float aspect)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var width = Math.Max(viewportWidth, 1);
        var height = Math.Max(viewportHeight, 1);
        aspect = width / (float)height;
        centerU = (float)(parameters.CenterX / width);
        centerV = (float)(parameters.CenterY / height);
        eventHorizon = (float)(parameters.EventHorizonRadius / height);
        warpRadius = (float)(parameters.WarpRadius / height);
        strength = (float)parameters.Strength;
    }

    public static float Radius(float u, float v, float centerU, float centerV, float aspect)
    {
        var dx = (u - centerU) * aspect;
        var dy = v - centerV;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// 把目标像素的 UV 映射到 scene 贴图的取样 UV。
    /// 视界内由呈现端涂黑或叠吸积盘，这里返回恒等坐标。
    /// 弯曲半径之外或 strength 为 0 时不弯曲。
    /// </summary>
    public static Uv DistortUv(
        float u,
        float v,
        float centerU,
        float centerV,
        float eventHorizon,
        float warpRadius,
        float strength,
        float aspect)
    {
        if (strength <= 0 || warpRadius <= 0)
        {
            return new Uv(u, v);
        }

        var dx = (u - centerU) * aspect;
        var dy = v - centerV;
        var r = MathF.Sqrt(dx * dx + dy * dy);
        if (r >= warpRadius || r < eventHorizon || r < 1e-6f)
        {
            return new Uv(u, v);
        }

        var invR = 1f / r;
        var dirX = dx * invR;
        var dirY = dy * invR;
        var horizon = MathF.Max(eventHorizon, 1e-5f);
        var span = MathF.Max(warpRadius - horizon, 1e-5f);
        var normalizedDist = Math.Clamp((r - horizon) / span, 0f, 1f);
        var envelope = 1f - Smoothstep(0f, 1f, normalizedDist);

        // 爱因斯坦 1/r 弱场偏折 + 史瓦西近视界对数强场压缩，外沿平滑衰减至 0。
        var einstein = (horizon * horizon) / MathF.Max(r, horizon);
        var nearHorizon = MathF.Max(0f, r - horizon) / horizon;
        var strongField = horizon * StrongFieldScale * MathF.Log(1f + 1f / (nearHorizon + StrongFieldSoftening));
        var rawPull = strength * (einstein * EinsteinScale + strongField) * envelope;
        var pull = MathF.Min(rawPull, r * MaxPullRatio);

        var bentX = dx - dirX * pull;
        var bentY = dy - dirY * pull;
        return new Uv(centerU + SafeDivide(bentX, aspect), centerV + bentY);
    }

    public static float Smoothstep(float edge0, float edge1, float x)
    {
        var span = edge1 - edge0;
        if (MathF.Abs(span) < 1e-8f)
        {
            return x < edge1 ? 0f : 1f;
        }

        var t = Math.Clamp((x - edge0) / span, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Google Flow 绿幕按 <c>#00FF00</c> 抠像。
    /// 按绿色超出红/蓝通道的程度做软抠，避免硬阈值在边缘留下残绿。
    /// 来源已有透明度时先尊重 alpha。
    /// </summary>
    public static float KeyGreenAlpha(float red, float green, float blue, float sourceAlpha = 1f)
    {
        if (sourceAlpha <= 0f)
        {
            return 0f;
        }

        var excess = green - MathF.Max(red, blue);
        var key = Smoothstep(0.10f, 0.35f, excess);
        return sourceAlpha * (1f - key);
    }

    /// <summary>
    /// 把半透明边缘里剩下的绿溢去掉，避免抠完还带一圈绿边。
    /// </summary>
    public static void DespillGreen(ref float red, ref float green, ref float blue)
    {
        var limit = MathF.Max(red, blue);
        if (green > limit)
        {
            green = limit;
        }
    }

    private static float SafeDivide(float value, float aspect)
    {
        return aspect < 1e-6f ? value : value / aspect;
    }
}
