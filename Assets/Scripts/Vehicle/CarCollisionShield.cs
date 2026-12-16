using System.Collections.Generic;
using UnityEngine;

// "Escudo" entre coches: los coches no chocan físicamente entre ellos (eso hacía que se montaran uno encima del otro
// y salieran disparados). En su lugar, cada coche lleva la silueta de su malla vista desde arriba, cortada en franjas
// a lo largo del coche ("lamas" redondeadas). Así las ruedas son anchas y el chasis entre ellas estrecho, y el morro
// de otro coche puede meterse en ese hueco. Cuando dos siluetas se tocan se empujan con un rebote controlado,
// solo en horizontal. ArcadeCarController lo añade solo a todos los coches. Desactivarlo devuelve los choques normales.
[DisallowMultipleComponent]
public sealed class CarCollisionShield : MonoBehaviour
{
    private struct Slat
    {
        public Vector3 localA;
        public Vector3 localB;
        public float radius;
        public Vector3 worldA;
        public Vector3 worldB;
    }

    private static readonly List<CarCollisionShield> Shields = new List<CarCollisionShield>();
    private static readonly Dictionary<long, float> BounceTargets = new Dictionary<long, float>();
    private static float lastSolvedTime = -1f;
    private static int nextShieldId;

    [Header("Forma (se calcula sola con las mallas del coche)")]
    [Tooltip("Largo de cada franja de la silueta (metros). Más pequeño = más preciso.")]
    [SerializeField, Range(0.1f, 1f)] private float sliceLength = 0.25f;
    [Tooltip("Margen extra alrededor de la malla, en metros.")]
    [SerializeField, Range(-0.2f, 0.5f)] private float padding = 0.04f;
    [Tooltip("Si se marca, se usa un tamaño manual (una sola cápsula) en vez de medir las mallas.")]
    [SerializeField] private bool useManualSize;
    [Tooltip("Largo y ancho del escudo (metros), solo con Use Manual Size.")]
    [SerializeField] private Vector2 manualLengthAndWidth = new Vector2(3.6f, 2f);

    [Header("Rebote")]
    [Tooltip("0 = se quedan pegados, 1 = rebote total. Un toque arcade: 0,3–0,5.")]
    [SerializeField, Range(0f, 1f)] private float bounce = 0.4f;
    [Tooltip("Lo rápido que se separan si se han metido uno dentro del otro (por segundo).")]
    [SerializeField, Min(0f)] private float separationStrength = 6f;
    [Tooltip("Velocidad máxima (m/s) a la que se separan dos coches metidos uno dentro del otro.")]
    [SerializeField, Min(0f)] private float maximumSeparationSpeed = 3f;
    [Tooltip("Roce entre los coches al rozarse de lado (0 = resbalan, 1 = se frenan mucho).")]
    [SerializeField, Range(0f, 1f)] private float sideFriction = 0.15f;
    [Tooltip("Cuánto hace girar el golpe al coche (0 = nada; 1 = como un choque real). Poco = no trompea.")]
    [SerializeField, Range(0f, 1f)] private float spinFromHits = 0.25f;
    [Tooltip("Cambio de velocidad máximo por paso de física (m/s). El rebote se reparte en varios pasos para que no dé un tirón seco.")]
    [SerializeField, Min(0.5f)] private float maximumBumpPerStep = 3f;

    private readonly List<Slat> slats = new List<Slat>();
    private int shieldId;
    private Rigidbody body;
    private Collider[] colliders = System.Array.Empty<Collider>();
    private Vector3 localCenter;
    private float boundingRadius;
    private Vector3 worldCenter;
    private bool measuredFromTriangles;

