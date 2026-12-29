using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
// Al hacer clic en el modelo o las ruedas en la vista Scene se selecciona el coche entero, no la pieza.
[SelectionBase]
public sealed class ArcadeCarController : MonoBehaviour
{
    [System.Serializable]
    private sealed class WheelSetup
    {
        [SerializeField] private WheelTireWear tire;
        [SerializeField] private Transform visual;
        [SerializeField] private bool steers;
        [SerializeField] private bool isDriven;
        [SerializeField] private bool usesHandbrake;
        [SerializeField, Min(0f)] private float brakeMultiplier = 1f;

        public WheelTireWear Tire => tire;
        public Transform Visual => visual;
        public bool Steers => steers;
        public bool IsDriven => isDriven;
        public bool UsesHandbrake => usesHandbrake;
        public float BrakeMultiplier => brakeMultiplier;
    }

    [Header("Vehicle")]
    [SerializeField] private Rigidbody vehicleBody;
    [SerializeField] private WheelSetup[] wheels = System.Array.Empty<WheelSetup>();
    [SerializeField] private Vector3 localForwardDirection = Vector3.left;
    [Tooltip("Usa como 'delante' el eje Z del Rigidbody, que es hacia donde empujan siempre las WheelCollider "
        + "(girar el objeto de una WheelCollider no cambia hacia dónde empuja). Desmárcalo para usar Local Forward Direction.")]
    [SerializeField] private bool detectForwardFromWheels = true;

    [Header("Input Actions")]
    [SerializeField] private InputActionReference moveAction;
    [SerializeField] private InputActionReference brakeAction;
    [SerializeField] private InputActionReference handbrakeAction;

    [Header("Handling")]
    [SerializeField, Min(0f)] private float maximumSteerAngle = 30f;
    [SerializeField, Range(0f, 1f)] private float highSpeedSteeringFactor = 0.55f;
    [SerializeField, Min(0f)] private float maximumMotorTorque = 1200f;
    [SerializeField, Range(0f, 1f)] private float reverseTorqueMultiplier = 0.5f;
    [SerializeField, Min(0f)] private float maximumBrakeTorque = 2500f;
    [SerializeField, Min(0f)] private float maximumHandbrakeTorque = 3500f;
    [SerializeField, Min(1f)] private float maximumSpeedKph = 160f;

    [Header("Fuel")]
    [SerializeField, Min(0.1f)] private float fuelCapacityLiters = 40f;
    [SerializeField, Min(0f)] private float fuelConsumptionPerSecond = 0.15f;
    [SerializeField, Min(0f)] private float fuelRemainingLiters = 40f;

    [Header("Surface Effects")]
    [Tooltip("Aceleración vertical máxima de los baches en una superficie con rugosidad 1.")]
    [SerializeField, Min(0f)] private float bumpAcceleration = 8f;
    [SerializeField, Min(0f)] private float bumpFrequency = 6f;
    [Tooltip("Velocidad a partir de la cual los baches se notan al máximo.")]
    [SerializeField, Min(1f)] private float fullBumpSpeedKph = 80f;

    [Header("Estabilidad (F1)")]
    [Tooltip("Cuánto se baja el centro de masas respecto al automático (metros, en el espacio del coche). Más negativo = se inclina menos en curva.")]
    [SerializeField] private Vector3 centerOfMassOffset = new Vector3(0f, -0.35f, 0f);
    [Tooltip("Carga aerodinámica: fuerza hacia abajo = coeficiente × velocidad² (m/s). Pega el coche al suelo y da más agarre cuanto más rápido va.")]
    [SerializeField, Min(0f)] private float downforceCoefficient = 3f;
    [Tooltip("Barra estabilizadora: cuánto se resiste el coche a inclinarse de lado en las curvas.")]
    [SerializeField, Min(0f)] private float antiRollStiffness = 20f;
    [Tooltip("Amortigua el balanceo lateral para que no rebote.")]
    [SerializeField, Min(0f)] private float antiRollDamping = 4f;
    [Tooltip("Gravedad extra (en 'g') solo cuando las 4 ruedas están en el aire: al pasar una cresta o una rampa el coche vuelve " +
        "enseguida al suelo en vez de salir volando. Con alguna rueda en el suelo no hace nada, así que no cambia la conducción.")]
    [SerializeField, Min(0f)] private float airborneExtraGravity = 1.5f;

    [Header("Frenada (F1)")]
    [Tooltip("Frena con las 4 ruedas repartiendo la fuerza con Front Brake Bias, en vez de usar el Brake Multiplier de cada rueda.")]
    [SerializeField] private bool useBrakeBias = true;
    [Tooltip("Parte de la frenada que hacen las ruedas que giran (delanteras). En F1 ronda el 0,55–0,6.")]
    [SerializeField, Range(0f, 1f)] private float frontBrakeBias = 0.58f;
    [Tooltip("Deceleración extra al frenar (m/s²) a máxima velocidad: simula los frenos de carbono y la carga aerodinámica. 9,8 = 1 g.")]
    [SerializeField, Min(0f)] private float brakeAssistDeceleration = 30f;
    [Tooltip("Parte de esa deceleración extra que queda a baja velocidad (en F1 se frena mucho más fuerte a alta velocidad).")]
    [SerializeField, Range(0f, 1f)] private float lowSpeedBrakeAssist = 0.35f;
    [Tooltip("ABS: si una rueda se va a bloquear al frenar, se le quita freno para que no derrape. Los F1 no llevan; la IA sí, para no trompear.")]
    [SerializeField] private bool antiLockBrakes;
    [Tooltip("Control de estabilidad (0 = nada, 1 = fuerte): si el coche gira más (o menos) de lo que pide el volante, lo corrige para que no trompee. "
        + "Pensado para los coches de la IA; el del jugador va sin él.")]
    [SerializeField, Range(0f, 1f)] private float stabilityAssist;
    [Tooltip("Si vas hacia delante, la tecla de marcha atrás (S / abajo) frena; solo da marcha atrás casi parado.")]
    [SerializeField] private bool reverseKeyBrakesWhenMoving = true;
    [SerializeField, Min(0f)] private float reverseEngageSpeedKph = 3f;

    [Header("Derrape con freno de mano")]
    [Tooltip("Segundos que tarda el freno de mano en apretarse del todo (antes era instantáneo).")]
    [SerializeField, Min(0.01f)] private float handbrakeRampSeconds = 0.3f;
    [Tooltip("A partir de esta velocidad el freno de mano empieza a hacer derrapar en vez de frenar en seco.")]
    [SerializeField, Min(0f)] private float driftMinSpeedKph = 35f;
    [Tooltip("A esta velocidad el derrape es completo.")]
    [SerializeField, Min(1f)] private float driftFullSpeedKph = 90f;
    [Tooltip("Agarre lateral que les queda a las ruedas traseras con el freno de mano a fondo y a velocidad. Menos = derrapa más.")]
    [SerializeField, Range(0.05f, 1f)] private float handbrakeRearGrip = 0.35f;
    [Tooltip("Parte de la fuerza de frenado del freno de mano que queda a alta velocidad (a baja velocidad frena entero).")]
    [SerializeField, Range(0f, 1f)] private float handbrakeBrakeAtSpeed = 0.2f;
    [Tooltip("Ayuda a girar el coche al derrapar con el freno de mano y la dirección (rad/s²).")]
    [SerializeField, Min(0f)] private float driftYawAssist = 1.5f;

