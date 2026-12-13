using System;
using UnityEngine;

namespace JetCombat.Flight
{
    public enum ChuteStage
    {
        None = 0,
        Pilot = 1,
        Main = 2
    }

    [Serializable]
    public class ChuteStageSlot
    {
        public Transform visual;
        public Animator animator;
        [Min(0.05f)] public float openDurationSeconds = 0.8f;
        [Range(1f, 1.3f)] public float openOvershootScale = 1.1f;
        [Min(0.1f)] public float collapseDurationSeconds = 1.0f;
        [Range(0.05f, 0.5f)] public float collapseEndScale = 0.2f;
        [Range(0f, 15f)] public float swayDegrees = 3.5f;

        private static readonly int DeployHash = Animator.StringToHash("Deploy");
        private static readonly int ReleaseHash = Animator.StringToHash("Release");

        private Transform originalParent;
        private Vector3 baseLocalPosition;
        private Quaternion baseLocalRotation = Quaternion.identity;
        private Vector3 fullScale = Vector3.one;
        private float openProgress;
        private float collapseTimer;
        private float swayPhaseOffset;
        private bool active;
        private bool collapsing;

        public void Initialize(float phaseOffset = 0f)
        {
            swayPhaseOffset = phaseOffset;
            if (visual != null)
            {
                originalParent = visual.parent;
                baseLocalPosition = visual.localPosition;
                baseLocalRotation = visual.localRotation;
                fullScale = visual.localScale.sqrMagnitude > 0.001f ? visual.localScale : Vector3.one;
                visual.localScale = Vector3.zero;
                visual.gameObject.SetActive(false);
            }
            active = false;
            collapsing = false;
            openProgress = 0f;
            collapseTimer = 0f;
        }

        public void Deploy()
        {
            if (active) return;
            active = true;
            collapsing = false;
            collapseTimer = 0f;
            openProgress = 0f;
            if (visual != null)
            {
                if (originalParent != null && visual.parent != originalParent)
                {
                    visual.SetParent(originalParent, false);
                    visual.localPosition = baseLocalPosition;
                    visual.localRotation = baseLocalRotation;
                }
                visual.localScale = Vector3.zero;
                visual.gameObject.SetActive(true);
            }
            if (animator != null) animator.SetTrigger(DeployHash);
        }

        public void Release(Transform jetTransform)
        {
            if (!active && !collapsing) return;
            active = false;
            collapsing = true;
            collapseTimer = collapseDurationSeconds;
            if (visual != null)
            {
                visual.SetParent(null, true);
            }
            if (animator != null) animator.SetTrigger(ReleaseHash);
        }

        public void ReleaseImmediate()
        {
            active = false;
            collapsing = false;
            openProgress = 0f;
            collapseTimer = 0f;
            if (visual != null)
            {
                if (originalParent != null && visual.parent != originalParent)
                {
                    visual.SetParent(originalParent, false);
                    visual.localPosition = baseLocalPosition;
                    visual.localRotation = baseLocalRotation;
                }
                visual.localScale = Vector3.zero;
                visual.gameObject.SetActive(false);
            }
        }

        public void UpdateVisual(float dt, Transform jetTransform, float jetSpeed)
        {
            if (visual == null) return;

            if (collapsing)
            {
                collapseTimer -= dt;
                float t = 1f - Mathf.Clamp01(collapseTimer / Mathf.Max(0.05f, collapseDurationSeconds));
                float scaleMult = Mathf.Lerp(1f, collapseEndScale, t);
                visual.localScale = fullScale * scaleMult;

                Vector3 backDir = jetTransform != null ? -jetTransform.forward : -Vector3.forward;
                float driftSpeed = Mathf.Max(8f, jetSpeed * 0.35f);
                visual.position += (backDir * driftSpeed + Vector3.down * 4.5f) * dt;

                if (collapseTimer <= 0f)
                {
                    ReleaseImmediate();
                }
                return;
            }

            if (!active) return;

            float rate = 1f / Mathf.Max(0.05f, openDurationSeconds);
            openProgress = Mathf.MoveTowards(openProgress, 1f, dt * rate);

            float scaleFactor = openProgress;
            if (openOvershootScale > 1.01f)
            {
                scaleFactor = openProgress < 0.75f
                    ? Mathf.Lerp(0f, openOvershootScale, openProgress / 0.75f)
                    : Mathf.Lerp(openOvershootScale, 1f, (openProgress - 0.75f) / 0.25f);
            }
            visual.localScale = fullScale * scaleFactor;

            float swayTime = Time.time + swayPhaseOffset;
            float pitchSway = Mathf.Sin(swayTime * 2.3f) * swayDegrees;
            float yawSway = Mathf.Cos(swayTime * 1.7f) * swayDegrees;
            visual.localRotation = baseLocalRotation * Quaternion.Euler(pitchSway, yawSway, 0f);
        }
    }

