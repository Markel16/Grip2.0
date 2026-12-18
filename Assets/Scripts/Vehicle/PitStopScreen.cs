using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Pantalla del pit stop: elección de neumáticos, esquema del coche con la rueda que toca, el botón que hay que pulsar y el resultado.
// La crea PitStopManager por código; no hace falta montarla en la escena.
[DisallowMultipleComponent]
public sealed class PitStopScreen : MonoBehaviour
{
    public const int ButtonSouth = 0;
    public const int ButtonEast = 1;
    public const int ButtonWest = 2;
    public const int ButtonNorth = 3;
    public const int ButtonCount = 4;

    private static readonly string[] PadLabels = { "A", "B", "X", "Y" };
    private static readonly string[] KeyLabels = { "S", "D", "A", "W" };
    private static readonly Vector2[] ButtonOffsets =
    {
        new Vector2(0f, -125f), new Vector2(125f, 0f), new Vector2(-125f, 0f), new Vector2(0f, 125f)
    };
    private static readonly Color[] PadColors =
    {
        new Color(0.30f, 0.75f, 0.25f), new Color(0.88f, 0.22f, 0.2f),
        new Color(0.2f, 0.47f, 0.92f), new Color(0.97f, 0.76f, 0.1f)
    };
    // Rueda delantera izquierda, delantera derecha, trasera izquierda, trasera derecha (vista desde arriba, morro hacia arriba).
    private static readonly Vector2[] WheelPositions =
    {
        new Vector2(-92f, 70f), new Vector2(92f, 70f), new Vector2(-92f, -95f), new Vector2(92f, -95f)
    };

    private static readonly Color Red = new Color(0.86f, 0.1f, 0.12f);
    private static readonly Color WheelDone = new Color(0.25f, 0.82f, 0.4f);
    private static readonly Color WheelCurrent = new Color(1f, 0.8f, 0.15f);
    private static readonly Color WheelPending = new Color(0.32f, 0.33f, 0.37f);

    public static bool MinigameOpen { get; private set; }

    private System.Action<int> onButton;
    private System.Action<int> onTyreChoice;
    private GameObject root;
    private Sprite circleSprite;
    private GameObject panel;
    private Image stripe;
    private RectTransform diamond;
    private Image[] buttonImages;
    private TMP_Text[] buttonTexts;
    private Image[] wheelImages;
    private TMP_Text infoText;
    private TMP_Text timerText;
    private TMP_Text hintText;
    private GameObject finishGroup;
    private TMP_Text finishText;
    private RectTransform finishBar;
    private GameObject resultBanner;
    private TMP_Text resultTimeText;
    private TMP_Text resultRatingText;
    private TMP_Text resultDetailText;
    private GameObject choicePanel;
    private TMP_Text choiceReasonText;
    private RectTransform choiceTimerBar;
    private readonly Image[] choiceCards = new Image[2];
    private readonly Image[] choiceOutlines = new Image[2];
    private readonly Image[] choiceChips = new Image[2];
    private readonly TMP_Text[] choiceLetters = new TMP_Text[2];
    private readonly TMP_Text[] choiceNames = new TMP_Text[2];
    private readonly TMP_Text[] choiceDetails = new TMP_Text[2];
    private readonly TMP_Text[] choiceTags = new TMP_Text[2];
    private int choiceHighlight;

    private int activeButton = -1;
    private int currentWheel;
    private bool wheelsAllDone;
    private float errorFlash;
    private float successFlash;
    private float resultTimer;
    private float pulse;

    public void Initialize(System.Action<int> buttonCallback, System.Action<int> tyreChoiceCallback = null)
    {
        onButton = buttonCallback;
        onTyreChoice = tyreChoiceCallback;
        BuildInterface();
        Hide();
    }

    private void OnDestroy()
    {
        MinigameOpen = false;
        if (root != null)
        {
            Destroy(root);
        }

        if (circleSprite != null)
        {
            Destroy(circleSprite.texture);
            Destroy(circleSprite);
        }
    }

