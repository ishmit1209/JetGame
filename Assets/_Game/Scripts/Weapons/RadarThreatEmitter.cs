using System.Collections.Generic;
using JetCombat.Flight;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Enemy radar threat emitter using the same gradual lock, forward cone, maxTrackAngleDeg hold,
    /// terrain LOS, and lockBreakGraceTime rules as the player's RadarSeeker.
    /// Ground radars can scan 360 deg (useForwardCone = false) while AI jets use their forward cone.
    /// </summary>
    public class RadarThreatEmitter : MonoBehaviour
    {
        public static readonly List<RadarThreatEmitter> ActiveEmitters = new List<RadarThreatEmitter>(16);
        public static bool SuppressAllEmitters;

        [SerializeField] private MissileData radarMissileData;
        [SerializeField, Min(500f)] private float fallbackLockRange = 4500f;
        [SerializeField, Min(500f)] private float maxEngagementRange = 4500f;
        [SerializeField] private bool useForwardCone = true;
        [SerializeField] private bool emitterEnabled = true;

        private RadarTarget trackingTarget;
        private float lockProgress;
        private float outOfLimitsTimer;
        private bool isLocked;

        public RadarTarget LockedTarget => emitterEnabled && isLocked ? trackingTarget : null;
        public float LockProgress => lockProgress;
        public bool UseForwardCone => useForwardCone;

        public void Configure(MissileData data, bool forwardCone)
        {
            if (data != null) radarMissileData = data;
            useForwardCone = forwardCone;
        }

        private void OnEnable()
        {
            if (!ActiveEmitters.Contains(this)) ActiveEmitters.Add(this);
        }

        private void OnDisable()
        {
            ActiveEmitters.Remove(this);
            ResetLock();
        }

        private void ResetLock()
        {
            trackingTarget = null;
            lockProgress = 0f;
            outOfLimitsTimer = 0f;
            isLocked = false;
        }

        private void FixedUpdate()
        {
            if (SuppressAllEmitters || !emitterEnabled)
            {
                ResetLock();
                return;
            }

            float dt = Time.fixedDeltaTime;
            float dataRange = radarMissileData != null ? radarMissileData.seekerMaxRange : fallbackLockRange;
            float maxRange = Mathf.Min(dataRange, maxEngagementRange);
            float acquireCone = radarMissileData != null ? radarMissileData.seekerConeHalfAngleDeg : 40f;
            float holdCone = radarMissileData != null ? radarMissileData.maxTrackAngleDeg : 48f;
            float minLockT = radarMissileData != null ? radarMissileData.autoMinLockTime : 1.8f;
            float maxLockT = radarMissileData != null ? radarMissileData.autoMaxLockTime : 3.8f;
            float drainRate = radarMissileData != null ? radarMissileData.lockDrainRate : 0.55f;
            float graceTime = radarMissileData != null ? radarMissileData.lockBreakGraceTime : 0.65f;

            if (isLocked)
            {
                if (IsTargetValid(trackingTarget, maxRange, useForwardCone ? holdCone : 180f))
                {
                    outOfLimitsTimer = 0f;
                    return;
                }

                outOfLimitsTimer += dt;
                if (outOfLimitsTimer >= graceTime)
                {
                    ResetLock();
                }
                return;
            }

            if (trackingTarget != null && !IsTargetValid(trackingTarget, maxRange, useForwardCone ? acquireCone : 180f))
            {
                lockProgress = Mathf.Max(0f, lockProgress - drainRate * dt);
                if (lockProgress <= 0f) ResetLock();
                return;
            }

            if (trackingTarget == null)
            {
                trackingTarget = FindBestTarget(maxRange, useForwardCone ? acquireCone : 180f);
                lockProgress = 0f;
                if (trackingTarget == null) return;
            }

            float dist = Vector3.Distance(transform.position, trackingTarget.WorldPosition);
            float tRange = Mathf.Clamp01(dist / Mathf.Max(maxRange, 1f));
            float lockTime = Mathf.Max(0.1f, Mathf.Lerp(minLockT, maxLockT, tRange));
            lockProgress = Mathf.Clamp01(lockProgress + dt / lockTime);
            if (lockProgress >= 1f)
            {
                isLocked = true;
                outOfLimitsTimer = 0f;
            }
        }

        private bool IsTargetValid(RadarTarget tgt, float maxRange, float maxConeDeg)
        {
            if (tgt == null || !tgt.gameObject.activeInHierarchy) return false;
            if (tgt.transform.IsChildOf(transform) || !UnitTeam.AreHostile(this, tgt)) return false;
            if (tgt.GetComponentInParent<FlightController>() == null) return false;
            var tgtRb = tgt.GetComponentInParent<Rigidbody>();
            if (tgtRb != null && tgtRb.isKinematic) return false;

            Vector3 origin = transform.position;
            Vector3 toT = tgt.WorldPosition - origin;
            float distSq = toT.sqrMagnitude;
            if (distSq > maxRange * maxRange || distSq < 4f) return false;

            if (maxConeDeg < 179f && Vector3.Angle(transform.forward, toT) > maxConeDeg) return false;

            if (Physics.Linecast(origin, tgt.WorldPosition, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                Transform hitRoot = hit.transform != null ? hit.transform.root : null;
                if (hitRoot != transform.root && hitRoot != tgt.transform.root) return false;
            }
            return true;
        }

        private RadarTarget FindBestTarget(float maxRange, float maxConeDeg)
        {
            var targets = RadarTarget.ActiveTargets;
            Vector3 origin = transform.position;
            float maxSq = maxRange * maxRange;
            RadarTarget best = null;
            float bestDistSq = maxSq;

            for (int i = 0; i < targets.Count; i++)
            {
                RadarTarget tgt = targets[i];
                if (!IsTargetValid(tgt, maxRange, maxConeDeg)) continue;
                float dSq = (tgt.WorldPosition - origin).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = tgt;
                }
            }

            return best;
        }
    }
}
