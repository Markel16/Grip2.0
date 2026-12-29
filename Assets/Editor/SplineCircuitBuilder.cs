using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Circuitos a partir de un dibujo (el contorno de una foto, en píxeles), sin las piezas cuadradas del kit:
//  - La línea central es una curva suave que pasa por los puntos del dibujo, escalada para que la vuelta mida lo pedido.
//  - Altura: unos puntos del dibujo llevan su altura y entre ellos se suaviza. Si la pista pasa por encima de sí misma
//    (circuito en ocho) se hace un puente.
//  - Se genera: asfalto, pianos rojos y blancos en las curvas, grava por fuera de las curvas cerradas, muros de hormigón,
//    terreno con césped que sigue la altura de la pista, pit lane con garajes, parrilla, meta, gradas y árboles.
//  - La escena es una copia de CIrcuito1 (coches, cámara, HUD, boxes) con la pista cambiada, y lleva las 3 trazadas de la IA.
// Menú: Grip > Circuitos.
public static class SplineCircuitBuilder
{
    private const string SourceScenePath = "Assets/Scenes/CIrcuito1.unity";
    private const string KitFolder = "Assets/Assets/kenney_racing-kit/Models/FBX format/";
    private const string GripArtFolder = "Assets/GripArt/Entorno/";   // modelos propios (mismo nombre que los de Kenney)
    private const float Spacing = 1f;          // metros entre puntos de la línea central
    private const float KerbWidth = 1.1f;
    private const float PitLaneWidth = 6.5f;
    private const float MinimumRadius = 7.5f;  // radio mínimo de la línea central (curvas más cerradas no caben)
    private const float ChicaneRadius = 5.5f;  // en las chicanes se permite más cerrado

    public sealed class TrackDef
    {
        public string SceneName;
        public string DisplayName;
        public string Trace;                 // contorno del dibujo en píxeles, en el sentido de la carrera: "x,y x,y ..."
        public string Heights;               // "índiceDelPunto:altura ..." (metros)
        public string Chicanes = "";         // tramos del dibujo "desde-hasta" (índices) con chicane: curvas más cerradas, sin suavizar
        public float TargetLength = 1000f;   // metros de la línea central
        public float Width = 8f;
        public int StartIndex;               // la meta está entre el punto StartIndex y el siguiente...
        public float StartT = 0.5f;          // ...a esta fracción
        public int PitSide = 1;              // +1 = pit lane a la derecha (en el sentido de la carrera), -1 = a la izquierda
        public float PitBoxAfterLine = 12f;  // metros desde la meta hasta la parada en boxes
    }

    // Inspirado en el trazado de Spa: subida muy empinada tras la horquilla y chicanes cerradas.
    public static readonly TrackDef Track3 = new TrackDef
    {
        SceneName = "Circuito3",
        DisplayName = "Circuito 3",
        Trace = "165,206 140,218 115,231 92,243 76,252 70,256 71,248 76,228 82,208 92,192 108,178 128,164 143,152 149,140 158,128 172,121 195,118 218,111 242,98 275,84 320,71 370,57 415,43 427,41 435,49 443,58 455,60 467,51 481,51 495,62 511,86 523,108 531,126 529,143 516,152 502,149 492,138 482,128 462,125 420,127 388,130 374,141 370,160 377,177 395,189 420,202 437,214 443,230 449,245 464,256 475,272 478,292 470,310 452,322 430,322 406,308 382,286 358,252 338,218 318,199 296,192 275,197 258,209 240,216 215,217 202,218 193,214 189,205 181,199 171,200",
        Heights = "0:4 5:4 11:0.6 12:0 15:5 17:6.5 18:7 22:10 27:10 32:7 38:6 43:3 50:1.5 56:0.5 60:2.5 64:3.5 70:4",
        Chicanes = "21.5-29 66.5-71.8",
        TargetLength = 950f,
        Width = 8f,
        StartIndex = 19,
        StartT = 0.55f,
        PitSide = 1,
        PitBoxAfterLine = 14f,
    };

    // Inspirado en el trazado de Suzuka: en ocho con un puente, eses enlazadas, horquilla y chicane final.
    public static readonly TrackDef Track4 = new TrackDef
    {
        SceneName = "Circuito4",
        DisplayName = "Circuito 4",
        Trace = "440,98 480,132 520,166 560,200 588,226 600,243 597,262 583,273 565,274 551,264 543,250 532,238 512,232 496,226 489,212 486,196 476,187 458,184 441,180 433,166 432,148 424,130 408,119 388,118 368,127 352,145 336,168 322,182 300,188 285,186 276,172 272,155 268,132 266,105 268,78 264,64 254,60 246,66 241,84 236,104 228,117 210,121 185,118 160,108 138,92 118,68 98,50 78,47 60,56 52,75 53,100 63,118 85,126 130,136 180,148 230,160 270,158 300,152 325,133 345,108 362,86 373,76 386,75 393,83 400,73 409,67 419,72 427,84",
        Heights = "0:0.5 5:0 10:0 16:1.5 21:2 26:1 29:0 33:0 36:1.2 41:1 45:1.5 49:0.8 51:0 53:0 55:6 56:7 57:6.5 59:2 60:0.6 62:0.3 66:0.5",
        Chicanes = "60.5-67.8",
        TargetLength = 950f,
        Width = 8f,
        StartIndex = 1,
        StartT = 0.45f,
        PitSide = 1,
        PitBoxAfterLine = 14f,
    };

    // ---------- Menú ----------

    [MenuItem("Grip/Circuitos/Crear Circuito 3 (rápido, con subida)")]
    private static void BuildTrack3Menu() => BuildFromMenu(Track3);

    [MenuItem("Grip/Circuitos/Crear Circuito 4 (en ocho, con puente)")]
    private static void BuildTrack4Menu() => BuildFromMenu(Track4);

