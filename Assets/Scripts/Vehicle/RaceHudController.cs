using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class RaceHudController : MonoBehaviour
{
    [Header("Race Data")]
    [SerializeField] private ArcadeCarController playerCar;
    [SerializeField] private WheelTireWear frontLeftTire;
    [SerializeField] private WheelTireWear frontRightTire;
    [SerializeField] private WheelTireWear rearLeftTire;
    [SerializeField] private WheelTireWear rearRightTire;
    [SerializeField, Min(1)] private int totalLaps = 3;
    [SerializeField, Min(0f)] private float minimumLapTimeSeconds = 2f;
    [Tooltip("Empieza la carrera con el semáforo de salida estilo F1 (se crea solo). El tiempo de vuelta no corre hasta que se apagan las luces.")]
    [SerializeField] private bool useStartLights = true;
    [Tooltip("Cielo, sol y colores propios (RaceLighting) en vez de la iluminación por defecto de Unity.")]
    [SerializeField] private bool useCustomLighting = true;
    [Tooltip("Oculta el HUD de carrera mientras está el semáforo y lo muestra con un fundido al apagarse las luces.")]
    [SerializeField] private bool hideHudDuringStartLights = true;
    [SerializeField, Min(0f)] private float hudFadeInSeconds = 0.5f;

    [Header("HUD References")]
    [SerializeField] private TMP_Text lapsText;
    [SerializeField] private TMP_Text lapTimeText;
    [SerializeField] private TMP_Text positionText;
    [SerializeField] private TMP_Text fuelText;
    [SerializeField] private TMP_Text tireWearText;
    [Tooltip("Texto de la velocidad. Si se deja vacío se crea uno abajo a la derecha con el estilo del texto de vueltas.")]
    [SerializeField] private TMP_Text speedText;
    [SerializeField] private Slider fuelSlider;
    [SerializeField] private Image frontLeftIndicator;
    [SerializeField] private Image frontRightIndicator;
    [SerializeField] private Image rearLeftIndicator;
    [SerializeField] private Image rearRightIndicator;

    [Header("Clasificación y tiempos")]
    [Tooltip("Nombre del circuito en el panel. Vacío = se saca del nombre de la escena (CIrcuito1 -> Circuito 1).")]
    [SerializeField] private string circuitName = "";
    [Tooltip("Nombre del jugador en la clasificación.")]
    [SerializeField] private string playerName = "TÚ";
    [Tooltip("Texto del nombre del circuito. Vacío = se busca 'NombreDelCircuitoText' en el HUD.")]
    [SerializeField] private TMP_Text circuitNameText;
    [Tooltip("Panel de la clasificación (lista de pilotos y tiempos). Vacío = se busca 'ClasificacionPanel' en el HUD.")]
    [SerializeField] private RectTransform standingsPanel;
    [Tooltip("Pone oscuros los paneles del HUD para que el texto blanco se lea bien sobre el cielo y las gradas.")]
    [SerializeField] private bool darkenPanels = true;
    [SerializeField] private Color personalBestColor = new Color(0.25f, 0.9f, 0.35f);
    [SerializeField] private Color slowerLapColor = new Color(1f, 0.82f, 0.2f);

    [Header("Wear Colors")]
    [SerializeField] private Color freshTireColor = new Color(0.2f, 0.8f, 0.45f);
    [SerializeField] private Color wornTireColor = new Color(1f, 0.72f, 0.15f);
    [SerializeField] private Color criticalTireColor = new Color(0.9f, 0.2f, 0.18f);
    [SerializeField, Range(0f, 1f)] private float wornThreshold = 0.5f;
    [SerializeField, Range(0f, 1f)] private float criticalThreshold = 0.8f;
    [Tooltip("Panel de neumáticos estilo F1 (el coche visto desde arriba con el % de cada rueda) y gasolina con barra. "
        + "Desmárcalo para usar los cuadrados y el texto que hay en el InfoPanel de la escena.")]
    [SerializeField] private bool f1TyreHud = true;

    [Header("Tiempo")]
    [Tooltip("Lluvia, temperatura, charcos y tipos de neumático (soft, hard, lluvia). Se configura en el componente RaceWeather que se añade solo.")]
    [SerializeField] private bool useWeather = true;

    private int currentLap = 1;
    private int currentPosition;
    private int competitorCount;
    private float currentLapTime;
    private bool raceFinished;
    private bool raceStarted;
    private CanvasGroup hudGroup;
    private float hudFadeTimer;

    private RaceTracker tracker;
    private RaceTracker.Entry playerEntry;
    private FastestLapPopup fastestLapPopup;
    private Vector2 fittedNamePanelSize;
    private TyreFuelHud tyreFuelHud;
    private RaceWeather weather;
    private TMP_Text weatherText;
    private Color lastLapColor = Color.white;
    private readonly System.Collections.Generic.List<StandingsRow> rows = new System.Collections.Generic.List<StandingsRow>();
    private RectTransform rowsContainer;
    private TMP_Text currentLapLine;
    private TMP_Text lastLapLine;
    private TMP_Text bestLapLine;
    private TMP_Text fastestLapLine;
    private float standingsRefreshTimer;

    private sealed class StandingsRow
    {
        public GameObject Root;
        public Image Background;
        public Image FastestMark;
        public TMP_Text Position;
        public TMP_Text Name;
        public TMP_Text Gap;
    }

    public int CurrentLap => currentLap;
    public int TotalLaps => totalLaps;
    public RaceTracker Tracker => tracker;
    public ArcadeCarController PlayerCar => playerCar;
    public bool RaceFinished => raceFinished;
    public string CircuitDisplayName => string.IsNullOrWhiteSpace(circuitName) ? NiceSceneName() : circuitName;

    // Devuelve el HUD que está funcionando. En las escenas hay un segundo RaceHudController desactivado;
    // FindAnyObjectByType puede devolver ese según el orden de carga y entonces el HUD bueno no se entera de la salida.
    public static RaceHudController FindActive()
    {
        RaceHudController fallback = null;
        foreach (RaceHudController hud in FindObjectsByType<RaceHudController>())
        {
            if (hud.isActiveAndEnabled)
            {
                return hud;
            }

            if (fallback == null)
            {
                fallback = hud;
            }
        }

        return fallback;
    }

    private void Awake()
    {
        // Awake se ejecuta aunque el componente esté desactivado: un HUD desactivado no debe crear
        // un segundo velocímetro (se quedaba fijo en "0 km/h" encima del bueno) ni otro menú de pausa.
        if (!enabled)
        {
            return;
        }

        // Rivales de la parrilla (los que se eligen en el menú) y puestos de salida. Tiene que ser aquí, en Awake:
        // el contador de vueltas, el semáforo, el tiempo y la IA buscan los coches en su Start.
        RaceGrid.Build(playerCar);

        // Vueltas elegidas en el menú de circuitos (solo si la carrera se ha lanzado desde el menú).
        if (GameSettings.RaceSettingsPending)
        {
            totalLaps = GameSettings.RaceLaps;
        }

        totalLaps = Mathf.Max(1, totalLaps);
        currentLap = Mathf.Clamp(currentLap, 1, totalLaps);
        if (speedText == null)
        {
            speedText = CreateSpeedText();
        }

        // Iluminación propia (cielo, sol, gradación de color y lluvia nublada) en lugar de la de Unity.
        if (useCustomLighting && FindAnyObjectByType<RaceLighting>() == null)
        {
            gameObject.AddComponent<RaceLighting>();
        }

        // Podio y resultados al terminar la carrera.
        if (GetComponent<RaceResults>() == null)
        {
            gameObject.AddComponent<RaceResults>();
        }

        // Menú de pausa (Start / Escape): se crea solo en cada circuito.
        if (FindAnyObjectByType<PauseMenu>() == null)
        {
            gameObject.AddComponent<PauseMenu>();
        }

        // Vueltas, tiempos y posiciones de todos los coches, y el aviso de vuelta rápida.
        tracker = GetComponent<RaceTracker>() != null ? GetComponent<RaceTracker>() : gameObject.AddComponent<RaceTracker>();
        fastestLapPopup = GetComponent<FastestLapPopup>() != null ? GetComponent<FastestLapPopup>() : gameObject.AddComponent<FastestLapPopup>();
        SetUpStandingsPanel();
        SetUpTyreFuelHud();

        RefreshHud();
    }

    private TMP_Text CreateSpeedText()
    {
        TMP_Text style = lapsText != null ? lapsText : fuelText;
        Canvas canvas = style != null ? style.canvas : GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            Debug.LogWarning("RaceHudController: no hay Canvas para crear el velocímetro. Asigna un texto en 'Speed Text'.", this);
            return null;
        }

        GameObject speedObject = new GameObject("SpeedText", typeof(RectTransform));
        speedObject.transform.SetParent(canvas.transform, false);
        RectTransform rect = (RectTransform)speedObject.transform;
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(1f, 0f);
        rect.anchoredPosition = new Vector2(-40f, 30f);
        rect.sizeDelta = new Vector2(420f, 110f);

        TextMeshProUGUI text = speedObject.AddComponent<TextMeshProUGUI>();
        if (style != null)
        {
            text.font = style.font;
            text.color = style.color;
        }

        text.fontSize = style != null ? style.fontSize * 1.8f : 64f;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.BottomRight;
        text.raycastTarget = false;
        return text;
    }

    private void RefreshSpeed()
    {
        if (speedText == null || playerCar == null)
        {
            return;
        }

        speedText.text = GameSettings.FormatSpeed(playerCar.CurrentSpeedKph);
    }

    private void Start()
    {
        // En Start: las trazadas de spline se construyen en su Awake.
        tracker.Configure(totalLaps, playerCar, playerName);
        tracker.LapCompleted += OnLapCompleted;
        playerEntry = tracker.GetEntry(playerCar);
        BuildStandingsRows();

        // Botón para volver a la pista (R / Select).
        if (playerCar != null && playerCar.GetComponent<PlayerTrackReset>() == null)
        {
            playerCar.gameObject.AddComponent<PlayerTrackReset>();
        }

        // Tiempo de la carrera (lluvia, temperatura, charcos) y neumáticos de todos los coches.
        if (useWeather)
        {
            weather = GetComponent<RaceWeather>() != null ? GetComponent<RaceWeather>() : gameObject.AddComponent<RaceWeather>();
            weather.Configure(playerCar);
        }

        // Ayudas del menú Opciones (ABS, tracción, trazada, frenada asistida...), brillo y sonido.
        GameSettingsApplier.SetUpRace(playerCar);

        if (!useStartLights)
        {
            raceStarted = true;
            tracker.StartRace();
            if (weather != null)
            {
                weather.StartRace();
            }

            return;
        }

        if (FindAnyObjectByType<RaceStartLights>() == null)
        {
            gameObject.AddComponent<RaceStartLights>();
        }

        if (hideHudDuringStartLights)
        {
            hudGroup = GetHudGroup();
            if (hudGroup != null)
            {
                hudGroup.alpha = 0f;
            }
        }
    }

    // Lo llama el semáforo cuando se apagan las luces.
    public void StartRace()
    {
        raceStarted = true;
        currentLapTime = 0f;
        hudFadeTimer = 0f;
        if (tracker != null)
        {
            tracker.StartRace();
        }

        if (weather != null)
        {
            weather.StartRace();
        }
    }

    // Un CanvasGroup en el Canvas del HUD permite ocultarlo entero (también el velocímetro) sin desactivar nada.
    private CanvasGroup GetHudGroup()
    {
        TMP_Text reference = lapsText != null ? lapsText : fuelText != null ? fuelText : speedText;
        Canvas canvas = reference != null ? reference.canvas : GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            return null;
        }

        Canvas root = canvas.rootCanvas;
        CanvasGroup group = root.GetComponent<CanvasGroup>();
        return group != null ? group : root.gameObject.AddComponent<CanvasGroup>();
    }

    private void UpdateHudFade()
    {
        if (hudGroup == null || !raceStarted || hudGroup.alpha >= 1f)
        {
            return;
        }

        hudFadeTimer += Time.deltaTime;
        hudGroup.alpha = hudFadeInSeconds > 0f ? Mathf.Clamp01(hudFadeTimer / hudFadeInSeconds) : 1f;
    }

    private void Update()
    {
        UpdateHudFade();

        if (circuitNameText != null && circuitNameText.rectTransform.parent is RectTransform namePanel
            && namePanel.rect.size != fittedNamePanelSize)
        {
            FitCircuitName();
        }

        if (tracker != null && tracker.IsReady)
        {
            // Con la trazada, el tiempo de vuelta lo lleva RaceTracker (el mismo con el que se comparan las vueltas).
            currentLapTime = tracker.CurrentLapTime(playerEntry);
            if (playerEntry != null)
            {
                SetClassification(playerEntry.Position, tracker.Standings.Count);
            }

            standingsRefreshTimer -= Time.unscaledDeltaTime;
            if (standingsRefreshTimer <= 0f)
            {
                standingsRefreshTimer = 0.1f;
                RefreshStandings();
            }
        }
        else if (raceStarted && !raceFinished)
        {
            currentLapTime += Time.deltaTime;
        }

        RefreshHud();
    }

    private void OnDestroy()
    {
        if (tracker != null)
        {
            tracker.LapCompleted -= OnLapCompleted;
        }
    }

    // Una vuelta terminada (de cualquier coche): actualiza la vuelta del jugador, el color de su última vuelta
    // (morado = vuelta rápida de la carrera, verde = su mejor vuelta, amarillo = más lenta) y avisa de la vuelta rápida.
    private void OnLapCompleted(RaceTracker.Entry entry, float lapTime, bool personalBest, bool fastestOfRace)
    {
        if (entry.IsPlayer)
        {
            currentLap = Mathf.Min(entry.LapsCompleted + 1, totalLaps);
            lastLapColor = fastestOfRace ? FastestLapPopup.FastestLapColor : personalBest ? personalBestColor : slowerLapColor;
            if (entry.Finished)
            {
                raceFinished = true;
            }
        }

        if (fastestOfRace && fastestLapPopup != null)
        {
            fastestLapPopup.Show(entry.Name, lapTime, entry.IsPlayer);
        }

        RefreshStandings();
    }

    // Respaldo: solo cuenta con el trigger de meta si no hay trazada (sin trazada no hay RaceTracker que cuente).
    public bool RegisterLap(ArcadeCarController car)
    {
        if (tracker != null && tracker.IsReady)
        {
            return false;
        }

        if (car == null || car != playerCar || raceFinished || currentLapTime < minimumLapTimeSeconds)
        {
            return false;
        }

        if (currentLap >= totalLaps)
        {
            raceFinished = true;
            if (lapsText != null)
            {
                lapsText.text = "Carrera terminada";
            }

            RefreshHud();
            return true;
        }

        currentLap++;
        currentLapTime = 0f;
        RefreshHud();
        return true;
    }

    public void SetClassification(int position, int totalCompetitors)
    {
        competitorCount = Mathf.Max(0, totalCompetitors);
        currentPosition = competitorCount > 0 ? Mathf.Clamp(position, 1, competitorCount) : 0;
        RefreshPosition();
    }

    private void RefreshHud()
    {
        bool timesInPanel = currentLapLine != null;
        if (lapsText != null)
        {
            if (raceFinished)
            {
                lapsText.text = "Carrera terminada";
            }
            else
            {
                // Con el panel de clasificación los tiempos van allí; aquí solo la vuelta.
                lapsText.text = timesInPanel || (lapTimeText != null && lapTimeText != lapsText)
                    ? $"Vuelta {currentLap}/{totalLaps}"
                    : $"V{currentLap}/{totalLaps} {FormatLapTime(currentLapTime)}";
            }
        }

        if (lapTimeText != null && lapTimeText != lapsText)
        {
            lapTimeText.text = FormatLapTime(currentLapTime);
        }

        RefreshPosition();
        RefreshFuel();
        RefreshTireWear();
        RefreshSpeed();
        RefreshWeather();
    }

    private void RefreshPosition()
    {
        if (positionText == null)
        {
            return;
        }

        positionText.text = currentPosition > 0
            ? $"Posición: {currentPosition}/{competitorCount}"
            : "Posición: --";
    }

    private void RefreshFuel()
    {
        if (playerCar == null)
        {
            return;
        }

        float capacity = Mathf.Max(0.1f, playerCar.FuelCapacityLiters);
        float remaining = Mathf.Clamp(playerCar.FuelRemainingLiters, 0f, capacity);
        tyreFuelHud?.SetFuel(remaining, capacity);

        if (fuelSlider != null)
        {
            fuelSlider.minValue = 0f;
            fuelSlider.maxValue = capacity;
            fuelSlider.value = remaining;
            fuelSlider.interactable = false;
        }

        if (fuelText != null)
        {
            fuelText.text = $"Gas {remaining:F1}/{capacity:F1}L";
        }
    }

    private void RefreshTireWear()
    {
        float frontLeftWear = GetWear(frontLeftTire);
        float frontRightWear = GetWear(frontRightTire);
        float rearLeftWear = GetWear(rearLeftTire);
        float rearRightWear = GetWear(rearRightTire);
        tyreFuelHud?.SetTyres(frontLeftWear, frontRightWear, rearLeftWear, rearRightWear);
        CarTyreState playerTyres = playerCar != null ? playerCar.GetComponent<CarTyreState>() : null;
        if (tyreFuelHud != null && playerTyres != null)
        {
            tyreFuelHud.SetCompound(playerTyres.Compound, playerTyres.NextCompound, playerTyres.TemperatureC, playerTyres.TemperatureState);
        }

        SetIndicator(frontLeftIndicator, frontLeftWear);
        SetIndicator(frontRightIndicator, frontRightWear);
        SetIndicator(rearLeftIndicator, rearLeftWear);
        SetIndicator(rearRightIndicator, rearRightWear);

        if (tireWearText != null)
        {
            float averageWear = (frontLeftWear + frontRightWear + rearLeftWear + rearRightWear) * 0.25f;
            tireWearText.text = $"Desgaste {averageWear:F0}%";
        }
    }

    private void SetIndicator(Image indicator, float wearPercent)
    {
        if (indicator == null)
        {
            return;
        }

        float wearRatio = Mathf.Clamp01(wearPercent / 100f);
        indicator.color = wearRatio >= criticalThreshold
            ? criticalTireColor
            : wearRatio >= wornThreshold
                ? wornTireColor
                : freshTireColor;
    }

    private static float GetWear(WheelTireWear tire)
    {
        return tire != null ? tire.WearPercent : 0f;
    }

    // Tiempo de vuelta como en la F1: 1:23.456
    public static string FormatLapTime(float timeSeconds)
    {
        int totalMilliseconds = Mathf.FloorToInt(Mathf.Max(0f, timeSeconds) * 1000f);
        int minutes = totalMilliseconds / 60000;
        int seconds = totalMilliseconds / 1000 % 60;
        int milliseconds = totalMilliseconds % 1000;
        return $"{minutes}:{seconds:00}.{milliseconds:000}";
    }

    // ---------- Panel de clasificación ----------

    // Busca los textos del panel (si no se han asignado), pone el nombre del circuito y oscurece los paneles.
    private void SetUpStandingsPanel()
    {
        Canvas canvas = lapsText != null ? lapsText.canvas : GetComponentInParent<Canvas>();
        Transform hudRoot = canvas != null ? canvas.rootCanvas.transform : transform;
        if (circuitNameText == null)
        {
            Transform found = FindChildByPrefix(hudRoot, "NombreDelCircuitoText");
            circuitNameText = found != null ? found.GetComponent<TMP_Text>() : null;
        }

        if (standingsPanel == null)
        {
            standingsPanel = FindChildByPrefix(hudRoot, "ClasificacionPanel") as RectTransform;
        }

        if (circuitNameText != null)
        {
            circuitNameText.text = string.IsNullOrWhiteSpace(circuitName) ? NiceSceneName() : circuitName;
            circuitNameText.textWrappingMode = TextWrappingModes.NoWrap;
            circuitNameText.enableAutoSizing = true;
            circuitNameText.fontSizeMin = 18f;
            circuitNameText.fontSizeMax = circuitNameText.fontSize;
            circuitNameText.fontStyle = FontStyles.Bold;
            RectTransform nameRect = circuitNameText.rectTransform;
            RectTransform namePanel = nameRect.parent as RectTransform;
            if (namePanel != null)
            {
                circuitNameText.margin = Vector4.zero;
                circuitNameText.alignment = TextAlignmentOptions.MidlineLeft;
                FitCircuitName();
                DarkenPanel(namePanel);
            }
        }

        if (standingsPanel != null)
        {
            DarkenPanel(standingsPanel);
            BuildLapTimesBlock();
        }
    }

    // El nombre ocupa todo su panel, centrado en altura. El panel puede estar escalado (en la escena tiene escala Y 0,18):
    // el texto lleva la escala inversa y el tamaño que el panel tiene en pantalla, para no salir aplastado.
    // Se repite si cambia el tamaño del panel (otra resolución).
    private void FitCircuitName()
    {
        RectTransform nameRect = circuitNameText != null ? circuitNameText.rectTransform : null;
        RectTransform namePanel = nameRect != null ? nameRect.parent as RectTransform : null;
        if (namePanel == null)
        {
            return;
        }

        Rect panelRect = namePanel.rect;
        fittedNamePanelSize = panelRect.size;
        Vector3 panelScale = namePanel.localScale;
        float scaleX = Mathf.Abs(panelScale.x) > 0.001f ? panelScale.x : 1f;
        float scaleY = Mathf.Abs(panelScale.y) > 0.001f ? panelScale.y : 1f;
        // A la izquierda el nombre; a la derecha el tiempo (SECO / LLUVIA y la temperatura de la pista).
        float visualWidth = panelRect.width * scaleX;
        float visualHeight = panelRect.height * scaleY;
        float nameWidth = Mathf.Max(10f, visualWidth * 0.6f - 16f);
        float weatherWidth = Mathf.Max(10f, visualWidth * 0.4f - 14f);
        nameRect.anchorMin = new Vector2(0.5f, 0.5f);
        nameRect.anchorMax = new Vector2(0.5f, 0.5f);
        nameRect.pivot = new Vector2(0.5f, 0.5f);
        nameRect.localScale = new Vector3(1f / scaleX, 1f / scaleY, 1f);
        nameRect.sizeDelta = new Vector2(nameWidth, visualHeight);
        nameRect.anchoredPosition = new Vector2((-visualWidth * 0.5f + 14f + nameWidth * 0.5f) / scaleX, 0f);

        if (weatherText == null)
        {
            GameObject weatherObject = new GameObject("TiempoText", typeof(RectTransform));
            weatherObject.transform.SetParent(namePanel, false);
            TextMeshProUGUI text = weatherObject.AddComponent<TextMeshProUGUI>();
            text.font = circuitNameText.font;
            text.fontSize = 20f;
            text.alignment = TextAlignmentOptions.MidlineRight;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.lineSpacing = -8f;
            text.raycastTarget = false;
            weatherText = text;
        }

        RectTransform weatherRect = weatherText.rectTransform;
        weatherRect.anchorMin = new Vector2(0.5f, 0.5f);
        weatherRect.anchorMax = new Vector2(0.5f, 0.5f);
        weatherRect.pivot = new Vector2(0.5f, 0.5f);
        weatherRect.localScale = new Vector3(1f / scaleX, 1f / scaleY, 1f);
        weatherRect.sizeDelta = new Vector2(weatherWidth, visualHeight);
        weatherRect.anchoredPosition = new Vector2((visualWidth * 0.5f - 12f - weatherWidth * 0.5f) / scaleX, 0f);
    }

    private void RefreshWeather()
    {
        if (weatherText == null)
        {
            return;
        }

        if (weather == null)
        {
            weatherText.text = "";
            return;
        }

        weatherText.text = $"<b><color=#{ColorUtility.ToHtmlStringRGB(weather.StateColor)}>{weather.StateLabel}</color></b>\n"
            + $"<size=80%>Pista {RaceWeather.CurrentTrackTemperature:F0}°C</size>";
    }

    // Cambia los cuadrados de las ruedas y el texto de gasolina del InfoPanel por el panel estilo F1 (TyreFuelHud).
    private void SetUpTyreFuelHud()
    {
        if (!f1TyreHud)
        {
            return;
        }

        Component reference = frontLeftIndicator != null ? frontLeftIndicator
            : tireWearText != null ? tireWearText
            : fuelText != null ? fuelText : (Component)fuelSlider;
        RectTransform infoPanel = reference != null ? reference.transform.parent as RectTransform : null;
        if (infoPanel == null)
        {
            Canvas canvas = lapsText != null ? lapsText.canvas : GetComponentInParent<Canvas>();
            infoPanel = canvas != null ? FindChildByPrefix(canvas.rootCanvas.transform, "InfoPanel") as RectTransform : null;
        }

        if (infoPanel == null)
        {
            return;
        }

        // Lo antiguo se oculta (sigue en la escena: al desmarcar F1 Tyre Hud vuelve a verse).
        Component[] oldElements = { frontLeftIndicator, frontRightIndicator, rearLeftIndicator, rearRightIndicator, tireWearText, fuelText, fuelSlider };
        foreach (Component element in oldElements)
        {
            if (element != null && element.transform.IsChildOf(infoPanel))
            {
                element.gameObject.SetActive(false);
            }
        }

        DarkenPanel(infoPanel);
        TMP_Text style = lapsText != null ? lapsText : positionText;
        tyreFuelHud = new TyreFuelHud();
        tyreFuelHud.Build(infoPanel, style != null ? style.font : null,
            freshTireColor, wornTireColor, criticalTireColor, wornThreshold, criticalThreshold);
    }

    private void DarkenPanel(RectTransform panel)
    {
        Image image = panel.GetComponent<Image>();
        if (darkenPanels && image != null)
        {
            image.color = new Color(0.04f, 0.05f, 0.08f, 0.72f);
        }
    }

    // "CIrcuito1" -> "Circuito 1"
    private static string NiceSceneName()
    {
        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        System.Text.StringBuilder nice = new System.Text.StringBuilder();
        for (int i = 0; i < sceneName.Length; i++)
        {
            char c = sceneName[i];
            if (i > 0 && char.IsDigit(c) && !char.IsDigit(sceneName[i - 1]))
            {
                nice.Append(' ');
            }

            nice.Append(i == 0 ? char.ToUpperInvariant(c) : i == 1 ? char.ToLowerInvariant(c) : c);
        }

        return nice.ToString();
    }

    private static Transform FindChildByPrefix(Transform parent, string prefix)
    {
        foreach (Transform child in parent.GetComponentsInChildren<Transform>(true))
        {
            if (child.name.StartsWith(prefix))
            {
                return child;
            }
        }

        return null;
    }

    // Tiempos abajo del panel: vuelta actual, última (con su color), mejor personal y vuelta rápida de la carrera.
    private void BuildLapTimesBlock()
    {
        RectTransform block = CreateRect("TiemposVuelta", standingsPanel);
        block.anchorMin = new Vector2(0f, 0f);
        block.anchorMax = new Vector2(1f, 0f);
        block.pivot = new Vector2(0.5f, 0f);
        block.offsetMin = new Vector2(14f, 12f);
        block.offsetMax = new Vector2(-12f, 160f);

        Image separator = CreateRect("Separador", block).gameObject.AddComponent<Image>();
        separator.color = new Color(1f, 1f, 1f, 0.25f);
        separator.raycastTarget = false;
        RectTransform separatorRect = separator.rectTransform;
        separatorRect.anchorMin = new Vector2(0f, 1f);
        separatorRect.anchorMax = new Vector2(1f, 1f);
        separatorRect.pivot = new Vector2(0.5f, 1f);
        separatorRect.sizeDelta = new Vector2(0f, 2f);

        currentLapLine = CreateTimeLine(block, 0);
        lastLapLine = CreateTimeLine(block, 1);
        bestLapLine = CreateTimeLine(block, 2);
        fastestLapLine = CreateTimeLine(block, 3);
    }

    private TMP_Text CreateTimeLine(RectTransform block, int line)
    {
        RectTransform rect = CreateRect("Linea" + line, block);
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -10f - line * 36f);
        rect.sizeDelta = new Vector2(0f, 34f);
        return CreateText(rect, 25f, TextAlignmentOptions.MidlineLeft);
    }

    // Una fila por coche: posición, nombre y diferencia con el líder.
    private void BuildStandingsRows()
    {
        if (standingsPanel == null || tracker == null || !tracker.IsReady)
        {
            return;
        }

        rowsContainer = CreateRect("FilasClasificacion", standingsPanel);
        rowsContainer.anchorMin = new Vector2(0f, 1f);
        rowsContainer.anchorMax = new Vector2(1f, 1f);
        rowsContainer.pivot = new Vector2(0.5f, 1f);
        rowsContainer.offsetMin = new Vector2(8f, 0f);
        rowsContainer.offsetMax = new Vector2(-8f, -66f);

        // Con muchos coches, si no caben entre el título y los tiempos de vuelta, las filas se hacen más bajas.
        int count = tracker.Standings.Count;
        float available = standingsPanel.rect.height - 66f - 172f;
        float rowStep = Mathf.Clamp(available / Mathf.Max(1, count), 22f, 40f);
        float textScale = rowStep / 40f;

        for (int i = 0; i < count; i++)
        {
            RectTransform rowRect = CreateRect("Fila" + (i + 1), rowsContainer);
            rowRect.anchorMin = new Vector2(0f, 1f);
            rowRect.anchorMax = new Vector2(1f, 1f);
            rowRect.pivot = new Vector2(0.5f, 1f);
            rowRect.anchoredPosition = new Vector2(0f, -i * rowStep);
            rowRect.sizeDelta = new Vector2(0f, rowStep - 3f);

            StandingsRow row = new StandingsRow { Root = rowRect.gameObject };
            row.Background = rowRect.gameObject.AddComponent<Image>();
            row.Background.raycastTarget = false;

            // Marca morada a la izquierda: quién tiene la vuelta rápida.
            RectTransform markRect = CreateRect("VueltaRapida", rowRect);
            markRect.anchorMin = new Vector2(0f, 0f);
            markRect.anchorMax = new Vector2(0f, 1f);
            markRect.pivot = new Vector2(0f, 0.5f);
            markRect.sizeDelta = new Vector2(6f, 0f);
            row.FastestMark = markRect.gameObject.AddComponent<Image>();
            row.FastestMark.color = FastestLapPopup.FastestLapColor;
            row.FastestMark.raycastTarget = false;

            row.Position = CreateText(CreateCell(rowRect, 12f, 46f), 26f * Mathf.Max(0.6f, textScale), TextAlignmentOptions.MidlineLeft);
            row.Position.fontStyle = FontStyles.Bold;
            row.Name = CreateText(CreateCell(rowRect, 50f, 180f), 26f * Mathf.Max(0.6f, textScale), TextAlignmentOptions.MidlineLeft);
            row.Gap = CreateText(CreateCell(rowRect, 150f, -8f, true), 22f * Mathf.Max(0.65f, textScale), TextAlignmentOptions.MidlineRight);
            rows.Add(row);
        }

        RefreshStandings();
    }

    private void RefreshStandings()
    {
        if (tracker == null || !tracker.IsReady)
        {
            return;
        }

        IReadOnlyList<RaceTracker.Entry> standings = tracker.Standings;
        for (int i = 0; i < rows.Count && i < standings.Count; i++)
        {
            RaceTracker.Entry entry = standings[i];
            StandingsRow row = rows[i];
            row.Position.text = entry.Position.ToString();
            row.Name.text = entry.Name;
            row.Gap.text = GapLabel(entry, i);
            row.Background.color = entry.IsPlayer ? new Color(1f, 1f, 1f, 0.2f) : new Color(1f, 1f, 1f, 0.05f);
            row.FastestMark.enabled = tracker.FastestLapEntry == entry;
            Color textColor = entry.IsPlayer ? new Color(1f, 0.95f, 0.6f) : Color.white;
            row.Position.color = textColor;
            row.Name.color = textColor;
            row.Gap.color = new Color(1f, 1f, 1f, 0.8f);
        }

        if (currentLapLine == null)
        {
            return;
        }

        currentLapLine.text = $"Vuelta  <b>{FormatLapTime(currentLapTime)}</b>";
        lastLapLine.text = playerEntry != null && playerEntry.LastLapTime > 0f
            ? $"Última  <b><color=#{ColorUtility.ToHtmlStringRGB(lastLapColor)}>{FormatLapTime(playerEntry.LastLapTime)}</color></b>"
            : "Última  <color=#FFFFFF80>-:--.---</color>";
        bool playerHasFastest = tracker.FastestLapEntry != null && tracker.FastestLapEntry == playerEntry;
        Color bestColor = playerHasFastest ? FastestLapPopup.FastestLapColor : personalBestColor;
        bestLapLine.text = playerEntry != null && playerEntry.BestLapTime > 0f
            ? $"Mejor  <b><color=#{ColorUtility.ToHtmlStringRGB(bestColor)}>{FormatLapTime(playerEntry.BestLapTime)}</color></b>"
            : "Mejor  <color=#FFFFFF80>-:--.---</color>";
        string fastestHex = ColorUtility.ToHtmlStringRGB(FastestLapPopup.FastestLapColor);
        fastestLapLine.text = tracker.FastestLapEntry != null
            ? $"<color=#{fastestHex}>V. rápida</color>  <b><color=#{fastestHex}>{FormatLapTime(tracker.FastestLapTime)}</color></b> <size=80%>{tracker.FastestLapEntry.Name}</size>"
            : $"<color=#{fastestHex}>V. rápida</color>  <color=#FFFFFF80>-:--.---</color>";
    }

    private string GapLabel(RaceTracker.Entry entry, int index)
    {
        if (index == 0)
        {
            return entry.Finished ? "Ganador" : "Líder";
        }

        float gap = tracker.GapToLeader(entry, out int lapsBehind);
        if (lapsBehind > 0)
        {
            return lapsBehind == 1 ? "+1 vuelta" : $"+{lapsBehind} vueltas";
        }

        return $"+{gap:0.000}";
    }

    private static RectTransform CreateRect(string objectName, Transform parent)
    {
        GameObject child = new GameObject(objectName, typeof(RectTransform));
        child.transform.SetParent(parent, false);
        return (RectTransform)child.transform;
    }

    // Celda de una fila entre 'left' y 'right' píxeles (right negativo = desde el borde derecho).
    private static RectTransform CreateCell(RectTransform row, float left, float right, bool rightFromEdge = false)
    {
        RectTransform cell = CreateRect("Celda", row);
        cell.anchorMin = new Vector2(0f, 0f);
        cell.anchorMax = new Vector2(rightFromEdge ? 1f : 0f, 1f);
        cell.pivot = new Vector2(0f, 0.5f);
        cell.offsetMin = new Vector2(left, 0f);
        cell.offsetMax = new Vector2(right, 0f);
        return cell;
    }

    private TMP_Text CreateText(RectTransform parent, float size, TextAlignmentOptions alignment)
    {
        RectTransform rect = CreateRect("Texto", parent);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        TMP_Text style = lapsText != null ? lapsText : positionText;
        text.font = style != null ? style.font : TMP_Settings.defaultFontAsset;
        text.fontSize = size;
        text.color = Color.white;
        text.alignment = alignment;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }
}