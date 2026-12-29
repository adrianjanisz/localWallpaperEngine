// Animates a still photo: drifting clouds, cloud shadows, ground dust and glowing lights.
// Everything is added on top of the untouched photo, so still areas stay exactly as shot.

cbuffer Frame : register(b0)
{
    float2 uvScale;    float2 uvOffset;
    float2 texSize;    float  time;       float horizon;
    float  cloudSpeed; float  cloudAmount; float shade;  float dust;
    float3 dustColor;  float  glow;
    float3 lightColor; int    lightCount;
    float4 lights[8];  // xy = position (uv), z = radius (fraction of image height)
};

Texture2D photo : register(t0);
Texture2D plate : register(t1);  // the sky alone, with everything in front painted out
Texture2D masks : register(t2);  // r = sky, g = subject
Texture2D noise : register(t3);
SamplerState mirrored : register(s0);
SamplerState wrapped  : register(s1);

struct V { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

V vs(uint id : SV_VertexID)
{
    V o;
    float2 t = float2((id << 1) & 2, id & 2);
    o.pos = float4(t * float2(2, -2) + float2(-1, 1), 0, 1);
    o.uv = t * uvScale + uvOffset;
    return o;
}

// Catmull-Rom filtering in five taps: keeps the photo crisp when a big monitor enlarges it.
float3 SamplePhoto(float2 uv)
{
    float2 p = uv * texSize;
    float2 c = floor(p - 0.5) + 0.5;
    float2 f = p - c;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2;
    float2 t0 = (c - 1.0) / texSize, t3 = (c + 2.0) / texSize, t12 = (c + w2 / w12) / texSize;
    float4 s = 0;
    s += float4(photo.SampleLevel(mirrored, float2(t12.x, t0.y), 0).rgb, 1) * w12.x * w0.y;
    s += float4(photo.SampleLevel(mirrored, float2(t0.x, t12.y), 0).rgb, 1) * w0.x * w12.y;
    s += float4(photo.SampleLevel(mirrored, t12, 0).rgb, 1) * w12.x * w12.y;
    s += float4(photo.SampleLevel(mirrored, float2(t3.x, t12.y), 0).rgb, 1) * w3.x * w12.y;
    s += float4(photo.SampleLevel(mirrored, float2(t12.x, t3.y), 0).rgb, 1) * w12.x * w3.y;
    return saturate(s.rgb / s.a);
}

// Two copies of the sky slide along the wind and trade places while each is invisible,
// so the clouds keep moving forever without drifting away from the original photo.
float3 MovingSky(float2 uv)
{
    float height = saturate(1.0 - uv.y / horizon);
    float2 swirl = noise.SampleLevel(wrapped, uv * float2(0.9, 1.3) + time * 0.0006, 1).rg - 0.5;
    float2 wind = float2(0.085, 0.006) * lerp(0.35, 1.0, height) + swirl * float2(0.05, 0.035);

    float stagger = noise.SampleLevel(wrapped, uv * 0.6, 2).b * 0.7;
    float a = frac(time * cloudSpeed / 38.0 + stagger);
    float b = frac(a + 0.5);
    float wa = 1.0 - abs(2.0 * a - 1.0);
    float wb = 1.0 - wa;

    float3 ca = plate.SampleLevel(mirrored, uv - wind * (a - 0.5), 0).rgb;
    float3 cb = plate.SampleLevel(mirrored, uv - wind * (b - 0.5), 0).rgb;
    // Averaging two skies flattens contrast; put it back around the local mean.
    float3 mean = plate.SampleLevel(mirrored, uv, 5).rgb;
    return mean + (wa * (ca - mean) + wb * (cb - mean)) / sqrt(wa * wa + wb * wb);
}

float4 ps(V i) : SV_Target
{
    float2 uv = i.uv;
    float3 col = SamplePhoto(uv);
    float2 m = masks.SampleLevel(mirrored, uv, 0).rg;

    [branch] if (m.r > 0.003)
        col += (MovingSky(uv) - plate.SampleLevel(mirrored, uv, 0).rgb) * m.r * cloudAmount;

    // Broad, soft shadows crossing the scene in the same direction as the clouds.
    float s = noise.SampleLevel(wrapped, uv * float2(0.30, 0.55) - float2(time * 0.0042, 0), 3).r;
    col *= 1.0 + (s - 0.5) * 2.0 * shade * (1.0 - m.r);

    float band = smoothstep(0.50, 0.60, uv.y) * (1.0 - smoothstep(0.84, 1.0, uv.y));
    [branch] if (band * dust > 0.001)
    {
        float2 g = float2(uv.x, uv.y * 2.6);
        float d1 = noise.SampleLevel(wrapped, g * 0.55 - float2(time * 0.0105, time * 0.0008), 1).g;
        float d2 = noise.SampleLevel(wrapped, g * 1.35 - float2(time * 0.0190, -time * 0.0011), 1).b;
        float d = smoothstep(0.42, 0.85, d1 * 0.65 + d2 * 0.35) * band * (1.0 - m.g);
        col = lerp(col, dustColor, d * dust);
    }

    float aspect = texSize.x / texSize.y;
    float breathe = 0.5 + 0.5 * sin(time * 0.75);
    [loop] for (int n = 0; n < lightCount; n++)
    {
        float r = length((uv - lights[n].xy) * float2(aspect, 1.0)) / lights[n].z;
        [branch] if (r < 9.0)
        {
            float halo = exp(-r * r * 0.55) * 0.55 + exp(-r * 0.75) * 0.40;
            halo *= 1.0 - smoothstep(6.0, 9.0, r);
            col += lightColor * halo * glow * lerp(0.25, 1.0, breathe) * (1.0 - col * 0.6);
        }
    }

    // A touch of noise hides colour banding in the soft gradients.
    float grain = frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715))));
    return float4(col + (grain - 0.5) / 255.0, 1);
}
