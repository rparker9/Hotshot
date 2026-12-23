// Havoc's core (HavocCore.Looks.cs, on a unit sphere): a black ball that writhes, with a violet edge and veins that burn
// brighter as it lashes out (_Flare, set by code).
Shader "Hotshot/Dark Core"
{
    Properties
    {
        _Black ("Heart", Color) = (0.004, 0, 0.01, 1)
        [HDR] _Edge ("Edge", Color) = (1.6, 0.18, 5, 1)
        [HDR] _Hot ("Edge as it lashes", Color) = (4.5, 1.8, 8, 1)
        _Writhe ("Writhe (share of its size)", Range(0, 0.6)) = 0.3
        _Speed ("Writhe speed", Float) = 5
        _Flare ("Flare (set by code)", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+10" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Black;
                half4 _Edge;
                half4 _Hot;
                float _Writhe;
                float _Speed;
                float _Flare;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 pattern : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
            };

            float Hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float Noise(float3 p)
            {
                float3 cell = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash(cell), Hash(cell + float3(1, 0, 0)), f.x),
                                 lerp(Hash(cell + float3(0, 1, 0)), Hash(cell + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(Hash(cell + float3(0, 0, 1)), Hash(cell + float3(1, 0, 1)), f.x),
                                 lerp(Hash(cell + float3(0, 1, 1)), Hash(cell + 1.0), f.x), f.y), f.z);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 p = input.positionOS.xyz * 5.0 + 20.0;
                float push = Noise(p + float3(0, _Time.y * _Speed, 0)) - 0.5;
                float3 position = input.positionOS.xyz * (1.0 + push * _Writhe * (2.0 + 2.0 * _Flare));
                output.pattern = p;
                output.positionWS = TransformObjectToWorld(position);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half rim = pow(1.0 - saturate(dot(normalize(input.normalWS), view)), 2.5 - 1.3 * _Flare);
                float vein = abs(Noise(input.pattern * 1.6 - _Time.y * 2.5) - 0.5) * 2.0;   // thin lines where the noise crosses its middle
                half veins = 1.0 - smoothstep(0.0, 0.12 + 0.12 * _Flare, vein);
                half burn = saturate(rim + veins * (0.35 + 0.65 * _Flare));
                return half4(lerp(_Black.rgb, lerp(_Edge.rgb, _Hot.rgb, _Flare), burn), 1);
            }
            ENDHLSL
        }
    }
}
