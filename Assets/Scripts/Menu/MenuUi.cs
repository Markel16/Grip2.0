using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// Piezas para montar los menús desde código (menú principal, opciones, pausa) con estilo de carreras.
// Todo el "arte" es provisional y se genera aquí: degradados, bandera a cuadros, botones inclinados...
public static class MenuUi
{
    public static readonly Color Red = new Color(0.9f, 0.08f, 0.12f);
    public static readonly Color DarkRed = new Color(0.45f, 0.02f, 0.05f);
    public static readonly Color Panel = new Color(0.05f, 0.055f, 0.07f, 0.92f);
    public static readonly Color Button = new Color(0.1f, 0.11f, 0.14f, 0.92f);
    public static readonly Color Text = new Color(0.96f, 0.96f, 0.97f);
    public static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);
    public static readonly Color Yellow = new Color(1f, 0.82f, 0.1f);

    private static Sprite whiteSprite;
    private static Sprite slantSprite;
    private static Sprite circleSprite;
    private static Texture2D checkerTexture;
    private static Texture2D streakTexture;

    // ---------- Texturas generadas ----------
    public static Sprite White
    {
        get
        {
            if (whiteSprite == null)
            {
                Texture2D texture = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                Color32[] pixels = new Color32[16];
                for (int i = 0; i < pixels.Length; i++)
                {
                    pixels[i] = new Color32(255, 255, 255, 255);
                }

                texture.SetPixels32(pixels);
                texture.Apply();
                whiteSprite = Sprite.Create(texture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(1, 1, 1, 1));
            }

            return whiteSprite;
        }
    }

    // Paralelogramo (lados inclinados) con bordes suaves: los botones y etiquetas "de carreras".
    public static Sprite Slant
    {
        get
        {
            if (slantSprite == null)
            {
                const int width = 128;
                const int height = 64;
                const float slant = 18f;
                Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.wrapMode = TextureWrapMode.Clamp;
                Color32[] pixels = new Color32[width * height];
                for (int y = 0; y < height; y++)
                {
                    float shift = slant * (y / (float)(height - 1));
                    for (int x = 0; x < width; x++)
                    {
                        float left = x - shift;
                        float right = (width - 1 - slant + shift) - x;
                        float alpha = Mathf.Clamp01(Mathf.Min(left, right) + 0.5f);
                        pixels[y * width + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                    }
                }

                texture.SetPixels32(pixels);
                texture.Apply();
                // Bordes de 9-slice: los extremos inclinados no se estiran.
                slantSprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0,
                    SpriteMeshType.FullRect, new Vector4(slant + 4f, 0f, slant + 4f, 0f));
            }

            return slantSprite;
        }
    }

    public static Sprite Circle
    {
        get
        {
            if (circleSprite == null)
            {
                const int size = 64;
                Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                Color32[] pixels = new Color32[size * size];
                float radius = size * 0.5f - 1f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size * 0.5f, size * 0.5f));
                        float alpha = Mathf.Clamp01(radius - distance + 0.5f);
                        pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                    }
                }

                texture.SetPixels32(pixels);
                texture.Apply();
                circleSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            }

            return circleSprite;
        }
    }

    public static Texture2D Checker
    {
        get
        {
            if (checkerTexture == null)
            {
                checkerTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Repeat
                };
                Color32 white = new Color32(235, 235, 235, 255);
                Color32 black = new Color32(18, 18, 20, 255);
                checkerTexture.SetPixels32(new[] { white, black, black, white });
                checkerTexture.Apply();
            }

            return checkerTexture;
        }
    }

    // Raya de velocidad: transparente en los extremos, blanca en el centro.
    public static Texture2D Streak
    {
        get
        {
            if (streakTexture == null)
            {
                const int width = 128;
                streakTexture = new Texture2D(width, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int x = 0; x < width; x++)
                {
                    float t = x / (float)(width - 1);
                    float alpha = Mathf.Pow(Mathf.Sin(t * Mathf.PI), 2f) * t;
                    streakTexture.SetPixel(x, 0, new Color(1f, 1f, 1f, alpha));
                }

                streakTexture.Apply();
            }

            return streakTexture;
        }
    }

    // Degradado vertical (arriba -> abajo).
    public static Texture2D Gradient(Color top, Color bottom, int height = 256)
    {
        Texture2D texture = new Texture2D(1, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < height; y++)
        {
            texture.SetPixel(0, y, Color.Lerp(bottom, top, y / (float)(height - 1)));
        }

        texture.Apply();
        return texture;
    }

    // Asfalto: ruido muy oscuro (se pinta encima del fondo con algo de transparencia).
    public static Texture2D Asphalt(int size = 256)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
        System.Random random = new System.Random(7);
        Color32[] pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            int value = random.Next(0, 34);
            pixels[i] = new Color32((byte)value, (byte)value, (byte)value, 255);
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    // ---------- Creación de elementos ----------
    public static GameObject CreateCanvas(string name, int sortingOrder)
    {
        GameObject root = new GameObject(name, typeof(RectTransform));
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root.AddComponent<GraphicRaycaster>();
        return root;
    }

    public static RectTransform CreateRect(string name, Transform parent)
    {
        GameObject gameObject = new GameObject(name, typeof(RectTransform));
        gameObject.transform.SetParent(parent, false);
        return (RectTransform)gameObject.transform;
    }

    public static Image CreateImage(string name, Transform parent, Color color, Sprite sprite = null, bool raycast = false)
    {
        GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.sprite = sprite;
        if (sprite != null && sprite.border != Vector4.zero)
        {
            image.type = Image.Type.Sliced;
        }

        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    public static RawImage CreateRawImage(string name, Transform parent, Texture texture, Color color)
    {
        GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(RawImage));
        imageObject.transform.SetParent(parent, false);
        RawImage image = imageObject.GetComponent<RawImage>();
        image.texture = texture;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    public static TMP_Text CreateText(string name, Transform parent, string content, float size,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center, FontStyles style = FontStyles.Bold)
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
        text.fontStyle = style;
        text.color = Text;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        return text;
    }

    public static void Stretch(RectTransform rect, float inset = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
    }

    public static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size, Vector2? pivot = null)
    {
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot ?? new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    public static EventSystem EnsureEventSystem()
    {
        if (EventSystem.current != null)
        {
            return EventSystem.current;
        }

        EventSystem existing = Object.FindAnyObjectByType<EventSystem>();
        if (existing != null)
        {
            return existing;
        }

        GameObject eventSystemObject = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        return eventSystemObject.GetComponent<EventSystem>();
    }
}

