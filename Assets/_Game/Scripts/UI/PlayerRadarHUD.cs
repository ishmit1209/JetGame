using JetCombat.Enemies;
using JetCombat.Flight;
using JetCombat.Missions;
using JetCombat.Settings;
using JetCombat.Weapons;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace JetCombat.UI
{
    /// <summary>
    /// Top-left round radar scope (220x220 px, 85% opacity) mounted directly on FighterHUDCanvas.
    /// Shows only targets visible through RadarDetectionUtility (with 2s fade-out memory),
    /// 10/25/50 km range selector (R key), airbase marker, and RWR status. Zero per-frame allocations.
    /// </summary>
    public class PlayerRadarHUD : MonoBehaviour
    {
        private struct BlipSlot
        {
            public RadarTarget target;
            public Vector3 lastWorldPos;
            public float lastHeadingYaw;
            public float fadeTimer;
            public bool isAir;
            public RectTransform rt;
            public Image img;
        }

        private static readonly float[] RangeOptionsKm = { 10f, 25f, 50f };
        private const int MaxBlips = 28;
        private const int MaxMissiles = 8;
        private const float ScopeRadiusPx = 110f; // 220x220 px
        private const float MemoryFadeSeconds = 2.0f;

        [SerializeField] private Key cycleRangeKey = Key.R;

        private CanvasGroup canvasGroup;
        private RectTransform scopeRoot;
        private RectTransform airbaseBlip;
        private TMP_Text rangeText;
        private TMP_Text rwrStatusText;

        private readonly BlipSlot[] blips = new BlipSlot[MaxBlips];
        private readonly RectTransform[] missileBlips = new RectTransform[MaxMissiles];
        private readonly Image[] missileImages = new Image[MaxMissiles];

        private FlightController playerFlight;
        private Transform airbaseRef;
        private int rangeIndex = 1; // default 25 km
        private bool compactSize;
        private Sprite circleSprite;
        private Sprite triangleSprite;

        public float CurrentRangeMeters => RangeOptionsKm[rangeIndex] * 1000f;

        private void Awake()
        {
            BuildSprites();
            BuildUI();
        }

        private void BuildSprites()
        {
            const int sz = 64;
            var cTex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float half = sz * 0.5f;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(half, half)) / half;
                    float a = d <= 1f ? Mathf.Clamp01((1f - d) * 8f) : 0f;
                    cTex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            cTex.Apply();
            circleSprite = Sprite.Create(cTex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f));

            const int tsz = 32;
            var tTex = new Texture2D(tsz, tsz, TextureFormat.RGBA32, false);
            for (int y = 0; y < tsz; y++)
            {
                float ny = y / (float)(tsz - 1);
                float halfW = (1f - ny) * 0.5f;
                for (int x = 0; x < tsz; x++)
                {
                    float nx = Mathf.Abs(x / (float)(tsz - 1) - 0.5f);
                    tTex.SetPixel(x, y, nx <= halfW ? Color.white : Color.clear);
                }
            }
            tTex.Apply();
            triangleSprite = Sprite.Create(tTex, new Rect(0, 0, tsz, tsz), new Vector2(0.5f, 0.5f));
        }

        private void BuildUI()
        {
            Transform parentCanvas = transform;
            Canvas c = GetComponentInParent<Canvas>();
            if (c != null) parentCanvas = c.transform;

            var rootGo = new GameObject("RadarScope");
            rootGo.transform.SetParent(parentCanvas, false);
            scopeRoot = rootGo.AddComponent<RectTransform>();
            scopeRoot.anchorMin = scopeRoot.anchorMax = new Vector2(0f, 1f);
            scopeRoot.pivot = new Vector2(0f, 1f);
            scopeRoot.anchoredPosition = new Vector2(24f, -24f);
            scopeRoot.sizeDelta = new Vector2(ScopeRadiusPx * 2f, ScopeRadiusPx * 2f);

            canvasGroup = rootGo.AddComponent<CanvasGroup>();
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
            canvasGroup.alpha = 0.85f;

            var bg = rootGo.AddComponent<Image>();
            bg.sprite = circleSprite;
            bg.color = new Color(0.04f, 0.09f, 0.12f, 0.78f);
            bg.raycastTarget = false;

            CreateRing(scopeRoot, ScopeRadiusPx, new Color(0.25f, 0.85f, 0.55f, 0.30f));
            CreateRing(scopeRoot, ScopeRadiusPx * 1.96f, new Color(0.25f, 0.85f, 0.55f, 0.45f));

            var selfGo = new GameObject("OwnHeading");
            selfGo.transform.SetParent(scopeRoot, false);
            var selfRt = selfGo.AddComponent<RectTransform>();
            selfRt.sizeDelta = new Vector2(12f, 14f);
            var selfImg = selfGo.AddComponent<Image>();
            selfImg.sprite = triangleSprite;
            selfImg.color = new Color(0.85f, 1f, 0.85f, 0.95f);
            selfImg.raycastTarget = false;

            var abGo = new GameObject("AirbaseBlip");
            abGo.transform.SetParent(scopeRoot, false);
            airbaseBlip = abGo.AddComponent<RectTransform>();
            airbaseBlip.sizeDelta = new Vector2(10f, 10f);
            var abImg = abGo.AddComponent<Image>();
            abImg.color = new Color(0.25f, 0.62f, 1f, 0.95f);
            abImg.raycastTarget = false;

            for (int i = 0; i < MaxBlips; i++)
            {
                var bGo = new GameObject($"RadarBlip_{i}");
                bGo.transform.SetParent(scopeRoot, false);
                var rt = bGo.AddComponent<RectTransform>();
                rt.sizeDelta = new Vector2(10f, 10f);
                var img = bGo.AddComponent<Image>();
                img.raycastTarget = false;
                bGo.SetActive(false);
                blips[i] = new BlipSlot { rt = rt, img = img };
            }

            for (int i = 0; i < MaxMissiles; i++)
            {
                var mGo = new GameObject($"MissileBlip_{i}");
                mGo.transform.SetParent(scopeRoot, false);
                var rt = mGo.AddComponent<RectTransform>();
                rt.sizeDelta = new Vector2(9f, 9f);
                rt.localRotation = Quaternion.Euler(0f, 0f, 45f);
                var img = mGo.AddComponent<Image>();
                img.color = new Color(1f, 0.25f, 0.1f, 1f);
                img.raycastTarget = false;
                mGo.SetActive(false);
                missileBlips[i] = rt;
                missileImages[i] = img;
            }

            var rGo = new GameObject("RangeLabel");
            rGo.transform.SetParent(scopeRoot, false);
            var rRt = rGo.AddComponent<RectTransform>();
            rRt.anchorMin = rRt.anchorMax = new Vector2(0.5f, 0f);
            rRt.pivot = new Vector2(0.5f, 1f);
            rRt.anchoredPosition = new Vector2(0f, -4f);
            rRt.sizeDelta = new Vector2(180f, 22f);
            rangeText = rGo.AddComponent<TextMeshProUGUI>();
            rangeText.fontSize = 14f;
            rangeText.fontStyle = FontStyles.Bold;
            rangeText.alignment = TextAlignmentOptions.Center;
            rangeText.color = new Color(0.55f, 0.95f, 0.72f, 0.95f);
            rangeText.text = $"{RangeOptionsKm[rangeIndex]:0} KM [{cycleRangeKey}]";
            rangeText.raycastTarget = false;

            var wGo = new GameObject("RwrStatusLabel");
            wGo.transform.SetParent(scopeRoot, false);
            var wRt = wGo.AddComponent<RectTransform>();
            wRt.anchorMin = wRt.anchorMax = new Vector2(0.5f, 0f);
            wRt.pivot = new Vector2(0.5f, 1f);
            wRt.anchoredPosition = new Vector2(0f, -24f);
            wRt.sizeDelta = new Vector2(200f, 22f);
            rwrStatusText = wGo.AddComponent<TextMeshProUGUI>();
            rwrStatusText.fontSize = 13f;
            rwrStatusText.fontStyle = FontStyles.Bold;
            rwrStatusText.alignment = TextAlignmentOptions.Center;
            rwrStatusText.color = new Color(1f, 0.35f, 0.25f, 0.95f);
            rwrStatusText.raycastTarget = false;
        }

        private void CreateRing(RectTransform parent, float diameter, Color col)
        {
            var go = new GameObject("Ring");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(diameter, diameter);
            var img = go.AddComponent<Image>();
            img.sprite = circleSprite;
            img.color = new Color(col.r, col.g, col.b, col.a * 0.22f);
            img.raycastTarget = false;
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current[cycleRangeKey].wasPressedThisFrame)
            {
                rangeIndex = (rangeIndex + 1) % RangeOptionsKm.Length;
                if (rangeIndex == 0) compactSize = !compactSize;
                if (rangeText != null) rangeText.text = $"{RangeOptionsKm[rangeIndex]:0} KM [{cycleRangeKey}]";
            }

            if (playerFlight == null)
            {
                var jets = FindObjectsByType<FlightController>();
                for (int i = 0; i < jets.Length; i++)
                {
                    if (jets[i] != null && jets[i].GetComponent<AiJetPilot>() == null)
                    {
                        playerFlight = jets[i];
                        break;
                    }
                }
            }

            if (airbaseRef == null)
            {
                var ab = GameObject.Find("Airbase_Main");
                if (ab != null) airbaseRef = ab.transform;
            }

            if (scopeRoot != null)
            {
                float sz = Mathf.Clamp(GameSettingsStore.RadarSize, 0.7f, 1.4f) * (compactSize ? 0.8f : 1f);
                scopeRoot.localScale = Vector3.one * sz;
            }
            if (canvasGroup != null)
            {
                bool paused = Time.timeScale <= 0.01f || MissionManager.LiveState == MissionState.Paused;
                bool active = playerFlight != null;
                canvasGroup.alpha = active ? (paused ? 0.2f : Mathf.Clamp(GameSettingsStore.RadarOpacity, 0.3f, 1f)) : 0f;
            }

            if (playerFlight == null) return;

            UpdateAirbaseBlip();
            UpdateTargetBlips(Time.deltaTime);
            UpdateMissileBlips();
            UpdateRwrLabel();
        }

        private void UpdateAirbaseBlip()
        {
            if (airbaseBlip == null || airbaseRef == null) return;
            airbaseBlip.anchoredPosition = WorldToScope(airbaseRef.position);
        }

        private void UpdateTargetBlips(float dt)
        {
            float rangeM = CurrentRangeMeters;
            var targets = RadarTarget.ActiveTargets;

            for (int b = 0; b < MaxBlips; b++)
            {
                if (blips[b].fadeTimer > 0f) blips[b].fadeTimer = Mathf.Max(0f, blips[b].fadeTimer - dt);
            }

            for (int i = 0; i < targets.Count; i++)
            {
                RadarTarget tgt = targets[i];
                if (tgt == null) continue;
                bool vis = RadarDetectionUtility.EvaluateVisibility(playerFlight, playerFlight.transform.forward, rangeM, 180f, tgt, out _, out _);
                if (!vis) continue;

                int slot = FindOrAllocBlip(tgt);
                if (slot < 0) continue;

                blips[slot].target = tgt;
                blips[slot].lastWorldPos = tgt.WorldPosition;
                blips[slot].lastHeadingYaw = tgt.transform.eulerAngles.y;
                blips[slot].fadeTimer = MemoryFadeSeconds;
                blips[slot].isAir = tgt.GetComponentInParent<FlightController>() != null;
            }

            float playerYaw = playerFlight.transform.eulerAngles.y;
            for (int b = 0; b < MaxBlips; b++)
            {
                ref BlipSlot slot = ref blips[b];
                if (slot.fadeTimer <= 0f || slot.target == null || !slot.target.gameObject.activeInHierarchy)
                {
                    if (slot.rt.gameObject.activeSelf) slot.rt.gameObject.SetActive(false);
                    slot.target = null;
                    continue;
                }

                if (!slot.rt.gameObject.activeSelf) slot.rt.gameObject.SetActive(true);
                slot.rt.anchoredPosition = WorldToScope(slot.lastWorldPos);
                slot.img.sprite = slot.isAir ? triangleSprite : null;
                slot.rt.sizeDelta = slot.isAir ? new Vector2(11f, 12f) : new Vector2(8f, 8f);
                slot.rt.localRotation = slot.isAir ? Quaternion.Euler(0f, 0f, playerYaw - slot.lastHeadingYaw) : Quaternion.identity;
                float alpha = Mathf.Clamp01(slot.fadeTimer / MemoryFadeSeconds);
                slot.img.color = new Color(1f, 0.22f, 0.20f, alpha);
            }
        }

        private int FindOrAllocBlip(RadarTarget tgt)
        {
            int free = -1;
            for (int i = 0; i < MaxBlips; i++)
            {
                if (blips[i].target == tgt) return i;
                if (free < 0 && (blips[i].target == null || blips[i].fadeTimer <= 0f)) free = i;
            }
            return free;
        }

        private void UpdateMissileBlips()
        {
            int idx = 0;
            bool flashOn = Mathf.Sin(Time.unscaledTime * 16f) > 0f;

            var heatList = OrdnanceProjectile.ActiveHeatMissiles;
            for (int i = 0; i < heatList.Count && idx < MaxMissiles; i++)
            {
                var m = heatList[i];
                if (m == null || m.LockedHeatTarget == null || !m.LockedHeatTarget.transform.IsChildOf(playerFlight.transform)) continue;
                missileBlips[idx].anchoredPosition = WorldToScope(m.transform.position);
                missileBlips[idx].gameObject.SetActive(flashOn);
                idx++;
            }

            var radList = OrdnanceProjectile.ActiveRadarMissiles;
            for (int i = 0; i < radList.Count && idx < MaxMissiles; i++)
            {
                var m = radList[i];
                if (m == null || m.LockedRadarTarget == null || !m.LockedRadarTarget.transform.IsChildOf(playerFlight.transform)) continue;
                missileBlips[idx].anchoredPosition = WorldToScope(m.transform.position);
                missileBlips[idx].gameObject.SetActive(flashOn);
                idx++;
            }

            for (int i = idx; i < MaxMissiles; i++)
            {
                if (missileBlips[i].gameObject.activeSelf) missileBlips[i].gameObject.SetActive(false);
            }
        }

        private void UpdateRwrLabel()
        {
            if (rwrStatusText == null) return;
            if (GroundEnemyVehicle.HeatPlayerLocking) rwrStatusText.text = "RWR: IR LOCK";
            else if (GroundEnemyVehicle.RadarPlayerDetected) rwrStatusText.text = "RWR: RADAR TRACK";
            else rwrStatusText.text = string.Empty;
        }

        private Vector2 WorldToScope(Vector3 worldPos)
        {
            Vector3 delta = worldPos - playerFlight.transform.position;
            delta.y = 0f;
            float yawRad = playerFlight.transform.eulerAngles.y * Mathf.Deg2Rad;
            float cos = Mathf.Cos(yawRad);
            float sin = Mathf.Sin(yawRad);
            float rx = delta.x * cos - delta.z * sin;
            float rz = delta.x * sin + delta.z * cos;
            Vector2 norm = new Vector2(rx, rz) / Mathf.Max(1000f, CurrentRangeMeters);
            if (norm.magnitude > 1f) norm.Normalize();
            return norm * (ScopeRadiusPx - 8f);
        }
    }
}
