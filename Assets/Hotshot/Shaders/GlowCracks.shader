// Glowing cracks round where something was driven in (one flat particle lying on the surface: the Longinus's slam). No texture:
// the edges between random plates, thick and hot by the middle, thinning to nothing at the rim. The particle's alpha is how hot they are:
// they thin and go from yellow to orange as it falls. Additive. HDR colours here are linear.
Shader "Hotshot/Glow Cracks"
{
    Properties
    {
        [HDR] _Hot ("Hot", Color) = (6, 3.8, 0.9, 1)
        [HDR] _Cool ("Cool", Color) = (2.2, 0.35, 0.01, 1)
        _Plates ("Plates (more = smaller)", Range(1, 12)) = 4.5
        _Width ("Width", Range(0.01, 0.5)) = 0.13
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
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Hot;
                half4 _Cool;
                float _Plates;
                float _Width;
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

            float2 Hash2(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return frac(sin(p) * 43758.5453);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 from = input.uv * 2.0 - 1.0;
                float r = length(from);
                float heat = saturate(input.color.a);

                // Stretched outward, so the plates are long and the cracks run away from the middle.
                float2 p = from / max(sqrt(r), 0.05) * _Plates * 0.5 + 40.0;
                float2 cell = floor(p), f = p - cell;
                float first = 8.0, second = 8.0;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 to = float2(x, y);
                        to += Hash2(cell + to) - f;
                        float d = dot(to, to);
                        if (d < first) { second = first; first = d; }
                        else if (d < second) second = d;
                    }
                float edge = sqrt(second) - sqrt(first);

                float reach = 1.0 - smoothstep(0.25, 0.98, r);
                float width = max(_Width * reach * (0.3 + 0.7 * heat), 1e-4);
                float crack = (1.0 - smoothstep(width * 0.4, width, edge)) * smoothstep(0.0, 0.05, reach);
                float hole = exp(-r * r * 90.0);   // where the spear goes in

                half3 color = lerp(_Cool.rgb, _Hot.rgb, saturate(heat * 1.3 - r * 0.5));
                return half4(color * input.color.rgb * ((crack + hole) * smoothstep(0.0, 0.25, heat)), 1);
            }
            ENDHLSL
        }
    }
}
