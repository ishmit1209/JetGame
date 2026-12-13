using JetCombat.Flight;
using JetCombat.Weapons;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Camera
{
    /// <summary>
    /// Standalone front-of-jet targeting camera for Manual Lock mode (Y key).
    /// Sits ahead of and slightly above the nose outside jet colliders, optionally hides own jet meshes,
    /// follows rotation smoothly with scroll-wheel zoom, and uses a CinemachineCamera priority override
    /// so exiting returns directly to whichever normal camera (External or Cockpit) was active.
    /// </summary>
    [DefaultExecutionOrder(-45)]
    public class TargetingCameraController : MonoBehaviour
    {
        [SerializeField] private JetCameraData cameraData;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private int activePriority = 30;

        private FlightController boundJet;
        private CinemachineCamera targetingCam;
        private InputAction zoomAction;
        private Renderer[] jetRenderers;
        private bool[] originalRendererStates;
        private HardpointController[] jetHardpoints;
        private bool renderersHidden;

        private Quaternion smoothedRotation = Quaternion.identity;
        private float targetZoom01;
        private float currentFov = 65f;
        private bool isActive;

        public bool IsActive => isActive;
        public float CurrentFov => currentFov;
        public Vector3 WorldPosition => targetingCam != null ? targetingCam.transform.position : Vector3.zero;

        private void Awake()
        {
            var camGo = new GameObject("ManualTargetingCamera");
            camGo.transform.SetParent(transform, false);
            targetingCam = camGo.AddComponent<CinemachineCamera>();
            float baseFov = cameraData != null ? cameraData.targetingBaseFov : 65f;
            float nearClip = cameraData != null ? cameraData.targetingNearClip : 0.3f;
            currentFov = baseFov;

            var lens = targetingCam.Lens;
            lens.FieldOfView = baseFov;
            lens.NearClipPlane = nearClip;
            lens.FarClipPlane = 20000f;
            targetingCam.Lens = lens;
            targetingCam.Priority = 0;

            ResolveZoomAction();
        }

        private void ResolveZoomAction()
        {
            if (zoomAction != null || inputActions == null) return;
            var flightMap = inputActions.FindActionMap("Flight", false);
            if (flightMap != null)
            {
                zoomAction = flightMap.FindAction("Zoom", false);
            }
        }

        private void OnDisable()
        {
            RestoreJetRenderers();
            isActive = false;
            if (targetingCam != null) targetingCam.Priority = 0;
        }

        public void Configure(JetCameraData data, InputActionAsset actions)
        {
            if (data != null) cameraData = data;
            if (actions != null)
            {
                inputActions = actions;
                zoomAction = null;
                ResolveZoomAction();
            }
        }

        public void Bind(FlightController jet)
        {
            RestoreJetRenderers();
            boundJet = jet;
            CacheJetRenderers();
            SetTargetingActive(false);
        }

        public void Unbind()
        {
            RestoreJetRenderers();
            boundJet = null;
            jetRenderers = null;
            originalRendererStates = null;
            SetTargetingActive(false);
        }

        public void SetTargetingActive(bool active)
        {
            bool next = active && boundJet != null;
            if (isActive == next && targetingCam != null && targetingCam.Priority == (next ? activePriority : 0))
            {
                return;
            }

            isActive = next;
            if (targetingCam != null)
            {
                targetingCam.Priority = isActive ? activePriority : 0;
            }

            if (isActive)
            {
                float baseFov = cameraData != null ? cameraData.targetingBaseFov : 65f;
                float minFov = cameraData != null ? cameraData.targetingZoomMinFov : 42f;
                float maxFov = cameraData != null ? cameraData.targetingZoomMaxFov : 70f;
                currentFov = Mathf.Clamp(baseFov, minFov, maxFov);
                targetZoom01 = Mathf.InverseLerp(maxFov, minFov, currentFov);
                smoothedRotation = boundJet.transform.rotation;
                ApplyLens(currentFov);
                UpdatePose(1000f);
                HideJetRenderers();
            }
            else
            {
                RestoreJetRenderers();
            }
        }

        private void LateUpdate()
        {
            if (!isActive || boundJet == null || targetingCam == null) return;

            UpdateZoom(Time.deltaTime);
            UpdatePose(Time.deltaTime);
        }

        private void UpdateZoom(float dt)
        {
            float minFov = cameraData != null ? cameraData.targetingZoomMinFov : 42f;
            float maxFov = cameraData != null ? cameraData.targetingZoomMaxFov : 70f;
            float step = cameraData != null ? cameraData.targetingZoomStepPerNotch : 0.2f;
            float smooth = cameraData != null ? cameraData.targetingZoomSmoothSpeed : 14f;

            if (zoomAction != null)
            {
                float scrollY = zoomAction.ReadValue<Vector2>().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    targetZoom01 = Mathf.Clamp01(targetZoom01 + Mathf.Sign(scrollY) * step);
                }
            }

            float targetFov = Mathf.Lerp(maxFov, minFov, targetZoom01);
            currentFov = Mathf.Lerp(currentFov, targetFov, 1f - Mathf.Exp(-smooth * dt));
            ApplyLens(currentFov);
        }

        private void ApplyLens(float fov)
        {
            if (targetingCam == null) return;
            var lens = targetingCam.Lens;
            lens.FieldOfView = fov;
            lens.NearClipPlane = cameraData != null ? cameraData.targetingNearClip : 0.3f;
            targetingCam.Lens = lens;
        }

        private void UpdatePose(float dt)
        {
            Transform jetT = boundJet.transform;
            Vector3 offset = cameraData != null ? cameraData.targetingLocalOffset : new Vector3(0f, 1.0f, 11.0f);
            float rotSpeed = cameraData != null ? cameraData.targetingRotationSmoothSpeed : 18f;

            float rotT = dt > 100f ? 1f : 1f - Mathf.Exp(-rotSpeed * dt);
            smoothedRotation = Quaternion.Slerp(smoothedRotation, jetT.rotation, rotT);

            Vector3 worldPos = jetT.position + smoothedRotation * offset;
            targetingCam.transform.SetPositionAndRotation(worldPos, smoothedRotation);
        }

        private void CacheJetRenderers()
        {
            if (boundJet == null)
            {
                jetRenderers = null;
                originalRendererStates = null;
                jetHardpoints = null;
                return;
            }
            jetRenderers = boundJet.GetComponentsInChildren<Renderer>(true);
            jetHardpoints = boundJet.GetComponentsInChildren<HardpointController>(true);
            originalRendererStates = new bool[jetRenderers.Length];
            for (int i = 0; i < jetRenderers.Length; i++)
            {
                originalRendererStates[i] = jetRenderers[i] != null && jetRenderers[i].enabled;
            }
        }

        private void HideJetRenderers()
        {
            if (renderersHidden || jetRenderers == null) return;
            if (cameraData != null && !cameraData.targetingHideOwnJetRenderers) return;

            for (int i = 0; i < jetRenderers.Length; i++)
            {
                if (jetRenderers[i] != null)
                {
                    originalRendererStates[i] = jetRenderers[i].enabled;
                    jetRenderers[i].enabled = false;
                }
            }
            renderersHidden = true;
        }

        private void RestoreJetRenderers()
        {
            if (!renderersHidden || jetRenderers == null || originalRendererStates == null) return;
            for (int i = 0; i < jetRenderers.Length; i++)
            {
                if (jetRenderers[i] != null)
                {
                    jetRenderers[i].enabled = originalRendererStates[i];
                }
            }
            if (jetHardpoints != null)
            {
                for (int i = 0; i < jetHardpoints.Length; i++)
                {
                    if (jetHardpoints[i] != null)
                    {
                        jetHardpoints[i].SetMountedVisualVisible(jetHardpoints[i].RemainingOrdnance > 0);
                    }
                }
            }
            renderersHidden = false;
        }
    }
}
