using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Los dos circuitos nuevos que sustituyen a los de prueba (CIrcuito1 y Circuito2) en el menú:
//   - Hungría: circuito permanente, técnico, con curvas lentas enlazadas y la recta de meta larga (del dibujo 1).
//   - Mónaco: urbano y alargado, con horquilla, túnel, chicane y el puerto (del dibujo 2). Solo sube un poco (3 m) en la
//     zona del casino y la horquilla, donde no hay otro tramo cerca: así todo queda a nivel entre calles vecinas.
// Cada uno pasa por todo lo que se hizo con Circuito3 y Circuito4, en este orden:
//   SplineCircuitBuilder.Build -> igualar alturas (asfalto, grava y césped) -> quitar césped que tapa el asfalto
//   -> (Hungría) grava densa para surcos profundos y árboles sin static batching -> pit lane (muro, holograma, escuderías)
//   -> (Hungría) gradas y ambiente / (Mónaco) ciudad: barreras, edificios, túnel, puerto -> líneas blancas del borde.
// Al final escribe sus contornos en TrackCatalog (en lugar de Circuito 1 y 2) y quita esas dos escenas de Build Settings.
// CIrcuito1.unity no se borra: SplineCircuitBuilder la usa como plantilla (coches, HUD, cámara, luz).
public static class GripNewCircuits
{
    public static readonly SplineCircuitBuilder.TrackDef Hungria = new SplineCircuitBuilder.TrackDef
    {
        SceneName = "CircuitoHungria",
        DisplayName = "Hungría",
        Trace = "378.0,316.5 358.1,316.5 338.2,316.5 318.3,316.5 298.4,316.5 278.5,316.5 258.6,316.5 238.7,316.5 218.8,316.5 198.9,316.5 179.0,316.5 159.1,316.5 139.6,315.0 122.0,307.5 104.9,298.4 90.8,284.8 82.2,267.7 80.0,248.4 80.0,228.5 75.7,209.7 61.5,196.5 61.7,178.3 77.6,167.2 94.1,157.4 110.8,147.6 127.4,137.6 143.9,127.7 160.4,117.6 177.1,107.8 193.6,98.0 210.3,88.2 226.8,78.1 243.4,68.3 260.4,59.1 278.3,52.2 297.2,48.1 316.7,46.0 336.2,44.5 355.9,43.0 375.4,41.5 395.1,40.0 414.5,42.0 432.2,49.5 446.9,61.9 459.2,77.2 471.4,92.4 483.2,107.8 495.2,122.8 502.2,140.6 502.0,160.2 499.5,179.5 487.0,194.0 468.2,197.5 449.4,193.0 430.5,188.6 412.6,182.0 397.8,169.8 387.4,153.6 381.5,135.4 385.0,116.5 392.9,98.9 398.9,81.5 382.9,80.0 366.3,89.7 355.1,105.2 349.0,123.5 338.0,139.0 319.4,142.4 304.5,131.1 301.7,112.3 305.0,93.2 294.0,83.0 276.1,90.1 258.2,97.4 244.0,109.6 244.5,128.9 248.6,147.8 260.6,163.1 278.0,171.3 295.9,178.4 313.7,185.6 331.6,192.7 349.6,199.7 367.5,207.0 384.2,216.5 396.1,231.6 401.9,249.9 402.0,269.8 402.0,289.7 394.1,306.9",
        Heights = "0:3 6:2 12:0 16:0.5 21:1 27:3.5 33:6 37:7 41:7 46:5.5 51:4 55:3 59:3.5 62:4.5 66:4 70:5 74:4 78:3 84:2.5 88:3",
        Chicanes = "",
        TargetLength = 1250f,
        Width = 8f,
        StartIndex = 3,
        StartT = 0.5f,
        PitSide = 1,
        PitBoxAfterLine = 14f,
    };

