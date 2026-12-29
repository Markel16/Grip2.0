// Ciudad de GripArt (circuito urbano estilo Mónaco): edificios, barreras, farolas, palmeras, yates y el suelo de calles y aceras.
// Casi todo es geometría simple (cajas) con color de vértice; el detalle (ventanas con contraventanas, tiendas, tejas,
// sillares, toldos de rayas, barandillas, la malla de las vallas, las hojas de las palmeras) lo dibuja este shader según
// el "estilo" que trae cada vértice. Así un edificio entero son unas pocas caras y no hay nada que parpadee.
//
// Datos por vértice:
//   COLOR      rgb = color base (fachada, piedra...); a = color de las contraventanas (0 verde, .25 azul, .5 marrón, .75 blanco, 1 sin)
//   TEXCOORD0  metros sobre la cara: x = a lo largo, y = altura desde la calle (en hojas: x = 0..1 a lo largo, y = -1..1 de lado)
//   TEXCOORD1  x = estilo, y = ancho de cada ventana (m), z = altura de cada piso (m), w = altura de la planta baja (m)
// Estilos: 0 liso, 1 viviendas, 2 oficinas de cristal, 3 tejas, 4 cristal, 5 luz, 6 sillares, 7 toldo de rayas,
//          8 barandilla, 9 hoja de palmera, 10 valla de malla, 11 casco de barco (línea de flotación)
// Suelo (_Ground = 1): no usa los vértices; dibuja calles (asfalto gastado) o aceras de baldosas (_Tiles = 1) en
// coordenadas del mundo, con _BaseColor.
// Pintura de la pista (líneas blancas): material con _OffsetFactor/_OffsetUnits = -1 para que no parpadee con el asfalto.
// Palmeras (_Sway > 0): se balancean con el mismo viento que los árboles y la hierba (_GripWindNoise, _GripTreeWind).
Shader "Universal Render Pipeline/GripArt/Ciudad"
{
    Properties
    {
        _BaseColor ("Color del suelo", Color) = (0.8, 0.77, 0.7, 1)
        [Toggle] _Ground ("Es suelo (calle o acera)", Float) = 0
        [Toggle] _Tiles ("Suelo de baldosas (acera)", Float) = 0
        _TileSize ("Baldosa (m)", Float) = 0.6
        _Sway ("Balanceo con el viento (m arriba)", Float) = 0
        _SwayHeight ("Altura de referencia del balanceo (m)", Float) = 8
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _OffsetFactor ("Desplazamiento de profundidad (pintura sobre el asfalto: -1)", Float) = 0
        _OffsetUnits ("Desplazamiento de profundidad, unidades (pintura: -1)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Cull [_Cull]
        Offset [_OffsetFactor], [_OffsetUnits]

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float _Ground;
            float _Tiles;
            float _TileSize;
            float _Sway;
            float _SwayHeight;
            float _Cull;
            float _OffsetFactor;
            float _OffsetUnits;
        CBUFFER_END

        TEXTURE2D(_GripWindNoise); SAMPLER(sampler_GripWindNoise);
        float _GripTreeWind;

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            half4 color : COLOR;
            float2 uv : TEXCOORD0;
            float4 data : TEXCOORD1;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        float Hash21(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }

        float ValueNoise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            f = f * f * (3.0 - 2.0 * f);
            float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
            return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
        }

        bool IsStyle(float style, float s) { return abs(style - s) < 0.5; }

        // Partes recortadas (barandillas, hojas, malla): también en sombras y profundidad.
        float ClipValue(float style, float2 uv)
        {
            if (IsStyle(style, 8))
            {
                float bar = step(frac(uv.x / 0.14), 0.26);
                float rails = step(uv.y, 0.07) + step(0.9, uv.y);
                return saturate(bar + rails) - 0.5;
            }

            if (IsStyle(style, 9))
            {
                float along = saturate(uv.x);
                float width = sin(3.14159 * pow(along, 0.65)) * 0.95 + 0.05;
                float side = abs(uv.y);
                float rib = step(side, 0.08);
                float leaflet = step(frac(along * 19.0 + side * 1.6), 0.6) * step(side, width);
                return saturate(rib + leaflet) - 0.5;
            }

            if (IsStyle(style, 10))
            {
                float2 m = float2(uv.x + uv.y, uv.x - uv.y) / 0.16;
                float wire = step(frac(m.x), 0.14) + step(frac(m.y), 0.14);
                float frame = step(uv.y, 0.06) + step(1.94, uv.y);
                return saturate(wire + frame) - 0.5;
            }

            return 1.0;
        }

        // Palmeras: se doblan desde la base (origen del objeto), como los árboles.
        float3 SwayPositionWS(float3 positionOS)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);
            if (_Sway <= 0.0 || _GripTreeWind <= 0.0)
            {
                return positionWS;
            }

            float3 rootWS = TransformObjectToWorld(float3(0, 0, 0));
            float h = saturate(max(positionWS.y - rootWS.y, 0.0) / max(_SwayHeight, 0.1));
            float2 windDir = normalize(float2(1.0, 0.55));
            float phase = Hash21(rootWS.xz * 0.37) * 6.2831853;
            float gust = SAMPLE_TEXTURE2D_LOD(_GripWindNoise, sampler_GripWindNoise, rootWS.xz * 0.025 - windDir * _Time.y * 0.12, 0).r;
            float sway = (gust - 0.35) * 1.6 + sin(_Time.y * 1.1 + phase) * 0.25 + sin(_Time.y * 2.3 + phase * 1.7) * 0.08;
            float bend = sway * _Sway * h * h * _GripTreeWind;
            positionWS.xz += windDir * bend;
            positionWS.y -= abs(bend) * bend * 0.12 / max(_SwayHeight, 0.1);
            return positionWS;
        }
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
                float4 data : TEXCOORD3;
                half4 color : TEXCOORD4;
                half fogFactor : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionWS = SwayPositionWS(input.positionOS.xyz);
                output.positionWS = positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.data = input.data;
                output.color = input.color;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half3 ShutterColor(half a)
            {
                if (a < 0.125) return half3(0.30, 0.50, 0.34);
                if (a < 0.375) return half3(0.22, 0.46, 0.55);
                if (a < 0.625) return half3(0.50, 0.33, 0.22);
                return half3(0.90, 0.88, 0.82);
            }

            // Cristal: oscuro, con algún reflejo de cielo y cortinas en unas cuantas ventanas.
            half3 Glass(float rnd, float3 normalWS, float3 viewWS, float local)
            {
                half3 glass = half3(0.13, 0.17, 0.22);
                float fresnel = pow(1.0 - saturate(dot(normalWS, viewWS)), 3.0);
                glass = lerp(glass, half3(0.52, 0.66, 0.80), 0.25 + fresnel * 0.45);
                glass *= 0.85 + 0.3 * local;
                if (rnd > 0.72)
                {
                    glass = lerp(glass, half3(0.86, 0.78, 0.62), 0.55);   // cortinas
                }
                else if (rnd < 0.08)
                {
                    glass = lerp(glass, half3(0.95, 0.85, 0.55), 0.35);   // luz dentro
                }

                return glass;
            }

            half3 Ground(float3 positionWS, out half smoothness)
            {
                float2 p = positionWS.xz;
                float big = ValueNoise(p / 23.0) * 0.6 + ValueNoise(p / 6.0) * 0.4;
                half3 c = _BaseColor.rgb * (0.92 + 0.12 * big);
                smoothness = 0.1;
                if (_Tiles > 0.5)
                {
                    float2 g = p / max(_TileSize, 0.05);
                    g.x += step(0.5, frac(g.y * 0.5)) * 0.5;
                    float2 f = frac(g);
                    float joint = step(min(min(f.x, f.y), min(1.0 - f.x, 1.0 - f.y)), 0.045);
                    c *= 0.93 + 0.14 * Hash21(floor(g));
                    c = lerp(c, c * 0.72, joint);
                    smoothness = 0.16;
                }
                else
                {
                    // Calle: asfalto gastado con manchas y algún parche.
                    float grain = Hash21(floor(p * 7.0));
                    c *= 0.94 + 0.08 * grain;
                    float patch = step(0.78, ValueNoise(p / 9.0 + 17.3));
                    c = lerp(c, c * 0.86, patch);
                }

                return c;
            }

            half3 Facade(float style, float2 uv, float4 data, half4 vcol, float3 normalWS, float3 viewWS,
                         out half smoothness, out half emission)
            {
                smoothness = 0.08;
                emission = 0;
                half3 c = vcol.rgb;
                float u = uv.x, v = uv.y;

                if (IsStyle(style, 1) || IsStyle(style, 2))
                {
                    float bay = max(data.y, 0.5), floorH = max(data.z, 2.4), groundH = data.w;
                    float cu = u / bay, fu = frac(cu), id = floor(cu);
                    half3 wall = vcol.rgb * (0.95 + 0.07 * ValueNoise(float2(u, v) * 0.35 + vcol.r * 13.0));
                    c = wall;
                    if (v < 0.0)
                    {
                        return wall * 0.55;   // sótano (bajo la calle, por si asoma en las cuestas)
                    }

                    if (v < groundH)
                    {
                        // Planta baja: escaparates con su rótulo de color, zócalo y alguna puerta.
                        float rnd = Hash21(float2(id, 3.7 + vcol.g * 11.0));
                        c = wall * 0.86;
                        if (v < 0.35) return wall * 0.62;
                        float inX = step(0.09, fu) * step(fu, 0.91);
                        float top = groundH - 0.8;
                        if (inX > 0.5 && v > top + 0.08 && v < groundH - 0.12)
                        {
                            half3 signs[4] = { half3(0.75, 0.2, 0.18), half3(0.17, 0.35, 0.6), half3(0.12, 0.45, 0.32), half3(0.85, 0.68, 0.2) };
                            return signs[(int)(rnd * 3.99)];
                        }

                        float inY = step(0.35, v) * step(v, top);
                        if (inX * inY > 0.5)
                        {
                            float frame = step(fu, 0.115) + step(0.885, fu) + step(top - 0.05, v) + step(v, 0.4);
                            float mullion = step(abs(fu - 0.5), 0.012) * step(0.5, rnd);
                            if (frame + mullion > 0.5) return half3(0.16, 0.16, 0.17);
                            smoothness = 0.75;
                            return Glass(rnd, normalWS, viewWS, v / max(top, 0.1)) * 0.9;
                        }

                        return c;
                    }

                    float cv = (v - groundH) / floorH, fv = frac(cv), fid = floor(cv);
                    float rnd = Hash21(float2(id, fid) + vcol.rb * 7.0);
                    if (IsStyle(style, 2))
                    {
                        // Oficinas: bandas de cristal y antepechos.
                        if (fv < 0.3) return wall * (fv < 0.04 ? 0.8 : 1.0);
                        float mullion = step(frac(u / (bay * 0.5)), 0.05);
                        if (mullion > 0.5) return wall * 0.78;
                        smoothness = 0.85;
                        return Glass(rnd * 0.7, normalWS, viewWS, fv) * half3(0.85, 0.95, 1.05);
                    }

                    // Viviendas: ventana con marco claro y contraventanas a los lados (algunas cerradas).
                    if (fv < 0.035) return wall * 1.1;   // línea de cada piso
                    float x0 = 0.33, x1 = 0.67, y0 = 0.22, y1 = 0.84;
                    bool shutters = vcol.a < 0.875;
                    bool inWindowY = fv > y0 && fv < y1;
                    if (fv > y0 - 0.05 && fv < y0 && fu > x0 - 0.06 && fu < x1 + 0.06)
                    {
                        return wall * 1.18;   // alféizar
                    }

                    if (inWindowY && fu > x0 && fu < x1)
                    {
                        float fx = (fu - x0) / (x1 - x0), fy = (fv - y0) / (y1 - y0);
                        if (shutters && rnd < 0.2)
                        {
                            half3 shutter = ShutterColor(vcol.a);
                            float slat = step(frac(fy * (y1 - y0) * floorH / 0.07), 0.3);
                            float split = step(abs(fx - 0.5), 0.012);
                            return shutter * (0.92 - 0.12 * slat) * (1.0 - split * 0.4);
                        }

                        float frame = step(fx, 0.06) + step(0.94, fx) + step(fy, 0.05) + step(0.95, fy) + step(abs(fx - 0.5), 0.025) + step(abs(fy - 0.62), 0.02);
                        if (frame > 0.5) return half3(0.93, 0.92, 0.88);
                        smoothness = 0.78;
                        return Glass(rnd, normalWS, viewWS, fy);
                    }

                    if (shutters && inWindowY && ((fu > x0 - 0.16 && fu < x0 - 0.01) || (fu > x1 + 0.01 && fu < x1 + 0.16)))
                    {
                        float fy = (fv - y0) / (y1 - y0);
                        float slat = step(frac(fy * (y1 - y0) * floorH / 0.07), 0.3);
                        return ShutterColor(vcol.a) * (0.95 - 0.12 * slat);
                    }

                    return c;
                }

                if (IsStyle(style, 3))
                {
                    // Tejas: hileras con sombra abajo y algo de variación.
                    float row = floor(v / 0.32), fv = frac(v / 0.32);
                    float col = floor(u / 0.3 + row * 0.5);
                    c = vcol.rgb * (0.86 + 0.18 * fv) * (0.9 + 0.2 * Hash21(float2(col, row)));
                    if (fv < 0.12) c *= 0.7;
                    smoothness = 0.12;
                    return c;
                }

                if (IsStyle(style, 4))
                {
                    smoothness = 0.85;
                    return Glass(0.4, normalWS, viewWS, 0.5) * vcol.rgb * 1.6;
                }

                if (IsStyle(style, 5))
                {
                    emission = 2.2;
                    return vcol.rgb;
                }

                if (IsStyle(style, 6))
                {
                    // Sillares (muelle, pórticos del túnel).
                    float row = floor(v / 0.6);
                    float fu6 = frac((u + row * 0.6) / 1.2), fv6 = frac(v / 0.6);
                    float joint = step(fu6, 0.03) + step(fv6, 0.06);
                    c = vcol.rgb * (0.86 + 0.22 * Hash21(float2(floor((u + row * 0.6) / 1.2), row)));
                    return joint > 0.5 ? vcol.rgb * 0.62 : c;
                }

                if (IsStyle(style, 7))
                {
                    float stripe = step(frac(u / 0.55), 0.5);
                    return lerp(half3(0.95, 0.94, 0.9), vcol.rgb, stripe);
                }

                if (IsStyle(style, 9))
                {
                    return vcol.rgb * (0.8 + 0.3 * (1.0 - abs(uv.y))) * (0.85 + 0.25 * uv.x);
                }

                if (IsStyle(style, 11))
                {
                    // Casco: blanco con una línea de flotación de color y antifouling abajo.
                    if (v < 0.35) return half3(0.12, 0.15, 0.22);
                    if (v < 0.55) return vcol.rgb;
                    return half3(0.95, 0.95, 0.94);
                }

                return c;
            }

            half4 frag(Varyings input, FRONT_FACE_TYPE isFront : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float style = input.data.x;
                if (_Ground < 0.5)
                {
                    clip(ClipValue(style, input.uv));
                }

                float3 normalWS = NormalizeNormalPerPixel(input.normalWS) * IS_FRONT_VFACE(isFront, 1.0, -1.0);
                float3 viewWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half smoothness, emission = 0;
                half3 albedo = _Ground > 0.5
                    ? Ground(input.positionWS, smoothness)
                    : Facade(style, input.uv, input.data, input.color, normalWS, viewWS, smoothness, emission);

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
                surface.smoothness = smoothness;
                surface.occlusion = 1;
                surface.alpha = 1;
                surface.normalTS = half3(0, 0, 1);
                surface.emission = albedo * emission;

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

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float style : TEXCOORD1;
            };

            ShadowVaryings shadowVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                ShadowVaryings output;
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                float3 positionWS = SwayPositionWS(input.positionOS.xyz);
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
                output.positionCS = positionCS;
                output.uv = input.uv;
                output.style = _Ground > 0.5 ? 0.0 : input.data.x;
                return output;
            }

            half4 shadowFrag(ShadowVaryings input) : SV_Target
            {
                clip(ClipValue(input.style, input.uv));
                return 0;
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
            #pragma multi_compile_instancing

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float style : TEXCOORD1;
            };

            DepthVaryings depthVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                DepthVaryings output;
                output.positionCS = TransformWorldToHClip(SwayPositionWS(input.positionOS.xyz));
                output.uv = input.uv;
                output.style = _Ground > 0.5 ? 0.0 : input.data.x;
                return output;
            }

            half depthFrag(DepthVaryings input) : SV_Target
            {
                clip(ClipValue(input.style, input.uv));
                return 0;
            }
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
                float2 uv : TEXCOORD1;
                float style : TEXCOORD2;
            };

            DnVaryings dnVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                DnVaryings output;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionCS = TransformWorldToHClip(SwayPositionWS(input.positionOS.xyz));
                output.uv = input.uv;
                output.style = _Ground > 0.5 ? 0.0 : input.data.x;
                return output;
            }

            half4 dnFrag(DnVaryings input, FRONT_FACE_TYPE isFront : FRONT_FACE_SEMANTIC) : SV_Target
            {
                clip(ClipValue(input.style, input.uv));
                float3 n = NormalizeNormalPerPixel(input.normalWS) * IS_FRONT_VFACE(isFront, 1.0, -1.0);
                return half4(n, 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
