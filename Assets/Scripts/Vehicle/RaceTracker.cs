using System;
using System.Collections.Generic;
using UnityEngine;

// Lleva la carrera de todos los coches (jugador e IA): vueltas, tiempos, posiciones y vuelta rápida.
// Sigue a cada coche por la trazada fiable con puntos de control, así que una vuelta solo cuenta cuando se ha recorrido
// el circuito entero: no cuenta al salir de la parrilla si está antes de la meta, ni pasando la meta marcha atrás,
// ni atajando, y no depende de hacia dónde mire el trigger de meta. RaceHudController lo crea solo.
[DisallowMultipleComponent]
public sealed class RaceTracker : MonoBehaviour
{
    public sealed class Entry
    {
        public ArcadeCarController Car;
        public string Name;
        public bool IsPlayer;
        public int LapsCompleted;
        public float LapStartTime;
        public float LastLapTime = -1f;
        public float BestLapTime = -1f;
        public bool Finished;
        public int FinishOrder;
        // Tiempo total de carrera al cruzar la meta (segundos desde la salida). -1 = no ha terminado.
        public float FinishTime = -1f;
        public int Position;

        internal int lineIndex;
        // Metros desde la meta por la trazada (0 = en la meta, casi la longitud del circuito = justo antes de llegar).
        internal float along;
        // Pasos por meta válidos (habiendo pasado antes por los tres puntos de control) y cuántos de ellos no son vuelta
        // (el cruce desde la parrilla si la parrilla está justo antes de la meta).
        internal int validCrossings;
        internal int crossingOffset;
        // Siguiente punto de control por el que tiene que pasar: 0, 1, 2 (al 25 %, 50 % y 75 % de la vuelta) o 3 = todos.
        internal int nextCheckpoint;
        // Momento en que pasó por cada tramo de la carrera (para calcular las diferencias de tiempo).
        internal readonly Dictionary<int, float> sectorTimes = new Dictionary<int, float>();
        internal int lastSector = int.MinValue;

        // Metros respecto al final de la primera vuelta (negativo antes). Es la misma referencia para todos los coches,
        // así que sirve para ordenarlos aunque salgan de sitios distintos de la parrilla.
        public float Progress { get; internal set; }
    }

    [Tooltip("Cada cuántos metros se apunta el paso de cada coche para calcular las diferencias de tiempo.")]
    [SerializeField, Min(1f)] private float sectorLength = 5f;
    [Tooltip("Más lejos que esto de la trazada (metros) se considera fuera de pista: no cuenta pasos por meta ni puntos de control.")]
    [SerializeField, Min(5f)] private float onTrackDistance = 22f;

    private readonly List<Entry> entries = new List<Entry>();
    private readonly List<Entry> standings = new List<Entry>();
    private RacingLine line;
    private float trackLength;
    private int finishIndex;
    private int totalLaps = 3;
    private bool raceStarted;
    private int finishedCount;

    public event Action<Entry, float, bool, bool> LapCompleted; // coche, tiempo, mejor personal, vuelta rápida
    public event Action<Entry, float> FastestLapChanged;

    public bool IsReady => line != null && entries.Count > 0;
    public bool RaceStarted => raceStarted;
    public IReadOnlyList<Entry> Standings => standings;
    public Entry FastestLapEntry { get; private set; }
    public float FastestLapTime { get; private set; } = -1f;
    public float TrackLength => trackLength;
    public float RaceStartTime { get; private set; }
    public int TotalLaps => totalLaps;

    public void Configure(int laps, ArcadeCarController player, string playerName)
    {
        totalLaps = Mathf.Max(1, laps);
        line = FindReliableLine();
        if (line == null || line.Count < 3)
        {
            Debug.LogWarning("RaceTracker: no hay trazada de la IA en la escena; las vueltas se cuentan con el trigger de meta.", this);
            line = null;
            return;
        }

        trackLength = line.Count * line.PointSpacing;
        LapFinishTrigger finish = FindAnyObjectByType<LapFinishTrigger>();
        Vector3 finishPosition = finish != null
            ? (finish.GetComponent<Collider>() != null ? finish.GetComponent<Collider>().bounds.center : finish.transform.position)
            : (player != null ? player.transform.position : line.GetPoint(0));
        finishIndex = line.FindClosestIndex(finishPosition);

        entries.Clear();
        foreach (ArcadeCarController car in FindObjectsByType<ArcadeCarController>())
        {
            if (!car.isActiveAndEnabled)
            {
                continue;
            }

            ArcadeWaypointAI ai = car.GetComponent<ArcadeWaypointAI>();
            Entry entry = new Entry
            {
                Car = car,
                IsPlayer = car == player,
                Name = car == player ? playerName : ai != null ? ai.DriverName : car.name,
            };

            PlaceOnGrid(entry);
            entries.Add(entry);
        }

        RefreshStandings();
    }

