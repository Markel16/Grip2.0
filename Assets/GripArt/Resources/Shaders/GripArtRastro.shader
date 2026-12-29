// Actualiza el mapa de rastro (GripGroundInteraction) una vez por fotograma: lo que había se recupera poco a poco
// (la hierba se levanta, la grava se rellena) y se añaden las pisadas de las ruedas de este fotograma.
// R = hierba aplastada, G = surco en la grava, BA = dirección en la que iba el coche (para tumbar la hierba).
Shader "Hidden/GripArt/Rastro"
{
    Properties
    {
        _MainTex ("Anterior", 2D) = "black" {}
    }

    SubShader
    {
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float4 _Rect;          // x, z mínimas; 1/ancho, 1/largo
            float4 _Recover;       // en este fotograma: x = recuperación de la hierba, y = de la grava, z = cuánto se excava la grava
            float _StampCount;     // float: Material.SetInt envía floats, y leído como int daría basura
            float4 _Stamps[64];    // x, z, radio, fuerza en la hierba
            float4 _StampsB[64];   // dirección x, dirección z, fuerza en la grava, -

            struct Attributes
            {
                uint vertexID : SV_VertexID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                // Triángulo a pantalla completa (sin matrices: funciona igual en cualquier plataforma y fuera del render de URP).
                Varyings output;
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                output.uv = GetFullScreenTriangleTexCoord(input.vertexID);
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float4 value = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, input.uv, 0);
                value.r = max(0.0, value.r - _Recover.x);
                value.g = max(0.0, value.g - _Recover.y);
                float2 world = _Rect.xy + input.uv / _Rect.zw;

                int count = (int)(_StampCount + 0.5);
                for (int i = 0; i < 64; i++)
                {
                    if (i >= count)
                    {
                        break;
                    }

                    float4 stamp = _Stamps[i];
                    float4 extra = _StampsB[i];
                    float d = distance(world, stamp.xy);
                    float f = saturate(1.0 - d / max(stamp.z, 0.01));
                    f = f * f * (3.0 - 2.0 * f);
                    if (f <= 0.0)
                    {
                        continue;
                    }

                    value.r = max(value.r, f * stamp.w);
                    // La grava se hunde al pasar y se excava más cuanto más tiempo gira la rueda encima (z).
                    value.g = max(value.g, f * extra.z * 0.6);
                    value.g = min(1.0, value.g + f * extra.z * _Recover.z);
                    value.ba = lerp(value.ba, extra.xy, saturate(f * 1.5));
                }

                return value;
            }
            ENDHLSL
        }
    }
}
