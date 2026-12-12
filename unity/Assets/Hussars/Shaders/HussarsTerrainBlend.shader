Shader "Hussars/TerrainBlend"
{
    Properties { _TileTex("Game terrain tiles", 2DArray) = "" {} }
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
                float2 uv = i.uv;
                half3 a = SAMPLE_TEXTURE2D_ARRAY(_TileTex, sampler_TileTex, uv, i.layers.x).rgb;
                half3 b = SAMPLE_TEXTURE2D_ARRAY(_TileTex, sampler_TileTex, uv, i.layers.y).rgb;
                half3 c = SAMPLE_TEXTURE2D_ARRAY(_TileTex, sampler_TileTex, uv, i.layers.z).rgb;
                half3 d = SAMPLE_TEXTURE2D_ARRAY(_TileTex, sampler_TileTex, uv, i.layers.w).rgb;
                half3 albedo = lerp(lerp(a, c, uv.x), lerp(b, d, uv.x), uv.y);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half diffuse = saturate(dot(normalize(i.normalWS), light.direction)) * light.shadowAttenuation;
                return half4(albedo * (unity_AmbientSky.rgb + light.color * diffuse) * HussarsFog(i.positionWS), 1);
            }
            ENDHLSL
        }
    }
}
