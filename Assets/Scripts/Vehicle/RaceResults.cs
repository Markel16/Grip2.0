using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Final de la carrera:
//  1. Al cruzar la meta en la última vuelta: aviso de bandera a cuadros con tu posición. Se espera un poco a que
//     lleguen los demás (A / Enter para no esperar).
//  2. Podio en 3D: escalones de oro, plata y bronce con una copia de cada coche, confeti y cámara girando.
//  3. Resultados: clasificación final con tiempos y mejor vuelta, y botones para correr de nuevo, cambiar los ajustes
//     de la carrera (vueltas, clima, rivales), elegir otro circuito o volver al menú principal.
// RaceHudController lo añade solo. Solo usa copias de los coches: los de verdad no se tocan.
[DisallowMultipleComponent]
public sealed class RaceResults : MonoBehaviour
{
    [SerializeField, Min(1f)] private float finishBannerSeconds = 3f;
    [Tooltip("Segundos que se espera como mucho (después del aviso) a que terminen los demás coches.")]
    [SerializeField, Min(0f)] private float waitForOthersSeconds = 10f;
    [SerializeField] private string mainMenuSceneName = "MainMenu";

    private enum Phase { Racing, Finished, Podium, Menu, Settings, Loading }

    private static readonly Color Gold = new Color(0.98f, 0.76f, 0.18f);
    private static readonly Color Silver = new Color(0.78f, 0.8f, 0.84f);
    private static readonly Color Bronze = new Color(0.82f, 0.5f, 0.27f);

    private sealed class Item
    {
        public Image Background;
        public TMP_Text Label;
        public TMP_Text Value;
        public RectTransform Rect;
        public Vector2 BasePosition;
        public System.Action Activate;
        public System.Action<int> Change;
        public bool Primary;
    }

    private RaceHudController hud;
    private Phase phase = Phase.Racing;
    private float phaseTime;
    private readonly List<RaceTracker.Entry> results = new List<RaceTracker.Entry>();

    private GameObject canvasRoot;
    private RectTransform bannerPage;
    private TMP_Text bannerPosition;
    private TMP_Text bannerHint;
    private RectTransform resultsPage;
    private CanvasGroup resultsGroup;
    private RectTransform settingsPage;
    private readonly List<Item> menuItems = new List<Item>();
    private readonly List<Item> settingsItems = new List<Item>();
    private int menuIndex;
    private int settingsIndex;

    private GameObject podiumRoot;
    private Camera podiumCamera;
    private Vector3 podiumCenter;
    private float podiumScale = 1f;
    private readonly List<Transform> nameLabels = new List<Transform>();
    private readonly List<Material> createdMaterials = new List<Material>();

    private void Awake()
    {
        hud = GetComponent<RaceHudController>();
    }

    private void OnDestroy()
    {
        if (canvasRoot != null)
        {
            Destroy(canvasRoot);
        }

        if (podiumRoot != null)
        {
            Destroy(podiumRoot);
        }

        foreach (Material material in createdMaterials)
        {
            Destroy(material);
        }
    }

    private void Update()
    {
        if (hud == null)
        {
            return;
        }

        phaseTime += Time.unscaledDeltaTime;
        switch (phase)
        {
            case Phase.Racing:
                if (hud.RaceFinished && !PauseMenu.IsPaused)
                {
                    ShowFinishBanner();
                }

                break;

            case Phase.Finished:
                UpdateFinishBanner();
                break;

            case Phase.Podium:
            case Phase.Menu:
            case Phase.Settings:
                AnimatePodium();
                UpdateResultsInput();
                break;
        }
    }

    // ---------- 1. Bandera a cuadros ----------
    private void ShowFinishBanner()
    {
        SetPhase(Phase.Finished);
        BuildCanvas();
        RaceTracker.Entry player = PlayerEntry();
        int position = player != null ? player.Position : 1;
        bannerPosition.text = position == 1 ? "<i>¡GANADOR!</i>" : $"<i>{position}º</i>";
        bannerPosition.color = position == 1 ? Gold : position == 2 ? Silver : position == 3 ? Bronze : Color.white;
        bannerPage.gameObject.SetActive(true);
    }

    private void UpdateFinishBanner()
    {
        if (PauseMenu.IsPaused)
        {
            return;
        }

        bool everyoneFinished = AllFinished();
        bool waitedEnough = phaseTime >= finishBannerSeconds + waitForOthersSeconds;
        bool skip = phaseTime > 1f && MenuInput.Submit();
        bannerHint.text = everyoneFinished || phaseTime < finishBannerSeconds
            ? "A / Enter: ver resultados"
            : $"Esperando a los demás coches... {Mathf.CeilToInt(finishBannerSeconds + waitForOthersSeconds - phaseTime)}   ·   A / Enter: ver resultados";

        if (skip || (phaseTime >= finishBannerSeconds && (everyoneFinished || waitedEnough)))
        {
            ShowPodium();
        }
    }

    private bool AllFinished()
    {
        RaceTracker tracker = hud.Tracker;
        if (tracker == null || tracker.Standings.Count == 0)
        {
            return true;
        }

        foreach (RaceTracker.Entry entry in tracker.Standings)
        {
            if (!entry.Finished)
            {
                return false;
            }
        }

        return true;
    }

