using UnityEngine;
using UnityEngine.InputSystem;
using JetCombat.Weapons;
using JetCombat.Flight;
using JetCombat.Missions;
using JetCombat.Settings;
using JetCombat.VFX;

namespace JetCombat.Enemies
{
    /// <summary>
    /// Reusable ground vehicle layer (Radar, Gun, Stryker SAM).
    /// Prefab root stays unrotated (+Z forward, +Y up); FBX sits under a "Visual" child (-90 X).
    /// Zero per-frame allocations; pools missiles, damage/explosion VFX, and 30s burnt wrecks.
    /// </summary>
    public sealed class GroundEnemyVehicle : MonoBehaviour
    {
        public static bool RadarPlayerDetected { get; private set; }
        public static bool HeatPlayerLocking { get; private set; }
        private static int heatLockFrame = -1;
        private static int heatLockCountThisFrame;
        public static bool RadarNetworkActive { get; private set; }
        public static string RadarWarning => RadarPlayerDetected ? "RADAR" : string.Empty;
        public static bool DebugLoggingEnabled { get; private set; }
        public static readonly System.Collections.Generic.List<GroundEnemyVehicle> ActiveVehicles = new System.Collections.Generic.List<GroundEnemyVehicle>(32);

        [SerializeField] private GroundEnemyVehicleData data;
        [SerializeField] private GroundTarget groundTarget;
        [SerializeField] private bool enemiesHostileInFreeFly = false;
        [SerializeField] private Transform antenna, gun, muzzle, turret, launcher, missilePoint;
        [SerializeField] private Transform[] patrolWaypoints;
        [SerializeField] private Transform[] wheels;

        private Transform player;
        private FlightController playerFlight;
        private Rigidbody playerRb;
        private HeatSource playerHeat;
        private RadarTarget playerRadar;
        private Rigidbody body;
        private CannonController cannon;
        private OrdnanceProjectile[] missilePool;
        private Collider[] ownColliders;
        private readonly RaycastHit[] losHits = new RaycastHit[16];
        private Renderer[] renderers;
        private Material[][] originalMaterials;
        private Material fallbackBurntMat;
        private int cookOffRemaining;
        private float cookOffTimer;

        private struct TossedPart
        {
            public Transform part;
            public Transform origParent;
            public Vector3 origPos;
            public Quaternion origRot;
            public Rigidbody rb;
            public Collider col;
        }
        private TossedPart[] tossedParts;

        private struct WeaponSlotRuntime
        {
            public float cooldownTimer;
            public float lockTimer;
            public int ammoRemaining;
            public float reloadTimer;
            public Transform launchPoint;
        }
        private WeaponSlotRuntime[] slotStates;

        private GameObject smokeInstance;
        private GameObject fireInstance;
        private GameObject explosionInstance;

        private Transform antennaOriginalParent;
        private Vector3 antennaOriginalLocalPos;
        private Quaternion antennaOriginalLocalRot;

        private int missileCursor;
        private float missileTimer;
        private float burstTimer;
        private float reactionTimer;
        private Vector3 aimedLeadPoint;
        private bool burstFiring;
        private int waypoint;
        private bool wasDestroyed;
        private float wreckDisableTimer;
        private float debugLogTimer;
        private string lastDebugReason = "idle";
        private string lastLosBlocker = "clear";
        private bool lastLosClear;
        private bool lastChoseToFire;
        private float elevationHoldTimer;
        private bool lastElevationAllowed;
        private float aiScanTimer;
        private float lastLosDistCached = -1f;

        public GroundEnemyVehicleData Data => data;
        public GroundTarget Target => groundTarget;
        public bool IsRadar => data != null && data.role == GroundEnemyVehicleRole.Radar;
        public bool IsRadarDetecting => IsRadar && RadarPlayerDetected;
        public float DetectionRange => data != null ? data.detectionRange : 4000f;

        private void Awake()
        {
            if (data == null) return;
            transform.localScale = Vector3.one * Mathf.Max(0.5f, data.visualScale);
            groundTarget = groundTarget != null ? groundTarget : GetComponent<GroundTarget>();
            if (groundTarget == null) groundTarget = gameObject.AddComponent<GroundTarget>();
            groundTarget.SetSuppressDestroyExplosion(true);
            string dName = !string.IsNullOrEmpty(data.displayName)
                ? data.displayName
                : (data.role == GroundEnemyVehicleRole.Stryker ? "SAM Launcher" : (data.role == GroundEnemyVehicleRole.Gun ? "AA Gun Jeep" : "Radar Vehicle"));
            float armorMult = data.cannonArmorMultiplier > 0f
                ? data.cannonArmorMultiplier
                : (data.role == GroundEnemyVehicleRole.Stryker ? 0.25f : 0.85f);
            groundTarget.ConfigureTarget(true, 85f, 1.4f, data.maxHealth, null, dName, data.scoreValue, armorMult);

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

            AddNamedCollider("Body", Mathf.Max(1f, data.hitToleranceMultiplier));
            AddNamedCollider("Turret", Mathf.Max(1f, data.hitToleranceMultiplier));
            ownColliders = GetComponentsInChildren<Collider>(true);
            renderers = GetComponentsInChildren<Renderer>(true);
            CacheOriginalMaterials();

            cannon = GetComponent<CannonController>();
            if (cannon != null) cannon.SetDamageSource("AI gun", name);
            InitWeaponSlots();
            if (HasMissileCapability()) BuildMissilePool();
            PrewarmDamageVfx();
        }

