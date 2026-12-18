using System;
using JetCombat.Flight;
using UnityEngine;

namespace JetCombat.Damage
{
    /// <summary>
    /// Tracks per-component condition (0 to 1, no overall health bar) and consequence-based destruction.
    /// Shared by player and AI jets.
    /// </summary>
    public class DamageReceiver : MonoBehaviour
    {
        [SerializeField] private JetDamageData damageData;
        [SerializeField] private JetPartHitbox[] hitboxes;
        [SerializeField] private ParticleSystem explosionParticles;

        private readonly float[] conditions = new float[(int)JetPartType.Count];
        private readonly float[] pendingPartEnergy = new float[(int)JetPartType.Count];
        private readonly Vector3[] pendingPartHitPoint = new Vector3[(int)JetPartType.Count];
        private readonly Vector3[] pendingPartHitNormal = new Vector3[(int)JetPartType.Count];
        private Rigidbody rb;
        private FlightController flightController;
        private float spawnGraceUntilTime;

        public void SetSpawnGrace(float seconds) => spawnGraceUntilTime = Time.time + seconds;
        private string lastCollisionObject = "None";
        private string lastDamageReason = "other";
        private float lastCollisionSpeed;

        public JetDamageData Data => damageData;
        public JetDestructionCause DestructionCause { get; private set; }
        public bool IsDestroyed => DestructionCause != JetDestructionCause.None;
        public string DestructionDisplayReason => lastDamageReason switch
        {
            "AI missile" => "Shot down by enemy missile",
            "AI gun" => "Shot down by enemy gun",
            "extreme impact" => "Crashed into terrain",
            "ground collision" => "Crashed into terrain",
            "fuselage 0" => "Structural failure (Fuselage)",
            _ => "Jet destroyed"
        };

        public event Action<JetPartType, float> OnPartDamaged;
        public event Action<JetPartType, Vector3, Vector3, float, bool> OnPartHit;
        public event Action<JetDestructionCause> OnJetDestroyed;
        public event Action OnPartsReset;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            flightController = GetComponent<FlightController>();
            ResetAllParts();
        }

