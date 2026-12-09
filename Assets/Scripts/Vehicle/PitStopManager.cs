using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public sealed class PitStopManager : MonoBehaviour
{
    private enum PlayerStopState
    {
        None,
        Playing,
        Finishing
    }

    public static readonly string[] WheelNames =
    {
        "Delantera izquierda",
        "Delantera derecha",
        "Trasera izquierda",
        "Trasera derecha"
    };

    // Cada rueda son dos pasos: aflojar la tuerca y apretar la nueva.
    public const int StepsPerWheel = 2;

    [Header("Pit lane zones (local to this object)")]
    [SerializeField] private Vector3 entryZoneLocalPosition = Vector3.zero;
    [SerializeField] private Vector3 exitZoneLocalPosition = new Vector3(0f, 0f, 12f);
    [SerializeField] private Vector3 zoneSize = new Vector3(8f, 4f, 6f);

    [Header("Player pit stop")]
    [SerializeField, Min(0.1f)] private float stopSpeedKph = 1f;
    [Tooltip("Segundos que la tuerca se queda atascada al pulsar el botón equivocado (no se puede pulsar nada).")]
    [SerializeField, Min(0f)] private float missPenaltySeconds = 0.8f;
    [Tooltip("Segundos para bajar el coche del gato después de la última rueda.")]
    [SerializeField, Min(0f)] private float jackDownSeconds = 0.8f;
    [Tooltip("Segundos extra de repostaje (solo si Refuel On Service está marcado).")]
    [SerializeField, Min(0f)] private float refuelSeconds = 1.2f;
    [Tooltip("Llena el depósito al terminar la parada.")]
    [SerializeField] private bool refuelOnService = true;
    [Tooltip("Parada igual o más rápida que esto: 'perfecta'.")]
    [SerializeField, Min(0.1f)] private float perfectStopSeconds = 4f;
    [Tooltip("Parada igual o más rápida que esto: 'buena'.")]
    [SerializeField, Min(0.1f)] private float goodStopSeconds = 6f;

    [Header("AI strategy")]
    [SerializeField, Range(0f, 100f)] private float aiWearPitThreshold = 45f;
    [SerializeField, Min(1)] private int aiStrategyLap = 2;
    [SerializeField, Min(0.1f)] private float aiServiceSeconds = 5f;

    // Mejor parada de la sesión (se mantiene al reiniciar la carrera).
    private static float bestStopSeconds = float.MaxValue;

    private readonly HashSet<ArcadeCarController> aiCarsAlreadyServiced = new HashSet<ArcadeCarController>();
    private readonly HashSet<ArcadeCarController> aiCarsHeadingToPit = new HashSet<ArcadeCarController>();
    private readonly List<int> promptSequence = new List<int>();
    private ArcadeWaypointAI[] aiDrivers = System.Array.Empty<ArcadeWaypointAI>();
    private ArcadeCarController playerCar;
    private ArcadeCarController activeAICar;
    private ArcadeWaypointAI activeAI;
    private float aiServiceTimer;
    private RaceHudController raceHud;
    private PitStopScreen screen;

    private PlayerStopState playerState;
    private bool playerInsidePitLane;
    private bool playerServiceCompletedInLane;
    private int promptIndex;
    private int misses;
    private float stopElapsed;
    private float stuckTimer;
    private float finishTimer;
    private float finishDuration;

    public bool IsPlayerStopping => playerState != PlayerStopState.None;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        bestStopSeconds = float.MaxValue;
    }

    private void Awake()
    {
        CreateZone("PitEntryZone", entryZoneLocalPosition, false);
        CreateZone("PitExitZone", exitZoneLocalPosition, true);
        screen = gameObject.AddComponent<PitStopScreen>();
        screen.Initialize(OnPromptPressed);
    }

    private void Start()
    {
        raceHud = FindAnyObjectByType<RaceHudController>();
        ArcadeCarController[] cars = FindObjectsByType<ArcadeCarController>();
        List<ArcadeWaypointAI> drivers = new List<ArcadeWaypointAI>();
        foreach (ArcadeCarController car in cars)
        {
            ArcadeWaypointAI ai = car.GetComponentInParent<ArcadeWaypointAI>();
            if (ai == null)
            {
                playerCar = car;
            }
            else if (!drivers.Contains(ai))
            {
                drivers.Add(ai);
            }
        }

        aiDrivers = drivers.ToArray();
        if (playerCar == null)
        {
            Debug.LogError("PitStopManager could not find the player's ArcadeCarController.", this);
        }
    }

    private void Update()
    {
        // La IA y el jugador van por separado: la parada de la IA ya no tapa la pantalla ni bloquea los boxes.
        UpdateAIService();
        if (activeAI == null)
        {
            TryStartAIStrategy();
        }

        switch (playerState)
        {
            case PlayerStopState.None:
                if (playerInsidePitLane && !playerServiceCompletedInLane
                    && playerCar != null && playerCar.CurrentSpeedKph <= stopSpeedKph)
                {
                    BeginPlayerStop();
                }

                break;

            case PlayerStopState.Playing:
                stopElapsed += Time.deltaTime;
                stuckTimer = Mathf.Max(0f, stuckTimer - Time.deltaTime);
                int pressed = PauseMenu.IsPaused ? -1 : ReadPromptButton();
                if (pressed >= 0)
                {
                    OnPromptPressed(pressed);
                }

                RefreshScreen();
                break;

            case PlayerStopState.Finishing:
                stopElapsed += Time.deltaTime;
                finishTimer -= Time.deltaTime;
                screen.ShowFinishing(stopElapsed, 1f - Mathf.Clamp01(finishTimer / Mathf.Max(0.01f, finishDuration)),
                    refuelOnService ? "Bajando el coche y repostando..." : "Bajando el coche...");
                if (finishTimer <= 0f)
                {
                    CompletePlayerStop();
                }

                break;
        }
    }

    private void OnDestroy()
    {
        if (playerCar != null && playerState != PlayerStopState.None)
        {
            playerCar.SetPitStopHold(false);
        }
    }

    public void OnZoneEntered(ArcadeCarController car, bool isExit)
    {
        if (car != playerCar)
        {
            return;
        }

        if (isExit)
        {
            playerInsidePitLane = false;
            playerServiceCompletedInLane = false;
            if (playerState != PlayerStopState.None)
            {
                playerState = PlayerStopState.None;
                playerCar.SetPitStopHold(false);
                screen.Hide();
            }

            return;
        }

        if (!playerInsidePitLane)
        {
            playerInsidePitLane = true;
            playerServiceCompletedInLane = false;
        }
    }

    // ---------- Parada del jugador ----------

    private void BeginPlayerStop()
    {
        playerCar.SetPitStopHold(true);
        playerState = PlayerStopState.Playing;
        promptIndex = 0;
        misses = 0;
        stopElapsed = 0f;
        stuckTimer = 0f;

        // Botones al azar, sin repetir el mismo dos veces seguidas.
        promptSequence.Clear();
        int previous = -1;
        for (int i = 0; i < WheelNames.Length * StepsPerWheel; i++)
        {
            int next = Random.Range(0, PitStopScreen.ButtonCount - 1);
            if (next >= previous && previous >= 0)
            {
                next++;
            }

            promptSequence.Add(next);
            previous = next;
        }

        screen.ShowMinigame();
        RefreshScreen();
    }

    private void OnPromptPressed(int button)
    {
        if (playerState != PlayerStopState.Playing || stuckTimer > 0f || PauseMenu.IsPaused)
        {
            return;
        }

        if (button != promptSequence[promptIndex])
        {
            misses++;
            stuckTimer = missPenaltySeconds;
            screen.FlashError();
            return;
        }

        promptIndex++;
        screen.FlashSuccess();
        if (promptIndex >= promptSequence.Count)
        {
            playerState = PlayerStopState.Finishing;
            finishDuration = jackDownSeconds + (refuelOnService ? refuelSeconds : 0f);
            finishTimer = finishDuration;
        }
    }

    private void RefreshScreen()
    {
        int wheel = Mathf.Min(promptIndex / StepsPerWheel, WheelNames.Length - 1);
        int step = promptIndex % StepsPerWheel;
        screen.ShowPrompt(
            promptSequence[Mathf.Min(promptIndex, promptSequence.Count - 1)],
            wheel,
            step,
            stopElapsed,
            misses,
            stuckTimer > 0f);
    }

    private void CompletePlayerStop()
    {
        playerCar.ReplaceTires();
        Refuel(playerCar);
        playerCar.SetPitStopHold(false);
        playerServiceCompletedInLane = true;
        playerState = PlayerStopState.None;

        bool record = stopElapsed < bestStopSeconds;
        bestStopSeconds = Mathf.Min(bestStopSeconds, stopElapsed);
        string rating = stopElapsed <= perfectStopSeconds ? "¡PARADA PERFECTA!"
            : stopElapsed <= goodStopSeconds ? "¡Buena parada!"
            : "Parada lenta";
        screen.ShowResult(stopElapsed, rating, misses, bestStopSeconds, record);
    }

    // A = abajo (S / ↓), B = derecha (D / →), X = izquierda (A / ←), Y = arriba (W / ↑).
    private static int ReadPromptButton()
    {
        Gamepad pad = Gamepad.current;
        if (pad != null)
        {
            if (pad.buttonSouth.wasPressedThisFrame) return PitStopScreen.ButtonSouth;
            if (pad.buttonEast.wasPressedThisFrame) return PitStopScreen.ButtonEast;
            if (pad.buttonWest.wasPressedThisFrame) return PitStopScreen.ButtonWest;
            if (pad.buttonNorth.wasPressedThisFrame) return PitStopScreen.ButtonNorth;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.sKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame) return PitStopScreen.ButtonSouth;
            if (keyboard.dKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame) return PitStopScreen.ButtonEast;
            if (keyboard.aKey.wasPressedThisFrame || keyboard.leftArrowKey.wasPressedThisFrame) return PitStopScreen.ButtonWest;
            if (keyboard.wKey.wasPressedThisFrame || keyboard.upArrowKey.wasPressedThisFrame) return PitStopScreen.ButtonNorth;
        }

        return -1;
    }

    private void Refuel(ArcadeCarController car)
    {
        if (refuelOnService && car != null)
        {
            car.Refuel(car.FuelCapacityLiters);
        }
    }

    // ---------- IA ----------

    public bool OnAIReachedPit(ArcadeWaypointAI ai, ArcadeCarController car)
    {
        if (ai == null || car == null || activeAI != null
            || !aiCarsHeadingToPit.Contains(car) || aiCarsAlreadyServiced.Contains(car))
        {
            return false;
        }

        activeAI = ai;
        activeAICar = car;
        activeAI.StopAtPitBox();
        aiServiceTimer = aiServiceSeconds;
        return true;
    }

    public void CancelAIPitApproach(ArcadeCarController car)
    {
        if (car != null)
        {
            aiCarsHeadingToPit.Remove(car);
        }
    }

    private void UpdateAIService()
    {
        if (activeAI == null)
        {
            return;
        }

        aiServiceTimer -= Time.deltaTime;
        if (aiServiceTimer > 0f)
        {
            return;
        }

        activeAICar.ReplaceTires();
        Refuel(activeAICar);
        aiCarsAlreadyServiced.Add(activeAICar);
        aiCarsHeadingToPit.Remove(activeAICar);
        Transform exit = transform.Find("PitExitZone");
        if (exit != null)
        {
            activeAI.DriveToPitExit(exit);
        }

        activeAI.SetPitStopHold(false);
        activeAI = null;
        activeAICar = null;
    }

    private void TryStartAIStrategy()
    {
        if (aiCarsHeadingToPit.Count > 0)
        {
            return;
        }

        Transform entry = transform.Find("PitEntryZone");
        if (entry == null)
        {
            return;
        }

        foreach (ArcadeWaypointAI ai in aiDrivers)
        {
            ArcadeCarController car = ai != null ? ai.GetComponent<ArcadeCarController>() : null;
            if (car == null || aiCarsAlreadyServiced.Contains(car) || !ShouldAIStop(car))
            {
                continue;
            }

            aiCarsHeadingToPit.Add(car);
            ai.DriveToPitEntry(this, entry);
            break;
        }
    }

    private bool ShouldAIStop(ArcadeCarController car)
    {
        return car.AverageTireWearPercent >= aiWearPitThreshold
            || (raceHud != null && raceHud.CurrentLap >= aiStrategyLap);
    }

    // ---------- Zonas ----------

    private void CreateZone(string zoneName, Vector3 localPosition, bool isExit)
    {
        GameObject zone = new GameObject(zoneName);
        zone.transform.SetParent(transform, false);
        zone.transform.localPosition = localPosition;

        BoxCollider box = zone.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = zoneSize;

        zone.AddComponent<PitStopZone>().Configure(this, isExit);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.green;
        Gizmos.DrawWireCube(transform.TransformPoint(entryZoneLocalPosition), zoneSize);
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireCube(transform.TransformPoint(exitZoneLocalPosition), zoneSize);
    }

    private void OnValidate()
    {
        zoneSize.x = Mathf.Max(0.1f, zoneSize.x);
        zoneSize.y = Mathf.Max(0.1f, zoneSize.y);
        zoneSize.z = Mathf.Max(0.1f, zoneSize.z);
        aiStrategyLap = Mathf.Max(1, aiStrategyLap);
        goodStopSeconds = Mathf.Max(perfectStopSeconds, goodStopSeconds);
    }
}