    /// <summary>
    /// Two-stage drag chute controller (Pilot Chute -> Main Chute) with Animator-ready slots and zero per-frame allocations.
    /// </summary>
    public class DragChuteController : MonoBehaviour
    {
        [SerializeField] private FlightController flightController;
        [SerializeField] private Rigidbody aircraftRigidbody;

        [Header("Chute Slots")]
        [SerializeField] private ChuteStageSlot pilotChute = new ChuteStageSlot();
        [SerializeField] private ChuteStageSlot mainChute = new ChuteStageSlot();

        private ChuteStage currentStage = ChuteStage.None;
        private float pullDelayTimer;
        private float mainRampProgress;

        public ChuteStage CurrentStage => currentStage;
        public bool IsAnyDeployed => currentStage != ChuteStage.None;

        private void Awake()
        {
            if (flightController == null) flightController = GetComponentInParent<FlightController>();
            if (aircraftRigidbody == null) aircraftRigidbody = GetComponentInParent<Rigidbody>();

            pilotChute.Initialize(0f);
            mainChute.Initialize(1.3f);
        }

        public void ToggleChute()
        {
            if (currentStage != ChuteStage.None)
            {
                Jettison();
                return;
            }

            if (flightController == null || flightController.Data == null) return;

            JetData data = flightController.Data;
            if (flightController.IsGrounded && flightController.Speed <= data.dragChuteMaxSpeed)
            {
                DeployMainDirectly();
            }
            else
            {
                DeployPilot();
            }
        }

        private void DeployPilot()
        {
            currentStage = ChuteStage.Pilot;
            pullDelayTimer = 0f;
            mainRampProgress = 0f;
            pilotChute.Deploy();
            mainChute.ReleaseImmediate();
        }

        private void DeployMainDirectly()
        {
            currentStage = ChuteStage.Main;
            mainRampProgress = 0f;
            pilotChute.ReleaseImmediate();
            mainChute.Deploy();
        }

        public void Jettison()
        {
            currentStage = ChuteStage.None;
            pullDelayTimer = 0f;
            mainRampProgress = 0f;
            pilotChute.Release(transform);
            mainChute.Release(transform);
        }

        private void FixedUpdate()
        {
            if (currentStage == ChuteStage.None || flightController == null || flightController.Data == null || aircraftRigidbody == null)
            {
                return;
            }

            JetData data = flightController.Data;
            float dt = Time.fixedDeltaTime;
            float speed = flightController.Speed;

            if (speed < data.dragChuteAutoDetachSpeed)
            {
                Jettison();
                return;
            }

            if (currentStage == ChuteStage.Pilot)
            {
                if (flightController.IsGrounded && speed <= data.dragChuteMaxSpeed)
                {
                    pullDelayTimer += dt;
                    if (pullDelayTimer >= data.mainChutePullDelay)
                    {
                        DeployMainDirectly();
                    }
                }
                else
                {
                    pullDelayTimer = 0f;
                }
            }
            else if (currentStage == ChuteStage.Main)
            {
                float rampRate = data.mainChuteRampTime > 0.01f ? dt / data.mainChuteRampTime : 1f;
                mainRampProgress = Mathf.MoveTowards(mainRampProgress, 1f, rampRate);
            }

            ApplyChuteDrag(data, speed);
        }

        private void ApplyChuteDrag(JetData data, float speed)
        {
            if (speed < 0.5f) return;

            Vector3 velocity = aircraftRigidbody.linearVelocity;
            float densityRatio = Mathf.Exp(-Mathf.Max(0f, flightController.Altitude) / 8500f);
            float dynamicPressure = 0.5f * (data.airDensity * densityRatio) * speed * speed;

            float dragForce = 0f;
            if (currentStage == ChuteStage.Pilot)
            {
                dragForce = dynamicPressure * data.pilotChuteDragArea * data.pilotChuteDragCoefficient;
            }
            else if (currentStage == ChuteStage.Main)
            {
                dragForce = dynamicPressure * data.mainChuteDragArea * data.mainChuteDragCoefficient * mainRampProgress;
            }

            if (dragForce > 0f)
            {
                aircraftRigidbody.AddForce(-velocity.normalized * dragForce, ForceMode.Force);
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            float spd = flightController != null ? flightController.Speed : 0f;
            pilotChute.UpdateVisual(dt, transform, spd);
            mainChute.UpdateVisual(dt, transform, spd);
        }
    }
}