    private RaceTracker.Entry PlayerEntry()
    {
        RaceTracker tracker = hud.Tracker;
        return tracker != null && hud.PlayerCar != null ? tracker.GetEntry(hud.PlayerCar) : null;
    }

    // ---------- 2. Podio ----------
    private void ShowPodium()
    {
        results.Clear();
        if (hud.Tracker != null)
        {
            results.AddRange(hud.Tracker.Standings);
        }

        SetPhase(Phase.Podium);
        bannerPage.gameObject.SetActive(false);

        PauseMenu pause = FindAnyObjectByType<PauseMenu>();
        if (pause != null)
        {
            pause.enabled = false;
        }

        // Fuera el HUD de la carrera (nuestro lienzo y el contador de FPS se quedan).
        foreach (Canvas canvas in FindObjectsByType<Canvas>())
        {
            if (canvas.isRootCanvas && canvas.gameObject != canvasRoot && canvas.gameObject.name != "ContadorFPS")
            {
                canvas.enabled = false;
            }
        }

        RacingLineGuide guide = hud.PlayerCar != null ? hud.PlayerCar.GetComponent<RacingLineGuide>() : null;
        if (guide != null)
        {
            guide.enabled = false;
        }

        BuildPodium();
        BuildResultsPage();
        resultsPage.gameObject.SetActive(true);
        resultsGroup.alpha = 0f;
    }

    private void BuildPodium()
    {
        RacingLine line = RaceTracker.FindReliableLine();
        Vector3 center = hud.PlayerCar != null ? hud.PlayerCar.transform.position : Vector3.zero;
        float highest = center.y;
        if (line != null && line.Count > 0)
        {
            center = Vector3.zero;
            for (int i = 0; i < line.Count; i++)
            {
                Vector3 point = line.GetPoint(i);
                center += point;
                highest = Mathf.Max(highest, point.y);
            }

            center /= line.Count;
        }

        // Muy por encima del circuito: alrededor solo se ve el cielo y el suelo del podio.
        podiumCenter = new Vector3(center.x, highest + 400f, center.z);
        podiumRoot = new GameObject("Podio");
        podiumRoot.transform.position = podiumCenter;

        // Copias de los tres primeros coches (sin física ni scripts).
        List<GameObject> cars = new List<GameObject>();
        float measured = 0f;
        for (int i = 0; i < Mathf.Min(3, results.Count); i++)
        {
            GameObject copy = CopyCar(results[i].Car);
            cars.Add(copy);
            if (copy != null)
            {
                // Medida con el coche recto para que las cajas no salgan infladas por ir en diagonal.
                Quaternion rotation = copy.transform.rotation;
                copy.transform.rotation = Quaternion.identity;
                if (TryGetBounds(copy, out Bounds bounds))
                {
                    measured = Mathf.Max(measured, Mathf.Max(bounds.size.x, bounds.size.z));
                }

                copy.transform.rotation = rotation;
            }
        }

        float carLength = measured > 0.5f ? Mathf.Min(measured, 12f) : 4.5f;
        podiumScale = Mathf.Max(0.5f, carLength / 4.5f);
        float width = carLength * 1.15f;
        float depth = carLength * 1.1f;
        float[] heights = { 1.6f * podiumScale, 1.1f * podiumScale, 0.75f * podiumScale };
        float[] slotsX = { 0f, -width, width };
        Color[] colors = { Gold, Silver, Bronze };

        // Suelo, fondo y escalones.
        Material groundMaterial = LitMaterial(new Color(0.16f, 0.17f, 0.19f), 0.35f);
        GameObject ground = Primitive(PrimitiveType.Cylinder, "Suelo", groundMaterial);
        ground.transform.localPosition = new Vector3(0f, -0.25f, 0f);
        ground.transform.localScale = new Vector3(260f, 0.25f, 260f);

        Material backMaterial = LitMaterial(new Color(0.08f, 0.08f, 0.1f), 0.2f);
        GameObject back = Primitive(PrimitiveType.Cube, "Fondo", backMaterial);
        back.transform.localPosition = new Vector3(0f, 2.5f * podiumScale, depth * 2f);
        back.transform.localScale = new Vector3(width * 3.6f, 5f * podiumScale, 0.3f);
        GameObject stripe = Primitive(PrimitiveType.Cube, "Franja", LitMaterial(MenuUi.Red, 0.3f));
        stripe.transform.localPosition = new Vector3(0f, 4.4f * podiumScale, depth * 2f - 0.2f);
        stripe.transform.localScale = new Vector3(width * 3.6f, 0.35f * podiumScale, 0.1f);

        for (int i = 0; i < 3; i++)
        {
            GameObject step = Primitive(PrimitiveType.Cube, $"Escalon {i + 1}", LitMaterial(colors[i] * 0.85f, 0.6f));
            step.transform.localPosition = new Vector3(slotsX[i], heights[i] * 0.5f, 0f);
            step.transform.localScale = new Vector3(width * 0.98f, heights[i], depth);
            TextMeshPro number = WorldText("Numero", (i + 1).ToString(), 6.5f * podiumScale, Color.white);
            number.transform.localPosition = new Vector3(slotsX[i], heights[i] * 0.5f, -depth * 0.5f - 0.02f);

            if (i < cars.Count && cars[i] != null)
            {
                PlaceCar(cars[i], results[i].Car, new Vector3(slotsX[i], heights[i], 0f), i == 0 ? 25f : i == 1 ? -30f : 30f);
                Color nameColor = results[i].IsPlayer ? MenuUi.Yellow : Color.white;
                TextMeshPro label = WorldText("Nombre", results[i].Name, 9f * podiumScale, nameColor);
                label.transform.localPosition = new Vector3(slotsX[i], heights[i] + 2.1f * podiumScale, 0f);
                label.outlineWidth = 0.25f;
                label.outlineColor = new Color32(0, 0, 0, 255);
                nameLabels.Add(label.transform);
            }
        }

        BuildConfetti(width, depth);
        BuildCamera();
    }

