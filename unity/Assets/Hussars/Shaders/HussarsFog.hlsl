// Fog of war, shared by the terrain, water, actor and sprite shaders. _FogTex is set globally by FogOfWar.cs:
// R = 0 unexplored, 0.5 explored (remembered), 1 visible. _FogRect = (min x, min z, 1/width, 1/height) in world units;
// zero (never set, or fog toggled off) means no fog.
// _HussarsMinimapView = 1 while the Minimap camera renders: unexplored is black, explored dimmed, no cloud layer.
#ifndef HUSSARS_FOG_INCLUDED
#define HUSSARS_FOG_INCLUDED
TEXTURE2D(_FogTex); SAMPLER(sampler_FogTex);
float4 _FogRect;
float _HussarsMinimapView;

float HFHash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
float HFNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(HFHash(i), HFHash(i + float2(1, 0)), f.x), lerp(HFHash(i + float2(0, 1)), HFHash(i + float2(1, 1)), f.x), f.y);
}
// Domain-warped, rotated octaves: no axis-aligned lattice squares; the warp bends the noise into billowy cloud shapes.
float HFFbm(float2 p)
{
    float2 warp = float2(HFNoise(p * 0.73 + 11.3), HFNoise(p * 0.73 + 31.7)) - 0.5;
    float2 q = p + warp * 1.1;
    float2 r = float2(dot(q, float2(0.8, 0.6)), dot(q, float2(-0.6, 0.8)));
    float2 w = float2(dot(r, float2(0.6, -0.8)), dot(r, float2(0.8, 0.6)));
    float n = HFNoise(r * 1.31 + 3.1) * 0.38 + HFNoise(r * 2.03 + 17.1) * 0.30 + HFNoise(w * 4.11 + 3.7) * 0.20 + HFNoise(r * 8.37 + 9.2) * 0.12;
    return saturate(n);
}

half HussarsFogRaw(float3 positionWS)
{
    if (_FogRect.z == 0) return 1;
    return SAMPLE_TEXTURE2D_LOD(_FogTex, sampler_FogTex, (positionWS.xz - _FogRect.xy) * _FogRect.zw, 0).r;
}

// Soft visibility: a 5-tap cross about 2 tiles wide over the 1-tile fog grid, so cloud edges are gradual, not tile steps.
half HussarsFogVisibility(float3 positionWS)
{
    if (_FogRect.z == 0) return 1;
    float2 fuv = (positionWS.xz - _FogRect.xy) * _FogRect.zw;
    float2 stepUV = _FogRect.zw * 2.0;
    return (SAMPLE_TEXTURE2D_LOD(_FogTex, sampler_FogTex, fuv, 0).r * 2.0h
        + SAMPLE_TEXTURE2D_LOD(_FogTex, sampler_FogTex, fuv + float2(stepUV.x, 0), 0).r
        + SAMPLE_TEXTURE2D_LOD(_FogTex, sampler_FogTex, fuv - float2(stepUV.x, 0), 0).r
        + SAMPLE_TEXTURE2D_LOD(_FogTex, sampler_FogTex, fuv + float2(0, stepUV.y), 0).r
        + SAMPLE_TEXTURE2D_LOD(_FogTex, sampler_FogTex, fuv - float2(0, stepUV.y), 0).r) / 6.0h;
}

// Scalar visibility for flat sprites (selection rings, effect quads): they fade under fog.
half HussarsFog(float3 positionWS)
{
    if (_FogRect.z == 0) return 1;
    half v = HussarsFogRaw(positionWS);
    return v < 0.5h ? v * 0.8h : 0.4h + (v - 0.5h) * 1.2h;
}

// Coloured surfaces: a billowing white cloud bank covers unexplored and out-of-sight ground; remembered ground stays dimly
// visible under thinner cloud. Bilinear fog sampling plus drifting fbm noise gives a soft, irregular cloud edge (no tile steps).
half4 HussarsFogApply(half4 color, float3 positionWS)
{
    if (_FogRect.z == 0) return color;
    half v = HussarsFogVisibility(positionWS);
    if (_HussarsMinimapView > 0.5h)
    {
        half shade = v < 0.30h ? 0.012h : (v < 0.85h ? 0.45h : 1.0h);
        return half4(color.rgb * shade, 1.0h);
    }
    float2 p = positionWS.xz;
    float t = _Time.y;
    float n1 = HFFbm(p * 0.17 + float2(t * 0.006, t * 0.004));
    float n2 = HFFbm(p * 0.52 - float2(t * 0.013, -t * 0.009));
    half cloudNoise = saturate(n1 * 0.58 + n2 * 0.42);

    half visible = smoothstep(0.25h, 0.98h, v);            // 0 outside current sight, 1 fully visible
    half hidden = 1.0h - visible;
    half cloud = saturate(hidden * 1.6h - 0.35h + (cloudNoise - 0.5h) * 1.25h);
    // Unexplored/out-of-sight ground is covered solidly so terrain never shows through; noise only shapes the soft edge.
    cloud = max(cloud, saturate((0.42h - v) * 5.0h));

    half3 ground = color.rgb * lerp(0.5h, 1.0h, smoothstep(0.2h, 0.9h, v));
    half3 cloudCol = lerp(half3(0.72h, 0.77h, 0.82h), half3(0.96h, 0.97h, 0.98h), smoothstep(0.22h, 0.80h, cloudNoise));
    half3 outCol = lerp(ground, cloudCol, cloud);
    half outAlpha = lerp(color.a, 1.0h, cloud);
    return half4(outCol, outAlpha);
}
#endif
