using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class ArcadeWaypointAI : MonoBehaviour
{
    [Header("Route")]
    [SerializeField] private ArcadeCarController carController;
    [Tooltip("Solo si no hay trazadas con spline (Trazada IA (Spline)) en la escena: trazada generada con Grip > Generar trazada de la IA. "
        + "Si está vacía se busca sola; si no hay ninguna se usan los waypoints.")]
    [SerializeField] private RacingLine racingLine;
    [SerializeField] private Transform[] waypoints = System.Array.Empty<Transform>();
    [SerializeField] private int startingWaypointIndex;
    [SerializeField] private bool loopRoute = true;
    [SerializeField, Min(0.1f)] private float waypointReachDistance = 5f;

    [Header("Driver Stats")]
    [Tooltip("Nombre del piloto en la clasificación. Vacío = el nombre del coche sin \"Coche\" (CocheIA -> IA).")]
    [SerializeField] private string driverName = "";
    [SerializeField, Range(0f, 1f)] private float baseDifficulty = 0.65f;
    [SerializeField, Range(0f, 0.5f)] private float randomDifficultyVariation = 0.12f;
    [SerializeField, Min(1f)] private float cruiseSpeedKph = 100f;
    [SerializeField, Range(0f, 1f)] private float cornerSpeedReduction = 0.55f;
    [SerializeField, Min(1f)] private float maximumSteerAngle = 60f;
    [SerializeField, Range(0f, 30f)] private float steeringErrorAtLowDifficulty = 10f;
    [SerializeField, Min(0f)] private float steeringNoiseFrequency = 1.3f;

    [Header("Racing Line Driving")]
    [Tooltip("Multiplica las velocidades de la trazada. 1 = al límite calculado.")]
    [SerializeField, Range(0.5f, 1.3f)] private float racingSpeedMultiplier = 1f;
    [Tooltip("Ritmo con dificultad 0 respecto al ritmo con dificultad 1.")]
    [SerializeField, Range(0.5f, 1f)] private float slowestPaceFactor = 0.82f;
    [SerializeField, Min(1f)] private float lookAheadMinimum = 6f;
    [SerializeField, Min(0f)] private float lookAheadPerKph = 0.08f;
    [Tooltip("Tiempo que tarda el piloto en reaccionar a la frenada que viene.")]
    [SerializeField, Min(0f)] private float reactionTime = 0.35f;
    [SerializeField, Min(0.1f)] private float wheelbase = 1.2f;
    [Tooltip("Ángulo máximo de las ruedas del coche (Maximum Steer Angle del ArcadeCarController).")]
    [SerializeField, Min(1f)] private float wheelSteerAngle = 30f;
    [SerializeField, Min(1f)] private float offTrackRecoverDistance = 15f;

    [Header("Varias trazadas (splines)")]
    [Tooltip("Trazada con la que sale este coche: -1 = al azar según el peso de cada una; 0 = la fiable; 1, 2... = las demás por orden alfabético.")]
    [SerializeField] private int startingLineChoice = -1;
    [Tooltip("Cada cuántos segundos (al azar entre X e Y) se plantea cambiar de trazada. Solo cambia en tramos rápidos, nunca a mitad de curva.")]
    [SerializeField] private Vector2 lineChangeIntervalSeconds = new Vector2(12f, 30f);
    [Tooltip("Segundos que tarda en pasar de una trazada a otra.")]
    [SerializeField, Min(0.1f)] private float lineChangeSeconds = 2.5f;
    [Tooltip("Después de salirse o atascarse, segundos que va por la trazada fiable antes de volver a variar.")]
    [SerializeField, Min(0f)] private float reliableLineAfterTroubleSeconds = 8f;
    [Tooltip("Cada piloto va un poco desplazado a un lado de su trazada (metros, al azar), para que dos coches en la misma no vayan calcados.")]
    [SerializeField, Min(0f)] private float driverLineBias = 0.4f;
    [Tooltip("Variación lenta del ritmo durante la carrera (0,02 = ±2 %), como un piloto que no hace dos vueltas iguales.")]
    [SerializeField, Range(0f, 0.1f)] private float paceVariation = 0.02f;

    [Header("Traffic")]
    [SerializeField, Min(1f)] private float carDetectionDistance = 18f;
    [SerializeField, Min(0f)] private float overtakeOffset = 2.5f;
    [Tooltip("Distancia mínima (m, de centro a centro) que deja al coche de delante cuando va despacio.")]
    [SerializeField, Min(1f)] private float followGap = 6f;
    [Tooltip("Distancia de seguridad en segundos que deja al coche de delante cuando le sigue (0,5 s = a 100 km/h unos 14 m).")]
    [SerializeField, Range(0.1f, 1.5f)] private float followTimeGap = 0.5f;
    [Tooltip("Espacio (m) que deja entre su costado y el de un coche que lleva al lado. Nunca le cierra la puerta.")]
    [SerializeField, Min(0f)] private float sideMargin = 0.7f;
    [Tooltip("Largo y ancho de los coches (m), para calcular los huecos.")]
    [SerializeField, Min(1f)] private float carLength = 3.8f;
    [SerializeField, Min(0.5f)] private float carWidth = 2.1f;
    [Tooltip("Frenada (m/s²) con la que calcula cuándo empezar a frenar detrás de un coche lento o parado.")]
    [SerializeField, Min(1f)] private float trafficBrakingDecel = 6f;
    [Tooltip("Segundos que se adelanta a dónde va a estar de lado el otro coche (si hace eses o cambia de carril).")]
    [SerializeField, Range(0f, 1f)] private float lateralPredictionSeconds = 0.4f;

    [Header("Boxes")]
    [Tooltip("Velocidad máxima (km/h) dentro del pit lane.")]
    [SerializeField, Min(10f)] private float pitLaneSpeedKph = 35f;
    [Tooltip("Metros antes de la entrada de boxes, en la dirección del pit lane, por los que pasa para entrar recto.")]
    [SerializeField, Min(0f)] private float pitApproachDistance = 8f;
    [Tooltip("Frenada (m/s²) con la que calcula cuándo empezar a frenar para entrar en boxes.")]
    [SerializeField, Min(1f)] private float pitBrakingDecel = 5f;

    [Header("Recovery")]
    [SerializeField, Min(0.1f)] private float stuckSeconds = 1.5f;
    [SerializeField, Min(0.1f)] private float reverseSeconds = 1.2f;
    [Tooltip("Si se sale muy lejos del circuito (o se cae) durante este tiempo, reaparece sobre la trazada fiable, como en los juegos de carreras.")]
    [SerializeField, Min(0.5f)] private float respawnAfterSeconds = 3f;
    [Tooltip("Distancia a la trazada a partir de la cual se considera fuera del circuito para reaparecer (metros).")]
    [SerializeField, Min(5f)] private float respawnDistance = 20f;

    private int targetWaypointIndex;
    private float effectiveDifficulty;
    private float steeringNoiseOffset;
    private bool pitStopHeld;
    private bool approachingPitEntry;
    private Transform pitTarget;
    private CarTyreState tyreState;
    private bool pitApproachPointReached;
    private bool leavingPitLane;
    private Vector3 pitLaneDirection = Vector3.forward;
    private Vector3 pitLaneLeaveStart;
    private PitStopManager pitStopManager;
    private ArcadeCarController[] otherCars = System.Array.Empty<ArcadeCarController>();
    private int lineIndex;
    private bool needsLineReacquire = true;
    private float lateralOffset;
    private float lastSteering;
    private float lastThrottle;
    private float stuckTimer;
    private float reverseTimer;
    private float reverseSteering;
    private RacingLine[] availableLines = System.Array.Empty<RacingLine>();
    private float[] lineWeights = System.Array.Empty<float>();
    private RacingLine reliableLine;
    private RacingLine previousLine;
    private int previousLineIndex;
    private float lineBlend = 1f;
    private float nextLineChangeTime;
    private float reliableUntilTime;
    private float personalBias;
    private float paceSeed;
    private int consecutiveStucks;
    private float lastStuckTime = -100f;
    private Vector3 lastStuckPosition;
    private float blockedTimer;
    private float lostTimer;
    private ArcadeCarController overtakeTarget;
    private int overtakeSide;

    public int RespawnCount { get; private set; }
    private static bool warnedNoReliableLine;

    public float EffectiveDifficulty => effectiveDifficulty;
    public string DriverName => !string.IsNullOrWhiteSpace(driverName)
        ? driverName
        : name.StartsWith("Coche") && name.Length > 5 ? name.Substring(5).Trim() : name;
    public int TargetWaypointIndex => UsesRacingLine ? lineIndex : targetWaypointIndex;

    private bool UsesRacingLine => racingLine != null && racingLine.Count >= 3;

    private void Awake()
    {
        if (carController == null)
        {
            carController = GetComponent<ArcadeCarController>();
        }

        if (carController == null)
        {
            Debug.LogError("ArcadeWaypointAI needs an ArcadeCarController on the same car.", this);
            enabled = false;
            return;
        }

        // Dificultad de los rivales elegida en el menú (Normal = lo del Inspector).
        if (GameSettings.RaceSettingsPending)
        {
            int level = GameSettings.RaceDifficulty;
            baseDifficulty = level <= 0 ? 0.3f : level == 2 ? 0.85f : level >= 3 ? 1f : baseDifficulty;
        }

        effectiveDifficulty = Mathf.Clamp01(
            baseDifficulty + Random.Range(-randomDifficultyVariation, randomDifficultyVariation));
        steeringNoiseOffset = Random.Range(0f, 100f);
        personalBias = Random.Range(-driverLineBias, driverLineBias);
        paceSeed = Random.Range(0f, 100f);
        targetWaypointIndex = Mathf.Clamp(startingWaypointIndex, 0, Mathf.Max(0, waypoints.Length - 1));
        carController.SetExternalInputMode(true);
    }

    // Las trazadas se buscan en Start porque las de spline se construyen en su Awake.
    private void Start()
    {
        List<ArcadeCarController> cars = new List<ArcadeCarController>();
        foreach (ArcadeCarController car in FindObjectsByType<ArcadeCarController>())
        {
            if (car != carController)
            {
                cars.Add(car);
            }
        }

        otherCars = cars.ToArray();
        CollectRacingLines();

        if (!UsesRacingLine && (waypoints == null || waypoints.Length == 0))
        {
            Debug.LogWarning("Dibuja una trazada con un spline (componente Trazada IA (Spline)), genera la trazada "
                + "(Grip > Generar trazada de la IA) o asigna waypoints antes de activar esta IA.", this);
            enabled = false;
            return;
        }

        ScheduleNextLineChange();
    }

    // Con trazadas de spline: la fiable primero y el resto por nombre. Sin ellas, la trazada de antes (una sola).
    private void CollectRacingLines()
    {
        List<SplineRacingLine> splineLines = new List<SplineRacingLine>();
        foreach (SplineRacingLine splineLine in FindObjectsByType<SplineRacingLine>())
        {
            if (splineLine.isActiveAndEnabled && splineLine.Line != null && splineLine.Line.Count >= 3)
            {
                splineLines.Add(splineLine);
            }
        }

        if (splineLines.Count == 0)
        {
            if (racingLine == null)
            {
                racingLine = FindAnyObjectByType<RacingLine>();
            }

            availableLines = UsesRacingLine ? new[] { racingLine } : System.Array.Empty<RacingLine>();
            lineWeights = new float[availableLines.Length];
            for (int i = 0; i < lineWeights.Length; i++)
            {
                lineWeights[i] = 1f;
            }

            reliableLine = UsesRacingLine ? racingLine : null;
            return;
        }

        splineLines.Sort((a, b) => a.IsReliable != b.IsReliable
            ? (a.IsReliable ? -1 : 1)
            : string.CompareOrdinal(a.name, b.name));

        availableLines = new RacingLine[splineLines.Count];
        lineWeights = new float[splineLines.Count];
        for (int i = 0; i < splineLines.Count; i++)
        {
            availableLines[i] = splineLines[i].Line;
            lineWeights[i] = splineLines[i].ChoiceWeight;
        }

        reliableLine = availableLines[0];
        if (!splineLines[0].IsReliable && !warnedNoReliableLine)
        {
            warnedNoReliableLine = true;
            Debug.LogWarning($"Ninguna trazada tiene marcado Is Reliable: se usa '{splineLines[0].name}' como fiable.", splineLines[0]);
        }

        racingLine = startingLineChoice >= 0 && startingLineChoice < availableLines.Length
            ? availableLines[startingLineChoice]
            : ChooseLine();
        needsLineReacquire = true;
    }

    // Elige una trazada al azar según su peso (la actual también cuenta: a veces el piloto decide seguir igual).
    private RacingLine ChooseLine()
    {
        float total = 0f;
        foreach (float weight in lineWeights)
        {
            total += Mathf.Max(0f, weight);
        }

        if (total <= 0f)
        {
            return reliableLine;
        }

        float pick = Random.value * total;
        for (int i = 0; i < availableLines.Length; i++)
        {
            pick -= Mathf.Max(0f, lineWeights[i]);
            if (pick <= 0f)
            {
                return availableLines[i];
            }
        }

        return availableLines[availableLines.Length - 1];
    }

    private void ScheduleNextLineChange()
    {
        float minimum = Mathf.Max(1f, Mathf.Min(lineChangeIntervalSeconds.x, lineChangeIntervalSeconds.y));
        float maximum = Mathf.Max(minimum, Mathf.Max(lineChangeIntervalSeconds.x, lineChangeIntervalSeconds.y));
        nextLineChangeTime = Time.time + Random.Range(minimum, maximum);
    }

    private void FixedUpdate()
    {
        if (pitStopHeld)
        {
            carController.SetExternalDriveInput(0f, 0f, 1f, 1f);
            return;
        }

        // Esperando al semáforo: quieto, y sin contar como atascado (si no, daría marcha atrás al salir).
        if (carController != null && carController.IsRaceStartHeld)
        {
            carController.SetExternalDriveInput(0f, 0f, 1f, 1f);
            stuckTimer = 0f;
            lastThrottle = 0f;
            return;
        }

        if (carController == null || UpdateRespawn() || UpdateRecovery())
        {
            return;
        }

        if (leavingPitLane)
        {
            DriveOutOfPitLane();
        }
        else if (pitTarget != null)
        {
            // Camino de boxes: por la trazada hasta tener la entrada cerca y por delante; solo entonces se va directo a ella.
            if (approachingPitEntry && UsesRacingLine && !IsPitEntryClose())
            {
                DriveRacingLine();
            }
            else
            {
                DriveToPitTarget();
            }
        }
        else if (UsesRacingLine)
        {
            DriveRacingLine();
        }
        else
        {
            DriveWaypoints();
        }
    }

    private void DriveRacingLine()
    {
        Vector3 position = transform.position;
        if (needsLineReacquire)
        {
            lineIndex = racingLine.FindClosestIndex(position);
            needsLineReacquire = false;
        }
        else
        {
            lineIndex = racingLine.FindClosestIndex(position, lineIndex, 3, 12);
            if (FlatDistance(racingLine.GetPoint(lineIndex), position) > offTrackRecoverDistance)
            {
                // Muy lejos de su trazada (se ha salido): vuelve a la fiable y se recoloca en ella.
                FallBackToReliableLine();
                lineIndex = racingLine.FindClosestIndex(position);
            }
        }

        float currentSpeedKph = carController.CurrentSpeedKph;
        float lookAhead = lookAheadMinimum + currentSpeedKph * lookAheadPerKph;

        // Sin tráfico, cada piloto va un poco a su lado de la trazada; al adelantar manda el adelantamiento.
        float desiredOffset = ComputeTrafficOffset(currentSpeedKph, out float trafficSpeedCapKph, out bool inTraffic);

        // Al esquivar un coche se aparta más rápido que al volver a su sitio.
        lateralOffset = Mathf.MoveTowards(lateralOffset, desiredOffset, (inTraffic ? 5f : 3f) * Time.fixedDeltaTime);
        UpdateBlocked(trafficSpeedCapKph, currentSpeedKph);
        GetLineTarget(racingLine, lineIndex, lookAhead, currentSpeedKph, out Vector3 target, out float lineSpeedKph);

        // Cambio de trazada en curso: se pasa poco a poco de la anterior a la nueva, sin volantazos.
        if (previousLine != null)
        {
            previousLineIndex = previousLine.FindClosestIndex(position, previousLineIndex, 3, 12);
            GetLineTarget(previousLine, previousLineIndex, lookAhead, currentSpeedKph, out Vector3 previousTarget, out float previousSpeedKph);
            lineBlend = Mathf.Min(1f, lineBlend + Time.fixedDeltaTime / lineChangeSeconds);
            float blend = Mathf.SmoothStep(0f, 1f, lineBlend);
            target = Vector3.Lerp(previousTarget, target, blend);
            lineSpeedKph = Mathf.Lerp(previousSpeedKph, lineSpeedKph, blend);
            if (lineBlend >= 1f)
            {
                previousLine = null;
            }
        }
        else
        {
            ConsiderLineChange(position, inTraffic);
        }

        float paceNoise = (Mathf.PerlinNoise(Time.time * 0.05f, paceSeed) * 2f - 1f) * paceVariation;
        float paceFactor = Mathf.Lerp(slowestPaceFactor, 1f, effectiveDifficulty) * racingSpeedMultiplier * (1f + paceNoise);
        float targetSpeedKph = Mathf.Min(lineSpeedKph * paceFactor * ConditionsSpeedFactor(target), trafficSpeedCapKph);
        if (pitTarget != null && approachingPitEntry)
        {
            // Va a boxes: frena con tiempo para llegar a la entrada a la velocidad del pit lane.
            targetSpeedKph = Mathf.Min(targetSpeedKph, PitApproachSpeedCapKph());
        }

        ApplyDrive(PurePursuitSteering(target), targetSpeedKph);
    }

    // Punto al que apuntar y velocidad máxima que permite una trazada desde el punto 'index'.
    private void GetLineTarget(RacingLine line, int index, float lookAhead, float currentSpeedKph, out Vector3 target, out float lineSpeedKph)
    {
        int lookAheadIndex = index + Mathf.RoundToInt(lookAhead / line.PointSpacing);
        float clampedOffset = Mathf.Clamp(lateralOffset, -line.GetLeftRoom(lookAheadIndex), line.GetRightRoom(lookAheadIndex));
        target = line.GetPointAhead(index, lookAhead) + line.GetRight(lookAheadIndex) * clampedOffset;

        // Mira la velocidad del tramo que tendrá delante cuando reaccione, no solo la del punto actual.
        float reactionDistance = currentSpeedKph / 3.6f * reactionTime;
        int reactionPoints = Mathf.CeilToInt(reactionDistance / line.PointSpacing) + 1;
        lineSpeedKph = float.MaxValue;
        for (int i = 0; i <= reactionPoints; i++)
        {
            lineSpeedKph = Mathf.Min(lineSpeedKph, line.GetSpeedKph(index + i));
        }
    }

    // De vez en cuando el piloto elige otra trazada, pero solo en un tramo rápido (nunca a mitad de curva) y sin tráfico.
    private void ConsiderLineChange(Vector3 position, bool inTraffic)
    {
        if (availableLines.Length < 2 || inTraffic || Time.time < nextLineChangeTime || Time.time < reliableUntilTime)
        {
            return;
        }

        if (racingLine.GetSpeedKph(lineIndex) < racingLine.GetTopSpeedKph() * 0.85f)
        {
            return;
        }

        ScheduleNextLineChange();
        RacingLine choice = ChooseLine();
        if (choice == null || choice == racingLine)
        {
            return;
        }

        previousLine = racingLine;
        previousLineIndex = lineIndex;
        racingLine = choice;
        lineIndex = choice.FindClosestIndex(position);
        lineBlend = 0f;
    }

    private void FallBackToReliableLine()
    {
        reliableUntilTime = Time.time + reliableLineAfterTroubleSeconds;
        previousLine = null;
        lineBlend = 1f;
        if (reliableLine != null)
        {
            racingLine = reliableLine;
        }
    }

    // Tráfico: mira a los demás coches respecto a la trazada (cuánto van por delante a lo largo de la pista y a qué lado),
    // no respecto al morro del coche, para que funcione también a mitad de curva.
    //  - Coche delante en nuestro camino: si somos más rápidos y cabe, se le adelanta por un lado (y se mantiene ese lado);
    //    si no, se le sigue dejando una distancia de seguridad en segundos, frenando a tiempo aunque esté parado.
    //  - Coche al lado: nunca se le cierra la puerta; la trazada no puede meterse en su hueco. Si no hay sitio, se levanta el pie.
    private float ComputeTrafficOffset(float currentSpeedKph, out float speedCapKph, out bool inTraffic)
    {
        speedCapKph = float.MaxValue;
        inTraffic = false;
        float spacing = racingLine.PointSpacing;
        float trackLength = racingLine.Count * spacing;
        Vector3 position = transform.position;
        float mySpeed = currentSpeedKph / 3.6f;
        float myLateral = Vector3.Dot(position - racingLine.GetPoint(lineIndex), racingLine.GetRight(lineIndex));
        float lateralClear = carWidth + sideMargin;
        float lengthClear = carLength + 0.5f;
        float safeGap = Mathf.Max(followGap, carLength + mySpeed * followTimeGap);
        // Lo bastante lejos para poder parar detrás de un coche parado.
        float detectionDistance = Mathf.Max(carDetectionDistance, mySpeed * 2.5f, mySpeed * mySpeed / (2f * trafficBrakingDecel) + safeGap);

        float minOffset = float.MinValue;
        float maxOffset = float.MaxValue;
        float passOffset = 0f;
        bool passing = false;
        float nearestAhead = float.MaxValue;
        ArcadeCarController nearestCar = null;
        float squeezedCapKph = float.MaxValue;

        foreach (ArcadeCarController other in otherCars)
        {
            if (other == null || !other.isActiveAndEnabled || CarGhost.IsGhost(other))
            {
                continue;
            }

            Vector3 otherPosition = other.transform.position;
            if (FlatDistance(otherPosition, position) > detectionDistance + carLength
                || Mathf.Abs(otherPosition.y - position.y) > 3f)
            {
                continue;
            }

            int otherIndex = racingLine.FindClosestIndex(otherPosition, lineIndex,
                Mathf.CeilToInt((carLength + 4f) / spacing), Mathf.CeilToInt(detectionDistance / spacing) + 4);
            int indexDelta = otherIndex - lineIndex;
            float along = Mathf.Repeat(indexDelta * spacing + trackLength * 0.5f, trackLength) - trackLength * 0.5f;
            if (along < -lengthClear || along > detectionDistance)
            {
                continue;
            }

            float otherLateral = Vector3.Dot(otherPosition - racingLine.GetPoint(otherIndex), racingLine.GetRight(otherIndex));
            // Hacia dónde se mueve de lado (un coche que hace eses o cambia de carril): se usa lo que esté más cerca de nosotros,
            // dónde está ahora o dónde estará en un momento.
            Rigidbody otherBody = other.GetComponent<Rigidbody>();
            float lateralSpeed = otherBody != null ? Vector3.Dot(otherBody.linearVelocity, racingLine.GetRight(otherIndex)) : 0f;
            float predictedLateral = otherLateral + Mathf.Clamp(lateralSpeed * lateralPredictionSeconds, -2f, 2f);
            float closestLateral = Mathf.Abs(predictedLateral - myLateral) < Mathf.Abs(otherLateral - myLateral) ? predictedLateral : otherLateral;
            float otherSpeedKph = other.CurrentSpeedKph;

            // Al lado (solapados a lo largo): no meterse en su sitio.
            if (along < lengthClear)
            {
                inTraffic = true;
                bool otherOnRight = otherLateral >= myLateral;
                if (otherOnRight)
                {
                    maxOffset = Mathf.Min(maxOffset, closestLateral - lateralClear);
                }
                else
                {
                    minOffset = Mathf.Max(minOffset, closestLateral + lateralClear);
                }

                // Si no queda sitio a nuestro lado de la pista y vamos por detrás de él, se levanta el pie para meterse detrás.
                bool noRoom = otherOnRight
                    ? otherLateral - lateralClear < -racingLine.GetLeftRoom(lineIndex)
                    : otherLateral + lateralClear > racingLine.GetRightRoom(lineIndex);
                if (noRoom && along > 0f)
                {
                    squeezedCapKph = Mathf.Min(squeezedCapKph, otherSpeedKph - 8f);
                }

                continue;
            }

            // Delante: ¿lo vamos a alcanzar o ya lo llevamos encima?
            float closing = mySpeed - otherSpeedKph / 3.6f;
            bool relevant = closing > 0.5f || along < safeGap * 1.5f;
            if (!relevant)
            {
                continue;
            }

            inTraffic = true;
            if (along >= nearestAhead)
            {
                continue;
            }

            nearestAhead = along;
            nearestCar = other;

            float passRight = otherLateral + lateralClear;
            float passLeft = otherLateral - lateralClear;
            bool rightFits = passRight <= racingLine.GetRightRoom(otherIndex);
            bool leftFits = -passLeft <= racingLine.GetLeftRoom(otherIndex);

            // Solo se sale a adelantar si es más rápido y ya está cerca (no hace eses detrás de alguien que va igual).
            float timeToReach = closing > 0.1f ? (along - lengthClear) / closing : float.MaxValue;
            bool wantsToPass = closing > 1f && timeToReach < 3f;
            int side = 0;
            if (wantsToPass && (rightFits || leftFits))
            {
                // Se mantiene el lado elegido mientras quepa (antes podía cambiar de lado a cada momento).
                if (other == overtakeTarget && overtakeSide > 0 && rightFits)
                {
                    side = 1;
                }
                else if (other == overtakeTarget && overtakeSide < 0 && leftFits)
                {
                    side = -1;
                }
                else if (rightFits && (!leftFits || Mathf.Abs(passRight - lateralOffset) <= Mathf.Abs(passLeft - lateralOffset)))
                {
                    side = 1;
                }
                else
                {
                    side = -1;
                }
            }

            passing = side != 0;
            passOffset = side > 0 ? passRight : side < 0 ? passLeft : 0f;
            overtakeSide = side;

            // Mientras no estemos apartados de su camino, se le sigue a distancia de seguridad (frenando a tiempo).
            bool inItsPath = Mathf.Abs(closestLateral - myLateral) < lateralClear;
            if (inItsPath)
            {
                float room = along - safeGap;
                float capKph = room >= 0f
                    ? otherSpeedKph + Mathf.Sqrt(2f * trafficBrakingDecel * room) * 3.6f
                    : otherSpeedKph + room * 4f;
                speedCapKph = Mathf.Min(speedCapKph, capKph);
            }
        }

        overtakeTarget = passing ? nearestCar : null;
        if (!passing)
        {
            overtakeSide = 0;
        }

        speedCapKph = Mathf.Min(speedCapKph, Mathf.Max(0f, squeezedCapKph));

        float desired = passing ? passOffset : personalBias;
        if (minOffset > maxOffset)
        {
            // Encajonado entre dos coches: se queda donde está.
            desired = myLateral;
        }
        else
        {
            desired = Mathf.Clamp(desired, minOffset, maxOffset);
        }

        return desired;
    }

    private float PurePursuitSteering(Vector3 target)
    {
        Vector3 forward = Flatten(carController.WorldForward);
        Vector3 toTarget = target - transform.position;
        toTarget.y = 0f;
        float alpha = Vector3.SignedAngle(forward, toTarget, Vector3.up);
        float noise = Mathf.Sin(Time.time * steeringNoiseFrequency + steeringNoiseOffset)
            * steeringErrorAtLowDifficulty * 0.3f
            * (1f - effectiveDifficulty);

        if (Mathf.Abs(alpha) > 90f)
        {
            return Mathf.Sign(alpha);
        }

        float distance = Mathf.Max(toTarget.magnitude, 1f);
        float wheelAngle = Mathf.Atan(2f * wheelbase * Mathf.Sin(alpha * Mathf.Deg2Rad) / distance) * Mathf.Rad2Deg;
        // El coche gira menos las ruedas cuanto más rápido va: se divide por lo que puede girar ahora, no por el máximo en parado.
        float availableAngle = carController.CurrentMaximumSteerAngle;
        if (availableAngle < 1f)
        {
            availableAngle = wheelSteerAngle;
        }

        return Mathf.Clamp((wheelAngle + noise) / availableAngle, -1f, 1f);
    }

    private void DriveToPitTarget()
    {
        Vector3 position = transform.position;
        Vector3 goal = pitTarget.position;
        if (approachingPitEntry && !pitApproachPointReached)
        {
            // Primero a un punto antes de la entrada, alineado con el pit lane, para entrar recto y no cortar contra la valla.
            Vector3 approachPoint = GetPitApproachPoint();
            Vector3 toApproach = approachPoint - position;
            toApproach.y = 0f;
            if (toApproach.magnitude < 4f || Vector3.Dot(toApproach, pitLaneDirection) < 0f)
            {
                pitApproachPointReached = true;
            }
            else
            {
                goal = approachPoint;
            }
        }

        Vector3 directionToTarget = goal - position;
        directionToTarget.y = 0f;
        bool finalTarget = goal == pitTarget.position;
        if (!finalTarget || directionToTarget.sqrMagnitude > waypointReachDistance * waypointReachDistance)
        {
            float speedCapKph = pitLaneSpeedKph;
            if (approachingPitEntry && finalTarget)
            {
                // Llega a su box casi parado en vez de clavar los frenos a toda velocidad.
                float metersToStop = Mathf.Max(0f, directionToTarget.magnitude - waypointReachDistance);
                speedCapKph = Mathf.Min(speedCapKph, Mathf.Sqrt(2f * pitBrakingDecel * metersToStop) * 3.6f + 10f);
            }

            DriveTowards(directionToTarget, speedCapKph);
            return;
        }

        if (approachingPitEntry)
        {
            approachingPitEntry = false;
            if (pitStopManager == null
                || !pitStopManager.OnAIReachedPit(this, carController))
            {
                if (pitStopManager != null)
                {
                    pitStopManager.CancelAIPitApproach(carController);
                }

                pitTarget = null;
                needsLineReacquire = true;
            }
        }
        else
        {
            pitTarget = null;
            needsLineReacquire = true;
            if (IsTrackBlockedFromHere())
            {
                // Entre el pit lane y la pista hay una valla: sigue recto por el pit lane hasta que se abra.
                leavingPitLane = true;
                pitLaneLeaveStart = position;
            }
        }
    }

    // Con menos agarre (lluvia, neumáticos fríos o que no tocan) va más despacio: la velocidad de paso por curva
    // va con la raíz del agarre. Con slicks frena antes de los charcos para no hacer aquaplaning.
    private float ConditionsSpeedFactor(Vector3 target)
    {
        if (tyreState == null)
        {
            tyreState = GetComponent<CarTyreState>();
            if (tyreState == null)
            {
                return 1f;
            }
        }

        float factor = Mathf.Sqrt(Mathf.Clamp(tyreState.GripFactor, 0.3f, 1f));
        if (RaceWeather.PuddleDepthAt(target) > 0.15f)
        {
            // Por un charco se levanta el pie: mucho con slicks, un poco con los de lluvia.
            factor *= tyreState.Compound == TyreCompound.Wet ? 0.9f : 0.75f;
        }

        return factor;
    }

    private bool IsPitEntryClose()
    {
        Vector3 forward = Flatten(carController.WorldForward);
        Vector3 toEntry = pitTarget.position - transform.position;
        toEntry.y = 0f;
        Vector3 toApproach = GetPitApproachPoint() - transform.position;
        toApproach.y = 0f;
        return (toEntry.magnitude < 30f && Vector3.Dot(forward, toEntry.normalized) > 0.3f)
            || (toApproach.magnitude < 25f && Vector3.Dot(forward, toApproach.normalized) > 0.3f);
    }

    // Punto antes de la entrada de boxes en la dirección del pit lane (de la entrada hacia la salida).
    private Vector3 GetPitApproachPoint()
    {
        Transform exit = pitTarget.parent != null ? pitTarget.parent.Find("PitExitZone") : null;
        if (exit != null && exit != pitTarget)
        {
            Vector3 lane = exit.position - pitTarget.position;
            lane.y = 0f;
            if (lane.sqrMagnitude > 1f)
            {
                pitLaneDirection = lane.normalized;
            }
        }

        return pitTarget.position - pitLaneDirection * pitApproachDistance;
    }

    // Velocidad máxima para poder frenar hasta la del pit lane al llegar al punto de entrada.
    private float PitApproachSpeedCapKph()
    {
        Vector3 toApproach = GetPitApproachPoint() - transform.position;
        toApproach.y = 0f;
        float meters = Mathf.Max(0f, toApproach.magnitude - 12f);
        float pitSpeed = pitLaneSpeedKph / 3.6f;
        return Mathf.Sqrt(pitSpeed * pitSpeed + 2f * pitBrakingDecel * meters) * 3.6f;
    }

    // Al salir de boxes con una valla entre el pit lane y la pista: avanza por el pit lane hasta tener vía libre.
    // Si no la encuentra en 60 m, reaparece en la pista a su lado en vez de chocar contra la valla.
    private void DriveOutOfPitLane()
    {
        if (!IsTrackBlockedFromHere())
        {
            leavingPitLane = false;
            needsLineReacquire = true;
            DriveRacingLine();
            return;
        }

        if (FlatDistance(transform.position, pitLaneLeaveStart) > 60f)
        {
            leavingPitLane = false;
            RacingLine line = reliableLine != null ? reliableLine : racingLine;
            if (line != null && line.Count >= 3)
            {
                RespawnOnLine(line, line.FindClosestIndex(transform.position), "sale de boxes, pero el pit lane no tiene salida a la pista");
            }

            return;
        }

        DriveTowards(pitLaneDirection * 20f, pitLaneSpeedKph);
    }

    private bool IsTrackBlockedFromHere()
    {
        RacingLine line = reliableLine != null ? reliableLine : racingLine;
        if (line == null || line.Count < 3)
        {
            return false;
        }

        Vector3 from = transform.position + Vector3.up * 0.6f;
        int nearest = line.FindClosestIndex(transform.position);
        // Hacia un punto algo por delante en la trazada, que es hacia donde va a ir.
        Vector3 to = line.GetPointAhead(nearest, 10f) + Vector3.up * 0.6f;
        Vector3 path = to - from;
        foreach (RaycastHit hit in Physics.RaycastAll(from, path.normalized, path.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.attachedRigidbody == null && hit.normal.y < 0.6f)
            {
                return true;
            }
        }

        return false;
    }

    private void DriveWaypoints()
    {
        Transform target = waypoints[targetWaypointIndex];
        if (target == null)
        {
            return;
        }

        Vector3 directionToTarget = target.position - transform.position;
        directionToTarget.y = 0f;

        if (directionToTarget.sqrMagnitude <= waypointReachDistance * waypointReachDistance)
        {
            AdvanceWaypoint();
            target = waypoints[targetWaypointIndex];
            if (target == null)
            {
                return;
            }

            directionToTarget = target.position - transform.position;
            directionToTarget.y = 0f;
        }

        DriveTowards(directionToTarget);
    }

    private void DriveTowards(Vector3 directionToTarget, float maxSpeedKph = float.MaxValue)
    {
        if (directionToTarget.sqrMagnitude < 0.001f)
        {
            carController.SetExternalDriveInput(0f, 0f, 0f, 0f);
            return;
        }

        Vector3 vehicleForward = Flatten(carController.WorldForward);
        float turnAngle = Vector3.SignedAngle(vehicleForward, directionToTarget.normalized, Vector3.up);
        float steeringError = Mathf.Sin(Time.time * steeringNoiseFrequency + steeringNoiseOffset)
            * steeringErrorAtLowDifficulty
            * (1f - effectiveDifficulty);
        float steering = Mathf.Clamp((turnAngle + steeringError) / maximumSteerAngle, -1f, 1f);

        float turnAmount = Mathf.Clamp01(Mathf.Abs(turnAngle) / 90f);
        float skillSpeedFactor = Mathf.Lerp(0.6f, 1f, effectiveDifficulty);
        float cornerSpeedFactor = Mathf.Lerp(1f, 1f - cornerSpeedReduction, turnAmount);
        ApplyDrive(steering, Mathf.Min(maxSpeedKph, cruiseSpeedKph * skillSpeedFactor * cornerSpeedFactor));
    }

    private void ApplyDrive(float steering, float targetSpeedKph)
    {
        float currentSpeedKph = carController.CurrentSpeedKph;
        // Acelera a fondo hasta casi su velocidad objetivo (antes aflojaba demasiado pronto y salía lenta de las curvas).
        float throttle = currentSpeedKph < targetSpeedKph
            ? Mathf.Clamp01((targetSpeedKph - currentSpeedKph) / 7f)
            : 0f;
        float brake = currentSpeedKph > targetSpeedKph + 4f
            ? Mathf.Clamp01((currentSpeedKph - targetSpeedKph) / 16f)
            : 0f;

        lastSteering = steering;
        lastThrottle = throttle;
        carController.SetExternalDriveInput(steering, throttle, brake, 0f);
    }

    // Si acelera pero no avanza (contra una valla, por ejemplo), da marcha atrás con el volante al revés.
    private bool UpdateRecovery()
    {
        if (reverseTimer > 0f)
        {
            reverseTimer -= Time.fixedDeltaTime;
            carController.SetExternalDriveInput(reverseSteering, -1f, 0f, 0f);
            if (reverseTimer <= 0f)
            {
                // Después de atascarse, a lo seguro: la trazada fiable durante un rato.
                needsLineReacquire = true;
                lastThrottle = 0f;
                FallBackToReliableLine();
            }

            return true;
        }

        bool stuck = lastThrottle > 0.3f && carController.CurrentSpeedKph < 3f;
        stuckTimer = stuck ? stuckTimer + Time.fixedDeltaTime : 0f;
        if (stuckTimer < stuckSeconds)
        {
            return false;
        }

        StartRecovery();
        return true;
    }

    // Muy lejos de la trazada fiable, o bastante por debajo de ella (se ha caído del circuito), durante un rato:
    // reaparece sobre la trazada mirando hacia delante, parado. Evita que la IA se pierda para siempre.
    private bool UpdateRespawn()
    {
        RacingLine line = reliableLine != null ? reliableLine : racingLine;
        if (line == null || line.Count < 3)
        {
            return false;
        }

        Vector3 position = transform.position;
        int nearest = line.FindClosestIndex(position);
        Vector3 linePoint = line.GetPoint(nearest);
        // Fuera del circuito, caído, volcado, sin tocar el suelo (más que un salto) o atascado una y otra vez en el mismo sitio.
        bool lost = FlatDistance(linePoint, position) > respawnDistance
            || position.y < linePoint.y - 6f
            || Vector3.Angle(transform.up, Vector3.up) > 70f
            || !carController.AnyWheelOnGround
            || consecutiveStucks >= 4;
        lostTimer = lost ? lostTimer + Time.fixedDeltaTime : 0f;
        if (lostTimer < respawnAfterSeconds)
        {
            return false;
        }

        lostTimer = 0f;
        RespawnOnLine(line, nearest, "se había salido del circuito");
        return true;
    }

    private void RespawnOnLine(RacingLine line, int index, string reason)
    {
        Vector3 linePoint = line.GetPoint(index);
        Vector3 direction = line.GetPoint(index + 1) - line.GetPoint(index - 1);
        direction.y = 0f;
        Rigidbody body = carController.GetComponent<Rigidbody>();
        // Derecho y con el morro hacia delante en la trazada, esté como esté el coche ahora (incluso volcado).
        Vector3 localForward = transform.InverseTransformDirection(carController.WorldForward);
        localForward.y = 0f;
        if (localForward.sqrMagnitude < 0.0001f)
        {
            localForward = Vector3.forward;
        }

        Quaternion rotation = Quaternion.LookRotation(Flatten(direction)) * Quaternion.Inverse(Quaternion.LookRotation(localForward.normalized));
        Vector3 spawn = linePoint + Vector3.up * 1.5f;
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = spawn;
            body.rotation = rotation;
        }

        transform.SetPositionAndRotation(spawn, rotation);
        FallBackToReliableLine();
        needsLineReacquire = true;
        reverseTimer = 0f;
        stuckTimer = 0f;
        consecutiveStucks = 0;
        lostTimer = 0f;
        // Si iba saliendo de boxes, ya está en la pista: se olvida de la salida (antes volvía hacia ella y se atascaba en bucle).
        leavingPitLane = false;
        pitApproachPointReached = false;
        if (!approachingPitEntry)
        {
            pitTarget = null;
        }

        // Unos segundos de fantasma, para que nadie choque con él mientras arranca desde parado.
        CarGhost.Begin(carController, 3f);
        RespawnCount++;
        Debug.Log($"'{name}' {reason}: reaparece en la trazada ({spawn}).", this);
    }

    // Parado detrás de un coche que no se mueve y sin hueco para pasarle: al rato, marcha atrás para buscar otro camino.
    private void UpdateBlocked(float trafficSpeedCapKph, float currentSpeedKph)
    {
        bool blocked = trafficSpeedCapKph < 5f && currentSpeedKph < 3f;
        blockedTimer = blocked ? blockedTimer + Time.fixedDeltaTime : 0f;
        if (blockedTimer >= 4f)
        {
            blockedTimer = 0f;
            StartRecovery();
        }
    }

    private void StartRecovery()
    {
        // Si se vuelve a atascar en el mismo sitio poco después, la marcha atrás dura más y se gira hacia el otro lado.
        Vector3 position = transform.position;
        bool sameSpot = Time.time - lastStuckTime < 10f && FlatDistance(position, lastStuckPosition) < 5f;
        consecutiveStucks = sameSpot ? consecutiveStucks + 1 : 1;
        lastStuckTime = Time.time;
        lastStuckPosition = position;

        stuckTimer = 0f;
        reverseTimer = reverseSeconds * Mathf.Min(3, consecutiveStucks);
        float steerSign = Mathf.Abs(lastSteering) > 0.05f ? Mathf.Sign(lastSteering) : 1f;
        reverseSteering = consecutiveStucks % 2 == 1 ? -steerSign : steerSign;
    }

    private void AdvanceWaypoint()
    {
        int nextIndex = targetWaypointIndex + 1;
        if (nextIndex >= waypoints.Length)
        {
            nextIndex = loopRoute ? 0 : waypoints.Length - 1;
        }

        targetWaypointIndex = nextIndex;
    }

    public void SetPitStopHold(bool held)
    {
        pitStopHeld = held;
        stuckTimer = 0f;
        reverseTimer = 0f;
        if (held && carController != null)
        {
            carController.SetExternalDriveInput(0f, 0f, 1f, 1f);
        }
    }

    public void DriveToPitEntry(PitStopManager manager, Transform entry)
    {
        pitStopManager = manager;
        pitTarget = entry;
        approachingPitEntry = true;
        pitApproachPointReached = false;
        leavingPitLane = false;
        pitStopHeld = false;
    }

    public void StopAtPitBox()
    {
        pitTarget = null;
        approachingPitEntry = false;
        SetPitStopHold(true);
    }

    public void DriveToPitExit(Transform exit)
    {
        pitTarget = exit;
        approachingPitEntry = false;
        leavingPitLane = false;
    }

    private static Vector3 Flatten(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude < 0.0001f ? Vector3.forward : direction.normalized;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private void OnDisable()
    {
        if (carController != null)
        {
            carController.SetExternalDriveInput(0f, 0f, 0f, 0f);
        }
    }

    private void OnValidate()
    {
        waypointReachDistance = Mathf.Max(0.1f, waypointReachDistance);
        maximumSteerAngle = Mathf.Max(1f, maximumSteerAngle);
        cruiseSpeedKph = Mathf.Max(1f, cruiseSpeedKph);
    }
}