    public static readonly SplineCircuitBuilder.TrackDef Monaco = new SplineCircuitBuilder.TrackDef
    {
        SceneName = "CircuitoMonaco",
        DisplayName = "Mónaco",
        Trace = "57.0,281.5 40.4,278.9 26.1,270.1 15.1,257.1 18.3,240.7 26.2,225.7 34.2,210.8 42.1,196.0 50.1,181.2 58.3,166.5 66.7,151.9 75.4,137.5 84.9,123.4 94.8,109.7 104.9,96.1 115.2,82.8 128.3,71.7 142.4,62.5 158.7,60.4 174.0,67.5 188.9,75.6 203.4,84.2 218.1,92.8 233.0,100.8 248.4,108.2 263.8,115.3 279.2,122.1 294.7,129.2 310.0,136.4 325.5,143.2 341.4,149.0 358.1,151.4 371.6,141.4 378.3,125.9 380.0,108.8 389.3,94.7 403.9,86.4 420.1,81.4 436.5,77.2 453.2,73.9 470.1,71.3 486.5,73.5 485.0,90.0 479.8,106.1 476.0,122.7 487.4,126.3 495.1,111.2 504.6,98.0 521.0,99.0 536.4,105.9 544.5,120.0 537.9,135.2 526.7,148.3 514.1,159.9 500.1,169.3 484.9,176.7 468.8,181.9 451.9,185.0 435.1,187.5 417.8,188.5 400.5,188.5 383.2,187.5 366.2,185.5 349.4,182.6 333.0,178.2 316.9,173.0 301.3,166.8 285.7,160.0 270.5,152.6 255.1,158.5 240.2,151.6 228.9,139.0 216.6,127.0 202.7,117.1 188.1,108.4 172.9,101.0 156.4,98.0 141.3,105.9 127.5,116.0 114.9,127.7 112.9,143.9 112.0,160.8 103.8,175.4 92.5,188.5 76.6,193.1 65.0,204.6 59.0,220.5 55.0,236.9 60.8,252.6 66.0,268.4",
        Heights = "0:0 17:0 31:0 34:1.2 37:2.6 41:3 44:2.4 47:1.8 50:0.8 53:0 68:0 89:0",
        Chicanes = "67.5-70",
        TargetLength = 1100f,
        Width = 8f,
        StartIndex = 8,
        StartT = 0.5f,
        PitSide = -1,
        PitBoxAfterLine = 14f,
    };

    // Túnel de Mónaco: la curva larga a derechas antes de la recta del puerto (puntos 50,6 a 56,2 del dibujo).
    private const float TunnelFrom = 50.6f, TunnelTo = 56.2f;

    private const string CatalogPath = "Assets/Scripts/Menu/TrackCatalog.cs";
    private static readonly string[] Replaced = { "Assets/Scenes/CIrcuito1.unity", "Assets/Scenes/Circuito2.unity" };

    [MenuItem("Grip/Circuitos/Nuevos/Crear Hungría y Mónaco (sustituyen a Circuito 1 y 2 en el menú)")]
    private static void BuildBothMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        string current = SceneManager.GetActiveScene().path;
        List<string> lines = new List<string>();
        Dictionary<string, string> outlines = new Dictionary<string, string>();
        foreach (SplineCircuitBuilder.TrackDef def in new[] { Hungria, Monaco })
        {
            EditorUtility.DisplayProgressBar("Circuitos nuevos", def.DisplayName, def == Hungria ? 0.1f : 0.6f);
            lines.Add(BuildOne(def, out string outline));
            if (outline != null)
            {
                outlines[def.SceneName] = outline;
            }
        }

        EditorUtility.ClearProgressBar();
        lines.Add(UpdateCatalog(outlines));
        lines.Add(UpdateBuildSettings());
        string message = string.Join("\n", lines);
        Debug.Log("[GripArt] Circuitos nuevos:\n" + message);
        WriteReport(message);
        if (!string.IsNullOrEmpty(current) && File.Exists(current))
        {
            EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
        }

