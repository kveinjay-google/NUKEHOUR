#include <metal_stdlib>
using namespace metal;
struct NHPostConstants { float4 value[32]; };
struct NHPostVertex { float2 position [[attribute(0)]]; };
struct NHTexturedVertex {
    float2 position [[attribute(0)]];
    float2 texcoord [[attribute(1)]];
};
struct NHPostVaryings { float4 position [[position]]; float2 texcoord; };
vertex NHPostVaryings nh_post_vertex(NHPostVertex input [[stage_in]],
    constant NHPostConstants &constants [[buffer(1)]])
{
    return { float4(input.position.x, input.position.y * constants.value[31].x, .5, 1), float2(0) };
}
vertex NHPostVaryings nh_vortex_vertex(NHTexturedVertex input [[stage_in]],
    constant NHPostConstants &constants [[buffer(1)]])
{
    float2 position = (input.position + constants.value[0].xy - constants.value[1].xy) *
        constants.value[2].xy + constants.value[3].xy;
    return { float4(position.x, position.y * constants.value[31].x, .5, 1), input.texcoord };
}
float2 nh_gl_fragment_position(float4 position, constant NHPostConstants &constants)
{
    return float2(position.x, constants.value[31].x > 0 ? constants.value[31].y - position.y : position.y);
}
float nh_luminance(float4 color)
{
    return .5 * (min(color.r, min(color.g, color.b)) + max(color.r, max(color.g, color.b)));
}
float4 nh_effect_color(float effect, float4 color)
{
    if (effect > 1.5) return float4(float3(nh_luminance(color)), color.a);
    if (effect > .5) return float4(0, 0, 0, color.a);
    return color;
}
fragment float4 nh_tint_fragment(NHPostVaryings input [[stage_in]],
    constant NHPostConstants &constants [[buffer(1)]], texture2d<float> world [[texture(0)]])
{
    float4 color = world.read(uint2(nh_gl_fragment_position(input.position, constants)));
    return float4(constants.value[0].xyz, color.a) * color;
}
fragment float4 nh_flash_fragment(NHPostVaryings input [[stage_in]],
    constant NHPostConstants &constants [[buffer(1)]], texture2d<float> world [[texture(0)]])
{
    float4 color = world.read(uint2(nh_gl_fragment_position(input.position, constants)));
    return mix(color, float4(constants.value[0].xyz, color.a), constants.value[1].x);
}
fragment float4 nh_chronoshift_fragment(NHPostVaryings input [[stage_in]],
    constant NHPostConstants &constants [[buffer(1)]], texture2d<float> world [[texture(0)]])
{
    float4 color = world.read(uint2(nh_gl_fragment_position(input.position, constants)));
    return mix(color, float4(float3(nh_luminance(color)), color.a), constants.value[0].x);
}
fragment float4 nh_menufade_fragment(NHPostVaryings input [[stage_in]],
    constant NHPostConstants &constants [[buffer(1)]], texture2d<float> world [[texture(0)]])
{
    float4 color = world.read(uint2(nh_gl_fragment_position(input.position, constants)));
    return mix(nh_effect_color(constants.value[0].y, color),
        nh_effect_color(constants.value[0].x, color), constants.value[0].z);
}
fragment float4 nh_vortex_fragment(NHPostVaryings input [[stage_in]],
    constant NHPostConstants &constants [[buffer(1)]],
    texture2d<float> vortex [[texture(0)]], texture2d<float> world [[texture(1)]],
    sampler filtering [[sampler(0)]])
{
    float4 sample = vortex.sample(filtering, input.texcoord);
    if (sample.r > .055) discard_fragment();
    float2 delta = (sample.bg - .5) * 256;
    float fraction = 16 * sample.r + .0625;
    // GLSL texelFetch outside the image is undefined. Metal's zero result is
    // used at that boundary, with signed coordinates checked before conversion.
    int2 location = int2(nh_gl_fragment_position(input.position, constants) + delta);
    if (any(location < 0) || location.x >= int(world.get_width()) || location.y >= int(world.get_height()))
        return float4(0);
    return world.read(uint2(location)) * float4(fraction, fraction, fraction, 1);
}
