using UnityEngine;

namespace JetCombat.Damage
{
    /// <summary>
    /// World-space pilot parachute canopy + 10 suspension lines.
    /// Never parented to a tumbling body; positioned and oriented in LateUpdate by EjectionController.
    /// </summary>
    public class PilotParachute : MonoBehaviour
    {
        [SerializeField] private Transform pilotChuteTransform;
        [SerializeField] private Transform mainChuteTransform;
        [SerializeField] private MeshRenderer mainChuteRenderer;
        [SerializeField] private LineRenderer[] suspensionLines;

        private const int RimLineCount = 10;
        private const float RimRadius = 4.1f;

        private Transform leftShoulderAnchor;
        private Transform rightShoulderAnchor;
        private bool mainDeployed;
        private bool landingFadeStarted;
        private float openProgress;
        private float landingElapsed;
        private Vector3 mainFullScale = Vector3.one;

        public void ConfigureParts(Transform pilotChute, Transform mainChute, MeshRenderer mainRenderer, LineRenderer[] lines)
        {
            pilotChuteTransform = pilotChute;
            mainChuteTransform = mainChute;
            mainChuteRenderer = mainRenderer;
            suspensionLines = lines;
            if (mainChuteTransform != null && mainChuteTransform.localScale.sqrMagnitude > 0.01f)
            {
                mainFullScale = mainChuteTransform.localScale;
            }
        }

        public void Initialize(Transform leftShoulder, Transform rightShoulder)
        {
            leftShoulderAnchor = leftShoulder;
            rightShoulderAnchor = rightShoulder;
            if (mainChuteTransform != null && mainChuteTransform.localScale.sqrMagnitude > 0.01f)
            {
                mainFullScale = mainChuteTransform.localScale;
            }
            ResetState();
        }

        public void ResetState()
        {
            mainDeployed = false;
            landingFadeStarted = false;
            openProgress = 0f;
            landingElapsed = 0f;
            if (pilotChuteTransform != null) pilotChuteTransform.gameObject.SetActive(false);
            if (mainChuteTransform != null)
            {
                mainChuteTransform.localScale = Vector3.zero;
                mainChuteTransform.gameObject.SetActive(false);
            }
            if (suspensionLines != null)
            {
                for (int i = 0; i < suspensionLines.Length; i++)
                {
                    if (suspensionLines[i] != null) suspensionLines[i].enabled = false;
                }
            }
            gameObject.SetActive(false);
        }

        public void DeployDrogue()
        {
            gameObject.SetActive(true);
            if (pilotChuteTransform != null) pilotChuteTransform.gameObject.SetActive(true);
        }

        public void DeployMain()
        {
            gameObject.SetActive(true);
            mainDeployed = true;
            openProgress = 0f;
            if (mainChuteTransform != null)
            {
                mainChuteTransform.gameObject.SetActive(true);
                mainChuteTransform.localScale = Vector3.zero;
            }
            if (suspensionLines != null)
            {
                for (int i = 0; i < suspensionLines.Length; i++)
                {
                    if (suspensionLines[i] != null) suspensionLines[i].enabled = true;
                }
            }
        }

        public void BeginPostLandingFade()
        {
            landingFadeStarted = true;
            landingElapsed = 0f;
        }

        public void SyncWorldPoseAndLines(Vector3 canopyAnchorWorldPos, Quaternion canopyWorldRot, float dt)
        {
            transform.SetPositionAndRotation(canopyAnchorWorldPos, canopyWorldRot);

            if (mainDeployed && !landingFadeStarted && mainChuteTransform != null)
            {
                openProgress = Mathf.Min(1f, openProgress + dt / 1.5f);
                float ease = Mathf.Sin(openProgress * Mathf.PI * 0.5f);
                float overshoot = openProgress < 0.8f
                    ? Mathf.Lerp(0f, 1.08f, ease)
                    : Mathf.Lerp(1.08f, 1f, (openProgress - 0.8f) / 0.2f);
                mainChuteTransform.localScale = mainFullScale * overshoot;
            }

            if (landingFadeStarted)
            {
                landingElapsed += dt;
                if (landingElapsed >= 10f)
                {
                    float fadeOut = Mathf.Clamp01(1f - (landingElapsed - 10f) / 1.2f);
                    if (mainChuteTransform != null) mainChuteTransform.localScale = mainFullScale * fadeOut;
                    if (fadeOut <= 0.01f)
                    {
                        ResetState();
                        return;
                    }
                }
            }

            if (mainChuteRenderer != null)
            {
                mainChuteRenderer.localBounds = new Bounds(Vector3.zero, new Vector3(14f, 14f, 14f));
            }

            if (suspensionLines == null || !mainDeployed) return;

            Vector3 leftPos = leftShoulderAnchor != null ? leftShoulderAnchor.position : canopyAnchorWorldPos - Vector3.up * 7f;
            Vector3 rightPos = rightShoulderAnchor != null ? rightShoulderAnchor.position : canopyAnchorWorldPos - Vector3.up * 7f;

            int count = Mathf.Min(suspensionLines.Length, RimLineCount);
            for (int i = 0; i < count; i++)
            {
                var lr = suspensionLines[i];
                if (lr == null || !lr.enabled) continue;
                float angle = (i / (float)count) * Mathf.PI * 2f;
                Vector3 rimLocal = new Vector3(Mathf.Cos(angle) * RimRadius, -0.2f, Mathf.Sin(angle) * RimRadius);
                Vector3 shoulder = (Mathf.Cos(angle) < 0f) ? leftPos : rightPos;
                lr.SetPosition(0, shoulder);
                lr.SetPosition(1, transform.TransformPoint(rimLocal));
            }
        }
    }
}
