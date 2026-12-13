using UnityEngine;

namespace JetCombat.Missions
{
    /// <summary>
    /// Tuning parameters for airbase ServiceZone repair and rearm.
    /// </summary>
    [CreateAssetMenu(fileName = "ServiceZoneData", menuName = "Jet Combat/Service Zone Data")]
    public class ServiceZoneData : ScriptableObject
    {
        [Header("Zone & Entry Conditions")]
        public Vector3 zoneSize = new Vector3(45f, 10f, 55f);
        [Min(0.5f)] public float maxSpeedForService = 5f;

        [Header("Service Timing (Seconds)")]
        [Min(1f)] public float baseServiceDuration = 8f;
        [Min(0.5f)] public float minServiceDuration = 3f;

        [Header("Aircraft Lost Respawn")]
        [Min(0.5f)] public float aircraftLostScreenSeconds = 3f;
    }
}
