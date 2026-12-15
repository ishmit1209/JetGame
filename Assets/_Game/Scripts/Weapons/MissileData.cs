using UnityEngine;

namespace JetCombat.Weapons
{
    public enum MissileGuidanceMode
    {
        Infrared = 0,
        Radar = 1
    }

    public enum LockAcquisitionMode
    {
        Auto = 0,
        Manual = 1
    }

    /// <summary>
    /// Tuning parameters for IR and radar-guided missiles: seeker cone/range, PN guidance,
    /// motor burn, proximity fuze, explosion falloff, and flare/chaff decoy susceptibility.
    /// </summary>
    [CreateAssetMenu(fileName = "MissileData", menuName = "Jet Combat/Missile Data")]
    public class MissileData : ScriptableObject
    {
        [Header("Seeker")]
        public MissileGuidanceMode guidanceMode = MissileGuidanceMode.Infrared;
        [Range(5f, 60f)] public float seekerConeHalfAngleDeg = 25f;
        [Range(3f, 25f)] public float autoLockConeHalfAngleDeg = 9f;
        [Range(15f, 65f)] public float maxTrackAngleDeg = 42f;
        [Min(200f)] public float seekerMaxRange = 4000f;
        [Min(1f)] public float minLockHeat = 20f;
        [Range(2f, 20f)] public float aimHoverAngleDeg = 4.5f;
        [Min(0.2f)] public float autoMinLockTime = 1.8f;
        [Min(0.5f)] public float autoMaxLockTime = 3.8f;
        [Min(0.1f)] public float manualMinLockTime = 0.8f;
        [Min(0.2f)] public float manualMaxLockTime = 1.8f;
        [Min(0.05f)] public float lockDrainRate = 0.55f;
        [Min(0f)] public float lockBreakGraceTime = 0.65f;
        [Min(0f)] public float midCourseDuration = 1.5f;

        [Header("Lock Box Colours")]
        public Color lockColorStart = Color.white;
        public Color lockColorMid1 = new Color(1f, 0.92f, 0.16f, 1f);
        public Color lockColorMid2 = new Color(1f, 0.52f, 0.08f, 1f);
        public Color lockColorFinal = new Color(1f, 0.14f, 0.12f, 1f);

        [Header("Flight & Guidance")]
        [Min(0f)] public float ejectSpeed = 25f;
        [Min(10f)] public float rocketAcceleration = 110f;
        [Min(0.5f)] public float motorBurnTime = 4.5f;
        [Min(50f)] public float maxSpeed = 620f;
        [Min(5f)] public float maxTurnRateDegPerSec = 32f;
        [Range(1f, 6f)] public float pnNavGain = 3.5f;
        [Min(1f)] public float maxLifetime = 10f;
        [Min(0f)] public float ignoreJetDuration = 0.5f;

        [Header("Warhead & Proximity Fuze")]
        [Min(1f)] public float proximityRadius = 12f;
        [Min(2f)] public float explosionRadius = 70f;
        [Min(10f)] public float explosionEnergy = 320f;
        [Min(0.1f)] public float optionalVisualMultiplier = 1f;
        [Min(0f)] public float cameraShakeIntensity = 0.85f;
        [Min(0.05f)] public float cameraShakeDuration = 0.35f;

        [Header("Flare / Chaff Countermeasures")]
        [Range(0f, 1f)] public float flareDecoyBaseChance = 0.70f;
        [Min(0.05f)] public float flareDecoyCheckInterval = 0.15f;
        [Min(1f)] public float flareAirburstRadius = 15f;
        [Min(0.05f)] public float optionalAirBurstMultiplier = 0.14f;
        public AudioClip flarePopClip;
        [Range(0f, 1f)] public float chaffDecoyBaseChance = 0.65f;
        [Min(0.05f)] public float chaffDecoyCheckInterval = 0.15f;
        [Range(60f, 120f)] public float beamingAngleDeg = 90f;
        [Range(5f, 45f)] public float beamingToleranceDeg = 22f;

        [Header("Lock Tone Placeholder")]
        [Min(100f)] public float lockToneFreqHz = 880f;
        [Range(0f, 0.5f)] public float lockToneVolume = 0.08f;
    }
}
