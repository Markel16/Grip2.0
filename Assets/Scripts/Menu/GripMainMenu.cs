using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Menú principal con estilo de carreras, montado desde código (arte provisional generado aquí).
//  - Inicio: CARRERA / OPCIONES / SALIR.
//  - Carrera: elegir circuito (con su trazado dibujado), vueltas, clima y dificultad de los rivales, y empezar.
//  - Opciones: OptionsPanel (ayudas a la conducción, gráficos, sonido, controles).
// Lo crea MainMenuController (casilla "Use New Menu"); el menú antiguo de la escena se queda oculto.
public sealed class GripMainMenu : MonoBehaviour
{
    private enum MenuScreen { Home, TrackSelect, Options, Loading }

    private sealed class Item
    {
        public Image Background;
        public TMP_Text Label;
        public TMP_Text Value;
        public TMP_Text Number;
        public RectTransform Rect;
        public Vector2 BasePosition;
        public System.Action Activate;
        public System.Action<int> Change;
        public bool Primary;
    }

    internal static readonly string[] WeatherNames = { "Seco", "Lluvia", "Cambiante", "Al azar" };
    private static readonly string[] WeatherDescriptions =
    {
        "Pista seca toda la carrera. Neumáticos de seco.",
        "Llueve desde la salida: pista mojada, charcos y neumáticos de lluvia.",
        "Empieza seco y llueve durante la carrera. ¿Cuándo entras a boxes?",
        "Puede pasar cualquier cosa."
    };
    internal static readonly string[] DifficultyNames = { "Fácil", "Normal", "Difícil", "Experto" };
    internal static readonly string[] GridStartNames = { "Pole", "Mitad", "Último", "Al azar" };

    // Lo activa la pantalla de resultados ("Otro circuito"): el menú se abre directamente en la selección de circuito.
    public static bool OpenTrackSelectOnStart;

    private GameObject root;
    private RectTransform background;
    private RectTransform homePage;
    private RectTransform trackPage;
    private RectTransform loadingPage;
    private OptionsPanel options;
    private readonly List<Item> homeItems = new List<Item>();
    private readonly List<Item> trackItems = new List<Item>();
    private int homeIndex;
    private int trackIndex;
    private MenuScreen screen;

    private readonly List<RectTransform> streaks = new List<RectTransform>();
    private readonly List<float> streakSpeeds = new List<float>();
    private RawImage checkerTop;
    private RawImage checkerBottom;

    private TrackShapeGraphic[] homeTrack;
    private TMP_Text homeTrackName;
    private RectTransform homeCarDot;
    private TrackShapeGraphic[] selectTrack;
    private RectTransform selectCarDot;
    private TMP_Text selectTrackName;
    private TMP_Text selectTrackInfo;
    private TMP_Text selectDescription;
    private readonly List<Image> pageDots = new List<Image>();
    private float carProgress;

    private int SelectedTrack
    {
        get => Mathf.Clamp(GameSettings.LastTrack, 0, TrackCatalog.All.Length - 1);
        set => GameSettings.LastTrack = (value + TrackCatalog.All.Length) % TrackCatalog.All.Length;
    }

    private void Awake()
    {
        MenuUi.EnsureEventSystem();
        root = MenuUi.CreateCanvas("MenuPrincipal", 10);
        BuildBackground();
        BuildHome();
        BuildTrackSelect();
        BuildLoading();
        options = OptionsPanel.Create(root.transform);
        ShowScreen(OpenTrackSelectOnStart ? MenuScreen.TrackSelect : MenuScreen.Home);
        OpenTrackSelectOnStart = false;
    }

    private void OnDestroy()
    {
        if (root != null)
        {
            Destroy(root);
        }
    }

