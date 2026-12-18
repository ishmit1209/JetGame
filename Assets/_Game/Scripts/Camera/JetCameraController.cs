using JetCombat.Diagnostics;
using JetCombat.Flight;
using JetCombat.Input;
using JetCombat.Settings;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Camera
{
    public enum CameraMode
    {
        External = 0,
        Cockpit = 1,
        Targeting = 2
    }

    /// <summary>
    /// Drives unified External (smooth follow + RMB orbit + scroll zoom) and Cockpit cameras via a CameraPivot
    /// that copies the jet's interpolated transform position exactly every frame in LateUpdate (zero position damping).
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class JetCameraController : MonoBehaviour
    {
        [SerializeField] private JetCameraData cameraData;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private CinemachineCamera chaseCamera;
        [SerializeField] private CinemachineCamera cockpitCamera;
        [SerializeField] private CinemachineCamera freeLookCamera;
        [SerializeField] private int activePriority = 20;
        [SerializeField] private int inactivePriority = 10;

        private FlightController flightController;
        private Transform cockpitAnchor;
        private PlayerJetInput playerInput;
        private InputAction lookAction;
        private InputAction orbitAction;
        private InputAction zoomAction;

        private CameraMode currentMode = CameraMode.External;
        private float currentChaseFov;
        private float targetZoom01;
        private float currentZoom01;
        private Quaternion smoothedChaseRotation = Quaternion.identity;
        private Quaternion smoothedOrbitRotation = Quaternion.identity;
        private float orbitYawOffset;
        private float orbitPitchOffset;
        private bool isOrbiting;
        private bool cameraSmoothingEnabled = true;
        private float shakeTimer;
        private float shakeDuration;
        private float shakeIntensity;

        public CameraMode CurrentMode => currentMode;
        public bool IsOrbitActive => currentMode == CameraMode.External && isOrbiting;
        public float CurrentZoom01 => currentZoom01;
        public bool CameraSmoothingEnabled => cameraSmoothingEnabled;

        private void Awake()
        {
            currentChaseFov = cameraData != null ? cameraData.chaseBaseFov : 60f;
            if (inputActions != null)
            {
                var flightMap = inputActions.FindActionMap("Flight", false);
                if (flightMap != null)
                {
                    lookAction = flightMap.FindAction("Look", false);
                    orbitAction = flightMap.FindAction("OrbitCamera", false);
                    zoomAction = flightMap.FindAction("Zoom", false);
                }
            }
        }

        private void OnDisable()
        {
            if (playerInput != null)
            {
                playerInput.OnCameraToggleRequested -= CycleCamera;
                playerInput.SetSuppressMouseAim(false);
            }
            isOrbiting = false;
        }

        public void Bind(FlightController jet, Transform anchor, PlayerJetInput input)
        {
            if (playerInput != null)
            {
                playerInput.OnCameraToggleRequested -= CycleCamera;
                playerInput.SetSuppressMouseAim(false);
            }

            flightController = jet;
            cockpitAnchor = anchor;
            if (cockpitCamera == null)
            {
                CinemachineCamera[] cameras = GetComponentsInChildren<CinemachineCamera>(true);
                for (int i = 0; i < cameras.Length; i++)
                {
                    if (cameras[i] != chaseCamera && cameras[i].name.IndexOf("cockpit", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        cockpitCamera = cameras[i];
                        break;
                    }
                }
            }
            playerInput = input;

            if (playerInput != null)
            {
                playerInput.OnCameraToggleRequested += CycleCamera;
            }

            if (flightController != null)
            {
                smoothedChaseRotation = flightController.transform.rotation;
                smoothedOrbitRotation = Quaternion.identity;
                orbitYawOffset = 0f;
                orbitPitchOffset = 0f;
                isOrbiting = false;
            }

            ApplyCameraMode();
        }

        public void Unbind()
        {
            Bind(null, null, null);
        }

        private void LateUpdate()
        {
            long tCam = FrameSpikeLogger.Begin();
            if (Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame)
            {
                ToggleCameraSmoothing();
            }

            if (flightController == null || cameraPivot == null)
            {
                FrameSpikeLogger.End(SpikeSystemId.Camera, tCam);
                return;
            }

            // Copy jet's interpolated transform position exactly with zero position damping.
            cameraPivot.position = flightController.transform.position;

            UpdateZoomState();

            if (currentMode == CameraMode.External)
            {
                UpdateExternalCamera();
                UpdateExternalFov();
            }
            else
            {
                if (isOrbiting)
                {
                    isOrbiting = false;
                    if (playerInput != null) playerInput.SetSuppressMouseAim(false);
                }
                UpdateCockpitCamera();
            }

            FrameSpikeLogger.End(SpikeSystemId.Camera, tCam);
        }

        public void ToggleCameraSmoothing()
        {
            cameraSmoothingEnabled = !cameraSmoothingEnabled;
        }

        public void SetEjectionCameraSuppress(bool suppressed)
        {
            if (chaseCamera != null) chaseCamera.gameObject.SetActive(!suppressed);
            if (cockpitCamera != null) cockpitCamera.gameObject.SetActive(!suppressed);
            if (freeLookCamera != null) freeLookCamera.gameObject.SetActive(!suppressed);
            enabled = !suppressed;
        }

        public void TriggerShake(float intensity, float duration)
        {
            if (currentMode == CameraMode.Cockpit) return;
            float strength = Mathf.Clamp01(GameSettingsStore.CameraShake);
            if (strength <= 0.001f) return;
            shakeIntensity = Mathf.Max(shakeIntensity, intensity * strength);
            shakeDuration = Mathf.Max(duration, 0.05f);
            shakeTimer = shakeDuration;
        }

        public static void TriggerExplosionShake(Vector3 explosionPos, float baseIntensity, float duration, bool isBomb)
        {
            float strength = Mathf.Clamp01(GameSettingsStore.CameraShake);
            if (strength <= 0.001f || baseIntensity <= 0.001f) return;
            JetCameraController camCtrl = FindAnyObjectByType<JetCameraController>();
            if (camCtrl == null) return;
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            Vector3 camPos = cam != null ? cam.transform.position : camCtrl.transform.position;
            float dist = Vector3.Distance(explosionPos, camPos);
            float zeroRadius = isBomb ? 250f : 150f;
            if (dist >= zeroRadius) return;
            float falloff = dist <= 40f ? 1f : 1f - Mathf.InverseLerp(40f, zeroRadius, dist);
            camCtrl.TriggerShake(baseIntensity * falloff, duration);
        }

        private Vector3 GetShakeOffset()
        {
            if (shakeTimer <= 0f || currentMode == CameraMode.Cockpit) return Vector3.zero;

            shakeTimer = Mathf.Max(0f, shakeTimer - Time.deltaTime);
            float falloff = shakeDuration > 0f ? shakeTimer / shakeDuration : 0f;
            return Random.insideUnitSphere * (shakeIntensity * falloff);
        }

        private void UpdateZoomState()
        {
            if (cameraData == null) return;

            if (zoomAction != null)
            {
                float scroll = zoomAction.ReadValue<float>();
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    float notches = Mathf.Abs(scroll) >= 20f ? (scroll / 120f) : scroll;
                    targetZoom01 = Mathf.Clamp01(targetZoom01 + notches * cameraData.zoomStepPerNotch);
                }
            }

            float zoomT = 1f - Mathf.Exp(-cameraData.zoomSmoothSpeed * Time.deltaTime);
            currentZoom01 = Mathf.Lerp(currentZoom01, targetZoom01, zoomT);
        }

        private void UpdateExternalCamera()
        {
            if (chaseCamera == null || cameraData == null) return;

            float dt = Time.deltaTime;
            bool orbitHeld = orbitAction != null && orbitAction.IsPressed();
            if (orbitHeld != isOrbiting)
            {
                isOrbiting = orbitHeld;
                if (playerInput != null)
                {
                    playerInput.SetSuppressMouseAim(isOrbiting);
                }
            }

            if (isOrbiting)
            {
                if (lookAction != null)
                {
                    Vector2 lookDelta = lookAction.ReadValue<Vector2>();
                    orbitYawOffset += lookDelta.x * cameraData.orbitSensitivity;
                    orbitPitchOffset = Mathf.Clamp(
                        orbitPitchOffset - lookDelta.y * cameraData.orbitSensitivity,
                        -cameraData.orbitMaxPitch,
                        cameraData.orbitMaxPitch);
                }
            }
            else
            {
                float returnDecay = Mathf.Exp(-cameraData.orbitReturnSpeed * dt);
                orbitYawOffset *= returnDecay;
                orbitPitchOffset *= returnDecay;
                if (Mathf.Abs(orbitYawOffset) < 0.01f) orbitYawOffset = 0f;
                if (Mathf.Abs(orbitPitchOffset) < 0.01f) orbitPitchOffset = 0f;
            }

            if (cameraSmoothingEnabled)
            {
                float followT = 1f - Mathf.Exp(-cameraData.chaseRotationSmoothSpeed * dt);
                smoothedChaseRotation = Quaternion.Slerp(smoothedChaseRotation, flightController.transform.rotation, followT);

                float orbitT = 1f - Mathf.Exp(-(isOrbiting ? cameraData.orbitRotationSmoothSpeed : cameraData.orbitReturnSpeed) * dt);
                Quaternion targetOrbit = Quaternion.Euler(orbitPitchOffset, orbitYawOffset, 0f);
                smoothedOrbitRotation = Quaternion.Slerp(smoothedOrbitRotation, targetOrbit, orbitT);
            }
            else
            {
                smoothedChaseRotation = flightController.transform.rotation;
                smoothedOrbitRotation = Quaternion.Euler(orbitPitchOffset, orbitYawOffset, 0f);
            }

            Quaternion combinedRot = smoothedChaseRotation * smoothedOrbitRotation;
            float baseDist = cameraData.chaseLocalOffset.magnitude;
            Vector3 offsetDir = baseDist > 0.001f ? (cameraData.chaseLocalOffset / baseDist) : new Vector3(0f, 0.25f, -1f).normalized;
            float orbitDist = Mathf.Max(cameraData.minOrbitDistance, baseDist - currentZoom01 * cameraData.zoomDistancePullIn);

            Vector3 worldPos = cameraPivot.position + combinedRot * (offsetDir * orbitDist) + GetShakeOffset();
            Quaternion worldRot = combinedRot * Quaternion.Euler(cameraData.chasePitchOffsetDeg, 0f, 0f);

            chaseCamera.transform.SetPositionAndRotation(worldPos, worldRot);
        }

        private void UpdateCockpitCamera()
        {
            if (cockpitCamera != null && cockpitAnchor != null)
            {
                cockpitCamera.transform.SetPositionAndRotation(cockpitAnchor.position, cockpitAnchor.rotation);
            }
        }

        private void UpdateExternalFov()
        {
            if (chaseCamera == null || cameraData == null) return;

            float speedRatio = Mathf.Clamp01(flightController.Speed / cameraData.speedForMaxFov);
            float baseFov = Mathf.Lerp(cameraData.chaseBaseFov, cameraData.chaseMaxFov, speedRatio);
            float targetFov = Mathf.Lerp(baseFov, cameraData.zoomMinFov, currentZoom01);
            float fovRate = currentZoom01 > 0.001f || targetZoom01 > 0.001f
                ? Mathf.Max(cameraData.fovSmoothSpeed, cameraData.zoomSmoothSpeed)
                : cameraData.fovSmoothSpeed;
            float t = 1f - Mathf.Exp(-fovRate * Time.deltaTime);
            currentChaseFov = Mathf.Lerp(currentChaseFov, targetFov, t);

            var lens = chaseCamera.Lens;
            lens.FieldOfView = currentChaseFov;
            chaseCamera.Lens = lens;
        }

        public void CycleCamera()
        {
            currentMode = currentMode == CameraMode.External ? CameraMode.Cockpit : CameraMode.External;
            ApplyCameraMode();
            Debug.Log($"Camera-switch applied: {currentMode} (external={(chaseCamera != null ? chaseCamera.name : "missing")}, cockpit={(cockpitCamera != null ? cockpitCamera.name : "missing")}, marker={(cockpitAnchor != null ? cockpitAnchor.name : "missing")})");
        }

        public void SetCameraMode(CameraMode mode)
        {
            currentMode = mode;
            ApplyCameraMode();
        }

        private void ApplyCameraMode()
        {
            if (cockpitCamera != null)
            {
                var cockpitLens = cockpitCamera.Lens;
                cockpitLens.NearClipPlane = 0.01f;
                cockpitCamera.Lens = cockpitLens;
                if (cockpitAnchor != null)
                    cockpitCamera.transform.SetPositionAndRotation(cockpitAnchor.position, cockpitAnchor.rotation);
            }

            if (chaseCamera != null)
            {
                chaseCamera.Priority = currentMode == CameraMode.External ? activePriority : inactivePriority;
            }

            if (cockpitCamera != null)
            {
                // Manual targeting uses priority 30; cockpit must win while selected.
                int cockpitPriority = Mathf.Max(activePriority + 10, 40);
                cockpitCamera.Priority = currentMode == CameraMode.Cockpit ? cockpitPriority : inactivePriority;
            }

            if (freeLookCamera != null)
            {
                freeLookCamera.Priority = inactivePriority;
            }

            if (currentMode == CameraMode.Cockpit && (cockpitCamera == null || cockpitAnchor == null))
                Debug.LogWarning("Cockpit camera requested but its Cinemachine camera or CockpitCam marker is missing.");

            if (playerInput != null)
            {
                playerInput.SetSuppressMouseAim(currentMode == CameraMode.External && isOrbiting);
            }
        }
    }
}
