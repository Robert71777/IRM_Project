// SplintIt main menu skybox: deep brand-teal gradient with a luminous horizon band, a warm sun glow and faint
// drifting cloud wisps / sparkles. Cheap (a few noise taps per pixel), stereo-instancing safe.
Shader "SplintIt/MenuSky"
{
    Properties
    {
        _TopColor ("Zenith", Color) = (0.03, 0.12, 0.15, 1)
        _MidColor ("Upper Sky", Color) = (0.06, 0.25, 0.29, 1)
        _HorizonColor ("Horizon", Color) = (0.40, 0.74, 0.72, 1)
        _BottomColor ("Below", Color) = (0.04, 0.17, 0.20, 1)
        _SunColor ("Sun Glow", Color) = (1.0, 0.86, 0.62, 1)
        _SunDir ("Direction To Sun", Vector) = (-0.3, 0.35, 0.88, 0)
        _GlowStrength ("Sun Glow", Range(0, 2)) = 0.55
        _WispColor ("Wisps", Color) = (0.55, 0.85, 0.85, 1)
        _WispStrength ("Wisps", Range(0, 1)) = 0.18
        _StarStrength ("Sparkles", Range(0, 2)) = 0.6
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TopColor, _MidColor, _HorizonColor, _BottomColor, _SunColor, _WispColor;
                float4 _SunDir;
                half _GlowStrength, _WispStrength, _StarStrength;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            float Hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float Noise(float3 x)
            {
                float3 i = floor(x), f = frac(x);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(lerp(Hash(i), Hash(i + float3(1, 0, 0)), f.x), lerp(Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), f.x), lerp(Hash(i + float3(0, 1, 1)), Hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 d = normalize(i.dir);
                float y = d.y;
                half3 c;
                if (y >= 0)
                {
                    c = lerp(_HorizonColor.rgb, _MidColor.rgb, smoothstep(0.0, 0.32, y));
                    c = lerp(c, _TopColor.rgb, smoothstep(0.3, 1.0, y));
                }
                else
                {
                    c = lerp(_HorizonColor.rgb, _BottomColor.rgb, smoothstep(0.0, 0.3, -y));
                }
                // soft horizon haze band
                c += _HorizonColor.rgb * 0.18 * exp(-abs(y) * 14.0);
                // sun glow (no hard disc: calm, and nothing to stare at in VR)
                float sd = saturate(dot(d, normalize(_SunDir.xyz)));
                c += _SunColor.rgb * (pow(sd, 8.0) * 0.35 + pow(sd, 64.0) * 0.6) * _GlowStrength;
                // drifting wisps around the horizon
                float3 q = d * float3(3.0, 9.0, 3.0) + float3(_Time.y * 0.01, 0, _Time.y * 0.006);
                float w = Noise(q) * 0.6 + Noise(q * 2.1) * 0.4;
                float band = exp(-abs(y - 0.08) * 7.0);
                c = lerp(c, _WispColor.rgb, smoothstep(0.55, 0.85, w) * band * _WispStrength);
                // sparse sparkles high in the sky, gently twinkling
                float3 s = d * 140.0;
                float h = Hash(floor(s));
                float tw = 0.6 + 0.4 * sin(_Time.y * (1.0 + h * 2.0) + h * 40.0);
                float core = smoothstep(0.32, 0.0, length(frac(s) - 0.5));
                float star = step(0.9982, h) * core * smoothstep(0.25, 0.7, y) * tw;
                c += star * _StarStrength;
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
