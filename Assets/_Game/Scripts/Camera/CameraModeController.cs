using JetCombat.Flight;
using JetCombat.Input;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Camera
{
    /// <summary>Owns the single active view camera and its audio listener.</summary>
    [DefaultExecutionOrder(-60)]
    public sealed class CameraModeController : MonoBehaviour
    {
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private UnityEngine.Camera mainCamera;
        [SerializeField] private UnityEngine.Camera cockpitCamera;
        [SerializeField] private Transform cockpitMarker;

        private InputAction toggleAction;
        private FlightController jet;
        private JetCameraController cameraRig;
        private TargetingCameraController targeting;
        private Renderer[] jetRenderers;
        private bool[] rendererStates;
        private bool renderersHidden;
        private CameraMode mode = CameraMode.External;
        private string lastInput = "none";

        public CameraMode Mode => mode;

        private void OnEnable()
        {
            ResolveToggleAction();
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= HandleToggle;
            RestoreJetRenderers();
        }

        public void Configure(FlightController aircraft, Transform marker, InputActionAsset actions,
            JetCameraController rig, TargetingCameraController targetingCamera)
        {
            jet = aircraft;
            cockpitMarker = marker;
            inputActions = actions;
            cameraRig = rig;
            targeting = targetingCamera;
            if (mainCamera == null) mainCamera = UnityEngine.Camera.main;
            if (mainCamera != null && mainCamera.GetComponent<AudioListener>() == null)
                mainCamera.gameObject.AddComponent<AudioListener>();
            CacheJetRenderers();
            EnsureCockpitCamera();
            ResolveToggleAction();
            SetMode(CameraMode.External);
        }

        private void ResolveToggleAction()
        {
            if (toggleAction != null) toggleAction.performed -= HandleToggle;
            toggleAction = null;
            if (inputActions != null)
            {
                InputActionMap map = inputActions.FindActionMap("Flight", false);
                if (map != null) toggleAction = map.FindAction("CameraModeToggle", false);
            }
            if (toggleAction != null)
            {
                toggleAction.performed += HandleToggle;
                toggleAction.Enable();
            }
        }

        private void HandleToggle(InputAction.CallbackContext context)
        {
            lastInput = context.control != null ? context.control.path : "unknown";
            SetMode(mode == CameraMode.Cockpit ? CameraMode.External : CameraMode.Cockpit);
        }

        public void SetMode(CameraMode requested)
        {
            mode = requested;
            EnsureCockpitCamera();

            bool cockpit = mode == CameraMode.Cockpit;
            if (mainCamera != null) mainCamera.enabled = !cockpit;
            if (cockpitCamera != null) cockpitCamera.enabled = cockpit;
            SetListener(mainCamera, !cockpit);
            SetListener(cockpitCamera, cockpit);

            if (cameraRig != null)
                cameraRig.SetCameraMode(cockpit ? CameraMode.Cockpit : CameraMode.External);
            if (targeting != null) targeting.SetTargetingActive(mode == CameraMode.Targeting);

            if (cockpit) HideJetRenderers();
            else RestoreJetRenderers();
            Debug.Log("Camera mode: " + mode);
        }

        private void LateUpdate()
        {
            if (mode == CameraMode.Cockpit && cockpitCamera != null && cockpitMarker != null)
                cockpitCamera.transform.SetPositionAndRotation(cockpitMarker.position, cockpitMarker.rotation);
        }

        private void EnsureCockpitCamera()
        {
            if (jet == null) return;
            if (cockpitMarker == null)
            {
                cockpitMarker = jet.transform.Find("CockpitCam") ?? jet.transform.Find("CockpitAnchor");
                if (cockpitMarker == null)
                {
                    GameObject marker = new GameObject("CockpitCam");
                    marker.transform.SetParent(jet.transform, false);
                    marker.transform.localPosition = new Vector3(0f, 1.2f, 0.5f);
                    marker.transform.localRotation = Quaternion.identity;
                    cockpitMarker = marker.transform;
                }
            }
            if (cockpitCamera == null)
            {
                cockpitCamera = cockpitMarker.GetComponent<UnityEngine.Camera>();
                if (cockpitCamera == null) cockpitCamera = cockpitMarker.gameObject.AddComponent<UnityEngine.Camera>();
            }
            cockpitCamera.fieldOfView = 70f;
            cockpitCamera.nearClipPlane = 0.1f;
            cockpitCamera.transform.SetPositionAndRotation(cockpitMarker.position, cockpitMarker.rotation);
            if (cockpitCamera.GetComponent<AudioListener>() == null)
                cockpitCamera.gameObject.AddComponent<AudioListener>();
        }

        private void SetListener(UnityEngine.Camera camera, bool enabled)
        {
            if (camera == null) return;
            AudioListener listener = camera.GetComponent<AudioListener>();
            if (listener != null) listener.enabled = enabled;
        }

        private void CacheJetRenderers()
        {
            if (jet == null) return;
            jetRenderers = jet.GetComponentsInChildren<Renderer>(true);
            rendererStates = new bool[jetRenderers.Length];
            for (int i = 0; i < jetRenderers.Length; i++)
                rendererStates[i] = jetRenderers[i] != null && jetRenderers[i].enabled;
        }

        private void HideJetRenderers()
        {
            if (renderersHidden || jetRenderers == null) return;
            for (int i = 0; i < jetRenderers.Length; i++)
            {
                Renderer renderer = jetRenderers[i];
                if (renderer == null) continue;
                string name = renderer.transform.name.ToLowerInvariant();
                bool keepFrame = name.Contains("canopy") || name.Contains("cockpit") || name.Contains("frame") || name.Contains("dashboard");
                if (!keepFrame) renderer.enabled = false;
            }
            renderersHidden = true;
        }

        private void RestoreJetRenderers()
        {
            if (!renderersHidden || jetRenderers == null || rendererStates == null) return;
            for (int i = 0; i < jetRenderers.Length; i++)
                if (jetRenderers[i] != null) jetRenderers[i].enabled = rendererStates[i];
            renderersHidden = false;
        }

        private void OnGUI()
        {
            GUI.Label(new Rect(16f, 16f, 420f, 24f), "Camera: " + mode + " | Last input: " + lastInput);
        }
    }
}
