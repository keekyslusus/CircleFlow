sampler2D input : register(s0);

float2 BoxSize : register(c0);
float2 BoxOrigin : register(c1);
float Padding : register(c2);
float ZoomScale : register(c3);
float Time : register(c4);
float4 AccentColor : register(c5);
float4 DotTint : register(c6);
float Fade : register(c7);

static const float DOT_SPACING = 6.0;
static const float DOT_SIZE = 1.1;
static const float CURL_STRENGTH = 3.0;
static const float DOT_REACH = 46.0;
static const float GLOW_WIDTH = 22.0;
static const float INTENSITY = 0.95;
static const float CORNER_RADIUS = 14.0;
static const float CURL_FREQ = 0.0135;
static const float WAVE_FREQ = 0.024;
static const float R45 = 0.70710678;

float3 valueNoiseCurl(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float2 du = 6.0 * f * (1.0 - f);

    float4 seeds = float4(
        dot(i, float2(127.1, 311.7)),
        dot(i + float2(1.0, 0.0), float2(127.1, 311.7)),
        dot(i + float2(0.0, 1.0), float2(127.1, 311.7)),
        dot(i + float2(1.0, 1.0), float2(127.1, 311.7)));
    float4 h = frac(sin(seeds) * 43758.5453) * 2.0 - 1.0;

    float k0 = h.x;
    float k1 = h.y - h.x;
    float k2 = h.z - h.x;
    float k3 = h.x - h.y - h.z + h.w;

    float val = k0 + k1 * u.x + k2 * u.y + k3 * u.x * u.y;
    float2 grad = du * float2(k1 + k3 * u.y, k2 + k3 * u.x);
    return float3(val, grad.y, -grad.x);
}

