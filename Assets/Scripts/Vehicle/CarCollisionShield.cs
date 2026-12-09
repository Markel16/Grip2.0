using System.Collections.Generic;
using UnityEngine;

// "Escudo" entre coches: los coches no chocan físicamente entre ellos (eso hacía que se montaran uno encima del otro
// y salieran disparados). En su lugar, cada coche tiene una cápsula horizontal que se calcula sola a partir de sus
// mallas visibles, y cuando dos cápsulas se tocan se empujan con un rebote controlado, solo en horizontal.
// ArcadeCarController lo añade solo a todos los coches. Desactivar el componente devuelve los choques normales.
[DisallowMultipleComponent]
public sealed class CarCollisionShield : MonoBehaviour
{
    private static readonly List<CarCollisionShield> Shields = new List<CarCollisionShield>();
    private static readonly Dictionary<long, float> BounceTargets = new Dictionary<long, float>();
    private static float lastSolvedTime = -1f;

    [Header("Forma (se calcula sola con las mallas del coche)")]
    [Tooltip("Margen extra alrededor de la malla, en metros.")]
    [SerializeField, Range(-0.3f, 0.5f)] private float padding = 0.05f;
    [Tooltip("Si se marca, se usa el tamaño manual en vez de medir las mallas.")]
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

    private static int nextShieldId;
    private int shieldId;
    private Rigidbody body;
    private Collider[] colliders = System.Array.Empty<Collider>();
    // Cápsula en el espacio local del Rigidbody: segmento de A a B y radio.
    private Vector3 localPointA;
    private Vector3 localPointB;
    private float radius = 1f;

    public float Radius => radius;
    public Vector3 LocalPointA => localPointA;
    public Vector3 LocalPointB => localPointB;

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

    // Vuelve a medir el escudo (por ejemplo si se cambia el modelo del coche en juego).
    public void RecalculateShape()
    {
        Transform reference = body != null ? body.transform : transform;
        Vector3 min;
        Vector3 max;
        if (useManualSize || !TryMeasureMeshes(reference, out min, out max))
        {
            Vector3 half = new Vector3(manualLengthAndWidth.y, 1f, manualLengthAndWidth.x) * 0.5f;
            min = -half;
            max = half;
        }

        min -= new Vector3(padding, 0f, padding);
        max += new Vector3(padding, 0f, padding);
        Vector3 center = (min + max) * 0.5f;
        Vector3 size = max - min;

        // La cápsula va a lo largo del lado más largo, sea X o Z (así vale aunque el modelo esté girado).
        bool alongZ = size.z >= size.x;
        float length = alongZ ? size.z : size.x;
        radius = Mathf.Max(0.1f, (alongZ ? size.x : size.z) * 0.5f);
        float halfSegment = Mathf.Max(0f, length * 0.5f - radius);
        Vector3 axis = alongZ ? Vector3.forward : Vector3.right;
        localPointA = center - axis * halfSegment;
        localPointB = center + axis * halfSegment;
    }

    private bool TryMeasureMeshes(Transform reference, out Vector3 min, out Vector3 max)
    {
        min = Vector3.one * float.MaxValue;
        max = Vector3.one * float.MinValue;
        bool found = false;
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer))
            {
                continue;
            }

            Bounds meshBounds = renderer.localBounds;
            if (renderer is MeshRenderer)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null)
                {
                    continue;
                }

                meshBounds = filter.sharedMesh.bounds;
            }

            // Las 8 esquinas de la malla, pasadas al espacio del coche.
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = meshBounds.center + Vector3.Scale(meshBounds.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 local = reference.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
                found = true;
            }
        }

        return found;
    }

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

    private void FixedUpdate()
    {
        // Todas las parejas se resuelven una vez por paso de física, desde el primer escudo que llegue.
        if (Mathf.Approximately(lastSolvedTime, Time.fixedTime))
        {
            return;
        }

        lastSolvedTime = Time.fixedTime;
        for (int i = 0; i < Shields.Count; i++)
        {
            for (int j = i + 1; j < Shields.Count; j++)
            {
                Solve(Shields[i], Shields[j]);
            }
        }
    }

    private static void Solve(CarCollisionShield a, CarCollisionShield b)
    {
        Rigidbody bodyA = a.body;
        Rigidbody bodyB = b.body;
        if (bodyA == null || bodyB == null || bodyA == bodyB)
        {
            return;
        }

        // Todo en el plano horizontal: el escudo nunca empuja hacia arriba ni hacia abajo.
        Vector3 a0 = Flat(bodyA.transform.TransformPoint(a.localPointA));
        Vector3 a1 = Flat(bodyA.transform.TransformPoint(a.localPointB));
        Vector3 b0 = Flat(bodyB.transform.TransformPoint(b.localPointA));
        Vector3 b1 = Flat(bodyB.transform.TransformPoint(b.localPointB));
        float reach = a.radius + b.radius;
        // Hasta este margen antes de tocarse ya se mira si se acercan, para empezar a frenar el golpe un instante antes.
        const float lookAhead = 0.8f;

        // Descarte rápido por distancia entre centros.
        Vector3 centerDelta = (b0 + b1) * 0.5f - (a0 + a1) * 0.5f;
        float maxReach = reach + lookAhead + (a0 - a1).magnitude * 0.5f + (b0 - b1).magnitude * 0.5f;
        if (centerDelta.sqrMagnitude > maxReach * maxReach)
        {
            BounceTargets.Remove(PairKey(a, b));
            return;
        }

        ClosestPointsOnSegments(a0, a1, b0, b1, out Vector3 onA, out Vector3 onB);
        Vector3 delta = onB - onA;
        float distance = delta.magnitude;
        if (distance >= reach + lookAhead)
        {
            BounceTargets.Remove(PairKey(a, b));
            return;
        }

        Vector3 normal = distance > 0.001f ? delta / distance
            : (centerDelta.sqrMagnitude > 0.0001f ? centerDelta.normalized : Flat(bodyA.transform.right).normalized);
        float penetration = reach - distance;
        Vector3 contact = (onA + normal * a.radius + onB - normal * b.radius) * 0.5f;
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

    private void OnDrawGizmosSelected()
    {
        Transform reference = body != null ? body.transform : transform;
        if (!Application.isPlaying)
        {
            body = GetComponentInParent<Rigidbody>();
            reference = body != null ? body.transform : transform;
            RecalculateShape();
        }

        Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.9f);
        Vector3 a = reference.TransformPoint(localPointA);
        Vector3 b = reference.TransformPoint(localPointB);
        Vector3 side = Vector3.Cross(Vector3.up, (b - a).sqrMagnitude > 1e-6f ? (b - a).normalized : reference.forward) * radius;
        Gizmos.DrawLine(a + side, b + side);
        Gizmos.DrawLine(a - side, b - side);
        DrawCircle(a, radius);
        DrawCircle(b, radius);
    }

    private static void DrawCircle(Vector3 center, float circleRadius)
    {
        const int segments = 24;
        Vector3 previous = center + new Vector3(circleRadius, 0f, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            Vector3 next = center + new Vector3(Mathf.Cos(angle) * circleRadius, 0f, Mathf.Sin(angle) * circleRadius);
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }
}
