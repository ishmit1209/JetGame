using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Pooled countermeasure flare projectile: inherits jet velocity, arcs under gravity/drag,
    /// renders a pulsing additive sprite + halo with a thin white smoke TrailRenderer,
    /// and advertises a decaying HeatSource (~5s) to decoy IR missiles.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(HeatSource))]
    public class FlareProjectile : MonoBehaviour
    {
        private Rigidbody rb;
        private HeatSource heatSource;
        private Transform coreSprite;
        private Transform haloSprite;
        private MeshRenderer coreRenderer;
        private MeshRenderer haloRenderer;
        private MaterialPropertyBlock coreMpb;
        private MaterialPropertyBlock haloMpb;
        private TrailRenderer smokeTrail;
        private ParticleSystem spiralSmokePs;
        private FlareData activeData;
        private UnityEngine.Camera cachedCam;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private float burnTimer;
        private float totalBurnDuration = 5f;
        private float initialHeat = 260f;
        private float baseCoreSize = 1.75f;
        private float baseHaloSize = 5.5f;
        private float pulseSeed;
        private Vector3 velocity;
        private float gravity = 9.81f;
        private float airDrag = 0.3f;

        private void Awake()
        {
            EnsureComponents();
            pulseSeed = Random.Range(0f, 6.283f);
        }

        private void EnsureComponents()
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            if (heatSource == null) heatSource = GetComponent<HeatSource>();
            if (spiralSmokePs == null) BuildSpiralSmokeEmitter();
        }

        private void BuildSpiralSmokeEmitter()
        {
            var go = new GameObject("FlareSpiralSmoke");
            go.transform.SetParent(transform, false);
            spiralSmokePs = go.AddComponent<ParticleSystem>();
            spiralSmokePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = spiralSmokePs.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = 96;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.startColor = new Color(0.96f, 0.96f, 0.98f, 0.72f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var em = spiralSmokePs.emission;
            em.rateOverTime = 0f;
            em.rateOverDistance = 0.55f;

            var noise = spiralSmokePs.noise;
            noise.enabled = true;
            noise.strength = 1.6f;
            noise.frequency = 0.65f;
            noise.scrollSpeed = 0.5f;

            var vel = spiralSmokePs.velocityOverLifetime;
            vel.enabled = true;
            vel.orbitalY = 1.8f;

            var sol = spiralSmokePs.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 2.8f)));

            var col = spiralSmokePs.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.82f, 0.82f, 0.85f), 1f) },
                new[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0.35f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            Material smokeMat = JetCombat.VFX.VFXPoolManager.Instance != null
                ? JetCombat.VFX.VFXPoolManager.Instance.GetMissileSmokeMaterial()
                : null;
            if (smokeMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
                smokeMat = new Material(sh) { name = "Runtime_FlareSpiralSmoke_URP" };
                smokeMat.SetColor("_BaseColor", new Color(0.95f, 0.95f, 0.98f, 0.7f));
                if (smokeMat.HasProperty("_Surface")) smokeMat.SetFloat("_Surface", 1f);
            }
            rend.sharedMaterial = smokeMat;
        }

        public void SetVisualReferences(Transform core, Transform halo, TrailRenderer trail)
        {
            coreSprite = core;
            haloSprite = halo;
            smokeTrail = trail;
            coreRenderer = core != null ? core.GetComponent<MeshRenderer>() : null;
            haloRenderer = halo != null ? halo.GetComponent<MeshRenderer>() : null;
            if (coreMpb == null) coreMpb = new MaterialPropertyBlock();
            if (haloMpb == null) haloMpb = new MaterialPropertyBlock();
        }

        public void Launch(Vector3 spawnPos, Vector3 inheritedVelocity, Vector3 ejectVelocity, FlareData data, bool lowQuality = false)
        {
            gameObject.SetActive(true);
            EnsureComponents();

            activeData = data;
            totalBurnDuration = data != null ? Mathf.Max(0.5f, data.burnDuration) : 5f;
            burnTimer = totalBurnDuration;
            initialHeat = data != null ? data.heatValue : 260f;
            baseCoreSize = data != null ? data.coreSpriteSize : 6.0f;
            baseHaloSize = data != null ? data.haloSpriteSize : 20.0f;
            float baseGrav = data != null ? data.gravity : 9.81f;
            float gravMult = data != null ? data.flareGravityMultiplier : 2.5f;
            gravity = baseGrav * gravMult;
            airDrag = data != null ? data.airDrag : 0.16f;
            velocity = inheritedVelocity + ejectVelocity;

            transform.position = spawnPos;
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
            }

            if (heatSource != null)
            {
                heatSource.Configure(initialHeat, true, null, null);
            }

            if (coreSprite != null) coreSprite.localScale = Vector3.one * baseCoreSize;
            if (haloSprite != null) haloSprite.localScale = Vector3.one * baseHaloSize;

            if (smokeTrail != null)
            {
                smokeTrail.time = data != null
                    ? (lowQuality ? data.lowQualityTrailDuration : data.smokeTrailDuration)
                    : (lowQuality ? 1.8f : 5.0f);
                smokeTrail.widthMultiplier = data != null ? data.trailStartWidth : 0.8f;
                if (data != null && data.trailWidthCurve != null && data.trailWidthCurve.length > 0)
                {
                    smokeTrail.widthCurve = data.trailWidthCurve;
                }
                if (data != null && data.trailColorOverLife != null)
                {
                    smokeTrail.colorGradient = data.trailColorOverLife;
                }
                smokeTrail.Clear();
                smokeTrail.emitting = true;
            }
            if (spiralSmokePs != null)
            {
                var pm = spiralSmokePs.main;
                pm.startLifetime = lowQuality ? 1.5f : 3.2f;
                spiralSmokePs.Clear(true);
                spiralSmokePs.Play(true);
            }
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            velocity *= Mathf.Max(0f, 1f - airDrag * dt);
            velocity.y -= gravity * dt;
            transform.position += velocity * dt;
        }

        private void OnDisable()
        {
            velocity = Vector3.zero;
            if (smokeTrail != null) smokeTrail.emitting = false;
            if (spiralSmokePs != null) spiralSmokePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            burnTimer -= dt;
            if (burnTimer <= 0f)
            {
                if (smokeTrail != null) smokeTrail.emitting = false;
                gameObject.SetActive(false);
                return;
            }

            float lifeFrac = Mathf.Clamp01(burnTimer / totalBurnDuration);
            if (heatSource != null)
            {
                heatSource.SetHeatValue(initialHeat * Mathf.Pow(lifeFrac, 0.75f));
            }

            float elapsed = totalBurnDuration - burnTimer;
            float pulse = 1f + 0.14f * Mathf.Sin(elapsed * 38f + pulseSeed);
            float shrink = Mathf.Clamp01(burnTimer / 0.85f);

            if (cachedCam == null || !cachedCam.isActiveAndEnabled) cachedCam = UnityEngine.Camera.main;
            if (cachedCam != null)
            {
                Quaternion billRot = cachedCam.transform.rotation;
                if (coreSprite != null) coreSprite.rotation = billRot;
                if (haloSprite != null) haloSprite.rotation = billRot;
            }

            if (coreSprite != null) coreSprite.localScale = Vector3.one * (baseCoreSize * pulse * shrink);
            if (haloSprite != null) haloSprite.localScale = Vector3.one * (baseHaloSize * (0.95f + 0.1f * pulse) * shrink);

            float t = 1f - lifeFrac;
            if (coreRenderer != null && coreMpb != null && activeData != null && activeData.coreColorOverLife != null)
            {
                Color c = activeData.coreColorOverLife.Evaluate(t) * activeData.headCoreColor;
                coreMpb.SetColor(BaseColorId, c);
                coreRenderer.SetPropertyBlock(coreMpb);
            }
            if (haloRenderer != null && haloMpb != null && activeData != null && activeData.haloColorOverLife != null)
            {
                Color h = activeData.haloColorOverLife.Evaluate(t) * activeData.headHaloColor;
                haloMpb.SetColor(BaseColorId, h);
                haloRenderer.SetPropertyBlock(haloMpb);
            }
        }
    }
}
