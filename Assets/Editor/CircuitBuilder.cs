using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Construye un circuito completo con el Racing Kit de Kenney en una escena nueva (copia de CIrcuito1 con los coches,
// la cámara, el HUD y los boxes, pero con otra pista): recta de salida con pit lane, parrilla y semáforo,
// curvas con pianos, escapatorias de grava y muros, una subida con puente, gradas, garajes, paddock y decoración.
//
// Todo el trazado se calcula en "casillas" del kit (cada pieza mide 1×1, 2×2 o 3×3 casillas) como una tortuga:
// cada pieza se coloca de forma que su entrada coincida con la salida de la anterior.
public static class CircuitBuilder
{
    public const string NewScenePath = "Assets/Scenes/Circuito2.unity";
    private const string SourceScenePath = "Assets/Scenes/CIrcuito1.unity";
    private const string KitFolder = "Assets/Assets/kenney_racing-kit/Models/FBX format/";
    private const string TrackRootName = "Circuito Kenney";

    // Conversión de casillas del kit a Unity (se mide al empezar con una pieza de muestra).
    private static float tile = 10f;
    private static float signX = 1f;
    private static float signZ = 1f;

    private static Transform root;
    private static readonly Dictionary<string, Rect> footprints = new Dictionary<string, Rect>();
    private static readonly List<Vector2> lanePoints = new List<Vector2>();
    private static readonly List<Rect> reserved = new List<Rect>();
    private static readonly List<string> report = new List<string>();
    private static readonly HashSet<string> usedModels = new HashSet<string>();
    private static readonly List<GameObject> sandTraps = new List<GameObject>();

    private struct Port
    {
        public Vector2 position;
        public Vector2 outward;
        public float height;
    }

    private sealed class Spec
    {
        public string model;
        public Port[] ports;
    }

    private struct State
    {
        public Vector2 position;
        public Vector2 direction;
        public float height;
    }

    [MenuItem("Grip/Circuitos/Crear circuito completo con el kit de Kenney")]
    private static void CreateFromMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(NewScenePath) != null
            && !EditorUtility.DisplayDialog("Circuito nuevo", $"Ya existe {NewScenePath}. ¿Rehacerlo?", "Rehacer", "Cancelar"))
        {
            return;
        }

        bool ok = Build(out string message);
        if (ok)
        {
            Debug.Log(message);
        }
        else
        {
            EditorUtility.DisplayDialog("Circuito nuevo", message, "OK");
        }
    }

    public static bool Build(out string message)
    {
        report.Clear();
        lanePoints.Clear();
        reserved.Clear();
        footprints.Clear();
        usedModels.Clear();
        sandTraps.Clear();

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScenePath) == null)
        {
            message = $"No se encuentra {SourceScenePath}.";
            return false;
        }

        // 1. Escena nueva: copia de CIrcuito1 (coches, cámara, HUD, boxes, luz) sin su pista.
        AssetDatabase.DeleteAsset(NewScenePath);
        AssetDatabase.CopyAsset(SourceScenePath, NewScenePath);
        Scene scene = EditorSceneManager.OpenScene(NewScenePath, OpenSceneMode.Single);

        WheelSurface grassSettings = null;
        foreach (WheelSurface surface in Object.FindObjectsByType<WheelSurface>())
        {
            grassSettings = surface;
            break;
        }

        GameObject grassTemplate = null;
        if (grassSettings != null)
        {
            grassTemplate = new GameObject("PlantillaCesped");
            EditorUtility.CopySerialized(grassSettings, grassTemplate.AddComponent<WheelSurface>());
        }

        foreach (string name in new[] { "Circuito", "CespedPrueba", "CespedPrueba (1)", "RacingLine", "WayPoints", "Trazadas IA", "CochePrueba (antiguo)" })
        {
            foreach (GameObject candidate in FindRootObjects(scene, name))
            {
                Object.DestroyImmediate(candidate);
            }
        }

        root = new GameObject(TrackRootName).transform;

        // 2. Colisiones en todas las piezas del kit que se van a usar, y medida de las piezas.
        if (!Calibrate(out string calibrationError))
        {
            message = calibrationError;
            return false;
        }

        // 3. Pista.
        State finish;
        if (!BuildTrack(out State pitBox, out State pitExit, out finish, out string trackError))
        {
            message = trackError;
            return false;
        }

        // 4. Decoración.
        BuildDecoration(grassTemplate);
        if (grassTemplate != null)
        {
            Object.DestroyImmediate(grassTemplate);
        }

        // 5. Meta, coches y boxes en su sitio.
        Physics.SyncTransforms();
        PlaceGameplay(finish, pitBox, pitExit);

        // 6. Trazadas de la IA sobre la pista nueva.
        Physics.SyncTransforms();
        bool lines = RacingLineMenu.CreateAutomaticLines(out string linesMessage);
        report.Add(lines ? linesMessage : "No se pudieron crear las trazadas de la IA: " + linesMessage);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AddToBuildSettings(NewScenePath);

        message = $"Circuito nuevo guardado en {NewScenePath}.\n" + string.Join("\n", report);
        return true;
    }

    // ---------- Medida de las piezas ----------

    // Una pieza de muestra dice cuánto mide una casilla en Unity y si el importador ha girado o reflejado los ejes.
    private static bool Calibrate(out string error)
    {
        error = null;
        GameObject probe = Spawn("roadCornerLarge", Vector2.zero, 0f, 0f, false, null);
        if (probe == null)
        {
            error = "No se encuentra el kit de Kenney en " + KitFolder;
            return false;
        }

        probe.transform.position = new Vector3(0f, -400f, 0f);
        Physics.SyncTransforms();
        Bounds bounds = RendererBounds(probe);
        tile = Mathf.Max(bounds.size.x, bounds.size.z) / 2f;

        // En la pieza de curva grande: (-0.5, 0.1) y (-1.9, 1.5) son asfalto; (-0.1, 1.9) y (-1.9, 0.1) no.
        Vector2[] road = { new Vector2(-0.5f, 0.1f), new Vector2(-1.9f, 1.5f) };
        Vector2[] notRoad = { new Vector2(-0.1f, 1.9f), new Vector2(-1.9f, 0.1f) };
        bool found = false;
        foreach (float candidateX in new[] { 1f, -1f })
        {
            foreach (float candidateZ in new[] { 1f, -1f })
            {
                bool matches = true;
                foreach (Vector2 p in road)
                {
                    matches &= IsRoadAt(new Vector3(candidateX * p.x * tile, -400f, candidateZ * p.y * tile));
                }

                foreach (Vector2 p in notRoad)
                {
                    matches &= !IsRoadAt(new Vector3(candidateX * p.x * tile, -400f, candidateZ * p.y * tile));
                }

                if (matches && !found)
                {
                    signX = candidateX;
                    signZ = candidateZ;
                    found = true;
                }
            }
        }

        Object.DestroyImmediate(probe);
        if (!found)
        {
            error = "No se pudo medir cómo están orientadas las piezas del kit.";
            return false;
        }

        report.Add($"Casilla del kit = {tile:F2} m (ejes {(signX > 0 ? "+" : "-")}X {(signZ > 0 ? "+" : "-")}Z)");
        return true;
    }

    private static bool IsRoadAt(Vector3 point)
    {
        foreach (RaycastHit hit in Physics.RaycastAll(point + Vector3.up * 5f, Vector3.down, 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (MaterialName(hit).Contains("road"))
            {
                return true;
            }
        }

        return false;
    }

    private static string MaterialName(RaycastHit hit)
    {
        MeshCollider meshCollider = hit.collider as MeshCollider;
        Renderer surfaceRenderer = hit.collider.GetComponent<Renderer>();
        if (meshCollider == null || meshCollider.sharedMesh == null || surfaceRenderer == null || hit.triangleIndex < 0)
        {
            return "";
        }

        Mesh mesh = meshCollider.sharedMesh;
        int index = hit.triangleIndex * 3;
        Material[] materials = surfaceRenderer.sharedMaterials;
        for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
        {
            UnityEngine.Rendering.SubMeshDescriptor sub = mesh.GetSubMesh(i);
            if (index >= sub.indexStart && index < sub.indexStart + sub.indexCount)
            {
                return materials[i] != null ? materials[i].name.ToLowerInvariant() : "";
            }
        }

        return "";
    }

    // ---------- Pista ----------

    private static Spec Straight(string model, float length, float laneX = -0.5f, float startHeight = 0f, float endHeight = 0f)
    {
        return new Spec
        {
            model = model,
            ports = new[]
            {
                new Port { position = new Vector2(laneX, 0f), outward = new Vector2(0f, -1f), height = startHeight },
                new Port { position = new Vector2(laneX, length), outward = new Vector2(0f, 1f), height = endHeight },
            },
        };
    }

    // Curva de n×n casillas: entra por el centro de la primera casilla de abajo y sale por el lateral, girando 90°.
    private static Spec Corner(string model, int size)
    {
        return new Spec
        {
            model = model,
            ports = new[]
            {
                new Port { position = new Vector2(-0.5f, 0f), outward = new Vector2(0f, -1f) },
                new Port { position = new Vector2(-size, size - 0.5f), outward = new Vector2(-1f, 0f) },
            },
        };
    }

    // Entrada al pit lane: un carril abajo; arriba, el carril de la pista y el del pit lane al lado.
    private static readonly Spec PitEntry = new Spec
    {
        model = "roadPitEntry",
        ports = new[]
        {
            new Port { position = new Vector2(-0.5f, 0f), outward = new Vector2(0f, -1f) },
            new Port { position = new Vector2(-0.5f, 2f), outward = new Vector2(0f, 1f) },
            new Port { position = new Vector2(-1.5f, 2f), outward = new Vector2(0f, 1f) },
        },
    };

    private static bool BuildTrack(out State pitBox, out State pitExit, out State finish, out string error)
    {
        State state = new State { position = Vector2.zero, direction = Vector2.up, height = 0f };

        // Recta de salida hacia el norte: entrada al pit lane, parrilla, meta, salida del pit lane.
        state = Place(PitEntry, 0, 1, state, false, out float pitTheta, out Vector2 pitT, out float pitY);
        State pitLane = PortState(PitEntry.ports[2], false, pitTheta, pitT, pitY);
        for (int i = 0; i < 3; i++)
        {
            state = Place(Straight("roadStartPositions", 2f), 0, 1, state);
        }

        finish = state;
        finish.position += finish.direction * 1f;
        state = Place(Straight("roadStart", 2f, -0.63f), 0, 1, state);
        for (int i = 0; i < 3; i++)
        {
            state = Place(Straight("roadStraightLong", 2f), 0, 1, state);
        }

        // Salida del pit lane: la misma pieza reflejada y del revés, entrando por el lado de dos carriles.
        State beforeMerge = state;
        state = Place(PitEntry, 1, 0, state, true, out float mergeTheta, out Vector2 mergeT, out float mergeY);
        State pitLaneEnd = PortState(PitEntry.ports[2], true, mergeTheta, mergeT, mergeY);

        // Pit lane: de la entrada a la salida, con boxes en el centro.
        pitBox = pitLane;
        pitExit = pitLane;
        int pitLength = Mathf.RoundToInt(Vector2.Distance(pitLane.position, pitLaneEnd.position));
        for (int i = 0; i < pitLength; i++)
        {
            bool garage = i >= 3 && i < 9;
            if (i == 6)
            {
                pitBox = pitLane;
            }

            if (i == pitLength - 2)
            {
                pitExit = pitLane;
            }

            pitLane = Place(Straight(garage ? "roadPitGarage" : "roadPitStraight", 1f), 0, 1, pitLane);
        }

        if (Vector2.Distance(pitLane.position, pitLaneEnd.position) > 0.01f)
        {
            error = $"El pit lane no encaja ({pitLane.position} frente a {pitLaneEnd.position}).";
            return false;
        }

        // Resto de la vuelta (en el sentido de las agujas del reloj).
        state = CornerStep("roadCornerLarger", 3, true, state, "roadCornerLargerBorder", "roadCornerLargerSand", "roadCornerLargerBorderInner");
        state = Straights(state, 3);
        state = CornerStep("roadCornerLarge", 2, true, state, "roadCornerLargeWall", "roadCornerLargeBorderInner");
        state = Straights(state, 2);
        state = CornerStep("roadCornerLarge", 2, false, state, "roadCornerLargeBorder", "roadCornerLargeBorderInner");
        state = Straights(state, 1);
        state = CornerStep("roadCornerLarge", 2, true, state, "roadCornerLargeBorder", "roadCornerLargeSand", "roadCornerLargeBorderInner");

        // Recta de atrás con subida: rampa, puente y bajada.
        state = Place(Straight("roadRampLong", 2f, -0.5f, 0f, 0.5f), 0, 1, state);
        state = Place(Straight("roadStraightBridge", 1f, -0.5f, 0.5f, 0.5f), 0, 1, state);
        state = Place(Straight("roadStraightBridge", 1f, -0.5f, 0.5f, 0.5f), 0, 1, state);
        state = Place(Straight("roadRampLong", 2f, -0.5f, 0f, 0.5f), 1, 0, state);
        state = Straights(state, 3);

        state = CornerStep("roadCornerLarger", 3, true, state, "roadCornerLargerWall", "roadCornerLargerBorderInner");
        state = Straights(state, 5);
        state = CornerStep("roadCornerLarger", 3, true, state, "roadCornerLargerBorder", "roadCornerLargerBorderInner");

        if (Vector2.Distance(state.position, Vector2.zero) > 0.01f || Vector2.Dot(state.direction, Vector2.up) < 0.99f || Mathf.Abs(state.height) > 0.01f)
        {
            error = $"La vuelta no cierra: termina en {state.position} mirando a {state.direction} (altura {state.height}).";
            return false;
        }

        report.Add($"Pista cerrada: {lanePoints.Count} puntos de recorrido, pit lane de {pitLength} casillas");
        error = null;
        return true;
    }

    private static State Straights(State state, int longPieces)
    {
        for (int i = 0; i < longPieces; i++)
        {
            state = Place(Straight("roadStraightLong", 2f), 0, 1, state);
        }

        return state;
    }

    // Curva: entrando por un lado gira a la izquierda, por el otro a la derecha. Los adornos (pianos, grava, muros)
    // son piezas aparte que van en el mismo sitio que la curva.
    private static State CornerStep(string model, int size, bool right, State state, params string[] overlays)
    {
        Spec spec = Corner(model, size);
        State start = state;
        State end = Place(spec, right ? 1 : 0, right ? 0 : 1, state, false, out float theta, out Vector2 t, out float y, overlays);

        // Puntos del arco para saber dónde está la pista (para no poner árboles encima).
        Vector2 turn = right ? new Vector2(start.direction.y, -start.direction.x) : new Vector2(-start.direction.y, start.direction.x);
        Vector2 center = start.position + turn * (size - 0.5f);
        for (int i = 1; i <= 8; i++)
        {
            float angle = i / 8f * 90f * (right ? 1f : -1f);
            lanePoints.Add(center + Rotate(start.position - center, angle));
        }

        reserved.Add(RectFromPoints(start.position, end.position, size - 0.5f));
        return end;
    }

    private static State PortState(Port port, bool mirror, float theta, Vector2 t, float y)
    {
        Port p = MirrorPort(port, mirror);
        return new State { position = Rotate(p.position, theta) + t, direction = Rotate(p.outward, theta), height = y + p.height };
    }

    private static State Place(Spec spec, int entry, int exit, State state, bool mirror = false)
    {
        return Place(spec, entry, exit, state, mirror, out _, out _, out _);
    }

    // Coloca una pieza para que su entrada coincida con la salida de la anterior. Devuelve dónde acaba.
    private static State Place(Spec spec, int entry, int exit, State state, bool mirror, out float theta, out Vector2 t, out float y, params string[] overlays)
    {
        Port entryPort = MirrorPort(spec.ports[entry], mirror);
        Port exitPort = MirrorPort(spec.ports[exit], mirror);
        theta = Mathf.Round((Angle(state.direction) - Angle(-entryPort.outward)) / 90f) * 90f;
        t = state.position - Rotate(entryPort.position, theta);
        y = state.height - entryPort.height;

        Spawn(spec.model, t, theta, y, mirror, root);
        foreach (string overlay in overlays)
        {
            Spawn(overlay, t, theta, y, mirror, root);
        }

        State next = new State
        {
            position = Rotate(exitPort.position, theta) + t,
            direction = Rotate(exitPort.outward, theta),
            height = y + exitPort.height,
        };

        int samples = Mathf.CeilToInt(Vector2.Distance(state.position, next.position) * 2f);
        for (int i = 1; i <= samples; i++)
        {
            lanePoints.Add(Vector2.Lerp(state.position, next.position, (float)i / samples));
        }

        return next;
    }

    private static Port MirrorPort(Port port, bool mirror)
    {
        if (mirror)
        {
            port.position.x = -port.position.x;
            port.outward.x = -port.outward.x;
        }

        return port;
    }

    // ---------- Decoración ----------

    private static void BuildDecoration(GameObject grassTemplate)
    {
        Vector2 north = Vector2.up, south = Vector2.down, east = Vector2.right, west = Vector2.left;

        // Gradas frente a los boxes, al otro lado de la recta de salida, con muro delante.
        string[] mainStands = { "grandStand", "grandStandCovered", "grandStandCovered", "grandStandCovered", "grandStandAwning",
            "grandStandAwning", "grandStandCovered", "grandStandCovered", "grandStandCovered", "grandStand" };
        for (int i = 0; i < mainStands.Length; i++)
        {
            Decor(mainStands[i], new Vector2(0.65f, 3f + i), west);
        }

        for (int z = 1; z < 17; z++)
        {
            // A 1,5 m del borde del asfalto: más cerca, los coches lo rozaban al ir por fuera de la recta.
            Decor("barrierWall", new Vector2(0.5f, z), west);
        }

        // Boxes: garajes y oficinas mirando al pit lane, y el paddock detrás con carpas y equipos.
        string[] pits = { "pitsOffice", "pitsGarageClosed", "pitsGarage", "pitsGarage", "pitsGarage", "pitsGarage", "pitsGarage", "pitsGarage", "pitsGarageClosed", "pitsOffice" };
        for (int i = 0; i < pits.Length; i++)
        {
            Decor(pits[i], new Vector2(-2.55f, 3f + i), east);
        }

        Decor("tentLong", new Vector2(-5.2f, 3.5f), east);
        Decor("tentClosedLong", new Vector2(-5.2f, 7f), east);
        Decor("tent", new Vector2(-4.4f, 10.5f), east);
        Decor("tentClosed", new Vector2(-4.4f, 12f), east);
        DecorAt("radarEquipment", new Vector2(-3.4f, 14.2f), east);
        DecorAt("flagGreen", new Vector2(-3.1f, 2.4f), east);
        DecorAt("flagRed", new Vector2(-3.1f, 13.6f), east);
        DecorAt("flagTankco", new Vector2(-6.0f, 9.5f), east);
        DecorAt("lightPostModern", new Vector2(-3.2f, 6f), east);
        DecorAt("lightPostModern", new Vector2(-3.2f, 10f), east);

        // Semáforo de salida sobre la parrilla y banderas a cuadros en la meta.
        DecorAt("overheadLights", new Vector2(0f, 8.05f), south);
        DecorAt("flagCheckers", new Vector2(-0.48f, 9f), east);
        DecorAt("flagCheckers", new Vector2(0.52f, 9f), west);

        // Gradas en la recta de atrás (sur) y en la recta norte, mirando a la pista.
        for (int i = 0; i < 8; i++)
        {
            Decor(i % 3 == 1 ? "grandStand" : "grandStandCovered", new Vector2(4f + i, -4.2f), north);
            Decor("barrierWall", new Vector2(4f + i, -3.12f), north);
        }

        for (int i = 0; i < 5; i++)
        {
            Decor(i == 2 ? "grandStandAwning" : "grandStand", new Vector2(3.5f + i, 21.15f), south);
            Decor("barrierWall", new Vector2(3.5f + i, 21.0f), south);
        }

        // Recta este (la de la subida): vallas, vallas publicitarias y focos.
        for (int z = 0; z < 12; z++)
        {
            Decor("fenceStraight", new Vector2(15.55f, z), west);
        }

        Decor("billboard", new Vector2(16.1f, 1.5f), west);
        Decor("billboardDouble_exclusive", new Vector2(16.1f, 9f), west);
        Decor("billboardLow", new Vector2(16.1f, 4.2f), west);
        DecorAt("lightPostLarge", new Vector2(14.3f, 3f), east);
        DecorAt("lightPostLarge", new Vector2(14.3f, 10f), east);

        // Curvas: torres con banderolas, cámara de TV y conos.
        DecorAt("bannerTowerGreen", new Vector2(-0.6f, 21.4f), south);
        DecorAt("bannerTowerRed", new Vector2(15.9f, -3.3f), north);
        DecorAt("bannerTowerGreen", new Vector2(-0.7f, -3.3f), north);
        DecorAt("bannerTowerRed", new Vector2(10.9f, 20.3f), west);
        DecorAt("camera_exclusive", new Vector2(9.2f, 21.3f), south);
        DecorAt("camera_exclusive", new Vector2(16.0f, 12.5f), west);
        for (int i = 0; i < 5; i++)
        {
            DecorAt("pylon", new Vector2(11.4f + i * 0.25f, 14.4f), north);
        }

        // En la parte llana de la recta (no encima del puente, donde chocaría con los coches).
        DecorAt("overhead", new Vector2(15f, 3f), north);
        DecorAt("billboardLower", new Vector2(9f, 16.8f), south);
        DecorAt("billboardLower", new Vector2(6f, 16.8f), south);

        // Carpas y gente en el interior, detrás de las gradas.
        Decor("tentRoof", new Vector2(2.2f, 4f), west);
        Decor("tentRoofDouble", new Vector2(2.2f, 8f), west);
        Decor("tentRoof", new Vector2(2.2f, 12f), west);

        // Césped que cubre todo, con el agarre de hierba que tenía CIrcuito1.
        Rect area = TrackArea();
        area.xMin -= 6f;
        area.yMin -= 6f;
        area.xMax += 6f;
        area.yMax += 6f;
        GameObject grass = Spawn("grass", Vector2.zero, 0f, -0.012f, false, root);
        Rect grassLocal = Footprint("grass");
        grass.transform.localScale = new Vector3(area.width / grassLocal.width, 1f, area.height / grassLocal.height);
        Vector2 grassMin = MinCorner(grassLocal, 0f);
        Vector2 offset = area.min - new Vector2(grassMin.x * area.width / grassLocal.width, grassMin.y * area.height / grassLocal.height);
        grass.transform.localPosition = ToWorld(offset, -0.012f);
        grass.name = "Cesped";
        if (grassTemplate != null)
        {
            EditorUtility.CopySerialized(grassTemplate.GetComponent<WheelSurface>(), grass.AddComponent<WheelSurface>());
        }

        // Escapatorias de grava: como la hierba pero frenan más y agarran menos.
        foreach (GameObject sand in sandTraps)
        {
            WheelSurface surface = sand.AddComponent<WheelSurface>();
            if (grassTemplate != null)
            {
                EditorUtility.CopySerialized(grassTemplate.GetComponent<WheelSurface>(), surface);
            }

            SerializedObject data = new SerializedObject(surface);
            data.FindProperty("surfaceName").stringValue = "Grava";
            data.FindProperty("gripMultiplier").floatValue = 0.35f;
            data.FindProperty("rollingResistance").floatValue = Mathf.Min(2f, Mathf.Max(0.8f, data.FindProperty("rollingResistance").floatValue * 1.6f));
            data.FindProperty("roughness").floatValue = Mathf.Max(0.6f, data.FindProperty("roughness").floatValue);
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        // Árboles por fuera de la pista y de las zonas ocupadas.
        int trees = 0;
        System.Random random = new System.Random(7);
        for (float x = area.xMin + 0.5f; x < area.xMax; x += 1.35f)
        {
            for (float z = area.yMin + 0.5f; z < area.yMax; z += 1.35f)
            {
                Vector2 p = new Vector2(x + (float)random.NextDouble() * 0.8f - 0.4f, z + (float)random.NextDouble() * 0.8f - 0.4f);
                if (random.NextDouble() > 0.45 || DistanceToTrack(p) < 1.6f || IsReserved(p))
                {
                    continue;
                }

                GameObject tree = DecorAt(random.NextDouble() < 0.6 ? "treeLarge" : "treeSmall", p, Rotate(Vector2.up, (float)random.NextDouble() * 360f));
                float size = 0.8f + (float)random.NextDouble() * 0.5f;
                tree.transform.localScale *= size;
                trees++;
            }
        }

        report.Add($"Decoración: {root.childCount} objetos (de ellos {trees} árboles)");
    }

    // Objeto decorativo con su frente (el lado -Z del modelo) mirando hacia 'facing' y su huella empezando en 'min'.
    private static GameObject Decor(string model, Vector2 min, Vector2 facing)
    {
        float theta = Angle(facing) - 180f;
        Rect local = Footprint(model);
        Vector2 t = min - MinCorner(local, theta);
        GameObject placed = Spawn(model, t, theta, 0f, false, root);
        Vector2 size = RotatedSize(local, theta);
        reserved.Add(new Rect(min, size));
        return placed;
    }

    // Igual pero colocando el centro de la huella en 'center'.
    private static GameObject DecorAt(string model, Vector2 center, Vector2 facing)
    {
        float theta = Angle(facing) - 180f;
        Rect local = Footprint(model);
        Vector2 t = center - Rotate(local.center, theta);
        GameObject placed = Spawn(model, t, theta, 0f, false, root);
        reserved.Add(new Rect(center - Vector2.one * 0.3f, Vector2.one * 0.6f));
        return placed;
    }

    // ---------- Coches, meta y boxes ----------

    private static void PlaceGameplay(State finish, State pitBox, State pitExit)
    {
        Vector3 raceDirection = ToWorldDirection(finish.direction);

        GameObject meta = FindRoot("Meta");
        if (meta != null)
        {
            Vector3 line = ToWorld(finish.position, 0f);
            meta.transform.SetPositionAndRotation(SurfacePoint(line) + Vector3.up * 3f, Quaternion.LookRotation(raceDirection));
            meta.transform.localScale = new Vector3(tile * 1.1f, 8f, 1.5f);
            report.Add($"Meta en {meta.transform.position}");
        }

        // Parrilla: el jugador delante a la izquierda y la IA detrás a la derecha.
        PlaceCar("Coche", finish.position + finish.direction * -2.3f + Perpendicular(finish.direction) * -0.17f, raceDirection);
        PlaceCar("CocheIA", finish.position + finish.direction * -3.4f + Perpendicular(finish.direction) * 0.17f, raceDirection);

        GameObject pits = FindRoot("PitStopManager");
        if (pits != null)
        {
            Vector3 box = SurfacePoint(ToWorld(pitBox.position + pitBox.direction * 0.5f, 0f));
            Vector3 exit = SurfacePoint(ToWorld(pitExit.position + pitExit.direction * 0.5f, 0f));
            pits.transform.SetPositionAndRotation(box, Quaternion.identity);
            SerializedObject data = new SerializedObject(pits.GetComponent<PitStopManager>());
            data.FindProperty("entryZoneLocalPosition").vector3Value = Vector3.zero;
            data.FindProperty("exitZoneLocalPosition").vector3Value = exit - box;
            data.FindProperty("zoneSize").vector3Value = new Vector3(tile * 0.8f, 4f, tile * 0.8f);
            data.ApplyModifiedPropertiesWithoutUndo();
            report.Add($"Boxes: parada en {box}, salida en {exit}");
        }
    }

    private static void PlaceCar(string name, Vector2 position, Vector3 direction)
    {
        GameObject car = FindRoot(name);
        if (car == null)
        {
            return;
        }

        Vector3 ground = SurfacePoint(ToWorld(position, 0f));
        car.transform.SetPositionAndRotation(ground + Vector3.up * 1f, Quaternion.LookRotation(direction));
        Rigidbody body = car.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.position = car.transform.position;
            body.rotation = car.transform.rotation;
        }

        report.Add($"{name} en la parrilla: {car.transform.position}");
    }

    private static Vector3 SurfacePoint(Vector3 point)
    {
        float best = float.MaxValue;
        Vector3 result = point;
        foreach (RaycastHit hit in Physics.RaycastAll(point + Vector3.up * 30f, Vector3.down, 60f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.attachedRigidbody == null && MaterialName(hit).Contains("road") && hit.distance < best)
            {
                best = hit.distance;
                result = hit.point;
            }
        }

        return result;
    }

    // ---------- Utilidades ----------

    private static GameObject Spawn(string model, Vector2 t, float theta, float y, bool mirror, Transform parent)
    {
        // Primero las colisiones: activarlas reimporta el modelo.
        EnsureColliders(model);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(KitFolder + model + ".fbx");
        if (prefab == null)
        {
            report.Add($"Falta el modelo {model}");
            return null;
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        if (model.Contains("Sand"))
        {
            sandTraps.Add(instance);
        }
        float yaw = signX * signZ > 0f ? theta : -theta;
        Quaternion importRotation = instance.transform.localRotation;
        Vector3 importScale = instance.transform.localScale;

        if (mirror)
        {
            // Pieza reflejada: un padre con escala X negativa en ejes del mundo.
            GameObject pivot = new GameObject(model + " (reflejada)");
            pivot.transform.SetParent(parent, false);
            pivot.transform.localPosition = ToWorld(t, y);
            pivot.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            pivot.transform.localScale = new Vector3(-1f, 1f, 1f);
            instance.transform.SetParent(pivot.transform, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = importRotation;
            instance.transform.localScale = importScale;
            return instance;
        }

        if (parent != null)
        {
            instance.transform.SetParent(parent, false);
        }

        instance.transform.localPosition = ToWorld(t, y);
        instance.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * importRotation;
        instance.transform.localScale = importScale;
        return instance;
    }

    // Las piezas del kit se importan sin colisiones salvo que se pida: sin ellas los coches las atraviesan.
    private static void EnsureColliders(string model)
    {
        if (!usedModels.Add(model))
        {
            return;
        }

        ModelImporter importer = AssetImporter.GetAtPath(KitFolder + model + ".fbx") as ModelImporter;
        if (importer != null && !importer.addCollider)
        {
            importer.addCollider = true;
            importer.SaveAndReimport();
            report.Add($"Colisiones activadas en {model}");
        }
    }

    // Huella del modelo en casillas, en su orientación sin girar.
    private static Rect Footprint(string model)
    {
        if (footprints.TryGetValue(model, out Rect cached))
        {
            return cached;
        }

        GameObject probe = Spawn(model, Vector2.zero, 0f, 0f, false, null);
        Rect rect = new Rect(-1f, 0f, 1f, 1f);
        if (probe != null)
        {
            Bounds b = RendererBounds(probe);
            float x0 = signX * b.min.x / tile, x1 = signX * b.max.x / tile;
            float z0 = signZ * b.min.z / tile, z1 = signZ * b.max.z / tile;
            rect = Rect.MinMaxRect(Mathf.Min(x0, x1), Mathf.Min(z0, z1), Mathf.Max(x0, x1), Mathf.Max(z0, z1));
            Object.DestroyImmediate(probe);
        }

        footprints[model] = rect;
        return rect;
    }

    private static Vector2 MinCorner(Rect local, float theta)
    {
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        foreach (Vector2 corner in new[] { local.min, local.max, new Vector2(local.xMin, local.yMax), new Vector2(local.xMax, local.yMin) })
        {
            min = Vector2.Min(min, Rotate(corner, theta));
        }

        return min;
    }

    private static Vector2 RotatedSize(Rect local, float theta)
    {
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
        foreach (Vector2 corner in new[] { local.min, local.max, new Vector2(local.xMin, local.yMax), new Vector2(local.xMax, local.yMin) })
        {
            Vector2 r = Rotate(corner, theta);
            min = Vector2.Min(min, r);
            max = Vector2.Max(max, r);
        }

        return max - min;
    }

    private static Bounds RendererBounds(GameObject target)
    {
        Bounds bounds = new Bounds(target.transform.position, Vector3.zero);
        bool any = false;
        foreach (Renderer r in target.GetComponentsInChildren<Renderer>())
        {
            if (!any)
            {
                bounds = r.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        return bounds;
    }

    private static Vector3 ToWorld(Vector2 tiles, float heightTiles)
    {
        return new Vector3(signX * tiles.x * tile, heightTiles * tile, signZ * tiles.y * tile);
    }

    private static Vector3 ToWorldDirection(Vector2 direction)
    {
        return new Vector3(signX * direction.x, 0f, signZ * direction.y).normalized;
    }

    // Ángulo desde +Z hacia +X, en grados (el mismo convenio que el eje Y de Unity).
    private static float Angle(Vector2 v) => Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;

    private static Vector2 Rotate(Vector2 v, float degrees)
    {
        float r = degrees * Mathf.Deg2Rad;
        float c = Mathf.Cos(r), s = Mathf.Sin(r);
        return new Vector2(v.x * c + v.y * s, -v.x * s + v.y * c);
    }

    private static Vector2 Perpendicular(Vector2 direction) => new Vector2(direction.y, -direction.x);

    private static Rect RectFromPoints(Vector2 a, Vector2 b, float margin)
    {
        Rect r = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        r.xMin -= margin;
        r.yMin -= margin;
        r.xMax += margin;
        r.yMax += margin;
        return r;
    }

    private static Rect TrackArea()
    {
        Rect area = new Rect(lanePoints[0], Vector2.zero);
        foreach (Vector2 p in lanePoints)
        {
            area.xMin = Mathf.Min(area.xMin, p.x);
            area.yMin = Mathf.Min(area.yMin, p.y);
            area.xMax = Mathf.Max(area.xMax, p.x);
            area.yMax = Mathf.Max(area.yMax, p.y);
        }

        foreach (Rect r in reserved)
        {
            area.xMin = Mathf.Min(area.xMin, r.xMin);
            area.yMin = Mathf.Min(area.yMin, r.yMin);
            area.xMax = Mathf.Max(area.xMax, r.xMax);
            area.yMax = Mathf.Max(area.yMax, r.yMax);
        }

        return area;
    }

    private static float DistanceToTrack(Vector2 p)
    {
        float best = float.MaxValue;
        foreach (Vector2 q in lanePoints)
        {
            best = Mathf.Min(best, Vector2.Distance(p, q));
        }

        // El pit lane y el paddock van al oeste de la recta de salida.
        return best;
    }

    private static bool IsReserved(Vector2 p)
    {
        foreach (Rect r in reserved)
        {
            Rect padded = r;
            padded.xMin -= 0.4f;
            padded.yMin -= 0.4f;
            padded.xMax += 0.4f;
            padded.yMax += 0.4f;
            if (padded.Contains(p))
            {
                return true;
            }
        }

        // Pit lane, boxes y paddock.
        return p.x > -7f && p.x < 0.6f && p.y > -0.5f && p.y < 18.5f;
    }

    private static List<GameObject> FindRootObjects(Scene scene, string name)
    {
        List<GameObject> result = new List<GameObject>();
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name == name)
            {
                result.Add(go);
            }
        }

        return result;
    }

    private static GameObject FindRoot(string name)
    {
        List<GameObject> found = FindRootObjects(SceneManager.GetActiveScene(), name);
        return found.Count > 0 ? found[0] : null;
    }

    private static void AddToBuildSettings(string path)
    {
        List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        foreach (EditorBuildSettingsScene existing in scenes)
        {
            if (existing.path == path)
            {
                return;
            }
        }

        scenes.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = scenes.ToArray();
        report.Add("Escena añadida a Build Settings");
    }
}
