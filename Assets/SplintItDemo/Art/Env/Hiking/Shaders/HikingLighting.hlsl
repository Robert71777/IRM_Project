// Shared stylised lighting for the hiking environment shaders (URP forward, Quest friendly).
#ifndef SPLINTIT_HIKING_LIGHTING_INCLUDED
#define SPLINTIT_HIKING_LIGHTING_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// Wrapped Lambert main light + SH ambient + additional lights (per-vertex on Quest, per-pixel on PC) + shadow tint.
half3 HikingShade(half3 albedo, float3 positionWS, half3 normalWS, half wrap, half3 shadowTint, half3 vertexLight)
{
    #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE) || defined(_MAIN_LIGHT_SHADOWS_SCREEN)
        float4 shadowCoord = TransformWorldToShadowCoord(positionWS);
    #else
        float4 shadowCoord = float4(0, 0, 0, 0);
    #endif
    Light mainLight = GetMainLight(shadowCoord);
    half ndl = dot(normalWS, mainLight.direction);
    half lit = saturate((ndl + wrap) / (1.0h + wrap));
    half shadow = mainLight.shadowAttenuation * mainLight.distanceAttenuation;
    half3 direct = mainLight.color * lit * shadow;
    // stylised: shadowed / back-facing areas pick up a cool tint instead of going flat grey
    half3 ambient = SampleSH(normalWS) * lerp(shadowTint, half3(1, 1, 1), lit * shadow);
    half3 add = vertexLight;
    #if defined(_ADDITIONAL_LIGHTS) && !USE_CLUSTER_LIGHT_LOOP
        uint count = GetAdditionalLightsCount();
        for (uint i = 0u; i < count; ++i)
        {
            Light l = GetAdditionalLight(i, positionWS);
            add += l.color * (l.distanceAttenuation * saturate(dot(normalWS, l.direction) * 0.8 + 0.2));
        }
    #endif
    return albedo * (direct + ambient + add);
}

half3 HikingVertexLights(float3 positionWS, half3 normalWS)
{
    #if defined(_ADDITIONAL_LIGHTS_VERTEX)
        return VertexLighting(positionWS, normalWS);
    #else
        return half3(0, 0, 0);
    #endif
}

float4 HikingShadowPositionCS(float3 positionWS, float3 normalWS, float3 lightDirection)
{
    float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirection));
    #if UNITY_REVERSED_Z
        positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
    #else
        positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
    #endif
    return positionCS;
}
#endif
