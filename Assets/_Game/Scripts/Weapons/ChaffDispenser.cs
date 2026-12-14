using JetCombat.Damage;
using JetCombat.Settings;
using JetCombat.VFX;
using UnityEngine;
using UnityEngine.Rendering;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Pooled countermeasure chaff dispenser shared by player and AI aircraft.
    /// Releases a burst of 3 bundles spaced 0.2s apart that bloom into shimmering silver-grey clouds.
    /// </summary>
    public class ChaffDispenser : MonoBehaviour
    {
        [SerializeField] private ChaffData chaffData;
        [SerializeField] private Rigidbody jetRigidbody;
        [SerializeField] private DamageReceiver damageReceiver;

        private ChaffCloud[] pool;
        private int poolCursor;
        private float cooldownTimer;
        private int pendingBurst;
        private float burstInterval;
        private float burstTimer;
        private bool alternateSide;
        private GraphicsSettingsManager cachedGraphics;

        public ChaffData Data => chaffData;
        public int ChaffRemaining { get; private set; }
        public int MaxChaff => chaffData != null ? chaffData.maxChaff : 36;

        private void Awake()
        {
            if (jetRigidbody == null) jetRigidbody = GetComponent<Rigidbody>();
            if (damageReceiver == null) damageReceiver = GetComponent<DamageReceiver>();
            cachedGraphics = FindAnyObjectByType<GraphicsSettingsManager>();
            ChaffRemaining = MaxChaff;
            BuildPool();
        }

        private void OnEnable()
        {
            if (damageReceiver != null) damageReceiver.OnPartsReset += ResetChaff;
        }

        private void OnDisable()
        {
            if (damageReceiver != null) damageReceiver.OnPartsReset -= ResetChaff;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (cooldownTimer > 0f) cooldownTimer = Mathf.Max(0f, cooldownTimer - dt);

            if (pendingBurst > 0)
            {
                if (damageReceiver != null && damageReceiver.IsDestroyed)
                {
                    pendingBurst = 0;
                    return;
                }

                burstTimer -= dt;
                while (pendingBurst > 0 && burstTimer <= 0f)
                {
                    ReleaseSingleBundle();
                    pendingBurst--;
                    burstTimer += burstInterval;
                }
            }
        }

        private void BuildPool()
        {
            int size = chaffData != null ? Mathf.Clamp(chaffData.poolSize, 4, 36) : 24;
            pool = new ChaffCloud[size];

            var vfxSettings = VFXPoolManager.Instance != null ? VFXPoolManager.Instance.Settings : null;
            Material glintMat = vfxSettings != null ? vfxSettings.chaffGlintMaterial : null;
            Material hazeMat = vfxSettings != null ? vfxSettings.chaffHazeMaterial : null;

            if (glintMat == null || hazeMat == null)
            {
                Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                if (glintMat == null)
                {
                    glintMat = CreateTransparentMat(particleShader, "Runtime_ChaffGlint_URP", new Color(0.92f, 0.95f, 1.0f, 0.9f));
                }
                if (hazeMat == null)
                {
                    Material fallbackSmoke = VFXPoolManager.Instance != null ? VFXPoolManager.Instance.GetMissileSmokeMaterial() : null;
                    hazeMat = fallbackSmoke != null ? fallbackSmoke : CreateTransparentMat(particleShader, "Runtime_ChaffHaze_URP", new Color(0.75f, 0.78f, 0.82f, 0.22f));
                }
            }

            float cloudDur = chaffData != null ? chaffData.cloudDuration : 8f;
            float bloomSpeed = chaffData != null ? (chaffData.bloomDiameter * 0.5f / Mathf.Max(0.4f, chaffData.bloomTime)) : 12f;

            Gradient glintGrad = new Gradient();
            glintGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.96f, 0.98f, 1f), 0f),
                    new GradientColorKey(new Color(0.82f, 0.85f, 0.90f), 0.5f),
                    new GradientColorKey(new Color(0.68f, 0.70f, 0.74f), 1f)
                },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.1f), new GradientAlphaKey(0.65f, 0.6f), new GradientAlphaKey(0f, 1f) });

            Gradient hazeGrad = new Gradient();
            hazeGrad.SetKeys(
                new[] { new GradientColorKey(new Color(0.75f, 0.78f, 0.82f), 0f), new GradientColorKey(new Color(0.60f, 0.62f, 0.66f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.22f, 0.18f), new GradientAlphaKey(0.14f, 0.6f), new GradientAlphaKey(0f, 1f) });

            GameObject poolRoot = new GameObject($"{name}_ChaffPool");
            for (int i = 0; i < size; i++)
            {
                GameObject go = new GameObject($"Chaff_{i}");
                go.transform.SetParent(poolRoot.transform, false);

                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.25f;

                // 1. Glinting thin silver-grey strips
                var glintGo = new GameObject("ChaffGlints");
                glintGo.transform.SetParent(go.transform, false);
                var glintPs = glintGo.AddComponent<ParticleSystem>();
                glintPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                {
                    var main = glintPs.main;
                    main.playOnAwake = false;
                    main.loop = false;
                    main.duration = 0.1f;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(cloudDur * 0.75f, cloudDur);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(bloomSpeed * 0.55f, bloomSpeed * 1.1f);
                    main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
                    main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.283f);
                    main.gravityModifier = 0.08f;
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.maxParticles = 48;

                    var em = glintPs.emission;
                    em.enabled = true;
                    em.rateOverTime = 0f;
                    em.SetBursts(new[] { new ParticleSystem.Burst(0f, 32) });

                    var shape = glintPs.shape;
                    shape.enabled = true;
                    shape.shapeType = ParticleSystemShapeType.Sphere;
                    shape.radius = 0.5f;

                    var limitVel = glintPs.limitVelocityOverLifetime;
                    limitVel.enabled = true;
                    limitVel.limit = 1.6f;
                    limitVel.dampen = 0.35f;

                    var col = glintPs.colorOverLifetime;
                    col.enabled = true;
                    col.color = glintGrad;

                    var noise = glintPs.noise;
                    noise.enabled = true;
                    noise.strength = 0.85f;
                    noise.frequency = 1.4f;
                    noise.scrollSpeed = 1.2f;
                    noise.sizeAmount = 0.45f; // Random twinkle size flicker

                    var pr = glintGo.GetComponent<ParticleSystemRenderer>();
                    pr.renderMode = ParticleSystemRenderMode.Stretch;
                    pr.lengthScale = 2.6f;
                    pr.velocityScale = 0.08f;
                    pr.sharedMaterial = glintMat;
                    pr.shadowCastingMode = ShadowCastingMode.Off;
                    pr.receiveShadows = false;
                }

                // 2. Faint hazy silver-grey volume
                var hazeGo = new GameObject("ChaffHaze");
                hazeGo.transform.SetParent(go.transform, false);
                var hazePs = hazeGo.AddComponent<ParticleSystem>();
                hazePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                {
                    var main = hazePs.main;
                    main.playOnAwake = false;
                    main.loop = false;
                    main.duration = 0.1f;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(cloudDur * 0.8f, cloudDur);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(bloomSpeed * 0.35f, bloomSpeed * 0.75f);
                    main.startSize = new ParticleSystem.MinMaxCurve(8f, 14f);
                    main.gravityModifier = 0.05f;
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.maxParticles = 16;

                    var em = hazePs.emission;
                    em.enabled = true;
                    em.rateOverTime = 0f;
                    em.SetBursts(new[] { new ParticleSystem.Burst(0f, 8) });

                    var shape = hazePs.shape;
                    shape.enabled = true;
                    shape.shapeType = ParticleSystemShapeType.Sphere;
                    shape.radius = 0.6f;

                    var limitVel = hazePs.limitVelocityOverLifetime;
                    limitVel.enabled = true;
                    limitVel.limit = 1.2f;
                    limitVel.dampen = 0.35f;

                    var sol = hazePs.sizeOverLifetime;
                    sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                        new Keyframe(0f, 0.35f),
                        new Keyframe(0.25f, 1.0f),
                        new Keyframe(1f, 1.85f)));

                    var col = hazePs.colorOverLifetime;
                    col.enabled = true;
                    col.color = hazeGrad;

                    var pr = hazeGo.GetComponent<ParticleSystemRenderer>();
                    pr.sharedMaterial = hazeMat;
                    pr.shadowCastingMode = ShadowCastingMode.Off;
                    pr.receiveShadows = false;
                }

                ChaffCloud cc = go.AddComponent<ChaffCloud>();
                cc.SetParticleSystems(glintPs, hazePs);
                go.SetActive(false);
                pool[i] = cc;
            }
        }

        public bool TryDeployChaff()
        {
            if (ChaffRemaining <= 0 || cooldownTimer > 0f || pendingBurst > 0 || pool == null) return false;
            if (damageReceiver != null && damageReceiver.IsDestroyed) return false;

            int desiredBurst = chaffData != null ? chaffData.burstCount : 3;
            int count = Mathf.Clamp(desiredBurst, 1, ChaffRemaining);
            burstInterval = chaffData != null ? chaffData.burstInterval : 0.2f;
            cooldownTimer = chaffData != null ? chaffData.cooldown : 0.65f;

            ReleaseSingleBundle();
            pendingBurst = count - 1;
            burstTimer = burstInterval;
            return true;
        }

        private void ReleaseSingleBundle()
        {
            if (ChaffRemaining <= 0 || pool == null) return;
            ChaffRemaining--;
            alternateSide = !alternateSide;

            if (cachedGraphics == null) cachedGraphics = FindAnyObjectByType<GraphicsSettingsManager>();
            float qualMult = 1f;
            if (cachedGraphics != null)
            {
                qualMult = cachedGraphics.EffectsLevel switch
                {
                    GraphicsQualityLevel.Low => 0.5f,
                    GraphicsQualityLevel.High => 1.25f,
                    GraphicsQualityLevel.Ultra => 1.5f,
                    _ => 1f
                };
            }

            float sideSign = alternateSide ? 1f : -1f;
            float ejectSpd = chaffData != null ? chaffData.ejectSpeed : 22f;
            Vector3 jetVel = jetRigidbody != null ? jetRigidbody.linearVelocity : Vector3.zero;
            Vector3 ejectDir = (-transform.up * 0.4f + transform.right * (0.75f * sideSign) - transform.forward * 0.35f).normalized;
            Vector3 spawnPos = transform.position - transform.up * 0.6f - transform.forward * 2.4f + transform.right * (0.5f * sideSign);

            ChaffCloud cc = pool[poolCursor];
            poolCursor = (poolCursor + 1) % pool.Length;
            if (cc != null)
            {
                cc.Launch(spawnPos, jetVel, ejectDir * ejectSpd, chaffData, qualMult);
            }
        }

        public void ResetChaff()
        {
            ChaffRemaining = MaxChaff;
            cooldownTimer = 0f;
            pendingBurst = 0;
            if (pool != null)
            {
                for (int i = 0; i < pool.Length; i++)
                {
                    if (pool[i] != null) pool[i].gameObject.SetActive(false);
                }
            }
        }

        private static Material CreateTransparentMat(Shader shader, string matName, Color tint)
        {
            Material mat = new Material(shader) { name = matName };
            mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            if (mat.HasProperty("_SoftParticlesEnabled")) mat.SetFloat("_SoftParticlesEnabled", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3000;
            return mat;
        }
    }
}
