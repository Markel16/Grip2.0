using System.Collections.Generic;
using UnityEngine;

// Trazada cerrada que sigue la IA: puntos de la línea ideal, velocidad objetivo en cada uno
// y espacio libre a cada lado para adelantar. Se genera desde el menú Grip > Generar trazada de la IA.
[DisallowMultipleComponent]
public sealed class RacingLine : MonoBehaviour
{
    [Header("Detección del asfalto")]
    [Tooltip("Materiales por los que se puede circular (asfalto, pianos y las marcas grises de la parrilla y los bordes).")]
    [SerializeField] private string[] drivableMaterialKeywords = { "road", "red", "white", "grey" };
    [SerializeField, Min(1f)] private float scanHalfWidth = 25f;
    [SerializeField, Min(0.05f)] private float scanResolution = 0.25f;
    [SerializeField, Min(0.25f)] private float walkStep = 1f;
    [SerializeField, Min(100)] private int maximumWalkSteps = 6000;

    [Header("Trazada")]
    [SerializeField, Min(0.5f)] private float pointSpacing = 3f;
    [Tooltip("Distancia mínima al borde del asfalto que respeta la trazada.")]
    [SerializeField, Min(0f)] private float edgeMargin = 1.2f;
    [Tooltip("Más iteraciones = trazada más abierta (más 'de carreras'), menos = más pegada al centro.")]
    [SerializeField, Range(0, 2000)] private int racingLineIterations = 600;

    [Header("Velocidades")]
    [Tooltip("Aceleración lateral máxima en curva (m/s²). Sube para que la IA entre más rápido en las curvas.")]
    [SerializeField, Min(1f)] private float maximumLateralAcceleration = 9f;
    [SerializeField, Min(1f)] private float brakingDeceleration = 8f;
    [SerializeField, Min(1f)] private float minimumSpeedKph = 35f;
    [SerializeField, Min(1f)] private float maximumSpeedKph = 160f;

    [Header("Datos generados")]
    [SerializeField] private Vector3[] points = System.Array.Empty<Vector3>();
    [SerializeField] private Vector3[] rights = System.Array.Empty<Vector3>();
    [SerializeField] private float[] speedsKph = System.Array.Empty<float>();
    [SerializeField] private float[] leftRoom = System.Array.Empty<float>();
    [SerializeField] private float[] rightRoom = System.Array.Empty<float>();

    private readonly RaycastHit[] hitBuffer = new RaycastHit[8];
    [System.NonSerialized] private float topSpeedCacheKph = -1f;

    // Para depurar el recorrido de la pista (bifurcaciones y vueltas atrás). Normalmente vacío.
    public static System.Action<string> TraceDebug;

    [System.NonSerialized] private float[] cornerSpeedCacheKph;
    [System.NonSerialized] private float[] insideSignCache;

    public int Count => points.Length;
    public float PointSpacing => pointSpacing;
    public float BrakingDeceleration => brakingDeceleration;

    // Velocidad máxima de paso por curva en cada punto, SIN la fase de frenada (solo agarre lateral y radio).
    // La IA calcula su propia frenada con ella, para que cada piloto pueda frenar más tarde o más pronto.
    public float GetCornerSpeedKph(int index)
    {
        if (cornerSpeedCacheKph == null || cornerSpeedCacheKph.Length != points.Length)
        {
            BuildCornerCaches();
        }

        return cornerSpeedCacheKph[Wrap(index)];
    }

    // Lado de dentro de la curva en ese punto: +1 = derecha (GetRight), -1 = izquierda, 0 = recta.
    public float GetInsideSign(int index)
    {
        if (insideSignCache == null || insideSignCache.Length != points.Length)
        {
            BuildCornerCaches();
        }

        return insideSignCache[Wrap(index)];
    }

    private void BuildCornerCaches()
    {
        int count = points.Length;
        cornerSpeedCacheKph = new float[count];
        insideSignCache = new float[count];
        if (count < 3)
        {
            return;
        }

        float maximumSpeed = maximumSpeedKph / 3.6f;
        float minimumSpeed = Mathf.Min(minimumSpeedKph, maximumSpeedKph) / 3.6f;
        int reach = Mathf.Clamp(Mathf.RoundToInt(9f / pointSpacing), 1, Mathf.Max(1, count / 4));
        for (int i = 0; i < count; i++)
        {
            Vector3 previous = points[(i - reach + count) % count];
            Vector3 next = points[(i + reach) % count];
            float radius = CircumRadius(previous, points[i], next);
            cornerSpeedCacheKph[i] = Mathf.Clamp(Mathf.Sqrt(maximumLateralAcceleration * radius), minimumSpeed, maximumSpeed) * 3.6f;

            // La "segunda derivada" de la trazada apunta hacia el interior de la curva.
            Vector3 bend = previous + next - points[i] * 2f;
            bend.y = 0f;
            float side = rights.Length == count ? Vector3.Dot(bend, rights[i]) : 0f;
            insideSignCache[i] = Mathf.Abs(side) < 0.02f ? 0f : Mathf.Sign(side);
        }
    }

