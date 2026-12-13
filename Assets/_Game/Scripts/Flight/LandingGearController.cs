using System;
using JetCombat.Diagnostics;
using UnityEngine;

namespace JetCombat.Flight
{
    [Serializable]
    public class GearFoldSettings
    {
        public Transform gearTransform;
        public WheelCollider wheelCollider;
        public Transform wheelTransform;
        public Vector3 foldAxis = Vector3.right;
        [Range(0f, 180f)] public float foldAngle = 95f;
        public bool invert;
        public Vector3 suspensionAxis = Vector3.up;
        public Vector3 wheelSpinAxis = Vector3.right;
        [Min(0.05f)] public float wheelRadius = 0.36f;
        [Tooltip("Spin direction (+1 or -1) around wheelSpinAxis.")]
        public int wheelSpinSign = 1;
        [Min(0.05f)] public float wheelAirSpinDownTime = 3f;
        [Min(0.02f)] public float wheelGroundSpinUpTime = 0.3f;
        [Min(0.1f)] public float duration = 3f;

        private Vector3 baseLocalPosition;
        private Quaternion deployedRotation;
        private Quaternion wheelBaseLocalRotation;
        private float wheelSpinAngle;
        private float currentWheelAngularSpeedDeg;
        private float baseWheelLocalY;
        private float retractProgress; // 0 = deployed, 1 = retracted
        private bool initialized;

        public bool IsExtended => retractProgress <= 0.01f;
        public float DeployProgress => 1f - retractProgress;
        public bool IsWheelGrounded => wheelCollider != null && wheelCollider.enabled && wheelCollider.isGrounded;
        private bool lastGroundedFrictionState = true;
        private bool lastBrakingState;
        private WheelSuspensionSettings baseSuspension;
        private float lastGearCondition = -1f;

        public void Initialize(bool startDeployed, WheelSuspensionSettings suspension)
        {
            if (gearTransform != null)
            {
                baseLocalPosition = gearTransform.localPosition;
                deployedRotation = gearTransform.localRotation;
                initialized = true;
            }

            if (wheelTransform != null)
            {
                wheelBaseLocalRotation = wheelTransform.localRotation;
                wheelSpinAngle = 0f;
                currentWheelAngularSpeedDeg = 0f;
            }

            if (wheelCollider != null)
            {
                baseWheelLocalY = wheelCollider.transform.localPosition.y;
                ApplySuspensionSettings(suspension);
            }

            retractProgress = startDeployed ? 0f : 1f;
            Apply(startDeployed, false, 0f);
        }

        private void ApplySuspensionSettings(WheelSuspensionSettings s)
        {
            baseSuspension = s;
            lastGearCondition = 1f;
            wheelCollider.mass = 40f;
            wheelCollider.radius = s.wheelRadius;
            wheelCollider.wheelDampingRate = 0.01f;
            wheelCollider.suspensionDistance = s.travel;
            wheelCollider.suspensionSpring = new JointSpring
            {
                spring = s.spring,
                damper = s.damper,
                targetPosition = s.sag
            };

            lastGroundedFrictionState = false;
            lastBrakingState = true;
            SetWheelFriction(true, false);

            wheelCollider.motorTorque = 0f;
            wheelCollider.brakeTorque = 0f;
        }

        private void SetWheelFriction(bool grounded, bool braking)
        {
            if (wheelCollider == null || (lastGroundedFrictionState == grounded && lastBrakingState == braking)) return;
            lastGroundedFrictionState = grounded;
            lastBrakingState = braking;

            var fwd = wheelCollider.forwardFriction;
            fwd.stiffness = !grounded ? 0f : (braking ? 0.15f : 0f);
            wheelCollider.forwardFriction = fwd;

            var side = wheelCollider.sidewaysFriction;
            side.stiffness = grounded ? 0.4f : 0f;
            wheelCollider.sidewaysFriction = side;
        }

