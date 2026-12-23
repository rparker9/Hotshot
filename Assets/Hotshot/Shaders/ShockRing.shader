// An explosion's shock ring (one camera-facing particle), no texture: a thin bright ring at the particle's edge, so the
// particle's size is the ring's diameter. It's the outline of a sphere, so it reads the same from anywhere. Additive;
// thins with the particle's alpha. Fades where it meets the ground (needs Depth Texture). HDR colour, linear.
Shader "Hotshot/Shock Ring"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (2.2, 1.8, 0.7, 1)
        _Width ("Width (share of the radius)", Range(0.01, 0.6)) = 0.14
        _GroundFade ("Ground Fade (m)", Range(0.01, 2)) = 0.3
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Width;
                float _GroundFade;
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
                float eyeDepth : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.color = input.color;
                output.uv = input.uv;
                output.eyeDepth = -TransformWorldToView(positionWS).z;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float r = length(input.uv * 2.0 - 1.0);
                float width = max(_Width * input.color.a, 1e-3);
                // Sharp outside, trailing off inward.
                float ring = smoothstep(1.0 - width, 1.0, r) * (1.0 - smoothstep(0.98, 1.0, r));

                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float gap = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams) - input.eyeDepth;
                return half4(_Color.rgb * input.color.rgb * (ring * input.color.a * saturate(gap / _GroundFade)), 1);
            }
            ENDHLSL
        }
    }
}
