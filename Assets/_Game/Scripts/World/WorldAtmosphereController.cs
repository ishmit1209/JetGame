using JetCombat.Settings;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JetCombat.World
{
    /// <summary>
    /// Applies TimeOfDaySettingsData (Day / Sunset) to RenderSettings, Sun light,
    /// distance haze fog, and URP shadow cascades with zero per-frame allocation.
    /// </summary>
    public class WorldAtmosphereController : MonoBehaviour
    {
        public static WorldAtmosphereController Instance { get; private set; }

        [SerializeField] private TimeOfDaySettingsData settings;
        [SerializeField] private Light sunLight;
        [SerializeField] private Material skyboxMaterial;

        private TimeOfDayMode currentMode;
        private Texture2D cloudCookieTex;

        private static readonly int AtmosphereThicknessId = Shader.PropertyToID("_AtmosphereThickness");
        private static readonly int SkyTintId = Shader.PropertyToID("_SkyTint");
        private static readonly int GroundColorId = Shader.PropertyToID("_GroundColor");
        private static readonly int ExposureId = Shader.PropertyToID("_Exposure");
        private static readonly int SunSizeId = Shader.PropertyToID("_SunSize");
        private static readonly int SunSizeConvergenceId = Shader.PropertyToID("_SunSizeConvergence");

        public TimeOfDayMode CurrentMode => currentMode;
        public TimeOfDaySettingsData Settings => settings;

        private void Awake()
        {
            Instance = this;
            if (sunLight == null) sunLight = RenderSettings.sun;
            if (skyboxMaterial == null) skyboxMaterial = RenderSettings.skybox;
            BuildCloudShadowCookie();
            currentMode = settings != null ? settings.defaultMode : TimeOfDayMode.Day;
            ApplyMode(currentMode);
        }

        private GraphicsSettingsManager gfxManager;

        private void OnEnable()
        {
            if (gfxManager == null) gfxManager = FindAnyObjectByType<GraphicsSettingsManager>();
            if (gfxManager != null) gfxManager.OnQualityChanged += HandleQualityChanged;
        }

        private void OnDisable()
        {
            if (gfxManager != null) gfxManager.OnQualityChanged -= HandleQualityChanged;
        }

        private void HandleQualityChanged(GraphicsQualityLevel _, GraphicsPreset preset)
        {
            if (sunLight == null) sunLight = RenderSettings.sun;
            if (sunLight != null)
            {
                sunLight.cookie = preset.enableCloudShadows ? cloudCookieTex : null;
                sunLight.cookieSize2D = new Vector2(3500f, 3500f);
            }
            if (preset.viewDistance > 1000f)
            {
                RenderSettings.fogEndDistance = preset.viewDistance * 0.92f;
            }
        }

        private void BuildCloudShadowCookie()
        {
            if (cloudCookieTex != null) return;
            const int size = 128;
            cloudCookieTex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            cloudCookieTex.wrapMode = TextureWrapMode.Repeat;
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float n = Mathf.PerlinNoise(Mathf.Cos(u * 6.28318f) * 1.8f + 4f, Mathf.Sin(v * 6.28318f) * 1.8f + 4f);
                    float shadow = Mathf.Lerp(0.58f, 1.0f, Mathf.SmoothStep(0.32f, 0.72f, n));
                    cloudCookieTex.SetPixel(x, y, new Color(shadow, shadow, shadow, 1f));
                }
            }
            cloudCookieTex.Apply();
        }

        public void SetMode(TimeOfDayMode mode)
        {
            currentMode = mode;
            ApplyMode(mode);
        }

        public void ToggleTimeOfDay()
        {
            SetMode(currentMode == TimeOfDayMode.Day ? TimeOfDayMode.Sunset : TimeOfDayMode.Day);
        }

        public void ApplyMode(TimeOfDayMode mode)
        {
            if (settings == null) return;
            TimeOfDayPreset p = settings.GetPreset(mode);

            if (sunLight == null) sunLight = RenderSettings.sun;
            if (sunLight != null)
            {
                sunLight.transform.rotation = Quaternion.Euler(p.sunEulerAngles);
                sunLight.color = p.sunColor;
                sunLight.intensity = p.sunIntensity;
                sunLight.shadows = LightShadows.Soft;
                RenderSettings.sun = sunLight;
            }

            if (skyboxMaterial == null) skyboxMaterial = RenderSettings.skybox;
            if (skyboxMaterial != null)
            {
                if (skyboxMaterial.HasProperty(AtmosphereThicknessId)) skyboxMaterial.SetFloat(AtmosphereThicknessId, p.atmosphereThickness);
                if (skyboxMaterial.HasProperty(SkyTintId)) skyboxMaterial.SetColor(SkyTintId, p.skyTint);
                if (skyboxMaterial.HasProperty(GroundColorId)) skyboxMaterial.SetColor(GroundColorId, p.groundColor);
                if (skyboxMaterial.HasProperty(ExposureId)) skyboxMaterial.SetFloat(ExposureId, p.skyExposure);
                if (skyboxMaterial.HasProperty(SunSizeId)) skyboxMaterial.SetFloat(SunSizeId, p.sunSize);
                if (skyboxMaterial.HasProperty(SunSizeConvergenceId)) skyboxMaterial.SetFloat(SunSizeConvergenceId, p.sunSizeConvergence);
                RenderSettings.skybox = skyboxMaterial;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = p.ambientSkyColor;
            RenderSettings.ambientEquatorColor = p.ambientEquatorColor;
            RenderSettings.ambientGroundColor = p.ambientGroundColor;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = p.fogColor;
            RenderSettings.fogStartDistance = p.fogStartDistance;
            RenderSettings.fogEndDistance = p.fogEndDistance;

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.shadowCascadeCount = Mathf.Clamp(settings.shadowCascades, 1, 4);
                urp.shadowDistance = Mathf.Max(100f, settings.shadowDistance);
            }
        }
    }
}