    public void StartRace()
    {
        if (raceStarted)
        {
            return;
        }

        raceStarted = true;
        float now = Time.time;
        RaceStartTime = now;
        foreach (Entry entry in entries)
        {
            entry.LapStartTime = now;
            entry.sectorTimes.Clear();
            entry.lastSector = int.MinValue;
            PlaceOnGrid(entry);
        }
    }

    public Entry GetEntry(ArcadeCarController car)
    {
        foreach (Entry entry in entries)
        {
            if (entry.Car == car)
            {
                return entry;
            }
        }

        return null;
    }

    public float CurrentLapTime(Entry entry)
    {
        if (entry == null || !raceStarted)
        {
            return 0f;
        }

        return entry.Finished ? entry.LastLapTime : Time.time - entry.LapStartTime;
    }

    // Diferencia con el líder: segundos (positivo) o vueltas perdidas (negativo, -1 = una vuelta).
    public float GapToLeader(Entry entry, out int lapsBehind)
    {
        lapsBehind = 0;
        if (standings.Count == 0 || entry == standings[0] || trackLength <= 0f)
        {
            return 0f;
        }

        Entry leader = standings[0];
        float behindMeters = leader.Progress - entry.Progress;
        if (behindMeters >= trackLength && !entry.Finished)
        {
            lapsBehind = Mathf.FloorToInt(behindMeters / trackLength);
            return 0f;
        }

        int sector = entry.lastSector;
        if (!entry.sectorTimes.TryGetValue(sector, out float entryTime) || !leader.sectorTimes.TryGetValue(sector, out float leaderTime))
        {
            return 0f;
        }

        return Mathf.Max(0f, entryTime - leaderTime);
    }

    private void FixedUpdate()
    {
        if (!raceStarted || line == null)
        {
            return;
        }

        float now = Time.time;
        foreach (Entry entry in entries)
        {
            if (entry.Car == null || !entry.Car.isActiveAndEnabled)
            {
                continue;
            }

            UpdateTrackPosition(entry);

            int sector = Mathf.FloorToInt((entry.Progress + trackLength * 2f) / sectorLength);
            while (entry.lastSector < sector)
            {
                entry.lastSector = entry.lastSector == int.MinValue ? sector : entry.lastSector + 1;
                entry.sectorTimes[entry.lastSector] = now;
            }

            int laps = entry.validCrossings - entry.crossingOffset;
            while (!entry.Finished && entry.LapsCompleted < laps)
            {
                CompleteLap(entry, now);
            }
        }

        RefreshStandings();
    }

    // Punto de partida de cada coche. Si la parrilla está justo antes de la meta (como en la F1), ese primer cruce
    // no es una vuelta: la primera termina en el cruce siguiente. Si sale de más atrás, los puntos de control que
    // ya ha dejado atrás cuentan como pasados.
    private void PlaceOnGrid(Entry entry)
    {
        if (entry.Car == null)
        {
            return;
        }

        entry.lineIndex = line.FindClosestIndex(entry.Car.transform.position);
        entry.along = AlongFromFinish(entry.lineIndex);
        entry.validCrossings = 0;
        if (entry.along > trackLength * 0.75f)
        {
            entry.nextCheckpoint = 3;
            entry.crossingOffset = 1;
        }
        else
        {
            entry.nextCheckpoint = Mathf.Clamp(Mathf.FloorToInt(entry.along / (trackLength * 0.25f)), 0, 3);
            entry.crossingOffset = 0;
        }

        UpdateProgress(entry);
    }

