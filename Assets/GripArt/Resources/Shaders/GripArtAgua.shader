// Agua del puerto (circuito urbano): un plano opaco con olas suaves calculadas en el shader (suma de ondas, sin texturas),
// color turquesa que se oscurece mirando de frente y reflejos del cielo y del sol (iluminación PBR de URP con mucha
// suavidad). Recibe sombras de los yates y los muelles.
Shader "Universal Render Pipeline/GripArt/Agua"
{
    Properties
    {
        _ShallowColor ("Color claro", Color) = (0.1, 0.52, 0.62, 1)
        _DeepColor ("Color profundo", Color) = (0.03, 0.22, 0.38, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.88
        _WaveStrength ("Fuerza de las olas", Range(0, 2)) = 1
        _WaveSpeed ("Velocidad de las olas", Range(0, 3)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _ShallowColor;
            half4 _DeepColor;
            half _Smoothness;
            float _WaveStrength;
            float _WaveSpeed;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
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
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half fogFactor : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            // Pendiente de la superficie: varias ondas en direcciones distintas, más una fina que brilla al sol.
            float2 WaveSlope(float2 p, float t)
            {
                float2 slope = 0;
                float2 dirs[5] = { float2(0.8, 0.6), float2(-0.45, 0.89), float2(0.97, -0.24), float2(-0.7, -0.71), float2(0.2, 0.98) };
                float freqs[5] = { 0.42, 0.67, 1.05, 1.6, 2.7 };
                float amps[5] = { 0.07, 0.05, 0.035, 0.025, 0.015 };
                float speeds[5] = { 0.9, 1.1, 1.4, 1.8, 2.4 };
                [unroll]
                for (int i = 0; i < 5; i++)
                {
                    float phase = dot(dirs[i], p) * freqs[i] + t * speeds[i];
                    slope += dirs[i] * cos(phase) * amps[i] * freqs[i];
                }

                return slope;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float t = _Time.y * _WaveSpeed;
                float distance = length(GetCameraPositionWS() - input.positionWS);
                float fade = saturate(1.0 - distance / 400.0) * 0.8 + 0.2;   // a lo lejos, más lisa (sin ruido)
                float2 slope = WaveSlope(input.positionWS.xz, t) * _WaveStrength * fade;
                slope += WaveSlope(input.positionWS.xz * 3.1 + 17.0, t * 1.7) * 0.35 * _WaveStrength * fade;
                float3 normalWS = normalize(float3(-slope.x, 1.0, -slope.y));
                float3 viewWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                float facing = saturate(dot(normalWS, viewWS));
                half3 albedo = lerp(_ShallowColor.rgb, _DeepColor.rgb, saturate(facing * 1.2));

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = input.fogFactor;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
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
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex depthVert
            #pragma fragment depthFrag

            float4 depthVert(Attributes input) : SV_POSITION
            {
                return TransformWorldToHClip(TransformObjectToWorld(input.positionOS.xyz));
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

            float4 dnVert(Attributes input) : SV_POSITION
            {
                return TransformWorldToHClip(TransformObjectToWorld(input.positionOS.xyz));
            }

            half4 dnFrag() : SV_Target { return half4(0, 1, 0, 0); }
            ENDHLSL
        }
    }
}