        AssetDatabase.Refresh();
    }

    [MenuItem("Grip/Circuitos/Nuevos/Crear solo Hungría")]
    private static void BuildHungriaMenu() => BuildSingle(Hungria);

    [MenuItem("Grip/Circuitos/Nuevos/Crear solo Mónaco (urbano)")]
    private static void BuildMonacoMenu() => BuildSingle(Monaco);

    private static void BuildSingle(SplineCircuitBuilder.TrackDef def)
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        string line = BuildOne(def, out string outline);
        Dictionary<string, string> outlines = new Dictionary<string, string>();
        if (outline != null)
        {
            outlines[def.SceneName] = outline;
        }

        string report = line + "\n" + UpdateCatalog(outlines) + "\n" + UpdateBuildSettings();
        Debug.Log("[GripArt] Circuitos nuevos:\n" + report);
        WriteReport(report);
        AssetDatabase.Refresh();
    }

    // Para la línea de comandos: -executeMethod GripNewCircuits.BuildAllBatch
    public static void BuildAllBatch()
    {
        Dictionary<string, string> outlines = new Dictionary<string, string>();
        foreach (SplineCircuitBuilder.TrackDef def in new[] { Hungria, Monaco })
        {
            Debug.Log("CIRCUITO " + BuildOne(def, out string outline));
            if (outline != null) outlines[def.SceneName] = outline;
        }

        Debug.Log("CIRCUITO " + UpdateCatalog(outlines));
        Debug.Log("CIRCUITO " + UpdateBuildSettings());
        EditorApplication.Exit(0);
    }

    // El informe también va a Logs/GripCircuitosNuevos.txt (la consola se borra al recompilar por el cambio de TrackCatalog).
    private static void WriteReport(string text)
    {
        try
        {
            Directory.CreateDirectory("Logs");
            File.AppendAllText("Logs/GripCircuitosNuevos.txt", System.DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\n" + text + "\n\n");
        }
        catch (IOException)
        {
        }
    }

    internal static GripUrbanCircuit.Options UrbanOptionsFor(string sceneName)
    {
        GripUrbanCircuit.Options options = new GripUrbanCircuit.Options();
        if (sceneName == Monaco.SceneName)
        {
            options.Tunnel = true;
            options.TunnelStart = TracePoint(Monaco, TunnelFrom);
            options.TunnelEnd = TracePoint(Monaco, TunnelTo);
        }

        return options;
    }

    private static string BuildOne(SplineCircuitBuilder.TrackDef def, out string outline)
    {
        outline = null;
        bool urban = def == Monaco;
        StringBuilder text = new StringBuilder();
        if (!SplineCircuitBuilder.Build(def, out string message))
        {
            return def.DisplayName + ": no se pudo crear: " + message;
        }

        text.AppendLine(message);
        string path = $"Assets/Scenes/{def.SceneName}.unity";
        Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        text.AppendLine("  alturas: " + GripGroundHeightFix.Fix(scene, false));
        if (!urban)
        {
            text.AppendLine("  grava densa: " + GripGravelDensify.Densify(scene));
        }

        Physics.SyncTransforms();
        text.AppendLine("  césped sobre el asfalto: " + GripTerrainOverRoadFix.Fix(scene));
        if (!urban)
        {
            text.AppendLine($"  árboles sin static batching: {GripTreeBatchingFix.Fix(scene)}");
        }

        Physics.SyncTransforms();
        text.AppendLine("  pit lane: " + GripPitLaneBuilder.Build(scene));
        Physics.SyncTransforms();
        if (urban)
        {
            text.AppendLine("  ciudad: " + GripUrbanCircuit.Dress(scene, UrbanOptionsFor(def.SceneName)));
        }
        else
        {
            text.AppendLine("  gradas: " + GripGrandstands.Build(scene));
        }

        text.AppendLine("  líneas blancas: " + GripTrackLines.Paint(scene));
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Vector3[] centre = GripUrbanCircuit.Centerline(scene);
        if (centre != null)
        {
            StringBuilder o = new StringBuilder();
            for (int i = 0; i < centre.Length; i += 6)
            {
                if (o.Length > 0) o.Append(' ');
                o.Append(centre[i].x.ToString("F1", CultureInfo.InvariantCulture)).Append(',').Append(centre[i].z.ToString("F1", CultureInfo.InvariantCulture));
            }

            outline = o.ToString();
        }

        return def.DisplayName + ": " + text.ToString().TrimEnd();
    }

    // Punto del dibujo (parámetro = índice del punto, con decimales) en coordenadas del mundo, igual que SplineCircuitBuilder.
    internal static Vector3 TracePoint(SplineCircuitBuilder.TrackDef def, float param)
    {
        List<Vector2> trace = new List<Vector2>();
        foreach (string pair in def.Trace.Split(' '))
        {
            string[] xy = pair.Split(',');
            trace.Add(new Vector2(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture)));
        }

        int n = trace.Count;
        float lengthPx = 0f;
        Vector2 previous = Vector2.zero;
        bool first = true;
        Vector2 firstPoint = Vector2.zero;
        for (int i = 0; i < n; i++)
        {
            for (int k = 0; k < 40; k++)
            {
                Vector2 p = Ccr(trace[(i - 1 + n) % n], trace[i], trace[(i + 1) % n], trace[(i + 2) % n], k / 40f);
                if (first) { firstPoint = p; first = false; }
                else lengthPx += Vector2.Distance(previous, p);
                previous = p;
            }
        }

        lengthPx += Vector2.Distance(previous, firstPoint);
        float scale = def.TargetLength / lengthPx;
        Vector2 middle = Vector2.zero;
        foreach (Vector2 p in trace) middle += p;
        middle /= n;
        int index = Mathf.FloorToInt(param);
        float t = param - index;
        Vector2 q = Ccr(trace[(index - 1 + n) % n], trace[index % n], trace[(index + 1) % n], trace[(index + 2) % n], t) - middle;
        return new Vector3(q.x * scale, 0f, -q.y * scale);
    }

    private static Vector2 Ccr(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float t0 = 0f;
        float t1 = t0 + Mathf.Pow(Mathf.Max(0.0001f, Vector2.Distance(p0, p1)), 0.5f);
        float t2 = t1 + Mathf.Pow(Mathf.Max(0.0001f, Vector2.Distance(p1, p2)), 0.5f);
        float t3 = t2 + Mathf.Pow(Mathf.Max(0.0001f, Vector2.Distance(p2, p3)), 0.5f);
        float u = Mathf.Lerp(t1, t2, t);
        Vector2 a1 = (t1 - u) / (t1 - t0) * p0 + (u - t0) / (t1 - t0) * p1;
        Vector2 a2 = (t2 - u) / (t2 - t1) * p1 + (u - t1) / (t2 - t1) * p2;
        Vector2 a3 = (t3 - u) / (t3 - t2) * p2 + (u - t2) / (t3 - t2) * p3;
        Vector2 b1 = (t2 - u) / (t2 - t0) * a1 + (u - t0) / (t2 - t0) * a2;
        Vector2 b2 = (t3 - u) / (t3 - t1) * a2 + (u - t1) / (t3 - t1) * a3;
        return (t2 - u) / (t2 - t1) * b1 + (u - t1) / (t2 - t1) * b2;
    }

    // En TrackCatalog: Hungría y Mónaco en el sitio de Circuito 1 y 2 (o se actualizan si ya estaban).
    private static string UpdateCatalog(Dictionary<string, string> outlines)
    {
        if (!File.Exists(CatalogPath))
        {
            return "no se encuentra " + CatalogPath + " (añade los circuitos a mano).";
        }

        Dictionary<string, (string[] replaces, string line)> entries = new Dictionary<string, (string[], string)>();
        if (outlines.TryGetValue(Hungria.SceneName, out string h))
        {
            entries[Hungria.SceneName] = (new[] { "CIrcuito1", Hungria.SceneName }, $"        Make(\"{Hungria.SceneName}\", \"HUNGRÍA\", \"Técnico · Curvas lentas enlazadas y una recta de meta larga\", \"{h}\"),");
        }

        if (outlines.TryGetValue(Monaco.SceneName, out string m))
        {
            entries[Monaco.SceneName] = (new[] { "Circuito2", Monaco.SceneName }, $"        Make(\"{Monaco.SceneName}\", \"MÓNACO\", \"Urbano · Calles estrechas entre edificios, túnel y puerto\", \"{m}\"),");
        }

        List<string> lines = new List<string>(File.ReadAllLines(CatalogPath));
        List<string> done = new List<string>();
        foreach (KeyValuePair<string, (string[] replaces, string line)> entry in entries)
        {
            int at = -1;
            foreach (string scene in entry.Value.replaces)
            {
                at = lines.FindIndex(l => l.TrimStart().StartsWith($"Make(\"{scene}\""));
                if (at >= 0) break;
            }

            if (at < 0)
            {
                int all = lines.FindIndex(l => l.Contains("Track[] All"));
                at = lines.FindIndex(all + 1, l => l.Trim() == "{") + 1;
                lines.Insert(at, entry.Value.line);
            }
            else
            {
                lines[at] = entry.Value.line;
            }

            // Si quedaba otra entrada vieja con el mismo nombre de escena, fuera.
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                if (i != at && lines[i].TrimStart().StartsWith($"Make(\"{entry.Key}\""))
                {
                    lines.RemoveAt(i);
                    if (i < at) at--;
                }
            }

            done.Add(entry.Key);
        }

        File.WriteAllLines(CatalogPath, lines, new UTF8Encoding(true));
        AssetDatabase.ImportAsset(CatalogPath);
        return "TrackCatalog: " + (done.Count > 0 ? string.Join(" y ", done) + " en el menú" : "sin cambios");
    }

    // Circuito 1 y 2 salen de la build (se quedan en el proyecto: CIrcuito1 es la plantilla del generador).
    private static string UpdateBuildSettings()
    {
        List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        int disabled = 0;
        foreach (EditorBuildSettingsScene scene in scenes)
        {
            if (System.Array.IndexOf(Replaced, scene.path) >= 0 && scene.enabled)
            {
                scene.enabled = false;
                disabled++;
            }
        }

        EditorBuildSettings.scenes = scenes.ToArray();
        return $"Build Settings: {disabled} escenas de prueba desactivadas (CIrcuito1 y Circuito2 siguen en el proyecto).";
    }
}
