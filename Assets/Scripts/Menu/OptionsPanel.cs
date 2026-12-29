using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Menú de opciones (se usa en el menú principal y en el de pausa). Se monta desde código.
// Pestañas: CONDUCCIÓN (ayudas), GRÁFICOS, SONIDO y CONTROLES.
// Mando / teclado: ↑↓ elegir, ←→ cambiar, LB/RB (Q/E) pestaña, B / Esc volver. Con el ratón también.
// Los cambios se aplican al momento (GameSettingsApplier) y se guardan al salir.
public sealed class OptionsPanel : MonoBehaviour
{
    public static bool AnyOpen { get; private set; }
    public static int LastClosedFrame { get; private set; } = -1;

    private sealed class Row
    {
        public string Label;
        public string Description;
        public Func<string> Value;
        public Action<int> Change;
        public Func<float> Slider;          // 0..1, si es una barra
        public Action<float> SetSlider;
        public Func<bool> Interactable;
        public bool Info;                   // fila de solo lectura (controles)
        public string Keyboard;
        public string Gamepad;

        public RectTransform Rect;
        public Image Background;
        public Image Marker;
        public TMP_Text LabelText;
        public TMP_Text ValueText;
        public TMP_Text LeftArrow;
        public TMP_Text RightArrow;
        public Image BarFill;
        public RectTransform BarRect;
    }

    private const float RowSpacing = 70f;
    private const float ValueCenterX = 330f;
    private const float BarWidth = 360f;

