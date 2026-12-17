using UnityEngine;
using JetCombat.Weapons;

namespace JetCombat.Enemies
{
    public enum GroundEnemyVehicleRole { Radar, Gun, Stryker }
    public enum GroundSamMissileMode { Heat, RadarWhenDetected }
    public enum GroundEnemyWeaponType { Gun = 0, HeatMissile = 1, RadarMissile = 2 }
    public enum GroundWeaponProfile { Auto = 0, RadarSam = 1, InfraredSam = 2, Manpads = 3, AaGun = 4, DualSam = 5 }

    [System.Serializable]
    public struct GroundEnemyWeaponSlot
    {
        public GroundEnemyWeaponType weaponType;
        [Min(100f)] public float range;
        [Min(0.5f)] public float cooldown;
        [Min(1)] public int missileCount;
        [Min(0f)] public float reloadTime;
        [Range(0.1f, 1f)] public float accuracy;
        public string launchPointName;
    }

    [CreateAssetMenu(fileName = "GroundEnemyVehicleData", menuName = "Jet Combat/Ground Enemy Vehicle Data")]
    public sealed class GroundEnemyVehicleData : ScriptableObject
    {
        public GroundEnemyVehicleRole role;
        public GroundWeaponProfile weaponProfile = GroundWeaponProfile.Auto;
        [Range(10f, 90f)] public float irSeekerConeDeg = 30f;
        [Min(0.5f)] public float irLockTime = 2.0f;
        public string displayName;
        [Min(0)] public int scoreValue = 200;
        [Range(0.05f, 2f)] public float cannonArmorMultiplier = 0.65f;
        [Min(0.5f)] public float visualScale = 3f;
        [Min(1f)] public float hitToleranceMultiplier = 2f;
        [Min(1f)] public float maxHealth = 500f;
        [Min(2f)] public float vehicleExplosionRadius = 32f;
        [Min(2f)] public float secondaryExplosionRadius = 14f;
        [Min(100f)] public float detectionRange = 4000f;
        [Min(100f)] public float gunRange = 2500f;
        [Min(100f)] public float samRange = 6000f;
        [Min(0f)] public float radarAccuracyBonus = 0.5f;
        [Min(0f)] public float radarLockRangeBonus = 1000f;
        [Min(0f)] public float antennaDegreesPerSecond = 18f;
        [Min(0f)] public float gunDegreesPerSecond = 80f;
        [Min(0.1f)] public float gunBurstDuration = 1.2f;
        [Min(0.1f)] public float gunBurstCooldown = 1.4f;
        [Header("Gun Aim & Bursts")]
        [Min(0.1f)] public float aimConeDeg = 1.5f;
        [Min(0f)] public float spreadPerKm = 0.5f;
        [Range(0.1f, 1f)] public float leadFactor = 0.65f;
        [Min(0.05f)] public float reactionDelay = 0.6f;
        [Min(0.1f)] public float burstLength = 0.75f;
        [Min(0.1f)] public float restTime = 2.5f;
        [Min(0.5f)] public float damagePerHit = 20f;
        [Min(200f)] public float maxEffectiveRange = 1500f;

        [Header("Elevation Masking")]
        [Min(0f)] public float minElevation = 30f;
        [Range(0f, 45f)] public float minElevationAngleDeg = 5f;
        [Min(0f)] public float elevationHysteresisSeconds = 2f;

        [Header("Enemy Missiles")]
        [Min(0f)] public float missileCooldown = 10f;
        [Min(1)] public int missileCount = 4;
        [Min(5f)] public float enemyMissileDamageEnergy = 65f;
        public Mesh enemyMissileMesh;
        public Material[] enemyMissileMaterials;
        [Min(0.5f)] public float enemyMissileVisualScale = 2.5f;
        [Min(0f)] public float gunAccuracy = 0.65f;
        [Min(0f)] public float gunDamage = 20f;
        [Min(0f)] public float wheelRadius = 0.35f;
        [Min(0f)] public float patrolSpeed = 7f;
        public GroundSamMissileMode samMissileMode = GroundSamMissileMode.RadarWhenDetected;
        public CannonData cannonData;
        public MissileData heatMissile;
        public MissileData radarMissile;

        [Header("Data-Driven Weapon Slots")]
        public GroundEnemyWeaponSlot[] weapons;
        public Material burntWreckMaterial;
        public GameObject explosionPrefab;
        public GameObject smokePrefab;
        public GameObject firePrefab;
    }
}
