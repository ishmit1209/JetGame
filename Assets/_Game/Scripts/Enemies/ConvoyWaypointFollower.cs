using JetCombat.Weapons;
using UnityEngine;

namespace JetCombat.Enemies
{
    /// <summary>
    /// Moves a ground vehicle along a closed waypoint loop at 5-12 m/s,
    /// snapped to the active terrain and aligned to the travel direction.
    /// Zero per-frame allocations.
    /// </summary>
    public sealed class ConvoyWaypointFollower : MonoBehaviour
    {
        [SerializeField, Range(3f, 15f)] private float speed = 8f;
        [SerializeField, Range(30f, 360f)] private float turnSpeedDeg = 120f;

        private Vector3[] waypoints;
        private int currentIndex;
        private GroundTarget groundTarget;
        private Terrain cachedTerrain;

        public void Initialize(Vector3[] loopWaypoints, float moveSpeed, int startIndex = 0)
        {
            waypoints = loopWaypoints;
            speed = Mathf.Clamp(moveSpeed, 5f, 12f);
            currentIndex = waypoints != null && waypoints.Length > 0 ? Mathf.Abs(startIndex) % waypoints.Length : 0;
            groundTarget = GetComponent<GroundTarget>();
            cachedTerrain = Terrain.activeTerrain;
        }

        private void Update()
        {
            if (waypoints == null || waypoints.Length < 2) return;
            if (groundTarget != null && groundTarget.IsDestroyed) return;

            Vector3 target = waypoints[currentIndex];
            Vector3 pos = transform.position;
            Vector3 flatDelta = new Vector3(target.x - pos.x, 0f, target.z - pos.z);
            float distSq = flatDelta.sqrMagnitude;
            if (distSq < 16f)
            {
                currentIndex = (currentIndex + 1) % waypoints.Length;
                target = waypoints[currentIndex];
                flatDelta = new Vector3(target.x - pos.x, 0f, target.z - pos.z);
            }

            if (flatDelta.sqrMagnitude > 0.01f)
            {
                Vector3 dir = flatDelta.normalized;
                pos += dir * (speed * Time.deltaTime);

                if (cachedTerrain == null) cachedTerrain = Terrain.activeTerrain;
                if (cachedTerrain != null && cachedTerrain.terrainData != null)
                {
                    pos.y = cachedTerrain.SampleHeight(pos) + cachedTerrain.transform.position.y;
                    TerrainData td = cachedTerrain.terrainData;
                    Vector3 tPos = cachedTerrain.transform.position;
                    float nx = Mathf.Clamp01((pos.x - tPos.x) / td.size.x);
                    float nz = Mathf.Clamp01((pos.z - tPos.z) / td.size.z);
                    Vector3 normal = td.GetInterpolatedNormal(nx, nz);
                    Vector3 fwd = Vector3.ProjectOnPlane(dir, normal);
                    if (fwd.sqrMagnitude > 0.001f)
                    {
                        Quaternion targetRot = Quaternion.LookRotation(fwd.normalized, normal);
                        transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, turnSpeedDeg * Time.deltaTime);
                    }
                }
                else
                {
                    Quaternion targetRot = Quaternion.LookRotation(dir, Vector3.up);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, turnSpeedDeg * Time.deltaTime);
                }

                transform.position = pos;
            }
        }
    }
}
