using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Cambia la decoración de Kenney (gradas, árboles, boxes, vallas, banderas...) por los modelos de GripArt
// (Assets/GripArt/Entorno), que tienen el mismo nombre, tamaño y orientación. El asfalto, los pianos y las trazadas
// no se tocan. Cada pieza nueva va en la misma posición, rotación, escala, padre, capa y flags estáticos que la
// antigua; si la antigua tenía colisión, la nueva tiene MeshCollider. Los árboles eligen variante y giro al azar
// (siempre el mismo para el mismo sitio). Antes de cambiar nada se guarda una copia de la escena en
// Assets/Scenes/CopiasAntesDeGripArt. Todo se puede deshacer con Ctrl+Z.
public static class GripArtReplacer
{
    private const string ReplacementFolder = "Assets/GripArt/Entorno";
    private const string KenneyFolderKey = "kenney_racing-kit";
    private const string BackupFolder = "Assets/Scenes/CopiasAntesDeGripArt";

    [MenuItem("Grip/Arte/Cambiar decoración de Kenney por GripArt (escena abierta)")]
    private static void ReplaceInOpenScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        Result result = ReplaceInScene(scene, true);
        EditorUtility.DisplayDialog("GripArt", result.Summary(scene.name), "OK");
    }

    [MenuItem("Grip/Arte/Cambiar decoración en todos los circuitos")]
    private static void ReplaceInAllCircuits()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        string[] guids = AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Scenes" });
        List<string> paths = new List<string>();
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.StartsWith(BackupFolder))
            {
                continue;
            }

            if (Path.GetFileNameWithoutExtension(path).ToLowerInvariant().StartsWith("circuito"))
            {
                paths.Add(path);
            }
        }

        if (paths.Count == 0)
        {
            EditorUtility.DisplayDialog("GripArt", "No hay escenas que empiecen por 'Circuito' en Assets/Scenes.", "OK");
            return;
        }

        if (!EditorUtility.DisplayDialog("GripArt",
                "Se va a cambiar la decoración de " + paths.Count + " escenas:\n" + string.Join("\n", paths)
                + "\n\nAntes se guarda una copia de cada una en " + BackupFolder + ".", "Cambiar", "Cancelar"))
        {
            return;
        }

        string previous = SceneManager.GetActiveScene().path;
        List<string> lines = new List<string>();
        try
        {
            for (int i = 0; i < paths.Count; i++)
            {
                EditorUtility.DisplayProgressBar("GripArt", paths[i], (float)i / paths.Count);
                Scene scene = EditorSceneManager.OpenScene(paths[i], OpenSceneMode.Single);
                Result result = ReplaceInScene(scene, false);
                EditorSceneManager.SaveScene(scene);
                lines.Add(result.Summary(scene.name));
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        if (!string.IsNullOrEmpty(previous))
        {
            EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        EditorUtility.DisplayDialog("GripArt", string.Join("\n\n", lines), "OK");
    }

    // Vuelve a importar todos los FBX de GripArt (por ejemplo, para aplicar los ajustes de GripArtImportSettings
    // a modelos que se importaron antes de que existiera).
    [MenuItem("Grip/Arte/Reimportar modelos GripArt")]
    private static void ReimportModels()
    {
        int count = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:GameObject", new[] { "Assets/GripArt" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase))
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                count++;
            }
        }

        Debug.Log($"[GripArt] {count} modelos reimportados.");
    }

    private sealed class Result
    {
        public int Replaced;
        public int SkippedInsidePrefab;
        public int ScaleFixed;
        public readonly SortedDictionary<string, int> PerModel = new SortedDictionary<string, int>();
        public readonly SortedSet<string> NoReplacement = new SortedSet<string>();
        public string BackupPath;

        public string Summary(string sceneName)
        {
            string text = $"{sceneName}: {Replaced} piezas cambiadas.";
            if (PerModel.Count > 0)
            {
                List<string> parts = new List<string>();
                foreach (KeyValuePair<string, int> pair in PerModel)
                {
                    parts.Add($"{pair.Key} x{pair.Value}");
                }

                text += "\n" + string.Join(", ", parts);
            }

            if (NoReplacement.Count > 0)
            {
                text += "\nSin modelo nuevo (se quedan como estaban): " + string.Join(", ", NoReplacement);
            }

            if (SkippedInsidePrefab > 0)
            {
                text += $"\n{SkippedInsidePrefab} piezas dentro de otros prefabs no se han tocado.";
            }

            if (ScaleFixed > 0)
            {
                text += $"\n{ScaleFixed} piezas reescaladas para igualar el tamaño de la original (mira la consola).";
            }

            if (!string.IsNullOrEmpty(BackupPath))
            {
                text += "\nCopia de seguridad: " + BackupPath;
            }

            return text;
        }
    }

    private static Result ReplaceInScene(Scene scene, bool undoable)
    {
        Result result = new Result();
        Dictionary<string, List<GameObject>> replacements = LoadReplacements();
        if (replacements.Count == 0)
        {
            Debug.LogError("No hay modelos en " + ReplacementFolder + ".");
            return result;
        }

        result.BackupPath = BackupScene(scene);

        // 1. Buscar las piezas de Kenney (instancias del FBX, aunque estén desempaquetadas).
        List<(GameObject target, string model)> targets = new List<(GameObject, string)>();
        HashSet<GameObject> seen = new HashSet<GameObject>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                string meshPath = AssetDatabase.GetAssetPath(mesh);
                if (string.IsNullOrEmpty(meshPath) || !meshPath.Contains(KenneyFolderKey))
                {
                    continue;
                }

                string model = Path.GetFileNameWithoutExtension(meshPath);
                if (model.StartsWith("road") || model.StartsWith("raceCar"))
                {
                    continue;
                }

                if (!replacements.ContainsKey(model))
                {
                    result.NoReplacement.Add(model);
                    continue;
                }

                GameObject target = filter.gameObject;
                GameObject instanceRoot = PrefabUtility.GetNearestPrefabInstanceRoot(target);
                if (instanceRoot != null)
                {
                    GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot);
                    if (source != null && AssetDatabase.GetAssetPath(source) == meshPath)
                    {
                        target = instanceRoot;
                        Transform parent = target.transform.parent;
                        if (parent != null && PrefabUtility.GetNearestPrefabInstanceRoot(parent.gameObject) != null)
                        {
                            result.SkippedInsidePrefab++;
                            continue;
                        }
                    }
                    else
                    {
                        // La pieza de Kenney está dentro de un prefab propio: no se puede cambiar sin desempaquetarlo.
                        result.SkippedInsidePrefab++;
                        continue;
                    }
                }

                if (seen.Add(target))
                {
                    targets.Add((target, model));
                }
            }
        }

        if (undoable)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Cambiar decoración por GripArt");
        }

        int undoGroup = Undo.GetCurrentGroup();

        // 2. Cambiar cada una.
        foreach ((GameObject target, string model) item in targets)
        {
            GameObject target = item.target;
            string model = item.model;
            if (target == null)
            {
                continue;
            }

            List<GameObject> variants = replacements[model];
            Transform old = target.transform;
            int hash = PositionHash(old.position);
            GameObject prefab = variants[Mathf.Abs(hash) % variants.Count];
            bool isTree = model.StartsWith("tree");

            GameObject replacement = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            if (undoable)
            {
                Undo.RegisterCreatedObjectUndo(replacement, "Cambiar decoración por GripArt");
            }

            Transform fresh = replacement.transform;
            fresh.SetParent(old.parent, false);
            fresh.localPosition = old.localPosition;
            fresh.localRotation = old.localRotation;
            fresh.localScale = old.localScale;

            // Mismo tamaño que la original (por si las unidades del FBX no coinciden).
            if (FixScale(target, replacement, model))
            {
                result.ScaleFixed++;
            }

            // Mismo sitio que la original: en los FBX de Kenney la malla va en un nodo hijo desplazado (-3.5, -0.1, 6.5)
            // respecto a la raíz; en los de GripArt está en el origen. Copiar solo el Transform dejaría cada pieza ~7 m
            // fuera de su sitio (muros y gradas encima de la pista), así que se mueve la nueva hasta que su malla quede
            // exactamente donde estaba la antigua.
            MeshFilter oldMesh = target.GetComponentInChildren<MeshFilter>(true);
            MeshFilter newMesh = replacement.GetComponentInChildren<MeshFilter>(true);
            if (oldMesh != null && newMesh != null)
            {
                fresh.position += oldMesh.transform.position - newMesh.transform.position;
            }

            if (isTree)
            {
                // Variedad: giro y tamaño distintos en cada árbol (siempre los mismos para el mismo sitio).
                float yaw = (Mathf.Abs(hash / 7) % 360);
                float scale = 0.85f + (Mathf.Abs(hash / 3) % 31) / 100f;
                fresh.localRotation = old.localRotation * Quaternion.Euler(0f, yaw, 0f);
                fresh.localScale *= scale;
            }

            fresh.SetSiblingIndex(old.GetSiblingIndex());
            replacement.name = old.name;
            replacement.tag = target.tag;
            SetLayerRecursively(replacement, target.layer);
            GameObjectUtility.SetStaticEditorFlags(replacement, GameObjectUtility.GetStaticEditorFlags(target));
            foreach (Transform child in replacement.GetComponentsInChildren<Transform>(true))
            {
                GameObjectUtility.SetStaticEditorFlags(child.gameObject, GameObjectUtility.GetStaticEditorFlags(target));
            }

            // Colisión: si la original la tenía, la nueva también.
            if (target.GetComponentInChildren<Collider>(true) != null)
            {
                foreach (MeshFilter filter in replacement.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (filter.sharedMesh != null && filter.GetComponent<Collider>() == null)
                    {
                        MeshCollider collider = undoable
                            ? Undo.AddComponent<MeshCollider>(filter.gameObject)
                            : filter.gameObject.AddComponent<MeshCollider>();
                        collider.sharedMesh = filter.sharedMesh;
                    }
                }
            }

            // Hijos añadidos a mano debajo de la pieza antigua (no son parte del FBX): se pasan a la nueva.
            List<Transform> extraChildren = new List<Transform>();
            foreach (Transform child in old)
            {
                if (!PrefabUtility.IsPartOfPrefabInstance(child.gameObject) || PrefabUtility.IsAddedGameObjectOverride(child.gameObject))
                {
                    extraChildren.Add(child);
                }
            }

            foreach (Transform child in extraChildren)
            {
                if (undoable)
                {
                    Undo.SetTransformParent(child, fresh, "Cambiar decoración por GripArt");
                }
                else
                {
                    child.SetParent(fresh, true);
                }
            }

            if (undoable)
            {
                Undo.DestroyObjectImmediate(target);
            }
            else
            {
                Object.DestroyImmediate(target);
            }

            result.Replaced++;
            result.PerModel.TryGetValue(model, out int count);
            result.PerModel[model] = count + 1;
        }

        if (undoable)
        {
            Undo.CollapseUndoOperations(undoGroup);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[GripArt] " + result.Summary(scene.name));
        return result;
    }

    // Modelos de GripArt agrupados por el nombre de la pieza de Kenney a la que sustituyen
    // (treeLarge, treeLarge__2 y treeLarge__3 son variantes de treeLarge).
    private static Dictionary<string, List<GameObject>> LoadReplacements()
    {
        Dictionary<string, List<GameObject>> map = new Dictionary<string, List<GameObject>>();
        if (!AssetDatabase.IsValidFolder(ReplacementFolder))
        {
            return map;
        }

        List<string> paths = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:GameObject", new[] { ReplacementFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase))
            {
                paths.Add(path);
            }
        }

        paths.Sort(System.StringComparer.Ordinal);
        foreach (string path in paths)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            int split = name.IndexOf("__", System.StringComparison.Ordinal);
            string key = split > 0 ? name.Substring(0, split) : name;
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null)
            {
                continue;
            }

            if (!map.TryGetValue(key, out List<GameObject> list))
            {
                list = new List<GameObject>();
                map[key] = list;
            }

            list.Add(asset);
        }

        return map;
    }

    private static string BackupScene(Scene scene)
    {
        if (string.IsNullOrEmpty(scene.path))
        {
            return null;
        }

        if (!AssetDatabase.IsValidFolder(BackupFolder))
        {
            AssetDatabase.CreateFolder("Assets/Scenes", "CopiasAntesDeGripArt");
        }

        string backup = BackupFolder + "/" + Path.GetFileNameWithoutExtension(scene.path) + "_antesGripArt.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(backup) != null)
        {
            // Ya hay una copia de antes del primer cambio: se conserva esa (la buena).
            return backup;
        }

        return AssetDatabase.CopyAsset(scene.path, backup) ? backup : null;
    }

    private static bool FixScale(GameObject original, GameObject replacement, string model)
    {
        if (!TryGetBounds(original, out Bounds before) || !TryGetBounds(replacement, out Bounds after))
        {
            return false;
        }

        float originalSize = Mathf.Max(before.size.x, before.size.y, before.size.z);
        float newSize = Mathf.Max(after.size.x, after.size.y, after.size.z);
        if (originalSize < 0.001f || newSize < 0.001f)
        {
            return false;
        }

        float ratio = originalSize / newSize;
        if (ratio > 0.7f && ratio < 1.4f)
        {
            return false;
        }

        replacement.transform.localScale *= ratio;
        Debug.LogWarning($"[GripArt] '{model}' tenía otro tamaño que el original (x{1f / ratio:F2}): se ha reescalado x{ratio:F2}. "
            + "Si pasa con todas las piezas, revisa la escala de importación de los FBX de GripArt.", replacement);
        return true;
    }

    private static bool TryGetBounds(GameObject root, out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!found)
            {
                bounds = renderer.bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return found;
    }

    private static int PositionHash(Vector3 position)
    {
        unchecked
        {
            int x = Mathf.RoundToInt(position.x * 10f);
            int y = Mathf.RoundToInt(position.y * 10f);
            int z = Mathf.RoundToInt(position.z * 10f);
            int hash = (x * 73856093) ^ (y * 19349663) ^ (z * 83492791);
            hash ^= hash >> 13;
            hash *= 0x5bd1e995;
            hash ^= hash >> 15;
            return hash == int.MinValue ? 0 : hash;
        }
    }

    private static void SetLayerRecursively(GameObject root, int layer)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            child.gameObject.layer = layer;
        }
    }
}
