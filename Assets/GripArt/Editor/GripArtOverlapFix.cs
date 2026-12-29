using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Quita el parpadeo (z-fighting) de los modelos de GripArt/Entorno: cuando dos caras están en el mismo plano, miran
// al mismo lado y se solapan (p. ej. el final de los escalones de una grada con la pared lateral), la tarjeta gráfica
// no sabe cuál dibujar delante y parpadean. Al importar, la cara más pequeña de cada pareja se mete 4 mm hacia dentro,
// así la grande (la pared) siempre queda delante. Se aplica solo al importar; para los modelos ya importados:
// Grip > Arte > Arreglar parpadeo de los modelos (caras solapadas).
public sealed class GripArtOverlapFix : AssetPostprocessor
{
    private const string Folder = "Assets/GripArt/Entorno/";
    private const float Push = 0.004f;           // metros (en la escala del modelo importado)
    private const float PlaneTolerance = 0.0015f;

    public override int GetPostprocessOrder() => 50;

    [MenuItem("Grip/Arte/Arreglar parpadeo de los modelos (caras solapadas)")]
    private static void ReimportAll()
    {
        int count = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Folder.TrimEnd('/') }))
        {
            AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(guid), ImportAssetOptions.ForceUpdate);
            count++;
        }

        Debug.Log($"[GripArt] Parpadeo: {count} modelos reimportados con las caras solapadas separadas (detalles en la consola).");
    }

    private void OnPostprocessModel(GameObject root)
    {
        if (!assetPath.StartsWith(Folder))
        {
            return;
        }

        int fixedFaces = 0;
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh != null)
            {
                fixedFaces += Fix(filter.sharedMesh);
            }
        }

        if (fixedFaces > 0)
        {
            Debug.Log($"[GripArt] Parpadeo: {System.IO.Path.GetFileName(assetPath)}: {fixedFaces} caras solapadas separadas.");
        }
    }

    private struct Tri
    {
        public int Sub, A, B, C;
        public Vector3 Normal;
        public float D, Area;
    }

    private static int Fix(Mesh mesh)
    {
        if (mesh.boneWeights != null && mesh.boneWeights.Length > 0)
        {
            return 0; // modelos con huesos: no se tocan
        }

        // Distancia según el tamaño del modelo (por si viene en otra escala).
        float size = Mathf.Max(mesh.bounds.size.magnitude, 0.01f);
        float push = Mathf.Max(Push, size * 0.0004f);
        float tolerance = Mathf.Max(PlaneTolerance, size * 0.0001f);
        Vector3[] vertices = mesh.vertices;
        List<Tri> tris = new List<Tri>();
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            if (mesh.GetTopology(s) != MeshTopology.Triangles)
            {
                continue;
            }

            int[] t = mesh.GetTriangles(s);
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = vertices[t[i]], b = vertices[t[i + 1]], c = vertices[t[i + 2]];
                Vector3 cross = Vector3.Cross(b - a, c - a);
                float area = cross.magnitude * 0.5f;
                if (area < 1e-7f)
                {
                    continue;
                }

                Vector3 n = cross.normalized;
                tris.Add(new Tri { Sub = s, A = t[i], B = t[i + 1], C = t[i + 2], Normal = n, D = Vector3.Dot(n, a), Area = area });
            }
        }

        // Grupos por plano (normal y distancia redondeadas): solo se comparan caras del mismo plano.
        Dictionary<(int, int, int, int), List<int>> planes = new Dictionary<(int, int, int, int), List<int>>();
        for (int i = 0; i < tris.Count; i++)
        {
            Tri t = tris[i];
            var key = (Mathf.RoundToInt(t.Normal.x * 50f), Mathf.RoundToInt(t.Normal.y * 50f), Mathf.RoundToInt(t.Normal.z * 50f), Mathf.RoundToInt(t.D / (tolerance * 4f)));
            if (!planes.TryGetValue(key, out List<int> list))
            {
                list = new List<int>();
                planes[key] = list;
            }

            list.Add(i);
        }

        // Caras que se meten hacia dentro (la más pequeña de cada pareja que se solapa).
        HashSet<int> pushed = new HashSet<int>();
        foreach (List<int> group in planes.Values)
        {
            if (group.Count < 2)
            {
                continue;
            }

            for (int x = 0; x < group.Count; x++)
            {
                for (int y = x + 1; y < group.Count; y++)
                {
                    Tri p = tris[group[x]], q = tris[group[y]];
                    if (Vector3.Dot(p.Normal, q.Normal) < 0.999f || Mathf.Abs(p.D - q.D) > tolerance)
                    {
                        continue;
                    }

                    if (SharesEdge(p, q))
                    {
                        continue; // dos mitades de la misma cara
                    }

                    float overlap = OverlapArea(vertices, p, q);
                    if (overlap < Mathf.Min(p.Area, q.Area) * 0.05f)
                    {
                        continue;
                    }

                    pushed.Add(p.Area <= q.Area ? group[x] : group[y]);
                }
            }
        }

        if (pushed.Count == 0)
        {
            return 0;
        }

        // Cada vértice de una cara que se mete se duplica (para no mover las caras vecinas que lo comparten).
        List<Vector3> v = new List<Vector3>(vertices);
        List<Vector3> normals = new List<Vector3>(mesh.normals);
        List<Vector4> tangents = new List<Vector4>(mesh.tangents);
        List<Color> colors = new List<Color>(mesh.colors);
        List<Vector2>[] uvs = new List<Vector2>[4];
        for (int c = 0; c < 4; c++)
        {
            uvs[c] = new List<Vector2>();
            mesh.GetUVs(c, uvs[c]);
        }

        List<int>[] sub = new List<int>[mesh.subMeshCount];
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            sub[s] = new List<int>(mesh.GetTriangles(s));
        }

        int Duplicate(int index, Vector3 offset)
        {
            int copy = v.Count;
            v.Add(v[index] + offset);
            if (normals.Count > index) normals.Add(normals[index]);
            if (tangents.Count > index) tangents.Add(tangents[index]);
            if (colors.Count > index) colors.Add(colors[index]);
            for (int c = 0; c < 4; c++)
            {
                if (uvs[c].Count > index) uvs[c].Add(uvs[c][index]);
            }

            return copy;
        }

        foreach (int i in pushed)
        {
            Tri t = tris[i];
            Vector3 offset = -t.Normal * push;
            List<int> list = sub[t.Sub];
            for (int k = 0; k + 2 < list.Count; k += 3)
            {
                if (list[k] == t.A && list[k + 1] == t.B && list[k + 2] == t.C)
                {
                    list[k] = Duplicate(t.A, offset);
                    list[k + 1] = Duplicate(t.B, offset);
                    list[k + 2] = Duplicate(t.C, offset);
                    break;
                }
            }
        }

        if (v.Count > 65000)
        {
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        }

        mesh.SetVertices(v);
        if (normals.Count == v.Count) mesh.SetNormals(normals);
        if (tangents.Count == v.Count) mesh.SetTangents(tangents);
        if (colors.Count == v.Count) mesh.SetColors(colors);
        for (int c = 0; c < 4; c++)
        {
            if (uvs[c].Count == v.Count) mesh.SetUVs(c, uvs[c]);
        }

        for (int s = 0; s < sub.Length; s++)
        {
            mesh.SetTriangles(sub[s], s, false);
        }

        mesh.RecalculateBounds();
        return pushed.Count;
    }

    private static bool SharesEdge(Tri p, Tri q)
    {
        int shared = 0;
        foreach (int a in new[] { p.A, p.B, p.C })
        {
            if (a == q.A || a == q.B || a == q.C)
            {
                shared++;
            }
        }

        return shared >= 2;
    }

    // Área en común de dos triángulos del mismo plano (recorte de uno con el otro, en 2D).
    private static float OverlapArea(Vector3[] vertices, Tri p, Tri q)
    {
        Vector3 n = p.Normal;
        Vector3 u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 w = Vector3.Cross(n, u);
        Vector2 P(int i) => new Vector2(Vector3.Dot(vertices[i], u), Vector3.Dot(vertices[i], w));
        List<Vector2> subject = new List<Vector2> { P(p.A), P(p.B), P(p.C) };
        Vector2[] clip = { P(q.A), P(q.B), P(q.C) };
        if (Cross(clip[1] - clip[0], clip[2] - clip[0]) < 0f)
        {
            (clip[1], clip[2]) = (clip[2], clip[1]);
        }

        for (int e = 0; e < 3 && subject.Count > 0; e++)
        {
            Vector2 a = clip[e], b = clip[(e + 1) % 3];
            List<Vector2> output = new List<Vector2>();
            for (int i = 0; i < subject.Count; i++)
            {
                Vector2 current = subject[i], previous = subject[(i + subject.Count - 1) % subject.Count];
                bool inCurrent = Cross(b - a, current - a) >= -1e-7f, inPrevious = Cross(b - a, previous - a) >= -1e-7f;
                if (inCurrent)
                {
                    if (!inPrevious) output.Add(Intersect(previous, current, a, b));
                    output.Add(current);
                }
                else if (inPrevious)
                {
                    output.Add(Intersect(previous, current, a, b));
                }
            }

            subject = output;
        }

        float area = 0f;
        for (int i = 0; i < subject.Count; i++)
        {
            area += Cross(subject[i], subject[(i + 1) % subject.Count]);
        }

        return Mathf.Abs(area) * 0.5f;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    private static Vector2 Intersect(Vector2 p1, Vector2 p2, Vector2 a, Vector2 b)
    {
        Vector2 r = p2 - p1, s = b - a;
        float denominator = Cross(r, s);
        if (Mathf.Abs(denominator) < 1e-9f)
        {
            return p1;
        }

        float t = Cross(a - p1, s) / denominator;
        return p1 + r * t;
    }
}
