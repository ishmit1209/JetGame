using JetCombat.Diagnostics;
using JetCombat.Flight;
using JetCombat.Settings;
using UnityEngine;

namespace JetCombat.VFX
{
    /// <summary>
    /// Drives Local-space upper-wing condensation clouds (attached to each wing, no trail)
    /// and a short, faint high-G wingtip vortex trail (max 0.5s). Zero per-frame allocations.
    /// </summary>
    public class WingVapourController : MonoBehaviour
    {
        [SerializeField] private FlightController flightController;
        [SerializeField] private JetEffectsData effectsData;
        [SerializeField] private ParticleSystem[] upperWingParticles;
        [SerializeField] private TrailRenderer[] wingtipTrails;

        private GraphicsSettingsManager graphicsSettings;
        private float leftIntensity;
        private float rightIntensity;
        private float lastAppliedLeft = -1f;
        private float lastAppliedRight = -1f;
        private float qualityEmissionScale = 1f;
        private bool vapourEnabledByQuality = true;

        public float LeftCondensationIntensity => leftIntensity;
        public float RightCondensationIntensity => rightIntensity;
        public float CurrentIntensity => 0.5f * (leftIntensity + rightIntensity);
        public bool IsVapourActive => CurrentIntensity > 0.01f;

        private void Awake()
        {
            if (flightController == null)
            {
                flightController = GetComponentInParent<FlightController>();
            }
            ApplyStaticParticleSettings();
            ApplyStaticTrailSettings();
        }

        private void ApplyStaticParticleSettings()
        {
            if (effectsData == null || upperWingParticles == null) return;
            float minLife = Mathf.Clamp(effectsData.vapourLifetime * 0.75f, 0.35f, 0.65f);
            float maxLife = Mathf.Clamp(effectsData.vapourLifetime * 1.25f, 0.45f, 0.75f);

            for (int i = 0; i < upperWingParticles.Length; i++)
            {
                ParticleSystem ps = upperWingParticles[i];
                if (ps == null) continue;
                var main = ps.main;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverDistanceMultiplier = 0f;
                emission.rateOverTimeMultiplier = 0f;
                if (!ps.isPlaying) ps.Play();
            }
        }

        private void ApplyStaticTrailSettings()
        {
            if (wingtipTrails == null || effectsData == null) return;

            var curve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(1f, 0f));

            for (int i = 0; i < wingtipTrails.Length; i++)
            {
                TrailRenderer tr = wingtipTrails[i];
                if (tr == null) continue;
                tr.time = Mathf.Min(0.5f, effectsData.wingtipTrailTime);
                tr.widthCurve = curve;
                tr.widthMultiplier = effectsData.wingtipTrailWidth;
                tr.minVertexDistance = 1.0f;
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                tr.receiveShadows = false;
                tr.emitting = false;
            }
        }

        private void OnDisable()
        {
            if (graphicsSettings != null)
            {
                graphicsSettings.OnQualityChanged -= HandleQualityChanged;
            }
        }

        public void BindGraphicsSettings(GraphicsSettingsManager manager)
        {
            if (graphicsSettings != null)
            {
                graphicsSettings.OnQualityChanged -= HandleQualityChanged;
            }

            graphicsSettings = manager;
            if (graphicsSettings != null)
            {
                graphicsSettings.OnQualityChanged += HandleQualityChanged;
                HandleQualityChanged(graphicsSettings.CurrentLevel, graphicsSettings.CurrentPreset);
            }
        }

        private void HandleQualityChanged(GraphicsQualityLevel level, GraphicsPreset preset)
        {
            qualityEmissionScale = preset.vfxEmissionMultiplier;
            vapourEnabledByQuality = preset.enableWingVapour;
        }

        private void Update()
        {
            if (flightController == null || effectsData == null) return;
            long tVap = FrameSpikeLogger.Begin();

            EvaluateEffects(
                flightController.Speed,
                Mathf.Abs(flightController.GForce),
                Mathf.Abs(flightController.AngleOfAttack),
                flightController.MachNumber,
                flightController.AileronDeflection,
                Time.deltaTime);

            FrameSpikeLogger.End(SpikeSystemId.Vapour, tVap);
        }

