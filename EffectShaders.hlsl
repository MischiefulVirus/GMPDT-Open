cbuffer Parameters : register(b0)
{
    int2 Size;
    int Radius;
    int Vertical;
    float Threshold;
    int StartY;
    int EndY;
    int Padding;
    int4 MotionOffsets[101];
};

Texture2D<uint> PackedSource : register(t0);
Texture2D<float4> FloatSource : register(t0);
RWTexture2D<uint> PackedResult : register(u0);
RWTexture2D<float4> FloatResult : register(u0);

uint4 Unpack(uint pixel)
{
    return (pixel >> uint4(0, 8, 16, 24)) & 255;
}

uint Pack(uint4 channels)
{
    return channels.x | (channels.y << 8) | (channels.z << 16) | (channels.w << 24);
}

int2 ClampPosition(int2 xy)
{
    return clamp(xy, int2(0, 0), Size - 1);
}

float4 PremultipliedSample(int2 xy)
{
    float4 pixel = Unpack(PackedSource[clamp(xy, int2(0, 0), int2(Radius, Vertical) - 1)]);
    return float4(pixel.xyz * pixel.w, pixel.w);
}

[numthreads(16, 8, 1)]
void ResizePremultiplied(uint2 id : SV_DispatchThreadID)
{
    if (any(id >= (uint2)Size)) return;
    float2 position = (float2(id) + 0.5) * float2(Radius, Vertical) / float2(Size) - 0.5;
    int2 start = int2(floor(position));
    float2 weight = frac(position);
    float4 top = lerp(PremultipliedSample(start), PremultipliedSample(start + int2(1, 0)), weight.x);
    float4 bottom = lerp(PremultipliedSample(start + int2(0, 1)), PremultipliedSample(start + 1), weight.x);
    float4 pixel = lerp(top, bottom, weight.y);
    PackedResult[id] = pixel.w <= 0.5 ? 0 :
        Pack(uint4(clamp(floor(float4(pixel.xyz / pixel.w, pixel.w) + 0.5), 0.0, 255.0)));
}

[numthreads(16, 8, 1)]
void Box(uint2 id : SV_DispatchThreadID)
{
    if (any(id >= (uint2)Size)) return;
    int2 xy = int2(id);
    int2 direction = Vertical ? int2(0, 1) : int2(1, 0);
    uint4 sum = 0;
    for (int offset = -Radius; offset <= Radius; offset++)
        sum += Unpack(PackedSource[ClampPosition(xy + direction * offset)]);
    PackedResult[xy] = Pack(sum / (2 * Radius + 1));
}

[numthreads(16, 8, 1)]
void Premultiply(uint2 id : SV_DispatchThreadID)
{
    if (any(id >= (uint2)Size)) return;
    float4 channels = Unpack(PackedSource[id]);
    FloatResult[id] = float4(channels.xyz * (channels.w / 255.0), channels.w);
}

// Each group stages the row or column segment and its halo once.
groupshared float4 BlurTile[128 + 2 * 60];

[numthreads(128, 1, 1)]
void GaussianPass(uint2 group : SV_GroupID, uint lane : SV_GroupIndex)
{
    int2 start = Vertical ? int2(group.y, group.x * 128) : int2(group.x * 128, group.y);
    int2 direction = Vertical ? int2(0, 1) : int2(1, 0);
    for (int i = (int)lane; i < 128 + 2 * Radius; i += 128)
        BlurTile[i] = FloatSource[ClampPosition(start + direction * (i - Radius))];
    GroupMemoryBarrierWithGroupSync();
    int2 xy = start + direction * (int)lane;
    if (any(xy >= Size)) return;

    float4 sum = 0;
    for (int offset = 0; offset <= 2 * Radius; offset++)
        sum += BlurTile[lane + offset];
    FloatResult[xy] = sum * (1.0 / (2 * Radius + 1));
}

