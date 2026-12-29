using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Efecto de túnel para la cámara del jugador (como los ojos cuando entras y sales de un túnel con sol):
//   - al entrar: un destello corto de la boca del túnel y luego todo oscuro, que se va aclarando (los ojos se acostumbran);
//   - dentro: las luces del techo pasan por encima y cada una da un pequeño destello (y alumbran el coche de verdad);
//   - al salir: un deslumbramiento blanco con mucho bloom que se apaga en un segundo.
// Cuanto más sol hace (RaceWeather: sin nubes ni lluvia), más fuerte. Con lluvia o nublado casi no se nota la entrada
// y la salida; las luces del techo se notan siempre.
// GripUrbanCircuit lo pone en el túnel y le pasa la línea central (Setup). Las luces y los volúmenes de postprocesado
// se crean al empezar; las luces solo se encienden cuando la cámara está cerca.
// F4 (prueba): lleva tu coche lanzado a la entrada del túnel; otra vez F4, a la salida (para ver el destello).
public sealed class GripTunnelLights : MonoBehaviour
{
    [SerializeField] private List<Vector3> path = new List<Vector3>();
    [SerializeField] private float halfWidth = 5f;
    [SerializeField] private float height = 6.4f;

    [Header("Luces del techo")]
    [SerializeField, Min(3f)] private float lightSpacing = 10f;
    [SerializeField] private Color lightColor = new Color(1f, 0.88f, 0.68f);
    [SerializeField, Range(0f, 10f)] private float lightIntensity = 3.5f;
    [SerializeField, Min(1f)] private float lightRange = 11f;
    [SerializeField, Range(0f, 0.5f)] private float pulse = 0.16f;

    [Header("Ojos")]
    [Tooltip("Exposición (EV) del oscuro al entrar con sol; luego se acerca a 'adaptedExposure'.")]
    [SerializeField, Range(-4f, 0f)] private float darkExposure = -1.8f;
    [SerializeField, Range(-3f, 0f)] private float adaptedExposure = -0.55f;
    [SerializeField, Min(0.1f)] private float adaptTime = 1.4f;
    [Tooltip("Exposición extra (EV) del deslumbramiento al salir con sol.")]
    [SerializeField, Range(0f, 4f)] private float flashExposure = 1.7f;
    [SerializeField, Min(0.1f)] private float flashTime = 1.1f;
    [SerializeField, Range(0f, 1f)] private float entryFlash = 0.4f;

    [Header("Prueba")]
    [SerializeField] private Key testKey = Key.F4;

    private readonly List<Light> lights = new List<Light>();
    private readonly List<float> lightAlong = new List<float>();
    private float[] cumulative;
    private Bounds area;
    private Volume darkVolume, flashVolume;
    private bool wasInside;
    private float insideTime, dark, exitFlash, startFlash;
    private bool testAtExit;

    // Desde el editor (GripUrbanCircuit): línea central del túnel en el sentido de la carrera, media anchura y techo.
    public void Setup(List<Vector3> centre, float half, float roof)
    {
        path = new List<Vector3>(centre);
        halfWidth = half;
        height = roof;
    }

    private void Start()
    {
        if (path.Count < 2)
        {
            enabled = false;
            return;
        }

        cumulative = new float[path.Count];
        area = new Bounds(path[0], Vector3.zero);
        for (int i = 1; i < path.Count; i++)
        {
            cumulative[i] = cumulative[i - 1] + Vector3.Distance(path[i - 1], path[i]);
            area.Encapsulate(path[i]);
        }

        area.Expand(new Vector3(halfWidth * 2f + 4f, height + 4f, halfWidth * 2f + 4f));
        Transform holder = new GameObject("Luces del túnel (tiempo real)").transform;
        holder.SetParent(transform, false);
        for (float s = lightSpacing * 0.5f; s < cumulative[cumulative.Length - 1]; s += lightSpacing)
        {
            Light light = new GameObject("Luz").AddComponent<Light>();
            light.transform.SetParent(holder, false);
            light.transform.position = At(s) + Vector3.up * (height - 0.6f);
            light.type = LightType.Point;
            light.color = lightColor;
            light.intensity = lightIntensity;
            light.range = lightRange;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;
            light.enabled = false;
            lights.Add(light);
            lightAlong.Add(s);
        }

        darkVolume = CreateVolume("Túnel: oscuro", 70f, profile =>
        {
            profile.Add<ColorAdjustments>().postExposure.Override(darkExposure);
            Vignette vignette = profile.Add<Vignette>();
            vignette.intensity.Override(0.42f);
            vignette.smoothness.Override(0.5f);
        });
        flashVolume = CreateVolume("Túnel: destello", 71f, profile =>
        {
            profile.Add<ColorAdjustments>().postExposure.Override(flashExposure);
            Bloom bloom = profile.Add<Bloom>();
            bloom.intensity.Override(3.5f);
            bloom.threshold.Override(0.55f);
            bloom.scatter.Override(0.8f);
        });
    }

