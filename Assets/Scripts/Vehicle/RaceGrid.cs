using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Parrilla de salida con más rivales. RaceHudController lo llama en su Awake, antes de que nadie busque los coches
// (el contador de vueltas, el semáforo, el tiempo/neumáticos y la IA los buscan en su Start):
//  - Copia el coche de la IA que ya hay en la escena hasta tener los rivales elegidos en el menú (COCHES).
//  - A cada rival le da un nombre y un color de carrocería distinto.
//  - Coloca a todos (también al jugador y a la IA original) en una parrilla escalonada, en dos columnas, desde la
//    posición del primer coche de la escena hacia atrás. El jugador sale donde diga el menú (SALIDA).
// Las copias son el mismo coche que la IA original (misma física, mismo script de IA): solo cambian nombre y color.
public static class RaceGrid
{
    // Nombres inventados para los pilotos de la IA.
    private static readonly string[] DriverNames =
    {
        "ROSSI", "VARGAS", "NOVAK", "TANAKA", "KELLER", "MORENO", "LAURENT", "SILVA", "BRANDT", "OKAFOR", "LINDQVIST", "CASTRO"
    };

    // Colores de carrocería de los rivales (el verde es el del jugador). Los 7 primeros son los de los coches GripCar
    // de GripArt (los mismos valores que sus materiales Body_<Color>); blanco y negro solo salen con 8 o 9 rivales.
    private static readonly Color[] TeamColors =
    {
        new Color(0.9309f, 0.2478f, 0.2209f), // rojo     (Body_Rojo)
        new Color(0.2209f, 0.5064f, 0.9309f), // azul     (Body_Azul)
        new Color(0.9912f, 0.6262f, 0.1517f), // naranja  (Body_Naranja)
        new Color(0.9912f, 0.8650f, 0.1517f), // amarillo (Body_Amarillo)
        new Color(0.7014f, 0.3133f, 0.8808f), // morado   (Body_Morado)
        new Color(0.1517f, 0.8543f, 0.9063f), // cian     (Body_Cian)
        new Color(0.9777f, 0.4845f, 0.7674f), // rosa     (Body_Rosa)
        new Color(0.93f, 0.93f, 0.95f),       // blanco
        new Color(0.12f, 0.12f, 0.14f),       // negro
    };

    // Cuántos de TeamColors son los de GripArt (salen antes que el resto).
    private const int GripArtColorCount = 7;

    // Material de la carrocería: "Body_<Color>" en los GripCar de GripArt, "grass" en el raceCarGreen de Kenney.
    private static readonly string[] BodyMaterialPrefixes = { "Body_", "grass" };
    // Metros entre un coche y el siguiente de la parrilla (en columnas alternas: 2 × esto en la misma columna).
    private const float SlotSpacing = 4.5f;
    // Separación entre columnas si los dos coches de la escena están en la misma línea.
    private const float DefaultColumnGap = 3.6f;

    private static int builtSceneHandle = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => builtSceneHandle = -1;

