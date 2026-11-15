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

    private Quaternion restLocalRotation;
    private float spinDegrees;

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

        Vector3 axle = Vector3.Cross(up, forward.normalized).normalized;
        // rpm -> grados por segundo.
        spinDegrees = Mathf.Repeat(spinDegrees + wheelCollider.rpm * 6f * Time.deltaTime, 360f);
        float steer = showSteering ? wheelCollider.steerAngle : 0f;

        Quaternion rest = transform.parent.rotation * restLocalRotation;
        transform.rotation = Quaternion.AngleAxis(steer, up) * Quaternion.AngleAxis(spinDegrees, axle) * rest;
    }
}
