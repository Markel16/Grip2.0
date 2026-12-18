using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Panel de neumáticos y gasolina estilo tele de F1: el monoplaza visto desde arriba con cada rueda coloreada por su
// desgaste (verde -> amarillo -> rojo, parpadea si está crítica) y su porcentaje al lado, y a la derecha la gasolina
// con una barra. Lo construye RaceHudController dentro del InfoPanel de la escena (ocultando los cuadrados antiguos).
public sealed class TyreFuelHud
{
    private const int FrontLeft = 0;
    private const int FrontRight = 1;
    private const int RearLeft = 2;
    private const int RearRight = 3;

    private static readonly Color BodyColor = new Color(0.72f, 0.76f, 0.84f, 0.9f);
    private static readonly Color CockpitColor = new Color(0.08f, 0.09f, 0.13f, 1f);
    private static readonly Color DimText = new Color(1f, 1f, 1f, 0.65f);

    private readonly Image[] tyres = new Image[4];
    private readonly TMP_Text[] tyreTexts = new TMP_Text[4];
    private readonly float[] wear = new float[4];
    private TMP_Text averageText;
    private Image compoundChip;
    private TMP_Text compoundLetter;
    private TMP_Text compoundName;
    private TMP_Text nextText;
    private string averageLine = "";
    private string temperatureLine = "";
    private TMP_Text fuelValueText;
    private TMP_Text fuelCapacityText;
    private RectTransform fuelFill;
    private Image fuelFillImage;
    private RectTransform tyreBlock;
    private RectTransform fuelBlock;
    private RectTransform panel;
    private TMP_FontAsset font;

    private Color freshColor;
    private Color wornColor;
    private Color criticalColor;
    private float wornThreshold;
    private float criticalThreshold;

    public void Build(RectTransform infoPanel, TMP_FontAsset textFont,
        Color fresh, Color worn, Color critical, float wornAt, float criticalAt)
    {
        panel = infoPanel;
        font = textFont;
        freshColor = fresh;
        wornColor = worn;
        criticalColor = critical;
        wornThreshold = wornAt;
        criticalThreshold = criticalAt;

        BuildTyreBlock();
        BuildFuelBlock();
        FitToPanel();
    }

    // Wear en % (0 = nuevo, 100 = gastado). Orden: delantera izq., delantera dcha., trasera izq., trasera dcha.
    public void SetTyres(float frontLeft, float frontRight, float rearLeft, float rearRight)
    {
        wear[FrontLeft] = frontLeft;
        wear[FrontRight] = frontRight;
        wear[RearLeft] = rearLeft;
        wear[RearRight] = rearRight;

        // Parpadeo de las ruedas críticas (con tiempo sin escalar para que siga en pausa).
        bool blinkOn = Mathf.Repeat(Time.unscaledTime, 0.8f) < 0.5f;
        for (int i = 0; i < 4; i++)
        {
            float ratio = Mathf.Clamp01(wear[i] / 100f);
            Color color = WearColor(ratio);
            if (ratio >= criticalThreshold && !blinkOn)
            {
                color = Color.Lerp(color, Color.black, 0.55f);
            }

            tyres[i].color = color;
            tyreTexts[i].color = WearColor(ratio);
            tyreTexts[i].text = $"{wear[i]:F0}%";
        }

        float average = (frontLeft + frontRight + rearLeft + rearRight) * 0.25f;
        averageLine = $"Desgaste <b>{average:F0}%</b>";
        averageText.text = averageLine + temperatureLine;
        FitToPanel();
    }

    // Neumático puesto (chip de color como en la tele), temperatura y los de la próxima parada.
    public void SetCompound(TyreCompound compound, TyreCompound next, float temperatureC, int temperatureState)
    {
        Color color = TyreCompounds.Color(compound);
        compoundChip.color = color;
        compoundLetter.text = TyreCompounds.Letter(compound);
        compoundLetter.color = compound == TyreCompound.Hard ? new Color(0.1f, 0.1f, 0.12f) : Color.white;
        compoundName.text = TyreCompounds.Name(compound);
        compoundName.color = color;

        Color nextColor = TyreCompounds.Color(next);
        nextText.text = next == compound
            ? $"Boxes: <color=#{ColorUtility.ToHtmlStringRGB(nextColor)}>{TyreCompounds.Name(next)}</color>  <size=80%>(T)</size>"
            : $"Boxes: <b><color=#{ColorUtility.ToHtmlStringRGB(nextColor)}>{TyreCompounds.Name(next)}</color></b>  <size=80%>(T)</size>";

        // Azul = fríos, verde = bien, rojo = demasiado calientes.
        Color temperatureColor = temperatureState < 0 ? new Color(0.45f, 0.7f, 1f)
            : temperatureState > 0 ? criticalColor : freshColor;
        temperatureLine = $"   <color=#{ColorUtility.ToHtmlStringRGB(temperatureColor)}><b>{temperatureC:F0}°C</b></color>";
        averageText.text = averageLine + temperatureLine;
    }

