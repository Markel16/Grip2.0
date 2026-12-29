using UnityEngine;

// Opciones del juego (se guardan en PlayerPrefs) y ajustes de la próxima carrera elegidos en el menú.
// Los valores por defecto dejan el coche exactamente como está configurado en el Inspector.
public static class GameSettings
{
    public static event System.Action Changed;

    // ---------- Ayudas a la conducción (solo el coche del jugador) ----------
    // 0 = no, 1 = solo en las curvas / frenadas, 2 = toda la vuelta
    public static int RacingLine { get => Get("opt.racingLine", 0); set => Set("opt.racingLine", value); }
    // 0 = no, 1 = ligera, 2 = completa
    public static int BrakeAssist { get => Get("opt.brakeAssist", 0); set => Set("opt.brakeAssist", value); }
    // 0 = no, 1 = sí
    public static int Abs { get => Get("opt.abs", 0); set => Set("opt.abs", value); }
    // 0 = no, 1 = normal (lo del Inspector), 2 = alto
    public static int TractionControl { get => Get("opt.tc", 1); set => Set("opt.tc", value); }
    // 0 = no, 1 = bajo, 2 = alto
    public static int Stability { get => Get("opt.esc", 0); set => Set("opt.esc", value); }

    // ---------- Gráficos ----------
    // -1..1 (0 = sin cambio). Se aplica como exposición: ±1,2 pasos.
    public static float Brightness { get => GetF("opt.brightness", 0f); set => SetF("opt.brightness", value); }
    // Índice del nivel de calidad (Bajo, Medio, Alto); -1 = el de por defecto del proyecto (Alto). La clave antigua
    // "opt.quality" era de cuando solo había Mobile / PC y ya no se lee.
    public static int Quality { get => Get("opt.calidad", -1); set => Set("opt.calidad", value); }
    public static int Fullscreen { get => Get("opt.fullscreen", 1); set => Set("opt.fullscreen", value); }
    public static int VSync { get => Get("opt.vsync", 1); set => Set("opt.vsync", value); }
    // índice en FpsOptions
    public static int FpsLimit { get => Get("opt.fps", 1); set => Set("opt.fps", value); }
    public static int ShowFps { get => Get("opt.showFps", 0); set => Set("opt.showFps", value); }
    public static readonly int[] FpsOptions = { 30, 60, 120, 144, 0 };

    // ---------- Sonido ----------
    public static float MasterVolume { get => GetF("opt.volMaster", 0.8f); set => SetF("opt.volMaster", value); }
    public static float MusicVolume { get => GetF("opt.volMusic", 0.6f); set => SetF("opt.volMusic", value); }
    public static float EffectsVolume { get => GetF("opt.volFx", 0.8f); set => SetF("opt.volFx", value); }

    // ---------- Juego / mando ----------
    // 0 = km/h, 1 = mph
    public static int SpeedUnits { get => Get("opt.units", 0); set => Set("opt.units", value); }
    // 0 = no, 1 = suave, 2 = normal (lo del Inspector), 3 = fuerte
    public static int Vibration { get => Get("opt.vibration", 2); set => Set("opt.vibration", value); }
    // 0 = suave, 1 = normal (lo del Inspector), 2 = rápida
    public static int SteeringSensitivity { get => Get("opt.steerSens", 1); set => Set("opt.steerSens", value); }

    // ---------- Próxima carrera (menú de circuitos) ----------
    public static int RaceLaps { get => Get("race.laps", 3); set => Set("race.laps", Mathf.Clamp(value, 1, 20)); }
    // 0 = seco, 1 = lluvia, 2 = variable, 3 = al azar
    public static int RaceWeatherChoice { get => Get("race.weather", 2); set => Set("race.weather", value); }
    // 0 = fácil, 1 = normal (lo del Inspector), 2 = difícil, 3 = experto
    public static int RaceDifficulty { get => Get("race.difficulty", 1); set => Set("race.difficulty", value); }
    // Rivales de la IA en la parrilla (1-9: hasta 10 coches con el jugador).
    public static int RaceOpponents { get => Mathf.Clamp(Get("race.opponents", 7), 1, MaxOpponents); set => Set("race.opponents", Mathf.Clamp(value, 1, MaxOpponents)); }
    public const int MaxOpponents = 9;
    // Puesto de salida del jugador: 0 = pole, 1 = mitad de la parrilla, 2 = último, 3 = al azar
    public static int RaceGridStart { get => Get("race.gridStart", 1); set => Set("race.gridStart", value); }
    public static int LastTrack { get => Get("race.track", 0); set => Set("race.track", value); }

