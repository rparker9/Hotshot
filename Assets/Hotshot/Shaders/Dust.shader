// Dust and grit kicked up (particles, like the Concusser's), no texture:
//   - each particle is a lumpy puff (noise eats its edge, different for each, more as it ages, so a cloud thins into
//     wisps), shaded like a ball: lit from the sun and the sky, darker underneath
//   - fades where it meets the ground instead of cutting off (needs Depth Texture)
// Tinted by Color and the particle's colour. The particle system must send the custom streams ConcussionWave sets:
// UV (xy), StableRandom.x (z), AgePercent (w), all in TEXCOORD0.
Shader "Hotshot/Dust"
{
    Properties
    {
        _Color ("Color", Color) = (0.62, 0.56, 0.48, 0.45)
        _Shade ("Underside Darkness", Range(0, 1)) = 0.55
        _Sun ("Sunlight", Range(0, 2)) = 0.6
        _Lumps ("Lumpiness", Range(0, 1)) = 0.6
        _LumpSize ("Lump Size", Range(1, 8)) = 3
        _Wisp ("Thins With Age", Range(0, 1)) = 0.5
        _GroundFade ("Ground Fade (m)", Range(0.01, 2)) = 0.3
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RealtimeLights.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Shade;
                float _Sun;
                float _Lumps;
                float _LumpSize;
                float _Wisp;
                float _GroundFade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 data : TEXCOORD0;   // uv, random, age 0..1
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float4 data : TEXCOORD0;
                float eyeDepth : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.color = input.color;
                output.data = input.data;
                output.eyeDepth = -TransformWorldToView(positionWS).z;
                return output;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 from = input.data.xy * 2.0 - 1.0;
                float seed = input.data.z * 97.0;
                float age = input.data.w;

                // Lumpy edge: two layers of noise, its own for each puff, eating more as it ages
                float2 p = from * _LumpSize + seed;
                float lumps = Noise(p) * 0.65 + Noise(p * 2.3 + 11.0) * 0.35;
                float r2 = dot(from, from);
                float body = saturate(1.0 - r2 - (lumps - 0.3) * _Lumps * (0.6 + age * _Wisp * 1.5));
                body = body * body;
                clip(body - 0.002);

                // Shaded like a ball facing you: lit from the sun and the sky, darker underneath
                float3 normalVS = float3(from * 0.8, sqrt(saturate(1.0 - r2 * 0.64)));
                float3 normalWS = normalize(mul((float3x3)UNITY_MATRIX_I_V, normalVS));
                Light sun = GetMainLight();
                float lit = saturate(dot(normalWS, sun.direction) * 0.5 + 0.5);
                float sky = lerp(1.0 - _Shade, 1.0, normalWS.y * 0.5 + 0.5);
                float3 color = _Color.rgb * input.color.rgb * (sky + sun.color * lit * _Sun * 0.5);

                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float gap = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams) - input.eyeDepth;
                float ground = saturate(gap / _GroundFade);
                return half4(color, _Color.a * input.color.a * body * ground);
            }
            ENDHLSL
        }
    }
}
