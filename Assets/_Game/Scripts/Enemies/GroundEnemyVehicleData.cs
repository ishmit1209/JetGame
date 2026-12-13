using UnityEngine;
using JetCombat.Weapons;

namespace JetCombat.Enemies
{
    public enum GroundEnemyVehicleRole { Radar, Gun, Stryker }
    public enum GroundSamMissileMode { Heat, RadarWhenDetected }

    [CreateAssetMenu(fileName = "GroundEnemyVehicleData", menuName = "Jet Combat/Ground Enemy Vehicle Data")]
    public sealed class GroundEnemyVehicleData : ScriptableObject
    {
        public GroundEnemyVehicleRole role;
        [Min(0.5f)] public float visualScale = 3f;
        [Min(1f)] public float hitToleranceMultiplier = 2f;
        [Min(1f)] public float maxHealth = 500f;
        [Min(100f)] public float detectionRange = 4000f;
        [Min(100f)] public float gunRange = 2500f;
        [Min(100f)] public float samRange = 6000f;
        [Min(0f)] public float radarAccuracyBonus = 0.5f;
        [Min(0f)] public float radarLockRangeBonus = 1000f;
        [Min(0f)] public float antennaDegreesPerSecond = 18f;
        [Min(0f)] public float gunDegreesPerSecond = 80f;
        [Min(0.1f)] public float gunBurstDuration = 1.2f;
        [Min(0.1f)] public float gunBurstCooldown = 1.4f;
        [Min(0f)] public float missileCooldown = 8f;
        [Min(1)] public int missileCount = 4;
        [Min(0f)] public float gunAccuracy = 0.65f;
        [Min(0f)] public float gunDamage = 20f;
        [Min(0f)] public float wheelRadius = 0.35f;
        [Min(0f)] public float patrolSpeed = 7f;
        public GroundSamMissileMode samMissileMode = GroundSamMissileMode.RadarWhenDetected;
        public CannonData cannonData;
        public MissileData heatMissile;
        public MissileData radarMissile;
        public Material burntWreckMaterial;
        public GameObject explosionPrefab;
        public GameObject smokePrefab;
        public GameObject firePrefab;
    }
}