    public int SlatCount => slats.Count;
    public bool MeasuredFromTriangles => measuredFromTriangles;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Shields.Clear();
        BounceTargets.Clear();
        lastSolvedTime = -1f;
    }

    private static long PairKey(CarCollisionShield a, CarCollisionShield b)
    {
        return ((long)a.shieldId << 32) | (uint)b.shieldId;
    }

    private void Awake()
    {
        shieldId = ++nextShieldId;
        body = GetComponentInParent<Rigidbody>();
        RecalculateShape();
    }

    private void Start()
    {
        // Otra vez al empezar, por si algún script ha recolocado el modelo visual en su Awake.
        RecalculateShape();
    }

    private void OnEnable()
    {
        colliders = GetComponentsInChildren<Collider>(true);
        foreach (CarCollisionShield other in Shields)
        {
            SetCollisionsIgnored(other, true);
        }

        Shields.Add(this);
    }

    private void OnDisable()
    {
        Shields.Remove(this);
        foreach (CarCollisionShield other in Shields)
        {
            SetCollisionsIgnored(other, false);
        }
    }

    // ---------- Forma ----------

    // Vuelve a medir el escudo (por ejemplo si se cambia el modelo del coche en juego).
    public void RecalculateShape()
    {
        slats.Clear();
        Transform reference = ReferenceTransform;
        List<Vector2> triangles = useManualSize ? null : CollectFootprintTriangles(reference, out measuredFromTriangles);
        if (triangles == null || triangles.Count < 3 || !BuildSlats(triangles))
        {
            measuredFromTriangles = false;
            BuildManualCapsule();
        }

        // Círculo que envuelve todo, para descartar rápido los coches lejanos.
        Vector3 min = Vector3.one * float.MaxValue;
        Vector3 max = Vector3.one * float.MinValue;
        foreach (Slat slat in slats)
        {
            min = Vector3.Min(min, Vector3.Min(slat.localA, slat.localB));
            max = Vector3.Max(max, Vector3.Max(slat.localA, slat.localB));
        }

        localCenter = (min + max) * 0.5f;
        boundingRadius = 0f;
        foreach (Slat slat in slats)
        {
            boundingRadius = Mathf.Max(boundingRadius,
                Vector3.Distance(slat.localA, localCenter) + slat.radius,
                Vector3.Distance(slat.localB, localCenter) + slat.radius);
        }
    }

    private Transform ReferenceTransform => body != null ? body.transform : transform;

    // Triángulos de todas las mallas visibles, vistos desde arriba (x, z) en el espacio del coche.
    // Si una malla no se puede leer (Read/Write desactivado en el modelo), se usa la caja de esa pieza.
    private List<Vector2> CollectFootprintTriangles(Transform reference, out bool allFromTriangles)
    {
        List<Vector2> result = new List<Vector2>();
        allFromTriangles = true;
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer))
            {
                continue;
            }

            Mesh mesh = renderer is SkinnedMeshRenderer skinned
                ? skinned.sharedMesh
                : renderer.GetComponent<MeshFilter>() != null ? renderer.GetComponent<MeshFilter>().sharedMesh : null;
            if (mesh == null)
            {
                continue;
            }

            Matrix4x4 toCar = reference.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            if (mesh.isReadable)
            {
                Vector3[] vertices = mesh.vertices;
                int[] indices = mesh.triangles;
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    result.Add(Flat2(toCar.MultiplyPoint3x4(vertices[indices[i]])));
                    result.Add(Flat2(toCar.MultiplyPoint3x4(vertices[indices[i + 1]])));
                    result.Add(Flat2(toCar.MultiplyPoint3x4(vertices[indices[i + 2]])));
                }
            }
            else
            {
                allFromTriangles = false;
                Bounds bounds = mesh.bounds;
                Vector2[] corners = new Vector2[4];
                for (int i = 0; i < 4; i++)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f, 0f, (i & 2) == 0 ? -1f : 1f));
                    corners[i] = Flat2(toCar.MultiplyPoint3x4(corner));
                }

                result.Add(corners[0]); result.Add(corners[1]); result.Add(corners[3]);
                result.Add(corners[0]); result.Add(corners[3]); result.Add(corners[2]);
            }
        }

        return result;
    }

    // Corta la silueta en franjas a lo largo del coche y guarda, en cada una, de dónde a dónde llega de ancho.
    private bool BuildSlats(List<Vector2> triangles)
    {
        Vector2 min = Vector2.one * float.MaxValue;
        Vector2 max = Vector2.one * float.MinValue;
        foreach (Vector2 point in triangles)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }

        // Las franjas van a lo largo del lado más largo (así vale aunque el modelo esté girado).
        bool alongZ = max.y - min.y >= max.x - min.x;
        float uMin = alongZ ? min.y : min.x;
        float length = alongZ ? max.y - min.y : max.x - min.x;
        if (length < 0.05f)
        {
            return false;
        }

        int count = Mathf.Clamp(Mathf.CeilToInt(length / Mathf.Max(0.05f, sliceLength)), 3, 40);
        float step = length / count;
        float[] wMin = new float[count];
        float[] wMax = new float[count];
        for (int i = 0; i < count; i++)
        {
            wMin[i] = float.MaxValue;
            wMax[i] = float.MinValue;
        }

        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            Vector2 p0 = ToUW(triangles[t], alongZ);
            Vector2 p1 = ToUW(triangles[t + 1], alongZ);
            Vector2 p2 = ToUW(triangles[t + 2], alongZ);
            float triMin = Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x));
            float triMax = Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x));
            int first = Mathf.Clamp(Mathf.FloorToInt((triMin - uMin) / step), 0, count - 1);
            int last = Mathf.Clamp(Mathf.FloorToInt((triMax - uMin) / step), 0, count - 1);
            for (int s = first; s <= last; s++)
            {
                float s0 = uMin + s * step;
                float s1 = s0 + step;
                AddClippedRange(p0, p1, p2, s0, s1, ref wMin[s], ref wMax[s]);
            }
        }

        float radius = step * 0.5f + padding;
        for (int s = 0; s < count; s++)
        {
            if (wMin[s] > wMax[s])
            {
                continue;
            }

            float u = uMin + (s + 0.5f) * step;
            // Los extremos redondeados de la lama caen justo en el borde de la malla (más el margen).
            float from = wMin[s] + step * 0.5f;
            float to = wMax[s] - step * 0.5f;
            if (from > to)
            {
                from = to = (wMin[s] + wMax[s]) * 0.5f;
            }

            slats.Add(new Slat
            {
                localA = FromUW(u, from, alongZ),
                localB = FromUW(u, to, alongZ),
                radius = radius
            });
        }

        return slats.Count > 0;
    }

    // Ancho del trozo de triángulo que cae dentro de la franja [s0, s1].
    private static void AddClippedRange(Vector2 p0, Vector2 p1, Vector2 p2, float s0, float s1, ref float wMin, ref float wMax)
    {
        AddPointIfInside(p0, s0, s1, ref wMin, ref wMax);
        AddPointIfInside(p1, s0, s1, ref wMin, ref wMax);
        AddPointIfInside(p2, s0, s1, ref wMin, ref wMax);
        AddEdgeCrossings(p0, p1, s0, s1, ref wMin, ref wMax);
        AddEdgeCrossings(p1, p2, s0, s1, ref wMin, ref wMax);
        AddEdgeCrossings(p2, p0, s0, s1, ref wMin, ref wMax);
    }

    private static void AddPointIfInside(Vector2 p, float s0, float s1, ref float wMin, ref float wMax)
    {
        if (p.x >= s0 && p.x <= s1)
        {
            wMin = Mathf.Min(wMin, p.y);
            wMax = Mathf.Max(wMax, p.y);
        }
    }

    private static void AddEdgeCrossings(Vector2 a, Vector2 b, float s0, float s1, ref float wMin, ref float wMax)
    {
        if (Mathf.Approximately(a.x, b.x))
        {
            return;
        }

        foreach (float cut in new[] { s0, s1 })
        {
            float t = (cut - a.x) / (b.x - a.x);
            if (t >= 0f && t <= 1f)
            {
                float w = Mathf.Lerp(a.y, b.y, t);
                wMin = Mathf.Min(wMin, w);
                wMax = Mathf.Max(wMax, w);
            }
        }
    }

    private void BuildManualCapsule()
    {
        float length = Mathf.Max(0.2f, manualLengthAndWidth.x) + padding * 2f;
        float width = Mathf.Max(0.2f, manualLengthAndWidth.y) + padding * 2f;
        float radius = width * 0.5f;
        float half = Mathf.Max(0f, length * 0.5f - radius);
        slats.Add(new Slat { localA = new Vector3(0f, 0f, -half), localB = new Vector3(0f, 0f, half), radius = radius });
    }

    private static Vector2 Flat2(Vector3 value) => new Vector2(value.x, value.z);
    private static Vector2 ToUW(Vector2 xz, bool alongZ) => alongZ ? new Vector2(xz.y, xz.x) : xz;
    private static Vector3 FromUW(float u, float w, bool alongZ) => alongZ ? new Vector3(w, 0f, u) : new Vector3(u, 0f, w);

    // ---------- Choques ----------

    private void SetCollisionsIgnored(CarCollisionShield other, bool ignore)
    {
        if (other == null || other == this)
        {
            return;
        }

        foreach (Collider mine in colliders)
        {
            foreach (Collider theirs in other.colliders)
            {
                if (mine != null && theirs != null)
                {
                    Physics.IgnoreCollision(mine, theirs, ignore);
                }
            }
        }
    }

    private void UpdateWorldShape()
    {
        Transform reference = ReferenceTransform;
        Matrix4x4 toWorld = body != null
            ? Matrix4x4.TRS(body.position, body.rotation, reference.lossyScale)
            : reference.localToWorldMatrix;
        worldCenter = Flat(toWorld.MultiplyPoint3x4(localCenter));
        for (int i = 0; i < slats.Count; i++)
        {
            Slat slat = slats[i];
            slat.worldA = Flat(toWorld.MultiplyPoint3x4(slat.localA));
            slat.worldB = Flat(toWorld.MultiplyPoint3x4(slat.localB));
            slats[i] = slat;
        }
    }

    // Distancia entre las dos siluetas (negativa si se meten una en otra). Útil para depurar.
    public float GapTo(CarCollisionShield other)
    {
        UpdateWorldShape();
        other.UpdateWorldShape();
        return Closest(this, other, out _, out _, out _, out _);
    }

    private void FixedUpdate()
    {
        // Todas las parejas se resuelven una vez por paso de física, desde el primer escudo que llegue.
        if (Mathf.Approximately(lastSolvedTime, Time.fixedTime))
        {
            return;
        }

        lastSolvedTime = Time.fixedTime;
        foreach (CarCollisionShield shield in Shields)
        {
            shield.UpdateWorldShape();
        }

        for (int i = 0; i < Shields.Count; i++)
        {
            for (int j = i + 1; j < Shields.Count; j++)
            {
                Solve(Shields[i], Shields[j]);
            }
        }
    }

    // Busca las dos lamas más metidas una en otra (o las más cercanas). Devuelve la distancia libre entre ellas.
    private static float Closest(CarCollisionShield a, CarCollisionShield b,
        out Vector3 onA, out Vector3 onB, out float radiusA, out float radiusB)
    {
        float bestGap = float.MaxValue;
        onA = onB = Vector3.zero;
        radiusA = radiusB = 0f;
        foreach (Slat slatA in a.slats)
        {
            foreach (Slat slatB in b.slats)
            {
                ClosestPointsOnSegments(slatA.worldA, slatA.worldB, slatB.worldA, slatB.worldB, out Vector3 pa, out Vector3 pb);
                float gap = (pb - pa).magnitude - slatA.radius - slatB.radius;
                if (gap < bestGap)
                {
                    bestGap = gap;
                    onA = pa;
                    onB = pb;
                    radiusA = slatA.radius;
                    radiusB = slatB.radius;
                }
            }
        }

        return bestGap;
    }

    private static void Solve(CarCollisionShield a, CarCollisionShield b)
    {
        Rigidbody bodyA = a.body;
        Rigidbody bodyB = b.body;
        if (bodyA == null || bodyB == null || bodyA == bodyB || a.slats.Count == 0 || b.slats.Count == 0)
        {
            return;
        }

        // Un coche en modo fantasma (acaba de volver a la pista) atraviesa a los demás.
        if (CarGhost.IsGhost(bodyA) || CarGhost.IsGhost(bodyB))
        {
            BounceTargets.Remove(PairKey(a, b));
            return;
        }

        // Hasta este margen antes de tocarse ya se mira si se acercan, para empezar a frenar el golpe un instante antes.
        const float lookAhead = 0.8f;

        // Descarte rápido con los círculos que envuelven cada coche.
        Vector3 centerDelta = b.worldCenter - a.worldCenter;
        float maxReach = a.boundingRadius + b.boundingRadius + lookAhead;
        if (centerDelta.sqrMagnitude > maxReach * maxReach)
        {
            BounceTargets.Remove(PairKey(a, b));
            return;
        }

        // Todo en el plano horizontal: el escudo nunca empuja hacia arriba ni hacia abajo.
        float gap = Closest(a, b, out Vector3 onA, out Vector3 onB, out float radiusA, out float radiusB);
        if (gap >= lookAhead)
        {
            BounceTargets.Remove(PairKey(a, b));
            return;
        }

        Vector3 delta = onB - onA;
        float distance = delta.magnitude;
        Vector3 normal = distance > 0.001f ? delta / distance
            : (centerDelta.sqrMagnitude > 0.0001f ? centerDelta.normalized : Flat(bodyA.transform.right).normalized);
        float penetration = -gap;
        Vector3 contact = (onA + normal * radiusA + onB - normal * radiusB) * 0.5f;
        contact.y = (bodyA.worldCenterOfMass.y + bodyB.worldCenterOfMass.y) * 0.5f;

        float inverseMassA = bodyA.isKinematic ? 0f : 1f / bodyA.mass;
        float inverseMassB = bodyB.isKinematic ? 0f : 1f / bodyB.mass;
        float inverseMassSum = inverseMassA + inverseMassB;
        if (inverseMassSum <= 0f)
        {
            return;
        }

        Vector3 relativeVelocity = Flat(bodyB.GetPointVelocity(contact) - bodyA.GetPointVelocity(contact));
        float approachSpeed = Vector3.Dot(relativeVelocity, normal);

        float bounceValue = (a.bounce + b.bounce) * 0.5f;
        float separationRate = (a.separationStrength + b.separationStrength) * 0.5f;
        float maxSeparation = (a.maximumSeparationSpeed + b.maximumSeparationSpeed) * 0.5f;
        float maxStep = Mathf.Min(a.maximumBumpPerStep, b.maximumBumpPerStep);

        // Aún no se tocan: solo se actúa si, al ritmo que se acercan y repartiendo el rebote en varios pasos,
        // ya no daría tiempo a pararlos antes del contacto.
        if (penetration < 0f)
        {
            float closing = -approachSpeed;
            float stepsToStop = closing * (1f + bounceValue) / maxStep;
            if (closing <= 0f || -penetration > closing * Time.fixedDeltaTime * (stepsToStop + 1f))
            {
                return;
            }
        }

        // Rebote si se acercan, más un empujón suave para separarlos si se han metido uno dentro del otro.
        float targetSpeed = penetration > 0f ? Mathf.Min(penetration * separationRate, maxSeparation) : 0f;
        // El rebote se calcula con la velocidad del primer instante del golpe y se recuerda mientras dura,
        // porque al repartirlo en varios pasos la velocidad de acercamiento va bajando.
        long pairKey = PairKey(a, b);
        BounceTargets.TryGetValue(pairKey, out float bounceTarget);
        if (approachSpeed < 0f)
        {
            bounceTarget = Mathf.Max(bounceTarget, -approachSpeed * bounceValue);
        }

        if (approachSpeed >= bounceTarget)
        {
            BounceTargets.Remove(pairKey);
            bounceTarget = 0f;
        }
        else
        {
            BounceTargets[pairKey] = bounceTarget;
        }

        float normalImpulse = 0f;
        if (approachSpeed < targetSpeed || approachSpeed < bounceTarget)
        {
            float desired = Mathf.Max(bounceTarget, targetSpeed);
            normalImpulse = (desired - approachSpeed) / inverseMassSum;
            // Sin tirones: como mucho maxStep de cambio de velocidad por paso en el coche más ligero.
            normalImpulse = Mathf.Min(normalImpulse, maxStep / Mathf.Max(inverseMassA, inverseMassB));
        }

        // Roce de lado, limitado como un rozamiento normal.
        Vector3 tangentVelocity = relativeVelocity - normal * approachSpeed;
        float friction = (a.sideFriction + b.sideFriction) * 0.5f;
        Vector3 tangentImpulse = -tangentVelocity * (friction / inverseMassSum);
        float maxTangent = friction * Mathf.Abs(normalImpulse) * 2f;
        if (tangentImpulse.magnitude > maxTangent)
        {
            tangentImpulse = tangentImpulse.normalized * maxTangent;
        }

        Vector3 impulse = normal * normalImpulse + tangentImpulse;
        if (impulse.sqrMagnitude < 1e-8f)
        {
            return;
        }

        ApplyImpulse(bodyA, -impulse, contact, a.spinFromHits);
        ApplyImpulse(bodyB, impulse, contact, b.spinFromHits);
    }

    private static void ApplyImpulse(Rigidbody target, Vector3 impulse, Vector3 contact, float spin)
    {
        if (target.isKinematic)
        {
            return;
        }

        target.AddForce(impulse, ForceMode.Impulse);
        if (spin <= 0f)
        {
            return;
        }

        // Solo giro sobre el eje vertical (guiñada): nunca vuelca el coche.
        Vector3 lever = Flat(contact - target.worldCenterOfMass);
        float yawImpulse = Vector3.Cross(lever, impulse).y * spin;
        target.AddTorque(Vector3.up * yawImpulse, ForceMode.Impulse);
    }

    private static Vector3 Flat(Vector3 value)
    {
        value.y = 0f;
        return value;
    }

    private static void ClosestPointsOnSegments(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2)
    {
        Vector3 d1 = q1 - p1;
        Vector3 d2 = q2 - p2;
        Vector3 r = p1 - p2;
        float a = Vector3.Dot(d1, d1);
        float e = Vector3.Dot(d2, d2);
        float f = Vector3.Dot(d2, r);
        float s;
        float t;
        if (a <= 1e-6f && e <= 1e-6f)
        {
            c1 = p1;
            c2 = p2;
            return;
        }

        if (a <= 1e-6f)
        {
            s = 0f;
            t = Mathf.Clamp01(f / e);
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-6f)
            {
                t = 0f;
                s = Mathf.Clamp01(-c / a);
            }
            else
            {
                float b = Vector3.Dot(d1, d2);
                float denominator = a * e - b * b;
                s = denominator > 1e-6f ? Mathf.Clamp01((b * f - c * e) / denominator) : 0f;
                t = (b * s + f) / e;
                if (t < 0f)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = Mathf.Clamp01((b - c) / a);
                }
            }
        }

        c1 = p1 + d1 * s;
        c2 = p2 + d2 * t;
    }

    // En la vista de Escena, al seleccionar el coche se ve la silueta del escudo en azul.
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying)
        {
            body = GetComponentInParent<Rigidbody>();
            RecalculateShape();
        }

        // Cada lama: un rectángulo con las puntas en pico (aproxima sus extremos redondeados).
        Transform reference = ReferenceTransform;
        Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.9f);
        foreach (Slat slat in slats)
        {
            Vector3 a = reference.TransformPoint(slat.localA);
            Vector3 b = reference.TransformPoint(slat.localB);
            Vector3 along = (b - a).sqrMagnitude > 1e-6f ? (b - a).normalized : reference.right;
            Vector3 side = Vector3.Cross(Vector3.up, along) * slat.radius;
            Vector3 tipA = a - along * slat.radius;
            Vector3 tipB = b + along * slat.radius;
            Gizmos.DrawLine(a + side, b + side);
            Gizmos.DrawLine(a - side, b - side);
            Gizmos.DrawLine(tipA, a + side);
            Gizmos.DrawLine(tipA, a - side);
            Gizmos.DrawLine(tipB, b + side);
            Gizmos.DrawLine(tipB, b - side);
        }
    }
}
