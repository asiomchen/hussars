// Cossacks 3 unit/building look: albedo with player (nation) colour, Lambert + ambient, optional alpha test.
// Player colour (see docs/formats/materials.md): rgb = lerp(rgb, rgb * _PlayerColor.rgb, a * _PlayerColor.a),
// where a is the DXT5 alpha of _BaseMap, used as a mask. Set _PlayerColor.a = 1 for materials whose .mat says
// textureformat = tfRGBA (unit/building materials), 0 for tfDefault.
// _GPUSKIN (with Entities Graphics, DOTS instancing): skins rigid bones from a bone texture per instance, see BoneTexture.cs.
// Alpha-test materials (BlendingMode bmAlphaTest50: trees, foliage): enable _ALPHATEST_ON; alpha is opacity, no player colour.
Shader "Hussars/Actor"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map (RGB colour, A mask/opacity)", 2D) = "white" {}
        _PlayerColor("Player Color (rgb) / Strength (a)", Color) = (1, 1, 1, 1)
        [Toggle(_ALPHATEST_ON)] _AlphaTest("Alpha test (alpha = opacity, no player colour)", Float) = 0
        _Cutoff("Alpha cutoff", Range(0, 1)) = 0.5
        _BoneTex("Bone texture (_GPUSKIN)", 2D) = "black" {}
        _Anim("Clip: first frame, frame count, phase, speed (_GPUSKIN)", Vector) = (0, 1, 0, 1)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull (Back = fcCull, Off = fcNoCull)", Float) = 2
        // emission-only material (.mat Diffuse 0 + Emission, the fields): a > 0 draws albedo * rgb * main-light shadow with no sun or ambient
        _Emission("Emission (rgb), a = 1 for unlit", Color) = (0, 0, 0, 0)
        // 1 = foliage look (mip alpha boost, unpremultiply, grade and per-object tint); 0 = plain alpha cut-out (ore plates)
        _Foliage("Foliage look (1) or plain cut-out (0)", Float) = 1
        // x = the materials Ambient (buildings 0.157, units and trees 0.25 in the data): light = ambient x x + sun x N.L. The data Diffuse (0.643 / 0.78) is not applied: measured on the Poland hall, the originals lit white walls reach ~0.8 of their albedo, i.e. an unscaled sun (with Diffuse they came out at ~0.5 and flat).
        _LightMul("Ambient, Diffuse factors", Vector) = (1, 1, 0, 0)
        // placement ghost (_GHOST): the building drawn translucent, its alpha pulsing between x and y every z seconds; rgb = colour multiplier, emission added (original: miscext2/unit.script blink modes)
        _GhostMul("Ghost colour multiplier", Color) = (0.8, 0.8, 0.8, 1)
        _GhostEmit("Ghost emission", Color) = (0, 0, 0, 0)
        _GhostAlpha("Ghost alpha: min, max, period (s)", Vector) = (0.35, 0.5, 0.656, 0)
        [HideInInspector] _SrcBlend("Src blend", Float) = 1
        [HideInInspector] _DstBlend("Dst blend", Float) = 0
        [HideInInspector] _ZWrite("ZWrite", Float) = 1
        [HideInInspector] _AlphaToMask("Alpha to coverage (alpha-test materials, needs MSAA)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #pragma target 4.5
        // multi_compile, not shader_feature: materials are built at run time from the user's install, so a shader_feature
        // variant that no asset in the build uses would be stripped.
        #pragma multi_compile_local_fragment _ _ALPHATEST_ON
        #pragma multi_compile_local_fragment _ _GHOST
        #pragma multi_compile_local _ _GPUSKIN
        #pragma multi_compile _ DOTS_INSTANCING_ON
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BoneTex); // _GPUSKIN: see BoneTexture.cs. Width = frames, row 2b = translation, row 2b+1 = rotation.
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _PlayerColor;
            float4 _Emission;
            float4 _LightMul;
            float4 _Anim; // _GPUSKIN: x = clip first frame, y = frame count, z = phase (frames), w = speed multiplier
            float _Cutoff;
            float _Foliage;
            float4 _GhostMul;
            float4 _GhostEmit;
            float4 _GhostAlpha;
        CBUFFER_END
        float _FoliageShadowMin;   // global (GameLook): minimum shadow attenuation on alpha-test foliage so crowns stay readable
        float _FoliageTintVar;     // global (GameLook): per-object tint/brightness variation strength (1 default, 0 off)

        // Per-instance overrides for Entities Graphics (components with [MaterialProperty("_PlayerColor")] / "_Anim").
        #ifdef UNITY_DOTS_INSTANCING_ENABLED
        UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
            UNITY_DOTS_INSTANCED_PROP(float4, _PlayerColor)
            UNITY_DOTS_INSTANCED_PROP(float4, _Anim)
        UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)
        #define _PlayerColor UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _PlayerColor)
        #define _Anim UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _Anim)
        #endif

        struct Attributes
        {
            float4 posOS : POSITION; float3 nrmOS : NORMAL; float2 uv : TEXCOORD0;
            float4 bones : TEXCOORD1;   // _GPUSKIN: up to 4 bone indices ...
            float4 weights : TEXCOORD2; // ... and their weights (sum 1)
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        float3 QuatRotate(float4 q, float3 v) { return v + 2 * cross(q.xyz, cross(q.xyz, v) + q.w * v); }

        // Rigid-bone skinning from the bone texture, interpolating between the two frames around the clip time.
        // Same frame maths as ClipPlayer.Sample (32 frames per second, looping, last frame blends into the first).
        void Skin(inout float3 pos, inout float3 nrm, float4 bones, float4 weights)
        {
        #ifdef _GPUSKIN
            float start = _Anim.x, count = _Anim.y;
            float frame = start + fmod(_Time.y * 32.0 * _Anim.w + _Anim.z, count);
            int f0 = (int)floor(frame);
            int f1 = f0 >= (int)(start + count) - 1 ? (int)start : f0 + 1;
            float k = frame - f0;
            float3 p = 0, n = 0;
            [unroll] for (int i = 0; i < 4; i++)
            {
                float w = weights[i];
                if (w <= 0) break;
                int row = (int)bones[i] * 2;
                float3 t = lerp(LOAD_TEXTURE2D(_BoneTex, int2(f0, row)).xyz, LOAD_TEXTURE2D(_BoneTex, int2(f1, row)).xyz, k);
                float4 q0 = LOAD_TEXTURE2D(_BoneTex, int2(f0, row + 1));
                float4 q1 = LOAD_TEXTURE2D(_BoneTex, int2(f1, row + 1));
                float4 q = normalize(lerp(q0, dot(q0, q1) < 0 ? -q1 : q1, k));
                p += w * (QuatRotate(q, pos) + t);
                n += w * QuatRotate(q, nrm);
            }
            pos = p; nrm = n;
        #endif
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            AlphaToMask [_AlphaToMask]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "HussarsFog.hlsl"

            struct Varyings
            {
                float4 posCS : SV_POSITION; float2 uv : TEXCOORD0; float3 nrmWS : TEXCOORD1; float3 posWS : TEXCOORD2;
                nointerpolation half4 playerColor : TEXCOORD3; // per instance, so the fragment shader needs no instance ID
                nointerpolation half2 foliageSeed : TEXCOORD4; // per-object hash for foliage tint variation (position based, no per-frame data)
            };

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float3 pos = i.posOS.xyz, nrm = i.nrmOS;
                Skin(pos, nrm, i.bones, i.weights);
                Varyings o;
                o.posWS = TransformObjectToWorld(pos);
                o.posCS = TransformWorldToHClip(o.posWS);
                o.nrmWS = TransformObjectToWorldNormal(nrm);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.playerColor = _PlayerColor;
                float3 origin = TransformObjectToWorld(float3(0, 0, 0));
                o.foliageSeed = half2(
                    frac(sin(dot(origin.xz, float2(12.9898, 78.233))) * 43758.5453),
                    frac(sin(dot(origin.xz, float2(39.346, 11.135)) + 3.0) * 24634.6345));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
            #ifdef _ALPHATEST_ON
                half3 albedo;
                half edge = 1.0h;
                if (_Emission.a > 0)
                {
                    // Emission-only cut-outs (fields): plain sRGB texture cut hard at 0.5, no foliage mip boost, unpremultiply, grade or tint.
                    clip(tex.a - 0.5h);
                    albedo = tex.rgb;
                }
                else if (_Foliage > 0.5h)
                {
                    // Cut-out textures have black RGB under their transparent texels, so mip levels darken (the crops went black at
                    // distance) and lose coverage (sprites thin out). Undo the darkening and boost alpha as the mip level rises.
                    half lod = max(0, CALCULATE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, i.uv));
                    half cover = saturate(tex.a * (1 + 0.5h * lod));   // 0.5 not 0.3: distant crowns keep their mass instead of thinning into spikes
                    // alpha to coverage: the cut-off edge sharpened to about one pixel wide, so MSAA smooths leaf edges instead of a hard stair-step
                    edge = saturate((cover - _Cutoff) / max(fwidth(cover), 0.0001h) + 0.5h);
                    clip(edge - 0.004h);
                    albedo = lerp(tex.rgb, saturate(tex.rgb / max(tex.a, 0.45h)), saturate(lod));   // floor 0.45, not 0.1: a smaller floor made soft alpha edges (ore plates) glow
                    // Foliage grade: lift dark conifer needles, compress neon leaves/tufts, mute saturation slightly, then vary each object's warmth and value.
                    half luma = dot(albedo, half3(0.2126h, 0.7152h, 0.0722h));
                    albedo = lerp(half3(luma, luma, luma), albedo, 0.82h);
                    albedo = pow(max(albedo, 0.0h), half3(0.88h, 0.88h, 0.88h));
                    half value = 1.0h + (i.foliageSeed.x - 0.5h) * 0.26h * _FoliageTintVar;
                    half warm = (i.foliageSeed.y - 0.5h) * 0.10h * _FoliageTintVar;
                    albedo *= half3(value * (1.0h + warm), value, value * (1.0h - warm * 0.8h));
                }
                else
                {
                    // Plain cut-out (ore plates): hard cut at 0.5, raw texture colour, no foliage mip boost, unpremultiply, grade or tint.
                    clip(tex.a - 0.5h);
                    albedo = tex.rgb;
                }
            #else
                half3 albedo = lerp(tex.rgb, tex.rgb * i.playerColor.rgb, tex.a * i.playerColor.a);
            #endif
                half3 n = normalize(i.nrmWS);
                Light l = GetMainLight(TransformWorldToShadowCoord(i.posWS));
                // unity_AmbientSky, not SampleSH: SH was ~black for runtime-set ambient. Values: see GameLook.cs.
            #ifdef _ALPHATEST_ON
                // Leaf cards are thin and lit from both sides: blend towards |N.L| so the card seen from behind is not black (the original shows even muted foliage).
                half ndl = lerp(saturate(dot(n, l.direction)), abs(dot(n, l.direction)), 0.7h);
                half shadow = _Foliage > 0.5h ? lerp(_FoliageShadowMin, 1.0h, l.shadowAttenuation) : l.shadowAttenuation;
                half3 light = l.color * (ndl * shadow) + unity_AmbientSky.rgb * _LightMul.x;
            #else
                half ndl = saturate(dot(n, l.direction));
                half3 light = l.color * (ndl * l.shadowAttenuation) + unity_AmbientSky.rgb * _LightMul.x;
            #endif
                if (_Emission.a > 0) light = _Emission.rgb * l.shadowAttenuation;
                // Scenery and units deep under the cloud bank are hidden, so no silhouettes show through thick fog.
                clip(HussarsFogVisibility(i.posWS) - 0.30h);
            #ifdef _GHOST
                half pulse = 0.5h + 0.5h * sin(_Time.y * 6.2831853h / max(_GhostAlpha.z, 0.01h));
                half4 ghost = HussarsFogApply(half4(albedo * light * _GhostMul.rgb + _GhostEmit.rgb, 1), i.posWS);
                return half4(ghost.rgb, lerp(_GhostAlpha.x, _GhostAlpha.y, pulse));
            #elif defined(_ALPHATEST_ON)
                return half4(HussarsFogApply(half4(albedo * light, 1), i.posWS).rgb, edge);
            #else
                return HussarsFogApply(half4(albedo * light, 1), i.posWS);
            #endif
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Varyings { float4 posCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float3 pos = i.posOS.xyz, nrm = i.nrmOS;
                Skin(pos, nrm, i.bones, i.weights);
                float3 posWS = TransformObjectToWorld(pos);
                float4 posCS = TransformWorldToHClip(ApplyShadowBias(posWS, TransformObjectToWorldNormal(nrm), _LightDirection));
            #if UNITY_REVERSED_Z
                posCS.z = min(posCS.z, UNITY_NEAR_CLIP_VALUE * posCS.w);
            #else
                posCS.z = max(posCS.z, UNITY_NEAR_CLIP_VALUE * posCS.w);
            #endif
                Varyings o;
                o.posCS = posCS;
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
            #ifdef _ALPHATEST_ON
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a - _Cutoff);
            #endif
                return 0;
            }
            ENDHLSL
        }
    }

    // Built-in render pipeline fallback (no pipeline asset assigned; no GPU skinning). Same colour formula as above.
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
