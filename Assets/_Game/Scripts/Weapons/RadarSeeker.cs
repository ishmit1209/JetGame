using UnityEngine;

namespace JetCombat.Weapons
{
    public enum RadarSeekerState
    {
        Idle = 0,
        Searching = 1,
        Acquiring = 2,
        Locked = 3
    }

    /// <summary>
    /// Radar missile seeker: gradual distance-scaled lock on aim-hovered RadarTargets,
    /// cursor-independent lock hold within maxTrackAngleDeg (70 deg) + range + terrain LOS
    /// with a 1 s break grace timer, and post-break drain. Zero per-frame allocations.
    /// </summary>
    public class RadarSeeker : MonoBehaviour
    {
        [SerializeField] private MissileData radarMissileData;
        [SerializeField] private AudioSource lockToneSource;

        private bool radarActive;
        private LockAcquisitionMode lockMode = LockAcquisitionMode.Auto;
        private RadarSeekerState currentState = RadarSeekerState.Idle;
        private RadarTarget trackingTarget;
        private float lockProgress;
        private float outOfLimitsTimer;
        private bool lockBrokenDraining;

        private bool hasCustomAimRay;
        private Vector3 aimOrigin;
        private Vector3 aimDirection;
        private UnityEngine.Camera aimCamera;

        public MissileData Data => radarMissileData;
        public LockAcquisitionMode LockMode => lockMode;
        public RadarSeekerState State => currentState;
        public float LockProgress => lockProgress;
        public RadarTarget TrackingTarget => trackingTarget;
        public RadarTarget LockedTarget => currentState == RadarSeekerState.Locked && trackingTarget != null && trackingTarget.gameObject.activeInHierarchy ? trackingTarget : null;
        public bool HasLock => LockedTarget != null;

        private void Awake()
        {
            if (lockToneSource == null)
            {
                lockToneSource = gameObject.AddComponent<AudioSource>();
            }
            lockToneSource.playOnAwake = false;
            lockToneSource.loop = true;
            lockToneSource.spatialBlend = 0f;
            lockToneSource.volume = radarMissileData != null ? radarMissileData.lockToneVolume : 0.08f;
            lockToneSource.clip = CreateToneClip(1040f);
        }

        private void OnDisable()
        {
            SetRadarActive(false);
        }

        public void SetMissileData(MissileData data)
        {
            if (data != null) radarMissileData = data;
        }

        public void SetLockMode(LockAcquisitionMode mode)
        {
            if (lockMode == mode) return;
            lockMode = mode;
            if (currentState != RadarSeekerState.Locked)
            {
                ReleaseLock();
            }
        }

        public void SetAimRay(Vector3 origin, Vector3 direction)
        {
            hasCustomAimRay = true;
            aimOrigin = origin;
            aimDirection = direction.sqrMagnitude > 0.0001f ? direction.normalized : transform.forward;
        }

        public void SetAimCamera(UnityEngine.Camera cam)
        {
            aimCamera = cam;
        }

        public void ReleaseLock()
        {
            trackingTarget = null;
            lockProgress = 0f;
            outOfLimitsTimer = 0f;
            lockBrokenDraining = false;
            SetState(radarActive ? RadarSeekerState.Searching : RadarSeekerState.Idle);
        }

        public void SetRadarActive(bool active)
        {
            radarActive = active;
            if (!radarActive)
            {
                ReleaseLock();
            }
            else if (currentState == RadarSeekerState.Idle)
            {
                SetState(RadarSeekerState.Searching);
            }
        }

        private void Update()
        {
            if (!radarActive || radarMissileData == null)
            {
                if (currentState != RadarSeekerState.Idle) ReleaseLock();
                return;
            }

            Vector3 rayOrig = hasCustomAimRay ? aimOrigin : transform.position;
            Vector3 rayDir = hasCustomAimRay ? aimDirection : transform.forward;
            float dt = Time.deltaTime;

            if (currentState == RadarSeekerState.Locked)
            {
                if (IsWithinHoldLimits(trackingTarget))
                {
                    outOfLimitsTimer = 0f;
                    return;
                }

                outOfLimitsTimer += dt;
                if (outOfLimitsTimer >= radarMissileData.lockBreakGraceTime)
                {
                    lockBrokenDraining = true;
                    outOfLimitsTimer = 0f;
                    SetState(RadarSeekerState.Acquiring);
                }
                return;
            }

            if (lockBrokenDraining)
            {
                lockProgress = Mathf.Max(0f, lockProgress - radarMissileData.lockDrainRate * dt);
                if (lockProgress <= 0f || trackingTarget == null || !trackingTarget.gameObject.activeInHierarchy)
                {
                    ReleaseLock();
                }
                return;
            }

            RadarTarget candidate = lockMode == LockAcquisitionMode.Auto
                ? FindAutoTarget()
                : FindHoveredTarget(rayOrig, rayDir);
            if (candidate != null && candidate != trackingTarget)
            {
                trackingTarget = candidate;
                lockProgress = 0f;
                outOfLimitsTimer = 0f;
            }

            if (trackingTarget == null)
            {
                lockProgress = 0f;
                SetState(RadarSeekerState.Searching);
                return;
            }

            if (candidate == trackingTarget)
            {
                float dist = Vector3.Distance(transform.position, trackingTarget.WorldPosition);
                float tRange = Mathf.Clamp01(dist / Mathf.Max(radarMissileData.seekerMaxRange, 1f));
                float minT = lockMode == LockAcquisitionMode.Auto ? radarMissileData.autoMinLockTime : radarMissileData.manualMinLockTime;
                float maxT = lockMode == LockAcquisitionMode.Auto ? radarMissileData.autoMaxLockTime : radarMissileData.manualMaxLockTime;
                float lockTime = Mathf.Max(0.1f, Mathf.Lerp(minT, maxT, tRange));
                lockProgress = Mathf.Clamp01(lockProgress + dt / lockTime);
                SetState(lockProgress >= 1f ? RadarSeekerState.Locked : RadarSeekerState.Acquiring);
            }
            else
            {
                lockProgress = Mathf.Max(0f, lockProgress - radarMissileData.lockDrainRate * dt);
                if (lockProgress <= 0f)
                {
                    ReleaseLock();
                }
                else
                {
                    SetState(RadarSeekerState.Acquiring);
                }
            }
        }

