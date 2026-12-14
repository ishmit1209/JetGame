using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Tuning parameters for countermeasure chaff clouds.
    /// </summary>
    [CreateAssetMenu(fileName = "ChaffData", menuName = "Jet Combat/Chaff Data")]
    public class ChaffData : ScriptableObject
    {
        [Header("Capacity & Pool")]
        [Min(1)] public int maxChaff = 36;
        [Range(4, 36)] public int poolSize = 24;
        [Min(0.05f)] public float cooldown = 0.65f;

        [Header("Burst Pattern")]
        [Range(1, 6)] public int burstCount = 3;
        [Min(0.05f)] public float burstInterval = 0.2f;
        [Min(1f)] public float ejectSpeed = 22f;

        [Header("Cloud Behaviour & Radar")]
        [Min(0.5f)] public float cloudDuration = 8.0f;
        [Min(10f)] public float radarReflectValue = 280f;
        [Min(5f)] public float bloomDiameter = 35f;
        [Min(0.2f)] public float bloomTime = 1.5f;
        [Range(8, 48)] public int glintParticlesPerBundle = 32;
        [Range(2, 16)] public int hazeParticlesPerBundle = 8;
    }
}
