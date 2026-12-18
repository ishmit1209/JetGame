using JetCombat.Camera;
using JetCombat.Flight;
using JetCombat.Input;
using JetCombat.Missions;
using JetCombat.UI;
using JetCombat.VFX;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Damage
{
    public enum EjectState
    {
        Inactive = 0,
        Seat = 1,
        FreeFall = 2,
        Canopy = 3,
        Landed = 4,
        RespawnPending = 5
    }

    /// <summary>
    /// Single unified controller for the ejected-pilot state machine:
    /// Seat (1.5s) -> FreeFall (to ~2.0s) -> Canopy -> Landed -> RespawnPending.
    /// Owns pilot, seat, world-aligned canopy, dedicated OrbitCameraRig, Pilot HUD, and Respawn UI.
    /// </summary>
    public class EjectionController : MonoBehaviour
    {
        [SerializeField] private PilotParachute pilotParachutePrefab;

        private Rigidbody jetRb;
        private DamageReceiver damageReceiver;
        private PlayerJetInput playerInput;
        private JetCameraController jetCameraController;
        private CameraModeController cameraModeController;

        private GameObject canopyProxy;
        private Rigidbody canopyRb;
        private Collider canopyCollider;

        private GameObject seatProxy;
        private Rigidbody seatRb;
        private Collider seatCollider;
        private GameObject seatFlame;

        private GameObject pilotProxy;
        private Rigidbody pilotRb;
        private CapsuleCollider pilotCollider;
        private Transform pilotVisualRoot;
        private Transform leftShoulderAnchor;
        private Transform rightShoulderAnchor;
        private Transform leftArmPivot;
        private Transform rightArmPivot;
        private Transform leftLegPivot;
        private Transform rightLegPivot;

        private PilotParachute pilotParachute;
        private UnityEngine.Camera ejectCamera;
        private readonly OrbitCameraRig orbitRig = new OrbitCameraRig
        {
            minDistance = 6f,
            maxDistance = 40f,
            minPitch = -20f,
            maxPitch = 65f,
            autoOrbitDelay = 5.0f,
            autoOrbitSpeed = 5.0f,
            followSmoothTime = 0.20f,
            rotationSmoothTime = 0.25f
        };

        private Collider[] jetColliders;
        private bool collisionsIgnored;
        private readonly RaycastHit[] surfaceHits = new RaycastHit[16];
        private readonly Vector3 windDrift = new Vector3(2.4f, 0f, 1.1f);

        private EjectState state = EjectState.Inactive;
        private float ejectTimer;
        private float respawnCountdown;
        private float smokeTimer;
        private float touchdownRollTimer;
        private float pilotHealth = 100f;
        private bool pilotDead;
        private bool pilotLanded;
        private bool mainChuteDeployed;
        private bool jetWreckExploded;
        private bool respawnButtonShown;
        private bool overlayHidden;
        private float postRespawnCleanupTimer = -1f;
        private Vector3 camBlendStartPos;
        private Quaternion camBlendStartRot = Quaternion.identity;
        private float camBlendTimer;
        private Vector3 canopyHorizForward = Vector3.forward;

        public bool IsEjecting => state != EjectState.Inactive;
        public EjectState CurrentState => state;

        private void Awake()
        {
            jetRb = GetComponent<Rigidbody>();
            damageReceiver = GetComponent<DamageReceiver>();
            playerInput = FindAnyObjectByType<PlayerJetInput>();
            jetCameraController = FindAnyObjectByType<JetCameraController>();
            cameraModeController = FindAnyObjectByType<CameraModeController>();
            jetColliders = GetComponentsInChildren<Collider>(true);

            BuildPrecreatedObjects();
        }

        private void OnEnable()
        {
            if (playerInput == null) playerInput = FindAnyObjectByType<PlayerJetInput>();
            if (playerInput != null) playerInput.OnEjectPressed += HandleEjectPressed;
        }

        private void OnDisable()
        {
            if (playerInput != null) playerInput.OnEjectPressed -= HandleEjectPressed;
        }

        private void SetState(EjectState next)
        {
            if (state == next) return;
            state = next;
            Debug.Log($"[EJECT] state={state}");
        }

        public void ResetEjectionState()
        {
            state = EjectState.Inactive;
            ejectTimer = 0f;
            respawnCountdown = 5f;
            smokeTimer = 0f;
            touchdownRollTimer = 0f;
            pilotHealth = 100f;
            pilotDead = false;
            pilotLanded = false;
            mainChuteDeployed = false;
            jetWreckExploded = false;
            respawnButtonShown = false;
            overlayHidden = false;
            postRespawnCleanupTimer = -1f;
            SetIgnoreSeparationCollisions(false);

            if (canopyProxy != null) canopyProxy.SetActive(false);
            if (seatProxy != null) seatProxy.SetActive(false);
            if (seatFlame != null) seatFlame.SetActive(false);
            if (pilotParachute != null) pilotParachute.ResetState();
            if (pilotProxy != null)
            {
                pilotRb.isKinematic = false;
                pilotProxy.SetActive(false);
            }
            if (ejectCamera != null) ejectCamera.gameObject.SetActive(false);

            if (jetCameraController != null) jetCameraController.SetEjectionCameraSuppress(false);
            if (cameraModeController != null) cameraModeController.enabled = true;
            MissionHUD.SetFlightHudVisible(true);
            MissionHUD.HidePilotHud();
            MissionHUD.HideRespawnUI();
            if (playerInput != null) playerInput.SetInputBlocked(false);
        }

        public void SetOverlayHidden(bool hidden)
        {
            overlayHidden = hidden;
            if (ejectCamera != null) ejectCamera.gameObject.SetActive(!hidden && IsEjecting);
        }

        public void BeginPostRespawnFade(float delaySeconds = 3.0f)
        {
            state = EjectState.Inactive;
            overlayHidden = false;
            respawnButtonShown = false;
            SetIgnoreSeparationCollisions(false);

            if (ejectCamera != null) ejectCamera.gameObject.SetActive(false);
            if (jetCameraController != null) jetCameraController.SetEjectionCameraSuppress(false);
            if (cameraModeController != null) cameraModeController.enabled = true;
            MissionHUD.SetFlightHudVisible(true);
            MissionHUD.HidePilotHud();
            MissionHUD.HideRespawnUI();
            if (playerInput != null) playerInput.SetInputBlocked(false);

            postRespawnCleanupTimer = delaySeconds;
        }

        private void HandleEjectPressed()
        {
            if (IsEjecting) return;
            if (MissionManager.LiveState != MissionState.Active && MissionManager.LiveState != MissionState.FreeFly) return;
            TryEject();
        }

        public void TryEject()
        {
            if (IsEjecting) return;

            float agl = SampleSurfaceAgl(transform.position, out _);
            bool cockpitDestroyed = damageReceiver != null &&
                (damageReceiver.IsDestroyed || damageReceiver.GetCondition(JetPartType.Fuselage) <= 0.05f);
            bool invertedLow = Vector3.Dot(transform.up, Vector3.up) < 0.2f && agl < 80f;
            bool extremeRollLow = jetRb != null && Mathf.Abs(jetRb.angularVelocity.z) > 6f && agl < 120f;

            if (cockpitDestroyed || agl < 20f || invertedLow || extremeRollLow)
            {
                pilotHealth = 0f;
                pilotDead = true;
                MissionHUD.ShowTransientBanner("PILOT KILLED");
                if (damageReceiver != null) damageReceiver.TriggerPilotLost();
                return;
            }

            ejectTimer = 0f;
            respawnCountdown = 5.0f;
            smokeTimer = 0f;
            touchdownRollTimer = 0f;
            pilotHealth = 100f;
            pilotDead = false;
            pilotLanded = false;
            mainChuteDeployed = false;
            jetWreckExploded = false;
            respawnButtonShown = false;

            if (playerInput != null) playerInput.SetInputBlocked(true);
            SetIgnoreSeparationCollisions(true);

            Vector3 jetVel = jetRb != null && !jetRb.isKinematic ? jetRb.linearVelocity : transform.forward * 150f;
            Vector3 cockpitPos = transform.position + transform.up * 1.6f + transform.forward * 2.2f;
            Vector3 horizFwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            canopyHorizForward = horizFwd.sqrMagnitude > 0.01f ? horizFwd.normalized : Vector3.forward;

            // Jettison canopy clear of camera
            canopyProxy.transform.SetPositionAndRotation(cockpitPos + transform.up * 0.6f, transform.rotation);
            canopyProxy.SetActive(true);
            canopyRb.linearVelocity = jetVel + transform.up * 9f - transform.forward * 16f;
            canopyRb.angularVelocity = new Vector3(-3.5f, 1.5f, 2f);

            // Launch pilot + seat with 20 m/s upward seat rocket impulse
            Vector3 launchVel = jetVel + transform.up * 20f;
            pilotProxy.transform.SetPositionAndRotation(cockpitPos, Quaternion.LookRotation(canopyHorizForward, Vector3.up));
            pilotProxy.SetActive(true);
            pilotRb.isKinematic = false;
            pilotRb.constraints = RigidbodyConstraints.FreezeRotation;
            pilotRb.linearVelocity = launchVel;
            pilotRb.angularVelocity = Vector3.zero;
            pilotVisualRoot.localRotation = Quaternion.identity;
            ApplySeatedPose();

            seatProxy.transform.SetPositionAndRotation(cockpitPos - transform.up * 0.2f, pilotProxy.transform.rotation);
            seatProxy.SetActive(true);
            seatRb.isKinematic = true;
            if (seatFlame != null) seatFlame.SetActive(true);

            if (pilotParachute != null) pilotParachute.ResetState();

            // Put jet into uncontrolled spin
            if (jetRb != null && !jetRb.isKinematic)
            {
                jetRb.AddRelativeTorque(new Vector3(1.5f, 0.8f, 3.2f), ForceMode.VelocityChange);
            }

            // Disable all jet cameras & flight HUD; activate single dedicated EjectionCamera
            var prevCam = UnityEngine.Camera.main;
            camBlendStartPos = prevCam != null ? prevCam.transform.position : (cockpitPos - canopyHorizForward * 14f + Vector3.up * 5f);
            camBlendStartRot = prevCam != null ? prevCam.transform.rotation : Quaternion.LookRotation(canopyHorizForward, Vector3.up);
            camBlendTimer = 0f;

            if (jetCameraController == null) jetCameraController = FindAnyObjectByType<JetCameraController>();
            if (cameraModeController == null) cameraModeController = FindAnyObjectByType<CameraModeController>();
            if (jetCameraController != null) jetCameraController.SetEjectionCameraSuppress(true);
            if (cameraModeController != null) cameraModeController.enabled = false;
            MissionHUD.SetFlightHudVisible(false);

            orbitRig.minDistance = 8f; // stay >= 8m away during Seat rocket phase
            orbitRig.maxDistance = 40f;
            orbitRig.Reset(cockpitPos + Vector3.up * 1.5f, transform.eulerAngles.y + 28f, 16f, 14f, camBlendStartRot);
            if (ejectCamera != null)
            {
                ejectCamera.transform.SetPositionAndRotation(camBlendStartPos, camBlendStartRot);
                ejectCamera.gameObject.SetActive(true);
            }

            MissionHUD.ShowTransientBanner("EJECTED");
            SetState(EjectState.Seat);
        }

        private void FixedUpdate()
        {
            if (!IsEjecting || pilotLanded) return;

            float fdt = Time.fixedDeltaTime;

            if (!mainChuteDeployed)
            {
                Vector3 v = pilotRb.linearVelocity;
                Vector3 horiz = new Vector3(v.x, 0f, v.z);
                horiz *= Mathf.Exp(-0.85f * fdt);
                pilotRb.linearVelocity = new Vector3(horiz.x, v.y, horiz.z);

                if (state == EjectState.Seat && seatProxy != null)
                {
                    seatRb.MovePosition(pilotRb.position - pilotProxy.transform.up * 0.2f);
                    seatRb.MoveRotation(pilotProxy.transform.rotation);
                }
            }
            else
            {
                Vector3 v = pilotRb.linearVelocity;
                v.x = Mathf.Lerp(v.x, windDrift.x, 1f - Mathf.Exp(-1.8f * fdt));
                v.z = Mathf.Lerp(v.z, windDrift.z, 1f - Mathf.Exp(-1.8f * fdt));
                v.y = Mathf.Lerp(v.y, -5.5f, 1f - Mathf.Exp(-3.5f * fdt));
                pilotRb.linearVelocity = v;
            }

            if (ejectTimer > 0.35f)
            {
                float agl = SampleSurfaceAgl(pilotRb.position, out float surfaceY);
                if (agl <= 0.15f && pilotRb.linearVelocity.y <= 0f)
                {
                    HandleTouchdown(surfaceY, Mathf.Abs(pilotRb.linearVelocity.y));
                }
            }
        }

        private void HandleTouchdown(float surfaceY, float verticalImpactSpeed)
        {
            if (pilotLanded) return;
            pilotLanded = true;
            pilotRb.linearVelocity = Vector3.zero;
            pilotRb.angularVelocity = Vector3.zero;
            pilotRb.isKinematic = true;

            Vector3 landPos = pilotRb.position;
            landPos.y = surfaceY;
            pilotProxy.transform.SetPositionAndRotation(landPos, Quaternion.Euler(0f, pilotProxy.transform.eulerAngles.y, 0f));

            if (ejectTimer >= 3.0f && verticalImpactSpeed >= 8.0f)
            {
                float fatalLimit = state == EjectState.Canopy ? 12.0f : 15.0f;
                if (verticalImpactSpeed > fatalLimit)
                {
                    pilotHealth = 0f;
                    pilotDead = true;
                    MissionHUD.ShowTransientBanner("PILOT KILLED");
                    if (pilotParachute != null) pilotParachute.ResetState();
                    if (damageReceiver != null) damageReceiver.TriggerPilotLost();
                    return;
                }
                pilotHealth = Mathf.Max(1f, pilotHealth - Mathf.Lerp(15f, 65f, Mathf.InverseLerp(8f, fatalLimit, verticalImpactSpeed)));
            }

            if (pilotParachute != null) pilotParachute.BeginPostLandingFade();
            touchdownRollTimer = 0.6f;
            SetState(EjectState.Landed);
        }

        private void Update()
        {
            if (postRespawnCleanupTimer > 0f)
            {
                postRespawnCleanupTimer -= Time.unscaledDeltaTime;
                if (postRespawnCleanupTimer <= 0f)
                {
                    postRespawnCleanupTimer = -1f;
                    if (canopyProxy != null) canopyProxy.SetActive(false);
                    if (seatProxy != null) seatProxy.SetActive(false);
                    if (seatFlame != null) seatFlame.SetActive(false);
                    if (pilotParachute != null) pilotParachute.ResetState();
                    if (pilotProxy != null)
                    {
                        pilotRb.isKinematic = false;
                        pilotProxy.SetActive(false);
                    }
                    Debug.Log("[EJECT] state=PilotFadeCleanup");
                }
            }

            if (!IsEjecting) return;

            float dt = Time.deltaTime;
            float udt = Time.unscaledDeltaTime;
            ejectTimer += dt;

            if (collisionsIgnored && ejectTimer >= 3.0f)
            {
                SetIgnoreSeparationCollisions(false);
            }

            // Jet wreck falls and explodes on ground impact
            if (!jetWreckExploded && gameObject.activeInHierarchy)
            {
                float jetAgl = SampleSurfaceAgl(transform.position, out _);
                if (jetAgl <= 2.5f && ejectTimer > 0.6f)
                {
                    jetWreckExploded = true;
                    VFXPoolManager.PlayExplosionForRadius(VfxType.VehicleExplosion, transform.position, Quaternion.identity, 45f, true, Vector3.up);
                    JetCameraController.TriggerExplosionShake(transform.position, 1.0f, 0.4f, false);
                    gameObject.SetActive(false);
                }
            }

            // State transitions
            if (state == EjectState.Seat)
            {
                smokeTimer -= dt;
                if (smokeTimer <= 0f)
                {
                    smokeTimer = 0.06f;
                    VFXPoolManager.PlayOneShot(VfxType.GunSmoke, seatProxy.transform.position, Quaternion.identity, 0.7f);
                }

                if (ejectTimer >= 1.5f)
                {
                    if (seatFlame != null) seatFlame.SetActive(false);
                    seatRb.isKinematic = false;
                    seatRb.linearVelocity = pilotRb.linearVelocity * 0.5f - Vector3.up * 5f;
                    seatRb.angularVelocity = new Vector3(2.2f, 3.0f, 1.8f);

                    pilotRb.constraints = RigidbodyConstraints.None;
                    pilotRb.angularVelocity = new Vector3(3.0f, 1.6f, 2.2f);
                    ApplyTumblePose();
                    orbitRig.minDistance = 6f;
                    if (pilotParachute != null) pilotParachute.DeployDrogue();
                    SetState(EjectState.FreeFall);
                }
            }
            else if (state == EjectState.FreeFall)
            {
                if (ejectTimer >= 2.0f)
                {
                    mainChuteDeployed = true;
                    pilotRb.angularVelocity = Vector3.zero;
                    pilotRb.constraints = RigidbodyConstraints.FreezeRotation;
                    if (pilotParachute != null) pilotParachute.DeployMain();
                    SetState(EjectState.Canopy);
                }
            }
            else if (state == EjectState.Canopy || (state == EjectState.RespawnPending && !pilotLanded))
            {
                ApplyHangingPose(ejectTimer);
            }
            else if (pilotLanded)
            {
                if (touchdownRollTimer > 0f)
                {
                    touchdownRollTimer -= dt;
                    float roll01 = 1f - Mathf.Clamp01(touchdownRollTimer / 0.6f);
                    pilotVisualRoot.localPosition = new Vector3(0f, Mathf.Sin(roll01 * Mathf.PI) * 0.12f, roll01 * 0.7f);
                    pilotVisualRoot.localRotation = Quaternion.Euler(roll01 * 360f, 0f, 0f);
                }
                else
                {
                    pilotVisualRoot.localPosition = Vector3.zero;
                    pilotVisualRoot.localRotation = Quaternion.identity;
                    ApplyStandingPose();
                }
            }

            // Pilot HUD
            float pilotAgl = SampleSurfaceAgl(pilotProxy.transform.position, out _);
            float descRate = Mathf.Max(0f, -pilotRb.linearVelocity.y);
            string hudStatus = state switch
            {
                EjectState.Canopy => "CANOPY OPEN",
                EjectState.Landed => "LANDED",
                EjectState.RespawnPending => "LANDED",
                _ => "EJECTED"
            };
            MissionHUD.ShowPilotHud(pilotAgl, descRate, hudStatus);

            // Respawn countdown & clickable button (runs on unscaled time; never stalls at 1 or cleans up early)
            if (!pilotDead && !overlayHidden)
            {
                if (respawnCountdown > 0f)
                {
                    respawnCountdown = Mathf.Max(0f, respawnCountdown - udt);
                    if (respawnCountdown > 0f)
                    {
                        MissionHUD.SetRespawnCountdown(Mathf.CeilToInt(respawnCountdown));
                    }
                }

                if (respawnCountdown <= 0f && !respawnButtonShown)
                {
                    respawnButtonShown = true;
                    Debug.Log("[EJECT] state=CountdownComplete");
                    SetState(EjectState.RespawnPending);
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                    MissionHUD.ShowRespawnButton(TriggerReplacementJetSelect);
                }

                if (respawnButtonShown)
                {
                    bool enterPressed = Keyboard.current != null &&
                        (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame);
                    bool joy0 = Joystick.current != null && Joystick.current.trigger.wasPressedThisFrame;
                    if (enterPressed || joy0)
                    {
                        MissionHUD.HideRespawnUI();
                        TriggerReplacementJetSelect();
                    }
                }
            }
        }

        private void LateUpdate()
        {
            if (!IsEjecting) return;

            float dt = Time.deltaTime;
            float udt = Time.unscaledDeltaTime;

            // World-aligned canopy + upright pilot visual smoothing (never parented to tumbling body)
            if (pilotParachute != null && pilotParachute.gameObject.activeSelf)
            {
                Vector3 pilotPos = pilotProxy.transform.position;
                Vector3 canopyAnchor = pilotPos + Vector3.up * 7.0f;

                Vector3 vel = pilotRb != null ? pilotRb.linearVelocity : Vector3.zero;
                float swayX = Mathf.Clamp(vel.z * 0.6f + Mathf.Sin(ejectTimer * 1.15f) * 5.0f, -8f, 8f);
                float swayZ = Mathf.Clamp(-vel.x * 0.6f + Mathf.Cos(ejectTimer * 0.95f) * 4.5f, -8f, 8f);
                Quaternion baseCanopyRot = Quaternion.LookRotation(canopyHorizForward, Vector3.up);
                Quaternion canopyWorldRot = baseCanopyRot * Quaternion.Euler(swayX, 0f, swayZ);

                pilotParachute.SyncWorldPoseAndLines(canopyAnchor, canopyWorldRot, dt);

                if (state == EjectState.Canopy)
                {
                    Vector3 harnessPos = pilotPos + Vector3.up * 1.38f;
                    Vector3 toAnchor = (canopyAnchor - harnessPos).normalized;
                    Quaternion targetPilotRot = Quaternion.FromToRotation(Vector3.up, toAnchor) * Quaternion.LookRotation(canopyHorizForward, Vector3.up);
                    pilotProxy.transform.rotation = Quaternion.Slerp(pilotProxy.transform.rotation, targetPilotRot, 1f - Mathf.Exp(-dt / 0.65f));
                }
            }

            // Dedicated smooth orbit camera (unscaledDeltaTime, 0.6s initial blend)
            if (ejectCamera != null && ejectCamera.gameObject.activeSelf)
            {
                camBlendTimer = Mathf.Min(0.6f, camBlendTimer + udt);
                float blend01 = Mathf.SmoothStep(0f, 1f, camBlendTimer / 0.6f);

                orbitRig.UpdateInput(udt);
                Vector3 targetPos = pilotProxy.transform.position + Vector3.up * 1.5f;
                SampleSurfaceAgl(targetPos, out float groundY);
                orbitRig.EvaluatePose(targetPos, 0f, udt, groundY + 1.8f, out Vector3 desiredPos, out Quaternion desiredRot, true);

                Vector3 finalPos = Vector3.Lerp(camBlendStartPos, desiredPos, blend01);
                Quaternion finalRot = Quaternion.Slerp(camBlendStartRot, desiredRot, blend01);
                ejectCamera.transform.SetPositionAndRotation(finalPos, finalRot);
            }
        }

        private void TriggerReplacementJetSelect()
        {
            if (MissionManager.Instance != null)
            {
                MissionManager.Instance.HandlePilotEjectionSurvived();
            }
        }

        private float SampleSurfaceAgl(Vector3 worldPos, out float surfaceY)
        {
            Terrain t = Terrain.activeTerrain;
            float terrainY = t != null ? t.SampleHeight(worldPos) + t.transform.position.y : 0f;
            surfaceY = terrainY;

            Vector3 rayOrigin = worldPos + Vector3.up * 1.4f;
            int hitCount = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, surfaceHits, 5000f, ~0, QueryTriggerInteraction.Ignore);
            float bestY = terrainY;
            for (int i = 0; i < hitCount; i++)
            {
                Collider c = surfaceHits[i].collider;
                if (c == null || c == pilotCollider || c == seatCollider || c == canopyCollider) continue;
                if (c.transform.IsChildOf(transform) || c.transform == transform) continue;
                if (surfaceHits[i].point.y > bestY)
                {
                    bestY = surfaceHits[i].point.y;
                }
            }
            surfaceY = bestY;
            return worldPos.y - surfaceY;
        }

        private void SetIgnoreSeparationCollisions(bool ignore)
        {
            if (collisionsIgnored == ignore) return;
            collisionsIgnored = ignore;

            if (pilotCollider != null && seatCollider != null) Physics.IgnoreCollision(pilotCollider, seatCollider, ignore);
            if (pilotCollider != null && canopyCollider != null) Physics.IgnoreCollision(pilotCollider, canopyCollider, ignore);
            if (seatCollider != null && canopyCollider != null) Physics.IgnoreCollision(seatCollider, canopyCollider, ignore);

            if (jetColliders != null)
            {
                for (int i = 0; i < jetColliders.Length; i++)
                {
                    Collider jc = jetColliders[i];
                    if (jc == null) continue;
                    if (pilotCollider != null) Physics.IgnoreCollision(pilotCollider, jc, ignore);
                    if (seatCollider != null) Physics.IgnoreCollision(seatCollider, jc, ignore);
                    if (canopyCollider != null) Physics.IgnoreCollision(canopyCollider, jc, ignore);
                }
            }
        }

        private void ApplySeatedPose()
        {
            leftLegPivot.localRotation = Quaternion.Euler(-85f, 0f, 0f);
            rightLegPivot.localRotation = Quaternion.Euler(-85f, 0f, 0f);
            leftArmPivot.localRotation = Quaternion.Euler(-55f, 0f, 12f);
            rightArmPivot.localRotation = Quaternion.Euler(-55f, 0f, -12f);
        }

        private void ApplyTumblePose()
        {
            leftLegPivot.localRotation = Quaternion.Euler(-25f, 0f, -12f);
            rightLegPivot.localRotation = Quaternion.Euler(15f, 0f, 12f);
            leftArmPivot.localRotation = Quaternion.Euler(-20f, 0f, 40f);
            rightArmPivot.localRotation = Quaternion.Euler(10f, 0f, -40f);
        }

        private void ApplyHangingPose(float t)
        {
            float legSway = Mathf.Sin(t * 1.5f) * 6f;
            leftLegPivot.localRotation = Quaternion.Euler(-8f + legSway, 0f, -3f);
            rightLegPivot.localRotation = Quaternion.Euler(-8f - legSway, 0f, 3f);
            leftArmPivot.localRotation = Quaternion.Euler(-140f, 0f, 16f);
            rightArmPivot.localRotation = Quaternion.Euler(-140f, 0f, -16f);
        }

        private void ApplyStandingPose()
        {
            leftLegPivot.localRotation = Quaternion.identity;
            rightLegPivot.localRotation = Quaternion.identity;
            leftArmPivot.localRotation = Quaternion.Euler(0f, 0f, 8f);
            rightArmPivot.localRotation = Quaternion.Euler(0f, 0f, -8f);
        }

        private void BuildPrecreatedObjects()
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material suitMat = LoadAsset<Material>("Assets/_Game/Models/JetV2/M_Pilot_Suit.mat") ?? new Material(lit) { color = new Color(0.28f, 0.36f, 0.28f, 1f) };
            Material helmetMat = LoadAsset<Material>("Assets/_Game/Models/JetV2/M_Pilot_Helmet.mat") ?? new Material(lit) { color = new Color(0.85f, 0.85f, 0.82f, 1f) };
            Material seatMat = LoadAsset<Material>("Assets/_Game/Models/JetV2/M_Seat.mat") ?? new Material(lit) { color = new Color(0.20f, 0.22f, 0.24f, 1f) };
            Material cordMat = LoadAsset<Material>("Assets/_Game/Models/JetV2/M_Chute_Cord.mat") ?? new Material(lit) { color = new Color(0.85f, 0.85f, 0.88f, 1f) };

            canopyProxy = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            canopyProxy.name = "EjectCanopyProxy";
            canopyProxy.transform.localScale = new Vector3(0.85f, 1.1f, 1.6f);
            canopyCollider = canopyProxy.GetComponent<Collider>();
            canopyRb = canopyProxy.AddComponent<Rigidbody>();
            canopyRb.mass = 40f;
            canopyRb.interpolation = RigidbodyInterpolation.Interpolate;
            canopyProxy.GetComponent<MeshRenderer>().sharedMaterial = new Material(lit) { color = new Color(0.22f, 0.32f, 0.42f, 1f) };
            canopyProxy.SetActive(false);

            seatProxy = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seatProxy.name = "EjectSeatProxy";
            seatProxy.transform.localScale = new Vector3(0.68f, 1.25f, 0.68f);
            seatCollider = seatProxy.GetComponent<Collider>();
            seatRb = seatProxy.AddComponent<Rigidbody>();
            seatRb.mass = 80f;
            seatRb.interpolation = RigidbodyInterpolation.Interpolate;
            seatProxy.GetComponent<MeshRenderer>().sharedMaterial = seatMat;

            // Small short rocket flame (0.22m, gone after 1.5s, stays >= 8m from camera)
            seatFlame = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            seatFlame.name = "SeatRocketFlame";
            seatFlame.transform.SetParent(seatProxy.transform, false);
            seatFlame.transform.localPosition = new Vector3(0f, -0.75f, 0f);
            seatFlame.transform.localScale = new Vector3(0.22f, 0.45f, 0.22f);
            Destroy(seatFlame.GetComponent<Collider>());
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            seatFlame.GetComponent<MeshRenderer>().sharedMaterial = new Material(unlit ?? lit) { color = new Color(1f, 0.78f, 0.30f, 1f) };
            seatFlame.SetActive(false);
            seatProxy.SetActive(false);

            // Pilot root (90kg, Interpolate, Continuous collision)
            pilotProxy = new GameObject("EjectedPilot");
            pilotCollider = pilotProxy.AddComponent<CapsuleCollider>();
            pilotCollider.center = new Vector3(0f, 0.88f, 0f);
            pilotCollider.height = 1.75f;
            pilotCollider.radius = 0.3f;
            pilotRb = pilotProxy.AddComponent<Rigidbody>();
            pilotRb.mass = 90f;
            pilotRb.interpolation = RigidbodyInterpolation.Interpolate;
            pilotRb.collisionDetectionMode = CollisionDetectionMode.Continuous;
            pilotRb.constraints = RigidbodyConstraints.FreezeRotation;

            pilotVisualRoot = new GameObject("Visual").transform;
            pilotVisualRoot.SetParent(pilotProxy.transform, false);

            CreateBodyPart("Torso", pilotVisualRoot, new Vector3(0f, 1.12f, 0f), new Vector3(0.40f, 0.52f, 0.24f), suitMat);
            CreateBodyPart("Pack", pilotVisualRoot, new Vector3(0f, 1.16f, -0.15f), new Vector3(0.30f, 0.42f, 0.14f), seatMat);
            CreateBodyPart("Helmet", pilotVisualRoot, new Vector3(0f, 1.56f, 0f), new Vector3(0.24f, 0.26f, 0.26f), helmetMat, PrimitiveType.Sphere);
            CreateBodyPart("Visor", pilotVisualRoot, new Vector3(0f, 1.57f, 0.10f), new Vector3(0.18f, 0.10f, 0.08f), new Material(lit) { color = new Color(0.08f, 0.10f, 0.12f, 1f) }, PrimitiveType.Cube);
            CreateBodyPart("OxyHose", pilotVisualRoot, new Vector3(0f, 1.44f, 0.12f), new Vector3(0.05f, 0.16f, 0.05f), cordMat);

            leftShoulderAnchor = new GameObject("LeftShoulderAnchor").transform;
            leftShoulderAnchor.SetParent(pilotVisualRoot, false);
            leftShoulderAnchor.localPosition = new Vector3(-0.20f, 1.38f, 0f);

            rightShoulderAnchor = new GameObject("RightShoulderAnchor").transform;
            rightShoulderAnchor.SetParent(pilotVisualRoot, false);
            rightShoulderAnchor.localPosition = new Vector3(0.20f, 1.38f, 0f);

            leftArmPivot = CreateLimb("LeftArm", pilotVisualRoot, new Vector3(-0.26f, 1.34f, 0f), new Vector3(0.12f, 0.56f, 0.12f), suitMat);
            rightArmPivot = CreateLimb("RightArm", pilotVisualRoot, new Vector3(0.26f, 1.34f, 0f), new Vector3(0.12f, 0.56f, 0.12f), suitMat);
            leftLegPivot = CreateLimb("LeftLeg", pilotVisualRoot, new Vector3(-0.11f, 0.84f, 0f), new Vector3(0.15f, 0.82f, 0.15f), suitMat);
            rightLegPivot = CreateLimb("RightLeg", pilotVisualRoot, new Vector3(0.11f, 0.84f, 0f), new Vector3(0.15f, 0.82f, 0.15f), suitMat);

            // World-space PilotParachute (NOT parented to pilotProxy)
            if (pilotParachutePrefab != null)
            {
                pilotParachute = Instantiate(pilotParachutePrefab);
            }
            else
            {
                pilotParachute = BuildFallbackParachute(cordMat);
            }
            pilotParachute.Initialize(leftShoulderAnchor, rightShoulderAnchor);

            // Dedicated Ejection Camera
            var camGo = new GameObject("EjectionOrbitCamera");
            ejectCamera = camGo.AddComponent<UnityEngine.Camera>();
            ejectCamera.fieldOfView = 62f;
            ejectCamera.nearClipPlane = 0.3f;
            ejectCamera.farClipPlane = 25000f;
            ejectCamera.depth = 5f;
            camGo.SetActive(false);

            pilotProxy.SetActive(false);
        }

        private PilotParachute BuildFallbackParachute(Material cordMat)
        {
            var rigGo = new GameObject("PilotParachute");
            Mesh mainMesh = LoadAsset<Mesh>("Assets/_Game/VFX/DragChuteMesh.asset");
            Mesh pilotMesh = LoadAsset<Mesh>("Assets/_Game/VFX/PilotChuteMesh.asset");
            Material chuteMat = LoadAsset<Material>("Assets/_Game/VFX/Materials/DragChuteMat.mat") ?? cordMat;

            var mainGo = new GameObject("MainCanopy");
            mainGo.transform.SetParent(rigGo.transform, false);

            var visGo = new GameObject("Visual");
            visGo.transform.SetParent(mainGo.transform, false);
            visGo.transform.localPosition = new Vector3(0f, 0.25f, 0f);
            visGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            visGo.transform.localScale = new Vector3(1.95f, 1.95f, 0.38f);
            if (mainMesh != null) visGo.AddComponent<MeshFilter>().sharedMesh = mainMesh;
            var mainMr = visGo.AddComponent<MeshRenderer>();
            mainMr.sharedMaterial = chuteMat;

            var drogueGo = new GameObject("PilotDrogue");
            drogueGo.transform.SetParent(rigGo.transform, false);
            drogueGo.transform.localPosition = new Vector3(0f, 3.6f, 0f);
            drogueGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            drogueGo.transform.localScale = new Vector3(0.8f, 0.8f, 0.4f);
            if (pilotMesh != null) drogueGo.AddComponent<MeshFilter>().sharedMesh = pilotMesh;
            drogueGo.AddComponent<MeshRenderer>().sharedMaterial = chuteMat;

            var lines = new LineRenderer[10];
            Material lineMat = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard")) { color = new Color(0.88f, 0.88f, 0.90f, 1f) };
            for (int i = 0; i < 10; i++)
            {
                var lGo = new GameObject($"SuspensionLine_{i}");
                lGo.transform.SetParent(rigGo.transform, false);
                var lr = lGo.AddComponent<LineRenderer>();
                lr.positionCount = 2;
                lr.startWidth = 0.025f;
                lr.endWidth = 0.025f;
                lr.sharedMaterial = lineMat;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.useWorldSpace = true;
                lines[i] = lr;
            }

            var pc = rigGo.AddComponent<PilotParachute>();
            pc.ConfigureParts(drogueGo.transform, mainGo.transform, mainMr, lines);
            return pc;
        }

        private static Transform CreateLimb(string name, Transform parent, Vector3 pivotLocalPos, Vector3 size, Material mat)
        {
            var pivot = new GameObject(name).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = pivotLocalPos;
            CreateBodyPart(name + "_Mesh", pivot, new Vector3(0f, -size.y * 0.5f, 0f), size, mat);
            return pivot;
        }

        private static void CreateBodyPart(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, PrimitiveType prim = PrimitiveType.Capsule)
        {
            var go = GameObject.CreatePrimitive(prim);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            Destroy(go.GetComponent<Collider>());
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private static T LoadAsset<T>(string assetPath) where T : Object
        {
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<T>(assetPath);
#else
            return null;
#endif
        }
    }
}
