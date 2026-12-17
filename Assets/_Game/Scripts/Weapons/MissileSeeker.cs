using UnityEngine;

namespace JetCombat.Weapons
{
    public enum SeekerState
    {
        Idle = 0,
        Searching = 1,
        Acquiring = 2,
        Locked = 3
    }

    /// <summary>
    /// Heat-seeking missile seeker: gradual distance-scaled lock on aim-hovered HeatSources,
    /// cursor-independent lock hold within maxTrackAngleDeg (60 deg) + range + terrain LOS
    /// with a 1 s break grace timer, and post-break drain. Zero per-frame allocations.
    /// </summary>
    public class MissileSeeker : MonoBehaviour
    {
        [SerializeField] private MissileData missileData;
        [SerializeField] private AudioSource lockToneSource;

        private bool seekerActive;
        private LockAcquisitionMode lockMode = LockAcquisitionMode.Auto;
        private SeekerState currentState = SeekerState.Idle;
        private HeatSource trackingTarget;
        private float lockProgress;
        private float outOfLimitsTimer;
        private bool lockBrokenDraining;

        private bool hasCustomAimRay;
        private Vector3 aimOrigin;
        private Vector3 aimDirection;
        private UnityEngine.Camera aimCamera;

        public MissileData Data => missileData;
        public LockAcquisitionMode LockMode => lockMode;
        public SeekerState State => currentState;
        public float LockProgress => lockProgress;
        public HeatSource TrackingTarget => trackingTarget;
        public HeatSource LockedTarget => currentState == SeekerState.Locked && trackingTarget != null && trackingTarget.gameObject.activeInHierarchy ? trackingTarget : null;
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
            lockToneSource.volume = missileData != null ? missileData.lockToneVolume : 0.08f;
            lockToneSource.clip = CreateToneClip(missileData != null ? missileData.lockToneFreqHz : 880f);
        }

        private void OnDisable()
        {
            SetSeekerActive(false);
        }

        public void SetMissileData(MissileData data)
        {
            if (data != null) missileData = data;
        }

        public void SetLockMode(LockAcquisitionMode mode)
        {
            if (lockMode == mode) return;
            lockMode = mode;
            if (currentState != SeekerState.Locked)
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
            SetState(seekerActive ? SeekerState.Searching : SeekerState.Idle);
        }

        public void SetSeekerActive(bool active)
        {
            seekerActive = active;
            if (!seekerActive)
            {
                ReleaseLock();
            }
            else if (currentState == SeekerState.Idle)
            {
                SetState(SeekerState.Searching);
            }
        }

        private void Update()
        {
            if (!seekerActive || missileData == null)
            {
                if (currentState != SeekerState.Idle) ReleaseLock();
                return;
            }

            Vector3 rayOrig = hasCustomAimRay ? aimOrigin : transform.position;
            Vector3 rayDir = hasCustomAimRay ? aimDirection : transform.forward;
            float dt = Time.deltaTime;

            if (currentState == SeekerState.Locked)
            {
                if (IsWithinHoldLimits(trackingTarget))
                {
                    outOfLimitsTimer = 0f;
                    return;
                }

                outOfLimitsTimer += dt;
                if (outOfLimitsTimer >= missileData.lockBreakGraceTime)
                {
                    lockBrokenDraining = true;
                    outOfLimitsTimer = 0f;
                    SetState(SeekerState.Acquiring);
                }
                return;
            }

            if (lockBrokenDraining)
            {
                lockProgress = Mathf.Max(0f, lockProgress - missileData.lockDrainRate * dt);
                if (lockProgress <= 0f || trackingTarget == null || !trackingTarget.gameObject.activeInHierarchy)
                {
                    ReleaseLock();
                }
                return;
            }

            HeatSource candidate = lockMode == LockAcquisitionMode.Auto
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
                SetState(SeekerState.Searching);
                return;
            }

