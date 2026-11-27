using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

public static class RacingLineMenu
{
    [MenuItem("Grip/Generar trazada de la IA")]
    private static void GenerateRacingLine()
    {
        ArcadeCarController playerCar = FindPlayerCar();
        if (playerCar == null)
        {
            EditorUtility.DisplayDialog("Trazada de la IA", "No se encontró el coche del jugador (un ArcadeCarController sin ArcadeWaypointAI).", "OK");
            return;
        }

        RacingLine racingLine = FindGeneratedRacingLine();
        if (racingLine == null)
        {
            GameObject lineObject = new GameObject("RacingLine");
            Undo.RegisterCreatedObjectUndo(lineObject, "Crear trazada de la IA");
            racingLine = lineObject.AddComponent<RacingLine>();
        }

        // El sentido de carrera se toma del coche; si está de lado respecto a la pista, de la línea de meta.
        List<Vector3> directionHints = new List<Vector3> { playerCar.WorldForward };
        LapFinishTrigger finishLine = Object.FindAnyObjectByType<LapFinishTrigger>();
        if (finishLine != null)
        {
            directionHints.Add(finishLine.transform.forward);
        }

        Undo.RecordObject(racingLine, "Generar trazada de la IA");
        if (!racingLine.Generate(playerCar.transform.position, directionHints.ToArray(), out string error))
        {
            EditorUtility.DisplayDialog("Trazada de la IA", error, "OK");
            return;
        }

        FinishEdit(racingLine);
        Debug.Log($"Trazada de la IA generada: {racingLine.Count} puntos (~{racingLine.Count * racingLine.PointSpacing:F0} m de vuelta). "
            + "Si la IA debe ir en sentido contrario usa Grip > Invertir sentido de la trazada.", racingLine);
    }

    [MenuItem("Grip/Invertir sentido de la trazada")]
    private static void ReverseRacingLine()
    {
        RacingLine racingLine = FindGeneratedRacingLine();
        if (racingLine == null || racingLine.Count < 3)
        {
            EditorUtility.DisplayDialog("Trazada de la IA", "Primero genera la trazada con Grip > Generar trazada de la IA.", "OK");
            return;
        }

        Undo.RecordObject(racingLine, "Invertir sentido de la trazada");
        racingLine.Reverse();
        FinishEdit(racingLine);
    }

    // Convierte los splines seleccionados en trazadas de la IA. Si todavía no hay ninguna fiable, la primera lo será.
    [MenuItem("Grip/Trazadas de la IA (splines)/Convertir spline seleccionado en trazada")]
    private static void ConvertSelectedSplines()
    {
        bool anyReliable = false;
        foreach (SplineRacingLine existing in Object.FindObjectsByType<SplineRacingLine>())
        {
            anyReliable |= existing.IsReliable;
        }

        int converted = 0;
        foreach (GameObject selected in Selection.gameObjects)
        {
            if (selected.GetComponent<SplineContainer>() == null)
            {
                continue;
            }

            SplineRacingLine splineLine = selected.GetComponent<SplineRacingLine>();
            if (splineLine == null)
            {
                splineLine = Undo.AddComponent<SplineRacingLine>(selected);
            }

            if (!anyReliable)
            {
                SerializedObject serialized = new SerializedObject(splineLine);
                serialized.FindProperty("isReliable").boolValue = true;
                serialized.ApplyModifiedProperties();
                anyReliable = true;
            }

            if (splineLine.Rebuild())
            {
                EditorUtility.SetDirty(splineLine.Line);
                EditorUtility.SetDirty(splineLine);
                converted++;
            }
            else
            {
                Debug.LogWarning($"'{selected.name}': el spline necesita al menos 3 puntos y unos metros de recorrido.", selected);
            }
        }

        if (converted == 0)
        {
            EditorUtility.DisplayDialog("Trazadas de la IA",
                "Selecciona un spline dibujado sobre el circuito (GameObject > Spline > Draw Splines Tool...).", "OK");
            return;
        }

        EditorSceneManager.MarkAllScenesDirty();
        SceneView.RepaintAll();
    }

    private const string AutomaticLinesParentName = "Trazadas IA";