    private GameObject CopyCar(ArcadeCarController car)
    {
        if (car == null)
        {
            return null;
        }

        // Se copia dentro de un objeto desactivado: así los scripts de la copia no llegan a arrancar.
        GameObject holder = new GameObject("CochePodio");
        holder.SetActive(false);
        holder.transform.SetParent(podiumRoot.transform, false);
        GameObject copy = Instantiate(car.gameObject, holder.transform);
        copy.name = car.name + " (podio)";

        for (int pass = 0; pass < 4; pass++)
        {
            Component[] components = copy.GetComponentsInChildren<Component>(true);
            bool removedAny = false;
            for (int i = components.Length - 1; i >= 0; i--)
            {
                Component component = components[i];
                if (component == null || component is Transform || component is MeshFilter || (component is Renderer && !(component is ParticleSystemRenderer) && !(component is TrailRenderer)))
                {
                    continue;
                }

                if (component is ParticleSystemRenderer || component is TrailRenderer)
                {
                    if (pass > 0)
                    {
                        DestroyImmediate(component);
                        removedAny = true;
                    }

                    continue;
                }

                if (component is MonoBehaviour || component is ParticleSystem || component is Joint || component is WheelCollider || component is Collider
                    || (component is Rigidbody && pass > 0) || component is AudioSource || component is AudioListener || component is Camera)
                {
                    DestroyImmediate(component);
                    removedAny = true;
                }
            }

            if (!removedAny)
            {
                break;
            }
        }

        holder.SetActive(true);
        return copy;
    }

    private void PlaceCar(GameObject copy, ArcadeCarController original, Vector3 localTop, float yaw)
    {
        // Mirando a la cámara, un poco girado.
        Vector3 localForward = original.transform.InverseTransformDirection(original.WorldForward);
        localForward.y = 0f;
        if (localForward.sqrMagnitude < 0.01f)
        {
            localForward = Vector3.forward;
        }

        Vector3 desired = Quaternion.Euler(0f, yaw, 0f) * Vector3.back;
        copy.transform.rotation = Quaternion.LookRotation(desired, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(localForward.normalized, Vector3.up));
        copy.transform.position = podiumRoot.transform.TransformPoint(localTop) + Vector3.up * 5f;
        if (TryGetBounds(copy, out Bounds bounds))
        {
            Vector3 target = podiumRoot.transform.TransformPoint(localTop);
            Vector3 offset = new Vector3(target.x - bounds.center.x, target.y - bounds.min.y + 0.02f, target.z - bounds.center.z);
            copy.transform.position += offset;
        }
    }

    private static bool TryGetBounds(GameObject target, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || renderer is ParticleSystemRenderer)
            {
                continue;
            }

            if (!any)
            {
                bounds = renderer.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return any;
    }