    // ---------- Bucle ----------
    private void Update()
    {
        AnimateBackground();
        AnimateTrackCars();

        if (screen == MenuScreen.Options)
        {
            if (!options.IsOpen)
            {
                ShowScreen(MenuScreen.Home);
            }

            return;
        }

        if (screen == MenuScreen.Loading || OptionsPanel.LastClosedFrame == Time.frameCount)
        {
            return;
        }

        List<Item> items = screen == MenuScreen.Home ? homeItems : trackItems;
        int index = screen == MenuScreen.Home ? homeIndex : trackIndex;
        Vector2Int direction = MenuInput.Direction();
        if (direction.y != 0)
        {
            SetIndex((index - direction.y + items.Count) % items.Count);
        }
        else if (direction.x != 0 && items[index].Change != null)
        {
            items[index].Change(direction.x);
            RefreshTrackPage();
        }

        if (screen == MenuScreen.TrackSelect)
        {
            int tab = MenuInput.Tab();
            if (tab != 0)
            {
                ChangeTrack(tab);
            }
        }

        if (MenuInput.Submit())
        {
            items[index].Activate?.Invoke();
            if (screen == MenuScreen.TrackSelect)
            {
                RefreshTrackPage();
            }
        }
        else if (MenuInput.Back() && screen == MenuScreen.TrackSelect)
        {
            ShowScreen(MenuScreen.Home);
        }
    }

    private void ShowScreen(MenuScreen next)
    {
        screen = next;
        homePage.gameObject.SetActive(next == MenuScreen.Home);
        trackPage.gameObject.SetActive(next == MenuScreen.TrackSelect);
        loadingPage.gameObject.SetActive(next == MenuScreen.Loading);
        if (next == MenuScreen.Options)
        {
            options.Open(null);
        }

        if (next == MenuScreen.Home)
        {
            RefreshHomeTrack();
            SetIndex(homeIndex);
        }
        else if (next == MenuScreen.TrackSelect)
        {
            RefreshTrackPage();
            SetIndex(6);
        }
    }

    private void SetIndex(int index)
    {
        if (screen == MenuScreen.Home)
        {
            homeIndex = index;
            Highlight(homeItems, homeIndex);
        }
        else if (screen == MenuScreen.TrackSelect)
        {
            trackIndex = index;
            Highlight(trackItems, trackIndex);
        }
    }

    private static void Highlight(List<Item> items, int selected)
    {
        for (int i = 0; i < items.Count; i++)
        {
            Item item = items[i];
            bool on = i == selected;
            item.Background.color = item.Primary
                ? (on ? MenuUi.Red : new Color(0.55f, 0.04f, 0.07f, 0.95f))
                : (on ? MenuUi.Red : MenuUi.Button);
            item.Label.color = on || item.Primary ? Color.white : new Color(1f, 1f, 1f, 0.7f);
            item.Rect.anchoredPosition = item.BasePosition + (on ? new Vector2(24f, 0f) : Vector2.zero);
            item.Rect.localScale = on && item.Primary ? Vector3.one * 1.04f : Vector3.one;
            if (item.Number != null)
            {
                item.Number.color = on ? Color.white : MenuUi.Yellow;
            }

            if (item.Value != null)
            {
                item.Value.color = on ? Color.white : new Color(1f, 1f, 1f, 0.8f);
            }
        }
    }

    // ---------- Acciones ----------
    private void ChangeTrack(int direction)
    {
        SelectedTrack = SelectedTrack + direction;
        carProgress = 0f;
        RefreshTrackPage();
    }

    private void StartRace()
    {
        TrackCatalog.Track track = TrackCatalog.All[SelectedTrack];
        if (!Application.CanStreamedLevelBeLoaded(track.SceneName))
        {
            Debug.LogError($"El circuito '{track.SceneName}' no está en Build Settings.", this);
            return;
        }

        PlayerPrefs.Save();
        GameSettings.MarkRaceLaunchedFromMenu();
        ShowScreen(MenuScreen.Loading);
        SceneManager.LoadSceneAsync(track.SceneName);
    }

