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
        [Min(0.2f)] public float coreSpriteSize = 1.75f;
        [Min(0.2f)] public float haloSpriteSize = 5.5f;
        [Min(0.1f)] public float trailStartWidth = 0.8f;
        [Min(0.5f)] public float smokeTrailDuration = 5.0f;
        [Min(0.2f)] public float lowQualityTrailDuration = 1.8f;
        public Gradient coreColorOverLife = CreateDefaultCoreGradient();
        public Gradient haloColorOverLife = CreateDefaultHaloGradient();
        public Gradient trailColorOverLife = CreateDefaultTrailGradient();
        public AnimationCurve trailWidthCurve = new AnimationCurve(
            new Keyframe(0f, 1.0f),
            new Keyframe(0.35f, 1.25f),
            new Keyframe(1f, 1.5f));

        private static Gradient CreateDefaultCoreGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.98f, 0.78f), 0f),
                    new GradientColorKey(new Color(1f, 0.70f, 0.22f), 0.45f),
                    new GradientColorKey(new Color(0.95f, 0.35f, 0.05f), 1f)
                },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.95f, 0.7f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static Gradient CreateDefaultHaloGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.62f, 0.15f), 0f),
                    new GradientColorKey(new Color(0.95f, 0.34f, 0.04f), 0.6f),
                    new GradientColorKey(new Color(0.75f, 0.18f, 0.02f), 1f)
                },
                new[] { new GradientAlphaKey(0.65f, 0f), new GradientAlphaKey(0.45f, 0.65f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static Gradient CreateDefaultTrailGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.78f, 0.48f), 0f),
                    new GradientColorKey(new Color(0.78f, 0.74f, 0.72f), 0.35f),
                    new GradientColorKey(new Color(0.55f, 0.55f, 0.58f), 1f)
                },
                new[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0.40f, 0.45f), new GradientAlphaKey(0f, 1f) });
            return g;
        }
    }
}
