// 引力透镜着色器（爱因斯坦 1/r 偏折 + 史瓦西强场压缩 + 克尔微弱拖拽 + NASA 纯黑底/绿幕双兼容吸积盘）。
// 仅做视觉呈现，不移动或删除任何文件。

Texture2D scene : register(t0);
SamplerState sceneSampler : register(s0);
Texture2D accretion : register(t1);
SamplerState accretionSampler : register(s1);

cbuffer Lens : register(b0)
{
    float2 holeCenterUv;
    float eventHorizon;
    float warpRadius;
    float strength;
    float aspect;
    float hasAccretion;
    float hasScene;
    float time;
    float isBlackBackdrop;
    float pad1;
    float pad2;
};

static const float EinsteinScale = 0.85;
static const float StrongFieldScale = 0.28;
static const float StrongFieldSoftening = 0.16;
static const float MaxPullRatio = 0.90;
static const float FrameDragStrength = 0.24;

float2 Rotate2D(float2 v, float angle)
{
    float s = sin(angle);
    float c = cos(angle);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

float2 DistortUv(float2 uv, float strengthScale)
{
    if (strength <= 0.0 || warpRadius <= 0.0)
    {
        return uv;
    }

    float2 delta = uv - holeCenterUv;
    delta.x *= aspect;
    float r = length(delta);
    if (r >= warpRadius || r < eventHorizon * 0.65 || r < 1e-6)
    {
        return uv;
    }

    float2 dir = delta / r;
    float horizon = max(eventHorizon, 1e-5);
    float span = max(warpRadius - horizon * 0.65, 1e-5);
    float normalizedDist = saturate((r - horizon * 0.65) / span);
    float envelope = 1.0 - smoothstep(0.0, 1.0, normalizedDist);

    float einstein = (horizon * horizon) / max(r, horizon);
    float nearHorizon = max(0.0, r - horizon * 0.65) / horizon;
    float strongField = horizon * StrongFieldScale * log(1.0 + 1.0 / (nearHorizon + StrongFieldSoftening));
    float rawPull = strength * strengthScale * (einstein * EinsteinScale + strongField) * envelope;
    float pull = min(rawPull, r * MaxPullRatio);

    float2 bent = delta - dir * pull;

    // 轻微克尔参考系拖拽，让靠近黑洞的壁纸/图标顺着吸积盘旋转方向弯出优雅弧线
    float dragFalloff = pow(horizon / max(r, horizon), 2.4) * envelope;
    bent = Rotate2D(bent, strength * FrameDragStrength * dragFalloff);

    bent.x /= max(aspect, 1e-6);
    return holeCenterUv + bent;
}

float KeyGreenAlpha(float4 color)
{
    float excess = color.g - max(color.r, color.b);
    float key = smoothstep(0.08, 0.32, excess);
    return color.a * (1.0 - key);
}

float3 DespillGreen(float3 color)
{
    float limit = max(color.r, color.b);
    color.g = min(color.g, limit);
    return color;
}

void vs_main(uint id : SV_VertexID, out float4 position : SV_Position, out float2 uv : TEXCOORD0)
{
    uv = float2((id << 1) & 2, id & 2);
    position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
}

float4 main(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 delta = uv - holeCenterUv;
    delta.x *= aspect;
    float r = length(delta);

    if (r >= warpRadius)
    {
        return float4(0, 0, 0, 0);
    }

    float fade = 1.0 - smoothstep(warpRadius * 0.86, warpRadius, r);

    // NASA 黑洞中央阴影半径略小于点击半径（约 0.72 倍），让细锐光子环和正面吸积盘自然露出。
    float shadowRadius = isBlackBackdrop > 0.5 ? eventHorizon * 0.74 : eventHorizon;
    float shadowEdge = smoothstep(shadowRadius - 0.008, shadowRadius + 0.012, r);
    float4 color = float4(0, 0, 0, 1.0 - shadowEdge);

    if (hasScene > 0.5 && shadowEdge > 0.001)
    {
        float2 bent = saturate(DistortUv(uv, 1.0));
        float3 sceneRgb = scene.Sample(sceneSampler, bent).rgb;

        // 接近黑洞阴影处做轻微引力暗边，自然融入中心深黑
        float limbShade = lerp(0.30, 1.0, smoothstep(shadowRadius, shadowRadius * 1.55, r));
        color.rgb = sceneRgb * limbShade * shadowEdge;
        color.a = max(color.a, fade);
    }

    if (hasAccretion > 0.5)
    {
        float2 diskUv = 0.5 + delta / max(warpRadius, 1e-5) * 0.5;
        if (diskUv.x >= 0.0 && diskUv.x <= 1.0 && diskUv.y >= 0.0 && diskUv.y <= 1.0)
        {
            float4 disk = accretion.Sample(accretionSampler, diskUv);
            float diskAlpha = 0.0;
            if (isBlackBackdrop > 0.5)
            {
                // NASA 纯黑背景：按像素亮度做平滑抠透明，无绿边、无灰框，炽热等离子体直接融在真实桌面上。
                float peak = max(disk.r, max(disk.g, disk.b));
                diskAlpha = smoothstep(0.025, 0.28, peak) * fade;
                // 略微提亮高光通透感，保留超算渲染的炽金与橙红层次
                disk.rgb = saturate(disk.rgb * 1.12);
            }
            else
            {
                diskAlpha = KeyGreenAlpha(disk) * fade;
                disk.rgb = DespillGreen(disk.rgb);
            }

            if (diskAlpha > 1e-4)
            {
                float outAlpha = diskAlpha + color.a * (1.0 - diskAlpha);
                float3 outPremul = disk.rgb * diskAlpha + color.rgb * color.a * (1.0 - diskAlpha);
                color.rgb = outPremul / max(outAlpha, 1e-4);
                color.a = outAlpha;
            }
        }
    }

    color.rgb *= color.a;
    return color;
}
