using UnityEngine;

// Da vida al pit lane que crea Grip > Circuitos > Mejorar pit lane (GripPitLaneBuilder):
//  - Holograma en el box del jugador: azul mientras no está en boxes, más brillante al entrar al pit lane, verde cuando
//    el coche está dentro del box (ahí tiene que frenar del todo) y casi apagado durante la parada.
//  - Cartel "BOX" que flota y mira a la cámara, y flechas en el suelo que llevan al box.
//  - Piruleta (lollipop): roja durante la parada, verde cuando puede salir.
//  - Mecánicos: se balancean y miran a los lados; los del box del jugador van a las ruedas cuando para y vuelven después.
[DisallowMultipleComponent]
public sealed class GripPitLaneLife : MonoBehaviour
{
    [SerializeField] private PitStopManager manager;

    [Header("Holograma")]
    [SerializeField] private Renderer[] hologram = System.Array.Empty<Renderer>();
    [SerializeField] private Transform boxLabel;
    [SerializeField] private Vector3 boxCenter;
    [SerializeField] private Vector3 boxForward = Vector3.forward;
    [SerializeField] private Vector2 boxHalfSize = new Vector2(1.4f, 2.6f);
    [SerializeField] private Color idleColor = new Color(0.25f, 0.85f, 1.6f);
    [SerializeField] private Color stopColor = new Color(0.35f, 1.6f, 0.45f);

    [Header("Equipo")]
    [SerializeField] private Renderer lollipopSign;
    [SerializeField] private Transform[] idleCrew = System.Array.Empty<Transform>();
    [SerializeField] private Transform[] boxCrew = System.Array.Empty<Transform>();
    [SerializeField] private Vector3[] boxCrewWait = System.Array.Empty<Vector3>();
    [SerializeField] private Vector3[] boxCrewWork = System.Array.Empty<Vector3>();

    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    private ArcadeCarController player;
    private MaterialPropertyBlock block;
    private Vector3[] idleBase;
    private Quaternion[] idleRotation;
    private float[] phase;
    private Vector3 labelBase;
    private float work;
    private Color currentColor;
    private float currentIntensity = 1f;

    public void Configure(PitStopManager pitStopManager, Renderer[] hologramRenderers, Transform label, Vector3 center, Vector3 forward,
        Vector2 halfSize, Renderer sign, Transform[] idle, Transform[] crew, Vector3[] wait, Vector3[] workPositions)
    {
        manager = pitStopManager;
        hologram = hologramRenderers;
        boxLabel = label;
        boxCenter = center;
        boxForward = forward;
        boxHalfSize = halfSize;
        lollipopSign = sign;
        idleCrew = idle;
        boxCrew = crew;
        boxCrewWait = wait;
        boxCrewWork = workPositions;
    }

    private void Start()
    {
        if (manager == null)
        {
            manager = FindAnyObjectByType<PitStopManager>();
        }

        foreach (ArcadeCarController car in FindObjectsByType<ArcadeCarController>())
        {
            if (car.GetComponentInParent<ArcadeWaypointAI>() == null)
            {
                player = car;
                break;
            }
        }

        block = new MaterialPropertyBlock();
        idleBase = new Vector3[idleCrew.Length];
        idleRotation = new Quaternion[idleCrew.Length];
        phase = new float[idleCrew.Length + boxCrew.Length];
        for (int i = 0; i < idleCrew.Length; i++)
        {
            if (idleCrew[i] != null)
            {
                idleBase[i] = idleCrew[i].position;
                idleRotation[i] = idleCrew[i].rotation;
            }
        }

        for (int i = 0; i < phase.Length; i++)
        {
            phase[i] = Random.Range(0f, 100f);
        }

        if (boxLabel != null)
        {
            labelBase = boxLabel.position;
        }

        currentColor = idleColor;
    }

