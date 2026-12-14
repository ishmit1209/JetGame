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
        [Min(1)] public int maxFlares = 30;
        [Range(4, 64)] public int poolSize = 48;
        [Min(0.05f)] public float cooldown = 0.45f;

        [Header("Salvo Pattern (1 Ammo = 1 Salvo)")]
        [Range(1, 16)] public int flaresPerSalvo = 4;
        [Range(1, 16)] public int lowQualityFlaresPerSalvo = 4;
        [Min(1f)] public float ejectSpeedMin = 20f;
        [Min(1f)] public float ejectSpeedMax = 45f;
        [Range(0f, 80f)] public float spreadAngleMinDeg = 15f;
        [Range(0f, 85f)] public float spreadAngleMaxDeg = 60f;
        [Range(0f, 2f)] public float backwardBias = 0.35f;
        [Range(0f, 2f)] public float downwardBias = 0.65f;
        [Min(0f)] public float linearDamping = 1.15f;

        [Header("Burn & Heat")]
        [Min(0.5f)] public float burnDuration = 5.5f;
        [Min(10f)] public float heatValue = 260f;

        [Header("Visuals & Trails")]
        [Min(0.2f)] public float coreSpriteSize = 3.0f;
        [Min(0.2f)] public float haloSpriteSize = 10.0f;
        [Min(0.1f)] public float trailStartWidth = 1.2f;
        [Min(0.5f)] public float smokeTrailDuration = 7.0f;
        [Min(0.2f)] public float lowQualityTrailDuration = 3.5f;
        public Gradient coreColorOverLife = CreateDefaultCoreGradient();
        public Gradient haloColorOverLife = CreateDefaultHaloGradient();
        public Gradient trailColorOverLife = CreateDefaultTrailGradient();
        public AnimationCurve trailWidthCurve = new AnimationCurve(
            new Keyframe(0f, 1.0f),
            new Keyframe(0.35f, 1.2f),
            new Keyframe(1f, 1.5f));

        private static Gradient CreateDefaultCoreGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 1f, 1f), 0f),
                    new GradientColorKey(new Color(1f, 0.96f, 0.88f), 0.6f),
                    new GradientColorKey(new Color(1f, 0.78f, 0.55f), 1f)
                },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.95f, 0.75f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static Gradient CreateDefaultHaloGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.94f, 0.84f), 0f),
                    new GradientColorKey(new Color(1f, 0.82f, 0.62f), 0.65f),
                    new GradientColorKey(new Color(0.95f, 0.65f, 0.42f), 1f)
                },
                new[] { new GradientAlphaKey(0.58f, 0f), new GradientAlphaKey(0.38f, 0.65f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static Gradient CreateDefaultTrailGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.98f, 0.98f, 1f), 0f),
                    new GradientColorKey(new Color(0.86f, 0.86f, 0.88f), 0.4f),
                    new GradientColorKey(new Color(0.72f, 0.72f, 0.75f), 1f)
                },
                new[] { new GradientAlphaKey(0.82f, 0f), new GradientAlphaKey(0.45f, 0.5f), new GradientAlphaKey(0f, 1f) });
            return g;
        }
    }
}
