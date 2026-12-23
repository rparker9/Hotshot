// The Supercritical's beam (HeldBeam, on a LineRenderer): a thin hot core in a wider glow, with ripples of heat running down it.
// The LineRenderer: Texture Mode Stretch, Alignment View, so U runs muzzle (0) to end (1) and V across it.
// HeldBeam sets _Heat (red to white), _Fade (brightness) and _Length (m, so the ripples stay the same size).
Shader "Hotshot/Heat Beam"
{
    Properties
    {
        [HDR] _Cold ("Color on something cold", Color) = (3, 0.18, 0.03, 1)
        [HDR] _Hot ("Color on something white-hot", Color) = (6, 3.6, 1.6, 1)
        _Core ("Core (share of the width)", Range(0.02, 1)) = 0.22
        _Ripples ("Ripples per metre", Float) = 2.5
        _Flow ("Flow (m/s)", Float) = 9
        _Heat ("Heat (set by HeldBeam)", Range(0, 1)) = 0.3
        _Fade ("Fade (set by HeldBeam)", Range(0, 1)) = 1
        _Length ("Length (set by HeldBeam)", Float) = 10
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+1" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha   // premultiplied
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Cold;
                half4 _Hot;
                float _Core;
                float _Ripples;
                float _Flow;
                float _Heat;
                float _Fade;
                float _Length;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float along = (input.uv.x * _Length - _Time.y * _Flow) * _Ripples * 6.2831853;
                float ripple = 0.5 + 0.25 * sin(along) + 0.25 * sin(along * 2.37 + 1.7);
                float across = abs(input.uv.y - 0.5) * 2.0;
                float width = _Core * lerp(0.75, 1.25, ripple);
                half core = 1.0 - smoothstep(width * 0.5, width, across);
                half glow = pow(saturate(1.0 - across), 2.5) * lerp(0.25, 0.6, ripple);
                half3 color = lerp(_Cold.rgb, _Hot.rgb, _Heat);
                half3 light = color * glow + lerp(color, max(color, _Hot.rgb), 0.7) * core;
                return half4(light, core * 0.8) * _Fade;
            }
            ENDHLSL
        }
    }
}
