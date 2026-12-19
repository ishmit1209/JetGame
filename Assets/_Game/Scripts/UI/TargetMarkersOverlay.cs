using System.Collections.Generic;
using JetCombat.Enemies;
using JetCombat.Weapons;
using UnityEngine;

namespace JetCombat.UI
{
    // Small red circle over every living ground target so you can see where they are (auto-created, no scene setup).
    public sealed class TargetMarkersOverlay : MonoBehaviour
    {
        const float MaxRange = 9000f;
        static TargetMarkersOverlay instance;
        readonly List<Transform> targets = new List<Transform>(128);
        readonly List<GroundTarget> gts = new List<GroundTarget>(128);
        Texture2D ring; GUIStyle label; float refresh;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (instance != null) return;
            var go = new GameObject("TargetMarkersOverlay"); DontDestroyOnLoad(go); instance = go.AddComponent<TargetMarkersOverlay>();
        }

        void Awake()
        {
            const int N = 64; ring = new Texture2D(N, N, TextureFormat.RGBA32, false); ring.wrapMode = TextureWrapMode.Clamp;
            float c = (N - 1) * 0.5f;
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c; float a = 0f;
                if (d > 0.62f && d < 0.86f) a = 1f; else if (d >= 0.86f && d < 0.98f) a = Mathf.Lerp(0.55f, 0f, (d - 0.86f) / 0.12f) * 0.7f; else if (d > 0.52f && d <= 0.62f) a = Mathf.Lerp(0f, 0.6f, (d - 0.52f) / 0.1f) * 0.6f;
                Color col = d > 0.62f && d < 0.86f ? new Color(1f, 0.12f, 0.1f, 1f) : new Color(0.1f, 0f, 0f, 1f);
                col.a = a; ring.SetPixel(x, y, col);
            }
            ring.Apply();
        }

        void Refresh()
        {
            targets.Clear(); gts.Clear();
            var seen = new HashSet<GameObject>();
            foreach (var g in FindObjectsByType<GroundTarget>()) { if (g == null || g.IsDestroyed) continue; seen.Add(g.gameObject); targets.Add(g.transform); gts.Add(g); }
            foreach (var v in FindObjectsByType<GroundEnemyVehicle>()) { if (v == null || seen.Contains(v.gameObject)) continue; var gt = v.GetComponent<GroundTarget>(); if (gt != null && gt.IsDestroyed) continue; targets.Add(v.transform); gts.Add(null); }
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (Time.timeScale <= 0.0001f) return;
            var cam = UnityEngine.Camera.main; if (cam == null) return;
            if (Time.unscaledTime > refresh) { refresh = Time.unscaledTime + 0.5f; Refresh(); }
            if (label == null) { label = new GUIStyle(GUI.skin.label); label.fontSize = 11; label.alignment = TextAnchor.UpperCenter; label.normal.textColor = new Color(1f, 0.3f, 0.25f, 0.95f); }
            Vector3 cp = cam.transform.position;
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i]; if (t == null || !t.gameObject.activeInHierarchy) continue;
                if (gts[i] != null && gts[i].IsDestroyed) continue;
                Vector3 p = t.position + Vector3.up * 3f; float dist = Vector3.Distance(cp, p); if (dist > MaxRange || dist < 40f) continue;
                Vector3 sp = cam.WorldToScreenPoint(p); if (sp.z <= 0f) continue;
                float sx = sp.x, sy = Screen.height - sp.y; if (sx < -20f || sx > Screen.width + 20f || sy < -20f || sy > Screen.height + 20f) continue;
                float size = Mathf.Lerp(26f, 15f, Mathf.Clamp01(dist / 5000f));
                GUI.DrawTexture(new Rect(sx - size * 0.5f, sy - size * 0.5f, size, size), ring);
                if (dist > 400f) GUI.Label(new Rect(sx - 40f, sy + size * 0.5f, 80f, 18f), (dist / 1000f).ToString("0.0") + " km", label);
            }
        }
    }
}