        public void ResetAllParts()
        {
            DestructionCause = JetDestructionCause.None;
            lastCollisionObject = "None";
            lastDamageReason = "other";
            lastCollisionSpeed = 0f;
            for (int i = 0; i < conditions.Length; i++)
            {
                conditions[i] = 1f;
            }

            if (explosionParticles != null)
            {
                explosionParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            OnPartsReset?.Invoke();
        }

        public float GetCondition(JetPartType part)
        {
            int idx = (int)part;
            return idx >= 0 && idx < conditions.Length ? conditions[idx] : 0f;
        }

        public JetPartHitbox GetHitbox(JetPartType part)
        {
            if (hitboxes == null) return null;
            for (int i = 0; i < hitboxes.Length; i++)
            {
                if (hitboxes[i] != null && hitboxes[i].PartType == part) return hitboxes[i];
            }
            return null;
        }

        public Transform GetPartTransform(JetPartType part)
        {
            JetPartHitbox hb = GetHitbox(part);
            return hb != null ? hb.transform : transform;
        }

        public Vector3 GetPartWorldCenter(JetPartType part)
        {
            JetPartHitbox hb = GetHitbox(part);
            if (hb != null && hb.PartCollider != null) return hb.PartCollider.bounds.center;
            if (hb != null) return hb.transform.position;
            return transform.position;
        }

        public float ApplyDamage(JetPartType part, float energy)
        {
            Vector3 center = GetPartWorldCenter(part);
            Vector3 outward = (center - transform.position);
            if (outward.sqrMagnitude < 0.0001f) outward = transform.up;
            else outward.Normalize();
            return ApplyDamageAtPoint(part, energy, center, outward, false);
        }

        private float ApplyDamageAtPoint(JetPartType part, float energy, Vector3 worldPoint, Vector3 worldNormal, bool isScorch)
        {
            if (damageData == null || energy <= 0f) return 0f;

            int idx = (int)part;
            if (idx < 0 || idx >= conditions.Length) return 0f;

            PartDamageConfig cfg = damageData.GetConfig(part);
            float effectiveEnergy = Mathf.Max(0f, energy - cfg.armour);
            if (effectiveEnergy <= 0f) return 0f;

            float delta = effectiveEnergy / Mathf.Max(cfg.maxEnergyCapacity, 1f);
            float prev = conditions[idx];
            float next = Mathf.Clamp01(prev - delta);
            float applied = prev - next;

            if (applied > 0f)
            {
                conditions[idx] = next;
                OnPartDamaged?.Invoke(part, next);
                OnPartHit?.Invoke(part, worldPoint, worldNormal.sqrMagnitude > 0.0001f ? worldNormal.normalized : transform.up, applied, isScorch);
                EvaluateConsequences();
            }

            return applied;
        }

        /// <summary>
        /// Applies location-dependent damage so one projectile impact can damage nearby Hit_* parts within splashRadius.
        /// </summary>
        public void ApplyHitDamage(JetPartType primaryPart, Vector3 worldHitPoint, float energy, float splashRadius = -1f, string sourceReason = null, string sourceObject = null)
        {
            if (damageData == null || energy <= 0f) return;

            if (!string.IsNullOrEmpty(sourceReason)) lastDamageReason = sourceReason;
            if (!string.IsNullOrEmpty(sourceObject)) lastCollisionObject = sourceObject;

            Vector3 outward = (worldHitPoint - transform.position);
            Vector3 normal = outward.sqrMagnitude > 0.0001f ? outward.normalized : transform.up;
            ApplyDamageAtPoint(primaryPart, energy, worldHitPoint, normal, false);

            float radius = splashRadius >= 0f ? splashRadius : damageData.GetConfig(primaryPart).splashRadius;
            if (radius <= 0.01f || hitboxes == null) return;

            for (int i = 0; i < hitboxes.Length; i++)
            {
                JetPartHitbox hb = hitboxes[i];
                if (hb == null || hb.PartType == primaryPart || hb.PartCollider == null) continue;

                Vector3 closest = hb.PartCollider.ClosestPoint(worldHitPoint);
                float dist = Vector3.Distance(worldHitPoint, closest);
                if (dist <= radius)
                {
                    float falloff = 1f - (dist / radius);
                    Vector3 splashNormal = (closest - worldHitPoint);
                    if (splashNormal.sqrMagnitude < 0.0001f) splashNormal = normal;
                    ApplyDamageAtPoint(hb.PartType, energy * falloff * 0.65f, closest, splashNormal.normalized, false);
                }
            }
        }

        public void TriggerPilotLost()
        {
            lastDamageReason = "other";
            TriggerDestruction(JetDestructionCause.PilotLost);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (damageData == null || IsDestroyed || Time.time < spawnGraceUntilTime) return;

            float relSpeed = collision.relativeVelocity.magnitude;
            if (relSpeed < damageData.minDamageImpactSpeed) return;

            lastCollisionObject = collision.collider != null ? collision.collider.name : "Unknown";
            lastCollisionSpeed = relSpeed;

            float sinkSpeed = Mathf.Abs(collision.relativeVelocity.y);
            bool gearDown = flightController != null && flightController.GearDeployed;
            float pitchDeg = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float rollDeg = Vector3.SignedAngle(transform.up, Vector3.up, transform.forward);

            // Safe gear-down landing causes no damage.
            if (gearDown &&
                sinkSpeed <= damageData.safeLandingSinkSpeed &&
                Mathf.Abs(pitchDeg) <= damageData.safeLandingMaxAngleDeg &&
                Mathf.Abs(rollDeg) <= damageData.safeLandingMaxAngleDeg)
            {
                return;
            }

            float mass = rb != null ? rb.mass : 10000f;
            float baseEnergy = 0.5f * mass * relSpeed * relSpeed * damageData.impactEnergyScale;

            int count = collision.contactCount;
            bool hasFuselageContact = false;
            bool wingOnly = count > 0;
            bool hitLeft = false;
            bool hitRight = false;
            float maxNormalSpeed = 0f;
            Vector3 wingLeftPoint = Vector3.zero, wingLeftNormal = Vector3.up;
            Vector3 wingRightPoint = Vector3.zero, wingRightNormal = Vector3.up;
            for (int i = 0; i < count; i++)
            {
                ContactPoint cp = collision.GetContact(i);
                float nSpd = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, cp.normal));
                if (nSpd > maxNormalSpeed) maxNormalSpeed = nSpd;

                JetPartType part = ResolvePartFromCollider(cp.thisCollider, cp.point);
                if (part == JetPartType.Fuselage) hasFuselageContact = true;
                if (part == JetPartType.WingLeft)
                {
                    hitLeft = true;
                    wingLeftPoint = cp.point;
                    wingLeftNormal = cp.normal;
                }
                else if (part == JetPartType.WingRight)
                {
                    hitRight = true;
                    wingRightPoint = cp.point;
                    wingRightNormal = cp.normal;
                }
                else wingOnly = false;
            }

