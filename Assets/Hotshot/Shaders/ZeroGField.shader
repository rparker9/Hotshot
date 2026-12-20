// The zero-g field's wall (ZeroGField builds the tube): a see-through glow, brighter at its silhouette and near the
// ground, with soft bands drifting upward, so it says "up" at a glance. Additive, both sides drawn, no depth written.
// ZeroGField sets Fade on its own copy of the material.
Shader "Hotshot/Zero-G Field"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.45, 0.35, 1.6, 1)
        _Wall ("Wall Brightness", Range(0, 1)) = 0.06
        _Edge ("Edge Brightness", Range(0, 2)) = 0.6
        _EdgePower ("Edge Sharpness", Range(0.5, 8)) = 3
        _Bands ("Band Brightness", Range(0, 1)) = 0.12
        _BandSpacing ("Band Spacing (m)", Float) = 2.5
        _BandSpeed ("Band Speed (m/s, up)", Float) = 1.5
        _BaseGlow ("Ground Glow", Range(0, 2)) = 0.5
        _BaseHeight ("Ground Glow Height (m)", Float) = 1.5
        [HideInInspector] _Fade ("Fade (set by code)", Range(0, 1)) = 1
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
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Wall;
                half _Edge;
                half _EdgePower;
                half _Bands;
                float _BandSpacing;
                float _BandSpeed;
                half _BaseGlow;
                float _BaseHeight;
                half _Fade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 heights : TEXCOORD2;   // x: m above the field's origin, y: 0 bottom .. 1 top
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.heights = float2(input.positionOS.y, input.uv.y);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 view = normalize(GetWorldSpaceViewDir(input.positionWS));
                half facing = abs(dot(normalize(input.normalWS), view));   // both sides
                half edge = pow(saturate(1.0 - facing), _EdgePower) * _Edge;

                float wave = (input.heights.x - _Time.y * _BandSpeed) / max(_BandSpacing, 0.01);
                half band = pow(0.5 + 0.5 * cos(wave * 6.2831853), 4.0) * _Bands;

                half ground = exp(-max(input.heights.x, 0.0) / max(_BaseHeight, 0.01)) * _BaseGlow;
                half top = saturate((1.0 - input.heights.y) * 2.0);   // fades out over its upper half

                half glow = (_Wall + edge + band + ground) * top * _Fade;
                return half4(_Color.rgb * glow, 1);
            }
            ENDHLSL
        }
    }
}