    public void Hide()
    {
        panel.SetActive(false);
        choicePanel.SetActive(false);
        resultBanner.SetActive(false);
        MinigameOpen = false;
    }

    public void ShowMinigame()
    {
        panel.SetActive(true);
        choicePanel.SetActive(false);
        resultBanner.SetActive(false);
        diamond.gameObject.SetActive(true);
        finishGroup.SetActive(false);
        hintText.gameObject.SetActive(true);
        wheelsAllDone = false;
        errorFlash = 0f;
        successFlash = 0f;
        MinigameOpen = true;
    }

    // Elección entre dos neumáticos antes de cambiar las ruedas. La opción 0 va a la izquierda (X / A) y la 1 a la derecha (B / D).
    public void ShowTyreChoice(TyreCompound[] options, int recommended, int highlighted, string reason)
    {
        panel.SetActive(false);
        resultBanner.SetActive(false);
        choicePanel.SetActive(true);
        MinigameOpen = true;
        choiceReasonText.text = reason;
        for (int i = 0; i < 2; i++)
        {
            TyreCompound compound = options[i];
            Color color = TyreCompounds.Color(compound);
            choiceChips[i].color = color;
            choiceLetters[i].text = TyreCompounds.Letter(compound);
            choiceLetters[i].color = color;
            choiceNames[i].text = TyreCompounds.Name(compound);
            choiceDetails[i].text = TyreDescription(compound);
            choiceTags[i].transform.parent.gameObject.SetActive(i == recommended);
        }

        UpdateTyreChoice(highlighted, 1f);
    }

    public void UpdateTyreChoice(int highlighted, float timeLeft)
    {
        choiceHighlight = highlighted;
        choiceTimerBar.anchorMax = new Vector2(Mathf.Clamp01(timeLeft), 1f);
    }

    private static string TyreDescription(TyreCompound compound)
    {
        return compound switch
        {
            TyreCompound.Soft => "Más agarre\n<color=#FF8A80>Se gastan rápido</color>",
            TyreCompound.Hard => "Duran mucho más\n<color=#FFD080>Un poco menos de agarre</color>",
            _ => "Agarran con agua y charcos\n<color=#FFD080>En seco se recalientan</color>"
        };
    }

    public void ShowPrompt(int button, int wheel, int step, float elapsed, int misses, bool stuck)
    {
        activeButton = button;
        currentWheel = wheel;
        string action = step == 0 ? "Afloja la tuerca" : "Aprieta la rueda nueva";
        infoText.text = stuck
            ? "<color=#FF4A4A>¡Tuerca atascada!</color>  Espera..."
            : $"Rueda {wheel + 1}/4  ·  {PitStopManager.WheelNames[wheel]}\n<size=80%><color=#BBBBBB>{action}</color></size>";
        timerText.text = FormatSeconds(elapsed) + (misses > 0 ? $"\n<size=45%><color=#FF6A6A>{misses} fallo{(misses == 1 ? "" : "s")}</color></size>" : "");
    }

    public void ShowFinishing(float elapsed, float progress, string message)
    {
        if (diamond.gameObject.activeSelf)
        {
            diamond.gameObject.SetActive(false);
            finishGroup.SetActive(true);
            hintText.gameObject.SetActive(false);
            wheelsAllDone = true;
        }

        activeButton = -1;
        finishText.text = message;
        finishBar.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
        infoText.text = "¡Cuatro ruedas nuevas!";
        timerText.text = FormatSeconds(elapsed);
    }

