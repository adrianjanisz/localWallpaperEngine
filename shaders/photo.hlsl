// Animates a still photo: drifting clouds, cloud shadows, ground dust, glowing lights, rain and a slight 3D shift.
// It takes three passes, so each frame only works out what moves:
//   still    once per monitor: the photo at exactly the monitor's size
//   effects  every frame at quarter size: everything soft (shadows, dust, glow, distance)
//   ps       every frame: the still, plus those effects, the clouds and the rain

cbuffer Frame : register(b0)
{
    float2 uvScale;    float2 uvOffset;     // the part of the photo this monitor shows
    float2 photoSize;  float2 screenSize;
    float  horizon;    float  cloudAmount;  float shade;       float dust;
    float  cloudPhase; float  swirlPhase;   float shadowPhase; float breathe;
    float4 dustPhase;
    float3 dustColor;  float  glow;
    float3 lightColor; int    lightCount;
    float4 lights[8];                       // xy = position (uv), z = radius (fraction of the photo's height)
    float4 rain;                            // x = amount, yzw = how far each layer of drops has fallen
    float2 tilt;       float  cloudReach;   float flare;
};

Texture2D photo   : register(t0);
Texture2D skyMask : register(t1);
Texture2D plate   : register(t2);  // the sky alone, with everything in front painted out
Texture2D noise   : register(t3);
Texture2D scene   : register(t4);  // r = subject, g = nearness
Texture2D still_  : register(t5);  // rgb = photo, a = sky
Texture2D effects_: register(t6);  // r = brightness, g = dust, b = glow, a = nearness
SamplerState mirrored : register(s0);
SamplerState wrapped  : register(s1);

static const float RestDepth = 0.35;  // what stays put while nearer and farther things shift