    [Header("Derrape al acelerar de golpe")]
    [SerializeField] private bool powerSlide = true;
    [Tooltip("Agarre lateral trasero en el momento del acelerón. Menos = coletazo más grande.")]
    [SerializeField, Range(0.05f, 1f)] private float powerSlideRearGrip = 0.6f;
    [Tooltip("Cuánto dura el coletazo (segundos).")]
    [SerializeField, Min(0.05f)] private float powerSlideSeconds = 0.6f;
    [Tooltip("Giro del coletazo (rad/s²). Va hacia donde gira el volante; recto, a un lado u otro.")]
    [SerializeField, Min(0f)] private float powerSlideYaw = 1.2f;
    [SerializeField, Min(0f)] private float powerSlideMinSpeedKph = 10f;
    [SerializeField, Min(0f)] private float powerSlideMaxSpeedKph = 120f;

    [Header("Física estable (sin temblores)")]
    [Tooltip("Pasos internos con los que Unity calcula las ruedas en cada paso de física (despacio / deprisa). "
        + "Con pocos, las ruedas vibran y el coche tiembla.")]
    [SerializeField, Range(1, 30)] private int wheelSubstepsSlow = 12;
    [SerializeField, Range(1, 30)] private int wheelSubstepsFast = 15;
    [Tooltip("Dónde empujan las ruedas: 0 = desde el suelo (el coche cabecea al frenar y se inclina en las curvas); "
        + "1 = a la altura del centro de masas (va plano y estable, como un F1).")]
    [SerializeField, Range(0f, 1f)] private float wheelForcesAtCenterOfMass = 1f;
    [Tooltip("Rozamiento mínimo del eje de cada rueda. El de Unity (0.25) deja que las ruedas vibren al acelerar.")]
    [SerializeField, Min(0f)] private float minimumWheelDampingRate = 1f;
    [Tooltip("Inercia mínima de cabeceo, en veces masa × (distancia entre ejes / 2)². La que calcula Unity para este coche "
        + "es tan pequeña que la suspensión hace vibrar el morro. 0 = dejar la de Unity.")]
    [SerializeField, Min(0f)] private float minimumPitchInertia = 1f;

    [Header("Sensación de conducción")]
    [Tooltip("Lo rápido que gira el volante del jugador hacia un lado (de recto a tope = 1 / este valor segundos). "
        + "Con teclado evita los volantazos.")]
    [SerializeField, Min(0.5f)] private float steerSpeed = 5f;
    [Tooltip("Lo rápido que vuelve el volante al centro o cambia de lado.")]
    [SerializeField, Min(0.5f)] private float steerReturnSpeed = 8f;
    [Tooltip("Suavidad del volante (segundos): el volante arranca despacio, coge velocidad y se asienta al llegar, "
        + "en vez de moverse a ritmo fijo. 0 = como antes (lineal). Más alto = más progresivo pero responde más tarde.")]
    [SerializeField, Range(0f, 0.3f)] private float steerSmoothing = 0.04f;
    [Tooltip("Empuje extra al acelerar (m/s²) con el coche despacio; se reduce hasta 0 a la velocidad máxima. "
        + "Hace que salga disparado de las curvas sin que patinen las ruedas.")]
    [SerializeField, Min(0f)] private float launchBoostAcceleration = 5f;
    [Tooltip("Control de tracción: si las ruedas motrices patinan más que esto se les quita motor poco a poco (0 = sin control).")]
    [SerializeField, Min(0f)] private float tractionControlSlip = 0.3f;
    [Tooltip("Ayuda anti-trompos: si el coche se cruza más de lo normal, lo endereza hacia donde va. 0 = sin ayuda.")]
    [SerializeField, Range(0f, 1f)] private float spinRecovery = 0.7f;
    [Tooltip("Ángulo de derrape (grados) que se deja libre. Con el freno de mano se permite el triple para poder derrapar.")]
    [SerializeField, Range(5f, 45f)] private float allowedSlipAngle = 12f;

    [Header("Giro arcade")]
    [Tooltip("Volante inteligente: las ruedas delanteras no giran más allá del punto de máximo agarre (grados de deslizamiento). "
        + "Pasado ese punto se arrastran y el coche gira MENOS. Así, girar a tope siempre da el máximo giro. 0 = desactivado.")]
    [SerializeField, Range(0f, 20f)] private float optimalFrontSlipAngle = 11f;
    [Tooltip("Agarre lateral de las ruedas delanteras (1 = el de las WheelCollider). Más alto = el morro entra más en las curvas.")]
    [SerializeField, Range(0.5f, 3f)] private float frontLateralGrip = 1.7f;
    [Tooltip("Agarre lateral de las ruedas traseras (1 = el de las WheelCollider). Más alto = la trasera derrapa menos.")]
    [SerializeField, Range(0.5f, 3f)] private float rearLateralGrip = 1.8f;

    [Header("Mando (gamepad)")]
    [Tooltip("Conducir con mando: stick izquierdo = volante, RT = acelerar, LT = frenar (y marcha atrás casi parado), "
        + "A = freno de mano. Funciona a la vez que el teclado. Solo en el coche del jugador.")]
    [SerializeField] private bool gamepadEnabled = true;
    [Tooltip("Zona muerta extra del stick (Unity ya ignora el 12,5 % del centro). Súbela solo si el coche gira solo con el stick suelto.")]
    [SerializeField, Range(0f, 0.4f)] private float gamepadSteerDeadzone = 0f;
    [Tooltip("Respuesta del stick: 1 = lineal. Más alto = más fino en el centro (pequeñas correcciones) sin perder el giro a tope.")]
    [SerializeField, Range(1f, 3f)] private float gamepadSteerCurve = 1.3f;
    [Tooltip("Los gatillos por debajo de este valor no cuentan (evita que el coche acelere o frene solo).")]
    [SerializeField, Range(0f, 0.3f)] private float gamepadTriggerDeadzone = 0.05f;
    [Tooltip("Vibración del mando al derrapar, bloquear ruedas, patinar, pisar grava/hierba o chocar.")]
    [SerializeField] private bool gamepadVibration = true;
    [SerializeField, Range(0f, 1f)] private float gamepadVibrationStrength = 0.6f;

    private readonly List<InputAction> actionsEnabledByThisController = new List<InputAction>();
    private float steeringInput;
    private float throttleInput;
    private float reverseInput;
    private float brakeInput;
    private float handbrakeInput;
    private bool externalInputMode;
    private bool pitStopHeld;
    private bool raceStartHeld;
    private float smoothedHandbrake;
    private float previousThrottle;
    private float powerSlideTimer;
    private float powerSlideDirection = 1f;
    private float smoothedSteering;
    private float steeringVelocity;
    private float throttleReleasedSeconds;
    private float powerSlideCooldown;
    private float currentDrift;
    private Gamepad rumblePad;
    private float rumbleLow;
    private float rumbleHigh;
    private float impactRumble;
    private Vector3 lastVelocityForRumble;