    public void SetFuel(float remaining, float capacity)
    {
        float ratio = capacity > 0f ? Mathf.Clamp01(remaining / capacity) : 0f;
        fuelValueText.text = $"{remaining:F1} L";
        fuelCapacityText.text = $"de {capacity:F1} L";
        fuelFill.anchorMax = new Vector2(ratio, 1f);
        Color color = ratio < 0.1f ? criticalColor : ratio < 0.25f ? wornColor : Color.white;
        fuelFillImage.color = color;
        fuelValueText.color = ratio < 0.25f ? color : Color.white;
    }

    // Verde hasta el umbral de gastada, pasa a amarillo y luego a rojo al acercarse a crítica.
    private Color WearColor(float ratio)
    {
        if (ratio >= criticalThreshold)
        {
            return criticalColor;
        }

        if (ratio >= wornThreshold)
        {
            float t = Mathf.InverseLerp(wornThreshold, criticalThreshold, ratio);
            return Color.Lerp(wornColor, criticalColor, t * t);
        }

        float toWorn = Mathf.InverseLerp(wornThreshold * 0.5f, wornThreshold, ratio);
        return Color.Lerp(freshColor, wornColor, toWorn);
    }

    // Los bloques tienen tamaño fijo en píxeles: si el panel es más bajo (otra resolución) se encogen para caber.
    private void FitToPanel()
    {
        if (panel == null)
        {
            return;
        }

        Rect rect = panel.rect;
        float scale = Mathf.Clamp(Mathf.Min(rect.height / 245f, rect.width / 700f), 0.4f, 1f);
        tyreBlock.localScale = new Vector3(scale, scale, 1f);
        fuelBlock.localScale = new Vector3(scale, scale, 1f);
    }

    private void BuildTyreBlock()
    {
        tyreBlock = CreateRect("Neumaticos", panel);
        tyreBlock.anchorMin = new Vector2(0f, 0.5f);
        tyreBlock.anchorMax = new Vector2(0f, 0.5f);
        tyreBlock.pivot = new Vector2(0f, 0.5f);
        tyreBlock.sizeDelta = new Vector2(330f, 235f);
        tyreBlock.anchoredPosition = new Vector2(18f, 0f);

        // Chip redondo con la letra del neumático (S / H / W) y su nombre, como en la tele.
        compoundChip = Box(tyreBlock, "Compuesto", Vector2.zero, new Vector2(30f, 30f), TyreCompounds.Color(TyreCompound.Soft));
        Place(compoundChip.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -6f), new Vector2(30f, 30f));
        compoundChip.sprite = CircleSprite();
        compoundLetter = CreateText("Letra", compoundChip.rectTransform, "S", 20f, Color.white, TextAlignmentOptions.Center);
        compoundLetter.fontStyle = FontStyles.Bold;
        Fill(compoundLetter.rectTransform);