            // Only a nose or belly (Fuselage) strike above extreme normal/sink thresholds triggers an instant Crash.
            bool extremeImpact = hasFuselageContact &&
                                 (sinkSpeed >= damageData.extremeSinkSpeed || maxNormalSpeed >= damageData.extremeImpactSpeed);
            lastDamageReason = extremeImpact ? "extreme impact" : "ground collision";

            // Non-fuselage wingtip/wing ground scrape only damages that wing(s), never triggers a crash.
            if (wingOnly && (hitLeft || hitRight))
            {
                float scrapeEnergy = baseEnergy * damageData.wingScrapeEnergyScale;
                if (hitLeft)
                {
                    float dmgL = ApplyDamageAtPoint(JetPartType.WingLeft, scrapeEnergy, wingLeftPoint, wingLeftNormal, true);
                    Debug.Log($"[CollisionDamage] part={JetPartType.WingLeft}, speed={relSpeed:0.0}, energy={scrapeEnergy:0.0}, dmg={dmgL:0.00}, cond={GetCondition(JetPartType.WingLeft):0.00}");
                }
                if (hitRight)
                {
                    float dmgR = ApplyDamageAtPoint(JetPartType.WingRight, scrapeEnergy, wingRightPoint, wingRightNormal, true);
                    Debug.Log($"[CollisionDamage] part={JetPartType.WingRight}, speed={relSpeed:0.0}, energy={scrapeEnergy:0.0}, dmg={dmgR:0.00}, cond={GetCondition(JetPartType.WingRight):0.00}");
                }
                return;
            }

            // Hard landing with gear down (4 to 12 m/s sink) damages gear first, then wings lightly, and stays flyable.
            if (gearDown && !extremeImpact && sinkSpeed <= 12f)
            {
                float gearEnergy = baseEnergy * 0.45f;
                float dmgGN = ApplyDamage(JetPartType.GearNose, gearEnergy);
                float dmgGL = ApplyDamage(JetPartType.GearLeft, gearEnergy);
                float dmgGR = ApplyDamage(JetPartType.GearRight, gearEnergy);
                float wingEnergy = baseEnergy * damageData.bellySideWingMultiplier * damageData.hardLandingWingDamageScale * 0.5f;
                float dmgL = ApplyDamage(JetPartType.WingLeft, wingEnergy);
                float dmgR = ApplyDamage(JetPartType.WingRight, wingEnergy);
                Debug.Log($"[CollisionDamage] part=HardLanding(Gear/Wing), speed={relSpeed:0.0}, energy={gearEnergy:0.0}/{wingEnergy:0.0}, dmg=N:{dmgGN:0.00}/L:{dmgGL:0.00}/R:{dmgGR:0.00}/WL:{dmgL:0.00}/WR:{dmgR:0.00}");
                return;
            }

            // Gear-up belly landing damages fuselage and wings only when Fuselage actually contacted ground.
            if (!gearDown && !extremeImpact && hasFuselageContact)
            {
                float fusEnergy = baseEnergy * 0.45f;
                float wingEnergy = baseEnergy * damageData.bellySideWingMultiplier * 0.35f;
                float dmgF = ApplyDamage(JetPartType.Fuselage, fusEnergy);
                float dmgL = ApplyDamage(JetPartType.WingLeft, wingEnergy);
                float dmgR = ApplyDamage(JetPartType.WingRight, wingEnergy);
                Debug.Log($"[CollisionDamage] part=BellyLanding(Fus/Wing), speed={relSpeed:0.0}, energy={fusEnergy:0.0}/{wingEnergy:0.0}, dmg=F:{dmgF:0.00}/WL:{dmgL:0.00}/WR:{dmgR:0.00}");
                return;
            }

            // Accumulate per-part energy across contacts (zero allocations) so multi-contact hits aren't diluted below armour.
            for (int i = 0; i < pendingPartEnergy.Length; i++) pendingPartEnergy[i] = 0f;

            for (int i = 0; i < count; i++)
            {
                ContactPoint cp = collision.GetContact(i);
                JetPartType part = ResolvePartFromCollider(cp.thisCollider, cp.point);
                float normalDot = Mathf.Max(0.35f, Mathf.Abs(Vector3.Dot(collision.relativeVelocity.normalized, cp.normal)));
                Vector3 localNormal = transform.InverseTransformDirection(cp.normal);
                float dirMult = GetDirectionalMultiplier(part, localNormal);
                float contactEnergy = baseEnergy * normalDot * dirMult / Mathf.Max(1, count * 0.5f);

                if (contactEnergy > pendingPartEnergy[(int)part])
                {
                    pendingPartEnergy[(int)part] = contactEnergy;
                    pendingPartHitPoint[(int)part] = cp.point;
                    pendingPartHitNormal[(int)part] = cp.normal;
                }
            }