    private void BuildConfetti(float width, float depth)
    {
        Shader shader = Resources.Load<Shader>("GripConfetti");
        if (shader == null || !shader.isSupported)
        {
            return;
        }

        GameObject confettiObject = new GameObject("Confeti");
        confettiObject.transform.SetParent(podiumRoot.transform, false);
        confettiObject.transform.localPosition = new Vector3(0f, 9f * podiumScale, 0f);
        ParticleSystem confetti = confettiObject.AddComponent<ParticleSystem>();
        confetti.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = confetti.main;
        main.duration = 5f;
        main.loop = true;
        main.startLifetime = 7f;
        main.startSpeed = 0f;
        main.gravityModifier = 0.06f;
        main.startSize3D = true;
        main.startSizeX = new ParticleSystem.MinMaxCurve(0.12f * podiumScale, 0.2f * podiumScale);
        main.startSizeY = new ParticleSystem.MinMaxCurve(0.06f * podiumScale, 0.1f * podiumScale);
        main.startSizeZ = 1f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.maxParticles = 1500;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        Gradient palette = new Gradient();
        palette.SetKeys(
            new[]
            {
                new GradientColorKey(MenuUi.Red, 0f), new GradientColorKey(Gold, 0.25f), new GradientColorKey(Color.white, 0.5f),
                new GradientColorKey(new Color(0.2f, 0.6f, 1f), 0.75f), new GradientColorKey(new Color(0.3f, 0.9f, 0.4f), 1f)
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        main.startColor = new ParticleSystem.MinMaxGradient(palette) { mode = ParticleSystemGradientMode.RandomColor };

        ParticleSystem.EmissionModule emission = confetti.emission;
        emission.rateOverTime = 110f;

        ParticleSystem.ShapeModule shape = confetti.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(width * 2.6f, 0.2f, depth * 2.2f);

        ParticleSystem.RotationOverLifetimeModule spin = confetti.rotationOverLifetime;
        spin.enabled = true;
        spin.z = new ParticleSystem.MinMaxCurve(-4f, 4f);

        ParticleSystem.NoiseModule noise = confetti.noise;
        noise.enabled = true;
        noise.strength = 0.6f * podiumScale;
        noise.frequency = 0.4f;

        ParticleSystemRenderer renderer = confettiObject.GetComponent<ParticleSystemRenderer>();
        Material material = new Material(shader) { name = "Confeti" };
        createdMaterials.Add(material);
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;

        confetti.Simulate(3f, true, true);
        confetti.Play();
    }

    private void BuildCamera()
    {
        Camera previous = Camera.main;
        foreach (Camera camera in FindObjectsByType<Camera>())
        {
            camera.enabled = false;
        }

        foreach (AudioListener listener in FindObjectsByType<AudioListener>())
        {
            listener.enabled = false;
        }

        foreach (CarFollowCamera follow in FindObjectsByType<CarFollowCamera>())
        {
            follow.enabled = false;
        }

        GameObject cameraObject = new GameObject("CamaraPodio") { tag = "MainCamera" };
        cameraObject.transform.SetParent(podiumRoot.transform, false);
        podiumCamera = cameraObject.AddComponent<Camera>();
        podiumCamera.fieldOfView = 40f;
        podiumCamera.nearClipPlane = 0.1f;
        podiumCamera.farClipPlane = 1500f;
        podiumCamera.clearFlags = CameraClearFlags.Skybox;
        if (previous != null)
        {
            podiumCamera.allowHDR = previous.allowHDR;
        }

        UniversalAdditionalCameraData data = podiumCamera.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
        cameraObject.AddComponent<AudioListener>();
        AnimatePodium();
    }

    private void AnimatePodium()
    {
        if (podiumCamera == null)
        {
            return;
        }

        // La cámara se acerca al principio y luego se mece despacio de un lado a otro.
        // El podio queda en el centro, entre los paneles de arriba y los botones de abajo.
        float t = phaseTime;
        float approach = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 3.5f));
        float yaw = Mathf.Sin(t * 0.22f) * 16f;
        float distance = Mathf.Lerp(34f, 23f, approach) * podiumScale;
        float height = Mathf.Lerp(9f, 5.5f, approach) * podiumScale;
        // Con la tabla larga (muchos coches) el podio se aparta un poco a la izquierda.
        float shift = results.Count > 4 ? 4.5f * podiumScale * approach : 0f;
        Vector3 lookAt = podiumCenter + new Vector3(0f, 2.4f * podiumScale, 0f) + Vector3.right * shift;
        Vector3 offset = Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, height, -distance);
        podiumCamera.transform.position = podiumCenter + offset;
        podiumCamera.transform.rotation = Quaternion.LookRotation(lookAt - podiumCamera.transform.position, Vector3.up);

        foreach (Transform label in nameLabels)
        {
            label.rotation = Quaternion.LookRotation(label.position - podiumCamera.transform.position, Vector3.up);
        }

