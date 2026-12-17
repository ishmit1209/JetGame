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
            public RectTransform diamond;
            public RectTransform arrow;
            public TMP_Text label;
            public int lastRoundedTenths = -1;
        }

        [SerializeField] private Canvas canvas;
        [SerializeField] private float refreshSeconds = 0.5f;
        private readonly Marker[] markers = new Marker[6];
        private readonly Marker[] missileMarkers = new Marker[6];
        private GroundEnemyVehicle[] vehicles = System.Array.Empty<GroundEnemyVehicle>();
        private float refreshTimer;
        private UnityEngine.Camera cachedCamera;

        private void Awake()
        {
            if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
            for (int i = 0; i < markers.Length; i++) markers[i] = CreateMarker("GroundEnemyMarker_" + i, false);
            for (int i = 0; i < missileMarkers.Length; i++) missileMarkers[i] = CreateMarker("IncomingMissileMarker_" + i, true);
        }

        private void Update()
        {
            if (canvas == null) return;
            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled) cachedCamera = UnityEngine.Camera.main;
            if (cachedCamera == null) return;

            refreshTimer -= Time.unscaledDeltaTime;
            if (refreshTimer <= 0f)
            {
                refreshTimer = refreshSeconds;
                vehicles = FindObjectsByType<GroundEnemyVehicle>(FindObjectsInactive.Exclude);
            }

            int shown = 0;
            float halfW = Screen.width * 0.5f;
            float halfH = Screen.height * 0.5f;

            for (int i = 0; i < vehicles.Length && shown < markers.Length; i++)
            {
                GroundEnemyVehicle vehicle = vehicles[i];
                if (vehicle == null || !vehicle.gameObject.activeInHierarchy || vehicle.Target == null || vehicle.Target.IsDestroyed) continue;

                float markerHeight = vehicle.Data != null ? 4f * vehicle.Data.visualScale : 4f;
                Vector3 worldPos = vehicle.transform.position + Vector3.up * markerHeight;
                Vector3 screen = cachedCamera.WorldToScreenPoint(worldPos);
                bool behind = screen.z < 0f;
                if (behind)
                {
                    screen.x = Screen.width - screen.x;
                    screen.y = Screen.height - screen.y;
                }

                bool onScreen = !behind && screen.x >= 28f && screen.x <= Screen.width - 28f && screen.y >= 28f && screen.y <= Screen.height - 28f;
                Marker marker = markers[shown++];
                if (marker == null || marker.root == null) continue;
                if (onScreen)
                {
                    marker.root.position = screen;
                    if (marker.arrow != null && marker.arrow.gameObject.activeSelf) marker.arrow.gameObject.SetActive(false);
                }
                else
                {
                    Vector2 dir = new Vector2(screen.x - halfW, screen.y - halfH);
                    if (dir.sqrMagnitude < 0.001f) dir = Vector2.up;
                    dir.Normalize();
                    float edgeX = Mathf.Clamp(halfW + dir.x * (halfW - 34f), 34f, Screen.width - 34f);
                    float edgeY = Mathf.Clamp(halfH + dir.y * (halfH - 34f), 34f, Screen.height - 34f);
                    marker.root.position = new Vector3(edgeX, edgeY, 0f);
                    if (marker.arrow != null)
                    {
                        if (!marker.arrow.gameObject.activeSelf) marker.arrow.gameObject.SetActive(true);
                        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                        marker.arrow.localRotation = Quaternion.Euler(0f, 0f, angle);
                    }
                }

                if (!marker.root.gameObject.activeSelf) marker.root.gameObject.SetActive(true);

                float distKm = Vector3.Distance(cachedCamera.transform.position, vehicle.transform.position) * 0.001f;
                int roundedTenths = Mathf.RoundToInt(distKm * 10f);
                if (roundedTenths != marker.lastRoundedTenths)
                {
                    marker.lastRoundedTenths = roundedTenths;
                    marker.label.SetText("{0:0.0} km", distKm);
                }
            }

            for (int i = shown; i < markers.Length; i++)
            {
                if (markers[i].root != null && markers[i].root.gameObject.activeSelf) markers[i].root.gameObject.SetActive(false);
            }

            UpdateIncomingMissiles(halfW, halfH);
        }

        private void UpdateIncomingMissiles(float halfW, float halfH)
        {
            int shown = 0;
            var heatList = JetCombat.Weapons.OrdnanceProjectile.ActiveHeatMissiles;
            for (int i = 0; i < heatList.Count && shown < missileMarkers.Length; i++)
            {
                var m = heatList[i];
                if (m != null && m.IsAiMissile && m.gameObject.activeInHierarchy)
                {
                    PositionMarker(missileMarkers[shown++], m.transform.position, halfW, halfH);
                }
            }

            var radarList = JetCombat.Weapons.OrdnanceProjectile.ActiveRadarMissiles;
            for (int i = 0; i < radarList.Count && shown < missileMarkers.Length; i++)
            {
                var m = radarList[i];
                if (m != null && m.IsAiMissile && m.gameObject.activeInHierarchy)
                {
                    PositionMarker(missileMarkers[shown++], m.transform.position, halfW, halfH);
                }
            }

            for (int i = shown; i < missileMarkers.Length; i++)
            {
                if (missileMarkers[i].root != null && missileMarkers[i].root.gameObject.activeSelf) missileMarkers[i].root.gameObject.SetActive(false);
            }
        }

        private void PositionMarker(Marker marker, Vector3 worldPos, float halfW, float halfH)
        {
            Vector3 screen = cachedCamera.WorldToScreenPoint(worldPos);
            bool behind = screen.z < 0f;
            if (behind)
            {
                screen.x = Screen.width - screen.x;
                screen.y = Screen.height - screen.y;
            }

            bool onScreen = !behind && screen.x >= 28f && screen.x <= Screen.width - 28f && screen.y >= 28f && screen.y <= Screen.height - 28f;
            if (onScreen)
            {
                marker.root.position = screen;
                if (marker.arrow != null && marker.arrow.gameObject.activeSelf) marker.arrow.gameObject.SetActive(false);
            }
            else
            {
                Vector2 dir = new Vector2(screen.x - halfW, screen.y - halfH);
                if (dir.sqrMagnitude < 0.001f) dir = Vector2.up;
                dir.Normalize();
                float edgeX = Mathf.Clamp(halfW + dir.x * (halfW - 34f), 34f, Screen.width - 34f);
                float edgeY = Mathf.Clamp(halfH + dir.y * (halfH - 34f), 34f, Screen.height - 34f);
                marker.root.position = new Vector3(edgeX, edgeY, 0f);
                if (marker.arrow != null)
                {
                    if (!marker.arrow.gameObject.activeSelf) marker.arrow.gameObject.SetActive(true);
                    float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                    marker.arrow.localRotation = Quaternion.Euler(0f, 0f, angle);
                }
            }

            if (!marker.root.gameObject.activeSelf) marker.root.gameObject.SetActive(true);

            float distKm = Vector3.Distance(cachedCamera.transform.position, worldPos) * 0.001f;
            int roundedTenths = Mathf.RoundToInt(distKm * 10f);
            if (roundedTenths != marker.lastRoundedTenths)
            {
                marker.lastRoundedTenths = roundedTenths;
                marker.label.SetText("{0:0.0} km", distKm);
            }
        }

        private Marker CreateMarker(string goName, bool isMissile)
        {
            if (canvas == null) return new Marker();

            GameObject go = new GameObject(goName);
            go.transform.SetParent(canvas.transform, false);
            RectTransform root = go.AddComponent<RectTransform>();
            root.sizeDelta = isMissile ? new Vector2(14f, 14f) : new Vector2(20f, 20f);

            GameObject diamondGo = new GameObject("Diamond");
            diamondGo.transform.SetParent(go.transform, false);
            RectTransform diamond = diamondGo.AddComponent<RectTransform>();
            diamond.sizeDelta = new Vector2(12f, 12f);
            diamond.localRotation = Quaternion.Euler(0f, 0f, 45f);
            Image diamondImg = diamondGo.AddComponent<Image>();
            diamondImg.color = new Color(0.95f, 0.12f, 0.12f, 0.92f);
            diamondImg.raycastTarget = false;

            GameObject arrowGo = new GameObject("Arrow");
            arrowGo.transform.SetParent(go.transform, false);
            RectTransform arrow = arrowGo.AddComponent<RectTransform>();
            arrow.sizeDelta = new Vector2(8f, 14f);
            arrow.anchoredPosition = new Vector2(0f, 14f);
            Image arrowImg = arrowGo.AddComponent<Image>();
            arrowImg.color = new Color(1f, 0.2f, 0.2f, 0.95f);
            arrowImg.raycastTarget = false;
            arrowGo.SetActive(false);

            GameObject textGo = new GameObject("Distance");
            textGo.transform.SetParent(go.transform, false);
            RectTransform textRect = textGo.AddComponent<RectTransform>();
            textRect.sizeDelta = new Vector2(72f, 20f);
            textRect.anchoredPosition = new Vector2(46f, 0f);
            TMP_Text text = textGo.AddComponent<TextMeshProUGUI>();
            text.fontSize = 13f;
            text.color = new Color(1f, 0.3f, 0.3f, 1f);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.raycastTarget = false;

            go.SetActive(false);
            return new Marker { root = root, diamond = diamond, arrow = arrow, label = text };
        }
    }
}
