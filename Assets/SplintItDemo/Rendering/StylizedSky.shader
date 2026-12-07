Shader "SplintIt/StylizedSky"
{
    Properties
    {
        _TopColor ("Top", Color) = (0.43, 0.62, 0.84, 1)
        _HorizonColor ("Horizon", Color) = (0.86, 0.9, 0.89, 1)
        _BottomColor ("Below Horizon", Color) = (0.66, 0.72, 0.6, 1)
        _SunColor ("Sun", Color) = (1, 0.89, 0.69, 1)
        _SunDir ("Direction To Sun", Vector) = (0, 0.5, -0.8, 0)
        _SunSize ("Sun Size", Range(0.0005, 0.05)) = 0.004
        _GlowStrength ("Sun Glow", Range(0, 1)) = 0.35
        _HorizonPower ("Horizon Falloff", Range(0.1, 2)) = 0.5
        _BottomBlend ("Below Horizon Blend", Range(1, 40)) = 8
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            half4 _TopColor;
            half4 _HorizonColor;
            half4 _BottomColor;
            half4 _SunColor;
            float4 _SunDir;
            float _SunSize;
            float _GlowStrength;
            float _HorizonPower;
            float _BottomBlend;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float up = saturate(d.y);
                half3 sky = lerp(_HorizonColor.rgb, _TopColor.rgb, pow(up, _HorizonPower));
                half3 below = lerp(_HorizonColor.rgb, _BottomColor.rgb, saturate(-d.y * _BottomBlend));
                half3 c = d.y >= 0 ? sky : below;
                float3 s = normalize(_SunDir.xyz);
                float sd = saturate(dot(d, s));
                float glow = pow(sd, 6.0) * _GlowStrength * (1.0 - up * 0.5);
                c += _SunColor.rgb * glow;
                float disc = smoothstep(1.0 - _SunSize, 1.0 - _SunSize * 0.5, sd);
                c = lerp(c, _SunColor.rgb * 1.6, disc);
                return half4(c, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
