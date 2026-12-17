using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JetCombat.UI
{
    /// <summary>
    /// Controls the Airbase Hangar Showcase camera (cinematic low-angle pose, 360 RMB orbit,
    /// scroll zoom, 5s idle auto-orbit, and sideways dolly + URP MotionBlur transitions).
    /// Zero per-frame allocations.
    /// </summary>
    public class ShowcaseLoopDirector : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private UnityEngine.Camera showcaseCamera;
        [SerializeField] private Volume postProcessVolume;

        [Header("Hangar Rig")]
        [SerializeField] private Transform hangarTurntable;
        [SerializeField] private GameObject hangarJetVisual;
        [SerializeField] private Vector3 hangarLookAtOffset = new Vector3(0f, 1.35f, 0f);
        [SerializeField] private Vector3 fixedTurntableEuler = Vector3.zero;

        [Header("Ground Contact & Bounds")]
        [SerializeField] private float apronY = 0f;
        [SerializeField] private float suspensionCompression = 0.04f;
        [SerializeField] private float minCameraHeight = 1.2f;
        [SerializeField] private float defaultYaw = -36f;
        [SerializeField] private float defaultPitch = 6.5f;
        [SerializeField] private float defaultDistance = 13.5f;
        [SerializeField, Min(4f)] private float minDistance = 8.5f;
        [SerializeField, Min(10f)] private float maxDistance = 24f;
        [SerializeField] private float orbitSensitivity = 0.25f;
        [SerializeField] private float zoomSensitivity = 1.6f;
        [SerializeField] private float autoOrbitDelay = 5.0f;
        [SerializeField] private float autoOrbitSpeed = 8.0f;

        [Header("Jet Switch Dolly Transition")]
        [SerializeField, Min(0.1f)] private float dollyHalfDuration = 0.5f;
        [SerializeField, Min(5f)] private float dollyDistance = 24f;
        [SerializeField, Range(0f, 1f)] private float peakMotionBlur = 0.75f;

        private bool hangarActive;
        private MotionBlur motionBlur;

        private float currentYaw;
        private float currentPitch;
        private float currentDistance;
        private float targetDistance;
        private float idleTimer;

        // Dolly state (zero-allocation state machine)
        private bool isTransitioning;
        private float transitionTimer;
        private int transitionDirection = 1;
        private bool midpointFired;
        private Action onMidpointCallback;
        private Action onCompleteCallback;

        public bool IsTransitioning => isTransitioning;

        private void Awake()
        {
            if (showcaseCamera == null) showcaseCamera = UnityEngine.Camera.main;
            if (postProcessVolume == null) postProcessVolume = FindAnyObjectByType<Volume>();
            if (postProcessVolume != null && postProcessVolume.profile != null)
            {
                if (!postProcessVolume.profile.TryGet(out motionBlur))
                {
                    motionBlur = postProcessVolume.profile.Add<MotionBlur>(true);
                }
                if (motionBlur != null)
                {
                    motionBlur.active = true;
                    motionBlur.quality.Override(MotionBlurQuality.Medium);
                    motionBlur.intensity.Override(0f);
                }
            }

            currentYaw = defaultYaw;
            currentPitch = defaultPitch;
            currentDistance = defaultDistance;
            targetDistance = defaultDistance;

            if (hangarTurntable != null)
            {
                hangarTurntable.localRotation = Quaternion.Euler(fixedTurntableEuler);
            }
        }

        public void SetHangarMode(bool active)
        {
            hangarActive = active;

            if (hangarTurntable != null && hangarTurntable.parent != null)
            {
                hangarTurntable.parent.gameObject.SetActive(active);
            }

            if (active)
            {
                currentYaw = defaultYaw;
                currentPitch = defaultPitch;
                currentDistance = defaultDistance;
                targetDistance = defaultDistance;
                idleTimer = 0f;
                if (hangarTurntable != null)
                {
                    hangarTurntable.localRotation = Quaternion.Euler(fixedTurntableEuler);
                    SnapJetToGround();
                }
                ApplyCameraPose(0f);
            }
            else
            {
                CancelTransition();
            }
        }

        public void SetJetVisible(bool visible)
        {
            if (hangarJetVisual != null)
            {
                hangarJetVisual.SetActive(visible);
                if (visible) SnapJetToGround();
            }
        }

        public void SnapJetToGround()
        {
            if (hangarTurntable == null) return;
            GameObject target = hangarJetVisual != null ? hangarJetVisual : hangarTurntable.gameObject;
            Renderer[] renderers = target.GetComponentsInChildren<Renderer>(false);
            if (renderers == null || renderers.Length == 0) return;

            float minWheelY = float.MaxValue;
            float minAnyY = float.MaxValue;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled) continue;
                float y = r.bounds.min.y;
                if (y < minAnyY) minAnyY = y;
                string n = r.name.ToLowerInvariant();
                if (n.Contains("wheel") || n.Contains("tire") || n.Contains("gear"))
                {
                    if (y < minWheelY) minWheelY = y;
                }
            }

            float lowestY = minWheelY < float.MaxValue ? minWheelY : minAnyY;
            if (lowestY >= float.MaxValue * 0.5f) return;

            float deltaY = (apronY - suspensionCompression) - lowestY;
            Vector3 p = hangarTurntable.position;
            p.y += deltaY;
            hangarTurntable.position = p;
        }

        public void StartDollyTransition(int direction, Action onMidpointSwap, Action onComplete)
        {
            if (isTransitioning) return;
            transitionDirection = direction >= 0 ? 1 : -1;
            transitionTimer = 0f;
            midpointFired = false;
            onMidpointCallback = onMidpointSwap;
            onCompleteCallback = onComplete;
            isTransitioning = true;
        }

        private void CancelTransition()
        {
            isTransitioning = false;
            transitionTimer = 0f;
            midpointFired = false;
            onMidpointCallback = null;
            onCompleteCallback = null;
            SetMotionBlur(0f);
        }

        private void Update()
        {
            if (!hangarActive) return;

            float dt = Time.unscaledDeltaTime;

            if (!isTransitioning)
            {
                UpdateOrbitInput(dt);
                ApplyCameraPose(0f);
                return;
            }

            transitionTimer += dt;
            float half = Mathf.Max(0.1f, dollyHalfDuration);
            float total = half * 2f;

            if (transitionTimer < half)
            {
                float t = Mathf.Clamp01(transitionTimer / half);
                float easeIn = t * t * t;
                float sideOffset = transitionDirection * dollyDistance * easeIn;
                ApplyCameraPose(sideOffset);
                SetMotionBlur(Mathf.Lerp(0.15f, peakMotionBlur, t));
            }
            else
            {
                if (!midpointFired)
                {
                    midpointFired = true;
                    onMidpointCallback?.Invoke();
                    onMidpointCallback = null;
                }

                float t = Mathf.Clamp01((transitionTimer - half) / half);
                float inv = 1f - t;
                float easeOut = 1f - (inv * inv * inv);
                float sideOffset = -transitionDirection * dollyDistance * (1f - easeOut);
                ApplyCameraPose(sideOffset);
                SetMotionBlur(Mathf.Lerp(peakMotionBlur, 0f, t));
            }

            if (transitionTimer >= total)
            {
                isTransitioning = false;
                ApplyCameraPose(0f);
                SetMotionBlur(0f);
                var cb = onCompleteCallback;
                onCompleteCallback = null;
                cb?.Invoke();
            }
        }

        private void UpdateOrbitInput(float dt)
        {
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    if (delta.sqrMagnitude > 0.001f)
                    {
                        currentYaw += delta.x * orbitSensitivity;
                        currentPitch = Mathf.Clamp(currentPitch - delta.y * orbitSensitivity, 2f, 42f);
                        idleTimer = 0f;
                    }
                }
                else
                {
                    idleTimer += dt;
                }

                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    targetDistance = Mathf.Clamp(targetDistance - Mathf.Sign(scrollY) * zoomSensitivity, minDistance, maxDistance);
                    idleTimer = 0f;
                }
            }
            else
            {
                idleTimer += dt;
            }

            if (idleTimer >= autoOrbitDelay)
            {
                currentYaw += autoOrbitSpeed * dt;
            }

            currentDistance = Mathf.Lerp(currentDistance, targetDistance, Mathf.Clamp01(dt * 10f));
        }

        private void ApplyCameraPose(float sideOffset)
        {
            if (showcaseCamera == null || hangarTurntable == null) return;

            float swayYaw = Mathf.Sin(Time.unscaledTime * 0.45f) * 1.2f;
            float swayY = Mathf.Sin(Time.unscaledTime * 0.7f) * 0.12f;

            Vector3 lookAt = hangarTurntable.position + hangarLookAtOffset + Vector3.up * swayY;
            Quaternion orbitRot = Quaternion.Euler(currentPitch, hangarTurntable.eulerAngles.y + currentYaw + swayYaw, 0f);
            Vector3 basePos = lookAt - (orbitRot * Vector3.forward) * currentDistance;
            basePos.y = Mathf.Max(basePos.y, apronY + minCameraHeight);
            Quaternion baseRot = Quaternion.LookRotation((lookAt - basePos).normalized, Vector3.up);
            Vector3 camPos = basePos + (baseRot * Vector3.right) * sideOffset;
            camPos.y = Mathf.Max(camPos.y, apronY + minCameraHeight);
            showcaseCamera.transform.SetPositionAndRotation(camPos, baseRot);
        }

        private void SetMotionBlur(float intensity)
        {
            if (motionBlur != null)
            {
                motionBlur.intensity.Override(intensity);
            }
        }
    }
}
