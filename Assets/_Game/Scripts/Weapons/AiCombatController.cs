using JetCombat.Damage;
using JetCombat.Flight;
using UnityEngine;

namespace JetCombat.Weapons
{
    public enum AiCombatRole
    {
        Unarmed = 0,
        GroundRadar = 1,
        HeatFighter = 2,
        RadarInterceptor = 3,
        GroundSam = 4
    }

    /// <summary>
    /// Equips enemy AI jets, armed drones, and SAM launchers with distinct roles:
    /// CannonController (<= 1000 m forward cone) + pooled Heat-seeking or Radar missiles.
    /// Uses the same gradual lock, firing cone, maxTrackAngleDeg hold, terrain LOS, and
    /// lockBreakGraceTime rules as the player so dodging outside their cone unlocks them.
    /// </summary>
    public class AiCombatController : MonoBehaviour
    {
        public static bool SuppressAllCombat;

        [SerializeField] private AiCombatRole role = AiCombatRole.HeatFighter;
        [SerializeField] private MissileData heatMissileData;
        [SerializeField] private MissileData radarMissileData;
        [SerializeField] private CannonController cannon;
        [SerializeField] private DamageReceiver selfDamage;
        [SerializeField] private GroundTarget selfGroundTarget;
        [SerializeField, Min(500f)] private float maxEngagementRange = 10000f;
        [SerializeField, Min(0f)] private float missileMinRange = 1500f;
        [SerializeField, Min(200f)] private float cannonMaxRange = 800f;
        [SerializeField, Range(5f, 45f)] private float cannonConeHalfAngleDeg = 8f;
        [SerializeField, Min(1f)] private float missileCooldown = 10f;
        [SerializeField, Min(0)] private int maxMissileAmmo = 4;

        private bool pilotWeaponsAllowed = true;
        public void SetPilotWeaponsAllowed(bool allowed) => pilotWeaponsAllowed = allowed;

        private OrdnanceProjectile[] missilePool;
        private int poolCursor;
        private Collider[] ownColliders;
        private int remainingMissileAmmo;
        private float missileCooldownTimer;
        private float skill = 0.5f;

        public void SetSkill(float newSkill)
        {
            skill = Mathf.Clamp01(newSkill);
            if (cannon != null)
            {
                float gunErr = Mathf.Lerp(3.0f, 0.5f, skill);
                cannon.SetExternalOverrides(gunErr, -1f, 1f);
            }
        }
        private float aiLockProgress;
        private float aiOutOfLimitsTimer;
        private bool aiHasLock;
        private bool cannonWasFiring;
        private float groundElevHoldTimer;

        private FlightController playerJet;
        private Rigidbody playerRb;
        private DamageReceiver playerDamage;
        private HeatSource playerHeat;
        private RadarTarget playerRadar;

        public AiCombatRole Role => role;
        public bool HasLock => aiHasLock;
        public float LockProgress => aiLockProgress;
        public int RemainingMissileAmmo => remainingMissileAmmo;
        public int CannonAmmo => cannon != null ? cannon.Ammo : 0;
        public string LockTargetLabel => aiHasLock && playerJet != null ? playerJet.name : (aiLockProgress > 0.05f ? $"Locking {aiLockProgress * 100f:0}%" : "None");

        private void Awake()
        {
            if (selfDamage == null) selfDamage = GetComponent<DamageReceiver>();
            if (selfGroundTarget == null) selfGroundTarget = GetComponent<GroundTarget>();
            if (cannon == null) cannon = GetComponent<CannonController>();
            if (cannon != null) cannon.SetDamageSource("AI gun", name);

            ownColliders = GetComponentsInChildren<Collider>(true);
            remainingMissileAmmo = maxMissileAmmo;
            missileCooldownTimer = 1.5f;
            BuildMissilePool();
        }

        public void ResetAmmo()
        {
            remainingMissileAmmo = maxMissileAmmo;
            missileCooldownTimer = 1.5f;
            if (cannon != null) cannon.ResetAmmo();
            ResetAiLock();
        }

        private void OnDisable()
        {
            StopCannon();
            ResetAiLock();
        }

        public void Configure(AiCombatRole aiRole, MissileData heatData, MissileData radarData)
        {
            role = aiRole;
            if (heatData != null) heatMissileData = heatData;
            if (radarData != null) radarMissileData = radarData;
            if (missilePool == null) BuildMissilePool();
        }