    public void ShowResult(float seconds, string rating, int misses, float best, bool record)
    {
        panel.SetActive(false);
        MinigameOpen = false;
        resultBanner.SetActive(true);
        resultTimer = 3f;
        resultTimeText.text = "PARADA  " + FormatSeconds(seconds);
        resultRatingText.text = rating;
        resultRatingText.color = rating.StartsWith("¡PARADA") ? new Color(1f, 0.82f, 0.2f)
            : rating.StartsWith("¡Buena") ? WheelDone
            : new Color(0.75f, 0.75f, 0.78f);
        string mistakes = misses == 0 ? "Sin fallos" : $"{misses} fallo{(misses == 1 ? "" : "s")}";
        resultDetailText.text = record
            ? $"{mistakes}  ·  <color=#FFD23F>¡NUEVO RÉCORD!</color>"
            : $"{mistakes}  ·  Mejor: {FormatSeconds(best)}";
    }

    public void FlashError()
    {
        errorFlash = 1f;
    }

    public void FlashSuccess()
    {
        successFlash = 1f;
    }

    private void Update()
    {
        float deltaTime = Time.deltaTime;
        pulse += deltaTime;
        errorFlash = Mathf.MoveTowards(errorFlash, 0f, deltaTime * 2.5f);
        successFlash = Mathf.MoveTowards(successFlash, 0f, deltaTime * 6f);

        if (resultBanner.activeSelf)
        {
            resultTimer -= deltaTime;
            if (resultTimer <= 0f)
            {
                resultBanner.SetActive(false);
            }
        }

        if (choicePanel.activeSelf)
        {
            // La opción marcada late y tiene el borde amarillo; la otra queda más apagada.
            for (int i = 0; i < 2; i++)
            {
                bool marked = i == choiceHighlight;
                choiceOutlines[i].color = marked
                    ? Color.Lerp(WheelCurrent, Color.white, 0.2f + 0.2f * Mathf.Sin(pulse * 6f))
                    : new Color(1f, 1f, 1f, 0.12f);
                float scale = marked ? 1.03f + 0.015f * Mathf.Sin(pulse * 6f) : 0.97f;
                choiceOutlines[i].rectTransform.localScale = Vector3.one * scale;
            }
        }

        if (!panel.activeSelf)
        {
            return;
        }

        stripe.color = Color.Lerp(Red, new Color(1f, 0.35f, 0.3f), errorFlash);

        // Botones: el que toca brilla y late; los demás apagados. Al fallar, tiembla.
        float beat = 1f + 0.08f * Mathf.Sin(pulse * 10f) + 0.12f * successFlash;
        for (int i = 0; i < ButtonCount; i++)
        {
            bool active = i == activeButton;
            Color baseColor = PadColors[i];
            buttonImages[i].color = active
                ? Color.Lerp(baseColor, Color.white, 0.15f * successFlash)
                : new Color(baseColor.r * 0.35f, baseColor.g * 0.35f, baseColor.b * 0.35f, 0.55f);
            buttonImages[i].rectTransform.localScale = Vector3.one * (active ? beat : 0.85f);
            buttonTexts[i].alpha = active ? 1f : 0.35f;
        }

        diamond.anchoredPosition = new Vector2(200f + Mathf.Sin(pulse * 70f) * 12f * errorFlash, 10f);

        for (int i = 0; i < wheelImages.Length; i++)
        {
            Color color = wheelsAllDone || i < currentWheel ? WheelDone
                : i == currentWheel ? Color.Lerp(WheelCurrent, Color.white, 0.25f + 0.25f * Mathf.Sin(pulse * 8f))
                : WheelPending;
            wheelImages[i].color = color;
        }
    }

    private static string FormatSeconds(float seconds)
    {
        return seconds.ToString("0.00") + " s";
    }

    // ---------- Construcción de la interfaz ----------

