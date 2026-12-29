using UnityEditor;
using UnityEngine;

// Ajustes de importación de GripArt (Assets/GripArt): modelos sin cámaras, luces ni animaciones, materiales creados
// desde el FBX y, en URP, que los materiales "Emit" (faros, semáforos, focos) brillen de verdad; texturas del suelo
// que se repiten y se ven nítidas en ángulo rasante.
public sealed class GripArtImportSettings : AssetPostprocessor
{
    private const string Folder = "Assets/GripArt/";

    private bool IsGripArt => assetPath.Replace('\\', '/').StartsWith(Folder);

    private void OnPreprocessModel()
    {
        if (!IsGripArt)
        {
            return;
        }

        ModelImporter importer = (ModelImporter)assetImporter;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.addCollider = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        importer.useFileScale = true;
        importer.globalScale = 1f;
        // Los coches necesitan Read/Write: CarCollisionShield lee sus triángulos para la silueta de los choques entre coches.
        if (assetPath.Replace('\\', '/').StartsWith(Folder + "Coches/"))
        {
            importer.isReadable = true;
        }
    }

    // Texturas del suelo: que se repitan, con mipmaps y filtrado anisótropo (se ven en ángulo rasante desde el coche).
    // Las de altura y ruido son datos, no colores (sin sRGB).
    private void OnPreprocessTexture()
    {
        if (!IsGripArt)
        {
            return;
        }

        TextureImporter importer = (TextureImporter)assetImporter;
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.mipmapEnabled = true;
        importer.anisoLevel = 8;
        importer.filterMode = FilterMode.Trilinear;
        string file = System.IO.Path.GetFileNameWithoutExtension(assetPath).ToLowerInvariant();
        if (file.Contains("altura") || file.Contains("ruido"))
        {
            importer.sRGBTexture = false;
        }
    }

    private void OnPostprocessMaterial(Material material)
    {
        if (!IsGripArt || material == null)
        {
            return;
        }

        string name = material.name;
        bool glass = name.Contains("Glass");
        if (material.HasProperty("_Smoothness"))
        {
            material.SetFloat("_Smoothness", glass ? 0.85f : 0.25f);
        }

        if (glass && material.HasProperty("_Metallic"))
        {
            material.SetFloat("_Metallic", 0.2f);
        }

        bool emissive = name.Contains("Emit") || name.Contains("Headlight") || name.Contains("Taillight");
        if (emissive && material.HasProperty("_EmissionColor"))
        {
            Color baseColor = material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : Color.white;
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", baseColor * 2.5f);
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
    }
}
