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
    }

    private void Update()
    {
        if (externalInputMode)
        {
            return;
        }

        Vector2 moveInput = ReadVector2Action(moveAction);
        steeringInput = Mathf.Clamp(moveInput.x, -1f, 1f);
        throttleInput = Mathf.Clamp01(moveInput.y);
        reverseInput = Mathf.Clamp01(-moveInput.y);
        brakeInput = Mathf.Clamp01(ReadAction(brakeAction));
        handbrakeInput = Mathf.Clamp01(ReadAction(handbrakeAction));
    }

    private void FixedUpdate()
    {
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
        float totalBrake = brakeInput;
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
        float steerAngle = steeringInput
            * maximumSteerAngle
            * Mathf.Lerp(1f, highSpeedSteeringFactor, speedFactor);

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
            wheel.Tire.SetSidewaysGripModifier(wheel.Steers ? 1f : rearGrip);
            wheelCollider.steerAngle = wheel.Steers ? steerAngle : 0f;
            wheelCollider.motorTorque = wheel.IsDriven ? motorTorque : 0f;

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
            if (antiLockBrakes && appliedBrake > 0f && wheelCollider.GetGroundHit(out WheelHit brakeHit) && brakeHit.forwardSlip < -0.25f)
            {
                appliedBrake *= 0.3f;
            }

            wheelCollider.brakeTorque = appliedBrake;
        }

        ApplyBrakeAssist(totalBrake, forwardSpeedKph);
        ApplyStabilityAssist(forwardSpeedKph, steerAngle);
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
        float rearGrip = Mathf.Lerp(1f, handbrakeRearGrip, drift);

        if (vehicleBody != null && grounded && drift > 0f)
        {
            vehicleBody.AddTorque(transform.up * (steeringInput * drift * driftYawAssist), ForceMode.Acceleration);
        }

        // Acelerón: pisar el acelerador de golpe hace que la trasera se vaya un poco, como un F1 al salir de una curva.
        // Solo para el jugador; la IA conduce sin coletazos.
        if (powerSlide && !externalInputMode && !pitStopHeld)
        {
            float throttleRate = (throttleInput - previousThrottle) / deltaTime;
            bool kick = throttleRate > 3f && previousThrottle < 0.5f && throttleInput > 0.8f;
            if (kick && grounded && speedKph >= powerSlideMinSpeedKph && speedKph <= powerSlideMaxSpeedKph)
            {
                powerSlideTimer = powerSlideSeconds;
                powerSlideDirection = Mathf.Abs(steeringInput) > 0.1f
                    ? Mathf.Sign(steeringInput)
                    : (Random.value < 0.5f ? -1f : 1f);
            }
        }

        previousThrottle = throttleInput;

        if (powerSlideTimer > 0f)
        {
            powerSlideTimer = Mathf.Max(0f, powerSlideTimer - deltaTime);
            float slide = (powerSlideTimer / powerSlideSeconds) * throttleInput;
            rearGrip = Mathf.Min(rearGrip, Mathf.Lerp(1f, powerSlideRearGrip, slide));
            if (vehicleBody != null && grounded)
            {
                vehicleBody.AddTorque(transform.up * (powerSlideDirection * slide * powerSlideYaw), ForceMode.Acceleration);
            }
        }

        return rearGrip;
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

    private void ApplyAerodynamicsAndAntiRoll()
    {
        if (vehicleBody == null || !AnyWheelGrounded())
        {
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