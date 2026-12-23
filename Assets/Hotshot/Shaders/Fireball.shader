// A chunky cartoon blob (particles: an explosion's fire, chunks and smoke), no texture. Each particle is a puffy ball of
// billows with hard colour bands, hot in the middle to rim at the edge; as it ages it cools and holes eat through it, so
// it breaks up instead of fading. It covers what's behind it, so overlapping blobs read as one lumpy cloud.
// Lit 0 = it glows (fire), 1 = it takes the sun and sky (smoke). Shine adds a wet highlight (goo).
// The particle system must send the custom streams UV (xy), StableRandom.x (z), AgePercent (w), all in TEXCOORD0, like
// Hotshot/Dust. Fades where it meets the ground (needs Depth Texture). HDR colours here are linear.
Shader "Hotshot/Fireball"
{
    Properties
    {
        [HDR] _Hot ("Hot (middle)", Color) = (4, 3.5, 1.6, 1)
        [HDR] _Mid ("Mid", Color) = (2.6, 1.6, 0.08, 1)
        [HDR] _Rim ("Rim", Color) = (1.9, 0.62, 0.02, 1)
        [HDR] _Cooled ("Cooled (rim when old)", Color) = (0.9, 0.2, 0.01, 1)
        _HotAt ("Hot Band (lower = more white)", Range(0, 1.5)) = 0.78
        _MidAt ("Mid Band (lower = more yellow)", Range(0, 1.5)) = 0.42
        _BandSoftness ("Band Softness (0 = cut-out)", Range(0.005, 0.5)) = 0.05
        _Cooling ("Cooling (how much it darkens with age)", Range(0, 2)) = 0.75
        _Billows ("Billows (how lumpy)", Range(0, 1.5)) = 0.7
        _BillowSize ("Billow Size (more = smaller lumps)", Range(0.5, 6)) = 1.35
        _Roll ("Roll (how much the billows churn over its life)", Range(0, 3)) = 0.7
        _BreakFrom ("Breaks Up From (share of its life)", Range(0, 0.95)) = 0.35
        _Lit ("Lit (0 = glows, 1 = sun and sky)", Range(0, 1)) = 0
        _Shine ("Shine (wet highlight, 0 = none)", Range(0, 1)) = 0
        _GroundFade ("Ground Fade (m)", Range(0.01, 2)) = 0.25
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Hot;
                half4 _Mid;
                half4 _Rim;
                half4 _Cooled;
                float _HotAt;
                float _MidAt;
                float _BandSoftness;
                float _Cooling;
                float _Billows;
                float _BillowSize;
                float _Roll;
                float _BreakFrom;
                float _Lit;
                float _Shine;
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

            float2 Hash2(float2 p)
            {
                return frac(sin(float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)))) * 43758.5453);
            }

            // Round lumps: 1 at the middle of each, 0 in the creases between them.
            float Billow(float2 p)
            {
                float2 cell = floor(p);
                float2 f = p - cell;
                float nearest = 1.0;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 to = float2(x, y) + Hash2(cell + float2(x, y)) - f;
                        nearest = min(nearest, dot(to, to));
                    }
                return 1.0 - nearest;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 from = input.data.xy * 2.0 - 1.0;
                float seed = input.data.z * 97.0;
                float age = input.data.w;
                float r2 = dot(from, from);

                float2 p = from * _BillowSize + seed;
                float big = Billow(p + float2(0, -age * _Roll));
                float small = Billow(p * 2.1 + 17.0 + float2(0, -age * _Roll * 1.5));

                // How solid it is here: a ball, its edge pushed about by the billows, less and less of it with age.
                float body = 1.0 - r2 - (1.0 - big) * _Billows - (1.0 - small) * _Billows * 0.3;
                float gone = saturate((age - _BreakFrom) / (1.0 - _BreakFrom));
                body -= gone * (0.25 + 1.1 * (1.0 - small)) + gone * gone * gone * 0.8;
                clip(body);

                float heat = body * 0.75 + big * 0.35 - age * _Cooling;
                half3 color = lerp(_Rim.rgb, _Cooled.rgb, saturate(age * 1.3));
                color = lerp(color, _Mid.rgb, smoothstep(_MidAt - _BandSoftness, _MidAt + _BandSoftness, heat));
                color = lerp(color, _Hot.rgb, smoothstep(_HotAt - _BandSoftness, _HotAt + _BandSoftness, heat));

                if (_Lit > 0.0)
                {
                    float3 normalVS = float3(from * 0.8, sqrt(saturate(1.0 - r2 * 0.64)));
                    float3 normalWS = normalize(mul((float3x3)UNITY_MATRIX_I_V, normalVS));
                    Light sun = GetMainLight();
                    float lit = smoothstep(0.35, 0.65, dot(normalWS, sun.direction) * 0.5 + 0.5);   // two tones
                    color *= lerp(half3(1, 1, 1), SampleSH(normalWS) + sun.color * lit * 0.6, _Lit);
                }

                // A hard cartoon glint, up and to the left, bent by the billows so it isn't the same on every blob.
                if (_Shine > 0.0)
                {
                    float2 glint = from - float2(-0.22, 0.28) + (big - 0.6) * 0.35;
                    color += (1.0 - smoothstep(0.18, 0.24, length(glint * float2(1.0, 1.5)))) * _Shine
                           * lerp(half3(1, 1, 1), SampleSH(float3(0, 1, 0)) + GetMainLight().color * 0.5, _Lit);
                }

                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float gap = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams) - input.eyeDepth;
                float alpha = smoothstep(0.0, 0.06, body) * saturate(gap / _GroundFade);
                return half4(color * input.color.rgb, alpha * input.color.a);
            }
            ENDHLSL
        }
    }
}
