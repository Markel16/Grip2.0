using UnityEngine;
using UnityEngine.InputSystem;

// Neumáticos de un coche: tipo (soft, hard, lluvia), temperatura y cómo afectan al agarre y al desgaste según
// el tiempo (RaceWeather). Lo añade RaceWeather a todos los coches.
//  - Temperatura: sube con la velocidad y los derrapes, baja con la pista fría y mojada. Fríos o muy calientes
//    agarran menos; muy calientes además se gastan mucho más.
//  - Pista mojada: los slicks (soft/hard) pierden mucho agarre; los de lluvia casi nada. En seco, los de lluvia
//    se calientan de más y se destrozan.
//  - Charcos: aquaplaning, sobre todo con slicks.
// El jugador elige los de la próxima parada con T o la cruceta arriba; la IA los elige sola según la pista.
[DisallowMultipleComponent]
public sealed class CarTyreState : MonoBehaviour
{
    [SerializeField] private TyreCompound compound = TyreCompound.Soft;
    [Tooltip("Los que se ponen en la próxima parada en boxes.")]
    [SerializeField] private TyreCompound nextCompound = TyreCompound.Hard;
    [Tooltip("Temperatura de los neumáticos (°C). Salen calientes de las mantas.")]
    [SerializeField] private float temperatureC = 85f;
    [Tooltip("Segundos que tardan en calentarse / enfriarse hacia la temperatura de trabajo.")]
    [SerializeField, Min(0.5f)] private float heatingSeconds = 10f;
    [SerializeField, Min(0.5f)] private float coolingSeconds = 25f;
    [Tooltip("Velocidad (km/h) a la que el rodar calienta del todo los neumáticos.")]
    [SerializeField, Min(10f)] private float fullHeatSpeedKph = 90f;
    [SerializeField] private Key cycleKey = Key.T;

    private ArcadeCarController car;
    private WheelTireWear[] tyres = System.Array.Empty<WheelTireWear>();
    private bool isPlayer;

    public TyreCompound Compound => compound;
    public TyreCompound NextCompound => nextCompound;
    // El jugador ha elegido con T el neumático de la próxima parada (si no, en boxes se marca el recomendado).
    public bool NextChosenByPlayer { get; private set; }
    public float TemperatureC => temperatureC;
    // -1 = fríos, 0 = bien, 1 = demasiado calientes.
    public int TemperatureState { get; private set; }
    // Agarre por neumático, temperatura y pista mojada (sin desgaste ni charcos). 1 = como antes en seco.
    public float GripFactor { get; private set; } = 1f;
    public bool IsPlayer => isPlayer;

    // ¿Lleva neumáticos que no tocan? (slicks con la pista mojada, o de lluvia con la pista seca)
    public bool WrongForConditions
    {
        get
        {
            float wetness = RaceWeather.CurrentWetness;
            float rain = RaceWeather.CurrentRain;
            return compound == TyreCompound.Wet
                ? wetness < 0.15f && rain < 0.05f
                : wetness > 0.45f;
        }
    }

    public static CarTyreState For(ArcadeCarController car)
    {
        if (car == null)
        {
            return null;
        }

        CarTyreState state = car.GetComponent<CarTyreState>();
        return state != null ? state : car.gameObject.AddComponent<CarTyreState>();
    }

    public void Configure(bool player, TyreCompound startingCompound)
    {
        isPlayer = player;
        compound = startingCompound;
        nextCompound = startingCompound == TyreCompound.Wet ? TyreCompound.Wet : TyreCompound.Hard;
        temperatureC = Mathf.Max(temperatureC, TyreCompounds.TemperatureWindow(compound).x + 8f);
    }

    public void SetNextCompound(TyreCompound value)
    {
        nextCompound = value;
    }

    // Lo llama ArcadeCarController.ReplaceTires (parada en boxes): se ponen los elegidos, calientes de las mantas.
    public void FitNextCompound()
    {
        compound = nextCompound;
        NextChosenByPlayer = false;
        temperatureC = Mathf.Max(temperatureC, TyreCompounds.TemperatureWindow(compound).x + 5f);
        if (!isPlayer)
        {
            nextCompound = ChooseForConditions();
        }
    }

