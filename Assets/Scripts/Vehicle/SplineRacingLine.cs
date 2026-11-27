using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

// Convierte un spline dibujado en el editor en una trazada para la IA (RacingLine): puntos, velocidad objetivo
// en cada punto (según lo cerrada que sea la curva) y asfalto libre a cada lado para adelantar.
// Pon este componente en cada spline. La IA reparte los coches entre todas las trazadas y,
// si se sale o se atasca, vuelve a la que esté marcada como fiable.
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(SplineContainer))]
[RequireComponent(typeof(RacingLine))]
[AddComponentMenu("Grip/Trazada IA (Spline)")]
public sealed class SplineRacingLine : MonoBehaviour
{
    [Tooltip("La trazada segura. Los pilotos vuelven a ella si se salen o se atascan. Marca solo una.")]
    [SerializeField] private bool isReliable;
    [Tooltip("Lo a menudo que los pilotos eligen esta trazada. 0 = nunca la eligen por su cuenta (la fiable se sigue usando para recuperarse).")]
    [SerializeField, Range(0f, 1f)] private float choiceWeight = 1f;
    [Tooltip("Marca esto si la IA recorre el spline al revés (mira las flechas de la línea). "
        + "Las trazadas que no son la fiable se ponen solas en el mismo sentido que la fiable.")]
    [SerializeField] private bool reverseDirection;
    [Tooltip("Qué spline del objeto usar, si tiene varios.")]
    [SerializeField, Min(0)] private int splineIndex;
    [Tooltip("Separación entre los puntos de la trazada (metros).")]
    [SerializeField, Min(0.5f)] private float pointSpacing = 3f;

    [SerializeField, HideInInspector] private int builtHash;

    private RacingLine racingLine;

    public bool IsReliable => isReliable;
    public float ChoiceWeight => choiceWeight;

    public RacingLine Line
    {
        get
        {
            if (racingLine == null)
            {
                racingLine = GetComponent<RacingLine>();
            }

            return racingLine;
        }
    }

    private void Awake()
    {
        // En juego se reconstruye siempre, por si se ha movido alguna pieza del circuito desde la última vez.
        if (Application.isPlaying)
        {
            Rebuild();
        }
    }

    public bool Rebuild()
    {
        SplineContainer container = GetComponent<SplineContainer>();
        if (container == null || Line == null || container.Splines.Count == 0)
        {
            return false;
        }

        int index = Mathf.Clamp(splineIndex, 0, container.Splines.Count - 1);
        Spline spline = container.Splines[index];
        if (spline.Count < 3)
        {
            return false;
        }

        List<Vector3> path = SamplePath(container, index, spline.Closed);
        if (path.Count < 3)
        {
            return false;
        }

        if (!spline.Closed)
        {
            float gap = Vector3.Distance(path[0], path[path.Count - 1]);
            if (gap > 8f)
            {
                Debug.LogWarning($"'{name}': el spline no está cerrado ({gap:F0} m entre el último punto y el primero). "
                    + "La IA cruzará ese hueco en línea recta. Ciérralo terminando el dibujo sobre el primer punto.", this);
            }
            else if (gap < 0.5f)
            {
                path.RemoveAt(path.Count - 1);
            }
        }

        if (reverseDirection)
        {
            path.Reverse();
        }

        if (isReliable)
        {
            foreach (SplineRacingLine other in FindObjectsByType<SplineRacingLine>())
            {
                if (other != this && other.isReliable)
                {
                    Debug.LogWarning($"'{name}' y '{other.name}' están marcadas las dos como fiables (al duplicar un spline se copia). "
                        + "Desmarca Is Reliable en la que no lo sea.", this);
                    break;
                }
            }
        }

        if (!isReliable && GoesAgainstReliableLine(path))
        {
            // Se guarda en Reverse Direction para que la próxima vez ya salga bien sin avisar.
            path.Reverse();
            reverseDirection = !reverseDirection;
            Debug.Log($"'{name}': iba en sentido contrario a la trazada fiable; se ha girado (Reverse Direction) para que vayan igual.", this);
        }

        if (!Line.BuildFromPath(path, pointSpacing))
        {
            return false;
        }

        builtHash = ComputeShapeHash(container, index, spline.Closed);
        return true;
    }

    private static List<Vector3> SamplePath(SplineContainer container, int index, bool closed)
    {
        float length = container.CalculateLength(index);
        int samples = Mathf.Clamp(Mathf.CeilToInt(length / 0.5f), 32, 20000);
        List<Vector3> path = new List<Vector3>(samples + 1);
        int last = closed ? samples - 1 : samples;
        for (int i = 0; i <= last; i++)
        {
            path.Add(container.EvaluatePosition(index, (float)i / samples));
        }

        return path;
    }