            if (extremeImpact && !IsDestroyed)
            {
                TriggerDestruction(JetDestructionCause.Crash);
            }

            for (int i = 0; i < (int)JetPartType.Count; i++)
            {
                float e = pendingPartEnergy[i];
                if (e <= 0f) continue;

                JetPartType part = (JetPartType)i;
                float dmg = ApplyDamageAtPoint(part, e, pendingPartHitPoint[i], pendingPartHitNormal[i], true);
                Debug.Log($"[CollisionDamage] part={part}, speed={relSpeed:0.0}, energy={e:0.0}, dmg={dmg:0.00}, cond={GetCondition(part):0.00}");
            }
        }

        private JetPartType ResolvePartFromCollider(Collider col, Vector3 worldPoint)
        {
            if (col != null)
            {
                var hb = col.GetComponent<JetPartHitbox>();
                if (hb != null) return hb.PartType;
                if (col.name == "Wheel_Front") return JetPartType.GearNose;
                if (col.name == "Wheel_L") return JetPartType.GearLeft;
                if (col.name == "Wheel_R") return JetPartType.GearRight;
            }

            if (hitboxes == null || hitboxes.Length == 0) return JetPartType.Fuselage;

            JetPartType best = JetPartType.Fuselage;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < hitboxes.Length; i++)
            {
                JetPartHitbox hb = hitboxes[i];
                if (hb == null || hb.PartCollider == null) continue;
                Vector3 closest = hb.PartCollider.ClosestPoint(worldPoint);
                float dSq = (worldPoint - closest).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = hb.PartType;
                }
            }
            return best;
        }

        private float GetDirectionalMultiplier(JetPartType part, Vector3 localNormal)
        {
            bool bellyOrSide = Mathf.Abs(localNormal.y) > 0.5f || Mathf.Abs(localNormal.x) > 0.5f;
            bool noseHit = localNormal.z < -0.4f;

            if (bellyOrSide && (part == JetPartType.WingLeft || part == JetPartType.WingRight))
            {
                return damageData.bellySideWingMultiplier;
            }

            if (noseHit && (part == JetPartType.Engine || part == JetPartType.Fuselage))
            {
                return damageData.noseEngineMultiplier;
            }

            return 1f;
        }

        private void EvaluateConsequences()
        {
            if (IsDestroyed || damageData == null) return;

            if (conditions[(int)JetPartType.Fuselage] <= 0.0001f)
            {
                if (string.IsNullOrEmpty(lastDamageReason) || lastDamageReason == "other")
                {
                    lastDamageReason = "fuselage 0";
                }
                TriggerDestruction(JetDestructionCause.StructuralFailure);
            }
        }

        private void TriggerDestruction(JetDestructionCause cause)
        {
            if (IsDestroyed || cause == JetDestructionCause.None) return;
            if (Time.time < spawnGraceUntilTime && cause != JetDestructionCause.PilotLost) return;
            float spd = rb != null && !rb.isKinematic ? rb.linearVelocity.magnitude : lastCollisionSpeed;
            JetCombat.Weapons.TeamId team = JetCombat.Weapons.UnitTeam.GetTeam(this);
            Debug.LogWarning($"[DESTROY] unit={name} cause={cause} ({lastDamageReason}) source={lastCollisionObject} team={team} pos={transform.position:F1} alt={transform.position.y:0.0} spd={spd:0.0}");
            Debug.LogError(
                $"[JetDestroyed] reason={lastDamageReason} ({cause}), obj={lastCollisionObject}, speed={spd:0.0}, " +
                $"parts=(Fus:{conditions[0]:0.00} Eng:{conditions[1]:0.00} WL:{conditions[2]:0.00} WR:{conditions[3]:0.00} " +
                $"Tail:{conditions[4]:0.00} GN:{conditions[5]:0.00} GL:{conditions[6]:0.00} GR:{conditions[7]:0.00})");
            DestructionCause = cause;

            if (explosionParticles != null)
            {
                explosionParticles.Play(true);
            }
            if (JetCombat.VFX.VFXPoolManager.Instance != null)
            {
                JetCombat.VFX.VFXPoolManager.PlayOneShot(JetCombat.VFX.VfxType.AirExplosion, transform.position, Quaternion.identity, 1.2f, false, Vector3.up);
                JetCombat.VFX.VFXPoolManager.AttachPersistentFire(transform, Vector3.zero, 1.35f, 25f, 35f);
            }

            OnJetDestroyed?.Invoke(cause);
        }
    }
}