    private readonly List<List<Row>> tabs = new List<List<Row>>();
    private readonly List<string> tabNames = new List<string>();
    private readonly List<Image> tabImages = new List<Image>();
    private readonly List<TMP_Text> tabTexts = new List<TMP_Text>();
    private readonly List<RectTransform> tabPages = new List<RectTransform>();
    private RectTransform panel;
    private TMP_Text descriptionText;
    private int currentTab;
    private int currentRow;
    private Action onClosed;
    private float openedTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        AnyOpen = false;
        LastClosedFrame = -1;
    }

    public static OptionsPanel Create(Transform parent)
    {
        RectTransform root = MenuUi.CreateRect("Opciones", parent);
        MenuUi.Stretch(root);
        OptionsPanel options = root.gameObject.AddComponent<OptionsPanel>();
        options.Build();
        root.gameObject.SetActive(false);
        return options;
    }

    public bool IsOpen => gameObject.activeSelf;

    public void Open(Action closed)
    {
        onClosed = closed;
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        AnyOpen = true;
        openedTime = Time.unscaledTime;
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }

        ShowTab(currentTab);
    }

    public void Close()
    {
        if (!gameObject.activeSelf)
        {
            return;
        }

        PlayerPrefs.Save();
        gameObject.SetActive(false);
        AnyOpen = false;
        LastClosedFrame = Time.frameCount;
        onClosed?.Invoke();
    }

    private void OnDisable()
    {
        if (AnyOpen && !gameObject.activeSelf)
        {
            AnyOpen = false;
        }
    }

    private void Update()
    {
        // El mismo botón que ha abierto el panel no lo cierra en el mismo frame.
        if (Time.unscaledTime - openedTime < 0.05f)
        {
            return;
        }

        if (MenuInput.Back())
        {
            Close();
            return;
        }

        int tab = MenuInput.Tab();
        if (tab != 0)
        {
            ShowTab((currentTab + tab + tabs.Count) % tabs.Count);
        }

        List<Row> rows = tabs[currentTab];
        Vector2Int direction = MenuInput.Direction();
        if (direction.y != 0 && rows.Count > 0)
        {
            SelectRow((currentRow - direction.y + rows.Count) % rows.Count);
        }
        else if (direction.x != 0 && rows.Count > 0)
        {
            ChangeRow(rows[currentRow], direction.x);
        }
        else if (MenuInput.Submit() && rows.Count > 0 && rows[currentRow].Slider == null)
        {
            ChangeRow(rows[currentRow], 1);
        }
    }

    private void ChangeRow(Row row, int direction)
    {
        if (row.Info || row.Change == null || (row.Interactable != null && !row.Interactable()))
        {
            return;
        }

        row.Change(direction);
        RefreshAll();
    }

    // ---------- Contenido ----------
    private void DefineRows()
    {
        List<Row> driving = AddTab("CONDUCCIÓN");
        driving.Add(Choice("Preset de ayudas",
            "Cambia todas las ayudas de golpe. Novato: todo ayudado. Estándar: el coche tal cual. Experto: sin ninguna ayuda.",
            new[] { "Novato", "Estándar", "Experto", "Personalizado" },
            () => GameSettings.CurrentDrivingPreset(),
            v => GameSettings.SetDrivingPreset(v), 3));
        driving.Add(Choice("Trazada ideal",
            "Línea pintada en la pista. Verde: puedes ir así. Amarillo: levanta. Rojo: frena ya. 'Solo curvas' esconde lo verde.",
            new[] { "No", "Solo curvas", "Completa" }, () => GameSettings.RacingLine, v => GameSettings.RacingLine = v));
        driving.Add(Choice("Frenada asistida",
            "Si llegas demasiado rápido a una curva, el coche frena por ti. Ligera: solo un poco. Completa: lo que haga falta.",
            new[] { "No", "Ligera", "Completa" }, () => GameSettings.BrakeAssist, v => GameSettings.BrakeAssist = v));
        driving.Add(Choice("ABS",
            "Evita que las ruedas se bloqueen al frenar fuerte: frenas sin pasarte de largo, aunque algo menos que al límite.",
            new[] { "No", "Sí" }, () => GameSettings.Abs, v => GameSettings.Abs = v));
        driving.Add(Choice("Control de tracción",
            "Quita potencia si las ruedas traseras patinan al acelerar. Alto: más seguro saliendo de las curvas. No: cuidado con el pie.",
            new[] { "No", "Normal", "Alto" }, () => GameSettings.TractionControl, v => GameSettings.TractionControl = v));
        driving.Add(Choice("Control de estabilidad",
            "Corrige el coche si empieza a hacer un trompo. Alto: casi imposible girar de más.",
            new[] { "No", "Bajo", "Alto" }, () => GameSettings.Stability, v => GameSettings.Stability = v));
        driving.Add(Choice("Sensibilidad de dirección",
            "Cuánto gira el coche con poco stick (mando). Suave: más precisión en recta. Rápida: responde antes.",
            new[] { "Suave", "Normal", "Rápida" }, () => GameSettings.SteeringSensitivity, v => GameSettings.SteeringSensitivity = v));
        driving.Add(Choice("Vibración del mando",
            "Vibración con los golpes, los pianos, la hierba y al patinar las ruedas.",
            new[] { "No", "Suave", "Normal", "Fuerte" }, () => GameSettings.Vibration, v => GameSettings.Vibration = v));

        List<Row> graphics = AddTab("GRÁFICOS");
        graphics.Add(SliderRow("Brillo",
            "Más claro o más oscuro. 50 % = como está hecho el juego.",
            () => (GameSettings.Brightness + 1f) * 0.5f,
            v => GameSettings.Brightness = Mathf.Round((v * 2f - 1f) * 20f) / 20f));
        graphics.Add(Choice("Calidad gráfica",
            "Bajo: más FPS en ordenadores lentos. Medio: equilibrado. Alto: bordes suaves, sombras hasta más lejos y más hierba.",
            QualityNames(), () => QualitySettings.GetQualityLevel(), v => GameSettings.Quality = v));
        graphics.Add(Choice("Pantalla",
            "Pantalla completa o en ventana (en el editor de Unity no cambia nada).",
            new[] { "Ventana", "Completa" }, () => GameSettings.Fullscreen, v => GameSettings.Fullscreen = v));
        graphics.Add(Choice("VSync",
            "Sincroniza con el monitor: quita los 'cortes' de la imagen. Con VSync no se usa el límite de FPS.",
            new[] { "No", "Sí" }, () => GameSettings.VSync, v => GameSettings.VSync = v));
        Row fps = Choice("Límite de FPS",
            "Máximo de imágenes por segundo (solo sin VSync).",
            new[] { "30", "60", "120", "144", "Sin límite" }, () => GameSettings.FpsLimit, v => GameSettings.FpsLimit = v);
        fps.Interactable = () => GameSettings.VSync == 0;
        graphics.Add(fps);
        graphics.Add(Choice("Mostrar FPS",
            "Contador de imágenes por segundo en la esquina.",
            new[] { "No", "Sí" }, () => GameSettings.ShowFps, v => GameSettings.ShowFps = v));
        graphics.Add(Choice("Velocidad en",
            "Unidades del velocímetro.",
            new[] { "km/h", "mph" }, () => GameSettings.SpeedUnits, v => GameSettings.SpeedUnits = v));

        List<Row> sound = AddTab("SONIDO");
        sound.Add(SliderRow("Volumen general", "Volumen de todo el juego.",
            () => GameSettings.MasterVolume, v => GameSettings.MasterVolume = Mathf.Round(v * 20f) / 20f));
        sound.Add(SliderRow("Música", "Volumen de la música (menús y carrera).",
            () => GameSettings.MusicVolume, v => GameSettings.MusicVolume = Mathf.Round(v * 20f) / 20f));
        sound.Add(SliderRow("Efectos", "Motor, derrapes, golpes y avisos.",
            () => GameSettings.EffectsVolume, v => GameSettings.EffectsVolume = Mathf.Round(v * 20f) / 20f));
        sound.Add(new Row
        {
            Label = "Restablecer todas las opciones",
            Description = "Vuelve a dejar todas las opciones (ayudas, gráficos y sonido) como al principio.",
            Value = () => "Pulsa A / Enter",
            Change = _ => GameSettings.ResetAll()
        });

        List<Row> controls = AddTab("CONTROLES");
        controls.Add(Info("Acelerar", "W  /  ↑", "RT"));
        controls.Add(Info("Frenar", "Espacio  ·  S / ↓", "LT"));
        controls.Add(Info("Marcha atrás (parado)", "S  /  ↓", "LT"));
        controls.Add(Info("Girar", "A D  /  ← →", "Stick izquierdo"));
        controls.Add(Info("Freno de mano", "Shift izq.", "A"));
        controls.Add(Info("Volver a la pista", "R", "Select"));
        controls.Add(Info("Neumático para la parada", "T", "Cruceta ↑"));
        controls.Add(Info("Pausa", "Esc", "Start"));
    }

    private static string[] QualityNames()
    {
        string[] names = QualitySettings.names;
        string[] labels = new string[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            labels[i] = names[i] == "Mobile" ? "Bajo" : names[i] == "PC" ? "Alto" : names[i];
        }

        return labels;
    }

    private List<Row> AddTab(string name)
    {
        List<Row> rows = new List<Row>();
        tabs.Add(rows);
        tabNames.Add(name);
        return rows;
    }

    private static Row Choice(string label, string description, string[] options, Func<int> get, Action<int> set, int cycleCount = -1)
    {
        int count = cycleCount > 0 ? cycleCount : options.Length;
        return new Row
        {
            Label = label,
            Description = description,
            Value = () => options[Mathf.Clamp(get(), 0, options.Length - 1)],
            Change = direction =>
            {
                int current = Mathf.Clamp(get(), 0, options.Length - 1);
                if (current >= count)
                {
                    current = direction > 0 ? -1 : count;
                }

                set((current + direction + count) % count);
            }
        };
    }

    private static Row SliderRow(string label, string description, Func<float> get, Action<float> set)
    {
        return new Row
        {
            Label = label,
            Description = description,
            Slider = get,
            SetSlider = set,
            Value = () => $"{Mathf.RoundToInt(get() * 100f)} %",
            Change = direction => set(Mathf.Clamp01(get() + direction * 0.05f))
        };
    }

    private static Row Info(string action, string keyboard, string gamepad)
    {
        return new Row
        {
            Label = action,
            Description = "Blanco: teclado.  <color=#FFD21A>Amarillo: mando.</color>  En boxes y en los menús también funciona el ratón.",
            Keyboard = keyboard,
            Gamepad = gamepad,
            Info = true
        };
    }

    // ---------- Interfaz ----------
    private void Build()
    {
        DefineRows();

        Image shade = MenuUi.CreateImage("Fondo", transform, new Color(0f, 0f, 0f, 0.72f), null, true);
        MenuUi.Stretch(shade.rectTransform);

        Image panelImage = MenuUi.CreateImage("Panel", transform, MenuUi.Panel);
        panel = panelImage.rectTransform;
        panel.sizeDelta = new Vector2(1500f, 900f);

        Image stripe = MenuUi.CreateImage("Franja", panel, MenuUi.Red);
        MenuUi.Place(stripe.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(1500f, 8f), new Vector2(0.5f, 1f));

        TMP_Text title = MenuUi.CreateText("Titulo", panel, "<i>OPCIONES</i>", 58f, TextAlignmentOptions.Left);
        MenuUi.Place(title.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-370f, 395f), new Vector2(700f, 70f));

        // Pestañas
        float tabWidth = 300f;
        float firstX = -(tabNames.Count - 1) * (tabWidth + 12f) * 0.5f;
        for (int i = 0; i < tabNames.Count; i++)
        {
            int tabIndex = i;
            Image tab = MenuUi.CreateImage("Pestaña " + tabNames[i], panel, MenuUi.Button, MenuUi.Slant, true);
            MenuUi.Place(tab.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(firstX + i * (tabWidth + 12f), 320f), new Vector2(tabWidth, 60f));
            TMP_Text text = MenuUi.CreateText("Texto", tab.transform, tabNames[i], 28f);
            MenuUi.Stretch(text.rectTransform);
            MenuPointerTarget pointer = tab.gameObject.AddComponent<MenuPointerTarget>();
            pointer.Clicked = _ => ShowTab(tabIndex);
            tabImages.Add(tab);
            tabTexts.Add(text);
        }

        TMP_Text leftHint = MenuUi.CreateText("LB", panel, "<size=70%>LB · Q</size>", 30f);
        MenuUi.Place(leftHint.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(firstX - tabWidth * 0.5f - 60f, 320f), new Vector2(100f, 50f));
        leftHint.color = MenuUi.Dim;
        TMP_Text rightHint = MenuUi.CreateText("RB", panel, "<size=70%>RB · E</size>", 30f);
        MenuUi.Place(rightHint.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-firstX + tabWidth * 0.5f + 60f, 320f), new Vector2(100f, 50f));
        rightHint.color = MenuUi.Dim;

        for (int t = 0; t < tabs.Count; t++)
        {
            RectTransform page = MenuUi.CreateRect("Pagina " + tabNames[t], panel);
            MenuUi.Stretch(page);
            tabPages.Add(page);
            for (int r = 0; r < tabs[t].Count; r++)
            {
                BuildRow(tabs[t][r], page, 240f - r * RowSpacing, r);
            }
        }

        Image descriptionBox = MenuUi.CreateImage("Descripcion", panel, new Color(0f, 0f, 0f, 0.45f));
        MenuUi.Place(descriptionBox.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -330f), new Vector2(1320f, 80f));
        descriptionText = MenuUi.CreateText("Texto", descriptionBox.transform, "", 26f, TextAlignmentOptions.Left, FontStyles.Normal);
        MenuUi.Stretch(descriptionText.rectTransform, 18f);
        descriptionText.textWrappingMode = TextWrappingModes.Normal;
        descriptionText.color = new Color(1f, 1f, 1f, 0.85f);

        TMP_Text hints = MenuUi.CreateText("Ayuda", panel,
            "↑↓ elegir     ←→ cambiar     LB/RB · Q/E pestaña     B · Esc volver", 24f, TextAlignmentOptions.Left, FontStyles.Normal);
        MenuUi.Place(hints.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-200f, -405f), new Vector2(1000f, 40f));
        hints.color = MenuUi.Dim;

        Image back = MenuUi.CreateImage("Volver", panel, MenuUi.Red, MenuUi.Slant, true);
        MenuUi.Place(back.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(560f, -405f), new Vector2(260f, 56f));
        TMP_Text backText = MenuUi.CreateText("Texto", back.transform, "VOLVER", 28f);
        MenuUi.Stretch(backText.rectTransform);
        back.gameObject.AddComponent<MenuPointerTarget>().Clicked = _ => Close();

        RefreshAll();
    }

    private void BuildRow(Row row, RectTransform page, float y, int index)
    {
        Image background = MenuUi.CreateImage("Fila " + row.Label, page, MenuUi.Button, MenuUi.Slant, true);
        row.Background = background;
        row.Rect = background.rectTransform;
        MenuUi.Place(row.Rect, new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(1320f, 60f));

        row.Marker = MenuUi.CreateImage("Marca", row.Rect, MenuUi.Yellow);
        MenuUi.Place(row.Marker.rectTransform, new Vector2(0f, 0.5f), new Vector2(26f, 0f), new Vector2(8f, 40f));

        row.LabelText = MenuUi.CreateText("Nombre", row.Rect, row.Label, 30f, TextAlignmentOptions.Left);
        MenuUi.Place(row.LabelText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-330f, 0f), new Vector2(560f, 56f));

        if (row.Slider != null)
        {
            Image bar = MenuUi.CreateImage("Barra", row.Rect, new Color(1f, 1f, 1f, 0.15f), MenuUi.White);
            row.BarRect = bar.rectTransform;
            MenuUi.Place(row.BarRect, new Vector2(0.5f, 0.5f), new Vector2(ValueCenterX - 60f, 0f), new Vector2(BarWidth, 14f));
            row.BarFill = MenuUi.CreateImage("Relleno", row.BarRect, MenuUi.Red, MenuUi.White);
            RectTransform fill = row.BarFill.rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0.5f, 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
            row.ValueText = MenuUi.CreateText("Valor", row.Rect, "", 28f, TextAlignmentOptions.Right);
            MenuUi.Place(row.ValueText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(ValueCenterX + 215f, 0f), new Vector2(120f, 56f));
        }
        else if (row.Info)
        {
            row.ValueText = MenuUi.CreateText("Teclado", row.Rect, row.Keyboard, 30f, TextAlignmentOptions.Center);
            MenuUi.Place(row.ValueText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(ValueCenterX - 130f, 0f), new Vector2(300f, 56f));
            TMP_Text pad = MenuUi.CreateText("Mando", row.Rect, row.Gamepad, 30f, TextAlignmentOptions.Center);
            MenuUi.Place(pad.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(ValueCenterX + 200f, 0f), new Vector2(300f, 56f));
            pad.color = MenuUi.Yellow;
        }
        else
        {
            row.ValueText = MenuUi.CreateText("Valor", row.Rect, "", 30f, TextAlignmentOptions.Center);
            MenuUi.Place(row.ValueText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(ValueCenterX, 0f), new Vector2(row.Info ? 600f : 380f, 56f));
            if (!row.Info && row.Change != null && row.Label != "Restablecer todas las opciones")
            {
                row.LeftArrow = MenuUi.CreateText("Izq", row.Rect, "◄", 26f);
                MenuUi.Place(row.LeftArrow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(ValueCenterX - 240f, 0f), new Vector2(50f, 56f));
                row.RightArrow = MenuUi.CreateText("Der", row.Rect, "►", 26f);
                MenuUi.Place(row.RightArrow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(ValueCenterX + 240f, 0f), new Vector2(50f, 56f));
            }
        }

        MenuPointerTarget pointer = background.gameObject.AddComponent<MenuPointerTarget>();
        pointer.Entered = () => SelectRow(index);
        pointer.Clicked = eventData => OnRowPointer(row, eventData, false);
        pointer.Dragged = eventData => OnRowPointer(row, eventData, true);
    }

    private void OnRowPointer(Row row, PointerEventData eventData, bool dragging)
    {
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(row.Rect, eventData.position, eventData.pressEventCamera, out Vector2 local))
        {
            return;
        }

        if (row.Slider != null)
        {
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(row.BarRect, eventData.position, eventData.pressEventCamera, out Vector2 barLocal))
            {
                float value = Mathf.Clamp01((barLocal.x + BarWidth * 0.5f) / BarWidth);
                if (dragging || local.x > ValueCenterX - 60f - BarWidth * 0.5f - 30f)
                {
                    row.SetSlider(value);
                    RefreshAll();
                }
            }

            return;
        }

        if (!dragging)
        {
            ChangeRow(row, local.x < ValueCenterX && row.LeftArrow != null ? -1 : 1);
        }
    }

    private void ShowTab(int tab)
    {
        currentTab = Mathf.Clamp(tab, 0, tabs.Count - 1);
        for (int i = 0; i < tabPages.Count; i++)
        {
            tabPages[i].gameObject.SetActive(i == currentTab);
            tabImages[i].color = i == currentTab ? MenuUi.Red : MenuUi.Button;
            tabTexts[i].color = i == currentTab ? Color.white : MenuUi.Dim;
        }

        SelectRow(0);
    }

    private void SelectRow(int row)
    {
        List<Row> rows = tabs[currentTab];
        currentRow = rows.Count == 0 ? 0 : Mathf.Clamp(row, 0, rows.Count - 1);
        RefreshAll();
    }

    private void RefreshAll()
    {
        List<Row> rows = tabs[currentTab];
        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            bool selected = i == currentRow;
            bool interactable = row.Interactable == null || row.Interactable();
            row.Background.color = selected ? new Color(0.55f, 0.05f, 0.08f, 0.95f) : MenuUi.Button;
            row.Marker.enabled = selected;
            row.LabelText.color = interactable ? Color.white : MenuUi.Dim;
            if (!row.Info)
            {
                row.ValueText.text = row.Value != null ? row.Value() : "";
            }

            row.ValueText.color = interactable ? Color.white : new Color(1f, 1f, 1f, 0.35f);
            if (row.LeftArrow != null)
            {
                row.LeftArrow.color = selected && interactable ? MenuUi.Yellow : new Color(1f, 1f, 1f, 0.3f);
                row.RightArrow.color = row.LeftArrow.color;
            }

            if (row.BarFill != null)
            {
                row.BarFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(row.Slider()), 1f);
                row.BarFill.color = selected ? MenuUi.Yellow : MenuUi.Red;
            }
        }

        if (descriptionText != null && rows.Count > 0)
        {
            Row current = rows[currentRow];
            bool interactable = current.Interactable == null || current.Interactable();
            descriptionText.text = interactable ? current.Description : current.Description + "  <color=#FFD21A>(desactivado con VSync)</color>";
        }
    }
}
