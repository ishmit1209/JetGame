using UnityEngine;

namespace JetCombat.VFX
{
    /// <summary>
    /// Tuning parameters for Mach 1 sonic boom, condensation cloud, shock ring, and fighter wing vapour.
    /// </summary>
    [CreateAssetMenu(fileName = "JetEffectsData", menuName = "Jet Combat/Jet Effects Data")]
    public class JetEffectsData : ScriptableObject
    {
        [Header("Atmosphere")]
        [Range(0f, 1f)] public float humidity = 0.75f;

        [Header("Mach 1 Sonic Boom & Mach Cone")]
        [Range(0.8f, 0.99f)] public float machResetThreshold = 0.96f;
        [Min(0f)] public float boomShakeIntensity = 0.28f;
        [Min(0.05f)] public float boomShakeDuration = 0.4f;
        [Min(500f)] public float maxBoomAudibleDistance = 8000f;

        [Header("Prandtl-Glauert Condensation & Shock Ring")]
        [Range(0.85f, 1f)] public float condensationMinMach = 0.95f;
        [Range(1f, 1.15f)] public float condensationMaxMach = 1.05f;
        [Min(0.2f)] public float condensationDuration = 1.5f;
        [Min(0.2f)] public float condensationMaxScale = 1.35f;
        [Min(0.1f)] public float shockRingDuration = 0.65f;
        [Min(2f)] public float shockRingMaxScale = 22f;

        [Header("Wing-Surface Condensation (Local Space)")]
        [Min(1f)] public float vapourMinG = 4.0f;
        [Min(1f)] public float vapourOffG = 3.5f;
        [Min(4f)] public float vapourFullG = 9.0f;
        [Range(5f, 40f)] public float vapourMinAoA = 12f;
        [Range(5f, 38f)] public float vapourOffAoA = 10f;
        [Range(15f, 55f)] public float vapourFullAoA = 26f;
        [Range(0.8f, 1.05f)] public float transonicVapourMinMach = 0.90f;
        [Range(0.95f, 1.2f)] public float transonicVapourMaxMach = 1.10f;
        [Min(10f)] public float vapourMinSpeed = 40f;
        [Range(0.3f, 1.0f)] public float vapourLifetime = 0.55f;
        [Min(1f)] public float vapourFadeRate = 3.33f;
        [Min(0f)] public float maxUpperWingEmission = 45f;

        [Header("Short Wingtip Vortex (High G Only)")]
        [Min(2f)] public float wingtipTrailMinG = 4.0f;
        [Min(4f)] public float wingtipTrailFullG = 9.0f;
        [Range(0.1f, 0.5f)] public float wingtipTrailTime = 0.5f;
        [Min(0.02f)] public float wingtipTrailWidth = 0.15f;
        [Range(0f, 0.25f)] public float wingtipTrailMaxAlpha = 0.25f;

        [Header("Engine Contrails")]
        [Min(0f)] public float contrailMinAltitude = 5000f;
        [Min(1000f)] public float contrailFullAltitude = 6500f;
        [Range(5f, 20f)] public float contrailLifetime = 12f;
        [Min(0.1f)] public float contrailMinWidth = 0.65f;
        [Min(0.2f)] public float contrailMaxWidth = 1.65f;
        [Range(0f, 1f)] public float contrailBaseAlpha = 0.30f;
        [Range(0f, 1f)] public float contrailThrottleAlpha = 0.65f;
    }
}
