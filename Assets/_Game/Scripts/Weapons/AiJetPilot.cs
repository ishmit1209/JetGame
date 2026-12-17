using System.Collections.Generic;
using JetCombat.Damage;
using JetCombat.Flight;
using JetCombat.Input;
using JetCombat.Missions;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Weapons
{
    public enum AiJetState
    {
        Patrol = 0,
        Intercept = 1,
        Dogfight = 2,
        Evade = 3,
        Disengage = 4
    }

    /// <summary>
    /// Enemy F-16 AI state machine driving the shared FlightController via smooth rate-limited
    /// FlightControlInput (Patrol, Intercept, Dogfight, Evade, Disengage). Zero per-frame allocations.
    /// </summary>
    [RequireComponent(typeof(FlightController))]
    public class AiJetPilot : MonoBehaviour
    {
        public static readonly List<AiJetPilot> ActivePilots = new List<AiJetPilot>(8);
        public static bool DebugDrawEnabled { get; private set; }

        [Header("Detection & Engagement")]
        [SerializeField, Min(1000f)] private float detectRange = 12000f;
        [SerializeField, Range(15f, 90f)] private float detectHalfAngleDeg = 60f;
        [SerializeField, Min(1f)] private float lostContactMemorySeconds = 8f;
        [SerializeField, Min(500f)] private float dogfightRange = 2800f;
        [SerializeField, Min(200f)] private float closePursuitRange = 1000f;

        [Header("Flight & Energy")]
        [SerializeField, Min(80f)] private float patrolSpeed = 250f;
        [SerializeField, Min(100f)] private float combatSpeed = 260f;
        [SerializeField, Min(80f)] private float minSafeSpeed = 140f;
        [SerializeField, Min(150f)] private float minAltitudeAgl = 500f;
        [SerializeField, Min(200f)] private float terrainLookahead = 700f;
        [SerializeField, Range(0f, 1f)] private float skill = 0.5f;
        [SerializeField, Range(0.1f, 1.5f)] private float reactionDelay = 0.45f;

        public float Skill => skill;
        public void SetSkill(float newSkill)
        {
            skill = Mathf.Clamp01(newSkill);
            if (combat != null) combat.SetSkill(skill);
        }

        [Header("Patrol & Formation")]
        [SerializeField] private AiJetPilot formationLeader;
        [SerializeField, Range(0, 3)] private int formationSlotIndex;
        [SerializeField, Min(100f)] private float patrolRadius = 1800f;

        private FlightController flight;
        private Rigidbody rb;
        private DamageReceiver damage;
        private AiCombatController combat;
        private FlareDispenser flares;
        private ChaffDispenser chaff;
        private HeatSource selfHeat;
        private RadarTarget selfRadar;

        private Transform playerTransform;
        private FlightController playerFlight;
        private Rigidbody playerRb;
        private DamageReceiver playerDamage;
        private RadarTarget playerRadar;
        private Vector3 lastKnownPlayerPos;
        private float lostContactTimer;
        private string lastRadarReason = "Idle";
        private bool seesPlayerRadar;

        private AiJetState state = AiJetState.Patrol;
        private AiJetState pendingState = AiJetState.Patrol;
        private float reactionTimer;

        private Vector3 patrolCenter;
        private float patrolAngle;
        private Vector3 currentTargetPoint;
        private FlightControlInput smoothedInput;
        private float flareCooldown;
        private int flareBurstRemaining;
        private float flareBurstTimer;
        private float chaffCooldown;
        private int chaffBurstRemaining;
        private float chaffBurstTimer;
        private bool inboundHeatDetected;
        private bool inboundRadarDetected;
        private float missileNoticeTimer;
        private bool missileNoticed;
        private bool missileNoticeRolled;
        private bool allowCountermeasureThisThreat;
        private float hesitationTimer;
        private float nextHesitationCheck;
        private float targetFixation;
        private float playerAirborneTimer;
        private bool isExtendingAfterPass;
        private Vector3 filteredTargetDir;
        private bool hasFilteredDir;
        private float evadeBreakSign = 1f;
        private Vector3 spawnPos;
        private Quaternion spawnRot;
        private bool initialized;

        public AiJetState State => state;
        public Vector3 TargetPoint => currentTargetPoint;

        private void Awake()
        {
            flight = GetComponent<FlightController>();
            rb = GetComponent<Rigidbody>();
            damage = GetComponent<DamageReceiver>();
            combat = GetComponent<AiCombatController>();
            flares = GetComponentInChildren<FlareDispenser>(true);
            chaff = GetComponentInChildren<ChaffDispenser>(true);
            selfHeat = GetComponentInChildren<HeatSource>(true);
            selfRadar = GetComponentInChildren<RadarTarget>(true);

            spawnPos = transform.position;
            spawnRot = transform.rotation;
            patrolCenter = new Vector3(spawnPos.x, Mathf.Clamp(spawnPos.y, 1500f, 2500f), spawnPos.z);
            patrolAngle = (formationSlotIndex * 0.4f) % (Mathf.PI * 2f);

            var ut = GetComponent<UnitTeam>();
            if (ut == null) ut = gameObject.AddComponent<UnitTeam>();
            ut.SetTeam(TeamId.Enemy);

            if (gameObject.layer != 0)
            {
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                {
                    t.gameObject.layer = gameObject.layer;
                }
                Physics.IgnoreLayerCollision(gameObject.layer, gameObject.layer, true);
            }

            skill = Mathf.Clamp01(skill);
            reactionDelay = Mathf.Lerp(1.2f, 0.25f, skill);
            evadeBreakSign = (formationSlotIndex % 2 == 0) ? 1f : -1f;
            if (combat != null) combat.SetSkill(skill);
        }

        private void OnEnable()
        {
            if (!ActivePilots.Contains(this)) ActivePilots.Add(this);
            if (damage != null)
            {
                damage.OnPartsReset += HandleReset;
                damage.OnJetDestroyed += HandleDestroyed;
            }
        }

        private void OnDisable()
        {
            ActivePilots.Remove(this);
            if (damage != null)
            {
                damage.OnPartsReset -= HandleReset;
                damage.OnJetDestroyed -= HandleDestroyed;
            }
        }

        private void Start()
        {
            InitializeFlightState();
        }

        private static float SampleTerrainY(Vector3 worldPos)
        {
            return Terrain.activeTerrain != null
                ? Terrain.activeTerrain.SampleHeight(worldPos) + Terrain.activeTerrain.transform.position.y
                : 0f;
        }

        private void InitializeFlightState()
        {
            initialized = true;
            state = AiJetState.Patrol;
            pendingState = AiJetState.Patrol;
            reactionTimer = 0f;
            playerAirborneTimer = 0f;
            isExtendingAfterPass = false;
            ResolvePlayer();

            if (MissionManager.LiveState == MissionState.Active && playerTransform != null)
            {
                float d = Vector3.Distance(transform.position, playerTransform.position);
                if (d < 8000f)
                {
                    float ang = (formationSlotIndex * 35f + 40f) * Mathf.Deg2Rad;
                    Vector3 offset = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 8400f;
                    Vector3 newPos = playerTransform.position + offset;
                    float ty = SampleTerrainY(newPos);
                    newPos.y = ty + Random.Range(1500f, 2500f);
                    Vector3 tangent = Vector3.Cross(Vector3.up, offset.normalized);
                    transform.SetPositionAndRotation(newPos, Quaternion.LookRotation(tangent, Vector3.up));
                    patrolCenter = new Vector3(newPos.x, Mathf.Max(newPos.y, ty + 1200f), newPos.z);
                }
            }

            if (damage != null)
            {
                damage.SetSpawnGrace(5f);
            }
            if (flight != null) flight.SetGear(false);
            if (rb != null && !rb.isKinematic)
            {
                rb.linearVelocity = transform.forward * patrolSpeed;
                rb.angularVelocity = Vector3.zero;
            }
            smoothedInput = new FlightControlInput { HasAbsoluteThrottle = true, AbsoluteThrottle = 0.80f, Afterburner = false };
            if (flight != null) flight.SetControlInput(smoothedInput);
            if (combat != null) combat.SetPilotWeaponsAllowed(false);

            float health = damage != null ? damage.GetCondition(JetPartType.Fuselage) : 1f;
            Debug.Log($"[AiJetSpawn] {name} alt={transform.position.y:F0}m speed={patrolSpeed:F0}m/s state={state} health={health:F2}");
        }

        public void HandleReset()
        {
            transform.SetPositionAndRotation(spawnPos, spawnRot);
            if (flares != null) flares.ResetFlares();
            InitializeFlightState();
        }

        private void HandleDestroyed(JetDestructionCause _)
        {
            if (combat != null) combat.SetPilotWeaponsAllowed(false);
            smoothedInput = default;
            if (flight != null) flight.SetControlInput(smoothedInput);
            JetCombat.UI.KillFeedHUD.ReportKill("Enemy F-16", 250, "shot down");
        }

        private void Update()
        {
            // F3 debug toggle (handled by first active pilot so one press toggles cleanly)
            if (ActivePilots.Count > 0 && ActivePilots[0] == this &&
                Keyboard.current != null && Keyboard.current.f3Key.wasPressedThisFrame)
            {
                DebugDrawEnabled = !DebugDrawEnabled;
                Debug.Log($"[AiJetDebug] F3 drone debug = {DebugDrawEnabled}");
            }

            if (damage != null && damage.IsDestroyed) return;
            if (!initialized) InitializeFlightState();

            if (flareCooldown > 0f) flareCooldown -= Time.deltaTime;
            ResolvePlayer();

            AiJetState desired = EvaluateDesiredState();
            if (desired != pendingState)
            {
                pendingState = desired;
                reactionTimer = reactionDelay;
            }
            if (state != pendingState)
            {
                reactionTimer -= Time.deltaTime;
                if (reactionTimer <= 0f || desired == AiJetState.Evade)
                {
                    state = pendingState;
                }
            }

            if (combat != null)
            {
                bool allowWeapons = MissionManager.LiveState == MissionState.Active &&
                                    (state == AiJetState.Intercept || state == AiJetState.Dogfight);
                combat.SetPilotWeaponsAllowed(allowWeapons);
            }

            if (state == AiJetState.Evade)
            {
                UpdateCountermeasures(Time.deltaTime);
            }
            else
            {
                flareBurstRemaining = 0;
                chaffBurstRemaining = 0;
            }

            if (DebugDrawEnabled)
            {
                Color c = state switch
                {
                    AiJetState.Intercept => Color.yellow,
                    AiJetState.Dogfight => Color.red,
                    AiJetState.Evade => Color.magenta,
                    AiJetState.Disengage => Color.cyan,
                    _ => Color.green
                };
                Debug.DrawLine(transform.position, currentTargetPoint, c);
            }
        }

        private void FixedUpdate()
        {
            if (damage != null && damage.IsDestroyed) return;
            if (flight == null || rb == null || rb.isKinematic) return;

            float dt = Time.fixedDeltaTime;
            UpdateTargetFixation(dt);
            Vector3 desiredPoint = ComputeStateTargetPoint(dt);
            Vector3 finalPoint = BlendAvoidance(desiredPoint);

            bool wantAfterburner = (state == AiJetState.Intercept || state == AiJetState.Dogfight || state == AiJetState.Evade) &&
                                   flight.Speed < combatSpeed * 1.15f;
            float targetSpeed = (state == AiJetState.Patrol) ? patrolSpeed : combatSpeed;
            if (state == AiJetState.Disengage) targetSpeed = combatSpeed * 1.05f;

            DriveFlightControls(finalPoint, targetSpeed, wantAfterburner, dt);
        }

        private void UpdateTargetFixation(float dt)
        {
            if (state == AiJetState.Dogfight && playerTransform != null)
            {
                Vector3 toP = playerTransform.position - transform.position;
                float dist = toP.magnitude;
                float ang = dist > 1f ? Vector3.Angle(transform.forward, toP) : 180f;
                if (dist <= 1800f && ang <= 30f)
                {
                    targetFixation = Mathf.MoveTowards(targetFixation, 1f, dt * 0.14f);
                    return;
                }
            }
            targetFixation = Mathf.MoveTowards(targetFixation, 0f, dt * 0.35f);
        }

        private AiJetState EvaluateDesiredState()
        {
            // 1. Disengage if badly damaged
            if (damage != null)
            {
                float fus = damage.GetCondition(JetPartType.Fuselage);
                float eng = damage.GetCondition(JetPartType.Engine);
                if (fus < 0.45f || eng < 0.40f) return AiJetState.Disengage;
            }

            // 2. Evade inbound missile (skill-based notice chance & reaction delay, degraded at low alt/energy)
            bool rawThreat = HasInboundMissile(out inboundHeatDetected, out inboundRadarDetected);
            if (rawThreat)
            {
                float effectiveSkill = GetEffectiveSkill();
                if (!missileNoticeRolled)
                {
                    missileNoticeRolled = true;
                    float noticeChance = Mathf.Lerp(0.50f, 0.95f, effectiveSkill);
                    missileNoticed = Random.value <= noticeChance;
                    missileNoticeTimer = Mathf.Lerp(2.5f, 0.6f, effectiveSkill);
                    float cmChance = Mathf.Lerp(0.30f, 0.85f, effectiveSkill);
                    allowCountermeasureThisThreat = Random.value <= cmChance;
                }
                if (missileNoticed)
                {
                    missileNoticeTimer -= Time.deltaTime;
                    if (missileNoticeTimer <= 0f) return AiJetState.Evade;
                }
            }
            else
            {
                missileNoticeRolled = false;
                missileNoticed = false;
                allowCountermeasureThisThreat = false;
            }

            if (playerTransform != null && playerFlight != null && (playerDamage == null || !playerDamage.IsDestroyed))
            {
                float pAgl = playerTransform.position.y - SampleTerrainY(playerTransform.position);
                if (!playerFlight.IsGrounded && pAgl > 80f)
                {
                    playerAirborneTimer += Time.deltaTime;
                }
                else
                {
                    playerAirborneTimer = 0f;
                }
            }
            else
            {
                playerAirborneTimer = 0f;
            }

            // 3. Only engage player in Destroy / Active Mission mode after airborne > 80 m AGL for 5 s
            if (MissionManager.LiveState != MissionState.Active || playerTransform == null ||
                (playerDamage != null && playerDamage.IsDestroyed) || playerAirborneTimer < 5.0f)
            {
                isExtendingAfterPass = false;
                return AiJetState.Patrol;
            }

            Vector3 toPlayer = playerTransform.position - transform.position;
            float dist = toPlayer.magnitude;

            if (state == AiJetState.Dogfight || state == AiJetState.Intercept)
            {
                bool directSee = playerRadar != null && RadarDetectionUtility.EvaluateVisibility(
                    this, transform.forward, detectRange, detectHalfAngleDeg, playerRadar, out _, out lastRadarReason);
                bool netSee = JetCombat.Enemies.GroundEnemyVehicle.RadarPlayerDetected && dist <= detectRange * 1.35f;
                seesPlayerRadar = directSee || netSee;

                if (DebugDrawEnabled)
                {
                    Debug.DrawLine(transform.position, playerTransform.position, seesPlayerRadar ? Color.green : Color.red);
                }

                if (seesPlayerRadar)
                {
                    lastKnownPlayerPos = playerTransform.position;
                    lostContactTimer = lostContactMemorySeconds;
                    if (dist <= dogfightRange) return AiJetState.Dogfight;
                    return AiJetState.Intercept;
                }

                if (lostContactTimer > 0f)
                {
                    lostContactTimer -= Time.deltaTime;
                    lastRadarReason = $"Searching ({lostContactTimer:F1}s)";
                    return AiJetState.Intercept;
                }

                return AiJetState.Patrol;
            }

            // Patrol -> Intercept if onboard radar (12km head-on) or radar network detects player
            bool patrolSee = playerRadar != null && RadarDetectionUtility.EvaluateVisibility(
                this, transform.forward, detectRange, detectHalfAngleDeg, playerRadar, out _, out lastRadarReason);
            bool patrolNet = JetCombat.Enemies.GroundEnemyVehicle.RadarPlayerDetected && dist <= detectRange * 1.35f;
            seesPlayerRadar = patrolSee || patrolNet;
            if (DebugDrawEnabled && playerTransform != null)
            {
                Debug.DrawLine(transform.position, playerTransform.position, seesPlayerRadar ? Color.green : Color.red);
            }
            if (seesPlayerRadar)
            {
                lastKnownPlayerPos = playerTransform.position;
                lostContactTimer = lostContactMemorySeconds;
                return dist <= dogfightRange ? AiJetState.Dogfight : AiJetState.Intercept;
            }

            return AiJetState.Patrol;
        }

        private float GetEffectiveSkill()
        {
            float s = skill;
            if (flight != null)
            {
                if (flight.Speed < 170f) s *= 0.7f;
                if (flight.Altitude < 400f) s *= 0.8f;
            }
            return Mathf.Clamp01(s);
        }

        private void UpdateCountermeasures(float dt)
        {
            if (chaffCooldown > 0f) chaffCooldown -= dt;
            if (!allowCountermeasureThisThreat) return;

            if (inboundHeatDetected && flares != null && flares.FlaresRemaining > 0)
            {
                if (flareBurstRemaining <= 0 && flareCooldown <= 0f)
                {
                    flareBurstRemaining = Random.Range(2, 5);
                    flareBurstTimer = 0f;
                    flareCooldown = 3.5f;
                }
                if (flareBurstRemaining > 0)
                {
                    flareBurstTimer -= dt;
                    if (flareBurstTimer <= 0f)
                    {
                        flares.TryDeployFlare();
                        flareBurstRemaining--;
                        flareBurstTimer = 0.3f;
                    }
                }
            }

            if (inboundRadarDetected && chaff != null && chaff.ChaffRemaining > 0)
            {
                if (chaffBurstRemaining <= 0 && chaffCooldown <= 0f)
                {
                    chaffBurstRemaining = Random.Range(2, 5);
                    chaffBurstTimer = 0f;
                    chaffCooldown = 4.0f;
                }
                if (chaffBurstRemaining > 0)
                {
                    chaffBurstTimer -= dt;
                    if (chaffBurstTimer <= 0f)
                    {
                        chaff.TryDeployChaff();
                        chaffBurstRemaining--;
                        chaffBurstTimer = 0.3f;
                    }
                }
            }
        }

        private bool HasInboundMissile(out bool inboundHeat, out bool inboundRadar)
        {
            inboundHeat = false;
            inboundRadar = false;
            Vector3 pos = transform.position;
            for (int i = 0; i < OrdnanceProjectile.ActiveHeatMissiles.Count; i++)
            {
                var m = OrdnanceProjectile.ActiveHeatMissiles[i];
                if (m != null && m.LockedHeatTarget == selfHeat && (m.transform.position - pos).sqrMagnitude < 2500f * 2500f)
                {
                    inboundHeat = true;
                    break;
                }
            }
            for (int i = 0; i < OrdnanceProjectile.ActiveRadarMissiles.Count; i++)
            {
                var m = OrdnanceProjectile.ActiveRadarMissiles[i];
                if (m != null && m.LockedRadarTarget == selfRadar && (m.transform.position - pos).sqrMagnitude < 3500f * 3500f)
                {
                    inboundRadar = true;
                    break;
                }
            }
            return inboundHeat || inboundRadar;
        }

        private Vector3 ComputeStateTargetPoint(float dt)
        {
            Vector3 pos = transform.position;

            switch (state)
            {
                case AiJetState.Patrol:
                {
                    if (formationLeader != null && formationLeader != this &&
                        formationLeader.damage != null && !formationLeader.damage.IsDestroyed &&
                        formationLeader.State == AiJetState.Patrol)
                    {
                        Vector3 offset = formationSlotIndex switch
                        {
                            1 => new Vector3(-55f, 4f, -55f),
                            2 => new Vector3(55f, 4f, -55f),
                            3 => new Vector3(-110f, 8f, -110f),
                            _ => new Vector3(110f, 8f, -110f)
                        };
                        return formationLeader.transform.TransformPoint(offset);
                    }

                    patrolAngle += (patrolSpeed / Mathf.Max(patrolRadius, 200f)) * dt * 0.45f;
                    Vector3 wp = patrolCenter + new Vector3(Mathf.Cos(patrolAngle) * patrolRadius, 0f, Mathf.Sin(patrolAngle) * patrolRadius);
                    // Hold above 800m AGL and at least 3 km from airbase (0,0,0) when orbiting
                    Vector2 horiz = new Vector2(wp.x, wp.z);
                    if (horiz.magnitude < 3000f)
                    {
                        Vector2 push = horiz.sqrMagnitude > 1f ? horiz.normalized * 3200f : new Vector2(3200f, 0f);
                        wp.x = push.x;
                        wp.z = push.y;
                    }
                    float wpTerrainY = SampleTerrainY(wp);
                    wp.y = Mathf.Max(wp.y, wpTerrainY + 900f);
                    return wp;
                }

                case AiJetState.Intercept:
                {
                    if (playerTransform == null) return pos + transform.forward * 500f;
                    if (!seesPlayerRadar && lostContactTimer > 0f)
                    {
                        float searchTy = SampleTerrainY(lastKnownPlayerPos);
                        Vector3 searchPt = lastKnownPlayerPos;
                        searchPt.y = Mathf.Max(searchPt.y, searchTy + 300f);
                        return searchPt;
                    }
                    Vector3 pVel = playerRb != null ? playerRb.linearVelocity : Vector3.zero;
                    float dist = Vector3.Distance(pos, playerTransform.position);
                    float leadT = Mathf.Clamp(dist / Mathf.Max(combatSpeed, 120f), 0.2f, 2.5f) * skill;
                    return playerTransform.position + pVel * leadT;
                }

                case AiJetState.Dogfight:
                {
                    if (playerTransform == null) return pos + transform.forward * 500f;
                    Vector3 pPos = playerTransform.position;
                    Vector3 pVel = playerRb != null ? playerRb.linearVelocity : Vector3.zero;
                    float dist = Vector3.Distance(pos, pPos);

                    // Energy management: climb when slow
                    if (flight.Speed < minSafeSpeed)
                    {
                        return pos + transform.forward * 350f + Vector3.up * 220f;
                    }

                    // Occasional human-like straight-flight hesitation
                    if (hesitationTimer > 0f)
                    {
                        hesitationTimer -= dt;
                        return pos + transform.forward * 600f;
                    }
                    if (Time.time >= nextHesitationCheck)
                    {
                        nextHesitationCheck = Time.time + Random.Range(4f, 8f);
                        if (Random.value < Mathf.Lerp(0.35f, 0.08f, skill))
                        {
                            hesitationTimer = Random.Range(0.9f, 1.6f);
                        }
                    }

                    // Post-pass extend: no head-on collision course below 300 m AGL; re-engage after >= 1500 m
                    float selfAgl = pos.y - SampleTerrainY(pos);
                    if (!isExtendingAfterPass && (dist < 260f || (dist < 650f && selfAgl < 300f)))
                    {
                        isExtendingAfterPass = true;
                    }
                    if (isExtendingAfterPass)
                    {
                        if (dist >= 1500f)
                        {
                            isExtendingAfterPass = false;
                        }
                        else
                        {
                            Vector3 away = (pos - pPos);
                            away.y = 0f;
                            if (away.sqrMagnitude < 1f) away = transform.forward;
                            return pos + away.normalized * 1200f + Vector3.up * 260f;
                        }
                    }

                    // Lead pursuit at > 1000 m, lag/pure pursuit closer in
                    float leadFactor = dist > closePursuitRange ? 0.45f * skill : 0.12f * skill;
                    Vector3 aimPt = pPos + pVel * leadFactor;
                    float aimTerrainY = SampleTerrainY(aimPt);
                    float pAgl = pPos.y - SampleTerrainY(pPos);
                    if (pAgl < 150f)
                    {
                        aimPt.y = Mathf.Max(aimPt.y, aimTerrainY + 150f);
                    }
                    return aimPt;
                }

                case AiJetState.Evade:
                {
                    float breakSharpness = Mathf.Lerp(0.45f, 0.95f, GetEffectiveSkill());
                    Vector3 breakSide = transform.right * (evadeBreakSign * breakSharpness);
                    return pos + (breakSide * 450f + transform.forward * (220f + (1f - breakSharpness) * 260f) + Vector3.up * 120f);
                }

                case AiJetState.Disengage:
                default:
                {
                    Vector3 away = playerTransform != null ? (pos - playerTransform.position).normalized : transform.forward;
                    away.y = 0.25f;
                    return pos + away.normalized * 1200f;
                }
            }
        }

        private Vector3 BlendAvoidance(Vector3 targetPoint)
        {
            Vector3 pos = transform.position;
            Vector3 vel = rb != null && rb.linearVelocity.sqrMagnitude > 25f ? rb.linearVelocity : transform.forward * Mathf.Max(flight.Speed, 120f);
            float speed = vel.magnitude;
            Vector3 velDir = vel / Mathf.Max(1f, speed);

            float pAgl = playerTransform != null ? playerTransform.position.y - SampleTerrainY(playerTransform.position) : 0f;
            bool canBeTricked = state == AiJetState.Dogfight && targetFixation > 0.25f && playerAirborneTimer >= 5.0f && pAgl > 80f;
            float safeFloorAgl = canBeTricked
                ? Mathf.Lerp(250f, 80f, targetFixation * (1f - skill * 0.35f))
                : 250f;
            float avoidWeightScale = canBeTricked ? Mathf.Lerp(1f, 0.55f, targetFixation) : 1f;

            Vector3 avoidBias = Vector3.zero;
            float terrainY = SampleTerrainY(pos);
            float agl = pos.y - terrainY;
            if (agl < safeFloorAgl)
            {
                float urgency = Mathf.Clamp01((safeFloorAgl - agl) / Mathf.Max(60f, safeFloorAgl));
                avoidBias += Vector3.up * (urgency * 450f * avoidWeightScale);
            }

            // Pull up below 400m AGL and limit pursuit dive angle to 25 deg below horizon near ground
            if (!canBeTricked && agl < 400f)
            {
                float pullUpUrg = Mathf.Clamp01((400f - agl) / 250f);
                avoidBias += Vector3.up * (pullUpUrg * 260f);
            }
            if ((state == AiJetState.Intercept || state == AiJetState.Dogfight) && agl < 600f)
            {
                Vector3 toAim = targetPoint - pos;
                float horizD = Mathf.Sqrt(toAim.x * toAim.x + toAim.z * toAim.z);
                float maxDrop = horizD * Mathf.Tan(25f * Mathf.Deg2Rad);
                if (toAim.y < -maxDrop)
                {
                    targetPoint.y = pos.y - maxDrop;
                }
            }

            // Minimum 80 m separation break turn from player
            if (playerTransform != null)
            {
                Vector3 fromPlayer = pos - playerTransform.position;
                float pDist = fromPlayer.magnitude;
                if (pDist > 0.1f && pDist < 80f)
                {
                    Vector3 breakDir = Vector3.Cross(Vector3.up, transform.forward).normalized * evadeBreakSign + Vector3.up * 0.4f;
                    avoidBias += breakDir.normalized * ((80f - pDist) * 6f);
                }
            }

            // 3.5s velocity-aligned multi-ray lookahead (centre, left, right, below)
            float lookDist = Mathf.Clamp(speed * 3.5f, 350f, 1200f);
            float minHitFrac = 1f;
            Vector3 escapeAccum = Vector3.zero;
            int hitCount = 0;

            for (int r = 0; r < 4; r++)
            {
                Vector3 rayDir = r switch
                {
                    1 => Quaternion.AngleAxis(-18f, Vector3.up) * velDir,
                    2 => Quaternion.AngleAxis(18f, Vector3.up) * velDir,
                    3 => Quaternion.AngleAxis(15f, transform.right) * velDir,
                    _ => velDir
                };
                if (Physics.Raycast(pos, rayDir, out RaycastHit hit, lookDist, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.transform.root != transform.root)
                    {
                        float frac = hit.distance / lookDist;
                        if (frac < minHitFrac) minHitFrac = frac;
                        Vector3 away = Vector3.up * 1.3f + (r == 1 ? transform.right : (r == 2 ? -transform.right : Vector3.zero));
                        escapeAccum += away.normalized * (1f - frac);
                        hitCount++;
                    }
                }
            }

            if (hitCount > 0)
            {
                float urgency = Mathf.Clamp01(1.15f - minHitFrac);
                avoidBias += escapeAccum.normalized * (urgency * 550f * avoidWeightScale);
            }

            // Keep clear of low-altitude airbase corridor when not fixated
            if (!canBeTricked && pos.y < 380f && Mathf.Abs(pos.x) < 1400f && Mathf.Abs(pos.z) < 600f)
            {
                avoidBias += Vector3.up * 260f;
            }

            // Smooth formation/wingman separation
            for (int i = 0; i < ActivePilots.Count; i++)
            {
                AiJetPilot other = ActivePilots[i];
                if (other == null || other == this) continue;
                Vector3 diff = pos - other.transform.position;
                float d = diff.magnitude;
                if (d > 0.1f && d < 160f)
                {
                    avoidBias += diff.normalized * ((160f - d) * 1.8f);
                }
            }

            currentTargetPoint = targetPoint + avoidBias;
            return currentTargetPoint;
        }

        private void DriveFlightControls(Vector3 targetPoint, float targetSpeed, bool afterburner, float dt)
        {
            Vector3 rawDir = (targetPoint - transform.position).normalized;
            if (!hasFilteredDir)
            {
                filteredTargetDir = rawDir;
                hasFilteredDir = true;
            }
            else
            {
                float lpAlpha = 1f - Mathf.Exp(-dt / 0.2f);
                filteredTargetDir = Vector3.Slerp(filteredTargetDir, rawDir, lpAlpha).normalized;
            }

            Vector3 localDir = transform.InverseTransformDirection(filteredTargetDir);
            Vector3 localAngVel = rb != null ? transform.InverseTransformDirection(rb.angularVelocity) : Vector3.zero;
            float headingErrDeg = Vector3.Angle(transform.forward, filteredTargetDir);

            float desiredRoll = 0f;
            float desiredPitch = 0f;
            float desiredYaw = 0f;
            float currentBank = Mathf.DeltaAngle(0f, transform.eulerAngles.z);

            if (headingErrDeg < 2.0f && state == AiJetState.Patrol)
            {
                // Deadband: level wings with zero twitch on straight flight
                desiredRoll = Mathf.Clamp((-currentBank / 45f) - localAngVel.z * 0.35f, -0.35f, 0.35f);
                desiredPitch = Mathf.Clamp(-localAngVel.x * 0.3f, -0.15f, 0.15f);
                desiredYaw = 0f;
            }
            else
            {
                // Coordinated bank-to-turn PD controller
                float targetBankDeg = Mathf.Clamp(Mathf.Atan2(localDir.x, Mathf.Max(0.15f, localDir.z)) * Mathf.Rad2Deg * 1.35f, -72f, 72f);
                float bankErr = Mathf.DeltaAngle(currentBank, -targetBankDeg);
                desiredRoll = Mathf.Clamp((bankErr / 50f) - localAngVel.z * 0.42f, -1f, 1f);

                float pitchAlign = Mathf.Clamp(-localDir.y * 2.1f, -1f, 1f);
                desiredPitch = Mathf.Clamp(pitchAlign - localAngVel.x * 0.45f, -1f, 1f);
                if (Mathf.Abs(flight.GForce) > 6.8f) desiredPitch *= 0.35f;

                desiredYaw = Mathf.Clamp(localDir.x * 0.35f - localAngVel.y * 0.35f, -0.4f, 0.4f);
            }

            float speedErr = targetSpeed - flight.Speed;
            float desiredThrottle = Mathf.Clamp(0.65f + speedErr * 0.01f, 0.25f, 1f);

            // Rate-limited smooth inputs (90 deg/s roll equiv ~1.25/s, 40 deg/s pitch equiv ~0.75/s)
            float pitchRate = Mathf.Lerp(0.65f, 1.15f, skill);
            float rollRate = Mathf.Lerp(1.1f, 1.85f, skill);
            smoothedInput.Pitch = Mathf.MoveTowards(smoothedInput.Pitch, desiredPitch, pitchRate * dt);
            smoothedInput.Roll = Mathf.MoveTowards(smoothedInput.Roll, desiredRoll, rollRate * dt);
            smoothedInput.Yaw = Mathf.MoveTowards(smoothedInput.Yaw, desiredYaw, pitchRate * dt);
            smoothedInput.HasAbsoluteThrottle = true;
            smoothedInput.AbsoluteThrottle = Mathf.MoveTowards(smoothedInput.AbsoluteThrottle, desiredThrottle, 1.2f * dt);
            smoothedInput.Afterburner = afterburner;

            flight.SetControlInput(smoothedInput);
        }

        private void ResolvePlayer()
        {
            if (playerTransform != null) return;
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
                    playerTransform = jets[i].transform;
                    playerFlight = jets[i];
                    playerRb = jets[i].GetComponent<Rigidbody>();
                    playerDamage = jets[i].GetComponent<DamageReceiver>();
                    playerRadar = jets[i].GetComponentInChildren<RadarTarget>(true);
                    break;
                }
            }
        }

        private void OnGUI()
        {
            if (!DebugDrawEnabled) return;
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            if (cam == null) return;
            Vector3 sp = cam.WorldToScreenPoint(transform.position + Vector3.up * 6f);
            if (sp.z <= 0f) return;
            float dist = playerTransform != null ? Vector3.Distance(transform.position, playerTransform.position) : 0f;
            TeamId team = UnitTeam.GetTeam(this);
            string tgt = combat != null ? combat.LockTargetLabel : "None";
            int msl = combat != null ? combat.RemainingMissileAmmo : 0;
            int gun = combat != null ? combat.CannonAmmo : 0;
            int flr = flares != null ? flares.FlaresRemaining : 0;
            int chf = chaff != null ? chaff.ChaffRemaining : 0;
            float eAgl = transform.position.y - SampleTerrainY(transform.position);
            float pAgl = playerTransform != null ? playerTransform.position.y - SampleTerrainY(playerTransform.position) : 0f;
            GUI.color = Color.yellow;
            GUI.Label(new Rect(sp.x - 140f, Screen.height - sp.y - 44f, 460f, 64f),
                $"{name} [{team}] | {state} | Radar:{(seesPlayerRadar ? "SEES" : lastRadarReason)} | eAGL:{eAgl:F0}m pAGL:{pAgl:F0}m ({dist:F0}m)\nMSL:{msl} GUN:{gun} FLR:{flr} CHF:{chf} | P:{smoothedInput.Pitch:0.00} R:{smoothedInput.Roll:0.00} Y:{smoothedInput.Yaw:0.00}");
        }
    }
}
