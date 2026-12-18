using UnityEngine;
using UnityEngine.UI;

// Dibuja el trazado de un circuito (línea cerrada con grosor) dentro de su rectángulo de UI.
// Se usa en el menú principal; se pinta dos veces (ancho y transparente + fino y brillante) para que "brille".
[RequireComponent(typeof(CanvasRenderer))]
public sealed class TrackShapeGraphic : MaskableGraphic
{
    [SerializeField, Min(0.5f)] private float thickness = 8f;
    private Vector2[] outline = System.Array.Empty<Vector2>();
    private Vector2 center;
    private float scale = 1f;
    private bool flipX;

    public float Thickness { get => thickness; set { thickness = value; SetVerticesDirty(); } }

    public void SetOutline(Vector2[] points, bool mirror = false)
    {
        outline = points ?? System.Array.Empty<Vector2>();
        flipX = mirror;
        SetVerticesDirty();
    }

    // Posición en la UI (local a este rectángulo) de un punto del trazado; t = 0..1 a lo largo de la vuelta.
    public Vector2 PointAt(float t)
    {
        if (outline.Length < 2)
        {
            return Vector2.zero;
        }

        Fit();
        float f = Mathf.Repeat(t, 1f) * outline.Length;
        int i = Mathf.FloorToInt(f) % outline.Length;
        int j = (i + 1) % outline.Length;
        return ToLocal(Vector2.Lerp(outline[i], outline[j], f - Mathf.Floor(f)));
    }

    private void Fit()
    {
        Rect rect = rectTransform.rect;
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        foreach (Vector2 p in outline)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }

        Vector2 size = max - min;
        center = (min + max) * 0.5f;
        float margin = thickness * 2f;
        scale = Mathf.Min((rect.width - margin) / Mathf.Max(1f, size.x), (rect.height - margin) / Mathf.Max(1f, size.y));
    }

    private Vector2 ToLocal(Vector2 p)
    {
        Rect rect = rectTransform.rect;
        Vector2 local = (p - center) * scale;
        if (flipX)
        {
            local.x = -local.x;
        }

        return local + rect.center;
    }

    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        int count = outline.Length;
        if (count < 3)
        {
            return;
        }

        Fit();
        float half = thickness * 0.5f;
        UIVertex vertex = UIVertex.simpleVert;
        vertex.color = color;
        for (int i = 0; i < count; i++)
        {
            Vector2 previous = ToLocal(outline[(i - 1 + count) % count]);
            Vector2 current = ToLocal(outline[i]);
            Vector2 next = ToLocal(outline[(i + 1) % count]);
            Vector2 direction = ((next - current).normalized + (current - previous).normalized).normalized;
            Vector2 normal = new Vector2(-direction.y, direction.x);
            vertex.position = current + normal * half;
            vh.AddVert(vertex);
            vertex.position = current - normal * half;
            vh.AddVert(vertex);
        }

        for (int i = 0; i < count; i++)
        {
            int a = i * 2;
            int b = ((i + 1) % count) * 2;
            vh.AddTriangle(a, b, a + 1);
            vh.AddTriangle(a + 1, b, b + 1);
        }
    }
}