    private void InvalidateCaches()
    {
        topSpeedCacheKph = -1f;
        cornerSpeedCacheKph = null;
        insideSignCache = null;
    }

    // Velocidad más alta de toda la trazada (la de la recta más rápida).
    public float GetTopSpeedKph()
    {
        if (topSpeedCacheKph < 0f)
        {
            topSpeedCacheKph = 0f;
            foreach (float speed in speedsKph)
            {
                topSpeedCacheKph = Mathf.Max(topSpeedCacheKph, speed);
            }
        }

        return topSpeedCacheKph;
    }

    public Vector3 GetPoint(int index) => points[Wrap(index)];
    public Vector3 GetRight(int index) => rights[Wrap(index)];
    public float GetSpeedKph(int index) => speedsKph[Wrap(index)];
    public float GetLeftRoom(int index) => leftRoom[Wrap(index)];
    public float GetRightRoom(int index) => rightRoom[Wrap(index)];

    public int Wrap(int index)
    {
        int count = points.Length;
        return ((index % count) + count) % count;
    }

    public int FindClosestIndex(Vector3 position)
    {
        int best = 0;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < points.Length; i++)
        {
            float distance = (points[i] - position).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }

    // Busca solo cerca del índice anterior para no saltar a otra parte del circuito que pase cerca.
    public int FindClosestIndex(Vector3 position, int hint, int searchBehind, int searchAhead)
    {
        int best = Wrap(hint);
        float bestDistance = float.MaxValue;
        for (int offset = -searchBehind; offset <= searchAhead; offset++)
        {
            int i = Wrap(hint + offset);
            float distance = (points[i] - position).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }

    public Vector3 GetPointAhead(int index, float distance)
    {
        float steps = Mathf.Max(0f, distance) / pointSpacing;
        int whole = Mathf.FloorToInt(steps);
        return Vector3.Lerp(GetPoint(index + whole), GetPoint(index + whole + 1), steps - whole);
    }

    // Recorre el asfalto desde startPosition y devuelve la línea central de una vuelta completa,
    // el medio ancho de la pista y la dirección "derecha" en cada punto.
    // directionHints: direcciones que indican el sentido de carrera, por orden de preferencia (coche, línea de meta...).
    public bool TraceTrack(Vector3 startPosition, Vector3[] directionHints,
        out Vector3[] centers, out float[] halfWidths, out Vector3[] normals, out string error)
    {
        centers = System.Array.Empty<Vector3>();
        halfWidths = System.Array.Empty<float>();
        normals = System.Array.Empty<Vector3>();
        Physics.SyncTransforms();

        // El coche puede estar algo levantado del suelo en el editor: se parte del asfalto que tiene debajo.
        if (!TryFindGroundBelow(startPosition, out startPosition)
            || !FindTrackDirection(startPosition, directionHints, out Vector3 startForward))
        {
            error = "No hay asfalto debajo del coche del jugador. Colócalo sobre la pista.";
            return false;
        }

        if (!WalkCenterLine(startPosition, startForward, out List<Vector3> rawCenters, out List<float> rawHalfWidths, out error))
        {
            return false;
        }

        Resample(rawCenters, rawHalfWidths, out centers, out halfWidths);
        if (centers.Length < 8)
        {
            error = "La vuelta encontrada es demasiado corta.";
            return false;
        }

        // Suavizado: quita el zigzag de unos centímetros del recorrido sin cambiar la forma de las curvas.
        Smooth(centers, 8);
        normals = ComputeRights(centers);
        error = null;
        return true;
    }

    // Una trazada a partir de la línea central: reach = cuánto "mira" la banda elástica a cada lado (más = curvas más abiertas),
    // margin = distancia mínima al borde del asfalto.
    public Vector3[] BuildOffsetLine(Vector3[] centers, Vector3[] normals, float[] halfWidths, float reachMeters, int iterations, float margin)
    {
        float[] offsets = BuildRacingLineOffsets(centers, normals, halfWidths, reachMeters, iterations, margin);
        Vector3[] line = new Vector3[centers.Length];
        for (int i = 0; i < centers.Length; i++)
        {
            line[i] = centers[i] + normals[i] * offsets[i];
        }

        return line;
    }

    public bool Generate(Vector3 startPosition, Vector3[] directionHints, out string error)
    {
        if (!TraceTrack(startPosition, directionHints, out Vector3[] centers, out float[] halfWidths, out Vector3[] normals, out error))
        {
            return false;
        }

        float[] offsets = BuildRacingLineOffsets(centers, normals, halfWidths, 9f, racingLineIterations, edgeMargin);

        int count = centers.Length;
        points = new Vector3[count];
        leftRoom = new float[count];
        rightRoom = new float[count];
        for (int i = 0; i < count; i++)
        {
            points[i] = centers[i] + normals[i] * offsets[i];
            float usable = Mathf.Max(0f, halfWidths[i] - edgeMargin);
            rightRoom[i] = usable - offsets[i];
            leftRoom[i] = usable + offsets[i];
        }

        rights = ComputeRights(points);
        speedsKph = ComputeSpeeds(points);
        InvalidateCaches();
        error = null;
        return true;
    }

    // Construye la trazada a partir de un recorrido ya dibujado (por ejemplo un spline), en el sentido en que viene.
    // El recorrido se trata como una vuelta cerrada: del último punto se vuelve al primero.
    public bool BuildFromPath(IList<Vector3> path, float spacing)
    {
        if (path == null || path.Count < 3)
        {
            return false;
        }

        List<Vector3> raw = new List<Vector3>(path);
        List<float> unusedWidths = new List<float>(new float[raw.Count]);
        pointSpacing = Mathf.Max(0.5f, spacing);
        Resample(raw, unusedWidths, out Vector3[] resampled, out _);
        if (resampled.Length < 8)
        {
            return false;
        }

        Smooth(resampled, 2);
        points = resampled;
        rights = ComputeRights(points);
        speedsKph = ComputeSpeeds(points);
        InvalidateCaches();
        ComputeRoomFromTrack();
        return true;
    }

    // Mide con rayos cuánto asfalto queda a cada lado de cada punto, para que la IA sepa cuánto puede abrirse al adelantar.
    private void ComputeRoomFromTrack()
    {
        const float roomScanHalfWidth = 12f;
        const float roomWhenUnknown = 1.5f;
        Physics.SyncTransforms();

        int count = points.Length;
        leftRoom = new float[count];
        rightRoom = new float[count];
        for (int i = 0; i < count; i++)
        {
            Vector3 tangent = Flatten(points[(i + 1) % count] - points[(i - 1 + count) % count]);
            if (ScanSection(points[i], tangent, points[i].y, out Vector3 center, out float halfWidth, roomScanHalfWidth))
            {
                float centerOffset = Vector3.Dot(center - points[i], rights[i]);
                rightRoom[i] = Mathf.Max(0f, centerOffset + halfWidth - edgeMargin);
                leftRoom[i] = Mathf.Max(0f, -centerOffset + halfWidth - edgeMargin);
            }
            else
            {
                rightRoom[i] = roomWhenUnknown;
                leftRoom[i] = roomWhenUnknown;
            }
        }
    }

    public void Reverse()
    {
        System.Array.Reverse(points);
        System.Array.Reverse(leftRoom);
        System.Array.Reverse(rightRoom);
        // Al ir al revés, la izquierda pasa a ser la derecha.
        (leftRoom, rightRoom) = (rightRoom, leftRoom);
        rights = ComputeRights(points);
        speedsKph = ComputeSpeeds(points);
        InvalidateCaches();
    }

    // La pista va en la dirección en la que el asfalto es más estrecho de lado a lado.
    private bool FindTrackDirection(Vector3 start, Vector3[] hints, out Vector3 direction)
    {
        direction = Vector3.forward;
        float narrowest = float.MaxValue;
        for (int angle = 0; angle < 180; angle += 3)
        {
            Vector3 candidate = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            if (ScanSection(start, candidate, start.y, out _, out float halfWidth) && halfWidth < narrowest)
            {
                narrowest = halfWidth;
                direction = candidate;
            }
        }

        if (narrowest == float.MaxValue)
        {
            return false;
        }

        if (hints != null)
        {
            foreach (Vector3 hint in hints)
            {
                float alignment = Vector3.Dot(direction, Flatten(hint));
                if (Mathf.Abs(alignment) > 0.5f)
                {
                    direction *= Mathf.Sign(alignment);
                    break;
                }
            }
        }

        return true;
    }

    // Recorre la pista paso a paso como un radar: en cada paso mira un abanico de direcciones por delante y sigue
    // la que tiene más asfalto libre (la más recta si hay varias, así en una bifurcación sigue por la pista principal).
    // Después se recentra de lado con un corte acotado al ancho de la pista.
    private bool WalkCenterLine(Vector3 start, Vector3 forward, out List<Vector3> centers, out List<float> halfWidths, out string error)
    {
        centers = new List<Vector3>();
        halfWidths = new List<float>();
        Vector3 heading = Flatten(forward);

        if (!ScanSection(start, heading, start.y, out Vector3 center, out float halfWidth, 12f))
        {
            error = "No hay asfalto debajo del coche del jugador. Colócalo sobre la pista.";
            return false;
        }

        Vector3 origin = center;
        Vector3 startForward = heading;
        Vector3 startRight = Vector3.Cross(Vector3.up, startForward);
        centers.Add(center);
        halfWidths.Add(halfWidth);
        float averageHalfWidth = Mathf.Max(2f, halfWidth);
        float travelled = 0f;

        // Bifurcaciones (como la entrada al pit lane): si el camino elegido acaba en un callejón sin salida,
        // se vuelve a la bifurcación y se prueba la otra rama.
        List<WalkFork> forks = new List<WalkFork>();
        bool insideFork = false;
        Vector3? forcedDirection = null;
        int narrowSteps = 0;
        int backtracks = 0;
        string lostMessage = null;

        for (int step = 0; step < maximumWalkSteps; step++)
        {
            Vector3 direction;
            float freeDistance;
            if (forcedDirection.HasValue)
            {
                direction = forcedDirection.Value;
                freeDistance = walkStep;
                forcedDirection = null;
            }
            else
            {
                // Justo después de volver a una bifurcación, radar estrecho para no colarse otra vez en la rama descartada.
                float fan = narrowSteps > 0 ? 25f : 70f;
                narrowSteps = Mathf.Max(0, narrowSteps - 1);
                direction = ChooseDirection(center, heading, fan, out freeDistance, out List<float> alternatives);
                if (alternatives.Count > 0 && !insideFork)
                {
                    TraceDebug?.Invoke($"Bifurcación en {center} (paso {centers.Count}, {travelled:F0} m): otras ramas a {string.Join(", ", alternatives.ConvertAll(a => a.ToString("F0")))}°");
                    forks.Add(new WalkFork
                    {
                        count = centers.Count,
                        center = center,
                        heading = heading,
                        averageHalfWidth = averageHalfWidth,
                        travelled = travelled,
                        alternatives = alternatives,
                    });
                }

                insideFork = alternatives.Count > 0;
            }

            Vector3 probe = center + direction * walkStep;
            Vector3 nextCenter = probe;
            float nextHalfWidth = 0f;
            bool lost = freeDistance < walkStep
                || !ScanSection(probe, direction, center.y, out nextCenter, out nextHalfWidth, averageHalfWidth * 1.6f + 1f);

            // Vuelta completa: se cruza la línea de salida (por dentro de la pista y a su misma altura).
            if (!lost && travelled > 50f)
            {
                Vector3 before = center - origin;
                Vector3 after = nextCenter - origin;
                before.y = 0f;
                after.y = 0f;
                bool crossesStart = Vector3.Dot(before, startForward) < 0f && Vector3.Dot(after, startForward) >= 0f;
                if (crossesStart && Mathf.Abs(Vector3.Dot(after, startRight)) < averageHalfWidth + 1f && Mathf.Abs(nextCenter.y - origin.y) < 2f)
                {
                    TraceDebug?.Invoke($"Vuelta cerrada en {nextCenter} tras {travelled:F0} m y {backtracks} vueltas atrás");
                    error = null;
                    return true;
                }
            }

            // Pasar otra vez por donde ya se ha pasado (dar media vuelta, o recorrer la pista al revés) es un callejón sin salida.
            if (!lost && IsRevisit(centers, nextCenter))
            {
                lost = true;
                TraceDebug?.Invoke($"Vuelve sobre su propio camino en {nextCenter} ({travelled:F0} m)");
            }

            if (lost)
            {
                lostMessage ??= $"Se perdió el asfalto cerca de {probe}. Revisa que esa pieza tenga collider.";
                while (forks.Count > 0 && forks[forks.Count - 1].alternatives.Count == 0)
                {
                    forks.RemoveAt(forks.Count - 1);
                }

                if (forks.Count == 0 || ++backtracks > 30)
                {
                    error = lostMessage;
                    return false;
                }

                // Vuelta a la última bifurcación por la otra rama.
                WalkFork fork = forks[forks.Count - 1];
                TraceDebug?.Invoke($"Sin salida en {probe} ({travelled:F0} m): vuelta a {fork.center} ({fork.travelled:F0} m) por {fork.alternatives[0]:F0}°");
                centers.RemoveRange(fork.count, centers.Count - fork.count);
                halfWidths.RemoveRange(fork.count, halfWidths.Count - fork.count);
                center = fork.center;
                heading = fork.heading;
                averageHalfWidth = fork.averageHalfWidth;
                travelled = fork.travelled;
                forcedDirection = Quaternion.Euler(0f, fork.alternatives[0], 0f) * fork.heading;
                heading = forcedDirection.Value;
                fork.alternatives.RemoveAt(0);
                insideFork = true;
                narrowSteps = Mathf.RoundToInt(8f / walkStep);
                continue;
            }

            // El centro no puede saltar de lado más de medio paso (ensanches, cruces, entrada del pit lane).
            Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
            float lateral = Vector3.Dot(nextCenter - probe, right);
            float maximumLateral = walkStep * 0.5f;
            if (Mathf.Abs(lateral) > maximumLateral)
            {
                nextCenter -= right * (lateral - Mathf.Sign(lateral) * maximumLateral);
            }

            if (nextHalfWidth < averageHalfWidth * 1.5f)
            {
                averageHalfWidth = Mathf.Lerp(averageHalfWidth, nextHalfWidth, 0.05f);
            }

            heading = Vector3.Slerp(heading, Flatten(nextCenter - center), 0.6f).normalized;
            travelled += Vector3.Distance(center, nextCenter);
            center = nextCenter;

            centers.Add(center);
            halfWidths.Add(Mathf.Min(nextHalfWidth, averageHalfWidth * 1.5f));
        }

        error = "No se pudo cerrar la vuelta. Revisa que el circuito sea un circuito cerrado.";
        return false;
    }

    // ¿Está 'point' encima de un tramo ya recorrido? Se ignoran los últimos metros (el propio camino reciente)
    // y los primeros (la salida, donde se cierra la vuelta). La altura cuenta: un puente sobre la pista no es el mismo tramo.
    private static bool IsRevisit(List<Vector3> path, Vector3 point)
    {
        const int recentToIgnore = 25;
        const int startToIgnore = 10;
        const float radius = 2.5f;
        for (int i = startToIgnore; i < path.Count - recentToIgnore; i++)
        {
            Vector3 offset = path[i] - point;
            if (Mathf.Abs(offset.y) < 2f && offset.x * offset.x + offset.z * offset.z < radius * radius)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class WalkFork
    {
        public int count;
        public Vector3 center;
        public Vector3 heading;
        public float averageHalfWidth;
        public float travelled;
        public List<float> alternatives;
    }

    // Abanico de direcciones alrededor del rumbo actual: para cada una, cuántos metros seguidos de asfalto hay
    // (siguiendo las subidas y bajadas). Gana la zona de máximo asfalto más cercana a seguir recto;
    // las otras zonas igual de libres (otras ramas de una bifurcación) se devuelven en 'alternatives'.
    private Vector3 ChooseDirection(Vector3 center, Vector3 heading, float maximumAngle, out float bestFree, out List<float> alternatives)
    {
        const float angleStep = 5f;
        const float lookDistance = 10f;
        const float sampleStep = 1f;
        int count = Mathf.RoundToInt(maximumAngle * 2f / angleStep) + 1;
        float[] free = new float[count];
        bestFree = 0f;

        for (int k = 0; k < count; k++)
        {
            Vector3 direction = Quaternion.Euler(0f, -maximumAngle + k * angleStep, 0f) * heading;
            float height = center.y;
            for (float r = sampleStep; r <= lookDistance; r += sampleStep)
            {
                if (!SampleSurface(center + direction * r, height, out float sampled, 0.8f))
                {
                    break;
                }

                height = sampled;
                free[k] = r;
            }

            bestFree = Mathf.Max(bestFree, free[k]);
        }

        // Zonas seguidas con casi el máximo de asfalto; se elige la más cercana a 0° y se apunta a su centro.
        float threshold = bestFree - 0.5f;
        List<float> zones = new List<float>();
        for (int k = 0; k < count; k++)
        {
            if (free[k] < threshold || (k > 0 && free[k - 1] >= threshold))
            {
                continue;
            }

            int end = k;
            while (end + 1 < count && free[end + 1] >= threshold)
            {
                end++;
            }

            zones.Add(-maximumAngle + (k + end) * 0.5f * angleStep);
        }

        zones.Sort((a, b) => Mathf.Abs(a).CompareTo(Mathf.Abs(b)));
        float bestAngle = zones.Count > 0 ? zones[0] : 0f;

        // Otras ramas: zonas con al menos 6 m de asfalto libre que van claramente en otra dirección
        // (aunque tengan algo menos de asfalto que la elegida, como la recta al lado de la entrada del pit lane).
        alternatives = new List<float>();
        float branchThreshold = lookDistance * 0.6f;
        for (int k = 0; k < count; k++)
        {
            if (free[k] < branchThreshold || (k > 0 && free[k - 1] >= branchThreshold))
            {
                continue;
            }

            int end = k;
            float zoneFree = 0f;
            while (end + 1 < count && free[end + 1] >= branchThreshold)
            {
                end++;
            }

            for (int i = k; i <= end; i++)
            {
                zoneFree = Mathf.Max(zoneFree, free[i]);
            }

            // Centro de la zona, ponderado hacia donde hay más asfalto.
            float weightSum = 0f;
            float angleSum = 0f;
            for (int i = k; i <= end; i++)
            {
                float weight = free[i] >= zoneFree - 0.5f ? 1f : 0.1f;
                weightSum += weight;
                angleSum += weight * (-maximumAngle + i * angleStep);
            }

            float zoneAngle = angleSum / weightSum;
            if (Mathf.Abs(zoneAngle - bestAngle) >= 15f)
            {
                alternatives.Add(zoneAngle);
            }
        }

        alternatives.Sort((a, b) => Mathf.Abs(a - bestAngle).CompareTo(Mathf.Abs(b - bestAngle)));
        return Quaternion.Euler(0f, bestAngle, 0f) * heading;
    }

    private bool ScanSection(Vector3 position, Vector3 heading, float referenceHeight, out Vector3 center, out float halfWidth, float halfWidthToScan = -1f)
    {
        float scanWidth = halfWidthToScan > 0f ? halfWidthToScan : scanHalfWidth;
        Vector3 right = Vector3.Cross(Vector3.up, heading).normalized;
        int sampleCount = Mathf.CeilToInt(scanWidth * 2f / scanResolution) + 1;
        bool[] drivable = new bool[sampleCount];
        float[] heights = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float offset = -scanWidth + i * scanResolution;
            drivable[i] = SampleSurface(position + right * offset, referenceHeight, out heights[i], 1.2f);
        }

        int middle = Mathf.RoundToInt(scanWidth / scanResolution);
        int seed = -1;
        for (int distance = 0; distance <= Mathf.RoundToInt(3f / scanResolution) && seed < 0; distance++)
        {
            if (middle - distance >= 0 && drivable[middle - distance])
            {
                seed = middle - distance;
            }
            else if (middle + distance < sampleCount && drivable[middle + distance])
            {
                seed = middle + distance;
            }
        }

        if (seed < 0)
        {
            center = position;
            halfWidth = 0f;
            return false;
        }

        const int allowedGap = 2;
        int left = ExpandEdge(drivable, seed, -1, allowedGap);
        int rightEdge = ExpandEdge(drivable, seed, 1, allowedGap);
        float leftOffset = -scanWidth + left * scanResolution;
        float rightOffset = -scanWidth + rightEdge * scanResolution;
        int centerSample = (left + rightEdge) / 2;

        center = position + right * ((leftOffset + rightOffset) * 0.5f);
        center.y = drivable[centerSample] ? heights[centerSample] : heights[seed];
        halfWidth = (rightOffset - leftOffset) * 0.5f;
        return true;
    }

    private static int ExpandEdge(bool[] drivable, int seed, int direction, int allowedGap)
    {
        int edge = seed;
        int gap = 0;
        for (int i = seed + direction; i >= 0 && i < drivable.Length; i += direction)
        {
            if (drivable[i])
            {
                edge = i;
                gap = 0;
            }
            else if (++gap > allowedGap)
            {
                break;
            }
        }

        return edge;
    }

    // Superficie en la vertical de 'position' más cercana a la altura de referencia (no la primera desde arriba):
    // así, donde la pista pasa por encima de sí misma, se sigue en el nivel por el que se va.
    private bool SampleSurface(Vector3 position, float referenceHeight, out float height, float maximumHeightDifference)
    {
        height = referenceHeight;
        Vector3 origin = new Vector3(position.x, referenceHeight + 3f, position.z);
        int hitCount = Physics.RaycastNonAlloc(origin, Vector3.down, hitBuffer, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        int nearest = -1;
        float nearestGap = float.MaxValue;
        for (int i = 0; i < hitCount; i++)
        {
            // Los coches tienen Rigidbody: se ignoran para que no tapen la pista.
            if (hitBuffer[i].collider.attachedRigidbody != null)
            {
                continue;
            }

            float gap = Mathf.Abs(hitBuffer[i].point.y - referenceHeight);
            if (gap < nearestGap)
            {
                nearestGap = gap;
                nearest = i;
            }
        }

        if (nearest < 0 || nearestGap > maximumHeightDifference)
        {
            return false;
        }

        height = hitBuffer[nearest].point.y;
        return IsDrivable(hitBuffer[nearest]);
    }

    // Primer asfalto por debajo de un punto (el coche puede estar algo levantado en el editor).
    private bool TryFindGroundBelow(Vector3 position, out Vector3 ground)
    {
        ground = position;
        int hitCount = Physics.RaycastNonAlloc(position + Vector3.up, Vector3.down, hitBuffer, 15f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        bool found = false;
        for (int i = 0; i < hitCount; i++)
        {
            if (hitBuffer[i].collider.attachedRigidbody == null && hitBuffer[i].distance < nearest && IsDrivable(hitBuffer[i]))
            {
                nearest = hitBuffer[i].distance;
                ground = hitBuffer[i].point;
                found = true;
            }
        }

        return found;
    }

    private bool IsDrivable(RaycastHit hit)
    {
        MeshCollider meshCollider = hit.collider as MeshCollider;
        Renderer surfaceRenderer = hit.collider.GetComponent<Renderer>();
        if (meshCollider == null || meshCollider.sharedMesh == null || surfaceRenderer == null || hit.triangleIndex < 0)
        {
            return false;
        }

        Mesh mesh = meshCollider.sharedMesh;
        int indexPosition = hit.triangleIndex * 3;
        Material[] materials = surfaceRenderer.sharedMaterials;
        for (int subMesh = 0; subMesh < mesh.subMeshCount && subMesh < materials.Length; subMesh++)
        {
            UnityEngine.Rendering.SubMeshDescriptor descriptor = mesh.GetSubMesh(subMesh);
            if (indexPosition < descriptor.indexStart || indexPosition >= descriptor.indexStart + descriptor.indexCount)
            {
                continue;
            }

            if (materials[subMesh] == null)
            {
                return false;
            }

            string materialName = materials[subMesh].name.ToLowerInvariant();
            foreach (string keyword in drivableMaterialKeywords)
            {
                if (!string.IsNullOrEmpty(keyword) && materialName.Contains(keyword.ToLowerInvariant()))
                {
                    return true;
                }
            }

            return false;
        }

        return false;
    }

    private void Resample(List<Vector3> rawCenters, List<float> rawHalfWidths, out Vector3[] centers, out float[] halfWidths)
    {
        int rawCount = rawCenters.Count;
        float[] cumulative = new float[rawCount + 1];
        for (int i = 0; i < rawCount; i++)
        {
            cumulative[i + 1] = cumulative[i] + Vector3.Distance(rawCenters[i], rawCenters[(i + 1) % rawCount]);
        }

        float length = cumulative[rawCount];
        int count = Mathf.Max(3, Mathf.RoundToInt(length / pointSpacing));
        float spacing = length / count;
        centers = new Vector3[count];
        halfWidths = new float[count];

        int segment = 0;
        for (int i = 0; i < count; i++)
        {
            float distance = i * spacing;
            while (segment < rawCount - 1 && cumulative[segment + 1] < distance)
            {
                segment++;
            }

            float segmentLength = cumulative[segment + 1] - cumulative[segment];
            float t = segmentLength > 0f ? (distance - cumulative[segment]) / segmentLength : 0f;
            int next = (segment + 1) % rawCount;
            centers[i] = Vector3.Lerp(rawCenters[segment], rawCenters[next], t);
            halfWidths[i] = Mathf.Lerp(rawHalfWidths[segment], rawHalfWidths[next], t);
        }

        pointSpacing = spacing;
    }

    private static void Smooth(Vector3[] values, int passes)
    {
        int count = values.Length;
        Vector3[] buffer = new Vector3[count];
        for (int pass = 0; pass < passes; pass++)
        {
            for (int i = 0; i < count; i++)
            {
                buffer[i] = (values[(i - 1 + count) % count] + values[i] * 2f + values[(i + 1) % count]) * 0.25f;
            }

            System.Array.Copy(buffer, values, count);
        }
    }

    private static Vector3[] ComputeRights(Vector3[] line)
    {
        int count = line.Length;
        Vector3[] result = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            Vector3 tangent = Flatten(line[(i + 1) % count] - line[(i - 1 + count) % count]);
            result[i] = Vector3.Cross(Vector3.up, tangent).normalized;
        }

        return result;
    }

    // Banda elástica: cada punto se acerca al punto medio de sus vecinos sin salirse del asfalto.
    // El resultado abre las curvas (exterior-interior-exterior) como una trazada real.
    private float[] BuildRacingLineOffsets(Vector3[] centers, Vector3[] normals, float[] halfWidths, float reachMeters, int iterations, float margin)
    {
        int count = centers.Length;
        float[] offsets = new float[count];
        int reach = Mathf.Clamp(Mathf.RoundToInt(reachMeters / pointSpacing), 1, count / 4);

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            for (int i = 0; i < count; i++)
            {
                int previous = (i - reach + count) % count;
                int next = (i + reach) % count;
                Vector3 previousPoint = centers[previous] + normals[previous] * offsets[previous];
                Vector3 nextPoint = centers[next] + normals[next] * offsets[next];
                Vector3 target = (previousPoint + nextPoint) * 0.5f;
                float limit = Mathf.Max(0f, halfWidths[i] - margin);
                offsets[i] = Mathf.Clamp(Vector3.Dot(target - centers[i], normals[i]), -limit, limit);
            }
        }

        return offsets;
    }

    private float[] ComputeSpeeds(Vector3[] line)
    {
        int count = line.Length;
        float[] speeds = new float[count];
        float maximumSpeed = maximumSpeedKph / 3.6f;
        float minimumSpeed = Mathf.Min(minimumSpeedKph, maximumSpeedKph) / 3.6f;
        // La curva se mide con puntos a 9 m a cada lado: con menos, unos centímetros de ruido parecen una curva.
        int reach = Mathf.Clamp(Mathf.RoundToInt(9f / pointSpacing), 1, count / 4);

        for (int i = 0; i < count; i++)
        {
            float radius = CircumRadius(line[(i - reach + count) % count], line[i], line[(i + reach) % count]);
            speeds[i] = Mathf.Clamp(Mathf.Sqrt(maximumLateralAcceleration * radius), minimumSpeed, maximumSpeed);
        }

        // Frenada: cada punto no puede ir más rápido de lo que permite frenar a tiempo para el siguiente.
        for (int lap = 0; lap < 2; lap++)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                int next = (i + 1) % count;
                float distance = Vector3.Distance(line[i], line[next]);
                speeds[i] = Mathf.Min(speeds[i], Mathf.Sqrt(speeds[next] * speeds[next] + 2f * brakingDeceleration * distance));
            }
        }

        for (int i = 0; i < count; i++)
        {
            speeds[i] *= 3.6f;
        }

        return speeds;
    }

