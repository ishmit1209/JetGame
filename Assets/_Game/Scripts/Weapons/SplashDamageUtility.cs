using System.Collections.Generic;
using JetCombat.Damage;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Zero-allocation Physics.OverlapSphereNonAlloc splash damage helper with distance falloff,
    /// terrain/building occlusion check, and per-explosion duplicate-hit guard for chain explosions.
    /// </summary>
    public static class SplashDamageUtility
    {
        private static readonly Collider[] HitBuffer = new Collider[64];
        private static readonly HashSet<GroundTarget> HitGroundTargets = new HashSet<GroundTarget>(32);
        private static readonly HashSet<DamageReceiver> HitReceivers = new HashSet<DamageReceiver>(16);

        public static void ApplySplash(
            Vector3 center,
            float radius,
            float baseDamage,
            float innerKillRadius,
            GameObject ignoreRoot,
            string sourceReason,
            string sourceName,
            TeamId shooterTeam = TeamId.Neutral)
        {
            if (radius <= 0.1f || baseDamage <= 0f) return;

            HitGroundTargets.Clear();
            HitReceivers.Clear();

            int hitCount = Physics.OverlapSphereNonAlloc(center, radius, HitBuffer, ~0, QueryTriggerInteraction.Ignore);
            Transform ignoreTransform = ignoreRoot != null ? ignoreRoot.transform.root : null;

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = HitBuffer[i];
                if (col == null) continue;
                Transform colRoot = col.transform.root;
                if (ignoreTransform != null && colRoot == ignoreTransform) continue;

                Vector3 closest = col.ClosestPoint(center);
                float dist = Vector3.Distance(center, closest);

                if (IsOccludedByTerrainOrBuilding(center, closest, ignoreTransform, colRoot)) continue;

                var target = col.GetComponentInParent<GroundTarget>();
                if (target != null && !target.IsDestroyed && HitGroundTargets.Add(target))
                {
                    if (shooterTeam != TeamId.Neutral && UnitTeam.GetTeam(target) == shooterTeam) continue;
                    float applied = dist <= innerKillRadius
                        ? Mathf.Max(baseDamage, target.Health + 10f)
                        : baseDamage * Mathf.Clamp01(1f - dist / Mathf.Max(radius, 0.1f));
                    if (applied > 0.01f)
                    {
                        target.ApplyDamage(applied);
                    }
                    continue;
                }

                var hb = col.GetComponent<JetPartHitbox>();
                if (hb != null && hb.Receiver != null && !hb.Receiver.IsDestroyed && HitReceivers.Add(hb.Receiver))
                {
                    if (shooterTeam != TeamId.Neutral && UnitTeam.GetTeam(hb.Receiver) == shooterTeam) continue;
                    float falloff = Mathf.Clamp01(1f - dist / Mathf.Max(radius, 0.1f));
                    if (falloff > 0.01f)
                    {
                        hb.Receiver.ApplyHitDamage(hb.PartType, closest, baseDamage * falloff, radius * 0.6f, sourceReason, sourceName);
                    }
                }
            }
        }

        private static bool IsOccludedByTerrainOrBuilding(Vector3 center, Vector3 targetPoint, Transform ignoreRoot, Transform targetRoot)
        {
            Vector3 a = center + Vector3.up * 0.5f;
            Vector3 b = targetPoint + Vector3.up * 0.5f;
            if ((b - a).sqrMagnitude < 1f) return false;

            if (Physics.Linecast(a, b, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                Transform hitRoot = hit.transform != null ? hit.transform.root : null;
                if (hitRoot == targetRoot || (ignoreRoot != null && hitRoot == ignoreRoot)) return false;
                return true;
            }
            return false;
        }
    }
}
