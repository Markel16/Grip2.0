using System.Collections.Generic;
using UnityEngine;

// Vida del puerto del circuito urbano: los yates se mecen un poco (sube y baja y se balancean), cada uno a su ritmo.
// GripUrbanCircuit lo añade a "Ciudad GripArt" y guarda aquí los yates. F8 (estilo apagado) no lo para: es poquito.
public sealed class GripHarborLife : MonoBehaviour
{
    [SerializeField] private List<Transform> yachts = new List<Transform>();
    [SerializeField] private List<Vector3> basePositions = new List<Vector3>();
    [SerializeField] private List<Quaternion> baseRotations = new List<Quaternion>();
    [SerializeField, Range(0f, 0.5f)] private float bob = 0.09f;
    [SerializeField, Range(0f, 5f)] private float roll = 1.4f;

    // Desde el editor: busca los yates hijos ("Yate N") y guarda su posición de reposo.
    public void Collect()
    {
        yachts.Clear();
        basePositions.Clear();
        baseRotations.Clear();
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("Yate ") && t.GetComponent<MeshRenderer>() != null)
            {
                yachts.Add(t);
                basePositions.Add(t.position);
                baseRotations.Add(t.rotation);
            }
        }
    }

    private void Update()
    {
        float time = Time.time;
        for (int i = 0; i < yachts.Count; i++)
        {
            Transform yacht = yachts[i];
            if (yacht == null)
            {
                continue;
            }

            float phase = i * 1.37f;
            float up = Mathf.Sin(time * 0.8f + phase) * bob + Mathf.Sin(time * 1.9f + phase * 2.1f) * bob * 0.3f;
            float rollAngle = Mathf.Sin(time * 0.65f + phase * 0.7f) * roll;
            float pitchAngle = Mathf.Sin(time * 0.9f + phase * 1.3f) * roll * 0.35f;
            yacht.SetPositionAndRotation(basePositions[i] + Vector3.up * up, baseRotations[i] * Quaternion.Euler(rollAngle, 0f, pitchAngle));
        }
    }
}
