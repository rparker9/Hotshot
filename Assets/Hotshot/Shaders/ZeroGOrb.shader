// The zero-g orb's bubble (ZeroGOrb.Looks.cs, on a unit sphere): clear in the middle, a bright cyan edge, slow ripples running over a
// wobbling skin. Seen from inside too. Additive. A first version: it doesn't bend what's behind it yet.
Shader "Hotshot/Zero-G Orb"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.35, 1.9, 2.4, 1)
        _Rim ("Edge sharpness", Range(0.5, 8)) = 2.6
        _Fill ("Brightness in the middle", Range(0, 0.5)) = 0.03
        _Ripples ("Ripple brightness", Range(0, 1)) = 0.22
        _Wobble ("Wobble (share of its size)", Range(0, 0.2)) = 0.035
        _Speed ("Speed", Float) = 1.4
        _Fade ("Fade (set by code)", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Rim;
                float _Fill;
                float _Ripples;
                float _Wobble;
                float _Speed;
                float _Fade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 onSphere : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 n = normalize(input.normalOS);
                float t = _Time.y * _Speed;
                float wave = sin(n.x * 4.0 + t * 1.7) + sin(n.y * 5.0 - t * 1.3) + sin(n.z * 4.5 + t);
                float3 position = input.positionOS.xyz * (1.0 + wave / 3.0 * _Wobble);
                output.onSphere = n;
                output.positionWS = TransformObjectToWorld(position);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float rim = pow(1.0 - abs(dot(normalize(input.normalWS), view)), _Rim);
                float3 n = normalize(input.onSphere);
                float t = _Time.y * _Speed;
                float bands = sin(n.y * 14.0 - t * 3.0 + sin(n.x * 5.0 + t) * 1.5 + sin(n.z * 6.0 - t * 0.8) * 1.5);
                float ripples = pow(saturate(bands), 6.0) * _Ripples * (0.3 + rim);
                return half4(_Color.rgb * ((rim + ripples + _Fill) * _Fade), 1);
            }
            ENDHLSL
        }
    }
}
