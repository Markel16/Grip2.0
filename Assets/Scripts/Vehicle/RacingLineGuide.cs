using UnityEngine;

// Ayudas de Opciones que usan la trazada de la IA (solo en el coche del jugador):
//  - Trazada ideal pintada en la pista, por delante del coche: verde = puedes ir así, amarillo = vas más rápido
//    que la velocidad de ese punto (levanta pronto), rojo = frena ya.  "Solo curvas" esconde lo verde.
//  - Frenada asistida: si vas tan rápido que no llegarías a frenar a tiempo para la próxima curva, frena por ti
//    (ligera = solo un poco, completa = lo necesario). Acelerar sigue siendo cosa tuya.
// No cambia la física del coche: solo pide freno a través de ArcadeCarController.BrakeAssistInput.
[DisallowMultipleComponent]
public sealed class RacingLineGuide : MonoBehaviour
{
    [SerializeField, Min(20f)] private float drawAheadMeters = 140f;
    [SerializeField, Min(0.2f)] private float lineWidth = 0.9f;
    [Tooltip("Deceleración que se supone para calcular dónde hay que frenar (m/s²).")]
    [SerializeField, Min(2f)] private float assumedDeceleration = 8f;
    [Tooltip("Más lejos de la trazada que esto (m), no se ayuda: el coche está fuera de la pista o en boxes.")]
    [SerializeField, Min(2f)] private float maximumDistanceFromLine = 12f;

    private static readonly Color Green = new Color(0.15f, 0.95f, 0.35f);
    private static readonly Color Yellow = new Color(1f, 0.82f, 0.1f);
    private static readonly Color Red = new Color(1f, 0.15f, 0.12f);

    private ArcadeCarController car;
    private Rigidbody body;
    private RacingLine line;
    private PitStopManager pitStop;
    private int lineMode;
    private int brakeMode;
    private int index;
    private bool indexValid;
    private float[] surfaceHeights;
    private float[] allowed;

    private Mesh mesh;
    private GameObject lineObject;
    private Vector3[] vertices;
    private Color[] colors;
    private Vector2[] uvs;
    private int[] triangles;
    private int maxPoints;

    public void Configure(int racingLineMode, int brakeAssistMode)
    {
        lineMode = racingLineMode;
        brakeMode = brakeAssistMode;
        if (car != null && brakeMode == 0)
        {
            car.BrakeAssistInput = 0f;
        }

        if (lineObject != null)
        {
            lineObject.SetActive(lineMode > 0);
        }

        enabled = lineMode > 0 || brakeMode > 0;
    }

    private void Awake()
    {
        car = GetComponent<ArcadeCarController>();
        body = GetComponent<Rigidbody>();
    }

    private void Start()
    {
        line = FindReliableLine();
        pitStop = FindAnyObjectByType<PitStopManager>();
        if (line == null || line.Count < 3 || car == null)
        {
            enabled = false;
            return;
        }

        CacheSurfaceHeights();
        BuildMesh();
        lineObject.SetActive(lineMode > 0);
    }

    private void OnDisable()
    {
        if (car != null)
        {
            car.BrakeAssistInput = 0f;
        }

        if (lineObject != null)
        {
            lineObject.SetActive(false);
        }
    }

    private void OnEnable()
    {
        if (lineObject != null)
        {
            lineObject.SetActive(lineMode > 0);
        }
    }

    private void OnDestroy()
    {
        if (lineObject != null)
        {
            Destroy(lineObject);
        }

        if (mesh != null)
        {
            Destroy(mesh);
        }
    }

    private static RacingLine FindReliableLine()
    {
        RacingLine fallback = null;
        foreach (SplineRacingLine spline in FindObjectsByType<SplineRacingLine>())
        {
            if (!spline.isActiveAndEnabled || spline.Line == null || spline.Line.Count < 3)
            {
                continue;
            }

            if (spline.IsReliable)
            {
                return spline.Line;
            }

            fallback ??= spline.Line;
        }

        return fallback != null ? fallback : FindAnyObjectByType<RacingLine>();
    }

    private void FixedUpdate()
    {
        float speed = body != null ? Vector3.Dot(body.linearVelocity, car.WorldForward) : 0f;
        UpdateIndex();
        ComputeAllowedSpeeds(speed);

        float brake = 0f;
        if (brakeMode > 0 && indexValid && speed > 20f / 3.6f && !InPitLane() && !car.IsPitStopHeld && !car.IsRaceStartHeld)
        {
            float minimumAllowed = float.MaxValue;
            for (int i = 0; i < allowed.Length; i++)
            {
                minimumAllowed = Mathf.Min(minimumAllowed, allowed[i]);
            }

            float excess = speed - minimumAllowed;
            brake = brakeMode >= 2
                ? Mathf.Clamp01((excess - 0.5f) / 3f)
                : 0.55f * Mathf.Clamp01((excess - 2f) / 5f);
        }

        car.BrakeAssistInput = brake;
    }

    private void LateUpdate()
    {
        if (lineMode <= 0 || mesh == null)
        {
            return;
        }

        float speed = body != null ? Vector3.Dot(body.linearVelocity, car.WorldForward) : 0f;
        bool show = indexValid && !InPitLane();
        lineObject.SetActive(show);
        if (show)
        {
            RebuildMesh(speed);
        }
    }

    private bool InPitLane() => pitStop != null && pitStop.IsPlayerInPitLane;

