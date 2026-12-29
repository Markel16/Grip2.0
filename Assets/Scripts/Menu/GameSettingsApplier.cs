using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Aplica las opciones de GameSettings: gráficos, brillo, sonido y FPS en todas las escenas,
// y las ayudas de conducción en el coche del jugador (RaceHudController llama a SetUpRace al empezar).
// Se monta solo al arrancar el juego: no hay que ponerlo en ninguna escena.
public static class GameSettingsApplier
{
    private static readonly List<ArcadeCarController> playerCars = new List<ArcadeCarController>();
    private static Volume brightnessVolume;
    private static ColorAdjustments colorAdjustments;
    private static GameObject fpsRoot;
    private static TMP_Text fpsText;
    private static bool initialized;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        playerCars.Clear();
        brightnessVolume = null;
        colorAdjustments = null;
        fpsRoot = null;
        fpsText = null;
        initialized = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Initialize()
    {
        if (initialized)
        {
            return;
        }

        initialized = true;
        SceneManager.sceneLoaded += (_, _) => ApplyGlobal();
        GameSettings.Changed += OnSettingsChanged;
        ApplyGlobal();
    }

    private static void OnSettingsChanged()
    {
        ApplyGlobal();
        ApplyToPlayerCars();
    }

    public static void SetUpRace(ArcadeCarController player)
    {
        playerCars.RemoveAll(car => car == null);
        if (player != null && !playerCars.Contains(player))
        {
            playerCars.Add(player);
        }

        ApplyToPlayerCars();
        ApplyGlobal();
    }

    private static void ApplyToPlayerCars()
    {
        playerCars.RemoveAll(car => car == null);
        foreach (ArcadeCarController car in playerCars)
        {
            car.ApplyDrivingAssists(
                GameSettings.Abs,
                GameSettings.TractionControl,
                GameSettings.Stability,
                GameSettings.Vibration,
                GameSettings.SteeringSensitivity);

            RacingLineGuide guide = car.GetComponent<RacingLineGuide>();
            bool wanted = GameSettings.RacingLine > 0 || GameSettings.BrakeAssist > 0;
            if (guide == null && wanted)
            {
                guide = car.gameObject.AddComponent<RacingLineGuide>();
            }

            if (guide != null)
            {
                guide.Configure(GameSettings.RacingLine, GameSettings.BrakeAssist);
            }
        }
    }

    private static void ApplyGlobal()
    {
        // Sonido: el volumen general va al AudioListener; música y efectos los leen las fuentes de sonido.
        AudioListener.volume = Mathf.Clamp01(GameSettings.MasterVolume);

        if (!Application.isBatchMode)
        {
            int quality = GameSettings.Quality;
            if (quality >= 0 && quality < QualitySettings.names.Length && quality != QualitySettings.GetQualityLevel())
            {
                QualitySettings.SetQualityLevel(quality, true);
            }

            QualitySettings.vSyncCount = GameSettings.VSync == 1 ? 1 : 0;
            int fps = GameSettings.FpsOptions[Mathf.Clamp(GameSettings.FpsLimit, 0, GameSettings.FpsOptions.Length - 1)];
            Application.targetFrameRate = GameSettings.VSync == 1 || fps <= 0 ? -1 : fps;

            if (!Application.isEditor)
            {
                ApplyScreenMode();
            }
        }

        ApplyBrightness();
        ApplyFpsCounter();
    }

    // Pantalla completa siempre a la resolución del monitor: si solo se cambia el modo, Unity se queda con la resolución
    // de la ventana (1024x768) y la estira, y se ve borroso. En ventana: tres cuartos del monitor.
    private static void ApplyScreenMode()
    {
        DisplayInfo display = Screen.mainWindowDisplayInfo;
        int width = display.width > 0 ? display.width : Screen.currentResolution.width;
        int height = display.height > 0 ? display.height : Screen.currentResolution.height;
        if (GameSettings.Fullscreen == 1)
        {
            if (Screen.fullScreenMode != FullScreenMode.FullScreenWindow || Screen.width != width || Screen.height != height)
            {
                Screen.SetResolution(width, height, FullScreenMode.FullScreenWindow);
            }
        }
        else if (Screen.fullScreenMode != FullScreenMode.Windowed)
        {
            Screen.SetResolution(Mathf.RoundToInt(width * 0.75f), Mathf.RoundToInt(height * 0.75f), FullScreenMode.Windowed);
        }
    }

    private static void ApplyBrightness()
    {
        float brightness = Mathf.Clamp(GameSettings.Brightness, -1f, 1f);
        if (brightnessVolume == null)
        {
            if (Mathf.Abs(brightness) < 0.01f)
            {
                return;
            }

            GameObject volumeObject = new GameObject("Brillo (Opciones)");
            Object.DontDestroyOnLoad(volumeObject);
            brightnessVolume = volumeObject.AddComponent<Volume>();
            brightnessVolume.isGlobal = true;
            brightnessVolume.priority = 1000f;
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            colorAdjustments = profile.Add<ColorAdjustments>(true);
            brightnessVolume.sharedProfile = profile;
        }

        colorAdjustments.postExposure.overrideState = true;
        colorAdjustments.postExposure.value = brightness * 1.2f;
        brightnessVolume.enabled = Mathf.Abs(brightness) >= 0.01f;

        // El brillo es un efecto de postproceso: las cámaras tienen que tenerlo activado.
        if (brightnessVolume.enabled)
        {
            foreach (Camera camera in Object.FindObjectsByType<Camera>())
            {
                UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
                if (data != null && camera.targetTexture == null)
                {
                    data.renderPostProcessing = true;
                }
            }
        }
    }

    private static void ApplyFpsCounter()
    {
        bool show = GameSettings.ShowFps == 1;
        if (fpsRoot == null)
        {
            if (!show)
            {
                return;
            }

            fpsRoot = new GameObject("ContadorFPS", typeof(RectTransform));
            Object.DontDestroyOnLoad(fpsRoot);
            Canvas canvas = fpsRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            CanvasScaler scaler = fpsRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            GameObject textObject = new GameObject("FPS", typeof(RectTransform));
            textObject.transform.SetParent(fpsRoot.transform, false);
            RectTransform rect = (RectTransform)textObject.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0f);
            rect.anchoredPosition = new Vector2(12f, 8f);
            rect.sizeDelta = new Vector2(240f, 40f);
            fpsText = textObject.AddComponent<TextMeshProUGUI>();
            fpsText.fontSize = 24f;
            fpsText.color = new Color(0.6f, 1f, 0.6f, 0.9f);
            fpsText.raycastTarget = false;
            fpsRoot.AddComponent<GripFpsCounter>().Target = fpsText;
        }

        fpsRoot.SetActive(show);
    }

}
