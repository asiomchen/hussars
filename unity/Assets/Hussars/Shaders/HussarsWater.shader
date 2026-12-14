// Water surface for a saved map. Our own take on the look of the original's data/shaders/water (read as a specification):
// transparency and colour follow the depth of the water over the terrain (a height texture of the map), animated
// ripples give the normal, plus a sun glint, a sky reflection at grazing angles and foam at the shore.
Shader "Hussars/Water"
{
    Properties
    {
        _ShallowColor("Shallow colour", Color) = (0.12, 0.32, 0.33, 1)
        _DeepColor("Deep colour", Color) = (0.02, 0.11, 0.2, 1)
        _SkyColor("Sky reflection colour", Color) = (0.58, 0.69, 0.78, 1)
        _FoamDepth("Depth of the foam band (world units)", Float) = 0.7
        _DeepDepth("Depth at which water is opaque", Float) = 4
        _SeaLevel("Sea level (world y)", Float) = -0.25
        _MapRect("Map: half width, half height, corner columns, corner rows", Vector) = (160, 160, 321, 321)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "HussarsFog.hlsl"

            TEXTURE2D(_HeightTex); SAMPLER(sampler_HeightTex); // R = terrain height per map corner
            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor, _DeepColor, _SkyColor;
                float4 _MapRect;
                float _FoamDepth, _DeepDepth, _SeaLevel;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(hash(i), hash(i + float2(1, 0)), f.x), lerp(hash(i + float2(0, 1)), hash(i + 1), f.x), f.y);
            }
            // Three drifting octaves of value noise: the ripple height.
            float ripples(float2 p, float t)
            {
                return vnoise(p * 0.8 + float2(t * 0.35, t * 0.25)) * 0.6
                     + vnoise(p * 1.9 + float2(-t * 0.5, t * 0.3)) * 0.3
                     + vnoise(p * 4.3 + float2(t * 0.7, t * 0.6)) * 0.1;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = (i.positionWS.xz + _MapRect.xy + 0.5) / _MapRect.zw; // texel centres sit on map corners
                float depth = _SeaLevel - SAMPLE_TEXTURE2D(_HeightTex, sampler_HeightTex, uv).r;
                clip(depth);

                float t = _Time.y;
                float2 p = i.positionWS.xz;
                const float e = 0.12;
                float hl = ripples(p - float2(e, 0), t), hr = ripples(p + float2(e, 0), t);
                float hd = ripples(p - float2(0, e), t), hu = ripples(p + float2(0, e), t);
                half3 n = normalize(half3((hl - hr) * 1.4, 1, (hd - hu) * 1.4));

                half3 view = normalize(GetCameraPositionWS() - i.positionWS);
                Light sun = GetMainLight();
                half deep = smoothstep(0, _DeepDepth, depth);
                half3 color = lerp(_ShallowColor.rgb, _DeepColor.rgb, deep) * (0.6h + 0.5h * saturate(dot(n, sun.direction)));
                half fresnel = pow(1 - saturate(dot(n, view)), 3) * 0.6h;
                color = lerp(color, _SkyColor.rgb, fresnel);
                color += sun.color * pow(saturate(dot(reflect(-sun.direction, n), view)), 90) * 0.5h; // sun glint

                // Foam: a band of drifting noise that thins out with depth.
                half shore = saturate(1 - depth / _FoamDepth);
                half foam = smoothstep(0.35h, 0.7h, vnoise(p * 2.2 + float2(t * 0.3, -t * 0.2)) + shore * 0.55h - 0.25h) * shore;
                color = lerp(color, half3(0.9h, 0.95h, 1), foam * 0.8h);

                half alpha = saturate(smoothstep(0, 1.2, depth) * 0.75 + deep * 0.25 + foam * 0.3);
                return HussarsFogApply(half4(color, alpha), i.positionWS);
            }
            ENDHLSL
        }
    }
}