    // Compara el sentido del recorrido con el de la trazada fiable en varios puntos de la vuelta.
    private bool GoesAgainstReliableLine(List<Vector3> path)
    {
        RacingLine reliable = null;
        foreach (SplineRacingLine other in FindObjectsByType<SplineRacingLine>())
        {
            if (other != this && other.isReliable && other.Line != null && other.Line.Count >= 3)
            {
                reliable = other.Line;
                break;
            }
        }

        if (reliable == null)
        {
            return false;
        }

        float agreement = 0f;
        const int checks = 12;
        for (int c = 0; c < checks; c++)
        {
            int i = c * path.Count / checks;
            Vector3 direction = path[(i + 2) % path.Count] - path[(i - 2 + path.Count) % path.Count];
            int closest = reliable.FindClosestIndex(path[i]);
            Vector3 reliableDirection = reliable.GetPoint(closest + 1) - reliable.GetPoint(closest - 1);
            direction.y = 0f;
            reliableDirection.y = 0f;
            agreement += Vector3.Dot(direction.normalized, reliableDirection.normalized);
        }

        return agreement < 0f;
    }

    // Huella de la forma del spline: si no ha cambiado, no hace falta reconstruir (ni marcar la escena como modificada).
    private int ComputeShapeHash(SplineContainer container, int index, bool closed)
    {
        unchecked
        {
            int hash = 17;
            hash = hash * 31 + (closed ? 1 : 0);
            hash = hash * 31 + (reverseDirection ? 1 : 0);
            hash = hash * 31 + (isReliable ? 1 : 0);
            hash = hash * 31 + Mathf.RoundToInt(pointSpacing * 100f);
            hash = hash * 31 + index;
            const int probes = 64;
            for (int i = 0; i < probes; i++)
            {
                Vector3 p = container.EvaluatePosition(index, (float)i / probes);
                hash = hash * 31 + Mathf.RoundToInt(p.x * 100f);
                hash = hash * 31 + Mathf.RoundToInt(p.y * 100f);
                hash = hash * 31 + Mathf.RoundToInt(p.z * 100f);
            }

            return hash;
        }
    }

#if UNITY_EDITOR
    private double rebuildAt = -1;
    private bool forceRebuild;

    private void OnEnable()
    {
        Spline.Changed += OnSplineChanged;
        UnityEditor.EditorApplication.update += EditorUpdate;
    }

    private void OnDisable()
    {
        Spline.Changed -= OnSplineChanged;
        UnityEditor.EditorApplication.update -= EditorUpdate;
    }

    private void Reset()
    {
        ScheduleRebuild(true);
    }

    private void OnValidate()
    {
        ScheduleRebuild(false);
    }

    [ContextMenu("Reconstruir trazada")]
    private void RebuildFromContextMenu()
    {
        if (Rebuild())
        {
            UnityEditor.EditorUtility.SetDirty(Line);
            UnityEditor.EditorUtility.SetDirty(this);
        }
    }

    // Se espera un momento después del último cambio para no recalcular en cada fotograma mientras se arrastra un punto.
    public void ScheduleRebuild(bool force)
    {
        if (Application.isPlaying)
        {
            return;
        }

        forceRebuild |= force;
        rebuildAt = UnityEditor.EditorApplication.timeSinceStartup + 0.4;
    }

    private void OnSplineChanged(Spline spline, int knotIndex, SplineModification modification)
    {
        SplineContainer container = this != null ? GetComponent<SplineContainer>() : null;
        if (container == null)
        {
            return;
        }

        foreach (Spline own in container.Splines)
        {
            if (own == spline)
            {
                ScheduleRebuild(false);
                return;
            }
        }
    }

    private void EditorUpdate()
    {
        if (rebuildAt < 0 || Application.isPlaying || UnityEditor.EditorApplication.timeSinceStartup < rebuildAt || this == null)
        {
            return;
        }

        rebuildAt = -1;
        SplineContainer container = GetComponent<SplineContainer>();
        if (container == null || container.Splines.Count == 0)
        {
            return;
        }

        int index = Mathf.Clamp(splineIndex, 0, container.Splines.Count - 1);
        bool unchanged = Line != null && Line.Count >= 3
            && builtHash == ComputeShapeHash(container, index, container.Splines[index].Closed);
        if (unchanged && !forceRebuild)
        {
            return;
        }

        forceRebuild = false;
        if (!Rebuild())
        {
            return;
        }

        UnityEditor.EditorUtility.SetDirty(Line);
        UnityEditor.EditorUtility.SetDirty(this);

        // Si cambia la fiable, las demás se recalculan para seguir yendo en su mismo sentido.
        if (isReliable)
        {
            foreach (SplineRacingLine other in FindObjectsByType<SplineRacingLine>())
            {
                if (other != this)
                {
                    other.ScheduleRebuild(true);
                }
            }
        }
    }

    private void OnDrawGizmos()
    {
        if (Line == null || Line.Count < 3)
        {
            return;
        }

        string label = isReliable ? $"{name} (fiable)" : $"{name} (peso {choiceWeight:0.##})";
        UnityEditor.Handles.Label(Line.GetPoint(0) + Vector3.up * 2.5f, label);
    }
#endif
}
