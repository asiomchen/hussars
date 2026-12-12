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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            #include "HussarsFog.hlsl"

            TEXTURE2D_ARRAY(_TileTex); SAMPLER(sampler_TileTex);
            CBUFFER_START(UnityPerMaterial)
                float _TileSpan;
            CBUFFER_END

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
                half3 a = SAMPLE_TEXTURE2D_ARRAY(_TileTex, sampler_TileTex, uv, i.layers.x).rgb;
                half3 b = SAMPLE_TEXTURE2D_ARRAY(_TileTex, sampler_TileTex, uv, i.layers.y).rgb;
                half3 c = SAMPLE_TEXTURE2D_ARRAY(_TileTex, sampler_TileTex, uv, i.layers.z).rgb;
                half3 d = SAMPLE_TEXTURE2D_ARRAY(_TileTex, sampler_TileTex, uv, i.layers.w).rgb;
                half3 albedo = lerp(lerp(a, c, i.uv.x), lerp(b, d, i.uv.x), i.uv.y);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half diffuse = saturate(dot(normalize(i.normalWS), light.direction)) * light.shadowAttenuation;
                return half4(albedo * (unity_AmbientSky.rgb + light.color * diffuse) * HussarsFog(i.positionWS), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes i) { Varyings o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); return o; }
            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
