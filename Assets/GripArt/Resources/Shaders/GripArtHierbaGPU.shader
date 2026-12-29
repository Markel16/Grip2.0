// Hierba infinita de GripArt (GripInfiniteGrass): una brizna por instancia, en las posiciones que calcula cada fotograma
// el compute shader GripGrassCompute. Como en "Infinite Grass":
//  - las briznas se giran hacia la cámara (casi billboard), así parecen llenas desde cualquier ángulo;
//  - el color sale del propio suelo (los mismos verdes en manchas que el césped) y la punta es más clara, por eso la
//    hierba se funde con el terreno y a lo lejos no se nota dónde acaba;
//  - viento con una textura de ruido que se desplaza (ráfagas que recorren el campo);
//  - matas: la altura cambia por zonas, y alguna brizna seca más amarilla.
// Se tumba en la dirección del coche cuando una rueda pasa por encima (mapa de rastro _GripTrailMap, canales R y BA).
// UV de la malla: x = lado (-1..1), y = altura relativa (0 raíz, 1 punta).
Shader "Universal Render Pipeline/GripArt/HierbaGPU"
{
    Properties
    {
        _ColorBase ("Color raíz (sin estilo)", Color) = (0.1, 0.32, 0.06, 1)
        _ColorTip ("Color punta (sin estilo)", Color) = (0.42, 0.78, 0.2, 1)
        _ColorFlat ("Color tumbada", Color) = (0.78, 0.86, 0.36, 1)
        _ColorDry ("Color brizna seca", Color) = (0.72, 0.68, 0.36, 1)
        _NoiseTex ("Ruido", 2D) = "gray" {}
        _BladeHeight ("Altura (m)", Float) = 0.42
        _BladeWidth ("Ancho (m)", Float) = 0.05
        _WindStrength ("Viento", Range(0, 1)) = 0.35
        _WindSpeed ("Velocidad del viento", Range(0, 2)) = 0.12
        _WindScale ("Tamaño de las ráfagas", Range(0.001, 0.2)) = 0.025
        _DrawDistance ("Distancia (m)", Float) = 120
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+10" "RenderPipeline" = "UniversalPipeline" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _ColorBase;
            half4 _ColorTip;
            half4 _ColorFlat;
            half4 _ColorDry;
            float _BladeHeight;
            float _BladeWidth;
            float _WindStrength;
            float _WindSpeed;
            float _WindScale;
            float _DrawDistance;
            float _MaxBlades;
        CBUFFER_END

        StructuredBuffer<float4> _Blades;
        TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
        TEXTURE2D(_GripTrailMap); SAMPLER(sampler_GripTrailMap);
        float4 _GripTrailRect;
        float _GripTrailOn;
        float _GripStyleOn;
        half4 _GripGrassA;
        half4 _GripGrassB;
        half4 _GripGrassC;
        float _GripGrassPatchScale;

        struct BladeAttributes
        {
            float4 positionOS : POSITION;
            float2 uv : TEXCOORD0;
            uint instanceID : SV_InstanceID;
        };

        struct Blade
        {
            float3 positionWS;
            float3 normalWS;
            half3 color;
            half height;
            float valid;
        };

        float Noise(float2 p)
        {
            return SAMPLE_TEXTURE2D_LOD(_NoiseTex, sampler_NoiseTex, p, 0).r;
        }

        // El mismo verde que el suelo de césped (GripArt/Suelo) en ese punto.
        half3 GroundColor(float2 xz)
        {
            if (_GripStyleOn > 0.5)
            {
                float2 q = xz * _GripGrassPatchScale;
                half n1 = Noise(q);
                half n2 = Noise(q * 3.1 + 0.37);
                half3 c = lerp(_GripGrassA.rgb, _GripGrassB.rgb, smoothstep(0.42h, 0.62h, n1));
                return lerp(c, _GripGrassC.rgb, smoothstep(0.5h, 0.72h, n2) * 0.75h);
            }

            half n = Noise(xz * 0.03);
            return lerp(_ColorBase.rgb, _ColorTip.rgb, 0.45h + (n - 0.5h) * 0.5h);
        }

        Blade BuildBlade(BladeAttributes input)
        {
            Blade blade = (Blade)0;
            if ((float)input.instanceID >= _MaxBlades)
            {
                return blade;
            }

            float4 data = _Blades[input.instanceID];
            float3 root = data.xyz;
            float rnd = frac(data.w);
            float edge = floor(data.w) / 8.0;     // 0 justo en el borde del césped, 1 a un metro o más
            float r2 = frac(rnd * 7.137 + 0.21);
            float r3 = frac(rnd * 13.71 + 0.53);
            float r4 = frac(rnd * 31.37 + 0.77);
            float t = input.uv.y;
            float side = input.uv.x;

            float3 cameraPos = GetCameraPositionWS();
            float cameraDistance = distance(root, cameraPos);
            float fade = saturate((_DrawDistance - cameraDistance) / max(_DrawDistance * 0.3, 1.0));

            // Matas: zonas con la hierba más alta y otras más rala.
            float clump = Noise(root.xz * 0.11 + 0.5);
            float edgeScale = lerp(0.35, 1.0, smoothstep(0.2, 1.0, edge));   // en el borde, briznas bajas
            float height = _BladeHeight * lerp(0.55, 1.35, r2) * lerp(0.6, 1.3, clump) * (0.25 + 0.75 * fade) * edgeScale;
            float width = _BladeWidth * lerp(0.7, 1.3, r3) * (1.0 + (1.0 - fade) * 1.5);

            // Orientación: casi de cara a la cámara, con un poco de giro al azar.
            float3 toCamera = cameraPos - root;
            toCamera.y = 0;
            toCamera = normalize(toCamera + float3(1e-4, 0, 0));
            float yaw = r4 * 6.2831853;
            float3 randomDir = float3(cos(yaw), 0, sin(yaw));
            float3 facing = normalize(lerp(randomDir, toCamera, 0.7) + float3(1e-4, 0, 0));
            float3 right = normalize(cross(float3(0, 1, 0), facing));

            // Viento: ráfagas de la textura de ruido que se desplazan por el campo.
            float2 windDir = normalize(float2(1.0, 0.55));
            float gust = Noise(root.xz * _WindScale - windDir * _Time.y * _WindSpeed);
            float flutter = sin(_Time.y * 2.7 + rnd * 6.2831853 + root.x * 0.5) * 0.08;
            float windBend = ((gust - 0.35) * 1.6 + flutter) * _WindStrength;

            // Rastro de las ruedas.
            float2 uv = (root.xz - _GripTrailRect.xy) * _GripTrailRect.zw;
            float inside = all(uv > 0.0) * all(uv < 1.0) * _GripTrailOn;
            float4 trail = SAMPLE_TEXTURE2D_LOD(_GripTrailMap, sampler_GripTrailMap, uv, 0) * inside;
            float flatten = saturate(trail.r);
            float2 dir = trail.ba;
            float dirLength = length(dir);
            dir = dirLength > 0.01 ? dir / dirLength : windDir;

            float3 leanDir = normalize(randomDir * 0.6 + float3(windDir.x, 0, windDir.y) * saturate(windBend * 2.0 + 0.2));
            float lean = (lerp(0.12, 0.4, r3) + windBend) * lerp(0.25, 1.0, edge);   // y casi rectas
            float3 offset = float3(0, height * t, 0) + leanDir * (lean * height * t * t);
            offset.y -= abs(lean) * height * t * t * 0.25; // la punta baja un poco al doblarse
            float3 laid = float3(dir.x, 0, dir.y) * (height * t * 0.95) + float3(0, 0.03 * t, 0);
            offset = lerp(offset, laid, flatten * 0.93);
            offset += right * side * width * (1.0 - t);

            blade.positionWS = root + offset;
            blade.normalWS = normalize(float3(0, 1, 0) + facing * 0.35 - leanDir * 0.2);
            blade.height = (half)t;
            blade.valid = 1;

            // Color: raíz del color del suelo (más oscura), punta más clara; alguna brizna seca.
            half3 ground = GroundColor(root.xz);
            half3 baseColor = ground * 0.6h;
            half3 tipColor = _GripStyleOn > 0.5 ? ground * 1.28h + half3(0.02h, 0.03h, 0.0h) : lerp(ground, _ColorTip.rgb, 0.6h);
            half3 color = lerp(baseColor, tipColor, (half)(t * t * (3.0 - 2.0 * t)));
            color *= lerp(0.88h, 1.1h, (half)r2);
            color = lerp(color, _ColorDry.rgb * lerp(0.75h, 1.0h, (half)t), (half)(step(0.93, r4) * 0.7));
            color = lerp(color, _ColorFlat.rgb * lerp(0.85h, 1.05h, (half)rnd), (half)(flatten * (0.4 + 0.6 * t)));
            // A lo lejos la brizna se vuelve del color del suelo, para que se funda sin corte.
            color = lerp(ground, color, (half)(0.35 + 0.65 * fade));
            blade.color = color;
            return blade;
        }

        float4 BladeClip(Blade blade)
        {
            // Briznas fuera del buffer: se mandan fuera de la pantalla.
            return blade.valid > 0.5 ? TransformWorldToHClip(blade.positionWS) : float4(0, 0, -2, 1);
        }
        ENDHLSL

        Pass
        {
            Name "GrassForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 color : TEXCOORD1;
                half fogFactor : TEXCOORD2;
                half height : TEXCOORD3;
                float3 normalWS : TEXCOORD4;
            };

            Varyings vert(BladeAttributes input)
            {
                Blade blade = BuildBlade(input);
                Varyings output = (Varyings)0;
                output.positionCS = BladeClip(blade);
                output.positionWS = blade.positionWS;
                output.color = blade.color;
                output.height = blade.height;
                output.normalWS = blade.normalWS;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = lerp(0.4h, 1.0h, mainLight.shadowAttenuation);
                float3 normalWS = normalize(input.normalWS);
                half ndl = saturate(dot(normalWS, mainLight.direction) * 0.6h + 0.4h);
                float3 viewDir = GetWorldSpaceNormalizeViewDir(input.positionWS);
                // Luz que atraviesa la brizna a contraluz.
                half translucency = pow(saturate(dot(-viewDir, mainLight.direction)), 4.0h) * 0.45h * input.height;
                half3 ambient = SampleSH(half3(0, 1, 0));
                half3 lit = input.color * (ambient + mainLight.color * (ndl + translucency) * shadow);
                lit *= lerp(0.6h, 1.0h, input.height);          // raíz en penumbra entre las briznas
                lit = MixFog(lit, input.fogFactor);
                return half4(lit, 1);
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
            #pragma target 4.5
            #pragma vertex depthVert
            #pragma fragment depthFrag

            float4 depthVert(BladeAttributes input) : SV_POSITION
            {
                return BladeClip(BuildBlade(input));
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
            #pragma target 4.5
            #pragma vertex dnVert
            #pragma fragment dnFrag

            struct DnVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            DnVaryings dnVert(BladeAttributes input)
            {
                Blade blade = BuildBlade(input);
                DnVaryings output;
                output.positionCS = BladeClip(blade);
                output.normalWS = blade.normalWS;
                return output;
            }

            half4 dnFrag(DnVaryings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }
}