        public void Update(bool targetDeployed, float deltaTime, Transform jetRoot, float maxSuspDist, bool braking, float brakeTorque, float extraCompression = 0f, float gearCondition = 1f, float targetRetractOverride = -1f, float forwardSpeed = 0f)
        {
            if (!initialized && gearTransform != null)
            {
                baseLocalPosition = gearTransform.localPosition;
                deployedRotation = gearTransform.localRotation;
                if (wheelTransform != null) wheelBaseLocalRotation = wheelTransform.localRotation;
                initialized = true;
            }

            if (wheelCollider != null && !Mathf.Approximately(lastGearCondition, gearCondition))
            {
                lastGearCondition = gearCondition;
                float springScale = Mathf.Lerp(0.15f, 1f, Mathf.Clamp01(gearCondition));
                wheelCollider.suspensionSpring = new JointSpring
                {
                    spring = baseSuspension.spring * springScale,
                    damper = baseSuspension.damper * springScale,
                    targetPosition = baseSuspension.sag
                };
            }

            float target = targetRetractOverride >= 0f ? Mathf.Clamp01(targetRetractOverride) : (targetDeployed ? 0f : 1f);
            if (targetRetractOverride >= 0f)
            {
                retractProgress = target;
            }
            else if (!Mathf.Approximately(retractProgress, target))
            {
                float step = deltaTime / Mathf.Max(duration, 0.1f);
                retractProgress = Mathf.MoveTowards(retractProgress, target, step);
            }

            Apply(targetDeployed, braking, brakeTorque);
            UpdateSuspensionVisual(targetDeployed, jetRoot, maxSuspDist, extraCompression);
            UpdateWheelSpin(forwardSpeed, deltaTime);
        }

        public void ResetWheel()
        {
            wheelSpinAngle = 0f;
            currentWheelAngularSpeedDeg = 0f;
            if (wheelTransform != null) wheelTransform.localRotation = wheelBaseLocalRotation;
        }

        private void UpdateWheelSpin(float forwardSpeed, float deltaTime)
        {
            if (wheelTransform == null) return;

            float radius = wheelRadius > 0.05f ? wheelRadius : 0.36f;
            float sign = wheelSpinSign >= 0 ? 1f : -1f;

            if (IsExtended && IsWheelGrounded)
            {
                float targetDegPerSec = (forwardSpeed / radius) * Mathf.Rad2Deg * sign;
                float spinUpRate = 1f - Mathf.Exp(-deltaTime / Mathf.Max(0.02f, wheelGroundSpinUpTime));
                currentWheelAngularSpeedDeg = Mathf.Lerp(currentWheelAngularSpeedDeg, targetDegPerSec, spinUpRate);
            }
            else if (!IsExtended && retractProgress > 0.95f)
            {
                currentWheelAngularSpeedDeg = 0f;
            }
            else
            {
                currentWheelAngularSpeedDeg *= Mathf.Exp(-deltaTime / Mathf.Max(0.05f, wheelAirSpinDownTime));
                if (Mathf.Abs(currentWheelAngularSpeedDeg) < 0.5f) currentWheelAngularSpeedDeg = 0f;
            }

            if (Mathf.Abs(currentWheelAngularSpeedDeg) < 0.01f) return;

            wheelSpinAngle = (wheelSpinAngle + currentWheelAngularSpeedDeg * deltaTime) % 360f;
            Vector3 axis = wheelSpinAxis.sqrMagnitude > 0.0001f ? wheelSpinAxis.normalized : Vector3.right;
            wheelTransform.localRotation = wheelBaseLocalRotation * Quaternion.AngleAxis(wheelSpinAngle, axis);
        }

        private void Apply(bool targetDeployed, bool braking, float brakeTorque)
        {
            if (wheelCollider != null)
            {
                wheelCollider.motorTorque = braking ? 0f : 0.0001f;
                wheelCollider.brakeTorque = braking && wheelCollider.isGrounded ? brakeTorque : 0f;
                SetWheelFriction(wheelCollider.isGrounded, braking);
            }

            if (gearTransform != null)
            {
                float sign = invert ? -1f : 1f;
                Vector3 axis = foldAxis.sqrMagnitude > 0.0001f ? foldAxis.normalized : Vector3.right;
                float angle = retractProgress * foldAngle * sign;
                gearTransform.localRotation = deployedRotation * Quaternion.AngleAxis(angle, axis);
            }
        }

        private void UpdateSuspensionVisual(bool targetDeployed, Transform jetRoot, float maxSuspDist, float extraCompression)
        {
            if (gearTransform == null) return;

            float compOffset = 0f;
            if (targetDeployed && IsExtended && wheelCollider != null && wheelCollider.enabled && jetRoot != null)
            {
                wheelCollider.GetWorldPose(out Vector3 wheelWorldPos, out _);
                float currentLocalY = jetRoot.InverseTransformPoint(wheelWorldPos).y;
                float fullExtendY = baseWheelLocalY - maxSuspDist;
                compOffset = Mathf.Clamp((currentLocalY - fullExtendY) + extraCompression, 0f, maxSuspDist);
            }

            Vector3 suspAxis = suspensionAxis.sqrMagnitude > 0.0001f ? suspensionAxis.normalized : Vector3.up;
            gearTransform.localPosition = baseLocalPosition + suspAxis * compOffset;
        }
    }