        if (phase == Phase.Podium && resultsGroup != null)
        {
            resultsGroup.alpha = Mathf.Clamp01((phaseTime - 1.5f) / 0.6f);
            if (phaseTime > 2.1f)
            {
                SetPhase(Phase.Menu, false);
                SetMenuIndex(0);
            }
        }
    }

    private GameObject Primitive(PrimitiveType type, string name, Material material)
    {
        GameObject primitive = GameObject.CreatePrimitive(type);
        primitive.name = name;
        Destroy(primitive.GetComponent<Collider>());
        primitive.transform.SetParent(podiumRoot.transform, false);
        primitive.GetComponent<MeshRenderer>().sharedMaterial = material;
        return primitive;
    }

    private Material LitMaterial(Color color, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        Material material;
        if (shader != null)
        {
            material = new Material(shader);
        }
        else
        {
            // Respaldo: copia de cualquier material del circuito.
            MeshRenderer any = FindAnyObjectByType<MeshRenderer>();
            material = new Material(any != null ? any.sharedMaterial : null);
        }

        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        createdMaterials.Add(material);
        return material;
    }

    private TextMeshPro WorldText(string name, string content, float size, Color color)
    {
        GameObject textObject = new GameObject(name);
        textObject.transform.SetParent(podiumRoot.transform, false);
        TextMeshPro text = textObject.AddComponent<TextMeshPro>();
        text.text = content;
        text.fontSize = size;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.color = color;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(20f, 5f);
        return text;
    }

    // ---------- 3. Resultados y menú ----------
    private void BuildCanvas()
    {
        if (canvasRoot != null)
        {
            return;
        }

        MenuUi.EnsureEventSystem();
        canvasRoot = MenuUi.CreateCanvas("Resultados", 95);

        // Aviso de meta
        bannerPage = MenuUi.CreateRect("Meta", canvasRoot.transform);
        MenuUi.Stretch(bannerPage);
        Image band = MenuUi.CreateImage("Banda", bannerPage, new Color(0f, 0f, 0f, 0.75f));
        MenuUi.Place(band.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 120f), new Vector2(2200f, 300f));
        RawImage checkerTop = MenuUi.CreateRawImage("Cuadros", band.transform, MenuUi.Checker, Color.white);
        MenuUi.Place(checkerTop.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(2200f, 30f), new Vector2(0.5f, 1f));
        checkerTop.uvRect = new Rect(0f, 0f, 2200f / 30f, 1f);
        RawImage checkerBottom = MenuUi.CreateRawImage("Cuadros", band.transform, MenuUi.Checker, Color.white);
        MenuUi.Place(checkerBottom.rectTransform, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(2200f, 30f), new Vector2(0.5f, 0f));
        checkerBottom.uvRect = new Rect(0.5f, 0f, 2200f / 30f, 1f);
        TMP_Text title = MenuUi.CreateText("Titulo", band.transform, "<i>BANDERA A CUADROS</i>", 44f);
        MenuUi.Place(title.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 72f), new Vector2(1200f, 60f));
        title.color = new Color(1f, 1f, 1f, 0.85f);
        title.characterSpacing = 12f;
        bannerPosition = MenuUi.CreateText("Posicion", band.transform, "", 110f);
        MenuUi.Place(bannerPosition.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -12f), new Vector2(1200f, 130f));
        bannerHint = MenuUi.CreateText("Ayuda", band.transform, "", 24f, TextAlignmentOptions.Center, FontStyles.Normal);
        MenuUi.Place(bannerHint.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -98f), new Vector2(1400f, 34f));
        bannerHint.color = new Color(1f, 1f, 1f, 0.8f);
        bannerPage.gameObject.SetActive(false);
    }

    private void BuildResultsPage()
    {
        resultsPage = MenuUi.CreateRect("Resultados", canvasRoot.transform);
        MenuUi.Stretch(resultsPage);
        resultsGroup = resultsPage.gameObject.AddComponent<CanvasGroup>();

        RaceTracker.Entry player = PlayerEntry();
        int position = player != null ? player.Position : 1;
        string headline = position == 1 ? "¡VICTORIA!" : $"{position}º PUESTO";

        // Arriba a la izquierda: resultado del jugador.
        Image headBar = MenuUi.CreateImage("Barra", resultsPage, new Color(0f, 0f, 0f, 0.55f), MenuUi.Slant);
        MenuUi.Place(headBar.rectTransform, new Vector2(0f, 1f), new Vector2(40f, -50f), new Vector2(900f, 190f), new Vector2(0f, 1f));
        TMP_Text head = MenuUi.CreateText("Titular", headBar.transform, $"<i>{headline}</i>", 92f, TextAlignmentOptions.Left);
        MenuUi.Place(head.rectTransform, new Vector2(0f, 1f), new Vector2(70f, -10f), new Vector2(820f, 110f), new Vector2(0f, 1f));
        head.color = position == 1 ? Gold : position == 2 ? Silver : position == 3 ? Bronze : Color.white;
        TMP_Text sub = MenuUi.CreateText("Detalle", headBar.transform, RaceDescription(), 28f, TextAlignmentOptions.Left, FontStyles.Normal);
        MenuUi.Place(sub.rectTransform, new Vector2(0f, 1f), new Vector2(74f, -122f), new Vector2(820f, 44f), new Vector2(0f, 1f));
        sub.color = new Color(1f, 1f, 1f, 0.8f);

        BuildStandingsTable();

        string[] labels = { "CORRER DE NUEVO", "CAMBIAR AJUSTES", "OTRO CIRCUITO", "MENÚ PRINCIPAL" };
        System.Action[] actions = { RestartRace, OpenSettings, ChooseOtherTrack, GoToMainMenu };
        for (int i = 0; i < labels.Length; i++)
        {
            Item item = CreateButton(resultsPage, labels[i], new Vector2(-836f + i * 424f, 136f), new Vector2(400f, 72f), new Vector2(0.5f, 0f), menuItems, Phase.Menu);
            item.Activate = actions[i];
            item.Primary = i == 0;
        }

        TMP_Text hints = MenuUi.CreateText("Ayuda", resultsPage,
            "<color=#FFD21A>← →</color>  elegir        <color=#FFD21A>A</color> / Enter  aceptar", 22f, TextAlignmentOptions.Center, FontStyles.Normal);
        MenuUi.Place(hints.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(900f, 36f), new Vector2(0.5f, 0f));
        hints.color = new Color(1f, 1f, 1f, 0.7f);

        BuildSettingsPage();
    }

    private string RaceDescription()
    {
        string weather = RaceWeather.Instance != null ? RaceWeather.Instance.StateLabel : "";
        string laps = hud.TotalLaps == 1 ? "1 vuelta" : $"{hud.TotalLaps} vueltas";
        return string.IsNullOrEmpty(weather)
            ? $"{hud.CircuitDisplayName.ToUpperInvariant()}   ·   {laps}"
            : $"{hud.CircuitDisplayName.ToUpperInvariant()}   ·   {laps}   ·   {weather}";
    }

    private void BuildStandingsTable()
    {
        // Con muchos coches las filas son más bajas para que la tabla no baje hasta los botones.
        float rowHeight = results.Count <= 4 ? 64f : results.Count <= 7 ? 46f : 38f;
        float rowGap = rowHeight > 50f ? 8f : 4f;
        float font = rowHeight > 50f ? 1f : rowHeight > 40f ? 0.85f : 0.75f;
        int rows = Mathf.Max(1, results.Count);
        float tableHeight = 130f + rows * (rowHeight + rowGap);
        Image table = MenuUi.CreateImage("Clasificacion", resultsPage, new Color(0.03f, 0.035f, 0.05f, 0.88f));
        MenuUi.Place(table.rectTransform, new Vector2(1f, 1f), new Vector2(-50f, -50f), new Vector2(820f, tableHeight), new Vector2(1f, 1f));
        Image stripe = MenuUi.CreateImage("Franja", table.transform, MenuUi.Red);
        MenuUi.Place(stripe.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(820f, 8f), new Vector2(0.5f, 1f));
        TMP_Text title = MenuUi.CreateText("Titulo", table.transform, "<i>CLASIFICACIÓN FINAL</i>", 36f, TextAlignmentOptions.Left);
        MenuUi.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(30f, -22f), new Vector2(700f, 50f), new Vector2(0f, 1f));

        string[] headers = { "POS", "PILOTO", "TIEMPO", "MEJOR V." };
        float[] columns = { 30f, 130f, 430f, 630f };
        for (int c = 0; c < headers.Length; c++)
        {
            TMP_Text header = MenuUi.CreateText("Cabecera", table.transform, headers[c], 20f, TextAlignmentOptions.Left);
            MenuUi.Place(header.rectTransform, new Vector2(0f, 1f), new Vector2(columns[c], -82f), new Vector2(200f, 30f), new Vector2(0f, 1f));
            header.color = new Color(1f, 1f, 1f, 0.5f);
        }

        RaceTracker tracker = hud.Tracker;
        RaceTracker.Entry winner = results.Count > 0 ? results[0] : null;
        for (int i = 0; i < results.Count; i++)
        {
            RaceTracker.Entry entry = results[i];
            float y = -118f - i * (rowHeight + rowGap);
            Color rowColor = entry.IsPlayer ? new Color(0.55f, 0.05f, 0.08f, 0.9f) : new Color(1f, 1f, 1f, 0.06f);
            Image row = MenuUi.CreateImage("Fila", table.transform, rowColor);
            MenuUi.Place(row.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(780f, rowHeight), new Vector2(0.5f, 1f));

            Color positionColor = i == 0 ? Gold : i == 1 ? Silver : i == 2 ? Bronze : new Color(0.3f, 0.3f, 0.35f);
            Image badge = MenuUi.CreateImage("Puesto", row.transform, positionColor, MenuUi.Slant);
            MenuUi.Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(80f, rowHeight * 0.75f), new Vector2(0f, 0.5f));
            TMP_Text number = MenuUi.CreateText("Numero", badge.transform, (i + 1).ToString(), 30f * font);
            MenuUi.Stretch(number.rectTransform);
            number.color = i < 3 ? new Color(0.1f, 0.08f, 0.05f) : Color.white;

            TMP_Text name = MenuUi.CreateText("Nombre", row.transform, entry.Name, 30f * font, TextAlignmentOptions.Left);
            MenuUi.Place(name.rectTransform, new Vector2(0f, 0.5f), new Vector2(110f, 0f), new Vector2(300f, rowHeight), new Vector2(0f, 0.5f));
            name.color = entry.IsPlayer ? MenuUi.Yellow : Color.white;

            TMP_Text time = MenuUi.CreateText("Tiempo", row.transform, TimeText(entry, winner, tracker), 28f * font, TextAlignmentOptions.Left, FontStyles.Normal);
            MenuUi.Place(time.rectTransform, new Vector2(0f, 0.5f), new Vector2(410f, 0f), new Vector2(200f, rowHeight), new Vector2(0f, 0.5f));

            bool fastest = tracker != null && tracker.FastestLapEntry == entry;
            string best = entry.BestLapTime > 0f ? RaceHudController.FormatLapTime(entry.BestLapTime) : "-";
            TMP_Text bestText = MenuUi.CreateText("Mejor", row.transform, best, 28f * font, TextAlignmentOptions.Left, FontStyles.Normal);
            MenuUi.Place(bestText.rectTransform, new Vector2(0f, 0.5f), new Vector2(610f, 0f), new Vector2(170f, rowHeight), new Vector2(0f, 0.5f));
            if (fastest)
            {
                bestText.color = FastestLapPopup.FastestLapColor;
                bestText.fontStyle = FontStyles.Bold;
            }
        }

        if (tracker != null && tracker.FastestLapEntry != null)
        {
            TMP_Text note = MenuUi.CreateText("VueltaRapida", resultsPage,
                $"<color=#{ColorUtility.ToHtmlStringRGB(FastestLapPopup.FastestLapColor)}>■</color>  Vuelta rápida: {tracker.FastestLapEntry.Name}  {RaceHudController.FormatLapTime(tracker.FastestLapTime)}",
                24f, TextAlignmentOptions.Right, FontStyles.Normal);
            MenuUi.Place(note.rectTransform, new Vector2(1f, 1f), new Vector2(-60f, -60f - tableHeight - 12f), new Vector2(800f, 36f), new Vector2(1f, 1f));
            note.color = new Color(1f, 1f, 1f, 0.8f);
        }
    }

    private static string TimeText(RaceTracker.Entry entry, RaceTracker.Entry winner, RaceTracker tracker)
    {
        if (entry == winner)
        {
            return entry.FinishTime > 0f ? RaceHudController.FormatLapTime(entry.FinishTime) : "-";
        }

        if (entry.Finished && winner != null && winner.FinishTime > 0f && entry.FinishTime > 0f)
        {
            return $"+{entry.FinishTime - winner.FinishTime:0.000}";
        }

        // Todavía en pista cuando se cerró la carrera.
        if (tracker != null)
        {
            float gap = tracker.GapToLeader(entry, out int lapsBehind);
            if (lapsBehind > 0)
            {
                return lapsBehind == 1 ? "+1 vuelta" : $"+{lapsBehind} vueltas";
            }

            if (gap > 0f)
            {
                return $"+{gap:0.000}";
            }
        }

        return "En pista";
    }

    private void BuildSettingsPage()
    {
        settingsPage = MenuUi.CreateRect("Ajustes", canvasRoot.transform);
        MenuUi.Stretch(settingsPage);
        Image shade = MenuUi.CreateImage("Fondo", settingsPage, new Color(0f, 0f, 0f, 0.65f), null, true);
        MenuUi.Stretch(shade.rectTransform);
        Image panel = MenuUi.CreateImage("Panel", settingsPage, MenuUi.Panel);
        MenuUi.Place(panel.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(820f, 700f));
        Image stripe = MenuUi.CreateImage("Franja", panel.transform, MenuUi.Red);
        MenuUi.Place(stripe.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(820f, 8f), new Vector2(0.5f, 1f));
        TMP_Text title = MenuUi.CreateText("Titulo", panel.transform, "<i>AJUSTES DE CARRERA</i>", 44f, TextAlignmentOptions.Left);
        MenuUi.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(50f, -30f), new Vector2(700f, 60f), new Vector2(0f, 1f));

        string[] labels = { "VUELTAS", "CLIMA", "DIFICULTAD", "RIVALES", "SALIDA" };
        System.Action<int>[] changes =
        {
            d => GameSettings.RaceLaps = Mathf.Clamp(GameSettings.RaceLaps + d, 1, 20),
            d => GameSettings.RaceWeatherChoice = (GameSettings.RaceWeatherChoice + d + GripMainMenu.WeatherNames.Length) % GripMainMenu.WeatherNames.Length,
            d => GameSettings.RaceDifficulty = (GameSettings.RaceDifficulty + d + GripMainMenu.DifficultyNames.Length) % GripMainMenu.DifficultyNames.Length,
            d => GameSettings.RaceOpponents = Mathf.Clamp(GameSettings.RaceOpponents + d, 1, GameSettings.MaxOpponents),
            d => GameSettings.RaceGridStart = (GameSettings.RaceGridStart + d + GripMainMenu.GridStartNames.Length) % GripMainMenu.GridStartNames.Length
        };
        for (int i = 0; i < labels.Length; i++)
        {
            Item item = CreateButton(panel.rectTransform, labels[i], new Vector2(60f, 250f - i * 78f), new Vector2(700f, 68f), new Vector2(0f, 0.5f), settingsItems, Phase.Settings);
            item.Change = changes[i];
            item.Activate = () => item.Change(1);
            item.Value = MenuUi.CreateText("Valor", item.Rect, "", 32f, TextAlignmentOptions.Center);
            MenuUi.Place(item.Value.rectTransform, new Vector2(0f, 0.5f), new Vector2(480f, 0f), new Vector2(340f, 70f));
        }

        Item go = CreateButton(panel.rectTransform, "CORRER", new Vector2(60f, -150f), new Vector2(700f, 88f), new Vector2(0f, 0.5f), settingsItems, Phase.Settings);
        go.Primary = true;
        go.Label.fontSize = 44f;
        go.Activate = RestartWithNewSettings;
        Item back = CreateButton(panel.rectTransform, "VOLVER", new Vector2(60f, -256f), new Vector2(300f, 56f), new Vector2(0f, 0.5f), settingsItems, Phase.Settings);
        back.Label.fontSize = 28f;
        back.Activate = CloseSettings;
        settingsPage.gameObject.SetActive(false);
    }

    private Item CreateButton(RectTransform parent, string label, Vector2 position, Vector2 size, Vector2 anchor, List<Item> list, Phase owner)
    {
        Image background = MenuUi.CreateImage("Boton " + label, parent, MenuUi.Button, MenuUi.Slant, true);
        MenuUi.Place(background.rectTransform, anchor, position, size, new Vector2(0f, 1f));
        Item item = new Item { Background = background, Rect = background.rectTransform, BasePosition = position };
        item.Label = MenuUi.CreateText("Texto", item.Rect, "<i>" + label + "</i>", Mathf.Min(36f, size.y * 0.46f), TextAlignmentOptions.Left);
        MenuUi.Place(item.Label.rectTransform, new Vector2(0f, 0.5f), new Vector2(40f, 0f), new Vector2(size.x - 60f, size.y), new Vector2(0f, 0.5f));

        int index = list.Count;
        MenuPointerTarget pointer = background.gameObject.AddComponent<MenuPointerTarget>();
        pointer.Entered = () =>
        {
            if (phase == owner)
            {
                if (owner == Phase.Menu) SetMenuIndex(index); else SetSettingsIndex(index);
            }
        };
        pointer.Clicked = eventData =>
        {
            if (phase != owner)
            {
                return;
            }

            if (item.Change != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(item.Rect, eventData.position, eventData.pressEventCamera, out Vector2 local))
            {
                item.Change(local.x < 480f ? -1 : 1);
                RefreshSettings();
                return;
            }

            item.Activate?.Invoke();
        };
        list.Add(item);
        return item;
    }

    private void UpdateResultsInput()
    {
        if (phase != Phase.Menu && phase != Phase.Settings)
        {
            return;
        }

        List<Item> items = phase == Phase.Menu ? menuItems : settingsItems;
        int index = phase == Phase.Menu ? menuIndex : settingsIndex;
        Vector2Int direction = MenuInput.Direction();
        int step = phase == Phase.Menu ? (direction.x != 0 ? direction.x : -direction.y) : -direction.y;
        if (step != 0 && (phase == Phase.Menu || direction.y != 0))
        {
            int next = (index + step + items.Count) % items.Count;
            if (phase == Phase.Menu) SetMenuIndex(next); else SetSettingsIndex(next);
        }
        else if (direction.x != 0 && items[index].Change != null)
        {
            items[index].Change(direction.x);
            RefreshSettings();
        }

        if (MenuInput.Submit())
        {
            items[index].Activate?.Invoke();
            RefreshSettings();
        }
        else if (MenuInput.Back() && phase == Phase.Settings)
        {
            CloseSettings();
        }
    }

    private void SetMenuIndex(int index)
    {
        menuIndex = index;
        Highlight(menuItems, menuIndex, new Vector2(0f, 10f));
    }

    private void SetSettingsIndex(int index)
    {
        settingsIndex = index;
        Highlight(settingsItems, settingsIndex, new Vector2(20f, 0f));
    }

    private static void Highlight(List<Item> items, int selected, Vector2 nudge)
    {
        for (int i = 0; i < items.Count; i++)
        {
            Item item = items[i];
            bool on = i == selected;
            item.Background.color = on ? MenuUi.Red : item.Primary ? new Color(0.5f, 0.04f, 0.07f, 0.95f) : MenuUi.Button;
            item.Label.color = on || item.Primary ? Color.white : new Color(1f, 1f, 1f, 0.75f);
            item.Rect.anchoredPosition = item.BasePosition + (on ? nudge : Vector2.zero);
        }
    }

    private void OpenSettings()
    {
        SetPhase(Phase.Settings, false);
        settingsPage.gameObject.SetActive(true);
        RefreshSettings();
        SetSettingsIndex(5);
    }

    private void CloseSettings()
    {
        settingsPage.gameObject.SetActive(false);
        SetPhase(Phase.Menu, false);
        SetMenuIndex(menuIndex);
    }

    private void RefreshSettings()
    {
        if (settingsItems.Count < 5)
        {
            return;
        }

        settingsItems[0].Value.text = $"◄  {GameSettings.RaceLaps}  ►";
        settingsItems[1].Value.text = $"◄  {GripMainMenu.WeatherNames[Mathf.Clamp(GameSettings.RaceWeatherChoice, 0, GripMainMenu.WeatherNames.Length - 1)]}  ►";
        settingsItems[2].Value.text = $"◄  {GripMainMenu.DifficultyNames[Mathf.Clamp(GameSettings.RaceDifficulty, 0, GripMainMenu.DifficultyNames.Length - 1)]}  ►";
        settingsItems[3].Value.text = $"◄  {GameSettings.RaceOpponents}  ►";
        settingsItems[4].Value.text = $"◄  {GripMainMenu.GridStartNames[Mathf.Clamp(GameSettings.RaceGridStart, 0, GripMainMenu.GridStartNames.Length - 1)]}  ►";
    }

    private void RestartRace() => LoadScene(SceneManager.GetActiveScene().name);

    private void RestartWithNewSettings()
    {
        GameSettings.MarkRaceLaunchedFromMenu();
        LoadScene(SceneManager.GetActiveScene().name);
    }

    private void ChooseOtherTrack()
    {
        GripMainMenu.OpenTrackSelectOnStart = true;
        LoadScene(mainMenuSceneName);
    }

    private void GoToMainMenu() => LoadScene(mainMenuSceneName);

    private void LoadScene(string sceneName)
    {
        if (phase == Phase.Loading)
        {
            return;
        }

        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"RaceResults: la escena '{sceneName}' no está en Build Settings.", this);
            return;
        }

        SetPhase(Phase.Loading, false);
        PlayerPrefs.Save();
        Time.timeScale = 1f;
        SceneManager.LoadScene(sceneName);
    }

    private void SetPhase(Phase next, bool resetTime = true)
    {
        phase = next;
        if (resetTime)
        {
            phaseTime = 0f;
        }
    }
}