    private void BuildInterface()
    {
        circleSprite = CreateCircleSprite();

        // Objeto propio en la raíz de la escena, para que no lo oculte ni lo escale ningún otro Canvas.
        root = new GameObject("PantallaPitStop", typeof(RectTransform));
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root.AddComponent<GraphicRaycaster>();

        // ----- Panel del minijuego -----
        panel = new GameObject("Minijuego", typeof(RectTransform));
        panel.transform.SetParent(root.transform, false);
        Stretch((RectTransform)panel.transform);

        Image shade = CreateImage("Fondo", panel.transform, new Color(0f, 0f, 0f, 0.35f));
        Stretch(shade.rectTransform);

        Image box = CreateImage("Panel", panel.transform, new Color(0.05f, 0.05f, 0.07f, 0.92f));
        box.rectTransform.sizeDelta = new Vector2(920f, 600f);

        stripe = CreateImage("Franja", box.transform, Red);
        stripe.rectTransform.anchorMin = new Vector2(0f, 1f);
        stripe.rectTransform.anchorMax = new Vector2(1f, 1f);
        stripe.rectTransform.pivot = new Vector2(0.5f, 1f);
        stripe.rectTransform.sizeDelta = new Vector2(0f, 10f);

        TMP_Text title = CreateText("Titulo", box.transform, "PIT STOP", 56f, new Vector2(0f, 245f), new Vector2(800f, 80f));
        title.characterSpacing = 8f;

        BuildCarDiagram(box.transform);

        diamond = new GameObject("Botones", typeof(RectTransform)).GetComponent<RectTransform>();
        diamond.SetParent(box.transform, false);
        diamond.anchoredPosition = new Vector2(200f, 10f);
        buttonImages = new Image[ButtonCount];
        buttonTexts = new TMP_Text[ButtonCount];
        for (int i = 0; i < ButtonCount; i++)
        {
            BuildPromptButton(i);
        }

        finishGroup = new GameObject("Terminando", typeof(RectTransform));
        finishGroup.transform.SetParent(box.transform, false);
        ((RectTransform)finishGroup.transform).anchoredPosition = new Vector2(200f, 10f);
        finishText = CreateText("Texto", finishGroup.transform, "", 30f, new Vector2(0f, 50f), new Vector2(380f, 90f));
        Image barBack = CreateImage("Barra", finishGroup.transform, new Color(1f, 1f, 1f, 0.12f));
        barBack.rectTransform.sizeDelta = new Vector2(340f, 22f);
        barBack.rectTransform.anchoredPosition = new Vector2(0f, -20f);
        Image barFill = CreateImage("Relleno", barBack.transform, WheelDone);
        finishBar = barFill.rectTransform;
        finishBar.anchorMin = Vector2.zero;
        finishBar.anchorMax = new Vector2(0f, 1f);
        finishBar.offsetMin = Vector2.zero;
        finishBar.offsetMax = Vector2.zero;

        infoText = CreateText("Info", box.transform, "", 32f, new Vector2(-110f, -205f), new Vector2(620f, 90f));
        infoText.alignment = TextAlignmentOptions.Left;
        timerText = CreateText("Tiempo", box.transform, "", 56f, new Vector2(330f, -205f), new Vector2(220f, 100f));
        timerText.alignment = TextAlignmentOptions.Right;

        hintText = CreateText("Ayuda", box.transform,
            "Pulsa el botón que se ilumina   ·   Mando: A B X Y   ·   Teclado: W A S D o flechas", 20f,
            new Vector2(0f, -275f), new Vector2(880f, 30f));
        hintText.fontStyle = FontStyles.Normal;
        hintText.color = new Color(1f, 1f, 1f, 0.55f);

        BuildTyreChoice(root.transform);

        // ----- Resultado (franja arriba, mientras sales de boxes) -----
        Image banner = CreateImage("Resultado", root.transform, new Color(0.05f, 0.05f, 0.07f, 0.9f));
        resultBanner = banner.gameObject;
        RectTransform bannerRect = banner.rectTransform;
        bannerRect.anchorMin = new Vector2(0.5f, 1f);
        bannerRect.anchorMax = new Vector2(0.5f, 1f);
        bannerRect.pivot = new Vector2(0.5f, 1f);
        bannerRect.anchoredPosition = new Vector2(0f, -40f);
        bannerRect.sizeDelta = new Vector2(640f, 170f);
        Image bannerStripe = CreateImage("Franja", banner.transform, Red);
        bannerStripe.rectTransform.anchorMin = new Vector2(0f, 1f);
        bannerStripe.rectTransform.anchorMax = new Vector2(1f, 1f);
        bannerStripe.rectTransform.pivot = new Vector2(0.5f, 1f);
        bannerStripe.rectTransform.sizeDelta = new Vector2(0f, 8f);
        resultTimeText = CreateText("Tiempo", banner.transform, "", 46f, new Vector2(0f, 38f), new Vector2(600f, 60f));
        resultRatingText = CreateText("Nota", banner.transform, "", 34f, new Vector2(0f, -14f), new Vector2(600f, 46f));
        resultDetailText = CreateText("Detalle", banner.transform, "", 24f, new Vector2(0f, -56f), new Vector2(600f, 36f));
        resultDetailText.fontStyle = FontStyles.Normal;
    }