    // Recorre el circuito desde el coche del jugador y crea 3 trazadas como splines editables:
    // la fiable (de carreras), una interior más prudente y una abierta. Sustituye las que creó antes esta misma herramienta.
    [MenuItem("Grip/Trazadas de la IA (splines)/Crear 3 trazadas automáticamente")]
    private static void CreateAutomaticLinesFromMenu()
    {
        if (!CreateAutomaticLines(out string message))
        {
            EditorUtility.DisplayDialog("Trazadas de la IA", message, "OK");
            return;
        }

        Debug.Log(message);
    }

    public static bool CreateAutomaticLines(out string message)
    {
        ArcadeCarController playerCar = FindPlayerCar();
        if (playerCar == null)
        {
            message = "No se encontró el coche del jugador (un ArcadeCarController sin ArcadeWaypointAI).";
            return false;
        }

        List<Vector3> directionHints = new List<Vector3> { playerCar.WorldForward };
        LapFinishTrigger finishLine = Object.FindAnyObjectByType<LapFinishTrigger>();
        if (finishLine != null)
        {
            directionHints.Add(finishLine.transform.forward);
        }

        // Un RacingLine temporal solo para recorrer el asfalto; no se guarda en la escena.
        GameObject tracerObject = new GameObject("TrazadoTemporal") { hideFlags = HideFlags.HideAndDontSave };
        RacingLine tracer = tracerObject.AddComponent<RacingLine>();
        bool traced = tracer.TraceTrack(playerCar.transform.position, directionHints.ToArray(),
            out Vector3[] centers, out float[] halfWidths, out Vector3[] normals, out string error);

        // nombre, fiable, peso, alcance de la banda elástica (m), iteraciones, margen al borde (m)
        var specs = new (string name, bool reliable, float weight, float reach, int iterations, float margin)[]
        {
            ("Trazada Fiable", true, 1f, 9f, 600, 1.8f),
            ("Trazada Interior", false, 0.5f, 5f, 600, 2.2f),
            ("Trazada Abierta", false, 0.5f, 15f, 900, 1.6f),
        };

        Vector3[][] paths = new Vector3[specs.Length][];
        if (traced)
        {
            for (int i = 0; i < specs.Length; i++)
            {
                paths[i] = tracer.BuildOffsetLine(centers, normals, halfWidths, specs[i].reach, specs[i].iterations, specs[i].margin);
            }
        }

        Object.DestroyImmediate(tracerObject);
        if (!traced)
        {
            message = error;
            return false;
        }

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Crear 3 trazadas de la IA");

        GameObject previous = GameObject.Find(AutomaticLinesParentName);
        if (previous != null)
        {
            Undo.DestroyObjectImmediate(previous);
        }

        foreach (SplineRacingLine other in Object.FindObjectsByType<SplineRacingLine>())
        {
            if (other.IsReliable)
            {
                Debug.LogWarning($"Ya había una trazada fiable ('{other.name}'). Desmarca Is Reliable en una de las dos.", other);
            }
        }

        GameObject parent = new GameObject(AutomaticLinesParentName);
        Undo.RegisterCreatedObjectUndo(parent, "Crear 3 trazadas de la IA");

        List<string> report = new List<string>();
        for (int i = 0; i < specs.Length; i++)
        {
            SplineRacingLine line = CreateSplineLine(parent.transform, specs[i].name, paths[i], specs[i].reliable, specs[i].weight, out int knotCount);
            RacingLine data = line.Line;
            float length = data.Count * data.PointSpacing;
            report.Add($"{specs[i].name}: {length:F0} m, {knotCount} puntos de control, hasta {data.GetTopSpeedKph():F0} km/h");
        }

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(parent.scene);
        Selection.activeGameObject = parent;
        SceneView.RepaintAll();
        message = "Trazadas de la IA creadas (Ctrl+Z lo deshace):\n" + string.Join("\n", report);
        return true;
    }

