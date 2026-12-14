using System;
using JetCombat.Damage;
using JetCombat.Settings;
using JetCombat.VFX;
using UnityEngine;
using UnityEngine.Rendering;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Pooled countermeasure flare dispenser shared by player and AI aircraft.
    /// Releases a V/butterfly fan salvo (8 flares on Medium+, 4 on Low over 0.4s).
    /// </summary>
    public class FlareDispenser : MonoBehaviour
    {
        public static event Action OnFlareSalvoDeployed;

        [SerializeField] private FlareData flareData;
        [SerializeField] private Rigidbody jetRigidbody;
        [SerializeField] private DamageReceiver damageReceiver;
        [SerializeField] private Transform flarePortLeft;
        [SerializeField] private Transform flarePortRight;

        private FlareProjectile[] pool;
        private int poolCursor;
        private float cooldownTimer;
        private int pendingSalvo;
        private float salvoInterval;
        private float salvoStepTimer;
        private bool salvoLowQuality;
        private bool alternateSide;
        private GraphicsSettingsManager cachedGraphics;

        public FlareData Data => flareData;
        public int FlaresRemaining { get; private set; }
        public int MaxFlares => flareData != null ? flareData.maxFlares : 40;

        private void Awake()
        {
            if (jetRigidbody == null) jetRigidbody = GetComponent<Rigidbody>();
            if (damageReceiver == null) damageReceiver = GetComponent<DamageReceiver>();
            cachedGraphics = FindAnyObjectByType<GraphicsSettingsManager>();
            FlaresRemaining = MaxFlares;
            BuildPool();
        }

        private void OnEnable()
        {
            if (damageReceiver != null) damageReceiver.OnPartsReset += ResetFlares;
        }

        private void OnDisable()
        {
            if (damageReceiver != null) damageReceiver.OnPartsReset -= ResetFlares;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (cooldownTimer > 0f) cooldownTimer = Mathf.Max(0f, cooldownTimer - dt);

            if (pendingSalvo > 0)
            {
                if (damageReceiver != null && damageReceiver.IsDestroyed)
                {
                    pendingSalvo = 0;
                    return;
                }

                salvoStepTimer -= dt;
                while (pendingSalvo > 0 && salvoStepTimer <= 0f)
                {
                    ReleaseSingleFlare(salvoLowQuality);
                    pendingSalvo--;
                    salvoStepTimer += salvoInterval;
                }
            }
        }

        private void BuildPool()
        {
            int size = flareData != null ? Mathf.Clamp(flareData.poolSize, 4, 48) : 40;
            pool = new FlareProjectile[size];

            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            Texture2D glowTex = null;
            if (VFXPoolManager.Instance != null && VFXPoolManager.Instance.Settings != null && VFXPoolManager.Instance.Settings.hitSparksPrefab != null)
            {
                var sparkPr = VFXPoolManager.Instance.Settings.hitSparksPrefab.GetComponentInChildren<ParticleSystemRenderer>(true);
                if (sparkPr != null && sparkPr.sharedMaterial != null && sparkPr.sharedMaterial.HasProperty("_BaseMap"))
                {
                    glowTex = sparkPr.sharedMaterial.GetTexture("_BaseMap") as Texture2D;
                }
            }

            Material coreMat = new Material(particleShader) { name = "Runtime_FlareCore_URP" };
            coreMat.SetColor("_BaseColor", new Color(1f, 0.96f, 0.72f, 1f));
            if (coreMat.HasProperty("_Surface")) coreMat.SetFloat("_Surface", 1f);
            if (coreMat.HasProperty("_Blend")) coreMat.SetFloat("_Blend", 2f);
            if (coreMat.HasProperty("_SoftParticlesEnabled")) coreMat.SetFloat("_SoftParticlesEnabled", 0f);
            if (glowTex != null && coreMat.HasProperty("_BaseMap")) coreMat.SetTexture("_BaseMap", glowTex);

            Material haloMat = new Material(particleShader) { name = "Runtime_FlareHalo_URP" };
            haloMat.SetColor("_BaseColor", new Color(1f, 0.78f, 0.32f, 0.55f));
            if (haloMat.HasProperty("_Surface")) haloMat.SetFloat("_Surface", 1f);
            if (haloMat.HasProperty("_Blend")) haloMat.SetFloat("_Blend", 2f);
            if (haloMat.HasProperty("_SoftParticlesEnabled")) haloMat.SetFloat("_SoftParticlesEnabled", 0f);
            if (glowTex != null && haloMat.HasProperty("_BaseMap")) haloMat.SetTexture("_BaseMap", glowTex);

            Material smokeMat = VFXPoolManager.Instance != null ? VFXPoolManager.Instance.GetMissileSmokeMaterial() : null;
            if (smokeMat == null)
            {
                smokeMat = new Material(particleShader) { name = "Runtime_FlareSmoke_URP" };
                smokeMat.SetColor("_BaseColor", new Color(0.95f, 0.95f, 0.95f, 0.55f));
                if (smokeMat.HasProperty("_Surface")) smokeMat.SetFloat("_Surface", 1f);
            }

            AnimationCurve widthCurve = new AnimationCurve(
                new Keyframe(0f, 0.38f),
                new Keyframe(0.35f, 0.75f),
                new Keyframe(1f, 1.15f));
            Gradient smokeGrad = new Gradient();
            smokeGrad.SetKeys(
                new[] { new GradientColorKey(new Color(0.98f, 0.98f, 0.98f), 0f), new GradientColorKey(new Color(0.75f, 0.75f, 0.78f), 1f) },
                new[] { new GradientAlphaKey(0.7f, 0f), new GradientAlphaKey(0.35f, 0.45f), new GradientAlphaKey(0f, 1f) });

            GameObject poolRoot = new GameObject($"{name}_FlarePool");
            for (int i = 0; i < size; i++)
            {
                GameObject go = new GameObject($"Flare_{i}");
                go.transform.SetParent(poolRoot.transform, false);

                GameObject coreGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                coreGo.name = "CoreSprite";
                Destroy(coreGo.GetComponent<Collider>());
                coreGo.transform.SetParent(go.transform, false);
                var coreMr = coreGo.GetComponent<MeshRenderer>();
                coreMr.sharedMaterial = coreMat;
                coreMr.shadowCastingMode = ShadowCastingMode.Off;
                coreMr.receiveShadows = false;

                GameObject haloGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                haloGo.name = "HaloSprite";
                Destroy(haloGo.GetComponent<Collider>());
                haloGo.transform.SetParent(go.transform, false);
                var haloMr = haloGo.GetComponent<MeshRenderer>();
                haloMr.sharedMaterial = haloMat;
                haloMr.shadowCastingMode = ShadowCastingMode.Off;
                haloMr.receiveShadows = false;

                TrailRenderer tr = go.AddComponent<TrailRenderer>();
                tr.time = 5.0f;
                tr.minVertexDistance = 0.8f;
                tr.autodestruct = false;
                tr.emitting = false;
                tr.shadowCastingMode = ShadowCastingMode.Off;
                tr.receiveShadows = false;
                tr.textureMode = LineTextureMode.Tile;
                tr.widthMultiplier = 0.48f;
                tr.widthCurve = widthCurve;
                tr.colorGradient = smokeGrad;
                tr.sharedMaterial = smokeMat;

                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.5f;
                go.AddComponent<HeatSource>();
                FlareProjectile fp = go.AddComponent<FlareProjectile>();
                fp.SetVisualReferences(coreGo.transform, haloGo.transform, tr);
                go.SetActive(false);
                pool[i] = fp;
            }
        }

        public bool TryDeployFlare()
        {
            if (FlaresRemaining <= 0 || cooldownTimer > 0f || pendingSalvo > 0 || pool == null) return false;
            if (damageReceiver != null && damageReceiver.IsDestroyed) return false;

            if (cachedGraphics == null) cachedGraphics = FindAnyObjectByType<GraphicsSettingsManager>();
            bool isLow = cachedGraphics != null && cachedGraphics.EffectsLevel == GraphicsQualityLevel.Low;
            int desiredCount = flareData != null
                ? (isLow ? flareData.lowQualitySalvoCount : flareData.salvoCount)
                : (isLow ? 4 : 8);
            int count = Mathf.Clamp(desiredCount, 1, FlaresRemaining);

            float duration = flareData != null ? flareData.salvoDuration : 0.4f;
            salvoLowQuality = isLow;
            salvoInterval = count > 1 ? duration / (count - 1) : 0f;
            cooldownTimer = flareData != null ? flareData.cooldown : 0.45f;

            // Fire the first flare immediately and queue the rest over salvoDuration
            ReleaseSingleFlare(salvoLowQuality);
            pendingSalvo = count - 1;
            salvoStepTimer = salvoInterval;

            OnFlareSalvoDeployed?.Invoke();
            return true;
        }

        private void ReleaseSingleFlare(bool lowQuality)
        {
            if (FlaresRemaining <= 0 || pool == null) return;
            FlaresRemaining--;
            alternateSide = !alternateSide;

            float sideSign = alternateSide ? 1f : -1f;
            float minAngle = flareData != null ? flareData.spreadAngleMinDeg : 15f;
            float maxAngle = flareData != null ? flareData.spreadAngleMaxDeg : 60f;
            float angleDeg = UnityEngine.Random.Range(minAngle, maxAngle);
            float rad = angleDeg * Mathf.Deg2Rad;

            float backBias = flareData != null ? flareData.backwardBias : 0.35f;
            float downBias = flareData != null ? flareData.downwardBias : 0.65f;
            Vector3 ejectDir = (
                transform.right * (sideSign * Mathf.Sin(rad)) -
                transform.up * (downBias * Mathf.Cos(rad * 0.5f)) -
                transform.forward * backBias
            ).normalized;

            float minSpd = flareData != null ? flareData.ejectSpeedMin : 25f;
            float maxSpd = flareData != null ? flareData.ejectSpeedMax : 40f;
            float ejectSpd = UnityEngine.Random.Range(minSpd, maxSpd);
            Vector3 jetVel = jetRigidbody != null ? jetRigidbody.linearVelocity : Vector3.zero;

            Transform port = alternateSide ? flarePortRight : flarePortLeft;
            Vector3 spawnPos = port != null
                ? port.position
                : transform.position - transform.up * 0.8f - transform.forward * 2.2f + transform.right * (0.6f * sideSign);

            FlareProjectile fp = pool[poolCursor];
            poolCursor = (poolCursor + 1) % pool.Length;
            if (fp != null)
            {
                fp.Launch(spawnPos, jetVel, ejectDir * ejectSpd, flareData, lowQuality);
            }
        }

        public void ResetFlares()
        {
            FlaresRemaining = MaxFlares;
            cooldownTimer = 0f;
            pendingSalvo = 0;
            if (pool != null)
            {
                for (int i = 0; i < pool.Length; i++)
                {
                    if (pool[i] != null) pool[i].gameObject.SetActive(false);
                }
            }
        }
    }
}
