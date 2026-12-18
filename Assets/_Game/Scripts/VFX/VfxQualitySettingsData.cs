using System;
using JetCombat.Settings;
using UnityEngine;

namespace JetCombat.VFX
{
    public enum VfxType
    {
        MissileExplosion = 0,
        BombExplosion = 1,
        VehicleExplosion = 2,
        HitSparks = 3,
        HitDust = 4,
        MuzzleFlash = 5,
        GunSmoke = 6,
        FuelTankExplosion = 7,
        SmallExplosion = 8,
        AirExplosion = 9,
        MissileLaunchPuff = 10
    }

    [Serializable]
    public struct VfxQualityTier
    {
        [Range(0.1f, 2f)] public float particleMultiplier;
        [Range(0f, 2f)] public float smokeLifetimeMultiplier;
        public bool lightFlashEnabled;
        [Min(1)] public int maxSimultaneousExplosions;
        [Min(200f)] public float cullDistanceMeters;
    }

    /// <summary>
    /// ScriptableObject holding VFX prefab references and Low/Medium/High/Ultra scaling table.
    /// </summary>
    [CreateAssetMenu(fileName = "VfxQualitySettingsData", menuName = "Jet Combat/VFX Quality Settings")]
    public class VfxQualitySettingsData : ScriptableObject
    {
        [Header("Explosion & Impact Prefabs (Assets/_Game/VFX/Prefabs)")]
        public GameObject missileExplosionPrefab;
        public GameObject bombExplosionPrefab;
        public GameObject vehicleExplosionPrefab;
        public GameObject fuelTankExplosionPrefab;
        public GameObject smallExplosionPrefab;
        public GameObject airExplosionPrefab;
        public GameObject missileLaunchPuffPrefab;
        public GameObject hitSparksPrefab;
        public GameObject hitDustPrefab;
        public GameObject muzzleFlashPrefab;
        public GameObject gunSmokePrefab;

        [Header("Library Reference")]
        public EffectsLibrary effectsLibrary;

        [Header("Looping Fire & Smoke Prefabs")]
        public GameObject fireBlackSmokePrefab;
        public GameObject jetDamageFirePrefab;
        public GameObject damageSmokePrefab;
        public GameObject missileFlamePrefab;
        public GameObject persistentFirePrefab;

        [Header("Flare, Chaff & Decal Materials")]
        public Material flareCoreMaterial;
        public Material flareHaloMaterial;
        public Material flareSmokeTrailMaterial;
        public Material chaffGlintMaterial;
        public Material chaffHazeMaterial;
        public Material scorchDecalMaterial;

        [Header("Pool Sizes")]
        [Min(1)] public int explosionPoolSize = 8;
        [Min(1)] public int impactPoolSize = 16;
        [Min(1)] public int muzzlePoolSize = 10;
        [Min(1)] public int gunSmokePoolSize = 24;
        [Range(1, 8)] public int maxPersistentFires = 4;

        [Header("Environment & Audio Hooks")]
        public Vector3 windDirection = new Vector3(1f, 0f, 0.35f);
        public AudioClip explosionBoomClip;
        public AudioClip bombBoomClip;
        [Min(50f)] public float speedOfSound = 343f;

        [Header("Blast-Radius Scale Reference")]
        [Min(0.1f)] public float explosionPrefabReferenceRadius = 1f;
        [Min(0.1f)] public float optionalVisualMultiplier = 1f;

        [Header("Quality Tiers (Low / Medium / High / Ultra)")]
        public VfxQualityTier low = new VfxQualityTier
        {
            particleMultiplier = 0.5f,
            smokeLifetimeMultiplier = 0f,
            lightFlashEnabled = false,
            maxSimultaneousExplosions = 2,
            cullDistanceMeters = 6000f
        };
        public VfxQualityTier medium = new VfxQualityTier
        {
            particleMultiplier = 1f,
            smokeLifetimeMultiplier = 1f,
            lightFlashEnabled = false,
            maxSimultaneousExplosions = 2,
            cullDistanceMeters = 7500f
        };
        public VfxQualityTier high = new VfxQualityTier
        {
            particleMultiplier = 1.35f,
            smokeLifetimeMultiplier = 1.25f,
            lightFlashEnabled = true,
            maxSimultaneousExplosions = 4,
            cullDistanceMeters = 7000f
        };
        public VfxQualityTier ultra = new VfxQualityTier
        {
            particleMultiplier = 1.75f,
            smokeLifetimeMultiplier = 1.5f,
            lightFlashEnabled = true,
            maxSimultaneousExplosions = 6,
            cullDistanceMeters = 9000f
        };

        public VfxQualityTier GetTier(GraphicsQualityLevel level)
        {
            return level switch
            {
                GraphicsQualityLevel.Low => low,
                GraphicsQualityLevel.High => high,
                GraphicsQualityLevel.Ultra => ultra,
                _ => medium
            };
        }
    }
}