    public static void Build(ArcadeCarController player)
    {
        if (player == null)
        {
            return;
        }

        Scene scene = player.gameObject.scene;
        if (scene.handle == builtSceneHandle)
        {
            return;
        }

        builtSceneHandle = scene.handle;

        List<ArcadeCarController> aiCars = new List<ArcadeCarController>();
        foreach (ArcadeCarController car in Object.FindObjectsByType<ArcadeCarController>())
        {
            ArcadeWaypointAI ai = car.GetComponent<ArcadeWaypointAI>();
            if (car != player && car.isActiveAndEnabled && ai != null && ai.enabled)
            {
                aiCars.Add(car);
            }
        }

        if (aiCars.Count == 0)
        {
            return;
        }

        RacingLine line = FindLine();
        LapFinishTrigger finish = Object.FindAnyObjectByType<LapFinishTrigger>();
        if (line == null || finish == null)
        {
            Debug.LogWarning("RaceGrid: sin trazada fiable o sin meta; se corre solo con los coches de la escena.");
            return;
        }

        // Dónde están ahora los coches de la escena: el primero marca la pole y las dos columnas.
        Collider finishCollider = finish.GetComponent<Collider>();
        int finishIndex = line.FindClosestIndex(finishCollider != null ? finishCollider.bounds.center : finish.transform.position);
        ArcadeCarController template = aiCars[0];
        float playerAlong = AlongFromFinish(line, finishIndex, player.transform.position, out float playerLateral);
        float aiAlong = AlongFromFinish(line, finishIndex, template.transform.position, out float aiLateral);
        bool playerFront = playerAlong >= aiAlong;
        float frontAlong = Mathf.Max(playerAlong, aiAlong);
        float columnA = playerFront ? playerLateral : aiLateral;
        float columnB = playerFront ? aiLateral : playerLateral;
        if (Mathf.Abs(columnA - columnB) < 2.5f)
        {
            int frontIndex = IndexAt(line, finishIndex, frontAlong);
            columnB = columnA + (line.GetRightRoom(frontIndex) >= line.GetLeftRoom(frontIndex) ? DefaultColumnGap : -DefaultColumnGap);
        }

        // Altura de cada tipo de coche sobre el suelo, medida donde está ahora.
        float playerHeight = HeightAboveGround(player.transform.position, line, finishIndex);
        float aiHeight = HeightAboveGround(template.transform.position, line, finishIndex);

        // Rivales que faltan: copias del coche de la IA, creadas dentro de un objeto desactivado para colocarlas,
        // nombrarlas y pintarlas antes de que se despierten sus scripts.
        int wanted = GameSettings.RaceOpponents;
        int missing = Mathf.Max(0, wanted - aiCars.Count);
        GameObject holder = null;
        List<ArcadeCarController> clones = new List<ArcadeCarController>();
        if (missing > 0)
        {
            holder = new GameObject("ParrillaTemporal");
            holder.SetActive(false);
            SceneManager.MoveGameObjectToScene(holder, scene);
            for (int i = 0; i < missing; i++)
            {
                GameObject copy = Object.Instantiate(template.gameObject, holder.transform);
                copy.name = $"{template.name} {i + 2}";
                clones.Add(copy.GetComponent<ArcadeCarController>());
            }

            aiCars.AddRange(clones);
        }

        // Nombres y colores al azar (sin repetir).
        int[] nameOrder = Shuffled(DriverNames.Length);
        int[] colorOrder = ColorOrder();
        Dictionary<(Material, int), Material> paintCache = new Dictionary<(Material, int), Material>();
        for (int i = 0; i < aiCars.Count; i++)
        {
            ArcadeWaypointAI ai = aiCars[i].GetComponent<ArcadeWaypointAI>();
            ai.SetDriverName(DriverNames[nameOrder[i % nameOrder.Length]]);
            Paint(aiCars[i].gameObject, colorOrder[i % colorOrder.Length], paintCache);
        }

        // Parrilla: el jugador en su puesto, los rivales en orden aleatorio en el resto.
        int total = aiCars.Count + 1;
        int playerSlot;
        switch (GameSettings.RaceGridStart)
        {
            case 0: playerSlot = 0; break;
            case 2: playerSlot = total - 1; break;
            case 3: playerSlot = Random.Range(0, total); break;
            default: playerSlot = total / 2; break;
        }

        int[] aiOrder = Shuffled(aiCars.Count);
        int nextAi = 0;
        for (int slot = 0; slot < total; slot++)
        {
            float along = frontAlong - slot * SlotSpacing;
            float lateral = slot % 2 == 0 ? columnA : columnB;
            if (slot == playerSlot)
            {
                PlaceCar(player, line, finishIndex, along, lateral, playerHeight);
            }
            else
            {
                PlaceCar(aiCars[aiOrder[nextAi++]], line, finishIndex, along, lateral, aiHeight);
            }
        }

        // Las copias salen del objeto temporal (se quedan en la escena del circuito) y se despiertan ya colocadas.
        if (holder != null)
        {
            foreach (ArcadeCarController clone in clones)
            {
                clone.transform.SetParent(null, true);
            }

            Object.Destroy(holder);
        }

        Physics.SyncTransforms();
    }

    private static RacingLine FindLine()
    {
        RacingLine line = RaceTracker.FindReliableLine();
        if (line != null && line.Count >= 3)
        {
            return line;
        }

        // La trazada de spline se construye en su Awake; si aún no ha llegado, se construye ahora.
        foreach (SplineRacingLine spline in Object.FindObjectsByType<SplineRacingLine>())
        {
            if (spline.IsReliable && spline.Rebuild())
            {
                return spline.Line;
            }
        }

        return null;
    }

    // Metros desde la meta siguiendo la trazada (positivo = después de la meta) y desplazamiento lateral.
    private static float AlongFromFinish(RacingLine line, int finishIndex, Vector3 position, out float lateral)
    {
        int index = line.FindClosestIndex(position);
        lateral = Vector3.Dot(position - line.GetPoint(index), line.GetRight(index));
        int delta = index - finishIndex;
        if (delta > line.Count / 2)
        {
            delta -= line.Count;
        }
        else if (delta < -line.Count / 2)
        {
            delta += line.Count;
        }

        // Parte de un punto: lo que está el coche por delante o por detrás del punto más cercano.
        Vector3 direction = line.GetPoint(index + 1) - line.GetPoint(index);
        direction.y = 0f;
        Vector3 offset = position - line.GetPoint(index);
        offset.y = 0f;
        float partial = direction.sqrMagnitude > 0.0001f ? Vector3.Dot(offset, direction.normalized) : 0f;
        return delta * line.PointSpacing + partial;
    }

