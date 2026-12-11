// SplintIt main menu: stylised flowing water for the diorama river + waterfall (URP, transparent, Quest friendly).
// Mesh UVs: u = 0..1 across the stream, v = metres along the flow. Vertex alpha: 0 = river, ~1 = waterfall.
// Procedural streaks scroll along v (faster on the fall), foamy banks, soft sun glint; the fall fades out at its end.
Shader "SplintIt/MenuWater"
{
    Properties
    {
        _DeepColor ("Deep", Color) = (0.08, 0.47, 0.66, 0.92)
        _ShallowColor ("Shallow", Color) = (0.36, 0.82, 0.90, 0.92)
        _FoamColor ("Foam", Color) = (0.92, 0.98, 1.0, 1)
        _Speed ("River Speed (m/s)", Float) = 0.22
        _FallSpeed ("Fall Speed (m/s)", Float) = 1.4
        _StreakScale ("Streak Scale", Float) = 9
        _GlintStrength ("Glint", Range(0, 2)) = 0.6
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _DeepColor;
                half4 _ShallowColor;
                half4 _FoamColor;
                float _Speed;
                float _FallSpeed;
                float _StreakScale;
                half _GlintStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                half   fall       : TEXCOORD3;
                half   fogFactor  : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = input.uv;
                o.fall = input.color.a;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half fall = saturate(i.fall * 1.6);
                float speed = lerp(_Speed, _FallSpeed, fall);
                float across = abs(i.uv.x * 2 - 1);                       // 0 centre .. 1 bank
                float2 p = float2(i.uv.x * 3.0, (i.uv.y - _Time.y * speed) * _StreakScale * lerp(1.0, 0.55, fall));
                float n = Noise(p) * 0.6 + Noise(p * 2.3 + 5.1) * 0.4;
                float streak = smoothstep(0.58, 0.8, n);
                half3 col = lerp(_DeepColor.rgb, _ShallowColor.rgb, saturate(across * 0.9 + n * 0.25));
                float foam = smoothstep(0.72, 0.98, across + n * 0.25) + streak * lerp(0.35, 0.8, fall);
                col = lerp(col, _FoamColor.rgb, saturate(foam) * 0.85);
                // soft sun glint from the main light
                Light l = GetMainLight();
                half3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                half3 nrm = normalize(i.normalWS + half3(n - 0.5, 0, n - 0.5) * 0.25);
                half spec = pow(saturate(dot(reflect(-l.direction, nrm), v)), 48) * _GlintStrength;
                col += l.color * spec;
                col *= lerp(0.85h, 1.05h, saturate(dot(nrm, l.direction) * 0.5 + 0.5));
                half a = lerp(_DeepColor.a, 0.95h, saturate(foam));
                a *= 1 - smoothstep(0.82, 1.0, i.fall);                  // the fall dissolves into mist
                col = MixFog(col, i.fogFactor);
                return half4(col, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
