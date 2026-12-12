// Cossacks 3 unit/building look: albedo with player (nation) colour, Lambert + ambient, optional alpha test.
// Player colour (see docs/formats/materials.md): rgb = lerp(rgb, rgb * _PlayerColor.rgb, a * _PlayerColor.a),
// where a is the DXT5 alpha of _BaseMap, used as a mask. Set _PlayerColor.a = 1 for materials whose .mat says
// textureformat = tfRGBA (unit/building materials), 0 for tfDefault.
// Alpha-test materials (BlendingMode bmAlphaTest50: trees, foliage): enable _ALPHATEST_ON; alpha is opacity, no player colour.
Shader "Hussars/Actor"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map (RGB colour, A mask/opacity)", 2D) = "white" {}
        _PlayerColor("Player Color (rgb) / Strength (a)", Color) = (1, 1, 1, 1)
        [Toggle(_ALPHATEST_ON)] _AlphaTest("Alpha test (alpha = opacity, no player colour)", Float) = 0
        _Cutoff("Alpha cutoff", Range(0, 1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull (Back = fcCull, Off = fcNoCull)", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _PlayerColor;
                half _Cutoff;
            CBUFFER_END

            struct Attributes { float4 posOS : POSITION; float3 nrmOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 posCS : SV_POSITION; float2 uv : TEXCOORD0; float3 nrmWS : TEXCOORD1; float3 posWS : TEXCOORD2; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.posWS = TransformObjectToWorld(i.posOS.xyz);
                o.posCS = TransformWorldToHClip(o.posWS);
                o.nrmWS = TransformObjectToWorldNormal(i.nrmOS);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
            #ifdef _ALPHATEST_ON
                clip(tex.a - _Cutoff);
                half3 albedo = tex.rgb;
            #else
                half3 albedo = lerp(tex.rgb, tex.rgb * _PlayerColor.rgb, tex.a * _PlayerColor.a);
            #endif
                half3 n = normalize(i.nrmWS);
                Light l = GetMainLight(TransformWorldToShadowCoord(i.posWS));
                half3 light = l.color * (saturate(dot(n, l.direction)) * l.shadowAttenuation) + SampleSH(n);
                return half4(albedo * light, 1);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }

    // Built-in render pipeline: the project has URP installed but no pipeline asset assigned yet (a P3 decision),
    // so this is the SubShader that draws today. Same formula as above.
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]

        CGPROGRAM
        #pragma surface surf Lambert addshadow
        #pragma shader_feature_local _ALPHATEST_ON
        sampler2D _BaseMap;
        fixed4 _PlayerColor;
        half _Cutoff;
        struct Input { float2 uv_BaseMap; };

        void surf(Input i, inout SurfaceOutput o)
        {
            fixed4 tex = tex2D(_BaseMap, i.uv_BaseMap);
        #ifdef _ALPHATEST_ON
            clip(tex.a - _Cutoff);
            o.Albedo = tex.rgb;
        #else
            o.Albedo = lerp(tex.rgb, tex.rgb * _PlayerColor.rgb, tex.a * _PlayerColor.a);
        #endif
        }
        ENDCG
    }
}