    [Serializable]
    public class GearDoorSettings
    {
        public Transform doorTransform;
        public Vector3 openAxis = Vector3.up;
        [Range(0f, 150f)] public float openAngle = 90f;
        public bool invert;

        private Quaternion closedLocalRotation;
        private bool initialized;

        public void Initialize(float openRatio)
        {
            if (doorTransform == null) return;
            closedLocalRotation = doorTransform.localRotation;
            initialized = true;
            Apply(openRatio);
        }

        public void Apply(float openRatio)
        {
            if (doorTransform == null) return;
            if (!initialized)
            {
                closedLocalRotation = doorTransform.localRotation;
                initialized = true;
            }

            float sign = invert ? -1f : 1f;
            Vector3 axis = openAxis.sqrMagnitude > 0.0001f ? openAxis.normalized : Vector3.up;
            doorTransform.localRotation = closedLocalRotation * Quaternion.AngleAxis(Mathf.Clamp01(openRatio) * openAngle * sign, axis);
        }
    }

    /// <summary>
    /// Rotates Gear_Front, Gear_L, and Gear_R around their top pivots over ~3 seconds and compresses
    /// struts visually from WheelCollider suspension without scaling.
    /// </summary>
    public class LandingGearController : MonoBehaviour
    {
        [SerializeField] private FlightController flightController;
        [SerializeField] private JetCombat.Damage.DamageReceiver damageReceiver;

        [Header("Gear Folding & Suspension")]
        [SerializeField] private GearFoldSettings gearFront = new GearFoldSettings
        {
            foldAxis = Vector3.right,
            foldAngle = 100f,
            invert = false,
            duration = 3f
        };
        [SerializeField] private GearFoldSettings gearLeft = new GearFoldSettings
        {
            foldAxis = Vector3.forward,
            foldAngle = 95f,
            invert = false,
            duration = 3f
        };
        [SerializeField] private GearFoldSettings gearRight = new GearFoldSettings
        {
            foldAxis = Vector3.forward,
            foldAngle = 95f,
            invert = true,
            duration = 3f
        };

        [Header("Gear Doors")]
        [Range(0.1f, 0.45f)] [SerializeField] private float doorPhaseFraction = 0.25f;
        [SerializeField] private GearDoorSettings doorFrontLeft = new GearDoorSettings { openAxis = Vector3.up, openAngle = 90f, invert = true };
        [SerializeField] private GearDoorSettings doorFrontRight = new GearDoorSettings { openAxis = Vector3.up, openAngle = 90f, invert = false };
        [SerializeField] private GearDoorSettings doorLeft = new GearDoorSettings { openAxis = Vector3.up, openAngle = 90f, invert = true };
        [SerializeField] private GearDoorSettings doorRight = new GearDoorSettings { openAxis = Vector3.up, openAngle = 90f, invert = false };

        private bool targetDeployed = true;

        public void ResetWheelSpin()
        {
            gearFront.ResetWheel();
            gearLeft.ResetWheel();
            gearRight.ResetWheel();
        }
        private float sequenceProgress; // 0 = deployed + doors open, 1 = retracted + doors closed
        private float noseDipVisual;
        private Rigidbody jetRigidbody;

        public bool IsFullyExtended =>
            targetDeployed &&
            gearFront.IsExtended &&
            gearLeft.IsExtended &&
            gearRight.IsExtended;

        public float DeployProgress =>
            (gearFront.DeployProgress + gearLeft.DeployProgress + gearRight.DeployProgress) / 3f;

        public bool AnyWheelGrounded =>
            gearFront.IsWheelGrounded ||
            gearLeft.IsWheelGrounded ||
            gearRight.IsWheelGrounded;

        private void Awake()
        {
            if (flightController == null)
            {
                flightController = GetComponentInParent<FlightController>();
            }
            if (damageReceiver == null)
            {
                damageReceiver = GetComponentInParent<JetCombat.Damage.DamageReceiver>();
            }
            jetRigidbody = GetComponentInParent<Rigidbody>();
        }

        private void OnEnable()
        {
            JetData data = flightController != null ? flightController.Data : null;
            if (flightController != null)
            {
                flightController.OnGearChanged += HandleGearChanged;
                targetDeployed = flightController.GearDeployed;
            }

            WheelSuspensionSettings frontSusp = data != null ? data.frontWheelSuspension : default;
            WheelSuspensionSettings mainSusp = data != null ? data.mainWheelSuspension : default;

            gearFront.Initialize(targetDeployed, frontSusp);
            gearLeft.Initialize(targetDeployed, mainSusp);
            gearRight.Initialize(targetDeployed, mainSusp);

            sequenceProgress = targetDeployed ? 0f : 1f;
            float initialDoorOpen = targetDeployed ? 1f : 0f;
            doorFrontLeft.Initialize(initialDoorOpen);
            doorFrontRight.Initialize(initialDoorOpen);
            doorLeft.Initialize(initialDoorOpen);
            doorRight.Initialize(initialDoorOpen);

            IgnoreJetSelfCollisions();
        }

