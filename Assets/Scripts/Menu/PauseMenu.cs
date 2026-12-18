using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Menú de pausa de la carrera. Se abre con Start (mando) o Escape (teclado).
// Crea su propia interfaz al empezar, así que no hace falta montarlo en la escena: RaceHudController lo añade solo.
[DisallowMultipleComponent]
public sealed class PauseMenu : MonoBehaviour
{
    [SerializeField] private string mainMenuSceneName = "MainMenu";
    [SerializeField] private Color buttonColor = new Color(0.12f, 0.13f, 0.16f, 0.95f);
    [SerializeField] private Color selectedColor = new Color(0.86f, 0.1f, 0.12f, 1f);

    public static bool IsPaused { get; private set; }

    private GameObject root;
    private Button continueButton;
    private Button optionsButton;
    private GameObject pausePanel;
    private OptionsPanel options;
    private float timeScaleBeforePause = 1f;

    // Por si Unity no recarga el código al darle a Play: la pausa nunca empieza activada.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsPaused = false;
    }

    private void Awake()
    {
        BuildInterface();
        root.SetActive(false);
    }

    private void OnDestroy()
    {
        if (root != null)
        {
            Destroy(root);
        }

        // Si se cambia de escena con el juego en pausa, el tiempo y el sonido no se pueden quedar parados.
        if (IsPaused)
        {
            Time.timeScale = timeScaleBeforePause;
            AudioListener.pause = false;
            IsPaused = false;
        }
    }

    private void Update()
    {
        // Con Opciones abiertas, B / Esc cierran las opciones (no la pausa).
        if (OptionsPanel.AnyOpen || OptionsPanel.LastClosedFrame == Time.frameCount)
        {
            return;
        }

        Gamepad pad = Gamepad.current;
        bool togglePressed = (pad != null && pad.startButton.wasPressedThisFrame)
            || (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame);
        bool backPressed = pad != null && pad.buttonEast.wasPressedThisFrame;

        if (togglePressed)
        {
            SetPaused(!IsPaused);
        }
        else if (IsPaused && backPressed)
        {
            SetPaused(false);
        }

        // Con el mando siempre tiene que haber un botón marcado (si se pincha fuera con el ratón se pierde).
        if (IsPaused && EventSystem.current != null && pad != null)
        {
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null || !selected.activeInHierarchy)
            {
                EventSystem.current.SetSelectedGameObject(continueButton.gameObject);
            }
        }
    }

    public void SetPaused(bool paused)
    {
        if (paused == IsPaused)
        {
            return;
        }

        IsPaused = paused;
        if (paused)
        {
            timeScaleBeforePause = Time.timeScale > 0f ? Time.timeScale : 1f;
            Time.timeScale = 0f;
        }
        else
        {
            Time.timeScale = timeScaleBeforePause;
        }

        AudioListener.pause = paused;
        root.SetActive(paused);
        if (!paused && options != null)
        {
            options.Close();
        }

        pausePanel.SetActive(true);

        EventSystem eventSystem = EnsureEventSystem();
        eventSystem.SetSelectedGameObject(paused ? continueButton.gameObject : null);
    }

    private void OpenOptions()
    {
        pausePanel.SetActive(false);
        options.Open(() =>
        {
            pausePanel.SetActive(true);
            EnsureEventSystem().SetSelectedGameObject(optionsButton.gameObject);
        });
    }

    private void RestartRace()
    {
        LoadScene(SceneManager.GetActiveScene().name);
    }

    private void GoToMainMenu()
    {
        LoadScene(mainMenuSceneName);
    }

    private void LoadScene(string sceneName)
    {
        if (string.IsNullOrWhiteSpace(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"PauseMenu: la escena '{sceneName}' no está en Build Settings.", this);
            return;
        }

        SetPaused(false);
        SceneManager.LoadScene(sceneName);
    }

    private static EventSystem EnsureEventSystem()
    {
        if (EventSystem.current != null)
        {
            return EventSystem.current;
        }

        EventSystem existing = FindAnyObjectByType<EventSystem>();
        if (existing != null)
        {
            return existing;
        }

        GameObject eventSystemObject = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        return eventSystemObject.GetComponent<EventSystem>();
    }

    private void BuildInterface()
    {
        // Objeto propio en la raíz de la escena: si colgara del HUD, se ocultaría con él durante el semáforo.
        root = new GameObject("MenuPausa", typeof(RectTransform));
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root.AddComponent<GraphicRaycaster>();

        // Fondo oscuro que tapa la carrera.
        Image shade = CreateImage("Fondo", root.transform, new Color(0f, 0f, 0f, 0.7f));
        Stretch(shade.rectTransform);

        Image panel = CreateImage("Panel", root.transform, new Color(0.05f, 0.05f, 0.07f, 0.92f));
        panel.rectTransform.sizeDelta = new Vector2(620f, 670f);
        pausePanel = panel.gameObject;

        Image stripe = CreateImage("Franja", panel.transform, selectedColor);
        stripe.rectTransform.anchorMin = new Vector2(0f, 1f);
        stripe.rectTransform.anchorMax = new Vector2(1f, 1f);
        stripe.rectTransform.pivot = new Vector2(0.5f, 1f);
        stripe.rectTransform.sizeDelta = new Vector2(0f, 10f);

        TMP_Text title = CreateText("Titulo", panel.transform, "PAUSA", 84f);
        title.rectTransform.anchoredPosition = new Vector2(0f, 240f);
        title.rectTransform.sizeDelta = new Vector2(560f, 110f);

        continueButton = CreateButton("Continuar", panel.transform, new Vector2(0f, 115f), () => SetPaused(false));
        Button restartButton = CreateButton("Reiniciar carrera", panel.transform, new Vector2(0f, 5f), RestartRace);
        optionsButton = CreateButton("Opciones", panel.transform, new Vector2(0f, -105f), OpenOptions);
        Button menuButton = CreateButton("Menú principal", panel.transform, new Vector2(0f, -215f), GoToMainMenu);
        LinkVertically(continueButton, restartButton, optionsButton, menuButton);

        // Opciones (brillo, ayudas, sonido...) sin salir de la carrera.
        options = OptionsPanel.Create(root.transform);

        TMP_Text hint = CreateText("Ayuda", panel.transform, "Start / Esc: continuar     A: elegir     B: volver", 24f);
        hint.fontStyle = FontStyles.Normal;
        hint.color = new Color(1f, 1f, 1f, 0.6f);
        hint.rectTransform.anchoredPosition = new Vector2(0f, -300f);
        hint.rectTransform.sizeDelta = new Vector2(580f, 40f);
    }

    private Button CreateButton(string label, Transform parent, Vector2 position, UnityEngine.Events.UnityAction onClick)
    {
        Image background = CreateImage(label, parent, Color.white);
        background.raycastTarget = true;
        background.rectTransform.anchoredPosition = position;
        background.rectTransform.sizeDelta = new Vector2(460f, 90f);

        Button button = background.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        ColorBlock colors = button.colors;
        colors.normalColor = buttonColor;
        colors.highlightedColor = selectedColor;
        colors.selectedColor = selectedColor;
        colors.pressedColor = selectedColor * 0.7f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(onClick);

        TMP_Text text = CreateText("Texto", background.transform, label, 40f);
        Stretch(text.rectTransform);
        return button;
    }

    private static void LinkVertically(params Button[] buttons)
    {
        for (int i = 0; i < buttons.Length; i++)
        {
            Navigation navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = buttons[(i - 1 + buttons.Length) % buttons.Length],
                selectOnDown = buttons[(i + 1) % buttons.Length]
            };
            buttons[i].navigation = navigation;
        }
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

    private static TMP_Text CreateText(string name, Transform parent, string content, float size)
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