    private Volume CreateVolume(string name, float priority, System.Action<VolumeProfile> fill)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        Volume volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = priority;
        volume.weight = 0f;
        VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
        fill(profile);
        volume.sharedProfile = profile;
        return volume;
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current[testKey].wasPressedThisFrame)
        {
            LaunchPlayerCar();
        }

        Camera camera = Camera.main;
        if (camera == null)
        {
            return;
        }

        Vector3 eye = camera.transform.position;
        bool near = (area.ClosestPoint(eye) - eye).sqrMagnitude < 160f * 160f;
        foreach (Light light in lights)
        {
            light.enabled = near;
        }

        float sunny = Mathf.Clamp01((1f - RaceWeather.CurrentCloud) * (1f - RaceWeather.CurrentRain * 1.3f));
        float along = 0f;
        bool inside = near && Inside(eye, out along);
        float dt = Time.deltaTime;
        if (inside && !wasInside)
        {
            insideTime = 0f;
            startFlash = entryFlash * sunny;
        }
        else if (!inside && wasInside)
        {
            exitFlash = sunny;
        }

        wasInside = inside;
        insideTime = inside ? insideTime + dt : 0f;

        // Oscuro al entrar (más cuanto más sol), que se va aclarando; fuera, nada.
        float adapted = Mathf.InverseLerp(darkExposure, 0f, adaptedExposure);   // 0 = oscuro del todo, 1 = sin oscuro
        float target = inside ? Mathf.Lerp(1f, 1f - adapted, Mathf.SmoothStep(0f, 1f, insideTime / adaptTime)) * Mathf.Lerp(0.45f, 1f, sunny) : 0f;
        dark = Mathf.Lerp(dark, target, 1f - Mathf.Exp(-dt * (inside ? 14f : 9f)));

        // Destellos: el de la boca al entrar, el de salida (fuerte) y uno pequeño al pasar bajo cada luz.
        startFlash = Mathf.MoveTowards(startFlash, 0f, dt / 0.35f);
        exitFlash = Mathf.MoveTowards(exitFlash, 0f, dt / flashTime);
        float lamp = 0f;
        if (inside)
        {
            foreach (float s in lightAlong)
            {
                float d = (s - along) / 1.6f;
                lamp = Mathf.Max(lamp, Mathf.Exp(-d * d));
            }
        }

        float flash = Mathf.Max(Mathf.Max(startFlash * startFlash, exitFlash * exitFlash), lamp * pulse);
        darkVolume.weight = dark;
        flashVolume.weight = flash;
    }

    // Prueba: el coche del jugador lanzado a 90 km/h hacia la entrada (o, la segunda vez, dentro y cerca de la salida).
    private void LaunchPlayerCar()
    {
        GameObject car = GameObject.Find("Coche");
        Rigidbody body = car != null ? car.GetComponent<Rigidbody>() : null;
        if (body == null || path.Count < 4)
        {
            return;
        }

        float total = cumulative[cumulative.Length - 1];
        // Entrada: 8 m antes de la boca, en la dirección del primer tramo del túnel. Salida: dentro, a 22 m del final.
        float s = testAtExit ? total - 22f : 0f;
        Vector3 p = At(s), ahead = At(Mathf.Min(total, s + 4f));
        Vector3 dir = new Vector3(ahead.x - p.x, 0f, ahead.z - p.z).normalized;
        if (!testAtExit)
        {
            p -= dir * 8f;
        }

        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.position = p + Vector3.up * 0.6f;
        body.rotation = Quaternion.LookRotation(dir, Vector3.up);
        body.transform.SetPositionAndRotation(body.position, body.rotation);
        body.linearVelocity = dir * 25f;
        testAtExit = !testAtExit;
        Debug.Log("[GripArt] Túnel: coche lanzado " + (testAtExit ? "a la entrada" : "hacia la salida") + " (F4 otra vez para la otra prueba).");
    }

    private bool Inside(Vector3 p, out float along)
    {
        along = 0f;
        float best = float.MaxValue;
        int segment = -1;
        float t = 0f;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            Vector3 a = path[i], b = path[i + 1];
            Vector3 ab = new Vector3(b.x - a.x, 0f, b.z - a.z);
            Vector3 ap = new Vector3(p.x - a.x, 0f, p.z - a.z);
            float k = Mathf.Clamp01(Vector3.Dot(ap, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            float d = (ap - ab * k).sqrMagnitude;
            if (d < best)
            {
                best = d;
                segment = i;
                t = k;
            }
        }

        if (segment < 0)
        {
            return false;
        }

        float y = Mathf.Lerp(path[segment].y, path[segment + 1].y, t);
        along = Mathf.Lerp(cumulative[segment], cumulative[segment + 1], t);
        bool ends = (segment == 0 && t <= 0f) || (segment == path.Count - 2 && t >= 1f);
        return !ends && best < (halfWidth + 0.5f) * (halfWidth + 0.5f) && p.y > y - 1f && p.y < y + height - 0.1f;
    }

    private Vector3 At(float s)
    {
        for (int i = 0; i + 1 < path.Count; i++)
        {
            if (s <= cumulative[i + 1])
            {
                return Vector3.Lerp(path[i], path[i + 1], Mathf.InverseLerp(cumulative[i], cumulative[i + 1], s));
            }
        }

        return path[path.Count - 1];
    }

    private void OnDisable()
    {
        if (darkVolume != null) darkVolume.weight = 0f;
        if (flashVolume != null) flashVolume.weight = 0f;
    }
}