        private void ResetAiLock()
        {
            aiLockProgress = 0f;
            aiOutOfLimitsTimer = 0f;
            aiHasLock = false;
        }

        private void BuildMissilePool()
        {
            if (role != AiCombatRole.HeatFighter && role != AiCombatRole.RadarInterceptor && role != AiCombatRole.GroundSam)
            {
                return;
            }

            const int poolSize = 4;
            missilePool = new OrdnanceProjectile[poolSize];
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material mat = new Material(lit) { name = "Runtime_AiMissile_URP", color = new Color(0.85f, 0.22f, 0.18f, 1f) };

            var poolRoot = new GameObject($"{name}_AiMissilePool");
            for (int i = 0; i < poolSize; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.name = $"{name}_AiMsl_{i}";
                go.transform.SetParent(poolRoot.transform, false);
                go.transform.localScale = new Vector3(0.35f, 1.4f, 0.35f);
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 40f;
                var proj = go.AddComponent<OrdnanceProjectile>();
                proj.EnsureTrailSystems(true);
                go.SetActive(false);
                missilePool[i] = proj;
            }
        }

        private void ResolvePlayer()
        {
            if (playerJet != null) return;
            var jets = FindObjectsByType<FlightController>();
            for (int i = 0; i < jets.Length; i++)
            {
                if (jets[i] != null && jets[i].gameObject != gameObject)
                {
                    if (!UnitTeam.AreHostile(this, jets[i]))
                    {
                        if (jets[i].GetComponent<AiJetPilot>() == null)
                        {
                            Debug.LogError($"TEAM VIOLATION: {name} targeted {jets[i].name} (same team)");
                        }
                        continue;
                    }
                    if (jets[i].GetComponent<AiJetPilot>() != null) continue;
                    playerJet = jets[i];
                    playerRb = playerJet.GetComponent<Rigidbody>();
                    playerDamage = playerJet.GetComponent<DamageReceiver>();
                    playerHeat = playerJet.GetComponentInChildren<HeatSource>(true);
                    playerRadar = playerJet.GetComponentInChildren<RadarTarget>(true);
                    break;
                }
            }
        }

        private void Update()
        {
            bool missionActive = JetCombat.Missions.MissionManager.LiveState == JetCombat.Missions.MissionState.Active;
            if (SuppressAllCombat || !missionActive || !pilotWeaponsAllowed || role == AiCombatRole.Unarmed || role == AiCombatRole.GroundRadar)
            {
                StopCannon();
                ResetAiLock();
                return;
            }
            if ((selfDamage != null && selfDamage.IsDestroyed) || (selfGroundTarget != null && selfGroundTarget.IsDestroyed))
            {
                StopCannon();
                ResetAiLock();
                return;
            }

            ResolvePlayer();
            if (playerJet == null || (playerRb != null && playerRb.isKinematic) || (playerDamage != null && playerDamage.IsDestroyed))
            {
                StopCannon();
                ResetAiLock();
                return;
            }

            if (role == AiCombatRole.GroundSam)
            {
                Vector3 delta = playerJet.transform.position - transform.position;
                float horiz = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
                float elevDeg = Mathf.Atan2(delta.y, Mathf.Max(0.01f, horiz)) * Mathf.Rad2Deg;
                bool rawOk = delta.y > 30f && elevDeg >= 5f;
                if (rawOk) groundElevHoldTimer = 2f;
                else if (groundElevHoldTimer > 0f) groundElevHoldTimer -= Time.deltaTime;

                if (groundElevHoldTimer <= 0f)
                {
                    StopCannon();
                    ResetAiLock();
                    return;
                }
            }

            Vector3 origin = transform.position;
            Vector3 toPlayer = playerJet.transform.position - origin;
            float dist = toPlayer.magnitude;
            if (dist < 5f) return;

            float angle = Vector3.Angle(transform.forward, toPlayer);

            // 1. Cannon engagement (fighters only, <= 1000 m inside forward cone)
            if (cannon != null && (role == AiCombatRole.HeatFighter || role == AiCombatRole.RadarInterceptor))
            {
                bool shouldFireGun = dist <= cannonMaxRange && angle <= cannonConeHalfAngleDeg;
                cannon.SetFiring(shouldFireGun);
                if (shouldFireGun && !cannonWasFiring)
                {
                    Debug.Log($"AI fire: cannon ({name})");
                }
                cannonWasFiring = shouldFireGun;
            }

            // 2. Fair gradual missile lock & unlock (same MissileData rules as player)
            UpdateMissileLockAndFire(origin, toPlayer, dist, angle, Time.deltaTime);
        }

