#include <metal_stdlib>
using namespace metal;

// float4 slots have the same explicit 16-byte layout in C#, C and MSL.
struct NHConstants { float4 value[32]; };
struct NHCombinedVertex {
    float3 position [[attribute(0)]];
    float4 texcoord [[attribute(1)]];
    uint attributes [[attribute(2)]];
    float4 tint [[attribute(3)]];
};
struct NHCombinedVaryings {
    float4 position [[position]];
    float4 texcoord;
    float4 tint;
    float palette [[flat]];
    float4 channelMask [[flat]];
    float4 depthMask [[flat]];
    uint channel [[flat]];
    uint atlas [[flat]];
    uint depthAtlas [[flat]];
};
struct NHCombinedResult {
    float4 color [[color(0)]];
    float depth [[depth(any)]];
};

float4 nh_channel_mask(uint channel)
{
    switch (channel) {
        case 7: return float4(0, 0, 0, 1);
        case 5: return float4(0, 0, 1, 0);
        case 3: return float4(0, 1, 0, 0);
        case 2: return float4(1);
        case 1: return float4(1, 0, 0, 0);
        default: return float4(0);
    }
}

vertex NHCombinedVaryings nh_combined_vertex(NHCombinedVertex input [[stage_in]],
    constant NHConstants &constants [[buffer(1)]])
{
    NHCombinedVaryings output;
    float3 clip = (input.position - constants.value[0].xyz) * constants.value[1].xyz + constants.value[2].xyz;
    output.position = float4(clip.x, clip.y * constants.value[31].x, (clip.z + 1) * .5, 1);
    output.texcoord = input.texcoord;
    output.tint = input.tint;
    output.channel = input.attributes & 7;
    output.channelMask = nh_channel_mask(output.channel);
    output.depthMask = nh_channel_mask((input.attributes >> 3) & 7);
    output.atlas = (input.attributes >> 6) & 7;
    output.depthAtlas = (input.attributes >> 9) & 7;
    output.palette = float(input.attributes >> 16) / constants.value[3].x;
    return output;
}

float3 nh_rgb_to_hsv(float3 color)
{
    float4 k = float4(0, -1.0 / 3.0, 2.0 / 3.0, -1);
    float4 p = color.g < color.b ? float4(color.bg, k.wz) : float4(color.gb, k.xy);
    float4 q = color.r < p.x ? float4(p.xyw, color.r) : float4(color.r, p.yzx);
    float d = q.x - min(q.w, q.y);
    return float3(abs(q.z + (q.w - q.y) / (6 * d + 1e-10)), d / (q.x + 1e-10), q.x);
}
float3 nh_hsv_to_rgb(float3 color)
{
    float3 p = abs(fract(color.xxx + float3(1, 2.0 / 3.0, 1.0 / 3.0)) * 6 - 3);
    return color.z * mix(float3(1), clamp(p - 1, 0.0, 1.0), color.y);
}
float nh_srgb_to_linear(float color)
{
    return color <= .04045 ? color / 12.92 : pow((color + .055) / 1.055, 2.4);
}
float nh_linear_to_srgb(float color)
{
    return color <= .0031308 ? color * 12.92 : 1.055 * pow(color, 1.0 / 2.4) - .055;
}
float4 nh_shift_color(float4 color, float palette, texture2d<float> shifts, sampler filtering)
{
    float4 range = shifts.sample(filtering, float2(.25, palette));
    float4 shift = shifts.sample(filtering, float2(.75, palette));
    float3 linear = color.a * float3(nh_srgb_to_linear(color.r / color.a),
        nh_srgb_to_linear(color.g / color.a), nh_srgb_to_linear(color.b / color.a));
    float3 hsv = nh_rgb_to_hsv(linear);
    if (hsv.r > range.r && range.g >= hsv.r) {
        float3 shifted = nh_hsv_to_rgb(float3(hsv.r + shift.r, clamp(hsv.g + shift.g, 0.0, 1.0),
            hsv.b * clamp(shift.b, 0.0, 1.0))) / color.a;
        color = color.a * float4(nh_linear_to_srgb(shifted.r), nh_linear_to_srgb(shifted.g),
            nh_linear_to_srgb(shifted.b), 1);
    }
    return color;
}

fragment NHCombinedResult nh_combined_fragment(NHCombinedVaryings input [[stage_in]],
    constant NHConstants &constants [[buffer(1)]],
    array<texture2d<float>, 10> textures [[texture(0)]],
    array<sampler, 10> filtering [[sampler(0)]])
{
    float2 coords = input.texcoord.xy;
    bool paletted = (input.channel & 1) != 0;
    bool pixelScaling = constants.value[4].w > .5;
    float4 color = float4(0);
    if (pixelScaling) {
        float2 size = float2(textures[input.atlas].get_width(), textures[input.atlas].get_height());
        float2 uv = coords * size;
        float2 offset = fract(uv);
        float2 pixelsPerTexel = 1.0 / float2(dfdx(uv.x), dfdy(uv.y) * -constants.value[31].x);
        float2 interpolation = clamp(offset * 1.43 * pixelsPerTexel, 0.0, .5) +
            clamp((offset - 1) * 1.43 * pixelsPerTexel + .5, 0.0, .5);
        coords = (floor(coords * size) + interpolation) / size;
        if (paletted) {
            float2 position = coords * size - .5;
            float2 blend = fract(position);
            float2 topLeft = (floor(position) + .5) / size;
            float2 pixel = 1.0 / size;
            float4 a = textures[input.atlas].sample(filtering[input.atlas], topLeft);
            float4 b = textures[input.atlas].sample(filtering[input.atlas], topLeft + float2(pixel.x, 0));
            float4 c = textures[input.atlas].sample(filtering[input.atlas], topLeft + float2(0, pixel.y));
            float4 d = textures[input.atlas].sample(filtering[input.atlas], topLeft + pixel);
            float4 ca = textures[8].sample(filtering[8], float2(dot(a, input.channelMask), input.palette));
            float4 cb = textures[8].sample(filtering[8], float2(dot(b, input.channelMask), input.palette));
            float4 cc = textures[8].sample(filtering[8], float2(dot(c, input.channelMask), input.palette));
            float4 cd = textures[8].sample(filtering[8], float2(dot(d, input.channelMask), input.palette));
            color = mix(mix(ca, cb, blend.x), mix(cc, cd, blend.x), blend.y);
        }
    }
    if (!(pixelScaling && paletted)) {
        float4 sample = textures[input.atlas].sample(filtering[input.atlas], coords);
        if (paletted)
            color = textures[8].sample(filtering[8], float2(dot(sample, input.channelMask), input.palette));
        else if (input.channel == 0)
            color = input.texcoord;
        else
            color = sample;
    }
    if (color.a == 0) discard_fragment();
    if (!paletted && input.palette > 0)
        color = nh_shift_color(color, input.palette, textures[9], filtering[9]);
    float depth = input.position.z;
    if (length(input.depthMask) > 0)
        depth += constants.value[4].z * dot(textures[input.depthAtlas].sample(
            filtering[input.depthAtlas], input.texcoord.zw), input.depthMask);
    if (constants.value[4].x > .5) {
        float intensity = 1 - clamp(constants.value[5].x * depth - .5 * constants.value[5].x -
            constants.value[5].y + .5, 0.0, 1.0);
        color = float4(float3(intensity), 1);
    } else if (input.tint.a < 0)
        color = float4(input.tint.rgb, -input.tint.a);
    else
        color *= input.tint;
    return { color, depth };
}