    private static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ---------- Fondo ----------
    private void BuildBackground()
    {
        background = MenuUi.CreateRect("Fondo", root.transform);
        MenuUi.Stretch(background);

        RawImage gradient = MenuUi.CreateRawImage("Degradado", background,
            MenuUi.Gradient(new Color(0.16f, 0.17f, 0.22f), new Color(0.02f, 0.02f, 0.03f)), Color.white);
        MenuUi.Stretch(gradient.rectTransform);

        RawImage asphalt = MenuUi.CreateRawImage("Asfalto", background, MenuUi.Asphalt(), new Color(1f, 1f, 1f, 0.55f));
        MenuUi.Stretch(asphalt.rectTransform);
        asphalt.uvRect = new Rect(0f, 0f, 7.5f, 4.2f);

        // Franjas diagonales rojas y blancas (como los pianos / la librea).
        RectTransform bands = MenuUi.CreateRect("Franjas", background);
        MenuUi.Place(bands, new Vector2(0.5f, 0.5f), new Vector2(380f, -160f), new Vector2(3200f, 600f));
        bands.localRotation = Quaternion.Euler(0f, 0f, 18f);
        AddBand(bands, 0f, 300f, new Color(0.5f, 0.02f, 0.05f, 0.55f));
        AddBand(bands, 175f, 22f, new Color(0.95f, 0.1f, 0.14f, 0.9f));
        AddBand(bands, 205f, 8f, new Color(1f, 1f, 1f, 0.75f));
        AddBand(bands, -180f, 10f, new Color(0.95f, 0.1f, 0.14f, 0.6f));

        // Rayas de velocidad que cruzan la pantalla.
        RectTransform streakLayer = MenuUi.CreateRect("Velocidad", background);
        MenuUi.Stretch(streakLayer);
        streakLayer.localRotation = Quaternion.Euler(0f, 0f, 18f);
        System.Random random = new System.Random(3);
        for (int i = 0; i < 18; i++)
        {
            RawImage streak = MenuUi.CreateRawImage("Raya", streakLayer, MenuUi.Streak,
                new Color(1f, 1f, 1f, 0.06f + (float)random.NextDouble() * 0.16f));
            RectTransform rect = streak.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(300f + (float)random.NextDouble() * 700f, 2f + (float)random.NextDouble() * 4f);
            rect.anchoredPosition = new Vector2(-1600f + (float)random.NextDouble() * 3200f, -700f + (float)random.NextDouble() * 1400f);
            streaks.Add(rect);
            streakSpeeds.Add(1400f + (float)random.NextDouble() * 2200f);
        }

        // Bandera a cuadros arriba y abajo.
        checkerTop = MenuUi.CreateRawImage("CuadrosArriba", background, MenuUi.Checker, new Color(1f, 1f, 1f, 0.85f));
        MenuUi.Place(checkerTop.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(1920f, 36f), new Vector2(0.5f, 1f));
        checkerTop.rectTransform.anchorMin = new Vector2(0f, 1f);
        checkerTop.rectTransform.anchorMax = new Vector2(1f, 1f);
        checkerTop.rectTransform.sizeDelta = new Vector2(0f, 36f);
        checkerTop.uvRect = new Rect(0f, 0f, 1920f / 36f, 1f);
        Image topLine = MenuUi.CreateImage("LineaArriba", background, MenuUi.Red);
        topLine.rectTransform.anchorMin = new Vector2(0f, 1f);
        topLine.rectTransform.anchorMax = new Vector2(1f, 1f);
        topLine.rectTransform.pivot = new Vector2(0.5f, 1f);
        topLine.rectTransform.anchoredPosition = new Vector2(0f, -36f);
        topLine.rectTransform.sizeDelta = new Vector2(0f, 6f);

        checkerBottom = MenuUi.CreateRawImage("CuadrosAbajo", background, MenuUi.Checker, new Color(1f, 1f, 1f, 0.85f));
        checkerBottom.rectTransform.anchorMin = new Vector2(0f, 0f);
        checkerBottom.rectTransform.anchorMax = new Vector2(1f, 0f);
        checkerBottom.rectTransform.pivot = new Vector2(0.5f, 0f);
        checkerBottom.rectTransform.sizeDelta = new Vector2(0f, 36f);
        checkerBottom.uvRect = new Rect(0f, 0f, 1920f / 36f, 1f);
        Image bottomBar = MenuUi.CreateImage("BarraAbajo", background, new Color(0f, 0f, 0f, 0.75f));
        bottomBar.rectTransform.anchorMin = new Vector2(0f, 0f);
        bottomBar.rectTransform.anchorMax = new Vector2(1f, 0f);
        bottomBar.rectTransform.pivot = new Vector2(0.5f, 0f);
        bottomBar.rectTransform.anchoredPosition = new Vector2(0f, 36f);
        bottomBar.rectTransform.sizeDelta = new Vector2(0f, 54f);
        TMP_Text hints = MenuUi.CreateText("Ayuda", bottomBar.transform,
            "<color=#FFD21A>A</color> / Enter  aceptar        <color=#FFD21A>B</color> / Esc  atrás        <color=#FFD21A>← →</color>  cambiar        <color=#FFD21A>LB RB</color> / Q E  circuito",
            24f, TextAlignmentOptions.Left, FontStyles.Normal);
        MenuUi.Stretch(hints.rectTransform);
        hints.rectTransform.offsetMin = new Vector2(60f, 0f);
        hints.color = new Color(1f, 1f, 1f, 0.75f);
        TMP_Text version = MenuUi.CreateText("Version", bottomBar.transform, "GRIP  ·  arte provisional", 22f, TextAlignmentOptions.Right, FontStyles.Italic);
        MenuUi.Stretch(version.rectTransform);
        version.rectTransform.offsetMax = new Vector2(-60f, 0f);
        version.color = new Color(1f, 1f, 1f, 0.4f);
    }

