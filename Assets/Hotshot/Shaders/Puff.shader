// A soft round particle, no texture: glows (bolts, flashes, embers) and puffs (fireballs, smoke).
// Additive 1 = it adds light (glow, fire); 0 = it covers what's behind (smoke). Lumps breaks up the round edge and
// mottles the inside, so overlapping puffs read as a billowing cloud; give the particles a random start rotation so
// they don't all share one shape. Sharpness: how quickly it falls off from the middle (higher = a tighter hot core).
// The particle's colour (start colour, colour over lifetime) tints it and its alpha fades it; Color is an HDR boost.
Shader "Hotshot/Puff"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1, 1, 1, 1)
        [Toggle] _Additive ("Additive", Float) = 1
        _Sharpness ("Sharpness", Range(0.3, 6)) = 1.5
        _Lumps ("Lumps", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha   // premultiplied: additive by writing no alpha, covering by writing it
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Additive;
                float _Sharpness;
                float _Lumps;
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
                output.color = input.color * _Color;
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.uv * 2.0 - 1.0;
                float r = length(p);

                // A lumpy edge: a few lobes around the rim, pulled in by up to half the radius.
                float a = atan2(p.y, p.x);
                float lobes = sin(a * 5.0 + 1.3) * 0.5 + sin(a * 9.0 + 4.1) * 0.3 + sin(a * 3.0 + 2.2) * 0.2;
                float edge = 1.0 - _Lumps * 0.45 * (0.5 + 0.5 * lobes);
                float mask = pow(saturate(1.0 - r / edge), _Sharpness);

                // Mottling inside, so the middle isn't flat.
                float mottle = sin(p.x * 7.0 + 1.7) * sin(p.y * 6.0 + 0.4) * 0.5 + 0.5;
                float shade = 1.0 - _Lumps * 0.35 * mottle;

                float amount = mask * input.color.a;
                half3 color = input.color.rgb * shade * amount;
                return half4(color, amount * (1.0 - _Additive));
            }
            ENDHLSL
        }
    }
}