    private void Update()
    {
        float time = Time.time;
        bool stopping = manager != null && manager.IsPlayerStopping;
        bool inLane = manager != null && manager.IsPlayerInPitLane;
        bool inBox = player != null && InsideBox(player.transform.position);

        // Holograma.
        Color targetColor = inBox || stopping ? stopColor : idleColor;
        float targetIntensity = stopping ? 0.12f : inBox ? 1.6f : inLane ? 1.3f + Mathf.Sin(time * 6f) * 0.3f : 0.75f;
        currentColor = Color.Lerp(currentColor, targetColor, 1f - Mathf.Exp(-Time.deltaTime * 8f));
        currentIntensity = Mathf.Lerp(currentIntensity, targetIntensity, 1f - Mathf.Exp(-Time.deltaTime * 6f));
        foreach (Renderer renderer in hologram)
        {
            if (renderer == null)
            {
                continue;
            }

            renderer.GetPropertyBlock(block);
            block.SetColor(ColorId, currentColor);
            block.SetFloat(IntensityId, currentIntensity);
            renderer.SetPropertyBlock(block);
        }

        if (boxLabel != null)
        {
            Camera camera = Camera.main;
            boxLabel.position = labelBase + Vector3.up * (Mathf.Sin(time * 2f) * 0.12f);
            if (camera != null)
            {
                Vector3 look = boxLabel.position - camera.transform.position;
                look.y = 0f;
                if (look.sqrMagnitude > 0.01f)
                {
                    boxLabel.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
                }
            }

            boxLabel.gameObject.SetActive(!stopping);
        }

        // Piruleta.
        if (lollipopSign != null)
        {
            lollipopSign.GetPropertyBlock(block);
            block.SetColor(BaseColorId, stopping ? new Color(0.9f, 0.12f, 0.1f) : new Color(0.15f, 0.85f, 0.25f));
            lollipopSign.SetPropertyBlock(block);
        }

        // Mecánicos esperando: un poco de balanceo y miradas a los lados.
        for (int i = 0; i < idleCrew.Length; i++)
        {
            Transform t = idleCrew[i];
            if (t == null)
            {
                continue;
            }

            float p = phase[i];
            t.position = idleBase[i] + Vector3.up * (Mathf.Abs(Mathf.Sin(time * 1.7f + p)) * 0.04f);
            t.rotation = idleRotation[i] * Quaternion.Euler(0f, Mathf.Sin(time * 0.35f + p) * 25f, Mathf.Sin(time * 1.7f + p) * 2f);
        }

        // Mecánicos del box del jugador: a las ruedas cuando para.
        work = Mathf.MoveTowards(work, stopping ? 1f : 0f, Time.deltaTime * 2.2f);
        float w = work * work * (3f - 2f * work);
        for (int i = 0; i < boxCrew.Length && i < boxCrewWait.Length && i < boxCrewWork.Length; i++)
        {
            Transform t = boxCrew[i];
            if (t == null)
            {
                continue;
            }

            float p = phase[idleCrew.Length + i];
            Vector3 position = Vector3.Lerp(boxCrewWait[i], boxCrewWork[i], w);
            float busy = stopping ? 0.06f : 0.03f;
            t.position = position + Vector3.up * (Mathf.Abs(Mathf.Sin(time * (stopping ? 9f : 1.6f) + p)) * busy);
            Vector3 look = boxCenter - t.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f)
            {
                Quaternion face = Quaternion.LookRotation(look.normalized, Vector3.up);
                Quaternion wait = Quaternion.LookRotation(boxForward, Vector3.up) * Quaternion.Euler(0f, Mathf.Sin(time * 0.4f + p) * 30f, 0f);
                t.rotation = Quaternion.Slerp(wait, face, w);
            }
        }
    }

    private bool InsideBox(Vector3 position)
    {
        Vector3 local = position - boxCenter;
        local.y = 0f;
        Vector3 forward = boxForward;
        forward.y = 0f;
        forward.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, forward);
        return Mathf.Abs(Vector3.Dot(local, side)) <= boxHalfSize.x + 0.6f && Mathf.Abs(Vector3.Dot(local, forward)) <= boxHalfSize.y + 0.8f;
    }
}