    private static void AddBand(RectTransform parent, float y, float height, Color color)
    {
        Image band = MenuUi.CreateImage("Franja", parent, color);
        MenuUi.Place(band.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(3200f, height));
    }

    private void AnimateBackground()
    {
        float dt = Time.unscaledDeltaTime;
        for (int i = 0; i < streaks.Count; i++)
        {
            Vector2 position = streaks[i].anchoredPosition;
            position.x -= streakSpeeds[i] * dt;
            if (position.x < -1800f)
            {
                position.x = 1800f;
                position.y = Random.Range(-700f, 700f);
            }

            streaks[i].anchoredPosition = position;
        }

        float scroll = Time.unscaledTime * 0.6f;
        Rect top = checkerTop.uvRect;
        top.x = scroll;
        checkerTop.uvRect = top;
        Rect bottom = checkerBottom.uvRect;
        bottom.x = -scroll;
        checkerBottom.uvRect = bottom;
    }

    // ---------- Inicio ----------
    private void BuildHome()
    {
        homePage = MenuUi.CreateRect("Inicio", root.transform);
        MenuUi.Stretch(homePage);

        // Logo
        TMP_Text logoShadow = MenuUi.CreateText("LogoSombra", homePage, "<i>GRIP</i>", 250f, TextAlignmentOptions.Left);
        MenuUi.Place(logoShadow.rectTransform, new Vector2(0f, 1f), new Vector2(128f, -132f), new Vector2(900f, 260f), new Vector2(0f, 1f));
        logoShadow.color = MenuUi.Red;
        logoShadow.characterSpacing = -4f;
        TMP_Text logo = MenuUi.CreateText("Logo", homePage, "<i>GRIP</i>", 250f, TextAlignmentOptions.Left);
        MenuUi.Place(logo.rectTransform, new Vector2(0f, 1f), new Vector2(118f, -122f), new Vector2(900f, 260f), new Vector2(0f, 1f));
        logo.characterSpacing = -4f;

        Image tagBar = MenuUi.CreateImage("Subtitulo", homePage, MenuUi.Red, MenuUi.Slant);
        MenuUi.Place(tagBar.rectTransform, new Vector2(0f, 1f), new Vector2(130f, -392f), new Vector2(560f, 54f), new Vector2(0f, 1f));
        TMP_Text tag = MenuUi.CreateText("Texto", tagBar.transform, "<i>ARCADE  RACING</i>", 32f);
        MenuUi.Stretch(tag.rectTransform);
        tag.characterSpacing = 18f;

        string[] labels = { "CARRERA", "OPCIONES", "SALIR" };
        System.Action[] actions =
        {
            () => ShowScreen(MenuScreen.TrackSelect),
            () => ShowScreen(MenuScreen.Options),
            Quit
        };
        for (int i = 0; i < labels.Length; i++)
        {
            Item item = CreateMenuButton(homePage, labels[i], (i + 1).ToString("00"),
                new Vector2(130f, -520f - i * 108f), new Vector2(560f, 88f), new Vector2(0f, 1f), homeItems, i == 0);
            item.Activate = actions[i];
        }

        // Circuito elegido, dibujado a la derecha con un coche dando vueltas.
        RectTransform trackArea = MenuUi.CreateRect("Circuito", homePage);
        MenuUi.Place(trackArea, new Vector2(1f, 0.5f), new Vector2(-520f, 30f), new Vector2(820f, 680f));
        homeTrack = CreateTrackDrawing(trackArea, out homeCarDot);
        homeTrackName = MenuUi.CreateText("Nombre", homePage, "", 40f, TextAlignmentOptions.Center, FontStyles.Bold | FontStyles.Italic);
        MenuUi.Place(homeTrackName.rectTransform, new Vector2(1f, 0.5f), new Vector2(-520f, -350f), new Vector2(820f, 60f));
        homeTrackName.color = new Color(1f, 1f, 1f, 0.8f);
    }

