using System.Text;
using JetCombat.Weapons;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCombat.UI
{
    /// <summary>
    /// Displays Muzzle cannon ammo count, gun crosshair, and ballistic lead/gun-pipper marker
    /// with zero per-frame allocations.
    /// </summary>
    public class WeaponHUD : MonoBehaviour
    {
        [SerializeField] private TMP_Text ammoText;
        [SerializeField] private RectTransform crosshair;
        [SerializeField] private RectTransform leadPipper;
        [SerializeField] private RectTransform canvasRect;
        [SerializeField] private float aimDistance = 500f;
        [SerializeField] private float pipperMaxRange = 2000f;
        [SerializeField, Range(5f, 45f)] private float pipperConeDeg = 25f;

        private CannonController boundCannon;
        private Rigidbody boundJetRb;
        private UnityEngine.Camera aimCamera;
        private readonly StringBuilder sb = new StringBuilder(32);
        private int lastAmmo = -1;
        private int lastMaxAmmo = -1;

        public void Bind(CannonController cannon, UnityEngine.Camera cam)
        {
            boundCannon = cannon;
            boundJetRb = cannon != null ? cannon.GetComponentInParent<Rigidbody>() : null;
            aimCamera = cam != null ? cam : UnityEngine.Camera.main;
            lastAmmo = -1;
            lastMaxAmmo = -1;
            EnsureLeadPipper();
            RefreshAmmo();
        }

        public void Unbind()
        {
            Bind(null, null);
        }

        private void EnsureLeadPipper()
        {
            if (leadPipper != null || canvasRect == null) return;
            var go = new GameObject("GunLeadPipper");
            go.transform.SetParent(canvasRect, false);
            leadPipper = go.AddComponent<RectTransform>();
            leadPipper.sizeDelta = new Vector2(26f, 26f);
            var img = go.AddComponent<Image>();
            img.color = new Color(0.25f, 1f, 0.45f, 0.85f);
            img.raycastTarget = false;
            go.SetActive(false);
        }

        private void LateUpdate()
        {
            RefreshAmmo();
            UpdateCrosshair();
            UpdateLeadPipper();
        }

        private void RefreshAmmo()
        {
            if (ammoText == null) return;
            if (boundCannon == null)
            {
                if (lastAmmo != -2)
                {
                    lastAmmo = -2;
                    ammoText.text = string.Empty;
                }
                return;
            }

            int ammo = boundCannon.Ammo;
            int maxAmmo = boundCannon.MaxAmmo;
            if (ammo == lastAmmo && maxAmmo == lastMaxAmmo) return;

            lastAmmo = ammo;
            lastMaxAmmo = maxAmmo;
            sb.Clear();
            sb.AppendFormat("GUN: {0} / {1}", ammo, maxAmmo);
            ammoText.SetText(sb);
        }

        private void UpdateCrosshair()
        {
            if (crosshair == null || canvasRect == null) return;
            if (boundCannon == null || boundCannon.MuzzleTransform == null)
            {
                if (crosshair.gameObject.activeSelf) crosshair.gameObject.SetActive(false);
                return;
            }

            if (aimCamera == null) aimCamera = UnityEngine.Camera.main;
            if (aimCamera == null) return;

            Transform muzzle = boundCannon.MuzzleTransform;
            Vector3 worldAim = muzzle.position + muzzle.forward * aimDistance;
            Vector3 screenPos = aimCamera.WorldToScreenPoint(worldAim);
            bool visible = screenPos.z > 0.1f;

            if (crosshair.gameObject.activeSelf != visible) crosshair.gameObject.SetActive(visible);
            if (!visible) return;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPos, null, out Vector2 localPos))
            {
                crosshair.anchoredPosition = localPos;
            }
        }

        private void UpdateLeadPipper()
        {
            if (leadPipper == null || canvasRect == null) return;
            if (boundCannon == null || boundCannon.MuzzleTransform == null || boundCannon.Data == null)
            {
                if (leadPipper.gameObject.activeSelf) leadPipper.gameObject.SetActive(false);
                return;
            }

            if (aimCamera == null) aimCamera = UnityEngine.Camera.main;
            if (aimCamera == null) return;

            Transform muzzle = boundCannon.MuzzleTransform;
            Vector3 muzzlePos = muzzle.position;
            Vector3 muzzleFwd = muzzle.forward;
            float cosLimit = Mathf.Cos(pipperConeDeg * Mathf.Deg2Rad);
            float maxRangeSq = pipperMaxRange * pipperMaxRange;

            HeatSource best = null;
            float bestScore = float.MaxValue;
            var sources = HeatSource.ActiveSources;
            for (int i = 0; i < sources.Count; i++)
            {
                HeatSource hs = sources[i];
                if (hs == null || hs.IsFlare || !hs.gameObject.activeInHierarchy) continue;
                if (boundJetRb != null && hs.transform.IsChildOf(boundJetRb.transform)) continue;

                Vector3 toTarget = hs.transform.position - muzzlePos;
                float distSq = toTarget.sqrMagnitude;
                if (distSq > maxRangeSq || distSq < 4f) continue;

                float dist = Mathf.Sqrt(distSq);
                float dot = Vector3.Dot(muzzleFwd, toTarget / dist);
                if (dot < cosLimit) continue;

                float score = dist * (1.2f - dot);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = hs;
                }
            }

            if (best == null)
            {
                if (leadPipper.gameObject.activeSelf) leadPipper.gameObject.SetActive(false);
                return;
            }

            Vector3 targetPos = best.transform.position;
            Vector3 targetVel = Vector3.zero;
            var targetRb = best.GetComponentInParent<Rigidbody>();
            if (targetRb != null && !targetRb.isKinematic)
            {
                targetVel = targetRb.linearVelocity;
            }

            Vector3 jetVel = boundJetRb != null ? boundJetRb.linearVelocity : Vector3.zero;
            float muzzleSpeed = Mathf.Max(100f, boundCannon.Data.muzzleSpeed);
            float gravScale = boundCannon.Data.gravityScale;
            Vector3 relVel = targetVel - jetVel;

            float t = Vector3.Distance(muzzlePos, targetPos) / muzzleSpeed;
            Vector3 predicted = targetPos + relVel * t - 0.5f * Physics.gravity * (gravScale * t * t);
            t = Vector3.Distance(muzzlePos, predicted) / muzzleSpeed;
            predicted = targetPos + relVel * t - 0.5f * Physics.gravity * (gravScale * t * t);

            Vector3 screenPos = aimCamera.WorldToScreenPoint(predicted);
            bool visible = screenPos.z > 0.1f;
            if (leadPipper.gameObject.activeSelf != visible) leadPipper.gameObject.SetActive(visible);
            if (!visible) return;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPos, null, out Vector2 localPos))
            {
                leadPipper.anchoredPosition = localPos;
            }
        }
    }
}
