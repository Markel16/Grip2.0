using System.Collections.Generic;
using UnityEngine;

// Modo fantasma durante unos segundos (al volver a la pista o al reaparecer la IA): el coche se ve semitransparente,
// atraviesa a los demás coches y la IA no frena por él. Si al acabar sigue metido dentro de otro coche, espera a que
// se separen para no salir disparados.
[DisallowMultipleComponent]
public sealed class CarGhost : MonoBehaviour
{
    private static readonly HashSet<Rigidbody> GhostBodies = new HashSet<Rigidbody>();
    private static Shader ghostShader;

    [Tooltip("Segundos extra como máximo esperando a separarse de otro coche al acabar.")]
    [SerializeField, Min(0f)] private float maximumExtraSeconds = 4f;
    [SerializeField] private Color ghostColor = new Color(0.55f, 0.85f, 1f, 0.3f);

    private Rigidbody body;
    private float remaining;
    private float extraTime;
    private float elapsed;
    private bool active;
    private readonly List<Renderer> renderers = new List<Renderer>();
    private readonly List<Material[]> originalMaterials = new List<Material[]>();
    private readonly List<Material> ghostMaterials = new List<Material>();
    private readonly List<KeyValuePair<Collider, Collider>> ignoredPairs = new List<KeyValuePair<Collider, Collider>>();

    public bool IsActive => active;

    public static bool IsGhost(Rigidbody rigidbody)
    {
        return rigidbody != null && GhostBodies.Contains(rigidbody);
    }

    public static bool IsGhost(Component car)
    {
        return car != null && IsGhost(car.GetComponentInParent<Rigidbody>());
    }

    public static void Begin(Component car, float seconds)
    {
        if (car == null || seconds <= 0f)
        {
            return;
        }

        CarGhost ghost = car.GetComponent<CarGhost>();
        if (ghost == null)
        {
            ghost = car.gameObject.AddComponent<CarGhost>();
        }

        ghost.StartGhost(seconds);
    }

    private void StartGhost(float seconds)
    {
        body = GetComponentInParent<Rigidbody>();
        remaining = Mathf.Max(remaining, seconds);
        extraTime = 0f;
        elapsed = 0f;
        if (active)
        {
            return;
        }

        active = true;
        if (body != null)
        {
            GhostBodies.Add(body);
        }

        IgnoreOtherCars();
        SwapToGhostMaterials();
    }

    private void Update()
    {
        if (!active)
        {
            return;
        }

        elapsed += Time.deltaTime;
        remaining -= Time.deltaTime;
        if (remaining <= 0f)
        {
            // No se vuelve sólido dentro de otro coche: espera a que haya hueco.
            if (OverlapsAnotherCar() && extraTime < maximumExtraSeconds)
            {
                extraTime += Time.deltaTime;
            }
            else
            {
                EndGhost();
                return;
            }
        }

        // Parpadeo suave, y más rápido al final para avisar de que vuelve a ser sólido.
        float speed = remaining < 0.8f ? 22f : 9f;
        float alpha = Mathf.Lerp(0.45f, 1f, 0.5f + 0.5f * Mathf.Sin(elapsed * speed));
        foreach (Material material in ghostMaterials)
        {
            material.SetFloat("_Alpha", alpha);
        }
    }

    private void OnDisable()
    {
        if (active)
        {
            EndGhost();
        }
    }

    private void EndGhost()
    {
        active = false;
        remaining = 0f;
        if (body != null)
        {
            GhostBodies.Remove(body);
        }

        foreach (KeyValuePair<Collider, Collider> pair in ignoredPairs)
        {
            if (pair.Key != null && pair.Value != null)
            {
                Physics.IgnoreCollision(pair.Key, pair.Value, false);
            }
        }

        ignoredPairs.Clear();
        for (int i = 0; i < renderers.Count; i++)
        {
            if (renderers[i] != null)
            {
                renderers[i].sharedMaterials = originalMaterials[i];
            }
        }

        renderers.Clear();
        originalMaterials.Clear();
        foreach (Material material in ghostMaterials)
        {
            Destroy(material);
        }

        ghostMaterials.Clear();
    }

    // Por si algún coche no tiene escudo: también se ignoran los choques físicos con los demás coches.
    private void IgnoreOtherCars()
    {
        Collider[] mine = GetComponentsInChildren<Collider>();
        foreach (ArcadeCarController other in FindObjectsByType<ArcadeCarController>())
        {
            if (other == null || other.gameObject == gameObject)
            {
                continue;
            }

            foreach (Collider theirs in other.GetComponentsInChildren<Collider>())
            {
                foreach (Collider own in mine)
                {
                    if (own != null && theirs != null && !own.isTrigger && !theirs.isTrigger && !Physics.GetIgnoreCollision(own, theirs))
                    {
                        Physics.IgnoreCollision(own, theirs, true);
                        ignoredPairs.Add(new KeyValuePair<Collider, Collider>(own, theirs));
                    }
                }
            }
        }
    }

    private bool OverlapsAnotherCar()
    {
        Bounds mine = GetBounds(gameObject);
        if (mine.size == Vector3.zero)
        {
            return false;
        }

        mine.Expand(0.3f);
        foreach (ArcadeCarController other in FindObjectsByType<ArcadeCarController>())
        {
            if (other != null && other.gameObject != gameObject && other.isActiveAndEnabled && mine.Intersects(GetBounds(other.gameObject)))
            {
                return true;
            }
        }

        return false;
    }

    private static Bounds GetBounds(GameObject car)
    {
        Bounds bounds = new Bounds();
        bool any = false;
        foreach (Collider collider in car.GetComponentsInChildren<Collider>())
        {
            if (collider.isTrigger || collider is WheelCollider)
            {
                continue;
            }

            if (!any)
            {
                bounds = collider.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(collider.bounds);
            }
        }

        return bounds;
    }

    private void SwapToGhostMaterials()
    {
        if (ghostShader == null)
        {
            ghostShader = Resources.Load<Shader>("GripGhost");
        }

        if (ghostShader == null || !ghostShader.isSupported)
        {
            return;
        }

        Dictionary<Material, Material> created = new Dictionary<Material, Material>();
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
        {
            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))
            {
                continue;
            }

            Material[] original = renderer.sharedMaterials;
            Material[] swapped = new Material[original.Length];
            for (int i = 0; i < original.Length; i++)
            {
                Material source = original[i];
                if (source == null)
                {
                    continue;
                }

                if (!created.TryGetValue(source, out Material ghost))
                {
                    ghost = new Material(ghostShader) { name = source.name + " (fantasma)" };
                    Texture texture = source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap")
                        : source.HasProperty("_MainTex") ? source.GetTexture("_MainTex") : null;
                    if (texture != null)
                    {
                        ghost.SetTexture("_MainTex", texture);
                    }

                    ghost.SetColor("_Color", ghostColor);
                    created[source] = ghost;
                    ghostMaterials.Add(ghost);
                }

                swapped[i] = ghost;
            }

            renderers.Add(renderer);
            originalMaterials.Add(original);
            renderer.sharedMaterials = swapped;
        }
    }
}