[numthreads(16, 8, 1)]
void Unpremultiply(uint2 id : SV_DispatchThreadID)
{
    if (any(id >= (uint2)Size)) return;
    float4 channels = FloatSource[id];
    PackedResult[id] = channels.w < 0.5 ? 0 :
        Pack((uint4)clamp(float4(channels.xyz * (255.0 / channels.w), channels.w) + 0.5, 0.0, 255.0));
}

int SurfaceLuminance(uint4 channels)
{
    return channels.x * 114 + channels.y * 587 + channels.z * 299;
}

[numthreads(16, 8, 1)]
void Surface(uint2 id : SV_DispatchThreadID)
{
    int2 xy = int2(id.x, id.y + StartY);
    if (xy.x >= Size.x || xy.y >= EndY) return;

    uint4 center = Unpack(PackedSource[xy]);
    int luma = SurfaceLuminance(center);
    int limit = (int)Threshold * 1000;
    uint4 sum = 0;
    uint count = 0;
    for (int dy = -Radius; dy <= Radius; dy++)
    {
        for (int dx = -Radius; dx <= Radius; dx++)
        {
            uint4 sampleColor = Unpack(PackedSource[ClampPosition(xy + int2(dx, dy))]);
            if (abs(SurfaceLuminance(sampleColor) - luma) > limit) continue;
            sum += sampleColor;
            count++;
        }
    }
    PackedResult[xy] = Pack(count == 0 ? center : sum / count);
}

[numthreads(16, 8, 1)]
void Motion(uint2 id : SV_DispatchThreadID)
{
    if (any(id >= (uint2)Size)) return;
    uint4 sum = 0;
    for (int sampleIndex = 0; sampleIndex <= Radius; sampleIndex++)
        sum += Unpack(PackedSource[ClampPosition(int2(id) + MotionOffsets[sampleIndex].xy)]);
    PackedResult[id] = Pack(sum / (Radius + 1));
}


cbuffer GradientParameters : register(b1)
{
    uint2 GradientSize;
    uint GradientMode;
    uint HasSelection;
    float2 GradientOrigin;
    float2 GradientStep;
    float2 GradientAxis;
    float GradientInverseLength;
    uint GradientStart;
    uint GradientEnd;
};

Texture2D<uint> GradientSelection : register(t1);

uint4 GradientLerp(uint4 from, uint4 to, uint amount)
{
    return (from * (255 - amount) + to * amount) / 255;
}

uint4 GradientOver(uint4 background, uint4 color)
{
    if (color.w == 0) return background;
    if (background.w == 0 || color.w == 255) return color;
    precise float sa = color.w / 255.0;
    precise float da = background.w / 255.0;
    precise float alpha = sa + da * (1 - sa);
    precise float3 rgb = (color.xyz * sa + background.xyz * da * (1 - sa)) / alpha;
    return uint4(min((uint3)(rgb + 0.5), 255), (uint)(alpha * 255 + 0.5));
}

[numthreads(16, 8, 1)]
void Gradient(uint2 id : SV_DispatchThreadID)
{
    if (any(id >= GradientSize)) return;
    uint basePixel = PackedSource[id];
    uint selection = HasSelection ? GradientSelection[id] : 255;
    if (selection == 0)
    {
        PackedResult[id] = basePixel;
        return;
    }

    precise float2 p = GradientOrigin + float2(id) * GradientStep;
    precise float along = p.x * GradientAxis.x + p.y * GradientAxis.y;
    float t = along;
    if (GradientMode == 1) t = abs(along);
    else if (GradientMode == 2)
        t = abs(along) + abs(-p.x * GradientAxis.y + p.y * GradientAxis.x);
    else if (GradientMode == 3) t = length(p) * GradientInverseLength;

    uint amount = (uint)(saturate(t) * 255 + 0.5);
    uint4 color = GradientLerp(Unpack(GradientStart), Unpack(GradientEnd), amount);
    uint4 background = Unpack(basePixel);
    uint4 result = GradientOver(background, color);
    PackedResult[id] = Pack(selection == 255 ? result : GradientLerp(background, result, selection));
}