    private static void BuildFromMenu(TrackDef def)
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        string path = $"Assets/Scenes/{def.SceneName}.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null
            && !EditorUtility.DisplayDialog(def.DisplayName, $"Ya existe {path}. ¿Rehacerlo?", "Rehacer", "Cancelar"))
        {
            return;
        }

        bool ok = Build(def, out string message);
        Debug.Log(message);
        if (!ok)
        {
            EditorUtility.DisplayDialog(def.DisplayName, message, "OK");
        }
    }

    // Para lanzarlo desde la línea de comandos: -executeMethod SplineCircuitBuilder.BuildAllBatch
    public static void BuildAllBatch()
    {
        bool ok = true;
        foreach (TrackDef def in new[] { Track3, Track4 })
        {
            ok &= Build(def, out string message);
            Debug.Log("CIRCUITO " + message.Replace("\n", "\nCIRCUITO "));
        }

        EditorApplication.Exit(ok ? 0 : 1);
    }

    // ---------- Construcción ----------

    private sealed class Track
    {
        public TrackDef Def;
        public int Count;
        public Vector3[] Center;     // línea central (con altura)
        public Vector3[] Right;      // horizontal, a la derecha del sentido de la carrera
        public float[] Curvature;    // 1/radio con signo (+ = gira a la derecha)
        public bool[] Span;          // tramo de puente (pasa por encima de otra parte de la pista)
        public bool[] Kerb;
        public bool[] GravelLeft;
        public bool[] GravelRight;
        public int PitStart, PitEnd, PitBox, PitExit;  // índices (pueden pasar de Count: se usa Wrap)
        public float HalfWidth => Def.Width * 0.5f;
        public int Wrap(int i) => ((i % Count) + Count) % Count;
        public bool InPit(int i)
        {
            int d = Wrap(i - PitStart);
            return d <= Wrap(PitEnd - PitStart);
        }
    }

    private static readonly List<string> report = new List<string>();
    private static readonly Dictionary<string, Material> kitMaterials = new Dictionary<string, Material>();
    private static Transform root;

    public static bool Build(TrackDef def, out string message)
    {
        report.Clear();
        kitMaterials.Clear();
        string scenePath = $"Assets/Scenes/{def.SceneName}.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScenePath) == null)
        {
            message = $"No se encuentra {SourceScenePath}.";
            return false;
        }

        Track track = BuildCenterline(def, out string error);
        if (track == null)
        {
            message = error;
            return false;
        }

        // 1. Escena nueva: copia de CIrcuito1 sin su pista ni su decoración.
        AssetDatabase.DeleteAsset(scenePath);
        AssetDatabase.CopyAsset(SourceScenePath, scenePath);
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        GameObject grassTemplate = CopySurfaceTemplate("CespedPrueba");
        GameObject gravelTemplate = CopySurfaceTemplate("Suelo de grava");
        HashSet<string> keep = new HashSet<string> { "Canvas", "Coche", "CocheIA", "Directional Light", "EventSystem", "Global Volume", "Main Camera", "Meta", "PitStopManager" };
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            if (!keep.Contains(rootObject.name) && rootObject != grassTemplate && rootObject != gravelTemplate)
            {
                Object.DestroyImmediate(rootObject);
            }
        }

        root = new GameObject("Circuito generado").transform;

        // 2. Pista y alrededores.
        BuildRoad(track);
        BuildKerbs(track);
        BuildGravel(track, gravelTemplate);
        BuildPitLane(track);
        BuildBridgeDeck(track);
        BuildWalls(track);
        BuildTerrain(track, grassTemplate);
        BuildMarkings(track);
        Physics.SyncTransforms();
        BuildDecoration(track);
        Object.DestroyImmediate(grassTemplate);
        Object.DestroyImmediate(gravelTemplate);

        // 3. Meta, coches, boxes y HUD.
        Physics.SyncTransforms();
        PlaceGameplay(track);

        // 4. Trazadas de la IA sobre la línea central.
        Physics.SyncTransforms();
        int step = 3;
        int lineCount = track.Count / step;
        Vector3[] centers = new Vector3[lineCount];
        Vector3[] normals = new Vector3[lineCount];
        float[] halfWidths = new float[lineCount];
        for (int i = 0; i < lineCount; i++)
        {
            int index = i * step;
            centers[i] = track.Center[index];
            normals[i] = track.Right[index];
            halfWidths[i] = track.HalfWidth + (track.Kerb[index] ? KerbWidth * 0.6f : 0f);
        }

        bool lines = RacingLineMenu.CreateLinesFromCenterline(centers, normals, halfWidths, out string linesMessage);
        report.Add(lines ? linesMessage : "No se pudieron crear las trazadas: " + linesMessage);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AddToBuildSettings(scenePath);
        report.Add("Contorno para TrackCatalog: " + OutlineString(track));
        message = $"{def.DisplayName} guardado en {scenePath}.\n" + string.Join("\n", report);
        return true;
    }

    private static GameObject CopySurfaceTemplate(string sourceName)
    {
        foreach (WheelSurface surface in Object.FindObjectsByType<WheelSurface>(FindObjectsInactive.Include))
        {
            if (surface.gameObject.name == sourceName)
            {
                GameObject template = new GameObject("Plantilla " + sourceName);
                EditorUtility.CopySerialized(surface, template.AddComponent<WheelSurface>());
                return template;
            }
        }

        return null;
    }

    // ---------- Línea central ----------

    private static Track BuildCenterline(TrackDef def, out string error)
    {
        error = null;
        List<Vector2> trace = new List<Vector2>();
        foreach (string pair in def.Trace.Split(' '))
        {
            string[] xy = pair.Split(',');
            trace.Add(new Vector2(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture)));
        }

        if (trace.Count < 6)
        {
            error = "El dibujo tiene muy pocos puntos.";
            return null;
        }

        // Curva Catmull-Rom centrípeta (no hace bucles raros) que pasa por todos los puntos; 'param' = índice del punto.
        List<Vector2> dense = new List<Vector2>();
        List<float> denseParam = new List<float>();
        int n = trace.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 p0 = trace[(i - 1 + n) % n], p1 = trace[i], p2 = trace[(i + 1) % n], p3 = trace[(i + 2) % n];
            for (int k = 0; k < 40; k++)
            {
                float t = k / 40f;
                dense.Add(CentripetalCatmullRom(p0, p1, p2, p3, t));
                denseParam.Add(i + t);
            }
        }

        float lengthPx = 0f;
        for (int i = 0; i < dense.Count; i++)
        {
            lengthPx += Vector2.Distance(dense[i], dense[(i + 1) % dense.Count]);
        }

        float scale = def.TargetLength / lengthPx;
        Vector2 middle = Vector2.zero;
        foreach (Vector2 p in trace)
        {
            middle += p;
        }

        middle /= n;
        for (int i = 0; i < dense.Count; i++)
        {
            Vector2 p = dense[i] - middle;
            dense[i] = new Vector2(p.x * scale, -p.y * scale);   // la imagen tiene la Y hacia abajo: norte = +Z
        }

        // Puntos cada metro; luego se suavizan las curvas demasiado cerradas y se vuelve a repartir.
        Resample(dense, denseParam, Spacing, out List<Vector2> pts, out List<float> param);
        List<(float from, float to)> chicanes = ParseChicanes(def.Chicanes);
        int fixedPoints = 0;
        for (int pass = 0; pass < 400; pass++)
        {
            int tooTight = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                int c = pts.Count;
                Vector2 a = pts[(i - 3 + c) % c], b = pts[i], d = pts[(i + 3) % c];
                if (CircumRadius(a, b, d) < (InChicane(chicanes, param[i], n) ? ChicaneRadius : MinimumRadius))
                {
                    pts[i] = Vector2.Lerp(pts[i], (pts[(i - 1 + c) % c] + pts[(i + 1) % c]) * 0.5f, 0.6f);
                    tooTight++;
                }
            }

            fixedPoints += tooTight;
            if (tooTight == 0)
            {
                break;
            }
        }

        // Suavizado general muy ligero (quita los picos del dibujo a mano).
        for (int pass = 0; pass < 3; pass++)
        {
            List<Vector2> smoothed = new List<Vector2>(pts);
            for (int i = 0; i < pts.Count; i++)
            {
                int c = pts.Count;
                if (InChicane(chicanes, param[i], n))
                {
                    continue;   // las chicanes se quedan tan cerradas como en el dibujo
                }

                smoothed[i] = (pts[(i - 1 + c) % c] + pts[i] * 2f + pts[(i + 1) % c]) * 0.25f;
            }

            pts = smoothed;
        }

        Resample(pts, param, Spacing, out pts, out param);

        // La meta en el punto 0.
        float startParam = def.StartIndex + def.StartT;
        int startSample = 0;
        float bestParam = float.MaxValue;
        for (int i = 0; i < param.Count; i++)
        {
            float diff = Mathf.Abs(Mathf.DeltaAngle(param[i] / n * 360f, startParam / n * 360f));
            if (diff < bestParam)
            {
                bestParam = diff;
                startSample = i;
            }
        }

        int count = pts.Count;
        Track track = new Track { Def = def, Count = count };
        Vector2[] rotated = new Vector2[count];
        float[] rotatedParam = new float[count];
        for (int i = 0; i < count; i++)
        {
            rotated[i] = pts[(i + startSample) % count];
            rotatedParam[i] = param[(i + startSample) % count];
        }

        // Alturas: las del dibujo, unidas con curvas suaves a lo largo de la pista.
        List<(int sample, float height)> keys = new List<(int, float)>();
        foreach (string entry in def.Heights.Split(' '))
        {
            string[] kv = entry.Split(':');
            int traceIndex = int.Parse(kv[0], CultureInfo.InvariantCulture);
            float height = float.Parse(kv[1], CultureInfo.InvariantCulture);
            int sample = 0;
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                float diff = Mathf.Abs(Mathf.DeltaAngle(rotatedParam[i] / n * 360f, traceIndex / (float)n * 360f));
                if (diff < best)
                {
                    best = diff;
                    sample = i;
                }
            }

            keys.Add((sample, height));
        }

        keys.Sort((a, b) => a.sample.CompareTo(b.sample));
        float[] heights = new float[count];
        for (int i = 0; i < count; i++)
        {
            int next = keys.FindIndex(k => k.sample > i);
            (int sample, float height) after = next >= 0 ? keys[next] : (keys[0].sample + count, keys[0].height);
            (int sample, float height) before = next > 0 ? keys[next - 1] : next == 0 ? (keys[keys.Count - 1].sample - count, keys[keys.Count - 1].height) : keys[keys.Count - 1];
            float t = Mathf.InverseLerp(before.sample, after.sample, i);
            heights[i] = Mathf.Lerp(before.height, after.height, Mathf.SmoothStep(0f, 1f, t));
        }

        heights = SmoothCyclic(heights, 6);

        track.Center = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            track.Center[i] = new Vector3(rotated[i].x, heights[i], rotated[i].y);
        }

        track.Right = new Vector3[count];
        track.Curvature = new float[count];
        for (int i = 0; i < count; i++)
        {
            Vector3 tangent = Flat(track.Center[(i + 1) % count] - track.Center[(i - 1 + count) % count]).normalized;
            track.Right[i] = Vector3.Cross(Vector3.up, tangent).normalized;
            Vector3 before = Flat(track.Center[i] - track.Center[(i - 4 + count) % count]);
            Vector3 after = Flat(track.Center[(i + 4) % count] - track.Center[i]);
            float angle = Vector3.SignedAngle(before, after, Vector3.up) * Mathf.Deg2Rad;
            track.Curvature[i] = angle / (8f * Spacing);
        }

        track.Curvature = SmoothCyclic(track.Curvature, 3);

        // Puente: donde la pista pasa por encima de otra parte de sí misma.
        track.Span = new bool[count];
        int spanCount = 0;
        for (int i = 0; i < count; i++)
        {
            for (int j = 0; j < count; j += 2)
            {
                int gap = Mathf.Abs(i - j);
                gap = Mathf.Min(gap, count - gap);
                if (gap > 60 && Flat(track.Center[i] - track.Center[j]).magnitude < track.HalfWidth + 11f
                    && track.Center[i].y - track.Center[j].y > 3f)
                {
                    track.Span[i] = true;
                    spanCount++;
                    break;
                }
            }
        }

        // Pianos en las curvas y grava por fuera de las cerradas.
        track.Kerb = new bool[count];
        track.GravelLeft = new bool[count];
        track.GravelRight = new bool[count];
        for (int i = 0; i < count; i++)
        {
            float k = track.Curvature[i];
            if (Mathf.Abs(k) > 1f / 50f && !track.Span[i])
            {
                for (int d = -5; d <= 5; d++)
                {
                    track.Kerb[track.Wrap(i + d)] = true;
                }
            }

            if (Mathf.Abs(k) > 1f / 32f && !track.Span[i])
            {
                // Por fuera: girando a la derecha (k > 0) el exterior es la izquierda.
                for (int d = -6; d <= 14; d++)
                {
                    if (k > 0f)
                    {
                        track.GravelLeft[track.Wrap(i + d)] = true;
                    }
                    else
                    {
                        track.GravelRight[track.Wrap(i + d)] = true;
                    }
                }
            }
        }

        // Pit lane junto a la recta de meta.
        track.PitBox = Mathf.RoundToInt(def.PitBoxAfterLine / Spacing);
        track.PitExit = track.PitBox + Mathf.RoundToInt(32f / Spacing);
        track.PitStart = track.Wrap(track.PitBox - Mathf.RoundToInt(48f / Spacing));
        track.PitEnd = track.PitExit + Mathf.RoundToInt(16f / Spacing);
        for (int i = track.PitStart; i != track.Wrap(track.PitEnd + 1); i = track.Wrap(i + 1))
        {
            if (def.PitSide > 0)
            {
                track.GravelRight[i] = false;
            }
            else
            {
                track.GravelLeft[i] = false;
            }
        }

        float minRadius = float.MaxValue;
        float maxCurv = 0f;
        foreach (float k in track.Curvature)
        {
            maxCurv = Mathf.Max(maxCurv, Mathf.Abs(k));
        }

        minRadius = maxCurv > 0f ? 1f / maxCurv : float.MaxValue;
        float minH = float.MaxValue, maxH = float.MinValue, maxGrade = 0f;
        for (int i = 0; i < count; i++)
        {
            minH = Mathf.Min(minH, heights[i]);
            maxH = Mathf.Max(maxH, heights[i]);
            maxGrade = Mathf.Max(maxGrade, Mathf.Abs(heights[(i + 1) % count] - heights[i]) / Spacing);
        }

        report.Add($"Vuelta {count * Spacing:F0} m (escala {scale:F3} m/píxel), radio mínimo {minRadius:F1} m ({fixedPoints} correcciones), "
            + $"altura {minH:F1}..{maxH:F1} m, pendiente máx. {maxGrade * 100f:F0} %, puente {spanCount} m");
        return track;
    }

    private static List<(float from, float to)> ParseChicanes(string text)
    {
        List<(float from, float to)> result = new List<(float from, float to)>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        foreach (string range in text.Split(' '))
        {
            string[] parts = range.Split('-');
            result.Add((float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture)));
        }

        return result;
    }

    private static bool InChicane(List<(float from, float to)> chicanes, float param, int traceCount)
    {
        float p = Mathf.Repeat(param, traceCount);
        foreach ((float from, float to) in chicanes)
        {
            if (p >= from && p <= to)
            {
                return true;
            }
        }

        return false;
    }

    private static Vector2 CentripetalCatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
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

    private static void Resample(List<Vector2> source, List<float> sourceParam, float spacing, out List<Vector2> result, out List<float> resultParam)
    {
        result = new List<Vector2>();
        resultParam = new List<float>();
        int count = source.Count;
        float total = 0f;
        float[] cumulative = new float[count + 1];
        for (int i = 0; i < count; i++)
        {
            cumulative[i] = total;
            total += Vector2.Distance(source[i], source[(i + 1) % count]);
        }

        cumulative[count] = total;
        int samples = Mathf.Max(8, Mathf.RoundToInt(total / spacing));
        float step = total / samples;
        int segment = 0;
        for (int s = 0; s < samples; s++)
        {
            float distance = s * step;
            while (segment < count - 1 && cumulative[segment + 1] < distance)
            {
                segment++;
            }

            float length = cumulative[segment + 1] - cumulative[segment];
            float t = length > 0f ? (distance - cumulative[segment]) / length : 0f;
            result.Add(Vector2.Lerp(source[segment], source[(segment + 1) % count], t));
            float p0 = sourceParam[segment];
            float p1 = sourceParam[(segment + 1) % count];
            if (p1 < p0)
            {
                p1 += Mathf.Ceil(p0 - p1 + 0.001f);
            }

            resultParam.Add(Mathf.Lerp(p0, p1, t));
        }
    }

    private static float CircumRadius(Vector2 a, Vector2 b, Vector2 c)
    {
        float ab = Vector2.Distance(a, b), bc = Vector2.Distance(b, c), ca = Vector2.Distance(c, a);
        float cross = Mathf.Abs((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x));
        return cross < 0.0001f ? float.MaxValue : ab * bc * ca / (2f * cross);
    }

    private static float[] SmoothCyclic(float[] values, int radius)
    {
        int count = values.Length;
        float[] result = new float[count];
        for (int i = 0; i < count; i++)
        {
            float sum = 0f;
            for (int d = -radius; d <= radius; d++)
            {
                sum += values[((i + d) % count + count) % count];
            }

            result[i] = sum / (2 * radius + 1);
        }

        return result;
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    // ---------- Mallas de la pista ----------

    private sealed class MeshBuilder
    {
        public readonly List<Vector3> Vertices = new List<Vector3>();
        public readonly List<Vector2> Uvs = new List<Vector2>();
        public readonly List<List<int>> Triangles = new List<List<int>>();

        public MeshBuilder(int subMeshes)
        {
            for (int i = 0; i < subMeshes; i++)
            {
                Triangles.Add(new List<int>());
            }
        }

        public int Add(Vector3 v, Vector2 uv)
        {
            Vertices.Add(v);
            Uvs.Add(uv);
            return Vertices.Count - 1;
        }

        public void Quad(int sub, int a, int b, int c, int d)
        {
            // a-b abajo, c-d arriba (a izquierda, b derecha): cara hacia arriba en sentido horario visto desde arriba.
            Triangles[sub].Add(a); Triangles[sub].Add(c); Triangles[sub].Add(b);
            Triangles[sub].Add(b); Triangles[sub].Add(c); Triangles[sub].Add(d);
        }

        public bool Empty => Vertices.Count == 0;

        public Mesh ToMesh(string name)
        {
            Mesh mesh = new Mesh { name = name, indexFormat = Vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(Vertices);
            mesh.SetUVs(0, Uvs);
            mesh.subMeshCount = Triangles.Count;
            for (int i = 0; i < Triangles.Count; i++)
            {
                mesh.SetTriangles(Triangles[i], i);
            }

            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    private static GameObject AddMeshObject(string name, Transform parent, MeshBuilder builder, Material[] materials, bool collider, GameObject surfaceTemplate = null)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Mesh mesh = builder.ToMesh(name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        if (collider)
        {
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        if (surfaceTemplate != null)
        {
            EditorUtility.CopySerialized(surfaceTemplate.GetComponent<WheelSurface>(), go.AddComponent<WheelSurface>());
        }

        go.isStatic = true;
        return go;
    }

    // Asfalto: una tira de la anchura de la pista, en trozos de 120 m.
    private static void BuildRoad(Track track)
    {
        Transform parent = new GameObject("Asfalto").transform;
        parent.SetParent(root, false);
        Material road = KitMaterial("road");
        const int chunk = 120;
        for (int start = 0; start < track.Count; start += chunk)
        {
            MeshBuilder builder = new MeshBuilder(1);
            int end = Mathf.Min(track.Count, start + chunk);
            int previousLeft = -1, previousRight = -1;
            for (int i = start; i <= end; i++)
            {
                int w = track.Wrap(i);
                Vector3 c = track.Center[w];
                int left = builder.Add(c - track.Right[w] * track.HalfWidth, new Vector2(0f, i * Spacing / 8f));
                int right = builder.Add(c + track.Right[w] * track.HalfWidth, new Vector2(1f, i * Spacing / 8f));
                if (previousLeft >= 0)
                {
                    builder.Quad(0, previousLeft, previousRight, left, right);
                }

                previousLeft = left;
                previousRight = right;
            }

            AddMeshObject($"Asfalto {start / chunk + 1}", parent, builder, new[] { road }, true);
        }
    }

    // Pianos rojos y blancos (cada 2 m), un poco levantados por fuera.
    private static void BuildKerbs(Track track)
    {
        Transform parent = new GameObject("Pianos").transform;
        parent.SetParent(root, false);
        Material red = KitMaterial("red");
        Material white = KitMaterial("white");
        foreach (int side in new[] { -1, 1 })
        {
            MeshBuilder builder = new MeshBuilder(2);
            for (int i = 0; i < track.Count; i++)
            {
                int next = track.Wrap(i + 1);
                if (!track.Kerb[i] || !track.Kerb[next] || (track.InPit(i) && side == track.Def.PitSide))
                {
                    continue;
                }

                int sub = (i / 2) % 2;
                Vector3 a0 = track.Center[i] + track.Right[i] * side * track.HalfWidth + Vector3.up * 0.005f;
                Vector3 a1 = track.Center[i] + track.Right[i] * side * (track.HalfWidth + KerbWidth) + Vector3.up * 0.07f;
                Vector3 b0 = track.Center[next] + track.Right[next] * side * track.HalfWidth + Vector3.up * 0.005f;
                Vector3 b1 = track.Center[next] + track.Right[next] * side * (track.HalfWidth + KerbWidth) + Vector3.up * 0.07f;
                Vector3 a2 = a1 + track.Right[i] * side * 0.05f - Vector3.up * 0.25f;
                Vector3 b2 = b1 + track.Right[next] * side * 0.05f - Vector3.up * 0.25f;
                // Cara de arriba (desde la pista hacia fuera) y borde exterior.
                if (side > 0)
                {
                    builder.Quad(sub, builder.Add(a0, Vector2.zero), builder.Add(a1, Vector2.right), builder.Add(b0, Vector2.up), builder.Add(b1, Vector2.one));
                    builder.Quad(sub, builder.Add(a1, Vector2.zero), builder.Add(a2, Vector2.right), builder.Add(b1, Vector2.up), builder.Add(b2, Vector2.one));
                }
                else
                {
                    builder.Quad(sub, builder.Add(a1, Vector2.zero), builder.Add(a0, Vector2.right), builder.Add(b1, Vector2.up), builder.Add(b0, Vector2.one));
                    builder.Quad(sub, builder.Add(a2, Vector2.zero), builder.Add(a1, Vector2.right), builder.Add(b2, Vector2.up), builder.Add(b1, Vector2.one));
                }
            }

            if (!builder.Empty)
            {
                AddMeshObject(side < 0 ? "Pianos izquierda" : "Pianos derecha", parent, builder, new[] { red, white }, true);
            }
        }
    }

    private static float GravelWidth => 7f;

    private static void BuildGravel(Track track, GameObject gravelTemplate)
    {
        Transform parent = new GameObject("Grava").transform;
        parent.SetParent(root, false);
        Material sand = KitMaterial("sand");
        foreach (int side in new[] { -1, 1 })
        {
            bool[] mask = side < 0 ? track.GravelLeft : track.GravelRight;
            MeshBuilder builder = new MeshBuilder(1);
            for (int i = 0; i < track.Count; i++)
            {
                int next = track.Wrap(i + 1);
                if (!mask[i] || !mask[next])
                {
                    continue;
                }

                float inner = track.HalfWidth + KerbWidth * 0.9f;
                float outer = track.HalfWidth + KerbWidth + GravelWidth;
                Vector3 a0 = track.Center[i] + track.Right[i] * side * inner - Vector3.up * 0.04f;
                Vector3 a1 = track.Center[i] + track.Right[i] * side * outer - Vector3.up * 0.04f;
                Vector3 b0 = track.Center[next] + track.Right[next] * side * inner - Vector3.up * 0.04f;
                Vector3 b1 = track.Center[next] + track.Right[next] * side * outer - Vector3.up * 0.04f;
                if (side > 0)
                {
                    builder.Quad(0, builder.Add(a0, Vector2.zero), builder.Add(a1, Vector2.right), builder.Add(b0, Vector2.up), builder.Add(b1, Vector2.one));
                }
                else
                {
                    builder.Quad(0, builder.Add(a1, Vector2.zero), builder.Add(a0, Vector2.right), builder.Add(b1, Vector2.up), builder.Add(b0, Vector2.one));
                }
            }

            if (!builder.Empty)
            {
                AddMeshObject(side < 0 ? "Grava izquierda" : "Grava derecha", parent, builder, new[] { sand }, true, gravelTemplate);
            }
        }
    }

    // Pit lane: carril pegado a la pista en la recta de meta (sin muro: la IA entra en diagonal), con rampas de entrada y salida.
    private static void BuildPitLane(Track track)
    {
        Material pitMaterial = new Material(KitMaterial("road")) { name = "asfaltoBoxes" };
        pitMaterial.color = pitMaterial.color * 0.9f;
        int side = track.Def.PitSide;
        MeshBuilder builder = new MeshBuilder(1);
        int length = track.Wrap(track.PitEnd - track.PitStart);
        int previousA = -1, previousB = -1;
        for (int k = 0; k <= length; k++)
        {
            int i = track.Wrap(track.PitStart + k);
            float taper = Mathf.Clamp01(Mathf.Min(k, length - k) / (18f / Spacing));
            float outer = track.HalfWidth + PitLaneWidth * Mathf.SmoothStep(0f, 1f, taper);
            Vector3 a = track.Center[i] + track.Right[i] * side * (track.HalfWidth - 0.05f) + Vector3.up * 0.004f;
            Vector3 b = track.Center[i] + track.Right[i] * side * outer + Vector3.up * 0.004f;
            int ia = builder.Add(side > 0 ? a : b, new Vector2(0f, k / 8f));
            int ib = builder.Add(side > 0 ? b : a, new Vector2(1f, k / 8f));
            if (previousA >= 0)
            {
                builder.Quad(0, previousA, previousB, ia, ib);
            }

            previousA = ia;
            previousB = ib;
        }

        AddMeshObject("Pit lane", root, builder, new[] { pitMaterial }, true);
    }

    // Puente: costados y parte de abajo del tablero, y pilares en los extremos.
    private static void BuildBridgeDeck(Track track)
    {
        Material grey = KitMaterial("grey");
        MeshBuilder builder = new MeshBuilder(1);
        for (int i = 0; i < track.Count; i++)
        {
            int next = track.Wrap(i + 1);
            if (!track.Span[i] || !track.Span[next])
            {
                continue;
            }

            float edge = track.HalfWidth + 0.8f;
            Vector3 la = track.Center[i] - track.Right[i] * edge, ra = track.Center[i] + track.Right[i] * edge;
            Vector3 lb = track.Center[next] - track.Right[next] * edge, rb = track.Center[next] + track.Right[next] * edge;
            Vector3 down = Vector3.up * 1.1f;
            // Debajo (mirando hacia abajo) y los dos costados.
            builder.Quad(0, builder.Add(ra - down, Vector2.zero), builder.Add(la - down, Vector2.right), builder.Add(rb - down, Vector2.up), builder.Add(lb - down, Vector2.one));
            builder.Quad(0, builder.Add(la - down, Vector2.zero), builder.Add(la + Vector3.up * 0.01f, Vector2.right), builder.Add(lb - down, Vector2.up), builder.Add(lb + Vector3.up * 0.01f, Vector2.one));
            builder.Quad(0, builder.Add(ra + Vector3.up * 0.01f, Vector2.zero), builder.Add(ra - down, Vector2.right), builder.Add(rb + Vector3.up * 0.01f, Vector2.up), builder.Add(rb - down, Vector2.one));
            // Arcén del puente (de la pista al muro), a la altura del asfalto.
            Vector3 lIn = track.Center[i] - track.Right[i] * track.HalfWidth, rIn = track.Center[i] + track.Right[i] * track.HalfWidth;
            Vector3 lInB = track.Center[next] - track.Right[next] * track.HalfWidth, rInB = track.Center[next] + track.Right[next] * track.HalfWidth;
            builder.Quad(0, builder.Add(la, Vector2.zero), builder.Add(lIn, Vector2.right), builder.Add(lb, Vector2.up), builder.Add(lInB, Vector2.one));
            builder.Quad(0, builder.Add(rIn, Vector2.zero), builder.Add(ra, Vector2.right), builder.Add(rInB, Vector2.up), builder.Add(rb, Vector2.one));
        }

        if (!builder.Empty)
        {
            AddMeshObject("Puente", root, builder, new[] { grey }, true);
        }
    }

    // Muros de hormigón a cada lado, dejando escapatoria (más donde hay grava) y sin cruzar otras partes de la pista.
    private static void BuildWalls(Track track)
    {
        Transform parent = new GameObject("Muros").transform;
        parent.SetParent(root, false);
        Material grey = KitMaterial("grey");
        Material red = KitMaterial("red");
        SpatialIndex index = new SpatialIndex(track.Center, 20f);
        foreach (int side in new[] { -1, 1 })
        {
            bool[] gravel = side < 0 ? track.GravelLeft : track.GravelRight;
            Vector3[] points = new Vector3[track.Count];
            bool[] valid = new bool[track.Count];
            for (int i = 0; i < track.Count; i++)
            {
                float distance;
                if (track.Span[i])
                {
                    distance = track.HalfWidth + 0.5f;
                }
                else if (track.InPit(i) && side == track.Def.PitSide)
                {
                    distance = track.HalfWidth + PitLaneWidth + 17f;
                }
                else
                {
                    distance = track.HalfWidth + KerbWidth + (gravel[i] ? GravelWidth + 1.5f : 4f);
                }

                Vector3 p = track.Center[i] + track.Right[i] * side * distance;
                points[i] = p;
                valid[i] = WallPointClear(track, index, i, p, distance);
            }

            MeshBuilder builder = new MeshBuilder(2);
            for (int i = 0; i < track.Count; i++)
            {
                int next = track.Wrap(i + 1);
                if (!valid[i] || !valid[next] || (points[next] - points[i]).magnitude > 3f * Spacing)
                {
                    continue;
                }

                AddWallSegment(builder, points[i], points[next], track.Right[i] * side, track.Right[next] * side);
            }

            if (!builder.Empty)
            {
                AddMeshObject(side < 0 ? "Muro izquierda" : "Muro derecha", parent, builder, new[] { grey, red }, true);
            }
        }
    }

    private static bool WallPointClear(Track track, SpatialIndex index, int own, Vector3 p, float distance)
    {
        foreach (int j in index.Near(p, distance + 2f))
        {
            Vector3 c = track.Center[j];
            if (Mathf.Abs(c.y - p.y) > 3.5f)
            {
                continue;   // otra altura (debajo o encima del puente)
            }

            int gap = Mathf.Abs(j - own);
            gap = Mathf.Min(gap, track.Count - gap);
            float flat = Flat(c - p).magnitude;
            float needed = gap < 40 ? distance - 0.6f : track.HalfWidth + KerbWidth + 1.5f;
            if (track.InPit(j) && gap >= 40)
            {
                needed += PitLaneWidth;
            }

            if (flat < needed)
            {
                return false;
            }
        }

        return true;
    }

    private static void AddWallSegment(MeshBuilder builder, Vector3 a, Vector3 b, Vector3 outA, Vector3 outB)
    {
        const float thickness = 0.5f, height = 1f, below = 1.2f;
        Vector3 aIn = a, aOut = a + outA * thickness, bIn = b, bOut = b + outB * thickness;
        Vector3 up = Vector3.up * height, down = Vector3.up * below;
        // Cara hacia la pista, cara de fuera y arriba (franja roja).
        builder.Quad(0, builder.Add(aIn - down, Vector2.zero), builder.Add(bIn - down, Vector2.right), builder.Add(aIn + up, Vector2.up), builder.Add(bIn + up, Vector2.one));
        builder.Quad(0, builder.Add(bOut - down, Vector2.zero), builder.Add(aOut - down, Vector2.right), builder.Add(bOut + up, Vector2.up), builder.Add(aOut + up, Vector2.one));
        builder.Quad(1, builder.Add(aIn + up, Vector2.zero), builder.Add(bIn + up, Vector2.right), builder.Add(aOut + up, Vector2.up), builder.Add(bOut + up, Vector2.one));
        // Las caras de dentro y fuera pueden quedar al revés según el lado: se duplican con la otra orientación.
        builder.Quad(0, builder.Add(bIn - down, Vector2.zero), builder.Add(aIn - down, Vector2.right), builder.Add(bIn + up, Vector2.up), builder.Add(aIn + up, Vector2.one));
        builder.Quad(0, builder.Add(aOut - down, Vector2.zero), builder.Add(bOut - down, Vector2.right), builder.Add(aOut + up, Vector2.up), builder.Add(bOut + up, Vector2.one));
        builder.Quad(1, builder.Add(bIn + up, Vector2.zero), builder.Add(aIn + up, Vector2.right), builder.Add(bOut + up, Vector2.up), builder.Add(aOut + up, Vector2.one));
    }

    // ---------- Terreno ----------

    private static float TerrainBase(Track track)
    {
        float sum = 0f;
        foreach (Vector3 c in track.Center)
        {
            sum += c.y;
        }

        return sum / track.Count;
    }

    // Altura del terreno en un punto: pegado a la pista cerca de ella (algo por debajo) y bajando o subiendo suave hacia
    // la altura media lejos de ella, con lomas suaves. El tablero del puente no cuenta (debajo sigue el terreno).
    private static float TerrainHeight(Track track, SpatialIndex index, float baseHeight, Vector3 p)
    {
        int nearest = -1;
        float best = float.MaxValue;
        foreach (int j in index.Near(p, 70f))
        {
            if (track.Span[j])
            {
                continue;
            }

            float d = Flat(track.Center[j] - p).sqrMagnitude;
            if (d < best)
            {
                best = d;
                nearest = j;
            }
        }

        float hills = (Mathf.PerlinNoise(p.x * 0.012f + 31.7f, p.z * 0.012f + 7.3f) - 0.5f) * 6f;
        if (nearest < 0)
        {
            return baseHeight + hills;
        }

        float distance = Mathf.Sqrt(best);
        Vector3 c = track.Center[nearest];
        float side = Vector3.Dot(p - c, track.Right[nearest]);
        int sideSign = side >= 0f ? 1 : -1;
        float flatZone = track.HalfWidth + KerbWidth + 2f;
        bool[] gravel = sideSign < 0 ? track.GravelLeft : track.GravelRight;
        if (gravel[nearest])
        {
            flatZone += GravelWidth;
        }

        if (track.InPit(nearest) && sideSign == track.Def.PitSide)
        {
            flatZone = track.HalfWidth + PitLaneWidth + 22f;
        }

        float near = c.y - 0.12f;
        if (distance <= flatZone)
        {
            return near;
        }

        float t = Mathf.SmoothStep(0f, 1f, (distance - flatZone) / 45f);
        return Mathf.Lerp(near, baseHeight + hills, t);
    }

    private static void BuildTerrain(Track track, GameObject grassTemplate)
    {
        const float step = 5f, margin = 160f;
        Bounds bounds = new Bounds(track.Center[0], Vector3.zero);
        foreach (Vector3 c in track.Center)
        {
            bounds.Encapsulate(c);
        }

        float minX = bounds.min.x - margin, minZ = bounds.min.z - margin;
        int nx = Mathf.CeilToInt((bounds.size.x + 2f * margin) / step) + 1;
        int nz = Mathf.CeilToInt((bounds.size.z + 2f * margin) / step) + 1;
        SpatialIndex index = new SpatialIndex(track.Center, 20f);
        float baseHeight = TerrainBase(track);
        MeshBuilder builder = new MeshBuilder(1);
        for (int z = 0; z < nz; z++)
        {
            for (int x = 0; x < nx; x++)
            {
                Vector3 p = new Vector3(minX + x * step, 0f, minZ + z * step);
                p.y = TerrainHeight(track, index, baseHeight, p);
                builder.Add(p, new Vector2(p.x / 10f, p.z / 10f));
            }
        }

        for (int z = 0; z < nz - 1; z++)
        {
            for (int x = 0; x < nx - 1; x++)
            {
                int a = z * nx + x;
                builder.Quad(0, a, a + 1, a + nx, a + nx + 1);
            }
        }

        AddMeshObject("Terreno", root, builder, new[] { KitMaterial("grass") }, true, grassTemplate);
        report.Add($"Terreno {nx}×{nz} puntos, altura media {baseHeight:F1} m");
    }

    // ---------- Líneas pintadas ----------

    private static void BuildMarkings(Track track)
    {
        Material white = KitMaterial("white");
        MeshBuilder builder = new MeshBuilder(1);
        // Línea de meta.
        AddPaint(builder, track, 0, 0f, track.HalfWidth - 0.1f, 0.8f);
        // Cajones de la parrilla (los mismos puestos que usa RaceGrid: dos columnas escalonadas cada 4,5 m).
        float columnOffset = track.HalfWidth * 0.5f;
        for (int slot = 0; slot < 10; slot++)
        {
            float along = -8f - slot * 4.5f + 1.6f;
            int i = track.Wrap(Mathf.RoundToInt(along / Spacing));
            float lateral = slot % 2 == 0 ? -columnOffset : columnOffset;
            AddPaint(builder, track, i, lateral, 1.1f, 0.25f);
        }

        // Línea que separa la pista del pit lane.
        int length = track.Wrap(track.PitEnd - track.PitStart);
        for (int k = 6; k < length - 6; k += 2)
        {
            int i = track.Wrap(track.PitStart + k);
            AddPaint(builder, track, i, track.Def.PitSide * (track.HalfWidth - 0.15f), 0.12f, 1.2f);
        }

        AddMeshObject("Pintura", root, builder, new[] { white }, false);
    }

    private static void AddPaint(MeshBuilder builder, Track track, int i, float lateral, float halfWidth, float length)
    {
        Vector3 forward = Vector3.Cross(track.Right[i], Vector3.up);
        Vector3 center = track.Center[i] + track.Right[i] * lateral + Vector3.up * 0.015f;
        Vector3 r = track.Right[i] * halfWidth, f = forward * (length * 0.5f);
        builder.Quad(0, builder.Add(center - r - f, Vector2.zero), builder.Add(center + r - f, Vector2.right), builder.Add(center - r + f, Vector2.up), builder.Add(center + r + f, Vector2.one));
    }

    // ---------- Decoración ----------

    private static void BuildDecoration(Track track)
    {
        Transform parent = new GameObject("Decoración").transform;
        parent.SetParent(root, false);
        SpatialIndex index = new SpatialIndex(track.Center, 20f);
        float baseHeight = TerrainBase(track);
        int side = track.Def.PitSide;

        // Garajes del pit lane, mirando a la pista.
        int garages = 0;
        for (int k = 10; k < Mathf.Min(track.Wrap(track.PitEnd - track.PitStart) - 8, 200); k += 9)
        {
            int i = track.Wrap(track.PitStart + k);
            Vector3 position = track.Center[i] + track.Right[i] * side * (track.HalfWidth + PitLaneWidth + 5.5f);
            position.y = track.Center[i].y - 0.1f;
            if (KeepClear(PlaceKit("pitsGarage", parent, position, -track.Right[i] * side, 8f, 9f), track, index))
            {
                garages++;
            }
        }

        // Gradas al otro lado de la recta de meta.
        for (int k = -50; k <= 40; k += 15)
        {
            int i = track.Wrap(k);
            Vector3 position = track.Center[i] - track.Right[i] * side * (track.HalfWidth + KerbWidth + 12f);
            position.y = TerrainHeight(track, index, baseHeight, position);
            KeepClear(PlaceKit("grandStandCovered", parent, position, track.Right[i] * side, 0f, 14f), track, index);
        }

        // Pórtico de salida sobre la meta, abarcando la pista y el pit lane (si no, una pata queda dentro del pit lane
        // y los coches que entran a boxes chocan con ella).
        Vector3 gantry = track.Center[0] + track.Right[0] * (side * PitLaneWidth * 0.5f) + Vector3.up * 0.01f;
        PlaceKit("overheadLights", parent, gantry, Vector3.Cross(track.Right[0], Vector3.up), 0f, track.Def.Width + PitLaneWidth + 4f, true);

        // Árboles (lejos de la pista y de los muros).
        System.Random random = new System.Random(track.Def.SceneName.GetHashCode());
        Bounds bounds = new Bounds(track.Center[0], Vector3.zero);
        foreach (Vector3 c in track.Center)
        {
            bounds.Encapsulate(c);
        }

        int trees = 0;
        for (int attempt = 0; attempt < 2500 && trees < 260; attempt++)
        {
            Vector3 p = new Vector3(
                Mathf.Lerp(bounds.min.x - 120f, bounds.max.x + 120f, (float)random.NextDouble()), 0f,
                Mathf.Lerp(bounds.min.z - 120f, bounds.max.z + 120f, (float)random.NextDouble()));
            float nearest = float.MaxValue;
            foreach (int j in index.Near(p, 40f))
            {
                nearest = Mathf.Min(nearest, Flat(track.Center[j] - p).magnitude);
            }

            if (nearest < track.HalfWidth + KerbWidth + GravelWidth + 9f)
            {
                continue;
            }

            p.y = TerrainHeight(track, index, baseHeight, p) - 0.2f;
            float height = Mathf.Lerp(6f, 11f, (float)random.NextDouble());
            Vector3 facing = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f) * Vector3.forward;
            if (PlaceKit(random.NextDouble() < 0.6 ? "treeLarge" : "treeSmall", parent, p, facing, 0f, 0f, false, height, random) != null)
            {
                trees++;
            }
        }

        report.Add($"Decoración: {garages} garajes, {trees} árboles, gradas y pórtico de salida");
    }

    // Quita el objeto si su huella (en planta) queda a menos de la anchura de la pista de algún punto de la línea central:
    // así nunca tapa otra parte del circuito (las eses junto a la recta, por ejemplo).
    private static bool KeepClear(GameObject instance, Track track, SpatialIndex index)
    {
        if (instance == null)
        {
            return false;
        }

        Bounds local = LocalBounds(instance);   // con los ejes del objeto, en metros
        float clearance = track.HalfWidth + KerbWidth + 1.5f;
        Vector3 middle = WorldBounds(instance).center;
        float reach = WorldBounds(instance).extents.magnitude + clearance;
        foreach (int j in index.Near(middle, reach))
        {
            Vector3 p = Vector3.Scale(instance.transform.InverseTransformPoint(track.Center[j]), instance.transform.localScale);
            float dx = Mathf.Max(0f, Mathf.Abs(p.x - local.center.x) - local.extents.x);
            float dz = Mathf.Max(0f, Mathf.Abs(p.z - local.center.z) - local.extents.z);
            if (Mathf.Sqrt(dx * dx + dz * dz) < clearance)
            {
                Object.DestroyImmediate(instance);
                return false;
            }
        }

        return true;
    }

    // Modelo para una pieza de decoración: el de GripArt si existe (con sus variantes, p. ej. treeLarge__2, elegidas con
    // 'random'), y si no el del kit de Kenney. PlaceKit coloca por la caja del modelo, así que da igual dónde tenga el pivote.
    private static GameObject LoadDecor(string model, System.Random random)
    {
        List<GameObject> variants = new List<GameObject>();
        GameObject main = AssetDatabase.LoadAssetAtPath<GameObject>(GripArtFolder + model + ".fbx");
        if (main != null)
        {
            variants.Add(main);
            for (int v = 2; v < 10; v++)
            {
                GameObject extra = AssetDatabase.LoadAssetAtPath<GameObject>(GripArtFolder + model + "__" + v + ".fbx");
                if (extra == null)
                {
                    break;
                }

                variants.Add(extra);
            }
        }

        if (variants.Count == 0)
        {
            return AssetDatabase.LoadAssetAtPath<GameObject>(KitFolder + model + ".fbx");
        }

        return variants[random != null ? random.Next(variants.Count) : 0];
    }

    // Coloca un modelo de decoración. Escala para que mida 'depth' de fondo, 'width' de ancho o 'height' de alto (el primero que no sea 0).
    private static GameObject PlaceKit(string model, Transform parent, Vector3 position, Vector3 facing, float depth, float width, bool alignCenter = false, float height = 0f, System.Random random = null)
    {
        GameObject asset = LoadDecor(model, random);
        if (asset == null)
        {
            return null;
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        facing.y = 0f;
        // Los modelos del kit tienen el frente en -Z: se gira para que ese lado mire hacia 'facing'.
        instance.transform.rotation = Quaternion.LookRotation(facing.sqrMagnitude > 0.001f ? -facing.normalized : Vector3.back, Vector3.up);
        instance.transform.position = position;
        Bounds local = LocalBounds(instance);
        float scale = 1f;
        if (height > 0f && local.size.y > 0.01f)
        {
            scale = height / local.size.y;
        }
        else if (depth > 0f && local.size.z > 0.01f)
        {
            scale = depth / local.size.z;
        }
        else if (width > 0f && local.size.x > 0.01f)
        {
            scale = width / local.size.x;
        }

        instance.transform.localScale = Vector3.one * scale;
        Bounds world = WorldBounds(instance);
        Vector3 offset = position - new Vector3(world.center.x, world.min.y, world.center.z);
        if (!alignCenter)
        {
            offset = new Vector3(offset.x, position.y - world.min.y, offset.z);
        }

        instance.transform.position += offset;
        instance.isStatic = true;
        return instance;
    }

    private static Bounds LocalBounds(GameObject instance)
    {
        Quaternion rotation = instance.transform.rotation;
        Vector3 position = instance.transform.position;
        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        Bounds bounds = WorldBounds(instance);
        instance.transform.SetPositionAndRotation(position, rotation);
        return bounds;
    }

    private static Bounds WorldBounds(GameObject instance)
    {
        Bounds bounds = new Bounds(instance.transform.position, Vector3.zero);
        bool any = false;
        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>())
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

        return bounds;
    }

    // ---------- Coches, meta, boxes ----------

    private static void PlaceGameplay(Track track)
    {
        Vector3 forward = Vector3.Cross(track.Right[0], Vector3.up);
        GameObject meta = FindRoot("Meta");
        if (meta != null)
        {
            meta.transform.SetPositionAndRotation(track.Center[0] + Vector3.up * 3f, Quaternion.LookRotation(forward));
            meta.transform.localScale = new Vector3(track.Def.Width + PitLaneWidth * 2f + 4f, 8f, 1.5f);
        }

        // Los dos coches de la escena, uno al lado del otro: RaceGrid saca de aquí la pole y las dos columnas.
        int carIndex = track.Wrap(Mathf.RoundToInt(-8f / Spacing));
        float columnOffset = track.HalfWidth * 0.5f;
        PlaceCar("Coche", track, carIndex, -columnOffset);
        PlaceCar("CocheIA", track, carIndex, columnOffset);

        GameObject pits = FindRoot("PitStopManager");
        if (pits != null)
        {
            int box = track.Wrap(track.PitBox), exit = track.Wrap(track.PitExit);
            float lateral = track.Def.PitSide * (track.HalfWidth + PitLaneWidth * 0.5f);
            Vector3 boxPoint = track.Center[box] + track.Right[box] * lateral;
            Vector3 exitPoint = track.Center[exit] + track.Right[exit] * lateral;
            pits.transform.SetPositionAndRotation(boxPoint, Quaternion.identity);
            SerializedObject data = new SerializedObject(pits.GetComponent<PitStopManager>());
            data.FindProperty("entryZoneLocalPosition").vector3Value = Vector3.zero;
            data.FindProperty("exitZoneLocalPosition").vector3Value = exitPoint - boxPoint;
            data.FindProperty("zoneSize").vector3Value = new Vector3(PitLaneWidth * 0.8f, 4f, 7f);
            data.FindProperty("pitLaneHalfWidth").floatValue = PitLaneWidth * 0.5f + 1f;
            data.ApplyModifiedPropertiesWithoutUndo();
            report.Add($"Boxes: parada en {boxPoint}, salida en {exitPoint}");
        }

        foreach (RaceHudController hud in Object.FindObjectsByType<RaceHudController>(FindObjectsInactive.Include))
        {
            SerializedObject data = new SerializedObject(hud);
            SerializedProperty circuit = data.FindProperty("circuitName");
            if (circuit != null)
            {
                circuit.stringValue = track.Def.DisplayName;
                data.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }

    private static void PlaceCar(string name, Track track, int index, float lateral)
    {
        GameObject car = FindRoot(name);
        if (car == null)
        {
            return;
        }

        Vector3 forward = Vector3.Cross(track.Right[index], Vector3.up);
        Vector3 position = track.Center[index] + track.Right[index] * lateral + Vector3.up * 1f;
        Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);   // igual que CircuitBuilder

        car.transform.SetPositionAndRotation(position, rotation);
        Rigidbody body = car.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.position = position;
            body.rotation = rotation;
        }
    }

    // ---------- Utilidades ----------

    private static Material KitMaterial(string materialName)
    {
        if (kitMaterials.TryGetValue(materialName, out Material cached))
        {
            return cached;
        }

        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { KitFolder.TrimEnd('/') }))
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(guid)))
            {
                if (asset is Material material && material.name == materialName)
                {
                    kitMaterials[materialName] = material;
                    return material;
                }
            }
        }

        Material fallback = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = materialName };
        kitMaterials[materialName] = fallback;
        report.Add($"Aviso: no se encontró el material '{materialName}' del kit; se usa uno gris.");
        return fallback;
    }

    private static GameObject FindRoot(string name)
    {
        foreach (GameObject rootObject in SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (rootObject.name == name)
            {
                return rootObject;
            }
        }

        return null;
    }

    private static void AddToBuildSettings(string path)
    {
        List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (scenes.Exists(s => s.path == path))
        {
            return;
        }

        scenes.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static string OutlineString(Track track)
    {
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        for (int i = 0; i < track.Count; i += 6)
        {
            if (text.Length > 0)
            {
                text.Append(' ');
            }

            text.Append(track.Center[i].x.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
                .Append(track.Center[i].z.ToString("F1", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    // Búsqueda rápida de los puntos de la línea central cerca de una posición (rejilla en planta).
    private sealed class SpatialIndex
    {
        private readonly Dictionary<Vector2Int, List<int>> cells = new Dictionary<Vector2Int, List<int>>();
        private readonly float cellSize;

        public SpatialIndex(Vector3[] points, float size)
        {
            cellSize = size;
            for (int i = 0; i < points.Length; i++)
            {
                Vector2Int key = Key(points[i]);
                if (!cells.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    cells[key] = list;
                }

                list.Add(i);
            }
        }

        private Vector2Int Key(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / cellSize), Mathf.FloorToInt(p.z / cellSize));

        public IEnumerable<int> Near(Vector3 p, float radius)
        {
            int r = Mathf.CeilToInt(radius / cellSize);
            Vector2Int center = Key(p);
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dz = -r; dz <= r; dz++)
                {
                    if (cells.TryGetValue(new Vector2Int(center.x + dx, center.y + dz), out List<int> list))
                    {
                        foreach (int i in list)
                        {
                            yield return i;
                        }
                    }
                }
            }
        }
    }
}
