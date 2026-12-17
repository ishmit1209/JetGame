using System;
using JetCombat.Damage;
using JetCombat.Diagnostics;
using UnityEngine;

namespace JetCombat.Flight
{
    /// <summary>
    /// Force-based hands-on flight controller shared by player and AI aircraft.
    /// Aircraft forward is +Z and up is +Y.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class FlightController : MonoBehaviour
    {
        [SerializeField] private JetData jetData;
        [SerializeField] private bool startWithGearDeployed = true;

        private Rigidbody rb;
        private LandingGearController gearController;
        private DragChuteController dragChuteController;
        private DamageReceiver damageReceiver;
        private FlightControlInput currentInput;
        private Vector3 previousVelocity;
        private float prevFixedSpeed;
        private float throttle;
        private bool gearDeployed;

        public JetData Data => jetData;
        public float Speed { get; private set; }
        public float SpeedOfSound { get; private set; } = 340.3f;
        public float MachNumber { get; private set; }
        public float Altitude { get; private set; }
        public float Throttle => throttle;
        public bool AfterburnerActive { get; private set; }
        public float Fuel { get; private set; }
        public void RefuelToFull() { Fuel = MaxFuel; }
        public float MaxFuel => jetData != null ? jetData.maxFuel : 1f;
        public float FuelNormalized => MaxFuel > 0f ? Mathf.Clamp01(Fuel / MaxFuel) : 0f;
        public float GForce { get; private set; }
        public float AngleOfAttack { get; private set; }
        public bool IsStalling { get; private set; }
        public bool GearDeployed => gearDeployed;
        public bool AirbrakeActive => currentInput.Airbrake;
        public float AirbrakeAmount { get; private set; }
        public float BrakeDipRatio { get; private set; }
        public bool DragChuteDeployed => dragChuteController != null && dragChuteController.IsAnyDeployed;
        public ChuteStage DragChuteStage => dragChuteController != null ? dragChuteController.CurrentStage : ChuteStage.None;
        public bool IsGrounded { get; private set; }
        public float PitchTrim { get; private set; }
        public FlapSetting CurrentFlapSetting { get; private set; }
        public float CurrentFlapAgilityPercent => jetData != null ? jetData.GetFlapProfile(CurrentFlapSetting).controlAuthority * 100f : 100f;
        public bool PostStallActive { get; private set; }
        public float PitchRateDeg { get; private set; }
        public float TurnRateDeg { get; private set; }
        public float LastThrustN { get; private set; }
        public float LastDragN { get; private set; }
        public float ExtraHighAoaAuthority { get; private set; }

        private bool isAiJet;
        private float smoothedExtraAuthority;

        public float ElevatorDeflection { get; private set; }
        public float AileronDeflection { get; private set; }
        public float RudderDeflection { get; private set; }
        public float FlapDeflection => (int)CurrentFlapSetting / (float)FlapSetting.Landing;

        public event Action<bool> OnGearChanged;
        public event Action<string> OnFlapChangeRefused;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            gearController = GetComponent<LandingGearController>();
            dragChuteController = GetComponent<DragChuteController>();
            damageReceiver = GetComponent<DamageReceiver>();
            isAiJet = GetComponent<JetCombat.Weapons.AiJetPilot>() != null;
            gearDeployed = startWithGearDeployed;
            Fuel = jetData != null ? jetData.maxFuel : 3500f;
            ApplyRigidbodySettings();
        }

