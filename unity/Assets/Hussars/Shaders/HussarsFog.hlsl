// Fog of war, shared by the terrain, water and actor shaders. _FogTex is set globally by FogOfWar.cs:
// R = 0 unexplored, 0.5 explored (remembered), 1 visible. _FogRect = (min x, min z, 1/width, 1/height) in world units;
// zero (never set, or fog toggled off) means no fog.
#ifndef HUSSARS_FOG_INCLUDED
#define HUSSARS_FOG_INCLUDED
TEXTURE2D(_FogTex); SAMPLER(sampler_FogTex);
float4 _FogRect;

half HussarsFog(float3 positionWS)
{
    if (_FogRect.z == 0) return 1;
    half v = SAMPLE_TEXTURE2D_LOD(_FogTex, sampler_FogTex, (positionWS.xz - _FogRect.xy) * _FogRect.zw, 0).r;
    return v < 0.5h ? v * 0.8h : 0.4h + (v - 0.5h) * 1.2h;
}
#endif
