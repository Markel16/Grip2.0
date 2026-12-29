// Hierba de GripArt: matas de briznas dibujadas con instancing (GripGrassField). Se mueven con el viento y se tumban en
// la dirección del coche cuando una rueda pasa por encima (mapa de rastro global _GripTrailMap, canales R y BA), y se
// levantan poco a poco. Recibe sombras del sol. A lo lejos se encogen hasta desaparecer.
// Color del vértice: R = altura relativa en la brizna (0 raíz, 1 punta), G = número al azar de la brizna.
Shader "Universal Render Pipeline/GripArt/Hierba"
{
    Properties
    {
        _ColorBase ("Color raíz", Color) = (0.1, 0.32, 0.06, 1)
        _ColorTip ("Color punta", Color) = (0.42, 0.78, 0.2, 1)
        _ColorFlat ("Color tumbada", Color) = (0.78, 0.86, 0.36, 1)
        _WindStrength ("Viento", Range(0, 0.5)) = 0.12
        _WindSpeed ("Velocidad del viento", Range(0, 5)) = 1.6
        _FadeStart ("Empieza a desaparecer (m)", Float) = 35
        _FadeEnd ("Desaparece (m)", Float) = 55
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
            half _WindStrength;
            half _WindSpeed;
            float _FadeStart;
            float _FadeEnd;
        CBUFFER_END

        TEXTURE2D(_GripTrailMap); SAMPLER(sampler_GripTrailMap);
        float4 _GripTrailRect;
        float _GripTrailOn;

        // Posición de un vértice de la brizna (viento, tumbada por las ruedas y encogida a lo lejos). La usan todas las
        // pasadas para que la profundidad coincida con lo que se ve.
        float3 GrassPositionWS(float3 positionOS, half h, half rnd, out float flatten)
        {
            float3 rootWS = TransformObjectToWorld(float3(0, 0, 0));
            float3 offset = TransformObjectToWorld(positionOS) - rootWS;

            float2 uv = (rootWS.xz - _GripTrailRect.xy) * _GripTrailRect.zw;
            float inside = all(uv > 0.0) * all(uv < 1.0) * _GripTrailOn;
            float4 trail = SAMPLE_TEXTURE2D_LOD(_GripTrailMap, sampler_GripTrailMap, uv, 0) * inside;
            flatten = saturate(trail.r);
            float2 dir = trail.ba;
            float dirLength = length(dir);
            dir = dirLength > 0.01 ? dir / dirLength : float2(0.7071, 0.7071);

            float phase = _Time.y * _WindSpeed + rootWS.x * 0.35 + rootWS.z * 0.27 + rnd * 6.2831;
            float sway = (sin(phase) * 0.7 + sin(phase * 2.3 + 1.7) * 0.3) * _WindStrength * h * h * (1.0 - flatten);
            offset.xz += float2(0.8, 0.6) * sway;

            float bladeLength = length(offset);
            float3 laid = float3(dir.x, 0.0, dir.y) * bladeLength * 0.9 + float3(0, 0.06 * h, 0);
            offset = lerp(offset, laid, flatten * 0.92);

            float distanceToCamera = distance(rootWS, GetCameraPositionWS());
            offset *= saturate((_FadeEnd - distanceToCamera) / max(_FadeEnd - _FadeStart, 0.01));
            return rootWS + offset;
        }

        struct GrassAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        ENDHLSL

        Pass
        {
            Name "GrassForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(GrassAttributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                half h = input.color.r;
                half rnd = input.color.g;
                float flatten;
                float3 positionWS = GrassPositionWS(input.positionOS.xyz, h, rnd, flatten);
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                output.height = h;

                half3 baseColor = lerp(_ColorBase.rgb, _ColorTip.rgb, h);
                baseColor *= lerp(0.82h, 1.12h, rnd);
                baseColor = lerp(baseColor, _ColorFlat.rgb * lerp(0.85h, 1.05h, rnd), (half)flatten * (0.4h + 0.6h * h));
                output.color = baseColor;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = lerp(0.45h, 1.0h, mainLight.shadowAttenuation);
                // Luz suave mirando hacia arriba: las briznas no tienen caras bien orientadas.
                half ndl = saturate(mainLight.direction.y * 0.5h + 0.5h);
                half3 ambient = SampleSH(half3(0, 1, 0));
                half3 lit = input.color * (ambient + mainLight.color * ndl * shadow);
                lit *= lerp(0.65h, 1.0h, input.height);          // raíz en penumbra entre las briznas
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
            #pragma vertex depthVert
            #pragma fragment depthFrag
            #pragma multi_compile_instancing

            float4 depthVert(GrassAttributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float flatten;
                return TransformWorldToHClip(GrassPositionWS(input.positionOS.xyz, input.color.r, input.color.g, flatten));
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

            float4 dnVert(GrassAttributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float flatten;
                return TransformWorldToHClip(GrassPositionWS(input.positionOS.xyz, input.color.r, input.color.g, flatten));
            }

            half4 dnFrag() : SV_Target { return half4(0, 1, 0, 0); }
            ENDHLSL
        }
    }
}
