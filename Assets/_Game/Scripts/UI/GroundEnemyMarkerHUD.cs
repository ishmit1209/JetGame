using TMPro;
using UnityEngine;
using UnityEngine.UI;
using JetCombat.Enemies;

namespace JetCombat.UI
{
    public sealed class GroundEnemyMarkerHUD : MonoBehaviour
    {
        private sealed class Marker
        {
            public RectTransform root;
            public TMP_Text label;
        }

        [SerializeField] private Canvas canvas;
        [SerializeField] private float refreshSeconds = 0.25f;
        private Marker[] markers = new Marker[5];
        private GroundEnemyVehicle[] vehicles = System.Array.Empty<GroundEnemyVehicle>();
        private float refreshTimer;

        private void Awake()
        {
            if (canvas == null) canvas = FindFirstObjectByType<Canvas>();
            for (int i = 0; i < markers.Length; i++) markers[i] = CreateMarker(i);
        }

        private void Update()
        {
            if (canvas == null || UnityEngine.Camera.main == null) return;
            refreshTimer -= Time.unscaledDeltaTime;
            if (refreshTimer <= 0f) { refreshTimer = refreshSeconds; vehicles = FindObjectsByType<GroundEnemyVehicle>(FindObjectsSortMode.None); }
            int shown = 0;
            for (int i = 0; i < vehicles.Length && shown < markers.Length; i++)
            {
                GroundEnemyVehicle vehicle = vehicles[i];
                if (vehicle == null || vehicle.Target == null || vehicle.Target.IsDestroyed) continue;
                Vector3 screen = UnityEngine.Camera.main.WorldToScreenPoint(vehicle.transform.position + Vector3.up * 5f);
                bool visible = screen.z > 0f;
                screen.x = Mathf.Clamp(screen.x, 30f, Screen.width - 30f);
                screen.y = Mathf.Clamp(screen.y, 30f, Screen.height - 30f);
                Marker marker = markers[shown++]; marker.root.position = screen;
                marker.root.gameObject.SetActive(true);
                marker.label.SetText("{0:0.0} km", Vector3.Distance(UnityEngine.Camera.main.transform.position, vehicle.transform.position) * 0.001f);
                if (!visible) marker.label.text = "◆ " + marker.label.text;
            }
            for (int i = shown; i < markers.Length; i++) markers[i].root.gameObject.SetActive(false);
        }

        private Marker CreateMarker(int index)
        {
            if (canvas == null) return new Marker();
            GameObject go = new GameObject("GroundEnemyMarker_" + index);
            go.transform.SetParent(canvas.transform, false);
            RectTransform root = go.AddComponent<RectTransform>(); root.sizeDelta = new Vector2(90f, 36f);
            Image image = go.AddComponent<Image>(); image.color = new Color(0.9f, 0.05f, 0.05f, 0.9f); image.raycastTarget = false;
            GameObject textGo = new GameObject("Distance"); textGo.transform.SetParent(go.transform, false);
            RectTransform textRect = textGo.AddComponent<RectTransform>(); textRect.anchorMin = Vector2.zero; textRect.anchorMax = Vector2.one; textRect.offsetMin = new Vector2(12f, 0f); textRect.offsetMax = Vector2.zero;
            TMP_Text text = textGo.AddComponent<TextMeshProUGUI>(); text.fontSize = 14f; text.color = Color.white; text.alignment = TextAlignmentOptions.MidlineLeft;
            go.SetActive(false); return new Marker { root = root, label = text };
        }
    }
}