    private Item CreateMenuButton(RectTransform parent, string label, string number, Vector2 position, Vector2 size, Vector2 anchor,
        List<Item> list, bool primary)
    {
        Image backgroundImage = MenuUi.CreateImage("Boton " + label, parent, MenuUi.Button, MenuUi.Slant, true);
        MenuUi.Place(backgroundImage.rectTransform, anchor, position, size, new Vector2(0f, 1f));
        Item item = new Item
        {
            Background = backgroundImage,
            Rect = backgroundImage.rectTransform,
            BasePosition = position,
            Primary = false
        };

        if (number != null)
        {
            item.Number = MenuUi.CreateText("Numero", item.Rect, number, 26f, TextAlignmentOptions.Left);
            MenuUi.Place(item.Number.rectTransform, new Vector2(0f, 0.5f), new Vector2(40f, 0f), new Vector2(60f, 50f), new Vector2(0f, 0.5f));
        }

        item.Label = MenuUi.CreateText("Texto", item.Rect, "<i>" + label + "</i>", size.y * 0.48f, TextAlignmentOptions.Left);
        MenuUi.Place(item.Label.rectTransform, new Vector2(0f, 0.5f), new Vector2(number != null ? 110f : 40f, 0f),
            new Vector2(size.x - 140f, size.y), new Vector2(0f, 0.5f));

        int index = list.Count;
        MenuPointerTarget pointer = backgroundImage.gameObject.AddComponent<MenuPointerTarget>();
        pointer.Entered = () =>
        {
            if ((list == homeItems && screen == MenuScreen.Home) || (list == trackItems && screen == MenuScreen.TrackSelect))
            {
                SetIndex(index);
            }
        };
        pointer.Clicked = eventData =>
        {
            if (item.Change != null && item.Value != null
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(item.Rect, eventData.position, eventData.pressEventCamera, out Vector2 local))
            {
                item.Change(local.x < 450f ? -1 : 1);
                RefreshTrackPage();
                return;
            }

            item.Activate?.Invoke();
        };
        list.Add(item);
        return item;
    }

