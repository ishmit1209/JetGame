using System.Text;
using JetCombat.Missions;
using JetCombat.Input;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace JetCombat.UI
{
    /// <summary>
    /// Unified full-screen uGUI menu & mission HUD controller:
    /// ensures an EventSystem + InputSystemUIInputModule and a 1920x1080 ScreenSpaceOverlay MenuCanvas
    /// with GraphicRaycaster, and drives Main Menu (MACH ZERO), Settings, Esc Pause Menu,
    /// Mission Objectives, and Mission Complete/Failed screens. Zero per-frame allocations.
    /// </summary>
    public class MissionHUD : MonoBehaviour
    {
        private MissionManager manager;
        private Canvas menuCanvas;
        private GameObject mainMenuPanel;
        private GameObject settingsPanel;
        private GameObject pausePanel;
        private GameObject objectivesPanel;
        private GameObject completePanel;
        private GameObject failedPanel;
        private GameObject controllerSetupPanel;
        private GameObject replacementJetPanel;
        private TMP_Text replacementJetInfoText;
        private System.Action<JetCombat.Flight.JetData> onReplacementLaunch;
        private JetCombat.Flight.JetData[] replacementCatalog;
        private int replacementIndex;

        private GameObject pilotHudPanel;
        private TMP_Text pilotHudText;
        private GameObject respawnPanelRoot;
        private TMP_Text respawnCountdownText;
        private GameObject respawnSelectButtonObj;
        private System.Action onRespawnButtonClick;
        private readonly System.Collections.Generic.List<MonoBehaviour> hiddenFlightHudBehaviours = new System.Collections.Generic.List<MonoBehaviour>(16);
        private ControllerSetupScreen controllerSetupScreen;
        private RdrSettingsPanel rdrSettingsPanel;
        public bool IsRdrSettingsOpen => rdrSettingsPanel != null && rdrSettingsPanel.IsOpen;

        private GameObject mainFirstBtn;
        private GameObject settingsFirstBtn;
        private GameObject pauseFirstBtn;
        private GameObject completeFirstBtn;
        private GameObject failedFirstBtn;

        private TMP_Text objectivesText;
        private TMP_Text completeSummaryText;
        private TMP_Text failedReasonText;
        private TMP_Text difficultyBtnText;
        private TMP_Text effectsBtnText;

        private PlayerJetInput playerInput;

        private static MissionHUD instance;
        private TMP_Text transientBannerText;
        private float transientBannerTimer;
        private GameObject ejectBarRoot;
        private Image ejectBarFill;
        private TMP_Text ejectBarLabel;

        public static void SetEjectHoldProgress(float progress01, string keyLabel)
        {
            if (instance == null) instance = FindAnyObjectByType<MissionHUD>();
            if (instance == null) return;
            instance.EnsureEjectBar();
            if (instance.ejectBarRoot == null) return;
            bool show = progress01 > 0.02f;
            if (instance.ejectBarRoot.activeSelf != show) instance.ejectBarRoot.SetActive(show);
            if (show)
            {
                if (instance.ejectBarFill != null) instance.ejectBarFill.fillAmount = Mathf.Clamp01(progress01);
                if (instance.ejectBarLabel != null) instance.ejectBarLabel.text = $"HOLD [{keyLabel}] TO EJECT";
            }
        }

        private void EnsureEjectBar()
        {
            if (ejectBarRoot != null || menuCanvas == null) return;
            ejectBarRoot = new GameObject("EjectProgressBar");
            ejectBarRoot.transform.SetParent(menuCanvas.transform, false);
            var rt = ejectBarRoot.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.16f);
            rt.anchorMax = new Vector2(0.5f, 0.16f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(320f, 38f);
            var bg = ejectBarRoot.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.07f, 0.10f, 0.82f);
            bg.raycastTarget = false;

            var fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(ejectBarRoot.transform, false);
            var frt = fillGo.AddComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = new Vector2(3f, 3f);
            frt.offsetMax = new Vector2(-3f, -3f);
            ejectBarFill = fillGo.AddComponent<Image>();
            ejectBarFill.color = new Color(1f, 0.42f, 0.15f, 0.95f);
            ejectBarFill.type = Image.Type.Filled;
            ejectBarFill.fillMethod = Image.FillMethod.Horizontal;
            ejectBarFill.raycastTarget = false;

            var lblGo = new GameObject("Label");
            lblGo.transform.SetParent(ejectBarRoot.transform, false);
            var lrt = lblGo.AddComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero;
            lrt.offsetMax = Vector2.zero;
            ejectBarLabel = lblGo.AddComponent<TextMeshProUGUI>();
            ejectBarLabel.fontSize = 18f;
            ejectBarLabel.fontStyle = FontStyles.Bold;
            ejectBarLabel.alignment = TextAlignmentOptions.Center;
            ejectBarLabel.color = Color.white;
            ejectBarLabel.raycastTarget = false;
            ejectBarRoot.SetActive(false);
        }

        public static void ShowTransientBanner(string msg)
        {
            if (instance == null) instance = FindAnyObjectByType<MissionHUD>();
            if (instance == null || instance.transientBannerText == null) return;
            instance.transientBannerText.text = msg;
            instance.transientBannerText.gameObject.SetActive(true);
            instance.transientBannerTimer = 2.0f;
        }

        private readonly StringBuilder sb = new StringBuilder(256);
        private float refreshTimer;

        public Canvas MenuCanvas => menuCanvas;

        public void Initialize(MissionManager missionManager, PlayerJetInput localPlayerInput)
        {
            manager = missionManager;
            playerInput = localPlayerInput;
            EnsureEventSystem();
            EnsurePanels();
            RefreshPanels();
        }

        public static EventSystem EnsureEventSystem()
        {
            EventSystem es = EventSystem.current != null ? EventSystem.current : FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                var esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
            }

            var oldModule = es.GetComponent<StandaloneInputModule>();
            if (oldModule != null)
            {
                Destroy(oldModule);
            }

            if (es.GetComponent<InputSystemUIInputModule>() == null)
            {
                es.gameObject.AddComponent<InputSystemUIInputModule>();
            }

            return es;
        }

        private void EnsurePanels()
        {
            if (mainMenuPanel != null) return;

            // Dedicated Screen-Space Overlay Menu Canvas (1920x1080, GraphicRaycaster)
            var existingMenuCanvasGo = GameObject.Find("MainMenuCanvas");
            if (existingMenuCanvasGo == null)
            {
                existingMenuCanvasGo = new GameObject("MainMenuCanvas");
            }
            menuCanvas = existingMenuCanvasGo.GetComponent<Canvas>();
            if (menuCanvas == null) menuCanvas = existingMenuCanvasGo.AddComponent<Canvas>();
            menuCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            menuCanvas.sortingOrder = 100;

            var scaler = existingMenuCanvasGo.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = existingMenuCanvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            if (existingMenuCanvasGo.GetComponent<GraphicRaycaster>() == null)
            {
                existingMenuCanvasGo.AddComponent<GraphicRaycaster>();
            }

            // Objectives HUD panel on FighterHUDCanvas
            Canvas hudCanvas = GetComponentInParent<Canvas>();
            if (hudCanvas == null) hudCanvas = menuCanvas;
            objectivesPanel = CreatePanel(hudCanvas.transform, "MissionObjectivesPanel",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-20f, -150f), new Vector2(280f, 190f), new Color(0.05f, 0.08f, 0.12f, 0.58f), false);
            objectivesText = CreateLabel(objectivesPanel.transform, "ObjectivesText", 15f, TextAlignmentOptions.TopLeft,
                new Vector2(12f, 10f), new Vector2(-12f, -10f));

            transientBannerText = CreateLabel(hudCanvas.transform, "TransientBannerText", 26f, TextAlignmentOptions.Center,
                new Vector2(200f, 300f), new Vector2(-200f, -200f));
            transientBannerText.color = new Color(0.35f, 0.95f, 1f, 1f);
            transientBannerText.fontStyle = FontStyles.Bold;
            transientBannerText.gameObject.SetActive(false);

            // 1. Full-screen Main Menu (MACH ZERO)
            mainMenuPanel = CreateFullscreenPanel(menuCanvas.transform, "MainMenuPanel", new Color(0.04f, 0.06f, 0.09f, 0.96f));
            var title = CreateTopTitle(mainMenuPanel.transform, "MACH ZERO", 74f, new Color(0.92f, 0.96f, 1f, 1f));
            var mainStack = CreateButtonStack(mainMenuPanel.transform, "MainButtons", new Vector2(0f, -30f));
            mainFirstBtn = CreateMenuButton(mainStack, "BtnDestroy", "Destroy Mission", () => manager?.StartMission(0));
            CreateMenuButton(mainStack, "BtnTimedPath", "Timed Path Mission", () => manager?.StartMission(1));
            CreateMenuButton(mainStack, "BtnFreeFly", "Free Fly", () => manager?.StartFreeFly());
            CreateMenuButton(mainStack, "BtnSettings", "Settings", () => manager?.OpenSettings());
            CreateMenuButton(mainStack, "BtnQuit", "Quit", () => manager?.QuitGame());

            // 2. Full-screen Settings Placeholder
            settingsPanel = CreateFullscreenPanel(menuCanvas.transform, "SettingsPanel", new Color(0.04f, 0.06f, 0.09f, 0.96f));
            CreateTopTitle(settingsPanel.transform, "SETTINGS", 56f, Color.white);
            var settingsInfo = CreateLabel(settingsPanel.transform, "PlaceholderInfo", 24f, TextAlignmentOptions.Center,
                new Vector2(80f, 140f), new Vector2(-80f, -140f));
            settingsInfo.text = "Graphics & control settings placeholder.";
            var settingsStack = CreateButtonStack(settingsPanel.transform, "SettingsButtons", new Vector2(0f, -160f));
            settingsFirstBtn = CreateMenuButton(settingsStack, "BtnBack", "Back", () => manager?.EnterMainMenu());
            GameObject diffBtn = CreateMenuButton(settingsStack, "BtnDifficulty", "Enemy Difficulty: NORMAL", CycleDifficultyFromMenu);
            difficultyBtnText = diffBtn.GetComponentInChildren<TMP_Text>();
            GameObject fxBtn = CreateMenuButton(settingsStack, "BtnEffects", "Effects: LOW", CycleEffectsFromMenu);
            effectsBtnText = fxBtn.GetComponentInChildren<TMP_Text>();
            CreateMenuButton(settingsStack, "BtnControllerSetup", "Controller Setup", () => manager?.OpenControllerSetup());

            // 3. Full-screen Pause Menu (Esc)
            pausePanel = CreateFullscreenPanel(menuCanvas.transform, "PauseMenuPanel", new Color(0.03f, 0.05f, 0.08f, 0.88f));
            CreateTopTitle(pausePanel.transform, "PAUSED", 60f, Color.white);
            var pauseStack = CreateButtonStack(pausePanel.transform, "PauseButtons", new Vector2(0f, -30f));
            pauseFirstBtn = CreateMenuButton(pauseStack, "BtnResume", "Resume", () => manager?.ResumeGame());
            CreateMenuButton(pauseStack, "BtnRestart", "Restart", () => manager?.RetryMission());
            CreateMenuButton(pauseStack, "BtnMainMenu", "Main Menu", () => manager?.EnterMainMenu());
            CreateMenuButton(pauseStack, "BtnControllerSetup", "Controller Setup", () => manager?.OpenControllerSetup());
            CreateMenuButton(pauseStack, "BtnSettingsPause", "Settings", OpenSettingsFromPause);
            CreateMenuButton(pauseStack, "BtnQuitPause", "Quit", () => manager?.QuitGame());

            rdrSettingsPanel = menuCanvas.gameObject.AddComponent<RdrSettingsPanel>();
            rdrSettingsPanel.BuildIfNeeded(menuCanvas.transform);
            MenuButtonFeedback.AttachToAllButtons(menuCanvas.transform);

            // Full-screen controller mapping and calibration screen.
            controllerSetupPanel = CreateFullscreenPanel(menuCanvas.transform, "ControllerSetupPanel", new Color(0.025f, 0.045f, 0.075f, 0.97f));
            controllerSetupScreen = controllerSetupPanel.AddComponent<ControllerSetupScreen>();
            controllerSetupScreen.Initialize(playerInput != null ? playerInput.CombinedFlightInput : null,
                () => manager?.CloseControllerSetup());

            // 4. Full-screen Mission Complete
            completePanel = CreateFullscreenPanel(menuCanvas.transform, "MissionCompletePanel", new Color(0.03f, 0.10f, 0.06f, 0.92f));
            CreateTopTitle(completePanel.transform, "MISSION COMPLETE", 58f, new Color(0.35f, 1f, 0.45f, 1f));
            completeSummaryText = CreateLabel(completePanel.transform, "Summary", 24f, TextAlignmentOptions.Center,
                new Vector2(120f, 220f), new Vector2(-120f, -200f));
            var compStack = CreateButtonStack(completePanel.transform, "CompleteButtons", new Vector2(0f, -190f));
            completeFirstBtn = CreateMenuButton(compStack, "BtnRetryComplete", "Retry", () => manager?.RetryMission());
            CreateMenuButton(compStack, "BtnMainComplete", "Main Menu", () => manager?.EnterMainMenu());

            // 5. Full-screen Mission Failed
            failedPanel = CreateFullscreenPanel(menuCanvas.transform, "MissionFailedPanel", new Color(0.14f, 0.04f, 0.04f, 0.92f));
            CreateTopTitle(failedPanel.transform, "MISSION FAILED", 58f, new Color(1f, 0.32f, 0.28f, 1f));
            failedReasonText = CreateLabel(failedPanel.transform, "Reason", 24f, TextAlignmentOptions.Center,
                new Vector2(120f, 220f), new Vector2(-120f, -200f));
            var failStack = CreateButtonStack(failedPanel.transform, "FailedButtons", new Vector2(0f, -190f));
            failedFirstBtn = CreateMenuButton(failStack, "BtnRetryFailed", "Retry", () => manager?.RetryMission());
            CreateMenuButton(failStack, "BtnMainFailed", "Main Menu", () => manager?.EnterMainMenu());
        }

        public void RefreshPanels()
        {
            if (manager == null) return;
            EnsurePanels();

            MissionState st = manager.CurrentState;
            if (mainMenuPanel != null) mainMenuPanel.SetActive(st == MissionState.Select);
            if (settingsPanel != null) settingsPanel.SetActive(st == MissionState.Settings);
            if (pausePanel != null) pausePanel.SetActive(st == MissionState.Paused);
            if (objectivesPanel != null) objectivesPanel.SetActive(st == MissionState.Active);
            if (completePanel != null) completePanel.SetActive(st == MissionState.Complete);
            if (failedPanel != null) failedPanel.SetActive(st == MissionState.Failed);
            if (controllerSetupPanel != null) controllerSetupPanel.SetActive(st == MissionState.ControllerSetup);
            if (st != MissionState.Paused && rdrSettingsPanel != null && rdrSettingsPanel.IsOpen)
            {
                rdrSettingsPanel.Close();
            }

            if (st == MissionState.Complete && completeSummaryText != null)
            {
                sb.Clear();
                sb.AppendFormat("Score: {0:N0}   Rating: {1}\n", manager.CurrentScore, manager.CurrentRating);
                sb.AppendFormat("Time: {0:0.0} s\n", manager.ElapsedTime);
                if (manager.ActiveMission != null && manager.ActiveMission.missionType == MissionType.TimedPath)
                {
                    sb.AppendFormat("Gates Passed: {0} / {1}\n", manager.CurrentGateIndex, manager.TotalGates);
                }
                else
                {
                    sb.AppendFormat("Kills: {0} / {1}\n", manager.TargetsDestroyed, manager.TotalTargets);
                    sb.AppendFormat("Accuracy: {0:0.0}%\n", manager.AccuracyPercent);
                }
                sb.AppendFormat("Damage Taken: {0:0}%", manager.DamageTakenPercent);
                completeSummaryText.SetText(sb);
            }
            else if (st == MissionState.Failed && failedReasonText != null)
            {
                sb.Clear();
                sb.AppendLine(manager.FailReason);
                sb.AppendFormat("\nScore: {0:N0}   Rating: {1}\n", manager.CurrentScore, manager.CurrentRating);
                sb.AppendFormat("Time: {0:0.0} s   Kills: {1} / {2}", manager.ElapsedTime, manager.TargetsDestroyed, manager.TotalTargets);
                failedReasonText.SetText(sb);
            }

            if (EventSystem.current != null)
            {
                GameObject sel = st switch
                {
                    MissionState.Select => mainFirstBtn,
                    MissionState.Settings => settingsFirstBtn,
                    MissionState.Paused => pauseFirstBtn,
                    MissionState.Complete => completeFirstBtn,
                    MissionState.Failed => failedFirstBtn,
                    MissionState.ControllerSetup => controllerSetupScreen != null ? controllerSetupScreen.FirstSelectedObject : null,
                    _ => null
                };
                EventSystem.current.SetSelectedGameObject(sel);
            }

            refreshTimer = 0f;
        }

        private void OpenSettingsFromPause()
        {
            if (rdrSettingsPanel == null) return;
            if (pausePanel != null) pausePanel.SetActive(false);
            rdrSettingsPanel.Open(
                () =>
                {
                    if (pausePanel != null) pausePanel.SetActive(true);
                    if (EventSystem.current != null && pauseFirstBtn != null) EventSystem.current.SetSelectedGameObject(pauseFirstBtn);
                },
                () =>
                {
                    if (rdrSettingsPanel != null) rdrSettingsPanel.Close();
                    manager?.OpenControllerSetup();
                });
        }

        private void LateUpdate()
        {
            if (manager == null || manager.CurrentState != MissionState.Active || objectivesText == null) return;

            refreshTimer -= Time.unscaledDeltaTime;
            if (refreshTimer > 0f) return;
            refreshTimer = 0.1f;

            sb.Clear();
            var m = manager.ActiveMission;
            if (m == null) return;

            sb.AppendLine(m.missionTitle);
            if (m.missionType == MissionType.TimedPath)
            {
                float tShow = manager.RunTimerStarted ? manager.RunElapsedTime : 0f;
                int mins = Mathf.FloorToInt(tShow / 60f);
                float secs = tShow - mins * 60f;
                sb.AppendFormat(manager.RunTimerStarted ? "TIME: {0:00}:{1:00.0}\n" : "GATE 1 TO START\n", mins, secs);
                sb.AppendFormat("GATES: {0} / {1}", manager.CurrentGateIndex, manager.TotalGates);
                if (manager.LastSplitTime > 0.01f) sb.AppendFormat("  SPLIT: {0:0.0}s", manager.LastSplitTime);
                if (manager.BestRunTime > 0.01f) sb.AppendFormat("  BEST: {0:0.0}s", manager.BestRunTime);
            }
            else
            {
                int rem = Mathf.Max(0, manager.TotalTargets - manager.TargetsDestroyed);
                sb.AppendFormat("REMAINING: {0}  |  JETS LEFT: {1}\n", rem, manager.RemainingReplacements);
                manager.AppendObjectiveChecklist(sb);
            }
            objectivesText.SetText(sb);
        }

        private void CycleDifficultyFromMenu()
        {
            var mgr = FindAnyObjectByType<JetCombat.Settings.GraphicsSettingsManager>();
            if (mgr != null) mgr.CycleEnemyDifficulty();
            if (difficultyBtnText != null)
                difficultyBtnText.text = $"Enemy Difficulty: {JetCombat.Settings.GraphicsSettingsManager.CurrentEnemyDifficulty.ToString().ToUpperInvariant()}";
        }

        private void CycleEffectsFromMenu()
        {
            var mgr = FindAnyObjectByType<JetCombat.Settings.GraphicsSettingsManager>();
            if (mgr == null) return;
            mgr.CycleEffectsLevel();
            if (effectsBtnText != null)
                effectsBtnText.text = $"Effects: {mgr.EffectsLevel.ToString().ToUpperInvariant()}";
        }

        public void OpenReplacementJetSelect(System.Action<JetCombat.Flight.JetData> onLaunch)
        {
            EnsurePanels();
            onReplacementLaunch = onLaunch;
            if (replacementJetPanel == null)
            {
                replacementJetPanel = CreateFullscreenPanel(menuCanvas.transform, "ReplacementJetPanel", new Color(0.03f, 0.06f, 0.11f, 0.88f));
                CreateTopTitle(replacementJetPanel.transform, "SELECT A NEW JET", 50f, new Color(0.32f, 0.72f, 1f, 1f));
                replacementJetInfoText = CreateLabel(replacementJetPanel.transform, "JetInfo", 26f, TextAlignmentOptions.Center,
                    new Vector2(180f, 240f), new Vector2(-180f, -200f));

                var stack = CreateButtonStack(replacementJetPanel.transform, "ReplButtons", new Vector2(0f, -150f));
                CreateMenuButton(stack, "BtnPrevJet", "< Previous Jet", () => CycleReplacementJet(-1));
                CreateMenuButton(stack, "BtnNextJet", "Next Jet >", () => CycleReplacementJet(1));
                CreateMenuButton(stack, "BtnLaunchRepl", "Launch Replacement", () =>
                {
                    replacementJetPanel.SetActive(false);
                    var chosen = (replacementCatalog != null && replacementCatalog.Length > 0)
                        ? replacementCatalog[Mathf.Clamp(replacementIndex, 0, replacementCatalog.Length - 1)]
                        : null;
                    onReplacementLaunch?.Invoke(chosen);
                });
            }

            var configs = Resources.FindObjectsOfTypeAll<MenuConfigData>();
            replacementCatalog = (configs != null && configs.Length > 0) ? configs[0].jets : null;
            replacementIndex = 0;
            RefreshReplacementJetInfo();
            replacementJetPanel.SetActive(true);
        }

        private void CycleReplacementJet(int delta)
        {
            if (replacementCatalog == null || replacementCatalog.Length == 0) return;
            for (int step = 0; step < replacementCatalog.Length; step++)
            {
                replacementIndex = (replacementIndex + delta + replacementCatalog.Length) % replacementCatalog.Length;
                if (replacementCatalog[replacementIndex] != null && !replacementCatalog[replacementIndex].isLocked) break;
            }
            RefreshReplacementJetInfo();
        }

        private void RefreshReplacementJetInfo()
        {
            if (replacementJetInfoText == null) return;
            var j = (replacementCatalog != null && replacementCatalog.Length > 0)
                ? replacementCatalog[Mathf.Clamp(replacementIndex, 0, replacementCatalog.Length - 1)]
                : null;
            string jName = j != null ? j.jetDisplayName : "F-16C Viper";
            string remText = manager != null ? $"Replacements Remaining: {manager.RemainingReplacements}" : "";
            replacementJetInfoText.text = $"{jName}\nAirbase Ready — Fresh Loadout & Full Fuel\n\n{remText}";
        }

        public static void SetFlightHudVisible(bool visible)
        {
            if (instance == null) instance = FindAnyObjectByType<MissionHUD>();
            if (instance == null) return;
            instance.ApplyFlightHudVisibility(visible);
        }

        private void ApplyFlightHudVisibility(bool visible)
        {
            if (!visible)
            {
                hiddenFlightHudBehaviours.Clear();
                CacheAndHide<FighterHUDController>();
                CacheAndHide<WeaponHUD>();
                CacheAndHide<SeekerHUD>();
                CacheAndHide<PitchLadderUI>();
                CacheAndHide<FlightPathMarkerUI>();
                CacheAndHide<FlightWarningsUI>();
                CacheAndHide<HeadingTapeUI>();
                CacheAndHide<BombImpactMarker>();
                CacheAndHide<GroundEnemyMarkerHUD>();
                CacheAndHide<RWRHUD>();
            }
            else
            {
                for (int i = 0; i < hiddenFlightHudBehaviours.Count; i++)
                {
                    if (hiddenFlightHudBehaviours[i] != null) hiddenFlightHudBehaviours[i].enabled = true;
                }
                hiddenFlightHudBehaviours.Clear();
            }
        }

        private void CacheAndHide<T>() where T : MonoBehaviour
        {
            var found = FindObjectsByType<T>();
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null && found[i].enabled)
                {
                    found[i].enabled = false;
                    hiddenFlightHudBehaviours.Add(found[i]);
                }
            }
        }

        public static void ShowPilotHud(float aglMeters, float descentMps, string statusText)
        {
            if (instance == null) instance = FindAnyObjectByType<MissionHUD>();
            if (instance == null) return;
            instance.EnsurePilotAndRespawnPanels();
            if (instance.pilotHudPanel != null && !instance.pilotHudPanel.activeSelf) instance.pilotHudPanel.SetActive(true);
            if (instance.pilotHudText != null)
            {
                instance.pilotHudText.text = $"{statusText}\nALT: {Mathf.Max(0f, aglMeters):0} m\nDESC: {descentMps:0.0} m/s";
            }
        }

        public static void HidePilotHud()
        {
            if (instance == null) return;
            if (instance.pilotHudPanel != null) instance.pilotHudPanel.SetActive(false);
        }

        public static void SetRespawnCountdown(int secondsLeft)
        {
            if (instance == null) instance = FindAnyObjectByType<MissionHUD>();
            if (instance == null) return;
            instance.EnsurePilotAndRespawnPanels();
            if (instance.respawnPanelRoot != null) instance.respawnPanelRoot.SetActive(true);
            if (instance.respawnSelectButtonObj != null) instance.respawnSelectButtonObj.SetActive(false);
            if (instance.respawnCountdownText != null)
            {
                instance.respawnCountdownText.gameObject.SetActive(true);
                instance.respawnCountdownText.text = $"NEW JET IN {Mathf.Max(1, secondsLeft)}";
            }
        }

        public static void ShowRespawnButton(System.Action onSelectNewJet)
        {
            if (instance == null) instance = FindAnyObjectByType<MissionHUD>();
            if (instance == null) return;
            EnsureEventSystem();
            instance.EnsurePilotAndRespawnPanels();
            instance.onRespawnButtonClick = onSelectNewJet;
            if (instance.respawnPanelRoot != null) instance.respawnPanelRoot.SetActive(true);
            if (instance.respawnCountdownText != null) instance.respawnCountdownText.gameObject.SetActive(false);
            if (instance.respawnSelectButtonObj != null) instance.respawnSelectButtonObj.SetActive(true);
            if (EventSystem.current != null && instance.respawnSelectButtonObj != null)
            {
                EventSystem.current.SetSelectedGameObject(instance.respawnSelectButtonObj);
            }
        }

        public static void HideRespawnUI()
        {
            if (instance == null) return;
            if (instance.respawnPanelRoot != null) instance.respawnPanelRoot.SetActive(false);
            instance.onRespawnButtonClick = null;
        }

        private void EnsurePilotAndRespawnPanels()
        {
            EnsurePanels();
            if (menuCanvas == null) return;
            if (menuCanvas.GetComponent<GraphicRaycaster>() == null) menuCanvas.gameObject.AddComponent<GraphicRaycaster>();

            if (pilotHudPanel == null)
            {
                pilotHudPanel = CreatePanel(menuCanvas.transform, "PilotHudPanel",
                    new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(36f, 0f), new Vector2(260f, 120f), new Color(0.04f, 0.07f, 0.12f, 0.72f), false);
                pilotHudText = CreateLabel(pilotHudPanel.transform, "PilotHudText", 22f, TextAlignmentOptions.Left,
                    new Vector2(16f, 10f), new Vector2(-16f, -10f));
                pilotHudText.color = new Color(0.92f, 0.96f, 1f, 1f);
                pilotHudPanel.SetActive(false);
            }

            if (respawnPanelRoot == null)
            {
                respawnPanelRoot = CreatePanel(menuCanvas.transform, "EjectRespawnPanel",
                    new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 44f), new Vector2(440f, 76f), new Color(0.04f, 0.07f, 0.12f, 0.88f), true);

                respawnCountdownText = CreateLabel(respawnPanelRoot.transform, "RespawnCountdownText", 28f, TextAlignmentOptions.Center,
                    Vector2.zero, Vector2.zero);
                respawnCountdownText.color = new Color(1f, 0.82f, 0.28f, 1f);

                respawnSelectButtonObj = CreateMenuButton(respawnPanelRoot.transform, "BtnSelectNewJet", "SELECT NEW JET (Enter)", () =>
                {
                    var cb = onRespawnButtonClick;
                    HideRespawnUI();
                    cb?.Invoke();
                });
                var brt = respawnSelectButtonObj.GetComponent<RectTransform>();
                brt.anchorMin = Vector2.zero;
                brt.anchorMax = Vector2.one;
                brt.offsetMin = new Vector2(8f, 8f);
                brt.offsetMax = new Vector2(-8f, -8f);
                respawnSelectButtonObj.SetActive(false);
                respawnPanelRoot.SetActive(false);
            }
        }

        private static GameObject CreateFullscreenPanel(Transform parent, string name, Color bgCol)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var img = go.AddComponent<Image>();
            img.color = bgCol;
            img.raycastTarget = true;
            return go;
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size, Color col, bool raycast)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.color = col;
            img.raycastTarget = raycast;
            return go;
        }

        private static TMP_Text CreateTopTitle(Transform parent, string text, float fontSize, Color col)
        {
            var go = new GameObject("Title");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -90f);
            rt.sizeDelta = new Vector2(900f, 110f);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = col;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Transform CreateButtonStack(Transform parent, string name, Vector2 anchoredPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(460f, 440f);
            var vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 16f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = false;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;
            return go.transform;
        }

        private static TMP_Text CreateLabel(Transform parent, string name, float fontSize, TextAlignmentOptions align, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = fontSize;
            tmp.alignment = align;
            tmp.color = Color.white;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static GameObject CreateMenuButton(Transform parent, string name, string label, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(420f, 70f);

            var img = go.AddComponent<Image>();
            img.color = Color.white;
            img.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.interactable = true;
            btn.navigation = new Navigation { mode = Navigation.Mode.Automatic };
            btn.colors = new ColorBlock
            {
                normalColor = new Color(0.14f, 0.22f, 0.34f, 0.96f),
                highlightedColor = new Color(0.24f, 0.42f, 0.64f, 1f),
                pressedColor = new Color(0.10f, 0.16f, 0.25f, 1f),
                selectedColor = new Color(0.22f, 0.38f, 0.58f, 1f),
                disabledColor = new Color(0.2f, 0.2f, 0.2f, 0.5f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };
            btn.onClick.AddListener(onClick);

            var txt = CreateLabel(go.transform, "Label", 24f, TextAlignmentOptions.Center, Vector2.zero, Vector2.zero);
            txt.text = label;
            txt.fontStyle = FontStyles.Bold;
            return go;
        }
    }
}
