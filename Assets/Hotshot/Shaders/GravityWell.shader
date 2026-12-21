// The gravity well's body (GravityWellView draws it on a sphere around the well). For each pixel it finds the surface
// behind it from the depth texture, so the ring and the dark centre lie on whatever is there: ground, slopes, walls, things.
//   - ring: rushes from the edge to the middle once a pulse, trailing streaks
//   - dark: the surface goes indigo toward the middle
//   - haze: a low mist, dragged inward
//   - warp: what's behind bends toward the middle (from the opaque texture, so glass and particles behind vanish in it)
// Needs Depth Texture and Opaque Texture on the URP asset. Drawn before other see-through things.
// GravityWellView sets the hidden properties on its own copy of the material.
Shader "Hotshot/Gravity Well"
{
    Properties
    {
        [Header(Ring)]
        [HDR] _RingColor ("Ring Color", Color) = (2.6, 1.9, 4.2, 1)
        _RingWidth ("Ring Width (of the radius)", Range(0.005, 0.2)) = 0.03
        _RingTrail ("Ring Trail (of the radius)", Range(0.01, 1)) = 0.25
        _Streaks ("Streaks in the Trail", Range(0, 1)) = 0.75
        _StreakCount ("Streak Fineness", Range(2, 60)) = 22
        [Header(Dark centre)]
        _DarkColor ("Dark Color", Color) = (0.03, 0.015, 0.09, 1)
        _Dark ("Darkness", Range(0, 1)) = 0.8
        [Header(Haze)]
        [HDR] _HazeColor ("Haze Color", Color) = (0.42, 0.26, 0.9, 1)
        _Haze ("Haze Thickness", Range(0, 2)) = 0.35
        _HazeHeight ("Haze Height (m)", Range(0.1, 10)) = 1.5
        _HazeSpeed ("Haze Speed (m per s, inward)", Range(0, 20)) = 5
        [Header(Warp)]
        _Warp ("Warp", Range(0, 2)) = 0.6

        [HideInInspector] _Radius ("Radius (set by code)", Float) = 5
        [HideInInspector] _Pulse ("Pulse 0..1 (set by code)", Float) = 0.3
        [HideInInspector] _PulseIndex ("Which pulse (set by code)", Float) = 0
        [HideInInspector] _Power ("Pulse Power (set by code)", Float) = 1
        [HideInInspector] _Age ("Age (set by code)", Float) = 0
        [HideInInspector] _Fade ("Fade (set by code)", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-50" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always   // what's in front is worked out from the depth texture
            Cull Front     // still there with the camera inside

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            #define HAZE_STEPS 6

            CBUFFER_START(UnityPerMaterial)
                half4 _RingColor;
                half4 _DarkColor;
                half4 _HazeColor;
                float _RingWidth;
                float _RingTrail;
                float _Streaks;
                float _StreakCount;
                float _Dark;
                float _Haze;
                float _HazeHeight;
                float _HazeSpeed;
                float _Warp;
                float _Radius;
                float _Pulse;
                float _PulseIndex;
                float _Power;
                float _Age;
                float _Fade;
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

            float HashAt(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            // Smooth noise, 0..1
            float SmoothNoise(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(HashAt(i), HashAt(i + float3(1, 0, 0)), f.x),
                                 lerp(HashAt(i + float3(0, 1, 0)), HashAt(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(HashAt(i + float3(0, 0, 1)), HashAt(i + float3(1, 0, 1)), f.x),
                                 lerp(HashAt(i + float3(0, 1, 1)), HashAt(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            // The surface seen at this point of the screen (world)
            float3 SurfaceAt(float2 uv)
            {
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                return ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 middle = TransformObjectToWorld(float3(0, 0, 0));
                float3 eye = GetCameraPositionWS();
                float3 surface = SurfaceAt(uv);
                float surfaceAway = length(surface - eye);
                float3 look = (surface - eye) / max(surfaceAway, 1e-4);

                // Where the view goes through the well, stopping at the surface
                float3 fromMiddle = eye - middle;
                float along = dot(fromMiddle, look);
                float inside = along * along - dot(fromMiddle, fromMiddle) + _Radius * _Radius;
                clip(inside);
                inside = sqrt(max(inside, 0.0));
                float enter = max(-along - inside, 0.0);
                float leave = min(-along + inside, surfaceAway);
                clip(leave - enter);   // something in front hides it all

                // --- Warp: what's behind, seen from further out, so it looks drawn in
                float3 color = 0;
                float cover = 0;
                float closest = length(fromMiddle + look * max(-along, 0.0)) / _Radius;
                float bend = saturate(1.0 - closest);
                bend *= bend * _Fade * lerp(1.0, 0.4, _Pulse) * saturate(length(fromMiddle) / _Radius) * _Warp;
                if (TransformWorldToHClip(middle).w > 0.1)
                {
                    float2 middleUV = ComputeNormalizedDeviceCoordinates(middle, UNITY_MATRIX_VP);
                    float2 bentUV = saturate(uv + (uv - middleUV) * bend);
                    if (length(SurfaceAt(bentUV) - eye) < enter) bentUV = uv;   // that's something in front: don't smear it in
                    cover = smoothstep(0.0, 0.03, bend);   // the opaque texture is half size: leave the rim sharp
                    color = SampleSceneColor(bentUV) * cover;
                }

                // --- On the surface: dark middle, ring and streaks
                float3 outward = surface - middle;
                float r = length(outward) / _Radius;
                if (r < 1.0)
                {
                    float3 way = outward / max(r * _Radius, 1e-3);
                    float rim = 1.0 - smoothstep(0.92, 1.0, r);

                    float dark = _Dark * (1.0 - smoothstep(0.15, 1.0, r)) * _Fade;
                    color = lerp(color, _DarkColor.rgb, dark);
                    cover = lerp(cover, 1.0, dark);

                    float behind = r - (1.0 - _Pulse * _Pulse);   // the ring speeds up on its way in
                    float ring = exp(-abs(behind) / _RingWidth);
                    float trail = behind > 0.0 ? exp(-behind / _RingTrail) : 0.0;
                    float streak = SmoothNoise(way * _StreakCount + _PulseIndex * 7.3);   // along the pull, on any surface
                    trail *= lerp(1.0, streak * streak * 2.0, _Streaks) * 0.5;
                    float strength = _Power * _Fade * (1.0 - _Pulse * _Pulse * _Pulse);
                    color += _RingColor.rgb * ((ring + trail) * rim * strength);
                }

                // --- Haze, a few steps through the well
                float stepLength = (leave - enter) / HAZE_STEPS;
                float jitter = frac(52.9829189 * frac(dot(input.positionCS.xy, float2(0.06711056, 0.00583715))));
                float thick = 0;
                for (int i = 0; i < HAZE_STEPS; i++)
                {
                    float3 at = fromMiddle + look * (enter + (i + jitter) * stepLength);
                    float away = length(at);
                    float low = exp(-abs(at.y) / _HazeHeight);
                    float cloud = SmoothNoise((at + at / max(away, 1e-3) * (_Age * _HazeSpeed)) * 0.9);
                    thick += smoothstep(0.3, 0.9, cloud) * low * smoothstep(0.0, 0.4, 1.0 - away / _Radius);
                }
                float haze = 1.0 - exp(-thick * stepLength * _Haze * 2.0);
                haze *= _Fade * lerp(0.5, 1.0, _Power) * lerp(1.0, 0.6, _Pulse);
                color = lerp(color, _HazeColor.rgb, haze);
                cover = lerp(cover, 1.0, haze);

                return half4(color, cover);
            }
            ENDHLSL
        }
    }
}
