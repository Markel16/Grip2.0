using UnityEngine;

// Hace que una rueda del modelo gire y se oriente como su WheelCollider, sin moverla de sitio.
// Solo es visual: no toca la física del coche.
[DisallowMultipleComponent]
public sealed class VisualWheelSync : MonoBehaviour
{
    [SerializeField] private WheelCollider wheelCollider;
    [Tooltip("Raíz del modelo del coche. Su morro se usa para saber alrededor de qué eje rueda la rueda.")]
    [SerializeField] private Transform modelRoot;
    [Tooltip("Dirección del morro en el espacio local del modelo.")]
    [SerializeField] private Vector3 modelLocalForward = Vector3.forward;
    [SerializeField] private bool showSteering = true;
    [Tooltip("La rueda sube y baja con la suspensión y se apoya en el suelo que toca su WheelCollider, para que no se hunda en el asfalto. Solo es visual.")]
    [SerializeField] private bool followSuspension = true;
    [Tooltip("Ajuste fino de la altura de la rueda (metros). Positivo = más arriba.")]
    [SerializeField] private float heightOffset;

    private Quaternion restLocalRotation;
    private Vector3 restLocalPosition;
    private float visualRadius;
    private float spinDegrees;

    public WheelCollider WheelCollider => wheelCollider;

    // Morro del modelo en coordenadas del mundo (la cámara lo usa para colocarse detrás).
    public bool TryGetModelForward(out Vector3 worldForward)
    {
        worldForward = modelRoot != null ? modelRoot.TransformDirection(modelLocalForward) : Vector3.zero;
        return worldForward.sqrMagnitude > 0.0001f;
    }

    // Altura (a lo largo de 'up') del punto donde la WheelCollider toca el suelo.
    public bool TryGetContactHeight(Vector3 up, out float height)
    {
        height = 0f;
        if (wheelCollider == null || !wheelCollider.isGrounded)
        {
            return false;
        }

        wheelCollider.GetWorldPose(out Vector3 colliderCenter, out _);
        float colliderRadius = wheelCollider.radius * wheelCollider.transform.lossyScale.y;
        height = Vector3.Dot(colliderCenter - up * colliderRadius, up);
        return true;
    }

    // Altura de la parte de abajo de esta rueda en su sitio original dentro del modelo.
    public float GetRestBottomHeight(Vector3 up)
    {
        return Vector3.Dot(transform.parent.TransformPoint(restLocalPosition), up) - visualRadius;
    }

    public void SetWheelCollider(WheelCollider collider)
    {
        wheelCollider = collider;
        // Una rueda que no gira tiene steerAngle 0, así que se puede dejar activado siempre.
        showSteering = true;
    }

    public void Configure(WheelCollider collider, Transform root, Vector3 localForward, bool steering)
    {
        wheelCollider = collider;
        modelRoot = root;
        modelLocalForward = localForward;
        showSteering = steering;
    }

    private void Awake()
    {
        restLocalRotation = transform.localRotation;
        restLocalPosition = transform.localPosition;

        // Radio de la rueda que se ve (el coche empieza derecho, así que la altura de su caja es el diámetro).
        bool any = false;
        Bounds bounds = new Bounds(transform.position, Vector3.zero);
        foreach (Renderer wheelRenderer in GetComponentsInChildren<Renderer>())
        {
            if (!any)
            {
                bounds = wheelRenderer.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(wheelRenderer.bounds);
            }
        }

        visualRadius = bounds.extents.y;

        if (modelRoot != null && modelRoot.GetComponent<VisualModelFit>() == null)
        {
            modelRoot.gameObject.AddComponent<VisualModelFit>();
        }
    }

    private void LateUpdate()
    {
        if (wheelCollider == null || modelRoot == null || transform.parent == null)
        {
            return;
        }

        Vector3 up = modelRoot.parent != null ? modelRoot.parent.up : Vector3.up;
        Vector3 forward = Vector3.ProjectOnPlane(modelRoot.TransformDirection(modelLocalForward), up);
        if (forward.sqrMagnitude < 0.0001f)
        {
            return;
        }

        if (followSuspension)
        {
            // Solo se cambia la altura: el punto de apoyo de la WheelCollider + el radio de la rueda que se ve.
            wheelCollider.GetWorldPose(out Vector3 colliderCenter, out _);
            float colliderRadius = wheelCollider.radius * wheelCollider.transform.lossyScale.y;
            Vector3 contactPoint = colliderCenter - up * colliderRadius;
            float targetHeight = Vector3.Dot(contactPoint, up) + visualRadius + heightOffset;

            Vector3 restPosition = transform.parent.TransformPoint(restLocalPosition);
            transform.position = restPosition + up * (targetHeight - Vector3.Dot(restPosition, up));
        }

        Vector3 axle = Vector3.Cross(up, forward.normalized).normalized;
        // rpm -> grados por segundo.
        spinDegrees = Mathf.Repeat(spinDegrees + wheelCollider.rpm * 6f * Time.deltaTime, 360f);
        float steer = showSteering ? wheelCollider.steerAngle : 0f;

        Quaternion rest = transform.parent.rotation * restLocalRotation;
        transform.rotation = Quaternion.AngleAxis(steer, up) * Quaternion.AngleAxis(spinDegrees, axle) * rest;
    }
}
