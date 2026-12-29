// Holograma de GripArt (GripPitLaneLife): marca el box donde tiene que parar el jugador.
//  - Modo cubo (_Mode = 0): aristas brillantes, caras casi transparentes con brillo en los bordes (fresnel), líneas de
//    escaneo que suben y un leve parpadeo. Pensado para el cubo de Unity (posiciones de -0,5 a 0,5).
//  - Modo suelo (_Mode = 1): flechas (chevrons) que avanzan hacia el box, para un Quad tumbado en el suelo.
// Se suma a lo que hay detrás (Blend One One): con el bloom de la escena brilla.
Shader "GripArt/Holograma"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.2, 0.9, 1.4, 1)
        _Intensity ("Intensidad", Range(0, 4)) = 1
        [Enum(Cubo, 0, Suelo, 1)] _Mode ("Modo", Float) = 0
        _Chevrons ("Flechas a lo largo", Float) = 5
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            Name "Holograma"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity;
                float _Mode;
                float _Chevrons;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float2 uv : TEXCOORD3;
                half fogFactor : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionOS = input.positionOS.xyz;
                output.uv = input.uv;
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float t = _Time.y;
                half flicker = 0.92h + 0.08h * sin(t * 37.0) * sin(t * 7.3 + 1.1);
                half3 color;

                if (_Mode < 0.5)
                {
                    // Aristas del cubo: donde dos coordenadas están cerca del borde (±0,5).
                    float3 e = smoothstep(0.43, 0.5, abs(input.positionOS));
                    half edge = (half)max(max(e.x * e.y, e.y * e.z), e.x * e.z);
                    float3 viewDir = GetWorldSpaceNormalizeViewDir(input.positionWS);
                    half fresnel = (half)pow(1.0 - saturate(abs(dot(normalize(input.normalWS), viewDir))), 2.0);
                    // Líneas de escaneo que suben, y una banda más brillante que recorre el cubo.
                    half lines = (half)step(0.82, frac(input.positionWS.y * 9.0 - t * 1.2));
                    half sweep = (half)pow(saturate(1.0 - abs(frac(t * 0.45) * 1.4 - 0.2 - (input.positionOS.y + 0.5))), 8.0);
                    half top = (half)lerp(1.0, 0.45, input.positionOS.y + 0.5); // se desvanece hacia arriba
                    half glow = edge * 2.6h + fresnel * 0.55h + 0.08h + lines * 0.18h + sweep * 0.6h;
                    color = _Color.rgb * glow * top;
                }
                else
                {
                    // Flechas hacia el box (a lo largo de la V del Quad), que avanzan.
                    float2 uv = input.uv;
                    float v = frac(uv.y * _Chevrons - t * 1.3 + abs(uv.x - 0.5) * 1.4);
                    half chevron = (half)(smoothstep(0.0, 0.08, v) * (1.0 - smoothstep(0.28, 0.36, v)));
                    half sides = (half)(smoothstep(0.0, 0.12, uv.x) * smoothstep(0.0, 0.12, 1.0 - uv.x));
                    half ends = (half)(smoothstep(0.0, 0.15, uv.y) * smoothstep(0.0, 0.1, 1.0 - uv.y));
                    color = _Color.rgb * (chevron * 1.4h + 0.05h) * sides * ends;
                }

                color *= _Intensity * flicker;
                color = MixFogColor(color, half3(0, 0, 0), input.fogFactor);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
