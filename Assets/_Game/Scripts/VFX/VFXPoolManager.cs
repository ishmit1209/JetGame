using JetCombat.Settings;
using UnityEngine;

namespace JetCombat.VFX
{
    /// <summary>
    /// Pre-warmed, zero-allocation VFX pool with Low/Medium/High/Ultra quality scaling,
    /// camera distance culling, and simultaneous explosion caps.
    /// </summary>
    public class VFXPoolManager : MonoBehaviour
    {
        private sealed class PooledEffect
        {
            public GameObject root;
            public ParticleSystem[] systems;
            public Light[] lights;
            public float[] baseLightRanges;
            public float[] baseLightIntensities;
            public float[] baseMaxParticles;
            public float[] baseStartLifetimes;
            public bool[] isSmokeSystem;
            public Vector3 baseScale;
            public float activeTimer;
            public float lightTimer;
            public float maxDuration;
            public bool isExplosion;
            public bool isMuzzleFlash;
        }

        public static VFXPoolManager Instance { get; private set; }

        [SerializeField] private VfxQualitySettingsData settings;
        [SerializeField] private GraphicsSettingsManager graphicsSettings;

        private PooledEffect[][] pools;
        private int[] cursors;
        private VfxQualityTier currentTier;
        private UnityEngine.Camera cachedCamera;
        private Material cachedMissileSmokeMat;

        public VfxQualitySettingsData Settings => settings;

        public Material GetMissileSmokeMaterial()
        {
            if (cachedMissileSmokeMat != null) return cachedMissileSmokeMat;
            if (settings != null && settings.damageSmokePrefab != null)
            {
                var pr = settings.damageSmokePrefab.GetComponentInChildren<ParticleSystemRenderer>(true);
                if (pr != null && pr.sharedMaterial != null)
                {
                    cachedMissileSmokeMat = pr.sharedMaterial;
                    return cachedMissileSmokeMat;
                }
            }
            return null;
        }

        private void Awake()
        {
            Instance = this;
            if (graphicsSettings == null) graphicsSettings = FindAnyObjectByType<GraphicsSettingsManager>();
            GraphicsQualityLevel startLevel = graphicsSettings != null ? graphicsSettings.EffectsLevel : GraphicsQualityLevel.Low;
            currentTier = settings != null ? settings.GetTier(startLevel) : new VfxQualityTier
            {
                particleMultiplier = 0.5f,
                smokeLifetimeMultiplier = 0f,
                lightFlashEnabled = false,
                maxSimultaneousExplosions = 2,
                cullDistanceMeters = 2500f
            };
            BuildPools();
            WarmUpPools();
        }

        private void OnEnable()
        {
            if (graphicsSettings != null) graphicsSettings.OnEffectsQualityChanged += HandleEffectsQualityChanged;
        }

        private void OnDisable()
        {
            if (graphicsSettings != null) graphicsSettings.OnEffectsQualityChanged -= HandleEffectsQualityChanged;
        }

        private void HandleEffectsQualityChanged(GraphicsQualityLevel level)
        {
            if (settings == null) return;
            currentTier = settings.GetTier(level);
            ApplyTierToAllPools();
        }