    // Solo se aplican vueltas / clima / dificultad si la carrera se ha lanzado desde el menú
    // (si se da al Play en la escena del circuito, manda el Inspector).
    public static bool RaceSettingsPending { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        RaceSettingsPending = false;
        Changed = null;
    }

    public static void MarkRaceLaunchedFromMenu() => RaceSettingsPending = true;

    // Clima elegido para RaceWeather: -1 = no tocar.
    public static int ResolvedWeatherMode()
    {
        if (!RaceSettingsPending)
        {
            return -1;
        }

        int choice = RaceWeatherChoice;
        return choice == 3 ? Random.Range(0, 3) : Mathf.Clamp(choice, 0, 2);
    }

    public static void SetDrivingPreset(int preset)
    {
        switch (preset)
        {
            case 0: // Novato
                RacingLine = 2; BrakeAssist = 2; Abs = 1; TractionControl = 2; Stability = 2;
                break;
            case 1: // Estándar (el coche como está)
                RacingLine = 0; BrakeAssist = 0; Abs = 0; TractionControl = 1; Stability = 0;
                break;
            default: // Experto
                RacingLine = 0; BrakeAssist = 0; Abs = 0; TractionControl = 0; Stability = 0;
                break;
        }
    }

    // 0 novato, 1 estándar, 2 experto, 3 personalizado
    public static int CurrentDrivingPreset()
    {
        int[] now = { RacingLine, BrakeAssist, Abs, TractionControl, Stability };
        int[][] presets =
        {
            new[] { 2, 2, 1, 2, 2 },
            new[] { 0, 0, 0, 1, 0 },
            new[] { 0, 0, 0, 0, 0 }
        };
        for (int p = 0; p < presets.Length; p++)
        {
            bool same = true;
            for (int i = 0; i < now.Length; i++)
            {
                same &= now[i] == presets[p][i];
            }

            if (same)
            {
                return p;
            }
        }

        return 3;
    }

    public static void ResetAll()
    {
        string[] keys =
        {
            "opt.racingLine", "opt.brakeAssist", "opt.abs", "opt.tc", "opt.esc", "opt.brightness", "opt.calidad", "opt.quality",
            "opt.fullscreen", "opt.vsync", "opt.fps", "opt.showFps", "opt.volMaster", "opt.volMusic", "opt.volFx",
            "opt.units", "opt.vibration", "opt.steerSens"
        };
        foreach (string key in keys)
        {
            PlayerPrefs.DeleteKey(key);
        }

        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static string FormatSpeed(float kph)
    {
        return SpeedUnits == 1
            ? $"{Mathf.RoundToInt(kph * 0.621371f)}<size=50%> mph</size>"
            : $"{Mathf.RoundToInt(kph)}<size=50%> km/h</size>";
    }

    private static int Get(string key, int fallback) => PlayerPrefs.GetInt(key, fallback);
    private static float GetF(string key, float fallback) => PlayerPrefs.GetFloat(key, fallback);

    private static void Set(string key, int value)
    {
        if (PlayerPrefs.GetInt(key, int.MinValue) == value)
        {
            return;
        }

        PlayerPrefs.SetInt(key, value);
        Changed?.Invoke();
    }

    private static void SetF(string key, float value)
    {
        if (Mathf.Approximately(PlayerPrefs.GetFloat(key, float.NaN), value))
        {
            return;
        }

        PlayerPrefs.SetFloat(key, value);
        Changed?.Invoke();
    }
}
