// The zero-g orb's bubble (ZeroGOrb.Looks.cs, on a unit sphere): clear in the middle, a bright violet edge, a sheen sliding over a
// wobbling skin, and what's behind it bent as through a lens, most at the edge. Its shape is worked out here: ripples from what
// it swallowed (_Hits), pressed flat against a wall (_Wall), shivering before it bursts (_Shiver). From inside you see its far
// side, unbent. Needs Depth and Opaque Texture on the URP asset. HDR colours are linear.
Shader "Hotshot/Zero-G Orb"
{
    Properties
    {
        [HDR] _Color ("Edge", Color) = (0.6, 0.1, 1.6, 1)
        [HDR] _SheenColor ("Sheen and ripples", Color) = (1.5, 0.3, 2.4, 1)
        _Rim ("Edge sharpness", Range(0.5, 8)) = 2.6
        _Fill ("Brightness in the middle", Range(0, 0.5)) = 0.03
        _Sheen ("Sheen brightness", Range(0, 1)) = 0.25
        _Contact ("Glow where it meets the ground", Range(0, 3)) = 0.8
        _Bend ("Bending (share of its size)", Range(0, 1)) = 0.35
        _Wobble ("Wobble (share of its size)", Range(0, 0.2)) = 0.035
        _Speed ("Speed", Float) = 1.4
        [HideInInspector] _Fade ("Fade (set by code)", Float) = 1
        [HideInInspector] _Shiver ("Shiver (set by code)", Float) = 0
        [HideInInspector] _Press ("Pressed against the wall (set by code)", Float) = 0
        [HideInInspector] _Wall ("Wall: way it faces, distance (set by code)", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off   // the near side only, or the far side from inside: Frag

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            #define HITS 4   // as in ZeroGOrb.Looks.cs

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _SheenColor;
                float _Rim;
                float _Fill;
                float _Sheen;
                float _Contact;
                float _Bend;
                float _Wobble;
                float _Speed;
                float _Fade;
                float _Shiver;
                float _Press;
                float4 _Wall;
            CBUFFER_END
            float4 _Hits[HITS];      // xyz: where on the bubble (length 1), w: how long ago (s)
            float4 _HitPower;        // each one's height, as a share of its size

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 onSphere : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float2 crestAndDepth : TEXCOORD3;
            };

            // What it swallowed: a bulge there first, then rings running round to the far side
            float Ripples(float3 n)
            {
                float height = 0;
                for (int i = 0; i < HITS; i++)
                {
                    float age = _Hits[i].w;
                    if (_HitPower[i] <= 0.0 || age > 2.0) continue;
                    float away = acos(clamp(dot(n, _Hits[i].xyz), -1.0, 1.0));   // rad
                    float bulge = exp(-away * away * 5.0) * sin(saturate(age / 0.45) * PI);
                    float from = away - age * 3.2;
                    float ring = sin(from * 11.0) * exp(-from * from * 7.0) * exp(-age * 1.8) * smoothstep(0.0, 0.15, age);
                    height += _HitPower[i] * (bulge + ring * 0.6);
                }
                return height;
            }

            float3 Shape(float3 n)
            {
                float t = _Time.y * _Speed;
                float wave = (sin(n.x * 4.0 + t * 1.7) + sin(n.y * 5.0 - t * 1.3) + sin(n.z * 4.5 + t)) / 3.0 * _Wobble;
                float shake = _Time.y * 38.0;
                wave += (sin(n.x * 17.0 + shake) + sin(n.y * 19.0 - shake * 1.1) + sin(n.z * 16.0 + shake * 0.9)) / 3.0 * 0.035 * _Shiver;
                float3 p = n * (1.0 + wave + Ripples(n));
                if (_Press > 0.0)
                {
                    float past = max(0.0, -dot(p, _Wall.xyz) - _Wall.w);   // it's through the wall by this much: flat against it
                    p += _Wall.xyz * (past * saturate(_Press));
                    p += (p - _Wall.xyz * dot(p, _Wall.xyz)) * (0.07 * _Press);   // and wider for it
                }
                return p;
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 n = normalize(input.positionOS.xyz);
                float3 a = normalize(cross(n, abs(n.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                float3 b = cross(n, a);
                const float Near = 0.03;
                float3 p = Shape(n);
                float3 normal = cross(Shape(normalize(n + a * Near)) - p, Shape(normalize(n + b * Near)) - p);
                normal = dot(normal, normal) > 1e-12 ? normalize(normal) : n;
                if (dot(normal, n) < 0.0) normal = -normal;

                output.onSphere = n;
                output.positionWS = TransformObjectToWorld(p);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldDir(normal);   // it's scaled evenly
                output.crestAndDepth = float2(max(Ripples(n), 0.0), -TransformWorldToView(output.positionWS).z);
                return output;
            }

            half4 Frag(Varyings input, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 middle = TransformObjectToWorld(float3(0, 0, 0));
                float size = length(TransformObjectToWorld(float3(1, 0, 0)) - middle);
                float3 eye = GetCameraPositionWS();
                float away = length(eye - middle) / size;
                clip(front == (away > 1.05) ? 1 : -1);

                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 normal = normalize(input.normalWS);
                float3 view = normalize(eye - input.positionWS);
                float edge = 1.0 - abs(dot(normal, view));

                // --- Bending: the skin leads the view toward the middle of the bubble
                float3 color = 0;
                float cover = 0;
                float bend = _Bend * edge * edge * saturate((away - 1.05) * 3.0);
                float3 aside = normal - view * dot(normal, view);
                float4 here = TransformWorldToHClip(input.positionWS);
                float4 there = TransformWorldToHClip(input.positionWS - aside * (bend * size));
                if (bend > 0.001 && here.w > 0.05 && there.w > 0.05)
                {
                    float2 shift = ComputeNormalizedDeviceCoordinates(input.positionWS - aside * (bend * size), UNITY_MATRIX_VP)
                                 - ComputeNormalizedDeviceCoordinates(input.positionWS, UNITY_MATRIX_VP);
                    float2 bentUV = saturate(uv + shift);
                    if (LinearEyeDepth(SampleSceneDepth(bentUV), _ZBufferParams) < input.crestAndDepth.y) bentUV = uv;   // in front of it: don't smear it in
                    cover = smoothstep(0.0, 0.04, bend);   // the opaque texture is half size: leave the middle sharp
                    color = SampleSceneColor(bentUV) * cover;
                }

                // --- The skin
                float3 n = normalize(input.onSphere);
                float t = _Time.y * _Speed;
                float film = sin(n.y * 7.0 - t * 1.6 + sin(n.x * 4.0 + t) * 1.6 + sin(n.z * 5.0 - t * 0.8) * 1.6) * 0.5 + 0.5;
                float3 glow = _Color.rgb * (pow(saturate(edge), _Rim) + _Fill);
                glow += lerp(_Color.rgb, _SheenColor.rgb, film) * (film * film * _Sheen * (0.12 + edge * edge));
                glow += _SheenColor.rgb * saturate(input.crestAndDepth.x * 7.0) * (0.15 + edge * 0.6);
                float gap = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams) - input.crestAndDepth.y;
                glow += _Color.rgb * (exp(-abs(gap) * 5.0) * _Contact);

                return half4(color + glow * _Fade, cover);
            }
            ENDHLSL
        }
    }
}
