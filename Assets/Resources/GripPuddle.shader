// Charco sobre el asfalto: mancha oscura de bordes suaves que refleja un poco el cielo y hace ondas con la lluvia.
// Lo usa RaceWeather. _Level (0..1) lo hace aparecer al mojarse la pista; _Rain mueve las ondas.
Shader "Grip/Puddle"
{
    Properties
    {
        _WaterColor ("Color del agua", Color) = (0.1, 0.13, 0.18, 0.75)
        _SkyColor ("Reflejo", Color) = (0.62, 0.68, 0.78, 1)
        _Level ("Nivel", Range(0, 1)) = 1
        _Rain ("Lluvia", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Puddle"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            Offset -2, -2

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _WaterColor;
                half4 _SkyColor;
                half _Level;
                half _Rain;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // Elipse con borde irregular y suave.
                float2 p = input.uv * 2.0 - 1.0;
                float angle = atan2(p.y, p.x);
                float wobble = 0.08 * sin(angle * 3.0 + 1.3) + 0.05 * sin(angle * 7.0);
                float radius = length(p) / (0.85 + wobble);
                half shape = saturate((1.0 - radius) * 4.0);

                // Reflejo del cielo más fuerte en ángulo rasante.
                float3 viewDir = normalize(GetWorldSpaceViewDir(input.positionWS));
                half fresnel = pow(1.0h - saturate(viewDir.y), 3.0h);

                // Ondas de las gotas.
                float ripples = sin(length(input.positionWS.xz * 3.0 - floor(input.positionWS.xz * 3.0) - 0.5) * 40.0 - _Time.y * 8.0);
                half ripple = _Rain * 0.12h * ripples;

                half3 color = lerp(_WaterColor.rgb, _SkyColor.rgb, saturate(fresnel * 0.8h + ripple));
                return half4(color, _WaterColor.a * shape * _Level);
            }
            ENDHLSL
        }
    }
}
