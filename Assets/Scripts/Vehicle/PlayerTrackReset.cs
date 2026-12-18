using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Botón para volver a la pista: coloca el coche del jugador en el centro de la pista, en el último punto por el que
// iba bien (sobre el asfalto y de pie), mirando hacia delante y parado. Durante unos segundos es un fantasma
// (CarGhost) para no molestar ni chocar con quien venga por detrás. Si el coche se queda fuera de pista o atascado,
// sale un aviso abajo con el botón. RaceHudController lo añade solo al coche del jugador.
[DisallowMultipleComponent]
public sealed class PlayerTrackReset : MonoBehaviour
{
    [SerializeField] private Key resetKey = Key.R;
    [Tooltip("Botón Select / View / Share del mando (Start ya abre la pausa).")]
    [SerializeField] private bool useGamepadSelectButton = true;
    [Tooltip("Segundos que el coche es transparente y atraviesa a los demás después de volver a la pista.")]
    [SerializeField, Min(0f)] private float ghostSeconds = 3f;
    [SerializeField, Min(0f)] private float cooldownSeconds = 1.5f;
    [Tooltip("Metros hacia atrás desde el último punto bueno, para no reaparecer justo donde se salió.")]
    [SerializeField, Min(0f)] private float metersBack = 4f;
    [Tooltip("Muestra el aviso del botón cuando el coche está fuera de pista o atascado.")]
    [SerializeField] private bool showHint = true;

    private ArcadeCarController car;
    private Rigidbody body;
    private RacingLine line;
    private PitStopManager pitStop;
    private int searchIndex = -1;
    private int lastGoodIndex = -1;
    private float lastGoodTime;
    private float slowTimer;
    private float lastResetTime = -100f;
    private GameObject hintRoot;
    private CanvasGroup hintGroup;

    private void Awake()
    {
        car = GetComponent<ArcadeCarController>();
        body = GetComponent<Rigidbody>();
    }

    private void Start()
    {
        line = RaceTracker.FindReliableLine();
        pitStop = FindAnyObjectByType<PitStopManager>();
    }

    private void FixedUpdate()
    {
        if (line == null || line.Count < 3 || car == null)
        {
            return;
        }

        Vector3 position = transform.position;
        searchIndex = searchIndex < 0 ? line.FindClosestIndex(position) : line.FindClosestIndex(position, searchIndex, 4, 25);
        if (FlatDistance(line.GetPoint(searchIndex), position) > 22f)
        {
            searchIndex = line.FindClosestIndex(position);
        }

        bool upright = Vector3.Angle(transform.up, Vector3.up) < 30f;
        if (upright && car.AnyWheelOnGround && IsOnAsphalt(searchIndex, position))
        {
            lastGoodIndex = searchIndex;
            lastGoodTime = Time.time;
        }
        else if (InPitLane())
        {
            // El pit lane no es la trazada, pero no es "fuera de pista": el aviso no sale al salir de boxes.
            lastGoodTime = Time.time;
        }

        bool racing = !car.IsRaceStartHeld && !car.IsPitStopHeld && !InPitLane();
        slowTimer = racing && car.CurrentSpeedKph < 4f ? slowTimer + Time.fixedDeltaTime : 0f;
    }

    private void Update()
    {
        bool pressed = (Keyboard.current != null && Keyboard.current[resetKey].wasPressedThisFrame)
            || (useGamepadSelectButton && Gamepad.current != null && Gamepad.current.selectButton.wasPressedThisFrame);
        if (pressed && CanReset())
        {
            ResetToTrack();
        }

        UpdateHint();
    }

    public bool CanReset()
    {
        return line != null && car != null && body != null
            && !PauseMenu.IsPaused && Time.timeScale > 0f
            && !car.IsRaceStartHeld && !car.IsPitStopHeld
            && !InPitLane()
            && Time.time - lastResetTime >= cooldownSeconds;
    }

    // En el pit lane (y en el box) no se vuelve a la pista: el coche está donde tiene que estar aunque no sea asfalto de la trazada.
    private bool InPitLane()
    {
        return pitStop != null && pitStop.IsPlayerInPitLane;
    }

