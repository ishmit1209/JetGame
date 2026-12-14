using System.Text;
using JetCombat.Input;
using JetCombat.Weapons;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCombat.UI
{
    /// <summary>
    /// Displays lock toggle state, seeker-coloured lock box (white idle square at centre,
    /// closing radial ring + colour ramp White->Yellow->Orange->Red for Heat or White->LightGreen->Green for Radar,
    /// off-screen edge arrow when locked), rocket crosshair, bomb impact marker, countermeasures, and secondary counts.
    /// Zero per-frame allocations.
    /// </summary>
    public class SeekerHUD : MonoBehaviour
    {
        [SerializeField] private TMP_Text seekerText;
        [SerializeField] private TMP_Text flareText;
        [SerializeField] private TMP_Text secondaryCountsText;
        [SerializeField] private RectTransform lockBox;
        [SerializeField] private Image lockBoxImage;
        [SerializeField] private RectTransform canvasRect;
        [SerializeField] private Vector2 idleCenterBoxSize = new Vector2(108f, 108f);
        [SerializeField] private Vector2 trackingBoxSize = new Vector2(74f, 74f);
        [SerializeField, Range(0.02f, 0.12f)] private float idleFillAlpha = 0.10f;
        [SerializeField, Range(0.05f, 0.25f)] private float lockedFillAlpha = 0.22f;
        [SerializeField, Min(1f)] private float outlineThickness = 2f;
        [SerializeField, Min(4f)] private float bracketLength = 10f;

        private MissileSeeker boundSeeker;
        private RadarSeeker boundRadarSeeker;
        private FlareDispenser boundFlares;
        private ChaffDispenser boundChaff;
        private PlayerJetInput boundInput;
        private UnityEngine.Camera aimCamera;
        private CanvasGroup lockBoxGroup;
        private Image[] outlineImages;
        private Image progressRingImage;
        private RectTransform edgeArrow;
        private Image edgeArrowImage;
        private RectTransform ordnanceMarker;
        private Image ordnanceMarkerImage;
        private RectTransform manualPointerMarker;
        private Image manualPointerImage;
        private TMP_Text countermeasureFeedbackText;
        private float feedbackTimer;
        private string activeFeedback;

        private readonly StringBuilder sb = new StringBuilder(128);

        private int lastFlares = -1;
        private int lastMaxFlares = -1;
        private int lastChaff = -1;
        private int lastMaxChaff = -1;
        private SecondaryWeaponCategory lastCategory = (SecondaryWeaponCategory)(-1);
        private MissileSeekerMode lastSeekerMode = (MissileSeekerMode)(-1);
        private bool lastLockEnabled;
        private bool lastManualMode;
        private int lastHeatCount = -1;
        private int lastRadarCount = -1;
        private int lastRocketCount = -1;
        private int lastBombCount = -1;
        private int lastStateKey = -999;

        private void Awake()
        {
            EnsureLockBoxVisuals();
            EnsureFeedbackText();
            EnsureEdgeArrowAndOrdnanceMarker();
        }

        private void OnEnable()
        {
            FlareDispenser.OnFlareSalvoDeployed += HandleFlareSalvoDeployed;
            OrdnanceProjectile.OnMissileDecoyed += HandleMissileDecoyed;
        }

        private void OnDisable()
        {
            FlareDispenser.OnFlareSalvoDeployed -= HandleFlareSalvoDeployed;
            OrdnanceProjectile.OnMissileDecoyed -= HandleMissileDecoyed;
        }

        private void EnsureFeedbackText()
        {
            if (countermeasureFeedbackText != null || canvasRect == null) return;
            var go = new GameObject("CountermeasureFeedbackText");
            go.transform.SetParent(canvasRect, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.28f);
            rt.anchorMax = new Vector2(0.5f, 0.28f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(420f, 44f);
            countermeasureFeedbackText = go.AddComponent<TextMeshProUGUI>();
            countermeasureFeedbackText.alignment = TextAlignmentOptions.Center;
            countermeasureFeedbackText.fontSize = 24f;
            countermeasureFeedbackText.fontStyle = FontStyles.Bold;
            countermeasureFeedbackText.raycastTarget = false;
            go.SetActive(false);
        }

        private void HandleFlareSalvoDeployed()
        {
            lastFlares = -1;
            ShowFeedback("FLARES", new Color(1f, 0.92f, 0.45f, 1f), 1.5f);
        }

        private void HandleMissileDecoyed()
        {
            ShowFeedback("MISSILE DECOYED", new Color(0.35f, 1f, 0.55f, 1f), 2.0f);
        }

        private void ShowFeedback(string message, Color col, float duration)
        {
            EnsureFeedbackText();
            if (countermeasureFeedbackText == null) return;
            activeFeedback = message;
            feedbackTimer = duration;
            countermeasureFeedbackText.text = activeFeedback;
            countermeasureFeedbackText.color = col;
            if (!countermeasureFeedbackText.gameObject.activeSelf) countermeasureFeedbackText.gameObject.SetActive(true);
        }

        private void EnsureLockBoxVisuals()
        {
            if (lockBox == null) return;

            if (lockBoxImage == null) lockBoxImage = lockBox.GetComponent<Image>();
            if (lockBoxImage != null)
            {
                lockBoxImage.color = new Color(1f, 1f, 1f, idleFillAlpha);
                lockBoxImage.raycastTarget = false;
            }

            lockBoxGroup = lockBox.GetComponent<CanvasGroup>();
            if (lockBoxGroup == null) lockBoxGroup = lockBox.gameObject.AddComponent<CanvasGroup>();
            lockBoxGroup.blocksRaycasts = false;
            lockBoxGroup.interactable = false;

            if (lockBox.Find("Outline_Top") == null)
            {
                Color baseOut = new Color(0.75f, 0.75f, 0.75f, 0.85f);
                float t = outlineThickness;
                float l = bracketLength;
                CreateStrip("Outline_Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, t), baseOut);
                CreateStrip("Outline_Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, t), baseOut);
                CreateStrip("Outline_Left", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(t, 0f), baseOut);
                CreateStrip("Outline_Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(t, 0f), baseOut);

                CreateStrip("Bracket_TL_H", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(l, t), Color.white);
                CreateStrip("Bracket_TL_V", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(t, l), Color.white);
                CreateStrip("Bracket_TR_H", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(l, t), Color.white);
                CreateStrip("Bracket_TR_V", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(t, l), Color.white);
                CreateStrip("Bracket_BL_H", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(l, t), Color.white);
                CreateStrip("Bracket_BL_V", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(t, l), Color.white);
                CreateStrip("Bracket_BR_H", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(l, t), Color.white);
                CreateStrip("Bracket_BR_V", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(t, l), Color.white);
            }

            if (lockBox.Find("LockProgressRing") == null)
            {
                var ringGo = new GameObject("LockProgressRing");
                ringGo.transform.SetParent(lockBox, false);
                var rt = ringGo.AddComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = new Vector2(-8f, -8f);
                rt.offsetMax = new Vector2(8f, 8f);
                progressRingImage = ringGo.AddComponent<Image>();
                progressRingImage.sprite = CreateRingSprite(64, 52, 62);
                progressRingImage.type = Image.Type.Filled;
                progressRingImage.fillMethod = Image.FillMethod.Radial360;
                progressRingImage.fillOrigin = (int)Image.Origin360.Top;
                progressRingImage.fillClockwise = true;
                progressRingImage.fillAmount = 0f;
                progressRingImage.raycastTarget = false;
            }
            else
            {
                progressRingImage = lockBox.Find("LockProgressRing").GetComponent<Image>();
            }

            outlineImages = lockBox.GetComponentsInChildren<Image>(true);
        }

        private void EnsureEdgeArrowAndOrdnanceMarker()
        {
            if (canvasRect == null) return;

            if (edgeArrow == null)
            {
                var arrowGo = new GameObject("LockEdgeArrow");
                arrowGo.transform.SetParent(canvasRect, false);
                edgeArrow = arrowGo.AddComponent<RectTransform>();
                edgeArrow.sizeDelta = new Vector2(28f, 28f);
                edgeArrowImage = arrowGo.AddComponent<Image>();
                edgeArrowImage.sprite = CreateTriangleSprite(32);
                edgeArrowImage.raycastTarget = false;
                arrowGo.SetActive(false);
            }

            if (ordnanceMarker == null)
            {
                var mGo = new GameObject("OrdnanceAimMarker");
                mGo.transform.SetParent(canvasRect, false);
                ordnanceMarker = mGo.AddComponent<RectTransform>();
                ordnanceMarker.sizeDelta = new Vector2(36f, 36f);
                ordnanceMarkerImage = mGo.AddComponent<Image>();
                ordnanceMarkerImage.sprite = CreateRingSprite(48, 36, 44);
                ordnanceMarkerImage.color = new Color(0.9f, 0.95f, 1f, 0.8f);
                ordnanceMarkerImage.raycastTarget = false;
                mGo.SetActive(false);
            }

            if (manualPointerMarker == null)
            {
                var pGo = new GameObject("ManualTargetingPointer");
                pGo.transform.SetParent(canvasRect, false);
                manualPointerMarker = pGo.AddComponent<RectTransform>();
                manualPointerMarker.sizeDelta = new Vector2(28f, 28f);
                manualPointerImage = pGo.AddComponent<Image>();
                manualPointerImage.sprite = CreateRingSprite(36, 18, 28);
                manualPointerImage.color = new Color(0.95f, 0.98f, 1f, 0.95f);
                manualPointerImage.raycastTarget = false;
                pGo.SetActive(false);
            }
        }

        private void CreateStrip(string stripName, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 sizeDelta, Color col)
        {
            var go = new GameObject(stripName);
            go.transform.SetParent(lockBox, false);
            var img = go.AddComponent<Image>();
            img.color = col;
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;
        }

        public void Bind(
            MissileSeeker seeker,
            FlareDispenser flares,
            UnityEngine.Camera cam,
            PlayerJetInput input = null,
            RadarSeeker radarSeeker = null,
            ChaffDispenser chaff = null)
        {
            boundSeeker = seeker;
            boundRadarSeeker = radarSeeker;
            boundFlares = flares;
            boundChaff = chaff;
            boundInput = input;
            aimCamera = cam != null ? cam : UnityEngine.Camera.main;
            lastFlares = -1;
            lastMaxFlares = -1;
            lastChaff = -1;
            lastMaxChaff = -1;
            lastCategory = (SecondaryWeaponCategory)(-1);
            lastSeekerMode = (MissileSeekerMode)(-1);
            lastLockEnabled = false;
            lastManualMode = false;
            lastHeatCount = -1;
            lastRadarCount = -1;
            lastRocketCount = -1;
            lastBombCount = -1;
            lastStateKey = -999;
        }

        public void Unbind()
        {
            Bind(null, null, null, null, null, null);
        }

        private void LateUpdate()
        {
            UpdateSeekerAndLockVisuals();
            UpdateManualPointerMarker();
            UpdateOrdnanceMarker();
            UpdateCountermeasureText();
            UpdateSecondaryCounts();
            UpdateFeedbackText();
        }

        private void UpdateFeedbackText()
        {
            if (countermeasureFeedbackText == null || !countermeasureFeedbackText.gameObject.activeSelf) return;
            feedbackTimer -= Time.deltaTime;
            if (feedbackTimer <= 0f)
            {
                countermeasureFeedbackText.gameObject.SetActive(false);
            }
        }

        private void UpdateManualPointerMarker()
        {
            if (manualPointerMarker == null || canvasRect == null) return;
            bool show = boundInput != null && boundInput.ManualLockModeActive;
            if (!show)
            {
                if (manualPointerMarker.gameObject.activeSelf) manualPointerMarker.gameObject.SetActive(false);
                return;
            }

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    canvasRect, boundInput.ManualPointerScreenPosition, null, out Vector2 localPos))
            {
                if (!manualPointerMarker.gameObject.activeSelf) manualPointerMarker.gameObject.SetActive(true);
                manualPointerMarker.anchoredPosition = localPos;
            }
        }

        private void UpdateSeekerAndLockVisuals()
        {
            if (boundInput == null)
            {
                SetLockVisualsHidden();
                return;
            }

            SecondaryWeaponCategory cat = boundInput.SelectedCategory;
            bool lockOn = boundInput.LockSystemEnabled;

            if (cat != SecondaryWeaponCategory.Missile || !lockOn)
            {
                UpdateSeekerHeader(cat == SecondaryWeaponCategory.Missile ? (lockOn ? "SEARCH" : "LOCK OFF") : cat.ToString().ToUpperInvariant(),
                    cat == SecondaryWeaponCategory.Missile ? (lockOn ? 10 : 11) : (int)cat + 20);
                SetLockVisualsHidden();
                return;
            }

            bool isRadar = boundInput.SelectedSeekerMode == MissileSeekerMode.Radar;
            MissileData data = isRadar
                ? (boundRadarSeeker != null ? boundRadarSeeker.Data : null)
                : (boundSeeker != null ? boundSeeker.Data : null);

            bool hasTarget = isRadar
                ? (boundRadarSeeker != null && boundRadarSeeker.TrackingTarget != null)
                : (boundSeeker != null && boundSeeker.TrackingTarget != null);
            bool isLocked = isRadar
                ? (boundRadarSeeker != null && boundRadarSeeker.HasLock)
                : (boundSeeker != null && boundSeeker.HasLock);
            float progress = isRadar
                ? (boundRadarSeeker != null ? boundRadarSeeker.LockProgress : 0f)
                : (boundSeeker != null ? boundSeeker.LockProgress : 0f);
            Vector3 targetWorldPos = hasTarget
                ? (isRadar ? boundRadarSeeker.TrackingTarget.WorldPosition : boundSeeker.TrackingTarget.WorldPosition)
                : Vector3.zero;

            int pct = Mathf.RoundToInt(progress * 100f);
            int key = (isRadar ? 1000 : 2000) + (isLocked ? 500 : (hasTarget ? pct : -1));
            if (key != lastStateKey)
            {
                lastStateKey = key;
                if (seekerText != null)
                {
                    sb.Clear();
                    sb.Append(isRadar ? "RADAR: " : "HEAT: ");
                    if (isLocked) sb.Append("LOCK");
                    else if (hasTarget) sb.AppendFormat("{0}%", pct);
                    else sb.Append("SEARCH");
                    seekerText.SetText(sb);
                }
            }

            UpdateBoxAndArrow(hasTarget, isLocked, progress, targetWorldPos, data);
        }

        private void UpdateSeekerHeader(string label, int stateKey)
        {
            if (seekerText == null || lastStateKey == stateKey) return;
            lastStateKey = stateKey;
            seekerText.text = label;
        }

        private void SetLockVisualsHidden()
        {
            if (lockBox != null && lockBox.gameObject.activeSelf) lockBox.gameObject.SetActive(false);
            if (edgeArrow != null && edgeArrow.gameObject.activeSelf) edgeArrow.gameObject.SetActive(false);
        }

        private void UpdateBoxAndArrow(bool hasTarget, bool isLocked, float progress, Vector3 targetWorldPos, MissileData data)
        {
            if (lockBox == null || canvasRect == null) return;

            Color cStart = data != null ? data.lockColorStart : Color.white;
            Color cMid1 = data != null ? data.lockColorMid1 : Color.yellow;
            Color cMid2 = data != null ? data.lockColorMid2 : new Color(1f, 0.5f, 0.08f, 1f);
            Color cFinal = data != null ? data.lockColorFinal : Color.red;

            Color activeCol = EvaluateLockColor(progress, cStart, cMid1, cMid2, cFinal);

            if (!hasTarget)
            {
                if (edgeArrow != null && edgeArrow.gameObject.activeSelf) edgeArrow.gameObject.SetActive(false);
                if (!lockBox.gameObject.activeSelf) lockBox.gameObject.SetActive(true);
                lockBox.anchoredPosition = Vector2.zero;
                lockBox.sizeDelta = idleCenterBoxSize;
                ApplyBoxColors(cStart, idleFillAlpha, 0f);
                return;
            }

            if (aimCamera == null) aimCamera = UnityEngine.Camera.main;
            if (aimCamera == null) return;

            Vector3 screenPos = aimCamera.WorldToScreenPoint(targetWorldPos);
            Rect rect = canvasRect.rect;
            bool inFront = screenPos.z > 0.1f;
            bool inBounds = false;
            Vector2 localPos = Vector2.zero;

            if (inFront && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPos, null, out localPos))
            {
                inBounds = rect.Contains(localPos);
            }

            if (inFront && inBounds)
            {
                if (edgeArrow != null && edgeArrow.gameObject.activeSelf) edgeArrow.gameObject.SetActive(false);
                if (!lockBox.gameObject.activeSelf) lockBox.gameObject.SetActive(true);

                float moveT = Mathf.Clamp01(progress * 2.5f);
                lockBox.anchoredPosition = Vector2.Lerp(Vector2.zero, localPos, moveT);
                lockBox.sizeDelta = Vector2.Lerp(idleCenterBoxSize, trackingBoxSize, moveT);
                float fillAlpha = Mathf.Lerp(idleFillAlpha, lockedFillAlpha, progress);
                ApplyBoxColors(activeCol, fillAlpha, progress);
            }
            else if (isLocked)
            {
                if (lockBox.gameObject.activeSelf) lockBox.gameObject.SetActive(false);
                if (edgeArrow != null)
                {
                    if (!edgeArrow.gameObject.activeSelf) edgeArrow.gameObject.SetActive(true);
                    Vector2 dir = new Vector2(screenPos.x - Screen.width * 0.5f, screenPos.y - Screen.height * 0.5f);
                    if (!inFront) dir = -dir;
                    if (dir.sqrMagnitude < 0.001f) dir = Vector2.up;
                    dir.Normalize();

                    float halfW = rect.width * 0.5f - 36f;
                    float halfH = rect.height * 0.5f - 36f;
                    float scale = Mathf.Min(
                        Mathf.Abs(dir.x) > 0.001f ? halfW / Mathf.Abs(dir.x) : float.MaxValue,
                        Mathf.Abs(dir.y) > 0.001f ? halfH / Mathf.Abs(dir.y) : float.MaxValue);
                    edgeArrow.anchoredPosition = dir * scale;
                    edgeArrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
                    if (edgeArrowImage != null) edgeArrowImage.color = cFinal;
                }
            }
            else
            {
                SetLockVisualsHidden();
            }
        }

        private static Color EvaluateLockColor(float t, Color c0, Color c1, Color c2, Color c3)
        {
            t = Mathf.Clamp01(t);
            if (t <= 0.33f) return Color.Lerp(c0, c1, t / 0.33f);
            if (t <= 0.66f) return Color.Lerp(c1, c2, (t - 0.33f) / 0.33f);
            return Color.Lerp(c2, c3, (t - 0.66f) / 0.34f);
        }

        private void ApplyBoxColors(Color col, float fillAlpha, float ringFill)
        {
            if (lockBoxImage != null)
            {
                lockBoxImage.color = new Color(col.r, col.g, col.b, Mathf.Clamp(fillAlpha, 0f, 0.25f));
            }
            if (progressRingImage != null)
            {
                progressRingImage.fillAmount = Mathf.Clamp01(ringFill);
                progressRingImage.color = new Color(col.r, col.g, col.b, 0.92f);
            }
            if (outlineImages != null)
            {
                Color darker = new Color(col.r * 0.72f, col.g * 0.72f, col.b * 0.72f, 0.90f);
                for (int i = 0; i < outlineImages.Length; i++)
                {
                    var img = outlineImages[i];
                    if (img == null || img == lockBoxImage || img == progressRingImage) continue;
                    img.color = darker;
                }
            }
        }

        private void UpdateOrdnanceMarker()
        {
            if (ordnanceMarker == null || canvasRect == null || boundInput == null || boundInput.BoundJet == null)
            {
                if (ordnanceMarker != null && ordnanceMarker.gameObject.activeSelf) ordnanceMarker.gameObject.SetActive(false);
                return;
            }

            var cat = boundInput.SelectedCategory;
            if (cat != SecondaryWeaponCategory.Rocket)
            {
                if (ordnanceMarker.gameObject.activeSelf) ordnanceMarker.gameObject.SetActive(false);
                return;
            }

            if (aimCamera == null) aimCamera = UnityEngine.Camera.main;
            if (aimCamera == null) return;

            Transform jetT = boundInput.BoundJet.transform;
            Vector3 worldPoint = jetT.position + jetT.forward * 600f;

            Vector3 screenPos = aimCamera.WorldToScreenPoint(worldPoint);
            if (screenPos.z > 0.1f &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPos, null, out Vector2 localPos))
            {
                if (!ordnanceMarker.gameObject.activeSelf) ordnanceMarker.gameObject.SetActive(true);
                ordnanceMarker.anchoredPosition = localPos;
                if (ordnanceMarkerImage != null)
                {
                    ordnanceMarkerImage.color = new Color(0.85f, 0.95f, 1f, 0.85f);
                }
            }
            else if (ordnanceMarker.gameObject.activeSelf)
            {
                ordnanceMarker.gameObject.SetActive(false);
            }
        }

        private static Vector3 PredictBombImpact(Vector3 startPos, Vector3 startVel)
        {
            Vector3 pos = startPos + Vector3.down * 2f;
            Vector3 vel = startVel + Vector3.down * 4f;
            const float stepDt = 0.4f;
            for (int i = 0; i < 16; i++)
            {
                Vector3 nextPos = pos + vel * stepDt + 0.5f * Physics.gravity * (stepDt * stepDt);
                vel += Physics.gravity * stepDt;
                if (Physics.Linecast(pos, nextPos, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
                {
                    return hit.point;
                }
                pos = nextPos;
            }
            return pos;
        }

        private void UpdateCountermeasureText()
        {
            if (flareText == null) return;
            int fRem = boundFlares != null ? boundFlares.FlaresRemaining : -1;
            int fMax = boundFlares != null ? boundFlares.MaxFlares : -1;
            int cRem = boundChaff != null ? boundChaff.ChaffRemaining : -1;
            int cMax = boundChaff != null ? boundChaff.MaxChaff : -1;
            if (fRem == lastFlares && fMax == lastMaxFlares && cRem == lastChaff && cMax == lastMaxChaff) return;

            lastFlares = fRem;
            lastMaxFlares = fMax;
            lastChaff = cRem;
            lastMaxChaff = cMax;
            if (fRem < 0 && cRem < 0)
            {
                flareText.text = string.Empty;
                return;
            }

            sb.Clear();
            if (fRem >= 0) sb.AppendFormat("FLARES: {0}/{1}", fRem, fMax);
            if (cRem >= 0)
            {
                if (sb.Length > 0) sb.Append("  ");
                sb.AppendFormat("CHAFF: {0}/{1}", cRem, cMax);
            }
            flareText.SetText(sb);
        }

        private void UpdateSecondaryCounts()
        {
            if (secondaryCountsText == null) return;
            if (boundInput == null)
            {
                if (lastHeatCount != -2)
                {
                    lastHeatCount = -2;
                    secondaryCountsText.text = string.Empty;
                }
                return;
            }

            SecondaryWeaponCategory cat = boundInput.SelectedCategory;
            MissileSeekerMode mode = boundInput.SelectedSeekerMode;
            bool lockOn = boundInput.LockSystemEnabled;
            bool manual = boundInput.ManualLockModeActive;
            int hCnt = boundInput.GetRemainingSecondaryCount(HardpointWeaponType.HeatSeekingMissile);
            int rdrCnt = boundInput.GetRemainingSecondaryCount(HardpointWeaponType.RadarMissile);
            int rktCnt = boundInput.GetRemainingSecondaryCount(HardpointWeaponType.RocketPod);
            int bCnt = boundInput.GetRemainingSecondaryCount(HardpointWeaponType.Bomb);

            if (cat == lastCategory && mode == lastSeekerMode && lockOn == lastLockEnabled && manual == lastManualMode &&
                hCnt == lastHeatCount && rdrCnt == lastRadarCount && rktCnt == lastRocketCount && bCnt == lastBombCount)
            {
                return;
            }

            lastCategory = cat;
            lastSeekerMode = mode;
            lastLockEnabled = lockOn;
            lastManualMode = manual;
            lastHeatCount = hCnt;
            lastRadarCount = rdrCnt;
            lastRocketCount = rktCnt;
            lastBombCount = bCnt;

            sb.Clear();
            sb.Append("WPN: ").Append(cat switch
            {
                SecondaryWeaponCategory.Missile => mode == MissileSeekerMode.Radar ? "MISSILE (RADAR)" : "MISSILE (HEAT)",
                SecondaryWeaponCategory.Rocket => "ROCKET",
                SecondaryWeaponCategory.Bomb => "BOMB",
                _ => "NONE"
            });
            sb.Append("  LOCK: ").Append(!lockOn ? "OFF" : (manual ? "MANUAL" : "AUTO"));
            sb.Append("  |  HEAT: ").Append(hCnt).Append("  RADAR: ").Append(rdrCnt);
            if (rktCnt > 0 || cat == SecondaryWeaponCategory.Rocket) sb.Append("  ROCKET: ").Append(rktCnt);
            sb.Append("  BOMB: ").Append(bCnt);
            secondaryCountsText.SetText(sb);
        }

        private static Sprite CreateRingSprite(int size, int innerRadiusPx, int outerRadiusPx)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float center = (size - 1) * 0.5f;
            float rInSq = innerRadiusPx * 0.5f * (innerRadiusPx * 0.5f);
            float rOutSq = outerRadiusPx * 0.5f * (outerRadiusPx * 0.5f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - center;
                    float dy = y - center;
                    float dSq = dx * dx + dy * dy;
                    bool onRing = dSq >= rInSq && dSq <= rOutSq;
                    tex.SetPixel(x, y, onRing ? Color.white : Color.clear);
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite CreateTriangleSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                float t = 1f - (float)y / (size - 1);
                float halfW = t * (size * 0.45f);
                for (int x = 0; x < size; x++)
                {
                    bool inside = Mathf.Abs(x - size * 0.5f) <= halfW;
                    tex.SetPixel(x, y, inside ? Color.white : Color.clear);
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
