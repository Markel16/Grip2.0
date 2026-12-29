using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cambia el modelo que se ve de los coches (ModeloCoche) por los GripCar de GripArt: el jugador en verde y la IA de la
// escena en rojo (RaceGrid pinta cada rival de un color al empezar la carrera).
// Solo cambia lo que se ve: mallas, materiales y la posición de las piezas dentro de ModeloCoche. El Rigidbody, las
// WheelColliders, las cajas de colisión y ArcadeCarController no se tocan, y las ruedas siguen con su VisualWheelSync.
// El modelo nuevo se escala al mismo largo que el anterior (así la silueta de los choques entre coches casi no cambia),
// se centra donde estaba y sus ruedas se apoyan a la misma altura. Se puede deshacer con Ctrl+Z.
public static class GripCarSwap
{
    private const string ModelName = "ModeloCoche";
    private const string CarFolder = "Assets/GripArt/Coches/";
    private const string PlayerColor = "Verde";
    private const string AIColor = "Rojo";

    private static readonly string[] CircuitScenes =
    {
        "Assets/Scenes/CIrcuito1.unity", "Assets/Scenes/Circuito2.unity", "Assets/Scenes/Circuito3.unity", "Assets/Scenes/Circuito4.unity"
    };

    [MenuItem("Grip/Coches/Poner coches GripArt en esta escena")]
    private static void SwapOpenScene()
    {
        StringBuilder log = new StringBuilder();
        int swapped = SwapAllCars(log, true);
        Debug.Log($"GripCarSwap: {swapped} coches cambiados.\n{log}");
        if (swapped > 0)
        {
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }
    }

