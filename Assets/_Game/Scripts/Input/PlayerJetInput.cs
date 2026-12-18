using System;
using JetCombat.Camera;
using JetCombat.Flight;
using JetCombat.Weapons;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Input
{
    /// <summary>
    /// Reads local player input from the Input System and forwards flight commands to the bound FlightController.
    /// Lives on the local client rig rather than the jet prefab so remote/AI jets never read local input.
    /// </summary>
    [DefaultExecutionOrder(-20)]
    public class PlayerJetInput : MonoBehaviour
    {
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private MouseAimController mouseAimController;
        [SerializeField] private JoystickFlightInputData joystickInputSettings;
        [SerializeField] private CombinedFlightInput combinedFlightInput;
        private IFlightInput flightInput;
        [SerializeField] private bool invertPitch;
        [SerializeField] private bool mouseAimEnabled;
        [Tooltip("Time in seconds to ramp stick inputs (pitch, roll, yaw) from 0 to 1 so torque never steps.")]
        [SerializeField, Min(0f)] private float stickInputRampTime = 0.1f;
        [SerializeField, Range(0.05f, 0.5f)] private float manualLockControlScale = 0.25f;
        [SerializeField, Min(0.2f)] private float manualPointerSensitivity = 1.0f;

        private FlightController boundJet;
        private UnityEngine.Camera aimCamera;
        private InputActionMap flightMap;
        private InputAction pitchAction;
        private InputAction rollAction;
        private InputAction yawAction;
        private InputAction throttleAction;
        private InputAction afterburnerAction;
        private InputAction pitchTrimAction;
        private InputAction airbrakeAction;
        private InputAction dragChuteAction;
        private InputAction flapsUpAction;
        private InputAction flapsDownAction;
        private InputAction gearAction;
        private InputAction cameraAction;
        private InputAction fireAction;
        private InputAction missileAction;
        private InputAction cycleSecondaryAction;
        private InputAction toggleSeekerModeAction;
        private InputAction toggleLockSystemAction;
        private InputAction toggleManualLockAction;
        private InputAction orbitCameraAction;
        private InputAction deployFlareAction;
        private InputAction deployChaffAction;
        private InputAction lookAction;
        private InputAction pointerPositionAction;
        private InputAction toggleMouseAimAction;

        private FlapSetting requestedFlaps = FlapSetting.Up;
        private bool afterburnerToggled;
        private bool suppressMouseAim;
        private bool inputBlocked;
        private float smoothedPitch;
        private float smoothedRoll;
        private float smoothedYaw;
        private HardpointController[] hardpoints = Array.Empty<HardpointController>();
        private Rigidbody boundRb;
        private MissileSeeker boundSeeker;
        private RadarSeeker boundRadarSeeker;
        private FlareDispenser boundFlares;
        private ChaffDispenser boundChaff;
        private SecondaryWeaponCategory selectedCategory = SecondaryWeaponCategory.None;
        private MissileSeekerMode selectedSeekerMode = MissileSeekerMode.Heat;
        private bool lockSystemEnabled = true;
        private bool manualLockModeActive;
        private Vector2 manualPointerScreenPos;
        private TargetingCameraController targetingCamera;
        private CameraModeController cameraModeController;
        private int lastFiredHardpointIndex = -1;
        private bool rmbHeld;
        private float rmbDownTime;
        private float rmbAccumMovePx;
        private bool weaponDisplayInitialized;
        private SecondaryWeaponCategory lastWeaponDisplayCategory;
        private MissileSeekerMode lastWeaponDisplaySeeker;
        private HardpointWeaponType lastWeaponDisplayType;
        private int lastWeaponDisplayCount = -1;

        public SecondaryWeaponCategory SelectedCategory => selectedCategory;
        public InputActionAsset InputActions => inputActions;
        public MissileSeekerMode SelectedSeekerMode => selectedSeekerMode;
        public bool LockSystemEnabled => lockSystemEnabled;
        public bool ManualLockModeActive => manualLockModeActive;
        public LockAcquisitionMode LockMode => manualLockModeActive ? LockAcquisitionMode.Manual : LockAcquisitionMode.Auto;
        public Vector2 ManualPointerScreenPosition => manualPointerScreenPos;
        public FlightController BoundJet => boundJet;
        public Rigidbody BoundRigidbody => boundRb;

        public HardpointWeaponType SelectedSecondaryType => selectedCategory switch
        {
            SecondaryWeaponCategory.Missile => selectedSeekerMode == MissileSeekerMode.Radar
                ? HardpointWeaponType.RadarMissile
                : HardpointWeaponType.HeatSeekingMissile,
            SecondaryWeaponCategory.Rocket => HardpointWeaponType.RocketPod,
            SecondaryWeaponCategory.Bomb => HardpointWeaponType.Bomb,
            _ => HardpointWeaponType.Empty
        };

        public int GetRemainingCategoryCount(SecondaryWeaponCategory category)
        {
            return category switch
            {
                SecondaryWeaponCategory.Missile =>
                    GetRemainingSecondaryCount(HardpointWeaponType.HeatSeekingMissile) +
                    GetRemainingSecondaryCount(HardpointWeaponType.RadarMissile),
                SecondaryWeaponCategory.Rocket => GetRemainingSecondaryCount(HardpointWeaponType.RocketPod),
                SecondaryWeaponCategory.Bomb => GetRemainingSecondaryCount(HardpointWeaponType.Bomb),
                _ => 0
            };
        }

        public int GetRemainingSecondaryCount(HardpointWeaponType type)
        {
            int total = 0;
            for (int i = 0; i < hardpoints.Length; i++)
            {
                if (hardpoints[i] != null && hardpoints[i].WeaponType == type)
                {
                    total += hardpoints[i].RemainingOrdnance;
                }
            }
            return total;
        }

        public event Action OnEjectPressed;

        private float ejectKeyHoldTimer;
        private float ejectJoyHoldTimer;
        private bool ejectTriggeredThisHold;

        public bool MouseAimEnabled => mouseAimEnabled;
        public CombinedFlightInput CombinedFlightInput => combinedFlightInput;
        public JoystickFlightInputData JoystickInputSettings => joystickInputSettings;
        public bool IsFireHeld => !inputBlocked && ((fireAction != null && fireAction.IsPressed()) ||
            (combinedFlightInput != null && combinedFlightInput.IsButtonPressed(JoystickButtonAction.Fire)));
        public Vector2 MouseAimScreenPosition => mouseAimController != null
            ? mouseAimController.AimScreenPosition
            : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        public event Action OnCameraToggleRequested;
        public event Action OnFirePressed;
        public event Action OnMissilePressed;
        public event Action<bool> OnMouseAimChanged;

        private void Awake()
        {
            if (combinedFlightInput == null)
                combinedFlightInput = GetComponent<CombinedFlightInput>() ?? gameObject.AddComponent<CombinedFlightInput>();
            if (joystickInputSettings == null)
                joystickInputSettings = Resources.Load<JoystickFlightInputData>("JoystickFlightInputData");
            combinedFlightInput.Configure(joystickInputSettings);
            flightInput = combinedFlightInput;

            if (mouseAimController == null)
            {
                mouseAimController = GetComponent<MouseAimController>();
            }

            if (inputActions == null)
            {
                Debug.LogWarning($"{nameof(PlayerJetInput)} on {name} has no InputActionAsset assigned.", this);
                return;
            }

            flightMap = inputActions.FindActionMap("Flight", true);
            pitchAction = flightMap.FindAction("Pitch", true);
            rollAction = flightMap.FindAction("Roll", true);
            yawAction = flightMap.FindAction("Yaw", true);
            throttleAction = flightMap.FindAction("Throttle", true);
            afterburnerAction = flightMap.FindAction("Afterburner", false);
            pitchTrimAction = flightMap.FindAction("PitchTrim", false);
            airbrakeAction = flightMap.FindAction("Airbrake", true);
            dragChuteAction = flightMap.FindAction("DragChute", false);
            flapsUpAction = flightMap.FindAction("FlapsUp", false);
            flapsDownAction = flightMap.FindAction("FlapsDown", false);
            gearAction = flightMap.FindAction("Gear", true);
            cameraAction = flightMap.FindAction("Camera", true);
            fireAction = flightMap.FindAction("Fire", true);
            missileAction = flightMap.FindAction("Missile", true);
            cycleSecondaryAction = flightMap.FindAction("CycleSecondary", false);
            toggleSeekerModeAction = flightMap.FindAction("ToggleSeekerMode", false);
            toggleLockSystemAction = flightMap.FindAction("ToggleLockSystem", false);
            toggleManualLockAction = flightMap.FindAction("ToggleManualLockCamera", false);
            orbitCameraAction = flightMap.FindAction("OrbitCamera", false);
            deployFlareAction = flightMap.FindAction("DeployFlare", false);
            deployChaffAction = flightMap.FindAction("DeployChaff", false);
            lookAction = flightMap.FindAction("Look", false);
            pointerPositionAction = flightMap.FindAction("PointerPosition", false);
            toggleMouseAimAction = flightMap.FindAction("ToggleMouseAim", false);
        }

        private void OnEnable()
        {
            if (flightMap == null) return;

            if (flapsUpAction != null) flapsUpAction.performed += HandleFlapsUpPerformed;
            if (flapsDownAction != null) flapsDownAction.performed += HandleFlapsDownPerformed;
            if (afterburnerAction != null) afterburnerAction.performed += HandleAfterburnerPerformed;
            if (dragChuteAction != null) dragChuteAction.performed += HandleDragChutePerformed;
            gearAction.performed += HandleGearPerformed;
            cameraAction.performed += HandleCameraPerformed;
            fireAction.performed += HandleFirePerformed;
            missileAction.performed += HandleMissilePerformed;
            if (cycleSecondaryAction != null) cycleSecondaryAction.performed += HandleCycleSecondaryPerformed;
            if (toggleSeekerModeAction != null) toggleSeekerModeAction.performed += HandleToggleSeekerModePerformed;
            if (toggleLockSystemAction != null) toggleLockSystemAction.performed += HandleToggleLockSystemPerformed;
            if (toggleManualLockAction != null) toggleManualLockAction.performed += HandleToggleManualLockPerformed;
            if (deployFlareAction != null) deployFlareAction.performed += HandleDeployFlarePerformed;
            if (deployChaffAction != null) deployChaffAction.performed += HandleDeployChaffPerformed;
            if (toggleMouseAimAction != null)
            {
                toggleMouseAimAction.performed += HandleToggleMouseAim;
            }

            flightMap.Enable();
            if (cameraAction == null)
            {
                Debug.LogError("Camera input action is missing from the Flight map.");
            }
            else
            {
                Debug.Log($"Camera input action enabled: {cameraAction.enabled}, bindings: {cameraAction.bindings.Count}");
            }
        }

        private void OnDisable()
        {
            if (flightMap == null) return;

            if (flapsUpAction != null) flapsUpAction.performed -= HandleFlapsUpPerformed;
            if (flapsDownAction != null) flapsDownAction.performed -= HandleFlapsDownPerformed;
            if (afterburnerAction != null) afterburnerAction.performed -= HandleAfterburnerPerformed;
            if (dragChuteAction != null) dragChuteAction.performed -= HandleDragChutePerformed;
            gearAction.performed -= HandleGearPerformed;
            cameraAction.performed -= HandleCameraPerformed;
            fireAction.performed -= HandleFirePerformed;
            missileAction.performed -= HandleMissilePerformed;
            if (cycleSecondaryAction != null) cycleSecondaryAction.performed -= HandleCycleSecondaryPerformed;
            if (toggleSeekerModeAction != null) toggleSeekerModeAction.performed -= HandleToggleSeekerModePerformed;
            if (toggleLockSystemAction != null) toggleLockSystemAction.performed -= HandleToggleLockSystemPerformed;
            if (toggleManualLockAction != null) toggleManualLockAction.performed -= HandleToggleManualLockPerformed;
            if (deployFlareAction != null) deployFlareAction.performed -= HandleDeployFlarePerformed;
            if (deployChaffAction != null) deployChaffAction.performed -= HandleDeployChaffPerformed;
            if (toggleMouseAimAction != null)
            {
                toggleMouseAimAction.performed -= HandleToggleMouseAim;
            }

            flightMap.Disable();
        }

        public void Bind(FlightController jet, UnityEngine.Camera cameraForAim)
        {
            if (boundJet != null)
            {
                boundJet.OnFlapChangeRefused -= HandleFlapRefused;
            }

            boundJet = jet;
            boundRb = jet != null ? jet.GetComponent<Rigidbody>() : null;
            boundSeeker = jet != null ? jet.GetComponent<MissileSeeker>() : null;
            boundRadarSeeker = jet != null ? jet.GetComponent<RadarSeeker>() : null;
            boundFlares = jet != null ? jet.GetComponent<FlareDispenser>() : null;
            boundChaff = jet != null ? jet.GetComponent<ChaffDispenser>() : null;
            aimCamera = cameraForAim;
            requestedFlaps = jet != null ? jet.CurrentFlapSetting : FlapSetting.Up;
            hardpoints = jet != null ? jet.GetComponentsInChildren<HardpointController>(true) : Array.Empty<HardpointController>();
            SelectFirstAvailableSecondary();
            UpdateSeekerActiveState();

            if (boundJet != null)
            {
                boundJet.OnFlapChangeRefused += HandleFlapRefused;
            }
        }

        public void Unbind()
        {
            if (boundJet != null)
            {
                boundJet.OnFlapChangeRefused -= HandleFlapRefused;
            }
            boundJet = null;
            boundRb = null;
            if (boundSeeker != null) boundSeeker.SetSeekerActive(false);
            if (boundRadarSeeker != null) boundRadarSeeker.SetRadarActive(false);
            boundSeeker = null;
            boundRadarSeeker = null;
            boundFlares = null;
            boundChaff = null;
            aimCamera = null;
            hardpoints = Array.Empty<HardpointController>();
            selectedCategory = SecondaryWeaponCategory.None;
            selectedSeekerMode = MissileSeekerMode.Heat;
            SetManualLockMode(false);
            lastFiredHardpointIndex = -1;
        }

        public void BindTargetingCamera(TargetingCameraController camCtrl)
        {
            targetingCamera = camCtrl;
            if (targetingCamera != null) targetingCamera.SetTargetingActive(manualLockModeActive);
        }

        public void BindCameraModeController(CameraModeController controller)
        {
            cameraModeController = controller;
        }

        public void SetManualLockMode(bool active)
        {
            if (manualLockModeActive == active) return;
            manualLockModeActive = active;
            if (manualLockModeActive)
            {
                lockSystemEnabled = true;
                manualPointerScreenPos = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            }
            SetSuppressMouseAim(manualLockModeActive);
            if (cameraModeController != null)
                cameraModeController.SetMode(manualLockModeActive ? CameraMode.Targeting : CameraMode.External);
            if (targetingCamera != null) targetingCamera.SetTargetingActive(manualLockModeActive);
            UpdateSeekerActiveState();
        }

        private void UpdateSeekerActiveState()
        {
            HardpointController sample = FindNextHardpointForType(SelectedSecondaryType);
            bool isMissileCategory = selectedCategory == SecondaryWeaponCategory.Missile && lockSystemEnabled;
            bool isHeat = isMissileCategory && selectedSeekerMode == MissileSeekerMode.Heat && sample != null && sample.IsHeatSeekingMissile;
            bool isRadar = isMissileCategory && selectedSeekerMode == MissileSeekerMode.Radar && sample != null && sample.IsRadarGuidedMissile;

            if (boundSeeker != null)
            {
                if (isHeat && sample.SlotMissileData != null)
                {
                    boundSeeker.SetMissileData(sample.SlotMissileData);
                }
                boundSeeker.SetLockMode(LockMode);
                boundSeeker.SetSeekerActive(isHeat);
            }

            if (boundRadarSeeker != null)
            {
                if (isRadar && sample.SlotMissileData != null)
                {
                    boundRadarSeeker.SetMissileData(sample.SlotMissileData);
                }
                boundRadarSeeker.SetLockMode(LockMode);
                boundRadarSeeker.SetRadarActive(isRadar);
            }
        }

        private void SelectFirstAvailableSecondary()
        {
            selectedCategory = SecondaryWeaponCategory.None;
            lastFiredHardpointIndex = -1;

            if (GetRemainingSecondaryCount(HardpointWeaponType.HeatSeekingMissile) > 0)
            {
                selectedCategory = SecondaryWeaponCategory.Missile;
                selectedSeekerMode = MissileSeekerMode.Heat;
                return;
            }
            if (GetRemainingSecondaryCount(HardpointWeaponType.RadarMissile) > 0)
            {
                selectedCategory = SecondaryWeaponCategory.Missile;
                selectedSeekerMode = MissileSeekerMode.Radar;
                return;
            }
            if (GetRemainingSecondaryCount(HardpointWeaponType.RocketPod) > 0)
            {
                selectedCategory = SecondaryWeaponCategory.Rocket;
                return;
            }
            if (GetRemainingSecondaryCount(HardpointWeaponType.Bomb) > 0)
            {
                selectedCategory = SecondaryWeaponCategory.Bomb;
            }
        }

        private HardpointController FindNextHardpointForType(HardpointWeaponType type)
        {
            if (type == HardpointWeaponType.Empty || hardpoints.Length == 0) return null;

            bool preferOppositeSide = lastFiredHardpointIndex >= 0;
            bool lastWasRight = preferOppositeSide && (lastFiredHardpointIndex % 2) == 0;

            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < hardpoints.Length; i++)
                {
                    var hp = hardpoints[i];
                    if (hp == null || hp.WeaponType != type || !hp.CanFireSecondary) continue;
                    bool isRight = (hp.HardpointIndex % 2) == 0;
                    if (pass == 0 && preferOppositeSide && isRight == lastWasRight) continue;
                    return hp;
                }
            }
            return null;
        }

        private void HandleFlapRefused(string _)
        {
            if (boundJet != null)
            {
                requestedFlaps = boundJet.CurrentFlapSetting;
            }
        }

        public void SetSuppressMouseAim(bool suppress)
        {
            suppressMouseAim = suppress;
        }

        public void SetInputBlocked(bool blocked)
        {
            inputBlocked = blocked;
            if (blocked && boundJet != null)
            {
                smoothedPitch = 0f;
                smoothedRoll = 0f;
                smoothedYaw = 0f;
                boundJet.SetControlInput(new FlightControlInput
                {
                    Flaps = requestedFlaps,
                    Afterburner = afterburnerToggled
                });
            }
        }

        public void SetMouseAimEnabled(bool enabled)
        {
            if (mouseAimEnabled == enabled) return;
            mouseAimEnabled = enabled;
            if (mouseAimEnabled && mouseAimController != null)
            {
                mouseAimController.ResetAimMarker();
            }
            OnMouseAimChanged?.Invoke(mouseAimEnabled);
        }

        private void UpdateEjectInput()
        {
            Key ejectKey = JetCombat.Settings.GameSettingsStore.EjectKey;
            bool keyHeld = Keyboard.current != null && Keyboard.current[ejectKey].isPressed;
            if (keyHeld)
            {
                if (!ejectTriggeredThisHold)
                {
                    ejectKeyHoldTimer += Time.unscaledDeltaTime;
                    JetCombat.UI.MissionHUD.SetEjectHoldProgress(ejectKeyHoldTimer / 0.5f, ejectKey.ToString().ToUpperInvariant());
                    if (ejectKeyHoldTimer >= 0.5f)
                    {
                        ejectTriggeredThisHold = true;
                        JetCombat.UI.MissionHUD.SetEjectHoldProgress(0f, "");
                        OnEjectPressed?.Invoke();
                    }
                }
            }
            else
            {
                if (ejectKeyHoldTimer > 0f)
                {
                    ejectKeyHoldTimer = 0f;
                    JetCombat.UI.MissionHUD.SetEjectHoldProgress(0f, "");
                }
                ejectTriggeredThisHold = false;
            }

            var joy = Joystick.current;
            if (joy != null)
            {
                var btn = joy.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("button4");
                if (btn != null && btn.isPressed)
                {
                    ejectJoyHoldTimer += Time.unscaledDeltaTime;
                    if (!keyHeld) JetCombat.UI.MissionHUD.SetEjectHoldProgress(ejectJoyHoldTimer / 0.5f, "JOY 4");
                    if (ejectJoyHoldTimer >= 0.5f)
                    {
                        ejectJoyHoldTimer = -10f;
                        JetCombat.UI.MissionHUD.SetEjectHoldProgress(0f, "");
                        OnEjectPressed?.Invoke();
                    }
                }
                else
                {
                    ejectJoyHoldTimer = 0f;
                }
            }
        }

        private Vector2 pendingMouseDelta;

        private void Update()
        {
            var hotas = ArduinoHOTAS.Instance;
            if (hotas != null)
            {
                UpdateHotasTelemetry(hotas);
            }

            if (flightMap == null || boundJet == null || inputBlocked) return;

            if (combinedFlightInput != null)
            {
                if (combinedFlightInput.WasButtonPressedThisFrame(JoystickButtonAction.FlapsUp)) HandleFlapsUpPerformed(default);
                if (combinedFlightInput.WasButtonPressedThisFrame(JoystickButtonAction.FlapsDown)) HandleFlapsDownPerformed(default);
                if (combinedFlightInput.WasButtonPressedThisFrame(JoystickButtonAction.Gear)) HandleGearPerformed(default);
                if (combinedFlightInput.WasButtonPressedThisFrame(JoystickButtonAction.Fire)) HandleFirePerformed(default);
                if (combinedFlightInput.WasButtonPressedThisFrame(JoystickButtonAction.SecondaryWeapon)) HandleMissilePerformed(default);
                if (combinedFlightInput.WasButtonPressedThisFrame(JoystickButtonAction.Flare)) HandleDeployFlarePerformed(default);
                if (combinedFlightInput.WasButtonPressedThisFrame(JoystickButtonAction.Chaff)) HandleDeployChaffPerformed(default);
            }

            if (hotas != null && hotas.Connected && hotas.ButtonDown)
            {
                FireSelectedSecondary();
            }

            UpdateEjectInput();

            if (manualLockModeActive)
            {
                Vector2 pointerDelta = Vector2.zero;
                if (lookAction != null)
                {
                    pointerDelta += lookAction.ReadValue<Vector2>() * manualPointerSensitivity;
                }
                if (combinedFlightInput != null)
                    pointerDelta += combinedFlightInput.ReadPointerDelta(Time.unscaledDeltaTime);
                manualPointerScreenPos += pointerDelta;
                manualPointerScreenPos.x = Mathf.Clamp(manualPointerScreenPos.x, 16f, Mathf.Max(16f, Screen.width - 16f));
                manualPointerScreenPos.y = Mathf.Clamp(manualPointerScreenPos.y, 16f, Mathf.Max(16f, Screen.height - 16f));
            }
            else if (mouseAimEnabled && !suppressMouseAim && lookAction != null)
            {
                pendingMouseDelta += lookAction.ReadValue<Vector2>();
                if (combinedFlightInput != null)
                    pendingMouseDelta += combinedFlightInput.ReadPointerDelta(Time.unscaledDeltaTime);
            }
            else
            {
                pendingMouseDelta = Vector2.zero;
            }

            if (aimCamera != null && lockSystemEnabled)
            {
                Vector2 aimPt = manualLockModeActive
                    ? manualPointerScreenPos
                    : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                Ray aimRay = aimCamera.ScreenPointToRay(aimPt);
                if (boundSeeker != null)
                {
                    boundSeeker.SetAimCamera(aimCamera);
                    boundSeeker.SetAimRay(aimRay.origin, aimRay.direction);
                }
                if (boundRadarSeeker != null)
                {
                    boundRadarSeeker.SetAimCamera(aimCamera);
                    boundRadarSeeker.SetAimRay(aimRay.origin, aimRay.direction);
                }
            }

            if (orbitCameraAction != null)
            {
                if (orbitCameraAction.WasPressedThisFrame())
                {
                    rmbHeld = true;
                    rmbDownTime = Time.unscaledTime;
                    rmbAccumMovePx = 0f;
                }
                else if (rmbHeld && lookAction != null)
                {
                    rmbAccumMovePx += lookAction.ReadValue<Vector2>().magnitude;
                }

                if (rmbHeld && orbitCameraAction.WasReleasedThisFrame())
                {
                    rmbHeld = false;
                    if (Time.unscaledTime - rmbDownTime <= 0.22f && rmbAccumMovePx <= 10f)
                    {
                        if (boundSeeker != null) boundSeeker.ReleaseLock();
                        if (boundRadarSeeker != null) boundRadarSeeker.ReleaseLock();
                    }
                }
            }
        }

        public void ResetJoystickCalibration()
        {
            if (combinedFlightInput != null) combinedFlightInput.ResetCalibration();
        }

        private void UpdateHotasTelemetry(ArduinoHOTAS hotas)
        {
            if (hotas == null || boundJet == null) return;
            var liveState = JetCombat.Missions.MissionManager.LiveState;
            if (Time.timeScale <= 0.01f || inputBlocked ||
                (liveState != JetCombat.Missions.MissionState.Active &&
                 liveState != JetCombat.Missions.MissionState.FreeFly))
            {
                hotas.lcdLine1 = "   MACH ZERO    ";
                hotas.lcdLine2 = Time.timeScale <= 0.01f ? "     PAUSED     " : "     STANDBY    ";
                hotas.digit = '-';
                weaponDisplayInitialized = false;
                return;
            }
            int speedKts = Mathf.RoundToInt(boundJet.Speed * 1.94384f);
            int altFt = Mathf.RoundToInt(boundJet.Altitude * 3.28084f);

            hotas.lcdLine1 = $"SPD{speedKts,4} ALT{altFt,6}";
            HardpointWeaponType selectedType = SelectedSecondaryType;
            int selectedCount = selectedType == HardpointWeaponType.Empty
                ? 0
                : GetRemainingDisplayCount(selectedType);
            if (!weaponDisplayInitialized || selectedType != lastWeaponDisplayType ||
                selectedCategory != lastWeaponDisplayCategory || selectedSeekerMode != lastWeaponDisplaySeeker ||
                selectedCount != lastWeaponDisplayCount)
            {
                string label = selectedType switch
                {
                    HardpointWeaponType.HeatSeekingMissile => "WPN HEAT",
                    HardpointWeaponType.RadarMissile => "WPN RADAR",
                    HardpointWeaponType.RocketPod => "WPN ROCKET",
                    HardpointWeaponType.Bomb => "WPN BOMB",
                    _ => "WPN NONE"
                };
                hotas.lcdLine2 = label;
                hotas.digit = selectedType == HardpointWeaponType.Empty
                    ? '-'
                    : (char)('0' + Mathf.Clamp(selectedCount, 0, 9));
                weaponDisplayInitialized = true;
                lastWeaponDisplayType = selectedType;
                lastWeaponDisplayCategory = selectedCategory;
                lastWeaponDisplaySeeker = selectedSeekerMode;
                lastWeaponDisplayCount = selectedCount;
            }
        }

        private int GetRemainingDisplayCount(HardpointWeaponType type)
        {
            int total = 0;
            for (int i = 0; i < hardpoints.Length; i++)
            {
                HardpointController hp = hardpoints[i];
                if (hp == null) continue;
                bool match = type == HardpointWeaponType.HeatSeekingMissile
                    ? hp.IsHeatSeekingMissile
                    : type == HardpointWeaponType.RadarMissile
                        ? hp.IsRadarGuidedMissile
                        : hp.WeaponType == type;
                if (match) total += hp.RemainingOrdnance;
            }
            return total;
        }

        private void FixedUpdate()
        {
            if (flightMap == null || boundJet == null || inputBlocked) return;

            float dt = Time.fixedDeltaTime;
            var hotas = ArduinoHOTAS.Instance;
            float keyPitch = pitchAction.ReadValue<float>();
            if (invertPitch) keyPitch = -keyPitch;
            float keyRoll = rollAction.ReadValue<float>();
            float keyYaw = yawAction.ReadValue<float>();

            float rampRate = stickInputRampTime > 0.001f ? dt / stickInputRampTime : 100f;
            smoothedPitch = Mathf.MoveTowards(smoothedPitch, keyPitch, rampRate);
            smoothedRoll = Mathf.MoveTowards(smoothedRoll, keyRoll, rampRate);
            smoothedYaw = Mathf.MoveTowards(smoothedYaw, keyYaw, rampRate);

            float outPitch = smoothedPitch;
            float outRoll = smoothedRoll;
            float outYaw = smoothedYaw;

            if (manualLockModeActive)
            {
                outPitch *= manualLockControlScale;
                outRoll *= manualLockControlScale;
                outYaw *= manualLockControlScale;
            }
            else if (mouseAimEnabled && !suppressMouseAim && mouseAimController != null && aimCamera != null)
            {
                Vector2 delta = pendingMouseDelta;
                pendingMouseDelta = Vector2.zero;
                mouseAimController.ComputeSteering(boundJet, boundRb, delta, aimCamera, dt, out float mPitch, out float mRoll, out float mYaw);

                if (Mathf.Abs(keyPitch) < 0.05f) outPitch = mPitch;
                if (Mathf.Abs(keyRoll) < 0.05f) outRoll = mRoll;
                if (Mathf.Abs(keyYaw) < 0.05f) outYaw = mYaw;
            }

            FlightControlInput controlInput = new FlightControlInput
            {
                Pitch = outPitch,
                Roll = outRoll,
                Yaw = outYaw,
                ThrottleDelta = throttleAction.ReadValue<float>(),
                HasAbsoluteThrottle = false,
                AbsoluteThrottle = 0f,
                Afterburner = afterburnerToggled,
                TrimDelta = pitchTrimAction != null ? pitchTrimAction.ReadValue<float>() : 0f,
                Airbrake = airbrakeAction.IsPressed(),
                Flaps = requestedFlaps
            };

            if (flightInput != null)
                controlInput = flightInput.Combine(
                    controlInput,
                    boundJet.Data != null ? boundJet.Data.throttleResponseRate : 0.6f);

            if (manualLockModeActive)
            {
                controlInput.Pitch = Mathf.Clamp(controlInput.Pitch, -manualLockControlScale, manualLockControlScale);
                controlInput.Roll = Mathf.Clamp(controlInput.Roll, -manualLockControlScale, manualLockControlScale);
                controlInput.Yaw = Mathf.Clamp(controlInput.Yaw, -manualLockControlScale, manualLockControlScale);
            }

            boundJet.SetControlInput(controlInput);
        }

        private void HandleAfterburnerPerformed(InputAction.CallbackContext ctx)
        {
            afterburnerToggled = !afterburnerToggled;
        }

        private void HandleDragChutePerformed(InputAction.CallbackContext ctx)
        {
            if (boundJet != null)
            {
                boundJet.ToggleDragChute();
            }
        }

        private void HandleFlapsUpPerformed(InputAction.CallbackContext ctx)
        {
            if (boundJet == null) return;
            int current = (int)boundJet.CurrentFlapSetting;
            requestedFlaps = (FlapSetting)((current + 3) % 4);
            SendImmediateFlapInput();
        }

        private void HandleFlapsDownPerformed(InputAction.CallbackContext ctx)
        {
            if (boundJet == null) return;
            int current = (int)boundJet.CurrentFlapSetting;
            requestedFlaps = (FlapSetting)((current + 1) % 4);
            SendImmediateFlapInput();
        }

        private void SendImmediateFlapInput()
        {
            FlightControlInput immediate = new FlightControlInput
            {
                Pitch = smoothedPitch,
                Roll = smoothedRoll,
                Yaw = smoothedYaw,
                ThrottleDelta = throttleAction.ReadValue<float>(),
                Afterburner = afterburnerToggled,
                TrimDelta = pitchTrimAction != null ? pitchTrimAction.ReadValue<float>() : 0f,
                Airbrake = airbrakeAction.IsPressed(),
                Flaps = requestedFlaps
            };
            boundJet.SetControlInput(immediate);
        }

        private void HandleGearPerformed(InputAction.CallbackContext ctx)
        {
            if (boundJet != null)
            {
                boundJet.ToggleGear();
            }
        }

        private void HandleCameraPerformed(InputAction.CallbackContext ctx)
        {
            Debug.Log($"Camera-switch input fired: {ctx.control?.path ?? "unknown"}; action enabled={cameraAction != null && cameraAction.enabled}");
            OnCameraToggleRequested?.Invoke();
        }

        private void HandleFirePerformed(InputAction.CallbackContext ctx)
        {
            OnFirePressed?.Invoke();
        }

        private void HandleMissilePerformed(InputAction.CallbackContext ctx)
        {
            FireSelectedSecondary();
        }

        private void FireSelectedSecondary()
        {
            if (inputBlocked || boundJet == null || hardpoints.Length == 0)
            {
                Debug.Log("Secondary: none");
                OnMissilePressed?.Invoke();
                return;
            }

            HardpointController hp = FindNextHardpointForType(SelectedSecondaryType);
            if (hp == null)
            {
                if (selectedCategory == SecondaryWeaponCategory.Missile)
                {
                    var altMode = selectedSeekerMode == MissileSeekerMode.Heat
                        ? MissileSeekerMode.Radar
                        : MissileSeekerMode.Heat;
                    var altType = altMode == MissileSeekerMode.Radar
                        ? HardpointWeaponType.RadarMissile
                        : HardpointWeaponType.HeatSeekingMissile;
                    if (GetRemainingSecondaryCount(altType) > 0)
                    {
                        selectedSeekerMode = altMode;
                        UpdateSeekerActiveState();
                        hp = FindNextHardpointForType(SelectedSecondaryType);
                    }
                }
                if (hp == null)
                {
                    SelectFirstAvailableSecondary();
                    hp = FindNextHardpointForType(SelectedSecondaryType);
                }
            }

            if (hp == null)
            {
                UpdateSeekerActiveState();
                Debug.Log("Secondary: none");
                OnMissilePressed?.Invoke();
                return;
            }

            Vector3 jetVel = boundRb != null ? boundRb.linearVelocity : Vector3.zero;
            HeatSource lockedIr = (hp.IsHeatSeekingMissile && boundSeeker != null && boundSeeker.HasLock)
                ? boundSeeker.LockedTarget
                : null;
            RadarTarget lockedRadar = (hp.IsRadarGuidedMissile && boundRadarSeeker != null && boundRadarSeeker.HasLock)
                ? boundRadarSeeker.LockedTarget
                : null;
            if (hp.TryFireOrdnance(jetVel, lockedIr, lockedRadar, hp.IsRadarGuidedMissile ? boundRadarSeeker : null))
            {
                lastFiredHardpointIndex = hp.HardpointIndex;
                if (FindNextHardpointForType(SelectedSecondaryType) == null)
                {
                    if (selectedCategory == SecondaryWeaponCategory.Missile)
                    {
                        var altType = selectedSeekerMode == MissileSeekerMode.Heat
                            ? HardpointWeaponType.RadarMissile
                            : HardpointWeaponType.HeatSeekingMissile;
                        if (GetRemainingSecondaryCount(altType) > 0)
                        {
                            selectedSeekerMode = selectedSeekerMode == MissileSeekerMode.Heat
                                ? MissileSeekerMode.Radar
                                : MissileSeekerMode.Heat;
                        }
                        else
                        {
                            SelectFirstAvailableSecondary();
                        }
                    }
                    else
                    {
                        SelectFirstAvailableSecondary();
                    }
                }
                UpdateSeekerActiveState();
            }
            OnMissilePressed?.Invoke();
        }

        private void HandleDeployFlarePerformed(InputAction.CallbackContext ctx)
        {
            if (inputBlocked || boundFlares == null) return;
            boundFlares.TryDeployFlare();
        }

        private void HandleDeployChaffPerformed(InputAction.CallbackContext ctx)
        {
            if (inputBlocked || boundChaff == null) return;
            boundChaff.TryDeployChaff();
        }

        private static readonly SecondaryWeaponCategory[] CategoryCycleOrder =
        {
            SecondaryWeaponCategory.Missile,
            SecondaryWeaponCategory.Rocket,
            SecondaryWeaponCategory.Bomb
        };

        private void HandleCycleSecondaryPerformed(InputAction.CallbackContext ctx)
        {
            if (hardpoints.Length == 0) return;

            int curIdx = Array.IndexOf(CategoryCycleOrder, selectedCategory);
            for (int step = 1; step <= CategoryCycleOrder.Length; step++)
            {
                var candCat = CategoryCycleOrder[(Mathf.Max(-1, curIdx) + step) % CategoryCycleOrder.Length];
                if (GetRemainingCategoryCount(candCat) > 0)
                {
                    selectedCategory = candCat;
                    lastFiredHardpointIndex = -1;
                    if (candCat == SecondaryWeaponCategory.Missile &&
                        GetRemainingSecondaryCount(SelectedSecondaryType) <= 0)
                    {
                        selectedSeekerMode = GetRemainingSecondaryCount(HardpointWeaponType.HeatSeekingMissile) > 0
                            ? MissileSeekerMode.Heat
                            : MissileSeekerMode.Radar;
                    }
                    UpdateSeekerActiveState();
                    return;
                }
            }
            selectedCategory = SecondaryWeaponCategory.None;
            UpdateSeekerActiveState();
        }

        private void HandleToggleSeekerModePerformed(InputAction.CallbackContext ctx)
        {
            if (inputBlocked || selectedCategory != SecondaryWeaponCategory.Missile) return;
            selectedSeekerMode = selectedSeekerMode == MissileSeekerMode.Heat
                ? MissileSeekerMode.Radar
                : MissileSeekerMode.Heat;
            lastFiredHardpointIndex = -1;
            if (boundSeeker != null) boundSeeker.ReleaseLock();
            if (boundRadarSeeker != null) boundRadarSeeker.ReleaseLock();
            UpdateSeekerActiveState();
        }

        private void HandleToggleLockSystemPerformed(InputAction.CallbackContext ctx)
        {
            if (inputBlocked) return;
            lockSystemEnabled = !lockSystemEnabled;
            if (!lockSystemEnabled)
            {
                if (boundSeeker != null) boundSeeker.ReleaseLock();
                if (boundRadarSeeker != null) boundRadarSeeker.ReleaseLock();
                if (manualLockModeActive) SetManualLockMode(false);
            }
            UpdateSeekerActiveState();
        }

        private void HandleToggleManualLockPerformed(InputAction.CallbackContext ctx)
        {
            if (inputBlocked) return;
            SetManualLockMode(!manualLockModeActive);
        }

        private void HandleToggleMouseAim(InputAction.CallbackContext ctx)
        {
            SetMouseAimEnabled(!mouseAimEnabled);
        }
    }
}
