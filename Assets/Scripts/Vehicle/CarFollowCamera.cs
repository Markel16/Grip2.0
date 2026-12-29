using UnityEngine;
using UnityEngine.InputSystem;


[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class CarFollowCamera : MonoBehaviour
{
    private enum ViewKind
    {

        Chase,

        Mounted
    }

    private enum ForwardAxis
    {
        Auto,
        PlusZ,
        MinusZ,
        PlusX,
        MinusX
    }

    [System.Serializable]
    private sealed class CameraView
    {
        public string name = "TV";
        public ViewKind kind = ViewKind.Chase;
        [Tooltip("x = derecha, y = arriba, z = delante, respecto al coche. En Chase, z negativo = metros por detrás.")]
        public Vector3 offset = new Vector3(0f, 3f, -7f);
        [Min(0f)] public float lookAheadDistance = 6f;
        public float lookAtHeight = 0.5f;
        [Range(1f, 179f)] public float fieldOfView = 60f;
        [Tooltip("Cuánto le afectan los efectos de velocidad (campo de visión, vibración). 0 = nada.")]
        [Range(0f, 1f)] public float speedEffectScale = 1f;

        public CameraView(string name, ViewKind kind, Vector3 offset, float lookAheadDistance, float lookAtHeight, float fieldOfView, float speedEffectScale)
        {
            this.name = name;
            this.kind = kind;
            this.offset = offset;
            this.lookAheadDistance = lookAheadDistance;
            this.lookAtHeight = lookAtHeight;
            this.fieldOfView = fieldOfView;
            this.speedEffectScale = speedEffectScale;
        }
    }

    [Header("Target")]
    [SerializeField] private ArcadeCarController target;

    [Header("Views")]
    [SerializeField] private CameraView[] views =
    {
        new CameraView("TV", ViewKind.Chase, new Vector3(0f, 3f, -7f), 6f, 0.5f, 60f, 1f),
        new CameraView("TV lejana", ViewKind.Chase, new Vector3(0f, 4.5f, -11f), 10f, 0.5f, 55f, 1f),
        new CameraView("T-Cam", ViewKind.Mounted, new Vector3(0f, 1.05f, -0.35f), 20f, 0.6f, 65f, 0.6f),
        new CameraView("Cockpit", ViewKind.Mounted, new Vector3(0f, 0.55f, 0.05f), 20f, 0.45f, 72f, 0.6f),
        new CameraView("Morro", ViewKind.Mounted, new Vector3(0f, 0.1f, 1.15f), 20f, 0.1f, 70f, 0.8f)
    };
    [SerializeField, Min(0)] private int startingView;
    [SerializeField] private Key changeViewKey = Key.C;
    [SerializeField, Min(0f)] private float viewNameSeconds = 1.5f;
    [Tooltip("Plano de recorte cercano en las cámaras montadas, para que no se corte el coche al estar tan cerca.")]
    [SerializeField, Min(0.01f)] private float mountedNearClipPlane = 0.05f;

    [Header("Car Forward")]
    [Tooltip("Eje del coche que es su morro. Auto: lo aprende al conducir y lo dice en la consola; después puedes fijarlo aquí para que la cámara salga bien desde el principio.")]
    [SerializeField] private ForwardAxis carForwardAxis = ForwardAxis.Auto;
    [SerializeField, Min(1f)] private float learnForwardMinSpeedKph = 15f;
    [SerializeField, Min(0f)] private float learnForwardSmoothing = 2f;

    [Header("Heading")]
    [Tooltip("Rapidez con la que la cámara vuelve detrás del morro tras un giro, un trompo o un choque.")]
    [SerializeField, Min(0f)] private float headingSmoothing = 4f;
    [Tooltip("Si el coche está más inclinado que esto (volcado o de lado), la cámara no gira con él hasta que vuelva a estar sobre las ruedas.")]
    [SerializeField, Range(0f, 90f)] private float maximumTiltForHeading = 60f;

    [Header("Smoothing")]
    [SerializeField, Min(0f)] private float positionSmoothing = 8f;
    [SerializeField, Min(0f)] private float rotationSmoothing = 10f;
    [Tooltip("Suavizado de giro en las cámaras montadas. Más alto = más pegada al coche.")]
    [SerializeField, Min(0f)] private float mountedRotationSmoothing = 25f;

    [Header("Speed Effects")]
    [Tooltip("Velocidad a la que los efectos llegan a su máximo.")]
    [SerializeField, Min(1f)] private float fullEffectSpeedKph = 160f;
    [SerializeField, Min(0f)] private float speedEffectSmoothing = 3f;
    // Antes se abría 18° de forma lineal desde parado y parecía ojo de pez: ahora menos, y solo a partir de cierta velocidad.
    [Tooltip("Grados que se abre el campo de visión a máxima velocidad (antes 18, demasiado: ojo de pez).")]
    [SerializeField, Min(0f)] private float extraFieldOfViewAtTopSpeed = 8f;
    [Tooltip("Por debajo de esta velocidad el campo de visión no se abre. Desde aquí hasta Full Effect Speed se abre de forma suave.")]
    [SerializeField, Min(0f)] private float fieldOfViewStartSpeedKph = 50f;
    [Tooltip("Metros extra que la cámara se aleja a máxima velocidad (solo Chase).")]
    [SerializeField, Min(0f)] private float extraDistanceAtSpeed = 1.5f;
    [Tooltip("Metros que la cámara baja a máxima velocidad (solo Chase).")]
    [SerializeField, Min(0f)] private float heightDropAtSpeed = 0.5f;

    [Header("Shake")]
    [SerializeField, Min(0f)] private float shakeAmplitude = 0.06f;
    [SerializeField, Min(0f)] private float shakeFrequency = 18f;
    [Tooltip("Por debajo de este porcentaje de velocidad no hay vibración.")]
    [SerializeField, Range(0f, 1f)] private float shakeStartSpeedFraction = 0.4f;
    [Tooltip("Vibración extra al ir por superficies rugosas como la hierba.")]
    [SerializeField, Min(0f)] private float surfaceShakeAmplitude = 0.15f;
    [SerializeField, Min(0f)] private float surfaceShakeFrequency = 28f;

    [Header("Lean")]
    [Tooltip("Grados de inclinación de la cámara por cada rad/s de giro del coche (solo Chase).")]
    [SerializeField, Min(0f)] private float leanPerYawRate = 3f;
    [SerializeField, Min(0f)] private float maximumLeanDegrees = 5f;
    [SerializeField, Min(0f)] private float leanSmoothing = 5f;

    private Camera followCamera;
    private Rigidbody targetBody;
    private float defaultNearClipPlane;
    private int currentViewIndex;
    private float viewNameTimer;
    private Vector3 heading;
    private Vector3 localCarForward;
    private bool localForwardFromMotion;
    private bool learnedForwardReported;
    private Vector3 smoothedPosition;
    private Quaternion smoothedRotation;
    private float speedFactor;
    private float lean;
    private bool snapOnNextLateUpdate;
    private GUIStyle viewNameStyle;

    private CameraView CurrentView => views[currentViewIndex];

    // Vista aérea (estilo maqueta, con desenfoque tilt-shift de GripArtStyle). Se añade en Play si no está en la lista.
    public const string AerialViewName = "Aérea";
    public bool IsAerialView => views != null && views.Length > 0 && currentViewIndex < views.Length && CurrentView.name == AerialViewName;
    public float FocusDistance => target != null ? Vector3.Distance(transform.position, target.transform.position) : 0f;

    private void AddAerialView()
    {
        if (views == null)
        {
            return;
        }

        foreach (CameraView view in views)
        {
            if (view != null && view.name == AerialViewName)
            {
                return;
            }
        }

        CameraView[] withAerial = new CameraView[views.Length + 1];
        System.Array.Copy(views, withAerial, views.Length);
        withAerial[views.Length] = new CameraView(AerialViewName, ViewKind.Chase, new Vector3(0f, 20f, -22f), 14f, 0f, 34f, 0f);
        views = withAerial;
    }

    private void Awake()
    {
        followCamera = GetComponent<Camera>();
        defaultNearClipPlane = followCamera.nearClipPlane;
    }

    private void Start()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        AddAerialView();

        if (target == null)
        {
            target = FindPlayerCar();
        }

        if (target == null)
        {
            Debug.LogError("CarFollowCamera no tiene coche asignado en Target y no encontró el del jugador.", this);
            enabled = false;
            return;
        }

        if (transform == target.transform)
        {
            Debug.LogError("CarFollowCamera debe ir en la cámara, no en el coche al que sigue.", this);
            enabled = false;
            return;
        }

        // Si la cámara es hija del coche heredaría sus giros encima de los suyos; se suelta para que se mueva sola.
        if (transform.IsChildOf(target.transform))
        {
            transform.SetParent(null, true);
            Debug.LogWarning($"'{name}' estaba dentro de '{target.name}'. Se ha sacado al empezar; sácala también en la jerarquía para que no vuelva a pasar.", this);
        }

        if (views == null || views.Length == 0)
        {
            Debug.LogError("CarFollowCamera necesita al menos una vista.", this);
            enabled = false;
            return;
        }

        // Una cámara puesta en el coche se dibujaría encima de esta y taparía el cambio de vistas.
        foreach (Camera carCamera in target.GetComponentsInChildren<Camera>())
        {
            if (carCamera != followCamera && carCamera.targetTexture == null)
            {
                carCamera.enabled = false;
                AudioListener carListener = carCamera.GetComponent<AudioListener>();
                if (carListener != null)
                {
                    carListener.enabled = false;
                }

                Debug.LogWarning($"Se ha desactivado la cámara de '{carCamera.name}': las vistas las maneja '{name}'. Quítala del coche en la jerarquía.", carCamera);
            }
        }

        foreach (Camera other in FindObjectsByType<Camera>())
        {
            if (other != followCamera && other.enabled && other.targetTexture == null && other.depth >= followCamera.depth)
            {
                Debug.LogWarning($"La cámara '{other.name}' se dibuja encima de '{name}' y tapa el cambio de vistas. Quítala o baja su Depth.", other);
            }
        }

        currentViewIndex = Mathf.Clamp(startingView, 0, views.Length - 1);
        SnapToTarget();
        // Se vuelve a colocar justo antes del primer fotograma por si otro script mueve el coche en su Start.
        snapOnNextLateUpdate = true;
    }

    private void Update()
    {
        // En pausa o en el minijuego del pit stop (allí la Y es uno de los botones) no se cambia de cámara.
        if (!Application.isPlaying || PauseMenu.IsPaused || PitStopScreen.MinigameOpen)
        {
            return;
        }

        bool keyPressed = Keyboard.current != null && Keyboard.current[changeViewKey].wasPressedThisFrame;
        bool buttonPressed = Gamepad.current != null && Gamepad.current.buttonNorth.wasPressedThisFrame;
        if (keyPressed || buttonPressed)
        {
            NextView();
        }

        viewNameTimer = Mathf.Max(0f, viewNameTimer - Time.deltaTime);
    }

    private void LateUpdate()
    {
        if (!Application.isPlaying)
        {
            PlaceInEditor();
            return;
        }

        if (target == null)
        {
            return;
        }

        if (snapOnNextLateUpdate)
        {
            snapOnNextLateUpdate = false;
            SnapToTarget();
            return;
        }

        float deltaTime = Time.deltaTime;
        UpdateCarForward(Blend(learnForwardSmoothing, deltaTime));
        UpdateHeading(Blend(headingSmoothing, deltaTime));
        UpdateSpeedEffects(deltaTime);

        CameraView view = CurrentView;
        GetDesiredPose(view, out Vector3 desiredPosition, out Quaternion desiredRotation);
        if (view.kind == ViewKind.Mounted)
        {
            // Pegada al coche: la posición no se suaviza para que no parezca que flota.
            smoothedPosition = desiredPosition;
            smoothedRotation = Quaternion.Slerp(smoothedRotation, desiredRotation, Blend(mountedRotationSmoothing, deltaTime));
        }
        else
        {
            smoothedPosition = Vector3.Lerp(smoothedPosition, desiredPosition, Blend(positionSmoothing, deltaTime));
            smoothedRotation = Quaternion.Slerp(smoothedRotation, desiredRotation, Blend(rotationSmoothing, deltaTime));
        }

        // La vibración y la inclinación se aplican después del suavizado para que no queden filtradas.
        float viewLean = view.kind == ViewKind.Chase ? lean : 0f;
        transform.SetPositionAndRotation(
            smoothedPosition + GetShakeOffset(view.speedEffectScale),
            smoothedRotation * Quaternion.Euler(0f, 0f, viewLean));
        followCamera.fieldOfView = view.fieldOfView + extraFieldOfViewAtTopSpeed * FieldOfViewFactor() * view.speedEffectScale;
    }

    // Fuera de Play: deja la cámara en la vista inicial detrás del coche, sin suavizado ni efectos.
    private void PlaceInEditor()
    {
        if (target == null || views == null || views.Length == 0 || transform.IsChildOf(target.transform))
        {
            return;
        }

        currentViewIndex = Mathf.Clamp(startingView, 0, views.Length - 1);
        localCarForward = GetInitialLocalForward();
        heading = Flatten(CarForward, Vector3.forward);
        speedFactor = 0f;

        CameraView view = CurrentView;
        GetDesiredPose(view, out Vector3 position, out Quaternion rotation);
        // Solo se escribe si cambia, para no marcar la escena como modificada en cada repintado.
        if ((transform.position - position).sqrMagnitude > 0.0001f || Quaternion.Angle(transform.rotation, rotation) > 0.01f)
        {
            transform.SetPositionAndRotation(position, rotation);
        }

        if (followCamera != null && !Mathf.Approximately(followCamera.fieldOfView, view.fieldOfView))
        {
            followCamera.fieldOfView = view.fieldOfView;
        }
    }

    public void NextView()
    {
        currentViewIndex = (currentViewIndex + 1) % views.Length;
        viewNameTimer = viewNameSeconds;
        SnapToView();
    }

    public void SnapToTarget()
    {
        if (target == null)
        {
            return;
        }

        targetBody = target.GetComponent<Rigidbody>();
        localCarForward = GetInitialLocalForward();
        // Con el morro del modelo ya se sabe dónde está delante: al conducir solo se afina, no se vuelve a decidir.
        localForwardFromMotion = carForwardAxis == ForwardAxis.Auto && target.GetComponentInChildren<VisualWheelSync>() != null;
        learnedForwardReported = localForwardFromMotion;
        heading = Flatten(CarForward, Vector3.forward);
        speedFactor = 0f;
        lean = 0f;
        SnapToView();
    }

    // Al cambiar de cámara se corta directamente, como en la tele, en vez de hacer un barrido.
    private void SnapToView()
    {
        if (target == null)
        {
            return;
        }

        CameraView view = CurrentView;
        GetDesiredPose(view, out smoothedPosition, out smoothedRotation);
        transform.SetPositionAndRotation(smoothedPosition, smoothedRotation);
        if (followCamera != null)
        {
            followCamera.fieldOfView = view.fieldOfView;
            followCamera.nearClipPlane = view.kind == ViewKind.Mounted ? mountedNearClipPlane : defaultNearClipPlane;
        }
    }

    private Vector3 CarForward => target.transform.TransformDirection(localCarForward).normalized;

    // El morro del coche en su espacio local: el eje elegido en el Inspector o, en Auto, el del ArcadeCarController.
    private Vector3 GetInitialLocalForward()
    {
        switch (carForwardAxis)
        {
            case ForwardAxis.PlusZ: return Vector3.forward;
            case ForwardAxis.MinusZ: return Vector3.back;
            case ForwardAxis.PlusX: return Vector3.right;
            case ForwardAxis.MinusX: return Vector3.left;
            default:
                // Si el coche lleva un modelo puesto con la herramienta, su morro es el bueno.
                VisualWheelSync modelWheel = target.GetComponentInChildren<VisualWheelSync>();
                if (modelWheel != null && modelWheel.TryGetModelForward(out Vector3 modelForward))
                {
                    Vector3 modelLocal = target.transform.InverseTransformDirection(modelForward);
                    modelLocal.y = 0f;
                    if (modelLocal.sqrMagnitude > 0.0001f)
                    {
                        return modelLocal.normalized;
                    }
                }

                Vector3 local = target.transform.InverseTransformDirection(target.WorldForward);
                local.y = 0f;
                return local.sqrMagnitude > 0.0001f ? local.normalized : Vector3.forward;
        }
    }

    private bool IsCarUpright => Vector3.Angle(target.transform.up, Vector3.up) <= maximumTiltForHeading;

    // Solo en Auto: aprende en el espacio del coche hacia dónde avanza cuando conduce limpio
    // (recto, sobre las ruedas y deprisa). Así un choque, un trompo o un vuelco no lo estropean.
    private void UpdateCarForward(float blend)
    {
        if (carForwardAxis != ForwardAxis.Auto || targetBody == null
            || target.CurrentSpeedKph < learnForwardMinSpeedKph
            || Vector3.Angle(target.transform.up, Vector3.up) > 15f
            || Mathf.Abs(targetBody.angularVelocity.y) > 0.5f)
        {
            return;
        }

        Vector3 localVelocity = target.transform.InverseTransformDirection(targetBody.linearVelocity);
        localVelocity.y = 0f;
        if (localVelocity.sqrMagnitude < 0.01f)
        {
            return;
        }

        Vector3 desired = localVelocity.normalized;
        if (localForwardFromMotion)
        {
            // Marcha atrás no le da la vuelta, y un derrape fuerte no cuenta.
            if (Vector3.Dot(desired, localCarForward) < 0f)
            {
                desired = -desired;
            }

            if (Vector3.Angle(desired, localCarForward) > 30f)
            {
                return;
            }

            localCarForward = Vector3.Slerp(localCarForward, desired, blend).normalized;
            return;
        }

        localCarForward = desired;
        localForwardFromMotion = true;
        if (!learnedForwardReported)
        {
            learnedForwardReported = true;
            Debug.Log($"CarFollowCamera: el morro de '{target.name}' es su eje local {DescribeAxis(desired)}. "
                + "Elige ese eje en 'Car Forward Axis' de la cámara para que salga bien colocada desde el principio.", this);
        }
    }

    private static string DescribeAxis(Vector3 local)
    {
        if (Mathf.Abs(local.x) > Mathf.Abs(local.z))
        {
            return local.x > 0f ? "+X (Plus X)" : "-X (Minus X)";
        }

        return local.z > 0f ? "+Z (Plus Z)" : "-Z (Minus Z)";
    }

    // La cámara de TV va siempre detrás del morro del coche, no de hacia dónde sale despedido,
    // así que tras un choque o un trompo se recoloca sola. Volcado, se queda quieta hasta que vuelve a estar sobre las ruedas.
    private void UpdateHeading(float blend)
    {
        if (!IsCarUpright)
        {
            return;
        }

        Vector3 desired = Flatten(CarForward, heading);
        heading = Vector3.Slerp(heading, desired, blend).normalized;
    }

    private void UpdateSpeedEffects(float deltaTime)
    {
        float targetSpeedFactor = Mathf.Clamp01(target.CurrentSpeedKph / fullEffectSpeedKph);
        speedFactor = Mathf.Lerp(speedFactor, targetSpeedFactor, Blend(speedEffectSmoothing, deltaTime));

        float yawRate = targetBody != null ? targetBody.angularVelocity.y : 0f;
        float targetLean = Mathf.Clamp(-yawRate * leanPerYawRate * speedFactor, -maximumLeanDegrees, maximumLeanDegrees);
        lean = Mathf.Lerp(lean, targetLean, Blend(leanSmoothing, deltaTime));
    }

    // 0 por debajo de Field Of View Start Speed, sube suave (sin escalón) hasta 1 a Full Effect Speed.
    private float FieldOfViewFactor()
    {
        float smoothedSpeedKph = speedFactor * fullEffectSpeedKph;
        float t = Mathf.InverseLerp(fieldOfViewStartSpeedKph, fullEffectSpeedKph, smoothedSpeedKph);
        return t * t * (3f - 2f * t);
    }

    private Vector3 GetShakeOffset(float scale)
    {
        float intensity = Mathf.InverseLerp(shakeStartSpeedFraction, 1f, speedFactor);
        float speedShake = shakeAmplitude * intensity * intensity * scale;
        float surfaceShake = surfaceShakeAmplitude * target.SurfaceRoughness * scale;

        Vector3 offset = Vector3.zero;
        if (speedShake > 0f)
        {
            offset += Noise(Time.time * shakeFrequency, 0f) * speedShake;
        }

        if (surfaceShake > 0f)
        {
            offset += Noise(Time.time * surfaceShakeFrequency, 50f) * surfaceShake;
        }

        return transform.rotation * offset;
    }

    private static Vector3 Noise(float time, float seed)
    {
        return new Vector3(
            Mathf.PerlinNoise(time, seed) * 2f - 1f,
            Mathf.PerlinNoise(seed, time) * 2f - 1f,
            0f);
    }

    private void GetDesiredPose(CameraView view, out Vector3 position, out Quaternion rotation)
    {
        Vector3 carPosition = target.transform.position;
        if (view.kind == ViewKind.Mounted)
        {
            // Usa la orientación real del coche (incluida la inclinación en rampas y derrapes), como una cámara atornillada.
            Vector3 forward = CarForward;
            Vector3 up = target.transform.up;
            Vector3 right = Vector3.Cross(up, forward).normalized;
            position = carPosition + right * view.offset.x + up * view.offset.y + forward * view.offset.z;
            Vector3 mountedLookPoint = carPosition + forward * view.lookAheadDistance + up * view.lookAtHeight;
            rotation = Quaternion.LookRotation(mountedLookPoint - position, up);
            return;
        }

        Vector3 side = Vector3.Cross(Vector3.up, heading);
        float distance = -view.offset.z + extraDistanceAtSpeed * speedFactor * view.speedEffectScale;
        float height = view.offset.y - heightDropAtSpeed * speedFactor * view.speedEffectScale;
        position = carPosition - heading * distance + Vector3.up * height + side * view.offset.x;
        Vector3 lookPoint = carPosition + heading * view.lookAheadDistance + Vector3.up * view.lookAtHeight;
        rotation = Quaternion.LookRotation(lookPoint - position, Vector3.up);
    }

    private void OnGUI()
    {
        if (viewNameTimer <= 0f || views == null || views.Length == 0)
        {
            return;
        }

        if (viewNameStyle == null)
        {
            viewNameStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
        }

        viewNameStyle.fontSize = Mathf.Max(18, Mathf.RoundToInt(Screen.height * 0.035f));
        float alpha = Mathf.Clamp01(viewNameTimer / 0.4f);
        Rect area = new Rect(0f, Screen.height * 0.08f, Screen.width, viewNameStyle.fontSize * 1.6f);

        GUI.color = new Color(0f, 0f, 0f, 0.6f * alpha);
        GUI.Label(new Rect(area.x + 2f, area.y + 2f, area.width, area.height), CurrentView.name, viewNameStyle);
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.Label(area, CurrentView.name, viewNameStyle);
        GUI.color = Color.white;
    }

    private static ArcadeCarController FindPlayerCar()
    {
        foreach (ArcadeCarController car in FindObjectsByType<ArcadeCarController>())
        {
            if (car.GetComponentInParent<ArcadeWaypointAI>() == null)
            {
                return car;
            }
        }

        return null;
    }

    private static float Blend(float smoothing, float deltaTime)
    {
        return 1f - Mathf.Exp(-smoothing * deltaTime);
    }

    private static Vector3 Flatten(Vector3 direction, Vector3 fallback)
    {
        Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
        return flat.sqrMagnitude < 0.0001f ? fallback : flat.normalized;
    }
}
