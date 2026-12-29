using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum GripSurfaceKind
{
    None,
    Asphalt,
    PitAsphalt,
    Concrete,
    Gravel,
    Grass,
}

// Suelo de GripArt. Al cargar un circuito (cualquier escena con WheelSurface), solo y sin tocar la escena guardada:
//  1. Cambia los materiales del suelo por los de GripArt según su nombre: road/asfalto -> asfalto, grey -> hormigón,
//     sand/grava -> grava, grass/césped -> césped. Los nuevos conservan la palabra clave en el nombre ("road (GripArt)"),
//     así que la IA (RacingLine) y la lluvia (RaceLighting) los siguen reconociendo.
//  2. Añade GripGroundInteraction (rastro de las ruedas y partículas), GripGrassField (hierba de antes) y
//     GripInfiniteGrass (hierba infinita en la GPU y grava profunda; F7 cambia entre lo nuevo y lo de antes).
// Para verlo también fuera de Play: Grip > Arte > Poner suelo GripArt en la escena abierta.
public static class GripArtSurfaces
{
    public const string GroundShaderName = "Universal Render Pipeline/GripArt/Suelo";
    public const string GrassShaderName = "Universal Render Pipeline/GripArt/Hierba";
    public const string TrailShaderName = "Hidden/GripArt/Rastro";
    public const string TextureFolder = "GripArtSuelo/";

    // Ponlo a false (por ejemplo desde un menú de opciones) para no activar nada al cargar el circuito.
    public static bool AutoApply = true;

    private static readonly Dictionary<GripSurfaceKind, Material> runtimeMaterials = new Dictionary<GripSurfaceKind, Material>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        runtimeMaterials.Clear();
        AutoApply = true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Initialize()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Setup(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Setup(scene);

    private static void Setup(Scene scene)
    {
        if (!AutoApply || !scene.IsValid() || !scene.isLoaded)
        {
            return;
        }

        // Solo en los circuitos (los menús no tienen superficies de ruedas) y una sola vez por escena.
        bool hasSurfaces = false;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.GetComponentInChildren<WheelSurface>(true) != null)
            {
                hasSurfaces = true;
            }

            if (root.GetComponentInChildren<GripGroundInteraction>(true) != null)
            {
                return;
            }
        }

        if (!hasSurfaces)
        {
            return;
        }

