// The zero-g field's rings (ZeroGField draws it on a box around the column): cyan rings rushing outward over the ground
// from where the shell landed, then climbing whatever stands in the column (walls, the truck, floating things) faster than
// they spread, the first one a bright fast burst, and a faint ring where the field ends on the ground. It finds the
// surface from the depth texture, so the column itself is never drawn.
// Needs Depth Texture on the URP asset. Additive. ZeroGField sets the hidden properties on its own copy of the material.
Shader "Hotshot/Zero-G Field"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.5, 2.2, 2.6, 1)
        _Spacing ("Ring Spacing (m)", Range(0.2, 10)) = 1.5
        _Speed ("Ring Speed (m per s, outward)", Range(0.1, 20)) = 3
        _ClimbSpeed ("Climb Speed (m per s, up)", Range(0.1, 40)) = 6
        _Width ("Ring Width (m)", Range(0.01, 1)) = 0.08
        _Rings ("Ring Brightness", Range(0, 2)) = 0.6
        _Burst ("Burst Brightness", Range(0, 10)) = 3
        _BurstSpeed ("Burst Speed (m per s)", Range(1, 60)) = 18
        _BurstWidth ("Burst Width (m)", Range(0.05, 3)) = 0.4
        _Edge ("Edge Brightness", Range(0, 2)) = 0.5
        _EdgeWidth ("Edge Width (m)", Range(0.02, 1)) = 0.12

        [HideInInspector] _Radius ("Radius (set by code)", Float) = 6
        [HideInInspector] _Height ("Height (set by code)", Float) = 30
        [HideInInspector] _Below ("Below (set by code)", Float) = 2
        [HideInInspector] _Age ("Age (set by code)", Float) = 0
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
                float _ClimbSpeed;
                float _Width;
                float _Rings;
                float _Burst;
                float _BurstSpeed;
                float _BurstWidth;
                float _Edge;
                float _EdgeWidth;
                float _Radius;
                float _Height;
                float _Below;
                float _Age;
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
                float3 surface = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                // The box spans Below under the origin to Height over it
                float3 origin = TransformObjectToWorld(float3(0, -0.5 + _Below / (_Height + _Below), 0));

                float3 from = surface - origin;
                float out_ = length(from.xz);   // how far out from where it landed
                float up = from.y;
                clip(_Radius - out_);
                clip(_Height - up);
                clip(up + _Below);

                // How far a ring has to travel to get here, as ground metres: out along the ground, then up, faster
                float s = out_ + max(up, 0.0) * (_Speed / _ClimbSpeed);
                float blur = max(fwidth(s), 1e-3);   // keeps far-off rings from shimmering

                // Rings moving outward then up, everywhere the burst has passed (so they start with it), fading in near the
                // middle and out toward the top
                float burstAt = _Age * _BurstSpeed;
                float phase = (s - _Age * _Speed) / _Spacing;
                float nearest = abs(frac(phase + 0.5) - 0.5) * _Spacing;
                float rings = exp(-nearest / max(_Width, blur)) * _Rings;
                rings *= step(s, max(burstAt, _Age * _Speed)) * smoothstep(0.0, 1.0, s) * lerp(1.0, 0.6, out_ / _Radius);
                rings *= 1.0 - smoothstep(0.6, 1.0, up / _Height);

                // The burst: one bright ring racing out over the ground as it opens
                float burst = exp(-abs(s - burstAt) / max(_BurstWidth, blur)) * _Burst * saturate(1.0 - burstAt / (_Radius * 1.2));

                // Where it ends, on the ground
                float edge = exp(-(_Radius - out_) / max(_EdgeWidth, fwidth(out_))) * _Edge * saturate(burstAt / _Radius - 0.9);
                edge *= exp(-max(abs(up) - 0.3, 0.0) * 2.0);

                return half4(_Color.rgb * ((rings + burst + edge) * _Fade), 1);
            }
            ENDHLSL
        }
    }
}
