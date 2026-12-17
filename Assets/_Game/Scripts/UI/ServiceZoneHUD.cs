using System.Text;
using JetCombat.Damage;
using JetCombat.Missions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCombat.UI
{
    /// <summary>
    /// Displays the airbase ServiceZone prompt/bars (zero per-frame allocations) and the short
    /// "AIRCRAFT LOST" screen with Respawn / Restart Mission options.
    /// </summary>
    public class ServiceZoneHUD : MonoBehaviour
    {
        [SerializeField] private ServiceZone serviceZone;
        [SerializeField] private MissionManager missionManager;
        [SerializeField] private JetRespawnController respawnController;

        private Canvas overlayCanvas;
        private GameObject servicePanel;
        private CanvasGroup serviceCanvasGroup;
        private TMP_Text promptText;
        private Image progressFill;
        private Image fuelFill;
        private Image ammoFill;
        private Image healthFill;
        private TMP_Text statusNumbersText;

        private GameObject lostPanel;
        private TMP_Text lostCountdownText;
        private float lostTimer;
        private bool lostScreenActive;

        private readonly StringBuilder sb = new StringBuilder(64);
        private int lastFuelPct = -1;
        private int lastAmmoPct = -1;
        private int lastHealthPct = -1;
        private int lastCountdownSec = -1;

        private void Awake()
        {
            if (serviceZone == null) serviceZone = FindAnyObjectByType<ServiceZone>();
            if (missionManager == null) missionManager = FindAnyObjectByType<MissionManager>();
            if (respawnController == null) respawnController = FindAnyObjectByType<JetRespawnController>();
            BuildUI();
        }

        public void ShowAircraftLost(float durationSeconds)
        {
            lostScreenActive = true;
            lostTimer = Mathf.Max(0.5f, durationSeconds);
            lastCountdownSec = -1;
            if (lostPanel != null) lostPanel.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void Update()
        {
            UpdateServicePanel();
            UpdateLostPanel();
        }

        private void UpdateServicePanel()
        {
            if (servicePanel == null || serviceZone == null) return;

            bool show = serviceZone.IsPlayerInZone || serviceZone.IsServicing;
            if (servicePanel.activeSelf != show) servicePanel.SetActive(show);
            if (!show) return;

            if (serviceCanvasGroup != null)
            {
                bool pausedOrMenu = Time.timeScale <= 0.01f || MissionManager.LiveState == MissionState.Paused || MissionManager.LiveState == MissionState.ControllerSetup;
                serviceCanvasGroup.alpha = pausedOrMenu ? 0.2f : 1f;
            }

            bool servicing = serviceZone.IsServicing;
            if (promptText != null)
            {
                promptText.text = servicing
                    ? "REPAIRING..."
                    : (serviceZone.IsPlayerReadyInZone ? "REPAIR ZONE - READY" : "REPAIR ZONE (SLOW < 40 m/s)");
            }

            if (progressFill != null) progressFill.fillAmount = servicing ? serviceZone.ServiceProgress : 0f;

            float f = serviceZone.DisplayFuelNorm;
            float a = serviceZone.DisplayAmmoNorm;
            float h = serviceZone.DisplayHealthNorm;
            if (fuelFill != null) fuelFill.fillAmount = f;
            if (ammoFill != null) ammoFill.fillAmount = a;
            if (healthFill != null) healthFill.fillAmount = h;

            int fp = Mathf.RoundToInt(f * 100f);
            int ap = Mathf.RoundToInt(a * 100f);
            int hp = Mathf.RoundToInt(h * 100f);
            if (statusNumbersText != null && (fp != lastFuelPct || ap != lastAmmoPct || hp != lastHealthPct))
            {
                lastFuelPct = fp;
                lastAmmoPct = ap;
                lastHealthPct = hp;
                sb.Clear();
                sb.Append("FUEL ").Append(fp).Append("%   AMMO ").Append(ap).Append("%   HEALTH ").Append(hp).Append('%');
                statusNumbersText.SetText(sb);
            }
        }

        private void UpdateLostPanel()
        {
            if (!lostScreenActive) return;

            lostTimer -= Time.unscaledDeltaTime;
            int sec = Mathf.CeilToInt(Mathf.Max(0f, lostTimer));
            if (lostCountdownText != null && sec != lastCountdownSec)
            {
                lastCountdownSec = sec;
                sb.Clear();
                sb.Append("Respawning at runway in ").Append(sec).Append(" s...");
                lostCountdownText.SetText(sb);
            }

            if (lostTimer <= 0f)
            {
                RespawnNow();
            }
        }

        public void RespawnNow()
        {
            lostScreenActive = false;
            if (lostPanel != null) lostPanel.SetActive(false);
            if (respawnController != null) respawnController.RespawnJet();
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        public void RestartMissionNow()
        {
            lostScreenActive = false;
            if (lostPanel != null) lostPanel.SetActive(false);
            if (missionManager != null) missionManager.RetryMission();
        }

        private void BuildUI()
        {
            GameObject canvasGo = new GameObject("ServiceZoneHUDCanvas");
            canvasGo.transform.SetParent(transform, false);
            overlayCanvas = canvasGo.AddComponent<Canvas>();
            overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            overlayCanvas.sortingOrder = 5;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // Service Panel (bottom center)
            servicePanel = new GameObject("ServicePanel");
            servicePanel.transform.SetParent(canvasGo.transform, false);
            serviceCanvasGroup = servicePanel.AddComponent<CanvasGroup>();
            serviceCanvasGroup.interactable = false;
            serviceCanvasGroup.blocksRaycasts = false;
            RectTransform spRect = servicePanel.AddComponent<RectTransform>();
            spRect.anchorMin = spRect.anchorMax = new Vector2(0.5f, 0f);
            spRect.pivot = new Vector2(0.5f, 0f);
            spRect.anchoredPosition = new Vector2(0f, 110f);
            spRect.sizeDelta = new Vector2(520f, 150f);
            Image bg = servicePanel.AddComponent<Image>();
            bg.color = new Color(0.03f, 0.06f, 0.10f, 0.85f);
            bg.raycastTarget = false;

            promptText = CreateText(servicePanel.transform, "Prompt", "Press P to repair and rearm", 24f, new Vector2(0f, 46f), new Vector2(490f, 34f), Color.white);
            progressFill = CreateBar(servicePanel.transform, "ProgressBar", new Vector2(0f, 16f), new Vector2(460f, 12f), new Color(0.25f, 0.9f, 0.45f, 1f));
            fuelFill = CreateBar(servicePanel.transform, "FuelBar", new Vector2(-155f, -18f), new Vector2(140f, 10f), new Color(0.25f, 0.78f, 1f, 1f));
            ammoFill = CreateBar(servicePanel.transform, "AmmoBar", new Vector2(0f, -18f), new Vector2(140f, 10f), new Color(1f, 0.72f, 0.2f, 1f));
            healthFill = CreateBar(servicePanel.transform, "HealthBar", new Vector2(155f, -18f), new Vector2(140f, 10f), new Color(0.35f, 0.95f, 0.4f, 1f));
            statusNumbersText = CreateText(servicePanel.transform, "Numbers", "FUEL 100%   AMMO 100%   HEALTH 100%", 16f, new Vector2(0f, -46f), new Vector2(490f, 26f), new Color(0.85f, 0.92f, 1f, 1f));
            servicePanel.SetActive(false);

            // Aircraft Lost Panel (center)
            lostPanel = new GameObject("AircraftLostPanel");
            lostPanel.transform.SetParent(canvasGo.transform, false);
            RectTransform lpRect = lostPanel.AddComponent<RectTransform>();
            lpRect.anchorMin = Vector2.zero;
            lpRect.anchorMax = Vector2.one;
            lpRect.offsetMin = Vector2.zero;
            lpRect.offsetMax = Vector2.zero;
            Image lBg = lostPanel.AddComponent<Image>();
            lBg.color = new Color(0.12f, 0.02f, 0.02f, 0.75f);

            CreateText(lostPanel.transform, "LostTitle", "AIRCRAFT LOST", 56f, new Vector2(0f, 90f), new Vector2(700f, 80f), new Color(1f, 0.32f, 0.32f, 1f));
            lostCountdownText = CreateText(lostPanel.transform, "LostCountdown", "Respawning at runway in 3 s...", 24f, new Vector2(0f, 20f), new Vector2(600f, 40f), Color.white);
            CreateButton(lostPanel.transform, "BtnRespawn", "Respawn Now", new Vector2(-140f, -65f), RespawnNow);
            CreateButton(lostPanel.transform, "BtnRestartMission", "Restart Mission", new Vector2(140f, -65f), RestartMissionNow);
            lostPanel.SetActive(false);
        }

        private static TMP_Text CreateText(Transform parent, string name, string text, float size, Vector2 pos, Vector2 sizeDelta, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;
            TMP_Text tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = col;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Image CreateBar(Transform parent, string name, Vector2 pos, Vector2 size, Color fillColor)
        {
            GameObject bgGo = new GameObject(name);
            bgGo.transform.SetParent(parent, false);
            RectTransform bgRt = bgGo.AddComponent<RectTransform>();
            bgRt.anchoredPosition = pos;
            bgRt.sizeDelta = size;
            Image bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color(0.15f, 0.18f, 0.22f, 0.9f);
            bgImg.raycastTarget = false;

            GameObject fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(bgGo.transform, false);
            RectTransform fRt = fillGo.AddComponent<RectTransform>();
            fRt.anchorMin = Vector2.zero;
            fRt.anchorMax = Vector2.one;
            fRt.offsetMin = Vector2.zero;
            fRt.offsetMax = Vector2.zero;
            Image fillImg = fillGo.AddComponent<Image>();
            fillImg.color = fillColor;
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillAmount = 1f;
            fillImg.raycastTarget = false;
            return fillImg;
        }

        private static void CreateButton(Transform parent, string name, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(240f, 56f);
            Image img = go.AddComponent<Image>();
            img.color = new Color(0.14f, 0.20f, 0.28f, 0.95f);
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);
            CreateText(go.transform, "Label", label, 22f, Vector2.zero, new Vector2(230f, 50f), Color.white);
        }
    }
}
