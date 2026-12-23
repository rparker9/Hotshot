// The rings under a zero-g orb (ZeroGOrb.Looks.cs, on a box around the ground below it): soft violet rings spreading over the ground
// from right under the orb, so you can tell where things will land. It finds the surface from the depth texture (Depth Texture
// must be on in the URP asset). Additive. HDR colour, linear.
Shader "Hotshot/Zero-G Rings"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1.33, 0.5, 2.6, 1)
        _Spacing ("Ring spacing (m)", Range(0.2, 10)) = 1.3
        _Speed ("Ring speed (m per s, outward)", Range(0.1, 20)) = 1.8
        _Width ("Ring width (m)", Range(0.01, 1)) = 0.1
        _Rings ("Brightness", Range(0, 2)) = 0.45
        [HideInInspector] _Reach ("Reach in m (set by code)", Float) = 4
        [HideInInspector] _Height ("Half the box's height in m (set by code)", Float) = 3
        [HideInInspector] _Fade ("Fade (set by code)", Float) = 1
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
            ZTest Always   // the surface comes from the depth texture
            Cull Front     // still there with the camera inside

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Spacing;
                float _Speed;
                float _Width;
                float _Rings;
                float _Reach;
                float _Height;
                float _Fade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float3 from = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP) - TransformObjectToWorld(float3(0, 0, 0));
                float r = length(from.xz);
                float blur = max(fwidth(r), 1e-3);   // keeps far-off rings from shimmering
                clip(_Reach - r);
                clip(_Height - abs(from.y));

                float phase = (r - _Time.y * _Speed) / _Spacing;
                float nearest = abs(frac(phase + 0.5) - 0.5) * _Spacing;
                float rings = exp(-nearest / max(_Width, blur)) * smoothstep(0.0, 0.8, r);
                rings *= 1.0 - smoothstep(0.45, 1.0, r / _Reach);
                rings *= 1.0 - smoothstep(0.4, 1.0, abs(from.y) / _Height);
                return half4(_Color.rgb * (rings * _Rings * _Fade), 1);
            }
            ENDHLSL
        }
    }
}
