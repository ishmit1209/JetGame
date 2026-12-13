using UnityEngine;
using JetCombat.Weapons;
using JetCombat.Flight;

namespace JetCombat.Enemies
{
    /// <summary>
    /// Reusable ground vehicle layer (Radar, Gun, Stryker SAM).
    /// Zero per-frame allocations; pools missiles, damage/explosion VFX, and 30s burnt wrecks.
    /// </summary>
    public sealed class GroundEnemyVehicle : MonoBehaviour
    {
        public static bool RadarPlayerDetected { get; private set; }
        public static bool RadarNetworkActive { get; private set; }
        public static string RadarWarning => RadarPlayerDetected ? "RADAR" : string.Empty;

        [SerializeField] private GroundEnemyVehicleData data;
        [SerializeField] private GroundTarget groundTarget;
        [SerializeField] private Transform antenna, gun, muzzle, turret, launcher, missilePoint;
        [SerializeField] private Transform[] patrolWaypoints;
        [SerializeField] private Transform[] wheels;

        private Transform player;
        private HeatSource playerHeat;
        private RadarTarget playerRadar;
        private Rigidbody body;
        private CannonController cannon;
        private OrdnanceProjectile[] missilePool;
        private Collider[] ownColliders;
        private Renderer[] renderers;
        private Material[][] originalMaterials;
        private Material fallbackBurntMat;

        private GameObject smokeInstance;
        private GameObject fireInstance;
        private GameObject explosionInstance;

        private Transform antennaOriginalParent;
        private Vector3 antennaOriginalLocalPos;
        private Quaternion antennaOriginalLocalRot;

        private int missileCursor;
        private float missileTimer;
        private float burstTimer;
        private bool burstFiring;
        private int waypoint;
        private bool wasDestroyed;
        private float wreckDisableTimer;

        public GroundEnemyVehicleData Data => data;
        public GroundTarget Target => groundTarget;
        public bool IsRadar => data != null && data.role == GroundEnemyVehicleRole.Radar;
        public bool IsRadarDetecting => IsRadar && RadarPlayerDetected;
        public float DetectionRange => data != null ? data.detectionRange : 4000f;

        private void Awake()
        {
            if (data == null) return;
            groundTarget = groundTarget != null ? groundTarget : GetComponent<GroundTarget>();
            if (groundTarget == null) groundTarget = gameObject.AddComponent<GroundTarget>();
            groundTarget.ConfigureTarget(true, 85f, 1.4f, data.maxHealth);

            body = GetComponent<Rigidbody>();
            if (body == null) body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = true;

            ResolveParts();
            if (antenna != null)
            {
                antennaOriginalParent = antenna.parent;
                antennaOriginalLocalPos = antenna.localPosition;
                antennaOriginalLocalRot = antenna.localRotation;
            }

            if (wheels == null || wheels.Length == 0)
            {
                Transform[] all = GetComponentsInChildren<Transform>(true);
                int count = 0;
                for (int i = 0; i < all.Length; i++)
                    if (all[i].name.StartsWith("Wheel_") || all[i].name.Contains("Wheel_")) count++;
                wheels = new Transform[count];
                int wi = 0;
                for (int i = 0; i < all.Length; i++)
                    if (all[i].name.StartsWith("Wheel_") || all[i].name.Contains("Wheel_")) wheels[wi++] = all[i];
            }

            AddNamedCollider("Body");
            AddNamedCollider("Turret");
            ownColliders = GetComponentsInChildren<Collider>(true);
            renderers = GetComponentsInChildren<Renderer>(true);
            CacheOriginalMaterials();

            cannon = GetComponent<CannonController>();
            if (data.role == GroundEnemyVehicleRole.Stryker) BuildMissilePool();
            PrewarmDamageVfx();
        }

        private void OnEnable()
        {
            if (data != null && groundTarget != null) groundTarget.ResetTarget();
            ResolvePlayer();
        }

        private void OnDisable()
        {
            if (cannon != null) cannon.SetFiring(false);
            if (IsRadar)
            {
                RadarNetworkActive = false;
                RadarPlayerDetected = false;
            }
        }

        public void ResetVehicle()
        {
            wasDestroyed = false;
            wreckDisableTimer = 0f;
            missileTimer = 1.5f;
            burstTimer = 0f;
            burstFiring = false;
            if (cannon != null) cannon.SetFiring(false);

            if (antenna != null && antennaOriginalParent != null)
            {
                antenna.SetParent(antennaOriginalParent, false);
                antenna.localPosition = antennaOriginalLocalPos;
                antenna.localRotation = antennaOriginalLocalRot;
            }

            RestoreOriginalMaterials();
            if (smokeInstance != null) smokeInstance.SetActive(false);
            if (fireInstance != null) fireInstance.SetActive(false);
            if (explosionInstance != null) explosionInstance.SetActive(false);

            gameObject.SetActive(true);
            if (groundTarget != null) groundTarget.ResetTarget();
        }

