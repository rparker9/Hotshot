// The claimant's body: knot lumps, tentacles and severed pieces all share it (one material, every claimant).
//  - Wet, near-black body: high smoothness so it catches highlights; a little noise in the colour so it isn't flat.
//  - Veins: thin lines of world-space noise that glow (HDR: Bloom picks them up), crawling slowly, with a pulse
//    travelling through the body.
//  - Rim: a coloured glow at the silhouette, so it reads against dusk and dark ground.
//  - Breathing: the surface is pushed in and out along its normals by animated noise, the same in every pass (so
//    shadows and depth match), which also hides the seams between the knot's lumps.
//  - Mood (set per claimant by ClaimantMass on its own copy of this material): Excite flares and quickens the veins,
//    Anger turns them hot, Pale drains and flickers them, Life fades the glow and the breathing out when it dies.
// Everything is in world space (no UVs needed; the pattern stays the same size as it grows).
// Hand-written for URP 17 (Unity 6): forward (with shadows, additional lights, Forward+), shadow caster, depth, depth
// normals. All material properties are in UnityPerMaterial, so it stays SRP Batcher compatible.
Shader "Hotshot/Claimant"
{
    Properties
    {
        [Header(Body)]
        _BaseColor ("Base Color", Color) = (0.035, 0.02, 0.05, 1)
        _BaseVariation ("Base Variation", Range(0, 1)) = 0.5
        _Smoothness ("Smoothness (wetness)", Range(0, 1)) = 0.82
        _Metallic ("Metallic", Range(0, 1)) = 0

        [Header(Veins)]
        [HDR] _VeinColor ("Vein Color", Color) = (0.25, 2.6, 2.2, 1)
        _VeinScale ("Vein Scale (per m)", Float) = 2.2
        _VeinWidth ("Vein Width", Range(0.005, 0.2)) = 0.045
        _VeinSpeed ("Vein Crawl Speed", Float) = 0.12
        _PulseSpeed ("Pulse Speed", Float) = 2.2
        _PulseLength ("Pulse Wavelength (m)", Float) = 1.6
        _PulseMin ("Pulse Low", Range(0, 1)) = 0.25

        [Header(Rim)]
        [HDR] _RimColor ("Rim Color", Color) = (0.08, 0.7, 0.6, 1)
        _RimPower ("Rim Power", Range(0.5, 8)) = 3

        [Header(Mood)]
        [HDR] _AngerColor ("Anger Color", Color) = (3.0, 0.45, 0.1, 1)
        _ExciteGlow ("Excited Glow (x)", Float) = 2
        _ExcitePulse ("Excited Pulse Speed (x)", Float) = 3
        [Header(Mood set by code (here for previewing))]
        _Excite ("Excite", Range(0, 1)) = 0
        _Anger ("Anger", Range(0, 1)) = 0
        _Pale ("Pale", Range(0, 1)) = 0
        _Life ("Life", Range(0, 1)) = 1
        [HideInInspector] _PulsePhase ("Pulse Phase", Float) = 0

        [Header(Breathing)]
        _WobbleAmount ("Wobble Amount (m)", Float) = 0.025
        _WobbleScale ("Wobble Scale (per m)", Float) = 2.5
        _WobbleSpeed ("Wobble Speed", Float) = 0.9
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _BaseVariation;
            half _Smoothness;
            half _Metallic;
            half4 _VeinColor;
            float _VeinScale;
            half _VeinWidth;
            float _VeinSpeed;
            float _PulseSpeed;
            float _PulseLength;
            half _PulseMin;
            half4 _RimColor;
            half _RimPower;
            float _WobbleAmount;
            float _WobbleScale;
            float _WobbleSpeed;
            half4 _AngerColor;
            half _ExciteGlow;
            half _ExcitePulse;
            half _Excite;
            half _Anger;
            half _Pale;
            half _Life;
            float _PulsePhase;
        CBUFFER_END

        // Value noise, 0..1 (Inigo Quilez's hash), smooth between lattice points.
        float ClaimantHash(float3 p)
        {
            p = frac(p * 0.3183099 + 0.1);
            p *= 17.0;
            return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
        }

        float ClaimantNoise(float3 x)
        {
            float3 i = floor(x);
            float3 f = frac(x);
            f = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(lerp(ClaimantHash(i + float3(0, 0, 0)), ClaimantHash(i + float3(1, 0, 0)), f.x),
                             lerp(ClaimantHash(i + float3(0, 1, 0)), ClaimantHash(i + float3(1, 1, 0)), f.x), f.y),
                        lerp(lerp(ClaimantHash(i + float3(0, 0, 1)), ClaimantHash(i + float3(1, 0, 1)), f.x),
                             lerp(ClaimantHash(i + float3(0, 1, 1)), ClaimantHash(i + float3(1, 1, 1)), f.x), f.y), f.z);
        }

        // Breathing: in and out along the normal. Every pass uses this, so shadows and depth match the drawn body.
        float3 ClaimantBreathe(float3 positionWS, float3 normalWS)
        {
            float n = ClaimantNoise(positionWS * _WobbleScale + _Time.y * _WobbleSpeed) - 0.5;
            return positionWS + normalWS * (n * 2.0 * _WobbleAmount * _Life);   // dead: still
        }
        ENDHLSL

        // ------------------------------------------------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float fogFactor : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                float3 positionWS = ClaimantBreathe(TransformObjectToWorld(input.positionOS.xyz), normalWS);
                output.positionWS = positionWS;
                output.normalWS = normalWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 positionWS = input.positionWS;
                half3 normalWS = normalize(input.normalWS);
                half3 viewWS = GetWorldSpaceNormalizeViewDir(positionWS);
                float time = _Time.y;

                // Veins: where layered noise crosses one half, as thin lines; they crawl slowly.
                float3 p = positionWS * _VeinScale + float3(0.0, -time * _VeinSpeed, time * _VeinSpeed * 0.5);
                float n = ClaimantNoise(p) * 0.65 + ClaimantNoise(p * 2.13 + 7.1) * 0.35;
                half vein = 1.0 - saturate(abs(n - 0.5) / _VeinWidth);
                vein *= vein;

                // A pulse travelling through the body.
                float wave = sin(time * _PulseSpeed + _PulsePhase - dot(positionWS, float3(0.57, 0.57, 0.57)) * (6.2831853 / max(_PulseLength, 0.01)));
                half pulse = lerp(_PulseMin, 1.0, wave * 0.5 + 0.5);

                half rim = pow(1.0 - saturate(dot(normalWS, viewWS)), _RimPower);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = _BaseColor.rgb * lerp(1.0 - _BaseVariation, 1.0 + _BaseVariation, n);
                surface.metallic = _Metallic;
                surface.smoothness = _Smoothness;
                surface.occlusion = 1.0;
                surface.alpha = 1.0;
                // Mood: excited flares, angry runs hot, pale drains to grey and flickers, dead fades out.
                half3 veinColor = lerp(_VeinColor.rgb, _AngerColor.rgb, _Anger) * lerp(1.0, _ExciteGlow, _Excite);
                half3 rimColor = lerp(_RimColor.rgb, _AngerColor.rgb * 0.35, _Anger);
                half flicker = lerp(1.0, 0.4 + 0.6 * step(0.4, ClaimantNoise(float3(time * 11.0, 0.0, 0.0))), _Pale);
                half3 emission = veinColor * (vein * pulse) + rimColor * rim;
                half grey = dot(emission, half3(0.3, 0.59, 0.11));
                emission = lerp(emission, grey.xxx * 0.35, _Pale) * flicker * _Life;
                surface.emission = emission;

                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(positionWS);
                inputData.fogCoord = input.fogFactor;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half4 color = UniversalFragmentPBR(inputData, surface);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------------------------------------------------
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            float4 Vert(Attributes input) : SV_POSITION
            {
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                float3 positionWS = ClaimantBreathe(TransformObjectToWorld(input.positionOS.xyz), normalWS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return positionCS;
            }

            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        // ------------------------------------------------------------------------------------------------------------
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

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            float4 Vert(Attributes input) : SV_POSITION
            {
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                return TransformWorldToHClip(ClaimantBreathe(TransformObjectToWorld(input.positionOS.xyz), normalWS));
            }

            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        // ------------------------------------------------------------------------------------------------------------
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
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionCS = TransformWorldToHClip(ClaimantBreathe(TransformObjectToWorld(input.positionOS.xyz), output.normalWS));
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
