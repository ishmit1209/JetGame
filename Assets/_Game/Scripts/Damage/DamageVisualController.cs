using JetCombat.Settings;
using UnityEngine;

namespace JetCombat.Damage
{
    /// <summary>
    /// Drives pooled hit-point decals (max 40, distance/LOD culled) and per-part stage VFX
    /// (Light < 70%: sparks + decals; Heavy < 35%: smoke + fire/fuel leak; Destroyed: 0%).
    /// Builds URP-safe runtime fallback ParticleSystems and Materials when DamageVisuals slots are empty.
    /// </summary>
    public class DamageVisualController : MonoBehaviour
    {
        private enum DamageStage : byte
        {
            Intact = 0,
            Light = 1,
            Heavy = 2,
            Destroyed = 3
        }

        private const int SparksPoolSize = 8;
        private const int MaxDecalPoolCap = 40;

        [SerializeField] private DamageReceiver damageReceiver;
        [SerializeField] private DamageVisuals damageVisuals;

        private GraphicsSettingsManager graphicsSettings;
        private float qualityDistanceScale = 1f;

        private readonly DamageStage[] partStages = new DamageStage[(int)JetPartType.Count];
        private readonly ParticleSystem[] smokeEmitters = new ParticleSystem[(int)JetPartType.Count];
        private readonly ParticleSystem[] fireEmitters = new ParticleSystem[(int)JetPartType.Count];
        private readonly ParticleSystem[] fuelEmitters = new ParticleSystem[(int)JetPartType.Count];

        private readonly ParticleSystem[] sparksPool = new ParticleSystem[SparksPoolSize];
        private int sparksCursor;

        private readonly GameObject[] decalPool = new GameObject[MaxDecalPoolCap];
        private readonly MeshRenderer[] decalRenderers = new MeshRenderer[MaxDecalPoolCap];
        private readonly bool[] decalActive = new bool[MaxDecalPoolCap];
        private int decalCursor;

        private Material runtimeBulletMat;
        private Material runtimeScorchMat;
        private Material runtimeParticleAlphaMat;
        private Material runtimeParticleAddMat;
        private Mesh sharedQuadMesh;
        private UnityEngine.Camera cachedCamera;

        private void Awake()
        {
            if (damageReceiver == null) damageReceiver = GetComponent<DamageReceiver>();
            LogNullSlots();
            EnsureRuntimeMaterials();
            EnsureQuadMesh();
            BuildPools();
        }

        private void OnEnable()
        {
            if (damageReceiver != null)
            {
                damageReceiver.OnPartDamaged += HandlePartDamaged;
                damageReceiver.OnPartHit += HandlePartHit;
                damageReceiver.OnPartsReset += HandlePartsReset;
            }
            if (graphicsSettings != null)
            {
                graphicsSettings.OnQualityChanged += HandleQualityChanged;
            }
        }

        private void OnDisable()
        {
            if (damageReceiver != null)
            {
                damageReceiver.OnPartDamaged -= HandlePartDamaged;
                damageReceiver.OnPartHit -= HandlePartHit;
                damageReceiver.OnPartsReset -= HandlePartsReset;
            }
            if (graphicsSettings != null)
            {
                graphicsSettings.OnQualityChanged -= HandleQualityChanged;
            }
        }

        public void BindGraphicsSettings(GraphicsSettingsManager manager)
        {
            if (graphicsSettings != null) graphicsSettings.OnQualityChanged -= HandleQualityChanged;
            graphicsSettings = manager;
            if (graphicsSettings != null)
            {
                graphicsSettings.OnQualityChanged += HandleQualityChanged;
                HandleQualityChanged(graphicsSettings.CurrentLevel, graphicsSettings.CurrentPreset);
            }
        }

        private void HandleQualityChanged(GraphicsQualityLevel level, GraphicsPreset preset)
        {
            qualityDistanceScale = level switch
            {
                GraphicsQualityLevel.Low => 0.55f,
                GraphicsQualityLevel.Medium => 0.85f,
                GraphicsQualityLevel.High => 1.15f,
                GraphicsQualityLevel.Ultra => 1.40f,
                _ => 1f
            };
        }