            if (candidate == trackingTarget)
            {
                float dist = Vector3.Distance(transform.position, trackingTarget.WorldPosition);
                float tRange = Mathf.Clamp01(dist / Mathf.Max(missileData.seekerMaxRange, 1f));
                float minT = lockMode == LockAcquisitionMode.Auto ? missileData.autoMinLockTime : missileData.manualMinLockTime;
                float maxT = lockMode == LockAcquisitionMode.Auto ? missileData.autoMaxLockTime : missileData.manualMaxLockTime;
                float lockTime = Mathf.Max(0.1f, Mathf.Lerp(minT, maxT, tRange));
                lockProgress = Mathf.Clamp01(lockProgress + dt / lockTime);
                SetState(lockProgress >= 1f ? SeekerState.Locked : SeekerState.Acquiring);
            }
            else
            {
                lockProgress = Mathf.Max(0f, lockProgress - missileData.lockDrainRate * dt);
                if (lockProgress <= 0f)
                {
                    ReleaseLock();
                }
                else
                {
                    SetState(SeekerState.Acquiring);
                }
            }
        }

        private bool IsWithinHoldLimits(HeatSource src)
        {
            if (src == null || src.IsFlare || !src.gameObject.activeInHierarchy) return false;
            if (src.HeatValue < missileData.minLockHeat) return false;

            Vector3 origin = transform.position;
            Vector3 toTarget = src.WorldPosition - origin;
            float distSq = toTarget.sqrMagnitude;
            if (distSq > missileData.seekerMaxRange * missileData.seekerMaxRange || distSq < 1f) return false;

            float noseAngle = Vector3.Angle(transform.forward, toTarget);
            if (noseAngle > missileData.maxTrackAngleDeg) return false;

            return HasClearTerrainLos(origin, src.WorldPosition, src.transform.root);
        }

        private float emptyCandidateLogTime;

        private HeatSource FindAutoTarget()
        {
            var sources = HeatSource.ActiveSources;
            if (sources.Count == 0 && Time.time >= emptyCandidateLogTime)
            {
                emptyCandidateLogTime = Time.time + 3f;
                Debug.LogWarning("[MissileSeeker] HeatSource.ActiveSources is empty (no heat lock candidates).");
            }
            float maxRangeSq = missileData.seekerMaxRange * missileData.seekerMaxRange;
            float autoConeDeg = missileData.autoLockConeHalfAngleDeg;
            float minHeat = missileData.minLockHeat;
            Vector3 origin = transform.position;
            Vector3 fwd = transform.forward;

            HeatSource best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < sources.Count; i++)
            {
                HeatSource src = sources[i];
                if (src == null || src.IsFlare || src.HeatValue < minHeat || !src.gameObject.activeInHierarchy) continue;
                if (src.transform.IsChildOf(transform) || !UnitTeam.AreHostile(this, src)) continue;

                Vector3 toTarget = src.WorldPosition - origin;
                float distSq = toTarget.sqrMagnitude;
                if (distSq > maxRangeSq || distSq < 1f) continue;

                float angle = Vector3.Angle(fwd, toTarget);
                if (angle > autoConeDeg) continue;

                if (!HasClearTerrainLos(origin, src.WorldPosition, src.transform.root)) continue;

                float score = src.HeatValue / (1f + angle * 0.25f + Mathf.Sqrt(distSq) * 0.0005f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = src;
                }
            }

            return best;
        }

        private HeatSource FindHoveredTarget(Vector3 rayOrig, Vector3 rayDir)
        {
            var sources = HeatSource.ActiveSources;
            UnityEngine.Camera cam = aimCamera != null ? aimCamera : UnityEngine.Camera.main;
            float maxDrawDist = cam != null ? cam.farClipPlane : 20000f;
            float maxDrawDistSq = maxDrawDist * maxDrawDist;
            float hoverDeg = missileData.aimHoverAngleDeg;
            float minHeat = missileData.minLockHeat;

            HeatSource best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < sources.Count; i++)
            {
                HeatSource src = sources[i];
                if (src == null || src.IsFlare || src.HeatValue < minHeat || !src.gameObject.activeInHierarchy) continue;
                if (src.transform.IsChildOf(transform) || !UnitTeam.AreHostile(this, src)) continue;

                Vector3 targetPos = src.WorldPosition;
                Vector3 toTarget = targetPos - rayOrig;
                float distSq = toTarget.sqrMagnitude;
                if (distSq > maxDrawDistSq || distSq < 1f) continue;

                if (cam != null)
                {
                    Vector3 vp = cam.WorldToViewportPoint(targetPos);
                    if (vp.z <= 0.1f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) continue;
                }

                float aimAngle = Vector3.Angle(rayDir, toTarget);
                if (aimAngle > hoverDeg) continue;

                if (!HasClearTerrainLos(rayOrig, targetPos, src.transform.root)) continue;

                float score = src.HeatValue / (1f + aimAngle * 0.25f + Mathf.Sqrt(distSq) * 0.0005f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = src;
                }
            }

            return best;
        }

        private bool HasClearTerrainLos(Vector3 origin, Vector3 targetPos, Transform targetRoot)
        {
            if (Physics.Linecast(origin, targetPos, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                Transform hitRoot = hit.transform != null ? hit.transform.root : null;
                if (hitRoot != transform.root && hitRoot != targetRoot) return false;
            }
            return true;
        }

        private void SetState(SeekerState next)
        {
            if (currentState == next) return;
            currentState = next;

            if (lockToneSource != null)
            {
                if (next == SeekerState.Locked)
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
            AudioClip clip = AudioClip.Create("SeekerLockTonePlaceholder", length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