    private void UpdateIndex()
    {
        Vector3 position = transform.position;
        index = indexValid
            ? line.FindClosestIndex(position, index, 6, 20)
            : line.FindClosestIndex(position);
        Vector3 point = line.GetPoint(index);
        Vector3 along = line.GetPoint(index + 1) - point;
        bool near = (point - position).sqrMagnitude < maximumDistanceFromLine * maximumDistanceFromLine;
        bool forward = Vector3.Dot(along.normalized, car.WorldForward) > 0.2f;
        indexValid = near && forward;
        if (!near)
        {
            // Se ha perdido: la próxima vez se busca en toda la trazada.
            indexValid = false;
        }
    }

    // Velocidad máxima (m/s) a la que se puede ir AHORA para llegar frenando a cada punto de delante.
    private void ComputeAllowedSpeeds(float currentSpeed)
    {
        int count = PointsAhead();
        if (allowed == null || allowed.Length != count)
        {
            allowed = new float[count];
        }

        float grip = Mathf.Lerp(1f, 0.8f, RaceWeather.CurrentWetness);
        float decel = assumedDeceleration * grip;
        float distance = 0f;
        Vector3 previous = transform.position;
        for (int i = 0; i < count; i++)
        {
            Vector3 point = line.GetPoint(index + i);
            distance += Vector3.Distance(previous, point);
            previous = point;
            float target = line.GetSpeedKph(index + i) / 3.6f * grip;
            allowed[i] = Mathf.Sqrt(target * target + 2f * decel * distance);
        }
    }

    private int PointsAhead()
    {
        return Mathf.Clamp(Mathf.CeilToInt(drawAheadMeters / Mathf.Max(0.5f, line.PointSpacing)), 4, 200);
    }

    private void CacheSurfaceHeights()
    {
        surfaceHeights = new float[line.Count];
        RaycastHit[] hits = new RaycastHit[8];
        for (int i = 0; i < line.Count; i++)
        {
            Vector3 point = line.GetPoint(i);
            float best = point.y;
            float bestDistance = float.MaxValue;
            int hitCount = Physics.RaycastNonAlloc(point + Vector3.up * 3f, Vector3.down, hits, 8f, ~0, QueryTriggerInteraction.Ignore);
            for (int h = 0; h < hitCount; h++)
            {
                if (hits[h].rigidbody != null)
                {
                    continue; // coches
                }

                if (hits[h].distance < bestDistance)
                {
                    bestDistance = hits[h].distance;
                    best = hits[h].point.y;
                }
            }

            surfaceHeights[i] = best;
        }
    }

    private void BuildMesh()
    {
        maxPoints = PointsAhead() + 3;
        vertices = new Vector3[maxPoints * 2];
        colors = new Color[maxPoints * 2];
        uvs = new Vector2[maxPoints * 2];
        triangles = new int[(maxPoints - 1) * 6];
        for (int i = 0; i < maxPoints - 1; i++)
        {
            int v = i * 2;
            int t = i * 6;
            triangles[t] = v;
            triangles[t + 1] = v + 2;
            triangles[t + 2] = v + 1;
            triangles[t + 3] = v + 1;
            triangles[t + 4] = v + 2;
            triangles[t + 5] = v + 3;
        }

        mesh = new Mesh { name = "TrazadaIdeal" };
        mesh.MarkDynamic();
        lineObject = new GameObject("TrazadaIdeal (ayuda)");
        lineObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = lineObject.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Shader shader = Shader.Find("Grip/RacingLine");
        if (shader == null)
        {
            shader = Shader.Find("Sprites/Default");
        }

        renderer.sharedMaterial = new Material(shader);
    }

    private void RebuildMesh(float speed)
    {
        int ahead = Mathf.Min(allowed != null ? allowed.Length : 0, maxPoints - 2);
        int start = -1;
        int count = ahead + 1;
        float travelled = 0f;
        for (int k = 0; k < count; k++)
        {
            int i = index + start + k;
            Vector3 point = line.GetPoint(i);
            point.y = surfaceHeights[line.Wrap(i)] + 0.04f;
            Vector3 right = line.GetRight(i);
            right.y = 0f;
            right = right.sqrMagnitude > 0.001f ? right.normalized : Vector3.right;
            if (k > 0)
            {
                travelled += line.PointSpacing;
            }

            int a = Mathf.Clamp(k + start, 0, allowed.Length - 1);
            float target = line.GetSpeedKph(i) / 3.6f * Mathf.Lerp(1f, 0.8f, RaceWeather.CurrentWetness);
            Color color = speed > allowed[a] - 0.5f ? Red : speed > target + 1f ? Yellow : Green;

            // Aparece suave delante del coche y se desvanece a lo lejos.
            float alpha = Mathf.Clamp01(k / 3f) * Mathf.Clamp01((count - 1 - k) / 12f);
            if (lineMode == 1 && color == Green)
            {
                alpha = 0f;
            }

            color.a = alpha;
            int v = k * 2;
            vertices[v] = point - right * (lineWidth * 0.5f);
            vertices[v + 1] = point + right * (lineWidth * 0.5f);
            colors[v] = color;
            colors[v + 1] = color;
            uvs[v] = new Vector2(0f, travelled);
            uvs[v + 1] = new Vector2(1f, travelled);
        }

        // Lo que sobra se deja sin área en el último punto.
        for (int k = count; k < maxPoints; k++)
        {
            int v = k * 2;
            vertices[v] = vertices[(count - 1) * 2];
            vertices[v + 1] = vertices[(count - 1) * 2 + 1];
            colors[v] = Color.clear;
            colors[v + 1] = Color.clear;
            uvs[v] = uvs[(count - 1) * 2];
            uvs[v + 1] = uvs[(count - 1) * 2 + 1];
        }

        mesh.vertices = vertices;
        mesh.colors = colors;
        mesh.uv = uvs;
        if (mesh.triangles.Length != triangles.Length)
        {
            mesh.triangles = triangles;
        }

        mesh.RecalculateBounds();
    }
}
