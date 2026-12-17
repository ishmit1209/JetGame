using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Tuning parameters for an aircraft's primary Muzzle cannon.
    /// </summary>
    [CreateAssetMenu(fileName = "CannonData", menuName = "Jet Combat/Cannon Data")]
    public class CannonData : ScriptableObject
    {
        [Header("Firing & Ballistics")]
        [Min(60f)] public float roundsPerMinute = 1200f;
        [Min(100f)] public float muzzleSpeed = 1000f;
        [Range(0f, 3f)] public float gravityScale = 1f;
        [Min(0.01f)] public float bulletMassKg = 0.102f;
        [Min(0.0001f)] public float damageEnergyScale = 0.0012f;
        [Range(0f, 5f)] public float spreadDegrees = 0.65f;
        [Min(100f)] public float maxRange = 2000f;
        [Min(0.2f)] public float bulletLifetime = 2.2f;

        [Header("Ammo & Tracers")]
        [Min(1)] public int maxAmmo = 600;
        [Min(1)] public int tracerInterval = 4;
        [Range(16, 200)] public int poolSize = 40;

        [Header("Recoil")]
        [Min(0f)] public float recoilShakeIntensity = 0.08f;
        [Min(0.02f)] public float recoilShakeDuration = 0.06f;
        [Min(0f)] public float recoilPitchImpulse = 35f;
    }
}