    private void Awake()
    {
        car = GetComponent<ArcadeCarController>();
        tyres = GetComponentsInChildren<WheelTireWear>();
    }

    private void Update()
    {
        if (car == null)
        {
            return;
        }

        if (isPlayer)
        {
            bool pressed = (Keyboard.current != null && Keyboard.current[cycleKey].wasPressedThisFrame)
                || (Gamepad.current != null && Gamepad.current.dpad.up.wasPressedThisFrame);
            if (pressed && !car.IsPitStopHeld && !PauseMenu.IsPaused)
            {
                nextCompound = TyreCompounds.Next(nextCompound);
                NextChosenByPlayer = true;
            }
        }
        else
        {
            nextCompound = ChooseForConditions();
        }
    }

    private TyreCompound ChooseForConditions()
    {
        if (RaceWeather.CurrentWetness > 0.35f || RaceWeather.CurrentRain > 0.4f)
        {
            return TyreCompound.Wet;
        }

        // En seco la IA alterna: si lleva blandos pone duros y al revés.
        return compound == TyreCompound.Hard ? TyreCompound.Soft : TyreCompound.Hard;
    }

    private void FixedUpdate()
    {
        if (car == null || tyres.Length == 0)
        {
            return;
        }

        float wetness = RaceWeather.CurrentWetness;
        UpdateTemperature(wetness);

        Vector2 window = TyreCompounds.TemperatureWindow(compound);
        float temperatureGrip = 1f;
        float overheatWear = 1f;
        if (temperatureC < window.x)
        {
            temperatureGrip = Mathf.Lerp(1f, 0.86f, Mathf.InverseLerp(window.x, window.x - 35f, temperatureC));
            TemperatureState = temperatureC < window.x - 5f ? -1 : 0;
        }
        else if (temperatureC > window.y)
        {
            float over = Mathf.InverseLerp(window.y, window.y + 25f, temperatureC);
            temperatureGrip = Mathf.Lerp(1f, 0.9f, over);
            overheatWear = 1f + 2.5f * over;
            TemperatureState = temperatureC > window.y + 5f ? 1 : 0;
        }
        else
        {
            TemperatureState = 0;
        }

        float wetGrip = Mathf.Lerp(1f, TyreCompounds.GripOnFullyWetTrack(compound), wetness);
        GripFactor = TyreCompounds.BaseGrip(compound) * temperatureGrip * wetGrip;
        float wear = TyreCompounds.WearRate(compound) * overheatWear;
        float puddleGrip = TyreCompounds.GripInPuddle(compound);
        foreach (WheelTireWear tyre in tyres)
        {
            if (tyre != null)
            {
                tyre.SetConditions(GripFactor, wear, puddleGrip);
            }
        }
    }

    private void UpdateTemperature(float wetness)
    {
        // En la parrilla siguen con las mantas.
        if (car.IsRaceStartHeld)
        {
            return;
        }

        float slip = 0f;
        int grounded = 0;
        foreach (WheelTireWear tyre in tyres)
        {
            if (tyre != null && tyre.IsGrounded)
            {
                slip += tyre.CurrentSlip;
                grounded++;
            }
        }

        slip = grounded > 0 ? slip / grounded : 0f;
        float speedHeat = 60f * Mathf.Clamp01(car.CurrentSpeedKph / fullHeatSpeedKph);
        float slipHeat = 30f * Mathf.InverseLerp(0.1f, 1f, slip);
        float target = RaceWeather.CurrentTrackTemperature + speedHeat + slipHeat - wetness * TyreCompounds.WetCooling(compound);
        float seconds = target > temperatureC ? heatingSeconds : coolingSeconds;
        temperatureC = Mathf.Lerp(temperatureC, target, 1f - Mathf.Exp(-Time.fixedDeltaTime / seconds));
    }
}
