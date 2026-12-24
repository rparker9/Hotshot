// The Longinus's spear: the Tri-Lancer's plasma (Hotshot/Plasma Streak) on a mesh, so it holds a shape from every side. White-hot at the
// points, yellow along it, breaking into wisps that go orange at the tail and stream back all the time. More ragged as it goes.
// The mesh: tubes thicker than what's left of them. UV.y runs from the tail (0) to the points (1).
// LonginusSpear sets _Glow and _Whole per spear; the bolt in flight spins by itself (_Spin). HDR colours here are linear.
Shader "Hotshot/Longinus"
{
    Properties
    {
        [HDR] _CoreColor ("Core Color (hot front)", Color) = (6.7, 3.6, 2.0, 1)
        [HDR] _BodyColor ("Body Color", Color) = (3.25, 0.69, 0, 1)
        [HDR] _EndColor ("End Color (tail)", Color) = (2.4, 1.0, 0.03, 1)
        _Ragged ("Ragged (how much the tail breaks up)", Range(0, 3)) = 1.5
        _NoiseAlong ("Noise Along (a metre; more = shorter wisps)", Float) = 7
        _NoiseAcross ("Noise Across (a metre; more = thinner wisps)", Float) = 22
        _Flow ("Flow (m/s, how fast it streams back)", Float) = 1.6
        _Cover ("Cover (0 = adds light, 1 = hides what's behind)", Range(0, 1)) = 0.6
        _Spin ("Spin (turns a second, in flight)", Float) = 0
        _Glow ("Glow (set by LonginusSpear)", Range(0, 3)) = 1
        _Whole ("Whole (set by LonginusSpear)", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha   // premultiplied
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _BodyColor;
                half4 _EndColor;
                float _Ragged;
                float _NoiseAlong;
                float _NoiseAcross;
                float _Flow;
                float _Cover;
                float _Spin;
                float _Glow;
                float _Whole;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float along : TEXCOORD3;
            };

            float3 Turned(float3 v)
            {
                float s, c;
                sincos(frac(_Time.y * _Spin) * 6.2831853, s, c);
                return float3(v.x * c - v.y * s, v.x * s + v.y * c, v.z);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(Turned(input.positionOS.xyz));
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.positionOS = input.positionOS.xyz;
                output.normalWS = TransformObjectToWorldNormal(Turned(input.normalOS));
                output.along = 1.0 - input.uv.y;   // 0 at the points, 1 at the tail
                return output;
            }

            float Hash(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float Noise(float3 p)
            {
                float3 i = floor(p), f = p - i;
                f = f * f * (3.0 - 2.0 * f);
                float near = lerp(lerp(Hash(i), Hash(i + float3(1, 0, 0)), f.x),
                                  lerp(Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)), f.x), f.y);
                float far = lerp(lerp(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), f.x),
                                 lerp(Hash(i + float3(0, 1, 1)), Hash(i + float3(1, 1, 1)), f.x), f.y);
                return lerp(near, far, f.z);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float along = input.along;
                float facing = saturate(dot(normalize(input.normalWS), normalize(GetWorldSpaceViewDir(input.positionWS))));
                float body = 1.0 - sqrt(saturate(1.0 - facing * facing));   // 1 down the middle of the strand, 0 at its edge, as on a flat streak

                // Streams to the tail. +200 keeps the hash positive; wrapped, so it stays sharp after hours.
                float3 p = float3(input.positionOS.xy * _NoiseAcross, input.positionOS.z * _NoiseAlong + frac(_Time.y * 0.01) * 100.0 * _Flow * _NoiseAlong) + 200.0;
                float noise = Noise(p) * 0.55 + Noise(p * 2.3 + 17.0) * 0.45;

                // The noise eats into it: barely at the points, right through at the tail, everywhere as it goes.
                float ragged = _Ragged * lerp(0.25, 1.0, along) + (1.0 - _Whole) * 0.8;
                float heat = body * 1.25 - ragged * noise;
                float amount = smoothstep(0.0, 0.3, heat) * saturate((1.0 - along) * 5.0);
                float core = smoothstep(0.35, 0.8, heat) * (1.0 - along * 0.6);

                half3 color = lerp(_BodyColor.rgb, _EndColor.rgb, smoothstep(0.4, 0.95, along)) * amount + _CoreColor.rgb * core;
                return half4(color * _Glow, saturate(amount * _Cover * min(_Glow, 1.0)));
            }
            ENDHLSL
        }
    }
}