    public float FuelCapacityLiters => fuelCapacityLiters;
    public float FuelRemainingLiters => fuelRemainingLiters;
    public float CurrentSpeedKph => vehicleBody != null ? vehicleBody.linearVelocity.magnitude * 3.6f : 0f;
    public Vector3 WorldForward => transform.TransformDirection(LocalForward);
    private Vector3 resolvedLocalForward;
    private bool localForwardResolved;
    public float SurfaceRoughness { get; private set; }
    public float AverageTireWearPercent
    {
        get
        {
            if (wheels == null || wheels.Length == 0)
            {
                return 0f;
            }

            float totalWear = 0f;
            int tireCount = 0;
            foreach (WheelSetup wheel in wheels)
            {
                if (wheel == null || wheel.Tire == null)
                {
                    continue;
                }

                totalWear += wheel.Tire.WearPercent;
                tireCount++;
            }

            return tireCount > 0 ? totalWear / tireCount : 0f;
        }
    }

    private void Awake()
    {
        fuelCapacityLiters = Mathf.Max(0.1f, fuelCapacityLiters);
        fuelRemainingLiters = Mathf.Clamp(fuelRemainingLiters, 0f, fuelCapacityLiters);
        ApplyCenterOfMass();
        EnsurePitchInertia();
        ConfigureWheelsForStability();
        // Escudo entre coches: evita que al chocar se monten uno encima del otro y salgan volando.
        if (GetComponent<CarCollisionShield>() == null)
        {
            gameObject.AddComponent<CarCollisionShield>();
        }
    }

    // Sube la inercia de cabeceo (girar alrededor del eje que va de rueda izquierda a derecha) si es demasiado baja.
    private void EnsurePitchInertia()
    {
        if (vehicleBody == null || minimumPitchInertia <= 0f || wheels == null || wheels.Length == 0)
        {
            return;
        }

        float halfWheelbase = GetWheelbase() * 0.5f;
        float target = vehicleBody.mass * halfWheelbase * halfWheelbase * minimumPitchInertia;
        Vector3 pitchAxis = vehicleBody.transform.InverseTransformDirection(
            transform.TransformDirection(Vector3.Cross(Vector3.up, LocalForward))).normalized;

        // El tensor de inercia está en sus ejes principales; se busca el que coincide con el de cabeceo.
        Vector3 tensor = vehicleBody.inertiaTensor;
        Quaternion tensorRotation = vehicleBody.inertiaTensorRotation;
        int pitchIndex = -1;
        float bestAlignment = 0f;
        for (int i = 0; i < 3; i++)
        {
            Vector3 principal = Vector3.zero;
            principal[i] = 1f;
            float alignment = Mathf.Abs(Vector3.Dot(tensorRotation * principal, pitchAxis));
            if (alignment > bestAlignment)
            {
                bestAlignment = alignment;
                pitchIndex = i;
            }
        }

        if (pitchIndex < 0 || bestAlignment < 0.95f || tensor[pitchIndex] >= target)
        {
            return;
        }

        tensor[pitchIndex] = target;
        vehicleBody.inertiaTensor = tensor;
        vehicleBody.inertiaTensorRotation = tensorRotation;
    }

    // Ajustes de las WheelCollider que quitan los temblores (medido: el cabeceo rápido baja de ~25 a ~4 grados/s por paso).
    private void ConfigureWheelsForStability()
    {
        if (vehicleBody == null || wheels == null)
        {
            return;
        }

        bool substepsConfigured = false;
        Vector3 centerOfMass = vehicleBody.worldCenterOfMass;
        foreach (WheelSetup wheel in wheels)
        {
            WheelCollider wheelCollider = wheel != null && wheel.Tire != null ? wheel.Tire.Collider : null;
            if (wheelCollider == null)
            {
                continue;
            }

            // Se configura una vez por coche (vale para todas sus ruedas).
            if (!substepsConfigured)
            {
                wheelCollider.ConfigureVehicleSubsteps(5f, wheelSubstepsSlow, wheelSubstepsFast);
                substepsConfigured = true;
            }

            wheelCollider.wheelDampingRate = Mathf.Max(wheelCollider.wheelDampingRate, minimumWheelDampingRate);

            // Punto donde empujan la suspensión y el neumático, medido desde la base de la rueda en reposo.
            Vector3 up = wheelCollider.transform.up;
            Vector3 restCenter = wheelCollider.transform.TransformPoint(wheelCollider.center)
                - up * (wheelCollider.suspensionDistance * (1f - wheelCollider.suspensionSpring.targetPosition));
            Vector3 restBase = restCenter - up * wheelCollider.radius;
            float centerOfMassHeight = Vector3.Dot(centerOfMass - restBase, up);
            wheelCollider.forceAppPointDistance = Mathf.Max(0f, centerOfMassHeight * wheelForcesAtCenterOfMass);
        }
    }

    // Un F1 lleva el peso muy pegado al suelo: bajar el centro de masas hace que se incline mucho menos al girar.
    private void ApplyCenterOfMass()
    {
        if (vehicleBody == null)
        {
            return;
        }

        vehicleBody.ResetCenterOfMass();
        vehicleBody.centerOfMass += centerOfMassOffset;
    }

    private void OnEnable()
    {
        EnableActionIfNeeded(moveAction);
        EnableActionIfNeeded(brakeAction);
        EnableActionIfNeeded(handbrakeAction);
    }

    private void OnDisable()
    {
        foreach (InputAction action in actionsEnabledByThisController)
        {
            action.Disable();
        }

        actionsEnabledByThisController.Clear();
        StopRumble();
    }