    public void ResetToTrack()
    {
        int index = lastGoodIndex >= 0 ? lastGoodIndex : searchIndex;
        if (index < 0)
        {
            index = line.FindClosestIndex(transform.position);
        }

        index = line.Wrap(index - Mathf.RoundToInt(metersBack / Mathf.Max(0.1f, line.PointSpacing)));

        // Centro de la pista en ese punto (la trazada va por dentro o por fuera según la curva).
        Vector3 point = line.GetPoint(index);
        float centerOffset = (line.GetRightRoom(index) - line.GetLeftRoom(index)) * 0.5f;
        Vector3 center = point + line.GetRight(index) * centerOffset;
        center.y = GroundHeight(center, point.y);

        Vector3 direction = line.GetPoint(index + 1) - line.GetPoint(index - 1);
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
        {
            direction = Vector3.forward;
        }

        // El modelo puede no mirar hacia su eje Z: se gira para que el morro (WorldForward) quede hacia delante.
        Vector3 localForward = transform.InverseTransformDirection(car.WorldForward);
        localForward.y = 0f;
        if (localForward.sqrMagnitude < 0.0001f)
        {
            localForward = Vector3.forward;
        }

        Quaternion rotation = Quaternion.LookRotation(direction.normalized) * Quaternion.Inverse(Quaternion.LookRotation(localForward.normalized));
        Vector3 spawn = center + Vector3.up * 1f;

        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.position = spawn;
        body.rotation = rotation;
        transform.SetPositionAndRotation(spawn, rotation);

        CarGhost.Begin(car, ghostSeconds);
        lastResetTime = Time.time;
        searchIndex = index;
        lastGoodIndex = index;
        lastGoodTime = Time.time;
        slowTimer = 0f;
    }

    // Altura del asfalto en ese punto: de todo lo que hay debajo (y encima, como el pórtico de salida o un puente),
    // la superficie más cercana a la altura de la trazada. Antes el coche podía quedarse encima del pórtico.
    private static float GroundHeight(Vector3 position, float trackHeight)
    {
        float best = trackHeight;
        float bestDifference = float.MaxValue;
        Vector3 from = new Vector3(position.x, trackHeight + 2.5f, position.z);
        foreach (RaycastHit hit in Physics.RaycastAll(from, Vector3.down, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.attachedRigidbody != null || hit.normal.y < 0.7f)
            {
                continue;
            }

            float difference = Mathf.Abs(hit.point.y - trackHeight);
            if (difference < bestDifference)
            {
                bestDifference = difference;
                best = hit.point.y;
            }
        }

        return best;
    }

    private bool IsOnAsphalt(int index, Vector3 position)
    {
        Vector3 offset = position - line.GetPoint(index);
        if (Mathf.Abs(offset.y) > 3f)
        {
            return false;
        }

        float lateral = Vector3.Dot(offset, line.GetRight(index));
        return lateral <= line.GetRightRoom(index) + 1f && lateral >= -line.GetLeftRoom(index) - 1f;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        return new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }

    // ---------- Aviso ----------

    private void UpdateHint()
    {
        if (!showHint)
        {
            return;
        }

        // Fuera de pista y lento (no al pasar por el pit lane o al cortar una curva a fondo), o atascado.
        bool offTrack = lastGoodIndex >= 0 && Time.time - lastGoodTime > 2f && car.CurrentSpeedKph < 30f;
        bool stuck = slowTimer > 2.5f;
        bool visible = CanReset() && (offTrack || stuck) && !CarGhost.IsGhost(body);
        if (hintRoot == null)
        {
            if (!visible)
            {
                return;
            }

            BuildHint();
        }

        float target = visible ? 1f : 0f;
        hintGroup.alpha = Mathf.MoveTowards(hintGroup.alpha, target, Time.unscaledDeltaTime * 4f);
        hintRoot.SetActive(hintGroup.alpha > 0.001f || visible);
    }

    private void OnDestroy()
    {
        if (hintRoot != null)
        {
            Destroy(hintRoot);
        }
    }

    private void BuildHint()
    {
        hintRoot = new GameObject("AvisoVolverAPista", typeof(RectTransform));
        Canvas canvas = hintRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        CanvasScaler scaler = hintRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject panel = new GameObject("Aviso", typeof(RectTransform));
        panel.transform.SetParent(hintRoot.transform, false);
        RectTransform rect = (RectTransform)panel.transform;
        rect.anchorMin = new Vector2(0.5f, 0f);
        rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(0f, 150f);
        rect.sizeDelta = new Vector2(520f, 56f);
        hintGroup = panel.AddComponent<CanvasGroup>();
        hintGroup.alpha = 0f;
        hintGroup.blocksRaycasts = false;
        hintGroup.interactable = false;
        Image background = panel.AddComponent<Image>();
        background.color = new Color(0.04f, 0.05f, 0.08f, 0.8f);
        background.raycastTarget = false;

        GameObject textObject = new GameObject("Texto", typeof(RectTransform));
        textObject.transform.SetParent(panel.transform, false);
        RectTransform textRect = (RectTransform)textObject.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(12f, 0f);
        textRect.offsetMax = new Vector2(-12f, 0f);
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        string keyName = resetKey.ToString().ToUpperInvariant();
        text.text = useGamepadSelectButton
            ? $"<b>{keyName}</b>  /  <b>SELECT</b>   Volver a la pista"
            : $"<b>{keyName}</b>   Volver a la pista";
        text.fontSize = 28f;
        text.color = Color.white;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
    }
}