        int changed = ApplyToScene(scene, GetRuntimeMaterial, null);
        GameObject systems = new GameObject("GripArt Suelo (automático)");
        SceneManager.MoveGameObjectToScene(systems, scene);
        systems.AddComponent<GripGroundInteraction>();
        systems.AddComponent<GripGrassField>();
        systems.AddComponent<GripInfiniteGrass>();
        systems.AddComponent<GripAsphaltDetail>();
        systems.AddComponent<GripArtStyle>();
        if (changed > 0)
        {
            Debug.Log($"[GripArt] Suelo: {changed} materiales cambiados por los de GripArt en '{scene.name}'.");
        }
    }

    // Cambia los materiales del suelo de la escena. provider da el material nuevo para cada tipo de superficie;
    // beforeChange (opcional) se llama antes de tocar cada renderer (el editor lo usa para Undo).
    public static int ApplyToScene(Scene scene, System.Func<GripSurfaceKind, Material> provider, System.Action<Renderer> beforeChange)
    {
        int changed = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.GetComponentInParent<Rigidbody>() != null)
                {
                    continue; // coches
                }

                Material[] materials = renderer.sharedMaterials;
                bool any = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    GripSurfaceKind kind = Classify(materials[i], renderer);
                    if (kind == GripSurfaceKind.None)
                    {
                        continue;
                    }

                    Material replacement = provider(kind);
                    if (replacement == null || replacement == materials[i])
                    {
                        continue;
                    }

                    if (!any)
                    {
                        beforeChange?.Invoke(renderer);
                        any = true;
                    }

                    materials[i] = replacement;
                    changed++;
                }

                if (any)
                {
                    renderer.sharedMaterials = materials;
                }
            }
        }

        return changed;
    }

    public static GripSurfaceKind Classify(Material material, Renderer renderer)
    {
        if (material == null)
        {
            return GripSurfaceKind.None;
        }

        string name = material.name.ToLowerInvariant();
        if (name.Contains("gripart") || name.StartsWith("ga_"))
        {
            return GripSurfaceKind.None; // ya es de GripArt (también los modelos de GripArt, que empiezan por GA_)
        }

        if (name.Contains("road") || name.Contains("asfalto") || name.Contains("asphalt"))
        {
            return name.Contains("box") || name.Contains("pit") ? GripSurfaceKind.PitAsphalt : GripSurfaceKind.Asphalt;
        }

        bool flat = IsGround(renderer);
        if (name.Contains("sand") || name.Contains("grava") || name.Contains("gravel"))
        {
            return flat ? GripSurfaceKind.Gravel : GripSurfaceKind.None;
        }

        if (name == "grass" || name.StartsWith("grass") || name.Contains("cesped") || name.Contains("césped"))
        {
            return flat ? GripSurfaceKind.Grass : GripSurfaceKind.None;
        }

        if (name == "grey" || name.StartsWith("grey ") || name.StartsWith("grey("))
        {
            return GripSurfaceKind.Concrete;
        }

        return GripSurfaceKind.None;
    }

    // ¿Es suelo? (ancho y bajo). Así la hoja verde de un árbol que use un material "grass" no se convierte en césped.
    public static bool IsGround(Renderer renderer)
    {
        if (renderer == null)
        {
            return false;
        }

        Vector3 size = renderer.bounds.size;
        float wide = Mathf.Max(size.x, size.z);
        return wide > 3f && size.y <= wide * 0.4f;
    }

    public static bool IsGrassMaterial(Material material)
    {
        if (material == null)
        {
            return false;
        }

        string name = material.name.ToLowerInvariant();
        return !name.StartsWith("ga_") && (name.StartsWith("grass") || name.Contains("cesped") || name.Contains("césped"));
    }

    public static Material GetRuntimeMaterial(GripSurfaceKind kind)
    {
        if (!runtimeMaterials.TryGetValue(kind, out Material material) || material == null)
        {
            material = CreateMaterial(kind);
            runtimeMaterials[kind] = material;
        }

        return material;
    }

    public static Material CreateMaterial(GripSurfaceKind kind)
    {
        Shader shader = Shader.Find(GroundShaderName);
        if (shader == null)
        {
            Debug.LogWarning("[GripArt] No se encuentra el shader " + GroundShaderName + ".");
            return null;
        }

        Material material = new Material(shader);
        Configure(material, kind);
        return material;
    }

    public static void Configure(Material material, GripSurfaceKind kind)
    {
        string texture = "asfalto";
        string keyword = "_SURFACE_ASPHALT";
        float surface = 0f, tiling = 5f, smoothness = 0.28f, macro = 0.14f, bump = 1f, rut = 0.12f;
        Color tint = Color.white;
        string name = "road (GripArt)";
        switch (kind)
        {
            case GripSurfaceKind.PitAsphalt:
                tint = new Color(1.12f, 1.12f, 1.12f);
                name = "asfaltoBoxes road (GripArt)";
                break;
            case GripSurfaceKind.Concrete:
                texture = "hormigon"; keyword = "_SURFACE_CONCRETE"; surface = 1f;
                tiling = 4f; smoothness = 0.15f; macro = 0.1f;
                name = "grey (GripArt)";
                break;
            case GripSurfaceKind.Gravel:
                texture = "grava"; keyword = "_SURFACE_GRAVEL"; surface = 2f;
                tiling = 2.2f; smoothness = 0.08f; macro = 0.12f; bump = 1.2f; rut = 0.17f;
                name = "sand grava (GripArt)";
                break;
            case GripSurfaceKind.Grass:
                texture = "cesped"; keyword = "_SURFACE_GRASS"; surface = 3f;
                tiling = 6f; smoothness = 0.1f; macro = 0.22f;
                name = "grass (GripArt)";
                break;
        }

        material.name = name;
        material.SetTexture("_MainTex", Resources.Load<Texture2D>(TextureFolder + texture));
        material.SetTexture("_HeightTex", Resources.Load<Texture2D>(TextureFolder + "grava_altura"));
        material.SetTexture("_NoiseTex", Resources.Load<Texture2D>(TextureFolder + "ruido"));
        material.SetColor("_BaseColor", tint);
        material.SetFloat("_Tiling", tiling);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_MacroStrength", macro);
        material.SetFloat("_BumpStrength", bump);
        material.SetFloat("_RutDepth", rut);
        material.SetFloat("_Surface", surface);
        foreach (string other in new[] { "_SURFACE_ASPHALT", "_SURFACE_CONCRETE", "_SURFACE_GRAVEL", "_SURFACE_GRASS" })
        {
            material.DisableKeyword(other);
        }

        material.EnableKeyword(keyword);
        material.enableInstancing = true;
    }
}
