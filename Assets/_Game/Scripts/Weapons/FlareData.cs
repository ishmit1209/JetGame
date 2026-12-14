using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Tuning parameters for countermeasure flares.
    /// </summary>
    [CreateAssetMenu(fileName = "FlareData", menuName = "Jet Combat/Flare Data")]
    public class FlareData : ScriptableObject
    {
        [Header("Capacity & Pool")]
        [Min(1)] public int maxFlares = 40;
        [Range(4, 48)] public int poolSize = 40;
        [Min(0.05f)] public float cooldown = 0.45f;

        [Header("Salvo Pattern")]
        [Range(1, 16)] public int salvoCount = 8;
        [Range(1, 16)] public int lowQualitySalvoCount = 4;
        [Min(0.05f)] public float salvoDuration = 0.4f;
        [Min(1f)] public float ejectSpeedMin = 25f;
        [Min(1f)] public float ejectSpeedMax = 40f;
        [Range(0f, 80f)] public float spreadAngleMinDeg = 15f;
        [Range(0f, 85f)] public float spreadAngleMaxDeg = 60f;
        [Range(0f, 2f)] public float backwardBias = 0.35f;
        [Range(0f, 2f)] public float downwardBias = 0.65f;
        [Min(0f)] public float linearDamping = 1.15f;

        [Header("Burn & Heat")]
        [Min(0.5f)] public float burnDuration = 5.0f;
        [Min(10f)] public float heatValue = 260f;

        [Header("Visuals & Trails")]
        [Min(0.2f)] public float coreSpriteSize = 0.85f;
        [Min(0.2f)] public float haloSpriteSize = 3.0f;
        [Min(0.5f)] public float smokeTrailDuration = 5.0f;
        [Min(0.2f)] public float lowQualityTrailDuration = 1.8f;
    }
}
