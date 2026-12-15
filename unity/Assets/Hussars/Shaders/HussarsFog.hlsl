// Fog of war, shared by the terrain, water, actor and sprite shaders. _FogTex is set globally by FogOfWar.cs:
// R = visibility fade, 1 clear .. 0 opaque black fog (no explored/remembered state).
// _FogRect = (min x, min z, 1/width, 1/height) in world units; zero (never set, or fog toggled off) means no fog.
// _HussarsMinimapView = 1 while the Minimap camera renders.
#ifndef HUSSARS_FOG_INCLUDED
#define HUSSARS_FOG_INCLUDED
TEXTURE2D(_FogTex); SAMPLER(sampler_FogTex);
float4 _FogRect;
float _HussarsMinimapView;

// Engine defaults: no PCF/AA smoothing; the texture's bilinear sample is the per-cell fade value.
half HussarsFogVisibility(float3 positionWS)
{
    if (_FogRect.z == 0) return 1;
    float2 uv = (positionWS.xz - _FogRect.xy) * _FogRect.zw;
    return SAMPLE_TEXTURE2D_LOD(_FogTex, sampler_FogTex, uv, 0).r;
}

// Scalar visibility for flat sprites (selection rings, effect quads): they fade under fog.
half HussarsFog(float3 positionWS)
{
    return HussarsFogVisibility(positionWS);
}

// Coloured surfaces: engine default fog colour is opaque black RGBA(0,0,0,1), target clear=0 / fogged=1.
half4 HussarsFogApply(half4 color, float3 positionWS)
{
    if (_FogRect.z == 0) return color;
    half v = HussarsFogVisibility(positionWS);
    if (_HussarsMinimapView > 0.5h)
    {
        half shade = lerp(0.012h, 1.0h, v);
        return half4(color.rgb * shade, 1.0h);
    }
    half fog = 1.0h - v;
    half3 outCol = color.rgb * v;
    half outAlpha = lerp(color.a, 1.0h, fog);
    return half4(outCol, outAlpha);
}
#endif
