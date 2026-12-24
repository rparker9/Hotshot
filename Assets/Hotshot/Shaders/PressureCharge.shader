// A lump of molten eco in a dark crust (StickyCharge; its shell in flight). Glowing cracks run between plates: thin and red when cool,
// wide and white-hot at the end, more of them the more it's been fed, while the plates bulge apart. No texture: a ball mesh.
// StickyCharge sets _Heat, _Fed, _Pulse and _Seed per charge. HDR colours here are linear.
Shader "Hotshot/Pressure Charge"
{
    Properties
    {
        _Crust ("Crust", Color) = (0.05, 0.035, 0.035, 1)
        [HDR] _Cool ("Cracks, Cool", Color) = (2.2, 0.06, 0.015, 1)
        [HDR] _Warm ("Cracks, Warm", Color) = (4.5, 0.75, 0.05, 1)
        [HDR] _Hot ("Cracks, About to Blow", Color) = (9, 6, 2.8, 1)
        _Plates ("Plates (more = smaller)", Range(1, 6)) = 2.3
        _Thin ("Crack Width, Cool", Range(0.005, 0.3)) = 0.05
        _Wide ("Crack Width, About to Blow", Range(0.01, 0.6)) = 0.3
        _Bulge ("Bulge (share of its size)", Range(0, 0.5)) = 0.16
        _Heat ("Heat (set by StickyCharge)", Range(0, 1)) = 0.3
        _Fed ("Fed (set by StickyCharge)", Range(0, 1)) = 0
        _Pulse ("Pulse (set by StickyCharge)", Range(0, 1)) = 0
        _Seed ("Seed (set by StickyCharge)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Crust;
            half4 _Cool;
            half4 _Warm;
            half4 _Hot;
            float _Plates;
            float _Thin;
            float _Wide;
            float _Bulge;
            float _Heat;
            float _Fed;
            float _Pulse;
            float _Seed;
        CBUFFER_END

        float3 Hash3(float3 p)
        {
            p = float3(dot(p, float3(127.1, 311.7, 74.7)), dot(p, float3(269.5, 183.3, 246.1)), dot(p, float3(113.5, 271.9, 124.6)));
            return frac(sin(p) * 43758.5453);
        }

        // Every pass uses this, so depth matches what's drawn. The bulge is slow lumps, bigger with heat.
        float3 Swollen(float3 positionOS)
        {
            float3 way = normalize(positionOS);
            float3 p = way * 3.0 + _Seed;
            float lumps = sin(p.x * 1.7 + 0.6) * sin(p.y * 1.9 + 2.1) * sin(p.z * 1.6 + 4.0);
            return positionOS * (1.0 + _Bulge * (0.35 + _Heat) * lumps + _Bulge * 0.4 * _Pulse * _Heat);
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 way : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(Swollen(input.positionOS.xyz));
                output.way = input.positionOS.xyz;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // Plates: the nearest two points; where they're as near as each other is a crack. Fed: more, smaller plates.
                float3 p = normalize(input.way) * _Plates * (1.0 + 0.5 * _Fed) + _Seed;
                float3 cell = floor(p), f = p - cell;
                float first = 8.0, second = 8.0;
                for (int z = -1; z <= 1; z++)
                    for (int y = -1; y <= 1; y++)
                        for (int x = -1; x <= 1; x++)
                        {
                            float3 to = float3(x, y, z);
                            to += Hash3(cell + to) - f;
                            float d = dot(to, to);
                            if (d < first) { second = first; first = d; }
                            else if (d < second) second = d;
                        }
                float edge = sqrt(second) - sqrt(first);

                float width = lerp(_Thin, _Wide, _Heat * _Heat) * (1.0 + 0.4 * _Fed + 0.35 * _Pulse);
                float crack = 1.0 - smoothstep(width * 0.55, width, edge);
                float around = exp(-max(edge - width, 0.0) * 9.0) * (0.12 + 0.5 * _Heat);   // the crust beside a crack is lit by it

                half3 glow = _Heat < 0.5 ? lerp(_Cool.rgb, _Warm.rgb, _Heat * 2.0) : lerp(_Warm.rgb, _Hot.rgb, _Heat * 2.0 - 1.0);
                glow *= 0.65 + 0.6 * _Pulse;

                float3 normal = normalize(input.normalWS);
                Light sun = GetMainLight();
                half3 crust = _Crust.rgb * (0.75 + 0.5 * Hash3(floor(p * 5.0)).x)
                            * (SampleSH(normal) + sun.color * saturate(dot(normal, sun.direction)));
                return half4(lerp(crust + glow * around * 0.35, glow, crack), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Vert(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(Swollen(positionOS.xyz)); }
            half4 Frag(float4 positionCS : SV_POSITION) : SV_Target { return positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(Swollen(input.positionOS.xyz));
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target { return half4(normalize(input.normalWS), 0); }
            ENDHLSL
        }
    }
}
