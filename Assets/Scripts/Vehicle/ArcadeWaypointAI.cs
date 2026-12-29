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

    [System.Serializable]
    private struct DriverPersonality
    {
        [Tooltip("Ganas de adelantar: con más, sale a pasar antes y deja menos distancia al de delante.")]
        [Range(0f, 1f)] public float aggression;
        [Tooltip("Cuánto defiende la posición tapando el interior de la curva que viene.")]
        [Range(0f, 1f)] public float defensiveness;
        [Tooltip("Regularidad: con menos, más errores, más variación de ritmo y más imprecisión con el volante.")]
        [Range(0f, 1f)] public float consistency;
        [Tooltip("-1 = frena pronto y suave; 1 = frena tarde y fuerte.")]
        [Range(-1f, 1f)] public float brakingStyle;
    }

    [Header("Personalidad del piloto")]
    [Tooltip("Si está activo, cada piloto sale con una personalidad al azar (según la dificultad); si no, se usa la de abajo.")]
    [SerializeField] private bool randomizePersonality = true;
    [SerializeField] private DriverPersonality personality = new DriverPersonality
    {
        aggression = 0.5f, defensiveness = 0.5f, consistency = 0.6f, brakingStyle = 0f,
    };

    [Header("Realismo: frenada y aprendizaje")]
    [Tooltip("La IA calcula su propia frenada antes de cada curva (cada piloto frena en un sitio distinto). "
        + "Si se desactiva usa las velocidades de la trazada tal cual, como antes.")]
    [SerializeField] private bool useDriverBrakingModel = true;
    [Tooltip("Cuánto cambia la deceleración de frenada según el estilo del piloto (0,08 = ±8 %).")]
    [SerializeField, Range(0f, 0.2f)] private float brakingStyleRange = 0.08f;
    [Tooltip("La IA aprende cada curva durante la carrera: si se abre o derrapa entra más despacio la vuelta siguiente; "
        + "si la hace limpia, apura un poco más.")]
    [SerializeField] private bool learnCorners = true;
    [Tooltip("Metros que se puede abrir hacia el exterior de la curva (respecto a donde quería ir) antes de considerar que se ha pasado.")]
    [SerializeField, Min(0.3f)] private float learnDeviation = 1.8f;
    [Tooltip("Cuánto baja la velocidad de una curva cada vez que se pasa (0,03 = 3 %).")]
    [SerializeField, Range(0f, 0.1f)] private float learnPenalty = 0.03f;
    [Tooltip("Cuánto sube la velocidad de una curva cada vez que la hace limpia (0,006 = 0,6 %).")]
    [SerializeField, Range(0f, 0.03f)] private float learnReward = 0.006f;
    [Tooltip("Lo máximo que puede apurar por encima de la trazada con dificultad 1 (0,04 = 4 %).")]
    [SerializeField, Range(0f, 0.1f)] private float learnMaxGain = 0.04f;
    [Tooltip("Ángulo de derrape (grados) a partir del cual cuenta como que se ha pasado en la curva (para aprenderla).")]
    [SerializeField, Range(5f, 45f)] private float learnSlipAngle = 18f;
    [Tooltip("Ángulo de derrape (grados) a partir del cual levanta el pie del acelerador.")]
    [SerializeField, Range(3f, 30f)] private float slipAngleLimit = 12f;
    [Tooltip("Segundos que tarda en pisar el acelerador a fondo (un piloto lo aprieta poco a poco al salir de la curva).")]
    [SerializeField, Range(0f, 0.6f)] private float throttleRampSeconds = 0.25f;
    [Tooltip("Segundos que tarda en pisar el freno a fondo.")]
    [SerializeField, Range(0f, 0.3f)] private float brakeRampSeconds = 0.08f;

    [Header("Realismo: errores")]
    [Tooltip("Probabilidad base de cometer un error en cada curva (se pasa de frenada, frena demasiado pronto o duda con el volante). "
        + "Baja con la dificultad y la regularidad, y sube con un coche pegado detrás.")]
    [SerializeField, Range(0f, 0.3f)] private float mistakeChancePerCorner = 0.06f;

    [Header("Realismo: defensa")]
    [Tooltip("Segundos de distancia a partir de los cuales el de detrás se considera una amenaza (con defensa máxima).")]
    [SerializeField, Range(0.2f, 1.5f)] private float defendTimeGap = 0.8f;
    [Tooltip("Metros antes de la curva en los que decide si tapa el interior. Solo hace un movimiento: no zigzaguea.")]
    [SerializeField, Min(10f)] private float defendCornerDistance = 90f;
    [Tooltip("Lo máximo que se mete hacia el interior para defender (m).")]
    [SerializeField, Min(0f)] private float defendMaxOffset = 2.2f;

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

    // Realismo.
    private enum MistakeType { None, LateBraking, EarlyBraking, SteeringWobble }
    private readonly Dictionary<RacingLine, float[]> cornerLearning = new Dictionary<RacingLine, float[]>();
    private float smoothThrottle;
    private float smoothBrake;
    private int nextCornerIndex = -1;
    private float nextCornerDistance = float.MaxValue;
    private int trackedCornerIndex = -1;
    private RacingLine trackedCornerLine;
    private float cornerMaxDeviation;
    private bool cornerHadTrouble;
    private float troubleCooldownUntil;
    private MistakeType mistake;
    private int mistakeCornerIndex = -1;
    private float mistakeUntilTime;
    private float pressure;
    private int defendSide;
    private int defendCornerIndex = -1;
    private ArcadeCarController defendAgainst;
    private Rigidbody body;

    public int RespawnCount { get; private set; }
    private static bool warnedNoReliableLine;

    public float EffectiveDifficulty => effectiveDifficulty;
    public string DriverName => !string.IsNullOrWhiteSpace(driverName)
        ? driverName
        : name.StartsWith("Coche") && name.Length > 5 ? name.Substring(5).Trim() : name;
    // La parrilla (RaceGrid) pone nombre a cada rival.
    public void SetDriverName(string newName) => driverName = newName;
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
        body = carController.GetComponent<Rigidbody>();
        if (randomizePersonality)
        {
            // Los pilotos buenos suelen ser más regulares; el resto de rasgos es de cada uno.
            personality.aggression = Random.Range(0.15f, 0.95f);
            personality.defensiveness = Random.Range(0.2f, 1f);
            personality.consistency = Mathf.Clamp01(Random.Range(0.25f, 0.75f) + effectiveDifficulty * 0.25f);
            personality.brakingStyle = Random.Range(-1f, 1f);
        }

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
            smoothThrottle = 0f;
            smoothBrake = 0f;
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

        // Ritmo del piloto: su dificultad y una variación lenta (más cuanto menos regular es), como quien no hace dos vueltas iguales.
        float paceNoise = (Mathf.PerlinNoise(Time.time * 0.05f, paceSeed) * 2f - 1f)
            * paceVariation * Mathf.Lerp(1.5f, 0.5f, personality.consistency);
        float paceFactor = Mathf.Lerp(slowestPaceFactor, 1f, effectiveDifficulty) * racingSpeedMultiplier * (1f + paceNoise);

        GetLineTarget(racingLine, lineIndex, lookAhead, currentSpeedKph, paceFactor, true, out Vector3 target, out float lineSpeedKph);
        UpdateCornerTracking(position, inTraffic);

        // Cambio de trazada en curso: se pasa poco a poco de la anterior a la nueva, sin volantazos.
        if (previousLine != null)
        {
            previousLineIndex = previousLine.FindClosestIndex(position, previousLineIndex, 3, 12);
            GetLineTarget(previousLine, previousLineIndex, lookAhead, currentSpeedKph, paceFactor, false, out Vector3 previousTarget, out float previousSpeedKph);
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

        float targetSpeedKph = Mathf.Min(lineSpeedKph * ConditionsSpeedFactor(target), trafficSpeedCapKph);
        if (defendSide != 0)
        {
            // Defendiendo por el interior la curva es más cerrada: entra un poco más despacio (se pierde algo de tiempo, como en la realidad).
            targetSpeedKph *= 0.97f;
        }
        if (pitTarget != null && approachingPitEntry)
        {
            // Va a boxes: frena con tiempo para llegar a la entrada a la velocidad del pit lane.
            targetSpeedKph = Mathf.Min(targetSpeedKph, PitApproachSpeedCapKph());
        }

        ApplyDrive(PurePursuitSteering(target), targetSpeedKph);
    }

    // Punto al que apuntar y velocidad máxima que permite una trazada desde el punto 'index' (ya con el ritmo del piloto).
    // 'primary' = la trazada que sigue ahora (no la anterior de un cambio de trazada): solo esa detecta curvas y aprende.
    private void GetLineTarget(RacingLine line, int index, float lookAhead, float currentSpeedKph, float pace, bool primary,
        out Vector3 target, out float lineSpeedKph)
    {
        int lookAheadIndex = index + Mathf.RoundToInt(lookAhead / line.PointSpacing);
        float clampedOffset = Mathf.Clamp(lateralOffset, -line.GetLeftRoom(lookAheadIndex), line.GetRightRoom(lookAheadIndex));
        target = line.GetPointAhead(index, lookAhead) + line.GetRight(lookAheadIndex) * clampedOffset;
        lineSpeedKph = PlanSpeedKph(line, index, currentSpeedKph, pace, primary);
    }

    // Planificación de la velocidad, como un piloto: mira las curvas que vienen, la velocidad a la que cree que se pueden pasar
    // (la del agarre lateral, corregida por lo que ha aprendido de cada curva) y calcula dónde tiene que empezar a frenar con SU
    // frenada (tarde y fuerte, o pronto y suave). Además localiza la próxima curva, para los errores, la defensa y los adelantamientos.
    private float PlanSpeedKph(RacingLine line, int index, float currentSpeedKph, float pace, bool primary)
    {
        float spacing = line.PointSpacing;
        float speed = currentSpeedKph / 3.6f;
        float reactionDistance = speed * reactionTime;
        float topCornerSpeed = line.GetTopSpeedKph() * 0.9f;
        float[] learned = primary && learnCorners ? GetLearning(line) : null;

        // Mismo criterio que la trazada: bajar todas las velocidades un X % equivale a frenar con X² menos de deceleración.
        float decel = line.BrakingDeceleration * pace * pace * (1f + personality.brakingStyle * brakingStyleRange);
        bool mistakeActive = primary && mistake != MistakeType.None && Time.time < mistakeUntilTime;
        if (mistakeActive && mistake == MistakeType.LateBraking)
        {
            decel *= 1.3f;
        }
        else if (mistakeActive && mistake == MistakeType.EarlyBraking)
        {
            decel *= 0.8f;
        }

        float horizon = Mathf.Min(450f, speed * speed / (2f * decel) + reactionDistance + spacing * 3f);
        float scanDistance = primary ? Mathf.Max(horizon, defendCornerDistance + 30f) : horizon;
        int pointCount = Mathf.Min(line.Count - 1, Mathf.CeilToInt(scanDistance / spacing) + 1);

        float best = float.MaxValue;
        float legacyBest = float.MaxValue;
        int reactionPoints = Mathf.CeilToInt(reactionDistance / spacing) + 1;

        // Próxima curva: el primer mínimo de velocidad de paso por curva por delante (saltando la salida de la curva actual).
        bool skippingExit = true;
        bool foundCorner = false;
        bool cornerClosed = false;
        float cornerMinimum = float.MaxValue;
        int cornerOffset = 0;

        for (int i = 0; i <= pointCount; i++)
        {
            int pointIndex = index + i;
            float distance = i * spacing;
            float rawCornerKph = line.GetCornerSpeedKph(pointIndex);

            if (primary && !cornerClosed)
            {
                if (skippingExit)
                {
                    skippingExit = rawCornerKph < topCornerSpeed && line.GetCornerSpeedKph(pointIndex + 1) >= rawCornerKph - 0.01f;
                }

                if (!skippingExit)
                {
                    if (rawCornerKph < topCornerSpeed && rawCornerKph < cornerMinimum)
                    {
                        cornerMinimum = rawCornerKph;
                        cornerOffset = i;
                        foundCorner = true;
                    }
                    else if (foundCorner && (rawCornerKph >= topCornerSpeed || rawCornerKph > cornerMinimum * 1.15f))
                    {
                        cornerClosed = true;
                    }
                }
            }

            if (!useDriverBrakingModel)
            {
                if (i <= reactionPoints)
                {
                    legacyBest = Mathf.Min(legacyBest, line.GetSpeedKph(pointIndex) * pace);
                }

                continue;
            }

            if (distance > horizon)
            {
                continue;
            }

            float corner = rawCornerKph / 3.6f * pace;
            if (learned != null)
            {
                corner *= learned[line.Wrap(pointIndex)];
            }

            if (mistakeActive && Mathf.Abs(SignedDelta(line, pointIndex, mistakeCornerIndex)) <= 4)
            {
                // Se pasa de frenada y entra pasado, o se queda corto y la hace lenta.
                corner *= mistake == MistakeType.LateBraking ? 1.05f : mistake == MistakeType.EarlyBraking ? 0.93f : 1f;
            }

            // Hasta que reacciona no frena: la frenada empieza 'reactionPoints' puntos antes (igual que la trazada original).
            float allowed = Mathf.Sqrt(corner * corner + 2f * decel * Mathf.Max(0f, distance - reactionPoints * spacing));
            best = Mathf.Min(best, allowed);
        }

        if (primary)
        {
            nextCornerIndex = foundCorner ? line.Wrap(index + cornerOffset) : -1;
            nextCornerDistance = foundCorner ? cornerOffset * spacing : float.MaxValue;
        }

        if (!useDriverBrakingModel)
        {
            return legacyBest;
        }

        return best * 3.6f;
    }

    private float[] GetLearning(RacingLine line)
    {
        if (!cornerLearning.TryGetValue(line, out float[] values) || values.Length != line.Count)
        {
            values = new float[line.Count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = 1f;
            }

            cornerLearning[line] = values;
        }

        return values;
    }

    private void AdjustLearning(RacingLine line, int center, int before, int after, float amount)
    {
        float[] values = GetLearning(line);
        float maximum = 1f + learnMaxGain * effectiveDifficulty;
        for (int i = -before; i <= after; i++)
        {
            int k = line.Wrap(center + i);
            values[k] = Mathf.Clamp(values[k] + amount, 0.9f, maximum);
        }
    }

    // Distancia en puntos de 'from' a 'to' a lo largo de la vuelta: positiva si 'to' está por delante.
    private static int SignedDelta(RacingLine line, int from, int to)
    {
        int count = line.Count;
        int delta = ((to - from) % count + count) % count;
        return delta > count / 2 ? delta - count : delta;
    }

    // Sigue la curva que viene: al empezar decide si va a cometer un error; mientras la hace mide si se abre o derrapa
    // (y entonces la "aprende" más lenta); al acabarla limpia, la apura un poco más la vuelta siguiente.
    private void UpdateCornerTracking(Vector3 position, bool inTraffic)
    {
        if (trackedCornerLine != racingLine)
        {
            trackedCornerLine = racingLine;
            trackedCornerIndex = -1;
        }

        if (trackedCornerIndex >= 0)
        {
            int toCorner = SignedDelta(racingLine, lineIndex, trackedCornerIndex);
            bool passed = toCorner < -1;
            bool moved = nextCornerIndex >= 0 && Mathf.Abs(SignedDelta(racingLine, trackedCornerIndex, nextCornerIndex)) > 8;
            if (passed || moved)
            {
                FinishCorner();
            }
            else if (nextCornerIndex >= 0)
            {
                trackedCornerIndex = nextCornerIndex;
            }
        }

        if (trackedCornerIndex < 0 && nextCornerIndex >= 0 && SignedDelta(racingLine, lineIndex, nextCornerIndex) >= 2)
        {
            trackedCornerIndex = nextCornerIndex;
            cornerMaxDeviation = 0f;
            cornerHadTrouble = false;
            RollMistake();
        }

        if (trackedCornerIndex < 0)
        {
            return;
        }

        // ¿Se abre hacia el exterior de la curva respecto a donde quería ir? (cortar un poco por dentro es normal y no cuenta).
        float myLateral = Vector3.Dot(position - racingLine.GetPoint(lineIndex), racingLine.GetRight(lineIndex));
        float inside = racingLine.GetInsideSign(trackedCornerIndex);
        float deviation = inside != 0f ? -(myLateral - lateralOffset) * inside : Mathf.Abs(myLateral - lateralOffset);
        cornerMaxDeviation = Mathf.Max(cornerMaxDeviation, deviation);
        bool sliding = SlipAngleDegrees() > learnSlipAngle;
        bool nearCorner = Mathf.Abs(SignedDelta(racingLine, lineIndex, trackedCornerIndex)) < 25;
        if (learnCorners && !inTraffic && nearCorner && (deviation > learnDeviation || sliding)
            && Time.time > troubleCooldownUntil && !IsMistakeActive())
        {
            // Se ha pasado: la próxima vez frena antes y entra más despacio en esta curva.
            AdjustLearning(racingLine, trackedCornerIndex, 18, 4, -learnPenalty);
            cornerHadTrouble = true;
            troubleCooldownUntil = Time.time + 2f;
        }

        if (inTraffic)
        {
            // Con coches alrededor no se sabe si se ha separado de la trazada por la curva o por esquivar: no cuenta como limpia.
            cornerHadTrouble = true;
        }
    }

    private void FinishCorner()
    {
        if (learnCorners && !cornerHadTrouble && !IsMistakeActive() && cornerMaxDeviation < learnDeviation * 0.5f)
        {
            AdjustLearning(racingLine, trackedCornerIndex, 15, 5, learnReward);
        }

        if (mistake != MistakeType.None && mistakeCornerIndex == trackedCornerIndex)
        {
            mistake = MistakeType.None;
        }

        trackedCornerIndex = -1;
    }

    // Errores humanos: más con poca dificultad o poca regularidad, y más con un coche pegado detrás (presión).
    private void RollMistake()
    {
        mistake = MistakeType.None;
        float chance = mistakeChancePerCorner
            * (1f - 0.8f * effectiveDifficulty)
            * Mathf.Lerp(1.6f, 0.4f, personality.consistency)
            * (1f + pressure);
        if (Random.value >= chance)
        {
            return;
        }

        float pick = Random.value;
        // Los que frenan tarde se pasan de frenada más a menudo; los que frenan pronto se quedan cortos.
        float lateShare = Mathf.Lerp(0.25f, 0.65f, (personality.brakingStyle + 1f) * 0.5f);
        mistake = pick < lateShare ? MistakeType.LateBraking : pick < 0.85f ? MistakeType.EarlyBraking : MistakeType.SteeringWobble;
        mistakeCornerIndex = trackedCornerIndex;
        mistakeUntilTime = Time.time + 8f;
    }

    private bool IsMistakeActive() => mistake != MistakeType.None && Time.time < mistakeUntilTime;

    // Ángulo entre hacia dónde mira el coche y hacia dónde va de verdad (derrape).
    private float SlipAngleDegrees()
    {
        if (body == null)
        {
            return 0f;
        }

        Vector3 velocity = body.linearVelocity;
        velocity.y = 0f;
        if (velocity.sqrMagnitude < 25f)
        {
            return 0f;
        }

        return Vector3.Angle(Flatten(carController.WorldForward), velocity);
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
        // Los agresivos se pegan más al de delante; los prudentes dejan más hueco.
        float safeGap = Mathf.Max(followGap, carLength + mySpeed * followTimeGap * Mathf.Lerp(1.3f, 0.75f, personality.aggression));
        // Hasta dónde mira por detrás (para notar la presión y defenderse).
        float behindDistance = Mathf.Min(60f, mySpeed * defendTimeGap * 1.5f + carLength + 5f);
        // Lo bastante lejos para poder parar detrás de un coche parado.
        float detectionDistance = Mathf.Max(carDetectionDistance, mySpeed * 2.5f, mySpeed * mySpeed / (2f * trafficBrakingDecel) + safeGap);

        float minOffset = float.MinValue;
        float maxOffset = float.MaxValue;
        float passOffset = 0f;
        bool passing = false;
        float nearestAhead = float.MaxValue;
        ArcadeCarController nearestCar = null;
        float squeezedCapKph = float.MaxValue;
        ArcadeCarController attacker = null;
        float attackerGap = float.MaxValue;
        pressure = 0f;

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
                Mathf.CeilToInt(Mathf.Max(carLength + 4f, behindDistance) / spacing), Mathf.CeilToInt(detectionDistance / spacing) + 4);
            int indexDelta = otherIndex - lineIndex;
            float along = Mathf.Repeat(indexDelta * spacing + trackLength * 0.5f, trackLength) - trackLength * 0.5f;
            if (along > detectionDistance || along < -behindDistance - carLength)
            {
                continue;
            }

            // Detrás: presión (más errores) y posible defensa de la posición.
            if (along < -lengthClear)
            {
                float otherSpeed = Mathf.Max(other.CurrentSpeedKph / 3.6f, 5f);
                float gapSeconds = Mathf.Max(0f, -along - carLength) / otherSpeed;
                if (gapSeconds < 1f)
                {
                    pressure = Mathf.Max(pressure, 1f - gapSeconds);
                }

                float threatGap = defendTimeGap * Mathf.Lerp(0.5f, 1f, personality.defensiveness);
                bool closingIn = otherSpeed - mySpeed > -0.5f;
                if (gapSeconds < threatGap && closingIn && gapSeconds < attackerGap)
                {
                    attackerGap = gapSeconds;
                    attacker = other;
                }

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
            bool wantsToPass = closing > Mathf.Lerp(1.8f, 0.6f, personality.aggression)
                && timeToReach < Mathf.Lerp(2f, 4f, personality.aggression);
            // Con una curva cerca se ataca por el interior, que es por donde se adelanta de verdad (frenando más tarde dentro).
            float attackInside = nextCornerIndex >= 0 && nextCornerDistance < 70f ? racingLine.GetInsideSign(nextCornerIndex) : 0f;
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
                else if (rightFits && leftFits && attackInside != 0f)
                {
                    side = attackInside > 0f ? 1 : -1;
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

        float defendOffset = UpdateDefence(attacker, passing, ref inTraffic);
        float desired = passing ? passOffset : defendSide != 0 ? defendOffset : personalBias;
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

    // Defensa de la posición, con las normas de deportividad de las carreras reales (y de GT Sophy):
    //  - Solo si el de detrás está cerca y llega una curva: se mete hacia el interior antes de la frenada para tapar el hueco.
    //  - Un único movimiento: elegido el lado, no se cambia hasta pasar la curva (nada de zigzag para bloquear).
    //  - Si el otro ya está a su lado, no se defiende: manda la regla de no cerrarle la puerta (está en ComputeTrafficOffset).
    private float UpdateDefence(ArcadeCarController attacker, bool passing, ref bool inTraffic)
    {
        if (defendSide != 0)
        {
            bool cornerPassed = defendCornerIndex < 0 || SignedDelta(racingLine, lineIndex, defendCornerIndex) < -2;
            if (attacker == null || passing || cornerPassed)
            {
                defendSide = 0;
                defendCornerIndex = -1;
                defendAgainst = null;
            }
        }

        if (defendSide == 0 && attacker != null && !passing && personality.defensiveness > 0.15f
            && nextCornerIndex >= 0 && nextCornerDistance < defendCornerDistance && nextCornerDistance > 8f)
        {
            float inside = racingLine.GetInsideSign(nextCornerIndex);
            if (inside != 0f)
            {
                defendSide = inside > 0f ? 1 : -1;
                defendCornerIndex = nextCornerIndex;
                defendAgainst = attacker;
            }
        }

        if (defendSide == 0)
        {
            return 0f;
        }

        inTraffic = true;
        float amount = defendMaxOffset * Mathf.Lerp(0.5f, 1f, personality.defensiveness);
        return defendSide > 0
            ? Mathf.Min(amount, racingLine.GetRightRoom(lineIndex) * 0.9f)
            : -Mathf.Min(amount, racingLine.GetLeftRoom(lineIndex) * 0.9f);
    }

    private float PurePursuitSteering(Vector3 target)
    {
        Vector3 forward = Flatten(carController.WorldForward);
        Vector3 toTarget = target - transform.position;
        toTarget.y = 0f;
        float alpha = Vector3.SignedAngle(forward, toTarget, Vector3.up);
        // Imprecisión del volante: ruido suave (no un seno perfecto), mayor con poca dificultad o poca regularidad.
        float noise = (Mathf.PerlinNoise(Time.time * steeringNoiseFrequency, steeringNoiseOffset) * 2f - 1f)
            * steeringErrorAtLowDifficulty * 0.3f
            * (1f - effectiveDifficulty)
            * Mathf.Lerp(1.4f, 0.6f, personality.consistency);
        if (IsMistakeActive() && mistake == MistakeType.SteeringWobble && nextCornerDistance < 40f)
        {
            // Error: duda a la entrada de la curva, corrige de más y pierde la trazada un momento.
            noise += (Mathf.PerlinNoise(Time.time * 4f, steeringNoiseOffset + 50f) * 2f - 1f) * 7f;
        }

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
        if (UsesRacingLine)
        {
            // Solo cuando la entrada viene de verdad por delante en la vuelta: en circuitos con una parte pasando junto
            // al pit lane (las eses al lado de la recta) no se tira a por la entrada a través del césped y el muro.
            int count = racingLine.Count;
            int entryIndex = racingLine.FindClosestIndex(pitTarget.position);
            float metersAhead = (((entryIndex - lineIndex) % count) + count) % count * racingLine.PointSpacing;
            if (metersAhead > 60f)
            {
                return false;
            }
        }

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

        // Si el coche derrapa (se le va la trasera), levanta el pie como haría un piloto en vez de seguir a fondo.
        float slip = SlipAngleDegrees();
        if (slip > slipAngleLimit)
        {
            throttle *= Mathf.Clamp01(1f - (slip - slipAngleLimit) / 15f);
        }

        // Pedales progresivos: el acelerador se aprieta poco a poco (más rápido los agresivos) y se suelta de golpe;
        // el freno entra muy rápido pero no instantáneo.
        float dt = Time.fixedDeltaTime;
        float throttleRamp = throttleRampSeconds * Mathf.Lerp(1.3f, 0.7f, personality.aggression);
        smoothThrottle = throttle > smoothThrottle && throttleRamp > 0.001f
            ? Mathf.MoveTowards(smoothThrottle, throttle, dt / throttleRamp)
            : throttle;
        smoothBrake = brake > smoothBrake && brakeRampSeconds > 0.001f
            ? Mathf.MoveTowards(smoothBrake, brake, dt / brakeRampSeconds)
            : Mathf.MoveTowards(smoothBrake, brake, dt / 0.06f);

        lastSteering = steering;
        lastThrottle = smoothThrottle;
        carController.SetExternalDriveInput(steering, smoothThrottle, smoothBrake, 0f);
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
        mistake = MistakeType.None;
        trackedCornerIndex = -1;
        defendSide = 0;
        smoothThrottle = 0f;
        smoothBrake = 0f;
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

    // Con el coche seleccionado: la próxima curva que tiene en cuenta (amarillo; rojo si va a cometer un error en ella)
    // y hacia qué lado se está defendiendo (azul).
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || racingLine == null || racingLine.Count < 3 || nextCornerIndex < 0)
        {
            return;
        }

        Vector3 corner = racingLine.GetPoint(nextCornerIndex) + Vector3.up * 0.5f;
        Gizmos.color = IsMistakeActive() && mistakeCornerIndex == trackedCornerIndex ? Color.red : Color.yellow;
        Gizmos.DrawWireSphere(corner, 1.5f);
        Gizmos.DrawLine(transform.position + Vector3.up * 0.5f, corner);
        if (defendSide != 0 && defendAgainst != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(transform.position + Vector3.up, defendAgainst.transform.position + Vector3.up);
        }
    }

    private void OnValidate()
    {
        waypointReachDistance = Mathf.Max(0.1f, waypointReachDistance);
        maximumSteerAngle = Mathf.Max(1f, maximumSteerAngle);
        cruiseSpeedKph = Mathf.Max(1f, cruiseSpeedKph);
    }
}
