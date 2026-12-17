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
        [SerializeField, Min(1000f)] private float detectRange = 6000f;
        [SerializeField, Range(15f, 90f)] private float detectHalfAngleDeg = 60f;
        [SerializeField, Min(500f)] private float dogfightRange = 2800f;
        [SerializeField, Min(200f)] private float closePursuitRange = 1000f;

        [Header("Flight & Energy")]
        [SerializeField, Min(80f)] private float patrolSpeed = 250f;
        [SerializeField, Min(100f)] private float combatSpeed = 260f;
        [SerializeField, Min(80f)] private float minSafeSpeed = 140f;
        [SerializeField, Min(150f)] private float minAltitudeAgl = 500f;
        [SerializeField, Min(200f)] private float terrainLookahead = 700f;
        [SerializeField, Range(0.2f, 1f)] private float skill = 0.8f;
        [SerializeField, Range(0.1f, 1.5f)] private float reactionDelay = 0.45f;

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
        private Rigidbody playerRb;
        private DamageReceiver playerDamage;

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

            if (gameObject.layer != 0)
            {
                Physics.IgnoreLayerCollision(gameObject.layer, gameObject.layer, true);
            }

            skill = Random.Range(0.68f, 0.94f);
            reactionDelay = Random.Range(0.30f, 0.65f);
            evadeBreakSign = (formationSlotIndex % 2 == 0) ? 1f : -1f;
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

        private void InitializeFlightState()
        {
            initialized = true;
            state = AiJetState.Patrol;
            pendingState = AiJetState.Patrol;
            reactionTimer = 0f;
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
            currentTargetPoint = ComputeStateTargetPoint(dt);
            currentTargetPoint = ApplyAvoidance(currentTargetPoint);

            bool wantAfterburner = (state == AiJetState.Intercept || state == AiJetState.Dogfight || state == AiJetState.Evade) &&
                                   flight.Speed < combatSpeed * 1.15f;
            float targetSpeed = (state == AiJetState.Patrol) ? patrolSpeed : combatSpeed;
            if (state == AiJetState.Disengage) targetSpeed = combatSpeed * 1.05f;

            DriveFlightControls(currentTargetPoint, targetSpeed, wantAfterburner, dt);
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

            // 2. Evade inbound missile
            if (HasInboundMissile(out inboundHeatDetected, out inboundRadarDetected)) return AiJetState.Evade;

            // 3. Only engage player in Destroy / Active Mission mode
            if (MissionManager.LiveState != MissionState.Active || playerTransform == null ||
                (playerDamage != null && playerDamage.IsDestroyed))
            {
                return AiJetState.Patrol;
            }

            Vector3 toPlayer = playerTransform.position - transform.position;
            float dist = toPlayer.magnitude;

            if (state == AiJetState.Dogfight || state == AiJetState.Intercept)
            {
                if (dist <= dogfightRange) return AiJetState.Dogfight;
                if (dist <= detectRange * 1.25f) return AiJetState.Intercept;
                return AiJetState.Patrol;
            }

            // Patrol -> Intercept if within 6 km radar cone + LOS
            if (dist <= detectRange && Vector3.Angle(transform.forward, toPlayer) <= detectHalfAngleDeg)
            {
                if (!Physics.Linecast(transform.position, playerTransform.position, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore) ||
                    hit.transform.root == playerTransform.root || hit.transform.root == transform.root)
                {
                    return dist <= dogfightRange ? AiJetState.Dogfight : AiJetState.Intercept;
                }
            }

            return AiJetState.Patrol;
        }

        private void UpdateCountermeasures(float dt)
        {
            if (chaffCooldown > 0f) chaffCooldown -= dt;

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
                    return patrolCenter + new Vector3(Mathf.Cos(patrolAngle) * patrolRadius, 0f, Mathf.Sin(patrolAngle) * patrolRadius);
                }

                case AiJetState.Intercept:
                {
                    if (playerTransform == null) return pos + transform.forward * 500f;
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

                    // Lead pursuit at > 1000 m, lag/pure pursuit closer in
                    float leadFactor = dist > closePursuitRange ? 0.45f * skill : 0.12f * skill;
                    return pPos + pVel * leadFactor;
                }

                case AiJetState.Evade:
                {
                    Vector3 breakSide = transform.right * evadeBreakSign;
                    return pos + (breakSide * 450f + transform.forward * 220f + Vector3.up * 120f);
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

        private Vector3 ApplyAvoidance(Vector3 targetPoint)
        {
            Vector3 pos = transform.position;

            // 1. Terrain floor & forward terrain raycast avoidance
            float terrainY = Terrain.activeTerrain != null
                ? Terrain.activeTerrain.SampleHeight(pos) + Terrain.activeTerrain.transform.position.y
                : 0f;
            float agl = pos.y - terrainY;
            if (agl < minAltitudeAgl)
            {
                targetPoint.y = Mathf.Max(targetPoint.y, terrainY + minAltitudeAgl + 220f);
            }
            if (Physics.Raycast(pos, transform.forward, out RaycastHit hit, terrainLookahead, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.root != transform.root)
                {
                    targetPoint = pos + (transform.forward + Vector3.up * 1.4f).normalized * 500f;
                }
            }

            // 2. Keep clear of low-altitude airbase corridor
            if (pos.y < 380f && Mathf.Abs(pos.x) < 1400f && Mathf.Abs(pos.z) < 600f)
            {
                targetPoint.y = Mathf.Max(targetPoint.y, 480f);
            }

            // 3. Wingman / drone separation
            for (int i = 0; i < ActivePilots.Count; i++)
            {
                AiJetPilot other = ActivePilots[i];
                if (other == null || other == this) continue;
                Vector3 diff = pos - other.transform.position;
                float d = diff.magnitude;
                if (d > 0.1f && d < 160f)
                {
                    targetPoint += diff.normalized * ((160f - d) * 2.5f);
                }
            }

            return targetPoint;
        }

        private void DriveFlightControls(Vector3 targetPoint, float targetSpeed, bool afterburner, float dt)
        {
            Vector3 toTarget = (targetPoint - transform.position).normalized;
            Vector3 localDir = transform.InverseTransformDirection(toTarget);

            // Desired roll aligns lift vector (+Y) toward target, leveling wings when near target heading
            float bankCmd = Mathf.Clamp(localDir.x * 2.4f, -1f, 1f);
            float currentBank = Mathf.DeltaAngle(0f, transform.eulerAngles.z);
            float levelRoll = Mathf.Clamp(-currentBank / 45f, -1f, 1f);
            float desiredRoll = Mathf.Abs(localDir.x) > 0.08f ? bankCmd : levelRoll * 0.6f;

            // In FlightController, negative Pitch = nose UP, positive Pitch = nose DOWN
            float desiredPitch = Mathf.Clamp(-localDir.y * 2.4f, -1f, 1f);
            // Respect ~7 G limit
            if (Mathf.Abs(flight.GForce) > 6.8f)
            {
                desiredPitch *= 0.35f;
            }
            float desiredYaw = Mathf.Clamp(localDir.x * 0.6f, -0.5f, 0.5f);

            float speedErr = targetSpeed - flight.Speed;
            float desiredThrottle = Mathf.Clamp(0.65f + speedErr * 0.01f, 0.25f, 1f);

            float inputRate = Mathf.Lerp(1.6f, 2.8f, skill);
            smoothedInput.Pitch = Mathf.MoveTowards(smoothedInput.Pitch, desiredPitch, inputRate * dt);
            smoothedInput.Roll = Mathf.MoveTowards(smoothedInput.Roll, desiredRoll, inputRate * 1.3f * dt);
            smoothedInput.Yaw = Mathf.MoveTowards(smoothedInput.Yaw, desiredYaw, inputRate * dt);
            smoothedInput.HasAbsoluteThrottle = true;
            smoothedInput.AbsoluteThrottle = Mathf.MoveTowards(smoothedInput.AbsoluteThrottle, desiredThrottle, 1.5f * dt);
            smoothedInput.Afterburner = afterburner;

            flight.SetControlInput(smoothedInput);
        }

        private void ResolvePlayer()
        {
            if (playerTransform != null) return;
            var jets = FindObjectsByType<FlightController>();
            for (int i = 0; i < jets.Length; i++)
            {
                if (jets[i] != null && jets[i].GetComponent<AiJetPilot>() == null && UnitTeam.AreHostile(this, jets[i]))
                {
                    playerTransform = jets[i].transform;
                    playerRb = jets[i].GetComponent<Rigidbody>();
                    playerDamage = jets[i].GetComponent<DamageReceiver>();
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
            GUI.color = Color.yellow;
            GUI.Label(new Rect(sp.x - 140f, Screen.height - sp.y - 32f, 380f, 36f),
                $"{name} [{team}] | {state} | Tgt: {tgt} ({dist:F0}m)\nMSL:{msl} GUN:{gun} FLR:{flr} CHF:{chf}");
        }
    }
}