        private void LogNullSlots()
        {
            if (damageVisuals == null)
            {
                Debug.LogWarning("[DamageVisuals] DamageVisuals SO is null — using URP runtime fallback VFX and decals.", this);
                return;
            }
            if (damageVisuals.bulletDentMaterial == null) Debug.LogWarning("[DamageVisuals] bulletDentMaterial slot is null — using URP runtime dark quad.", this);
            if (damageVisuals.scorchMaterial == null) Debug.LogWarning("[DamageVisuals] scorchMaterial slot is null — using URP runtime scorch quad.", this);
            if (damageVisuals.sparksPrefab == null) Debug.LogWarning("[DamageVisuals] sparksPrefab slot is null — using URP runtime spark ParticleSystem.", this);
            if (damageVisuals.smokeTrailPrefab == null) Debug.LogWarning("[DamageVisuals] smokeTrailPrefab slot is null — using URP runtime smoke ParticleSystem.", this);
            if (damageVisuals.firePrefab == null) Debug.LogWarning("[DamageVisuals] firePrefab slot is null — using URP runtime fire ParticleSystem.", this);
            if (damageVisuals.fuelLeakPrefab == null) Debug.LogWarning("[DamageVisuals] fuelLeakPrefab slot is null — using URP runtime fuel leak ParticleSystem.", this);
        }

        private void EnsureRuntimeMaterials()
        {
            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null) unlitShader = Shader.Find("Sprites/Default");

            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (particleShader == null) particleShader = Shader.Find("Particles/Standard Unlit");

            runtimeBulletMat = new Material(unlitShader) { name = "Runtime_BulletDent_URP", color = new Color(0.08f, 0.08f, 0.09f, 0.92f) };
            runtimeScorchMat = new Material(unlitShader) { name = "Runtime_Scorch_URP", color = new Color(0.05f, 0.04f, 0.04f, 0.88f) };

            runtimeParticleAlphaMat = new Material(particleShader) { name = "Runtime_DamageParticle_Alpha" };
            runtimeParticleAlphaMat.SetColor("_BaseColor", Color.white);
            if (runtimeParticleAlphaMat.HasProperty("_Surface")) runtimeParticleAlphaMat.SetFloat("_Surface", 1f);

            runtimeParticleAddMat = new Material(particleShader) { name = "Runtime_DamageParticle_Add" };
            runtimeParticleAddMat.SetColor("_BaseColor", Color.white);
            if (runtimeParticleAddMat.HasProperty("_Surface")) runtimeParticleAddMat.SetFloat("_Surface", 1f);
            if (runtimeParticleAddMat.HasProperty("_Blend")) runtimeParticleAddMat.SetFloat("_Blend", 2f);
        }