    private void OnDestroy()
    {
        StopRumble();
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            StopRumble();
        }
    }

    private void Update()
    {
        if (externalInputMode)
        {
            StopRumble();
            return;
        }

        Vector2 moveInput = ReadVector2Action(moveAction);
        steeringInput = Mathf.Clamp(moveInput.x, -1f, 1f);
        throttleInput = Mathf.Clamp01(moveInput.y);
        reverseInput = Mathf.Clamp01(-moveInput.y);
        brakeInput = Mathf.Clamp01(ReadAction(brakeAction));
        handbrakeInput = Mathf.Clamp01(ReadAction(handbrakeAction));

        // El mando se suma al teclado: manda el que más pida. Solo el coche del jugador (el que tiene acciones asignadas).
        Gamepad pad = gamepadEnabled && moveAction != null ? Gamepad.current : null;
        if (pad != null)
        {
            ReadGamepad(pad);
        }

        UpdateRumble(pad);
    }

    private void ReadGamepad(Gamepad pad)
    {
        float stick = pad.leftStick.ReadValue().x;
        float magnitude = Mathf.InverseLerp(gamepadSteerDeadzone, 1f, Mathf.Abs(stick));
        float steering = Mathf.Sign(stick) * Mathf.Pow(magnitude, gamepadSteerCurve);
        if (Mathf.Abs(steering) > Mathf.Abs(steeringInput))
        {
            steeringInput = Mathf.Clamp(steering, -1f, 1f);
        }

        throttleInput = Mathf.Max(throttleInput, ReadTrigger(pad.rightTrigger.ReadValue()));
        // LT hace lo mismo que la S: frena yendo hacia delante y da marcha atrás casi parado.
        reverseInput = Mathf.Max(reverseInput, ReadTrigger(pad.leftTrigger.ReadValue()));
        if (pad.buttonSouth.isPressed)
        {
            handbrakeInput = 1f;
        }
    }

    private float ReadTrigger(float value)
    {
        return Mathf.InverseLerp(gamepadTriggerDeadzone, 1f, value);
    }

    // Vibración: motor grave para golpes y grava/hierba, motor agudo para derrapes y ruedas que patinan o se bloquean.
    // Solo lee el estado del coche; no cambia nada de la física.
    private void UpdateRumble(Gamepad pad)
    {
        if (pad != rumblePad)
        {
            StopRumble();
            rumblePad = pad;
        }

        impactRumble = Mathf.MoveTowards(impactRumble, 0f, Time.unscaledDeltaTime * 3f);
        if (pad == null || !gamepadVibration || Time.timeScale <= 0f || !Application.isFocused || vehicleBody == null)
        {
            StopRumble();
            return;
        }

        float speedKph = CurrentSpeedKph;
        float moving = Mathf.InverseLerp(8f, 30f, speedKph);
        float slide = Mathf.InverseLerp(10f, 35f, Mathf.Abs(GetSlipAngle())) * moving;
        float spin = 0f;
        float locked = 0f;
        if (wheels != null)
        {
            foreach (WheelSetup wheel in wheels)
            {
                WheelCollider wheelCollider = wheel != null && wheel.Tire != null ? wheel.Tire.Collider : null;
                if (wheelCollider == null || !wheelCollider.GetGroundHit(out WheelHit hit))
                {
                    continue;
                }

                spin = Mathf.Max(spin, Mathf.InverseLerp(0.4f, 1f, hit.forwardSlip));
                locked = Mathf.Max(locked, Mathf.InverseLerp(0.4f, 1f, -hit.forwardSlip) * moving);
            }
        }

        // Valores suaves: la grava y los derrapes solo cosquillean; los golpes se notan más.
        float low = Mathf.Max(impactRumble * 0.8f, Mathf.Clamp01(SurfaceRoughness * 0.6f), locked * 0.3f);
        float high = Mathf.Max(slide * 0.4f, spin * 0.3f, locked * 0.35f);
        if (pitStopHeld || raceStartHeld)
        {
            low = 0f;
            high = 0f;
        }

        SetRumble(pad, low * gamepadVibrationStrength, high * gamepadVibrationStrength);
    }

    private void SetRumble(Gamepad pad, float low, float high)
    {
        low = Mathf.Clamp01(low);
        high = Mathf.Clamp01(high);
        // Solo se manda al mando cuando cambia de verdad, para no saturarlo de mensajes.
        if (Mathf.Abs(low - rumbleLow) < 0.02f && Mathf.Abs(high - rumbleHigh) < 0.02f)
        {
            return;
        }

        rumbleLow = low;
        rumbleHigh = high;
        pad.SetMotorSpeeds(low, high);
    }

    private void StopRumble()
    {
        if (rumblePad != null && (rumbleLow > 0f || rumbleHigh > 0f))
        {
            rumblePad.SetMotorSpeeds(0f, 0f);
        }

        rumbleLow = 0f;
        rumbleHigh = 0f;
    }

    // Golpes: un cambio de velocidad mucho más brusco que la frenada más fuerte es un choque.
    private void TrackImpactForRumble()
    {
        if (vehicleBody == null || externalInputMode)
        {
            return;
        }

        Vector3 velocity = vehicleBody.linearVelocity;
        Vector3 change = Vector3.ProjectOnPlane(velocity - lastVelocityForRumble, Vector3.up);
        lastVelocityForRumble = velocity;
        float acceleration = change.magnitude / Time.fixedDeltaTime;
        impactRumble = Mathf.Max(impactRumble, Mathf.InverseLerp(60f, 250f, acceleration));
    }

    private void FixedUpdate()
    {
        TrackImpactForRumble();

        if (pitStopHeld || raceStartHeld)
        {
            steeringInput = 0f;
            throttleInput = 0f;
            reverseInput = 0f;
            brakeInput = 1f;
            handbrakeInput = 1f;
        }

        Vector3 vehicleForward = WorldForward;
        float forwardSpeedKph = vehicleBody == null
            ? 0f
            : Vector3.Dot(vehicleBody.linearVelocity, vehicleForward) * 3.6f;

        // Yendo hacia delante, la marcha atrás actúa como freno (como en un juego de F1).
        float reverseDrive = reverseInput;
        // La frenada asistida (Opciones) solo suma freno; a 0 no cambia nada.
        float totalBrake = Mathf.Max(brakeInput, BrakeAssistInput);
        if (reverseKeyBrakesWhenMoving && reverseInput > 0f && forwardSpeedKph > reverseEngageSpeedKph)
        {
            totalBrake = Mathf.Max(totalBrake, reverseInput);
            reverseDrive = 0f;
        }

        float motorTorque = (throttleInput - reverseDrive * reverseTorqueMultiplier) * maximumMotorTorque;
        float engineDemand = Mathf.Max(throttleInput, reverseDrive);
        fuelRemainingLiters = Mathf.Max(
            0f,
            fuelRemainingLiters - engineDemand * fuelConsumptionPerSecond * Time.fixedDeltaTime);

        if ((forwardSpeedKph >= maximumSpeedKph && motorTorque > 0f)
            || (forwardSpeedKph <= -maximumSpeedKph && motorTorque < 0f)
            || totalBrake > 0f
            || fuelRemainingLiters <= 0f)
        {
            motorTorque = 0f;
        }

        float speedFactor = vehicleBody == null
            ? 0f
            : Mathf.Clamp01(Mathf.Abs(forwardSpeedKph) / maximumSpeedKph);

        // Volante del jugador: con teclado las teclas son todo o nada; el volante va hacia ellas rápido pero sin saltos.
        // La IA ya manda un volante suave, se usa tal cual.
        if (externalInputMode)
        {
            smoothedSteering = steeringInput;
            steeringVelocity = 0f;
        }
        else
        {
            bool turningFurther = Mathf.Abs(steeringInput) > Mathf.Abs(smoothedSteering)
                && (Mathf.Abs(smoothedSteering) < 0.01f || Mathf.Sign(steeringInput) == Mathf.Sign(smoothedSteering));
            float steerRate = turningFurther ? steerSpeed * Mathf.Lerp(1f, 0.7f, speedFactor) : steerReturnSpeed;
            if (steerSmoothing > 0f)
            {
                // Progresivo: arranca suave, acelera y frena al llegar (como girar un volante de verdad).
                // A más velocidad, algo más suave todavía. Nunca más rápido que steerRate.
                float smoothTime = steerSmoothing * (turningFurther ? Mathf.Lerp(1f, 1.4f, speedFactor) : 0.7f);
                smoothedSteering = Mathf.SmoothDamp(smoothedSteering, steeringInput, ref steeringVelocity,
                    smoothTime, steerRate, Time.fixedDeltaTime);
            }
            else
            {
                smoothedSteering = Mathf.MoveTowards(smoothedSteering, steeringInput, steerRate * Time.fixedDeltaTime);
            }
        }

        float steerAngle = smoothedSteering
            * maximumSteerAngle
            * Mathf.Lerp(1f, highSpeedSteeringFactor, speedFactor);
        steerAngle = LimitSteerToGrip(steerAngle, forwardSpeedKph);

        if (wheels == null)
        {
            return;
        }

        float rearGrip = UpdateDrift(out float handbrakeTorque);

        foreach (WheelSetup wheel in wheels)
        {
            WheelCollider wheelCollider = wheel != null && wheel.Tire != null ? wheel.Tire.Collider : null;
            if (wheelCollider == null)
            {
                continue;
            }

            // Las ruedas que no giran son las traseras: son las que pierden agarre al derrapar.
            wheel.Tire.SetSidewaysGripModifier(wheel.Steers ? frontLateralGrip : rearGrip * rearLateralGrip);
            wheelCollider.steerAngle = wheel.Steers ? steerAngle : 0f;
            float wheelTorque = wheel.IsDriven ? motorTorque : 0f;

            // Control de tracción: si la rueda patina, se le quita motor en proporción (sin cortes bruscos).
            if (tractionControlSlip > 0f && wheelTorque > 0f && wheelCollider.GetGroundHit(out WheelHit driveHit))
            {
                float spin = Mathf.InverseLerp(tractionControlSlip, tractionControlSlip * 2.5f, driveHit.forwardSlip);
                wheelTorque *= Mathf.Lerp(1f, 0.25f, spin);
            }

            wheelCollider.motorTorque = wheelTorque;

            // Con reparto de frenada: las 4 ruedas frenan; las que giran se llevan Front Brake Bias.
            float wheelBrakeShare = useBrakeBias
                ? 2f * (wheel.Steers ? frontBrakeBias : 1f - frontBrakeBias)
                : wheel.BrakeMultiplier;
            float appliedBrake = totalBrake * maximumBrakeTorque * wheelBrakeShare;
            if (wheel.UsesHandbrake)
            {
                appliedBrake = Mathf.Max(appliedBrake, handbrakeTorque * (useBrakeBias ? 1f : wheel.BrakeMultiplier));
            }

            // ABS: la rueda gira mucho más despacio de lo que avanza el coche (a punto de bloquearse): menos freno en esa rueda.
            // Se suelta poco a poco según se acerca a bloquearse; abrir y cerrar de golpe hacía vibrar el coche.
            if (antiLockBrakes && appliedBrake > 0f && wheelCollider.GetGroundHit(out WheelHit brakeHit))
            {
                float locking = Mathf.InverseLerp(0.15f, 0.4f, -brakeHit.forwardSlip);
                appliedBrake *= Mathf.Lerp(1f, 0.3f, locking);
            }

            wheelCollider.brakeTorque = appliedBrake;
        }

        ApplyBrakeAssist(totalBrake, forwardSpeedKph);
        ApplyLaunchBoost(motorTorque > 0f ? throttleInput : 0f, forwardSpeedKph);
        ApplyStabilityAssist(forwardSpeedKph, steerAngle);
        ApplySpinRecovery();
        ApplyAerodynamicsAndAntiRoll();
        ApplySurfaceEffects();
    }

    // Freno de mano progresivo que a velocidad hace derrapar, y coletazo al acelerar de golpe.
    // Devuelve el agarre lateral que les queda a las ruedas traseras (1 = normal).
    private float UpdateDrift(out float handbrakeTorque)
    {
        float deltaTime = Time.fixedDeltaTime;
        float speedKph = vehicleBody != null
            ? Vector3.ProjectOnPlane(vehicleBody.linearVelocity, transform.up).magnitude * 3.6f
            : 0f;
        bool grounded = AnyWheelGrounded();

        // Freno de mano: se aprieta poco a poco. Despacio frena entero; deprisa frena poco y suelta la trasera.
        smoothedHandbrake = Mathf.MoveTowards(smoothedHandbrake, handbrakeInput, deltaTime / handbrakeRampSeconds);
        float driftFactor = Mathf.InverseLerp(driftMinSpeedKph, Mathf.Max(driftMinSpeedKph + 1f, driftFullSpeedKph), speedKph);
        handbrakeTorque = smoothedHandbrake * maximumHandbrakeTorque * Mathf.Lerp(1f, handbrakeBrakeAtSpeed, driftFactor);
        float drift = smoothedHandbrake * driftFactor;
        currentDrift = drift;
        float rearGrip = Mathf.Lerp(1f, handbrakeRearGrip, drift);

        if (vehicleBody != null && grounded && drift > 0f)
        {
            vehicleBody.AddTorque(transform.up * (smoothedSteering * drift * driftYawAssist), ForceMode.Acceleration);
        }

        // Acelerón: pisar el acelerador de golpe hace que la trasera se vaya un poco, como un F1 al salir de una curva.
        // Solo para el jugador; la IA conduce sin coletazos.
        if (powerSlide && !externalInputMode && !pitStopHeld)
        {
            float throttleRate = (throttleInput - previousThrottle) / deltaTime;
            // Solo al pisar a fondo de verdad saliendo de una curva (gas suelto un rato y volante girado), hacia ese lado.
            // En recta un coletazo al azar parecía un fallo, y con teclado cada toque de gas en la curva lo disparaba.
            bool kick = throttleRate > 3f && previousThrottle < 0.5f && throttleInput > 0.8f
                && throttleReleasedSeconds >= 0.3f && Mathf.Abs(smoothedSteering) > 0.2f && powerSlideCooldown <= 0f;
            if (kick && grounded && speedKph >= powerSlideMinSpeedKph && speedKph <= powerSlideMaxSpeedKph)
            {
                powerSlideTimer = powerSlideSeconds;
                powerSlideDirection = Mathf.Sign(smoothedSteering);
                powerSlideCooldown = 2f;
            }
        }

        throttleReleasedSeconds = throttleInput < 0.5f ? throttleReleasedSeconds + deltaTime : 0f;
        powerSlideCooldown = Mathf.Max(0f, powerSlideCooldown - deltaTime);
        previousThrottle = throttleInput;

        if (powerSlideTimer > 0f)
        {
            powerSlideTimer = Mathf.Max(0f, powerSlideTimer - deltaTime);
            // Un coletazo pequeño: si la trasera ya se ha ido más de la cuenta, deja de empujarla.
            float overSlip = Mathf.InverseLerp(allowedSlipAngle + 3f, allowedSlipAngle - 5f, Mathf.Abs(GetSlipAngle()));
            float slide = (powerSlideTimer / powerSlideSeconds) * throttleInput * overSlip;
            rearGrip = Mathf.Min(rearGrip, Mathf.Lerp(1f, powerSlideRearGrip, slide));
            if (vehicleBody != null && grounded)
            {
                vehicleBody.AddTorque(transform.up * (powerSlideDirection * slide * powerSlideYaw), ForceMode.Acceleration);
            }
        }

        return rearGrip;
    }

    // Volante inteligente: mira hacia dónde se mueve de verdad el eje delantero y no deja que las ruedas apunten más de
    // optimalFrontSlipAngle grados hacia dentro de esa dirección. Solo recorta el giro (nunca gira al revés de lo que se pide).
    private float LimitSteerToGrip(float steerAngle, float forwardSpeedKph)
    {
        if (optimalFrontSlipAngle <= 0f || vehicleBody == null || Mathf.Abs(steerAngle) < 0.01f || !AnyWheelGrounded())
        {
            return steerAngle;
        }

        float blend = Mathf.InverseLerp(10f, 25f, forwardSpeedKph);
        if (blend <= 0f)
        {
            return steerAngle;
        }

        Vector3 forward = WorldForward;
        Vector3 right = Vector3.Cross(transform.up, forward);
        Vector3 velocity = vehicleBody.GetPointVelocity(GetFrontAxlePosition());
        float travelAngle = Mathf.Atan2(Vector3.Dot(velocity, right), Mathf.Max(0.1f, Vector3.Dot(velocity, forward))) * Mathf.Rad2Deg;
        float limited = steerAngle > 0f
            ? Mathf.Min(steerAngle, Mathf.Max(travelAngle + optimalFrontSlipAngle, 0f))
            : Mathf.Max(steerAngle, Mathf.Min(travelAngle - optimalFrontSlipAngle, 0f));
        return Mathf.Lerp(steerAngle, limited, blend);
    }

    private Vector3 GetFrontAxlePosition()
    {
        Vector3 sum = Vector3.zero;
        int count = 0;
        foreach (WheelSetup wheel in wheels)
        {
            WheelCollider wheelCollider = wheel != null && wheel.Tire != null ? wheel.Tire.Collider : null;
            if (wheelCollider != null && wheel.Steers)
            {
                sum += wheelCollider.transform.position;
                count++;
            }
        }

        return count > 0 ? sum / count : vehicleBody.worldCenterOfMass;
    }

    // Control de estabilidad: compara cuánto está girando el coche con cuánto debería girar con ese volante
    // (giro = velocidad / distancia entre ejes × tan(ángulo de las ruedas)) y aplica un par que corrige la diferencia.
    private void ApplyStabilityAssist(float forwardSpeedKph, float steerAngleDegrees)
    {
        if (stabilityAssist <= 0f || vehicleBody == null || !AnyWheelGrounded() || Mathf.Abs(forwardSpeedKph) < 5f)
        {
            return;
        }

        float wheelbase = GetWheelbase();
        float speed = forwardSpeedKph / 3.6f;
        float expectedYawRate = speed / wheelbase * Mathf.Tan(steerAngleDegrees * Mathf.Deg2Rad);
        float actualYawRate = Vector3.Dot(vehicleBody.angularVelocity, transform.up);
        float error = actualYawRate - expectedYawRate;
        vehicleBody.AddTorque(-transform.up * (error * 4f * stabilityAssist), ForceMode.Acceleration);
    }

    private float cachedWheelbase = -1f;

    // Distancia entre el eje de las ruedas que giran y el de las que no, a lo largo del morro.
    private float GetWheelbase()
    {
        if (cachedWheelbase > 0f)
        {
            return cachedWheelbase;
        }

        float front = 0f, rear = 0f;
        int frontCount = 0, rearCount = 0;
        foreach (WheelSetup wheel in wheels)
        {
            WheelCollider wheelCollider = wheel != null && wheel.Tire != null ? wheel.Tire.Collider : null;
            if (wheelCollider == null)
            {
                continue;
            }

            float along = Vector3.Dot(transform.InverseTransformPoint(wheelCollider.transform.position), LocalForward);
            if (wheel.Steers)
            {
                front += along;
                frontCount++;
            }
            else
            {
                rear += along;
                rearCount++;
            }
        }

        cachedWheelbase = frontCount > 0 && rearCount > 0 ? Mathf.Max(0.5f, Mathf.Abs(front / frontCount - rear / rearCount)) : 2f;
        return cachedWheelbase;
    }

    // Los neumáticos solos no pasan de ~1 g; un F1 frena a 4–5 g gracias a los frenos de carbono y la carga aerodinámica.
    // Esta fuerza extra va contra el movimiento, es mayor a alta velocidad y nunca hace que el coche vaya hacia atrás.
    private void ApplyBrakeAssist(float brake, float forwardSpeedKph)
    {
        if (vehicleBody == null || brake <= 0f || brakeAssistDeceleration <= 0f || !AnyWheelGrounded())
        {
            return;
        }

        Vector3 horizontalVelocity = Vector3.ProjectOnPlane(vehicleBody.linearVelocity, transform.up);
        float speed = horizontalVelocity.magnitude;
        if (speed < 0.1f)
        {
            return;
        }

        float speedFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeedKph) / maximumSpeedKph);
        float deceleration = brake * brakeAssistDeceleration * Mathf.Lerp(lowSpeedBrakeAssist, 1f, speedFactor);
        float maximumThisStep = speed / Time.fixedDeltaTime;
        vehicleBody.AddForce(-horizontalVelocity.normalized * Mathf.Min(deceleration, maximumThisStep), ForceMode.Acceleration);
    }

    // Ángulo (grados) entre hacia donde apunta el morro y hacia donde se mueve el coche. Positivo = se mueve hacia su derecha.
    private float GetSlipAngle()
    {
        if (vehicleBody == null)
        {
            return 0f;
        }

        Vector3 up = GetGroundNormal();
        Vector3 velocity = Vector3.ProjectOnPlane(vehicleBody.linearVelocity, up);
        return velocity.sqrMagnitude < 1f ? 0f : Vector3.SignedAngle(Vector3.ProjectOnPlane(WorldForward, up), velocity, up);
    }

    // Anti-trompos: cuando el coche se cruza más de lo permitido, gira el morro hacia donde va y frena el giro que lo
    // cruzaría más. Dentro del ángulo permitido no hace nada, así que no se nota al conducir normal ni al derrapar.
    private void ApplySpinRecovery()
    {
        if (spinRecovery <= 0f || vehicleBody == null || !AnyWheelGrounded())
        {
            return;
        }

        Vector3 up = GetGroundNormal();
        float speed = Vector3.ProjectOnPlane(vehicleBody.linearVelocity, up).magnitude;
        float slip = GetSlipAngle();
        // Despacio, o yendo marcha atrás / ya dado la vuelta, no se fuerza nada.
        if (speed < 4f || Mathf.Abs(slip) > 120f)
        {
            return;
        }

        float allowed = Mathf.Lerp(allowedSlipAngle, allowedSlipAngle * 3f, currentDrift);
        float excess = Mathf.Abs(slip) - allowed;
        if (excess <= 0f)
        {
            return;
        }

        float side = Mathf.Sign(slip);
        float yawRate = Vector3.Dot(vehicleBody.angularVelocity, up);
        float turningAway = Mathf.Max(0f, -yawRate * side);
        float correction = side * (Mathf.Min(excess, 40f) * Mathf.Deg2Rad * 10f + turningAway * 4f);
        float fadeIn = Mathf.Clamp01((speed - 4f) / 6f) * Mathf.Clamp01(excess / 5f);
        vehicleBody.AddTorque(up * (correction * spinRecovery * fadeIn), ForceMode.Acceleration);
    }

    // Empuje extra hacia delante al acelerar: mucho al salir de una curva, nada a la velocidad máxima.
    // No pasa por los neumáticos, así que no los hace patinar. Si el coche va de lado (trompo) no empuja.
    private void ApplyLaunchBoost(float throttle, float forwardSpeedKph)
    {
        if (vehicleBody == null || throttle <= 0f || launchBoostAcceleration <= 0f || forwardSpeedKph < -1f || !AnyWheelGrounded())
        {
            return;
        }

        Vector3 groundUp = GetGroundNormal();
        Vector3 forward = Vector3.ProjectOnPlane(WorldForward, groundUp).normalized;
        Vector3 velocity = Vector3.ProjectOnPlane(vehicleBody.linearVelocity, groundUp);
        float alignment = velocity.sqrMagnitude > 1f ? Mathf.Clamp01(Vector3.Dot(velocity.normalized, forward)) : 1f;
        float speedLeft = 1f - Mathf.Clamp01(forwardSpeedKph / maximumSpeedKph);
        vehicleBody.AddForce(forward * (launchBoostAcceleration * throttle * speedLeft * alignment * alignment), ForceMode.Acceleration);
    }

    private void ApplyAerodynamicsAndAntiRoll()
    {
        if (vehicleBody == null)
        {
            return;
        }

        if (!AnyWheelGrounded())
        {
            // En el aire: más "peso" para que caiga antes (la masa sola no lo haría: todo cae igual de rápido).
            vehicleBody.AddForce(Physics.gravity * airborneExtraGravity, ForceMode.Acceleration);
            return;
        }

        // Carga aerodinámica: empuja hacia abajo según la velocidad, como los alerones.
        float speed = Vector3.ProjectOnPlane(vehicleBody.linearVelocity, transform.up).magnitude;
        vehicleBody.AddForce(-transform.up * (downforceCoefficient * speed * speed));

        // Barra estabilizadora: un par que devuelve el coche a horizontal (balanceo en curva y cabeceo al frenar).
        // El giro alrededor del eje vertical (la dirección) no se toca.
        // Se endereza respecto al suelo que pisan las ruedas, no respecto a la horizontal, para no luchar contra las rampas.
        Vector3 groundUp = GetGroundNormal();
        float tiltDegrees = Vector3.Angle(transform.up, groundUp);
        if (tiltDegrees > 60f)
        {
            // Volcado: no se intenta enderezar, solo es para las curvas.
            return;
        }

        Vector3 tiltAxis = Vector3.Cross(transform.up, groundUp);
        Vector3 tiltRate = Vector3.ProjectOnPlane(vehicleBody.angularVelocity, transform.up);
        Vector3 correction = tiltAxis.normalized * (tiltDegrees * Mathf.Deg2Rad * antiRollStiffness) - tiltRate * antiRollDamping;
        if (tiltAxis.sqrMagnitude < 0.000001f)
        {
            correction = -tiltRate * antiRollDamping;
        }

        vehicleBody.AddTorque(correction, ForceMode.Acceleration);
    }

    private Vector3 GetGroundNormal()
    {
        Vector3 sum = Vector3.zero;
        foreach (WheelSetup wheel in wheels)
        {
            WheelCollider wheelCollider = wheel != null && wheel.Tire != null ? wheel.Tire.Collider : null;
            if (wheelCollider != null && wheelCollider.GetGroundHit(out WheelHit hit))
            {
                sum += hit.normal;
            }
        }

        return sum.sqrMagnitude > 0.0001f ? sum.normalized : Vector3.up;
    }

    private bool AnyWheelGrounded()
    {
        if (wheels == null)
        {
            return false;
        }

        foreach (WheelSetup wheel in wheels)
        {
            if (wheel != null && wheel.Tire != null && wheel.Tire.Collider != null && wheel.Tire.Collider.isGrounded)
            {
                return true;
            }
        }

        return false;
    }

    private void ApplySurfaceEffects()
    {
        SurfaceRoughness = 0f;
        if (vehicleBody == null || wheels.Length == 0)
        {
            return;
        }

        Vector3 horizontalVelocity = Vector3.ProjectOnPlane(vehicleBody.linearVelocity, Vector3.up);
        float bumpSpeedFactor = Mathf.Clamp01(horizontalVelocity.magnitude * 3.6f / fullBumpSpeedKph);
        float roughnessSum = 0f;

        for (int i = 0; i < wheels.Length; i++)
        {
            WheelTireWear tire = wheels[i] != null ? wheels[i].Tire : null;
            WheelSurface surface = tire != null && tire.IsGrounded ? tire.CurrentSurface : null;
            if (surface == null)
            {
                continue;
            }

            // Cada rueda aporta su parte: con dos ruedas en la hierba se frena la mitad.
            vehicleBody.AddForce(-horizontalVelocity * (surface.RollingResistance / wheels.Length), ForceMode.Acceleration);

            if (surface.Roughness <= 0f)
            {
                continue;
            }

            float noise = Mathf.PerlinNoise(Time.time * bumpFrequency, i * 17.3f) * 2f - 1f;
            float bump = noise * bumpAcceleration * surface.Roughness * bumpSpeedFactor;
            vehicleBody.AddForceAtPosition(Vector3.up * (bump * vehicleBody.mass / wheels.Length), tire.Collider.transform.position);
            roughnessSum += surface.Roughness * bumpSpeedFactor;
        }

        SurfaceRoughness = roughnessSum / wheels.Length;
    }

    private void LateUpdate()
    {
        if (wheels == null)
        {
            return;
        }

        foreach (WheelSetup wheel in wheels)
        {
            if (wheel == null || wheel.Tire == null || wheel.Tire.Collider == null || wheel.Visual == null)
            {
                continue;
            }

            wheel.Tire.Collider.GetWorldPose(out Vector3 position, out Quaternion rotation);
            wheel.Visual.SetPositionAndRotation(position, rotation);
        }
    }

    private Vector3 LocalForward
    {
        get
        {
            // Fuera de Play se recalcula siempre, por si se giran las ruedas en el editor.
            if (!localForwardResolved || !Application.isPlaying)
            {
                resolvedLocalForward = ResolveLocalForward();
                localForwardResolved = Application.isPlaying;
            }

            return resolvedLocalForward;
        }
    }

    // Las WheelCollider no usan la rotación de su propio objeto: siempre empujan hacia el eje Z del Rigidbody
    // (girado solo por el ángulo de dirección). Ese es el delante real del coche.
    private Vector3 ResolveLocalForward()
    {
        Vector3 declared = localForwardDirection.sqrMagnitude > 0.0001f ? localForwardDirection.normalized : Vector3.forward;
        if (!detectForwardFromWheels)
        {
            return declared;
        }

        Transform body = vehicleBody != null ? vehicleBody.transform : transform;
        Vector3 sum = transform.InverseTransformDirection(body.forward);

        sum.y = 0f;
        if (sum.sqrMagnitude < 0.0001f)
        {
            return declared;
        }

        Vector3 detected = sum.normalized;
        if (Application.isPlaying && Vector3.Angle(detected, declared) > 30f)
        {
            Debug.LogWarning($"'{name}': las WheelCollider empujan hacia {detected} (eje Z del Rigidbody), no hacia Local Forward Direction {declared}. "
                + $"Se usa {detected}. Pon Local Forward Direction a {detected} para que no vuelva a avisar.", this);
        }

        return detected;
    }

    private void OnValidate()
    {
        localForwardResolved = false;
        maximumSpeedKph = Mathf.Max(1f, maximumSpeedKph);
        fuelCapacityLiters = Mathf.Max(0.1f, fuelCapacityLiters);
        fuelRemainingLiters = Mathf.Clamp(fuelRemainingLiters, 0f, fuelCapacityLiters);
    }

    public void Refuel(float liters)
    {
        fuelRemainingLiters = Mathf.Clamp(fuelRemainingLiters + Mathf.Max(0f, liters), 0f, fuelCapacityLiters);
    }

    public void ReplaceTires()
    {
        if (wheels == null)
        {
            return;
        }

        foreach (WheelSetup wheel in wheels)
        {
            if (wheel != null && wheel.Tire != null)
            {
                wheel.Tire.ResetWear();
            }
        }

        // Neumáticos nuevos del tipo elegido para esta parada (soft, hard o lluvia).
        CarTyreState tyreState = GetComponent<CarTyreState>();
        if (tyreState != null)
        {
            tyreState.FitNextCompound();
        }
    }

    public void SetPitStopHold(bool held)
    {
        pitStopHeld = held;
        if (!held)
        {
            return;
        }

        steeringInput = 0f;
        throttleInput = 0f;
        reverseInput = 0f;
        brakeInput = 1f;
        handbrakeInput = 1f;
    }

    // Mientras el semáforo de salida está encendido el coche no se mueve.
    public bool IsRaceStartHeld => raceStartHeld;

    // Parado en su box durante el pit stop.
    public bool IsPitStopHeld => pitStopHeld;

    // Alguna rueda toca el suelo.
    public bool AnyWheelOnGround => AnyWheelGrounded();

    // Ángulo que pueden girar ahora mismo las ruedas: se reduce con la velocidad (High Speed Steering Factor).
    public float CurrentMaximumSteerAngle
    {
        get
        {
            float forwardSpeedKph = vehicleBody != null ? Mathf.Abs(Vector3.Dot(vehicleBody.linearVelocity, WorldForward)) * 3.6f : 0f;
            float speedFactor = Mathf.Clamp01(forwardSpeedKph / maximumSpeedKph);
            return maximumSteerAngle * Mathf.Lerp(1f, highSpeedSteeringFactor, speedFactor);
        }
    }

    public void SetRaceStartHold(bool held)
    {
        raceStartHeld = held;
    }

    // ---------- Ayudas del menú Opciones (solo el coche del jugador) ----------
    // Freno que pide la frenada asistida (0..1). Lo pone RacingLineGuide; 0 = sin ayuda.
    public float BrakeAssistInput { get; set; }

    private bool inspectorAssistsSaved;
    private bool inspectorAbs;
    private float inspectorTractionSlip;
    private float inspectorStability;
    private bool inspectorVibration;
    private float inspectorVibrationStrength;
    private float inspectorSteerCurve;

    // abs: 0/1. traction: 0 no, 1 lo del Inspector, 2 alto. stability: 0 no, 1 bajo, 2 alto.
    // vibration: 0 no, 1 suave, 2 lo del Inspector, 3 fuerte. steering: 0 suave, 1 lo del Inspector, 2 rápida.
    public void ApplyDrivingAssists(int abs, int traction, int stability, int vibration, int steering)
    {
        if (!inspectorAssistsSaved)
        {
            inspectorAssistsSaved = true;
            inspectorAbs = antiLockBrakes;
            inspectorTractionSlip = tractionControlSlip;
            inspectorStability = stabilityAssist;
            inspectorVibration = gamepadVibration;
            inspectorVibrationStrength = gamepadVibrationStrength;
            inspectorSteerCurve = gamepadSteerCurve;
        }

        antiLockBrakes = abs == 1;
        tractionControlSlip = traction <= 0 ? 0f
            : traction == 1 ? inspectorTractionSlip
            : (inspectorTractionSlip > 0f ? inspectorTractionSlip * 0.5f : 0.15f);
        stabilityAssist = stability <= 0 ? 0f : stability == 1 ? 0.35f : 0.8f;
        gamepadVibration = vibration > 0 && inspectorVibration;
        gamepadVibrationStrength = vibration == 1 ? inspectorVibrationStrength * 0.5f
            : vibration >= 3 ? 1f
            : inspectorVibrationStrength;
        gamepadSteerCurve = steering <= 0 ? Mathf.Clamp(inspectorSteerCurve * 1.35f, 1f, 3f)
            : steering == 1 ? inspectorSteerCurve
            : Mathf.Clamp(inspectorSteerCurve * 0.75f, 1f, 3f);
        if (!gamepadVibration)
        {
            StopRumble();
        }
    }

    public void SetExternalInputMode(bool enabled)
    {
        externalInputMode = enabled;
    }

    public void SetExternalDriveInput(float steering, float throttle, float brake, float handbrake)
    {
        externalInputMode = true;
        steeringInput = Mathf.Clamp(steering, -1f, 1f);
        // Un acelerador negativo es marcha atrás.
        throttleInput = Mathf.Clamp01(throttle);
        reverseInput = Mathf.Clamp01(-throttle);
        brakeInput = Mathf.Clamp01(brake);
        handbrakeInput = Mathf.Clamp01(handbrake);
    }

    private void EnableActionIfNeeded(InputActionReference actionReference)
    {
        InputAction action = actionReference != null ? actionReference.action : null;
        if (action == null || action.enabled)
        {
            return;
        }

        action.Enable();
        actionsEnabledByThisController.Add(action);
    }

    private static float ReadAction(InputActionReference actionReference)
    {
        InputAction action = actionReference != null ? actionReference.action : null;
        return action != null && action.enabled ? action.ReadValue<float>() : 0f;
    }

    private static Vector2 ReadVector2Action(InputActionReference actionReference)
    {
        InputAction action = actionReference != null ? actionReference.action : null;
        return action != null && action.enabled ? action.ReadValue<Vector2>() : Vector2.zero;
    }
}