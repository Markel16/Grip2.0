// Cielo de las carreras: degradado, sol con halo y nubes animadas. _Overcast lo cubre de nubes grises
// (lluvia) y _Flash lo ilumina de golpe (relámpago). Lo controla RaceLighting.
Shader "Grip/Sky"
{
    Properties
    {
        _ZenithColor ("Cénit", Color) = (0.24, 0.47, 0.85, 1)
        _HorizonColor ("Horizonte", Color) = (0.7, 0.8, 0.92, 1)
        _GroundColor ("Suelo", Color) = (0.36, 0.34, 0.3, 1)
        _SunColor ("Sol", Color) = (1, 0.93, 0.8, 1)
        _SunDirection ("Dirección al sol", Vector) = (0.3, 0.6, 0.5, 0)
        _SunSize ("Tamaño del sol", Range(0.005, 0.1)) = 0.03
        _CloudCover ("Nubes", Range(0, 1)) = 0.4
        _CloudColor ("Nube iluminada", Color) = (1, 1, 1, 1)
        _CloudShade ("Nube en sombra", Color) = (0.62, 0.66, 0.74, 1)
        _CloudSpeed ("Velocidad nubes", Float) = 0.004
        _Overcast ("Cubierto", Range(0, 1)) = 0
        _Flash ("Relámpago", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _HorizonColor;
                half4 _GroundColor;
                half4 _SunColor;
                float4 _SunDirection;
                float _SunSize;
                float _CloudCover;
                half4 _CloudColor;
                half4 _CloudShade;
                float _CloudSpeed;
                float _Overcast;
                float _Flash;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash(i);
                float b = Hash(i + float2(1, 0));
                float c = Hash(i + float2(0, 1));
                float d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float Fbm(float2 p)
            {
                float value = 0.0;
                float amplitude = 0.5;
                for (int octave = 0; octave < 5; octave++)
                {
                    value += amplitude * Noise(p);
                    p = p * 2.03 + float2(17.1, 9.7);
                    amplitude *= 0.5;
                }

                return value;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.direction);
                float3 sunDir = normalize(_SunDirection.xyz);
                float height = dir.y;
                float sunDot = saturate(dot(dir, sunDir));

                // Degradado: horizonte claro, cénit más intenso; por debajo del horizonte, suelo.
                half3 sky = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(saturate(height), 0.45));
                sky = lerp(sky, _GroundColor.rgb, saturate(-height * 5.0));

                // Halo cálido alrededor del sol y disco.
                half clear = 1.0 - _Overcast;
                sky += _SunColor.rgb * (pow(sunDot, 6.0) * 0.22 + pow(sunDot, 64.0) * 0.5) * clear;
                float disk = smoothstep(cos(_SunSize), cos(_SunSize * 0.6), dot(dir, sunDir));
                sky += _SunColor.rgb * disk * 6.0 * saturate(clear * 1.4 - 0.3);

                // Nubes proyectadas en un "techo" plano, más pequeñas hacia el horizonte.
                if (height > -0.02)
                {
                    float2 uv = dir.xz / (max(height, 0.0) + 0.18) * 1.6;
                    float2 drift = _Time.y * _CloudSpeed * float2(8.0, 3.0);
                    float shape = Fbm(uv + drift);
                    float detail = Fbm(uv * 2.7 - drift * 1.6);
                    float n = shape * 0.75 + detail * 0.25;
                    float cover = saturate(_CloudCover + _Overcast * 0.6);
                    float density = saturate((n - (1.0 - cover) * 0.85) * 3.0);
                    density *= saturate((height + 0.02) * 7.0);

                    // Más claras por el lado del sol, base más oscura donde son más densas.
                    float lit = saturate(0.55 + 0.45 * pow(sunDot, 2.0) - density * 0.35 + (shape - detail) * 0.6);
                    half3 cloud = lerp(_CloudShade.rgb, _CloudColor.rgb, lit);
                    cloud += _SunColor.rgb * pow(sunDot, 12.0) * 0.4 * clear * (1.0 - density);
                    sky = lerp(sky, cloud, density * lerp(0.92, 1.0, _Overcast));
                }

                // Cubierto: todo el cielo hacia un gris uniforme.
                half3 overcastSky = lerp(_CloudColor.rgb * 0.95, _CloudShade.rgb, saturate(height * 1.5));
                overcastSky = lerp(overcastSky, _GroundColor.rgb, saturate(-height * 5.0));
                sky = lerp(sky, overcastSky, _Overcast * 0.55);

                sky += _Flash * half3(0.8, 0.85, 1.0) * saturate(height + 0.3);
                return half4(sky, 1.0);
            }
            ENDHLSL
        }
    }
}
