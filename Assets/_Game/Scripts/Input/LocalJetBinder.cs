using JetCombat.Camera;
using JetCombat.Camera;
using JetCombat.Damage;
using JetCombat.Flight;
using JetCombat.Settings;
using JetCombat.UI;
using JetCombat.VFX;
using JetCombat.Weapons;
using UnityEngine;

namespace JetCombat.Input
{
    /// <summary>
    /// Binds local input, camera rig, and HUD to a specific local player jet.
    /// In future Netcode for GameObjects, OnNetworkSpawn (when IsOwner) calls BindJet.
    /// </summary>
    public class LocalJetBinder : MonoBehaviour
    {
        [Header("Local Client Systems")]
        [SerializeField] private PlayerJetInput playerInput;
        [SerializeField] private JetCameraController cameraController;
        [SerializeField] private CameraModeController cameraModeController;
        [SerializeField] private TargetingCameraController targetingCameraController;
        [SerializeField] private FighterHUDController hudController;
        [SerializeField] private DamageDebugController damageDebugController;
        [SerializeField] private DamageDebugHUD damageDebugHUD;
        [SerializeField] private WeaponHUD weaponHUD;
        [SerializeField] private SeekerHUD seekerHUD;
        [SerializeField] private RWRHUD rwrHUD;
        [SerializeField] private BombImpactMarker bombImpactMarker;
        [SerializeField] private JetRespawnController respawnController;
        [SerializeField] private GraphicsSettingsManager graphicsSettingsManager;
        [SerializeField] private UnityEngine.Camera mainCamera;

        [Header("Initial Local Jet (Single-Player / Offline Test)")]
        [SerializeField] private FlightController initialJet;
        [SerializeField] private Transform initialCockpitAnchor;

        private FlightController boundJet;
        private SonicBoomController boundSonicBoom;
        private CannonController boundCannon;

        private void Start()
        {
            if (initialJet != null)
            {
                BindJet(initialJet, initialCockpitAnchor);
            }
        }

        private void OnDisable()
        {
            if (boundSonicBoom != null)
            {
                boundSonicBoom.OnSonicBoom -= HandleSonicBoom;
                boundSonicBoom = null;
            }
        }

