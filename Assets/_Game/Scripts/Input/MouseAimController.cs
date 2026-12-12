using JetCombat.Flight;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Input
{
    /// <summary>
    /// War Thunder-style mouse-aim controller running at fixed physics cadence:
    /// low-pass filters mouse input & aim point, computes a SmoothStep bank angle (max 60 deg),
    /// damps pitch/roll/yaw from measured Rigidbody angular velocity, and slew-limits roll.
    /// </summary>
    public class MouseAimController : MonoBehaviour
    {
        [SerializeField] private ControlSchemeData controlScheme;

        private Vector2 rawTargetOffsetPx;
        private Vector2 filteredMouseDelta;
        private Vector2 filteredAimOffsetPx;
        private float idleTimer;
        private float outPitch;
        private float outRoll;
        private float outYaw;

        private bool showDebugReadout;
        private float dbgYawErr;
        private float dbgPitchErr;
        private float dbgCurBank;
        private float dbgDesBank;
        private float dbgRollRate;
        private GUIStyle dbgStyle;

        public ControlSchemeData ControlScheme => controlScheme;
        public Vector2 AimScreenPosition { get; private set; }

        private void Awake()
        {
            ResetAimMarker();
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
            {
                showDebugReadout = !showDebugReadout;
            }
        }

        public void ResetAimMarker()
        {
            rawTargetOffsetPx = Vector2.zero;
            filteredMouseDelta = Vector2.zero;
            filteredAimOffsetPx = Vector2.zero;
            idleTimer = 0f;
            outPitch = 0f;
            outRoll = 0f;
            outYaw = 0f;
            AimScreenPosition = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        }

        public void ComputeSteering(
            FlightController jet,
            Rigidbody rb,
            Vector2 mouseDelta,
            UnityEngine.Camera cam,
            float dt,
            out float pitch,
            out float roll,
            out float yaw)
        {
            if (dt <= 0.0001f)
            {
                pitch = outPitch;
                roll = outRoll;
                yaw = outYaw;
                return;
            }

            float sens = controlScheme != null ? controlScheme.mouseSensitivity : 1.0f;
            float mouseFilter = controlScheme != null ? controlScheme.mouseFilterRate : 18f;
            float aimFilter = controlScheme != null ? controlScheme.aimFilterRate : 14f;
            float deadZonePx = controlScheme != null ? controlScheme.deadZoneRadiusPx : 18f;
            float errDeadZoneDeg = controlScheme != null ? controlScheme.errorDeadZoneDeg : 2.0f;
            bool invertY = controlScheme != null && controlScheme.invertMouseY;
            bool autoRecenter = controlScheme != null && controlScheme.autoRecenterAim;
            float recenterDelay = controlScheme != null ? controlScheme.recenterDelay : 0.6f;
            float recenterSpeed = controlScheme != null ? controlScheme.recenterSpeed : 0.35f;

            float maxBank = controlScheme != null ? controlScheme.maxBankAngle : 60f;
            float bankFullErr = controlScheme != null ? controlScheme.bankFullErrorDeg : 35f;
            float rollGain = controlScheme != null ? controlScheme.rollGain : 0.024f;
            float rollDamper = controlScheme != null ? controlScheme.rollDamper : 0.016f;
            float rollSlew = controlScheme != null ? controlScheme.rollSlewRate : 3.5f;

            float maxTurnRate = controlScheme != null ? controlScheme.maxTurnRateDegPerSec : 45f;
            float maxG = controlScheme != null ? controlScheme.maxGForce : 9.0f;
            float pitchGain = controlScheme != null ? controlScheme.pitchGain : 0.045f;
            float pitchDamper = controlScheme != null ? controlScheme.pitchDamper : 0.014f;
            float yawGain = controlScheme != null ? controlScheme.yawGain : 0.025f;
            float yawDamper = controlScheme != null ? controlScheme.yawDamper : 0.010f;

            // 1) Low-pass filter mouse input and aim point
            float mouseAlpha = 1f - Mathf.Exp(-mouseFilter * dt);
            Vector2 scaledDelta = new Vector2(mouseDelta.x, invertY ? -mouseDelta.y : mouseDelta.y) * sens;
            filteredMouseDelta = Vector2.Lerp(filteredMouseDelta, scaledDelta, mouseAlpha);

            if (scaledDelta.sqrMagnitude > 0.01f)
            {
                idleTimer = 0f;
                rawTargetOffsetPx += filteredMouseDelta;
            }
            else if (autoRecenter)
            {
                idleTimer += dt;
                if (idleTimer >= recenterDelay)
                {
                    rawTargetOffsetPx *= Mathf.Exp(-recenterSpeed * dt);
                }
            }

            float halfW = Screen.width * 0.48f;
            float halfH = Screen.height * 0.48f;
            rawTargetOffsetPx.x = Mathf.Clamp(rawTargetOffsetPx.x, -halfW, halfW);
            rawTargetOffsetPx.y = Mathf.Clamp(rawTargetOffsetPx.y, -halfH, halfH);

            float aimAlpha = 1f - Mathf.Exp(-aimFilter * dt);
            filteredAimOffsetPx = Vector2.Lerp(filteredAimOffsetPx, rawTargetOffsetPx, aimAlpha);

            Vector2 screenCenter = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            AimScreenPosition = screenCenter + filteredAimOffsetPx;

            if (jet == null || cam == null)
            {
                pitch = roll = yaw = 0f;
                return;
            }

            Transform aircraft = jet.transform;
            Vector3 localAngVelDeg = rb != null
                ? aircraft.InverseTransformDirection(rb.angularVelocity) * Mathf.Rad2Deg
                : Vector3.zero;
            float currentBank = Vector3.SignedAngle(aircraft.up, Vector3.up, aircraft.forward);
            float rollRateDeg = localAngVelDeg.z;

            // Screen dead-zone check
            if (filteredAimOffsetPx.magnitude <= deadZonePx)
            {
                ApplyZeroErrorControl(currentBank, rollRateDeg, localAngVelDeg, rollGain, rollDamper, pitchDamper, yawDamper, rollSlew, dt);
                pitch = outPitch;
                roll = outRoll;
                yaw = outYaw;
                return;
            }

            Ray aimRay = cam.ScreenPointToRay(AimScreenPosition);
            Vector3 localTarget = aircraft.InverseTransformDirection(aimRay.direction);

            float horizErrDeg;
            float pitchErrDeg;
            bool behindJet = localTarget.z < 0f;

            if (behindJet)
            {
                // Target is behind the jet: command full bank toward target side and pull into the turn (no sign flip)
                float sideSign = Mathf.Abs(localTarget.x) > 0.02f ? Mathf.Sign(localTarget.x) : 1f;
                horizErrDeg = sideSign * 90f;
                pitchErrDeg = -Mathf.Abs(Mathf.Atan2(Mathf.Abs(localTarget.y) + 0.5f, 0.5f) * Mathf.Rad2Deg);
            }
            else
            {
                float forwardRef = Mathf.Max(localTarget.z, 0.05f);
                horizErrDeg = Mathf.Atan2(localTarget.x, forwardRef) * Mathf.Rad2Deg;
                pitchErrDeg = Mathf.Atan2(-localTarget.y, forwardRef) * Mathf.Rad2Deg;
            }

            float totalErrDeg = Mathf.Sqrt(horizErrDeg * horizErrDeg + pitchErrDeg * pitchErrDeg);
            dbgYawErr = horizErrDeg;
            dbgPitchErr = pitchErrDeg;
            dbgCurBank = currentBank;
            dbgRollRate = rollRateDeg;

            // 2) Under ~2 deg angular error: command zero on all axes (plus rate damping)
            if (totalErrDeg < errDeadZoneDeg)
            {
                ApplyZeroErrorControl(currentBank, rollRateDeg, localAngVelDeg, rollGain, rollDamper, pitchDamper, yawDamper, rollSlew, dt);
                pitch = outPitch;
                roll = outRoll;
                yaw = outYaw;
                return;
            }

            // 3) Desired bank angle from horizontal error (SmoothStep, max ~60 deg, low gain at small errors)
            float desiredBank;
            if (behindJet)
            {
                desiredBank = Mathf.Sign(horizErrDeg) * maxBank;
            }
            else
            {
                float tBank = Mathf.InverseLerp(errDeadZoneDeg, Mathf.Max(bankFullErr, errDeadZoneDeg + 1f), Mathf.Abs(horizErrDeg));
                float smoothBank = Mathf.SmoothStep(0f, 1f, tBank);
                desiredBank = Mathf.Sign(horizErrDeg) * maxBank * smoothBank;
            }
            dbgDesBank = desiredBank;

            // 4) Roll command from (desiredBank - currentBank) + measured roll-rate damper (+ because +Roll produces -Z angVel) + slew limit
            float bankError = Mathf.DeltaAngle(currentBank, desiredBank);
            float bankSmallScale = 0.4f + 0.6f * Mathf.Clamp01(Mathf.Abs(bankError) / 20f);
            float rateDamping = Mathf.Clamp(rollRateDeg * rollDamper, -0.45f, 0.45f);
            float targetRoll = Mathf.Clamp(bankError * rollGain * bankSmallScale + rateDamping, -1f, 1f);
            outRoll = Mathf.MoveTowards(outRoll, targetRoll, rollSlew * dt);

            // 5) Pitch & yaw with near-target taper, G-limit, turn-rate limit, and measured rate damping
            float pitchScale = 0.35f + 0.65f * Mathf.Clamp01(Mathf.Abs(pitchErrDeg) / 15f);
            float yawScale = 0.35f + 0.65f * Mathf.Clamp01(Mathf.Abs(horizErrDeg) / 15f);

            // Preserve meaningful authority at high load/rate so a full mouse deflection
            // still produces a sharp turn, while retaining damping and smooth slew limits.
            float gLimitScale = Mathf.Lerp(0.35f, 1f,
                1f - Mathf.InverseLerp(maxG * 0.75f, maxG, Mathf.Abs(jet.GForce)));
            float pitchRateScale = Mathf.Lerp(0.35f, 1f,
                1f - Mathf.InverseLerp(maxTurnRate * 0.75f, maxTurnRate, Mathf.Abs(localAngVelDeg.x)));
            float yawRateScale = Mathf.Lerp(0.35f, 1f,
                1f - Mathf.InverseLerp(maxTurnRate * 0.75f, maxTurnRate, Mathf.Abs(localAngVelDeg.y)));

            float targetPitch = (pitchErrDeg * pitchGain * pitchScale - localAngVelDeg.x * pitchDamper)
                                * Mathf.Clamp01(gLimitScale) * Mathf.Clamp01(pitchRateScale);
            float targetYaw = (horizErrDeg * yawGain * yawScale - localAngVelDeg.y * yawDamper)
                              * Mathf.Clamp01(yawRateScale);

            outPitch = Mathf.MoveTowards(outPitch, Mathf.Clamp(targetPitch, -1f, 1f), rollSlew * 1.5f * dt);
            outYaw = Mathf.MoveTowards(outYaw, Mathf.Clamp(targetYaw, -1f, 1f), rollSlew * 1.5f * dt);

            pitch = outPitch;
            roll = outRoll;
            yaw = outYaw;
        }

        private void ApplyZeroErrorControl(
            float currentBank,
            float rollRateDeg,
            Vector3 localAngVelDeg,
            float rollGain,
            float rollDamper,
            float pitchDamper,
            float yawDamper,
            float rollSlew,
            float dt)
        {
            dbgDesBank = 0f;
            dbgCurBank = currentBank;
            dbgRollRate = rollRateDeg;
            dbgYawErr = 0f;
            dbgPitchErr = 0f;

            float targetPitch = Mathf.Clamp(-localAngVelDeg.x * pitchDamper, -0.35f, 0.35f);
            float targetYaw = Mathf.Clamp(-localAngVelDeg.y * yawDamper, -0.35f, 0.35f);
            float targetRoll = Mathf.Clamp(-currentBank * (rollGain * 0.35f) +
                                           Mathf.Clamp(rollRateDeg * rollDamper, -0.45f, 0.45f), -1f, 1f);

            outPitch = Mathf.MoveTowards(outPitch, targetPitch, rollSlew * 1.5f * dt);
            outYaw = Mathf.MoveTowards(outYaw, targetYaw, rollSlew * 1.5f * dt);
            outRoll = Mathf.MoveTowards(outRoll, targetRoll, rollSlew * dt);
        }

        private void OnGUI()
        {
            if (!showDebugReadout) return;
            if (dbgStyle == null)
            {
                dbgStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, normal = { textColor = Color.yellow } };
            }
            GUI.Label(
                new Rect(20, 140, 460, 80),
                $"MOUSE AIM [F8]\nErr(Y/P): {dbgYawErr:0.0} / {dbgPitchErr:0.0} deg | Bank(Cur/Des): {dbgCurBank:0.0} / {dbgDesBank:0.0} deg\nRollRate: {dbgRollRate:0.0} deg/s | Cmd(P/R/Y): {outPitch:0.00} / {outRoll:0.00} / {outYaw:0.00}",
                dbgStyle);
        }
    }
}
