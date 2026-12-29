using UnityEngine;

// Detalle del asfalto, para que no sea todo del mismo color. Al cargar el circuito se pinta una textura vista desde
// arriba a partir de la trazada de la IA (RaceTracker.FindReliableLine):
//   R = goma de la trazada (franja oscura por donde pasan los coches, más en las curvas, con las dos rodadas),
//   G = marcas de frenada antes de las curvas lentas (tramos sueltos, un poco torcidos),
//   B = parches de asfalto nuevo (rectángulos a lo largo de la pista),
//   A = lejanía a la trazada (los bordes, donde no pasa nadie: polvo y gravilla suelta).
// La lee el shader GripArt/Suelo en el asfalto (_GripAsphaltMask). F7 (GripInfiniteGrass) lo quita para comparar.
// GripArtSurfaces lo añade solo.
[DisallowMultipleComponent]
public sealed class GripAsphaltDetail : MonoBehaviour
{
    [SerializeField, Range(0.1f, 1f)] private float metersPerTexel = 0.25f;
    [SerializeField, Range(512, 4096)] private int maxResolution = 4096;
    [Tooltip("Ancho de la franja de goma a cada lado de la trazada (metros).")]
    [SerializeField, Range(0.5f, 4f)] private float rubberHalfWidth = 1.9f;
    [SerializeField, Range(0, 40)] private int patches = 16;
    [SerializeField] private int seed = 11;

    private static readonly int MaskId = Shader.PropertyToID("_GripAsphaltMask");
    private static readonly int RectId = Shader.PropertyToID("_GripAsphaltRect");
    private static readonly int OnId = Shader.PropertyToID("_GripAsphaltOn");

    private Texture2D mask;
    private Color32[] pixels;
    private int width, height;
    private Vector4 rect;
    private bool lastState;

    private void Start()
    {
        RacingLine line = RaceTracker.FindReliableLine();
        if (line == null || line.Count < 10)
        {
            enabled = false;
            return;
        }

        float started = Time.realtimeSinceStartup;
        Bounds area = new Bounds(line.GetPoint(0), Vector3.zero);
        for (int i = 0; i < line.Count; i++)
        {
            area.Encapsulate(line.GetPoint(i));
        }

        area.Expand(new Vector3(40f, 0f, 40f));
        float texel = Mathf.Max(metersPerTexel, Mathf.Max(area.size.x, area.size.z) / maxResolution);
        width = Mathf.CeilToInt(area.size.x / texel);
        height = Mathf.CeilToInt(area.size.z / texel);
        rect = new Vector4(area.min.x, area.min.z, 1f / (width * texel), 1f / (height * texel));
        pixels = new Color32[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Color32(0, 0, 0, 255);
        }

        System.Random random = new System.Random(seed);
        PaintRubber(line, texel);
        PaintSkids(line, texel, random);
        PaintPatches(line, texel, random);

        mask = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
        {
            name = "Detalle del asfalto (GripArt)",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        mask.SetPixels32(pixels);
        mask.Apply(false, true);
        pixels = null;
        Shader.SetGlobalTexture(MaskId, mask);
        Shader.SetGlobalVector(RectId, rect);
        lastState = !GripInfiniteGrass.Upgraded;
        Debug.Log($"[GripArt] Asfalto: mapa de detalle {width}x{height} ({texel * 100f:0} cm por texel) en {(Time.realtimeSinceStartup - started) * 1000f:0} ms.");
    }

    private void Update()
    {
        if (GripInfiniteGrass.Upgraded != lastState)
        {
            lastState = GripInfiniteGrass.Upgraded;
            Shader.SetGlobalFloat(OnId, lastState && mask != null ? 1f : 0f);
        }
    }

    private void OnDestroy()
    {
        Shader.SetGlobalFloat(OnId, 0f);
        if (mask != null)
        {
            Destroy(mask);
        }
    }

    // ---------- Pintar ----------

    // Recorre la trazada cada medio metro y llama a 'paint' para cada texel cerca: (índice, distancia lateral con signo, metros a lo largo).
    private void Walk(RacingLine line, float texel, float reach, System.Action<int, float, float, int> paint, int from = 0, int to = -1)
    {
        int count = line.Count;
        if (to < 0)
        {
            to = count;
        }

        int radius = Mathf.CeilToInt(reach / texel);
        float along = 0f;
        for (int i = from; i < to; i++)
        {
            Vector3 a = line.GetPoint(i), b = line.GetPoint(i + 1);
            Vector3 segment = new Vector3(b.x - a.x, 0f, b.z - a.z);
            float length = segment.magnitude;
            if (length < 0.01f)
            {
                continue;
            }

            Vector3 dir = segment / length;
            Vector3 right = new Vector3(dir.z, 0f, -dir.x);
            int steps = Mathf.Max(1, Mathf.CeilToInt(length / 0.5f));
            for (int s = 0; s < steps; s++)
            {
                Vector3 p = Vector3.Lerp(a, b, s / (float)steps);
                int cx = Mathf.FloorToInt((p.x - rect.x) / texel), cz = Mathf.FloorToInt((p.z - rect.y) / texel);
                for (int z = cz - radius; z <= cz + radius; z++)
                {
                    if (z < 0 || z >= height)
                    {
                        continue;
                    }

                    for (int x = cx - radius; x <= cx + radius; x++)
                    {
                        if (x < 0 || x >= width)
                        {
                            continue;
                        }

                        Vector3 t = new Vector3(rect.x + (x + 0.5f) * texel - p.x, 0f, rect.y + (z + 0.5f) * texel - p.z);
                        if (Mathf.Abs(Vector3.Dot(t, dir)) > 0.4f || t.sqrMagnitude > reach * reach)
                        {
                            continue; // cada texel lo pinta el trozo de trazada que tiene al lado, no los de delante o detrás
                        }

                        paint(z * width + x, Vector3.Dot(t, right), along + length * s / steps, i);
                    }
                }
            }

            along += length;
        }
    }

    private void PaintRubber(RacingLine line, float texel)
    {
        float top = Mathf.Max(1f, line.GetTopSpeedKph());
        Walk(line, texel, 6f, (index, lateral, along, i) =>
        {
            float d = Mathf.Abs(lateral);
            Color32 c = pixels[index];
            // Más goma en las curvas lentas (allí todos pisan lo mismo y frenan).
            float corner = 1f - Mathf.Clamp01(line.GetCornerSpeedKph(i) / top);
            float band = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(rubberHalfWidth * 0.35f, rubberHalfWidth, d));
            float tracks = Mathf.Exp(-Mathf.Pow((d - 0.78f) / 0.28f, 2f)) * 0.35f;  // las dos rodadas
            float rubber = Mathf.Clamp01((band * (0.55f + corner * 0.45f) + tracks) * (0.85f + 0.15f * Mathf.PerlinNoise(along * 0.05f, 3.1f)));
            c.r = (byte)Mathf.Max(c.r, rubber * 255f);
            c.a = (byte)Mathf.Min(c.a, Mathf.Clamp01(d / 6f) * 255f);
            pixels[index] = c;
        });
    }

