Shader "Hussars/TerrainBlend"
{
    Properties
    {
        _TileTex("Game terrain tiles", 2DArray) = "" {}
        _TileSpan("Map tiles per texture repeat", Float) = 8
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            #include "HussarsFog.hlsl"

            TEXTURE2D_ARRAY(_TileTex); SAMPLER(sampler_TileTex);
            CBUFFER_START(UnityPerMaterial)
                float _TileSpan;
            CBUFFER_END
            float _TileDirt[128];    // 1 for the layers with brown cracks (MapLandscape)
            float _DirtSoft;         // 0..1: how far those layers are pulled toward plain grass
            float _TerrainMipBias;   // global (GameLook): >0 softens the ground texture, the original's ground is much smoother than ours
            float _GroundVar;        // global (GameLook): large-scale macro variation strength (1 default, 0 off)
            float _GroundDry;        // global (GameLook): pale dry-grass streak strength (1 default, 0 off)

            float TerrainHash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float TerrainNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = TerrainHash(i);
                float b = TerrainHash(i + float2(1, 0));
                float c = TerrainHash(i + float2(0, 1));
                float d = TerrainHash(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 localUV : TEXCOORD0;
                float4 layers : TEXCOORD1;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                nointerpolation float4 layers : TEXCOORD3;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = i.localUV;
                o.layers = i.layers;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // The texture is sampled in world space, many tiles per repeat: mapping the whole texture onto every tile made its
                // blotches repeat at tile spacing, a visible lattice. i.uv (0..1 inside the tile) only weighs the four corner textures.
                float2 uv = i.positionWS.xz / _TileSpan;
                half3 a = SAMPLE_TEXTURE2D_ARRAY_BIAS(_TileTex, sampler_TileTex, uv, i.layers.x, _TerrainMipBias).rgb;
                half3 b = SAMPLE_TEXTURE2D_ARRAY_BIAS(_TileTex, sampler_TileTex, uv, i.layers.y, _TerrainMipBias).rgb;
                half3 c = SAMPLE_TEXTURE2D_ARRAY_BIAS(_TileTex, sampler_TileTex, uv, i.layers.z, _TerrainMipBias).rgb;
                half3 d = SAMPLE_TEXTURE2D_ARRAY_BIAS(_TileTex, sampler_TileTex, uv, i.layers.w, _TerrainMipBias).rgb;
                const half3 grass = half3(0.30h, 0.35h, 0.15h);
                a = lerp(a, grass, _TileDirt[(int)(i.layers.x + 0.5)] * _DirtSoft);
                b = lerp(b, grass, _TileDirt[(int)(i.layers.y + 0.5)] * _DirtSoft);
                c = lerp(c, grass, _TileDirt[(int)(i.layers.z + 0.5)] * _DirtSoft);
                d = lerp(d, grass, _TileDirt[(int)(i.layers.w + 0.5)] * _DirtSoft);
                half3 albedo = lerp(lerp(a, c, i.uv.x), lerp(b, d, i.uv.x), i.uv.y);
                // Macro variation: soft large patches and pale dry streaks hide the tile repeat and lift the flat carpet.
                float2 p = i.positionWS.xz;
                float macro = TerrainNoise(p * 0.055) * 0.65 + TerrainNoise(p * 0.19 + float2(13.1, 7.7)) * 0.35;
                albedo *= 1.0 + (macro - 0.5) * 0.24 * _GroundVar;
                float dryNoise = TerrainNoise(float2(p.x * 0.085, p.y * 0.16) + float2(41.0, 7.0));
                float dry = smoothstep(0.58, 0.82, dryNoise) * smoothstep(0.38, 0.72, macro);
                albedo = lerp(albedo, half3(0.40h, 0.38h, 0.22h), dry * 0.30 * _GroundDry);
                // Reference ground is smoother and greener than the raw tiles (original (84,90,35) vs ours (92,94,31)).
                albedo *= half3(0.93h, 0.97h, 1.10h);
                // Slope darkening and rock tint on hills; flat ground is unchanged.
                float slope = 1.0 - saturate(normalize(i.normalWS).y);
                albedo *= lerp(1.0, 0.80, smoothstep(0.06, 0.30, slope));
                half3 rock = half3(0.33h, 0.31h, 0.27h) * (0.8 + 0.4 * macro);
                albedo = lerp(albedo, rock, smoothstep(0.24, 0.50, slope) * 0.85);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half diffuse = saturate(dot(normalize(i.normalWS), light.direction)) * light.shadowAttenuation;
                return HussarsFogApply(half4(albedo * (unity_AmbientSky.rgb + light.color * diffuse), 1), i.positionWS);
            }
            ENDHLSL
        }
    }
}
