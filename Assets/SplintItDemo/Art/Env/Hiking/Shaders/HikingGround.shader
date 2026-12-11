// Hiking terrain: painted colour map (RGB) with a dirt mask (A), plus two tiling world-space detail maps
// (grass / trail dirt, neutral grey = no change) blended by that mask. Detail fades out with distance to avoid
// shimmer. Wrapped Lambert + SH ambient, receives main-light shadows, fog. SRP Batcher + stereo instancing.
Shader "SplintIt/HikingGround"
{
    Properties
    {
        _BaseMap ("Paint (RGB) + Dirt Mask (A)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _GrassDetail ("Grass Detail (grey = neutral)", 2D) = "gray" {}
        _DirtDetail ("Dirt Detail (grey = neutral)", 2D) = "gray" {}
        _GrassTiling ("Grass Tiling (m)", Float) = 1.6
        _DirtTiling ("Dirt Tiling (m)", Float) = 1.3
        _DetailStrength ("Detail Strength", Range(0, 1.5)) = 0.9
        _DetailFade ("Detail Fade Distance (m)", Float) = 45
        _Wrap ("Light Wrap", Range(0, 1)) = 0.1
        _ShadowTint ("Shadow Tint", Color) = (0.8, 0.86, 1.0, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        LOD 100

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_GrassDetail); SAMPLER(sampler_GrassDetail);
        TEXTURE2D(_DirtDetail); SAMPLER(sampler_DirtDetail);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _GrassTiling;
            float _DirtTiling;
            half _DetailStrength;
            float _DetailFade;
            half _Wrap;
            half4 _ShadowTint;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #include "HikingLighting.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half3 vertexLight : TEXCOORD3;
                half fogFactor : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                o.vertexLight = HikingVertexLights(o.positionWS, o.normalWS);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 paint = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                float2 w = input.positionWS.xz;
                half3 g = SAMPLE_TEXTURE2D(_GrassDetail, sampler_GrassDetail, w / _GrassTiling).rgb;
                half3 d = SAMPLE_TEXTURE2D(_DirtDetail, sampler_DirtDetail, w / _DirtTiling).rgb;
                half3 detail = lerp(g, d, paint.a) * 2.0h;
                float dist = distance(input.positionWS, GetCameraPositionWS());
                half k = _DetailStrength * saturate(1.0 - dist / _DetailFade);
                half3 albedo = paint.rgb * _BaseColor.rgb * lerp(half3(1, 1, 1), detail, k);
                half3 color = HikingShade(albedo, input.positionWS, normalize(input.normalWS), _Wrap, _ShadowTint.rgb, input.vertexLight);
                return half4(MixFog(color, input.fogFactor), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };
            Varyings DepthVert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return o;
            }
            half4 DepthFrag(Varyings input) : SV_Target { return input.positionCS.z; }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