    private void PaintSkids(RacingLine line, float texel, System.Random random)
    {
        int count = line.Count;
        int look = Mathf.Max(2, Mathf.RoundToInt(45f / line.PointSpacing));
        int lastBrake = -1000;
        for (int i = 0; i < count; i++)
        {
            float now = line.GetSpeedKph(i), later = line.GetSpeedKph(i + look);
            if (later > now * 0.72f || i - lastBrake < look * 2)
            {
                continue;
            }

            // Zona de frenada: varias marcas sueltas antes de la curva, en las rodadas, un poco torcidas.
            lastBrake = i;
            int marks = 3 + random.Next(4);
            for (int m = 0; m < marks; m++)
            {
                int start = i + random.Next(look);
                int length = Mathf.Max(2, Mathf.RoundToInt((4f + (float)random.NextDouble() * 12f) / line.PointSpacing));
                float offset = (random.NextDouble() < 0.5 ? -1f : 1f) * (0.78f + (float)(random.NextDouble() - 0.5) * 0.5f);
                float drift = (float)(random.NextDouble() - 0.5) * 0.6f;
                float strength = 0.5f + (float)random.NextDouble() * 0.5f;
                int first = start;
                Walk(line, texel, 2.4f, (index, lateral, along, j) =>
                {
                    float t = Mathf.Clamp01((j - first) / (float)length);
                    float center = offset + drift * t;
                    float pair = Mathf.Min(Mathf.Abs(lateral - center), Mathf.Abs(lateral - center + Mathf.Sign(center) * 1.56f));
                    float mark = Mathf.Exp(-Mathf.Pow(pair / 0.13f, 2f)) * strength * Mathf.Sin(t * Mathf.PI);
                    Color32 c = pixels[index];
                    c.g = (byte)Mathf.Max(c.g, Mathf.Clamp01(mark) * 255f);
                    pixels[index] = c;
                }, start, Mathf.Min(start + length, start + count - 1));
            }
        }
    }

    private void PaintPatches(RacingLine line, float texel, System.Random random)
    {
        int count = line.Count;
        for (int p = 0; p < patches; p++)
        {
            int start = random.Next(count);
            float lengthMeters = 6f + (float)random.NextDouble() * 18f;
            int length = Mathf.Max(2, Mathf.RoundToInt(lengthMeters / line.PointSpacing));
            float center = (float)(random.NextDouble() - 0.5) * 6f;
            float half = 1.5f + (float)random.NextDouble() * 2.5f;
            float firstAlong = -1f;
            Walk(line, texel, Mathf.Abs(center) + half + 0.5f, (index, lateral, along, j) =>
            {
                if (firstAlong < 0f)
                {
                    firstAlong = along;
                }

                float a = along - firstAlong;
                float edgeAlong = Mathf.Min(a, lengthMeters - a);
                float edgeSide = half - Mathf.Abs(lateral - center);
                float inside = Mathf.Clamp01(Mathf.Min(edgeAlong, edgeSide) / 0.25f);
                Color32 c = pixels[index];
                c.b = (byte)Mathf.Max(c.b, inside * 255f);
                pixels[index] = c;
            }, start, Mathf.Min(start + length, start + count - 1));
        }
    }
}