        public void BindJet(FlightController jet, Transform cockpitAnchor)
        {
            if (boundSonicBoom != null)
            {
                boundSonicBoom.OnSonicBoom -= HandleSonicBoom;
                boundSonicBoom = null;
            }

            boundJet = jet;
            if (jet == null)
            {
                UnbindJet();
                return;
            }

            boundSonicBoom = jet.GetComponent<SonicBoomController>();
            if (boundSonicBoom != null)
            {
                boundSonicBoom.OnSonicBoom += HandleSonicBoom;
            }

            var vapour = jet.GetComponent<WingVapourController>();
            if (vapour != null && graphicsSettingsManager != null)
            {
                vapour.BindGraphicsSettings(graphicsSettingsManager);
            }

            var contrail = jet.GetComponent<ContrailController>();
            if (contrail != null && graphicsSettingsManager != null)
            {
                contrail.BindGraphicsSettings(graphicsSettingsManager);
            }

            var dmgVisuals = jet.GetComponent<JetCombat.Damage.DamageVisualController>();
            if (dmgVisuals != null && graphicsSettingsManager != null)
            {
                dmgVisuals.BindGraphicsSettings(graphicsSettingsManager);
            }

            if (cockpitAnchor == null)
            {
                JetAttachmentPoints attachmentPoints = jet.GetComponentInChildren<JetAttachmentPoints>();
                cockpitAnchor = attachmentPoints != null && attachmentPoints.cockpitCam != null
                    ? attachmentPoints.cockpitCam
                    : jet.transform.Find("CockpitCam") ?? jet.transform.Find("CockpitAnchor") ?? jet.transform;
            }

            if (playerInput != null)
            {
                playerInput.Bind(jet, mainCamera);
            }

            if (cameraController != null)
            {
                cameraController.Bind(jet, cockpitAnchor, playerInput);
            }

            if (targetingCameraController == null && cameraController != null)
            {
                targetingCameraController = cameraController.GetComponent<TargetingCameraController>()
                    ?? cameraController.gameObject.AddComponent<TargetingCameraController>();
            }
            if (targetingCameraController != null)
            {
                targetingCameraController.Configure(
                    Resources.FindObjectsOfTypeAll<JetCameraData>().Length > 0 ? Resources.FindObjectsOfTypeAll<JetCameraData>()[0] : null,
                    Resources.FindObjectsOfTypeAll<UnityEngine.InputSystem.InputActionAsset>().Length > 0 ? Resources.FindObjectsOfTypeAll<UnityEngine.InputSystem.InputActionAsset>()[0] : null);
                targetingCameraController.Bind(jet);
                if (playerInput != null) playerInput.BindTargetingCamera(targetingCameraController);
            }

            if (cameraModeController == null && cameraController != null)
            {
                cameraModeController = cameraController.GetComponent<CameraModeController>()
                    ?? cameraController.gameObject.AddComponent<CameraModeController>();
            }
            if (cameraModeController != null)
            {
                cameraModeController.Configure(jet, cockpitAnchor,
                    playerInput != null ? playerInput.InputActions : null,
                    cameraController, targetingCameraController);
                if (playerInput != null) playerInput.BindCameraModeController(cameraModeController);
            }

            if (hudController != null)
            {
                hudController.Bind(jet, jet.GetComponent<Rigidbody>(), playerInput, cameraController, mainCamera);
            }

            var dmgReceiver = jet.GetComponent<DamageReceiver>();
            if (damageDebugController != null) damageDebugController.Bind(dmgReceiver, mainCamera);
            if (damageDebugHUD != null) damageDebugHUD.Bind(dmgReceiver);
            if (respawnController != null) respawnController.Bind(jet, playerInput);

            boundCannon = jet.GetComponent<CannonController>();
            if (weaponHUD != null) weaponHUD.Bind(boundCannon, mainCamera);
            if (seekerHUD != null) seekerHUD.Bind(
                jet.GetComponent<MissileSeeker>(),
                jet.GetComponent<FlareDispenser>(),
                mainCamera,
                playerInput,
                jet.GetComponent<RadarSeeker>(),
                jet.GetComponent<ChaffDispenser>());
            if (rwrHUD != null) rwrHUD.Bind(jet.GetComponent<RadarTarget>());
            if (bombImpactMarker == null && seekerHUD != null)
            {
                bombImpactMarker = seekerHUD.GetComponent<BombImpactMarker>() ?? seekerHUD.gameObject.AddComponent<BombImpactMarker>();
            }
            if (bombImpactMarker != null) bombImpactMarker.Bind(playerInput, jet.transform);
        }

        private void Update()
        {
            if (boundCannon != null)
            {
                boundCannon.SetFiring(playerInput != null && playerInput.IsFireHeld);
            }
        }

        public void UnbindJet()
        {
            if (boundSonicBoom != null)
            {
                boundSonicBoom.OnSonicBoom -= HandleSonicBoom;
                boundSonicBoom = null;
            }
            if (boundCannon != null)
            {
                boundCannon.SetFiring(false);
                boundCannon = null;
            }
            boundJet = null;
            if (playerInput != null) playerInput.Unbind();
            if (playerInput != null) playerInput.BindCameraModeController(null);
            if (cameraController != null) cameraController.Unbind();
            if (targetingCameraController != null) targetingCameraController.Unbind();
            if (hudController != null) hudController.Unbind();
            if (damageDebugController != null) damageDebugController.Unbind();
            if (damageDebugHUD != null) damageDebugHUD.Unbind();
            if (weaponHUD != null) weaponHUD.Unbind();
            if (seekerHUD != null) seekerHUD.Unbind();
            if (rwrHUD != null) rwrHUD.Unbind();
            if (bombImpactMarker != null) bombImpactMarker.Unbind();
            if (respawnController != null) respawnController.Unbind();
        }

        private void HandleSonicBoom(float intensity, float duration)
        {
            if (cameraController != null)
            {
                cameraController.TriggerShake(intensity, duration);
            }
        }
    }
}
