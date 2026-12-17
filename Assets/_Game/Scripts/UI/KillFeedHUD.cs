using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCombat.UI
{
    /// <summary>
    /// Displays stacked top-centre kill popups for 2 seconds with target name and score.
    /// Zero per-frame allocations.
    /// </summary>
    public class KillFeedHUD : MonoBehaviour
    {
        private struct KillEntry
        {
            public bool active;
            public float timer;
            public TMP_Text label;
        }

        private static KillFeedHUD instance;
        private const int MaxRows = 4;
        private const float DisplayDuration = 2.0f;

        private KillEntry[] rows;
        private int totalScore;
        private CanvasGroup feedCanvasGroup;

        public int TotalScore => totalScore;

        public static void ReportKill(string targetName, int score, string verb = "destroyed")
        {
            EnsureInstance();
            if (instance == null) return;
            instance.PushKill(targetName, score, verb);
        }

        private static void EnsureInstance()
        {
            if (instance != null) return;
            instance = FindAnyObjectByType<KillFeedHUD>();
            if (instance != null) return;

            WeaponHUD weaponHud = FindAnyObjectByType<WeaponHUD>();
            Canvas canvas = weaponHud != null ? weaponHud.GetComponentInParent<Canvas>() : FindAnyObjectByType<Canvas>();
            if (canvas == null) return;

            GameObject go = new GameObject("KillFeedHUD");
            go.transform.SetParent(canvas.transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -68f);
            rt.sizeDelta = new Vector2(560f, 150f);
            instance = go.AddComponent<KillFeedHUD>();
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            feedCanvasGroup = GetComponent<CanvasGroup>();
            if (feedCanvasGroup == null) feedCanvasGroup = gameObject.AddComponent<CanvasGroup>();
            feedCanvasGroup.interactable = false;
            feedCanvasGroup.blocksRaycasts = false;
            BuildRows();
        }

        private void BuildRows()
        {
            rows = new KillEntry[MaxRows];
            for (int i = 0; i < MaxRows; i++)
            {
                var rowGo = new GameObject($"KillRow_{i}");
                rowGo.transform.SetParent(transform, false);
                var rt = rowGo.AddComponent<RectTransform>();
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -i * 32f);
                rt.sizeDelta = new Vector2(540f, 28f);

                var tmp = rowGo.AddComponent<TextMeshProUGUI>();
                tmp.fontSize = 20f;
                tmp.fontStyle = FontStyles.Bold;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = new Color(1f, 0.88f, 0.35f, 1f);
                tmp.raycastTarget = false;
                rowGo.SetActive(false);

                rows[i] = new KillEntry { active = false, timer = 0f, label = tmp };
            }
        }

        private void PushKill(string targetName, int score, string verb)
        {
            if (rows == null) BuildRows();
            totalScore += Mathf.Max(0, score);

            // Shift existing active rows down by 1 slot
            for (int i = MaxRows - 1; i >= 1; i--)
            {
                rows[i].active = rows[i - 1].active;
                rows[i].timer = rows[i - 1].timer;
                if (rows[i].active && rows[i].label != null && rows[i - 1].label != null)
                {
                    rows[i].label.text = rows[i - 1].label.text;
                    rows[i].label.color = rows[i - 1].label.color;
                    rows[i].label.gameObject.SetActive(true);
                }
                else if (rows[i].label != null)
                {
                    rows[i].label.gameObject.SetActive(false);
                }
            }

            string cleanName = string.IsNullOrEmpty(targetName) ? "Target" : targetName;
            rows[0].active = true;
            rows[0].timer = DisplayDuration;
            if (rows[0].label != null)
            {
                rows[0].label.text = score > 0
                    ? $"{cleanName} {verb} (+{score})"
                    : $"{cleanName} {verb}";
                rows[0].label.color = new Color(1f, 0.88f, 0.35f, 1f);
                rows[0].label.gameObject.SetActive(true);
            }
        }

        private void Update()
        {
            if (feedCanvasGroup != null)
            {
                bool paused = Time.timeScale <= 0.01f || JetCombat.Missions.MissionManager.LiveState == JetCombat.Missions.MissionState.Paused;
                feedCanvasGroup.alpha = paused ? 0.2f : 1f;
            }
            if (rows == null) return;
            float dt = Time.deltaTime;
            for (int i = 0; i < MaxRows; i++)
            {
                if (!rows[i].active) continue;
                rows[i].timer -= dt;
                if (rows[i].timer <= 0f)
                {
                    rows[i].active = false;
                    if (rows[i].label != null) rows[i].label.gameObject.SetActive(false);
                }
                else if (rows[i].timer < 0.45f && rows[i].label != null)
                {
                    Color c = rows[i].label.color;
                    c.a = Mathf.Clamp01(rows[i].timer / 0.45f);
                    rows[i].label.color = c;
                }
            }
        }
    }
}
