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
        private Transform landingThreshold;
        public Transform LandingThreshold => landingThreshold;
        public bool IsNearLandingThreshold(float maxDistanceMeters = 250f) =>
            landingThreshold != null && playerJet != null &&
            Vector3.Distance(playerJet.transform.position, landingThreshold.position) <= maxDistanceMeters;

        private TargetDrone[] sceneDrones = System.Array.Empty<TargetDrone>();
        private DamageReceiver[] droneDamage = System.Array.Empty<DamageReceiver>();
        private GroundTarget[] sceneGroundTargets = System.Array.Empty<GroundTarget>();
        private float[] lastGroundHealth = System.Array.Empty<float>();
        private readonly System.Collections.Generic.HashSet<GroundTarget> keyGroundTargets = new System.Collections.Generic.HashSet<GroundTarget>();
        private MissionGate[] gatePool = new MissionGate[16];

        private MissionState currentState = MissionState.Select;
        private MissionState stateBeforePause = MissionState.FreeFly;
        private MissionState stateBeforeControllerSetup = MissionState.Settings;
        private MissionData activeMission;
        private int activeMissionIndex;
        private float elapsedTime;
        private float remainingTime;
        private float runElapsedTime;
        private bool runTimerStarted;
        private float bestRunTime = -1f;
        private float lastSplitTime;
        private int currentGateIndex;
        private float lastResetPressTime = -10f;
        private bool hasCheckpoint;
        private Vector3 cpPos;
        private Quaternion cpRot;
        private Vector3 cpVel;
        private Vector3 cpAngVel;
        private float cpThrottle;
        private FlapSetting cpFlap;
        private bool cpGear;
        [SerializeField] private Key checkpointResetKey = Key.R;
        private int shotsFired;
        private int hitsLanded;
        private int lastCannonAmmo = -1;
        private int requiredAiCount;
        private int requiredGroundCount;
        private int remainingReplacements = 2;
        private EjectionController ejectionController;

        public int RemainingReplacements => remainingReplacements;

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
        public float RunElapsedTime => runElapsedTime;
        public bool RunTimerStarted => runTimerStarted;
        public float BestRunTime => bestRunTime;
        public float LastSplitTime => lastSplitTime;
        public int CurrentGateIndex => currentGateIndex;
        public int TotalGates => activeMission != null && activeMission.courseData != null && activeMission.courseData.gates != null && activeMission.courseData.gates.Length > 0
            ? activeMission.courseData.gates.Length
            : (activeMission != null && activeMission.gatePositions != null ? activeMission.gatePositions.Length : 0);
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

        public void RegisterGroundTarget(GroundTarget target, bool isKeyTarget = false)
        {
            if (target == null) return;
            if (isKeyTarget) keyGroundTargets.Add(target);
            for (int i = 0; i < sceneGroundTargets.Length; i++) if (sceneGroundTargets[i] == target) return;
            System.Array.Resize(ref sceneGroundTargets, sceneGroundTargets.Length + 1);
            System.Array.Resize(ref lastGroundHealth, sceneGroundTargets.Length);
            sceneGroundTargets[sceneGroundTargets.Length - 1] = target;
            lastGroundHealth[lastGroundHealth.Length - 1] = target.Health;
            if (activeMission != null && activeMission.missionType == MissionType.Destroy) requiredGroundCount++;
        }

        public int KeyTargetsDestroyed
        {
            get
            {
                int count = 0;
                for (int i = 0; i < requiredGroundCount && i < sceneGroundTargets.Length; i++)
                {
                    var gt = sceneGroundTargets[i];
                    if (gt != null && keyGroundTargets.Contains(gt) && gt.IsDestroyed) count++;
                }
                return count;
            }
        }

        public int TotalKeyTargets
        {
            get
            {
                int count = 0;
                for (int i = 0; i < requiredGroundCount && i < sceneGroundTargets.Length; i++)
                {
                    if (sceneGroundTargets[i] != null && keyGroundTargets.Contains(sceneGroundTargets[i])) count++;
                }
                return count;
            }
        }

        public int CurrentScore
        {
            get
            {
                int raw = 0;
                for (int i = 0; i < requiredAiCount && i < droneDamage.Length; i++)
                {
                    if (droneDamage[i] != null && droneDamage[i].IsDestroyed) raw += 500;
                }
                for (int i = 0; i < requiredGroundCount && i < sceneGroundTargets.Length; i++)
                {
                    var gt = sceneGroundTargets[i];
                    if (gt != null && gt.IsDestroyed) raw += gt.ScoreValue;
                }
                float mult = GameSession.SelectedDifficulty switch
                {
                    MissionDifficulty.Easy => 1.0f,
                    MissionDifficulty.Normal => 1.25f,
                    MissionDifficulty.Hard => 1.6f,
                    MissionDifficulty.Extreme => 2.0f,
                    _ => 1.0f
                };
                return Mathf.RoundToInt(raw * mult);
            }
        }

        public string CurrentRating
        {
            get
            {
                if (currentState == MissionState.Failed) return "F";
                float dmg = DamageTakenPercent;
                float pct = TotalTargets > 0 ? (float)TargetsDestroyed / TotalTargets : 1f;
                if (pct >= 0.9f && dmg < 15f && elapsedTime < 300f) return "S";
                if (pct >= 0.75f && dmg < 35f) return "A";
                if (pct >= 0.6f && dmg < 60f) return "B";
                return "C";
            }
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
                MissionData chosenMission = GameSession.SelectedMission;
                GameSession.ClearLaunchSelection();
                if (mode == SinglePlayerModeType.DestroyMission)
                {
                    if (chosenMission != null) StartMission(chosenMission);
                    else StartMission(0);
                }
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
                            (currentState == MissionState.ControllerSetup && stateBeforeControllerSetup == MissionState.Paused);
            Time.timeScale = (menuOpen && isPaused) ? 0f : 1f;

            if (menuOpen)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                if (playerInput != null) playerInput.SetInputBlocked(true);
                if (cameraController != null) cameraController.enabled = false;
                if (!isPaused && playerRb != null)
                {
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
                if (cameraController != null) cameraController.enabled = true;
                if (playerInput != null) playerInput.SetInputBlocked(false);
            }
        }

        public void EnterMainMenu()
        {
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
            remainingTime = data.courseData != null ? data.courseData.timeLimitSeconds : data.timeLimitSeconds;
            runElapsedTime = 0f;
            runTimerStarted = false;
            lastSplitTime = 0f;
            hasCheckpoint = false;
            bestRunTime = data.courseData != null ? PlayerPrefs.GetFloat(data.courseData.BestTimePrefKey, -1f) : -1f;
            currentGateIndex = 0;
            shotsFired = 0;
            hitsLanded = 0;
            FailReason = string.Empty;
            remainingReplacements = GameSession.SelectedDifficulty switch
            {
                MissionDifficulty.Easy => 3,
                MissionDifficulty.Normal => 2,
                MissionDifficulty.Hard => 1,
                MissionDifficulty.Extreme => 0,
                _ => 2
            };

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
            remainingReplacements = 99;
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

        private void ResetPlayerJet(bool preservePilotFade = false)
        {
            if (playerJet == null) return;
            playerJet.gameObject.SetActive(true);
            if (ejectionController == null) ejectionController = playerJet.GetComponent<EjectionController>() ?? playerJet.gameObject.AddComponent<EjectionController>();
            if (preservePilotFade) ejectionController.BeginPostRespawnFade(3.0f);
            else ejectionController.ResetEjectionState();
            playerJet.transform.SetPositionAndRotation(playerSpawnPos, playerSpawnRot);
            if (playerRb != null)
            {
                playerRb.position = playerSpawnPos;
                playerRb.rotation = playerSpawnRot;
                if (!playerRb.isKinematic)
                {
                    playerRb.linearVelocity = Vector3.zero;
                    playerRb.angularVelocity = Vector3.zero;
                }
            }
            if (playerDamage != null) playerDamage.ResetAllParts();
            if (playerCannon != null) playerCannon.ResetAmmo();
            var hps = playerJet.GetComponentsInChildren<HardpointController>(true);
            for (int i = 0; i < hps.Length; i++) if (hps[i] != null) hps[i].ResetOrdnance();
            var fd = playerJet.GetComponentInChildren<FlareDispenser>(true);
            if (fd != null) fd.ResetFlares();
            var cd = playerJet.GetComponentInChildren<ChaffDispenser>(true);
            if (cd != null) cd.ResetChaff();
        }

        private void ResetMissionEntities(MissionData data)
        {
            AiCombatController.SuppressAllCombat = true;
            RadarThreatEmitter.SuppressAllEmitters = true;

            HideAllGates();
            if (data.missionType == MissionType.Destroy)
            {
                MissionData.GetDifficultySpec(GameSession.SelectedDifficulty, out _, out _, out int diffJets, out float diffSkill);
                requiredAiCount = Mathf.Min(diffJets, sceneDrones.Length);
                requiredGroundCount = sceneGroundTargets.Length;

                for (int i = 0; i < sceneDrones.Length; i++)
                {
                    if (sceneDrones[i] == null) continue;
                    bool used = i < requiredAiCount;
                    sceneDrones[i].gameObject.SetActive(used);
                    if (used)
                    {
                        if (droneDamage[i] != null) droneDamage[i].ResetAllParts();
                        sceneDrones[i].HandleReset();
                        var pilot = sceneDrones[i].GetComponent<AiJetPilot>();
                        if (pilot != null) pilot.SetSkill(diffSkill);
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
                SetupTimedPathGates(data);
            }
        }

        private void SetupTimedPathGates(MissionData data)
        {
            if (data.courseData != null && data.courseData.gates != null && data.courseData.gates.Length > 0)
            {
                var nodes = data.courseData.gates;
                int count = Mathf.Min(nodes.Length, gatePool.Length);
                for (int i = 0; i < count; i++)
                {
                    Vector3 pos = nodes[i].position;
                    Vector3 dir = nodes[i].forward.sqrMagnitude > 0.01f ? nodes[i].forward.normalized
                        : (i + 1 < count ? (nodes[i + 1].position - pos).normalized : Vector3.forward);
                    float r = nodes[i].radius > 1f ? nodes[i].radius : data.courseData.defaultGateRadius;
                    gatePool[i].Configure(pos, Quaternion.LookRotation(dir), r, i + 1);
                    gatePool[i].SetState(i == 0 ? MissionGateState.Active : MissionGateState.Upcoming);
                }
            }
            else
            {
                Vector3[] gates = data.gatePositions;
                int count = gates != null ? Mathf.Min(gates.Length, gatePool.Length) : 0;
                for (int i = 0; i < count; i++)
                {
                    Vector3 pos = gates[i];
                    Vector3 lookTarget = i + 1 < count ? gates[i + 1] : pos + playerSpawnRot * Vector3.forward;
                    Vector3 dir = (lookTarget - pos).sqrMagnitude > 1f ? (lookTarget - pos).normalized : Vector3.forward;
                    gatePool[i].Configure(pos, Quaternion.LookRotation(dir), data.gateRadius, i + 1);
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
            if (TotalTargets <= 0 || (playerDamage != null && playerDamage.IsDestroyed)) return;

            float reqFrac = activeMission != null ? Mathf.Clamp01(activeMission.requiredBaseKillFraction) : 0.6f;
            int requiredKills = Mathf.Max(1, Mathf.CeilToInt(TotalTargets * reqFrac));
            bool baseThresholdMet = TargetsDestroyed >= requiredKills;
            bool keysMet = TotalKeyTargets == 0 || KeyTargetsDestroyed >= TotalKeyTargets;

            if (baseThresholdMet && keysMet)
            {
                CompleteMission();
            }
        }

        private void UpdateTimedPathMission()
        {
            HandleTimeTrialResetInput();

            if (runTimerStarted)
            {
                runElapsedTime += Time.deltaTime;
                remainingTime = Mathf.Max(0f, remainingTime - Time.deltaTime);
                if (remainingTime <= 0f)
                {
                    FailMission("Time Expired");
                    return;
                }
            }

            int total = TotalGates;
            if (currentGateIndex >= total)
            {
                CompleteMission();
                return;
            }

            GetGateInfo(currentGateIndex, out Vector3 gatePos, out float gateRadius);
            if (headingTapeUI != null) headingTapeUI.SetTargetMarker(true, gatePos);

            if (playerJet != null && Vector3.Distance(playerJet.transform.position, gatePos) <= gateRadius)
            {
                if (currentGateIndex == 0 && !runTimerStarted)
                {
                    runTimerStarted = true;
                }

                lastSplitTime = runElapsedTime;
                RecordCheckpointSnapshot();

                gatePool[currentGateIndex].SetState(MissionGateState.Passed);
                currentGateIndex++;
                if (currentGateIndex >= total)
                {
                    if (activeMission.courseData != null && (bestRunTime < 0f || runElapsedTime < bestRunTime))
                    {
                        bestRunTime = runElapsedTime;
                        PlayerPrefs.SetFloat(activeMission.courseData.BestTimePrefKey, bestRunTime);
                        PlayerPrefs.Save();
                    }
                    CompleteMission();
                }
                else
                {
                    gatePool[currentGateIndex].SetState(MissionGateState.Active);
                }
            }
        }

        private void GetGateInfo(int idx, out Vector3 pos, out float radius)
        {
            if (activeMission != null && activeMission.courseData != null && activeMission.courseData.gates != null && idx < activeMission.courseData.gates.Length)
            {
                pos = activeMission.courseData.gates[idx].position;
                radius = activeMission.courseData.gates[idx].radius > 1f ? activeMission.courseData.gates[idx].radius : activeMission.courseData.defaultGateRadius;
                return;
            }
            pos = activeMission != null && activeMission.gatePositions != null && idx < activeMission.gatePositions.Length ? activeMission.gatePositions[idx] : Vector3.zero;
            radius = activeMission != null ? activeMission.gateRadius : 40f;
        }

        private void RecordCheckpointSnapshot()
        {
            if (playerJet == null) return;
            hasCheckpoint = true;
            cpPos = playerJet.transform.position;
            cpRot = playerJet.transform.rotation;
            cpVel = playerRb != null ? playerRb.linearVelocity : Vector3.zero;
            cpAngVel = playerRb != null ? playerRb.angularVelocity : Vector3.zero;
            cpThrottle = playerJet.Throttle;
            cpFlap = playerJet.CurrentFlapSetting;
            cpGear = playerJet.GearDeployed;
        }

        private void HandleTimeTrialResetInput()
        {
            bool pressed = (Keyboard.current != null && Keyboard.current[checkpointResetKey].wasPressedThisFrame) ||
                           (Joystick.current != null && Joystick.current.trigger.wasPressedThisFrame && Keyboard.current == null);
            if (!pressed && Joystick.current != null)
            {
                var btn = Joystick.current.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("button3");
                if (btn != null && btn.wasPressedThisFrame) pressed = true;
            }
            if (!pressed) return;

            float now = Time.unscaledTime;
            if (now - lastResetPressTime <= 1.0f)
            {
                lastResetPressTime = -10f;
                RestartWholeTimeTrialRun();
            }
            else
            {
                lastResetPressTime = now;
                ResetToLastCheckpoint();
            }
        }

        private void ResetToLastCheckpoint()
        {
            if (!hasCheckpoint)
            {
                ResetPlayerJet();
            }
            else if (playerJet != null)
            {
                playerJet.transform.SetPositionAndRotation(cpPos, cpRot);
                if (playerRb != null)
                {
                    playerRb.position = cpPos;
                    playerRb.rotation = cpRot;
                    if (!playerRb.isKinematic)
                    {
                        playerRb.linearVelocity = cpVel;
                        playerRb.angularVelocity = cpAngVel;
                    }
                }
                playerJet.ApplyCheckpointState(cpThrottle, cpFlap, cpGear);
            }
            MissionHUD.ShowTransientBanner("CHECKPOINT RESET");
        }

        private void RestartWholeTimeTrialRun()
        {
            if (activeMission == null) return;
            ResetPlayerJet();
            remainingTime = activeMission.courseData != null ? activeMission.courseData.timeLimitSeconds : activeMission.timeLimitSeconds;
            runElapsedTime = 0f;
            runTimerStarted = false;
            lastSplitTime = 0f;
            hasCheckpoint = false;
            currentGateIndex = 0;
            HideAllGates();
            SetupTimedPathGates(activeMission);
            MissionHUD.ShowTransientBanner("RUN RESTARTED");
        }

        private void OnDrawGizmos()
        {
            MissionData d = activeMission;
            if (d == null || d.missionType != MissionType.TimedPath) return;
            if (d.courseData != null && d.courseData.gates != null && d.courseData.gates.Length > 0)
            {
                Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.85f);
                var nodes = d.courseData.gates;
                for (int i = 0; i < nodes.Length; i++)
                {
                    float s = nodes[i].radius > 1f ? nodes[i].radius : d.courseData.defaultGateRadius;
                    Gizmos.DrawWireCube(nodes[i].position, new Vector3(s * 2f, s * 2f, 4f));
                    if (i + 1 < nodes.Length) Gizmos.DrawLine(nodes[i].position, nodes[i + 1].position);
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
            if (ejectionController != null && ejectionController.IsEjecting) return;

            if (cause == JetDestructionCause.PilotLost && currentState == MissionState.Active)
            {
                FailMission("PILOT KILLED");
                return;
            }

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

        private readonly System.Collections.Generic.List<AudioListener> suppressedListeners = new System.Collections.Generic.List<AudioListener>(4);

        public void HandlePilotEjectionSurvived()
        {
            if (currentState == MissionState.Active && remainingReplacements <= 0)
            {
                FailMission("No Replacement Jets Remaining");
                return;
            }

            Debug.Log("[EJECT] state=JetSelectOpened");

            // Freeze gameplay simulation and hide gameplay camera/HUD/AudioListener while MenuShowcase runs additively
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            suppressedListeners.Clear();
            var listeners = FindObjectsByType<AudioListener>();
            for (int i = 0; i < listeners.Length; i++)
            {
                if (listeners[i] != null && listeners[i].enabled)
                {
                    listeners[i].enabled = false;
                    suppressedListeners.Add(listeners[i]);
                }
            }

            if (missionHUD != null && missionHUD.MenuCanvas != null)
            {
                missionHUD.MenuCanvas.gameObject.SetActive(false);
            }
            if (ejectionController != null)
            {
                ejectionController.SetOverlayHidden(true);
            }

            GameSession.IsReplacementJetSelect = true;
            GameSession.OnReplacementJetConfirmed = HandleAdditiveReplacementConfirmed;
            SceneManager.LoadSceneAsync("MenuShowcase", LoadSceneMode.Additive);
        }

        private void HandleAdditiveReplacementConfirmed(JetData chosen)
        {
            Debug.Log($"[EJECT] state=ReplacementConfirmed jet={(chosen != null ? chosen.jetDisplayName : "Default")}");

            for (int i = 0; i < suppressedListeners.Count; i++)
            {
                if (suppressedListeners[i] != null) suppressedListeners[i].enabled = true;
            }
            suppressedListeners.Clear();

            if (missionHUD != null && missionHUD.MenuCanvas != null)
            {
                missionHUD.MenuCanvas.gameObject.SetActive(true);
            }
            MissionHUD.EnsureEventSystem();

            if (currentState == MissionState.Active)
            {
                remainingReplacements = Mathf.Max(0, remainingReplacements - 1);
            }

            SpawnReplacementJet(chosen);
        }

        public void SpawnReplacementJet(JetData chosen)
        {
            if (chosen != null) GameSession.SelectedJet = chosen;
            ResetPlayerJet(true);
            if (playerInput != null)
            {
                playerInput.SetInputBlocked(false);
                playerInput.SetSuppressMouseAim(false);
            }
            if (playerCannon != null) lastCannonAmmo = playerCannon.Ammo;
            ApplyMenuOpenState(false);
            if (missionHUD != null) missionHUD.RefreshPanels();
            JetCombat.UI.MissionHUD.ShowTransientBanner("REPLACEMENT JET READY");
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
            if (activeMission != null && activeMission.missionType == MissionType.Destroy)
            {
                int score = CurrentScore;
                int prevBest = PlayerPrefs.GetInt(activeMission.BestScorePrefKey, 0);
                if (score > prevBest)
                {
                    PlayerPrefs.SetInt(activeMission.BestScorePrefKey, score);
                    PlayerPrefs.Save();
                }
            }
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
            float reqFrac = activeMission != null ? Mathf.Clamp01(activeMission.requiredBaseKillFraction) : 0.6f;
            int reqPct = Mathf.RoundToInt(reqFrac * 100f);
            int curPct = TotalTargets > 0 ? Mathf.RoundToInt((float)TargetsDestroyed / TotalTargets * 100f) : 0;

            if (TotalKeyTargets > 0)
            {
                bool keysDone = KeyTargetsDestroyed >= TotalKeyTargets;
                sb.Append(keysDone ? "[x] " : "[ ] ").Append("Key Targets (Radar/SAM/Fuel): ")
                  .Append(KeyTargetsDestroyed).Append(" / ").Append(TotalKeyTargets).Append('\n');
            }

            bool baseDone = curPct >= reqPct;
            sb.Append(baseDone ? "[x] " : "[ ] ").Append("Base & Forces: ")
              .Append(TargetsDestroyed).Append(" / ").Append(TotalTargets)
              .Append(" (").Append(curPct).Append("% / ").Append(reqPct).Append("%)\n");

            if (requiredAiCount > 0)
            {
                int jetsDown = 0;
                for (int i = 0; i < requiredAiCount; i++)
                {
                    if (i < droneDamage.Length && droneDamage[i] != null && droneDamage[i].IsDestroyed) jetsDown++;
                }
                sb.Append(jetsDown >= requiredAiCount ? "[x] " : "[ ] ")
                  .Append("Enemy Jets: ").Append(jetsDown).Append(" / ").Append(requiredAiCount).Append('\n');
            }
        }
    }
}
