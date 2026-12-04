// 引力透镜占位着色器。
// 合成壳每帧把黑洞中心、事件视界和弯曲半径写进 LensParameters。
// 接入时替换 DistortUv，对 scene（壁纸 + 附近图标）做紫外坐标弯曲。
// 吸积盘贴图从 assets/accretion-disk 取样，不要在着色器里删除文件。
// 这一版是恒等映射，方便 dxc / fxc 先编过，再换真正的透镜公式。

Texture2D scene : register(t0);
SamplerState sceneSampler : register(s0);

cbuffer Lens : register(b0)
{
    float2 holeCenterUv;
    float eventHorizon;
    float warpRadius;
    float strength;
    float aspect;
    float2 pad;
};

float2 DistortUv(float2 uv)
{
    // 占位：不弯曲。队友替换这里。
    return uv;
}

float4 main(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 bent = DistortUv(uv);
    return scene.Sample(sceneSampler, bent);
}