        private void IgnoreJetSelfCollisions()
        {
            Collider[] allCols = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < allCols.Length; i++)
            {
                Collider col = allCols[i];
                if (col == null || col is WheelCollider) continue;

                if (gearFront.wheelCollider != null) Physics.IgnoreCollision(gearFront.wheelCollider, col, true);
                if (gearLeft.wheelCollider != null) Physics.IgnoreCollision(gearLeft.wheelCollider, col, true);
                if (gearRight.wheelCollider != null) Physics.IgnoreCollision(gearRight.wheelCollider, col, true);
            }
        }

        private void OnDisable()
        {
            if (flightController != null)
            {
                flightController.OnGearChanged -= HandleGearChanged;
            }
        }

        private void HandleGearChanged(bool deployed)
        {
            targetDeployed = deployed;
        }

        private void Update()
        {
            long tGear = FrameSpikeLogger.Begin();
            float dt = Time.deltaTime;
            JetData data = flightController != null ? flightController.Data : null;
            float frontDist = data != null ? data.frontWheelSuspension.travel : 0.42f;
            float mainDist = data != null ? data.mainWheelSuspension.travel : 0.42f;
            bool braking = flightController != null && flightController.AirbrakeActive;
            bool applyWheelTorque = braking && data != null && flightController.Speed > 1.5f;
            float brakeTorque = applyWheelTorque ? data.wheelBrakeTorque : 0f;

            float targetNoseDip = (flightController != null && targetDeployed && gearFront.IsExtended && gearFront.IsWheelGrounded)
                ? flightController.BrakeDipRatio
                : 0f;
            float smoothRate = data != null ? data.noseGearCompressionSmoothRate : 6f;
            noseDipVisual = Mathf.MoveTowards(noseDipVisual, targetNoseDip, smoothRate * dt);
            float frontExtraCompress = data != null ? noseDipVisual * data.noseGearBrakeExtraCompress : 0f;

            float condNose = damageReceiver != null ? damageReceiver.GetCondition(JetCombat.Damage.JetPartType.GearNose) : 1f;
            float condLeft = damageReceiver != null ? damageReceiver.GetCondition(JetCombat.Damage.JetPartType.GearLeft) : 1f;
            float condRight = damageReceiver != null ? damageReceiver.GetCondition(JetCombat.Damage.JetPartType.GearRight) : 1f;

            float targetSeq = targetDeployed ? 0f : 1f;
            float seqDuration = Mathf.Max(gearFront.duration, 0.1f);
            if (!Mathf.Approximately(sequenceProgress, targetSeq))
            {
                sequenceProgress = Mathf.MoveTowards(sequenceProgress, targetSeq, dt / seqDuration);
            }

            float gearPhase = Mathf.Max(0.1f, 1f - doorPhaseFraction);
            float gearRetractT = Mathf.Clamp01(sequenceProgress / gearPhase);
            float doorClosedT = Mathf.Clamp01((sequenceProgress - gearPhase) / Mathf.Max(0.05f, doorPhaseFraction));
            float doorOpenRatio = 1f - doorClosedT;

            float groundSpeed = jetRigidbody != null
                ? Vector3.Dot(jetRigidbody.linearVelocity, transform.forward)
                : (flightController != null ? flightController.Speed : 0f);
            gearFront.Update(targetDeployed, dt, transform, frontDist, applyWheelTorque, brakeTorque, frontExtraCompress, condNose, gearRetractT, groundSpeed);
            gearLeft.Update(targetDeployed, dt, transform, mainDist, applyWheelTorque, brakeTorque, 0f, condLeft, gearRetractT, groundSpeed);
            gearRight.Update(targetDeployed, dt, transform, mainDist, applyWheelTorque, brakeTorque, 0f, condRight, gearRetractT, groundSpeed);

            doorFrontLeft.Apply(doorOpenRatio);
            doorFrontRight.Apply(doorOpenRatio);
            doorLeft.Apply(doorOpenRatio);
            doorRight.Apply(doorOpenRatio);
            FrameSpikeLogger.End(SpikeSystemId.Gear, tGear);
        }
    }
}
