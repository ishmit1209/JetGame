using UnityEngine;

namespace JetCombat.Weapons
{
    /// <summary>
    /// Shared radar visibility model used by the player radar, enemy jets, and ground radars.
    /// Evaluates IFF, RCS, aspect angle, <100m AGL ground clutter, chaff, cone, horizon, and LOS.
    /// Zero per-frame allocations.
    /// </summary>
    public static class RadarDetectionUtility
    {
        public static bool EvaluateVisibility(
            Component observer,
            Vector3 observerForward,
            float baseRange,
            float coneHalfAngleDeg,
            RadarTarget target,
            out float effectiveRange,
            out string rejectReason)
        {
            effectiveRange = baseRange;
            rejectReason = "OK";

            if (observer == null || target == null || !target.gameObject.activeInHierarchy)
            {
                rejectReason = "Invalid";
                return false;
            }

            if (target.transform.IsChildOf(observer.transform.root))
            {
                rejectReason = "Self";
                return false;
            }

            if (!UnitTeam.AreHostile(observer, target))
            {
                rejectReason = "IFF";
                return false;
            }

            Vector3 origin = observer.transform.position;
            Vector3 targetPos = target.WorldPosition;
            Vector3 toTarget = targetPos - origin;
            float dist = toTarget.magnitude;
            if (dist < 2f)
            {
                rejectReason = "TooClose";
                return false;
            }

            Vector3 dir = toTarget / dist;
            if (coneHalfAngleDeg < 179.9f)
            {
                float angle = Vector3.Angle(observerForward, dir);
                if (angle > coneHalfAngleDeg)
                {
                    rejectReason = "Cone";
                    return false;
                }
            }

            // 1. Scale by target Radar Cross Section (jets farther, ground vehicles shorter)
            float rcsScale = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0.1f, target.RadarCrossSection)), 0.35f, 1.5f);

            // 2. Aspect scaling (head-on 1.0x, side 0.78x, rear 0.62x)
            float aspectDot = Vector3.Dot(-dir, target.transform.forward);
            float aspectScale = aspectDot >= 0f
                ? Mathf.Lerp(0.78f, 1.0f, aspectDot)
                : Mathf.Lerp(0.78f, 0.62f, -aspectDot);

            // 3. Ground clutter penalty below 100 m AGL
            float terrainY = SampleTerrainY(targetPos);
            float targetAgl = targetPos.y - terrainY;
            float clutterScale = targetAgl < 100f
                ? Mathf.Lerp(0.45f, 1.0f, Mathf.Clamp01(targetAgl / 100f))
                : 1.0f;

            // 4. Chaff penalty near target
            int chaffCount = CountActiveChaffNear(targetPos, 450f);
            float chaffScale = chaffCount > 0 ? Mathf.Max(0.35f, 1f - chaffCount * 0.18f) : 1f;

            // 5. Radar horizon cap (4.12 * (sqrt(h1) + sqrt(h2)) km)
            float obsH = Mathf.Max(2f, origin.y - SampleTerrainY(origin));
            float tgtH = Mathf.Max(2f, targetAgl);
            float horizonMeters = 4120f * (Mathf.Sqrt(obsH) + Mathf.Sqrt(tgtH));

            effectiveRange = Mathf.Min(baseRange * rcsScale * aspectScale * clutterScale * chaffScale, horizonMeters);
            if (dist > effectiveRange)
            {
                rejectReason = chaffCount > 0 ? "Chaff" : (targetAgl < 100f ? "Clutter" : (dist > horizonMeters ? "Horizon" : "Range"));
                return false;
            }

            // 6. Terrain & large building line of sight
            if (Physics.Linecast(origin, targetPos, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                Transform hitRoot = hit.transform != null ? hit.transform.root : null;
                if (hitRoot != observer.transform.root && hitRoot != target.transform.root)
                {
                    rejectReason = "LOS:" + (hit.collider != null ? hit.collider.name : "Terrain");
                    return false;
                }
            }

            return true;
        }

        public static float SampleTerrainY(Vector3 worldPos)
        {
            return Terrain.activeTerrain != null
                ? Terrain.activeTerrain.SampleHeight(worldPos) + Terrain.activeTerrain.transform.position.y
                : 0f;
        }

        private static int CountActiveChaffNear(Vector3 pos, float radius)
        {
            float rSq = radius * radius;
            int count = 0;
            var clouds = ChaffCloud.ActiveClouds;
            for (int i = 0; i < clouds.Count; i++)
            {
                var c = clouds[i];
                if (c != null && c.gameObject.activeInHierarchy && (c.WorldPosition - pos).sqrMagnitude <= rSq)
                {
                    count++;
                }
            }
            return count;
        }
    }
}