    private void BuildTyreChoice(Transform parent)
    {
        choicePanel = new GameObject("EleccionNeumaticos", typeof(RectTransform));
        choicePanel.transform.SetParent(parent, false);
        Stretch((RectTransform)choicePanel.transform);

        Image shade = CreateImage("Fondo", choicePanel.transform, new Color(0f, 0f, 0f, 0.35f));
        Stretch(shade.rectTransform);

        Image box = CreateImage("Panel", choicePanel.transform, new Color(0.05f, 0.05f, 0.07f, 0.92f));
        box.rectTransform.sizeDelta = new Vector2(920f, 580f);
        Image boxStripe = CreateImage("Franja", box.transform, Red);
        boxStripe.rectTransform.anchorMin = new Vector2(0f, 1f);
        boxStripe.rectTransform.anchorMax = new Vector2(1f, 1f);
        boxStripe.rectTransform.pivot = new Vector2(0.5f, 1f);
        boxStripe.rectTransform.sizeDelta = new Vector2(0f, 10f);

        TMP_Text title = CreateText("Titulo", box.transform, "ELIGE NEUMÁTICOS", 50f, new Vector2(0f, 235f), new Vector2(860f, 70f));
        title.characterSpacing = 6f;
        choiceReasonText = CreateText("Motivo", box.transform, "", 26f, new Vector2(0f, 185f), new Vector2(860f, 40f));
        choiceReasonText.fontStyle = FontStyles.Normal;
        choiceReasonText.color = new Color(0.75f, 0.85f, 1f);

        string[] padLetters = { PadLabels[ButtonWest], PadLabels[ButtonEast] };
        string[] keyLetters = { KeyLabels[ButtonWest], KeyLabels[ButtonEast] };
        Color[] padColors = { PadColors[ButtonWest], PadColors[ButtonEast] };
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? -215f : 215f;
            Image outline = CreateImage("Opcion" + (i + 1), box.transform, Color.white);
            outline.rectTransform.sizeDelta = new Vector2(392f, 312f);
            outline.rectTransform.anchoredPosition = new Vector2(x, -15f);
            outline.raycastTarget = true;
            choiceOutlines[i] = outline;

            Image card = CreateImage("Tarjeta", outline.transform, new Color(0.11f, 0.115f, 0.135f, 1f));
            card.rectTransform.sizeDelta = new Vector2(380f, 300f);
            choiceCards[i] = card;

            // Con ratón o pantalla táctil también se puede elegir.
            Button button = outline.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            int captured = i;
            button.onClick.AddListener(() =>
            {
                if (EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }

                onTyreChoice?.Invoke(captured);
            });

            Image tagBack = CreateImage("Recomendado", card.transform, new Color(1f, 0.78f, 0.15f, 0.95f));
            tagBack.rectTransform.sizeDelta = new Vector2(210f, 32f);
            tagBack.rectTransform.anchoredPosition = new Vector2(0f, 126f);
            TMP_Text tag = CreateText("Texto", tagBack.transform, "RECOMENDADO", 20f, Vector2.zero, new Vector2(210f, 32f));
            tag.color = new Color(0.08f, 0.08f, 0.1f);
            tag.characterSpacing = 3f;
            choiceTags[i] = tag;

            // Chip del neumático: aro del color del compuesto con la letra dentro (como en la tele).
            Image chip = CreateImage("Chip", card.transform, Color.white);
            chip.sprite = circleSprite;
            chip.rectTransform.sizeDelta = new Vector2(116f, 116f);
            chip.rectTransform.anchoredPosition = new Vector2(0f, 45f);
            choiceChips[i] = chip;
            Image chipInside = CreateImage("Dentro", chip.transform, new Color(0.08f, 0.08f, 0.09f));
            chipInside.sprite = circleSprite;
            chipInside.rectTransform.sizeDelta = new Vector2(88f, 88f);
            choiceLetters[i] = CreateText("Letra", chip.transform, "", 54f, new Vector2(0f, 2f), new Vector2(116f, 80f));

            choiceNames[i] = CreateText("Nombre", card.transform, "", 38f, new Vector2(0f, -45f), new Vector2(360f, 50f));
            choiceNames[i].characterSpacing = 4f;
            choiceDetails[i] = CreateText("Detalle", card.transform, "", 21f, new Vector2(0f, -100f), new Vector2(360f, 60f));
            choiceDetails[i].fontStyle = FontStyles.Normal;
            choiceDetails[i].color = new Color(1f, 1f, 1f, 0.85f);

            Image pad = CreateImage("Boton", box.transform, padColors[i]);
            pad.sprite = circleSprite;
            pad.rectTransform.sizeDelta = new Vector2(46f, 46f);
            pad.rectTransform.anchoredPosition = new Vector2(x - 62f, -200f);
            CreateText("Letra", pad.transform, padLetters[i], 26f, new Vector2(0f, 1f), new Vector2(46f, 40f));
            TMP_Text key = CreateText("Tecla", box.transform, "tecla " + keyLetters[i], 22f, new Vector2(x + 28f, -200f), new Vector2(140f, 40f));
            key.alignment = TextAlignmentOptions.Left;
            key.fontStyle = FontStyles.Normal;
            key.color = new Color(1f, 1f, 1f, 0.7f);
        }

