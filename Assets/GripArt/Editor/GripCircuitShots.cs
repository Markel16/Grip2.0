using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Fotos de un circuito generado desde varios puntos de la pista (como desde el coche, un poco más alto) y dos aéreas.
// Sirve para revisar de un vistazo cómo ha quedado todo sin dar la vuelta conduciendo. Funciona en Edit y en Play
// (en Play salen con el estilo, la hierba y los bosques). Se guardan en Capturas/<escena>_vista_NN.png.
public static class GripCircuitShots
{
    [MenuItem("Grip/Arte/Fotos del circuito abierto (14 vistas)")]
    private static void TakeShots()
    {
        Scene scene = SceneManager.GetActiveScene();
        Vector3[] centre = GripUrbanCircuit.Centerline(scene);
        if (centre == null || centre.Length < 50)
        {
            Debug.LogWarning("[GripArt] Fotos: no es un circuito generado (no hay mallas 'Asfalto N').");
            return;
        }

        Directory.CreateDirectory("Capturas");
        GameObject go = new GameObject("Cámara de fotos (temporal)") { hideFlags = HideFlags.HideAndDontSave };
        Camera camera = go.AddComponent<Camera>();
        Camera main = Camera.main;
        if (main != null)
        {
            camera.CopyFrom(main);
        }

        camera.fieldOfView = 62f;
        camera.nearClipPlane = 0.3f;
        camera.farClipPlane = 3000f;
        RenderTexture target = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        camera.targetTexture = target;
        Texture2D image = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        int n = centre.Length;
        Bounds bounds = new Bounds(centre[0], Vector3.zero);
        foreach (Vector3 c in centre) bounds.Encapsulate(c);
        int saved = 0;
        for (int k = 0; k < 14; k++)
        {
            if (k < 12)
            {
                int i = n * k / 12;
                Vector3 ahead = centre[(i + 22) % n];
                Vector3 back = centre[(i - 6 + n) % n];
                camera.transform.position = back + Vector3.up * 3.2f;
                camera.transform.rotation = Quaternion.LookRotation(ahead + Vector3.up * 1.2f - camera.transform.position, Vector3.up);
            }
            else
            {
                Vector3 look = bounds.center;
                Vector3 from = k == 12 ? new Vector3(bounds.center.x, 0f, bounds.min.z) + new Vector3(-60f, 140f, -150f) : new Vector3(bounds.max.x, 0f, bounds.max.z) + new Vector3(80f, 110f, 90f);
                camera.transform.position = from;
                camera.transform.rotation = Quaternion.LookRotation(look - from, Vector3.up);
            }

            camera.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            image.Apply();
            RenderTexture.active = previous;
            File.WriteAllBytes($"Capturas/{scene.name}_vista_{k + 1:00}.png", image.EncodeToPNG());
            saved++;
        }

        camera.targetTexture = null;
        Object.DestroyImmediate(go);
        Object.DestroyImmediate(target);
        Object.DestroyImmediate(image);
        Debug.Log($"[GripArt] Fotos: {saved} vistas de {scene.name} en Capturas/.");
    }
}
