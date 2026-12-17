using System.Text;
using JetCombat.Camera;
using JetCombat.Damage;
using JetCombat.Flight;
using JetCombat.Input;
using JetCombat.UI;
using JetCombat.Weapons;
using JetCombat.Enemies;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace JetCombat.Missions
{
    public enum MissionState
    {
        Select = 0,
        Active = 1,
        FreeFly = 2,
        Paused = 3,
        Settings = 4,
        Complete = 5,
        Failed = 6,
        ControllerSetup = 7
    }

    /// <summary>
    /// Manages Main Menu (MACH ZERO), Free Fly, Destroy & Timed Path missions,
    /// Esc Pause Menu, cursor/input/camera locking, HUD checklist updates, and stats/retry.
    /// Zero per-frame allocations.
    /// </summary>
    public class MissionManager : MonoBehaviour
    {
        [SerializeField] private MissionData[] missions;
        [SerializeField] private FlightController playerJet;
        [SerializeField] private PlayerJetInput playerInput;
        [SerializeField] private JetCameraController cameraController;
        [SerializeField] private HeadingTapeUI headingTapeUI;
        [SerializeField] private MissionHUD missionHUD;

        private DamageReceiver playerDamage;
        private Rigidbody playerRb;
        private CannonController playerCannon;
        private Vector3 playerSpawnPos;
        private Quaternion playerSpawnRot = Quaternion.identity;
        private Vector3 pausedLinearVel;
        private Vector3 pausedAngularVel;
        private float pausedThrottle;
        private bool hasPausedFlightSnapshot;
        private Transform landingThreshold;
        public Transform LandingThreshold => landingThreshold;
        public bool IsNearLandingThreshold(float maxDistanceMeters = 250f) =>
            landingThreshold != null && playerJet != null &&
            Vector3.Distance(playerJet.transform.position, landingThreshold.position) <= maxDistanceMeters;

        private TargetDrone[] sceneDrones = System.Array.Empty<TargetDrone>();
        private DamageReceiver[] droneDamage = System.Array.Empty<DamageReceiver>();
        private GroundTarget[] sceneGroundTargets = System.Array.Empty<GroundTarget>();
        private float[] lastGroundHealth = System.Array.Empty<float>();
        private MissionGate[] gatePool = new MissionGate[8];

        private MissionState currentState = MissionState.Select;
        private MissionState stateBeforePause = MissionState.FreeFly;
        private MissionState stateBeforeControllerSetup = MissionState.Settings;
        private MissionData activeMission;
        private int activeMissionIndex;
        private float elapsedTime;
        private float remainingTime;
        private int currentGateIndex;
        private int shotsFired;
        private int hitsLanded;
        private int lastCannonAmmo = -1;
        private int requiredAiCount;
        private int requiredGroundCount;

        public static MissionManager Instance { get; private set; }
        public static MissionState LiveState => Instance != null ? Instance.currentState : MissionState.FreeFly;
        public static MissionType? LiveMissionType => Instance != null && Instance.activeMission != null ? Instance.activeMission.missionType : null;
        public static string LiveModeLabel
        {
            get
            {
                if (Instance == null) return "FreeFly";
                return Instance.currentState switch
                {
                    MissionState.Active => Instance.activeMission != null ? $"Mission:{Instance.activeMission.missionType}" : "Mission",
                    MissionState.FreeFly => "FreeFly",
                    MissionState.Paused => "Paused",
                    _ => "Menu"
                };
            }
        }

        public MissionState CurrentState => currentState;
        public MissionData ActiveMission => activeMission;
        public int MissionCount => missions != null ? missions.Length : 0;
        public float ElapsedTime => elapsedTime;
        public float RemainingTime => remainingTime;
        public int CurrentGateIndex => currentGateIndex;
        public int TotalGates => activeMission != null && activeMission.gatePositions != null ? activeMission.gatePositions.Length : 0;
        public string FailReason { get; private set; } = string.Empty;

        public int TargetsDestroyed
        {
            get
            {
                int count = 0;
                for (int i = 0; i < requiredAiCount; i++)
                {
                    if (i < droneDamage.Length && droneDamage[i] != null && droneDamage[i].IsDestroyed) count++;
                }
                for (int i = 0; i < requiredGroundCount; i++)
                {
                    if (i < sceneGroundTargets.Length && sceneGroundTargets[i] != null && sceneGroundTargets[i].IsDestroyed) count++;
                }
                return count;
            }
        }

        public int TotalTargets => requiredAiCount + requiredGroundCount;

        public float AccuracyPercent => shotsFired > 0 ? Mathf.Clamp(100f * hitsLanded / shotsFired, 0f, 100f) : 0f;

        public float DamageTakenPercent
        {
            get
            {
                if (playerDamage == null) return 0f;
                float sum = 0f;
                sum += playerDamage.GetCondition(JetPartType.Fuselage);
                sum += playerDamage.GetCondition(JetPartType.Engine);
                sum += playerDamage.GetCondition(JetPartType.WingLeft);
                sum += playerDamage.GetCondition(JetPartType.WingRight);
                sum += playerDamage.GetCondition(JetPartType.Tail);
                return Mathf.Clamp((1f - sum / 5f) * 100f, 0f, 100f);
            }
        }

        public void RegisterGroundTarget(GroundTarget target)
        {
            if (target == null) return;
            for (int i = 0; i < sceneGroundTargets.Length; i++) if (sceneGroundTargets[i] == target) return;
            System.Array.Resize(ref sceneGroundTargets, sceneGroundTargets.Length + 1);
            System.Array.Resize(ref lastGroundHealth, sceneGroundTargets.Length);
            sceneGroundTargets[sceneGroundTargets.Length - 1] = target;
            lastGroundHealth[lastGroundHealth.Length - 1] = target.Health;
            if (activeMission != null && activeMission.missionType == MissionType.Destroy) requiredGroundCount++;
        }

        private void Awake()
        {
            Instance = this;
            if (playerJet == null)
            {
                var jets = FindObjectsByType<FlightController>();
                for (int i = 0; i < jets.Length; i++)
                {
                    if (jets[i] != null && jets[i].GetComponent<JetCombat.Weapons.AiJetPilot>() == null)
                    {
                        playerJet = jets[i];
                        break;
                    }
                }
            }
            if (playerInput == null) playerInput = FindAnyObjectByType<PlayerJetInput>();
            if (cameraController == null) cameraController = FindAnyObjectByType<JetCameraController>();
            if (headingTapeUI == null) headingTapeUI = FindAnyObjectByType<HeadingTapeUI>();
            if (missionHUD == null) missionHUD = FindAnyObjectByType<MissionHUD>();

            if (playerJet != null)
            {
                playerDamage = playerJet.GetComponent<DamageReceiver>();
                playerRb = playerJet.GetComponent<Rigidbody>();
                playerCannon = playerJet.GetComponent<CannonController>();

                GameObject airbase = GameObject.Find("Airbase_Main");
                if (airbase != null)
                {
                    Transform spawnPlayer = airbase.transform.Find("Spawn_NearBase");
                    if (spawnPlayer == null) spawnPlayer = airbase.transform.Find("Spawn_Player");
                    if (spawnPlayer != null)
                    {
                        Vector3 spawnPos = spawnPlayer.position;
                        spawnPos.y = Mathf.Max(spawnPos.y, -0.02f) + 0.90f;
                        Quaternion spawnRot = spawnPlayer.rotation;
                        playerJet.transform.SetPositionAndRotation(spawnPos, spawnRot);
                        if (playerRb != null)
                        {
                            playerRb.position = spawnPos;
                            playerRb.rotation = spawnRot;
                            playerRb.linearVelocity = Vector3.zero;
                            playerRb.angularVelocity = Vector3.zero;
                        }
                    }

                    landingThreshold = airbase.transform.Find("Landing_Threshold");
                    Transform zoneService = airbase.transform.Find("Zone_Service");
                    if (zoneService != null)
                    {
                        ServiceZone sz = FindAnyObjectByType<ServiceZone>();
                        if (sz != null) sz.transform.position = zoneService.position;
                    }
                }

                playerSpawnPos = playerJet.transform.position;
                playerSpawnRot = playerJet.transform.rotation;
            }

            sceneDrones = FindObjectsByType<TargetDrone>();
            droneDamage = new DamageReceiver[sceneDrones.Length];
            for (int i = 0; i < sceneDrones.Length; i++)
            {
                droneDamage[i] = sceneDrones[i] != null ? sceneDrones[i].GetComponent<DamageReceiver>() : null;
            }

            sceneGroundTargets = FindObjectsByType<GroundTarget>();
            lastGroundHealth = new float[sceneGroundTargets.Length];

            BuildGatePool();
        }

        private void Start()
        {
            if (missionHUD != null) missionHUD.Initialize(this, playerInput);

            if (GameSession.HasLaunchSelection)
            {
                var mode = GameSession.SelectedMode;
                GameSession.ClearLaunchSelection();
                if (mode == SinglePlayerModeType.DestroyMission) StartMission(0);
                else if (mode == SinglePlayerModeType.TimeTrials) StartMission(1);
                else StartFreeFly();
            }
            else
            {
                EnterMainMenu();
            }

            var es = EventSystem.current != null ? EventSystem.current : FindAnyObjectByType<EventSystem>();
            var uiMod = es != null ? es.GetComponent<InputSystemUIInputModule>() : null;
            var ray = missionHUD != null && missionHUD.MenuCanvas != null ? missionHUD.MenuCanvas.GetComponent<GraphicRaycaster>() : null;
            Debug.Log($"[MenuInit] EventSystem={(es != null)}, InputSystemUIInputModule={(uiMod != null)}, GraphicRaycaster={(ray != null)}, Cursor.lockState={Cursor.lockState}, Cursor.visible={Cursor.visible}");
        }

        private void OnEnable()
        {
            if (playerDamage != null) playerDamage.OnJetDestroyed += HandlePlayerDestroyed;
            if (playerInput != null) playerInput.OnMissilePressed += HandleMissileFired;
            for (int i = 0; i < droneDamage.Length; i++)
            {
                if (droneDamage[i] != null) droneDamage[i].OnPartDamaged += HandleTargetDamaged;
            }
        }

        private void OnDisable()
        {
            Time.timeScale = 1f;
            if (playerDamage != null) playerDamage.OnJetDestroyed -= HandlePlayerDestroyed;
            if (playerInput != null) playerInput.OnMissilePressed -= HandleMissileFired;
            for (int i = 0; i < droneDamage.Length; i++)
            {
                if (droneDamage[i] != null) droneDamage[i].OnPartDamaged -= HandleTargetDamaged;
            }
        }

        private void BuildGatePool()
        {
            var root = new GameObject("MissionGatesPool");
            for (int i = 0; i < gatePool.Length; i++)
            {
                var go = new GameObject($"MissionGate_{i + 1}");
                go.transform.SetParent(root.transform, false);
                gatePool[i] = go.AddComponent<MissionGate>();
                gatePool[i].SetState(MissionGateState.Hidden);
            }
        }

        private void ApplyMenuOpenState(bool menuOpen)
        {
            bool isPaused = currentState == MissionState.Paused ||
                            (currentState == MissionState.ControllerSetup &&
                             (stateBeforeControllerSetup == MissionState.Paused ||
                              stateBeforeControllerSetup == MissionState.Active ||
                              stateBeforeControllerSetup == MissionState.FreeFly));
            Time.timeScale = (menuOpen && isPaused) ? 0f : 1f;

            if (menuOpen)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                if (isPaused && !hasPausedFlightSnapshot && playerRb != null && playerJet != null)
                {
                    pausedLinearVel = playerRb.isKinematic ? Vector3.zero : playerRb.linearVelocity;
                    pausedAngularVel = playerRb.isKinematic ? Vector3.zero : playerRb.angularVelocity;
                    pausedThrottle = playerJet.Throttle;
                    hasPausedFlightSnapshot = true;
                }
                if (playerInput != null) playerInput.SetInputBlocked(true);
                if (cameraController != null) cameraController.enabled = false;
                if (!isPaused && playerRb != null)
                {
                    hasPausedFlightSnapshot = false;
                    if (!playerRb.isKinematic)
                    {
                        playerRb.linearVelocity = Vector3.zero;
                        playerRb.angularVelocity = Vector3.zero;
                    }
                    playerRb.isKinematic = true;
                }
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                if (playerRb != null && playerRb.isKinematic) playerRb.isKinematic = false;
                if (hasPausedFlightSnapshot && playerRb != null && playerJet != null)
                {
                    playerRb.linearVelocity = pausedLinearVel;
                    playerRb.angularVelocity = pausedAngularVel;
                    playerJet.RestoreThrottle(pausedThrottle);
                    hasPausedFlightSnapshot = false;
                }
                if (cameraController != null) cameraController.enabled = true;
                if (playerInput != null) playerInput.SetInputBlocked(false);
            }
        }

        public void EnterMainMenu()
        {
            hasPausedFlightSnapshot = false;
            if (Application.CanStreamedLevelBeLoaded("MenuShowcase"))
            {
                Time.timeScale = 1f;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                AiCombatController.SuppressAllCombat = false;
                RadarThreatEmitter.SuppressAllEmitters = false;
                if (playerInput != null) playerInput.SetInputBlocked(false);
                GameSession.PendingMenuSection = GameSession.IsMultiplayer
                    ? MenuReturnSection.Multiplayer
                    : MenuReturnSection.SinglePlayer;
                SceneManager.LoadScene("MenuShowcase");
                return;
            }

            currentState = MissionState.Select;
            activeMission = null;
            AiCombatController.SuppressAllCombat = true;
            RadarThreatEmitter.SuppressAllEmitters = true;

            HideAllGates();
            ResetPlayerJet();
            if (headingTapeUI != null) headingTapeUI.SetTargetMarker(false, Vector3.zero);
            ApplyMenuOpenState(true);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void OpenSettings()
        {
            currentState = MissionState.Settings;
            ApplyMenuOpenState(true);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void StartMission(int index)
        {
            if (missions == null || index < 0 || index >= missions.Length || missions[index] == null) return;
            activeMissionIndex = index;
            StartMission(missions[index]);
        }

        public void StartMission(MissionData data)
        {
            if (data == null) return;
            activeMission = data;
            currentState = MissionState.Active;
            elapsedTime = 0f;
            remainingTime = data.timeLimitSeconds;
            currentGateIndex = 0;
            shotsFired = 0;
            hitsLanded = 0;
            FailReason = string.Empty;

            AiCombatController.SuppressAllCombat = false;
            RadarThreatEmitter.SuppressAllEmitters = false;

            ResetPlayerJet();
            ResetMissionEntities(data);

            if (playerCannon != null) lastCannonAmmo = playerCannon.Ammo;
            ApplyMenuOpenState(false);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void StartFreeFly()
        {
            activeMission = null;
            currentState = MissionState.FreeFly;
            elapsedTime = 0f;
            shotsFired = 0;
            hitsLanded = 0;
            FailReason = string.Empty;
            requiredAiCount = sceneDrones.Length;
            requiredGroundCount = sceneGroundTargets.Length;

            AiCombatController.SuppressAllCombat = true;
            RadarThreatEmitter.SuppressAllEmitters = true;

            HideAllGates();
            ResetPlayerJet();
            for (int i = 0; i < sceneDrones.Length; i++)
            {
                if (sceneDrones[i] == null) continue;
                sceneDrones[i].gameObject.SetActive(true);
                if (droneDamage[i] != null) droneDamage[i].ResetAllParts();
                sceneDrones[i].HandleReset();
            }
            for (int i = 0; i < sceneGroundTargets.Length; i++)
            {
                if (sceneGroundTargets[i] == null) continue;
                sceneGroundTargets[i].gameObject.SetActive(true);
                sceneGroundTargets[i].ResetTarget();
                lastGroundHealth[i] = sceneGroundTargets[i].Health;
            }

            if (headingTapeUI != null) headingTapeUI.SetTargetMarker(false, Vector3.zero);
            if (playerCannon != null) lastCannonAmmo = playerCannon.Ammo;
            ApplyMenuOpenState(false);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void PauseGame()
        {
            if (currentState != MissionState.Active && currentState != MissionState.FreeFly) return;
            stateBeforePause = currentState;
            currentState = MissionState.Paused;
            ApplyMenuOpenState(true);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void ResumeGame()
        {
            if (currentState != MissionState.Paused) return;
            currentState = stateBeforePause;
            ApplyMenuOpenState(false);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void OpenControllerSetup()
        {
            if (currentState == MissionState.ControllerSetup) return;
            stateBeforeControllerSetup = currentState;
            currentState = MissionState.ControllerSetup;
            ApplyMenuOpenState(true);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void CloseControllerSetup()
        {
            if (currentState != MissionState.ControllerSetup) return;
            currentState = stateBeforeControllerSetup;
            bool keepPaused = currentState != MissionState.Active && currentState != MissionState.FreeFly;
            ApplyMenuOpenState(keepPaused);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void RetryMission()
        {
            hasPausedFlightSnapshot = false;
            if (stateBeforePause == MissionState.FreeFly && activeMission == null)
            {
                StartFreeFly();
                return;
            }
            if (activeMission != null) StartMission(activeMission);
            else StartMission(activeMissionIndex);
        }

        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void ResetPlayerJet()
        {
            hasPausedFlightSnapshot = false;
            if (playerJet == null) return;
            playerJet.ResetFlightState();
            playerJet.transform.SetPositionAndRotation(playerSpawnPos, playerSpawnRot);
            if (playerRb != null)
            {
                if (playerRb.isKinematic) playerRb.isKinematic = false;
                playerRb.position = playerSpawnPos;
                playerRb.rotation = playerSpawnRot;
                playerRb.linearVelocity = Vector3.zero;
                playerRb.angularVelocity = Vector3.zero;
            }
            if (playerDamage != null) playerDamage.ResetAllParts();
            if (playerCannon != null) playerCannon.ResetAmmo();
        }

        private void ResetMissionEntities(MissionData data)
        {
            AiCombatController.SuppressAllCombat = true;
            RadarThreatEmitter.SuppressAllEmitters = true;

            HideAllGates();
            if (data.missionType == MissionType.Destroy)
            {
                requiredAiCount = Mathf.Min(data.requiredAiJets, sceneDrones.Length);
                requiredGroundCount = Mathf.Min(data.requiredGroundTargets, sceneGroundTargets.Length);

                for (int i = 0; i < sceneDrones.Length; i++)
                {
                    if (sceneDrones[i] == null) continue;
                    bool used = i < requiredAiCount;
                    sceneDrones[i].gameObject.SetActive(used);
                    if (used)
                    {
                        if (droneDamage[i] != null) droneDamage[i].ResetAllParts();
                        sceneDrones[i].HandleReset();
                    }
                }

                for (int i = 0; i < sceneGroundTargets.Length; i++)
                {
                    if (sceneGroundTargets[i] == null) continue;
                    bool used = i < requiredGroundCount;
                    sceneGroundTargets[i].gameObject.SetActive(used);
                    if (used)
                    {
                        sceneGroundTargets[i].ResetTarget();
                        lastGroundHealth[i] = sceneGroundTargets[i].Health;
                    }
                }
            }
            else
            {
                requiredAiCount = 0;
                requiredGroundCount = 0;
                for (int i = 0; i < sceneDrones.Length; i++)
                {
                    if (sceneDrones[i] != null) sceneDrones[i].gameObject.SetActive(false);
                }
                for (int i = 0; i < sceneGroundTargets.Length; i++)
                {
                    if (sceneGroundTargets[i] != null) sceneGroundTargets[i].gameObject.SetActive(false);
                }
                Vector3[] gates = data.gatePositions;
                int count = gates != null ? Mathf.Min(gates.Length, gatePool.Length) : 0;
                for (int i = 0; i < count; i++)
                {
                    Vector3 pos = gates[i];
                    Vector3 lookTarget = i + 1 < count ? gates[i + 1] : pos + playerSpawnRot * Vector3.forward;
                    Vector3 dir = (lookTarget - pos).sqrMagnitude > 1f ? (lookTarget - pos).normalized : Vector3.forward;
                    gatePool[i].Configure(pos, Quaternion.LookRotation(dir), data.gateRadius);
                    gatePool[i].SetState(i == 0 ? MissionGateState.Active : MissionGateState.Upcoming);
                }
            }
        }

        private void HideAllGates()
        {
            for (int i = 0; i < gatePool.Length; i++)
            {
                if (gatePool[i] != null) gatePool[i].SetState(MissionGateState.Hidden);
            }
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f6Key.wasPressedThisFrame)
            {
                if (currentState == MissionState.ControllerSetup)
                {
                    CloseControllerSetup();
                    return;
                }
                if (currentState == MissionState.Active || currentState == MissionState.FreeFly ||
                    currentState == MissionState.Paused)
                {
                    OpenControllerSetup();
                    return;
                }
            }

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                if (missionHUD != null && missionHUD.IsRdrSettingsOpen) return;
                if (currentState == MissionState.ControllerSetup)
                {
                    CloseControllerSetup();
                    return;
                }
                if (currentState == MissionState.Active || currentState == MissionState.FreeFly)
                {
                    PauseGame();
                    return;
                }
                if (currentState == MissionState.Paused)
                {
                    ResumeGame();
                    return;
                }
                if (currentState == MissionState.Settings)
                {
                    EnterMainMenu();
                    return;
                }
            }

            if (currentState != MissionState.Active || activeMission == null) return;

            elapsedTime += Time.deltaTime;
            TrackAccuracyDeltas();

            if (activeMission.missionType == MissionType.Destroy)
            {
                UpdateDestroyMission();
            }
            else
            {
                UpdateTimedPathMission();
            }
        }

        private void TrackAccuracyDeltas()
        {
            if (playerCannon != null)
            {
                int curAmmo = playerCannon.Ammo;
                if (lastCannonAmmo >= 0 && curAmmo < lastCannonAmmo)
                {
                    shotsFired += lastCannonAmmo - curAmmo;
                }
                lastCannonAmmo = curAmmo;
            }

            for (int i = 0; i < requiredGroundCount; i++)
            {
                var gt = sceneGroundTargets[i];
                if (gt == null) continue;
                float hp = gt.Health;
                if (hp < lastGroundHealth[i])
                {
                    hitsLanded++;
                    lastGroundHealth[i] = hp;
                }
            }
        }

        private void UpdateDestroyMission()
        {
            UpdateNearestTargetCompass();
            if (TargetsDestroyed >= TotalTargets && TotalTargets > 0 && (playerDamage == null || !playerDamage.IsDestroyed))
            {
                CompleteMission();
            }
        }

        private void UpdateTimedPathMission()
        {
            remainingTime = Mathf.Max(0f, remainingTime - Time.deltaTime);
            if (remainingTime <= 0f)
            {
                FailMission("Time Expired");
                return;
            }

            int total = TotalGates;
            if (currentGateIndex >= total)
            {
                CompleteMission();
                return;
            }

            Vector3 gatePos = activeMission.gatePositions[currentGateIndex];
            if (headingTapeUI != null) headingTapeUI.SetTargetMarker(true, gatePos);

            if (playerJet != null && Vector3.Distance(playerJet.transform.position, gatePos) <= activeMission.gateRadius)
            {
                gatePool[currentGateIndex].SetState(MissionGateState.Passed);
                currentGateIndex++;
                if (currentGateIndex >= total)
                {
                    CompleteMission();
                }
                else
                {
                    gatePool[currentGateIndex].SetState(MissionGateState.Active);
                }
            }
        }

        private void UpdateNearestTargetCompass()
        {
            if (headingTapeUI == null || playerJet == null) return;

            Vector3 origin = playerJet.transform.position;
            float bestDistSq = float.MaxValue;
            Vector3 bestPos = Vector3.zero;
            bool found = false;

            for (int i = 0; i < requiredAiCount; i++)
            {
                if (sceneDrones[i] == null || (droneDamage[i] != null && droneDamage[i].IsDestroyed)) continue;
                float dSq = (sceneDrones[i].transform.position - origin).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestPos = sceneDrones[i].transform.position;
                    found = true;
                }
            }

            for (int i = 0; i < requiredGroundCount; i++)
            {
                if (sceneGroundTargets[i] == null || sceneGroundTargets[i].IsDestroyed) continue;
                float dSq = (sceneGroundTargets[i].transform.position - origin).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestPos = sceneGroundTargets[i].transform.position;
                    found = true;
                }
            }

            headingTapeUI.SetTargetMarker(found, bestPos);
        }

        private void HandlePlayerDestroyed(JetDestructionCause cause)
        {
            if (currentState != MissionState.Active && currentState != MissionState.FreeFly) return;

            var serviceHud = FindAnyObjectByType<JetCombat.UI.ServiceZoneHUD>();
            if (serviceHud != null)
            {
                var zone = FindAnyObjectByType<ServiceZone>();
                float delay = zone != null && zone.Data != null ? zone.Data.aircraftLostScreenSeconds : 3f;
                serviceHud.ShowAircraftLost(delay);
                return;
            }

            if (currentState != MissionState.Active) return;
            string reason = playerDamage != null && !string.IsNullOrEmpty(playerDamage.DestructionDisplayReason)
                ? playerDamage.DestructionDisplayReason
                : $"Jet Destroyed ({cause})";
            FailMission(reason);
        }

        private void HandleMissileFired()
        {
            if (currentState == MissionState.Active) shotsFired++;
        }

        private void HandleTargetDamaged(JetPartType _, float __)
        {
            if (currentState == MissionState.Active) hitsLanded++;
        }

        private void CompleteMission()
        {
            currentState = MissionState.Complete;
            if (headingTapeUI != null) headingTapeUI.SetTargetMarker(false, Vector3.zero);
            ApplyMenuOpenState(true);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        private void FailMission(string reason)
        {
            currentState = MissionState.Failed;
            FailReason = reason;
            if (headingTapeUI != null) headingTapeUI.SetTargetMarker(false, Vector3.zero);
            ApplyMenuOpenState(true);
            if (missionHUD != null) missionHUD.RefreshPanels();
        }

        public void AppendObjectiveChecklist(StringBuilder sb)
        {
            for (int i = 0; i < requiredAiCount; i++)
            {
                bool done = i < droneDamage.Length && droneDamage[i] != null && droneDamage[i].IsDestroyed;
                sb.Append(done ? "[x] AI Jet " : "[ ] AI Jet ").Append(i + 1).Append('\n');
            }
            for (int i = 0; i < requiredGroundCount; i++)
            {
                bool done = i < sceneGroundTargets.Length && sceneGroundTargets[i] != null && sceneGroundTargets[i].IsDestroyed;
                sb.Append(done ? "[x] Ground " : "[ ] Ground ").Append(i + 1).Append('\n');
            }
        }
    }
}
