using System;
using System.Collections.Generic;
using UnityEngine;

// Lleva la carrera de todos los coches (jugador e IA): vueltas, tiempos, posiciones y vuelta rápida.
// Mide cuánto ha avanzado cada coche por la trazada fiable, así que una vuelta solo cuenta cuando se ha recorrido
// el circuito entero: no cuenta al salir de la parrilla si está antes de la meta, ni pasando la meta marcha atrás,
// y no depende de hacia dónde mire el trigger de meta. RaceHudController lo crea solo.
[DisallowMultipleComponent]
public sealed class RaceTracker : MonoBehaviour
{
    public sealed class Entry
    {
        public ArcadeCarController Car;
        public string Name;
        public bool IsPlayer;
        // Metros recorridos por la trazada desde la salida (marcha atrás resta).
        public float Distance;
        public int LapsCompleted;
        public float LapStartTime;
        public float LastLapTime = -1f;
        public float BestLapTime = -1f;
        public bool Finished;
        public int FinishOrder;
        public int Position;

        internal int lineIndex;
        internal float firstLapDistance;
        // Momento en que pasó por cada tramo de la carrera (para calcular las diferencias de tiempo).
        internal readonly Dictionary<int, float> sectorTimes = new Dictionary<int, float>();
        internal int lastSector = int.MinValue;

        // Metros respecto al primer paso por meta (negativo antes de cruzarla). Es la misma referencia para todos los coches,
        // así que sirve para ordenarlos aunque salgan de sitios distintos de la parrilla.
        public float Progress => Distance - firstLapDistance;
    }

    [Tooltip("Cada cuántos metros se apunta el paso de cada coche para calcular las diferencias de tiempo.")]
    [SerializeField, Min(1f)] private float sectorLength = 5f;
    [Tooltip("Un coche que salta más que esto de un paso a otro (reaparecer, salir de boxes) no suma ese salto.")]
    [SerializeField, Min(10f)] private float maximumJumpMeters = 80f;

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
                lineIndex = line.FindClosestIndex(car.transform.position),
            };

            // Desde la parrilla hasta la meta. Si la parrilla está justo antes de la meta (como en la F1), ese primer
            // cruce no es una vuelta: la primera vuelta termina en el cruce siguiente.
            float toFinish = Mathf.Repeat((finishIndex - entry.lineIndex) * line.PointSpacing, trackLength);
            entry.firstLapDistance = toFinish < trackLength * 0.25f ? toFinish + trackLength : toFinish;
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
        foreach (Entry entry in entries)
        {
            entry.LapStartTime = now;
            entry.Distance = 0f;
            entry.sectorTimes.Clear();
            entry.lastSector = int.MinValue;
            if (entry.Car != null)
            {
                entry.lineIndex = line.FindClosestIndex(entry.Car.transform.position);
            }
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

            UpdateDistance(entry);

            int sector = Mathf.FloorToInt((entry.Progress + trackLength * 2f) / sectorLength);
            while (entry.lastSector < sector)
            {
                entry.lastSector = entry.lastSector == int.MinValue ? sector : entry.lastSector + 1;
                entry.sectorTimes[entry.lastSector] = now;
            }

            int laps = entry.Progress >= 0f ? 1 + Mathf.FloorToInt(entry.Progress / trackLength) : 0;
            while (!entry.Finished && entry.LapsCompleted < laps)
            {
                CompleteLap(entry, now);
            }
        }

        RefreshStandings();
    }

    private void UpdateDistance(Entry entry)
    {
        Vector3 position = entry.Car.transform.position;
        int index = line.FindClosestIndex(position, entry.lineIndex, 4, 25);
        Vector3 linePoint = line.GetPoint(index);
        if (new Vector2(linePoint.x - position.x, linePoint.z - position.z).magnitude > 25f)
        {
            // Lejos de donde estaba en la trazada (boxes, reaparecer): se busca en toda la trazada.
            index = line.FindClosestIndex(position);
        }

        float delta = Mathf.Repeat((index - entry.lineIndex) * line.PointSpacing + trackLength * 0.5f, trackLength) - trackLength * 0.5f;
        if (Mathf.Abs(delta) <= maximumJumpMeters)
        {
            entry.Distance += delta;
        }

        entry.lineIndex = index;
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

    private static RacingLine FindReliableLine()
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
