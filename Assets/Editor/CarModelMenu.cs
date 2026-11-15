using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Pone un modelo de coche (por defecto raceCarGreen de Kenney) sobre el coche ya montado.
// Solo cambia lo que se ve: Rigidbody, WheelColliders, colisiones y ArcadeCarController no se tocan.
// Todo se puede deshacer con Ctrl+Z.
public static class CarModelMenu
{
    private const string ModelName = "ModeloCoche";
    private const string DefaultModelPath = "Assets/Assets/kenney_racing-kit/Models/FBX format/raceCarGreen.fbx";

    [MenuItem("Grip/Poner modelo de coche")]
    private static void PutCarModel()
    {
        ArcadeCarController car = GetTargetCar();
        if (car == null)
        {
            EditorUtility.DisplayDialog("Modelo de coche", "Selecciona el coche en la jerarquía (o deja la escena con el coche del jugador).", "OK");
            return;
        }

        GameObject modelAsset = GetSelectedModelAsset() ?? AssetDatabase.LoadAssetAtPath<GameObject>(DefaultModelPath);
        if (modelAsset == null)
        {
            EditorUtility.DisplayDialog("Modelo de coche", "No se encontró el modelo. Selecciona el FBX en la ventana Project junto con el coche.", "OK");
            return;
        }

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Poner modelo de coche");

        Transform oldModel = car.transform.Find(ModelName);
        if (oldModel != null)
        {
            Undo.DestroyObjectImmediate(oldModel.gameObject);
        }

        GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, car.transform);
        Undo.RegisterCreatedObjectUndo(model, "Poner modelo de coche");
        PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        model.name = ModelName;
        model.transform.localPosition = Vector3.zero;

        List<Transform> frontWheels = FindParts(model.transform, "wheelfront");
        List<Transform> backWheels = FindParts(model.transform, "wheelback");
        if (frontWheels.Count == 0 || backWheels.Count == 0)
        {
            Debug.LogWarning("El modelo no tiene piezas llamadas wheelFront*/wheelBack*: se coloca la carrocería pero las ruedas no girarán.", model);
        }

        // 1. Girarlo para que su morro mire hacia el morro del coche.
        Vector3 carForward = GetCarForward(car, out string forwardSource);
        if (frontWheels.Count > 0 && backWheels.Count > 0)
        {
            Vector3 modelForward = Vector3.ProjectOnPlane(Center(frontWheels) - Center(backWheels), car.transform.up);
            if (modelForward.sqrMagnitude > 0.0001f)
            {
                model.transform.rotation = Quaternion.FromToRotation(modelForward.normalized, carForward) * model.transform.rotation;
            }
        }

        // 2. Escalarlo al largo de la caja de colisión del coche.
        BoxCollider body = car.GetComponent<BoxCollider>();
        float targetLength = body != null
            ? Mathf.Max(body.size.x * car.transform.lossyScale.x, body.size.z * car.transform.lossyScale.z)
            : 2f;
        Bounds modelBounds = RendererBounds(model.transform);
        float modelLength = Mathf.Abs(Vector3.Dot(modelBounds.size, AbsoluteVector(carForward)));
        if (modelLength > 0.001f)
        {
            model.transform.localScale *= targetLength / modelLength;
        }

        // 3. Centrarlo sobre la caja y apoyar las ruedas en el suelo de las WheelColliders.
        modelBounds = RendererBounds(model.transform);
        Vector3 bodyCenter = body != null ? car.transform.TransformPoint(body.center) : car.transform.position;
        Vector3 offset = bodyCenter - modelBounds.center;
        offset = Vector3.ProjectOnPlane(offset, car.transform.up);
        model.transform.position += offset;

        if (TryGetGroundHeight(car, out float groundY))
        {
            List<Transform> wheels = new List<Transform>(frontWheels);
            wheels.AddRange(backWheels);
            float lowest = wheels.Count > 0 ? RendererBounds(wheels).min.y : RendererBounds(model.transform).min.y;
            model.transform.position += Vector3.up * (groundY - lowest);
        }

        // 4. Que las ruedas del modelo giren y se orienten con sus WheelColliders.
        Vector3 modelLocalForward = model.transform.InverseTransformDirection(carForward);
        int synced = 0;
        synced += SetUpWheels(car, model.transform, frontWheels, modelLocalForward, true);
        synced += SetUpWheels(car, model.transform, backWheels, modelLocalForward, false);

