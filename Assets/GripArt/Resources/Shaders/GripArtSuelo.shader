// Suelo de GripArt: asfalto, hormigón, grava y césped con texturas en coordenadas del mundo (sin depender de las UV de
// la malla) y variación a gran escala para que no se note la repetición.
//  - Grava: donde pasan las ruedas (mapa de rastro global _GripTrailMap, canal G) se hunde y deja surcos con los bordes
//    levantados, como en la nieve; se va rellenando poco a poco. Con la grava profunda (_GripDeepGravel, estilo
//    GroundLite) el surco se hace más hondo cuanto más se pisa, la grava apartada forma un reborde ancho, la normal sale
//    de la altura y en el fondo queda el dibujo del neumático. Necesita la malla densa (Grip > Circuitos > Densificar grava).
//  - Césped: donde lo pisan (canal R) queda una marca más clara (hierba tumbada) que se recupera.
// Se llama "Universal Render Pipeline/..." a propósito: RaceLighting solo moja los materiales de URP y lo hace
// cambiando _BaseColor y _Smoothness, que este shader usa igual que el Lit.
Shader "Universal Render Pipeline/GripArt/Suelo"
{
    Properties
    {
        [KeywordEnum(Asphalt, Concrete, Gravel, Grass)] _Surface ("Superficie", Float) = 0
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Textura", 2D) = "white" {}
        _HeightTex ("Altura (grava)", 2D) = "gray" {}
        _NoiseTex ("Ruido de variación", 2D) = "gray" {}
        _Tiling ("Metros por repetición", Float) = 4
        _MacroStrength ("Variación a gran escala", Range(0, 0.5)) = 0.12
        _Smoothness ("Smoothness", Range(0, 1)) = 0.2
        _BumpStrength ("Relieve", Range(0, 4)) = 1
        _RutDepth ("Profundidad de los surcos (m)", Range(0, 0.4)) = 0.12
        _TrailTint ("Color de la marca", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            half4 _BaseColor;
            half4 _TrailTint;
            float _Tiling;
            half _MacroStrength;
            half _Smoothness;
            half _BumpStrength;
            float _RutDepth;
            float _Surface;
        CBUFFER_END

        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        TEXTURE2D(_HeightTex); SAMPLER(sampler_HeightTex);
        TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);

        // Mapa de rastro global (GripGroundInteraction): R = hierba aplastada, G = surco en la grava, BA = dirección.
        TEXTURE2D(_GripTrailMap); SAMPLER(sampler_GripTrailMap);
        float4 _GripTrailRect;   // x, z mínimas; 1/ancho, 1/largo
        float _GripTrailTexel;   // 1 / resolución
        float _GripTrailOn;

        // Estilo arcade (GripArtStyle): hierba en 2-3 tonos con manchas grandes.
        float _GripStyleOn;
        half4 _GripGrassA;
        half4 _GripGrassB;
        half4 _GripGrassC;
        float _GripGrassPatchScale;

        float2 TrailUV(float3 positionWS)
        {
            return (positionWS.xz - _GripTrailRect.xy) * _GripTrailRect.zw;
        }

        float4 SampleTrailLod(float3 positionWS)
        {
            float2 uv = TrailUV(positionWS);
            float inside = all(uv > 0.0) * all(uv < 1.0) * _GripTrailOn;
            return SAMPLE_TEXTURE2D_LOD(_GripTrailMap, sampler_GripTrailMap, uv, 0) * inside;
        }

        // Grava profunda (estilo GroundLite): la pone GripInfiniteGrass a 1 y F7 la quita para comparar.
        float _GripDeepGravel;

        float TrailG(float2 uv)
        {
            return SAMPLE_TEXTURE2D_LOD(_GripTrailMap, sampler_GripTrailMap, uv, 0).g;
        }

        // Altura de la grava, en unidades de _RutDepth: surco (negativo) y, alrededor, la grava que la rueda ha apartado
        // (reborde positivo). Con la grava profunda el reborde es más ancho y más alto, como la nieve o el barro.
        float RutHeight(float2 uv)
        {
            float c = TrailG(uv);
            if (_GripDeepGravel < 0.5)
            {
                float t = _GripTrailTexel * 2.0;
                float ring = TrailG(uv + float2(t, 0)) + TrailG(uv - float2(t, 0)) + TrailG(uv + float2(0, t)) + TrailG(uv - float2(0, t));
                return -c + saturate(ring * 0.25 - c) * 0.6;
            }

            // Dos anillos de 6 muestras: a 0,4 m y a 0,85 m del punto.
            float r1 = 0.4 * _GripTrailRect.z;
            float r2 = 0.85 * _GripTrailRect.z;
            float nearRing = 0.0, farRing = 0.0;
            [unroll] for (int i = 0; i < 6; i++)
            {
                float a = i * 1.0471976;
                float2 d = float2(cos(a), sin(a));
                float2 d2 = float2(cos(a + 0.5235988), sin(a + 0.5235988));
                nearRing += TrailG(uv + d * r1);
                farRing += TrailG(uv + d2 * r2);
            }

            float around = nearRing * (0.7 / 6.0) + farRing * (0.3 / 6.0);
            float berm = saturate(around - c * 0.85);
            berm = berm * (2.0 - berm);            // reborde redondeado
            return -c + berm * 0.65;
        }

        // Detalle del asfalto (GripAsphaltDetail): R goma de la trazada, G frenadas, B parches nuevos, A lejos de la trazada.
        TEXTURE2D(_GripAsphaltMask); SAMPLER(sampler_GripAsphaltMask);
        float4 _GripAsphaltRect;
        float _GripAsphaltOn;

        // Máscara de grava (GripInfiniteGrass): el césped que queda del todo debajo de la grava no se dibuja (en ninguna
        // pasada), así no asoma en verde por el fondo de los surcos profundos. Bajo puentes no hay grava: no afecta.
        TEXTURE2D(_GripGravelMask); SAMPLER(sampler_GripGravelMask);
        float4 _GripGravelMaskRect;
        float _GripGravelMaskOn;

        void ClipUnderGravel(float3 positionWS)
        {
            #if defined(_SURFACE_GRASS)
                if (_GripDeepGravel > 0.5 && _GripGravelMaskOn > 0.5)
                {
                    float2 uv = (positionWS.xz - _GripGravelMaskRect.xy) * _GripGravelMaskRect.zw;
                    float inside = all(uv > 0.0) * all(uv < 1.0);
                    float mask = SAMPLE_TEXTURE2D_LOD(_GripGravelMask, sampler_GripGravelMask, uv, 0).r * inside;
                    clip(0.97 - mask);
                }
            #endif
        }

        // Posición en el mundo, con la grava hundida en los surcos. La usan todas las pasadas (también profundidad y
        // sombras) para que coincidan: si no, con "depth priming" la grava hundida parpadearía.
        float3 GroundPositionWS(float3 positionOS, float3 normalWS)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);
            #if defined(_SURFACE_GRAVEL)
                float2 uv = TrailUV(positionWS);
                if (all(uv > 0.0) && all(uv < 1.0) && _GripTrailOn > 0.5)
                {
                    float h = _GripDeepGravel > 0.5 ? RutHeight(uv) : -TrailG(uv);
                    positionWS.y += h * _RutDepth * saturate(normalWS.y);
                }
            #endif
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
            #pragma shader_feature_local _SURFACE_ASPHALT _SURFACE_CONCRETE _SURFACE_GRAVEL _SURFACE_GRASS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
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
                // La grava se hunde de verdad donde la malla tiene vértices suficientes.
                float3 positionWS = GroundPositionWS(input.positionOS.xyz, normalWS);
                output.positionWS = positionWS;
                output.normalWS = normalWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half3 SampleTriplanar(float3 positionWS, float3 normalWS, float2 offset)
            {
                float3 w = pow(abs(normalWS), 4.0);
                w /= max(dot(w, 1.0), 1e-4);
                float3 p = positionWS / max(_Tiling, 0.01);
                half3 x = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p.zy).rgb;
                half3 y = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p.xz + offset).rgb;
                half3 z = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p.xy).rgb;
                return x * w.x + y * w.y + z * w.z;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = input.positionWS;
                ClipUnderGravel(positionWS);
                float3 normalWS = normalize(input.normalWS);
                float3 viewDirWS = GetWorldSpaceNormalizeViewDir(positionWS);
                float2 trailUV = TrailUV(positionWS);
                float trailInside = all(trailUV > 0.0) * all(trailUV < 1.0) * _GripTrailOn;
                float4 trail = SAMPLE_TEXTURE2D(_GripTrailMap, sampler_GripTrailMap, trailUV) * trailInside;
                float2 offset = 0;

                #if defined(_SURFACE_GRAVEL)
                    // Ilusión de profundidad en el surco: la textura se desplaza con la vista.
                    offset = -viewDirWS.xz / max(viewDirWS.y, 0.25) * trail.g * _RutDepth / max(_Tiling, 0.01);
                #endif

                half3 albedo = SampleTriplanar(positionWS, normalWS, offset);
                half macro = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, positionWS.xz / (max(_Tiling, 0.01) * 9.0)).r;
                albedo *= 1.0h + (macro - 0.5h) * 2.0h * _MacroStrength;
                half smoothness = _Smoothness;

                #if defined(_SURFACE_GRAVEL)
                    // Relieve de las piedras y de los surcos.
                    float2 hp = positionWS.xz / max(_Tiling, 0.01) + offset;
                    float e = 1.0 / 256.0;
                    float hC = SAMPLE_TEXTURE2D(_HeightTex, sampler_HeightTex, hp).r;
                    float hX = SAMPLE_TEXTURE2D(_HeightTex, sampler_HeightTex, hp + float2(e, 0)).r;
                    float hZ = SAMPLE_TEXTURE2D(_HeightTex, sampler_HeightTex, hp + float2(0, e)).r;
                    float stoneScale = _BumpStrength * 0.6 * saturate(normalWS.y);
                    float3 bump = float3(-(hX - hC), 0, -(hZ - hC)) * stoneScale * 8.0;

                    if (trailInside > 0.0 && _GripDeepGravel > 0.5)
                    {
                        // Normal sacada de la altura del surco y del reborde (como si la malla fuera mucho más fina).
                        float h0 = RutHeight(trailUV);
                        float c0 = trail.g;
                        float eW = 0.12;
                        float eUV = eW * _GripTrailRect.z;
                        if (abs(h0) > 0.002 || c0 > 0.002)
                        {
                            float hX = RutHeight(trailUV + float2(eUV, 0));
                            float hZ = RutHeight(trailUV + float2(0, eUV));
                            float slopeScale = _RutDepth / eW * saturate(normalWS.y);
                            bump += float3(-(hX - h0), 0, -(hZ - h0)) * slopeScale * 1.8 * _BumpStrength;

                            // Dibujo del neumático en el fondo del surco: rayas cruzadas a la marcha.
                            float2 dir = trail.ba;
                            float dirLength = length(dir);
                            dir = dirLength > 0.01 ? dir / dirLength : float2(1, 0);
                            float wave = dot(positionWS.xz, dir) * (6.2831853 / 0.16);
                            float tread = smoothstep(0.35, 0.9, c0);
                            bump.xz += dir * cos(wave) * 0.22 * tread * _BumpStrength;

                            // Piedras removidas: dentro del surco otra escala de la textura, más oscura y húmeda;
                            // en el reborde, piedras sueltas más claras.
                            float2 rp = float2(positionWS.x * 0.8 - positionWS.z * 0.6, positionWS.x * 0.6 + positionWS.z * 0.8);
                            half3 churned = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, rp / max(_Tiling * 0.55, 0.01)).rgb;
                            albedo = lerp(albedo, churned, c0 * 0.55h);
                            albedo *= 1.0h - c0 * 0.5h - sin(wave) * 0.06h * tread;
                            albedo *= 1.0h + (half)min(h0, 0.0) * 0.45h;     // sombra en lo hondo del surco
                            half rim = (half)saturate(h0 + c0);
                            albedo *= 1.0h + rim * 0.55h;                    // grava apartada, más clara y seca
                            smoothness = lerp(smoothness, 0.45h, c0 * 0.6h);
                        }
                    }
                    else if (trailInside > 0.0)
                    {
                        float t = _GripTrailTexel;
                        float rX = RutHeight(trailUV + float2(t, 0)) - RutHeight(trailUV - float2(t, 0));
                        float rZ = RutHeight(trailUV + float2(0, t)) - RutHeight(trailUV - float2(0, t));
                        float metersPerTexel = 1.0 / max(_GripTrailRect.z, 1e-5) * t;
                        bump += float3(-rX, 0, -rZ) * (_RutDepth / max(metersPerTexel, 0.01)) * 2.5 * _BumpStrength;
                        float rim = saturate(RutHeight(trailUV));
                        albedo *= 1.0h - trail.g * 0.38h;           // fondo del surco más oscuro y húmedo
                        albedo *= 1.0h + rim * 0.35h;               // reborde de piedras removidas, más claro
                        smoothness = lerp(smoothness, 0.35h, trail.g * 0.5h);
                    }

                    normalWS = normalize(normalWS + bump);
                    albedo *= lerp(0.85h, 1.08h, hC);
                #elif defined(_SURFACE_GRASS)
                    if (_GripStyleOn > 0.5)
                    {
                        // Colores de la paleta mezclados con ruido a gran escala; la textura solo da un poco de detalle.
                        half lum = dot(albedo, half3(0.299h, 0.587h, 0.114h));
                        float2 q = positionWS.xz * _GripGrassPatchScale;
                        half n1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, q).r;
                        half n2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, q * 3.1 + 0.37).r;
                        half3 styled = lerp(_GripGrassA.rgb, _GripGrassB.rgb, smoothstep(0.42h, 0.62h, n1));
                        styled = lerp(styled, _GripGrassC.rgb, smoothstep(0.5h, 0.72h, n2) * 0.75h);
                        half detail = lerp(0.88h, 1.1h, saturate((lum - 0.12h) * 3.0h));
                        albedo = styled * detail / max(_BaseColor.rgb, half3(0.05h, 0.05h, 0.05h));
                    }

                    // Hierba tumbada: más clara y amarillenta, con el centro de la rodada algo más oscuro.
                    half flattened = trail.r;
                    albedo = lerp(albedo, albedo * half3(1.5h, 1.42h, 0.85h) * _TrailTint.rgb, flattened * 0.85h);
                    albedo *= 1.0h - trail.g * 0.25h;
                #elif defined(_SURFACE_ASPHALT)
                    // Leve brillo en ángulo rasante, como el asfalto pulido.
                    smoothness += (1.0h - saturate(viewDirWS.y)) * 0.12h;
                    if (_GripAsphaltOn > 0.5)
                    {
                        float2 auv = (positionWS.xz - _GripAsphaltRect.xy) * _GripAsphaltRect.zw;
                        half4 m = (all(auv > 0.0) && all(auv < 1.0)) ? SAMPLE_TEXTURE2D(_GripAsphaltMask, sampler_GripAsphaltMask, auv) : half4(0, 0, 0, 1);
                        half rubber = m.r, skid = m.g, patch = m.b;
                        half dust = smoothstep(0.3h, 0.85h, m.a);

                        // Tono a gran escala: zonas algo más cálidas y otras más frías.
                        half tone = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, positionWS.xz / 140.0).r;
                        albedo *= lerp(half3(1.04h, 1.01h, 0.95h), half3(0.95h, 0.98h, 1.04h), tone);

                        // Parches de asfalto nuevo: más oscuros, fríos y lisos.
                        albedo = lerp(albedo, albedo * half3(0.58h, 0.6h, 0.66h), patch * 0.95h);
                        smoothness = lerp(smoothness, smoothness + 0.08h, patch);

                        // Bordes: polvo claro y gravilla suelta (puntitos oscuros), donde no pasan los coches.
                        half fine = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, positionWS.xz * 0.9).r;
                        albedo = lerp(albedo, albedo * 1.45h + 0.06h, dust * 0.8h * (1.0h - patch));
                        albedo *= 1.0h - step(0.72h, fine) * dust * 0.4h;

                        // Goma de la trazada y frenadas: oscuro, y la goma algo más brillante.
                        albedo *= 1.0h - rubber * 0.52h;
                        smoothness += rubber * 0.1h;
                        albedo *= 1.0h - skid * 0.72h;

                        // Grietas selladas con alquitrán (fuera de los parches nuevos).
                        half crackNoise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, positionWS.xz / 9.0 + 0.3).r;
                        half crack = (1.0h - smoothstep(0.0h, 0.02h, abs(crackNoise - 0.5h))) * (1.0h - patch) * 0.9h;
                        albedo *= 1.0h - crack * 0.55h;
                        smoothness += crack * 0.15h;
                    }
                #endif

                albedo *= _BaseColor.rgb;

                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(positionWS);
                inputData.fogCoord = input.fogFactor;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.metallic = 0;
                surface.specular = 0;
                surface.smoothness = saturate(smoothness);
                surface.occlusion = 1;
                surface.alpha = 1;
                surface.normalTS = half3(0, 0, 1);
                surface.emission = 0;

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
            #pragma shader_feature_local _SURFACE_ASPHALT _SURFACE_CONCRETE _SURFACE_GRAVEL _SURFACE_GRASS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            ShadowVaryings shadowVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                float3 positionWS = GroundPositionWS(input.positionOS.xyz, normalWS);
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
                ShadowVaryings output;
                output.positionCS = positionCS;
                output.positionWS = positionWS;
                return output;
            }

            half4 shadowFrag(ShadowVaryings input) : SV_Target
            {
                ClipUnderGravel(input.positionWS);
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
            #pragma shader_feature_local _SURFACE_ASPHALT _SURFACE_CONCRETE _SURFACE_GRAVEL _SURFACE_GRASS

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            DepthVaryings depthVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                DepthVaryings output;
                output.positionWS = GroundPositionWS(input.positionOS.xyz, normalWS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            half depthFrag(DepthVaryings input) : SV_Target
            {
                ClipUnderGravel(input.positionWS);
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
            #pragma shader_feature_local _SURFACE_ASPHALT _SURFACE_CONCRETE _SURFACE_GRAVEL _SURFACE_GRASS

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            Varyings dnVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionWS = GroundPositionWS(input.positionOS.xyz, output.normalWS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            half4 dnFrag(Varyings input) : SV_Target
            {
                ClipUnderGravel(input.positionWS);
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