        private void ResolveParts()
        {
            antenna = antenna != null ? antenna : FindPart("Antenna", "JeepRadar_Antenna");
            gun = gun != null ? gun : FindPart("Gun", "JeepGun_Gun");
            muzzle = muzzle != null ? muzzle : FindPart("Muzzle");
            turret = turret != null ? turret : FindPart("Turret", "Stryker_Turret");
            launcher = launcher != null ? launcher : FindPart("Launcher", "Stryker_Launcher");
            missilePoint = missilePoint != null ? missilePoint : FindPart("MissilePoint");
        }

        private Transform FindPart(string a, string b = null)
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
                if (all[i].name == a || (!string.IsNullOrEmpty(b) && all[i].name == b)) return all[i];
            return null;
        }

        private void ResolvePlayer()
        {
            FlightController jet = FindAnyObjectByType<FlightController>();
            player = jet != null ? jet.transform : null;
            playerHeat = player != null ? player.GetComponentInChildren<HeatSource>() : null;
            playerRadar = player != null ? player.GetComponentInChildren<RadarTarget>() : null;
        }

        private void Update()
        {
            if (data == null || groundTarget == null) return;

            if (groundTarget.IsDestroyed)
            {
                if (!wasDestroyed) OnDestroyed();
                if (wreckDisableTimer > 0f)
                {
                    wreckDisableTimer -= Time.deltaTime;
                    if (wreckDisableTimer <= 0f) gameObject.SetActive(false);
                }
                return;
            }

            if (player == null) ResolvePlayer();

            if (AiCombatController.SuppressAllCombat)
            {
                if (cannon != null) cannon.SetFiring(false);
                if (IsRadar) RadarPlayerDetected = false;
                return;
            }

            if (data.role == GroundEnemyVehicleRole.Radar) UpdateRadar();
            else if (data.role == GroundEnemyVehicleRole.Gun) UpdateGun();
            else UpdateSam();

            UpdatePatrol();
            float healthRatio = groundTarget.Health / Mathf.Max(1f, data.maxHealth);
            if (healthRatio < 0.3f) ShowDamageVfx();
        }

        private void UpdateRadar()
        {
            if (antenna != null) antenna.Rotate(0f, data.antennaDegreesPerSecond * Time.deltaTime, 0f, Space.Self);
            RadarNetworkActive = true;
            RadarPlayerDetected = player != null && IsInRangeAndVisible(data.detectionRange);
        }

        private void UpdateGun()
        {
            float effectiveRange = data.gunRange + (RadarPlayerDetected ? data.radarLockRangeBonus * 0.25f : 0f);
            bool canEngage = player != null && gun != null && IsInRangeAndVisible(effectiveRange);
            if (!canEngage)
            {
                burstFiring = false;
                burstTimer = 0f;
                if (cannon != null) cannon.SetFiring(false);
                return;
            }

            AimAt(gun, player.position, data.gunDegreesPerSecond);
            burstTimer -= Time.deltaTime;
            if (burstTimer <= 0f)
            {
                burstFiring = !burstFiring;
                burstTimer = burstFiring ? data.gunBurstDuration : data.gunBurstCooldown;
            }
            if (cannon != null) cannon.SetFiring(burstFiring);
        }

        private void UpdateSam()
        {
            float effectiveRange = data.samRange + (RadarPlayerDetected ? data.radarLockRangeBonus : 0f);
            if (player == null || turret == null || !IsInRangeAndVisible(effectiveRange)) return;

            Vector3 flatTarget = new Vector3(player.position.x, turret.position.y, player.position.z);
            AimAt(turret, flatTarget, data.gunDegreesPerSecond);
            if (launcher != null) AimAt(launcher, player.position, data.gunDegreesPerSecond);

            missileTimer -= Time.deltaTime;
            if (missileTimer <= 0f) FireMissile();
        }

        private bool IsInRangeAndVisible(float range)
        {
            if (player == null || (player.position - transform.position).sqrMagnitude > range * range) return false;
            Vector3 origin = missilePoint != null ? missilePoint.position : (muzzle != null ? muzzle.position : transform.position + Vector3.up * 2f);
            return !Physics.Linecast(origin, player.position, out RaycastHit hit) || hit.transform == player || hit.transform.IsChildOf(player);
        }

        private void AimAt(Transform part, Vector3 target, float speed)
        {
            Vector3 direction = target - part.position;
            if (direction.sqrMagnitude < 0.001f) return;
            part.rotation = Quaternion.RotateTowards(part.rotation, Quaternion.LookRotation(direction.normalized, Vector3.up), speed * Time.deltaTime);
        }

