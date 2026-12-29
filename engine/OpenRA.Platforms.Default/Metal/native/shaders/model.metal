#include <metal_stdlib>
using namespace metal;
struct NHModelConstants { float4 value[32]; };
struct NHModelVertex {
    float3 position [[attribute(0)]];
    float4 texcoord [[attribute(1)]];
    float2 metadata [[attribute(2)]];
};
struct NHModelVaryings {
    float4 position [[position]];
    float4 texcoord;
    float4 channelMask;
    float4 normalsMask;
};
float4 nh_model_mask(float channel)
{
    if (channel > 0) return channel > .5 ? float4(1, 0, 0, 0) : float4(0, 1, 0, 0);
    return channel < -.5 ? float4(0, 0, 0, 1) : float4(0, 0, 1, 0);
}
vertex NHModelVaryings nh_model_vertex(NHModelVertex input [[stage_in]],
    constant NHModelConstants &constants [[buffer(1)]])
{
    NHModelVaryings output;
    float4x4 view(constants.value[0], constants.value[1], constants.value[2], constants.value[3]);
    float4x4 transform(constants.value[4], constants.value[5], constants.value[6], constants.value[7]);
    float4 position = view * transform * float4(input.position, 1);
    output.position = float4(position.x, position.y * constants.value[31].x, (position.z + position.w) * .5, position.w);
    output.texcoord = input.texcoord;
    output.channelMask = nh_model_mask(input.metadata.x);
    output.normalsMask = nh_model_mask(input.metadata.y);
    return output;
}
fragment float4 nh_model_fragment(NHModelVaryings input [[stage_in]],
    constant NHModelConstants &constants [[buffer(1)]],
    texture2d<float> diffuse [[texture(0)]], texture2d<float> palette [[texture(1)]],
    sampler diffuseFilter [[sampler(0)]], sampler paletteFilter [[sampler(1)]])
{
    float4 sample = diffuse.sample(diffuseFilter, input.texcoord.xy);
    float4 color = palette.sample(paletteFilter, float2(dot(sample, input.channelMask),
        (constants.value[8].x + .5) / constants.value[8].z));
    if (color.a < .01) discard_fragment();
    float4 normalSample = diffuse.sample(diffuseFilter, input.texcoord.zw);
    float4 normal = 2 * palette.sample(paletteFilter, float2(dot(normalSample, input.normalsMask),
        (constants.value[8].y + .5) / constants.value[8].z)) - 1;
    float3 intensity = constants.value[10].xyz + constants.value[11].xyz *
        max(dot(normal, constants.value[9]), 0.0);
    return float4(intensity * color.rgb, color.a);
}
