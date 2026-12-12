using UnityEngine;
using JetCombat.Weapons;
using JetCombat.Flight;

namespace JetCombat.Enemies
{
    /// Reusable ground vehicle layer. It owns only vehicle behaviour; targeting, damage and
    /// ordnance remain the existing GroundTarget and OrdnanceProjectile systems.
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
        private OrdnanceProjectile[] missilePool;
        private Collider[] ownColliders;
        private int missileCursor;
        private float missileTimer;
        private int waypoint;
        private bool wasDestroyed;
        private Renderer[] renderers;
        private GameObject smokeInstance;
        private GameObject fireInstance;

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
            ownColliders = GetComponentsInChildren<Collider>(true);
            renderers = GetComponentsInChildren<Renderer>(true);
            if (wheels == null || wheels.Length == 0)
            {
                Transform[] all = GetComponentsInChildren<Transform>(true);
                int count = 0; for (int i = 0; i < all.Length; i++) if (all[i].name.StartsWith("Wheel_") || all[i].name.Contains("Wheel_")) count++;
                wheels = new Transform[count]; int wi = 0;
                for (int i = 0; i < all.Length; i++) if (all[i].name.StartsWith("Wheel_") || all[i].name.Contains("Wheel_")) wheels[wi++] = all[i];
            }
            AddNamedCollider("Body");
            AddNamedCollider("Turret");
            if (data.role == GroundEnemyVehicleRole.Stryker) BuildMissilePool();
        }

        private void OnEnable()
        {
            if (data != null && groundTarget != null) groundTarget.ResetTarget();
            ResolvePlayer();
        }

        private void OnDisable()
        {
            if (IsRadar) RadarNetworkActive = false;
            if (RadarPlayerDetected && IsRadar) RadarPlayerDetected = false;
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
            for (int i = 0; i < all.Length; i++) if (all[i].name == a || (!string.IsNullOrEmpty(b) && all[i].name == b)) return all[i];
            return null;
        }

        private void ResolvePlayer()
        {
            FlightController jet = FindFirstObjectByType<FlightController>();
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
                return;
            }
            if (player == null) ResolvePlayer();
            if (data.role == GroundEnemyVehicleRole.Radar) UpdateRadar();
            else if (data.role == GroundEnemyVehicleRole.Gun) UpdateGun();
            else UpdateSam();
            UpdatePatrol();
            float healthRatio = groundTarget.Health / Mathf.Max(1f, data.maxHealth);
            if (healthRatio < 0.3f && smokeInstance == null) SpawnDamageEffects();
        }

        private void UpdateRadar()
        {
            if (antenna != null) antenna.Rotate(0f, data.antennaDegreesPerSecond * Time.deltaTime, 0f, Space.Self);
            RadarNetworkActive = true;
            RadarPlayerDetected = player != null && IsInRangeAndVisible(data.detectionRange);
        }

        private void UpdateGun()
        {
            if (player == null || gun == null || !IsInRangeAndVisible(data.gunRange)) return;
            AimAt(gun, player.position, data.gunDegreesPerSecond);
            // CannonController is intentionally configured on the prefab; this only drives it.
            CannonController cannon = GetComponent<CannonController>();
            if (cannon != null) cannon.SetFiring(true);
        }

        private void UpdateSam()
        {
            if (player == null || turret == null || !IsInRangeAndVisible(data.samRange)) return;
            AimAt(turret, player.position, data.gunDegreesPerSecond);
            if (launcher != null) AimAt(launcher, player.position, data.gunDegreesPerSecond);
            missileTimer -= Time.deltaTime;
            if (missileTimer <= 0f) FireMissile();
        }

        private bool IsInRangeAndVisible(float range)
        {
            if (player == null || (player.position - transform.position).sqrMagnitude > range * range) return false;
            Vector3 origin = missilePoint != null ? missilePoint.position : transform.position + Vector3.up;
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
            ownColliders = GetComponentsInChildren<Collider>(true);
        }

        private void FireMissile()
        {
            MissileData missile = data.samMissileMode == GroundSamMissileMode.RadarWhenDetected && RadarPlayerDetected && data.radarMissile != null ? data.radarMissile : data.heatMissile;
            if (missile == null || missilePool == null || player == null) return;
            OrdnanceProjectile p = missilePool[missileCursor]; missileCursor = (missileCursor + 1) % missilePool.Length;
            Transform spawn = missilePoint != null ? missilePoint : transform;
            p.gameObject.SetActive(true);
            p.LaunchFromAi(spawn.position, Quaternion.LookRotation((player.position - spawn.position).normalized), Vector3.zero, ownColliders, missile, playerHeat, playerRadar, name);
            missileTimer = data.missileCooldown;
        }

        private void UpdatePatrol()
        {
            if (patrolWaypoints == null || patrolWaypoints.Length == 0 || data.patrolSpeed <= 0f) return;
            Transform target = patrolWaypoints[waypoint];
            Vector3 delta = target.position - transform.position;
            if (delta.sqrMagnitude < 4f) waypoint = (waypoint + 1) % patrolWaypoints.Length;
            else transform.position += delta.normalized * data.patrolSpeed * Time.deltaTime;
            float spin = data.patrolSpeed / Mathf.Max(0.05f, data.wheelRadius) * Mathf.Rad2Deg * Time.deltaTime;
            for (int i = 0; i < wheels.Length; i++) if (wheels[i] != null) wheels[i].Rotate(spin, 0f, 0f, Space.Self);
        }

        private void AddNamedCollider(string partName)
        {
            Transform part = FindPart(partName);
            if (part != null && part.GetComponent<Collider>() == null) part.gameObject.AddComponent<BoxCollider>();
        }

        private void SpawnDamageEffects()
        {
            if (data.smokePrefab != null) smokeInstance = Instantiate(data.smokePrefab, transform.position + Vector3.up, Quaternion.identity, transform);
            if (data.firePrefab != null) fireInstance = Instantiate(data.firePrefab, transform.position + Vector3.up, Quaternion.identity, transform);
        }

        private void OnDestroyed()
        {
            wasDestroyed = true;
            if (IsRadar) { RadarNetworkActive = false; RadarPlayerDetected = false; }
            if (antenna != null) antenna.SetParent(null, true);
            if (data.explosionPrefab != null) Instantiate(data.explosionPrefab, transform.position, Quaternion.identity);
            if (data.burntWreckMaterial != null)
            {
                for (int i = 0; i < renderers.Length; i++) if (renderers[i] != null) renderers[i].sharedMaterial = data.burntWreckMaterial;
            }
            Invoke(nameof(DisableWreck), 30f);
        }

        private void DisableWreck() => gameObject.SetActive(false);
    }
}