        private void StopCannon()
        {
            if (cannon != null && cannonWasFiring) cannon.SetFiring(false);
            cannonWasFiring = false;
        }

        private void UpdateMissileLockAndFire(Vector3 origin, Vector3 toPlayer, float dist, float angle, float dt)
        {
            bool useRadar = role == AiCombatRole.RadarInterceptor || role == AiCombatRole.GroundSam;
            MissileData data = useRadar ? radarMissileData : heatMissileData;
            if (data == null || missilePool == null || remainingMissileAmmo <= 0) return;

            missileCooldownTimer = Mathf.Max(0f, missileCooldownTimer - dt);

            float roleMaxRange = useRadar ? 10000f : 5000f;
            float maxRange = Mathf.Min(data.seekerMaxRange, Mathf.Min(maxEngagementRange, roleMaxRange));
            float minRange = useRadar && role == AiCombatRole.RadarInterceptor ? 5000f : missileMinRange;
            float acquireCone = role == AiCombatRole.GroundSam ? 180f : data.seekerConeHalfAngleDeg;
            float holdCone = role == AiCombatRole.GroundSam ? 180f : data.maxTrackAngleDeg;
            bool clearLos = HasClearLos(origin, playerJet.transform.position);

            if (aiHasLock)
            {
                bool withinHold = dist >= minRange && dist <= maxRange && angle <= holdCone && clearLos;
                if (withinHold)
                {
                    aiOutOfLimitsTimer = 0f;
                    if (missileCooldownTimer <= 0f)
                    {
                        FireAiMissile(origin, toPlayer, data, useRadar);
                    }
                }
                else
                {
                    aiOutOfLimitsTimer += dt;
                    if (aiOutOfLimitsTimer >= data.lockBreakGraceTime)
                    {
                        ResetAiLock();
                    }
                }
                return;
            }

            bool withinAcquire = dist >= minRange && dist <= maxRange && angle <= acquireCone && clearLos;
            if (!withinAcquire)
            {
                aiLockProgress = Mathf.Max(0f, aiLockProgress - data.lockDrainRate * dt);
                return;
            }

            float lockTime = Mathf.Lerp(4.0f, 1.5f, skill);
            aiLockProgress = Mathf.Clamp01(aiLockProgress + dt / lockTime);
            if (aiLockProgress >= 1f)
            {
                aiHasLock = true;
                aiOutOfLimitsTimer = 0f;
            }
        }

        private bool HasClearLos(Vector3 origin, Vector3 targetPos)
        {
            if (Physics.Linecast(origin, targetPos, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                Transform hitRoot = hit.transform != null ? hit.transform.root : null;
                if (hitRoot != transform.root && hitRoot != playerJet.transform.root) return false;
            }
            return true;
        }

        private void FireAiMissile(Vector3 origin, Vector3 toPlayer, MissileData data, bool useRadar)
        {
            OrdnanceProjectile proj = missilePool[poolCursor];
            poolCursor = (poolCursor + 1) % missilePool.Length;
            if (proj == null) return;

            Vector3 dir = toPlayer.normalized;
            Vector3 spawnPos = origin + dir * 4f + Vector3.up * 1.5f;
            Quaternion rot = Quaternion.LookRotation(dir);
            proj.LaunchFromAi(
                spawnPos,
                rot,
                Vector3.zero,
                ownColliders,
                data,
                useRadar ? null : playerHeat,
                useRadar ? playerRadar : null,
                name);
            Debug.Log($"[AiJetLaunch] {name} launched {(useRadar ? "RADAR" : "HEAT")} missile (dist={toPlayer.magnitude:F0}m)");

            remainingMissileAmmo = Mathf.Max(0, remainingMissileAmmo - 1);
            missileCooldownTimer = missileCooldown;
            ResetAiLock();
            Debug.Log($"AI fire: {(useRadar ? "radar" : "heat")} missile ({name})");
        }
    }
}
