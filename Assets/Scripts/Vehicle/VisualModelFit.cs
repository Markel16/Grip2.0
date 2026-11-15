using UnityEngine;

// Va en el modelo del coche (se añade solo). Cuando el coche ya se ha asentado sobre la suspensión,
// sube o baja el modelo entero una vez para que sus ruedas apoyen en el suelo que tocan las WheelColliders
// y la carrocería quede a la altura correcta respecto a ellas. Solo es visual: no toca la física.
[DisallowMultipleComponent]
public sealed class VisualModelFit : MonoBehaviour
{
    [Tooltip("Segundos con todas las ruedas en el suelo antes de ajustar la altura.")]
    [SerializeField, Min(0f)] private float settleSeconds = 0.5f;

    private VisualWheelSync[] wheels;
    private float groundedTime;
    private bool fitted;

    private void Start()
    {
        wheels = GetComponentsInChildren<VisualWheelSync>();
    }

    private void LateUpdate()
    {
        if (fitted || wheels == null || wheels.Length == 0)
        {
            return;
        }

        Vector3 up = transform.parent != null ? transform.parent.up : Vector3.up;
        float offsetSum = 0f;
        foreach (VisualWheelSync wheel in wheels)
        {
            if (!wheel.TryGetContactHeight(up, out float contact))
            {
                groundedTime = 0f;
                return;
            }

            offsetSum += contact - wheel.GetRestBottomHeight(up);
        }

        groundedTime += Time.deltaTime;
        if (groundedTime < settleSeconds)
        {
            return;
        }

        float offset = offsetSum / wheels.Length;
        transform.position += up * offset;
        fitted = true;
        Debug.Log($"Modelo del coche ajustado {offset:+0.000;-0.000} m en altura para que apoye en las ruedas. "
            + $"Para que también se vea bien fuera de Play, suma {offset:F3} a la Position Y de '{name}'.", this);
    }
}
