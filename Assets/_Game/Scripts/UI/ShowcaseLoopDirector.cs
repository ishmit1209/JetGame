using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JetCombat.UI
{
    /// <summary>
    /// Controls the Hangar stage, fixed three-quarter jet pose, and sideways dolly + URP MotionBlur
    /// transitions between aircraft in MenuShowcase. Zero per-frame allocations.
    /// </summary>
    public class ShowcaseLoopDirector : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private UnityEngine.Camera showcaseCamera;
        [SerializeField] private Volume postProcessVolume;

        [Header("Hangar Rig (Fixed Three-Quarter Pose)")]
        [SerializeField] private Transform hangarTurntable;
        [SerializeField] private GameObject hangarJetVisual;
        [SerializeField] private Vector3 hangarCameraOffset = new Vector3(-7.8f, 2.6f, 9.4f);
        [SerializeField] private Vector3 hangarLookAtOffset = new Vector3(0f, 1.4f, 0f);
        [SerializeField] private Vector3 fixedTurntableEuler = new Vector3(0f, 32f, 0f);

        [Header("Jet Switch Dolly Transition")]
        [SerializeField, Min(0.1f)] private float dollyHalfDuration = 0.5f;
        [SerializeField, Min(5f)] private float dollyDistance = 24f;
        [SerializeField, Range(0f, 1f)] private float peakMotionBlur = 0.75f;

        private bool hangarActive;
        private bool savedFogState;
        private MotionBlur motionBlur;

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

            if (hangarTurntable != null)
            {
                hangarTurntable.localRotation = Quaternion.Euler(fixedTurntableEuler);
            }
        }

        public void SetHangarMode(bool active)
        {
            if (hangarActive != active)
            {
                if (active) savedFogState = RenderSettings.fog;
                RenderSettings.fog = active ? false : savedFogState;
            }
            hangarActive = active;

            if (hangarTurntable != null && hangarTurntable.parent != null)
            {
                hangarTurntable.parent.gameObject.SetActive(active);
            }

            if (active)
            {
                if (hangarTurntable != null)
                {
                    hangarTurntable.localRotation = Quaternion.Euler(fixedTurntableEuler);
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
            }
        }

        /// <summary>
        /// Sweeps camera sideways out (0.5 s), swaps jet out of view, then sweeps in from opposite side (0.5 s).
        /// direction = +1 (Next: out right, in from left), -1 (Prev: out left, in from right).
        /// </summary>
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

            if (!isTransitioning)
            {
                ApplyCameraPose(0f);
                return;
            }

            transitionTimer += Time.unscaledDeltaTime;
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
                // Enter from opposite side (-transitionDirection) and settle at 0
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

        private void ApplyCameraPose(float sideOffset)
        {
            if (showcaseCamera == null || hangarTurntable == null) return;
            Vector3 basePos = hangarTurntable.position + hangarCameraOffset;
            Vector3 lookAt = hangarTurntable.position + hangarLookAtOffset;
            Quaternion baseRot = Quaternion.LookRotation((lookAt - basePos).normalized, Vector3.up);
            Vector3 camPos = basePos + (baseRot * Vector3.right) * sideOffset;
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