    private static TrackShapeGraphic[] CreateTrackDrawing(RectTransform area, out RectTransform dot)
    {
        TrackShapeGraphic glow = CreateTrackGraphic("Brillo", area, new Color(0.95f, 0.1f, 0.14f, 0.28f), 30f);
        TrackShapeGraphic outline = CreateTrackGraphic("Borde", area, new Color(0.95f, 0.1f, 0.14f, 0.95f), 14f);
        TrackShapeGraphic line = CreateTrackGraphic("Asfalto", area, new Color(0.92f, 0.93f, 0.95f, 1f), 6f);

        Image dotGlow = MenuUi.CreateImage("Coche", area, new Color(1f, 0.82f, 0.1f, 0.35f), MenuUi.Circle);
        dotGlow.rectTransform.sizeDelta = new Vector2(46f, 46f);
        Image dotCore = MenuUi.CreateImage("Centro", dotGlow.transform, MenuUi.Yellow, MenuUi.Circle);
        dotCore.rectTransform.sizeDelta = new Vector2(20f, 20f);
        dot = dotGlow.rectTransform;
        return new[] { glow, outline, line };
    }

    private static TrackShapeGraphic CreateTrackGraphic(string name, RectTransform parent, Color color, float thickness)
    {
        RectTransform rect = MenuUi.CreateRect(name, parent);
        MenuUi.Stretch(rect);
        TrackShapeGraphic graphic = rect.gameObject.AddComponent<TrackShapeGraphic>();
        graphic.color = color;
        graphic.Thickness = thickness;
        graphic.raycastTarget = false;
        return graphic;
    }

    private void RefreshHomeTrack()
    {
        TrackCatalog.Track track = TrackCatalog.All[SelectedTrack];
        SetTrackOutline(homeTrack, track);
        homeTrackName.text = track.DisplayName;
    }

    private static void SetTrackOutline(TrackShapeGraphic[] layers, TrackCatalog.Track track)
    {
        foreach (TrackShapeGraphic layer in layers)
        {
            layer.SetOutline(track.Outline);
        }
    }

    private void AnimateTrackCars()
    {
        // Una vuelta en unos 9 s, sea cual sea el circuito.
        carProgress = Mathf.Repeat(carProgress + Time.unscaledDeltaTime / 9f, 1f);
        if (screen == MenuScreen.Home && homeTrack != null)
        {
            homeCarDot.anchoredPosition = homeTrack[2].PointAt(carProgress);
        }
        else if (screen == MenuScreen.TrackSelect && selectTrack != null)
        {
            selectCarDot.anchoredPosition = selectTrack[2].PointAt(carProgress);
        }
    }

    // ---------- Elegir circuito ----------
    private void BuildTrackSelect()
    {
        trackPage = MenuUi.CreateRect("Circuitos", root.transform);
        MenuUi.Stretch(trackPage);

        TMP_Text title = MenuUi.CreateText("Titulo", trackPage, "<i>ELIGE CIRCUITO</i>", 76f, TextAlignmentOptions.Left);
        MenuUi.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(110f, -70f), new Vector2(1000f, 100f), new Vector2(0f, 1f));
        Image titleBar = MenuUi.CreateImage("Barra", trackPage, MenuUi.Red, MenuUi.Slant);
        MenuUi.Place(titleBar.rectTransform, new Vector2(0f, 1f), new Vector2(110f, -170f), new Vector2(300f, 12f), new Vector2(0f, 1f));

        // Tarjeta del circuito
        Image card = MenuUi.CreateImage("Tarjeta", trackPage, new Color(0.03f, 0.035f, 0.05f, 0.88f));
        MenuUi.Place(card.rectTransform, new Vector2(0f, 0.5f), new Vector2(110f, -10f), new Vector2(1000f, 690f), new Vector2(0f, 0.5f));
        Image cardStripe = MenuUi.CreateImage("Franja", card.transform, MenuUi.Red);
        MenuUi.Place(cardStripe.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(10f, 690f), new Vector2(0f, 0.5f));

