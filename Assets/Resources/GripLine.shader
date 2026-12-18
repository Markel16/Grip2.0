// Trazada ideal pintada sobre el asfalto (ayuda de Opciones). Usa el color de cada vértice (verde / amarillo / rojo)
// y un borde suave a los lados. La crea RacingLineGuide.
Shader "Grip/RacingLine"
{
    Properties
    {
        _Glow ("Brillo", Range(0.5, 2)) = 1.15
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-5" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "RacingLine"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            Offset -3, -3

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Glow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // uv.x: 0 = borde izquierdo, 1 = borde derecho. Centro más intenso.
                half side = 1.0 - abs(input.uv.x * 2.0 - 1.0);
                half alpha = saturate(side * 3.0) * input.color.a;
                // Flechas suaves a lo largo de la línea (uv.y en metros).
                half chevron = frac(input.uv.y * 0.25 - abs(input.uv.x - 0.5) * 0.6);
                half3 rgb = input.color.rgb * _Glow * lerp(0.8, 1.15, step(0.5, chevron));
                return half4(rgb, alpha * 0.85);
            }
            ENDHLSL
        }
    }
}
