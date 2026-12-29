using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Niveles de calidad gráfica: Bajo, Medio y Alto (Project Settings > Quality), los tres disponibles en PC. Cada uno usa
// su asset de URP y su renderer de Assets/Settings/Calidad, que son copias de PC_RPAsset / PC_Renderer (esos dos se
// quedan como estaban) en las que solo cambian la resolución, el antialiasing (MSAA), las sombras y el SSAO.
// La hierba y el bloom de cada nivel los ajustan GripGrassField y RaceLighting (ver GripQuality).
// Se ejecuta solo, una vez, al abrir el proyecto si aún no existe Assets/Settings/Calidad. Para repetirlo (por ejemplo
// después de cambiar esta tabla): Grip > Calidad > Crear o actualizar niveles Bajo, Medio y Alto.
[InitializeOnLoad]
public static class GripQualitySetup
{
    public const string Folder = "Assets/Settings/Calidad";
    private const string SourceAsset = "Assets/Settings/PC_RPAsset.asset";
    private const string SourceRenderer = "Assets/Settings/PC_Renderer.asset";

    private struct Level
    {
        public string Name;
        public float RenderScale;
        public UpscalingFilterSelection Upscaling;
        public int Msaa;               // 1 = sin antialiasing; 2 o 4 muestras
        public int ShadowResolution;
        public float ShadowDistance;
        public int Cascades;
        public bool SoftShadows;
        public int SoftShadowQuality;  // 1 baja, 2 media, 3 alta
        public bool Ssao;
        public bool SsaoHalfResolution;
    }

    private static readonly Level[] Levels =
    {
        new Level
        {
            Name = "Bajo", RenderScale = 0.8f, Upscaling = UpscalingFilterSelection.FSR, Msaa = 1,
            ShadowResolution = 1024, ShadowDistance = 35f, Cascades = 1, SoftShadows = false, SoftShadowQuality = 1,
            Ssao = false, SsaoHalfResolution = true
        },
        new Level
        {
            Name = "Medio", RenderScale = 1f, Upscaling = UpscalingFilterSelection.Auto, Msaa = 2,
            ShadowResolution = 2048, ShadowDistance = 50f, Cascades = 2, SoftShadows = true, SoftShadowQuality = 2,
            Ssao = true, SsaoHalfResolution = true
        },
        new Level
        {
            Name = "Alto", RenderScale = 1f, Upscaling = UpscalingFilterSelection.Auto, Msaa = 4,
            ShadowResolution = 4096, ShadowDistance = 80f, Cascades = 4, SoftShadows = true, SoftShadowQuality = 3,
            Ssao = true, SsaoHalfResolution = false
        },
    };