        Image timerBack = CreateImage("Tiempo", box.transform, new Color(1f, 1f, 1f, 0.12f));
        timerBack.rectTransform.sizeDelta = new Vector2(640f, 8f);
        timerBack.rectTransform.anchoredPosition = new Vector2(0f, -237f);
        Image timerFill = CreateImage("Relleno", timerBack.transform, WheelCurrent);
        choiceTimerBar = timerFill.rectTransform;
        choiceTimerBar.anchorMin = Vector2.zero;
        choiceTimerBar.anchorMax = Vector2.one;
        choiceTimerBar.offsetMin = Vector2.zero;
        choiceTimerBar.offsetMax = Vector2.zero;

        TMP_Text hint = CreateText("Ayuda", box.transform,
            "A / Enter: el marcado   ·   Al acabar la barra se pone el marcado   ·   No cuenta en el tiempo de la parada",
            18f, new Vector2(0f, -262f), new Vector2(900f, 28f));
        hint.fontStyle = FontStyles.Normal;
        hint.color = new Color(1f, 1f, 1f, 0.5f);
    }

    private void BuildCarDiagram(Transform parent)
    {
        RectTransform car = new GameObject("Coche", typeof(RectTransform)).GetComponent<RectTransform>();
        car.SetParent(parent, false);
        car.anchoredPosition = new Vector2(-230f, 10f);

        Color body = new Color(0.62f, 0.64f, 0.7f);
        Image frontWing = CreateImage("AleronDelantero", car, body);
        frontWing.rectTransform.sizeDelta = new Vector2(170f, 18f);
        frontWing.rectTransform.anchoredPosition = new Vector2(0f, 140f);
        Image nose = CreateImage("Morro", car, body);
        nose.rectTransform.sizeDelta = new Vector2(34f, 90f);
        nose.rectTransform.anchoredPosition = new Vector2(0f, 95f);
        Image chassis = CreateImage("Chasis", car, body);
        chassis.rectTransform.sizeDelta = new Vector2(74f, 170f);
        chassis.rectTransform.anchoredPosition = new Vector2(0f, -15f);
        Image cockpit = CreateImage("Cabina", car, new Color(0.1f, 0.1f, 0.12f));
        cockpit.rectTransform.sizeDelta = new Vector2(34f, 50f);
        cockpit.rectTransform.anchoredPosition = new Vector2(0f, 15f);
        Image rearWing = CreateImage("AleronTrasero", car, Red);
        rearWing.rectTransform.sizeDelta = new Vector2(140f, 22f);
        rearWing.rectTransform.anchoredPosition = new Vector2(0f, -135f);

        wheelImages = new Image[WheelPositions.Length];
        for (int i = 0; i < WheelPositions.Length; i++)
        {
            Image wheel = CreateImage(PitStopManager.WheelNames[i], car, WheelPending);
            wheel.rectTransform.sizeDelta = new Vector2(46f, 74f);
            wheel.rectTransform.anchoredPosition = WheelPositions[i];
            wheelImages[i] = wheel;
        }

        TMP_Text front = CreateText("Delante", car, "DELANTE", 18f, new Vector2(0f, 172f), new Vector2(200f, 26f));
        front.color = new Color(1f, 1f, 1f, 0.5f);
    }

    private void BuildPromptButton(int index)
    {
        GameObject buttonObject = new GameObject(PadLabels[index], typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(diamond, false);
        Image image = buttonObject.GetComponent<Image>();
        image.sprite = circleSprite;
        image.rectTransform.sizeDelta = new Vector2(118f, 118f);
        image.rectTransform.anchoredPosition = ButtonOffsets[index];

        // Con ratón o pantalla táctil también se puede pulsar.
        Button button = buttonObject.GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        int captured = index;
        button.onClick.AddListener(() =>
        {
            // Si el botón se queda seleccionado, la A del mando lo volvería a pulsar.
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            onButton?.Invoke(captured);
        });

        TMP_Text letter = CreateText("Letra", buttonObject.transform, PadLabels[index], 58f, new Vector2(0f, 8f), new Vector2(118f, 70f));
        TMP_Text key = CreateText("Tecla", letter.transform, "tecla " + KeyLabels[index], 17f, new Vector2(0f, -45f), new Vector2(118f, 24f));
        key.fontStyle = FontStyles.Normal;
        buttonImages[index] = image;
        buttonTexts[index] = letter;
    }

    private static Sprite CreateCircleSprite()
    {
        const int size = 128;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        float radius = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = new Vector2(x + 0.5f - radius, y + 0.5f - radius).magnitude;
                float alpha = Mathf.Clamp01(radius - distance);
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private static Image CreateImage(string name, Transform parent, Color color)
    {
        GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = name == "Fondo";
        return image;
    }

    private static TMP_Text CreateText(string name, Transform parent, string content, float size, Vector2 position, Vector2 boxSize)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform));
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
        {
            text.font = TMP_Settings.defaultFontAsset;
        }

        text.text = content;
        text.fontSize = size;
        text.fontStyle = FontStyles.Bold;
        text.color = Color.white;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        text.rectTransform.anchoredPosition = position;
        text.rectTransform.sizeDelta = boxSize;
        return text;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