    private static int IndexAt(RacingLine line, int finishIndex, float along)
    {
        return finishIndex + Mathf.FloorToInt(along / line.PointSpacing);
    }

    private static void PlaceCar(ArcadeCarController car, RacingLine line, int finishIndex, float along, float lateral, float height)
    {
        float exact = along / line.PointSpacing;
        int index = finishIndex + Mathf.FloorToInt(exact);
        float t = exact - Mathf.Floor(exact);
        Vector3 linePoint = Vector3.Lerp(line.GetPoint(index), line.GetPoint(index + 1), t);
        Vector3 right = Vector3.Slerp(line.GetRight(index), line.GetRight(index + 1), t);
        right.y = 0f;
        right.Normalize();
        Vector3 forward = Vector3.Cross(right, Vector3.up);

        // Sin salirse de la pista que conoce la trazada.
        lateral = Mathf.Clamp(lateral, -line.GetLeftRoom(index), line.GetRightRoom(index));
        Vector3 position = linePoint + right * lateral;
        position.y = TryGetGround(position, out float groundY) ? groundY + height : linePoint.y + height;

        // Solo se gira alrededor de la vertical: el coche mira hacia donde va la trazada.
        Vector3 carForward = car.WorldForward;
        carForward.y = 0f;
        Quaternion rotation = car.transform.rotation;
        if (carForward.sqrMagnitude > 0.0001f)
        {
            rotation = Quaternion.AngleAxis(Vector3.SignedAngle(carForward, forward, Vector3.up), Vector3.up) * rotation;
        }

        car.transform.SetPositionAndRotation(position, rotation);
        Rigidbody body = car.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.position = position;
            body.rotation = rotation;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }
    }

    private static float HeightAboveGround(Vector3 position, RacingLine line, int finishIndex)
    {
        if (TryGetGround(position, out float groundY))
        {
            return position.y - groundY;
        }

        return position.y - line.GetPoint(line.FindClosestIndex(position)).y;
    }

    // Suelo bajo un punto (sin contar los coches).
    private static bool TryGetGround(Vector3 position, out float groundY)
    {
        groundY = 0f;
        float best = float.MaxValue;
        bool found = false;
        foreach (RaycastHit hit in Physics.RaycastAll(position + Vector3.up * 6f, Vector3.down, 30f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<ArcadeCarController>() != null || hit.distance >= best)
            {
                continue;
            }

            best = hit.distance;
            groundY = hit.point.y;
            found = true;
        }

        return found;
    }

    // Cambia el color de la carrocería (copias del material, el original no se toca).
    private static void Paint(GameObject car, int colorIndex, Dictionary<(Material, int), Material> cache)
    {
        Color color = TeamColors[colorIndex];
        foreach (Renderer renderer in car.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null || !IsBodyMaterial(material.name))
                {
                    continue;
                }

                if (!cache.TryGetValue((material, colorIndex), out Material painted))
                {
                    painted = new Material(material) { name = material.name };
                    if (painted.HasProperty("_BaseColor"))
                    {
                        painted.SetColor("_BaseColor", color);
                    }

                    if (painted.HasProperty("_Color"))
                    {
                        painted.SetColor("_Color", color);
                    }

                    cache[(material, colorIndex)] = painted;
                }

                materials[i] = painted;
                changed = true;
            }

            if (changed)
            {
                renderer.sharedMaterials = materials;
            }
        }
    }

    private static bool IsBodyMaterial(string materialName)
    {
        foreach (string prefix in BodyMaterialPrefixes)
        {
            if (materialName.StartsWith(prefix))
            {
                return true;
            }
        }

        return false;
    }

    // Primero los colores de GripArt (al azar), luego el resto (al azar). Así nunca se repite uno hasta agotarlos.
    private static int[] ColorOrder()
    {
        int[] art = Shuffled(GripArtColorCount);
        int[] extra = Shuffled(TeamColors.Length - GripArtColorCount);
        int[] order = new int[TeamColors.Length];
        for (int i = 0; i < art.Length; i++)
        {
            order[i] = art[i];
        }

        for (int i = 0; i < extra.Length; i++)
        {
            order[art.Length + i] = GripArtColorCount + extra[i];
        }

        return order;
    }

    private static int[] Shuffled(int count)
    {
        int[] order = new int[count];
        for (int i = 0; i < count; i++)
        {
            order[i] = i;
        }

        for (int i = count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        return order;
    }
}
