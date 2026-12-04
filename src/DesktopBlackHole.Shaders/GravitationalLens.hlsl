// 引力透镜着色器。
// 合成壳每帧把黑洞中心、事件视界和弯曲半径写进 Lens。
// DistortUv 对 scene（壁纸 + 附近图标）做紫外坐标弯曲。
// 视界内输出黑色；若提供吸积盘贴图（可带 #00FF00 绿幕），在视界外叠加上去。
// 弯曲半径之外不改变 UV；strength 为 0 时不弯曲。着色器不会删除文件。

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
    float3 pad;
};

static const float HorizonSoftening = 0.18;
static const float PullScale = 0.9;
static const float WarpFalloffStart = 0.85;

float2 DistortUv(float2 uv)
{
    if (strength <= 0.0 || warpRadius <= 0.0)
    {
        return uv;
    }

    float2 delta = uv - holeCenterUv;
    delta.x *= aspect;
    float r = length(delta);
    if (r >= warpRadius || r < eventHorizon || r < 1e-6)
    {
        return uv;
    }

    float2 dir = delta / r;
    float horizon = max(eventHorizon, 1e-5);
    float warp = strength * (horizon * horizon) / (r * r + horizon * horizon * HorizonSoftening);
    warp *= 1.0 - smoothstep(warpRadius * WarpFalloffStart, warpRadius, r);
    float pull = warp * horizon * PullScale;
    float2 bent = delta - dir * pull;
    bent.x /= max(aspect, 1e-6);
    return holeCenterUv + bent;
}

float KeyGreenAlpha(float4 color)
{
    float excess = color.g - max(color.r, color.b);
    float key = smoothstep(0.10, 0.35, excess);
    return color.a * (1.0 - key);
}

float3 DespillGreen(float3 color)
{
    float limit = max(color.r, color.b);
    color.g = min(color.g, limit);
    return color;
}

float4 ProceduralDisk(float r, float2 delta)
{
    float diskInner = eventHorizon * 1.02;
    float diskOuter = lerp(eventHorizon, warpRadius, 0.62);
    float ring = smoothstep(diskInner - 0.01, diskInner + 0.015, r) *
                 smoothstep(diskOuter, diskOuter - 0.02, r);
    float ang = atan2(delta.y, delta.x);
    float swirl = 0.5 + 0.5 * sin(ang * 3.0 + time * 1.6 + r * 40.0);
    float doppler = 0.45 + 0.55 * saturate(0.5 + 0.5 * sin(ang + time * 0.4));
    float3 diskCol = lerp(float3(1.00, 0.35, 0.05), float3(1.00, 0.82, 0.40), swirl);
    diskCol *= (1.4 + doppler);
    float photon = smoothstep(0.03, 0.0, abs(r - eventHorizon * 1.02));
    float3 rgb = diskCol * ring + float3(1.0, 0.85, 0.55) * photon * 0.8;
    float alpha = max(ring * 0.95, photon * 0.8);
    return float4(rgb, alpha);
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

    float fade = 1.0 - smoothstep(warpRadius * 0.92, warpRadius, r);
    float4 color = float4(0, 0, 0, fade);

    if (r < eventHorizon)
    {
        return float4(0, 0, 0, 1);
    }

    if (hasScene > 0.5)
    {
        float2 bent = DistortUv(uv);
        float4 sceneColor = scene.Sample(sceneSampler, saturate(bent));
        sceneColor.a = 1.0;
        color = sceneColor;
        color.a *= fade;
    }

    if (hasAccretion > 0.5)
    {
        float2 diskUv = 0.5 + delta / max(warpRadius, 1e-5) * 0.5;
        // 与 LensUvWarp.DiskSpinRadiansPerSecond 保持一致，让静帧和循环视频都会转。
        float spin = time * 0.7;
        float ca = cos(spin);
        float sa = sin(spin);
        float2 p = diskUv - 0.5;
        diskUv = saturate(0.5 + float2(p.x * ca - p.y * sa, p.x * sa + p.y * ca));
        float4 disk = accretion.Sample(accretionSampler, diskUv);
        disk.a = KeyGreenAlpha(disk);
        disk.rgb = DespillGreen(disk.rgb);
        color.rgb = lerp(color.rgb, disk.rgb, disk.a);
        color.a = max(color.a, disk.a * fade);
    }
    else
    {
        float4 disk = ProceduralDisk(r, delta);
        color.rgb = lerp(color.rgb, disk.rgb, disk.a);
        color.a = max(color.a, disk.a * fade);
    }

    color.rgb *= color.a;
    return color;
}