        private void OnValidate()
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            if (rb != null && jetData != null) ApplyRigidbodySettings();
        }

        private void ApplyRigidbodySettings()
        {
            if (jetData == null) return;

            rb.mass = jetData.mass;
            rb.centerOfMass = jetData.centerOfMass;
            if (jetData.inertiaTensor.x > 1f && jetData.inertiaTensor.y > 1f && jetData.inertiaTensor.z > 1f)
            {
                rb.inertiaTensor = jetData.inertiaTensor;
                rb.inertiaTensorRotation = Quaternion.identity;
            }
            rb.linearDamping = jetData.linearDamping;
            rb.angularDamping = jetData.angularDamping;
            rb.useGravity = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }

        public void SetControlInput(in FlightControlInput input)
        {
            currentInput = input;
        }

        public void RestoreThrottle(float savedThrottle)
        {
            throttle = Mathf.Clamp01(savedThrottle);
        }

        public void ResetFlightState()
        {
            if (rb != null)
            {
                if (rb.isKinematic) rb.isKinematic = false;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            throttle = 0f;
            AfterburnerActive = false;
            CurrentFlapSetting = FlapSetting.Up;
            gearDeployed = startWithGearDeployed;
            AirbrakeAmount = 0f;
            PitchTrim = 0f;
            previousVelocity = Vector3.zero;
            prevFixedSpeed = 0f;
            currentInput = default;
            smoothedExtraAuthority = 0f;
            ExtraHighAoaAuthority = 0f;
            LastThrustN = 0f;
            LastDragN = 0f;
            Speed = 0f;
            MachNumber = 0f;
            Fuel = jetData != null ? jetData.maxFuel : 3500f;
            OnGearChanged?.Invoke(gearDeployed);
        }

        public void ToggleGear()
        {
            SetGear(!gearDeployed);
        }

        public void SetGear(bool deployed)
        {
            if (gearDeployed == deployed) return;
            gearDeployed = deployed;
            OnGearChanged?.Invoke(gearDeployed);
        }

        public void ToggleDragChute()
        {
            if (dragChuteController != null)
            {
                dragChuteController.ToggleChute();
            }
        }

        private void FixedUpdate()
        {
            if (jetData == null) return;
            long tFlight = FrameSpikeLogger.Begin();

            float dt = Time.fixedDeltaTime;
            Vector3 velocity = rb.linearVelocity;
            Speed = velocity.magnitude;
            bool skipSpeedDrop = rb.isKinematic || prevFixedSpeed <= 0.1f || (damageReceiver != null && damageReceiver.IsDestroyed);
            if (!skipSpeedDrop && prevFixedSpeed - Speed > 40f)
            {
                Debug.LogWarning($"[SpeedDrop] {prevFixedSpeed:0.0} -> {Speed:0.0} m/s\n{Environment.StackTrace}");
            }
            prevFixedSpeed = skipSpeedDrop ? Speed : Speed;
            Altitude = transform.position.y;

            long tAb = FrameSpikeLogger.Begin();
            UpdateThrottleAndFuel(dt);
            FrameSpikeLogger.End(SpikeSystemId.Afterburner, tAb);

            UpdateTrim(dt);

            long tFlaps = FrameSpikeLogger.Begin();
            FlapProfile activeFlapProfile = UpdateFlaps();
            FrameSpikeLogger.End(SpikeSystemId.Flaps, tFlaps);

            UpdateTelemetry(velocity, dt);

            Vector3 localVelocity = transform.InverseTransformDirection(velocity);
            float forwardSpeed = localVelocity.z;
            float densityRatio = Mathf.Exp(-Mathf.Max(0f, Altitude) / 8500f);

            UpdateGroundedState();
            UpdateAirbrakeAndChute(dt);

            ApplyThrust(densityRatio);
            ApplyAerodynamics(velocity, localVelocity, forwardSpeed, densityRatio, activeFlapProfile);
            ApplyControlTorques(forwardSpeed, activeFlapProfile);
            ApplyLightStabilityAssist();
            ApplyGroundHandling(velocity, localVelocity, forwardSpeed, dt);

            FrameSpikeLogger.End(SpikeSystemId.Flight, tFlight);
        }

        private void UpdateThrottleAndFuel(float dt)
        {
            if (currentInput.HasAbsoluteThrottle)
            {
                throttle = Mathf.Clamp01(currentInput.AbsoluteThrottle);
            }
            else
            {
                throttle = Mathf.Clamp01(throttle + currentInput.ThrottleDelta * jetData.throttleResponseRate * dt);
            }
            bool hasFuel = Fuel > 0f;
            bool engineAlive = damageReceiver == null || damageReceiver.GetCondition(JetPartType.Engine) > 0f;
            bool abRequested = currentInput.Afterburner ||
                               (throttle >= jetData.afterburnerThreshold && currentInput.ThrottleDelta > 0.05f);
            if (currentInput.Afterburner && hasFuel && engineAlive)
            {
                throttle = Mathf.MoveTowards(throttle, 1f, jetData.throttleResponseRate * dt);
            }
            AfterburnerActive = hasFuel && engineAlive && abRequested;

            if (hasFuel)
            {
                float burnRate = AfterburnerActive
                    ? jetData.afterburnerFuelRate
                    : throttle * jetData.dryFuelRate;
                Fuel = Mathf.Max(0f, Fuel - burnRate * dt);
            }
            else
            {
                throttle = 0f;
            }
        }

        private void UpdateTrim(float dt)
        {
            if (Mathf.Abs(currentInput.TrimDelta) > 0.01f)
            {
                PitchTrim = Mathf.Clamp(
                    PitchTrim + currentInput.TrimDelta * jetData.trimStepRate * dt,
                    -jetData.maxPitchTrim,
                    jetData.maxPitchTrim);
            }
        }

        private FlapProfile UpdateFlaps()
        {
            FlapSetting requested = currentInput.Flaps;
            if (requested != CurrentFlapSetting)
            {
                if (requested < CurrentFlapSetting)
                {
                    // Retracting flaps is always allowed at any speed.
                    CurrentFlapSetting = requested;
                }
                else
                {
                    FlapProfile requestedProfile = jetData.GetFlapProfile(requested);
                    if (Speed <= requestedProfile.maxSpeed)
                    {
                        CurrentFlapSetting = requested;
                    }
                    else
                    {
                        // Refuse extension above maxSpeed and revert input request so next press isn't swallowed.
                        currentInput.Flaps = CurrentFlapSetting;
                        OnFlapChangeRefused?.Invoke($"FLAPS REFUSED: {requested.ToString().ToUpperInvariant()} MAX {requestedProfile.maxSpeed:0} m/s");
                    }
                }
            }

            return jetData.GetFlapProfile(CurrentFlapSetting);
        }

        private void UpdateTelemetry(Vector3 velocity, float dt)
        {
            Vector3 localVel = transform.InverseTransformDirection(velocity);
            float forwardRef = Mathf.Max(Mathf.Abs(localVel.z), 1f);
            AngleOfAttack = Speed > 1f
                ? Mathf.Atan2(-localVel.y, forwardRef) * Mathf.Rad2Deg
                : 0f;

            Vector3 localAngVel = transform.InverseTransformDirection(rb.angularVelocity);
            PitchRateDeg = Mathf.Abs(localAngVel.x * Mathf.Rad2Deg);
            Vector3 horizVel = new Vector3(velocity.x, 0f, velocity.z);
            TurnRateDeg = horizVel.sqrMagnitude > 25f
                ? Mathf.Abs(rb.angularVelocity.y * Mathf.Rad2Deg)
                : 0f;

            Vector3 acceleration = dt > 0f ? (velocity - previousVelocity) / dt : Vector3.zero;
            previousVelocity = velocity;

            Vector3 feltAccel = acceleration - Physics.gravity;
            GForce = Vector3.Dot(feltAccel, transform.up) / 9.81f;

            float tempKelvin = Mathf.Max(216.65f, 288.15f - 0.0065f * Mathf.Max(0f, Altitude));
            SpeedOfSound = 20.05f * Mathf.Sqrt(tempKelvin);
            MachNumber = SpeedOfSound > 0.1f ? Speed / SpeedOfSound : 0f;
        }

        private void ApplyThrust(float densityRatio)
        {
            if (Fuel <= 0f) return;
            if (damageReceiver != null && damageReceiver.IsDestroyed) return;

            float engineMult = 1f;
            if (damageReceiver != null)
            {
                engineMult = damageReceiver.GetCondition(JetPartType.Engine);
                if (engineMult <= 0f) return;
            }

            float thrustLapse = Mathf.Pow(densityRatio, jetData.altitudeThrustLapseExponent);
            float thrust = AfterburnerActive
                ? jetData.afterburnerThrust
                : throttle * jetData.maxThrust;

            float appliedThrust = thrust * thrustLapse * engineMult;
            LastThrustN = appliedThrust;
            rb.AddForce(transform.forward * appliedThrust, ForceMode.Force);
        }

        private void ApplyAerodynamics(Vector3 velocity, Vector3 localVelocity, float forwardSpeed, float densityRatio, in FlapProfile flapProfile)
        {
            if (Speed < 0.5f)
            {
                IsStalling = false;
                PostStallActive = false;
                return;
            }

            float dynamicPressure = 0.5f * (jetData.airDensity * densityRatio) * Speed * Speed;
            float effectiveAoA = AngleOfAttack + jetData.zeroLiftAoA + flapProfile.liftAoABonus;
            float absAoA = Mathf.Abs(AngleOfAttack);

            bool canPostStall = EvaluatePostStallConditions(absAoA);
            PostStallActive = canPostStall && absAoA > jetData.stallAoA;
            IsStalling = Speed > 15f && absAoA > jetData.stallAoA;

            float aoARad = Mathf.Clamp(effectiveAoA, -45f, 45f) * Mathf.Deg2Rad;
            float liftCoeff = jetData.liftCoefficient * Mathf.Sin(aoARad) * Mathf.Cos(aoARad);

            if (IsStalling)
            {
                float stallBlend = Mathf.InverseLerp(jetData.stallAoA, jetData.stallAoA + 15f, absAoA);
                liftCoeff *= Mathf.Lerp(1f, jetData.stallLiftFactor, stallBlend);
            }

            float forwardFactor = Mathf.Clamp01(forwardSpeed / Mathf.Max(Speed, 0.1f));
            float wingLCond = damageReceiver != null ? damageReceiver.GetCondition(JetPartType.WingLeft) : 1f;
            float wingRCond = damageReceiver != null ? damageReceiver.GetCondition(JetPartType.WingRight) : 1f;
            float wingLiftScale = (wingLCond + wingRCond) * 0.5f;

            float liftMagnitude = dynamicPressure * jetData.wingArea * liftCoeff * Mathf.Max(0.1f, flapProfile.liftGain) * forwardFactor * wingLiftScale;
            rb.AddForce(transform.up * liftMagnitude, ForceMode.Force);

            float wingAsym = wingRCond - wingLCond;
            if (Mathf.Abs(wingAsym) > 0.01f && liftMagnitude > 1f)
            {
                // Roll proportionally toward the more-damaged wing (+Z rolls left, -Z rolls right).
                rb.AddRelativeTorque(Vector3.forward * (wingAsym * liftMagnitude * 1.6f), ForceMode.Force);
            }

            // Drag: parasitic + induced + transonic wave drag (peaks Mach 0.85-1.10, then drops)
            float machDiff = (MachNumber - 0.98f) / 0.11f;
            float transonicPeak = jetData.transonicDragFactor * Mathf.Exp(-machDiff * machDiff);
            float supersonicWave = 0.036f * Mathf.SmoothStep(1.05f, 1.8f, MachNumber);
            float transonicWaveDrag = transonicPeak + supersonicWave;

            float dragCoeff = (jetData.baseDragCoefficient
                            + jetData.inducedDragFactor * liftCoeff * liftCoeff
                            + transonicWaveDrag) * Mathf.Max(0.1f, flapProfile.dragFactor)
                            + flapProfile.dragBonus;
            float gearDeploy = gearController != null ? gearController.DeployProgress : (gearDeployed ? 1f : 0f);
            dragCoeff += jetData.gearDragBonus * gearDeploy;
            if (wingLiftScale < 0.999f)
            {
                float damagedDragBonus = damageReceiver != null && damageReceiver.Data != null
                    ? damageReceiver.Data.damagedWingDragBonus
                    : 0.06f;
                dragCoeff += (1f - wingLiftScale) * damagedDragBonus;
            }
            if (absAoA > jetData.stallAoA)
            {
                float sinAoA = Mathf.Sin(Mathf.Clamp(absAoA, 0f, 90f) * Mathf.Deg2Rad);
                dragCoeff += jetData.postStallHighAoADragBonus * sinAoA * sinAoA;
            }

            float airbrakeMult = Mathf.Lerp(1f, jetData.airbrakeDragMultiplier, AirbrakeAmount);
            float dragMagnitude = dynamicPressure * jetData.wingArea * dragCoeff * airbrakeMult;
            LastDragN = dragMagnitude;
            rb.AddForce(-velocity.normalized * dragMagnitude, ForceMode.Force);

            Vector3 sideVelocity = transform.right * localVelocity.x;
            rb.AddForce(-sideVelocity * (jetData.sideSlipDragFactor * Speed * jetData.wingArea * 0.1f), ForceMode.Force);
        }

        private bool EvaluatePostStallConditions(float absAoA)
        {
            if (!jetData.supportsPostStallManeuvers) return false;
            if (throttle < jetData.postStallMinThrottle) return false;
            if (CurrentFlapSetting != FlapSetting.Combat) return false;

            bool inSpeedWindow = Speed >= jetData.postStallMinSpeed && Speed <= jetData.postStallMaxSpeed;
            bool pullingHard = Mathf.Abs(currentInput.Pitch) >= jetData.postStallPitchPullThreshold;

            return (inSpeedWindow && pullingHard) || (PostStallActive && absAoA > jetData.stallAoA && Speed >= 15f);
        }

        private void ApplyControlTorques(float forwardSpeed, in FlapProfile flapProfile)
        {
            // Airspeed-squared aerodynamic control authority
            float speedRatio = Mathf.Max(0f, forwardSpeed) / jetData.referenceControlSpeed;
            float airspeedSqAuthority = Mathf.Max(jetData.minGroundControlAuthority, speedRatio * speedRatio);
            airspeedSqAuthority = Mathf.Min(airspeedSqAuthority, 1.5f);

            // Best turning speed (corner speed): stiffens above cornerSpeed so flying too fast turns worse
            float overspeedRatio = Mathf.Max(0f, Speed - jetData.cornerSpeed) / Mathf.Max(jetData.cornerSpeed, 1f);
            float cornerFactor = 1f / (1f + overspeedRatio * jetData.highSpeedStiffness * 2f);

            // Flap control authority & sustained pitch rate limit (UP ~55%, COMBAT = 100%)
            float flapAuth = Mathf.Lerp(flapProfile.controlAuthority, 1f, Mathf.Clamp01(overspeedRatio * 0.5f));
            float thrustBonus = 1f + throttle * 0.1f;

            float pitchAuthority = airspeedSqAuthority * cornerFactor * flapAuth * thrustBonus;
            float rollAuthority = airspeedSqAuthority * Mathf.Lerp(1f, cornerFactor, 0.5f) * Mathf.Lerp(0.75f, 1f, flapProfile.controlAuthority);
            float yawAuthority = airspeedSqAuthority * cornerFactor * flapAuth;

            if (damageReceiver != null)
            {
                float tailCond = damageReceiver.GetCondition(JetPartType.Tail);
                float aileronCond = (damageReceiver.GetCondition(JetPartType.WingLeft) + damageReceiver.GetCondition(JetPartType.WingRight)) * 0.5f;
                pitchAuthority *= tailCond;
                yawAuthority *= tailCond;
                rollAuthority *= aileronCond;
            }

            if (IsStalling && !PostStallActive)
            {
                pitchAuthority *= jetData.stallControlMultiplier;
                rollAuthority *= jetData.stallControlMultiplier;
                yawAuthority *= jetData.stallControlMultiplier;
                rb.AddRelativeTorque(Vector3.right * jetData.stallPitchDownTorque, ForceMode.Force);
            }

            ElevatorDeflection = Mathf.Clamp(currentInput.Pitch + PitchTrim, -1f, 1f);
            AileronDeflection = Mathf.Clamp(currentInput.Roll, -1f, 1f);
            RudderDeflection = Mathf.Clamp(currentInput.Yaw, -1f, 1f);

            // Enforce per-flap maxPitchRate when not in PostStallActive
            float pitchRateScale = 1f;
            if (!PostStallActive && flapProfile.maxPitchRate > 1f)
            {
                float localPitchRate = transform.InverseTransformDirection(rb.angularVelocity).x * Mathf.Rad2Deg;
                if (Mathf.Sign(ElevatorDeflection) == Mathf.Sign(localPitchRate))
                {
                    pitchRateScale = Mathf.Clamp01((flapProfile.maxPitchRate - Mathf.Abs(localPitchRate)) / Mathf.Max(flapProfile.maxPitchRate * 0.25f, 1f));
                }
            }

            Vector3 aeroTorque = new Vector3(
                ElevatorDeflection * jetData.elevatorAuthority * pitchAuthority * pitchRateScale,
                RudderDeflection * jetData.rudderAuthority * yawAuthority,
                -AileronDeflection * jetData.aileronAuthority * rollAuthority
            );
            rb.AddRelativeTorque(aeroTorque, ForceMode.Force);

            // Earned thrust vectoring torque during post-stall (player must still recover manually)
            if (PostStallActive)
            {
                float tvFactor = throttle * (AfterburnerActive ? 1.5f : 1f);
                Vector3 tvTorque = new Vector3(
                    ElevatorDeflection * jetData.thrustVectoringPitchTorque,
                    RudderDeflection * jetData.thrustVectoringYawTorque,
                    -AileronDeflection * jetData.thrustVectoringRollTorque
                ) * tvFactor;
                rb.AddRelativeTorque(tvTorque, ForceMode.Force);
            }

            ApplyHighAoaCobraBlend();
        }

        private void ApplyHighAoaCobraBlend()
        {
            float absAoA = Mathf.Abs(AngleOfAttack);
            float aoaFactor = Mathf.SmoothStep(jetData.highAoaStartDeg, jetData.highAoaFullDeg, absAoA);
            float speedFactor = Mathf.SmoothStep(jetData.highAoaMaxSpeed, jetData.highAoaMaxSpeed * 0.68f, Speed);
            float safetyFactor = Mathf.SmoothStep(jetData.highAoaSafetyAngVelRad, jetData.highAoaSafetyAngVelRad * 0.75f, rb.angularVelocity.magnitude);
            float targetExtra = aoaFactor * speedFactor * safetyFactor;

            smoothedExtraAuthority = Mathf.MoveTowards(smoothedExtraAuthority, targetExtra, jetData.highAoaAuthorityRateLimit * Time.fixedDeltaTime);
            ExtraHighAoaAuthority = smoothedExtraAuthority;

            Vector3 localAngVel = transform.InverseTransformDirection(rb.angularVelocity);

            if (smoothedExtraAuthority > 0.001f)
            {
                float localPitchRateDeg = localAngVel.x * Mathf.Rad2Deg;
                float rateHeadroom = (Mathf.Sign(ElevatorDeflection) == Mathf.Sign(localPitchRateDeg))
                    ? Mathf.Clamp01((jetData.highAoaMaxExtraPitchRate - Mathf.Abs(localPitchRateDeg)) / Mathf.Max(jetData.highAoaMaxExtraPitchRate * 0.25f, 1f))
                    : 1f;
                float aoaLimitScale = (AngleOfAttack > 0f && ElevatorDeflection < 0f)
                    ? (1f - Mathf.SmoothStep(jetData.highAoaRestoreStartDeg, jetData.highAoaLimiterDeg, absAoA))
                    : 1f;

                float extraPitchTorque = ElevatorDeflection * jetData.thrustVectoringPitchTorque * smoothedExtraAuthority * rateHeadroom * aoaLimitScale;
                float extraPitchDamping = -localAngVel.x * jetData.highAoaPitchDamping * smoothedExtraAuthority;
                rb.AddRelativeTorque(Vector3.right * (extraPitchTorque + extraPitchDamping), ForceMode.Force);
            }

            if (absAoA > jetData.highAoaRestoreStartDeg)
            {
                float restoreBlend = Mathf.SmoothStep(jetData.highAoaRestoreStartDeg, jetData.highAoaLimiterDeg, absAoA);
                float restoreSign = Mathf.Sign(AngleOfAttack);
                rb.AddRelativeTorque(Vector3.right * (restoreSign * jetData.highAoaRestoreTorque * restoreBlend), ForceMode.Force);
            }
        }

        private void ApplyLightStabilityAssist()
        {
            if (jetData.stabilityAssistStrength <= 0f) return;

            float absAoA = Mathf.Abs(AngleOfAttack);
            float aoAFade = 1f - Mathf.Clamp01(absAoA / Mathf.Max(jetData.stallAoA, 1f));
            float assist = jetData.stabilityAssistStrength * aoAFade;
            if (assist <= 0.001f) return;

            Vector3 localAngVel = transform.InverseTransformDirection(rb.angularVelocity);
            Vector3 dampingTorque = new Vector3(
                -localAngVel.x * jetData.pitchRateDamping,
                -localAngVel.y * jetData.yawRateDamping,
                -localAngVel.z * jetData.rollRateDamping
            ) * assist;

            rb.AddRelativeTorque(dampingTorque, ForceMode.Force);
        }

        private void UpdateGroundedState()
        {
            Vector3 rayOrigin = transform.position - transform.up * 0.55f;
            IsGrounded = Physics.Raycast(rayOrigin, Vector3.down, 1.45f, ~0, QueryTriggerInteraction.Ignore);
        }

        private void UpdateAirbrakeAndChute(float dt)
        {
            float targetAirbrake = currentInput.Airbrake ? 1f : 0f;
            AirbrakeAmount = Mathf.MoveTowards(AirbrakeAmount, targetAirbrake, jetData.airbrakeDeployRate * dt);
        }

        private void ApplyGroundHandling(Vector3 velocity, Vector3 localVelocity, float forwardSpeed, float dt)
        {
            BrakeDipRatio = 0f;
            if (!gearDeployed || dt <= 0f) return;
            if (gearController == null || !gearController.IsFullyExtended || !gearController.AnyWheelGrounded) return;

            // Strong sideways tyre grip so the jet tracks where the nose points on the ground.
            float lateralSpeed = localVelocity.x;
            float maxLateralStop = Mathf.Abs(lateralSpeed) * rb.mass / dt;
            float lateralGripMag = Mathf.Min(maxLateralStop, Mathf.Abs(lateralSpeed) * rb.mass * jetData.sidewaysTyreGrip);
            rb.AddForce(-transform.right * (Mathf.Sign(lateralSpeed) * lateralGripMag), ForceMode.Force);

            // Sharp nose-wheel steering that fades out above 60 km/h.
            float speedKmh = Speed * 3.6f;
            float steerFade = 1f - Mathf.InverseLerp(35f, 65f, speedKmh);
            if (steerFade > 0.001f && Mathf.Abs(currentInput.Yaw) > 0.01f && Mathf.Abs(forwardSpeed) > 0.5f)
            {
                float steerSign = Mathf.Sign(forwardSpeed);
                float steerRad = currentInput.Yaw * jetData.steerAngle * Mathf.Deg2Rad * steerFade * steerSign;
                float targetYawRate = (Mathf.Abs(forwardSpeed) / 4.5f) * Mathf.Sin(steerRad);
                float currentYawRate = Vector3.Dot(rb.angularVelocity, transform.up);
                float yawTorque = (targetYawRate - currentYawRate) * rb.inertiaTensor.y / dt;
                rb.AddRelativeTorque(Vector3.up * Mathf.Clamp(yawTorque, -120000f, 120000f), ForceMode.Force);
            }

            // Wheel brakes (Airbrake / T key while grounded).
            if (currentInput.Airbrake)
            {
                Vector3 horizVel = new Vector3(velocity.x, 0f, velocity.z);
                float horizSpeed = horizVel.magnitude;
                float activeThrust = AfterburnerActive ? jetData.afterburnerThrust : throttle * jetData.maxThrust;
                Vector3 wheelContactPos = transform.position - transform.up * 1.6f;
                float effectiveBrakeForce = 0f;

                if (horizSpeed < 2.0f && activeThrust <= jetData.brakeHoldMaxThrust)
                {
                    Vector3 horizFwd = new Vector3(transform.forward.x, 0f, transform.forward.z);
                    if (horizFwd.sqrMagnitude > 0.0001f)
                    {
                        horizFwd.Normalize();
                        rb.AddForceAtPosition(-horizFwd * activeThrust, wheelContactPos, ForceMode.Force);
                    }
                    if (horizSpeed > 0.001f)
                    {
                        rb.AddForce(-horizVel * (rb.mass / dt), ForceMode.Force);
                    }
                    effectiveBrakeForce = activeThrust + Mathf.Min(jetData.brakeForce * 0.25f, horizSpeed * rb.mass / dt);
                }
                else if (horizSpeed > 0.05f)
                {
                    float maxStopForce = horizSpeed * rb.mass / dt;
                    float appliedBrake = Mathf.Min(jetData.brakeForce, maxStopForce);
                    rb.AddForceAtPosition(-horizVel.normalized * appliedBrake, wheelContactPos, ForceMode.Force);
                    effectiveBrakeForce = appliedBrake + Mathf.Min(activeThrust, jetData.brakeHoldMaxThrust);
                }

                BrakeDipRatio = Mathf.Clamp01(effectiveBrakeForce / Mathf.Max(jetData.afterburnerThrust, 1f));
                if (BrakeDipRatio > 0.001f && jetData.brakeNoseDipTorque > 0f)
                {
                    float noseDownDeg = -Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                    float dipHeadroom = 1f - Mathf.Clamp01(noseDownDeg / Mathf.Max(jetData.maxBrakeNoseDipDeg, 0.5f));
                    if (dipHeadroom > 0.001f)
                    {
                        rb.AddRelativeTorque(Vector3.right * (jetData.brakeNoseDipTorque * BrakeDipRatio * dipHeadroom), ForceMode.Force);
                    }
                }
            }
        }

        private void OnGUI()
        {
            if (isAiJet || !JetCombat.Weapons.AiJetPilot.DebugDrawEnabled) return;
            GUI.color = Color.green;
            GUI.Label(new Rect(18f, 18f, 760f, 26f),
                $"Mach {MachNumber:0.00} | Thrust {LastThrustN:0} N | Drag {LastDragN:0} N | AoA {AngleOfAttack:0.0}° | PitchRate {PitchRateDeg:0.0}°/s | ExtraAuth {ExtraHighAoaAuthority:0.00}");
        }
    }
}
