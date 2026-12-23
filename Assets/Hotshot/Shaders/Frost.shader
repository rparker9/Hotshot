// Frost over something frozen: drawn on a copy of its own mesh (Elements.IceLooks.cs), just in front of it. A film of
// clear, glossy ice in plates, with whiter cracks between them, edges and tops; what's frozen shows through all of it. Amount grows it over the surface, plate by plate.
// Use UV: the pattern follows the mesh's UVs (skinned meshes, whose points move) instead of its shape. Set per renderer.
Shader "Hotshot/Frost"
{
    Properties
    {
        _Color ("Ice", Color) = (0.62, 0.86, 1, 1)
        _Deep ("Deep ice", Color) = (0.2, 0.5, 0.8, 1)
        _White ("Frost (cracks, edges, top)", Color) = (0.93, 0.98, 1, 1)
        _Cover ("How much the clear ice hides", Range(0, 1)) = 0.25
        _WhiteCover ("How much the white frost hides", Range(0, 1)) = 0.5
        _Shine ("Reflections", Range(0, 2)) = 1
        _Cells ("Plates per metre", Float) = 5
        _UvCells ("Plates across the UVs", Float) = 24
        _Amount ("Amount (set by code)", Range(0, 1)) = 1
        _UseUV ("Use UV (set by code)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha   // premultiplied: reflections stay bright however clear the ice is
            ZWrite Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _Deep;
                half4 _White;
                half _Cover;
                half _WhiteCover;
                half _Shine;
                float _Cells;
                float _UvCells;
                half _Amount;
                half _UseUV;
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
                float3 pattern : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                float4x4 m = GetObjectToWorldMatrix();
                float3 scale = float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22));
                output.pattern = lerp(input.positionOS.xyz * scale * _Cells, float3(input.uv * _UvCells, 0.5), _UseUV);
                return output;
            }

            float3 Hash3(float3 p)
            {
                p = float3(dot(p, float3(127.1, 311.7, 74.7)), dot(p, float3(269.5, 183.3, 246.1)), dot(p, float3(113.5, 271.9, 124.6)));
                return frac(sin(p) * 43758.5453);
            }

            // Plates: x = how far from the nearest crack, y = the plate's own random number.
            float2 Plates(float3 p)
            {
                float3 cell = floor(p), f = p - cell;
                float first = 8.0, second = 8.0, id = 0.0;
                for (int z = -1; z <= 1; z++)
                    for (int y = -1; y <= 1; y++)
                        for (int x = -1; x <= 1; x++)
                        {
                            float3 at = float3(x, y, z);
                            float3 h = Hash3(cell + at);
                            float d = length(at + h - f);
                            if (d < first) { second = first; first = d; id = h.x; }
                            else second = min(second, d);
                        }
                return float2(second - first, id);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 plate = Plates(input.pattern);
                half grown = saturate(_Amount * 1.7 - plate.y * 0.7);
                half3 normal = normalize(input.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);

                half crack = 1.0 - smoothstep(0.03, 0.12, plate.x);
                half rim = pow(1.0 - saturate(dot(normal, view)), 2.5);
                half top = smoothstep(0.45, 0.95, normal.y + (plate.y - 0.5) * 0.5);
                half white = saturate(max(crack * 0.8, max(rim, top * 0.85)));

                half3 color = lerp(lerp(_Deep.rgb, _Color.rgb, 0.45 + 0.55 * plate.y), _White.rgb, white);
                Light sun = GetMainLight();
                half lit = saturate(dot(normal, sun.direction) * 0.6 + 0.4);
                half3 light = SampleSH(normal) + sun.color * lit;

                // Each plate faces its own way, so they glint one at a time.
                half3 tilted = normalize(normal + (Hash3(plate.yyy * 91.0) - 0.5) * 0.5);
                half glint = pow(saturate(dot(tilted, normalize(sun.direction + view))), 60.0);
                half alpha = lerp(_Cover, _WhiteCover, white);

                // Glass: it reflects more the more edge-on it's seen.
                half3 around = GlossyEnvironmentReflection(reflect(-view, tilted), 0.15, 1.0);
                half3 shine = around * (0.05 + 0.6 * rim) + sun.color * glint * 0.7;
                return half4(color * light * alpha + shine * _Shine, alpha) * grown;
            }
            ENDHLSL
        }
    }
}
