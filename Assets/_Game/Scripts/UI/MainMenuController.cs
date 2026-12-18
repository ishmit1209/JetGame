using System.Collections.Generic;
using JetCombat.Flight;
using JetCombat.Missions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace JetCombat.UI
{
    public enum MainMenuScreen
    {
        Home = 0,
        ModeSelect = 1,
        MapSelect = 2,
        JetHangar = 3,
        Multiplayer = 4,
        Settings = 5,
        Donate = 6,
        MissionSelect = 7,
        DifficultySelect = 8
    }

    /// <summary>
    /// Full uGUI Main Menu controller for MenuShowcase:
    /// Home Screen -> Single Player (3 Mode Cards -> 5-Slot Map Select -> War Thunder Hangar Jet Select).
    /// Zero per-frame allocations.
    /// </summary>
    public class MainMenuController : MonoBehaviour
    {
        [SerializeField] private MenuConfigData menuConfig;
        [SerializeField] private ShowcaseLoopDirector showcaseDirector;
        [SerializeField] private AudioSource uiAudioSource;
        [SerializeField, Min(0.05f)] private float fadeDuration = 0.3f;

        private Canvas menuCanvas;
        private GameObject backgroundContainer;
        private Image homeBgImage;
        private Image homeBlurImage;
        private float blurAlpha;
        private float targetBlurAlpha;
        private Vector2 parallaxCurrent;
        private readonly Color statActiveColor = new Color(0.32f, 0.72f, 1f, 1f);
        private readonly Color statLockedColor = new Color(0.35f, 0.38f, 0.42f, 0.45f);

        private GameObject homePanel;
        private GameObject modeSelectPanel;
        private GameObject mapSelectPanel;
        private GameObject missionSelectPanel;
        private GameObject difficultySelectPanel;
        private GameObject jetHangarPanel;
        private GameObject multiplayerPanel;
        private GameObject settingsPanel;
        private GameObject donatePanel;

        private CanvasGroup activeCanvasGroup;
        private RectTransform homeStackRect;
        private GameObject homeFirstBtn;
        private GameObject modeFirstBtn;
        private GameObject mapFirstBtn;
        private GameObject missionFirstBtn;
        private GameObject difficultyFirstBtn;
        private GameObject hangarFirstBtn;
        private GameObject multiFirstBtn;
        private GameObject settingsFirstBtn;
        private GameObject donateFirstBtn;

        private GameObject settingsGraphicsTab;
        private GameObject settingsDisplayTab;
        private GameObject settingsControlsTab;
        private TMP_Text settingsEffectsText;
        private TMP_Text settingsDiffText;
        private RdrSettingsPanel rdrSettingsPanel;

        private TMP_Text statusToastText;
        private float toastTimer;
        private float fadeTimer;

        private MainMenuScreen currentScreen = MainMenuScreen.Home;
        private SinglePlayerModeType selectedMode = SinglePlayerModeType.FreeFly;
        private MapData selectedMap;
        private MissionData selectedMission;
        private MissionDifficulty selectedDifficulty = MissionDifficulty.Normal;
        private int selectedJetIndex;
        private readonly List<TMP_Text> missionBestScoreTexts = new List<TMP_Text>();
        private readonly List<MissionData> missionSlotData = new List<MissionData>();

        // Hangar UI references
        private TMP_Text hangarJetNameText;
        private TMP_Text hangarLockBannerText;
        private TMP_Text hangarLoadoutText;
        private TMP_Text hangarComingSoonOverlay;
        private Button hangarStartButton;
        private Image statSpeedFill;
        private Image statAgilityFill;
        private Image statFirepowerFill;
        private Image statArmourFill;

        private void Awake()
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (ArduinoHOTAS.Instance != null)
            {
                ArduinoHOTAS.Instance.lcdLine1 = "   MACH ZERO    ";
                ArduinoHOTAS.Instance.lcdLine2 = "      MENU      ";
                ArduinoHOTAS.Instance.digit = '-';
            }

            if (showcaseDirector == null) showcaseDirector = FindAnyObjectByType<ShowcaseLoopDirector>();
            EnsureEventSystem();
            EnsureAudioSource();
            MenuButtonFeedback.SharedAudioSource = uiAudioSource;
            if (menuConfig != null)
            {
                MenuButtonFeedback.SharedHoverClip = menuConfig.hoverClip;
                MenuButtonFeedback.SharedClickClip = menuConfig.clickClip;
                MenuButtonFeedback.SharedVolume = menuConfig.uiAudioVolume;
            }
            BuildAllPanels();

            MainMenuScreen initial = MainMenuScreen.Home;
            if (GameSession.IsReplacementJetSelect)
            {
                initial = MainMenuScreen.JetHangar;
                var backBtn = jetHangarPanel != null ? jetHangarPanel.transform.Find("BtnBack") : null;
                if (backBtn != null) backBtn.gameObject.SetActive(false);
                if (hangarStartButton != null)
                {
                    var lbl = hangarStartButton.GetComponentInChildren<TMP_Text>(true);
                    if (lbl != null) lbl.text = "CONFIRM";
                }
            }
            else if (GameSession.PendingMenuSection == MenuReturnSection.SinglePlayer)
            {
                initial = MainMenuScreen.ModeSelect;
                GameSession.PendingMenuSection = MenuReturnSection.Home;
            }
            else if (GameSession.PendingMenuSection == MenuReturnSection.Multiplayer)
            {
                initial = MainMenuScreen.Multiplayer;
                GameSession.PendingMenuSection = MenuReturnSection.Home;
            }
            ShowScreen(initial);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            UpdateBackgroundMotion(dt);

            if (activeCanvasGroup != null && fadeTimer < fadeDuration)
            {
                fadeTimer = Mathf.Min(fadeDuration, fadeTimer + dt);
                float t = fadeTimer / fadeDuration;
                float smooth = t * t * (3f - 2f * t);
                activeCanvasGroup.alpha = smooth;
                if (currentScreen == MainMenuScreen.Home && homeStackRect != null)
                {
                    homeStackRect.anchoredPosition = new Vector2(Mathf.Lerp(-28f, 0f, smooth), 0f);
                }
            }

            if (toastTimer > 0f)
            {
                toastTimer -= dt;
                if (toastTimer <= 0f && statusToastText != null) statusToastText.gameObject.SetActive(false);
            }

            bool isTransitioning = showcaseDirector != null && showcaseDirector.IsTransitioning;
            if (isTransitioning) return;

            if (Keyboard.current != null)
            {
                if (Keyboard.current.escapeKey.wasPressedThisFrame)
                {
                    if (rdrSettingsPanel != null && rdrSettingsPanel.IsOpen) return;
                    HandleBackNavigation();
                    return;
                }

                if (currentScreen == MainMenuScreen.JetHangar)
                {
                    if (Keyboard.current.aKey.wasPressedThisFrame || Keyboard.current.leftArrowKey.wasPressedThisFrame)
                    {
                        CycleJet(-1);
                        return;
                    }
                    if (Keyboard.current.dKey.wasPressedThisFrame || Keyboard.current.rightArrowKey.wasPressedThisFrame)
                    {
                        CycleJet(1);
                        return;
                    }
                }
            }

            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == null)
            {
                if (Keyboard.current != null && (Keyboard.current.upArrowKey.wasPressedThisFrame || Keyboard.current.downArrowKey.wasPressedThisFrame))
                {
                    SelectDefaultForCurrentScreen();
                }
            }
        }

        private void UpdateBackgroundMotion(float dt)
        {
            if (backgroundContainer == null || !backgroundContainer.activeSelf) return;

            // Smooth cross-fade to pre-blurred photo when sub-panels are open
            blurAlpha = Mathf.MoveTowards(blurAlpha, targetBlurAlpha, dt / 0.3f);
            if (homeBlurImage != null)
            {
                bool showBlur = blurAlpha > 0.001f && homeBlurImage.sprite != null;
                homeBlurImage.enabled = showBlur;
                if (showBlur) homeBlurImage.color = new Color(1f, 1f, 1f, blurAlpha);
            }

            // Live-photo slow push-in (1.0 -> 1.08 over 20 s ping-pong) + drift + 15 px mouse parallax
            float t = Time.unscaledTime;
            float zoomWave = 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI * 2f / 20f);
            float scale = 1.12f * Mathf.Lerp(1.0f, 1.08f, zoomWave);
            float driftX = Mathf.Sin(t * 0.22f) * 14f;
            float driftY = Mathf.Cos(t * 0.17f) * 8f;
            float rotZ = Mathf.Sin(t * 0.19f) * 0.55f;

            Vector2 targetParallax = Vector2.zero;
            if (Mouse.current != null && Screen.width > 0 && Screen.height > 0)
            {
                Vector2 m = Mouse.current.position.ReadValue();
                float nx = Mathf.Clamp((m.x / Screen.width) * 2f - 1f, -1f, 1f);
                float ny = Mathf.Clamp((m.y / Screen.height) * 2f - 1f, -1f, 1f);
                targetParallax = new Vector2(-nx * 15f, -ny * 15f);
            }
            parallaxCurrent = Vector2.Lerp(parallaxCurrent, targetParallax, Mathf.Clamp01(dt * 6f));

            Vector2 pos = new Vector2(driftX + parallaxCurrent.x, driftY + parallaxCurrent.y);
            Vector3 scl = new Vector3(scale, scale, 1f);
            Quaternion rot = Quaternion.Euler(0f, 0f, rotZ);

            if (homeBgImage != null)
            {
                var rt = homeBgImage.rectTransform;
                rt.anchoredPosition = pos;
                rt.localScale = scl;
                rt.localRotation = rot;
            }
            if (homeBlurImage != null)
            {
                var rt = homeBlurImage.rectTransform;
                rt.anchoredPosition = pos;
                rt.localScale = scl;
                rt.localRotation = rot;
            }
        }

        private void HandleBackNavigation()
        {
            if (GameSession.IsReplacementJetSelect) return;
            if (currentScreen == MainMenuScreen.JetHangar)
            {
                ShowScreen(selectedMode == SinglePlayerModeType.TimeTrials
                    ? MainMenuScreen.MapSelect
                    : MainMenuScreen.DifficultySelect);
            }
            else if (currentScreen == MainMenuScreen.DifficultySelect)
            {
                ShowScreen(selectedMode == SinglePlayerModeType.DestroyMission
                    ? MainMenuScreen.MissionSelect
                    : MainMenuScreen.MapSelect);
            }
            else if (currentScreen == MainMenuScreen.MissionSelect)
            {
                ShowScreen(MainMenuScreen.MapSelect);
            }
            else if (currentScreen == MainMenuScreen.MapSelect)
            {
                ShowScreen(MainMenuScreen.ModeSelect);
            }
            else if (currentScreen == MainMenuScreen.ModeSelect ||
                     currentScreen == MainMenuScreen.Multiplayer ||
                     currentScreen == MainMenuScreen.Settings ||
                     currentScreen == MainMenuScreen.Donate)
            {
                ShowScreen(MainMenuScreen.Home);
            }
        }

        private void ShowScreen(MainMenuScreen screen)
        {
            Time.timeScale = GameSession.IsReplacementJetSelect ? 0f : 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            currentScreen = screen;
            if (homePanel != null) homePanel.SetActive(screen == MainMenuScreen.Home);
            if (modeSelectPanel != null) modeSelectPanel.SetActive(screen == MainMenuScreen.ModeSelect);
            if (mapSelectPanel != null) mapSelectPanel.SetActive(screen == MainMenuScreen.MapSelect);
            if (missionSelectPanel != null) missionSelectPanel.SetActive(screen == MainMenuScreen.MissionSelect);
            if (difficultySelectPanel != null) difficultySelectPanel.SetActive(screen == MainMenuScreen.DifficultySelect);
            if (jetHangarPanel != null) jetHangarPanel.SetActive(screen == MainMenuScreen.JetHangar);
            if (multiplayerPanel != null) multiplayerPanel.SetActive(screen == MainMenuScreen.Multiplayer);
            if (settingsPanel != null) settingsPanel.SetActive(false);
            if (donatePanel != null) donatePanel.SetActive(screen == MainMenuScreen.Donate);

            if (screen == MainMenuScreen.Settings && rdrSettingsPanel != null)
            {
                if (!rdrSettingsPanel.IsOpen) rdrSettingsPanel.Open(() => ShowScreen(MainMenuScreen.Home));
            }
            else if (rdrSettingsPanel != null && rdrSettingsPanel.IsOpen)
            {
                rdrSettingsPanel.Close();
            }

            if (showcaseDirector != null)
            {
                showcaseDirector.SetHangarMode(screen == MainMenuScreen.JetHangar);
            }

            if (backgroundContainer != null)
            {
                backgroundContainer.SetActive(screen != MainMenuScreen.JetHangar);
            }
            targetBlurAlpha = (screen != MainMenuScreen.Home && screen != MainMenuScreen.JetHangar) ? 1f : 0f;

            GameObject activeObj = screen switch
            {
                MainMenuScreen.ModeSelect => modeSelectPanel,
                MainMenuScreen.MapSelect => mapSelectPanel,
                MainMenuScreen.MissionSelect => missionSelectPanel,
                MainMenuScreen.DifficultySelect => difficultySelectPanel,
                MainMenuScreen.JetHangar => jetHangarPanel,
                MainMenuScreen.Multiplayer => multiplayerPanel,
                MainMenuScreen.Settings => settingsPanel,
                MainMenuScreen.Donate => donatePanel,
                _ => homePanel
            };
            activeCanvasGroup = activeObj != null ? activeObj.GetComponent<CanvasGroup>() : null;
            fadeTimer = 0f;
            if (activeCanvasGroup != null)
            {
                activeCanvasGroup.alpha = 0f;
                activeCanvasGroup.interactable = true;
                activeCanvasGroup.blocksRaycasts = true;
            }

            if (screen == MainMenuScreen.MissionSelect) RefreshMissionBestScores();
            if (screen == MainMenuScreen.JetHangar) RefreshHangarUI();
            if (screen == MainMenuScreen.Settings) RefreshSettingsSummary();
            SelectDefaultForCurrentScreen();
        }

        private void SelectDefaultForCurrentScreen()
        {
            if (EventSystem.current == null) return;
            GameObject target = currentScreen switch
            {
                MainMenuScreen.ModeSelect => modeFirstBtn,
                MainMenuScreen.MapSelect => mapFirstBtn,
                MainMenuScreen.MissionSelect => missionFirstBtn,
                MainMenuScreen.DifficultySelect => difficultyFirstBtn,
                MainMenuScreen.JetHangar => hangarFirstBtn,
                MainMenuScreen.Multiplayer => multiFirstBtn,
                MainMenuScreen.Settings => settingsFirstBtn,
                MainMenuScreen.Donate => donateFirstBtn,
                _ => homeFirstBtn
            };
            if (target != null) EventSystem.current.SetSelectedGameObject(target);
        }

        private void EnsureAudioSource()
        {
            if (uiAudioSource == null) uiAudioSource = GetComponent<AudioSource>();
            if (uiAudioSource == null) uiAudioSource = gameObject.AddComponent<AudioSource>();
            uiAudioSource.playOnAwake = false;
            uiAudioSource.spatialBlend = 0f;
        }

        private static void EnsureEventSystem()
        {
            var all = FindObjectsByType<EventSystem>(FindObjectsSortMode.None);
            EventSystem es = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (es == null) es = all[i];
                else Destroy(all[i].gameObject);
            }
            if (es == null)
            {
                var go = new GameObject("EventSystem");
                es = go.AddComponent<EventSystem>();
            }
            var old = es.GetComponent<StandaloneInputModule>();
            if (old != null) Destroy(old);
            var uiMod = es.GetComponent<InputSystemUIInputModule>();
            if (uiMod == null) uiMod = es.gameObject.AddComponent<InputSystemUIInputModule>();
            if (uiMod.actionsAsset == null) uiMod.AssignDefaultActions();
        }

        private void BuildAllPanels()
        {
            var canvasGo = new GameObject("MainMenuCanvas");
            menuCanvas = canvasGo.AddComponent<Canvas>();
            menuCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            menuCanvas.sortingOrder = 100;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            BuildBackgroundLayer();
            BuildHomePanel();
            BuildModeSelectPanel();
            BuildMapSelectPanel();
            BuildMissionSelectPanel();
            BuildDifficultySelectPanel();
            BuildJetHangarPanel();
            BuildMultiplayerPanel();
            BuildSettingsPanel();
            BuildDonatePanel();

            rdrSettingsPanel = menuCanvas.gameObject.AddComponent<RdrSettingsPanel>();
            rdrSettingsPanel.BuildIfNeeded(menuCanvas.transform);
            MenuButtonFeedback.AttachToAllButtons(menuCanvas.transform);

            var toastGo = new GameObject("StatusToast");
            toastGo.transform.SetParent(menuCanvas.transform, false);
            var toastRt = toastGo.AddComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(0.5f, 0f);
            toastRt.anchorMax = new Vector2(0.5f, 0f);
            toastRt.pivot = new Vector2(0.5f, 0f);
            toastRt.anchoredPosition = new Vector2(0f, 36f);
            toastRt.sizeDelta = new Vector2(560f, 44f);
            statusToastText = toastGo.AddComponent<TextMeshProUGUI>();
            statusToastText.fontSize = 22f;
            statusToastText.alignment = TextAlignmentOptions.Center;
            statusToastText.color = new Color(0.92f, 0.96f, 1f, 0.95f);
            statusToastText.raycastTarget = false;
            toastGo.SetActive(false);
        }

        private void BuildBackgroundLayer()
        {
            backgroundContainer = new GameObject("BackgroundPhotos");
            backgroundContainer.transform.SetParent(menuCanvas.transform, false);
            var bgRt = backgroundContainer.AddComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;

            var clearGo = new GameObject("HomePhotoClear");
            clearGo.transform.SetParent(backgroundContainer.transform, false);
            var clearRt = clearGo.AddComponent<RectTransform>();
            clearRt.anchorMin = Vector2.zero;
            clearRt.anchorMax = Vector2.one;
            clearRt.offsetMin = Vector2.zero;
            clearRt.offsetMax = Vector2.zero;
            clearRt.localScale = new Vector3(1.12f, 1.12f, 1f);
            homeBgImage = clearGo.AddComponent<Image>();
            homeBgImage.sprite = menuConfig != null ? menuConfig.homeBackground : null;
            homeBgImage.preserveAspect = false;
            homeBgImage.color = homeBgImage.sprite != null ? Color.white : new Color(0.05f, 0.08f, 0.13f, 1f);
            homeBgImage.raycastTarget = false;

            var blurGo = new GameObject("HomePhotoBlurred");
            blurGo.transform.SetParent(backgroundContainer.transform, false);
            var blurRt = blurGo.AddComponent<RectTransform>();
            blurRt.anchorMin = Vector2.zero;
            blurRt.anchorMax = Vector2.one;
            blurRt.offsetMin = Vector2.zero;
            blurRt.offsetMax = Vector2.zero;
            blurRt.localScale = new Vector3(1.12f, 1.12f, 1f);
            homeBlurImage = blurGo.AddComponent<Image>();
            homeBlurImage.sprite = menuConfig != null ? menuConfig.homeBlurredBackground : null;
            homeBlurImage.preserveAspect = false;
            homeBlurImage.color = new Color(1f, 1f, 1f, 0f);
            homeBlurImage.raycastTarget = false;
            homeBlurImage.enabled = false;
        }

        private void BuildHomePanel()
        {
            homePanel = CreateFullPanel("HomeScreenPanel", new Color(0f, 0f, 0f, 0f));
            var scrim = CreateRect("LeftScrim", homePanel.transform, new Vector2(0f, 0f), new Vector2(0.32f, 1f), Vector2.zero, Vector2.zero);
            var scrimImg = scrim.gameObject.AddComponent<Image>();
            scrimImg.color = new Color(0.03f, 0.05f, 0.08f, 0.54f);
            scrimImg.raycastTarget = false;

            string titleStr = menuConfig != null && !string.IsNullOrEmpty(menuConfig.gameTitle) ? menuConfig.gameTitle : "MACH ZERO";
            var title = CreateLabel("GameTitle", homePanel.transform, titleStr, 72f, FontStyles.Bold, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(72f, -56f), new Vector2(760f, 110f));
            title.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);

            var stackRt = CreateRect("BottomLeftMenuStack", homePanel.transform, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(460f, 480f));
            stackRt.pivot = Vector2.zero;
            homeStackRect = stackRt;
            var vlg = stackRt.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(72, 0, 0, 72);
            vlg.spacing = 14f;
            vlg.childAlignment = TextAnchor.LowerLeft;
            vlg.childControlWidth = false;
            vlg.childControlHeight = false;

            homeFirstBtn = CreateMenuButton(stackRt, "BtnSinglePlayer", "Single Player", 360f, 62f, () => ShowScreen(MainMenuScreen.ModeSelect));
            CreateMenuButton(stackRt, "BtnMultiplayer", "Multiplayer", 360f, 62f, () => ShowScreen(MainMenuScreen.Multiplayer));
            CreateMenuButton(stackRt, "BtnSettings", "Settings", 360f, 62f, () => ShowScreen(MainMenuScreen.Settings));
            CreateMenuButton(stackRt, "BtnDonate", "Donate", 360f, 62f, () => ShowScreen(MainMenuScreen.Donate));
            CreateMenuButton(stackRt, "BtnExit", "Exit", 360f, 62f, QuitGame);
        }

        private void BuildModeSelectPanel()
        {
            modeSelectPanel = CreateFullPanel("ModeSelectPanel", new Color(0.03f, 0.05f, 0.08f, 0.80f));
            CreateHeaderBar(modeSelectPanel.transform, "SINGLE PLAYER — SELECT MODE", () => ShowScreen(MainMenuScreen.Home));

            var rowRt = CreateRect("ModeCardsRow", modeSelectPanel.transform, new Vector2(0.5f, 0.52f), new Vector2(0.5f, 0.52f), Vector2.zero, new Vector2(1680f, 600f));
            var hlg = rowRt.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 36f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;

            Sprite freeImg = menuConfig != null ? menuConfig.freeFlyPreview : null;
            Sprite destImg = menuConfig != null ? menuConfig.destroyMissionPreview : null;
            Sprite trialImg = menuConfig != null ? menuConfig.timeTrialsPreview : null;

            modeFirstBtn = CreateCardButton(rowRt, "CardFreeFly", "FREE FLY", "Open alpine airspace, no hostile fire", freeImg, false, () =>
            {
                selectedMode = SinglePlayerModeType.FreeFly;
                ShowScreen(MainMenuScreen.MapSelect);
            });
            CreateCardButton(rowRt, "CardDestroy", "DESTROY MISSION", "Strike enemy armour & radar sites", destImg, false, () =>
            {
                selectedMode = SinglePlayerModeType.DestroyMission;
                ShowScreen(MainMenuScreen.MapSelect);
            });
            CreateCardButton(rowRt, "CardTimeTrials", "TIME TRIALS", "Race through alpine sky gates", trialImg, false, () =>
            {
                selectedMode = SinglePlayerModeType.TimeTrials;
                ShowScreen(MainMenuScreen.MapSelect);
            });
        }

        private void BuildMapSelectPanel()
        {
            mapSelectPanel = CreateFullPanel("MapSelectPanel", new Color(0.03f, 0.05f, 0.08f, 0.84f));
            CreateHeaderBar(mapSelectPanel.transform, "SELECT MAP", () => ShowScreen(MainMenuScreen.ModeSelect));

            var rowRt = CreateRect("MapSlotsRow", mapSelectPanel.transform, new Vector2(0.5f, 0.50f), new Vector2(0.5f, 0.50f), Vector2.zero, new Vector2(1760f, 520f));
            var hlg = rowRt.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 22f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;

            MapData[] maps = menuConfig != null && menuConfig.maps != null ? menuConfig.maps : System.Array.Empty<MapData>();
            for (int i = 0; i < 5; i++)
            {
                MapData md = i < maps.Length ? maps[i] : null;
                string mName = md != null ? md.mapName : $"Sector 0{i + 1}";
                bool locked = md == null || md.isLocked;
                string sub = locked ? (md != null ? md.lockedLabel : "Coming soon") : "Ready for Sortie";
                Sprite prev = md != null ? md.previewSprite : null;

                MapData captured = md;
                GameObject card = CreateSmallMapCard(rowRt, $"MapSlot_{i}", mName, sub, prev, locked, () =>
                {
                    if (locked || captured == null) { ShowToast("Map coming soon"); return; }
                    selectedMap = captured;
                    if (selectedMode == SinglePlayerModeType.DestroyMission)
                    {
                        ShowScreen(MainMenuScreen.MissionSelect);
                    }
                    else if (selectedMode == SinglePlayerModeType.FreeFly)
                    {
                        ShowScreen(MainMenuScreen.DifficultySelect);
                    }
                    else
                    {
                        ShowScreen(MainMenuScreen.JetHangar);
                    }
                });
                if (i == 0) mapFirstBtn = card;
            }
        }

        private void BuildMissionSelectPanel()
        {
            missionSelectPanel = CreateFullPanel("MissionSelectPanel", new Color(0.03f, 0.05f, 0.08f, 0.86f));
            CreateHeaderBar(missionSelectPanel.transform, "SELECT MISSION", () => ShowScreen(MainMenuScreen.MapSelect));

            var rowRt = CreateRect("MissionCardsRow", missionSelectPanel.transform, new Vector2(0.5f, 0.50f), new Vector2(0.5f, 0.50f), Vector2.zero, new Vector2(1760f, 520f));
            var hlg = rowRt.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 18f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;

            missionBestScoreTexts.Clear();
            missionSlotData.Clear();
            MissionData[] missions = menuConfig != null && menuConfig.missions != null ? menuConfig.missions : System.Array.Empty<MissionData>();

            for (int i = 0; i < 5; i++)
            {
                MissionData md = i < missions.Length ? missions[i] : null;
                bool locked = md == null || md.comingSoon;
                int num = md != null ? md.missionNumber : (i + 1);
                string title = md != null && !string.IsNullOrEmpty(md.missionTitle) ? md.missionTitle : $"Operation 0{num}";
                string objType = md != null && !string.IsNullOrEmpty(md.objectiveSummary)
                    ? md.objectiveSummary
                    : (md != null ? md.missionType.ToString().ToUpper() : "CLASSIFIED");
                string briefing = locked
                    ? "COMING SOON"
                    : (md != null && !string.IsNullOrEmpty(md.missionSubtitle) ? md.missionSubtitle : "Eliminate enemy base defenses and key targets.");

                MissionData captured = md;
                GameObject card = CreateMissionCard(rowRt, $"MissionSlot_{i}", num, title, objType, briefing, locked, out TMP_Text bestScoreTxt, () =>
                {
                    if (locked || captured == null) { ShowToast("Mission coming soon"); return; }
                    selectedMission = captured;
                    ShowScreen(MainMenuScreen.DifficultySelect);
                });
                missionBestScoreTexts.Add(bestScoreTxt);
                missionSlotData.Add(md);
                if (i == 0) missionFirstBtn = card;
            }
            RefreshMissionBestScores();
        }

        private void RefreshMissionBestScores()
        {
            for (int i = 0; i < missionBestScoreTexts.Count && i < missionSlotData.Count; i++)
            {
                TMP_Text txt = missionBestScoreTexts[i];
                if (txt == null) continue;
                MissionData md = missionSlotData[i];
                if (md == null || md.comingSoon)
                {
                    txt.text = "LOCKED";
                }
                else
                {
                    int best = PlayerPrefs.GetInt(md.BestScorePrefKey, 0);
                    txt.text = best > 0 ? $"BEST SCORE: {best:N0}" : "BEST SCORE: --";
                }
            }
        }

        private void BuildDifficultySelectPanel()
        {
            difficultySelectPanel = CreateFullPanel("DifficultySelectPanel", new Color(0.03f, 0.05f, 0.08f, 0.86f));
            CreateHeaderBar(difficultySelectPanel.transform, "SELECT DIFFICULTY", () =>
            {
                ShowScreen(selectedMode == SinglePlayerModeType.DestroyMission
                    ? MainMenuScreen.MissionSelect
                    : MainMenuScreen.MapSelect);
            });

            var rowRt = CreateRect("DifficultyRow", difficultySelectPanel.transform, new Vector2(0.5f, 0.50f), new Vector2(0.5f, 0.50f), Vector2.zero, new Vector2(1680f, 460f));
            var hlg = rowRt.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 24f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;

            MissionDifficulty[] diffs =
            {
                MissionDifficulty.Easy,
                MissionDifficulty.Normal,
                MissionDifficulty.Hard,
                MissionDifficulty.Extreme
            };
            Color[] accents =
            {
                new Color(0.32f, 0.82f, 0.46f, 1f),
                new Color(0.32f, 0.72f, 1f, 1f),
                new Color(0.96f, 0.62f, 0.20f, 1f),
                new Color(0.95f, 0.28f, 0.28f, 1f)
            };

            for (int i = 0; i < diffs.Length; i++)
            {
                MissionDifficulty d = diffs[i];
                MissionData.GetDifficultySpec(d, out int groundCount, out float weaponShare, out int jets, out float skill);
                int sharePct = Mathf.RoundToInt(weaponShare * 100f);
                int skillPct = Mathf.RoundToInt(skill * 100f);
                string details =
                    $"Ground Targets: {groundCount}\n" +
                    $"Weapon Vehicles: {sharePct}%\n" +
                    $"Enemy Jets: {jets}\n" +
                    $"AI Skill: {skillPct}%";

                GameObject card = CreateDifficultyCard(rowRt, $"Diff_{d}", d.ToString().ToUpper(), details, accents[i], () =>
                {
                    selectedDifficulty = d;
                    ShowScreen(MainMenuScreen.JetHangar);
                });
                if (d == MissionDifficulty.Normal) difficultyFirstBtn = card;
            }
        }

        private void BuildJetHangarPanel()
        {
            jetHangarPanel = CreateFullPanel("JetHangarPanel", new Color(0f, 0f, 0f, 0f));
            CreateHeaderBar(jetHangarPanel.transform, "HANGAR — SELECT AIRCRAFT", () =>
            {
                ShowScreen(selectedMode == SinglePlayerModeType.TimeTrials
                    ? MainMenuScreen.MapSelect
                    : MainMenuScreen.DifficultySelect);
            });

            // Left info & stats card
            var leftCard = CreateRect("HangarStatsCard", jetHangarPanel.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(72f, -20f), new Vector2(460f, 520f));
            leftCard.pivot = new Vector2(0f, 0.5f);
            leftCard.gameObject.AddComponent<Image>().color = new Color(0.04f, 0.06f, 0.10f, 0.84f);

            hangarJetNameText = CreateLabel("JetNameText", leftCard, "F-16 VIPER", 38f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(24f, -32f), new Vector2(-48f, 50f));

            hangarLockBannerText = CreateLabel("LockBannerText", leftCard, string.Empty, 20f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(24f, -84f), new Vector2(-48f, 28f));
            hangarLockBannerText.color = new Color(1f, 0.58f, 0.28f, 1f);

            statSpeedFill = CreateStatBar(leftCard, "SPEED", -135f);
            statAgilityFill = CreateStatBar(leftCard, "AGILITY", -195f);
            statFirepowerFill = CreateStatBar(leftCard, "FIREPOWER", -255f);
            statArmourFill = CreateStatBar(leftCard, "ARMOUR", -315f);

            hangarLoadoutText = CreateLabel("LoadoutText", leftCard, "", 18f, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(24f, -385f), new Vector2(-48f, 110f));
            hangarLoadoutText.color = new Color(0.82f, 0.88f, 0.95f, 1f);

            // Centered COMING SOON overlay for locked jets
            hangarComingSoonOverlay = CreateLabel("HangarComingSoonOverlay", jetHangarPanel.transform, "COMING SOON", 72f, FontStyles.Bold, TextAlignmentOptions.Center,
                new Vector2(0.5f, 0.52f), new Vector2(0.5f, 0.52f), Vector2.zero, new Vector2(760f, 110f));
            hangarComingSoonOverlay.GetComponent<RectTransform>().pivot = new Vector2(0.5f, 0.5f);
            hangarComingSoonOverlay.color = new Color(1f, 0.72f, 0.30f, 0.96f);
            hangarComingSoonOverlay.gameObject.SetActive(false);

            // Bottom center Left / Start / Right controls
            var bottomRow = CreateRect("HangarControlsRow", jetHangarPanel.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 56f), new Vector2(760f, 76f));
            bottomRow.pivot = new Vector2(0.5f, 0f);
            var hlg = bottomRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 20f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;

            CreateMenuButton(bottomRow, "BtnPrevJet", "< PREV", 160f, 64f, () => CycleJet(-1));
            var startGo = CreateMenuButton(bottomRow, "BtnStartSortie", "START SORTIE", 320f, 68f, LaunchSortie);
            hangarFirstBtn = startGo;
            hangarStartButton = startGo.GetComponent<Button>();
            CreateMenuButton(bottomRow, "BtnNextJet", "NEXT >", 160f, 64f, () => CycleJet(1));
        }

        private void BuildMultiplayerPanel()
        {
            multiplayerPanel = CreateFullPanel("MultiplayerPanel", new Color(0.03f, 0.05f, 0.08f, 0.88f));
            CreateHeaderBar(multiplayerPanel.transform, "MULTIPLAYER", () => ShowScreen(MainMenuScreen.Home));

            var lbl = CreateLabel("MultiComingSoon", multiplayerPanel.transform, "MULTIPLAYER — COMING SOON", 42f, FontStyles.Bold, TextAlignmentOptions.Center,
                new Vector2(0.5f, 0.54f), new Vector2(0.5f, 0.54f), Vector2.zero, new Vector2(820f, 80f));
            lbl.GetComponent<RectTransform>().pivot = new Vector2(0.5f, 0.5f);

            multiFirstBtn = CreateMenuButton(multiplayerPanel.transform, "BtnMultiBack", "BACK TO HOME", 280f, 58f, () => ShowScreen(MainMenuScreen.Home),
                new Vector2(0.5f, 0.40f), new Vector2(0.5f, 0.40f), new Vector2(-140f, 29f));
        }

        private void BuildSettingsPanel()
        {
            settingsPanel = CreateFullPanel("SettingsPanel", new Color(0.03f, 0.05f, 0.08f, 0.90f));
            CreateHeaderBar(settingsPanel.transform, "SETTINGS", () => ShowScreen(MainMenuScreen.Home));

            var tabRow = CreateRect("SettingsTabs", settingsPanel.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(72f, -128f), new Vector2(720f, 54f));
            tabRow.pivot = new Vector2(0f, 1f);
            var hlg = tabRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 14f;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;

            settingsFirstBtn = CreateMenuButton(tabRow, "TabGraphics", "GRAPHICS", 210f, 50f, () => ShowSettingsTab(0));
            CreateMenuButton(tabRow, "TabDisplay", "DISPLAY", 210f, 50f, () => ShowSettingsTab(1));
            CreateMenuButton(tabRow, "TabControls", "CONTROLS", 210f, 50f, () => ShowSettingsTab(2));

            // Graphics Tab
            settingsGraphicsTab = CreateRect("GraphicsTab", settingsPanel.transform, new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero).gameObject;
            settingsGraphicsTab.GetComponent<RectTransform>().offsetMin = new Vector2(72f, 80f);
            settingsGraphicsTab.GetComponent<RectTransform>().offsetMax = new Vector2(-72f, -200f);
            var gfxStack = CreateRect("GfxStack", settingsGraphicsTab.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(460f, 220f));
            gfxStack.pivot = new Vector2(0f, 1f);
            var gvlg = gfxStack.gameObject.AddComponent<VerticalLayoutGroup>();
            gvlg.spacing = 14f;
            gvlg.childControlWidth = false;
            gvlg.childControlHeight = false;
            var fxBtn = CreateMenuButton(gfxStack, "BtnCycleEffects", "Effects: LOW", 360f, 56f, () =>
            {
                var mgr = FindAnyObjectByType<JetCombat.Settings.GraphicsSettingsManager>();
                if (mgr != null) mgr.CycleEffectsLevel();
                RefreshSettingsSummary();
            });
            settingsEffectsText = fxBtn.GetComponentInChildren<TMP_Text>();
            var diffBtn = CreateMenuButton(gfxStack, "BtnCycleDiff", "Enemy Difficulty: NORMAL", 360f, 56f, () =>
            {
                var mgr = FindAnyObjectByType<JetCombat.Settings.GraphicsSettingsManager>();
                if (mgr != null) mgr.CycleEnemyDifficulty();
                RefreshSettingsSummary();
            });
            settingsDiffText = diffBtn.GetComponentInChildren<TMP_Text>();

            // Display Tab
            settingsDisplayTab = CreateRect("DisplayTab", settingsPanel.transform, new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero).gameObject;
            settingsDisplayTab.GetComponent<RectTransform>().offsetMin = new Vector2(72f, 80f);
            settingsDisplayTab.GetComponent<RectTransform>().offsetMax = new Vector2(-72f, -200f);
            CreateLabel("DisplayNote", settingsDisplayTab.transform, "Display settings (Resolution, VSync, FOV, Brightness, UI Scale) — full controls in Part E.", 24f, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 80f));

            // Controls Tab
            settingsControlsTab = CreateRect("ControlsTab", settingsPanel.transform, new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero).gameObject;
            settingsControlsTab.GetComponent<RectTransform>().offsetMin = new Vector2(72f, 80f);
            settingsControlsTab.GetComponent<RectTransform>().offsetMax = new Vector2(-72f, -200f);
            CreateLabel("ControlsNote", settingsControlsTab.transform, "Control schemes (Mouse Aim, Keyboard + Joystick) & rebinding — full controls in Part E.", 24f, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 80f));

            ShowSettingsTab(0);
        }

        private void ShowSettingsTab(int tab)
        {
            if (settingsGraphicsTab != null) settingsGraphicsTab.SetActive(tab == 0);
            if (settingsDisplayTab != null) settingsDisplayTab.SetActive(tab == 1);
            if (settingsControlsTab != null) settingsControlsTab.SetActive(tab == 2);
        }

        private void RefreshSettingsSummary()
        {
            var mgr = FindAnyObjectByType<JetCombat.Settings.GraphicsSettingsManager>();
            if (settingsEffectsText != null)
            {
                string fx = mgr != null ? mgr.EffectsLevel.ToString().ToUpperInvariant() : "LOW";
                settingsEffectsText.text = $"Effects: {fx}";
            }
            if (settingsDiffText != null)
            {
                settingsDiffText.text = $"Enemy Difficulty: {JetCombat.Settings.GraphicsSettingsManager.CurrentEnemyDifficulty.ToString().ToUpperInvariant()}";
            }
        }

        private void BuildDonatePanel()
        {
            donatePanel = CreateFullPanel("DonatePanel", new Color(0.03f, 0.05f, 0.08f, 0.88f));
            CreateHeaderBar(donatePanel.transform, "DONATE", () => ShowScreen(MainMenuScreen.Home));

            var qrRt = CreateRect("DonateQrPlaceholder", donatePanel.transform, new Vector2(0.5f, 0.58f), new Vector2(0.5f, 0.58f), Vector2.zero, new Vector2(280f, 280f));
            var qrImg = qrRt.gameObject.AddComponent<Image>();
            qrImg.sprite = menuConfig != null ? menuConfig.donateQrSprite : null;
            qrImg.color = (menuConfig != null && menuConfig.donateQrSprite != null) ? Color.white : new Color(0.14f, 0.20f, 0.28f, 0.9f);
            if (menuConfig == null || menuConfig.donateQrSprite == null)
            {
                var ph = CreateLabel("QrComingSoon", qrRt, "QR CODE\nCOMING SOON", 24f, FontStyles.Bold, TextAlignmentOptions.Center,
                    Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                ph.GetComponent<RectTransform>().pivot = new Vector2(0.5f, 0.5f);
            }

            string thanks = menuConfig != null && !string.IsNullOrEmpty(menuConfig.donateThankYouText)
                ? menuConfig.donateThankYouText
                : "Thank you for supporting development!";
            var tLbl = CreateLabel("DonateThanks", donatePanel.transform, thanks, 26f, FontStyles.Normal, TextAlignmentOptions.Center,
                new Vector2(0.5f, 0.34f), new Vector2(0.5f, 0.34f), Vector2.zero, new Vector2(760f, 60f));
            tLbl.GetComponent<RectTransform>().pivot = new Vector2(0.5f, 0.5f);

            donateFirstBtn = CreateMenuButton(donatePanel.transform, "BtnDonateBack", "BACK TO HOME", 280f, 58f, () => ShowScreen(MainMenuScreen.Home),
                new Vector2(0.5f, 0.22f), new Vector2(0.5f, 0.22f), new Vector2(-140f, 29f));
        }

        private void CycleJet(int delta)
        {
            JetData[] jets = menuConfig != null ? menuConfig.jets : null;
            if (jets == null || jets.Length == 0) return;
            if (showcaseDirector != null && showcaseDirector.IsTransitioning) return;

            int nextIndex = (selectedJetIndex + delta + jets.Length) % jets.Length;
            if (showcaseDirector != null)
            {
                if (activeCanvasGroup != null) activeCanvasGroup.interactable = false;
                showcaseDirector.StartDollyTransition(
                    delta,
                    () =>
                    {
                        selectedJetIndex = nextIndex;
                        RefreshHangarUI();
                    },
                    () =>
                    {
                        if (activeCanvasGroup != null) activeCanvasGroup.interactable = true;
                        SelectDefaultForCurrentScreen();
                    });
            }
            else
            {
                selectedJetIndex = nextIndex;
                RefreshHangarUI();
            }
        }

        private void RefreshHangarUI()
        {
            JetData[] jets = menuConfig != null ? menuConfig.jets : null;
            JetData j = (jets != null && jets.Length > 0) ? jets[Mathf.Clamp(selectedJetIndex, 0, jets.Length - 1)] : null;
            if (j == null)
            {
                if (hangarJetNameText != null) hangarJetNameText.text = "NO AIRCRAFT";
                if (hangarStartButton != null) hangarStartButton.interactable = false;
                if (hangarComingSoonOverlay != null) hangarComingSoonOverlay.gameObject.SetActive(false);
                if (showcaseDirector != null) showcaseDirector.SetJetVisible(false);
                return;
            }

            bool locked = j.isLocked;
            if (showcaseDirector != null) showcaseDirector.SetJetVisible(!locked);
            if (hangarComingSoonOverlay != null)
            {
                hangarComingSoonOverlay.gameObject.SetActive(locked);
                if (locked)
                {
                    hangarComingSoonOverlay.text = "COMING SOON";
                }
            }

            if (hangarJetNameText != null) hangarJetNameText.text = j.jetDisplayName.ToUpperInvariant();
            if (hangarLockBannerText != null) hangarLockBannerText.text = locked ? "LOCKED / COMING SOON" : "READY FOR COMBAT";
            if (hangarLoadoutText != null) hangarLoadoutText.text = locked ? "AIRCRAFT IN DEVELOPMENT" : $"LOADOUT:\n{j.loadoutSummary}";

            Color barColor = locked ? statLockedColor : statActiveColor;
            if (statSpeedFill != null) { statSpeedFill.fillAmount = locked ? 0f : j.statSpeed; statSpeedFill.color = barColor; }
            if (statAgilityFill != null) { statAgilityFill.fillAmount = locked ? 0f : j.statAgility; statAgilityFill.color = barColor; }
            if (statFirepowerFill != null) { statFirepowerFill.fillAmount = locked ? 0f : j.statFirepower; statFirepowerFill.color = barColor; }
            if (statArmourFill != null) { statArmourFill.fillAmount = locked ? 0f : j.statArmour; statArmourFill.color = barColor; }

            if (hangarStartButton != null) hangarStartButton.interactable = !locked;
        }

        private void LaunchSortie()
        {
            JetData[] jets = menuConfig != null ? menuConfig.jets : null;
            JetData chosenJet = (jets != null && jets.Length > 0) ? jets[Mathf.Clamp(selectedJetIndex, 0, jets.Length - 1)] : null;
            if (chosenJet != null && chosenJet.isLocked)
            {
                ShowToast("Selected aircraft is locked");
                return;
            }

            if (GameSession.IsReplacementJetSelect)
            {
                var cb = GameSession.OnReplacementJetConfirmed;
                GameSession.IsReplacementJetSelect = false;
                GameSession.OnReplacementJetConfirmed = null;
                cb?.Invoke(chosenJet);
                SceneManager.UnloadSceneAsync("MenuShowcase");
                return;
            }

            MapData map = selectedMap;
            if (map == null && menuConfig != null && menuConfig.maps != null && menuConfig.maps.Length > 0)
            {
                map = menuConfig.maps[0];
            }

            GameSession.SetSinglePlayerLaunch(selectedMode, map, chosenJet, selectedMission, selectedDifficulty);
            string targetScene = map != null && !string.IsNullOrEmpty(map.sceneName) ? map.sceneName : "FlightTest";
            SceneManager.LoadScene(targetScene);
        }

        private GameObject CreateFullPanel(string name, Color bgColor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(menuCanvas.transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            if (bgColor.a > 0.001f)
            {
                var img = go.AddComponent<Image>();
                img.color = bgColor;
            }
            go.AddComponent<CanvasGroup>();
            return go;
        }

        private void CreateHeaderBar(Transform parent, string heading, UnityEngine.Events.UnityAction onBack)
        {
            var title = CreateLabel("HeaderTitle", parent, heading, 44f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(72f, -44f), new Vector2(-340f, 64f));
            title.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);

            CreateMenuButton(parent, "BtnBack", "< BACK (ESC)", 220f, 52f, onBack,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-292f, -44f));
        }

        private Image CreateStatBar(Transform parent, string label, float yPos)
        {
            CreateLabel($"Lbl_{label}", parent, label, 18f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, yPos), new Vector2(140f, 26f));

            var bg = CreateRect($"BarBg_{label}", parent, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(170f, yPos - 4f), new Vector2(-194f, 16f));
            bg.pivot = new Vector2(0f, 1f);
            bg.gameObject.AddComponent<Image>().color = new Color(0.14f, 0.18f, 0.24f, 1f);

            var fillGo = new GameObject($"Fill_{label}");
            fillGo.transform.SetParent(bg, false);
            var frt = fillGo.AddComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            var fImg = fillGo.AddComponent<Image>();
            fImg.color = new Color(0.32f, 0.72f, 1f, 1f);
            fImg.type = Image.Type.Filled;
            fImg.fillMethod = Image.FillMethod.Horizontal;
            return fImg;
        }

        private GameObject CreateCardButton(Transform parent, string name, string title, string subtitle, Sprite preview, bool locked, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(520f, 540f);
            var bg = go.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.12f, 0.18f, 0.94f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            var colors = btn.colors;
            colors.normalColor = new Color(0.08f, 0.12f, 0.18f, 0.94f);
            colors.highlightedColor = new Color(0.18f, 0.30f, 0.46f, 1f);
            colors.selectedColor = new Color(0.18f, 0.30f, 0.46f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(() => { PlayUiClip(menuConfig != null ? menuConfig.clickClip : null); onClick?.Invoke(); });
            AddHoverHook(go);

            var imgRt = CreateRect("Preview", go.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -14f), new Vector2(-28f, 320f));
            imgRt.pivot = new Vector2(0.5f, 1f);
            var pImg = imgRt.gameObject.AddComponent<Image>();
            pImg.sprite = preview;
            pImg.preserveAspect = false;
            pImg.color = preview != null ? Color.white : new Color(0.15f, 0.2f, 0.28f, 1f);
            pImg.raycastTarget = false;

            var tLbl = CreateLabel("Title", go.transform, title, 34f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(22f, 112f), new Vector2(-44f, 44f));
            tLbl.GetComponent<RectTransform>().pivot = Vector2.zero;

            var sLbl = CreateLabel("Subtitle", go.transform, subtitle, 20f, FontStyles.Normal, TextAlignmentOptions.Left,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(22f, 44f), new Vector2(-44f, 60f));
            sLbl.GetComponent<RectTransform>().pivot = Vector2.zero;
            sLbl.color = new Color(0.75f, 0.84f, 0.94f, 1f);

            return go;
        }

        private GameObject CreateSmallMapCard(Transform parent, string name, string title, string subtitle, Sprite preview, bool locked, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(328f, 440f);
            var bg = go.AddComponent<Image>();
            bg.color = locked ? new Color(0.06f, 0.08f, 0.11f, 0.78f) : new Color(0.09f, 0.14f, 0.21f, 0.95f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(() => { PlayUiClip(menuConfig != null ? menuConfig.clickClip : null); onClick?.Invoke(); });
            AddHoverHook(go);

            var imgRt = CreateRect("Preview", go.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -10f), new Vector2(-20f, 240f));
            imgRt.pivot = new Vector2(0.5f, 1f);
            var pImg = imgRt.gameObject.AddComponent<Image>();
            pImg.sprite = preview;
            pImg.color = locked ? new Color(0.35f, 0.35f, 0.38f, 1f) : Color.white;
            pImg.raycastTarget = false;

            var tLbl = CreateLabel("Title", go.transform, title, 26f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 96f), new Vector2(-32f, 40f));
            tLbl.GetComponent<RectTransform>().pivot = Vector2.zero;

            var sLbl = CreateLabel("Sub", go.transform, subtitle, 20f, FontStyles.Normal, TextAlignmentOptions.Left,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 34f), new Vector2(-32f, 52f));
            sLbl.GetComponent<RectTransform>().pivot = Vector2.zero;
            sLbl.color = locked ? new Color(1f, 0.65f, 0.35f, 1f) : new Color(0.45f, 0.92f, 0.60f, 1f);

            return go;
        }

        private GameObject CreateMissionCard(Transform parent, string name, int missionNumber, string title, string objectiveType, string briefing, bool locked, out TMP_Text bestScoreText, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(332f, 480f);
            var bg = go.AddComponent<Image>();
            bg.color = locked ? new Color(0.06f, 0.08f, 0.11f, 0.78f) : new Color(0.09f, 0.14f, 0.21f, 0.95f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(() => { PlayUiClip(menuConfig != null ? menuConfig.clickClip : null); onClick?.Invoke(); });
            AddHoverHook(go);

            var numLbl = CreateLabel("Num", go.transform, $"MISSION {missionNumber:00}", 20f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -20f), new Vector2(-36f, 28f));
            numLbl.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);
            numLbl.color = locked ? new Color(0.55f, 0.60f, 0.66f, 1f) : new Color(0.32f, 0.72f, 1f, 1f);

            var titleLbl = CreateLabel("Title", go.transform, title, 28f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -56f), new Vector2(-36f, 70f));
            titleLbl.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);
            titleLbl.color = locked ? new Color(0.62f, 0.66f, 0.72f, 1f) : Color.white;

            var objLbl = CreateLabel("ObjType", go.transform, objectiveType, 18f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -138f), new Vector2(-36f, 34f));
            objLbl.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);
            objLbl.color = locked ? new Color(0.95f, 0.58f, 0.30f, 0.85f) : new Color(0.98f, 0.76f, 0.28f, 1f);

            var briefLbl = CreateLabel("Briefing", go.transform, briefing, 19f, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -184f), new Vector2(-36f, 200f));
            briefLbl.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);
            briefLbl.textWrappingMode = TextWrappingModes.Normal;
            briefLbl.color = locked ? new Color(0.60f, 0.64f, 0.70f, 0.85f) : new Color(0.82f, 0.88f, 0.95f, 1f);

            bestScoreText = CreateLabel("BestScore", go.transform, "BEST SCORE: --", 20f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(18f, 24f), new Vector2(-36f, 34f));
            bestScoreText.GetComponent<RectTransform>().pivot = Vector2.zero;
            bestScoreText.color = locked ? new Color(0.95f, 0.58f, 0.30f, 1f) : new Color(0.45f, 0.92f, 0.60f, 1f);

            return go;
        }

        private GameObject CreateDifficultyCard(Transform parent, string name, string title, string details, Color accentColor, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(390f, 420f);
            var bg = go.AddComponent<Image>();
            bg.color = new Color(0.09f, 0.14f, 0.21f, 0.95f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            var colors = btn.colors;
            colors.normalColor = new Color(0.09f, 0.14f, 0.21f, 0.95f);
            colors.highlightedColor = new Color(0.18f, 0.30f, 0.46f, 1f);
            colors.selectedColor = new Color(0.18f, 0.30f, 0.46f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(() => { PlayUiClip(menuConfig != null ? menuConfig.clickClip : null); onClick?.Invoke(); });
            AddHoverHook(go);

            var barRt = CreateRect("AccentBar", go.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(0f, 10f));
            barRt.pivot = new Vector2(0.5f, 1f);
            var barImg = barRt.gameObject.AddComponent<Image>();
            barImg.color = accentColor;
            barImg.raycastTarget = false;

            var tLbl = CreateLabel("Title", go.transform, title, 34f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(24f, -34f), new Vector2(-48f, 46f));
            tLbl.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);
            tLbl.color = accentColor;

            var dLbl = CreateLabel("Details", go.transform, details, 22f, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(24f, -104f), new Vector2(-48f, 240f));
            dLbl.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);
            dLbl.textWrappingMode = TextWrappingModes.Normal;
            dLbl.color = new Color(0.86f, 0.91f, 0.96f, 1f);

            var selectLbl = CreateLabel("SelectHint", go.transform, "SELECT >", 20f, FontStyles.Bold, TextAlignmentOptions.Right,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(24f, 24f), new Vector2(-48f, 32f));
            selectLbl.GetComponent<RectTransform>().pivot = Vector2.zero;
            selectLbl.color = accentColor;

            return go;
        }

        private GameObject CreateMenuButton(Transform parent, string name, string label, float width, float height, UnityEngine.Events.UnityAction onClick,
            Vector2? anchorMin = null, Vector2? anchorMax = null, Vector2? anchoredPos = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            if (anchorMin.HasValue) rt.anchorMin = anchorMin.Value;
            if (anchorMax.HasValue) rt.anchorMax = anchorMax.Value;
            if (anchoredPos.HasValue)
            {
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = anchoredPos.Value;
            }
            rt.sizeDelta = new Vector2(width, height);

            var img = go.AddComponent<Image>();
            img.color = new Color(0.10f, 0.15f, 0.22f, 0.88f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.interactable = true;
            var colors = btn.colors;
            colors.normalColor = new Color(0.10f, 0.15f, 0.22f, 0.88f);
            colors.highlightedColor = new Color(0.22f, 0.36f, 0.54f, 0.96f);
            colors.selectedColor = new Color(0.22f, 0.36f, 0.54f, 0.96f);
            colors.pressedColor = new Color(0.14f, 0.24f, 0.38f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(() => { PlayUiClip(menuConfig != null ? menuConfig.clickClip : null); onClick?.Invoke(); });
            AddHoverHook(go);

            var textGo = new GameObject("Text");
            textGo.transform.SetParent(go.transform, false);
            var textRt = textGo.AddComponent<RectTransform>();
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(18f, 0f);
            textRt.offsetMax = new Vector2(-12f, 0f);
            var tmp = textGo.AddComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.fontSize = 24f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = new Color(0.94f, 0.97f, 1f, 1f);
            tmp.alignment = anchorMin.HasValue ? TextAlignmentOptions.Center : TextAlignmentOptions.Left;
            tmp.raycastTarget = false;
            return go;
        }

        private void AddHoverHook(GameObject go)
        {
            var trigger = go.AddComponent<EventTrigger>();
            var enterEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enterEntry.callback.AddListener(_ => PlayUiClip(menuConfig != null ? menuConfig.hoverClip : null));
            trigger.triggers.Add(enterEntry);
            var selEntry = new EventTrigger.Entry { eventID = EventTriggerType.Select };
            selEntry.callback.AddListener(_ => PlayUiClip(menuConfig != null ? menuConfig.hoverClip : null));
            trigger.triggers.Add(selEntry);
        }

        private static RectTransform CreateRect(string name, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 aPos, Vector2 sizeDelta)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.anchoredPosition = aPos;
            rt.sizeDelta = sizeDelta;
            return rt;
        }

        private static TMP_Text CreateLabel(string name, Transform parent, string text, float fontSize, FontStyles style, TextAlignmentOptions align,
            Vector2 aMin, Vector2 aMax, Vector2 aPos, Vector2 sizeDelta)
        {
            var rt = CreateRect(name, parent, aMin, aMax, aPos, sizeDelta);
            rt.pivot = new Vector2(0f, 1f);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.alignment = align;
            tmp.color = new Color(0.95f, 0.97f, 1f, 1f);
            tmp.raycastTarget = false;
            return tmp;
        }

        private void PlayUiClip(AudioClip clip)
        {
            if (clip != null && uiAudioSource != null)
            {
                uiAudioSource.PlayOneShot(clip, menuConfig != null ? menuConfig.uiAudioVolume : 0.65f);
            }
        }

        private void ShowToast(string msg)
        {
            if (statusToastText == null) return;
            statusToastText.text = msg;
            statusToastText.gameObject.SetActive(true);
            toastTimer = 2f;
        }

        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
