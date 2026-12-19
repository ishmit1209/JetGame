using System;
using JetCombat.Settings;
using UnityEngine;

namespace JetCombat.VFX
{
    public enum EffectId
    {
        GroundExplosion = 0,
        BombExplosion = 1,
        FuelTankExplosion = 2,
        SmallExplosion = 3,
        AirExplosion = 4,
        MissileLaunchPuff = 5,
        MissileMotorFlame = 6,
        MissileSmokeTrail = 7,
        FlareTrail = 8,
        Afterburner = 9,
        JetDamage = 10,
        PersistentFire = 11,
        HitSparks = 12,
        HitDust = 13,
        MuzzleFlash = 14,
        GunSmoke = 15,
        MissileExplosion = 16
    }

    [Serializable]
    public struct EffectTierSettings
    {
        [Range(0.1f, 2f)] public float particleCountMultiplier;
        [Range(0.5f, 1.5f)] public float sizeMultiplier;
        [Range(0.1f, 2f)] public float smokeLifetimeMultiplier;
        public bool enablePointLights;
        public bool enableHeatHaze;
        public bool enableDebrisBounce;
        [Min(1)] public int maxSimultaneousExplosions;
        [Min(500f)] public float cullDistanceMeters;
    }

    [Serializable]
    public class EffectEntry
    {
        public EffectId id;
        public string displayName;
        public GameObject prefab;
        [Min(0.1f)] public float baseScale = 1f;
        [Tooltip("Visual-only scale multiplier (does not affect damage radius or camera shake).")]
        [Min(0.1f)] public float visualScale = 1f;
        [Min(0.1f)] public float baseDuration = 10f;
        public bool hasSecondaryExplosion;
        [Min(0.1f)] public float secondaryDelay = 0.6f;
        [Min(0.1f)] public float secondaryScale = 1.25f;
        public bool spawnsPersistentFire;
        [Min(1f)] public float persistentFireDuration = 25f;
    }

    /// <summary>
    /// Central catalog of all combat VFX prefabs and Low/Medium/High/Ultra quality tier scaling.
    /// </summary>
    [CreateAssetMenu(fileName = "EffectsLibrary", menuName = "Jet Combat/Effects Library")]
    public class EffectsLibrary : ScriptableObject
    {
        [Header("Catalog Entries")]
        public EffectEntry[] entries = Array.Empty<EffectEntry>();

        [Header("Quality Tiers")]
        public EffectTierSettings low = new EffectTierSettings
        {
            particleCountMultiplier = 0.35f,
            sizeMultiplier = 0.85f,
            smokeLifetimeMultiplier = 0.35f,
            enablePointLights = false,
            enableHeatHaze = false,
            enableDebrisBounce = false,
            maxSimultaneousExplosions = 2,
            cullDistanceMeters = 4500f
        };

        public EffectTierSettings medium = new EffectTierSettings
        {
            particleCountMultiplier = 0.75f,
            sizeMultiplier = 1.0f,
            smokeLifetimeMultiplier = 0.85f,
            enablePointLights = true,
            enableHeatHaze = true,
            enableDebrisBounce = true,
            maxSimultaneousExplosions = 4,
            cullDistanceMeters = 6500f
        };

        public EffectTierSettings high = new EffectTierSettings
        {
            particleCountMultiplier = 1.15f,
            sizeMultiplier = 1.1f,
            smokeLifetimeMultiplier = 1.15f,
            enablePointLights = true,
            enableHeatHaze = true,
            enableDebrisBounce = true,
            maxSimultaneousExplosions = 6,
            cullDistanceMeters = 8500f
        };

        public EffectTierSettings ultra = new EffectTierSettings
        {
            particleCountMultiplier = 1.5f,
            sizeMultiplier = 1.2f,
            smokeLifetimeMultiplier = 1.4f,
            enablePointLights = true,
            enableHeatHaze = true,
            enableDebrisBounce = true,
            maxSimultaneousExplosions = 8,
            cullDistanceMeters = 11000f
        };

        public EffectTierSettings GetTier(GraphicsQualityLevel level)
        {
            return level switch
            {
                GraphicsQualityLevel.Low => low,
                GraphicsQualityLevel.High => high,
                GraphicsQualityLevel.Ultra => ultra,
                _ => medium
            };
        }

        public EffectEntry GetEntry(EffectId id)
        {
            if (entries == null) return null;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i] != null && entries[i].id == id) return entries[i];
            }
            return null;
        }
    }

    /// <summary>
    /// Low-overhead active particle counter for the F3 debug overlay and VFX test scene.
    /// </summary>
    public static class VfxParticleCounter
    {
        private static float lastSampleTime = -10f;
        private static int cachedCount;

        public static int GetActiveParticleCount(bool forceRefresh = false)
        {
            float now = Time.unscaledTime;
            if (!forceRefresh && now - lastSampleTime < 0.2f) return cachedCount;
            lastSampleTime = now;

            var systems = UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            int total = 0;
            for (int i = 0; i < systems.Length; i++)
            {
                if (systems[i] != null) total += systems[i].particleCount;
            }
            cachedCount = total;
            return cachedCount;
        }
    }
}
