using System;
using UnityEngine;

namespace JetCombat.Weapons
{
    public enum HardpointWeaponType
    {
        Empty = 0,
        Gun = 1,
        RocketPod = 2,
        MissilePlaceholder = 3,
        HeatSeekingMissile = 4,
        RadarMissile = 5,
        Bomb = 6
    }

    public enum SecondaryWeaponCategory
    {
        None = 0,
        Missile = 1,
        Rocket = 2,
        Bomb = 3
    }

    public enum MissileSeekerMode
    {
        Heat = 0,
        Radar = 1
    }

    [Serializable]
    public struct HardpointSlotConfig
    {
        public string hardpointName;
        public HardpointWeaponType weaponType;
        public GameObject placeholderPrefab;
        public MissileData missileData;
        public RocketData rocketData;
    }

    /// <summary>
    /// ScriptableObject loadout mapping Hardpoint_01..Hardpoint_08 (odd = right, even = left)
    /// to weapon slot types, scale multiplier, and optional placeholder/missile assets.
    /// </summary>
    [CreateAssetMenu(fileName = "WeaponLoadoutData", menuName = "Jet Combat/Weapon Loadout Data")]
    public class WeaponLoadoutData : ScriptableObject
    {
        [Header("Visual Scale")]
        [Range(1f, 4f)] public float projectileScaleMultiplier = 2.5f;

        [Header("Bomb Warhead")]
        [Min(5f)] public float bombExplosionRadius = 210f;
        [Min(10f)] public float bombExplosionEnergy = 600f;
        [Min(0.1f)] public float optionalBombVisualMultiplier = 1f;
        [Range(0.1f, 0.9f)] public float bombInnerKillRadiusFraction = 0.4f;
        [Min(0f)] public float bombCameraShakeIntensity = 3.0f;
        [Min(0.05f)] public float bombCameraShakeDuration = 0.65f;

        [Header("Launch Recoil")]
        [Min(0f)] public float launchImpulse = 450f;
        [Min(0f)] public float launchShakeIntensity = 0.25f;
        [Min(0.03f)] public float launchShakeDuration = 0.14f;

        [Header("Hardpoints (01-08, Odd=Right, Even=Left)")]
        public HardpointSlotConfig[] hardpoints = new HardpointSlotConfig[]
        {
            new HardpointSlotConfig { hardpointName = "Hardpoint_01", weaponType = HardpointWeaponType.HeatSeekingMissile },
            new HardpointSlotConfig { hardpointName = "Hardpoint_02", weaponType = HardpointWeaponType.HeatSeekingMissile },
            new HardpointSlotConfig { hardpointName = "Hardpoint_03", weaponType = HardpointWeaponType.HeatSeekingMissile },
            new HardpointSlotConfig { hardpointName = "Hardpoint_04", weaponType = HardpointWeaponType.HeatSeekingMissile },
            new HardpointSlotConfig { hardpointName = "Hardpoint_05", weaponType = HardpointWeaponType.RadarMissile },
            new HardpointSlotConfig { hardpointName = "Hardpoint_06", weaponType = HardpointWeaponType.RadarMissile },
            new HardpointSlotConfig { hardpointName = "Hardpoint_07", weaponType = HardpointWeaponType.Bomb },
            new HardpointSlotConfig { hardpointName = "Hardpoint_08", weaponType = HardpointWeaponType.Bomb }
        };

        public HardpointSlotConfig GetSlot(int index)
        {
            if (hardpoints == null || index < 0 || index >= hardpoints.Length)
            {
                return default;
            }
            return hardpoints[index];
        }
    }
}