        private void BuildMissilePool()
        {
            int count = Mathf.Max(1, data.missileCount);
            missilePool = new OrdnanceProjectile[count];
            for (int i = 0; i < count; i++)
            {
                GameObject go = new GameObject($"{name}_Missile_{i}");
                go.transform.SetParent(transform, false);
                OrdnanceProjectile projectile = go.AddComponent<OrdnanceProjectile>();
                go.SetActive(false);
                missilePool[i] = projectile;
            }
        }

        private void FireMissile()
        {
            MissileData missile = data.samMissileMode == GroundSamMissileMode.RadarWhenDetected && RadarPlayerDetected && data.radarMissile != null
                ? data.radarMissile
                : data.heatMissile;
            if (missile == null || missilePool == null || player == null) return;

            OrdnanceProjectile p = missilePool[missileCursor];
            missileCursor = (missileCursor + 1) % missilePool.Length;
            Transform spawn = missilePoint != null ? missilePoint : transform;
            p.gameObject.SetActive(true);
            p.LaunchFromAi(spawn.position, Quaternion.LookRotation((player.position - spawn.position).normalized), Vector3.zero, ownColliders, missile, playerHeat, playerRadar, name);
            missileTimer = data.missileCooldown;
        }

        private void UpdatePatrol()
        {
            if (patrolWaypoints == null || patrolWaypoints.Length == 0 || data.patrolSpeed <= 0f) return;
            Transform target = patrolWaypoints[waypoint];
            if (target == null) return;
            Vector3 delta = target.position - transform.position;
            if (delta.sqrMagnitude < 4f) waypoint = (waypoint + 1) % patrolWaypoints.Length;
            else transform.position += delta.normalized * data.patrolSpeed * Time.deltaTime;
            float spin = data.patrolSpeed / Mathf.Max(0.05f, data.wheelRadius) * Mathf.Rad2Deg * Time.deltaTime;
            for (int i = 0; i < wheels.Length; i++) if (wheels[i] != null) wheels[i].Rotate(spin, 0f, 0f, Space.Self);
        }

        private void AddNamedCollider(string partName)
        {
            Transform part = FindPart(partName, $"{name}_{partName}");
            if (part == null)
            {
                Transform[] all = GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].name.EndsWith("_" + partName)) { part = all[i]; break; }
                }
            }
            if (part != null && part.GetComponent<Collider>() == null) part.gameObject.AddComponent<BoxCollider>();
        }

        private void PrewarmDamageVfx()
        {
            if (data.smokePrefab != null)
            {
                smokeInstance = Instantiate(data.smokePrefab, transform.position + Vector3.up * 1.5f, Quaternion.identity, transform);
                smokeInstance.SetActive(false);
            }
            if (data.firePrefab != null)
            {
                fireInstance = Instantiate(data.firePrefab, transform.position + Vector3.up * 1.5f, Quaternion.identity, transform);
                fireInstance.SetActive(false);
            }
            if (data.explosionPrefab != null)
            {
                explosionInstance = Instantiate(data.explosionPrefab, transform.position + Vector3.up, Quaternion.identity, transform);
                explosionInstance.SetActive(false);
            }
        }

        private void ShowDamageVfx()
        {
            if (smokeInstance != null && !smokeInstance.activeSelf) smokeInstance.SetActive(true);
            if (fireInstance != null && !fireInstance.activeSelf) fireInstance.SetActive(true);
        }

        private void CacheOriginalMaterials()
        {
            if (renderers == null) return;
            originalMaterials = new Material[renderers.Length][];
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null) originalMaterials[i] = renderers[i].sharedMaterials;
            }
        }

        private void RestoreOriginalMaterials()
        {
            if (renderers == null || originalMaterials == null) return;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && originalMaterials[i] != null) renderers[i].sharedMaterials = originalMaterials[i];
            }
        }

        private void OnDestroyed()
        {
            wasDestroyed = true;
            if (cannon != null) cannon.SetFiring(false);
            if (IsRadar) { RadarNetworkActive = false; RadarPlayerDetected = false; }
            if (antenna != null) antenna.SetParent(null, true);
            if (explosionInstance != null)
            {
                explosionInstance.transform.position = transform.position + Vector3.up;
                explosionInstance.SetActive(true);
            }
            ShowDamageVfx();

            Material burnt = data.burntWreckMaterial;
            if (burnt == null)
            {
                if (fallbackBurntMat == null)
                {
                    Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
                    fallbackBurntMat = new Material(lit) { name = "Runtime_BurntWreck_URP", color = new Color(0.12f, 0.12f, 0.13f, 1f) };
                }
                burnt = fallbackBurntMat;
            }

            if (renderers != null)
            {
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] != null && !(renderers[i] is ParticleSystemRenderer))
                    {
                        renderers[i].sharedMaterial = burnt;
                    }
                }
            }

            wreckDisableTimer = 30f;
        }
    }
}