        selectTrackName = MenuUi.CreateText("Nombre", card.transform, "", 64f, TextAlignmentOptions.Left, FontStyles.Bold | FontStyles.Italic);
        MenuUi.Place(selectTrackName.rectTransform, new Vector2(0f, 1f), new Vector2(50f, -30f), new Vector2(800f, 80f), new Vector2(0f, 1f));
        selectTrackInfo = MenuUi.CreateText("Info", card.transform, "", 28f, TextAlignmentOptions.Left, FontStyles.Normal);
        MenuUi.Place(selectTrackInfo.rectTransform, new Vector2(0f, 1f), new Vector2(52f, -108f), new Vector2(900f, 40f), new Vector2(0f, 1f));
        selectTrackInfo.color = new Color(1f, 1f, 1f, 0.75f);

        RectTransform trackArea = MenuUi.CreateRect("Trazado", card.transform);
        MenuUi.Place(trackArea, new Vector2(0.5f, 0.5f), new Vector2(0f, -55f), new Vector2(760f, 470f));
        selectTrack = CreateTrackDrawing(trackArea, out selectCarDot);

        // Flechas para cambiar de circuito con el ratón.
        CreateArrow(card.rectTransform, "◄", new Vector2(50f, -55f), -1);
        CreateArrow(card.rectTransform, "►", new Vector2(950f, -55f), 1);

        for (int i = 0; i < TrackCatalog.All.Length; i++)
        {
            Image dot = MenuUi.CreateImage("Punto", card.transform, Color.white, MenuUi.Circle);
            float x = 500f + (i - (TrackCatalog.All.Length - 1) * 0.5f) * 34f;
            MenuUi.Place(dot.rectTransform, new Vector2(0f, 0f), new Vector2(x, 30f), new Vector2(16f, 16f));
            pageDots.Add(dot);
        }

        // Ajustes de la carrera
        TMP_Text settingsTitle = MenuUi.CreateText("Ajustes", trackPage, "<i>AJUSTES DE CARRERA</i>", 34f, TextAlignmentOptions.Left);
        MenuUi.Place(settingsTitle.rectTransform, new Vector2(1f, 0.5f), new Vector2(-760f, 312f), new Vector2(640f, 50f), new Vector2(0f, 0.5f));
        settingsTitle.color = MenuUi.Yellow;

        string[] labels = { "CIRCUITO", "VUELTAS", "CLIMA", "DIFICULTAD", "RIVALES", "SALIDA" };
        System.Action<int>[] changes =
        {
            ChangeTrack,
            d => GameSettings.RaceLaps = Mathf.Clamp(GameSettings.RaceLaps + d, 1, 20),
            d => GameSettings.RaceWeatherChoice = (GameSettings.RaceWeatherChoice + d + WeatherNames.Length) % WeatherNames.Length,
            d => GameSettings.RaceDifficulty = (GameSettings.RaceDifficulty + d + DifficultyNames.Length) % DifficultyNames.Length,
            d => GameSettings.RaceOpponents = Mathf.Clamp(GameSettings.RaceOpponents + d, 1, GameSettings.MaxOpponents),
            d => GameSettings.RaceGridStart = (GameSettings.RaceGridStart + d + GridStartNames.Length) % GridStartNames.Length
        };
        for (int i = 0; i < labels.Length; i++)
        {
            Item item = CreateMenuButton(trackPage, labels[i], null, new Vector2(-780f, 262f - i * 66f), new Vector2(660f, 58f),
                new Vector2(1f, 0.5f), trackItems, false);
            item.Label.fontSize = 26f;
            item.Change = changes[i];
            item.Activate = () => item.Change(1);
            item.Value = MenuUi.CreateText("Valor", item.Rect, "", 28f, TextAlignmentOptions.Center);
            MenuUi.Place(item.Value.rectTransform, new Vector2(0f, 0.5f), new Vector2(450f, 0f), new Vector2(330f, 56f));
        }