        private void OnEnable()
        {
            if (!ActiveVehicles.Contains(this)) ActiveVehicles.Add(this);
            aiScanTimer = (ActiveVehicles.Count % 8) * 0.015f;
            if (data != null && groundTarget != null) groundTarget.ResetTarget();
            ResolvePlayer();
        }

        private void OnDisable()
        {
            ActiveVehicles.Remove(this);
            if (cannon != null)
            {
                cannon.SetFiring(false);
                cannon.ResetAmmo();
            }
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
            if (cannon != null)
            {
                cannon.SetFiring(false);
                cannon.ResetAmmo();
            }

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
            VFXPoolManager.ReleasePersistentFiresOn(transform);
            cookOffRemaining = 0;
            RestoreTossedParts();
            ResetWeaponSlots();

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

        private string iffRejectLog = string.Empty;

        private void ResolvePlayer()
        {
            iffRejectLog = string.Empty;
            TeamId myTeam = UnitTeam.GetTeam(this);
            FlightController[] jets = FindObjectsByType<FlightController>();
            FlightController chosen = null;
            for (int i = 0; i < jets.Length; i++)
            {
                FlightController j = jets[i];
                if (j == null) continue;
                if (!UnitTeam.AreHostile(this, j))
                {
                    iffRejectLog = $"team {myTeam} rejected target {j.name}";
                    continue;
                }
                if (j.GetComponent<AiJetPilot>() != null)
                {
                    iffRejectLog = $"team {myTeam} rejected target {j.name}";
                    continue;
                }
                chosen = j;
                break;
            }

            playerFlight = chosen;
            player = chosen != null ? chosen.transform : null;
            playerRb = player != null ? player.GetComponent<Rigidbody>() : null;
            playerHeat = player != null ? player.GetComponentInChildren<HeatSource>() : null;
            if (player != null && playerHeat == null)
            {
                playerHeat = player.gameObject.AddComponent<HeatSource>();
                playerHeat.Configure(100f, false);
            }
            playerRadar = player != null ? player.GetComponentInChildren<RadarTarget>() : null;
        }

        private void Update()
        {
            if (IsRadar && Keyboard.current != null && Keyboard.current.f10Key.wasPressedThisFrame)
            {
                DebugLoggingEnabled = !DebugLoggingEnabled;
                Debug.Log($"[GroundEnemyDebug] F10 debug logging = {DebugLoggingEnabled}");
            }

            if (data == null || groundTarget == null) return;

            if (groundTarget.IsDestroyed)
            {
                if (!wasDestroyed) OnDestroyed();
                if (cookOffRemaining > 0)
                {
                    cookOffTimer -= Time.deltaTime;
                    if (cookOffTimer <= 0f)
                    {
                        cookOffRemaining--;
                        cookOffTimer = Random.Range(2f, 10f);
                        if (VFXPoolManager.Instance != null)
                        {
                            Vector3 off = new Vector3(Random.Range(-1.5f, 1.5f), 0.8f, Random.Range(-1.5f, 1.5f));
                            VFXPoolManager.PlayExplosionForRadius(VfxType.VehicleExplosion, transform.position + off, Quaternion.identity, data.secondaryExplosionRadius, true, transform.up);
                        }
                    }
                }
                if (wreckDisableTimer > 0f)
                {
                    wreckDisableTimer -= Time.deltaTime;
                    if (wreckDisableTimer <= 0f) gameObject.SetActive(false);
                }
                return;
            }

            if (Time.frameCount != heatLockFrame)
            {
                HeatPlayerLocking = heatLockCountThisFrame > 0;
                heatLockFrame = Time.frameCount;
                heatLockCountThisFrame = 0;
            }
            if (player == null) ResolvePlayer();

            // Sleep beyond 6 km from the player to save CPU
            if (player != null && (transform.position - player.position).sqrMagnitude > 36000000f)
            {
                if (cannon != null) cannon.SetFiring(false);
                if (IsRadar) RadarPlayerDetected = false;
                lastDebugReason = "Sleep (>6km)";
                return;
            }

            aiScanTimer -= Time.deltaTime;
            bool runScanThisFrame = aiScanTimer <= 0f;
            if (runScanThisFrame)
            {
                aiScanTimer = 0.125f; // ~8 Hz staggered scan
                UpdateElevationMasking();
            }

            MissionState modeState = MissionManager.LiveState;
            bool isHostile = modeState == MissionState.Active;

            if (!isHostile)
            {
                lastChoseToFire = false;
                if (cannon != null) cannon.SetFiring(false);
                if (IsRadar) RadarPlayerDetected = false;
                if (DebugLoggingEnabled) IsInRangeAndVisible(DetectionRange);
                lastDebugReason = $"{MissionManager.LiveModeLabel} idle";
                TickDebugLog();
                return;
            }

            if (data.role == GroundEnemyVehicleRole.Radar)
            {
                UpdateRadar();
            }
            else if (data.weapons != null && data.weapons.Length > 0)
            {
                UpdateDataDrivenWeapons();
            }
            else if (data.role == GroundEnemyVehicleRole.Gun)
            {
                UpdateGun();
            }
            else
            {
                UpdateSam();
            }

            UpdatePatrol();
            float healthRatio = groundTarget.Health / Mathf.Max(1f, data.maxHealth);
            if (healthRatio < 0.3f) ShowDamageVfx();

            TickDebugLog();
        }

        private void TickDebugLog()
        {
            if (!DebugLoggingEnabled) return;
            debugLogTimer -= Time.deltaTime;
            if (debugLogTimer > 0f) return;
            debugLogTimer = 1f;

            float dist = player != null ? Vector3.Distance(transform.position, player.position) : -1f;
            float cd = data.role == GroundEnemyVehicleRole.Stryker ? missileTimer : burstTimer;
            Debug.Log($"[GroundEnemy:{name}] mode={MissionManager.LiveModeLabel} role={data.role} dist={dist:0}m detRange={data.detectionRange:0}m los={lastLosClear}({lastLosBlocker}) radarDet={RadarPlayerDetected} fire={lastChoseToFire} cd={cd:0.0}s state={lastDebugReason}");
        }

        private void UpdateRadar()
        {
            // Under -90 X Visual parent, local +Z is world UP
            if (antenna != null) antenna.Rotate(0f, 0f, data.antennaDegreesPerSecond * Time.deltaTime, Space.Self);
            RadarNetworkActive = true;
            lastChoseToFire = false;
            if (player == null || playerRadar == null)
            {
                RadarPlayerDetected = false;
                lastDebugReason = "No player";
                return;
            }
            if (!lastElevationAllowed)
            {
                RadarPlayerDetected = false;
                lastDebugReason = "Below elev mask";
                return;
            }
            bool vis = RadarDetectionUtility.EvaluateVisibility(this, transform.forward, data.detectionRange, 180f, playerRadar, out _, out string reason);
            RadarPlayerDetected = vis;
            lastLosClear = vis;
            lastLosBlocker = reason;
            lastDebugReason = vis ? "Radar sees player" : $"Radar blocked ({reason})";
            if (AiJetPilot.DebugDrawEnabled)
            {
                Debug.DrawLine(transform.position + Vector3.up * 4f, player.position, vis ? Color.green : Color.red);
            }
        }

        private void UpdateGun(float rangeOverride = -1f)
        {
            float baseRange = rangeOverride > 0f ? rangeOverride : data.gunRange;
            float effectiveRange = baseRange + (RadarPlayerDetected ? data.radarLockRangeBonus * 0.25f : 0f);
            bool canEngage = player != null && gun != null && IsInRangeAndVisible(effectiveRange);
            if (!canEngage)
            {
                burstFiring = false;
                burstTimer = 0f;
                reactionTimer = 0f;
                lastChoseToFire = false;
                if (cannon != null) cannon.SetFiring(false);
                lastDebugReason = player == null ? "No player" : (!lastLosClear ? $"LOS blocked ({lastLosBlocker})" : "Out of gun range");
                return;
            }

            float dist = Vector3.Distance(transform.position, player.position);
            float bulletSpeed = data.cannonData != null ? data.cannonData.muzzleSpeed : 950f;
            reactionTimer -= Time.deltaTime;
            if (reactionTimer <= 0f || aimedLeadPoint == Vector3.zero)
            {
                reactionTimer = Mathf.Max(0.05f, data.reactionDelay);
                aimedLeadPoint = ComputeLeadPosition(bulletSpeed, data.leadFactor);
            }

            AimVisualPart(gun, aimedLeadPoint, data.gunDegreesPerSecond);
            if (muzzle != null)
            {
                Vector3 dir = (aimedLeadPoint - muzzle.position).normalized;
                if (dir.sqrMagnitude > 0.001f) muzzle.rotation = Quaternion.LookRotation(dir, Vector3.up);
            }

            float gLoad = playerFlight != null ? Mathf.Abs(playerFlight.GForce) : 1f;
            float speed = playerFlight != null ? playerFlight.Speed : 0f;
            float spreadDeg = data.aimConeDeg + (dist * 0.001f) * data.spreadPerKm;
            if (gLoad > 4f) spreadDeg += (gLoad - 4f) * 0.45f;
            if (speed > 180f) spreadDeg += (speed - 180f) * 0.01f;
            if (dist > data.maxEffectiveRange) spreadDeg *= 2.5f;
            spreadDeg *= RadarPlayerDetected ? 0.7f : 1.3f;
            spreadDeg *= GraphicsSettingsManager.EnemySpreadMultiplier;

            float dmgEnergy = data.damagePerHit * GraphicsSettingsManager.EnemyDamageMultiplier;
            float rateMult = GraphicsSettingsManager.EnemyFireRateMultiplier;

            burstTimer -= Time.deltaTime;
            if (burstTimer <= 0f)
            {
                burstFiring = !burstFiring;
                burstTimer = burstFiring ? data.burstLength : data.restTime / Mathf.Max(0.5f, rateMult);
            }
            lastChoseToFire = burstFiring;
            if (cannon != null)
            {
                cannon.SetExternalOverrides(spreadDeg, dmgEnergy, rateMult);
                cannon.SetFiring(burstFiring);
            }
            lastDebugReason = burstFiring ? $"Firing burst (spread={spreadDeg:0.0}d)" : "Burst rest";
        }

        private void UpdateSam()
        {
            float effectiveRange = data.samRange + (RadarPlayerDetected ? data.radarLockRangeBonus : 0f);
            if (player == null || turret == null || !IsInRangeAndVisible(effectiveRange))
            {
                lastChoseToFire = false;
                lastDebugReason = player == null ? "No player" : (!lastLosClear ? $"LOS blocked ({lastLosBlocker})" : "Out of SAM range");
                return;
            }

            Vector3 leadPos = ComputeLeadPosition(420f, 0.85f);
            Vector3 flatTarget = new Vector3(leadPos.x, turret.position.y, leadPos.z);
            AimVisualPart(turret, flatTarget, data.gunDegreesPerSecond);
            if (launcher != null) AimVisualPart(launcher, leadPos, data.gunDegreesPerSecond);

            missileTimer -= Time.deltaTime;
            if (missileTimer <= 0f)
            {
                FireMissile(leadPos);
                lastChoseToFire = true;
                lastDebugReason = "Fired missile";
            }
            else
            {
                lastChoseToFire = false;
                lastDebugReason = "Tracking, cooling down";
            }
        }

        private Vector3 ComputeLeadPosition(float projectileSpeed, float leadScale = 1f)
        {
            if (player == null) return transform.position;
            Vector3 pPos = player.position + Vector3.up * 1.5f;
            if (playerRb == null || projectileSpeed < 10f) return pPos;
            float dist = Vector3.Distance(transform.position, pPos);
            float t = Mathf.Clamp(dist / projectileSpeed, 0f, 2.5f) * Mathf.Clamp01(leadScale);
            return pPos + playerRb.linearVelocity * t;
        }

        private void UpdateElevationMasking()
        {
            if (player == null || data == null)
            {
                elevationHoldTimer = 0f;
                lastElevationAllowed = false;
                return;
            }

            float minElev = data.minElevation;
            float minAngle = data.minElevationAngleDeg;
            float hysteresis = data.elevationHysteresisSeconds;

            Transform originTf = missilePoint != null ? missilePoint : (turret != null ? turret : transform);
            Vector3 origin = originTf.position;
            Vector3 targetPos = player.position + Vector3.up * 1.5f;
            float dy = targetPos.y - origin.y;
            float dx = targetPos.x - origin.x;
            float dz = targetPos.z - origin.z;
            float horizDist = Mathf.Sqrt(dx * dx + dz * dz);
            float elevAngleDeg = Mathf.Atan2(dy, Mathf.Max(0.01f, horizDist)) * Mathf.Rad2Deg;

            bool rawElevOk = dy > minElev && elevAngleDeg >= minAngle;
            if (rawElevOk)
            {
                elevationHoldTimer = hysteresis;
                lastElevationAllowed = true;
            }
            else if (elevationHoldTimer > 0f)
            {
                elevationHoldTimer -= Time.deltaTime;
                lastElevationAllowed = elevationHoldTimer > 0f;
            }
            else
            {
                lastElevationAllowed = false;
            }
        }

        private bool IsInRangeAndVisible(float range)
        {
            if (player == null) { lastLosClear = false; lastLosBlocker = "no-player"; return false; }
            if (!lastElevationAllowed) { lastLosClear = false; lastLosBlocker = "low-alt"; return false; }
            Vector3 targetPos = player.position + Vector3.up * 1.5f;
            float eyeHeight = 2f * (data != null ? Mathf.Max(0.5f, data.visualScale) : 1f);
            Vector3 origin = transform.position + Vector3.up * eyeHeight;
            Vector3 delta = targetPos - origin;
            float dist = delta.magnitude;
            if (dist > range) { lastLosClear = false; lastLosBlocker = "range"; return false; }
            if (dist < 1f) { lastLosClear = true; lastLosBlocker = "clear"; return true; }

            // Reuse cached LOS result between 8 Hz staggered scans
            if (aiScanTimer > 0f && lastLosDistCached > 0f && Mathf.Abs(dist - lastLosDistCached) < 120f)
            {
                return lastLosClear;
            }
            lastLosDistCached = dist;

            int hitCount = Physics.RaycastNonAlloc(origin, delta / dist, losHits, dist, ~0, QueryTriggerInteraction.Ignore);
            float closestDist = float.MaxValue;
            Collider closestCol = null;
            for (int i = 0; i < hitCount; i++)
            {
                Collider c = losHits[i].collider;
                if (c == null || IsOwnCollider(c) || c.transform.IsChildOf(transform)) continue;
                if (losHits[i].distance < closestDist)
                {
                    closestDist = losHits[i].distance;
                    closestCol = c;
                }
            }

            if (closestCol == null || closestCol.transform == player || closestCol.transform.IsChildOf(player))
            {
                lastLosClear = true;
                lastLosBlocker = "clear";
                return true;
            }

            lastLosClear = false;
            lastLosBlocker = closestCol.name;
            return false;
        }

        private bool IsOwnCollider(Collider c)
        {
            if (ownColliders == null) return false;
            for (int i = 0; i < ownColliders.Length; i++)
                if (ownColliders[i] == c) return true;
            return false;
        }

        private static void AimVisualPart(Transform part, Vector3 target, float speed)
        {
            Vector3 direction = target - part.position;
            if (direction.sqrMagnitude < 0.001f) return;
            // Mesh parts sit inside -90 X Visual parent where local -Y = forward and local +Z = up
            Quaternion desiredWorldRot = Quaternion.LookRotation(direction.normalized, Vector3.up) * Quaternion.Euler(-90f, 0f, 0f);
            part.rotation = Quaternion.RotateTowards(part.rotation, desiredWorldRot, speed * Time.deltaTime);
        }

        private bool HasMissileCapability()
        {
            if (data.role == GroundEnemyVehicleRole.Stryker) return true;
            if (data.weapons == null) return false;
            for (int i = 0; i < data.weapons.Length; i++)
            {
                if (data.weapons[i].weaponType == GroundEnemyWeaponType.HeatMissile ||
                    data.weapons[i].weaponType == GroundEnemyWeaponType.RadarMissile)
                {
                    return true;
                }
            }
            return false;
        }

        private void InitWeaponSlots()
        {
            if (data == null || data.weapons == null || data.weapons.Length == 0)
            {
                slotStates = null;
                return;
            }
            slotStates = new WeaponSlotRuntime[data.weapons.Length];
            for (int i = 0; i < data.weapons.Length; i++)
            {
                var slot = data.weapons[i];
                Transform lp = !string.IsNullOrEmpty(slot.launchPointName) ? FindPart(slot.launchPointName) : null;
                if (lp == null)
                {
                    lp = slot.weaponType == GroundEnemyWeaponType.Gun ? muzzle : missilePoint;
                }
                slotStates[i] = new WeaponSlotRuntime
                {
                    cooldownTimer = 0f,
                    ammoRemaining = Mathf.Max(1, slot.missileCount),
                    reloadTimer = 0f,
                    launchPoint = lp
                };
            }
        }

        private void ResetWeaponSlots()
        {
            if (slotStates == null || data == null || data.weapons == null) return;
            for (int i = 0; i < slotStates.Length && i < data.weapons.Length; i++)
            {
                slotStates[i].cooldownTimer = 0f;
                slotStates[i].ammoRemaining = Mathf.Max(1, data.weapons[i].missileCount);
                slotStates[i].reloadTimer = 0f;
            }
        }

        private void UpdateDataDrivenWeapons()
        {
            bool preferHeat = ShouldPreferHeatOverRadar();
            for (int i = 0; i < data.weapons.Length; i++)
            {
                var slot = data.weapons[i];
                if (slot.weaponType == GroundEnemyWeaponType.Gun)
                {
                    UpdateGun(slot.range);
                }
                else
                {
                    if (preferHeat && slot.weaponType == GroundEnemyWeaponType.RadarMissile)
                    {
                        if (slotStates != null && i < slotStates.Length) slotStates[i].lockTimer = 0f;
                        continue;
                    }
                    UpdateMissileSlot(i, slot);
                }
            }
        }

        private bool ShouldPreferHeatOverRadar()
        {
            if (data == null || data.weapons == null || player == null) return false;
            if (data.weaponProfile == GroundWeaponProfile.RadarSam || data.weaponProfile == GroundWeaponProfile.AaGun) return false;
            if (CountActiveFlaresNear(player.position, 450f) >= 3) return false;

            for (int i = 0; i < data.weapons.Length; i++)
            {
                var slot = data.weapons[i];
                if (slot.weaponType != GroundEnemyWeaponType.HeatMissile) continue;
                bool hasAmmo = slotStates != null && i < slotStates.Length && (slotStates[i].ammoRemaining > 0 || slot.reloadTime > 0f);
                if (!hasAmmo) continue;

                float irRange = Mathf.Clamp(slot.range > 0f ? slot.range : 4500f, 4000f, 5000f);
                if (IsInRangeAndVisible(irRange))
                {
                    return true;
                }
            }
            return false;
        }

        private void UpdateMissileSlot(int index, GroundEnemyWeaponSlot slot)
        {
            if (slotStates == null || index >= slotStates.Length) return;
            ref WeaponSlotRuntime st = ref slotStates[index];

            if (st.ammoRemaining <= 0)
            {
                if (slot.reloadTime <= 0f)
                {
                    lastDebugReason = "Out of missiles";
                    return;
                }
                st.reloadTimer -= Time.deltaTime;
                if (st.reloadTimer <= 0f)
                {
                    st.ammoRemaining = Mathf.Max(1, slot.missileCount);
                }
                else
                {
                    lastDebugReason = $"Reloading ({st.reloadTimer:0}s)";
                    return;
                }
            }

            if (slot.weaponType == GroundEnemyWeaponType.RadarMissile)
            {
                if (data.weaponProfile == GroundWeaponProfile.InfraredSam || data.weaponProfile == GroundWeaponProfile.Manpads || data.weaponProfile == GroundWeaponProfile.AaGun)
                    return;
                if (!RadarPlayerDetected) return;
            }
            else if (slot.weaponType == GroundEnemyWeaponType.HeatMissile)
            {
                if (data.weaponProfile == GroundWeaponProfile.RadarSam || data.weaponProfile == GroundWeaponProfile.AaGun)
                    return;
            }

            float baseRange = slot.weaponType == GroundEnemyWeaponType.HeatMissile
                ? Mathf.Clamp(slot.range > 0f ? slot.range : 4500f, 4000f, 5000f)
                : slot.range;
            float effectiveRange = baseRange + (slot.weaponType == GroundEnemyWeaponType.RadarMissile && RadarPlayerDetected ? data.radarLockRangeBonus * 0.5f : 0f);
            if (player == null || !IsInRangeAndVisible(effectiveRange))
            {
                st.lockTimer = 0f;
                lastChoseToFire = false;
                return;
            }

            Vector3 leadPos = ComputeLeadPosition(420f, Mathf.Clamp(slot.accuracy, 0.2f, 1f));
            if (turret != null)
            {
                Vector3 flatTarget = new Vector3(leadPos.x, turret.position.y, leadPos.z);
                AimVisualPart(turret, flatTarget, data.gunDegreesPerSecond);
            }
            if (launcher != null) AimVisualPart(launcher, leadPos, data.gunDegreesPerSecond);
            else if (gun != null && slot.weaponType != GroundEnemyWeaponType.Gun) AimVisualPart(gun, leadPos, data.gunDegreesPerSecond);

            st.cooldownTimer -= Time.deltaTime;
            if (st.cooldownTimer > 0f)
            {
                st.lockTimer = 0f;
                lastChoseToFire = false;
                return;
            }

            bool hasTurretRef = turret != null || launcher != null;
            Transform irRef = turret != null ? turret : (launcher != null ? launcher : transform);
            float coneAngle = 0f;
            if (slot.weaponType == GroundEnemyWeaponType.HeatMissile)
            {
                float coneLimit = data.irSeekerConeDeg > 1f ? data.irSeekerConeDeg : 30f;
                Vector3 toTarget = player.position - irRef.position;
                Vector3 flatToTarget = Vector3.ProjectOnPlane(toTarget, Vector3.up);
                // Under -90 X Visual parent, AimVisualPart aligns -up (local -Y) toward target
                Vector3 aimFwd = hasTurretRef ? Vector3.ProjectOnPlane(-irRef.up, Vector3.up) : Vector3.ProjectOnPlane(irRef.forward, Vector3.up);
                if (aimFwd.sqrMagnitude < 0.001f) aimFwd = Vector3.ProjectOnPlane(irRef.forward, Vector3.up);
                coneAngle = hasTurretRef ? Vector3.Angle(aimFwd, flatToTarget) : 0f;
                if (coneAngle > coneLimit)
                {
                    st.lockTimer = Mathf.Max(0f, st.lockTimer - Time.deltaTime * 0.5f);
                    lastDebugReason = "IR searching (slewing turret)";
                    return;
                }
                heatLockCountThisFrame++;
            }

            // Difficulty-scaled lock delay: Easy 3s, Normal 1.5s, Hard 1s, Extreme 0.5s
            float reqLockTime = GameSession.SelectedDifficulty switch
            {
                MissionDifficulty.Easy => 3.0f,
                MissionDifficulty.Normal => 1.5f,
                MissionDifficulty.Hard => 1.0f,
                MissionDifficulty.Extreme => 0.5f,
                _ => 1.5f
            };
            st.lockTimer += Time.deltaTime;
            if (st.lockTimer < reqLockTime)
            {
                lastChoseToFire = false;
                lastDebugReason = $"Locking {slot.weaponType} ({st.lockTimer:F1}s/{reqLockTime:F1}s)";
                return;
            }
            st.lockTimer = 0f;

            if (DebugLoggingEnabled)
            {
                bool hasHeatCap = data.heatMissile != null && data.weaponProfile != GroundWeaponProfile.RadarSam && data.weaponProfile != GroundWeaponProfile.AaGun;
                bool hasRadarCap = data.radarMissile != null && data.weaponProfile != GroundWeaponProfile.InfraredSam && data.weaponProfile != GroundWeaponProfile.Manpads && data.weaponProfile != GroundWeaponProfile.AaGun;
                Debug.Log($"[WEAPON CHOICE] unit={name} heat={hasHeatCap} radar={hasRadarCap} chose={slot.weaponType}");
            }

            MissileData mData = slot.weaponType == GroundEnemyWeaponType.RadarMissile ? data.radarMissile : data.heatMissile;
            if (mData == null) mData = data.heatMissile != null ? data.heatMissile : data.radarMissile;
            Transform lp = st.launchPoint != null ? st.launchPoint : missilePoint;
            FireMissileFromPoint(leadPos, mData, lp);
            Vector3 launchSmokePos = lp != null ? lp.position : transform.position + Vector3.up * 2f;
            Vector3 launchSmokeDir = (leadPos - launchSmokePos).sqrMagnitude > 0.01f ? (leadPos - launchSmokePos).normalized : transform.forward;
            VFXPoolManager.PlayOneShot(VfxType.GunSmoke, launchSmokePos, Quaternion.LookRotation(-launchSmokeDir, Vector3.up), 1.5f);

            st.ammoRemaining--;
            if (st.ammoRemaining <= 0 && slot.reloadTime > 0f)
            {
                st.reloadTimer = slot.reloadTime;
            }
            float baseCd = slot.cooldown > 0f ? slot.cooldown : data.missileCooldown;
            st.cooldownTimer = Mathf.Clamp((baseCd * Random.Range(0.85f, 1.15f)) / Mathf.Max(0.5f, GraphicsSettingsManager.EnemyFireRateMultiplier), 8f, 15f);
            lastChoseToFire = true;
            lastDebugReason = $"Fired {slot.weaponType}";
        }

        private static int CountActiveFlaresNear(Vector3 pos, float radius)
        {
            float rSq = radius * radius;
            int count = 0;
            var sources = HeatSource.ActiveSources;
            for (int i = 0; i < sources.Count; i++)
            {
                var s = sources[i];
                if (s != null && s.IsFlare && s.gameObject.activeInHierarchy && (s.WorldPosition - pos).sqrMagnitude <= rSq)
                {
                    count++;
                }
            }
            return count;
        }

        private void BuildMissilePool()
        {
            int count = Mathf.Max(4, data.missileCount);
            if (data.weapons != null)
            {
                for (int i = 0; i < data.weapons.Length; i++)
                {
                    if (data.weapons[i].missileCount > count) count = data.weapons[i].missileCount;
                }
            }
            missilePool = new OrdnanceProjectile[count];
            for (int i = 0; i < count; i++)
            {
                GameObject go = new GameObject($"{name}_Missile_{i}");
                go.transform.SetParent(transform, false);
                SphereCollider sc = go.AddComponent<SphereCollider>();
                sc.radius = 1.2f;
                OrdnanceProjectile projectile = go.AddComponent<OrdnanceProjectile>();
                projectile.EnsureTrailSystems(true, true);
                projectile.ConfigureEnemyTrailScale(2.0f, 1.4f);
                if (data.enemyMissileMesh != null)
                {
                    projectile.SetVisualFromHardpointChild(
                        data.enemyMissileMesh,
                        data.enemyMissileMaterials,
                        Quaternion.Euler(-90f, 0f, 0f),
                        Vector3.one * Mathf.Max(0.5f, data.enemyMissileVisualScale));
                    projectile.SetMeshVisible(true);
                }
                go.SetActive(false);
                missilePool[i] = projectile;
            }
        }

        private void FireMissile(Vector3 aimPoint)
        {
            bool preferHeat = data.heatMissile != null && player != null &&
                              Vector3.Distance(transform.position, player.position) <= 5000f &&
                              CountActiveFlaresNear(player.position, 450f) < 3;
            MissileData missile = preferHeat
                ? data.heatMissile
                : (data.samMissileMode == GroundSamMissileMode.RadarWhenDetected && RadarPlayerDetected && data.radarMissile != null
                    ? data.radarMissile
                    : data.heatMissile);
            FireMissileFromPoint(aimPoint, missile, missilePoint);
            missileTimer = data.missileCooldown / Mathf.Max(0.5f, GraphicsSettingsManager.EnemyFireRateMultiplier);
        }

        private void FireMissileFromPoint(Vector3 aimPoint, MissileData missile, Transform spawnOverride)
        {
            if (missile == null || missilePool == null || player == null) return;

            OrdnanceProjectile p = missilePool[missileCursor];
            missileCursor = (missileCursor + 1) % missilePool.Length;
            Transform spawn = spawnOverride != null ? spawnOverride : (missilePoint != null ? missilePoint : transform);
            Vector3 dir = (aimPoint - spawn.position).normalized;
            Vector3 spawnPos = spawn.position + dir * 3.5f + Vector3.up * 0.5f;
            p.gameObject.SetActive(true);
            p.SetMeshVisible(true);
            p.SetTrailLocalOffset(new Vector3(0f, 0f, -0.9f * Mathf.Max(0.5f, data.enemyMissileVisualScale)));
            p.SetOverrideExplosionEnergy(data.enemyMissileDamageEnergy * GraphicsSettingsManager.EnemyDamageMultiplier);
            p.LaunchFromAi(spawnPos, Quaternion.LookRotation(dir), Vector3.zero, ownColliders, missile, playerHeat, playerRadar, name);
            Debug.Log($"[EnemyMissileLaunch] {name} launched {missile.name} at {player.name} (dist={Vector3.Distance(spawnPos, player.position):F0}m)");
        }

        private void UpdatePatrol()
        {
            if (patrolWaypoints == null || patrolWaypoints.Length == 0 || data.patrolSpeed <= 0f) return;
            Transform target = patrolWaypoints[waypoint];
            if (target == null) return;
            Vector3 delta = target.position - transform.position;
            if (delta.sqrMagnitude < 4f) waypoint = (waypoint + 1) % patrolWaypoints.Length;
            else transform.position += delta.normalized * data.patrolSpeed * Time.deltaTime;
            if (player != null && (transform.position - player.position).sqrMagnitude > 1440000f) return;
            float spin = data.patrolSpeed / Mathf.Max(0.05f, data.wheelRadius * data.visualScale) * Mathf.Rad2Deg * Time.deltaTime;
            for (int i = 0; i < wheels.Length; i++) if (wheels[i] != null) wheels[i].Rotate(spin, 0f, 0f, Space.Self);
        }

        private void AddNamedCollider(string partName, float sizeMultiplier = 1f)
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
            if (part != null && part.GetComponent<Collider>() == null)
            {
                BoxCollider bc = part.gameObject.AddComponent<BoxCollider>();
                if (sizeMultiplier > 1.01f) bc.size *= sizeMultiplier;
            }
        }