    private static SplineRacingLine CreateSplineLine(Transform parent, string name, Vector3[] points, bool reliable, float weight, out int knotCount)
    {
        GameObject lineObject = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(lineObject, "Crear 3 trazadas de la IA");
        lineObject.transform.SetParent(parent, false);

        SplineContainer container = lineObject.AddComponent<SplineContainer>();
        Spline spline = container.Spline;
        spline.Clear();
        List<int> knots = PickKnots(points);
        foreach (int index in knots)
        {
            float3 local = lineObject.transform.InverseTransformPoint(points[index]);
            spline.Add(new BezierKnot(local), TangentMode.AutoSmooth);
        }

        spline.Closed = true;
        knotCount = knots.Count;

        // RequireComponent añade también el RacingLine.
        SplineRacingLine line = lineObject.AddComponent<SplineRacingLine>();
        SerializedObject settings = new SerializedObject(line);
        settings.FindProperty("isReliable").boolValue = reliable;
        settings.FindProperty("choiceWeight").floatValue = weight;
        settings.ApplyModifiedPropertiesWithoutUndo();

        // Velocidad en curva con margen: los neumáticos del coche no llegan a los 9 m/s² que se suponen por defecto.
        SerializedObject lineSettings = new SerializedObject(line.Line);
        lineSettings.FindProperty("maximumLateralAcceleration").floatValue = 7f;
        lineSettings.FindProperty("brakingDeceleration").floatValue = 7f;
        // Hueco que se deja hasta el borde al adelantar (el borde incluye las líneas grises de los lados).
        lineSettings.FindProperty("edgeMargin").floatValue = 1.8f;
        lineSettings.ApplyModifiedPropertiesWithoutUndo();

        line.Rebuild();
        EditorUtility.SetDirty(container);
        EditorUtility.SetDirty(line);
        EditorUtility.SetDirty(line.Line);
        return line;
    }

    // Puntos de control del spline: muchos en las curvas y en las rampas, pocos en las rectas.
    private static List<int> PickKnots(Vector3[] points)
    {
        List<int> knots = new List<int> { 0 };
        float distance = 0f;
        float turn = 0f;
        for (int i = 1; i < points.Length; i++)
        {
            Vector3 incoming = points[i] - points[i - 1];
            Vector3 outgoing = points[(i + 1) % points.Length] - points[i];
            distance += incoming.magnitude;
            incoming.y = 0f;
            outgoing.y = 0f;
            turn += Vector3.Angle(incoming, outgoing);
            float climb = Mathf.Abs(points[i].y - points[knots[knots.Count - 1]].y);

            if (distance >= 24f || (turn >= 10f && distance >= 5f) || (climb >= 1.5f && distance >= 5f))
            {
                knots.Add(i);
                distance = 0f;
                turn = 0f;
            }
        }

        // El spline es cerrado: si el último punto queda pegado al primero, sobra.
        if (knots.Count > 3 && Vector3.Distance(points[knots[knots.Count - 1]], points[0]) < 5f)
        {
            knots.RemoveAt(knots.Count - 1);
        }

        return knots;
    }

    [MenuItem("Grip/Trazadas de la IA (splines)/Reconstruir todas")]
    private static void RebuildAllSplineLines()
    {
        // La fiable primero, para que las demás puedan comprobar que van en su mismo sentido.
        List<SplineRacingLine> lines = new List<SplineRacingLine>(Object.FindObjectsByType<SplineRacingLine>());
        lines.Sort((a, b) => b.IsReliable.CompareTo(a.IsReliable));
        foreach (SplineRacingLine splineLine in lines)
        {
            if (splineLine.Rebuild())
            {
                EditorUtility.SetDirty(splineLine.Line);
                EditorUtility.SetDirty(splineLine);
            }
        }

        EditorSceneManager.MarkAllScenesDirty();
        SceneView.RepaintAll();
        Debug.Log($"Reconstruidas {lines.Count} trazadas de spline.");
    }

    // La trazada generada automáticamente (no las que vienen de un spline).
    private static RacingLine FindGeneratedRacingLine()
    {
        foreach (RacingLine line in Object.FindObjectsByType<RacingLine>())
        {
            if (line.GetComponent<SplineRacingLine>() == null)
            {
                return line;
            }
        }

        return null;
    }

    private static void FinishEdit(RacingLine racingLine)
    {
        EditorUtility.SetDirty(racingLine);
        EditorSceneManager.MarkSceneDirty(racingLine.gameObject.scene);
        Selection.activeObject = racingLine.gameObject;
        SceneView.RepaintAll();
    }

    private static ArcadeCarController FindPlayerCar()
    {
        foreach (ArcadeCarController car in Object.FindObjectsByType<ArcadeCarController>())
        {
            if (car.GetComponentInParent<ArcadeWaypointAI>() == null)
            {
                return car;
            }
        }

        return null;
    }
}
