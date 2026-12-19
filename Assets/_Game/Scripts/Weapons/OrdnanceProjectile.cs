using System.Collections.Generic;
using JetCombat.Camera;
using JetCombat.Damage;
using JetCombat.VFX;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Pooled missile/rocket/bomb projectile: sits mounted on the hardpoint (or pooled for rocket pods),
    /// unparents in the exact same pose when launched, renders a pooled fire-to-smoke ParticleSystem trail
    /// (missiles/rockets only), supports IR and Radar (mid-course + active terminal + chaff/beaming) guidance,
    /// and explodes on proximity or impact.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class OrdnanceProjectile : MonoBehaviour
    {
        public static readonly List<OrdnanceProjectile> ActiveRadarMissiles = new List<OrdnanceProjectile>(32);
        public static readonly List<OrdnanceProjectile> ActiveHeatMissiles = new List<OrdnanceProjectile>(32);
        public static event System.Action OnMissileDecoyed;

        [SerializeField, Min(0f)] private float ejectSpeed = 25f;
        [SerializeField, Min(10f)] private float rocketAcceleration = 110f;
        [SerializeField, Min(1f)] private float maxLifetime = 10f;
        [SerializeField, Min(10f)] private float impactEnergy = 320f;
        [SerializeField, Min(0f)] private float ignoreJetDuration = 0.5f;

        private Rigidbody rb;
        private Collider ownCollider;
        private Renderer[] ownRenderers;
        private Collider[] ignoredJetColliders;
        private MissileData missileData;
        private RocketData rocketData;
        private WeaponLoadoutData loadoutData;
        private JetCameraController cameraController;
        private HeatSource currentTarget;
        private HeatSource originalIrTarget;
        private bool decoyNotified;
        private RadarTarget currentRadarTarget;
        private RadarSeeker datalinkSeeker;
        private ChaffCloud decoyChaff;
        private Transform launcherRoot;
        private TeamId shooterTeam = TeamId.Neutral;
        private GameObject explosionVisual;
        private ParticleSystem fireTrail;
        private Light[] fireLights;
        private TrailRenderer smokeTrail;
        private ParticleSystem smokePlumePs;
        private float trailWidthMultiplier = 1f;

        private readonly Collider[] overlapHits = new Collider[64];
        private readonly List<DamageReceiver> hitReceivers = new List<DamageReceiver>(8);

        private float age;
        private float decoyCheckTimer;
        private float explosionTimer;
        private bool jetCollisionsRestored;
        private bool exploded;
        private bool launched;
        private bool isBomb;
        private bool isRocket;
        private bool isRadarMissile;
        private bool midCourseLost;
        private bool switchedToCoastSmoke;
        private string damageSourceReason;
        private string damageSourceObject;
        private float overrideExplosionEnergy = -1f;
        private bool hasCollisionContact;
        private Vector3 collisionContactPoint;
        private Vector3 collisionContactNormal;

        public bool IsAiMissile => damageSourceReason == "AI missile";
        public RadarTarget LockedRadarTarget => launched && !exploded && isRadarMissile && decoyChaff == null ? currentRadarTarget : null;
        public HeatSource LockedHeatTarget => launched && !exploded && !isBomb && !isRocket && !isRadarMissile ? currentTarget : null;

        public void SetOverrideExplosionEnergy(float energy) => overrideExplosionEnergy = energy;

        public void ConfigureEnemyTrailScale(float sizeMult, float lifeMult)
        {
            if (fireTrail != null)
            {
                fireTrail.transform.localScale = Vector3.one * Mathf.Max(0.5f, sizeMult);
            }
            if (smokeTrail != null)
            {
                trailWidthMultiplier = Mathf.Max(0.5f, sizeMult);
                smokeTrail.widthMultiplier = 1.4f * trailWidthMultiplier;
                smokeTrail.time = 4.5f * Mathf.Max(0.5f, lifeMult);
            }
        }

        public void SetDamageSource(string reason, string sourceObj)
        {
            damageSourceReason = reason;
            damageSourceObject = sourceObj;
        }

        private void Awake()
        {
            EnsureComponents();
        }

        private void OnDisable()
        {
            SetFireLightsEnabled(false);
            ActiveRadarMissiles.Remove(this);
            ActiveHeatMissiles.Remove(this);
        }

        private void EnsureComponents()
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            if (ownCollider == null) ownCollider = GetComponentInChildren<Collider>(true);
            if (ownRenderers == null) ownRenderers = GetComponentsInChildren<Renderer>(true);
        }

        public void SetVisualFromHardpointChild(Mesh mesh, Material[] materials, Quaternion localRot, Vector3 worldScale)
        {
            if (mesh == null) return;
            EnsureComponents();

            // Disable placeholder renderers on the prefab root so only the exact hardpoint mesh renders.
            if (ownRenderers != null)
            {
                for (int i = 0; i < ownRenderers.Length; i++)
                {
                    if (ownRenderers[i] != null && !(ownRenderers[i] is ParticleSystemRenderer))
                    {
                        ownRenderers[i].enabled = false;
                    }
                }
            }

            Transform existing = transform.Find("VisualMesh");
            GameObject visGo = existing != null ? existing.gameObject : new GameObject("VisualMesh");
            visGo.transform.SetParent(transform, false);
            visGo.transform.localPosition = Vector3.zero;
            visGo.transform.localRotation = localRot;
            visGo.transform.localScale = worldScale;

            MeshFilter mf = visGo.GetComponent<MeshFilter>();
            if (mf == null) mf = visGo.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = visGo.GetComponent<MeshRenderer>();
            if (mr == null) mr = visGo.AddComponent<MeshRenderer>();
            if (materials != null && materials.Length > 0) mr.sharedMaterials = materials;

            ownRenderers = GetComponentsInChildren<Renderer>(true);
        }

        public void SetMeshVisible(bool visible)
        {
            EnsureComponents();
            Transform visChild = transform.Find("VisualMesh");
            if (visChild != null)
            {
                var childMr = visChild.GetComponent<MeshRenderer>();
                if (childMr != null) childMr.enabled = visible;
                return;
            }
            if (ownRenderers == null) return;
            for (int i = 0; i < ownRenderers.Length; i++)
            {
                if (ownRenderers[i] != null && !(ownRenderers[i] is ParticleSystemRenderer))
                {
                    ownRenderers[i].enabled = visible;
                }
            }
        }

        public void SetTrailLocalOffset(Vector3 localOffset)
        {
            if (fireTrail != null) fireTrail.transform.localPosition = localOffset;
            if (smokeTrail != null) smokeTrail.transform.localPosition = localOffset;
        }

        public void SetLoadoutContext(WeaponLoadoutData loadout, JetCameraController cam)
        {
            loadoutData = loadout;
            cameraController = cam;
        }

        public void SetExplosionVisual(GameObject visual)
        {
            explosionVisual = visual;
            if (explosionVisual != null) explosionVisual.SetActive(false);
        }

        public void EnsureTrailSystems(bool createTrails, bool fireEnabled = true)
        {
            if (!createTrails || smokeTrail != null) return;

            if (fireEnabled)
            {
                GameObject flamePrefab = VFXPoolManager.Instance != null && VFXPoolManager.Instance.Settings != null
                    ? VFXPoolManager.Instance.Settings.missileFlamePrefab
                    : null;

                if (flamePrefab != null)
                {
                    var flameGo = Instantiate(flamePrefab, transform);
                    flameGo.name = "MotorFireTrail";
                    flameGo.transform.localPosition = new Vector3(0f, 0f, -0.9f);
                    flameGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    fireTrail = flameGo.GetComponentInChildren<ParticleSystem>(true);
                    fireLights = flameGo.GetComponentsInChildren<Light>(true);
                    for (int i = 0; i < fireLights.Length; i++)
                    {
                        if (fireLights[i] != null)
                        {
                            fireLights[i].enabled = false;
                            fireLights[i].shadows = LightShadows.None;
                        }
                    }
                    var pss = flameGo.GetComponentsInChildren<ParticleSystem>(true);
                    for (int i = 0; i < pss.Length; i++)
                    {
                        var main = pss[i].main;
                        main.playOnAwake = false;
                        main.loop = true;
                        pss[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                }
                else
                {
                    Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
                    Material addMat = new Material(particleShader) { name = "Runtime_MissileFire_URP" };
                    addMat.SetColor("_BaseColor", Color.white);
                    if (addMat.HasProperty("_Surface")) addMat.SetFloat("_Surface", 1f);
                    if (addMat.HasProperty("_Blend")) addMat.SetFloat("_Blend", 2f);
                    fireTrail = BuildTrailEmitter("MotorFireTrail", new Color(1f, 0.55f, 0.1f, 0.95f), 0.38f, 0.25f, 45f, addMat);
                }
            }

            var smokeGo = new GameObject("MotorSmokeTrail");
            smokeGo.transform.SetParent(transform, false);
            smokeGo.transform.localPosition = new Vector3(0f, 0f, -0.9f);
            smokeTrail = smokeGo.AddComponent<TrailRenderer>();
            smokeTrail.time = 4.5f;
            smokeTrail.minVertexDistance = 1.5f;
            smokeTrail.autodestruct = false;
            smokeTrail.emitting = false;
            smokeTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            smokeTrail.receiveShadows = false;
            smokeTrail.textureMode = LineTextureMode.Tile;
            smokeTrail.widthMultiplier = 1.4f * trailWidthMultiplier;
            smokeTrail.widthCurve = new AnimationCurve(
                new Keyframe(0f, 1.0f),
                new Keyframe(0.15f, 1.35f),
                new Keyframe(0.6f, 0.7f),
                new Keyframe(1f, 0.15f));

            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.9f, 0.9f, 0.92f), 0f), new GradientColorKey(new Color(0.55f, 0.55f, 0.58f), 1f) },
                new[] { new GradientAlphaKey(0.65f, 0f), new GradientAlphaKey(0.35f, 0.5f), new GradientAlphaKey(0f, 1f) });
            smokeTrail.colorGradient = grad;

            Material smokeMat = VFXPoolManager.Instance != null ? VFXPoolManager.Instance.GetMissileSmokeMaterial() : null;
            if (smokeMat == null)
            {
                Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
                smokeMat = new Material(particleShader) { name = "Runtime_MissileSmoke_URP" };
                smokeMat.SetColor("_BaseColor", new Color(0.85f, 0.85f, 0.88f, 0.65f));
                if (smokeMat.HasProperty("_Surface")) smokeMat.SetFloat("_Surface", 1f);
            }
            smokeTrail.sharedMaterial = smokeMat;

            var plumeGo = new GameObject("MotorSmokePlume");
            plumeGo.transform.SetParent(transform, false);
            plumeGo.transform.localPosition = new Vector3(0f, 0f, -1.0f);
            smokePlumePs = plumeGo.AddComponent<ParticleSystem>();
            smokePlumePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var pm = smokePlumePs.main;
            pm.playOnAwake = false;
            pm.loop = true;
            pm.maxParticles = 240;
            pm.startLifetime = 8.0f;
            pm.startSpeed = 2.0f;
            pm.startSize = new ParticleSystem.MinMaxCurve(1.1f * trailWidthMultiplier, 1.7f * trailWidthMultiplier);
            pm.startColor = new Color(0.92f, 0.92f, 0.94f, 0.78f);
            pm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            pm.simulationSpace = ParticleSystemSimulationSpace.World;
            var pEm = smokePlumePs.emission;
            pEm.rateOverTime = 0f;
            pEm.rateOverDistance = 0.65f;
            var pNoise = smokePlumePs.noise;
            pNoise.enabled = true;
            pNoise.strength = 0.85f;
            pNoise.frequency = 0.35f;
            var pSol = smokePlumePs.sizeOverLifetime;
            pSol.enabled = true;
            pSol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.65f), new Keyframe(0.35f, 1.8f), new Keyframe(1f, 3.6f)));
            var pCol = smokePlumePs.colorOverLifetime;
            pCol.enabled = true;
            var pGrad = new Gradient();
            pGrad.SetKeys(
                new[] { new GradientColorKey(new Color(0.96f, 0.96f, 0.98f), 0f), new GradientColorKey(new Color(0.75f, 0.75f, 0.78f), 1f) },
                new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0.42f, 0.5f), new GradientAlphaKey(0f, 1f) });
            pCol.color = pGrad;
            var pVel = smokePlumePs.velocityOverLifetime;
            pVel.enabled = true;
            pVel.space = ParticleSystemSimulationSpace.World;
            Vector3 wind = VFXPoolManager.Instance != null && VFXPoolManager.Instance.Settings != null
                ? VFXPoolManager.Instance.Settings.windDirection * 2.0f
                : new Vector3(2f, 0.2f, 0.7f);
            pVel.x = wind.x;
            pVel.y = wind.y + 0.35f;
            pVel.z = wind.z;
            var pRend = plumeGo.GetComponent<ParticleSystemRenderer>();
            pRend.sharedMaterial = smokeMat;
            pRend.sortingFudge = -1;
        }

        private ParticleSystem BuildTrailEmitter(string goName, Color startCol, float startSize, float lifetime, float rate, Material mat)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0f, -0.9f);
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.startLifetime = lifetime;
            main.startSpeed = 4f;
            main.startSize = new ParticleSystem.MinMaxCurve(startSize * 0.7f, startSize * 1.25f);
            main.startColor = startCol;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = rate;

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            return ps;
        }

        public void MountOnPylon(Transform pylon, Vector3 localPos, Quaternion localRot, Vector3 localScale)
        {
            EnsureComponents();
            ActiveRadarMissiles.Remove(this);
            launched = false;
            exploded = false;
            isBomb = false;
            isRocket = false;
            isRadarMissile = false;
            hasCollisionContact = false;
            midCourseLost = false;
            currentTarget = null;
            originalIrTarget = null;
            decoyNotified = false;
            currentRadarTarget = null;
            datalinkSeeker = null;
            decoyChaff = null;
            if (explosionVisual != null) explosionVisual.SetActive(false);
            if (fireTrail != null) fireTrail.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            SetFireLightsEnabled(false);
            if (smokePlumePs != null) smokePlumePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (smokeTrail != null)
            {
                smokeTrail.emitting = false;
                smokeTrail.Clear();
            }

            transform.SetParent(pylon, false);
            transform.localPosition = localPos;
            transform.localRotation = localRot;
            transform.localScale = localScale;

            if (rb != null)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
            }
            if (ownCollider != null) ownCollider.enabled = false;
            gameObject.SetActive(true);
        }

        public void Launch(
            Vector3 inheritedVelocity,
            Collider[] jetColliders,
            MissileData data,
            HeatSource initialTarget,
            bool isBombWeapon,
            RadarTarget radarTarget = null,
            RadarSeeker seekerDatalink = null)
        {
            EnsureComponents();
            missileData = data;
            rocketData = null;
            currentTarget = initialTarget;
            originalIrTarget = initialTarget;
            decoyNotified = false;
            currentRadarTarget = radarTarget;
            datalinkSeeker = seekerDatalink;
            decoyChaff = null;
            launcherRoot = seekerDatalink != null ? seekerDatalink.transform.root : transform.root;
            shooterTeam = UnitTeam.GetTeam(launcherRoot);
            if (currentTarget != null && !currentTarget.IsFlare && !IsHostileTeam(currentTarget)) currentTarget = null;
            if (originalIrTarget != null && !originalIrTarget.IsFlare && !IsHostileTeam(originalIrTarget)) originalIrTarget = null;
            if (currentRadarTarget != null && !IsHostileTeam(currentRadarTarget)) currentRadarTarget = null;
            isBomb = isBombWeapon;
            isRocket = false;
            isRadarMissile = !isBomb && missileData != null && missileData.guidanceMode == MissileGuidanceMode.Radar;
            midCourseLost = isRadarMissile && (currentRadarTarget == null || datalinkSeeker == null);
            launched = true;
            exploded = false;
            switchedToCoastSmoke = false;
            explosionTimer = 0f;
            if (explosionVisual != null) explosionVisual.SetActive(false);

            if (isRadarMissile && !ActiveRadarMissiles.Contains(this))
            {
                ActiveRadarMissiles.Add(this);
            }
            else if (!isBomb && !isRocket && !isRadarMissile && !ActiveHeatMissiles.Contains(this))
            {
                ActiveHeatMissiles.Add(this);
            }

            // Detach exact mounted mesh in the exact same world pose
            SetMeshVisible(true);
            transform.SetParent(null, true);
            Vector3 dir = transform.forward;
            Quaternion spawnRot = transform.rotation;

            SetupLaunchPhysics(inheritedVelocity, dir, spawnRot, jetColliders, isBomb ? 2f : (missileData != null ? missileData.ejectSpeed : ejectSpeed), isBomb);

            if (!isBomb)
            {
                if (fireTrail != null) fireTrail.Play(true);
                SetFireLightsEnabled(true);
                if (smokePlumePs != null) smokePlumePs.Play(true);
                if (smokeTrail != null)
                {
                    smokeTrail.Clear();
                    smokeTrail.emitting = true;
                }
                TriggerLaunchPuff();
            }
        }

        public void LaunchFromAi(
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 inheritedVelocity,
            Collider[] shooterColliders,
            MissileData data,
            HeatSource irTarget,
            RadarTarget radarTarget,
            string sourceObjName)
        {
            EnsureComponents();
            missileData = data;
            rocketData = null;
            currentTarget = irTarget;
            originalIrTarget = irTarget;
            decoyNotified = false;
            currentRadarTarget = radarTarget;
            datalinkSeeker = null;
            decoyChaff = null;
            launcherRoot = null;
            shooterTeam = TeamId.Enemy;
            if (currentTarget != null && !currentTarget.IsFlare && !IsHostileTeam(currentTarget)) currentTarget = null;
            if (originalIrTarget != null && !originalIrTarget.IsFlare && !IsHostileTeam(originalIrTarget)) originalIrTarget = null;
            if (currentRadarTarget != null && !IsHostileTeam(currentRadarTarget)) currentRadarTarget = null;
            isBomb = false;
            isRocket = false;
            isRadarMissile = missileData != null && missileData.guidanceMode == MissileGuidanceMode.Radar;
            hasCollisionContact = false;
            midCourseLost = false; // AI missile uses active onboard guidance immediately
            launched = true;
            exploded = false;
            switchedToCoastSmoke = false;
            explosionTimer = 0f;
            damageSourceReason = "AI missile";
            damageSourceObject = sourceObjName;
            if (explosionVisual != null) explosionVisual.SetActive(false);

            if (isRadarMissile && !ActiveRadarMissiles.Contains(this)) ActiveRadarMissiles.Add(this);
            else if (!isRadarMissile && !ActiveHeatMissiles.Contains(this)) ActiveHeatMissiles.Add(this);

            transform.SetParent(null, false);
            transform.SetPositionAndRotation(worldPos, worldRot);
            gameObject.SetActive(true);

            Vector3 dir = worldRot * Vector3.forward;
            float initSpd = missileData != null ? missileData.ejectSpeed : ejectSpeed;
            SetupLaunchPhysics(inheritedVelocity, dir, worldRot, shooterColliders, initSpd, false);

            if (fireTrail != null) fireTrail.Play(true);
            SetFireLightsEnabled(true);
            if (smokePlumePs != null) smokePlumePs.Play(true);
            if (smokeTrail != null)
            {
                smokeTrail.Clear();
                smokeTrail.emitting = true;
            }
            TriggerLaunchPuff();
        }

        private void SetFireLightsEnabled(bool on)
        {
            if (fireLights == null) return;
            for (int i = 0; i < fireLights.Length; i++)
            {
                if (fireLights[i] != null) fireLights[i].enabled = on;
            }
        }

        private void TriggerLaunchPuff()
        {
            if (VFXPoolManager.Instance == null) return;
            float terrainY = Terrain.activeTerrain != null ? Terrain.activeTerrain.SampleHeight(transform.position) + Terrain.activeTerrain.transform.position.y : 0f;
            bool nearGround = (transform.position.y - terrainY) < 25f;
            VFXPoolManager.PlayMissileLaunchPuff(transform.position, transform.rotation, nearGround);
        }

        public void LaunchRocket(Vector3 worldPos, Quaternion worldRot, Vector3 inheritedVelocity, Collider[] jetColliders, RocketData data)
        {
            EnsureComponents();
            missileData = null;
            rocketData = data;
            currentTarget = null;
            currentRadarTarget = null;
            datalinkSeeker = null;
            decoyChaff = null;
            launcherRoot = null;
            shooterTeam = TeamId.Enemy;
            if (currentTarget != null && !currentTarget.IsFlare && !IsHostileTeam(currentTarget)) currentTarget = null;
            if (originalIrTarget != null && !originalIrTarget.IsFlare && !IsHostileTeam(originalIrTarget)) originalIrTarget = null;
            if (currentRadarTarget != null && !IsHostileTeam(currentRadarTarget)) currentRadarTarget = null;
            isBomb = false;
            isRocket = true;
            isRadarMissile = false;
            hasCollisionContact = false;
            midCourseLost = false;
            launched = true;
            exploded = false;
            switchedToCoastSmoke = false;
            explosionTimer = 0f;
            if (explosionVisual != null) explosionVisual.SetActive(false);

            transform.SetParent(null, false);
            transform.SetPositionAndRotation(worldPos, worldRot);
            gameObject.SetActive(true);

            Vector3 dir = worldRot * Vector3.forward;
            float initSpeed = rocketData != null ? rocketData.rocketSpeed : 380f;
            SetupLaunchPhysics(inheritedVelocity, dir, worldRot, jetColliders, initSpeed, false);

            if (fireTrail != null) fireTrail.Play(true);
            SetFireLightsEnabled(true);
            if (smokePlumePs != null) smokePlumePs.Play(true);
            if (smokeTrail != null)
            {
                smokeTrail.Clear();
                smokeTrail.emitting = true;
            }
            TriggerLaunchPuff();
        }

        private void SetupLaunchPhysics(Vector3 inheritedVelocity, Vector3 dir, Quaternion spawnRot, Collider[] jetColliders, float initSpeed, bool gravity)
        {
            ignoredJetColliders = jetColliders;
            hasCollisionContact = false;
            age = 0f;
            decoyCheckTimer = 0f;
            jetCollisionsRestored = false;
            SetJetCollisionIgnored(true);
            if (ownCollider != null) ownCollider.enabled = true;

            if (rb != null)
            {
                rb.isKinematic = false;
                rb.useGravity = gravity;
                rb.linearDamping = gravity ? 0.01f : 0.02f;
                rb.constraints = gravity ? RigidbodyConstraints.None : RigidbodyConstraints.FreezeRotation;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.position = transform.position;
                rb.rotation = spawnRot;
                rb.linearVelocity = inheritedVelocity + dir * initSpeed + (gravity ? Vector3.down * 4f : Vector3.zero);
                rb.angularVelocity = Vector3.zero;
            }
        }

        private void FixedUpdate()
        {
            if (!launched) return;

            if (exploded)
            {
                explosionTimer -= Time.fixedDeltaTime;
                if (explosionTimer <= 0f)
                {
                    if (explosionVisual != null) explosionVisual.SetActive(false);
                    gameObject.SetActive(false);
                }
                return;
            }

            float dt = Time.fixedDeltaTime;
            age += dt;

            float ignoreDur = isRocket
                ? (rocketData != null ? rocketData.ignoreJetDuration : 0.4f)
                : (missileData != null ? missileData.ignoreJetDuration : ignoreJetDuration);
            if (!jetCollisionsRestored && age >= ignoreDur)
            {
                jetCollisionsRestored = true;
                SetJetCollisionIgnored(false);
            }

            float lifeLimit = isBomb
                ? 20f
                : (isRocket
                    ? (rocketData != null ? rocketData.maxLifetime : 8f)
                    : (missileData != null ? missileData.maxLifetime : maxLifetime));
            if (age >= lifeLimit)
            {
                StopTrails();
                gameObject.SetActive(false);
                return;
            }

            if (isBomb) return;

            float burnTime = isRocket
                ? (rocketData != null ? rocketData.motorBurnTime : 1.8f)
                : (missileData != null ? missileData.motorBurnTime : 4.5f);
            float accel = isRocket
                ? (rocketData != null ? rocketData.rocketAcceleration : 90f)
                : (missileData != null ? missileData.rocketAcceleration : rocketAcceleration);
            float maxSpd = isRocket
                ? (rocketData != null ? rocketData.maxSpeed : 650f)
                : (missileData != null ? missileData.maxSpeed : 620f);

            if (age <= burnTime)
            {
                if (rb != null && rb.linearVelocity.magnitude < maxSpd)
                {
                    rb.AddForce(transform.forward * accel, ForceMode.Acceleration);
                }
            }
            else if (!switchedToCoastSmoke)
            {
                switchedToCoastSmoke = true;
                if (fireTrail != null) fireTrail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            if (isRocket) return;

            if (isRadarMissile)
            {
                UpdateRadarGuidanceAndFuze(dt, ignoreDur);
            }
            else
            {
                UpdateInfraredGuidanceAndFuze(dt, ignoreDur);
            }
        }

        private void UpdateInfraredGuidanceAndFuze(float dt, float ignoreDur)
        {
            if (missileData == null) return;

            if (currentTarget != null)
            {
                if (!currentTarget.gameObject.activeInHierarchy || currentTarget.HeatValue < missileData.minLockHeat)
                {
                    currentTarget = null;
                }
                else
                {
                    Vector3 toT = currentTarget.WorldPosition - transform.position;
                    if (toT.magnitude > missileData.seekerMaxRange || Vector3.Angle(transform.forward, toT) > missileData.seekerConeHalfAngleDeg)
                    {
                        currentTarget = null;
                    }
                }
            }

            // Re-acquire original jet if flare burned out or left cone
            if (currentTarget == null && originalIrTarget != null && originalIrTarget.gameObject.activeInHierarchy && originalIrTarget.HeatValue >= missileData.minLockHeat)
            {
                Vector3 toOrig = originalIrTarget.WorldPosition - transform.position;
                if (toOrig.magnitude <= missileData.seekerMaxRange && Vector3.Angle(transform.forward, toOrig) <= missileData.seekerConeHalfAngleDeg)
                {
                    currentTarget = originalIrTarget;
                }
            }

            decoyCheckTimer -= dt;
            if (decoyCheckTimer <= 0f)
            {
                decoyCheckTimer = missileData.flareDecoyCheckInterval;
                CheckFlareDecoy();
            }

            if (age >= ignoreDur && currentTarget != null)
            {
                float distToT = Vector3.Distance(transform.position, currentTarget.WorldPosition);
                if (currentTarget.IsFlare)
                {
                    float airburstR = missileData.flareAirburstRadius > 0f ? missileData.flareAirburstRadius : 15f;
                    if (distToT <= airburstR)
                    {
                        ExplodeOnFlare();
                        return;
                    }
                }
                else if (distToT <= missileData.proximityRadius)
                {
                    Explode();
                    return;
                }
            }

            if (currentTarget != null)
            {
                SteerProportionalNavigation(currentTarget.WorldPosition, currentTarget.Velocity, dt);
            }
        }

        private void UpdateRadarGuidanceAndFuze(float dt, float ignoreDur)
        {
            if (missileData == null || midCourseLost) return;

            bool inMidCourse = datalinkSeeker != null && age < missileData.midCourseDuration;
            if (inMidCourse)
            {
                // Mid-course datalink: player/launcher must maintain radar lock until active seeker takeover
                if (datalinkSeeker == null || !datalinkSeeker.HasLock || datalinkSeeker.LockedTarget != currentRadarTarget)
                {
                    midCourseLost = true;
                    currentRadarTarget = null;
                    ActiveRadarMissiles.Remove(this);
                    return;
                }
            }
            else
            {
                // Active radar seeker takeover
                if (decoyChaff != null)
                {
                    if (!decoyChaff.gameObject.activeInHierarchy ||
                        Vector3.Distance(transform.position, decoyChaff.WorldPosition) > missileData.seekerMaxRange ||
                        Vector3.Angle(transform.forward, decoyChaff.WorldPosition - transform.position) > missileData.seekerConeHalfAngleDeg)
                    {
                        decoyChaff = null;
                    }
                }

                if (decoyChaff == null && currentRadarTarget != null)
                {
                    if (!currentRadarTarget.gameObject.activeInHierarchy)
                    {
                        currentRadarTarget = null;
                    }
                    else
                    {
                        Vector3 toT = currentRadarTarget.WorldPosition - transform.position;
                        if (toT.magnitude > missileData.seekerMaxRange ||
                            Vector3.Angle(transform.forward, toT) > missileData.seekerConeHalfAngleDeg ||
                            !HasClearTerrainLineOfSight(transform.position, currentRadarTarget.WorldPosition, currentRadarTarget.transform.root))
                        {
                            currentRadarTarget = null;
                        }
                    }
                }

                decoyCheckTimer -= dt;
                if (decoyCheckTimer <= 0f)
                {
                    decoyCheckTimer = missileData.chaffDecoyCheckInterval;
                    CheckChaffDecoy();
                }
            }

            if (age >= ignoreDur && decoyChaff == null && currentRadarTarget != null)
            {
                if (Vector3.Distance(transform.position, currentRadarTarget.WorldPosition) <= missileData.proximityRadius)
                {
                    Explode();
                    return;
                }
            }

            if (decoyChaff != null)
            {
                SteerProportionalNavigation(decoyChaff.WorldPosition, decoyChaff.Velocity, dt);
            }
            else if (currentRadarTarget != null)
            {
                SteerProportionalNavigation(currentRadarTarget.WorldPosition, currentRadarTarget.Velocity, dt);
            }
        }

        private void SteerProportionalNavigation(Vector3 targetPos, Vector3 targetVel, float dt)
        {
            if (rb == null) return;
            Vector3 r = targetPos - transform.position;
            float rSq = r.sqrMagnitude;
            if (rSq <= 1f) return;

            Vector3 relVel = targetVel - rb.linearVelocity;
            Vector3 losRate = Vector3.Cross(r, relVel) / rSq;
            float speed = Mathf.Max(rb.linearVelocity.magnitude, 25f);
            Vector3 accelCmd = missileData.pnNavGain * speed * Vector3.Cross(losRate, transform.forward);
            Vector3 desiredDir = (transform.forward * speed + accelCmd * dt + r.normalized * (speed * 0.25f * dt)).normalized;

            float maxStepRad = missileData.maxTurnRateDegPerSec * Mathf.Deg2Rad * dt;
            Vector3 newDir = Vector3.RotateTowards(transform.forward, desiredDir, maxStepRad, 0f);
            Quaternion newRot = Quaternion.LookRotation(newDir);
            transform.rotation = newRot;
            rb.rotation = newRot;
            rb.linearVelocity = newDir * speed;
        }

        private bool IsHostileTeam(Component target)
        {
            if (target == null) return false;
            TeamId t = UnitTeam.GetTeam(target);
            if (shooterTeam == TeamId.Neutral || t == TeamId.Neutral) return false;
            return shooterTeam != t;
        }

        private bool HasClearTerrainLineOfSight(Vector3 origin, Vector3 targetPos, Transform targetRoot)
        {
            if (Physics.Linecast(origin, targetPos, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                Transform hitRoot = hit.transform != null ? hit.transform.root : null;
                if (hitRoot != transform.root && hitRoot != launcherRoot && hitRoot != targetRoot)
                {
                    return false;
                }
            }
            return true;
        }

        private void CheckFlareDecoy()
        {
            if (currentTarget != null && currentTarget.IsFlare) return;

            var sources = HeatSource.ActiveSources;
            float currentHeat = currentTarget != null ? currentTarget.HeatValue : missileData.minLockHeat;
            float coneDeg = missileData.seekerConeHalfAngleDeg;

            HeatSource nearestFlare = null;
            float nearestDist = float.MaxValue;
            float nearestAngle = coneDeg;
            int brightFlareCount = 0;

            for (int i = 0; i < sources.Count; i++)
            {
                HeatSource src = sources[i];
                if (src == null || !src.IsFlare || !src.gameObject.activeInHierarchy) continue;
                if (src.HeatValue <= currentHeat) continue;

                Vector3 toFlare = src.WorldPosition - transform.position;
                float dist = toFlare.magnitude;
                if (dist > missileData.seekerMaxRange || dist < 1f) continue;

                float angle = Vector3.Angle(transform.forward, toFlare);
                if (angle > coneDeg) continue;

                brightFlareCount++;
                if (dist < nearestDist)
                {
                    nearestDist = dist;
                    nearestAngle = angle;
                    nearestFlare = src;
                }
            }

            if (nearestFlare == null) return;

            float angleFactor = 1f - (nearestAngle / Mathf.Max(coneDeg, 1f)) * 0.45f;
            float distFactor = Mathf.Clamp01(1f - nearestDist / 1800f);
            float countBoost = Mathf.Min(0.24f, (brightFlareCount - 1) * 0.06f);

            float targetPenalty = 1f;
            if (currentTarget != null && !currentTarget.IsFlare)
            {
                Vector3 toJet = currentTarget.WorldPosition - transform.position;
                float jetDist = toJet.magnitude;
                float jetAngle = Vector3.Angle(transform.forward, toJet);
                if (jetAngle < 8f) targetPenalty *= 0.65f;
                if (jetDist < 250f) targetPenalty *= 0.6f;
            }

            float chance = Mathf.Clamp01((missileData.flareDecoyBaseChance * angleFactor * (0.5f + 0.5f * distFactor) + countBoost) * targetPenalty);
            if (Random.value <= chance)
            {
                if (currentTarget != null && !currentTarget.IsFlare) originalIrTarget = currentTarget;
                currentTarget = nearestFlare;
                if (!decoyNotified)
                {
                    decoyNotified = true;
                    OnMissileDecoyed?.Invoke();
                }
            }
        }

        private void ExplodeOnFlare()
        {
            if (exploded) return;
            exploded = true;
            launched = false;
            ActiveRadarMissiles.Remove(this);
            ActiveHeatMissiles.Remove(this);
            StopTrails();

            if (!decoyNotified)
            {
                decoyNotified = true;
                OnMissileDecoyed?.Invoke();
            }

            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
            }
            if (ownCollider != null) ownCollider.enabled = false;

            float radius = missileData != null ? missileData.explosionRadius : 70f;
            float optMult = missileData != null ? missileData.optionalAirBurstMultiplier : 0.14f;

            if (VFXPoolManager.Instance != null)
            {
                VFXPoolManager.PlayExplosionForRadius(VfxType.MissileExplosion, transform.position, Quaternion.identity, radius, false, Vector3.up, optMult);
            }

            if (cameraController != null)
            {
                float baseShake = missileData != null ? missileData.cameraShakeIntensity : 0.85f;
                float shakeDuration = missileData != null ? missileData.cameraShakeDuration : 0.35f;
                JetCameraController.TriggerExplosionShake(transform.position, baseShake, shakeDuration * 0.85f, false);
            }

            if (missileData != null && missileData.flarePopClip != null)
            {
                AudioSource.PlayClipAtPoint(missileData.flarePopClip, transform.position, 0.85f);
            }

            gameObject.SetActive(false);
        }

        private void CheckChaffDecoy()
        {
            if (decoyChaff != null) return;
            var clouds = ChaffCloud.ActiveClouds;
            if (clouds.Count == 0) return;

            float coneDeg = missileData.seekerConeHalfAngleDeg;
            float beamingBoost = 1f;
            Vector3 losDir = transform.forward;

            if (currentRadarTarget != null)
            {
                Vector3 toT = currentRadarTarget.WorldPosition - transform.position;
                if (toT.sqrMagnitude > 1f) losDir = toT.normalized;
                Vector3 tgtVel = currentRadarTarget.Velocity;
                if (tgtVel.sqrMagnitude > 25f)
                {
                    float aspectDeg = Vector3.Angle(tgtVel.normalized, losDir);
                    float beamDiff = Mathf.Abs(aspectDeg - missileData.beamingAngleDeg);
                    if (beamDiff <= missileData.beamingToleranceDeg)
                    {
                        beamingBoost = 1.45f;
                    }
                }
            }

            for (int i = 0; i < clouds.Count; i++)
            {
                ChaffCloud cloud = clouds[i];
                if (cloud == null || !cloud.gameObject.activeInHierarchy) continue;

                Vector3 toCloud = cloud.WorldPosition - transform.position;
                float dist = toCloud.magnitude;
                if (dist > missileData.seekerMaxRange || dist < 1f) continue;

                float angleFromLos = Vector3.Angle(losDir, toCloud);
                if (angleFromLos > coneDeg) continue;

                float angleFactor = 1f - (angleFromLos / Mathf.Max(coneDeg, 1f)) * 0.65f;
                float distFactor = Mathf.Clamp01(1f - dist / 3500f);
                float chance = Mathf.Clamp01(missileData.chaffDecoyBaseChance * beamingBoost * angleFactor * (0.4f + 0.6f * distFactor));
                if (Random.value <= chance)
                {
                    decoyChaff = cloud;
                    return;
                }
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!launched || exploded) return;
            float ignoreDur = isRocket
                ? (rocketData != null ? rocketData.ignoreJetDuration : 0.4f)
                : (missileData != null ? missileData.ignoreJetDuration : ignoreJetDuration);
            if (age < ignoreDur && ignoredJetColliders != null)
            {
                for (int i = 0; i < ignoredJetColliders.Length; i++)
                {
                    if (collision.collider == ignoredJetColliders[i]) return;
                }
            }

            if (collision.contactCount > 0)
            {
                ContactPoint cp = collision.GetContact(0);
                collisionContactPoint = cp.point;
                collisionContactNormal = cp.normal;
                hasCollisionContact = true;
            }

            Explode();
        }

        private void Explode()
        {
            if (exploded) return;
            exploded = true;
            ActiveRadarMissiles.Remove(this);
            ActiveHeatMissiles.Remove(this);
            StopTrails();

            float radius = isRocket
                ? (rocketData != null ? rocketData.explosionRadius : 18f)
                : (isBomb
                    ? (loadoutData != null ? loadoutData.bombExplosionRadius : 210f)
                    : (missileData != null ? missileData.explosionRadius : 70f));
            float energy = overrideExplosionEnergy > 0f
                ? overrideExplosionEnergy
                : (isRocket
                    ? (rocketData != null ? rocketData.explosionEnergy : 180f)
                    : (isBomb
                        ? (loadoutData != null ? loadoutData.bombExplosionEnergy : 600f)
                        : (missileData != null ? missileData.explosionEnergy : impactEnergy)));
            float innerKillRadius = isBomb
                ? radius * (loadoutData != null ? loadoutData.bombInnerKillRadiusFraction : 0.4f)
                : 0f;

            float splashRadius = Mathf.Max(radius, isBomb ? 25f : 12f);
            SplashDamageUtility.ApplySplash(
                transform.position,
                splashRadius,
                energy,
                innerKillRadius,
                gameObject,
                damageSourceReason,
                damageSourceObject,
                shooterTeam);

            if (isBomb)
            {
                float visScale = loadoutData != null ? loadoutData.optionalBombVisualMultiplier : 1f;
                float shakeIntensity = (loadoutData != null ? loadoutData.bombCameraShakeIntensity : 3.5f) * visScale;
                float shakeDuration = loadoutData != null ? loadoutData.bombCameraShakeDuration : 0.85f;
                JetCameraController.TriggerExplosionShake(transform.position, shakeIntensity, shakeDuration, true);
            }
            else
            {
                float visScale = missileData != null ? missileData.optionalVisualMultiplier : 1f;
                float shakeIntensity = (missileData != null ? missileData.cameraShakeIntensity : 0.85f) * visScale;
                float shakeDuration = missileData != null ? missileData.cameraShakeDuration : 0.35f;
                JetCameraController.TriggerExplosionShake(transform.position, shakeIntensity, shakeDuration, false);
            }

            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
            }
            if (ownCollider != null) ownCollider.enabled = false;

            if (VFXPoolManager.Instance != null)
            {
                VfxType fxType = isBomb ? VfxType.BombExplosion : VfxType.MissileExplosion;
                float optMult = isBomb
                    ? (loadoutData != null ? loadoutData.optionalBombVisualMultiplier : 1f)
                    : (missileData != null ? missileData.optionalVisualMultiplier : 1f);
                Vector3 fxPos = hasCollisionContact ? collisionContactPoint : transform.position;
                Vector3 fxNormal = hasCollisionContact ? collisionContactNormal : Vector3.up;
                bool isGround = Physics.Raycast(fxPos + Vector3.up * 5f, Vector3.down, out RaycastHit gHit, 20f, ~0, QueryTriggerInteraction.Ignore);
                if (isGround && !hasCollisionContact)
                {
                    fxPos = gHit.point;
                    fxNormal = gHit.normal;
                }
                Terrain terrain = Terrain.activeTerrain;
                if (terrain != null)
                {
                    float terrainY = terrain.SampleHeight(fxPos) + terrain.transform.position.y;
                    if (fxPos.y < terrainY + 0.15f)
                    {
                        fxPos.y = terrainY + 0.15f;
                        isGround = true;
                    }
                }
                VFXPoolManager.PlayExplosionForRadius(fxType, fxPos, Quaternion.identity, radius, isGround, fxNormal, optMult);
            }

            if (explosionVisual != null)
            {
                if (VFXPoolManager.Instance != null)
                {
                    explosionVisual.SetActive(false);
                    gameObject.SetActive(false);
                }
                else
                {
                    explosionVisual.transform.position = transform.position;
                    float visualScale = isBomb ? radius * 0.65f : radius * 0.45f;
                    explosionVisual.transform.localScale = Vector3.one * visualScale;
                    explosionVisual.SetActive(true);
                    explosionTimer = isBomb ? 0.65f : 0.35f;
                }
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        private void StopTrails()
        {
            if (fireTrail != null) fireTrail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (smokeTrail != null) smokeTrail.emitting = false;
        }

        private void SetJetCollisionIgnored(bool ignore)
        {
            if (ownCollider == null || ignoredJetColliders == null) return;
            for (int i = 0; i < ignoredJetColliders.Length; i++)
            {
                if (ignoredJetColliders[i] != null && ignoredJetColliders[i] != ownCollider)
                {
                    Physics.IgnoreCollision(ownCollider, ignoredJetColliders[i], ignore);
                }
            }
        }
    }
}