    static GripQualitySetup()
    {
        if (Application.isBatchMode || AssetDatabase.IsValidFolder(Folder))
        {
            return;
        }

        EditorApplication.delayCall += () =>
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && !AssetDatabase.IsValidFolder(Folder))
            {
                Setup();
            }
        };
    }

    [MenuItem("Grip/Calidad/Crear o actualizar niveles Bajo, Medio y Alto")]
    public static void Setup()
    {
        if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(SourceAsset) == null
            || AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(SourceRenderer) == null)
        {
            Debug.LogError("[Calidad] No se encuentran " + SourceAsset + " y " + SourceRenderer + ": no se ha cambiado nada.");
            return;
        }

        if (!AssetDatabase.IsValidFolder(Folder))
        {
            AssetDatabase.CreateFolder("Assets/Settings", "Calidad");
        }

        UniversalRenderPipelineAsset[] assets = new UniversalRenderPipelineAsset[Levels.Length];
        for (int i = 0; i < Levels.Length; i++)
        {
            assets[i] = CreateLevelAssets(Levels[i]);
            if (assets[i] == null)
            {
                return;
            }
        }

        SetUpQualitySettings(assets);
        AssetDatabase.SaveAssets();
        QualitySettings.SetQualityLevel(Levels.Length - 1, true);
        Debug.Log("[Calidad] Niveles listos: " + string.Join(", ", QualitySettings.names)
            + ". Activo en el editor: " + QualitySettings.names[QualitySettings.GetQualityLevel()] + ".");
    }

    private static UniversalRenderPipelineAsset CreateLevelAssets(Level level)
    {
        string assetPath = Folder + "/" + level.Name + "_RPAsset.asset";
        string rendererPath = Folder + "/" + level.Name + "_Renderer.asset";
        if ((AssetDatabase.LoadMainAssetAtPath(rendererPath) == null && !AssetDatabase.CopyAsset(SourceRenderer, rendererPath))
            || (AssetDatabase.LoadMainAssetAtPath(assetPath) == null && !AssetDatabase.CopyAsset(SourceAsset, assetPath)))
        {
            Debug.LogError("[Calidad] No se han podido crear los assets de " + level.Name + ".");
            return null;
        }

        ScriptableRendererData renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
        UniversalRenderPipelineAsset asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
        if (renderer == null || asset == null)
        {
            Debug.LogError("[Calidad] No se pueden abrir " + assetPath + " / " + rendererPath + ".");
            return null;
        }

        bool ssaoFound = false;
        foreach (ScriptableRendererFeature feature in renderer.rendererFeatures)
        {
            if (feature == null || !feature.GetType().Name.Contains("AmbientOcclusion"))
            {
                continue;
            }

            ssaoFound = true;
            SerializedObject ssao = new SerializedObject(feature);
            SetBool(Find(ssao, "m_Active"), level.Ssao);
            SetBool(Find(ssao, "m_Settings.Downsample"), level.SsaoHalfResolution);
            ssao.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(feature);
        }

        if (!ssaoFound)
        {
            Debug.LogWarning("[Calidad] " + rendererPath + " no tiene SSAO.");
        }

        EditorUtility.SetDirty(renderer);

        SerializedObject data = new SerializedObject(asset);
        SerializedProperty renderers = Find(data, "m_RendererDataList");
        if (renderers != null)
        {
            renderers.arraySize = 1;
            renderers.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
        }

        SetInt(Find(data, "m_DefaultRendererIndex"), 0);
        SetFloat(Find(data, "m_RenderScale"), level.RenderScale);
        SetInt(Find(data, "m_UpscalingFilter"), (int)level.Upscaling);
        SetInt(Find(data, "m_MSAA"), level.Msaa);
        SetInt(Find(data, "m_MainLightShadowmapResolution"), level.ShadowResolution);
        SetFloat(Find(data, "m_ShadowDistance"), level.ShadowDistance);
        SetInt(Find(data, "m_ShadowCascadeCount"), level.Cascades);
        SetBool(Find(data, "m_SoftShadowsSupported"), level.SoftShadows);
        SetInt(Find(data, "m_SoftShadowQuality"), level.SoftShadowQuality);
        data.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(asset);
        return asset;
    }

    private static void SetUpQualitySettings(UniversalRenderPipelineAsset[] assets)
    {
        Object qualityObject = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0];
        SerializedObject quality = new SerializedObject(qualityObject);
        SerializedProperty list = quality.FindProperty("m_QualitySettings");
        List<string> oldNames = new List<string>();
        for (int i = 0; i < list.arraySize; i++)
        {
            oldNames.Add(list.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue);
        }

        // Se parte del nivel "PC" (o de "Alto", si ya se hizo antes) para conservar el resto de sus ajustes.
        int template = oldNames.IndexOf("Alto");
        if (template < 0)
        {
            template = oldNames.IndexOf("PC");
        }

        if (template < 0)
        {
            template = list.arraySize - 1;
        }

        for (int i = list.arraySize - 1; i >= 0; i--)
        {
            if (i != template)
            {
                list.DeleteArrayElementAtIndex(i);
            }
        }

        while (list.arraySize < Levels.Length)
        {
            list.InsertArrayElementAtIndex(0);
        }

        for (int i = 0; i < Levels.Length; i++)
        {
            SerializedProperty level = list.GetArrayElementAtIndex(i);
            level.FindPropertyRelative("name").stringValue = Levels[i].Name;
            level.FindPropertyRelative("customRenderPipeline").objectReferenceValue = assets[i];
            level.FindPropertyRelative("excludedTargetPlatforms").arraySize = 0;
            // Para el reflejo del cielo de RaceLighting (solo se rehace cuando cambia el cielo).
            SetBool(level.FindPropertyRelative("realtimeReflectionProbes"), true);
            SetInt(level.FindPropertyRelative("anisotropicTextures"), (int)AnisotropicFiltering.ForceEnable);
            SetInt(level.FindPropertyRelative("antiAliasing"), Levels[i].Msaa > 1 ? Levels[i].Msaa : 0);
        }

        // Nivel por defecto de cada plataforma: Alto en PC y donde antes estaba "PC"; Bajo donde estaba "Mobile".
        SerializedProperty defaults = quality.FindProperty("m_PerPlatformDefaultQuality");
        if (defaults != null && defaults.isArray)
        {
            for (int i = 0; i < defaults.arraySize; i++)
            {
                SerializedProperty platform = defaults.GetArrayElementAtIndex(i).FindPropertyRelative("first");
                SerializedProperty value = defaults.GetArrayElementAtIndex(i).FindPropertyRelative("second");
                if (platform == null || value == null)
                {
                    continue;
                }

                string old = value.intValue >= 0 && value.intValue < oldNames.Count ? oldNames[value.intValue] : string.Empty;
                bool high = platform.stringValue == "Standalone" || old == "PC" || old == "Alto";
                value.intValue = high ? Levels.Length - 1 : old == "Medio" ? 1 : 0;
            }
        }
        else
        {
            Debug.LogWarning("[Calidad] No se ha podido cambiar el nivel por defecto de cada plataforma.");
        }

        SetInt(Find(quality, "m_CurrentQuality"), Levels.Length - 1);
        quality.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(qualityObject);
    }

    private static SerializedProperty Find(SerializedObject target, string path)
    {
        SerializedProperty property = target.FindProperty(path);
        if (property == null)
        {
            Debug.LogWarning("[Calidad] No existe '" + path + "' en " + target.targetObject.name + ".");
        }

        return property;
    }

    private static void SetInt(SerializedProperty property, int value)
    {
        if (property != null)
        {
            property.intValue = value;
        }
    }

    private static void SetFloat(SerializedProperty property, float value)
    {
        if (property != null)
        {
            property.floatValue = value;
        }
    }

    private static void SetBool(SerializedProperty property, bool value)
    {
        if (property == null)
        {
            return;
        }

        if (property.propertyType == SerializedPropertyType.Boolean)
        {
            property.boolValue = value;
        }
        else
        {
            property.intValue = value ? 1 : 0;
        }
    }
}