    [MenuItem("Grip/Coches/Poner coches GripArt en los 4 circuitos")]
    private static void SwapAllCircuitsMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        Debug.Log(SwapCircuits(CircuitScenes));
    }

    // Abre cada escena, cambia los coches y la guarda. Devuelve un informe.
    public static string SwapCircuits(string[] scenePaths)
    {
        StringBuilder log = new StringBuilder();
        foreach (string path in scenePaths)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            log.AppendLine($"== {path}");
            int swapped = SwapAllCars(log, false);
            if (swapped > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }

            log.AppendLine($"   {swapped} coches cambiados");
        }

        return log.ToString();
    }

    private static int SwapAllCars(StringBuilder log, bool undo)
    {
        int swapped = 0;
        foreach (ArcadeCarController car in Object.FindObjectsByType<ArcadeCarController>())
        {
            bool isAI = car.GetComponent<ArcadeWaypointAI>() != null;
            string path = CarFolder + "GripCar_" + (isAI ? AIColor : PlayerColor) + ".fbx";
            GameObject gripCar = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (gripCar == null)
            {
                log.AppendLine($"   {car.name}: no se encontró {path}");
                continue;
            }

            if (Swap(car, gripCar, log, undo))
            {
                swapped++;
            }
        }

        return swapped;
    }

    private static bool Swap(ArcadeCarController car, GameObject gripCar, StringBuilder log, bool undo)
    {
        Transform model = car.transform.Find(ModelName);
        if (model == null)
        {
            log.AppendLine($"   {car.name}: no tiene {ModelName}, no se toca");
            return false;
        }

        Transform newBody = gripCar.transform.Find("body");
        VisualWheelSync[] oldWheels = model.GetComponentsInChildren<VisualWheelSync>(true);
        Transform oldBody = model.Find("body");
        if (newBody == null || oldBody == null || oldWheels.Length == 0)
        {
            log.AppendLine($"   {car.name}: falta body o ruedas en el modelo viejo o en {gripCar.name}, no se toca");
            return false;
        }

        // 1. Medidas del modelo de ahora (en su espacio local) y del nuevo (en el del FBX).
        Bounds oldBounds = LocalBounds(model, model);
        float oldWheelBottom = 0f;
        foreach (VisualWheelSync wheel in oldWheels)
        {
            oldWheelBottom += LocalBounds(wheel.transform, model).min.y;
        }

        oldWheelBottom /= oldWheels.Length;

        Bounds newBounds = LocalBounds(gripCar.transform, gripCar.transform);
        List<Transform> newWheels = new List<Transform>();
        float newWheelBottom = 0f;
        foreach (Transform part in gripCar.transform)
        {
            if (part.name.StartsWith("wheel"))
            {
                newWheels.Add(part);
                newWheelBottom += LocalBounds(part, gripCar.transform).min.y;
            }
        }

        if (newWheels.Count == 0)
        {
            log.AppendLine($"   {car.name}: {gripCar.name} no tiene ruedas wheel*, no se toca");
            return false;
        }

        newWheelBottom /= newWheels.Count;

        // 2. Escala para el mismo largo (el morro va por el eje Z del modelo en los dos) y posición para que el centro
        //    quede donde estaba y las ruedas apoyen a la misma altura.
        float oldLength = oldBounds.size.z * model.localScale.z;
        float scale = oldLength / Mathf.Max(0.001f, newBounds.size.z);
        Vector3 oldAnchor = model.localPosition + model.localRotation * Vector3.Scale(model.localScale,
            new Vector3(oldBounds.center.x, oldWheelBottom, oldBounds.center.z));
        Vector3 newAnchor = new Vector3(newBounds.center.x, newWheelBottom, newBounds.center.z) * scale;

        if (undo)
        {
            Undo.RegisterFullObjectHierarchyUndo(model.gameObject, "Poner coches GripArt");
        }

        model.localScale = Vector3.one * scale;
        model.localPosition = oldAnchor - model.localRotation * newAnchor;

        // 3. Carrocería.
        CopyPart(newBody, gripCar.transform, oldBody);

        // 4. Ruedas: el pivote (con su VisualWheelSync) en el centro de la rueda nueva y la malla dentro.
        int wheelsDone = 0;
        foreach (Transform newWheel in newWheels)
        {
            Transform pivot = model.Find("Pivote_" + newWheel.name);
            Transform oldWheel = pivot != null ? pivot.Find(newWheel.name) : null;
            if (oldWheel == null)
            {
                log.AppendLine($"   {car.name}: no hay Pivote_{newWheel.name}/{newWheel.name}; esa rueda se queda como estaba");
                continue;
            }

            Bounds wheelBounds = LocalBounds(newWheel, gripCar.transform);
            pivot.localPosition = wheelBounds.center;
            pivot.localRotation = Quaternion.identity;
            pivot.localScale = Vector3.one;
            CopyPart(newWheel, gripCar.transform, oldWheel);
            oldWheel.localPosition -= wheelBounds.center;
            wheelsDone++;
        }

        // 5. Piezas del FBX que no existían en el modelo de antes: se añaden como copias.
        foreach (Transform part in gripCar.transform)
        {
            if (part == newBody || newWheels.Contains(part) || model.Find(part.name) != null)
            {
                continue;
            }

            GameObject extra = new GameObject(part.name);
            extra.transform.SetParent(model, false);
            extra.AddComponent<MeshFilter>();
            extra.AddComponent<MeshRenderer>();
            CopyPart(part, gripCar.transform, extra.transform);
            if (undo)
            {
                Undo.RegisterCreatedObjectUndo(extra, "Poner coches GripArt");
            }

            log.AppendLine($"   {car.name}: pieza nueva {part.name}");
        }

        log.AppendLine($"   {car.name}: {gripCar.name}, escala {scale:F4}, {wheelsDone}/{newWheels.Count} ruedas, "
            + $"largo {oldLength:F2} m, pos {model.localPosition:F3}");
        return true;
    }

    // Copia malla, materiales y colocación (respecto a la raíz del FBX) de una pieza del FBX a la del coche.
    private static void CopyPart(Transform source, Transform sourceRoot, Transform target)
    {
        Matrix4x4 relative = sourceRoot.worldToLocalMatrix * source.localToWorldMatrix;
        target.localPosition = relative.GetColumn(3);
        target.localRotation = relative.rotation;
        target.localScale = relative.lossyScale;

        MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
        MeshRenderer sourceRenderer = source.GetComponent<MeshRenderer>();
        MeshFilter targetFilter = target.GetComponent<MeshFilter>();
        MeshRenderer targetRenderer = target.GetComponent<MeshRenderer>();
        if (sourceFilter != null && targetFilter != null)
        {
            targetFilter.sharedMesh = sourceFilter.sharedMesh;
        }

        if (sourceRenderer != null && targetRenderer != null)
        {
            targetRenderer.sharedMaterials = sourceRenderer.sharedMaterials;
        }
    }

    // Caja de las mallas de 'root' (y sus hijos) en el espacio local de 'space'.
    private static Bounds LocalBounds(Transform root, Transform space)
    {
        bool any = false;
        Bounds result = new Bounds();
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null)
            {
                continue;
            }

            Matrix4x4 toSpace = space.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Bounds mesh = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mesh.center + Vector3.Scale(mesh.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 point = toSpace.MultiplyPoint3x4(corner);
                if (!any)
                {
                    result = new Bounds(point, Vector3.zero);
                    any = true;
                }
                else
                {
                    result.Encapsulate(point);
                }
            }
        }

        return result;
    }
}
