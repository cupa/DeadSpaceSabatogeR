// Unlit shader matching the original game's fixed-function look: texture * vertex color * tint.
// Blend, depth and cull state come from material properties so one shader covers every M3G compositing mode.
Shader "DeadSpace/Unlit"
{
    Properties
    {
        _BaseMap ("Texture", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0
        // M3G fog on one object (the stasis tint): rgb is the fog colour, a how much of it is mixed in.
        _FogColor ("Fog", Color) = (0, 0, 0, 0)
        // Per-object environment tint (a necromorph in a lighting_dim zone), multiplied in like the tint.
        _EnvTint ("Environment Tint", Color) = (1, 1, 1, 1)
        // How much the world fog reaches this material: 0 for "_nofog" appearances and additive layers, which the
        // original never registers with its fog (GameWorld::registerFoggedAppearances).
        _FogAmount ("Fog Amount", Range(0, 1)) = 1
        // The iPad 2's shine (ApplySpecularTextureCube, iPad HD art only): a cube map reflected off the surface,
        // masked by the texture's "_spec" map, added at a strength (1 for environments, 0.5 for characters).
        _SpecMap ("Specular Mask", 2D) = "black" {}
        _ReflectCube ("Reflection Cube", Cube) = "black" {}
        _SpecStrength ("Specular Strength", Range(0, 1)) = 0
        // A solid surface that is a light (Isaac's RIG displays): bloom picks it out as it does the additive layers.
        _Glow ("Glow", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 0
        [Enum(Off, 0, On, 1)] _ZWrite ("Z Write", Float) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Z Test", Float) = 4
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        // Depth bias (glPolygonOffset): door frames are pulled forward so the strip of floor they share with the
        // room around them always wins instead of flickering.
        _OffsetFactor ("Depth Offset Factor", Float) = 0
        _OffsetUnits ("Depth Offset Units", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_SpecMap);
        SAMPLER(sampler_SpecMap);
        TEXTURECUBE(_ReflectCube);
        SAMPLER(sampler_ReflectCube);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Cutoff;
            half _SrcBlend;
            half _DstBlend;
            half4 _FogColor;
            half4 _EnvTint;
            half _FogAmount;
            float4 _SpecMap_ST;
            half _SpecStrength;
            half _Glow;
        CBUFFER_END

        // Scene-wide tint (quarantine lights), stored as how much each channel is darkened so that the
        // default of zero means no change.
        half4 _DeadSpaceWorldDarken;
        // The options' Reflections, off.
        half _DeadSpaceNoReflections;
        // Scene-wide distance fog (a hallucination's fog override): x near, y far (metres), z on (1) or off (0).
        float4 _DeadSpaceWorldFog;
        half4 _DeadSpaceWorldFogColor;
        // Bloom's push on glowing layers (additive ones, and materials with _Glow): their full-bright parts are
        // multiplied by up to 1 + this, past white, which is what the bloom picks out (PostEffects). Zero, no change,
        // while bloom is off.
        half _DeadSpaceGlow;
        ENDHLSL

        Pass
        {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForward" }

            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            ZTest [_ZTest]
            Cull [_Cull]
            Offset [_OffsetFactor], [_OffsetUnits]

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_local _ _SPECCUBE_ON
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                half fog : TEXCOORD1;
                #if defined(_SPECCUBE_ON)
                float3 normalWS : TEXCOORD2;
                float3 viewWS : TEXCOORD3;
                #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.color = input.color * _BaseColor * _EnvTint;
                float distance = length(TransformObjectToWorld(input.positionOS.xyz) - _WorldSpaceCameraPos);
                #if defined(_SPECCUBE_ON)
                // Both made unit length here and left as they come across the surface, as the original's shader does.
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewWS = normalize(_WorldSpaceCameraPos - TransformObjectToWorld(input.positionOS.xyz));
                #endif
                output.fog = _FogAmount * _DeadSpaceWorldFog.z * saturate((distance - _DeadSpaceWorldFog.x) / max(0.01, _DeadSpaceWorldFog.y - _DeadSpaceWorldFog.x));
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * input.color;
                #if defined(_ALPHATEST_ON)
                clip(color.a - _Cutoff);
                #endif
                #if defined(_SPECCUBE_ON)
                // The original reflects the direction to the eye, not from it, and its cubes are drawn for that. Its
                // world's z runs the other way to Unity's.
                if (_DeadSpaceNoReflections < 0.5)
                {
                float3 reflected = reflect(input.viewWS, input.normalWS) * float3(1, 1, -1);
                half3 shine = SAMPLE_TEXTURECUBE(_ReflectCube, sampler_ReflectCube, reflected).rgb;
                // As bright as the surface under it is lit, in the original's own weights (only how bright, not the
                // light's colour).
                color.rgb += SAMPLE_TEXTURE2D(_SpecMap, sampler_SpecMap, input.uv).rgb * shine * _SpecStrength *
                    dot(input.color.rgb, half3(0.35, 0.55, 0.1));
                }
                #endif
                // Multiplied-in layers (blend DstColor, e.g. the fans' blade shadows) scale what is already
                // drawn, which is darkened once already. Additive layers (lights, beams, screens) keep their own
                // colour: GameWorld::setTintOverride recolours only the solid appearances, never the alpha-add or
                // modulate ones, so a quarantine's red leaves the blue lights blue.
                if (_SrcBlend != 2 && _DstBlend != 1) color.rgb *= 1 - _DeadSpaceWorldDarken.rgb;
                color.rgb = lerp(color.rgb, _FogColor.rgb, _FogColor.a);
                // Additive layers fade out into the fog rather than towards its colour; multiplied layers are
                // left alone (they scale what is already fogged).
                if (_DstBlend == 1) color.rgb *= 1 - input.fog;
                else if (_SrcBlend != 2) color.rgb = lerp(color.rgb, _DeadSpaceWorldFogColor.rgb, input.fog);
                if (_DstBlend == 1)
                {
                    // Each channel by how near full it already is: what is at full brightness goes past it (and looks
                    // the same on screen, as it was full), what is fainter stays as it is drawn. Pushed all alike, the
                    // screens' panels and the reload icon's faint middle turned solid and hid what they lie over.
                    half3 lit = saturate(color.rgb * color.a);
                    lit *= lit;
                    color.rgb *= 1 + _DeadSpaceGlow * lit * lit;
                }
                else if (_Glow * _DeadSpaceGlow > 0)
                {
                    // Deepened as it brightens, or the push past white would wash out the colour, which on the RIG
                    // says how much health is left.
                    half peak = max(max(color.r, color.g), max(color.b, 0.001));
                    color.rgb *= lerp(1, color.rgb / peak, _Glow) * (1 + _DeadSpaceGlow * _Glow);
                }
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]
            Offset [_OffsetFactor], [_OffsetUnits]

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half Frag(Varyings input) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        // How far each pixel moved since the last frame, for the PC's temporal upscalers (STP, DLSS, FSR 2).
        // Moving and skinned objects need it; still ones are covered by the camera's own motion.
        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }

            ColorMask RG
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                // Last frame's skinned position (Unity fills it for skinned meshes).
                float3 positionOld : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 current : TEXCOORD1;
                float4 previous : TEXCOORD2;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.current = mul(_NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, float4(input.positionOS.xyz, 1)));
                float4 old = unity_MotionVectorsParams.x == 1 ? float4(input.positionOld, 1) : float4(input.positionOS.xyz, 1);
                output.previous = mul(_PrevViewProjMatrix, mul(UNITY_PREV_MATRIX_M, old));
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a - _Cutoff);
                #endif
                return float4(CalcNdcMotionVectorFromCsPositions(input.current, input.previous), 0, 0);
            }
            ENDHLSL
        }
    }
}
