// The glow over something heating up until it explodes: drawn on a copy of its own mesh (Elements.CriticalLooks.cs), just in
// front of it. It starts in blotches, dull red, and spreads over all of it through orange to white; near white it swells and
// shakes. Amount and Use UV are set per renderer, as for Hotshot/Frost.
// HDR colours here are linear: a green of 0.2 is already red-orange.
Shader "Hotshot/Superheat"
{
    Properties
    {
        [HDR] _Red ("Dull red", Color) = (0.9, 0.05, 0.01, 1)
        [HDR] _Orange ("Orange", Color) = (3, 0.75, 0.06, 1)
        [HDR] _White ("White-hot", Color) = (6, 4.6, 3, 1)
        _Cells ("Blotches per metre", Float) = 4
        _UvCells ("Blotches across the UVs", Float) = 14
        _Swell ("Swell when white-hot (m)", Range(0, 0.1)) = 0.02
        _Shake ("Shake when white-hot (m)", Range(0, 0.1)) = 0.025
        _Amount ("Amount (set by code)", Range(0, 1)) = 1
        _UseUV ("Use UV (set by code)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-5" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha   // premultiplied
            ZWrite Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Red;
                half4 _Orange;
                half4 _White;
                float _Cells;
                float _UvCells;
                float _Swell;
                float _Shake;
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
                float3 normal = TransformObjectToWorldNormal(input.normalOS);
                float3 position = TransformObjectToWorld(input.positionOS.xyz);
                float wild = smoothstep(0.5, 1.0, _Amount);
                float t = floor(frac(_Time.y / 60.0) * 60.0 * 40.0);   // a new place 40 times a second
                float3 jolt = float3(Hash(float3(t, 1.3, 7.1)), Hash(float3(t, 5.7, 2.9)), Hash(float3(t, 9.2, 4.4))) - 0.5;
                output.positionWS = position + normal * (_Swell * wild) + jolt * (2.0 * _Shake * wild);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = normal;
                float4x4 m = GetObjectToWorldMatrix();
                float3 scale = float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22));
                output.pattern = lerp(input.positionOS.xyz * scale * _Cells, float3(input.uv * _UvCells, 0.5), _UseUV);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 p = input.pattern;
                float churn = Noise(p + float3(0, -_Time.y * 0.7, 0)) * 0.65 + Noise(p * 2.7 + _Time.y * 0.9) * 0.35;
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half rim = pow(1.0 - saturate(dot(normalize(input.normalWS), view)), 2.0);

                // Hotter in the churn's peaks; even all over once it's nearly there.
                half heat = saturate(_Amount * 1.15 + (churn - 0.5) * 0.7 * (1.0 - _Amount * 0.7) + rim * 0.1);
                half cover = saturate(heat * 2.2 - 0.25) * smoothstep(0.0, 0.08, _Amount);
                half3 color = lerp(_Red.rgb, _Orange.rgb, smoothstep(0.2, 0.6, heat));
                color = lerp(color, _White.rgb, smoothstep(0.6, 1.0, heat));
                return half4(color * cover, cover * 0.92);
            }
            ENDHLSL
        }
    }
}