struct V { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

V vs(uint id : SV_VertexID)
{
    V o;
    float2 t = float2((id << 1) & 2, id & 2);
    o.pos = float4(t * float2(2, -2) + float2(-1, 1), 0, 1);
    o.uv = t * uvScale + uvOffset;
    return o;
}

// Catmull-Rom filtering in five taps: keeps a photo crisp when it is enlarged or shifted by part of a pixel.
float4 Crisp(Texture2D t, float2 size, float2 uv)
{
    float2 p = uv * size;
    float2 c = floor(p - 0.5) + 0.5;
    float2 f = p - c;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2;
    float2 t0 = (c - 1.0) / size, t3 = (c + 2.0) / size, t12 = (c + w2 / w12) / size;
    float4 sum = t.SampleLevel(mirrored, float2(t12.x, t0.y), 0) * w12.x * w0.y
               + t.SampleLevel(mirrored, float2(t0.x, t12.y), 0) * w0.x * w12.y
               + t.SampleLevel(mirrored, t12, 0) * w12.x * w12.y
               + t.SampleLevel(mirrored, float2(t3.x, t12.y), 0) * w3.x * w12.y
               + t.SampleLevel(mirrored, float2(t12.x, t3.y), 0) * w12.x * w3.y;
    return saturate(sum / (w12.x * w0.y + w0.x * w12.y + w12.x * w12.y + w3.x * w12.y + w12.x * w3.y));
}

// Averages everything that lands in one screen pixel, so thin lines don't break up when a photo is shrunk.
float4 Shrunk(Texture2D t, float2 uv, int taps)
{
    float4 sum = 0;
    [loop] for (int y = 0; y < taps; y++)
        [loop] for (int x = 0; x < taps; x++)
            sum += t.SampleLevel(mirrored, uv + ((float2(x, y) + 0.5) / taps - 0.5) * uvScale / screenSize, 0);
    return sum / (taps * taps);
}

float4 Fit(Texture2D t, float2 uv, int taps)
{
    float2 shrink = uvScale * photoSize / screenSize;
    [branch] if (max(shrink.x, shrink.y) > 1.25) return Shrunk(t, uv, taps);
    return Crisp(t, photoSize, uv);
}

float4 still(V i) : SV_Target
{
    return float4(Fit(photo, i.uv, 4).rgb, Shrunk(skyMask, i.uv, 2).r);
}

float4 video(V i) : SV_Target
{
    return float4(Fit(photo, i.uv, 2).rgb, 1);
}

float4 effects(V i) : SV_Target
{
    // The picture's border stays put, or the mouse would pull in what lies beyond it.
    float2 at = (i.uv - uvOffset) / uvScale, border = min(at, 1.0 - at);
    float near = lerp(RestDepth, scene.SampleLevel(mirrored, i.uv, 0).g, smoothstep(0.0, 0.07, min(border.x * 1.8, border.y)));
    float2 uv = i.uv + tilt * (near - RestDepth);
    float subject = scene.SampleLevel(mirrored, uv, 0).r;

    // Broad, soft shadows crossing the scene in the same direction as the clouds.
    float s = noise.SampleLevel(wrapped, uv * float2(0.30, 0.55) - float2(shadowPhase, 0), 3).r;
    float light = 1.0 + (s - 0.5) * 2.0 * shade;

    float haze = 0;
    float band = smoothstep(0.50, 0.60, uv.y) * (1.0 - smoothstep(0.84, 1.0, uv.y));
    [branch] if (band * dust > 0.001)
    {
        float2 g = float2(uv.x, uv.y * 2.6);
        float d1 = noise.SampleLevel(wrapped, g * 0.55 - dustPhase.xy, 1).g;
        float d2 = noise.SampleLevel(wrapped, g * 1.35 - dustPhase.zw, 1).b;
        haze = smoothstep(0.42, 0.85, d1 * 0.65 + d2 * 0.35) * band * (1.0 - subject) * dust;
    }

    float aspect = photoSize.x / photoSize.y, shine = 0, pool = 0;
    [loop] for (int n = 0; n < lightCount; n++)
    {
        float2 d = (uv - lights[n].xy) * float2(aspect, 1.0) / lights[n].z;
        float r = length(d);
        shine += (exp(-r * r * 0.55) * 0.55 + exp(-r * 0.75) * 0.40) * (1.0 - smoothstep(6.0, 9.0, r));
        // Bright lights also streak sideways, like in a camera lens, and light up the ground in front.
        shine += flare * (exp(-abs(d.x) * 0.16 - d.y * d.y * 5.0) * 0.22 + exp(-r * 0.28) * 0.10);
        float2 g = (d - float2(0, 12)) / float2(13, 5);
        pool += exp(-dot(g, g));
    }
    float pulse = lerp(0.25 + 0.3 * flare, 1.0, breathe);
    light += flare * pool * pulse * (1.0 - subject) * 0.16;
    return float4(light, haze, shine * glow * pulse, near);
}

// Two copies of the sky slide along the wind and trade places while each is invisible,
// so the clouds keep moving forever without drifting away from the original photo.
float3 MovingSky(float2 uv)
{
    float height = saturate(1.0 - uv.y / horizon);
    float2 swirl = noise.SampleLevel(wrapped, uv * float2(0.9, 1.3) + swirlPhase, 1).rg - 0.5;
    float2 wind = (float2(0.085, 0.006) * lerp(0.35, 1.0, height) + swirl * float2(0.05, 0.035)) * cloudReach;

    float stagger = noise.SampleLevel(wrapped, uv * 0.6, 2).b * 0.7;
    float a = frac(cloudPhase + stagger);
    float b = frac(a + 0.5);
    float wa = 1.0 - abs(2.0 * a - 1.0);
    float wb = 1.0 - wa;

    float3 ca = plate.SampleLevel(mirrored, uv - wind * (a - 0.5), 0).rgb;
    float3 cb = plate.SampleLevel(mirrored, uv - wind * (b - 0.5), 0).rgb;
    // Averaging two skies flattens contrast; put it back around the local mean.
    float3 mean = plate.SampleLevel(mirrored, uv, 5).rgb;
    return mean + (wa * (ca - mean) + wb * (cb - mean)) / sqrt(wa * wa + wb * wb);
}

float2 Random(uint2 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * 1664525u; v.y += v.x * 1664525u;
    v ^= v >> 16;
    v.x += v.y * 1664525u; v.y += v.x * 1664525u;
    v ^= v >> 16;
    return float2(v & 0xffff) / 65535.0;
}

// One layer of falling streaks. Rows repeat every 256, so the fall can wrap around without a jump.
float Streaks(float2 p, float2 cells, float fallen, float width, float share, uint layer)
{
    p.x += p.y * 0.09;  // the wind leans every drop the same way
    float column = p.x * cells.x;
    uint c = (uint)(int)floor(column) + 1000u;
    float row = p.y * cells.y - fallen + 512.0 + Random(uint2(c, layer)).x * 64.0;
    float2 r = Random(uint2(c, ((uint)floor(row) & 255u) + layer * 977u));
    float across = abs(frac(column) - 0.2 - 0.6 * r.y) / cells.x * screenSize.y;
    float along = frac(row);
    return (r.x < share) * saturate(width - across) * smoothstep(0.0, 0.45, along) * (1.0 - smoothstep(0.5, 0.62, along));
}

float4 ps(V i) : SV_Target
{
    float2 at = i.pos.xy / screenSize;
    float4 fx = effects_.SampleLevel(mirrored, at, 0);
    float2 shift = tilt * (fx.a - RestDepth);
    float2 uv = i.uv + shift;
    float4 picture;
    [branch] if (any(abs(tilt) > 1e-5)) picture = Crisp(still_, screenSize, at + shift / uvScale);
    else picture = still_.Load(int3(i.pos.xy, 0));

    float3 col = picture.rgb;
    [branch] if (picture.a > 0.003)
        col += (MovingSky(uv) - plate.SampleLevel(mirrored, uv, 0).rgb) * picture.a * cloudAmount;
    col = lerp(col * lerp(fx.r, 1.0, picture.a), dustColor, fx.g);

    [branch] if (rain.x > 0)
    {
        // Overcast first, so the lights and the drops stand out.
        float grey = dot(col, float3(0.299, 0.587, 0.114));
        col = lerp(col, grey * float3(0.90, 1.0, 1.10), 0.45 * rain.x) * (1.0 - 0.26 * rain.x);
        float2 p = i.pos.xy / screenSize.y;
        float size = screenSize.y / 1080.0;
        float drops = Streaks(p, float2(90, 5), rain.y, 1.3 * size, 0.40 * rain.x, 1u) * 0.9
                    + Streaks(p + 0.37, float2(170, 8), rain.z, 1.1 * size, 0.45 * rain.x, 2u) * 0.6
                    + Streaks(p + 0.71, float2(300, 13), rain.w, 1.0 * size, 0.50 * rain.x, 3u) * 0.4;
        col += drops * (float3(0.17, 0.19, 0.21) + lightColor * fx.b * 1.2);
    }

    col += lightColor * fx.b * saturate(1.0 - col * 0.6);

    // A touch of noise hides colour banding in the soft gradients.
    float grain = frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715))));
    return float4(col + (grain - 0.5) / 255.0, 1);
}