float sdRoundedBox(float2 p, float2 halfSize, float radius)
{
    float r = min(radius, min(halfSize.x, halfSize.y));
    float2 q = abs(p) - (halfSize - float2(r, r));
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

float2 curlOffset(float2 posDip, float2 drift, float maxAmp)
{
    float2 c = valueNoiseCurl(posDip * CURL_FREQ + drift).yz * CURL_STRENGTH;
    float len = length(c);
    return c * min(1.0, maxAmp / max(0.0001, len));
}

float evalCurlDotField(float2 pDip, float t)
{
    float maxAmp = DOT_SPACING * 1.65;
    float2 drift = float2(-t * 0.42, t * 0.24);

    float2 d0 = curlOffset(pDip, drift, maxAmp);
    float2 pUnwarped = pDip - curlOffset(pDip - d0, drift, maxAmp);

    float2 rot = float2(pUnwarped.x + pUnwarped.y, -pUnwarped.x + pUnwarped.y) * R45;
    float2 g = rot / DOT_SPACING;

    float row0 = floor(g.y);
    float rowParity = frac(row0 * 0.5) * 2.0;
    float off0 = step(0.5, rowParity) * 0.5;
    float off1 = 0.5 - off0;

    float cx0 = floor(g.x - off0 + 0.5) + off0;
    float cx1 = floor(g.x - off1 + 0.5) + off1;

    float fy = frac(g.y);
    float dx0 = g.x - cx0;
    float dx1 = g.x - cx1;
    float distSq0 = dx0 * dx0 + fy * fy;
    float distSq1 = dx1 * dx1 + (fy - 1.0) * (fy - 1.0);

    float2 nodeGrid = (distSq0 < distSq1) ? float2(cx0, row0) : float2(cx1, row0 + 1.0);
    float2 nodeRot = nodeGrid * DOT_SPACING;
    float2 nodeBase = float2(nodeRot.x - nodeRot.y, nodeRot.x + nodeRot.y) * R45;

    float3 nodeNoise = valueNoiseCurl(nodeBase * CURL_FREQ + drift);
    float2 nodeDisp = nodeNoise.yz * CURL_STRENGTH;
    float dispLen = length(nodeDisp);
    nodeDisp *= min(1.0, maxAmp / max(0.0001, dispLen));
    float2 trueCenter = nodeBase + nodeDisp;

    float shapeDist = length(pDip - trueCenter);

    float wave = valueNoiseCurl(nodeBase * WAVE_FREQ + float2(t * 0.35, -t * 0.28)).x * 0.5 + 0.5;
    float sparkle = 0.52 + 0.48 * smoothstep(0.18, 0.88, wave);
    float motionBoost = lerp(0.68, 1.0, smoothstep(0.0, 2.5, dispLen));
    float radius = DOT_SIZE * sparkle * motionBoost;

    float aa = 0.75;
    float dotAlpha = smoothstep(radius + aa, max(0.0, radius - aa * 0.45), shapeDist);
    return dotAlpha * (0.45 + 0.55 * sparkle);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float fade = saturate(Fade);
    if (BoxSize.x <= 0.0 || BoxSize.y <= 0.0 || fade <= 0.001)
        return float4(0.0, 0.0, 0.0, 0.0);

    float scale = max(0.001, ZoomScale);
    float2 surfaceSize = BoxSize + 2.0 * Padding;
    float2 relDip = (uv - 0.5) * surfaceSize * scale;
    float2 halfBoxDip = BoxSize * 0.5 * scale;
    float sdf = sdRoundedBox(relDip, halfBoxDip, CORNER_RADIUS);

    float outsideMask = smoothstep(-1.0, 2.0, sdf);
    float insideMask = 1.0 - outsideMask;
    float outDist = max(sdf, 0.0);
    float inDist = max(-sdf, 0.0);

    float3 auraCol = AccentColor.rgb;
    float borderCore = exp(-abs(sdf) / 1.9) * 0.96;
    float outerHalo = outsideMask * exp(-outDist / (GLOW_WIDTH * 0.58)) * 0.68;
    float innerRim = insideMask * exp(-inDist / (GLOW_WIDTH * 0.22)) * 0.26;

    float glowAlpha = saturate((borderCore + outerHalo + innerRim) * INTENSITY);
    float3 glowRgb = lerp(auraCol, DotTint.rgb, borderCore * 0.42);

    float dotEnv = 0.0;
    if (sdf > -3.0 && sdf < DOT_REACH + 6.0)
    {
        float outerFade = 1.0 - smoothstep(0.0, DOT_REACH, outDist);
        outerFade = pow(max(outerFade, 0.0001), 1.25);
        float innerCut = smoothstep(-2.0, 3.5, sdf);
        float dots = evalCurlDotField(relDip + BoxOrigin * scale, Time);
        dotEnv = dots * outerFade * innerCut * clamp(INTENSITY * 1.05, 0.0, 1.4);
    }

    float rawGlowA = saturate(glowAlpha * 0.92);
    float rawDotA = saturate(dotEnv);

    // Alpha-channel erosion: lowest-alpha outer dots and mist evaporate first while brighter inner sparks and the
    // core border stay crisp until the rising threshold reaches them.
    float cut = 1.0 - fade;
    float glowCut = cut * 0.95;
    float gA = min(rawGlowA, saturate(rawGlowA - glowCut) / max(0.001, 1.0 - cut * 0.65))
        * smoothstep(0.0, 0.14, fade);

    float dotCut = saturate(cut * 1.18);
    float dA = min(rawDotA, saturate(rawDotA - dotCut) / max(0.001, 1.0 - dotCut * 0.55))
        * smoothstep(0.0, 0.18, fade);

    float3 gRgb = glowRgb * gA;
    float3 dotCol = lerp(auraCol, DotTint.rgb, 0.58);
    float3 dRgb = dotCol * dA;

    float outA = dA + gA * (1.0 - dA);
    float3 outRgb = min(dRgb * 1.15 + gRgb * (1.0 - dA), outA);

    return float4(outRgb, outA);
}
