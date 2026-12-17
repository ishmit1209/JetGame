using JetCombat.Damage;
using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Simple moving target drone (circle or straight patrol) with DamageReceiver and HeatSource.
    /// </summary>
    public class TargetDrone : MonoBehaviour
    {
        public enum PatrolPattern
        {
            Circle = 0,
            StraightLine = 1
        }

        [SerializeField] private PatrolPattern pattern = PatrolPattern.Circle;
        [SerializeField, Min(20f)] private float speed = 130f;
        [SerializeField, Min(50f)] private float orbitRadius = 450f;
        [SerializeField, Min(100f)] private float lineLength = 1600f;
        [SerializeField] private DamageReceiver damageReceiver;
        [SerializeField] private HeatSource heatSource;

        private Vector3 startPos;
        private Quaternion startRot;
        private float progress;
        private bool destroyed;

        private void Awake()
        {
            startPos = transform.position;
            startRot = transform.rotation;
            if (damageReceiver == null) damageReceiver = GetComponent<DamageReceiver>();
            if (heatSource == null) heatSource = GetComponentInChildren<HeatSource>(true);
        }

        private void OnEnable()
        {
            if (damageReceiver != null)
            {
                damageReceiver.OnJetDestroyed += HandleDestroyed;
                damageReceiver.OnPartsReset += HandleReset;
            }
        }

        private void OnDisable()
        {
            if (damageReceiver != null)
            {
                damageReceiver.OnJetDestroyed -= HandleDestroyed;
                damageReceiver.OnPartsReset -= HandleReset;
            }
        }

        private void Update()
        {
            if (GetComponent<AiJetPilot>() != null) return;

            if (destroyed)
            {
                transform.position += Vector3.down * (35f * Time.deltaTime);
                transform.Rotate(25f * Time.deltaTime, 0f, 45f * Time.deltaTime);
                return;
            }

            float dt = Time.deltaTime;
            if (pattern == PatrolPattern.Circle)
            {
                float angularSpeed = speed / Mathf.Max(orbitRadius, 50f);
                progress += angularSpeed * dt;
                Vector3 offset = new Vector3(Mathf.Cos(progress) * orbitRadius, 0f, Mathf.Sin(progress) * orbitRadius);
                Vector3 nextOffset = new Vector3(Mathf.Cos(progress + 0.02f) * orbitRadius, 0f, Mathf.Sin(progress + 0.02f) * orbitRadius);
                transform.position = startPos + offset;
                Vector3 dir = (nextOffset - offset).normalized;
                if (dir.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(dir);
            }
            else
            {
                progress += speed * dt;
                float pingPong = Mathf.PingPong(progress, lineLength);
                bool forward = ((int)(progress / Mathf.Max(lineLength, 1f)) % 2) == 0;
                Vector3 fwd = startRot * Vector3.forward;
                transform.position = startPos + fwd * pingPong;
                transform.rotation = forward ? startRot : Quaternion.LookRotation(-fwd);
            }
        }

        private void HandleDestroyed(JetDestructionCause _)
        {
            destroyed = true;
            if (heatSource != null) heatSource.gameObject.SetActive(false);
            JetCombat.UI.KillFeedHUD.ReportKill("Target Drone", 200, "shot down");
        }

        public void HandleReset()
        {
            destroyed = false;
            progress = 0f;
            transform.SetPositionAndRotation(startPos, startRot);
            if (heatSource != null) heatSource.gameObject.SetActive(true);
        }
    }
}
