// A short, ragged streak of plasma (PlasmaStreak on a LineRenderer: the Tri-Lancer's bolt and its muzzle spear): white-hot
// at the front, bright yellow along the body, breaking into wisps that go orange at the end. No texture.
// The LineRenderer: Texture Mode Stretch, Alignment View, so U runs front (0) to end (1) and V across it.
// PlasmaStreak sets _Fade (brightness) and _Seed (so no two look the same) per line.
// HDR colours here are linear: a green of 0.2 is already red-orange, so yellow wants 0.7+ and orange about 0.4.
Shader "Hotshot/Plasma Streak"
{
    Properties
    {
        [HDR] _CoreColor ("Core Color (hot front)", Color) = (5, 4.4, 2.2, 1)
        [HDR] _BodyColor ("Body Color", Color) = (3, 2.3, 0.1, 1)
        [HDR] _EndColor ("End Color", Color) = (2.4, 1.0, 0.03, 1)
        _Nose ("Nose (share of the length that's rounded)", Range(0.01, 0.5)) = 0.08
        _EndWidth ("End Width (of the front's)", Range(0, 1)) = 0.45
        _Ragged ("Ragged (how much the end breaks up)", Range(0, 3)) = 1.9
        _NoiseAlong ("Noise Along (more = shorter wisps)", Float) = 13
        _NoiseAcross ("Noise Across (more = thinner wisps)", Float) = 2.6
        _Flow ("Flow (how fast it streams back)", Float) = 14
        _Cover ("Cover (0 = adds light, 1 = hides what's behind; keeps it yellow in daylight)", Range(0, 1)) = 0.6
        _Fade ("Fade (set by PlasmaStreak)", Range(0, 1)) = 1
        _Seed ("Seed (set by PlasmaStreak)", Float) = 0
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
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _BodyColor;
                half4 _EndColor;
                float _Nose;
                float _EndWidth;
                float _Ragged;
                float _NoiseAlong;
                float _NoiseAcross;
                float _Flow;
                float _Cover;
                float _Fade;
                float _Seed;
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

            float Hash(float2 p)
            {
                p = frac(p * float2(0.1031, 0.1030));
                p += dot(p, p.yx + 33.33);
                return frac((p.x + p.y) * p.x);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = p - i;
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float along = input.uv.x;               // 0 at the front, 1 at the end
                float across = input.uv.y * 2.0 - 1.0;  // -1..1

                float outline = sqrt(saturate(along / _Nose)) * lerp(1.0, _EndWidth, along);
                float body = saturate(1.0 - abs(across) / max(outline, 1e-3));

                // Streams toward the end, a different stretch of noise for each streak. +100 keeps the hash positive.
                float2 p = float2(along * _NoiseAlong - frac(_Time.y * 0.1) * 10.0 * _Flow, across * _NoiseAcross) + float2(1000.0, 100.0) + _Seed;
                float noise = Noise(p) * 0.55 + Noise(p * 2.3 + 17.0) * 0.45;

                // The noise eats into it: barely at the front, right through at the end.
                float heat = body - _Ragged * noise * lerp(0.25, 1.0, along);
                float amount = smoothstep(0.0, 0.3, heat) * saturate((1.0 - along) * 4.0);
                float core = smoothstep(0.35, 0.8, heat) * (1.0 - along);

                half3 color = lerp(_BodyColor.rgb, _EndColor.rgb, smoothstep(0.4, 0.95, along)) * amount
                            + _CoreColor.rgb * core;
                float strength = _Fade * input.color.a;
                return half4(color * input.color.rgb * strength, saturate(amount * _Cover * strength));
            }
            ENDHLSL
        }
    }
}