        selectDescription = MenuUi.CreateText("Descripcion", trackPage, "", 22f, TextAlignmentOptions.TopLeft, FontStyles.Normal);
        MenuUi.Place(selectDescription.rectTransform, new Vector2(1f, 0.5f), new Vector2(-760f, -140f), new Vector2(640f, 70f), new Vector2(0f, 1f));
        selectDescription.textWrappingMode = TextWrappingModes.Normal;
        selectDescription.color = new Color(1f, 1f, 1f, 0.7f);

        Item start = CreateMenuButton(trackPage, "EMPEZAR CARRERA", null, new Vector2(-780f, -244f), new Vector2(660f, 96f),
            new Vector2(1f, 0.5f), trackItems, true);
        start.Primary = true;
        start.Label.fontSize = 46f;
        start.Activate = StartRace;

        Item back = CreateMenuButton(trackPage, "VOLVER", null, new Vector2(-780f, -354f), new Vector2(300f, 56f),
            new Vector2(1f, 0.5f), trackItems, false);
        back.Label.fontSize = 28f;
        back.Activate = () => ShowScreen(MenuScreen.Home);
    }

    private void CreateArrow(RectTransform card, string symbol, Vector2 position, int direction)
    {
        TMP_Text arrow = MenuUi.CreateText("Flecha", card, symbol, 54f);
        MenuUi.Place(arrow.rectTransform, new Vector2(0f, 0.5f), position, new Vector2(80f, 120f));
        arrow.color = MenuUi.Yellow;
        arrow.raycastTarget = true;
        arrow.gameObject.AddComponent<MenuPointerTarget>().Clicked = _ => ChangeTrack(direction);
    }

    private void RefreshTrackPage()
    {
        if (trackItems.Count < 6)
        {
            return;
        }

        TrackCatalog.Track track = TrackCatalog.All[SelectedTrack];
        SetTrackOutline(selectTrack, track);
        selectTrackName.text = track.DisplayName;
        selectTrackInfo.text = $"{track.Description}     <color=#FFD21A>{Mathf.RoundToInt(track.LengthMeters)} m</color>";
        for (int i = 0; i < pageDots.Count; i++)
        {
            pageDots[i].color = i == SelectedTrack ? MenuUi.Red : new Color(1f, 1f, 1f, 0.35f);
        }

        trackItems[0].Value.text = $"◄  {track.DisplayName}  ►";
        trackItems[1].Value.text = $"◄  {GameSettings.RaceLaps}  ►";
        trackItems[2].Value.text = $"◄  {WeatherNames[Mathf.Clamp(GameSettings.RaceWeatherChoice, 0, 3)]}  ►";
        trackItems[3].Value.text = $"◄  {DifficultyNames[Mathf.Clamp(GameSettings.RaceDifficulty, 0, 3)]}  ►";
        trackItems[4].Value.text = $"◄  {GameSettings.RaceOpponents}  ►";
        trackItems[5].Value.text = $"◄  {GridStartNames[Mathf.Clamp(GameSettings.RaceGridStart, 0, GridStartNames.Length - 1)]}  ►";

        float raceKm = track.LengthMeters * GameSettings.RaceLaps / 1000f;
        string weather = WeatherDescriptions[Mathf.Clamp(GameSettings.RaceWeatherChoice, 0, 3)];
        selectDescription.text = $"{weather}\nCarrera de {raceKm:0.0} km con {GameSettings.RaceOpponents + 1} coches.";
    }

    // ---------- Cargando ----------
    private void BuildLoading()
    {
        loadingPage = MenuUi.CreateRect("Cargando", root.transform);
        MenuUi.Stretch(loadingPage);
        Image shade = MenuUi.CreateImage("Fondo", loadingPage, new Color(0f, 0f, 0f, 0.8f), null, true);
        MenuUi.Stretch(shade.rectTransform);
        TMP_Text text = MenuUi.CreateText("Texto", loadingPage, "<i>CARGANDO...</i>", 72f);
        MenuUi.Place(text.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1000f, 120f));
    }
}