        public void EvaluateEffects(float speed, float absG, float absAoA, float mach, float aileron, float dt)
        {
            if (effectsData == null) return;

            float targetBase = 0f;
            bool meetsSpeed = speed >= effectsData.vapourMinSpeed;
            bool meetsCondensation = meetsSpeed &&
                (absG >= effectsData.vapourMinG ||
                 absAoA >= effectsData.vapourMinAoA ||
                 (mach >= effectsData.transonicVapourMinMach && mach <= effectsData.transonicVapourMaxMach));

            if (vapourEnabledByQuality && meetsCondensation)
            {
                float speedFactor = Mathf.InverseLerp(effectsData.vapourMinSpeed, effectsData.vapourMinSpeed + 60f, speed);
                float gFactor = absG >= effectsData.vapourMinG
                    ? Mathf.InverseLerp(effectsData.vapourMinG, effectsData.vapourFullG, absG)
                    : 0f;
                float aoaFactor = absAoA >= effectsData.vapourMinAoA
                    ? Mathf.InverseLerp(effectsData.vapourMinAoA, effectsData.vapourFullAoA, absAoA)
                    : 0f;

                float machBandCenter = 0.5f * (effectsData.transonicVapourMinMach + effectsData.transonicVapourMaxMach);
                float machBandHalf = Mathf.Max(0.01f, 0.5f * (effectsData.transonicVapourMaxMach - effectsData.transonicVapourMinMach));
                float transonicFactor = (mach >= effectsData.transonicVapourMinMach && mach <= effectsData.transonicVapourMaxMach)
                    ? Mathf.Clamp01(1f - Mathf.Abs(mach - machBandCenter) / machBandHalf) * 0.65f
                    : 0f;

                targetBase = Mathf.Clamp01(speedFactor * Mathf.Max(Mathf.Max(gFactor, aoaFactor), transonicFactor) * effectsData.humidity);
            }

            // Subtle roll-load bias per wing while keeping both smooth
            float targetLeft = Mathf.Clamp01(targetBase * (1f - aileron * 0.12f));
            float targetRight = Mathf.Clamp01(targetBase * (1f + aileron * 0.12f));

            float fadeRate = effectsData.vapourFadeRate; // ~3.33/s => 0.3s fade in/out
            leftIntensity = Mathf.MoveTowards(leftIntensity, targetLeft, dt * fadeRate);
            rightIntensity = Mathf.MoveTowards(rightIntensity, targetRight, dt * fadeRate);

            if (Mathf.Abs(leftIntensity - lastAppliedLeft) > 0.005f || Mathf.Abs(rightIntensity - lastAppliedRight) > 0.005f)
            {
                lastAppliedLeft = leftIntensity;
                lastAppliedRight = rightIntensity;
                ApplyWingCondensation(0, leftIntensity);
                ApplyWingCondensation(1, rightIntensity);
            }

            // Short high-G wingtip vortex only (not visible in normal flight)
            bool vortexActive = vapourEnabledByQuality && meetsSpeed && absG >= effectsData.wingtipTrailMinG;
            float gNorm = vortexActive ? Mathf.InverseLerp(effectsData.wingtipTrailMinG, effectsData.wingtipTrailFullG, absG) : 0f;
            UpdateWingtipVortex(vortexActive, gNorm);
        }

        private void ApplyWingCondensation(int index, float intensity)
        {
            if (upperWingParticles == null || index < 0 || index >= upperWingParticles.Length) return;
            ParticleSystem ps = upperWingParticles[index];
            if (ps == null) return;

            float rate = intensity > 0.001f ? intensity * effectsData.maxUpperWingEmission * qualityEmissionScale : 0f;
            float alpha = intensity > 0.001f ? Mathf.Lerp(0.35f, 0.60f, intensity) * intensity : 0f;

            var emission = ps.emission;
            emission.rateOverTimeMultiplier = rate;
            var main = ps.main;
            main.startColor = new Color(0.95f, 0.97f, 1f, alpha);
        }

        private void UpdateWingtipVortex(bool active, float gNorm)
        {
            if (wingtipTrails == null || effectsData == null) return;

            float alpha = active ? effectsData.wingtipTrailMaxAlpha * Mathf.Clamp01(0.35f + 0.65f * gNorm) : 0f;
            Color startCol = new Color(0.95f, 0.97f, 1f, alpha);
            Color endCol = new Color(0.95f, 0.97f, 1f, 0f);

            for (int i = 0; i < wingtipTrails.Length; i++)
            {
                TrailRenderer tr = wingtipTrails[i];
                if (tr == null) continue;
                tr.emitting = active;
                if (active)
                {
                    tr.widthMultiplier = effectsData.wingtipTrailWidth * Mathf.Lerp(0.6f, 1f, gNorm);
                    tr.startColor = startCol;
                    tr.endColor = endCol;
                }
            }
        }
    }
}
