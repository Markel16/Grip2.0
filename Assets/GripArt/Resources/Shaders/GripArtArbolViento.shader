// Árboles de GripArt con viento (como el tutorial de Unity "Simulating Wind in URP"): los vértices se mueven en el
// shader, sin animaciones ni huesos.
//  - Balanceo: todo el árbol se dobla con el viento, más cuanto más arriba (la base no se mueve). Las ráfagas salen de
//    la misma textura de ruido y con la misma dirección que la hierba (GripInfiniteGrass), así árboles y hierba se
//    mueven a la vez cuando pasa una ráfaga.
//  - Hojas (_LeafFlutter = 1, la copa): además tiemblan un poco, cada zona a su ritmo.
// GripArtStyle lo pone a los árboles de la escena y a los de los bosques (copiando su color). F8 lo quita.
// Globales: _GripWindNoise (textura de ruido), _GripTreeWind (fuerza; 0 = sin viento).
Shader "Universal Render Pipeline/GripArt/ArbolViento"
{
    Properties
    {
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _BaseMap ("Textura", 2D) = "white" {}
        _Smoothness ("Smoothness", Range(0, 1)) = 0.15
        [Toggle] _LeafFlutter ("Es la copa (hojas que tiemblan)", Float) = 0
        _Bend ("Cuánto se dobla (m en la copa)", Range(0, 2)) = 0.45
        _HeightRef ("Altura de referencia (m)", Float) = 10
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Smoothness;
            float _LeafFlutter;
            float _Bend;
            float _HeightRef;
        CBUFFER_END

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_GripWindNoise); SAMPLER(sampler_GripWindNoise);
        float _GripTreeWind;

        // Posición con viento. Raíz = origen del objeto (los árboles de GripArt tienen el origen en la base).
        float3 WindPositionWS(float3 positionOS, float3 normalWS)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);
            if (_GripTreeWind <= 0.0)
            {
                return positionWS;
            }

            float3 rootWS = TransformObjectToWorld(float3(0, 0, 0));
            float height = max(positionWS.y - rootWS.y, 0.0);
            float h = saturate(height / max(_HeightRef, 0.1));
            float stiffness = h * h;                     // la base fija, la copa se mueve

            float2 windDir = normalize(float2(1.0, 0.55));
            float phase = frac(sin(dot(rootWS.xz, float2(12.9898, 78.233))) * 43758.5453) * 6.2831853;
            float gust = SAMPLE_TEXTURE2D_LOD(_GripWindNoise, sampler_GripWindNoise, rootWS.xz * 0.025 - windDir * _Time.y * 0.12, 0).r;
            float sway = (gust - 0.35) * 1.6 + sin(_Time.y * 1.3 + phase) * 0.22 + sin(_Time.y * 2.9 + phase * 1.7) * 0.08;
            float bend = sway * _Bend * stiffness * _GripTreeWind;
            positionWS.xz += windDir * bend;
            positionWS.y -= abs(bend) * bend * 0.15 / max(_HeightRef, 0.1); // al doblarse, la copa baja un poco

            if (_LeafFlutter > 0.5)
            {
                // Temblor suave de la copa: lento y casi igual en toda la copa (si cada vértice se moviera a su ritmo,
                // las hojas low-poly se deformarían y parecería que tiemblan de frío).
                float flutter = sin(_Time.y * 3.2 + phase + dot(positionWS, float3(0.35, 0.25, 0.3)));
                flutter += sin(_Time.y * 5.3 + phase * 1.3) * 0.35;
                positionWS.xz += windDir * flutter * 0.012 * (0.4 + saturate(gust)) * saturate(h * 1.5) * _GripTreeWind;
            }

            return positionWS;
        }

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half fogFactor : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                float3 positionWS = WindPositionWS(input.positionOS.xyz, normalWS);
                output.positionWS = positionWS;
                output.normalWS = normalWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = NormalizeNormalPerPixel(input.normalWS);
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = input.fogFactor;
                inputData.bakedGI = SampleSH(inputData.normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo.rgb;
                surface.smoothness = _Smoothness;
                surface.occlusion = 1;
                surface.alpha = 1;
                surface.normalTS = half3(0, 0, 1);

                half4 color = UniversalFragmentPBR(inputData, surface);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = 1;
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex shadowVert
            #pragma fragment shadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            float4 shadowVert(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                float3 positionWS = WindPositionWS(input.positionOS.xyz, normalWS);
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

            half4 shadowFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex depthVert
            #pragma fragment depthFrag
            #pragma multi_compile_instancing

            float4 depthVert(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                return TransformWorldToHClip(WindPositionWS(input.positionOS.xyz, normalWS));
            }

            half depthFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex dnVert
            #pragma fragment dnFrag
            #pragma multi_compile_instancing

            struct DnVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            DnVaryings dnVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                DnVaryings output;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionCS = TransformWorldToHClip(WindPositionWS(input.positionOS.xyz, output.normalWS));
                return output;
            }

            half4 dnFrag(DnVaryings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