        private void EnsureQuadMesh()
        {
            GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Quad);
            sharedQuadMesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);
        }

        private void BuildPools()
        {
            int decalCap = damageVisuals != null ? Mathf.Clamp(damageVisuals.maxDecals, 1, MaxDecalPoolCap) : MaxDecalPoolCap;
            for (int i = 0; i < decalCap; i++)
            {
                GameObject q = new GameObject($"DamageDecal_{i}");
                q.transform.SetParent(transform, false);
                q.AddComponent<MeshFilter>().sharedMesh = sharedQuadMesh;
                MeshRenderer mr = q.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.sharedMaterial = runtimeBulletMat;
                q.SetActive(false);
                decalPool[i] = q;
                decalRenderers[i] = mr;
                decalActive[i] = false;
            }

            for (int i = 0; i < SparksPoolSize; i++)
            {
                sparksPool[i] = CreateSparksInstance(transform, i);
            }

            for (int i = 0; i < (int)JetPartType.Count; i++)
            {
                JetPartType part = (JetPartType)i;
                Transform anchor = damageReceiver != null ? damageReceiver.GetPartTransform(part) : transform;
                Vector3 localCenter = damageReceiver != null
                    ? anchor.InverseTransformPoint(damageReceiver.GetPartWorldCenter(part))
                    : Vector3.zero;

                smokeEmitters[i] = CreateHeavyEmitter(damageVisuals != null ? damageVisuals.smokeTrailPrefab : null, anchor, localCenter, $"Smoke_{part}", BuildRuntimeSmoke);
                if (SupportsFireAndFuel(part))
                {
                    fireEmitters[i] = CreateHeavyEmitter(damageVisuals != null ? damageVisuals.firePrefab : null, anchor, localCenter, $"Fire_{part}", BuildRuntimeFire);
                    fuelEmitters[i] = CreateHeavyEmitter(damageVisuals != null ? damageVisuals.fuelLeakPrefab : null, anchor, localCenter, $"FuelLeak_{part}", BuildRuntimeFuelLeak);
                }
            }
        }

        private static bool SupportsFireAndFuel(JetPartType part)
        {
            return part == JetPartType.Engine || part == JetPartType.Fuselage ||
                   part == JetPartType.WingLeft || part == JetPartType.WingRight;
        }

        private ParticleSystem CreateSparksInstance(Transform parent, int idx)
        {
            GameObject prefab = damageVisuals != null ? damageVisuals.sparksPrefab : null;
            if (prefab != null)
            {
                GameObject go = Instantiate(prefab, parent);
                go.name = $"Sparks_{idx}";
                ParticleSystem ps = go.GetComponentInChildren<ParticleSystem>();
                if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                return ps;
            }
            return BuildRuntimeSparks(parent, $"Sparks_{idx}");
        }

        private ParticleSystem CreateHeavyEmitter(GameObject prefab, Transform anchor, Vector3 localPos, string emitterName, System.Func<Transform, string, ParticleSystem> fallbackBuilder)
        {
            ParticleSystem ps;
            if (prefab != null)
            {
                GameObject go = Instantiate(prefab, anchor);
                go.name = emitterName;
                go.transform.localPosition = localPos;
                ps = go.GetComponentInChildren<ParticleSystem>();
            }
            else
            {
                ps = fallbackBuilder(anchor, emitterName);
                ps.transform.localPosition = localPos;
            }
            if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            return ps;
        }

        private ParticleSystem BuildRuntimeSparks(Transform parent, string goName)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.35f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            main.startColor = new Color(1f, 0.58f, 0.12f, 1f);
            main.gravityModifier = 0.8f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 35f;
            shape.radius = 0.08f;

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = runtimeParticleAddMat;
            return ps;
        }

        private ParticleSystem BuildRuntimeSmoke(Transform parent, string goName)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            main.startColor = new Color(0.16f, 0.16f, 0.17f, 0.65f);
            main.gravityModifier = -0.25f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 18f;
            emission.rateOverDistance = 0.5f;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.7f;
            noise.frequency = 0.35f;

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.65f), new Keyframe(1f, 2.5f)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.24f, 0.24f, 0.26f), 0f), new GradientColorKey(new Color(0.08f, 0.08f, 0.09f), 1f) },
                new[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var pr = go.GetComponent<ParticleSystemRenderer>();
            Material smokeMat = JetCombat.VFX.VFXPoolManager.Instance != null ? JetCombat.VFX.VFXPoolManager.Instance.GetMissileSmokeMaterial() : null;
            pr.sharedMaterial = smokeMat != null ? smokeMat : runtimeParticleAlphaMat;
            return ps;
        }

        private ParticleSystem BuildRuntimeFire(Transform parent, string goName)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.65f, 0.1f, 0.95f), new Color(1f, 0.32f, 0.04f, 0.95f));
            main.gravityModifier = -0.35f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 24f;

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = runtimeParticleAddMat;
            return ps;
        }

        private ParticleSystem BuildRuntimeFuelLeak(Transform parent, string goName)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.startLifetime = 1.0f;
            main.startSpeed = 1.4f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
            main.startColor = new Color(0.55f, 0.58f, 0.62f, 0.35f);
            main.gravityModifier = 0.25f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 14f;

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = runtimeParticleAlphaMat;
            return ps;
        }

        private void HandlePartHit(JetPartType part, Vector3 worldPoint, Vector3 worldNormal, float appliedDamage, bool isScorch)
        {
            SpawnDecal(part, worldPoint, worldNormal, appliedDamage, isScorch);

            float lightThresh = damageVisuals != null ? damageVisuals.lightThreshold : 0.70f;
            if (damageReceiver != null && damageReceiver.GetCondition(part) < lightThresh)
            {
                SpawnSparks(worldPoint, worldNormal);
            }
        }

        private void HandlePartDamaged(JetPartType part, float newCondition)
        {
            int idx = (int)part;
            if (idx < 0 || idx >= partStages.Length) return;

            if (smokeEmitters[idx] != null)
            {
                var em = smokeEmitters[idx].emission;
                em.rateOverTime = Mathf.Lerp(45f, 16f, Mathf.Clamp01(newCondition));
            }

            float lightThresh = damageVisuals != null ? damageVisuals.lightThreshold : 0.70f;
            float heavyThresh = damageVisuals != null ? damageVisuals.heavyThreshold : 0.35f;

            DamageStage nextStage = newCondition <= 0.0001f
                ? DamageStage.Destroyed
                : (newCondition < heavyThresh ? DamageStage.Heavy
                : (newCondition < lightThresh ? DamageStage.Light : DamageStage.Intact));

            if (nextStage != partStages[idx])
            {
                partStages[idx] = nextStage;
                Debug.Log($"[DamageStage] part={part}, stage={nextStage}, cond={newCondition:0.00}");
            }

            bool heavyActive = nextStage >= DamageStage.Heavy;
            SetEmitterPlaying(smokeEmitters[idx], heavyActive, part, "Smoke");
            SetEmitterPlaying(fireEmitters[idx], heavyActive, part, "Fire");
            SetEmitterPlaying(fuelEmitters[idx], heavyActive, part, "FuelLeak");
        }

        private static void SetEmitterPlaying(ParticleSystem ps, bool active, JetPartType part, string label)
        {
            if (ps == null) return;
            if (active && !ps.isPlaying)
            {
                ps.Play(true);
                Debug.Log($"[DamageVisual] Activated {label} on {part} (attached to {ps.transform.parent?.name})");
            }
            else if (!active && ps.isPlaying)
            {
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void SpawnSparks(Vector3 worldPoint, Vector3 worldNormal)
        {
            ParticleSystem ps = sparksPool[sparksCursor];
            sparksCursor = (sparksCursor + 1) % SparksPoolSize;
            if (ps == null) return;

            ps.transform.position = worldPoint;
            ps.transform.rotation = Quaternion.LookRotation(worldNormal.sqrMagnitude > 0.0001f ? worldNormal : Vector3.up);
            ps.Play(true);
            Debug.Log($"[DamageVisual] Spawned Sparks at {worldPoint}");
        }

        private void SpawnDecal(JetPartType part, Vector3 worldPoint, Vector3 worldNormal, float appliedDamage, bool isScorch)
        {
            int cap = damageVisuals != null ? Mathf.Clamp(damageVisuals.maxDecals, 1, MaxDecalPoolCap) : MaxDecalPoolCap;
            GameObject decal = decalPool[decalCursor];
            MeshRenderer mr = decalRenderers[decalCursor];
            decalActive[decalCursor] = true;
            decalCursor = (decalCursor + 1) % cap;
            if (decal == null || mr == null) return;

            Transform parent = damageReceiver != null ? damageReceiver.GetPartTransform(part) : transform;
            Vector3 normal = worldNormal.sqrMagnitude > 0.0001f ? worldNormal.normalized : Vector3.up;
            float baseSize = damageVisuals != null ? damageVisuals.baseDecalSize : 0.25f;
            float maxSize = damageVisuals != null ? damageVisuals.decalMaxSize : 1.10f;
            float size = Mathf.Lerp(baseSize, maxSize, Mathf.Clamp01(appliedDamage * 2.5f));

            Material mat = isScorch
                ? (damageVisuals != null && damageVisuals.scorchMaterial != null ? damageVisuals.scorchMaterial : runtimeScorchMat)
                : (damageVisuals != null && damageVisuals.bulletDentMaterial != null ? damageVisuals.bulletDentMaterial : runtimeBulletMat);

            mr.sharedMaterial = mat;
            decal.transform.SetParent(parent, false);
            decal.transform.position = worldPoint + normal * 0.02f;
            decal.transform.rotation = Quaternion.LookRotation(-normal);
            decal.transform.localScale = new Vector3(size, size, 1f);
            decal.SetActive(true);
            Debug.Log($"[DamageVisual] Spawned {(isScorch ? "Scorch" : "Bullet/Dent")} decal on {part}, size={size:0.00}");
        }

        private void HandlePartsReset()
        {
            for (int i = 0; i < partStages.Length; i++)
            {
                partStages[i] = DamageStage.Intact;
                if (smokeEmitters[i] != null) smokeEmitters[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (fireEmitters[i] != null) fireEmitters[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (fuelEmitters[i] != null) fuelEmitters[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            for (int i = 0; i < decalPool.Length; i++)
            {
                decalActive[i] = false;
                if (decalPool[i] != null) decalPool[i].SetActive(false);
            }
        }

        private void Update()
        {
            if (cachedCamera == null) cachedCamera = UnityEngine.Camera.main;
            if (cachedCamera == null) return;

            float cullDist = (damageVisuals != null ? damageVisuals.decalCullDist : 140f) * qualityDistanceScale;
            float cullDistSq = cullDist * cullDist;
            Vector3 camPos = cachedCamera.transform.position;

            for (int i = 0; i < decalPool.Length; i++)
            {
                if (!decalActive[i] || decalPool[i] == null) continue;
                bool visible = (decalPool[i].transform.position - camPos).sqrMagnitude <= cullDistSq;
                if (decalPool[i].activeSelf != visible)
                {
                    decalPool[i].SetActive(visible);
                }
            }
        }
    }
}
