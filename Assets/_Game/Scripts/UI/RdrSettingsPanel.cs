using System;
using System.Collections.Generic;
using JetCombat.Settings;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace JetCombat.UI
{
    public enum SettingsCategory
    {
        Graphics = 0,
        Display = 1,
        Controls = 2,
        Audio = 3,
        Gameplay = 4,
        Hud = 5,
        Accessibility = 6
    }

    /// <summary>
    /// Full-screen Red Dead Redemption 2 style Settings panel shared by Main Menu and Pause Menu.
    /// Supports mouse, keyboard arrows/Q/E/Esc, and joystick UI navigation.
    /// </summary>
    public sealed class RdrSettingsPanel : MonoBehaviour
    {
        private sealed class RowEntry
        {
            public GameObject go;
            public Outline outline;
            public TMP_Text valueText;
            public Slider slider;
            public string description;
            public Action<int> onStep;
            public Action onRefresh;
        }

        private GameObject rootPanel;
        private TMP_Text leftCategoryTitle;
        private GameObject vramBlock;
        private TMP_Text vramText;
        private Image[] vramSegments;
        private TMP_Text ramText;
        private TMP_Text descriptionText;
        private ScrollRect scrollRect;
        private RectTransform viewportRect;
        private RectTransform rowsContent;
        private readonly List<RowEntry> activeRows = new List<RowEntry>(24);
        private readonly Button[] tabButtons = new Button[7];

        private SettingsCategory currentCategory = SettingsCategory.Graphics;
        private Action onBackCallback;
        private Action onControllerSetupCallback;
        private int focusedRowIndex = -1;

        public bool IsOpen => rootPanel != null && rootPanel.activeSelf;

        public void BuildIfNeeded(Transform canvasTransform)
        {
            if (rootPanel != null || canvasTransform == null) return;

            rootPanel = new GameObject("RdrSettingsPanel");
            rootPanel.transform.SetParent(canvasTransform, false);
            var rt = rootPanel.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var bg = rootPanel.AddComponent<Image>();
            bg.color = new Color(0.045f, 0.05f, 0.065f, 0.96f);

            BuildTopCategoryBar();
            BuildLeftInfoColumn();
            BuildRightScrollList();
            BuildBottomActionBar();

            MenuButtonFeedback.AttachToAllButtons(rootPanel.transform);
            rootPanel.SetActive(false);
        }

        public void Open(Action onBack, Action onOpenControllerSetup = null)
        {
            onBackCallback = onBack;
            onControllerSetupCallback = onOpenControllerSetup;
            GameSettingsStore.Load();
            rootPanel.SetActive(true);
            rootPanel.transform.SetAsLastSibling();
            SelectCategory(SettingsCategory.Graphics);
        }

        public void Close()
        {
            if (rootPanel != null) rootPanel.SetActive(false);
            onBackCallback?.Invoke();
        }

        private void Update()
        {
            if (!IsOpen || Keyboard.current == null) return;

            if (Keyboard.current.qKey.wasPressedThisFrame)
            {
                SelectCategory((SettingsCategory)(((int)currentCategory + 6) % 7));
            }
            else if (Keyboard.current.eKey.wasPressedThisFrame)
            {
                SelectCategory((SettingsCategory)(((int)currentCategory + 1) % 7));
            }
            else if (Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                Close();
            }
            else if (focusedRowIndex >= 0 && focusedRowIndex < activeRows.Count)
            {
                if (Keyboard.current.leftArrowKey.wasPressedThisFrame) activeRows[focusedRowIndex].onStep?.Invoke(-1);
                else if (Keyboard.current.rightArrowKey.wasPressedThisFrame) activeRows[focusedRowIndex].onStep?.Invoke(1);
            }
        }

        private void BuildTopCategoryBar()
        {
            var bar = CreateRect("CategoryBar", rootPanel.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(72f, -36f), new Vector2(-144f, 52f));
            bar.pivot = new Vector2(0f, 1f);
            var hlg = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            string[] names = { "GRAPHICS", "DISPLAY", "CONTROLS", "AUDIO", "GAMEPLAY", "HUD", "ACCESSIBILITY" };
            for (int i = 0; i < names.Length; i++)
            {
                SettingsCategory cat = (SettingsCategory)i;
                var go = CreateButton(bar, $"Tab_{names[i]}", names[i], 18f, () => SelectCategory(cat));
                tabButtons[i] = go.GetComponent<Button>();
            }
        }

        private void BuildLeftInfoColumn()
        {
            var left = CreateRect("LeftInfoColumn", rootPanel.transform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(72f, 110f), new Vector2(460f, -230f));
            left.pivot = new Vector2(0f, 0f);
            left.offsetMin = new Vector2(72f, 100f);
            left.offsetMax = new Vector2(532f, -110f);

            leftCategoryTitle = CreateLabel("CategoryTitle", left, "GRAPHICS", 42f, FontStyles.Bold, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -10f), new Vector2(0f, 56f));

            // RDR2-style Video Memory + System RAM segmented bar
            vramBlock = new GameObject("VramUsageBlock");
            vramBlock.transform.SetParent(left, false);
            var vrt = vramBlock.AddComponent<RectTransform>();
            vrt.anchorMin = new Vector2(0f, 1f);
            vrt.anchorMax = new Vector2(1f, 1f);
            vrt.pivot = new Vector2(0f, 1f);
            vrt.anchoredPosition = new Vector2(0f, -84f);
            vrt.sizeDelta = new Vector2(0f, 92f);

            vramText = CreateLabel("VramText", vrt, "Video Memory: 2200 / 4096 MB", 20f, FontStyles.Bold, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(0f, 28f));

            var segRow = CreateRect("VramSegments", vrt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -34f), new Vector2(0f, 16f));
            segRow.pivot = new Vector2(0f, 1f);
            var shlg = segRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            shlg.spacing = 4f;
            shlg.childControlWidth = true;
            shlg.childControlHeight = true;
            shlg.childForceExpandWidth = true;
            vramSegments = new Image[10];
            for (int i = 0; i < 10; i++)
            {
                var sGo = new GameObject($"Seg_{i}");
                sGo.transform.SetParent(segRow, false);
                vramSegments[i] = sGo.AddComponent<Image>();
                vramSegments[i].color = new Color(0.85f, 0.85f, 0.85f, 0.9f);
            }

            ramText = CreateLabel("RamText", vrt, "System RAM: 3100 / 16384 MB", 16f, FontStyles.Normal, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -60f), new Vector2(0f, 24f));
            ramText.color = new Color(0.72f, 0.76f, 0.82f, 1f);

            var div = CreateRect("Divider", left, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -196f), new Vector2(0f, 2f));
            div.pivot = new Vector2(0f, 1f);
            div.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.25f);

            descriptionText = CreateLabel("RowDescription", left, "Select a setting to view details.", 20f, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(0f, -216f));
            descriptionText.rectTransform.offsetMin = Vector2.zero;
            descriptionText.rectTransform.offsetMax = new Vector2(0f, -216f);
            descriptionText.color = new Color(0.86f, 0.88f, 0.90f, 1f);
        }

        private void BuildRightScrollList()
        {
            var scrollGo = new GameObject("SettingsScrollView");
            scrollGo.transform.SetParent(rootPanel.transform, false);
            var srt = scrollGo.AddComponent<RectTransform>();
            srt.anchorMin = Vector2.zero;
            srt.anchorMax = Vector2.one;
            srt.offsetMin = new Vector2(580f, 100f);
            srt.offsetMax = new Vector2(-72f, -110f);
            scrollGo.AddComponent<Image>().color = new Color(0.03f, 0.035f, 0.045f, 0.72f);

            scrollRect = scrollGo.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 38f;

            var vpGo = new GameObject("Viewport");
            vpGo.transform.SetParent(scrollGo.transform, false);
            viewportRect = vpGo.AddComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = new Vector2(-18f, 0f);
            vpGo.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f);
            vpGo.AddComponent<RectMask2D>();

            var contentGo = new GameObject("Content");
            contentGo.transform.SetParent(vpGo.transform, false);
            rowsContent = contentGo.AddComponent<RectTransform>();
            rowsContent.anchorMin = new Vector2(0f, 1f);
            rowsContent.anchorMax = new Vector2(1f, 1f);
            rowsContent.pivot = new Vector2(0.5f, 1f);
            rowsContent.sizeDelta = new Vector2(0f, 0f);

            var vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 10, 10);
            vlg.spacing = 6f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;

            var fitter = contentGo.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Vertical Scrollbar on right edge
            var sbGo = new GameObject("ScrollbarVertical");
            sbGo.transform.SetParent(scrollGo.transform, false);
            var sbRt = sbGo.AddComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(1f, 0f);
            sbRt.anchorMax = new Vector2(1f, 1f);
            sbRt.pivot = new Vector2(1f, 0.5f);
            sbRt.anchoredPosition = new Vector2(-2f, 0f);
            sbRt.sizeDelta = new Vector2(12f, -12f);
            sbGo.AddComponent<Image>().color = new Color(0.14f, 0.16f, 0.20f, 0.85f);

            var slideArea = CreateRect("SlidingArea", sbRt, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            slideArea.offsetMin = Vector2.zero;
            slideArea.offsetMax = Vector2.zero;
            var handle = CreateRect("Handle", slideArea, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            handle.offsetMin = Vector2.zero;
            handle.offsetMax = Vector2.zero;
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = new Color(0.82f, 0.84f, 0.88f, 0.92f);

            var scrollbar = sbGo.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.targetGraphic = handleImg;
            scrollbar.handleRect = handle;

            scrollRect.viewport = viewportRect;
            scrollRect.content = rowsContent;
            scrollRect.verticalScrollbar = scrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        }

        private void BuildBottomActionBar()
        {
            var bot = CreateRect("BottomActionBar", rootPanel.transform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(72f, 28f), new Vector2(-144f, 54f));
            bot.pivot = new Vector2(0f, 0f);
            var hlg = bot.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 16f;
            hlg.childAlignment = TextAnchor.MiddleRight;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;

            CreateButton(bot, "BtnRestoreDefaults", "RESTORE DEFAULTS", 18f, () =>
            {
                GameSettingsStore.RestoreDefaults();
                RefreshAllRows();
            }, 230f, 48f);

            CreateButton(bot, "BtnApplySettings", "APPLY CHANGES", 18f, () =>
            {
                GameSettingsStore.ApplyAll();
                RefreshAllRows();
            }, 210f, 48f);

            CreateButton(bot, "BtnBackSettings", "BACK [ESC]", 18f, Close, 170f, 48f);
        }

        private void SelectCategory(SettingsCategory cat)
        {
            currentCategory = cat;
            if (leftCategoryTitle != null) leftCategoryTitle.text = cat.ToString().ToUpperInvariant();
            if (vramBlock != null) vramBlock.SetActive(cat == SettingsCategory.Graphics);

            for (int i = 0; i < tabButtons.Length; i++)
            {
                if (tabButtons[i] == null) continue;
                var img = tabButtons[i].GetComponent<Image>();
                if (img != null)
                {
                    img.color = (i == (int)cat)
                        ? new Color(0.76f, 0.16f, 0.14f, 0.92f)
                        : new Color(0.11f, 0.13f, 0.17f, 0.90f);
                }
            }

            RebuildRowsForCategory(cat);
            UpdateMemoryBar();
        }

        private void RebuildRowsForCategory(SettingsCategory cat)
        {
            for (int i = 0; i < activeRows.Count; i++)
            {
                if (activeRows[i].go != null) Destroy(activeRows[i].go);
            }
            activeRows.Clear();
            focusedRowIndex = -1;

            switch (cat)
            {
                case SettingsCategory.Graphics:
                    AddCycleRow("Quality Preset", "Selects overall graphics preset or Custom when adjusted individually.",
                        () => new[] { "Low", "Medium", "High", "Ultra", "Custom" }[Mathf.Clamp(GameSettingsStore.QualityPreset, 0, 4)],
                        d => { int n = (GameSettingsStore.QualityPreset + d + 4) % 4; GameSettingsStore.ApplyPreset(n); RefreshAllRows(); });
                    AddCycleRow("Resolution", "Sets display output resolution.",
                        () =>
                        {
                            var res = Screen.resolutions;
                            if (res == null || res.Length == 0) return $"{Screen.width}x{Screen.height}";
                            int idx = GameSettingsStore.ResolutionIndex < 0 ? res.Length - 1 : Mathf.Clamp(GameSettingsStore.ResolutionIndex, 0, res.Length - 1);
                            return $"{res[idx].width}x{res[idx].height}";
                        },
                        d =>
                        {
                            var res = Screen.resolutions;
                            if (res == null || res.Length == 0) return;
                            int cur = GameSettingsStore.ResolutionIndex < 0 ? res.Length - 1 : GameSettingsStore.ResolutionIndex;
                            GameSettingsStore.ResolutionIndex = (cur + d + res.Length) % res.Length;
                            GameSettingsStore.ApplyAll();
                        });
                    AddCycleRow("Fullscreen Mode", "Fullscreen Windowed, Exclusive Fullscreen, or Windowed.",
                        () => new[] { "Fullscreen", "Borderless", "Windowed" }[Mathf.Clamp(GameSettingsStore.FullscreenMode, 0, 2)],
                        d => { GameSettingsStore.FullscreenMode = (GameSettingsStore.FullscreenMode + d + 3) % 3; GameSettingsStore.ApplyAll(); });
                    AddToggleRow("VSync", "Synchronizes frame rate with monitor refresh to prevent tearing.", () => GameSettingsStore.VSync, v => { GameSettingsStore.VSync = v; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("FPS Cap", "Limits maximum frame rate when VSync is Off.",
                        () => GameSettingsStore.FpsCap <= 0 ? "Unlimited" : $"{GameSettingsStore.FpsCap}",
                        d =>
                        {
                            int[] caps = { 0, 30, 60, 90, 120, 144 };
                            int idx = Array.IndexOf(caps, GameSettingsStore.FpsCap);
                            if (idx < 0) idx = 0;
                            GameSettingsStore.FpsCap = caps[(idx + d + caps.Length) % caps.Length];
                            GameSettingsStore.ApplyAll();
                        });
                    AddSliderRow("Render Scale", "Scales internal 3D rendering resolution.", 0.5f, 1.0f, () => GameSettingsStore.RenderScale, v => { GameSettingsStore.RenderScale = v; GameSettingsStore.QualityPreset = 4; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    AddCycleRow("Shadow Quality", "Controls directional shadow resolution and softness.",
                        () => new[] { "Low", "Medium", "High", "Ultra" }[Mathf.Clamp(GameSettingsStore.ShadowQuality, 0, 3)],
                        d => { GameSettingsStore.ShadowQuality = (GameSettingsStore.ShadowQuality + d + 4) % 4; GameSettingsStore.QualityPreset = 4; GameSettingsStore.ApplyAll(); });
                    AddSliderRow("Shadow Distance", "Maximum distance at which dynamic shadows render.", 80f, 600f, () => GameSettingsStore.ShadowDistance, v => { GameSettingsStore.ShadowDistance = v; GameSettingsStore.QualityPreset = 4; GameSettingsStore.ApplyAll(); }, "{0:0} m");
                    AddCycleRow("Texture Quality", "Controls global texture mipmap resolution.",
                        () => new[] { "Full", "Half", "Quarter" }[Mathf.Clamp(GameSettingsStore.TextureQuality, 0, 2)],
                        d => { GameSettingsStore.TextureQuality = (GameSettingsStore.TextureQuality + d + 3) % 3; GameSettingsStore.QualityPreset = 4; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("Anti-Aliasing", "Smooths jagged geometry edges (MSAA / TAA).",
                        () => new[] { "Off", "MSAA 2x", "MSAA 4x", "TAA" }[Mathf.Clamp(GameSettingsStore.AntiAliasing, 0, 3)],
                        d => { GameSettingsStore.AntiAliasing = (GameSettingsStore.AntiAliasing + d + 4) % 4; GameSettingsStore.QualityPreset = 4; GameSettingsStore.ApplyAll(); });
                    AddToggleRow("Post-Processing", "Enables global tonemapping, bloom, and colour grading.", () => GameSettingsStore.PostProcessing, v => { GameSettingsStore.PostProcessing = v; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("Bloom", "Controls bright light and afterburner glow bloom.",
                        () => new[] { "Off", "Low", "High" }[Mathf.Clamp(GameSettingsStore.BloomQuality, 0, 2)],
                        d => { GameSettingsStore.BloomQuality = (GameSettingsStore.BloomQuality + d + 3) % 3; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("Motion Blur", "Applies subtle directional blur at high speed.",
                        () => new[] { "Off", "Low", "Medium" }[Mathf.Clamp(GameSettingsStore.MotionBlur, 0, 2)],
                        d => { GameSettingsStore.MotionBlur = (GameSettingsStore.MotionBlur + d + 3) % 3; GameSettingsStore.ApplyAll(); });
                    AddToggleRow("Ambient Occlusion", "Darkens contact crevices and cockpit corners.", () => GameSettingsStore.AmbientOcclusion, v => { GameSettingsStore.AmbientOcclusion = v; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("Volumetric Clouds & Fog", "Adjusts cloud layer density and atmospheric haze.",
                        () => new[] { "Low", "Medium", "High" }[Mathf.Clamp(GameSettingsStore.CloudQuality, 0, 2)],
                        d => { GameSettingsStore.CloudQuality = (GameSettingsStore.CloudQuality + d + 3) % 3; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("Reflection Quality", "Controls canopy and water reflection detail.",
                        () => new[] { "Low", "Medium", "High" }[Mathf.Clamp(GameSettingsStore.ReflectionQuality, 0, 2)],
                        d => { GameSettingsStore.ReflectionQuality = (GameSettingsStore.ReflectionQuality + d + 3) % 3; GameSettingsStore.ApplyAll(); });
                    AddSliderRow("View Distance", "Maximum terrain and object draw distance.", 1500f, 8000f, () => GameSettingsStore.ViewDistance, v => { GameSettingsStore.ViewDistance = v; GameSettingsStore.ApplyAll(); }, "{0:0} m");
                    AddCycleRow("Terrain Detail", "Adjusts terrain heightmap tessellation accuracy.",
                        () => new[] { "Low", "Medium", "High", "Ultra" }[Mathf.Clamp(GameSettingsStore.TerrainDetail, 0, 3)],
                        d => { GameSettingsStore.TerrainDetail = (GameSettingsStore.TerrainDetail + d + 4) % 4; GameSettingsStore.ApplyAll(); });
                    AddSliderRow("Tree & Grass Density", "Scales foliage density and detail distance.", 0.25f, 1.0f, () => GameSettingsStore.TreeGrassDensity, v => { GameSettingsStore.TreeGrassDensity = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    break;

                case SettingsCategory.Display:
                    AddCycleRow("Monitor", "Selects output display monitor.", () => $"Display {GameSettingsStore.MonitorIndex + 1}", d => { int c = Mathf.Max(1, Display.displays.Length); GameSettingsStore.MonitorIndex = (GameSettingsStore.MonitorIndex + d + c) % c; GameSettingsStore.ApplyAll(); });
                    AddSliderRow("Brightness", "Adjusts post-exposure brightness.", -0.5f, 0.5f, () => GameSettingsStore.Brightness, v => { GameSettingsStore.Brightness = v; GameSettingsStore.ApplyAll(); }, "{0:+0.00;-0.00;0.00}");
                    AddSliderRow("Gamma", "Adjusts midtone display gamma.", 0.8f, 1.3f, () => GameSettingsStore.Gamma, v => { GameSettingsStore.Gamma = v; GameSettingsStore.ApplyAll(); }, "{0:0.00}");
                    AddToggleRow("HDR Output", "Enables HDR pipeline rendering if supported.", () => GameSettingsStore.HdrEnabled, v => { GameSettingsStore.HdrEnabled = v; GameSettingsStore.ApplyAll(); });
                    AddSliderRow("UI Scale", "Scales HUD and menu interface elements.", 0.8f, 1.25f, () => GameSettingsStore.UiScale, v => { GameSettingsStore.UiScale = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    AddSliderRow("Field of View", "Camera vertical field of view in flight.", 50f, 90f, () => GameSettingsStore.FieldOfView, v => { GameSettingsStore.FieldOfView = v; GameSettingsStore.ApplyAll(); }, "{0:0}°");
                    AddCycleRow("Camera Shake", "Intensity of G-load and explosion camera shake.",
                        () => GameSettingsStore.CameraShake <= 0.05f ? "Off" : (GameSettingsStore.CameraShake < 0.7f ? "Low" : "Normal"),
                        d => { int idx = GameSettingsStore.CameraShake <= 0.05f ? 0 : (GameSettingsStore.CameraShake < 0.7f ? 1 : 2); idx = (idx + d + 3) % 3; GameSettingsStore.CameraShake = idx == 0 ? 0f : (idx == 1 ? 0.45f : 1f); GameSettingsStore.ApplyAll(); });
                    AddToggleRow("Show FPS", "Displays frame time and FPS counter in flight.", () => GameSettingsStore.ShowFps, v => { GameSettingsStore.ShowFps = v; GameSettingsStore.ApplyAll(); });
                    break;

                case SettingsCategory.Controls:
                    AddCycleRow("Control Scheme", "Switch between Mouse-Aim and Keyboard + Joystick.",
                        () => GameSettingsStore.ControlScheme == 0 ? "Mouse Aim" : "Keyboard + Joystick",
                        d => { GameSettingsStore.ControlScheme = (GameSettingsStore.ControlScheme + d + 2) % 2; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("Eject Key (Hold 0.5s)", "Key held for 0.5 s to trigger seat ejection.",
                        () => GameSettingsStore.EjectKey.ToString().ToUpperInvariant(),
                        d =>
                        {
                            UnityEngine.InputSystem.Key[] opts =
                            {
                                UnityEngine.InputSystem.Key.H,
                                UnityEngine.InputSystem.Key.J,
                                UnityEngine.InputSystem.Key.K,
                                UnityEngine.InputSystem.Key.Backspace
                            };
                            int cur = System.Array.IndexOf(opts, GameSettingsStore.EjectKey);
                            if (cur < 0) cur = 0;
                            GameSettingsStore.EjectKey = opts[(cur + d + opts.Length) % opts.Length];
                            GameSettingsStore.Save();
                        });
                    AddSliderRow("Stick / Mouse Sensitivity", "Adjusts pitch, roll, and yaw responsiveness.", 0.2f, 2.5f, () => GameSettingsStore.Sensitivity, v => { GameSettingsStore.Sensitivity = v; GameSettingsStore.ApplyAll(); }, "{0:0.00}");
                    AddSliderRow("Joystick Deadzone", "Center deadzone to prevent stick drift.", 0.02f, 0.30f, () => GameSettingsStore.Deadzone, v => { GameSettingsStore.Deadzone = v; GameSettingsStore.ApplyAll(); }, "{0:0.00}");
                    AddToggleRow("Invert Pitch", "Inverts pitch axis direction.", () => GameSettingsStore.InvertPitch, v => { GameSettingsStore.InvertPitch = v; GameSettingsStore.ApplyAll(); });
                    AddToggleRow("Invert Yaw", "Inverts yaw axis direction.", () => GameSettingsStore.InvertYaw, v => { GameSettingsStore.InvertYaw = v; GameSettingsStore.ApplyAll(); });
                    if (onControllerSetupCallback != null)
                    {
                        AddActionRow("Controller Calibration", "Open axis binding and Arduino HOTAS setup.", "OPEN", onControllerSetupCallback);
                    }
                    break;

                case SettingsCategory.Audio:
                    AddSliderRow("Master Volume", "Controls overall game audio level.", 0f, 1f, () => GameSettingsStore.MasterVolume, v => { GameSettingsStore.MasterVolume = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    AddSliderRow("Music Volume", "Controls menu and mission music volume.", 0f, 1f, () => GameSettingsStore.MusicVolume, v => { GameSettingsStore.MusicVolume = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    AddSliderRow("Effects Volume", "Controls weapons, explosions, and UI effects.", 0f, 1f, () => GameSettingsStore.EffectsVolume, v => { GameSettingsStore.EffectsVolume = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    AddSliderRow("Voice / RWR Volume", "Controls warning tones and radio callouts.", 0f, 1f, () => GameSettingsStore.VoiceVolume, v => { GameSettingsStore.VoiceVolume = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    AddSliderRow("Engine Volume", "Controls jet turbine and afterburner audio.", 0f, 1f, () => GameSettingsStore.EngineVolume, v => { GameSettingsStore.EngineVolume = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    break;

                case SettingsCategory.Gameplay:
                    AddCycleRow("Enemy Difficulty", "Sets default AI accuracy, fire rate, and damage.",
                        () => new[] { "Easy", "Normal", "Hard" }[Mathf.Clamp(GameSettingsStore.Difficulty, 0, 2)],
                        d => { GameSettingsStore.Difficulty = (GameSettingsStore.Difficulty + d + 3) % 3; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("HUD Units", "Choose Metric (km/h, m) or Aviation (kts, ft).",
                        () => GameSettingsStore.Units == 0 ? "Metric" : "Knots / Feet",
                        d => { GameSettingsStore.Units = (GameSettingsStore.Units + d + 2) % 2; GameSettingsStore.ApplyAll(); });
                    AddCycleRow("Flight Assists", "Stability assist strength.",
                        () => new[] { "Off", "Light", "Standard" }[Mathf.Clamp(GameSettingsStore.FlightAssists, 0, 2)],
                        d => { GameSettingsStore.FlightAssists = (GameSettingsStore.FlightAssists + d + 3) % 3; GameSettingsStore.ApplyAll(); });
                    break;

                case SettingsCategory.Hud:
                    AddCycleRow("HUD Style", "Full fighter HUD or Minimal clutter-free HUD.",
                        () => GameSettingsStore.HudStyle == 0 ? "Full" : "Minimal",
                        d => { GameSettingsStore.HudStyle = (GameSettingsStore.HudStyle + d + 2) % 2; GameSettingsStore.ApplyAll(); });
                    AddSliderRow("Radar / Compass Size", "Scales compass tape and radar markers.", 0.7f, 1.4f, () => GameSettingsStore.RadarSize, v => { GameSettingsStore.RadarSize = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    AddSliderRow("Radar Opacity", "Adjusts HUD marker and RWR transparency.", 0.3f, 1.0f, () => GameSettingsStore.RadarOpacity, v => { GameSettingsStore.RadarOpacity = v; GameSettingsStore.ApplyAll(); }, "{0:P0}");
                    AddToggleRow("Crosshair", "Shows gun/aim crosshair on the HUD.", () => GameSettingsStore.CrosshairEnabled, v => { GameSettingsStore.CrosshairEnabled = v; GameSettingsStore.ApplyAll(); });
                    AddToggleRow("Damage Text", "Displays component damage alerts on HUD.", () => GameSettingsStore.DamageTextEnabled, v => { GameSettingsStore.DamageTextEnabled = v; GameSettingsStore.ApplyAll(); });
                    break;

                case SettingsCategory.Accessibility:
                    AddToggleRow("Subtitles / Captions", "Displays text captions for warnings and alerts.", () => GameSettingsStore.CaptionsEnabled, v => { GameSettingsStore.CaptionsEnabled = v; GameSettingsStore.ApplyAll(); });
                    AddToggleRow("High-Contrast HUD", "Increases HUD text contrast against bright sky.", () => GameSettingsStore.HighContrastHud, v => { GameSettingsStore.HighContrastHud = v; GameSettingsStore.ApplyAll(); });
                    AddToggleRow("Reduce Camera Motion", "Reduces head-bob, G-shake, and zoom sway.", () => GameSettingsStore.ReduceCameraMotion, v => { GameSettingsStore.ReduceCameraMotion = v; GameSettingsStore.ApplyAll(); });
                    break;
            }

            MenuButtonFeedback.AttachToAllButtons(rowsContent);
            if (activeRows.Count > 0 && EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(activeRows[0].go);
                FocusRow(0);
            }
        }

        private void RefreshAllRows()
        {
            for (int i = 0; i < activeRows.Count; i++) activeRows[i].onRefresh?.Invoke();
            UpdateMemoryBar();
        }

        private void UpdateMemoryBar()
        {
            if (vramText == null || vramSegments == null) return;
            int estVram = GameSettingsStore.EstimateVramMb();
            int capVram = Mathf.Max(2048, SystemInfo.graphicsMemorySize);
            vramText.text = $"Video Memory: {estVram} / {capVram} MB";

            float ratio = Mathf.Clamp01(estVram / (float)capVram);
            Color fillCol = ratio > 0.88f ? new Color(0.90f, 0.22f, 0.18f, 1f) : new Color(0.92f, 0.92f, 0.92f, 1f);
            int filledCount = Mathf.RoundToInt(ratio * vramSegments.Length);
            for (int i = 0; i < vramSegments.Length; i++)
            {
                if (vramSegments[i] != null)
                {
                    vramSegments[i].color = i < filledCount ? fillCol : new Color(0.22f, 0.24f, 0.28f, 0.8f);
                }
            }

            if (ramText != null)
            {
                int estRam = GameSettingsStore.EstimateRamMb();
                int capRam = Mathf.Max(4096, SystemInfo.systemMemorySize);
                ramText.text = $"System RAM: {estRam} / {capRam} MB";
            }
        }

        private void FocusRow(int idx)
        {
            focusedRowIndex = idx;
            for (int i = 0; i < activeRows.Count; i++)
            {
                if (activeRows[i].outline != null) activeRows[i].outline.enabled = (i == idx);
            }
            if (idx >= 0 && idx < activeRows.Count && descriptionText != null)
            {
                descriptionText.text = activeRows[idx].description;
            }

            if (scrollRect != null && activeRows.Count > 1 && idx >= 0)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(rowsContent);
                float contentH = rowsContent.rect.height;
                float viewH = viewportRect != null ? viewportRect.rect.height : 0f;
                if (contentH > viewH + 1f)
                {
                    float norm = 1f - Mathf.Clamp01(idx / (float)(activeRows.Count - 1));
                    scrollRect.verticalNormalizedPosition = norm;
                }
            }
        }

        private RowEntry CreateBaseRow(string label, string desc)
        {
            int idx = activeRows.Count;
            var go = new GameObject($"Row_{label}");
            go.transform.SetParent(rowsContent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(0f, 48f);

            var bg = go.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.09f, 0.12f, 0.92f);

            var outline = go.AddComponent<Outline>();
            outline.effectDistance = new Vector2(2f, -2f);
            outline.effectColor = new Color(0.84f, 0.18f, 0.15f, 1f);
            outline.enabled = false;

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            var trig = go.AddComponent<EventTrigger>();
            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => FocusRow(idx));
            trig.triggers.Add(enter);
            var sel = new EventTrigger.Entry { eventID = EventTriggerType.Select };
            sel.callback.AddListener(_ => FocusRow(idx));
            trig.triggers.Add(sel);

            var lbl = CreateLabel("Label", rt, label, 20f, FontStyles.Normal, TextAlignmentOptions.Left,
                new Vector2(0f, 0f), new Vector2(0.55f, 1f), new Vector2(18f, 0f), Vector2.zero);
            lbl.rectTransform.offsetMin = new Vector2(18f, 0f);
            lbl.rectTransform.offsetMax = Vector2.zero;

            var entry = new RowEntry { go = go, outline = outline, description = desc };
            activeRows.Add(entry);
            return entry;
        }

        private void AddCycleRow(string label, string desc, Func<string> getter, Action<int> step)
        {
            var entry = CreateBaseRow(label, desc);
            var rt = entry.go.GetComponent<RectTransform>();

            var leftBtn = CreateButton(rt, "Prev", "<", 18f, () => { step(-1); RefreshAllRows(); }, 36f, 34f);
            var lrt = leftBtn.GetComponent<RectTransform>();
            lrt.anchorMin = new Vector2(1f, 0.5f); lrt.anchorMax = new Vector2(1f, 0.5f);
            lrt.anchoredPosition = new Vector2(-220f, 0f);

            entry.valueText = CreateLabel("Value", rt, getter(), 19f, FontStyles.Bold, TextAlignmentOptions.Center,
                new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-130f, 0f), new Vector2(140f, 0f));

            var rightBtn = CreateButton(rt, "Next", ">", 18f, () => { step(1); RefreshAllRows(); }, 36f, 34f);
            var rrt = rightBtn.GetComponent<RectTransform>();
            rrt.anchorMin = new Vector2(1f, 0.5f); rrt.anchorMax = new Vector2(1f, 0.5f);
            rrt.anchoredPosition = new Vector2(-34f, 0f);

            entry.onStep = d => { step(d); RefreshAllRows(); };
            entry.onRefresh = () => { if (entry.valueText != null) entry.valueText.text = getter(); };
        }

        private void AddToggleRow(string label, string desc, Func<bool> getter, Action<bool> setter)
        {
            AddCycleRow(label, desc, () => getter() ? "On" : "Off", _ => setter(!getter()));
        }

        private void AddSliderRow(string label, string desc, float min, float max, Func<float> getter, Action<float> setter, string fmt)
        {
            var entry = CreateBaseRow(label, desc);
            var rt = entry.go.GetComponent<RectTransform>();

            var sGo = new GameObject("Slider");
            sGo.transform.SetParent(rt, false);
            var srt = sGo.AddComponent<RectTransform>();
            srt.anchorMin = new Vector2(1f, 0.5f);
            srt.anchorMax = new Vector2(1f, 0.5f);
            srt.anchoredPosition = new Vector2(-165f, 0f);
            srt.sizeDelta = new Vector2(180f, 18f);

            var bg = CreateRect("Bg", srt, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            bg.gameObject.AddComponent<Image>().color = new Color(0.20f, 0.22f, 0.26f, 1f);
            var fillArea = CreateRect("FillArea", srt, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var fill = CreateRect("Fill", fillArea, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            fill.gameObject.AddComponent<Image>().color = new Color(0.88f, 0.88f, 0.90f, 1f);

            var slider = sGo.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.fillRect = fill;
            slider.SetValueWithoutNotify(getter());
            slider.onValueChanged.AddListener(v => { setter(v); RefreshAllRows(); });

            entry.slider = slider;
            entry.valueText = CreateLabel("NumVal", rt, string.Format(fmt, getter()), 18f, FontStyles.Bold, TextAlignmentOptions.Right,
                new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-42f, 0f), new Vector2(84f, 0f));

            entry.onStep = d =>
            {
                float stepVal = (max - min) * 0.1f * d;
                float next = Mathf.Clamp(getter() + stepVal, min, max);
                setter(next);
                RefreshAllRows();
            };
            entry.onRefresh = () =>
            {
                float v = getter();
                if (entry.slider != null) entry.slider.SetValueWithoutNotify(v);
                if (entry.valueText != null) entry.valueText.text = string.Format(fmt, v);
            };
        }

        private void AddActionRow(string label, string desc, string btnText, Action onAction)
        {
            var entry = CreateBaseRow(label, desc);
            var rt = entry.go.GetComponent<RectTransform>();
            var btn = CreateButton(rt, "ActionBtn", btnText, 17f, () => onAction?.Invoke(), 140f, 36f);
            var brt = btn.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(1f, 0.5f);
            brt.anchorMax = new Vector2(1f, 0.5f);
            brt.anchoredPosition = new Vector2(-90f, 0f);
        }

        private static RectTransform CreateRect(string name, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        private static TMP_Text CreateLabel(string name, Transform parent, string text, float fontSize, FontStyles style, TextAlignmentOptions align, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size)
        {
            var rt = CreateRect(name, parent, aMin, aMax, pos, size);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.alignment = align;
            tmp.color = new Color(0.93f, 0.95f, 0.97f, 1f);
            tmp.raycastTarget = false;
            return tmp;
        }

        private static GameObject CreateButton(Transform parent, string name, string text, float fontSize, UnityEngine.Events.UnityAction onClick, float w = 180f, float h = 44f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(w, h);
            var img = go.AddComponent<Image>();
            img.color = new Color(0.12f, 0.14f, 0.18f, 0.95f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);

            var lbl = CreateLabel("Label", rt, text, fontSize, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            lbl.rectTransform.offsetMin = Vector2.zero;
            lbl.rectTransform.offsetMax = Vector2.zero;
            return go;
        }
    }
}
