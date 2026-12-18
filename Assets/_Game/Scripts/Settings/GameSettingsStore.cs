using System;
using JetCombat.Input;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JetCombat.Settings
{
    /// <summary>
    /// PlayerPrefs-backed store for all RDR2-style Settings (Graphics, Display, Controls, Audio,
    /// Gameplay, HUD, Accessibility) with instant application and VRAM/RAM usage estimation.
    /// </summary>
    public static class GameSettingsStore
    {
        private const string P = "MZ_SET_";

        // Graphics (0=Low, 1=Medium, 2=High, 3=Ultra, 4=Custom)
        public static int QualityPreset { get; set; } = 1;
        public static int ResolutionIndex { get; set; } = -1;
        public static int FullscreenMode { get; set; } = 1; // 0=Exclusive, 1=FullscreenWindow, 2=Windowed
        public static bool VSync { get; set; } = true;
        public static int FpsCap { get; set; } = 0; // 0=Unlimited, 30, 60, 90, 120, 144
        public static float RenderScale { get; set; } = 1f;
        public static int ShadowQuality { get; set; } = 1; // 0=Low..3=Ultra
        public static float ShadowDistance { get; set; } = 200f;
        public static int TextureQuality { get; set; } = 0; // 0=Full, 1=Half, 2=Quarter
        public static int AntiAliasing { get; set; } = 1; // 0=Off, 1=MSAA2x, 2=MSAA4x, 3=TAA
        public static bool PostProcessing { get; set; } = true;
        public static int BloomQuality { get; set; } = 1; // 0=Off, 1=Low, 2=High
        public static int MotionBlur { get; set; } = 1; // 0=Off, 1=Low, 2=Medium
        public static bool AmbientOcclusion { get; set; } = false;
        public static int CloudQuality { get; set; } = 1; // 0=Low, 1=Med, 2=High
        public static int ReflectionQuality { get; set; } = 1; // 0=Low, 1=Med, 2=High
        public static float ViewDistance { get; set; } = 5000f;
        public static int TerrainDetail { get; set; } = 1; // 0=Low..3=Ultra
        public static float TreeGrassDensity { get; set; } = 0.7f;

        // Display
        public static int MonitorIndex { get; set; } = 0;
        public static float Brightness { get; set; } = 0f; // -0.5..0.5
        public static float Gamma { get; set; } = 1f; // 0.8..1.3
        public static bool HdrEnabled { get; set; } = true;
        public static float UiScale { get; set; } = 1f; // 0.8..1.25
        public static float FieldOfView { get; set; } = 65f; // 50..90
        public static float CameraShake { get; set; } = 1f; // 0..1
        public static bool ShowFps { get; set; } = false;

        // Controls
        public static int ControlScheme { get; set; } = 1; // 0=Mouse, 1=Keyboard+Joystick
        public static UnityEngine.InputSystem.Key EjectKey { get; set; } = UnityEngine.InputSystem.Key.H;
        public static float Sensitivity { get; set; } = 1f; // 0.2..2.5
        public static float Deadzone { get; set; } = 0.08f; // 0.02..0.30
        public static bool InvertPitch { get; set; } = false;
        public static bool InvertYaw { get; set; } = true;

        // Audio
        public static float MasterVolume { get; set; } = 0.85f;
        public static float MusicVolume { get; set; } = 0.7f;
        public static float EffectsVolume { get; set; } = 0.9f;
        public static float VoiceVolume { get; set; } = 0.9f;
        public static float EngineVolume { get; set; } = 0.85f;

        // Gameplay
        public static int Difficulty { get; set; } = 1; // 0=Easy, 1=Normal, 2=Hard
        public static int Units { get; set; } = 1; // 0=Metric, 1=Knots
        public static int FlightAssists { get; set; } = 1; // 0=Off, 1=Light, 2=Standard

        // HUD
        public static int HudStyle { get; set; } = 0; // 0=Full, 1=Minimal
        public static float RadarSize { get; set; } = 1f; // 0.7..1.4
        public static float RadarOpacity { get; set; } = 0.85f; // 0.3..1.0
        public static bool CrosshairEnabled { get; set; } = true;
        public static bool DamageTextEnabled { get; set; } = true;

        // Accessibility
        public static bool CaptionsEnabled { get; set; } = false;
        public static bool HighContrastHud { get; set; } = false;
        public static bool ReduceCameraMotion { get; set; } = false;

        private static bool loaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InitOnLoad()
        {
            Load();
            ApplyAll();
        }

        public static void Load()
        {
            if (loaded) return;
            loaded = true;

            QualityPreset = PlayerPrefs.GetInt(P + "QualityPreset", 1);
            ResolutionIndex = PlayerPrefs.GetInt(P + "ResolutionIndex", -1);
            FullscreenMode = PlayerPrefs.GetInt(P + "FullscreenMode", 1);
            VSync = PlayerPrefs.GetInt(P + "VSync", 1) == 1;
            FpsCap = PlayerPrefs.GetInt(P + "FpsCap", 0);
            RenderScale = PlayerPrefs.GetFloat(P + "RenderScale", 1f);
            ShadowQuality = PlayerPrefs.GetInt(P + "ShadowQuality", 1);
            ShadowDistance = PlayerPrefs.GetFloat(P + "ShadowDistance", 200f);
            TextureQuality = PlayerPrefs.GetInt(P + "TextureQuality", 0);
            AntiAliasing = PlayerPrefs.GetInt(P + "AntiAliasing", 1);
            PostProcessing = PlayerPrefs.GetInt(P + "PostProcessing", 1) == 1;
            BloomQuality = PlayerPrefs.GetInt(P + "BloomQuality", 1);
            MotionBlur = PlayerPrefs.GetInt(P + "MotionBlur", 1);
            AmbientOcclusion = PlayerPrefs.GetInt(P + "AmbientOcclusion", 0) == 1;
            CloudQuality = PlayerPrefs.GetInt(P + "CloudQuality", 1);
            ReflectionQuality = PlayerPrefs.GetInt(P + "ReflectionQuality", 1);
            ViewDistance = PlayerPrefs.GetFloat(P + "ViewDistance", 5000f);
            TerrainDetail = PlayerPrefs.GetInt(P + "TerrainDetail", 1);
            TreeGrassDensity = PlayerPrefs.GetFloat(P + "TreeGrassDensity", 0.7f);

            MonitorIndex = PlayerPrefs.GetInt(P + "MonitorIndex", 0);
            Brightness = PlayerPrefs.GetFloat(P + "Brightness", 0f);
            Gamma = PlayerPrefs.GetFloat(P + "Gamma", 1f);
            HdrEnabled = PlayerPrefs.GetInt(P + "HdrEnabled", 1) == 1;
            UiScale = PlayerPrefs.GetFloat(P + "UiScale", 1f);
            FieldOfView = PlayerPrefs.GetFloat(P + "FieldOfView", 65f);
            CameraShake = PlayerPrefs.GetFloat(P + "CameraShake", 1f);
            ShowFps = PlayerPrefs.GetInt(P + "ShowFps", 0) == 1;

            ControlScheme = PlayerPrefs.GetInt(P + "ControlScheme", 1);
            EjectKey = (UnityEngine.InputSystem.Key)PlayerPrefs.GetInt(P + "EjectKey", (int)UnityEngine.InputSystem.Key.H);
            Sensitivity = PlayerPrefs.GetFloat(P + "Sensitivity", 1f);
            Deadzone = PlayerPrefs.GetFloat(P + "Deadzone", 0.08f);
            InvertPitch = PlayerPrefs.GetInt(P + "InvertPitch", 0) == 1;
            InvertYaw = PlayerPrefs.GetInt(P + "InvertYaw", 1) == 1;

            MasterVolume = PlayerPrefs.GetFloat(P + "MasterVolume", 0.85f);
            MusicVolume = PlayerPrefs.GetFloat(P + "MusicVolume", 0.7f);
            EffectsVolume = PlayerPrefs.GetFloat(P + "EffectsVolume", 0.9f);
            VoiceVolume = PlayerPrefs.GetFloat(P + "VoiceVolume", 0.9f);
            EngineVolume = PlayerPrefs.GetFloat(P + "EngineVolume", 0.85f);

            Difficulty = PlayerPrefs.GetInt(P + "Difficulty", 1);
            Units = PlayerPrefs.GetInt(P + "Units", 1);
            FlightAssists = PlayerPrefs.GetInt(P + "FlightAssists", 1);

            HudStyle = PlayerPrefs.GetInt(P + "HudStyle", 0);
            RadarSize = PlayerPrefs.GetFloat(P + "RadarSize", 1f);
            RadarOpacity = PlayerPrefs.GetFloat(P + "RadarOpacity", 0.85f);
            CrosshairEnabled = PlayerPrefs.GetInt(P + "CrosshairEnabled", 1) == 1;
            DamageTextEnabled = PlayerPrefs.GetInt(P + "DamageTextEnabled", 1) == 1;

            CaptionsEnabled = PlayerPrefs.GetInt(P + "CaptionsEnabled", 0) == 1;
            HighContrastHud = PlayerPrefs.GetInt(P + "HighContrastHud", 0) == 1;
            ReduceCameraMotion = PlayerPrefs.GetInt(P + "ReduceCameraMotion", 0) == 1;
        }

        public static void Save()
        {
            PlayerPrefs.SetInt(P + "QualityPreset", QualityPreset);
            PlayerPrefs.SetInt(P + "ResolutionIndex", ResolutionIndex);
            PlayerPrefs.SetInt(P + "FullscreenMode", FullscreenMode);
            PlayerPrefs.SetInt(P + "VSync", VSync ? 1 : 0);
            PlayerPrefs.SetInt(P + "FpsCap", FpsCap);
            PlayerPrefs.SetFloat(P + "RenderScale", RenderScale);
            PlayerPrefs.SetInt(P + "ShadowQuality", ShadowQuality);
            PlayerPrefs.SetFloat(P + "ShadowDistance", ShadowDistance);
            PlayerPrefs.SetInt(P + "TextureQuality", TextureQuality);
            PlayerPrefs.SetInt(P + "AntiAliasing", AntiAliasing);
            PlayerPrefs.SetInt(P + "PostProcessing", PostProcessing ? 1 : 0);
            PlayerPrefs.SetInt(P + "BloomQuality", BloomQuality);
            PlayerPrefs.SetInt(P + "MotionBlur", MotionBlur);
            PlayerPrefs.SetInt(P + "AmbientOcclusion", AmbientOcclusion ? 1 : 0);
            PlayerPrefs.SetInt(P + "CloudQuality", CloudQuality);
            PlayerPrefs.SetInt(P + "ReflectionQuality", ReflectionQuality);
            PlayerPrefs.SetFloat(P + "ViewDistance", ViewDistance);
            PlayerPrefs.SetInt(P + "TerrainDetail", TerrainDetail);
            PlayerPrefs.SetFloat(P + "TreeGrassDensity", TreeGrassDensity);

            PlayerPrefs.SetInt(P + "MonitorIndex", MonitorIndex);
            PlayerPrefs.SetFloat(P + "Brightness", Brightness);
            PlayerPrefs.SetFloat(P + "Gamma", Gamma);
            PlayerPrefs.SetInt(P + "HdrEnabled", HdrEnabled ? 1 : 0);
            PlayerPrefs.SetFloat(P + "UiScale", UiScale);
            PlayerPrefs.SetFloat(P + "FieldOfView", FieldOfView);
            PlayerPrefs.SetFloat(P + "CameraShake", CameraShake);
            PlayerPrefs.SetInt(P + "ShowFps", ShowFps ? 1 : 0);

            PlayerPrefs.SetInt(P + "ControlScheme", ControlScheme);
            PlayerPrefs.SetInt(P + "EjectKey", (int)EjectKey);
            PlayerPrefs.SetFloat(P + "Sensitivity", Sensitivity);
            PlayerPrefs.SetFloat(P + "Deadzone", Deadzone);
            PlayerPrefs.SetInt(P + "InvertPitch", InvertPitch ? 1 : 0);
            PlayerPrefs.SetInt(P + "InvertYaw", InvertYaw ? 1 : 0);

            PlayerPrefs.SetFloat(P + "MasterVolume", MasterVolume);
            PlayerPrefs.SetFloat(P + "MusicVolume", MusicVolume);
            PlayerPrefs.SetFloat(P + "EffectsVolume", EffectsVolume);
            PlayerPrefs.SetFloat(P + "VoiceVolume", VoiceVolume);
            PlayerPrefs.SetFloat(P + "EngineVolume", EngineVolume);

            PlayerPrefs.SetInt(P + "Difficulty", Difficulty);
            PlayerPrefs.SetInt(P + "Units", Units);
            PlayerPrefs.SetInt(P + "FlightAssists", FlightAssists);

            PlayerPrefs.SetInt(P + "HudStyle", HudStyle);
            PlayerPrefs.SetFloat(P + "RadarSize", RadarSize);
            PlayerPrefs.SetFloat(P + "RadarOpacity", RadarOpacity);
            PlayerPrefs.SetInt(P + "CrosshairEnabled", CrosshairEnabled ? 1 : 0);
            PlayerPrefs.SetInt(P + "DamageTextEnabled", DamageTextEnabled ? 1 : 0);

            PlayerPrefs.SetInt(P + "CaptionsEnabled", CaptionsEnabled ? 1 : 0);
            PlayerPrefs.SetInt(P + "HighContrastHud", HighContrastHud ? 1 : 0);
            PlayerPrefs.SetInt(P + "ReduceCameraMotion", ReduceCameraMotion ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void ApplyPreset(int preset)
        {
            QualityPreset = Mathf.Clamp(preset, 0, 3);
            switch (QualityPreset)
            {
                case 0: // Low
                    RenderScale = 0.75f; ShadowQuality = 0; ShadowDistance = 80f; TextureQuality = 1;
                    AntiAliasing = 0; BloomQuality = 0; MotionBlur = 0; AmbientOcclusion = false;
                    CloudQuality = 0; ReflectionQuality = 0; ViewDistance = 2500f; TerrainDetail = 0; TreeGrassDensity = 0.35f;
                    break;
                case 1: // Medium
                    RenderScale = 1f; ShadowQuality = 1; ShadowDistance = 180f; TextureQuality = 0;
                    AntiAliasing = 1; BloomQuality = 1; MotionBlur = 1; AmbientOcclusion = false;
                    CloudQuality = 1; ReflectionQuality = 1; ViewDistance = 4500f; TerrainDetail = 1; TreeGrassDensity = 0.7f;
                    break;
                case 2: // High
                    RenderScale = 1f; ShadowQuality = 2; ShadowDistance = 300f; TextureQuality = 0;
                    AntiAliasing = 2; BloomQuality = 2; MotionBlur = 1; AmbientOcclusion = true;
                    CloudQuality = 2; ReflectionQuality = 2; ViewDistance = 6500f; TerrainDetail = 2; TreeGrassDensity = 0.9f;
                    break;
                case 3: // Ultra
                    RenderScale = 1f; ShadowQuality = 3; ShadowDistance = 450f; TextureQuality = 0;
                    AntiAliasing = 2; BloomQuality = 2; MotionBlur = 2; AmbientOcclusion = true;
                    CloudQuality = 2; ReflectionQuality = 2; ViewDistance = 8000f; TerrainDetail = 3; TreeGrassDensity = 1f;
                    break;
            }
            ApplyAll();
        }

        public static void RestoreDefaults()
        {
            loaded = true;
            FullscreenMode = 1; VSync = true; FpsCap = 0; PostProcessing = true;
            MonitorIndex = 0; Brightness = 0f; Gamma = 1f; HdrEnabled = true;
            UiScale = 1f; FieldOfView = 65f; CameraShake = 1f; ShowFps = false;
            ControlScheme = 1; EjectKey = UnityEngine.InputSystem.Key.H; Sensitivity = 1f; Deadzone = 0.08f; InvertPitch = false; InvertYaw = true;
            MasterVolume = 0.85f; MusicVolume = 0.7f; EffectsVolume = 0.9f; VoiceVolume = 0.9f; EngineVolume = 0.85f;
            Difficulty = 1; Units = 1; FlightAssists = 1;
            HudStyle = 0; RadarSize = 1f; RadarOpacity = 0.85f; CrosshairEnabled = true; DamageTextEnabled = true;
            CaptionsEnabled = false; HighContrastHud = false; ReduceCameraMotion = false;
            ApplyPreset(1);
            Save();
        }

        public static void ApplyAll()
        {
            QualitySettings.vSyncCount = VSync ? 1 : 0;
            Application.targetFrameRate = VSync ? -1 : (FpsCap > 0 ? FpsCap : -1);
            QualitySettings.globalTextureMipmapLimit = Mathf.Clamp(TextureQuality, 0, 2);

            FullScreenMode fsm = FullscreenMode switch
            {
                0 => FullScreenMode.ExclusiveFullScreen,
                2 => FullScreenMode.Windowed,
                _ => FullScreenMode.FullScreenWindow
            };
            Resolution[] res = Screen.resolutions;
            if (res != null && res.Length > 0 && ResolutionIndex >= 0 && ResolutionIndex < res.Length)
            {
                Screen.SetResolution(res[ResolutionIndex].width, res[ResolutionIndex].height, fsm);
            }
            else if (Screen.fullScreenMode != fsm)
            {
                Screen.fullScreenMode = fsm;
            }

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = Mathf.Clamp(RenderScale, 0.5f, 1.2f);
                urp.shadowDistance = ShadowDistance;
                urp.msaaSampleCount = AntiAliasing == 1 ? 2 : (AntiAliasing == 2 ? 4 : 1);
                urp.supportsHDR = HdrEnabled;
            }

            var gsm = UnityEngine.Object.FindAnyObjectByType<GraphicsSettingsManager>();
            if (gsm != null)
            {
                gsm.ApplyQualityLevel((GraphicsQualityLevel)Mathf.Clamp(TerrainDetail, 0, 3));
                gsm.ApplyEffectsLevel((GraphicsQualityLevel)Mathf.Clamp(CloudQuality, 0, 3));
                gsm.ApplyEnemyDifficulty((EnemyDifficulty)Mathf.Clamp(Difficulty, 0, 2));
            }

            AudioListener.volume = Mathf.Clamp01(MasterVolume);

            var combined = UnityEngine.Object.FindAnyObjectByType<CombinedFlightInput>();
            if (combined != null)
            {
                combined.SetInvert(FlightAxisAction.Pitch, InvertPitch);
                combined.SetInvert(FlightAxisAction.Yaw, InvertYaw);
            }
            if (ArduinoHOTAS.Instance != null)
            {
                ArduinoHOTAS.Instance.invertPitch = InvertPitch;
                ArduinoHOTAS.Instance.invertYaw = InvertYaw;
            }

            var cam = UnityEngine.Camera.main;
            if (cam != null)
            {
                cam.farClipPlane = Mathf.Max(2000f, ViewDistance);
            }

            var vol = UnityEngine.Object.FindAnyObjectByType<Volume>();
            if (vol != null && vol.profile != null)
            {
                if (vol.profile.TryGet(out Bloom bloom)) bloom.active = PostProcessing && BloomQuality > 0;
                if (vol.profile.TryGet(out MotionBlur mb)) mb.active = PostProcessing && MotionBlur > 0;
                if (vol.profile.TryGet(out ColorAdjustments ca)) ca.postExposure.Override(Brightness);
            }

            Save();
        }

        public static int EstimateVramMb()
        {
            float scale = RenderScale * RenderScale;
            int baseMb = 950;
            int texMb = TextureQuality == 0 ? 1150 : (TextureQuality == 1 ? 650 : 380);
            int shadowMb = (ShadowQuality + 1) * 180;
            int aaMb = AntiAliasing == 2 ? 320 : (AntiAliasing == 1 ? 160 : 80);
            int postMb = PostProcessing ? 140 : 0;
            return Mathf.RoundToInt((baseMb + texMb + shadowMb + aaMb + postMb) * Mathf.Clamp(scale, 0.6f, 1.3f));
        }

        public static int EstimateRamMb()
        {
            return 2400 + Mathf.RoundToInt(TreeGrassDensity * 750f) + TerrainDetail * 250;
        }
    }
}
