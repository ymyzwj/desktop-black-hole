namespace DesktopBlackHole.Core.Lens;

/// <summary>
/// 与 <c>GravitationalLens.hlsl</c> 中 <c>DistortUv</c> 相同的紫外弯曲公式。
/// 半径按视口高度归一化，并用 aspect（宽/高）保持事件视界为圆。
/// </summary>
public static class LensUvWarp
{
    /// <summary>与着色器中的视界项一致，避免近处发散。</summary>
    public const float HorizonSoftening = 0.18f;

    /// <summary>默认强度下朝中心的取样拉力。</summary>
    public const float PullScale = 0.9f;

    /// <summary>弯曲在最外沿平滑收回，避免和未扭曲桌面之间出现硬边。</summary>
    public const float WarpFalloffStart = 0.85f;

    /// <summary>
    /// 透镜不透明度从弯曲半径的这里开始淡出，到弯曲半径处完全透明。
    /// 与 <c>GravitationalLens.hlsl</c> 里的 <c>EdgeFadeStart</c> 保持一致。
    /// 必须明显早于 1，否则淡出贴在窗口矩形上会被切成硬边。
    /// </summary>
    public const float EdgeFadeStart = 0.62f;

    public readonly record struct Uv(float U, float V);

    /// <summary>弯曲区域外沿的透明度。1 为不透明，0 为完全让出桌面。</summary>
    public static float EdgeFade(float radius, float warpRadius)
    {
        if (warpRadius <= 0f || float.IsNaN(warpRadius) || float.IsInfinity(warpRadius) || float.IsNaN(radius))
        {
            return 0f;
        }

        if (radius >= warpRadius)
        {
            return 0f;
        }

        var start = warpRadius * EdgeFadeStart;
        if (radius <= start)
        {
            return 1f;
        }

        return 1f - Smoothstep(start, warpRadius, radius);
    }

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

    /// <summary>
    /// 把 DIP 里的透镜参数换算成物理像素。着色器按渲染目标的物理尺寸归一化，
    /// 如果直接拿 DIP 去除以物理宽高，150% 缩放下中心会跑到 (1/3, 1/3)，半径也会缩小。
    /// </summary>
    public static LensParameters ScaleToPhysicalPixels(
        LensParameters parameters,
        int dipWidth,
        int dipHeight,
        int physicalWidth,
        int physicalHeight)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var scaleX = physicalWidth / (double)Math.Max(dipWidth, 1);
        var scaleY = physicalHeight / (double)Math.Max(dipHeight, 1);
        return new LensParameters
        {
            CenterX = parameters.CenterX * scaleX,
            CenterY = parameters.CenterY * scaleY,
            EventHorizonRadius = parameters.EventHorizonRadius * scaleY,
            WarpRadius = parameters.WarpRadius * scaleY,
            Strength = parameters.Strength,
        };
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
        var warp = strength * (horizon * horizon) / (r * r + horizon * horizon * HorizonSoftening);
        warp *= 1f - Smoothstep(warpRadius * WarpFalloffStart, warpRadius, r);
        var pull = warp * horizon * PullScale;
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