    private static float CircumRadius(Vector3 a, Vector3 b, Vector3 c)
    {
        a.y = b.y = c.y = 0f;
        float ab = Vector3.Distance(a, b);
        float bc = Vector3.Distance(b, c);
        float ca = Vector3.Distance(c, a);
        float doubleArea = Vector3.Cross(b - a, c - a).magnitude;
        return doubleArea < 0.0001f ? float.MaxValue : ab * bc * ca / (2f * doubleArea);
    }

    private static Vector3 Flatten(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude < 0.0001f ? Vector3.forward : direction.normalized;
    }

    // Línea coloreada por velocidad (rojo = lento, verde = rápido) y flechas que marcan el sentido de carrera.
    private void OnDrawGizmos()
    {
        if (points == null || points.Length < 2 || speedsKph.Length != points.Length)
        {
            return;
        }

        int arrowEvery = Mathf.Max(2, Mathf.RoundToInt(15f / Mathf.Max(0.5f, pointSpacing)));
        for (int i = 0; i < points.Length; i++)
        {
            int next = (i + 1) % points.Length;
            float speed01 = Mathf.InverseLerp(minimumSpeedKph, maximumSpeedKph, speedsKph[i]);
            Gizmos.color = Color.Lerp(Color.red, Color.green, speed01);
            Vector3 from = points[i] + Vector3.up * 0.3f;
            Vector3 to = points[next] + Vector3.up * 0.3f;
            Gizmos.DrawLine(from, to);

            if (i % arrowEvery == 0 && rights.Length == points.Length)
            {
                Vector3 direction = Flatten(to - from);
                Gizmos.DrawLine(to, to - direction * 1.2f + rights[i] * 0.6f);
                Gizmos.DrawLine(to, to - direction * 1.2f - rights[i] * 0.6f);
            }
        }
    }

    // El espacio libre a cada lado solo se dibuja con la trazada seleccionada, para no llenar la escena de líneas.
    private void OnDrawGizmosSelected()
    {
        if (points == null || points.Length < 2 || rights.Length != points.Length
            || leftRoom.Length != points.Length || rightRoom.Length != points.Length)
        {
            return;
        }

        Gizmos.color = new Color(1f, 1f, 1f, 0.25f);
        for (int i = 0; i < points.Length; i++)
        {
            int next = (i + 1) % points.Length;
            Gizmos.DrawLine(points[i] - rights[i] * leftRoom[i], points[next] - rights[next] * leftRoom[next]);
            Gizmos.DrawLine(points[i] + rights[i] * rightRoom[i], points[next] + rights[next] * rightRoom[next]);
        }
    }
}