        // 5. Ocultar (no borrar) el cubo y las ruedas cúbicas de antes.
        int hidden = HideOldVisuals(car, model.transform);

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(car.gameObject.scene);
        // Se deja seleccionado el coche: si se arrastra, se mueve entero (física, cámara y modelo).
        Selection.activeGameObject = car.gameObject;

        if (body != null && Mathf.Abs(Vector3.Dot(car.transform.InverseTransformDirection(carForward), Vector3.right)) < 0.5f
            && body.size.x > body.size.z * 1.3f)
        {
            Debug.LogWarning("El morro elegido apunta a lo ancho de la caja de colisión del coche. Si el modelo queda raro, usa Grip > Girar modelo de coche 90°.", model);
        }

        Debug.Log($"Modelo '{modelAsset.name}' puesto en '{car.name}' (morro según {forwardSource}). "
            + $"{synced} ruedas sincronizadas, {hidden} piezas antiguas ocultas. "
            + "Si mira hacia atrás usa Grip > Girar modelo de coche 180°. Ctrl+Z lo deshace todo.", model);
    }

    // Coloca cada WheelCollider en la rueda del modelo que tiene más cerca, con su radio, y ajusta la caja de colisión
    // a la carrocería. No cambia rotaciones ni qué ruedas giran, traccionan o frenan.
    [MenuItem("Grip/Ajustar WheelColliders al modelo")]
    private static void FitWheelCollidersToModel()
    {
        ArcadeCarController car = GetTargetCar();
        Transform model = car != null ? car.transform.Find(ModelName) : null;
        VisualWheelSync[] modelWheels = model != null ? model.GetComponentsInChildren<VisualWheelSync>(true) : new VisualWheelSync[0];
        if (car == null || model == null || modelWheels.Length == 0)
        {
            EditorUtility.DisplayDialog("Ajustar WheelColliders", "Primero pon el modelo con Grip > Poner modelo de coche.", "OK");
            return;
        }

        List<WheelCollider> colliders = new List<WheelCollider>();
        foreach (WheelCollider wheelCollider in car.GetComponentsInChildren<WheelCollider>(true))
        {
            if (!wheelCollider.transform.IsChildOf(model))
            {
                colliders.Add(wheelCollider);
            }
        }

        // Emparejar por cercanía (en planta): cada WheelCollider con la rueda del modelo más próxima.
        List<(float distance, WheelCollider collider, VisualWheelSync wheel)> pairs = new List<(float, WheelCollider, VisualWheelSync)>();
        foreach (WheelCollider wheelCollider in colliders)
        {
            Vector3 colliderLocal = car.transform.InverseTransformPoint(wheelCollider.transform.position);
            foreach (VisualWheelSync wheel in modelWheels)
            {
                Vector3 wheelLocal = car.transform.InverseTransformPoint(RendererBounds(wheel.transform).center);
                float distance = new Vector2(colliderLocal.x - wheelLocal.x, colliderLocal.z - wheelLocal.z).magnitude;
                pairs.Add((distance, wheelCollider, wheel));
            }
        }

        pairs.Sort((a, b) => a.distance.CompareTo(b.distance));

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Ajustar WheelColliders al modelo");

        HashSet<WheelCollider> usedColliders = new HashSet<WheelCollider>();
        HashSet<VisualWheelSync> usedWheels = new HashSet<VisualWheelSync>();
        List<string> report = new List<string>();
        float groundSum = 0f;
        foreach ((float distance, WheelCollider wheelCollider, VisualWheelSync wheel) in pairs)
        {
            if (usedColliders.Contains(wheelCollider) || usedWheels.Contains(wheel))
            {
                continue;
            }

            usedColliders.Add(wheelCollider);
            usedWheels.Add(wheel);

            Bounds wheelBounds = RendererBounds(wheel.transform);
            float radius = wheelBounds.extents.y;
            // El WheelCollider es el punto de anclaje de la suspensión: la rueda cuelga por debajo en reposo.
            float hang = wheelCollider.suspensionDistance * (1f - wheelCollider.suspensionSpring.targetPosition);

            Undo.RecordObject(wheelCollider.transform, "Ajustar WheelColliders al modelo");
            Undo.RecordObject(wheelCollider, "Ajustar WheelColliders al modelo");
            wheelCollider.transform.position = wheelBounds.center + car.transform.up * hang;
            wheelCollider.center = Vector3.zero;
            wheelCollider.radius = radius;

            Undo.RecordObject(wheel, "Ajustar WheelColliders al modelo");
            wheel.SetWheelCollider(wheelCollider);

            groundSum += car.transform.InverseTransformPoint(wheelBounds.center).y - radius;
            report.Add($"{wheelCollider.name} → {wheel.name.Replace("Pivote_", "")} (movida {distance:F2} m, radio {radius:F2} m)");
        }

        // Caja de colisión ajustada a la carrocería, sin bajar de donde apoyan las ruedas.
        BoxCollider body = car.GetComponent<BoxCollider>();
        if (body != null && usedWheels.Count > 0 && TryGetLocalBodyBounds(car.transform, model, out Vector3 min, out Vector3 max))
        {
            float groundLocalY = groundSum / usedWheels.Count;
            min.y = Mathf.Max(min.y, groundLocalY + 0.08f);
            if (max.y - min.y > 0.05f)
            {
                Undo.RecordObject(body, "Ajustar WheelColliders al modelo");
                body.center = (min + max) * 0.5f;
                body.size = max - min;
                report.Add($"Caja de colisión: tamaño {body.size}, centro {body.center}");
            }
        }

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(car.gameObject.scene);
        Debug.Log($"WheelColliders ajustadas al modelo de '{car.name}' (Ctrl+Z lo deshace):\n" + string.Join("\n", report), car);
    }

    // Caja de la carrocería (todo el modelo menos las ruedas) en el espacio del coche, a partir de las mallas.
    private static bool TryGetLocalBodyBounds(Transform car, Transform model, out Vector3 min, out Vector3 max)
    {
        min = Vector3.one * float.MaxValue;
        max = Vector3.one * float.MinValue;
        bool any = false;
        foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || filter.GetComponentInParent<VisualWheelSync>() != null)
            {
                continue;
            }

            Bounds meshBounds = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = meshBounds.center + Vector3.Scale(meshBounds.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 local = car.InverseTransformPoint(filter.transform.TransformPoint(corner));
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
                any = true;
            }
        }

        return any;
    }

    [MenuItem("Grip/Girar modelo de coche 180°")]
    private static void RotateModel180() => RotateModel(180f);

    [MenuItem("Grip/Girar modelo de coche 90°")]
    private static void RotateModel90() => RotateModel(90f);

    private static void RotateModel(float degrees)
    {
        ArcadeCarController car = GetTargetCar();
        Transform model = car != null ? car.transform.Find(ModelName) : null;
        if (model == null)
        {
            EditorUtility.DisplayDialog("Modelo de coche", "Primero usa Grip > Poner modelo de coche.", "OK");
            return;
        }

        Undo.RecordObject(model, "Girar modelo de coche");
        model.RotateAround(RendererBounds(model).center, car.transform.up, degrees);
        EditorSceneManager.MarkSceneDirty(car.gameObject.scene);
    }

    private static int SetUpWheels(ArcadeCarController car, Transform model, List<Transform> wheels, Vector3 modelLocalForward, bool front)
    {
        int count = 0;
        foreach (Transform wheel in wheels)
        {
            bool left = wheel.name.ToLowerInvariant().Contains("left");
            WheelCollider wheelCollider = FindWheelCollider(car, front, left);
            if (wheelCollider == null)
            {
                Debug.LogWarning($"No se encontró la WheelCollider para '{wheel.name}' (se busca por nombre: Del/Tras + I/D). Esa rueda no girará.", wheel);
                continue;
            }

            // Un pivote en el centro de la rueda para que gire sobre sí misma y no alrededor del coche.
            GameObject pivot = new GameObject("Pivote_" + wheel.name);
            Undo.RegisterCreatedObjectUndo(pivot, "Poner modelo de coche");
            pivot.transform.SetParent(wheel.parent, false);
            pivot.transform.position = RendererBounds(wheel).center;
            pivot.transform.rotation = wheel.parent.rotation;
            Undo.SetTransformParent(wheel, pivot.transform, "Poner modelo de coche");

            VisualWheelSync sync = Undo.AddComponent<VisualWheelSync>(pivot);
            sync.Configure(wheelCollider, model, modelLocalForward, front);
            count++;
        }

        return count;
    }

    private static WheelCollider FindWheelCollider(ArcadeCarController car, bool front, bool left)
    {
        string axle = front ? "del" : "tras";
        string side = left ? "i" : "d";
        foreach (WheelCollider wheelCollider in car.GetComponentsInChildren<WheelCollider>(true))
        {
            string name = wheelCollider.name.ToLowerInvariant();
            int index = name.LastIndexOf(axle);
            if (index >= 0 && name.Length > index + axle.Length && name.Substring(index + axle.Length, 1) == side)
            {
                return wheelCollider;
            }
        }

        return null;
    }

    private static int HideOldVisuals(ArcadeCarController car, Transform model)
    {
        HashSet<Renderer> toHide = new HashSet<Renderer>();
        Transform chassis = car.transform.Find("ChasisVisual");
        if (chassis != null)
        {
            toHide.UnionWith(chassis.GetComponentsInChildren<Renderer>());
        }

        SerializedProperty wheels = new SerializedObject(car).FindProperty("wheels");
        for (int i = 0; wheels != null && i < wheels.arraySize; i++)
        {
            Transform visual = wheels.GetArrayElementAtIndex(i).FindPropertyRelative("visual").objectReferenceValue as Transform;
            if (visual != null && !visual.IsChildOf(model))
            {
                Renderer renderer = visual.GetComponent<Renderer>();
                if (renderer != null)
                {
                    toHide.Add(renderer);
                }
            }
        }

        foreach (Renderer renderer in toHide)
        {
            Undo.RecordObject(renderer, "Poner modelo de coche");
            renderer.enabled = false;
        }

        return toHide.Count;
    }

    // El morro: el eje fijado en la cámara (Car Forward Axis) si no está en Auto; si no, el del ArcadeCarController.
    private static Vector3 GetCarForward(ArcadeCarController car, out string source)
    {
        CarFollowCamera camera = Object.FindAnyObjectByType<CarFollowCamera>();
        if (camera != null)
        {
            SerializedProperty axis = new SerializedObject(camera).FindProperty("carForwardAxis");
            if (axis != null && axis.enumValueIndex > 0)
            {
                Vector3[] axes = { Vector3.forward, Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
                source = "Car Forward Axis de la cámara";
                return car.transform.TransformDirection(axes[axis.enumValueIndex]);
            }
        }

        source = "ArcadeCarController";
        Vector3 forward = Vector3.ProjectOnPlane(car.WorldForward, car.transform.up);
        return forward.sqrMagnitude > 0.0001f ? forward.normalized : car.transform.forward;
    }

    private static bool TryGetGroundHeight(ArcadeCarController car, out float groundY)
    {
        float sum = 0f;
        int count = 0;
        foreach (WheelCollider wheelCollider in car.GetComponentsInChildren<WheelCollider>(true))
        {
            Transform t = wheelCollider.transform;
            Vector3 center = t.TransformPoint(wheelCollider.center);
            float drop = wheelCollider.suspensionDistance * (1f - wheelCollider.suspensionSpring.targetPosition) + wheelCollider.radius;
            sum += (center - t.up * drop).y;
            count++;
        }

        groundY = count > 0 ? sum / count : 0f;
        return count > 0;
    }

    private static ArcadeCarController GetTargetCar()
    {
        if (Selection.activeGameObject != null)
        {
            ArcadeCarController selected = Selection.activeGameObject.GetComponentInParent<ArcadeCarController>();
            if (selected != null)
            {
                return selected;
            }
        }

        foreach (ArcadeCarController car in Object.FindObjectsByType<ArcadeCarController>())
        {
            if (car.GetComponentInParent<ArcadeWaypointAI>() == null)
            {
                return car;
            }
        }

        return null;
    }

    private static GameObject GetSelectedModelAsset()
    {
        foreach (Object selected in Selection.objects)
        {
            if (selected is GameObject go && AssetDatabase.Contains(go)
                && PrefabUtility.GetPrefabAssetType(go) == PrefabAssetType.Model)
            {
                return go;
            }
        }

        return null;
    }

    private static List<Transform> FindParts(Transform root, string prefix)
    {
        List<Transform> parts = new List<Transform>();
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name.ToLowerInvariant().StartsWith(prefix) && child.GetComponentInChildren<Renderer>() != null
                && (child.parent == null || !child.parent.name.ToLowerInvariant().StartsWith(prefix)))
            {
                parts.Add(child);
            }
        }

        return parts;
    }

    private static Vector3 Center(List<Transform> parts) => RendererBounds(parts).center;

    private static Bounds RendererBounds(Transform root)
    {
        return RendererBounds(new List<Transform> { root });
    }

    private static Bounds RendererBounds(List<Transform> roots)
    {
        bool any = false;
        Bounds bounds = new Bounds();
        foreach (Transform root in roots)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!any)
                {
                    bounds = renderer.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }
        }

        return any ? bounds : new Bounds(roots.Count > 0 ? roots[0].position : Vector3.zero, Vector3.zero);
    }

    private static Vector3 AbsoluteVector(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
}
