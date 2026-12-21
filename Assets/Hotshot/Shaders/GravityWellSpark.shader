// The gravity well's streaks, glints and sparks (particles from GravityWellView): a soft additive glow, no texture.
Shader "Hotshot/Gravity Well Spark"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (3.2, 2.6, 5, 1)
        _Sharpness ("Sharpness", Range(0.5, 8)) = 2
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
                float _Sharpness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 from = input.uv * 2.0 - 1.0;
                float2 soft = saturate(1.0 - from * from);
                float glow = pow(max(soft.x * soft.y, 1e-4), _Sharpness);
                return half4(_Color.rgb * input.color.rgb * (glow * input.color.a), 1);
            }
            ENDHLSL
        }
    }
}