        private void WarmUpPools()
        {
            if (pools == null) return;
            Vector3 offscreen = new Vector3(0f, -5000f, 0f);
            for (int t = 0; t < pools.Length; t++)
            {
                PooledEffect[] arr = pools[t];
                if (arr == null || arr.Length == 0 || arr[0] == null || arr[0].root == null) continue;
                PooledEffect fx = arr[0];
                fx.root.transform.position = offscreen;
                fx.root.SetActive(true);
                for (int p = 0; p < fx.systems.Length; p++)
                {
                    fx.systems[p].Simulate(0.02f, true, true);
                    fx.systems[p].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                fx.root.SetActive(false);
            }
        }

        private void BuildPools()
        {
            if (settings == null) return;
            int typeCount = 6;
            pools = new PooledEffect[typeCount][];
            cursors = new int[typeCount];

            pools[(int)VfxType.MissileExplosion] = CreatePool(settings.missileExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.BombExplosion] = CreatePool(settings.bombExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.VehicleExplosion] = CreatePool(settings.vehicleExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.HitSparks] = CreatePool(settings.hitSparksPrefab, settings.impactPoolSize, false);
            pools[(int)VfxType.HitDust] = CreatePool(settings.hitDustPrefab, settings.impactPoolSize, false);
            pools[(int)VfxType.MuzzleFlash] = CreatePool(settings.muzzleFlashPrefab, settings.muzzlePoolSize, false, true);

            ApplyTierToAllPools();
        }

        private PooledEffect[] CreatePool(GameObject prefab, int count, bool isExplosion, bool isMuzzleFlash = false)
        {
            if (prefab == null || count <= 0) return System.Array.Empty<PooledEffect>();
            var arr = new PooledEffect[count];
            for (int i = 0; i < count; i++)
            {
                GameObject go = Instantiate(prefab, transform);
                go.name = $"{prefab.name}_{i}";
                var pss = go.GetComponentsInChildren<ParticleSystem>(true);
                var lights = go.GetComponentsInChildren<Light>(true);
                float[] baseRanges = new float[lights.Length];
                float[] baseIntensities = new float[lights.Length];
                for (int l = 0; l < lights.Length; l++)
                {
                    if (lights[l] != null)
                    {
                        baseRanges[l] = lights[l].range;
                        baseIntensities[l] = lights[l].intensity;
                        lights[l].enabled = false;
                    }
                }
                float[] baseMax = new float[pss.Length];
                float[] baseLife = new float[pss.Length];
                bool[] isSmoke = new bool[pss.Length];
                float maxDur = isExplosion ? 4.5f : (isMuzzleFlash ? 0.35f : 1.5f);
                for (int p = 0; p < pss.Length; p++)
                {
                    var main = pss[p].main;
                    main.playOnAwake = false;
                    baseMax[p] = main.maxParticles;
                    baseLife[p] = main.startLifetime.constantMax;
                    isSmoke[p] = pss[p].name.IndexOf("smoke", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isMuzzleFlash)
                    {
                        float sysDur = main.duration + main.startLifetime.constantMax;
                        if (sysDur > maxDur) maxDur = sysDur;
                    }
                }
                go.SetActive(false);
                arr[i] = new PooledEffect
                {
                    root = go,
                    systems = pss,
                    lights = lights,
                    baseLightRanges = baseRanges,
                    baseLightIntensities = baseIntensities,
                    baseMaxParticles = baseMax,
                    baseStartLifetimes = baseLife,
                    isSmokeSystem = isSmoke,
                    baseScale = go.transform.localScale,
                    maxDuration = maxDur,
                    isExplosion = isExplosion,
                    isMuzzleFlash = isMuzzleFlash
                };
            }
            return arr;
        }

        private void ApplyTierToAllPools()
        {
            if (pools == null) return;
            for (int t = 0; t < pools.Length; t++)
            {
                PooledEffect[] arr = pools[t];
                if (arr == null) continue;
                for (int i = 0; i < arr.Length; i++)
                {
                    ApplyTier(arr[i]);
                }
            }
        }

        private void ApplyTier(PooledEffect fx)
        {
            if (fx == null) return;
            for (int p = 0; p < fx.systems.Length; p++)
            {
                var main = fx.systems[p].main;
                main.maxParticles = Mathf.Max(2, Mathf.RoundToInt(fx.baseMaxParticles[p] * currentTier.particleMultiplier));
                if (fx.isSmokeSystem[p])
                {
                    float lifeMult = currentTier.smokeLifetimeMultiplier;
                    main.startLifetime = lifeMult <= 0.01f ? 0.05f : fx.baseStartLifetimes[p] * lifeMult;
                }
            }
            for (int l = 0; l < fx.lights.Length; l++)
            {
                if (fx.lights[l] != null && !currentTier.lightFlashEnabled) fx.lights[l].enabled = false;
            }
        }

        private void Update()
        {
            if (pools == null) return;
            float dt = Time.deltaTime;
            for (int t = 0; t < pools.Length; t++)
            {
                PooledEffect[] arr = pools[t];
                if (arr == null) continue;
                for (int i = 0; i < arr.Length; i++)
                {
                    PooledEffect fx = arr[i];
                    if (fx == null || !fx.root.activeSelf) continue;

                    if (fx.lightTimer > 0f)
                    {
                        fx.lightTimer -= dt;
                        if (fx.lightTimer <= 0f)
                        {
                            for (int l = 0; l < fx.lights.Length; l++)
                            {
                                if (fx.lights[l] != null) fx.lights[l].enabled = false;
                            }
                        }
                    }

                    fx.activeTimer -= dt;
                    bool done = fx.activeTimer <= 0f;
                    if (!done && fx.isMuzzleFlash)
                    {
                        bool anyAlive = false;
                        for (int p = 0; p < fx.systems.Length; p++)
                        {
                            if (fx.systems[p].IsAlive(true)) { anyAlive = true; break; }
                        }
                        if (!anyAlive) done = true;
                    }

                    if (done)
                    {
                        for (int l = 0; l < fx.lights.Length; l++)
                        {
                            if (fx.lights[l] != null) fx.lights[l].enabled = false;
                        }
                        fx.root.SetActive(false);
                    }
                }
            }
        }

        public static void PlayOneShot(VfxType type, Vector3 position, Quaternion rotation, float scale = 1f)
        {
            if (Instance != null) Instance.SpawnInternal(type, position, rotation, scale);
        }

        private void SpawnInternal(VfxType type, Vector3 position, Quaternion rotation, float scale)
        {
            int idx = (int)type;
            if (pools == null || idx < 0 || idx >= pools.Length) return;
            PooledEffect[] arr = pools[idx];
            if (arr == null || arr.Length == 0) return;

            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled) cachedCamera = UnityEngine.Camera.main;
            if (cachedCamera != null)
            {
                float maxDist = currentTier.cullDistanceMeters;
                if ((position - cachedCamera.transform.position).sqrMagnitude > maxDist * maxDist) return;
            }

            if (arr[0].isExplosion && CountActiveExplosions() >= currentTier.maxSimultaneousExplosions)
            {
                if (type != VfxType.HitSparks) SpawnInternal(VfxType.HitSparks, position, rotation, 1.5f);
                return;
            }

            PooledEffect fx = arr[cursors[idx]];
            cursors[idx] = (cursors[idx] + 1) % arr.Length;
            if (fx == null || fx.root == null) return;

            fx.root.transform.SetPositionAndRotation(position, rotation);
            float clampedScale = Mathf.Max(0.1f, scale);
            fx.root.transform.localScale = fx.baseScale * clampedScale;
            fx.root.SetActive(true);
            fx.activeTimer = fx.maxDuration > 0f ? fx.maxDuration : (fx.isExplosion ? 4.5f : 1.5f);

            bool enableLight = currentTier.lightFlashEnabled && fx.lights != null && fx.lights.Length > 0;
            fx.lightTimer = enableLight ? (fx.isMuzzleFlash ? 0.001f : 0.14f) : 0f;
            for (int l = 0; l < fx.lights.Length; l++)
            {
                Light lt = fx.lights[l];
                if (lt == null) continue;
                lt.enabled = enableLight;
                if (enableLight)
                {
                    lt.range = fx.baseLightRanges[l] * (fx.isExplosion ? Mathf.Max(1f, clampedScale * 1.4f) : clampedScale);
                    lt.intensity = fx.baseLightIntensities[l] * (fx.isExplosion ? Mathf.Clamp(clampedScale * 0.12f, 1f, 8f) : 1f);
                }
            }

            for (int p = 0; p < fx.systems.Length; p++)
            {
                fx.systems[p].Clear(true);
                fx.systems[p].Play(true);
            }
        }

        private int CountActiveExplosions()
        {
            int count = 0;
            for (int t = 0; t <= (int)VfxType.VehicleExplosion; t++)
            {
                PooledEffect[] arr = pools[t];
                if (arr == null) continue;
                for (int i = 0; i < arr.Length; i++)
                {
                    if (arr[i] != null && arr[i].root.activeSelf) count++;
                }
            }
            return count;
        }
    }
}
