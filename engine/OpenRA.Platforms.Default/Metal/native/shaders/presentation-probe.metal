#include <metal_stdlib>
using namespace metal;
struct ProbeVertex { float4 position [[position]]; float2 uv; };
vertex ProbeVertex nh_probe_vertex(uint id [[vertex_id]])
{
    // Top-left is texture origin. Metal NDC Y points up; UV Y points down.
    const float2 positions[3] = { float2(-1, 1), float2(-1, -3), float2(3, 1) };
    const float2 uv[3] = { float2(0, 0), float2(0, 2), float2(2, 0) };
    return { float4(positions[id], 0, 1), uv[id] };
}
fragment float4 nh_probe_fragment(ProbeVertex in [[stage_in]], texture2d<float> source [[texture(0)]])
{
    constexpr sampler nearest(coord::normalized, address::clamp_to_edge, filter::nearest);
    return source.sample(nearest, in.uv);
}
