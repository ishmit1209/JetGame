using JetCombat.Weapons;
using JetCombat.Enemies;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCombat.UI
{
    public enum RwrThreatType
    {
        None = 0,
        RadarTrack = 1,
        HeatMissile = 2,
        RadarMissile = 3,
        HeatLock = 4
    }

    /// <summary>
    /// Radar Warning Receiver (RWR) HUD indicator and warning tone placeholder.
    /// Distinguishes RADAR TRACK, RADAR MSL, and HEAT MSL locked onto the bound aircraft.
    /// Zero per-frame allocations.
    /// </summary>
    public class RWRHUD : MonoBehaviour
    {
        [SerializeField] private GameObject rwrIndicatorRoot;
        [SerializeField] private Image rwrIconImage;
        [SerializeField] private TMP_Text rwrLabelText;
        [SerializeField] private AudioSource rwrToneSource;
        [SerializeField, Min(1f)] private float pulseSpeed = 6f;

        private RadarTarget boundTarget;
        private HeatSource boundHeatTarget;
        private HeadingTapeUI headingTapeUI;
        private RwrThreatType currentThreat = RwrThreatType.None;

        public RwrThreatType CurrentThreat => currentThreat;

        private void Awake()
        {
            if (rwrToneSource == null)
            {
                rwrToneSource = gameObject.AddComponent<AudioSource>();
            }
            rwrToneSource.playOnAwake = false;
            rwrToneSource.loop = true;
            rwrToneSource.spatialBlend = 0f;
            rwrToneSource.volume = 0.08f;
            rwrToneSource.clip = CreateWarningClip();

            if (rwrIndicatorRoot != null)
            {
                rwrIndicatorRoot.SetActive(false);
            }
            headingTapeUI = FindAnyObjectByType<HeadingTapeUI>();
            if (FindAnyObjectByType<PlayerRadarHUD>() == null)
            {
                gameObject.AddComponent<PlayerRadarHUD>();
            }
        }

        public void Bind(RadarTarget target)
        {
            boundTarget = target;
            boundHeatTarget = target != null ? target.transform.root.GetComponentInChildren<HeatSource>(true) : null;
            if (target != null && boundHeatTarget == null)
            {
                boundHeatTarget = target.transform.root.gameObject.AddComponent<HeatSource>();
                boundHeatTarget.Configure(100f, false);
            }
            SetThreat(RwrThreatType.None);
        }

        public void Unbind()
        {
            Bind(null);
        }

        private void LateUpdate()
        {
            RwrThreatType threat = EvaluateThreat(boundTarget, boundHeatTarget, out bool hasMissilePos, out Vector3 nearestMissilePos);
            SetThreat(threat);

            if (headingTapeUI != null)
            {
                headingTapeUI.SetMissileMarker(hasMissilePos, nearestMissilePos);
            }

            if (threat != RwrThreatType.None && rwrIconImage != null)
            {
                float spd = threat == RwrThreatType.RadarTrack ? pulseSpeed * 0.5f : pulseSpeed;
                float alpha = 0.45f + 0.55f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * spd));
                Color c = threat switch
                {
                    RwrThreatType.RadarMissile => new Color(1f, 0.16f, 0.14f, alpha),
                    RwrThreatType.HeatMissile => new Color(1f, 0.52f, 0.12f, alpha),
                    _ => new Color(1f, 0.80f, 0.18f, alpha)
                };
                rwrIconImage.color = c;
            }
        }

        private static RwrThreatType EvaluateThreat(RadarTarget radarTarget, HeatSource heatTarget, out bool hasMissile, out Vector3 nearestMissilePos)
        {
            hasMissile = false;
            nearestMissilePos = Vector3.zero;
            float bestDistSq = float.MaxValue;
            RwrThreatType result = RwrThreatType.None;

            if (radarTarget != null && radarTarget.gameObject.activeInHierarchy)
            {
                Vector3 tgtPos = radarTarget.WorldPosition;
                var radarMissiles = OrdnanceProjectile.ActiveRadarMissiles;
                for (int i = 0; i < radarMissiles.Count; i++)
                {
                    var m = radarMissiles[i];
                    if (m != null && m.LockedRadarTarget == radarTarget)
                    {
                        result = RwrThreatType.RadarMissile;
                        float dSq = (m.transform.position - tgtPos).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            nearestMissilePos = m.transform.position;
                            hasMissile = true;
                        }
                    }
                }
            }

            if (heatTarget != null && heatTarget.gameObject.activeInHierarchy)
            {
                Vector3 tgtPos = heatTarget.WorldPosition;
                var heatMissiles = OrdnanceProjectile.ActiveHeatMissiles;
                for (int i = 0; i < heatMissiles.Count; i++)
                {
                    var m = heatMissiles[i];
                    if (m != null && m.LockedHeatTarget == heatTarget)
                    {
                        if (result == RwrThreatType.None) result = RwrThreatType.HeatMissile;
                        float dSq = (m.transform.position - tgtPos).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            nearestMissilePos = m.transform.position;
                            hasMissile = true;
                        }
                    }
                }
            }

            if (result != RwrThreatType.None) return result;

            if (radarTarget != null && radarTarget.gameObject.activeInHierarchy)
            {
                var emitters = RadarThreatEmitter.ActiveEmitters;
                for (int i = 0; i < emitters.Count; i++)
                {
                    var e = emitters[i];
                    if (e != null && e.LockedTarget == radarTarget) return RwrThreatType.RadarTrack;
                }
            }

            if (GroundEnemyVehicle.HeatPlayerLocking) return RwrThreatType.HeatLock;
            if (GroundEnemyVehicle.RadarPlayerDetected) return RwrThreatType.RadarTrack;

            return RwrThreatType.None;
        }

        private void SetThreat(RwrThreatType threat)
        {
            if (currentThreat == threat) return;
            currentThreat = threat;

            bool active = threat != RwrThreatType.None;
            if (rwrIndicatorRoot != null)
            {
                rwrIndicatorRoot.SetActive(active);
            }
            if (rwrLabelText != null)
            {
                rwrLabelText.text = threat switch
                {
                    RwrThreatType.RadarMissile => "RWR: RADAR MSL",
                    RwrThreatType.HeatMissile => "IR MISSILE LAUNCH",
                    RwrThreatType.HeatLock => "IR MISSILE",
                    RwrThreatType.RadarTrack => "RWR: RADAR TRACK",
                    _ => string.Empty
                };
            }
            if (rwrToneSource != null)
            {
                if (active)
                {
                    rwrToneSource.pitch = threat == RwrThreatType.RadarTrack ? 0.85f : 1.15f;
                    if (!rwrToneSource.isPlaying) rwrToneSource.Play();
                }
                else
                {
                    if (rwrToneSource.isPlaying) rwrToneSource.Stop();
                }
            }
        }

        private static AudioClip CreateWarningClip()
        {
            int sampleRate = 22050;
            int length = sampleRate / 4;
            float[] samples = new float[length];
            for (int i = 0; i < length; i++)
            {
                float env = i < length / 2 ? 1f : 0.1f;
                samples[i] = Mathf.Sin(2f * Mathf.PI * 1420f * i / sampleRate) * 0.35f * env;
            }
            AudioClip clip = AudioClip.Create("RWRWarningTonePlaceholder", length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
