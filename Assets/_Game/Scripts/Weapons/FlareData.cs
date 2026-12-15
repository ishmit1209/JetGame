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
        [Range(4, 96)] public int poolSize = 64;
        [Min(0.02f)] public float cooldown = 0.05f;

        [Header("Salvo Pattern (1 Ammo = 1 Salvo, 2x4 Fans)")]
        [Min(1f)] public float wingspanMeters = 14f;
        [Range(1, 16)] public int flaresPerSalvo = 8;
        [Range(1, 16)] public int lowQualityFlaresPerSalvo = 4;
        [Range(0.1f, 1.5f)] public float fanStackOffsetWingspan = 0.5f;
        [Min(1f)] public float ejectSpeedMin = 20f;
        [Min(1f)] public float ejectSpeedMax = 45f;
        [Range(10f, 75f)] public float lateralAngleDeg = 46f;
        [Range(5f, 60f)] public float upperElevationDeg = 22f;
        [Range(5f, 60f)] public float lowerDepressionDeg = 24f;
        [Range(0f, 2f)] public float backwardBias = 0.45f;
        [Min(0f)] public float gravity = 9.81f;
        [Min(0.1f)] public float flareGravityMultiplier = 2.5f;
        [Min(0f)] public float airDrag = 0.16f;

        [Header("Burn & Heat")]
        [Min(0.5f)] public float burnDuration = 5.5f;
        [Min(10f)] public float heatValue = 260f;

        [Header("Visuals & Trails (White-Hot Core + Thick Smoke Streak)")]
        public Color headCoreColor = new Color(1f, 1f, 1f, 1f);
        public Color headHaloColor = new Color(1f, 0.96f, 0.90f, 0.65f);
        [Min(0.2f)] public float coreSpriteSize = 6.0f;
        [Min(0.2f)] public float haloSpriteSize = 13.5f;
        [Min(0.1f)] public float trailStartWidth = 1.4f;
        [Min(0.5f)] public float smokeTrailDuration = 3.5f;
        [Min(0.2f)] public float lowQualityTrailDuration = 2.0f;
        public Gradient coreColorOverLife = CreateDefaultCoreGradient();
        public Gradient haloColorOverLife = CreateDefaultHaloGradient();
        public Gradient trailColorOverLife = CreateDefaultTrailGradient();
        public AnimationCurve trailWidthCurve = new AnimationCurve(
            new Keyframe(0f, 1.0f),
            new Keyframe(0.3f, 1.75f),
            new Keyframe(1f, 2.4f));

        private static Gradient CreateDefaultCoreGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 1f, 1f), 0f),
                    new GradientColorKey(new Color(1f, 0.97f, 0.92f), 0.65f),
                    new GradientColorKey(new Color(1f, 0.88f, 0.72f), 1f)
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
                    new GradientColorKey(new Color(1f, 0.96f, 0.90f), 0f),
                    new GradientColorKey(new Color(1f, 0.90f, 0.78f), 0.6f),
                    new GradientColorKey(new Color(0.95f, 0.80f, 0.65f), 1f)
                },
                new[] { new GradientAlphaKey(0.65f, 0f), new GradientAlphaKey(0.40f, 0.65f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static Gradient CreateDefaultTrailGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.96f, 0.96f, 0.98f), 0f),
                    new GradientColorKey(new Color(0.84f, 0.84f, 0.87f), 0.35f),
                    new GradientColorKey(new Color(0.72f, 0.72f, 0.75f), 1f)
                },
                new[] { new GradientAlphaKey(0.90f, 0f), new GradientAlphaKey(0.55f, 0.5f), new GradientAlphaKey(0f, 1f) });
            return g;
        }
    }
}
