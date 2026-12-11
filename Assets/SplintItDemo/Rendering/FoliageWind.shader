// Low-poly foliage with vertex wind sway for URP (Quest friendly).
//  - Sway weight = vertex colour alpha (0 at the root, 1 at the tip) when _UseVertexWeight = 1,
//    otherwise the constant _Weight (for flower heads that ride on top of a stem tip).
//  - Phase comes from world position, so neighbouring blades move together and static batching is fine.
//  - Lighting: Lambert main light (+ main light shadows when enabled) + ambient SH + fog. No specular.
//  - SRP Batcher compatible (all material properties in UnityPerMaterial), GPU instancing and
//    single-pass instanced / multiview stereo supported.
Shader "SplintIt/FoliageWind"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.45, 0.65, 0.3, 1)
        _RootShade ("Root Shade (multiplier at weight 0)", Range(0, 1)) = 0.85
        _WindStrength ("Wind Strength (m at tip)", Float) = 0.03
        _WindSpeed ("Wind Speed", Float) = 1.3
        _WindScale ("Wind Spatial Scale", Float) = 0.12
        _WindDirection ("Wind Direction (xz)", Vector) = (1, 0, 0.35, 0)
        _UseVertexWeight ("Use Vertex Alpha Weight", Float) = 1
        _Weight ("Constant Weight", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        LOD 100

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _RootShade;
            float _WindStrength;
            float _WindSpeed;
            float _WindScale;
            float4 _WindDirection;
            float _UseVertexWeight;
            float _Weight;
        CBUFFER_END

        float SwayWeight(float4 color)
        {
            return lerp(_Weight, color.a, step(0.5, _UseVertexWeight));
        }

        float3 ApplyWind(float3 positionWS, float weight)
        {
            float2 dir = _WindDirection.xz;
            dir = dir / max(length(dir), 1e-4);
            float t = _Time.y * _WindSpeed;
            float2 p = positionWS.xz * _WindScale;
            // slow gust wave travelling along the wind + a faster flutter
            float gust = sin(t + dot(p, dir) * 6.2831) * 0.6 + sin(t * 2.3 + p.x * 3.1 + p.y * 2.7) * 0.4;
            float sway = (0.35 + 0.65 * (gust * 0.5 + 0.5)) * weight * weight;   // quadratic: tips move most
            float3 offset = float3(dir.x, 0, dir.y) * sway * _WindStrength;
            offset.y = -0.25 * sway * _WindStrength * weight;                    // bend, don't stretch
            return positionWS + offset;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half   shade      : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float w = SwayWeight(input.color);
                float3 positionWS = ApplyWind(TransformObjectToWorld(input.positionOS.xyz), w);
                o.positionWS = positionWS;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.shade = lerp(_RootShade, 1.0, saturate(w));
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half3 n = normalize(input.normalWS);
                #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #else
                    float4 shadowCoord = float4(0, 0, 0, 0);
                #endif
                Light mainLight = GetMainLight(shadowCoord);
                half ndl = saturate(dot(n, mainLight.direction));
                half3 direct = mainLight.color * (ndl * mainLight.distanceAttenuation * mainLight.shadowAttenuation);
                half3 ambient = SampleSH(n);
                half3 albedo = _BaseColor.rgb * input.shade;
                half3 color = albedo * (direct + ambient);
                color = MixFog(color, input.fogFactor);
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthVert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 positionWS = ApplyWind(TransformObjectToWorld(input.positionOS.xyz), SwayWeight(input.color));
                o.positionCS = TransformWorldToHClip(positionWS);
                return o;
            }

            half4 DepthFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
