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

            var vfxSettings = VFXPoolManager.Instance != null ? VFXPoolManager.Instance.Settings : null;
            Material coreMat = vfxSettings != null ? vfxSettings.flareCoreMaterial : null;
            Material haloMat = vfxSettings != null ? vfxSettings.flareHaloMaterial : null;
            Material smokeMat = vfxSettings != null ? vfxSettings.flareSmokeTrailMaterial : null;

            if (coreMat == null || haloMat == null || smokeMat == null)
            {
                Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                Texture2D glowTex = CreateRadialGlowTexture(64);

                if (coreMat == null)
                {
                    coreMat = CreateTransparentParticleMat(particleShader, "Runtime_FlareCore_URP", new Color(1f, 0.96f, 0.72f, 1f), glowTex, true);
                }
                if (haloMat == null)
                {
                    haloMat = CreateTransparentParticleMat(particleShader, "Runtime_FlareHalo_URP", new Color(1f, 0.78f, 0.32f, 0.45f), glowTex, true);
                }
                if (smokeMat == null)
                {
                    smokeMat = VFXPoolManager.Instance != null ? VFXPoolManager.Instance.GetMissileSmokeMaterial() : null;
                    if (smokeMat == null)
                    {
                        smokeMat = CreateTransparentParticleMat(particleShader, "Runtime_FlareSmoke_URP", new Color(0.95f, 0.95f, 0.95f, 0.55f), glowTex, false);
                    }
                }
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
                tr.widthMultiplier = flareData != null ? flareData.trailStartWidth : 0.8f;
                tr.widthCurve = flareData != null && flareData.trailWidthCurve != null ? flareData.trailWidthCurve : widthCurve;
                tr.colorGradient = flareData != null && flareData.trailColorOverLife != null ? flareData.trailColorOverLife : smokeGrad;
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

            float duration = flareData != null ? flareData.salvoDuration : 0f;
            salvoLowQuality = isLow;
            cooldownTimer = flareData != null ? flareData.cooldown : 0.45f;

            if (duration <= 0.001f || count <= 1)
            {
                for (int i = 0; i < count; i++)
                {
                    ReleaseSingleFlare(salvoLowQuality);
                }
                pendingSalvo = 0;
                salvoInterval = 0f;
                salvoStepTimer = 0f;
            }
            else
            {
                salvoInterval = duration / (count - 1);
                ReleaseSingleFlare(salvoLowQuality);
                pendingSalvo = count - 1;
                salvoStepTimer = salvoInterval;
            }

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

        private static Material CreateTransparentParticleMat(Shader shader, string matName, Color tint, Texture2D tex, bool additive)
        {
            Material mat = new Material(shader) { name = matName };
            mat.SetColor("_BaseColor", tint);
            if (tex != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            if (mat.HasProperty("_SoftParticlesEnabled")) mat.SetFloat("_SoftParticlesEnabled", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive) mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;
            return mat;
        }

        private static Texture2D CreateRadialGlowTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