        private void PrewarmDamageVfx()
        {
            var vfxSettings = VFXPoolManager.Instance != null ? VFXPoolManager.Instance.Settings : null;
            GameObject smokeP = data.smokePrefab != null ? data.smokePrefab : (vfxSettings != null ? vfxSettings.damageSmokePrefab : null);
            GameObject fireP = data.firePrefab != null ? data.firePrefab : (vfxSettings != null ? vfxSettings.fireBlackSmokePrefab : null);
            if (smokeP != null)
            {
                smokeInstance = Instantiate(smokeP, transform.position + Vector3.up * 1.5f, Quaternion.identity, transform);
                smokeInstance.SetActive(false);
            }
            if (fireP != null)
            {
                fireInstance = Instantiate(fireP, transform.position + Vector3.up * 1.5f, Quaternion.identity, transform);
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
            if (cannon != null)
            {
                cannon.SetFiring(false);
                cannon.ResetAmmo();
            }
            if (IsRadar) { RadarNetworkActive = false; RadarPlayerDetected = false; }
            if (antenna != null) antenna.SetParent(null, true);
            string lowerName = name.ToLowerInvariant();
            bool isFuelOrTank = lowerName.Contains("fuel") || lowerName.Contains("cistern");
            bool isSmallVehicle = lowerName.Contains("jeep") || lowerName.Contains("gun") || lowerName.Contains("humvee");
            if (VFXPoolManager.Instance != null)
            {
                VfxType expType = isFuelOrTank ? VfxType.FuelTankExplosion : (isSmallVehicle ? VfxType.SmallExplosion : VfxType.VehicleExplosion);
                VFXPoolManager.PlayExplosionForRadius(expType, transform.position + Vector3.up * 1.2f, Quaternion.identity, data.vehicleExplosionRadius, true, transform.up);
                VFXPoolManager.AttachPersistentFire(transform, Vector3.up * 0.8f, data.visualScale * 1.15f, Random.Range(22f, 32f), 25f);
                cookOffRemaining = VFXPoolManager.Instance.IsLowQuality ? 0 : Random.Range(1, 4);
                cookOffTimer = Random.Range(2f, 10f);
            }
            else if (explosionInstance != null)
            {
                explosionInstance.transform.position = transform.position + Vector3.up;
                explosionInstance.SetActive(true);
            }

            // Chain-explosion splash damage to nearby vehicles/targets (fuel/tanks explode stronger)
            bool isFuelOrArmoredTank = isFuelOrTank || lowerName.Contains("tank");
            float splashRadius = isFuelOrArmoredTank ? Mathf.Max(22f, data.vehicleExplosionRadius * 1.4f) : Mathf.Max(15f, data.vehicleExplosionRadius);
            float splashDamage = isFuelOrArmoredTank ? 220f : 120f;
            SplashDamageUtility.ApplySplash(transform.position + Vector3.up * 1.0f, splashRadius, splashDamage, splashRadius * 0.35f, gameObject, "vehicle explosion", name);
            if (VFXPoolManager.Instance == null || !VFXPoolManager.Instance.IsLowQuality)
            {
                TossWreckParts();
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

            wreckDisableTimer = 80f;
        }

        private void TossWreckParts()
        {
            if (tossedParts == null)
            {
                var list = new System.Collections.Generic.List<TossedPart>(6);
                TryRegisterTossPart(list, turret);
                TryRegisterTossPart(list, gun);
                TryRegisterTossPart(list, antenna);
                if (wheels != null)
                {
                    for (int i = 0; i < wheels.Length && i < 3; i++) TryRegisterTossPart(list, wheels[i]);
                }
                tossedParts = list.ToArray();
            }

            for (int i = 0; i < tossedParts.Length; i++)
            {
                ref TossedPart tp = ref tossedParts[i];
                if (tp.part == null) continue;
                tp.part.SetParent(null, true);
                if (tp.col == null) tp.col = tp.part.GetComponent<Collider>();
                if (tp.col == null)
                {
                    var sc = tp.part.gameObject.AddComponent<SphereCollider>();
                    sc.radius = 0.35f;
                    tp.col = sc;
                }
                tp.col.enabled = true;
                if (tp.rb == null) tp.rb = tp.part.GetComponent<Rigidbody>();
                if (tp.rb == null) tp.rb = tp.part.gameObject.AddComponent<Rigidbody>();
                tp.rb.isKinematic = false;
                tp.rb.useGravity = true;
                tp.rb.mass = 25f;
                Vector3 impulse = new Vector3(Random.Range(-6f, 6f), Random.Range(7f, 14f), Random.Range(-6f, 6f));
                tp.rb.linearVelocity = impulse;
                tp.rb.angularVelocity = Random.insideUnitSphere * 6f;
            }
        }

        private static void TryRegisterTossPart(System.Collections.Generic.List<TossedPart> list, Transform t)
        {
            if (t == null) return;
            list.Add(new TossedPart
            {
                part = t,
                origParent = t.parent,
                origPos = t.localPosition,
                origRot = t.localRotation
            });
        }

        private void RestoreTossedParts()
        {
            if (tossedParts == null) return;
            for (int i = 0; i < tossedParts.Length; i++)
            {
                ref TossedPart tp = ref tossedParts[i];
                if (tp.part == null || tp.origParent == null) continue;
                if (tp.rb != null)
                {
                    if (!tp.rb.isKinematic)
                    {
                        tp.rb.linearVelocity = Vector3.zero;
                        tp.rb.angularVelocity = Vector3.zero;
                    }
                    tp.rb.isKinematic = true;
                }
                if (tp.col != null) tp.col.enabled = false;
                tp.part.SetParent(tp.origParent, false);
                tp.part.localPosition = tp.origPos;
                tp.part.localRotation = tp.origRot;
            }
        }

        private void OnGUI()
        {
            if (!AiJetPilot.DebugDrawEnabled || wasDestroyed) return;
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            if (cam == null) return;
            Vector3 sp = cam.WorldToScreenPoint(transform.position + Vector3.up * 8f);
            if (sp.z <= 0f) return;
            float pY = player != null ? player.position.y : 0f;
            TeamId team = UnitTeam.GetTeam(this);
            string tgt = (lastLosClear && player != null) ? player.name : "None";
            int mslAmmo = 0;
            if (slotStates != null)
            {
                for (int i = 0; i < slotStates.Length; i++) mslAmmo += Mathf.Max(0, slotStates[i].ammoRemaining);
            }
            GUI.color = lastLosClear ? Color.red : Color.cyan;
            GUI.Label(new Rect(sp.x - 140f, Screen.height - sp.y - 34f, 420f, 54f),
                $"{name} [{team}] | {lastDebugReason} | Tgt: {tgt} | MSL:{mslAmmo}\nenemyY={transform.position.y:F0}m playerY={pY:F0}m sees={lastLosClear}" +
                (string.IsNullOrEmpty(iffRejectLog) ? string.Empty : $"\n{iffRejectLog}"));
        }
    }
}