// Entrada de los menús con teclado y mando, con repetición al mantener (funciona con el juego en pausa).
public static class MenuInput
{
    private static float repeatTimer;
    private static Vector2Int heldDirection;
    private static int lastFrame = -1;
    private static Vector2Int frameDirection;

    // Dirección pulsada este frame (x: izquierda/derecha, y: arriba/abajo). Repite si se mantiene.
    public static Vector2Int Direction()
    {
        if (lastFrame == Time.frameCount)
        {
            return frameDirection;
        }

        lastFrame = Time.frameCount;
        Vector2Int raw = RawDirection();
        frameDirection = Vector2Int.zero;
        if (raw == Vector2Int.zero)
        {
            heldDirection = Vector2Int.zero;
        }
        else if (raw != heldDirection)
        {
            heldDirection = raw;
            frameDirection = raw;
            repeatTimer = 0.38f;
        }
        else
        {
            repeatTimer -= Time.unscaledDeltaTime;
            if (repeatTimer <= 0f)
            {
                frameDirection = raw;
                repeatTimer = 0.09f;
            }
        }

        return frameDirection;
    }

    private static Vector2Int RawDirection()
    {
        Vector2 value = Vector2.zero;
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.upArrowKey.isPressed || keyboard.wKey.isPressed) value.y += 1f;
            if (keyboard.downArrowKey.isPressed || keyboard.sKey.isPressed) value.y -= 1f;
            if (keyboard.leftArrowKey.isPressed || keyboard.aKey.isPressed) value.x -= 1f;
            if (keyboard.rightArrowKey.isPressed || keyboard.dKey.isPressed) value.x += 1f;
        }

        Gamepad pad = Gamepad.current;
        if (pad != null)
        {
            Vector2 stick = pad.leftStick.ReadValue();
            Vector2 dpad = pad.dpad.ReadValue();
            value += dpad;
            if (stick.magnitude > 0.55f)
            {
                value += stick;
            }
        }

        // Solo una dirección a la vez (la más fuerte).
        if (Mathf.Abs(value.x) > Mathf.Abs(value.y))
        {
            return new Vector2Int(value.x > 0.3f ? 1 : value.x < -0.3f ? -1 : 0, 0);
        }

        return new Vector2Int(0, value.y > 0.3f ? 1 : value.y < -0.3f ? -1 : 0);
    }

    public static bool Submit()
    {
        Keyboard keyboard = Keyboard.current;
        Gamepad pad = Gamepad.current;
        return (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame))
            || (pad != null && pad.buttonSouth.wasPressedThisFrame);
    }

    public static bool Back()
    {
        Keyboard keyboard = Keyboard.current;
        Gamepad pad = Gamepad.current;
        return (keyboard != null && (keyboard.escapeKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame))
            || (pad != null && pad.buttonEast.wasPressedThisFrame);
    }

    // -1 = pestaña / circuito anterior (Q, LB), 1 = siguiente (E, RB).
    public static int Tab()
    {
        Keyboard keyboard = Keyboard.current;
        Gamepad pad = Gamepad.current;
        if ((keyboard != null && keyboard.qKey.wasPressedThisFrame) || (pad != null && pad.leftShoulder.wasPressedThisFrame))
        {
            return -1;
        }

        if ((keyboard != null && keyboard.eKey.wasPressedThisFrame) || (pad != null && pad.rightShoulder.wasPressedThisFrame))
        {
            return 1;
        }

        return 0;
    }
}