    // Vueltas con puntos de control, como en los juegos de carreras: una vuelta solo cuenta al cruzar la meta
    // habiendo pasado antes, en orden, por el 25 %, el 50 % y el 75 % del circuito. Antes se sumaban los metros
    // avanzados y, al salirse lejos de la pista, la búsqueda podía saltar a otra parte del circuito y sumar metros
    // de más: la vuelta se daba por terminada a mitad de circuito (y salía como vuelta rápida).
    private void UpdateTrackPosition(Entry entry)
    {
        Vector3 position = entry.Car.transform.position;
        int index = line.FindClosestIndex(position, entry.lineIndex, 4, 25);
        if (FlatDistance(line.GetPoint(index), position) > onTrackDistance)
        {
            // Lejos de donde estaba en la trazada (boxes, reaparecer): se busca en toda la trazada.
            index = line.FindClosestIndex(position);
        }

        entry.lineIndex = index;
        if (FlatDistance(line.GetPoint(index), position) > onTrackDistance)
        {
            // Fuera de pista: no se cuenta nada hasta que vuelva cerca de la trazada.
            return;
        }

        float previous = entry.along;
        float along = AlongFromFinish(index);
        float quarter = trackLength * 0.25f;
        if (previous > trackLength - quarter && along < quarter)
        {
            // Cruza la meta hacia delante: es vuelta solo si ha pasado por todos los puntos de control.
            if (entry.nextCheckpoint >= 3)
            {
                entry.validCrossings++;
            }

            entry.nextCheckpoint = 0;
        }
        else if (previous < quarter && along > trackLength - quarter)
        {
            // Cruza la meta marcha atrás justo después de contar un paso: se descuenta y tendrá que volver a cruzarla.
            if (entry.nextCheckpoint == 0 && entry.validCrossings > 0)
            {
                entry.validCrossings--;
                entry.nextCheckpoint = 3;
            }
        }

        while (entry.nextCheckpoint < 3)
        {
            float checkpointStart = quarter * (entry.nextCheckpoint + 1);
            if (along >= checkpointStart && along < checkpointStart + quarter)
            {
                entry.nextCheckpoint++;
            }
            else
            {
                break;
            }
        }

        entry.along = along;
        UpdateProgress(entry);
    }

    private float AlongFromFinish(int index)
    {
        return Mathf.Repeat((index - finishIndex) * line.PointSpacing, trackLength);
    }

    private void UpdateProgress(Entry entry)
    {
        entry.Progress = (entry.validCrossings - entry.crossingOffset - 1) * trackLength + entry.along;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        return new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }

    private void CompleteLap(Entry entry, float now)
    {
        float lapTime = now - entry.LapStartTime;
        entry.LapStartTime = now;
        entry.LapsCompleted++;
        entry.LastLapTime = lapTime;

        bool personalBest = entry.BestLapTime < 0f || lapTime < entry.BestLapTime;
        if (personalBest)
        {
            entry.BestLapTime = lapTime;
        }

        bool fastest = FastestLapTime < 0f || lapTime < FastestLapTime;
        if (fastest)
        {
            FastestLapTime = lapTime;
            FastestLapEntry = entry;
        }

        if (entry.LapsCompleted >= totalLaps)
        {
            entry.Finished = true;
            entry.FinishOrder = ++finishedCount;
            entry.FinishTime = now - RaceStartTime;
        }

        LapCompleted?.Invoke(entry, lapTime, personalBest, fastest);
        if (fastest)
        {
            FastestLapChanged?.Invoke(entry, lapTime);
        }
    }

    private void RefreshStandings()
    {
        standings.Clear();
        standings.AddRange(entries);
        standings.Sort((a, b) =>
        {
            if (a.Finished != b.Finished)
            {
                return a.Finished ? -1 : 1;
            }

            if (a.Finished)
            {
                return a.FinishOrder.CompareTo(b.FinishOrder);
            }

            return b.Progress.CompareTo(a.Progress);
        });

        for (int i = 0; i < standings.Count; i++)
        {
            standings[i].Position = i + 1;
        }
    }

    public static RacingLine FindReliableLine()
    {
        RacingLine fallback = null;
        foreach (SplineRacingLine splineLine in FindObjectsByType<SplineRacingLine>())
        {
            if (!splineLine.isActiveAndEnabled || splineLine.Line == null || splineLine.Line.Count < 3)
            {
                continue;
            }

            if (splineLine.IsReliable)
            {
                return splineLine.Line;
            }

            if (fallback == null)
            {
                fallback = splineLine.Line;
            }
        }

        return fallback != null ? fallback : FindAnyObjectByType<RacingLine>();
    }
}
