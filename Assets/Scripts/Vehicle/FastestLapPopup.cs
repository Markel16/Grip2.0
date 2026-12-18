using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Aviso de vuelta rápida estilo F1: un cartel morado arriba en el centro que entra, se queda unos segundos y se va.
// Lo crea RaceHudController y lo llama cada vez que alguien mejora la vuelta rápida de la carrera.
[DisallowMultipleComponent]
public sealed class FastestLapPopup : MonoBehaviour
{
    public static readonly Color FastestLapColor = new Color(0.66f, 0.27f, 1f);

    [SerializeField, Min(0.5f)] private float visibleSeconds = 3.5f;
    [SerializeField, Min(0.05f)] private float slideSeconds = 0.3f;

    private GameObject root;
    private RectTransform banner;
    private CanvasGroup group;
    private TMP_Text nameText;
    private TMP_Text timeText;
    private Image stripe;
    private TMP_Text stripeTitle;
    private float timer = -1f;

    public void Show(string driverName, float lapTime, bool isPlayer)
    {
        if (root == null)
        {
            Build();
        }

        stripe.color = FastestLapColor;
        stripeTitle.text = "VUELTA\nRÁPIDA";
        nameText.lineSpacing = 0f;
        nameText.rectTransform.offsetMax = new Vector2(-170f, 0f);
        nameText.text = driverName;
        timeText.text = RaceHudController.FormatLapTime(lapTime);
        root.SetActive(true);
        timer = 0f;
        Animate();
    }

    // Mismo cartel para otros avisos (el tiempo: "EMPIEZA A LLOVER"...): título en la franja de color, mensaje y una
    // línea pequeña debajo con el consejo.
    public void ShowMessage(string title, string message, string detail, Color color)
    {
        if (root == null)
        {
            Build();
        }

        stripe.color = color;
        stripeTitle.text = title;
        nameText.rectTransform.offsetMax = new Vector2(-18f, 0f);
        nameText.lineSpacing = -6f;
        nameText.text = string.IsNullOrEmpty(detail)
            ? message
            : $"{message}\n<size=66%><color=#{ColorUtility.ToHtmlStringRGB(color)}>{detail}</color></size>";
        timeText.text = "";
        root.SetActive(true);
        timer = 0f;
        Animate();
    }

    private void Update()
    {
        if (timer < 0f || root == null)
        {
            return;
        }

        // Tiempo sin escalar: si se pausa la carrera el cartel no se queda congelado a medias.
        if (!PauseMenu.IsPaused)
        {
            timer += Time.unscaledDeltaTime;
        }

        Animate();
        if (timer >= visibleSeconds + slideSeconds * 2f)
        {
            timer = -1f;
            root.SetActive(false);
        }
    }

    private void Animate()
    {
        float appear = Mathf.Clamp01(timer / slideSeconds);
        float disappear = Mathf.Clamp01((timer - slideSeconds - visibleSeconds) / slideSeconds);
        float shown = Mathf.SmoothStep(0f, 1f, appear) * (1f - Mathf.SmoothStep(0f, 1f, disappear));
        group.alpha = shown;
        banner.anchoredPosition = new Vector2(0f, Mathf.Lerp(80f, -14f, shown));
    }

    private void OnDestroy()
    {
        if (root != null)
        {
            Destroy(root);
        }
    }

    private void Build()
    {
        // Canvas propio arriba del todo, para que no lo tape el HUD (que se oculta con el semáforo) ni otras pantallas.
        root = new GameObject("AvisoVueltaRapida", typeof(RectTransform));
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 45;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject bannerObject = new GameObject("Cartel", typeof(RectTransform));
        bannerObject.transform.SetParent(root.transform, false);
        banner = (RectTransform)bannerObject.transform;
        banner.anchorMin = new Vector2(0.5f, 1f);
        banner.anchorMax = new Vector2(0.5f, 1f);
        banner.pivot = new Vector2(0.5f, 1f);
        // Estrecho y pegado arriba para no tapar los paneles de las esquinas.
        banner.sizeDelta = new Vector2(540f, 72f);
        group = bannerObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        Image background = bannerObject.AddComponent<Image>();
        background.color = new Color(0.06f, 0.04f, 0.1f, 0.92f);
        background.raycastTarget = false;

        // Franja morada a la izquierda con el título, como en la tele.
        stripe = CreateImage("Franja", banner, FastestLapColor);
        stripe.rectTransform.anchorMin = new Vector2(0f, 0f);
        stripe.rectTransform.anchorMax = new Vector2(0f, 1f);
        stripe.rectTransform.pivot = new Vector2(0f, 0.5f);
        stripe.rectTransform.sizeDelta = new Vector2(170f, 0f);
        stripeTitle = CreateText("Titulo", stripe.rectTransform, "VUELTA\nRÁPIDA", 24f, Color.white, TextAlignmentOptions.Center);
        stripeTitle.fontStyle = FontStyles.Bold | FontStyles.Italic;
        stripeTitle.lineSpacing = -16f;

        nameText = CreateText("Piloto", banner, "", 30f, Color.white, TextAlignmentOptions.Left);
        nameText.fontStyle = FontStyles.Bold;
        nameText.rectTransform.offsetMin = new Vector2(188f, 0f);
        nameText.rectTransform.offsetMax = new Vector2(-170f, 0f);

        timeText = CreateText("Tiempo", banner, "", 32f, FastestLapColor, TextAlignmentOptions.Right);
        timeText.fontStyle = FontStyles.Bold;
        timeText.rectTransform.offsetMin = new Vector2(330f, 0f);
        timeText.rectTransform.offsetMax = new Vector2(-18f, 0f);

        root.SetActive(false);
    }

    private static Image CreateImage(string objectName, RectTransform parent, Color color)
    {
        GameObject imageObject = new GameObject(objectName, typeof(RectTransform));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TMP_Text CreateText(string objectName, RectTransform parent, string content, float size, Color color, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform));
        textObject.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)textObject.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
        {
            text.font = TMP_Settings.defaultFontAsset;
        }

        text.text = content;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        return text;
    }
}