        TMP_Text title = CreateText("Titulo", tyreBlock, "NEUMÁTICOS", 20f, Color.white, TextAlignmentOptions.Left);
        title.fontStyle = FontStyles.Bold;
        Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(42f, -2f), new Vector2(200f, 24f));
        compoundName = CreateText("Tipo", tyreBlock, "SOFT", 16f, Color.white, TextAlignmentOptions.Left);
        compoundName.fontStyle = FontStyles.Bold;
        Place(compoundName.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(42f, -22f), new Vector2(200f, 20f));

        nextText = CreateText("Proximos", tyreBlock, "", 16f, DimText, TextAlignmentOptions.Right);
        Place(nextText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, -24f), new Vector2(170f, 22f));

        // Monoplaza visto desde arriba (morro hacia arriba), centrado en el bloque.
        RectTransform car = CreateRect("Coche", tyreBlock);
        car.anchorMin = car.anchorMax = new Vector2(0.5f, 0.5f);
        car.pivot = new Vector2(0.5f, 0.5f);
        car.sizeDelta = new Vector2(120f, 170f);
        car.anchoredPosition = new Vector2(0f, -8f);

        Box(car, "AleronDelantero", new Vector2(0f, 74f), new Vector2(98f, 10f), BodyColor);
        Box(car, "Morro", new Vector2(0f, 52f), new Vector2(14f, 40f), BodyColor);
        Box(car, "Monocasco", new Vector2(0f, 4f), new Vector2(30f, 108f), BodyColor);
        Box(car, "Pontones", new Vector2(0f, -10f), new Vector2(64f, 44f), BodyColor);
        Box(car, "Cabina", new Vector2(0f, 18f), new Vector2(16f, 22f), CockpitColor);
        Box(car, "AleronTrasero", new Vector2(0f, -68f), new Vector2(84f, 14f), BodyColor);
        // Brazos de suspensión hacia las ruedas.
        Box(car, "SuspensionDelantera", new Vector2(0f, 40f), new Vector2(84f, 4f), BodyColor);
        Box(car, "SuspensionTrasera", new Vector2(0f, -42f), new Vector2(86f, 4f), BodyColor);

        tyres[FrontLeft] = Box(car, "RuedaDelanteraIzq", new Vector2(-47f, 40f), new Vector2(24f, 38f), freshColor);
        tyres[FrontRight] = Box(car, "RuedaDelanteraDcha", new Vector2(47f, 40f), new Vector2(24f, 38f), freshColor);
        tyres[RearLeft] = Box(car, "RuedaTraseraIzq", new Vector2(-49f, -42f), new Vector2(28f, 42f), freshColor);
        tyres[RearRight] = Box(car, "RuedaTraseraDcha", new Vector2(49f, -42f), new Vector2(28f, 42f), freshColor);

        // Porcentajes por fuera de cada rueda.
        tyreTexts[FrontLeft] = TyreLabel(car, "DesgasteDelIzq", new Vector2(-66f, 40f), TextAlignmentOptions.Right);
        tyreTexts[FrontRight] = TyreLabel(car, "DesgasteDelDcha", new Vector2(66f, 40f), TextAlignmentOptions.Left);
        tyreTexts[RearLeft] = TyreLabel(car, "DesgasteTrasIzq", new Vector2(-70f, -42f), TextAlignmentOptions.Right);
        tyreTexts[RearRight] = TyreLabel(car, "DesgasteTrasDcha", new Vector2(70f, -42f), TextAlignmentOptions.Left);

        averageText = CreateText("DesgasteMedio", tyreBlock, "", 18f, DimText, TextAlignmentOptions.Bottom);
        Place(averageText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 2f), new Vector2(320f, 26f));
    }

    private void BuildFuelBlock()
    {
        fuelBlock = CreateRect("Gasolina", panel);
        fuelBlock.anchorMin = new Vector2(1f, 0.5f);
        fuelBlock.anchorMax = new Vector2(1f, 0.5f);
        fuelBlock.pivot = new Vector2(1f, 0.5f);
        fuelBlock.sizeDelta = new Vector2(290f, 200f);
        fuelBlock.anchoredPosition = new Vector2(-28f, 0f);

        TMP_Text title = CreateText("Titulo", fuelBlock, "GASOLINA", 22f, Color.white, TextAlignmentOptions.TopLeft);
        title.fontStyle = FontStyles.Bold;
        Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -6f), new Vector2(250f, 30f));

        fuelValueText = CreateText("Litros", fuelBlock, "", 46f, Color.white, TextAlignmentOptions.Left);
        fuelValueText.fontStyle = FontStyles.Bold;
        Place(fuelValueText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 14f), new Vector2(290f, 56f));

        fuelCapacityText = CreateText("Capacidad", fuelBlock, "", 18f, DimText, TextAlignmentOptions.Left);
        Place(fuelCapacityText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(2f, -24f), new Vector2(290f, 24f));

        RectTransform bar = CreateRect("Barra", fuelBlock);
        Place(bar, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 26f), new Vector2(290f, 16f));
        Image barBackground = bar.gameObject.AddComponent<Image>();
        barBackground.color = new Color(1f, 1f, 1f, 0.15f);
        barBackground.raycastTarget = false;

        fuelFill = CreateRect("Relleno", bar);
        fuelFill.anchorMin = Vector2.zero;
        fuelFill.anchorMax = Vector2.one;
        fuelFill.pivot = new Vector2(0f, 0.5f);
        fuelFill.offsetMin = Vector2.zero;
        fuelFill.offsetMax = Vector2.zero;
        fuelFillImage = fuelFill.gameObject.AddComponent<Image>();
        fuelFillImage.color = Color.white;
        fuelFillImage.raycastTarget = false;
    }

    private TMP_Text TyreLabel(RectTransform parent, string objectName, Vector2 position, TextAlignmentOptions alignment)
    {
        TMP_Text text = CreateText(objectName, parent, "0%", 22f, freshColor, alignment);
        text.fontStyle = FontStyles.Bold;
        RectTransform rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(alignment == TextAlignmentOptions.Right ? 1f : 0f, 0.5f);
        rect.sizeDelta = new Vector2(70f, 30f);
        rect.anchoredPosition = position;
        return text;
    }

    private static Image Box(RectTransform parent, string objectName, Vector2 position, Vector2 size, Color color)
    {
        RectTransform rect = CreateRect(objectName, parent);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static Sprite circleSprite;

    // Círculo suave hecho en código (los sprites de UI de Unity no siempre van en la build).
    private static Sprite CircleSprite()
    {
        if (circleSprite != null)
        {
            return circleSprite;
        }

        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Circulo", wrapMode = TextureWrapMode.Clamp };
        Color32[] pixels = new Color32[size * size];
        float radius = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = new Vector2(x + 0.5f - radius, y + 0.5f - radius).magnitude;
                byte alpha = (byte)(Mathf.Clamp01(radius - distance) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        circleSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        return circleSprite;
    }

    private static void Fill(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static RectTransform CreateRect(string objectName, Transform parent)
    {
        GameObject child = new GameObject(objectName, typeof(RectTransform));
        child.transform.SetParent(parent, false);
        return (RectTransform)child.transform;
    }

    private TMP_Text CreateText(string objectName, RectTransform parent, string content, float size, Color color, TextAlignmentOptions alignment)
    {
        RectTransform rect = CreateRect(objectName, parent);
        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null)
        {
            text.font = font;
        }

        text.text = content;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        return text;
    }
}
