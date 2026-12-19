using JetCombat.Settings;
using UnityEngine;
using UnityEngine.InputSystem;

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
            public bool[] isDebrisSystem;
            public bool[] isGroundOnlySystem;
            public bool[] isHeatHazeSystem;
            public Vector3 baseScale;
            public float activeTimer;
            public float lightTimer;
            public float maxDuration;
            public bool isExplosion;
            public bool isMuzzleFlash;
        }

        private sealed class ScorchDecal
        {
            public GameObject root;
            public MeshRenderer renderer;
            public MaterialPropertyBlock mpb;
            public float timer;
            public float maxDuration;
        }

        private sealed class PersistentFireSlot
        {
            public GameObject root;
            public Transform target;
            public ParticleSystem[] flameSystems;
            public ParticleSystem[] smokeSystems;
            public Light pointLight;
            public float baseLightIntensity;
            public Vector3 baseScale;
            public float age;
            public float fireTimer;
            public float smokeTimer;
            public float lightTimer;
            public bool flamesStopped;
        }

        private struct PendingBoom
        {
            public bool active;
            public float delay;
            public Vector3 position;
            public float volume;
            public AudioClip clip;
        }

        private struct PendingSecondary
        {
            public bool active;
            public float delay;
            public Vector3 position;
            public Vector3 normal;
            public float scale;
        }

        private sealed class DebugWireSphere
        {
            public GameObject root;
            public float timer;
        }

        public static VFXPoolManager Instance { get; private set; }
        public static bool DebugShowDamageSpheres { get; private set; }
        public static bool DebugLogImpacts { get; private set; }

        [SerializeField] private VfxQualitySettingsData settings;
        [SerializeField] private GraphicsSettingsManager graphicsSettings;

        private PooledEffect[][] pools;
        private int[] cursors;
        private ScorchDecal[] scorchPool;
        private int scorchCursor;
        private ScorchDecal[] bulletDecalPool;
        private int bulletDecalCursor;
        private PersistentFireSlot[] persistentFirePool;
        private DebugWireSphere[] debugSpherePool;
        private int debugSphereCursor;
        private readonly PendingBoom[] pendingBooms = new PendingBoom[8];
        private int pendingBoomCursor;
        private readonly PendingSecondary[] pendingSecondaries = new PendingSecondary[8];
        private int pendingSecondaryCursor;
        private VfxQualityTier currentTier;
        private UnityEngine.Camera cachedCamera;
        private Material cachedMissileSmokeMat;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public VfxQualitySettingsData Settings => settings;
        public bool IsLowQuality => currentTier.particleMultiplier <= 0.6f;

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

            if (persistentFirePool != null && persistentFirePool.Length > 0 && persistentFirePool[0] != null && persistentFirePool[0].root != null)
            {
                var pf = persistentFirePool[0];
                pf.root.transform.position = offscreen;
                pf.root.SetActive(true);
                for (int i = 0; i < pf.flameSystems.Length; i++)
                {
                    pf.flameSystems[i].Simulate(0.02f, true, true);
                    pf.flameSystems[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                for (int i = 0; i < pf.smokeSystems.Length; i++)
                {
                    pf.smokeSystems[i].Simulate(0.02f, true, true);
                    pf.smokeSystems[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                pf.root.SetActive(false);
            }
        }

        private void BuildPools()
        {
            if (settings == null) return;
            int typeCount = 11;
            pools = new PooledEffect[typeCount][];
            cursors = new int[typeCount];

            pools[(int)VfxType.MissileExplosion] = CreatePool(settings.missileExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.BombExplosion] = CreatePool(settings.bombExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.VehicleExplosion] = CreatePool(settings.vehicleExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.HitSparks] = CreatePool(settings.hitSparksPrefab, settings.impactPoolSize, false);
            pools[(int)VfxType.HitDust] = CreatePool(settings.hitDustPrefab, settings.impactPoolSize, false);
            pools[(int)VfxType.MuzzleFlash] = CreatePool(settings.muzzleFlashPrefab, settings.muzzlePoolSize, false, true);
            pools[(int)VfxType.GunSmoke] = CreatePool(settings.gunSmokePrefab, settings.gunSmokePoolSize, false);
            pools[(int)VfxType.FuelTankExplosion] = CreatePool(settings.fuelTankExplosionPrefab != null ? settings.fuelTankExplosionPrefab : settings.vehicleExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.SmallExplosion] = CreatePool(settings.smallExplosionPrefab != null ? settings.smallExplosionPrefab : settings.vehicleExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.AirExplosion] = CreatePool(settings.airExplosionPrefab != null ? settings.airExplosionPrefab : settings.missileExplosionPrefab, settings.explosionPoolSize, true);
            pools[(int)VfxType.MissileLaunchPuff] = CreatePool(settings.missileLaunchPuffPrefab, settings.impactPoolSize, false);

            BuildScorchPool();
            BuildBulletDecalPool();
            BuildPersistentFirePool();
            BuildDebugSpherePool();
            ApplyTierToAllPools();
        }

        private void BuildDebugSpherePool()
        {
            const int count = 8;
            const int segments = 32;
            debugSpherePool = new DebugWireSphere[count];
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            Material wireMat = new Material(unlit) { name = "Runtime_DebugWireSphere_URP" };
            wireMat.SetColor(BaseColorId, new Color(1f, 0.25f, 0.1f, 1f));

            for (int i = 0; i < count; i++)
            {
                var root = new GameObject($"DebugDamageSphere_{i}");
                root.transform.SetParent(transform, false);
                CreateCircleLine(root.transform, "CircleXY", segments, wireMat, 0);
                CreateCircleLine(root.transform, "CircleXZ", segments, wireMat, 1);
                CreateCircleLine(root.transform, "CircleYZ", segments, wireMat, 2);
                root.SetActive(false);
                debugSpherePool[i] = new DebugWireSphere { root = root, timer = 0f };
            }
        }

        private static void CreateCircleLine(Transform parent, string goName, int segments, Material mat, int plane)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.positionCount = segments;
            lr.startWidth = 0.03f;
            lr.endWidth = 0.03f;
            lr.sharedMaterial = mat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            for (int s = 0; s < segments; s++)
            {
                float a = (s / (float)segments) * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float sn = Mathf.Sin(a);
                Vector3 pt = plane == 0 ? new Vector3(c, sn, 0f) : (plane == 1 ? new Vector3(c, 0f, sn) : new Vector3(0f, c, sn));
                lr.SetPosition(s, pt);
            }
        }

        private void BuildPersistentFirePool()
        {
            int count = settings != null ? Mathf.Clamp(settings.maxPersistentFires, 1, 8) : 4;
            persistentFirePool = new PersistentFireSlot[count];
            GameObject prefab = settings != null ? settings.persistentFirePrefab : null;
            if (prefab == null) prefab = settings != null ? settings.fireBlackSmokePrefab : null;
            if (prefab == null) return;

            for (int i = 0; i < count; i++)
            {
                GameObject go = Instantiate(prefab, transform);
                go.name = $"PersistentFire_{i}";
                var allPs = go.GetComponentsInChildren<ParticleSystem>(true);
                var flameList = new System.Collections.Generic.List<ParticleSystem>(4);
                var smokeList = new System.Collections.Generic.List<ParticleSystem>(4);
                for (int p = 0; p < allPs.Length; p++)
                {
                    var main = allPs[p].main;
                    main.playOnAwake = false;
                    if (allPs[p].name.IndexOf("smoke", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        smokeList.Add(allPs[p]);
                    else
                        flameList.Add(allPs[p]);
                }
                var lt = go.GetComponentInChildren<Light>(true);
                float baseInt = lt != null ? lt.intensity : 4f;
                if (lt != null) lt.enabled = false;
                go.SetActive(false);
                persistentFirePool[i] = new PersistentFireSlot
                {
                    root = go,
                    flameSystems = flameList.ToArray(),
                    smokeSystems = smokeList.ToArray(),
                    pointLight = lt,
                    baseLightIntensity = baseInt,
                    baseScale = go.transform.localScale
                };
            }
        }

        private void BuildBulletDecalPool()
        {
            const int count = 100;
            bulletDecalPool = new ScorchDecal[count];
            Material mat = settings != null ? settings.scorchDecalMaterial : null;
            if (mat == null) return;

            for (int i = 0; i < count; i++)
            {
                GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = $"BulletDecal_{i}";
                Destroy(quad.GetComponent<Collider>());
                quad.transform.SetParent(transform, false);
                var mr = quad.GetComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                quad.SetActive(false);
                bulletDecalPool[i] = new ScorchDecal
                {
                    root = quad,
                    renderer = mr,
                    mpb = new MaterialPropertyBlock(),
                    maxDuration = 8f
                };
            }
        }

        private void BuildScorchPool()
        {
            const int count = 12;
            scorchPool = new ScorchDecal[count];
            Material mat = settings != null ? settings.scorchDecalMaterial : null;
            if (mat == null) return;

            for (int i = 0; i < count; i++)
            {
                GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = $"ScorchDecal_{i}";
                Destroy(quad.GetComponent<Collider>());
                quad.transform.SetParent(transform, false);
                var mr = quad.GetComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                quad.SetActive(false);
                scorchPool[i] = new ScorchDecal
                {
                    root = quad,
                    renderer = mr,
                    mpb = new MaterialPropertyBlock(),
                    maxDuration = 12f
                };
            }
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
                bool[] isDebris = new bool[pss.Length];
                bool[] isGroundOnly = new bool[pss.Length];
                bool[] isHeatHaze = new bool[pss.Length];
                float maxDur = isExplosion ? 62f : (isMuzzleFlash ? 0.35f : 4.5f);
                for (int p = 0; p < pss.Length; p++)
                {
                    var main = pss[p].main;
                    main.playOnAwake = false;
                    baseMax[p] = main.maxParticles;
                    baseLife[p] = main.startLifetime.constantMax;
                    string pName = pss[p].name;
                    isSmoke[p] = pName.IndexOf("smoke", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 pName.IndexOf("mushroom", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    isDebris[p] = pName.IndexOf("debris", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    isGroundOnly[p] = pName.IndexOf("ground", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    isHeatHaze[p] = pName.IndexOf("heathaze", System.StringComparison.OrdinalIgnoreCase) >= 0;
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
                    isDebrisSystem = isDebris,
                    isGroundOnlySystem = isGroundOnly,
                    isHeatHazeSystem = isHeatHaze,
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
            if (Keyboard.current != null && Keyboard.current.f11Key.wasPressedThisFrame)
            {
                DebugShowDamageSpheres = !DebugShowDamageSpheres;
                Debug.Log($"[VFXDebug] F11 damage spheres = {DebugShowDamageSpheres}");
            }
            if (!JetCombat.Camera.PhotoModeController.IsPhotoModeActive && Keyboard.current != null && Keyboard.current.f12Key.wasPressedThisFrame)
            {
                DebugLogImpacts = !DebugLogImpacts;
                Debug.Log($"[VFXDebug] F12 impact logging = {DebugLogImpacts}");
            }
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

            if (scorchPool != null)
            {
                StepDecalPool(scorchPool, dt);
            }
            if (bulletDecalPool != null)
            {
                StepDecalPool(bulletDecalPool, dt);
            }

            if (persistentFirePool != null)
            {
                for (int i = 0; i < persistentFirePool.Length; i++)
                {
                    PersistentFireSlot slot = persistentFirePool[i];
                    if (slot == null || !slot.root.activeSelf) continue;

                    if (slot.target == null || !slot.target.gameObject.activeInHierarchy)
                    {
                        DeactivatePersistentFire(slot);
                        continue;
                    }

                    slot.age += dt;
                    if (slot.pointLight != null && slot.pointLight.enabled)
                    {
                        slot.lightTimer -= dt;
                        if (slot.lightTimer <= 0f)
                        {
                            slot.pointLight.enabled = false;
                        }
                        else
                        {
                            slot.pointLight.intensity = slot.baseLightIntensity * (0.75f + 0.35f * Mathf.Sin(slot.age * 24f + i * 2.1f));
                        }
                    }

                    if (!slot.flamesStopped)
                    {
                        slot.fireTimer -= dt;
                        if (slot.fireTimer <= 0f)
                        {
                            slot.flamesStopped = true;
                            for (int p = 0; p < slot.flameSystems.Length; p++)
                            {
                                slot.flameSystems[p].Stop(true, ParticleSystemStopBehavior.StopEmitting);
                            }
                            if (slot.pointLight != null) slot.pointLight.enabled = false;
                        }
                    }
                    else
                    {
                        slot.smokeTimer -= dt;
                        if (slot.smokeTimer <= 0f)
                        {
                            DeactivatePersistentFire(slot);
                        }
                    }
                }
            }

            for (int i = 0; i < pendingBooms.Length; i++)
            {
                if (!pendingBooms[i].active) continue;
                pendingBooms[i].delay -= dt;
                if (pendingBooms[i].delay <= 0f)
                {
                    pendingBooms[i].active = false;
                    if (pendingBooms[i].clip != null)
                    {
                        AudioSource.PlayClipAtPoint(pendingBooms[i].clip, pendingBooms[i].position, pendingBooms[i].volume);
                    }
                }
            }

            for (int i = 0; i < pendingSecondaries.Length; i++)
            {
                if (!pendingSecondaries[i].active) continue;
                pendingSecondaries[i].delay -= dt;
                if (pendingSecondaries[i].delay <= 0f)
                {
                    pendingSecondaries[i].active = false;
                    SpawnInternal(VfxType.VehicleExplosion, pendingSecondaries[i].position, Quaternion.identity,
                        pendingSecondaries[i].scale, true, pendingSecondaries[i].normal);
                }
            }

            if (debugSpherePool != null)
            {
                for (int i = 0; i < debugSpherePool.Length; i++)
                {
                    DebugWireSphere ds = debugSpherePool[i];
                    if (ds == null || !ds.root.activeSelf) continue;
                    ds.timer -= dt;
                    if (ds.timer <= 0f) ds.root.SetActive(false);
                }
            }
        }

        public static void PlayExplosionForRadius(
            VfxType type,
            Vector3 position,
            Quaternion rotation,
            float blastRadius,
            bool isGroundHit = false,
            Vector3 groundNormal = default,
            float optionalMultiplier = 1f)
        {
            if (Instance == null) return;
            float refRad = Instance.settings != null ? Mathf.Max(0.1f, Instance.settings.explosionPrefabReferenceRadius) : 1f;
            float globalMult = Instance.settings != null ? Mathf.Max(0.1f, Instance.settings.optionalVisualMultiplier) : 1f;
            float scale = Mathf.Max(1f, (blastRadius / refRad) * globalMult * Mathf.Max(0.1f, optionalMultiplier));
            Instance.SpawnInternal(type, position, rotation, scale, isGroundHit, groundNormal);
            if (DebugShowDamageSpheres)
            {
                Instance.SpawnDebugSphere(position, blastRadius);
            }
        }

        private void SpawnDebugSphere(Vector3 position, float blastRadius)
        {
            if (debugSpherePool == null || debugSpherePool.Length == 0) return;
            DebugWireSphere ds = debugSpherePool[debugSphereCursor];
            debugSphereCursor = (debugSphereCursor + 1) % debugSpherePool.Length;
            if (ds == null || ds.root == null) return;
            ds.root.transform.SetPositionAndRotation(position, Quaternion.identity);
            ds.root.transform.localScale = Vector3.one * Mathf.Max(1f, blastRadius);
            ds.timer = 4.0f;
            ds.root.SetActive(true);
        }

        public static void AttachPersistentFire(Transform target, Vector3 localOffset, float scale = 1f, float fireDuration = 50f, float smokeDuration = 30f)
        {
            if (Instance != null && target != null)
            {
                Instance.AttachPersistentFireInternal(target, localOffset, scale, fireDuration, smokeDuration);
            }
        }

        public static void ReleasePersistentFiresOn(Transform target)
        {
            if (Instance == null || Instance.persistentFirePool == null || target == null) return;
            for (int i = 0; i < Instance.persistentFirePool.Length; i++)
            {
                var slot = Instance.persistentFirePool[i];
                if (slot != null && slot.root.activeSelf && slot.target == target)
                {
                    Instance.DeactivatePersistentFire(slot);
                }
            }
        }

        private void AttachPersistentFireInternal(Transform target, Vector3 localOffset, float scale, float fireDuration, float smokeDuration)
        {
            if (persistentFirePool == null || persistentFirePool.Length == 0) return;

            PersistentFireSlot chosen = null;
            float maxAge = -1f;
            for (int i = 0; i < persistentFirePool.Length; i++)
            {
                PersistentFireSlot s = persistentFirePool[i];
                if (s == null) continue;
                if (!s.root.activeSelf) { chosen = s; break; }
                if (s.age > maxAge) { maxAge = s.age; chosen = s; }
            }
            if (chosen == null) return;
            if (chosen.root.activeSelf) DeactivatePersistentFire(chosen);

            float tierDurMult = IsLowQuality ? 0.5f : (currentTier.particleMultiplier > 1.2f ? 1.2f : 1.0f);
            chosen.target = target;
            chosen.age = 0f;
            chosen.fireTimer = fireDuration * tierDurMult;
            chosen.smokeTimer = smokeDuration * Mathf.Max(0.25f, currentTier.smokeLifetimeMultiplier);
            chosen.flamesStopped = false;
            chosen.lightTimer = currentTier.lightFlashEnabled ? 8f : 0f;

            chosen.root.transform.SetParent(target, false);
            chosen.root.transform.localPosition = localOffset;
            chosen.root.transform.localRotation = Quaternion.identity;
            chosen.root.transform.localScale = chosen.baseScale * Mathf.Max(0.25f, scale);
            chosen.root.SetActive(true);

            if (chosen.pointLight != null)
            {
                chosen.pointLight.enabled = currentTier.lightFlashEnabled;
            }
            for (int p = 0; p < chosen.flameSystems.Length; p++)
            {
                chosen.flameSystems[p].Clear(true);
                chosen.flameSystems[p].Play(true);
            }
            for (int p = 0; p < chosen.smokeSystems.Length; p++)
            {
                chosen.smokeSystems[p].Clear(true);
                chosen.smokeSystems[p].Play(true);
            }
        }

        private void DeactivatePersistentFire(PersistentFireSlot slot)
        {
            if (slot == null || slot.root == null) return;
            for (int p = 0; p < slot.flameSystems.Length; p++) slot.flameSystems[p].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            for (int p = 0; p < slot.smokeSystems.Length; p++) slot.smokeSystems[p].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (slot.pointLight != null) slot.pointLight.enabled = false;
            slot.target = null;
            slot.root.transform.SetParent(transform, false);
            slot.root.SetActive(false);
        }

        private static void StepDecalPool(ScorchDecal[] pool, float dt)
        {
            for (int i = 0; i < pool.Length; i++)
            {
                ScorchDecal sd = pool[i];
                if (sd == null || !sd.root.activeSelf) continue;
                sd.timer -= dt;
                if (sd.timer <= 0f)
                {
                    sd.root.SetActive(false);
                }
                else if (sd.timer < 2.5f && sd.renderer != null && sd.mpb != null)
                {
                    sd.mpb.SetColor(BaseColorId, new Color(0.12f, 0.10f, 0.08f, (sd.timer / 2.5f) * 0.85f));
                    sd.renderer.SetPropertyBlock(sd.mpb);
                }
            }
        }

        public static void PlayBulletImpact(Vector3 point, Vector3 normal, bool isHardSurface)
        {
            if (Instance == null) return;
            Vector3 n = normal.sqrMagnitude > 0.001f ? normal.normalized : Vector3.up;
            Quaternion rot = Quaternion.LookRotation(n);
            Instance.SpawnInternal(isHardSurface ? VfxType.HitSparks : VfxType.HitDust, point, rot, isHardSurface ? 1.15f : 1.45f, true, n);
            Instance.SpawnInternal(VfxType.MuzzleFlash, point + n * 0.05f, rot, 0.35f, false, n);
            Instance.SpawnBulletDecal(point, n, 0.45f, 8f);
        }

        private void SpawnBulletDecal(Vector3 pos, Vector3 normal, float diameter, float duration)
        {
            if (bulletDecalPool == null || bulletDecalPool.Length == 0) return;
            ScorchDecal sd = bulletDecalPool[bulletDecalCursor];
            bulletDecalCursor = (bulletDecalCursor + 1) % bulletDecalPool.Length;
            if (sd == null || sd.root == null) return;

            Quaternion align = Quaternion.LookRotation(-normal, Vector3.forward) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            sd.root.transform.SetPositionAndRotation(pos + normal * 0.03f, align);
            sd.root.transform.localScale = Vector3.one * Mathf.Clamp(diameter, 0.25f, 2f);
            sd.timer = duration;
            sd.maxDuration = duration;
            if (sd.renderer != null && sd.mpb != null)
            {
                sd.mpb.SetColor(BaseColorId, new Color(0.08f, 0.07f, 0.06f, 0.85f));
                sd.renderer.SetPropertyBlock(sd.mpb);
            }
            sd.root.SetActive(true);
        }

        public static void PlayMissileLaunchPuff(Vector3 position, Quaternion rotation, bool nearGround)
        {
            if (Instance == null) return;
            Instance.SpawnInternal(VfxType.MissileLaunchPuff, position, rotation, 1f, nearGround, Vector3.up);
        }

        public static void PlayOneShot(VfxType type, Vector3 position, Quaternion rotation, float scale = 1f, bool isGroundHit = false, Vector3 groundNormal = default)
        {
            if (Instance != null) Instance.SpawnInternal(type, position, rotation, scale, isGroundHit, groundNormal);
        }

        private void SpawnInternal(VfxType type, Vector3 position, Quaternion rotation, float scale, bool isGroundHit, Vector3 groundNormal)
        {
            int idx = (int)type;
            if (pools == null || idx < 0 || idx >= pools.Length) return;
            PooledEffect[] arr = pools[idx];
            if (arr == null || arr.Length == 0) return;

            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled) cachedCamera = UnityEngine.Camera.main;
            float distToCam = 0f;
            if (cachedCamera != null)
            {
                float maxDist = currentTier.cullDistanceMeters;
                distToCam = Vector3.Distance(position, cachedCamera.transform.position);
                if (distToCam > maxDist) return;
            }

            if (arr[0].isExplosion && CountActiveExplosions() >= currentTier.maxSimultaneousExplosions)
            {
                RecycleOldestActiveExplosion();
            }

            PooledEffect fx = arr[cursors[idx]];
            cursors[idx] = (cursors[idx] + 1) % arr.Length;
            if (fx == null || fx.root == null) return;

            Quaternion finalRot = rotation;
            if (fx.isExplosion)
            {
                Vector3 upNorm = groundNormal.sqrMagnitude > 0.01f ? groundNormal.normalized : Vector3.up;
                finalRot = Quaternion.FromToRotation(Vector3.up, upNorm) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            }
            float varScale = fx.isExplosion ? Random.Range(0.90f, 1.12f) : 1f;
            float libVisualScale = GetLibraryVisualScale(type);
            float clampedScale = Mathf.Max(0.1f, scale * libVisualScale * varScale);

            fx.root.transform.SetPositionAndRotation(position, finalRot);
            fx.root.transform.localScale = fx.baseScale * clampedScale;
            fx.root.SetActive(true);
            fx.activeTimer = fx.maxDuration > 0f ? fx.maxDuration : (type == VfxType.BombExplosion ? 58f : (fx.isExplosion ? 45f : 1.5f));

            if (fx.isExplosion && settings != null && distToCam < currentTier.cullDistanceMeters)
            {
                AudioClip boomClip = type == VfxType.BombExplosion && settings.bombBoomClip != null
                    ? settings.bombBoomClip
                    : settings.explosionBoomClip;
                if (boomClip != null)
                {
                    float delay = distToCam / Mathf.Max(50f, settings.speedOfSound);
                    pendingBooms[pendingBoomCursor] = new PendingBoom
                    {
                        active = true,
                        delay = delay,
                        position = position,
                        volume = Mathf.Clamp01(1f - distToCam / 3000f),
                        clip = boomClip
                    };
                    pendingBoomCursor = (pendingBoomCursor + 1) % pendingBooms.Length;
                }
            }

            bool enableLight = (currentTier.lightFlashEnabled || fx.isMuzzleFlash) && fx.lights != null && fx.lights.Length > 0;
            float distLightScale = cachedCamera != null ? Mathf.Clamp01(1f - distToCam / 2500f) : 1f;
            fx.lightTimer = enableLight ? (fx.isMuzzleFlash ? 0.05f : 0.14f) : 0f;
            for (int l = 0; l < fx.lights.Length; l++)
            {
                Light lt = fx.lights[l];
                if (lt == null) continue;
                lt.enabled = enableLight && distLightScale > 0.05f;
                if (lt.enabled)
                {
                    lt.range = fx.baseLightRanges[l] * (fx.isExplosion ? Mathf.Max(1f, clampedScale * 1.4f) : clampedScale);
                    lt.intensity = fx.baseLightIntensities[l] * (fx.isExplosion ? Mathf.Clamp(clampedScale * 0.12f, 1f, 8f) : 1f) * distLightScale;
                }
            }

            bool allowDebris = currentTier.particleMultiplier > 0.6f;
            bool allowHeatHaze = currentTier.particleMultiplier > 0.6f;
            for (int p = 0; p < fx.systems.Length; p++)
            {
                ParticleSystem ps = fx.systems[p];
                if (fx.isGroundOnlySystem != null && p < fx.isGroundOnlySystem.Length && fx.isGroundOnlySystem[p] && !isGroundHit)
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    continue;
                }
                if (fx.isHeatHazeSystem != null && p < fx.isHeatHazeSystem.Length && fx.isHeatHazeSystem[p] && !allowHeatHaze)
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    continue;
                }
                if (fx.isExplosion)
                {
                    if (fx.isDebrisSystem[p] && !allowDebris)
                    {
                        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        continue;
                    }
                    if (fx.isSmokeSystem[p] && currentTier.smokeLifetimeMultiplier > 0.01f)
                    {
                        var m = ps.main;
                        float airBurstFactor = isGroundHit ? 1.0f : 0.6f;
                        m.startLifetime = fx.baseStartLifetimes[p] * currentTier.smokeLifetimeMultiplier * airBurstFactor;
                        if (settings != null && settings.windDirection.sqrMagnitude > 0.001f)
                        {
                            var vol = ps.velocityOverLifetime;
                            vol.enabled = true;
                            vol.space = ParticleSystemSimulationSpace.World;
                            vol.x = settings.windDirection.x * 2.5f;
                            vol.y = settings.windDirection.y;
                            vol.z = settings.windDirection.z * 2.5f;
                        }
                    }
                }
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.Clear(true);
                ps.Play(true);
            }

            if (DebugLogImpacts && fx.isExplosion)
            {
                float tY = Terrain.activeTerrain != null ? Terrain.activeTerrain.SampleHeight(position) + Terrain.activeTerrain.transform.position.y : 0f;
                Debug.Log($"[VFXImpact] type={type}, pos={position:F1}, terrainY={tY:F1}, scale={clampedScale:F1}, ground={isGroundHit}, prefab={fx.root.name}");
            }

            if (type == VfxType.FuelTankExplosion)
            {
                pendingSecondaries[pendingSecondaryCursor] = new PendingSecondary
                {
                    active = true,
                    delay = 0.65f,
                    position = position + new Vector3(Random.Range(-3f, 3f), 1.5f, Random.Range(-3f, 3f)),
                    normal = groundNormal,
                    scale = clampedScale * 0.85f
                };
                pendingSecondaryCursor = (pendingSecondaryCursor + 1) % pendingSecondaries.Length;
            }

            if (fx.isExplosion && isGroundHit && scorchPool != null)
            {
                bool isBomb = type == VfxType.BombExplosion;
                bool isFuel = type == VfxType.FuelTankExplosion;
                SpawnScorchDecal(position, groundNormal, clampedScale * (isBomb ? 1.25f : 0.9f), isBomb ? 25f : 15f);
                if ((isBomb || isFuel || type == VfxType.VehicleExplosion) && !IsLowQuality)
                {
                    Vector3 offset = new Vector3(Random.Range(-2f, 2f), 0.15f, Random.Range(-2f, 2f));
                    AttachPersistentFireInternal(transform, transform.InverseTransformPoint(position + offset), isBomb ? 1.6f : 1.15f, Random.Range(20f, 30f), 15f);
                }
            }
        }

        private float GetLibraryVisualScale(VfxType type)
        {
            if (settings == null || settings.effectsLibrary == null) return 1f;
            EffectId id = type switch
            {
                VfxType.MissileExplosion => EffectId.MissileExplosion,
                VfxType.BombExplosion => EffectId.BombExplosion,
                VfxType.FuelTankExplosion => EffectId.FuelTankExplosion,
                VfxType.SmallExplosion => EffectId.SmallExplosion,
                VfxType.AirExplosion => EffectId.AirExplosion,
                VfxType.MissileLaunchPuff => EffectId.MissileLaunchPuff,
                _ => EffectId.GroundExplosion
            };
            EffectEntry entry = settings.effectsLibrary.GetEntry(id);
            return entry != null ? Mathf.Max(0.1f, entry.visualScale) : 1f;
        }

        private void SpawnScorchDecal(Vector3 pos, Vector3 normal, float diameter, float duration = 12f)
        {
            if (scorchPool == null || scorchPool.Length == 0) return;
            ScorchDecal sd = scorchPool[scorchCursor];
            scorchCursor = (scorchCursor + 1) % scorchPool.Length;
            if (sd == null || sd.root == null) return;

            Vector3 n = normal.sqrMagnitude > 0.01f ? normal.normalized : Vector3.up;
            Quaternion align = Quaternion.LookRotation(-n, Vector3.forward) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            sd.root.transform.SetPositionAndRotation(pos + n * 0.08f, align);
            sd.root.transform.localScale = Vector3.one * Mathf.Clamp(diameter, 4f, 160f);
            sd.maxDuration = duration;
            sd.timer = duration;
            if (sd.renderer != null && sd.mpb != null)
            {
                sd.mpb.SetColor(BaseColorId, new Color(0.12f, 0.10f, 0.08f, 0.85f));
                sd.renderer.SetPropertyBlock(sd.mpb);
            }
            sd.root.SetActive(true);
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

        private void RecycleOldestActiveExplosion()
        {
            PooledEffect oldest = null;
            float lowestRemaining = float.MaxValue;
            for (int t = 0; t <= (int)VfxType.VehicleExplosion; t++)
            {
                PooledEffect[] arr = pools[t];
                if (arr == null) continue;
                for (int i = 0; i < arr.Length; i++)
                {
                    PooledEffect fx = arr[i];
                    if (fx != null && fx.root != null && fx.root.activeSelf && fx.activeTimer < lowestRemaining)
                    {
                        lowestRemaining = fx.activeTimer;
                        oldest = fx;
                    }
                }
            }
            if (oldest != null)
            {
                for (int l = 0; l < oldest.lights.Length; l++)
                {
                    if (oldest.lights[l] != null) oldest.lights[l].enabled = false;
                }
                oldest.root.SetActive(false);
            }
        }
    }
}
