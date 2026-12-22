// A wave shot (ConcussionWave draws it on a sphere around the cone, from the shooter's eye: the cone that hits):
//   - the wave: a thick wedge the cone's shape sweeping out, a bright leading face, a softer body behind it, glowing
//     side edges, faint right at the eye so it doesn't fill your own screen. Seen as a volume, so it reads from the side.
//   - the trail: everywhere it has swept stays faintly lit for Trail Time, fading from the muzzle outward
//   - rough, not a precise cone: the edges wobble and the front is uneven (Ragged, Front Wobble), moving as it goes
//   - haze: the world seen through the wave and its trail shimmers (Distortion)
//   - the flash: where the wave passes through a surface (the ground, a wall, anyone), a bright glow that fades fast.
// It finds surfaces from the depth texture and bends the opaque texture: needs Depth Texture and Opaque Texture on the
// URP asset. ConcussionWave sets the hidden properties per shot (a property block).
Shader "Hotshot/Concussion Wave"
{
    Properties
    {
        [Header(Wave)]
        [HDR] _Color ("Color", Color) = (3, 0.45, 0.2, 1)
        _Brightness ("Brightness", Range(0, 4)) = 1
        _Depth ("Thickness (m)", Range(0.1, 4)) = 1
        _FaceWidth ("Leading Face Sharpness (m)", Range(0.02, 1)) = 0.15
        _Body ("Body Brightness", Range(0, 1)) = 0.3
        _Edge ("Edge Glow", Range(0, 4)) = 1.5
        _Softness ("Edge Softness", Range(0.05, 1)) = 0.3
        _NearFade ("Faint Within (m of the eye)", Range(0, 4)) = 1.5
        [Header(Trail)]
        _Trail ("Trail Brightness", Range(0, 1)) = 0.15
        _TrailTime ("Trail Time (s)", Range(0.02, 1.5)) = 0.3
        [Header(Rough)]
        _Ragged ("Ragged Edges", Range(0, 0.6)) = 0.25
        _FrontWobble ("Front Wobble (m)", Range(0, 2)) = 0.5
        _RoughSize ("Roughness Size", Range(0.5, 8)) = 3
        [Header(Haze)]
        _Distortion ("Distortion", Range(0, 0.05)) = 0.012
        _HazeSize ("Haze Size", Range(2, 60)) = 18
        [Header(Flash)]
        [HDR] _FlashColor ("Flash Color", Color) = (4, 1.2, 0.4, 1)
        _Flash ("Flash Brightness", Range(0, 4)) = 1.2
        _FlashTime ("Flash Fade (s)", Range(0.02, 1)) = 0.15

        [HideInInspector] _Scale ("Sphere Size (set by code)", Float) = 16
        [HideInInspector] _HalfWide ("Tan Half Width (set by code)", Float) = 0.58
        [HideInInspector] _HalfTall ("Tan Half Height (set by code)", Float) = 0.21
        [HideInInspector] _Length ("Cone Length (set by code)", Float) = 8
        [HideInInspector] _Start ("Start Radius (set by code)", Float) = 0.3
        [HideInInspector] _Sweep ("Sweep Time (set by code)", Float) = 0.25
        [HideInInspector] _Age ("Seconds since the shot (set by code)", Float) = 0.1
        [HideInInspector] _Radius ("Front Radius (set by code)", Float) = 3
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha   // premultiplied: the bent world where there's haze, plus the glow
            ZWrite Off
            ZTest Always   // what's in front is worked out from the depth texture
            Cull Front     // still there with the camera inside

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            #define STEPS 20

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _FlashColor;
                float _Brightness;
                float _Depth;
                float _FaceWidth;
                float _Body;
                float _Edge;
                float _Softness;
                float _NearFade;
                float _Trail;
                float _TrailTime;
                float _Ragged;
                float _FrontWobble;
                float _RoughSize;
                float _Distortion;
                float _HazeSize;
                float _Flash;
                float _FlashTime;
                float _Scale;
                float _HalfWide;
                float _HalfTall;
                float _Length;
                float _Start;
                float _Sweep;
                float _Age;
                float _Radius;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            // In the wave's own space, in metres: +Z down the middle of the cone
            float3 Local(float3 world) { return TransformWorldToObject(world) * _Scale; }

            // How a point sits in the cone: in (1 well inside, 0 outside; the edge wobbles), rim (1 on the edge),
            // rough (-0.5..0.5, the same noise, to push the front about)
            float Inside(float3 local, out float rim, out float rough)
            {
                float z = max(local.z, 1e-3);
                float across = local.x / (z * _HalfWide);
                float up = local.y / (z * _HalfTall);
                float oval = sqrt(across * across + up * up);
                float around = atan2(up, across);
                rough = Noise(float2(around * _RoughSize, z * 0.6 * _RoughSize - _Age * 6.0)) - 0.5;
                float edge = 1.0 + rough * 2.0 * _Ragged;
                rim = smoothstep(edge - _Softness * 2.0, edge, oval);
                return (1.0 - smoothstep(edge - _Softness, edge, oval)) * step(0.0, local.z);
            }

            // When (s) the front reached this far: the inverse of ConcussionWave's ease (fast out, slowing)
            float PassedAt(float d)
            {
                float t = saturate((d - _Start) / max(_Length - _Start, 1e-3));
                return (1.0 - sqrt(1.0 - t)) * _Sweep;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float3 surface = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                float3 eye = GetCameraPositionWS();
                float surfaceAway = length(surface - eye);
                float3 look = (surface - eye) / max(surfaceAway, 1e-4);

                // Through the sphere of the cone's length, stopping at the surface
                float3 middle = TransformObjectToWorld(float3(0, 0, 0));
                float3 fromMiddle = eye - middle;
                float along = dot(fromMiddle, look);
                float inside = along * along - dot(fromMiddle, fromMiddle) + _Length * _Length;
                clip(inside);
                inside = sqrt(max(inside, 0.0));
                float enter = max(-along - inside, 0.0);
                float leave = min(-along + inside, surfaceAway);
                clip(leave - enter);

                // --- The wave and its trail
                float glow = 0.0;
                float haze = 0.0;
                float sweeping = smoothstep(0.0, 0.02, _Age) * (1.0 - smoothstep(0.6, 1.0, _Age / _Sweep));
                float stepLength = (leave - enter) / STEPS;
                float jitter = frac(52.9829189 * frac(dot(input.positionCS.xy, float2(0.06711056, 0.00583715))));
                for (int i = 0; i < STEPS; i++)
                {
                    float3 local = Local(eye + look * (enter + (i + jitter) * stepLength));
                    float rim, rough;
                    float in_ = Inside(local, rim, rough);
                    float d = length(local);
                    if (in_ <= 0.0 || d > _Length) continue;
                    float near = smoothstep(0.0, _NearFade, d - _Start);
                    float behind = _Radius + rough * _FrontWobble - d;   // how far behind the (uneven) front
                    if (behind < 0.0) continue;

                    float here = 0.0;
                    if (behind <= _Depth)
                        here = (exp(-behind / _FaceWidth) + (1.0 - behind / _Depth) * _Body) * sweeping;
                    float since = _Age - PassedAt(d);
                    here += _Trail * exp(-max(since, 0.0) / _TrailTime);
                    here *= in_ * near;
                    glow += here * (1.0 + rim * _Edge);
                    haze += here;
                }
                glow *= stepLength * _Brightness;
                haze *= stepLength;

                // --- The flash, on the surface, where the wave went through
                float flash = 0.0;
                float3 at = Local(surface);
                float atRim, atRough;
                float atIn = Inside(at, atRim, atRough);
                float atD = length(at);
                if (atIn > 0.0 && atD <= _Length)
                {
                    float since = _Age - PassedAt(atD);
                    if (since >= 0.0) flash = exp(-since / _FlashTime) * atIn * (1.0 - 0.6 * atD / _Length) * _Flash;
                }

                // --- Haze: the world behind shimmers where the wave is thick
                float cover = saturate(haze * 3.0);
                float2 h = uv * _HazeSize + float2(0.0, -_Age * 8.0);
                float2 bend = float2(Noise(h), Noise(h + 37.0)) - 0.5;
                float3 behindIt = SampleSceneColor(saturate(uv + bend * (_Distortion * cover * 2.0)));

                float3 color = behindIt * cover + _Color.rgb * glow + _FlashColor.rgb * flash;
                return half4(color, cover);
            }
            ENDHLSL
        }
    }
}