        private bool IsWithinHoldLimits(RadarTarget target)
        {
            if (target == null || !target.gameObject.activeInHierarchy) return false;

            Vector3 origin = transform.position;
            Vector3 toTarget = target.WorldPosition - origin;
            float distSq = toTarget.sqrMagnitude;
            if (distSq > radarMissileData.seekerMaxRange * radarMissileData.seekerMaxRange || distSq < 4f) return false;

            float noseAngle = Vector3.Angle(transform.forward, toTarget);
            if (noseAngle > radarMissileData.maxTrackAngleDeg) return false;

            return HasClearTerrainHorizon(origin, target.WorldPosition, target.transform.root);
        }

        private bool HasClearTerrainHorizon(Vector3 origin, Vector3 targetPos, Transform targetRoot)
        {
            if (Physics.Linecast(origin, targetPos, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                Transform hitRoot = hit.transform != null ? hit.transform.root : null;
                if (hitRoot != transform.root && hitRoot != targetRoot) return false;
            }
            return true;
        }

        private RadarTarget FindAutoTarget()
        {
            var targets = RadarTarget.ActiveTargets;
            Vector3 origin = transform.position;
            Vector3 fwd = transform.forward;
            float maxRangeSq = radarMissileData.seekerMaxRange * radarMissileData.seekerMaxRange;
            float autoConeDeg = radarMissileData.autoLockConeHalfAngleDeg;

            RadarTarget best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < targets.Count; i++)
            {
                RadarTarget tgt = targets[i];
                if (tgt == null || !tgt.gameObject.activeInHierarchy) continue;
                if (tgt.transform.IsChildOf(transform) || !UnitTeam.AreHostile(this, tgt)) continue;

                Vector3 toT = tgt.WorldPosition - origin;
                float distSq = toT.sqrMagnitude;
                if (distSq > maxRangeSq || distSq < 4f) continue;

                float angle = Vector3.Angle(fwd, toT);
                if (angle > autoConeDeg) continue;

                if (!HasClearTerrainHorizon(origin, tgt.WorldPosition, tgt.transform.root)) continue;

                float score = tgt.RadarCrossSection / (1f + angle * 0.25f + Mathf.Sqrt(distSq) * 0.0005f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = tgt;
                }
            }

            return best;
        }

        private RadarTarget FindHoveredTarget(Vector3 rayOrig, Vector3 rayDir)
        {
            var targets = RadarTarget.ActiveTargets;
            UnityEngine.Camera cam = aimCamera != null ? aimCamera : UnityEngine.Camera.main;
            float maxDrawDist = cam != null ? cam.farClipPlane : 20000f;
            float maxDrawDistSq = maxDrawDist * maxDrawDist;
            float hoverDeg = radarMissileData.aimHoverAngleDeg;

            RadarTarget best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < targets.Count; i++)
            {
                RadarTarget tgt = targets[i];
                if (tgt == null || !tgt.gameObject.activeInHierarchy) continue;
                if (tgt.transform.IsChildOf(transform) || !UnitTeam.AreHostile(this, tgt)) continue;

                Vector3 targetPos = tgt.WorldPosition;
                Vector3 toT = targetPos - rayOrig;
                float distSq = toT.sqrMagnitude;
                if (distSq > maxDrawDistSq || distSq < 4f) continue;

                if (cam != null)
                {
                    Vector3 vp = cam.WorldToViewportPoint(targetPos);
                    if (vp.z <= 0.1f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) continue;
                }

                float aimAngle = Vector3.Angle(rayDir, toT);
                if (aimAngle > hoverDeg) continue;

                if (!HasClearTerrainHorizon(rayOrig, targetPos, tgt.transform.root)) continue;

                float score = tgt.RadarCrossSection / (1f + aimAngle * 0.25f + Mathf.Sqrt(distSq) * 0.0005f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = tgt;
                }
            }

            return best;
        }

        private void SetState(RadarSeekerState next)
        {
            if (currentState == next) return;
            currentState = next;

            if (lockToneSource != null)
            {
                if (next == RadarSeekerState.Locked)
                {
                    if (!lockToneSource.isPlaying) lockToneSource.Play();
                }
                else
                {
                    if (lockToneSource.isPlaying) lockToneSource.Stop();
                }
            }
        }

        private static AudioClip CreateToneClip(float freqHz)
        {
            int sampleRate = 22050;
            int length = sampleRate / 4;
            float[] samples = new float[length];
            for (int i = 0; i < length; i++)
            {
                samples[i] = Mathf.Sin(2f * Mathf.PI * freqHz * i / sampleRate) * 0.35f;
            }
            AudioClip clip = AudioClip.Create("RadarLockTonePlaceholder", length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
