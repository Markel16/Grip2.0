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
    // la fiable (de carreras), una que va por dentro de las curvas y otra por fuera. Sustituye las que creó antes esta misma herramienta.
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

    // Deja la trazada fiable como está (es la que usa la IA para recolocarse) y rehace solo la interior y la abierta.
    [MenuItem("Grip/Trazadas de la IA (splines)/Rehacer la interior y la abierta (conservando la fiable)")]
    private static void RecreateVariantLinesFromMenu()
    {
        if (!CreateAutomaticLines(out string message, true))
        {
            EditorUtility.DisplayDialog("Trazadas de la IA", message, "OK");
            return;
        }

        Debug.Log(message);
    }

    private static Vector3[] suppliedCenters;
    private static Vector3[] suppliedNormals;
    private static float[] suppliedHalfWidths;

    // Las 3 trazadas a partir de una línea central conocida (puntos cada RacingLine.PointSpacing, en orden de carrera).
    public static bool CreateLinesFromCenterline(Vector3[] centers, Vector3[] normals, float[] halfWidths, out string message)
    {
        suppliedCenters = centers;
        suppliedNormals = normals;
        suppliedHalfWidths = halfWidths;
        try
        {
            return CreateAutomaticLines(out message);
        }
        finally
        {
            suppliedCenters = null;
            suppliedNormals = null;
            suppliedHalfWidths = null;
        }
    }

    public static bool CreateAutomaticLines(out string message, bool keepReliable = false)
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
        Vector3[] centers;
        float[] halfWidths;
        Vector3[] normals;
        string error = null;
        bool traced;
        if (suppliedCenters != null)
        {
            // Circuitos generados (SplineCircuitBuilder): ya se conoce la línea central exacta, no hace falta recorrer el asfalto.
            centers = suppliedCenters;
            halfWidths = suppliedHalfWidths;
            normals = suppliedNormals;
            traced = true;
        }
        else
        {
            traced = tracer.TraceTrack(playerCar.transform.position, directionHints.ToArray(),
                out centers, out halfWidths, out normals, out error);
        }

        // nombre, fiable, peso, estilo, alcance (m), iteraciones, margen al borde (m)
        // Estilo 0 = trazada de carreras: la banda elástica busca el camino más corto y rápido ('alcance' = lo que mira
        // a cada lado). +1 = por dentro de las curvas todo el rato; -1 = por fuera; en estas 'alcance' = con cuántos metros
        // de antelación se cambia de lado antes de una curva. Así las tres se ven claramente distintas.
        var specs = new (string name, bool reliable, float weight, float style, float reach, int iterations, float margin)[]
        {
            ("Trazada Fiable", true, 1f, 0f, 9f, 600, 1.8f),
            ("Trazada Interior", false, 1f, 1f, 18f, 0, 2.4f),
            ("Trazada Abierta", false, 1f, -1f, 18f, 0, 2.2f),
        };

        Vector3[][] paths = new Vector3[specs.Length][];
        if (traced)
        {
            for (int i = 0; i < specs.Length; i++)
            {
                paths[i] = specs[i].style == 0f
                    ? tracer.BuildOffsetLine(centers, normals, halfWidths, specs[i].reach, specs[i].iterations, specs[i].margin)
                    : BuildStyledLine(centers, normals, halfWidths, specs[i].style, specs[i].margin, tracer.PointSpacing, specs[i].reach);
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
        SplineRacingLine keptReliable = null;
        if (keepReliable && previous != null)
        {
            foreach (SplineRacingLine existing in previous.GetComponentsInChildren<SplineRacingLine>(true))
            {
                if (existing.IsReliable && keptReliable == null)
                {
                    keptReliable = existing;
                }
            }
        }

        GameObject parent;
        if (keptReliable != null)
        {
            // Solo se quitan las demás; la fiable y su carpeta se quedan.
            parent = previous;
            foreach (SplineRacingLine existing in previous.GetComponentsInChildren<SplineRacingLine>(true))
            {
                if (existing != keptReliable)
                {
                    Undo.DestroyObjectImmediate(existing.gameObject);
                }
            }
        }
        else
        {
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

            parent = new GameObject(AutomaticLinesParentName);
            Undo.RegisterCreatedObjectUndo(parent, "Crear 3 trazadas de la IA");
        }

        List<string> report = new List<string>();
        if (keptReliable != null)
        {
            report.Add($"{keptReliable.name}: se queda como estaba");
        }

        for (int i = 0; i < specs.Length; i++)
        {
            if (keptReliable != null && specs[i].reliable)
            {
                continue;
            }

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

    // Trazada con estilo propio sobre el centro de la pista: side = +1 va pegada al interior de cada curva (la toma cerrada),
    // side = -1 va por el exterior (la toma abierta). Entre curvas cambia de lado en diagonal, sin volantazos.
    private static Vector3[] BuildStyledLine(Vector3[] centers, Vector3[] normals, float[] halfWidths, float side, float margin, float spacing, float leadMeters)
    {
        int count = centers.Length;
        spacing = Mathf.Max(0.1f, spacing);

        // Hacia qué lado gira la pista en cada punto y cuánto: la "flecha" entre el punto y el centro de la cuerda de
        // ±leadMeters. Cuanto más larga la cuerda, antes "ve" la curva y antes se cambia de lado.
        int chord = Mathf.Max(2, Mathf.RoundToInt(leadMeters / spacing));
        float[] bend = new float[count];
        for (int i = 0; i < count; i++)
        {
            Vector3 toChordMiddle = (centers[Wrap(i - chord, count)] + centers[Wrap(i + chord, count)]) * 0.5f - centers[i];
            Vector3 normal = normals[i];
            toChordMiddle.y = 0f;
            normal.y = 0f;
            bend[i] = Vector3.Dot(toChordMiddle, normal.normalized);
        }

        bend = SmoothLoop(bend, Mathf.RoundToInt(leadMeters * 0.8f / spacing), 1);

        // Lado al que tira en cada curva (del todo en curvas de 70 m de radio o más cerradas: flecha = cuerda² / (2 · radio))
        // y con cuánta fuerza (0 en las rectas).
        float fullBend = leadMeters * leadMeters / 140f;
        float[] target = new float[count];
        float[] pull = new float[count];
        for (int i = 0; i < count; i++)
        {
            float strength = Mathf.Clamp(bend[i] / fullBend, -1f, 1f);
            target[i] = side * Mathf.Sign(strength) * Mathf.Max(0f, halfWidths[i] - margin);
            pull[i] = 0.8f * Mathf.Abs(strength);
        }

        // Banda elástica, como la trazada fiable, pero que en las curvas tira hacia dentro o hacia fuera.
        // En las rectas no tira nada y la banda se queda recta: el cambio de lado es una diagonal suave, sin eses
        // (con eses, la IA frenaba en mitad de la recta).
        int reach = Mathf.Max(1, Mathf.RoundToInt(15f / spacing));
        float[] offsets = new float[count];
        for (int iteration = 0; iteration < 800; iteration++)
        {
            for (int i = 0; i < count; i++)
            {
                int previous = Wrap(i - reach, count);
                int next = Wrap(i + reach, count);
                Vector3 middle = (centers[previous] + normals[previous] * offsets[previous] + centers[next] + normals[next] * offsets[next]) * 0.5f;
                float band = Vector3.Dot(middle - centers[i], normals[i]);
                float limit = Mathf.Max(0f, halfWidths[i] - margin);
                offsets[i] = Mathf.Clamp(Mathf.Lerp(band, target[i], pull[i]), -limit, limit);
            }
        }

        Vector3[] line = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            float limit = Mathf.Max(0f, halfWidths[i] - margin);
            line[i] = centers[i] + normals[i] * Mathf.Clamp(offsets[i], -limit, limit);
        }

        return line;
    }

    // Media móvil en un circuito cerrado (el final enlaza con el principio).
    private static float[] SmoothLoop(float[] values, int radius, int passes)
    {
        int count = values.Length;
        float[] current = (float[])values.Clone();
        radius = Mathf.Clamp(radius, 1, Mathf.Max(1, count / 4));
        for (int pass = 0; pass < passes; pass++)
        {
            float[] next = new float[count];
            for (int i = 0; i < count; i++)
            {
                float sum = 0f;
                for (int k = -radius; k <= radius; k++)
                {
                    sum += current[Wrap(i + k, count)];
                }

                next[i] = sum / (2 * radius + 1);
            }

            current = next;
        }

        return current;
    }

    private static int Wrap(int index, int count)
    {
        return ((index % count) + count) % count;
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
