using UnityEngine;
using UnityEngine.InputSystem;
using JetCombat.Missions;
using JetCombat.Weapons;

namespace JetCombat.Enemies
{
    [DefaultExecutionOrder(10)]
    public sealed class GroundEnemySpawner : MonoBehaviour
    {
        [SerializeField] private GameObject radarPrefab, gunPrefab, strykerPrefab, radarStationPrefab, samRadarPrefab, samIrPrefab;
        [SerializeField] private Vector3 baseWorldPosition = new Vector3(0f, 0f, 5700f);
        [SerializeField] private Transform[] spawnPoints;

        private GroundEnemyVehicle[] pooledVehicles;
        private Transform[] assignedSpawns;

        private void Awake()
        {
            SpawnInitial();
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
            {
                RespawnAll();
            }
        }

        private void SpawnInitial()
        {
            if (pooledVehicles != null || spawnPoints == null || spawnPoints.Length == 0) return;

            if (baseWorldPosition.sqrMagnitude > 1f)
            {
                SnapToTerrain(baseWorldPosition, transform.rotation, out Vector3 snappedBase, out _);
                transform.position = snappedBase;
            }

            int extraCount = (radarStationPrefab != null ? 1 : 0) + (samRadarPrefab != null ? 1 : 0) + (samIrPrefab != null ? 1 : 0);
            int totalSlots = spawnPoints.Length + extraCount;
            pooledVehicles = new GroundEnemyVehicle[totalSlots];
            assignedSpawns = new Transform[totalSlots];
            MissionManager mission = FindAnyObjectByType<MissionManager>();

            for (int i = 0; i < spawnPoints.Length; i++)
            {
                Transform sp = spawnPoints[i];
                if (sp == null) continue;

                GameObject prefab = ResolvePrefabForSpawnPoint(sp.name);
                if (prefab == null) continue;

                SnapToTerrain(sp.position, sp.rotation, out Vector3 pos, out Quaternion rot);
                GameObject instance = Instantiate(prefab, pos, rot);
                GroundEnemyVehicle vehicle = instance.GetComponent<GroundEnemyVehicle>();
                pooledVehicles[i] = vehicle;
                assignedSpawns[i] = sp;

                if (mission != null)
                {
                    GroundTarget target = instance.GetComponent<GroundTarget>();
                    if (target != null) mission.RegisterGroundTarget(target);
                }
            }

            int nextIdx = spawnPoints.Length;
            if (radarStationPrefab != null)
            {
                SpawnExtraAt(radarStationPrefab, "RadarStation", transform.position + new Vector3(45f, 0f, 35f), nextIdx++, mission);
            }
            if (samRadarPrefab != null)
            {
                SpawnExtraAt(samRadarPrefab, "SAM_Radar_Launcher", transform.position + new Vector3(-140f, 0f, 140f), nextIdx++, mission);
            }
            if (samIrPrefab != null)
            {
                SpawnExtraAt(samIrPrefab, "SAM_IR_Launcher", transform.position + new Vector3(140f, 0f, 140f), nextIdx++, mission);
            }
        }

        private void SpawnExtraAt(GameObject prefab, string objName, Vector3 worldPos, int slotIdx, MissionManager mission)
        {
            SnapToTerrain(worldPos, Quaternion.identity, out Vector3 pos, out Quaternion rot);
            GameObject go = Instantiate(prefab, pos, rot);
            go.name = objName;
            pooledVehicles[slotIdx] = go.GetComponent<GroundEnemyVehicle>();
            assignedSpawns[slotIdx] = transform;
            if (mission != null)
            {
                var gt = go.GetComponent<GroundTarget>();
                if (gt != null) mission.RegisterGroundTarget(gt);
            }
        }

        public void RespawnAll()
        {
            if (pooledVehicles == null)
            {
                SpawnInitial();
                return;
            }

            for (int i = 0; i < pooledVehicles.Length; i++)
            {
                GroundEnemyVehicle vehicle = pooledVehicles[i];
                Transform sp = assignedSpawns[i];
                if (vehicle == null || sp == null) continue;

                SnapToTerrain(sp.position, sp.rotation, out Vector3 pos, out Quaternion rot);
                vehicle.transform.SetPositionAndRotation(pos, rot);
                vehicle.ResetVehicle();
            }
        }

        private GameObject ResolvePrefabForSpawnPoint(string spawnName)
        {
            if (spawnName.Contains("Stryker")) return strykerPrefab;
            if (spawnName.Contains("Radar")) return radarPrefab;
            if (spawnName.Contains("Gun")) return gunPrefab;
            return gunPrefab != null ? gunPrefab : (strykerPrefab != null ? strykerPrefab : radarPrefab);
        }

        private static void SnapToTerrain(Vector3 worldPos, Quaternion baseRot, out Vector3 snappedPos, out Quaternion alignedRot)
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                snappedPos = worldPos;
                alignedRot = baseRot;
                return;
            }

            TerrainData td = terrain.terrainData;
            Vector3 tPos = terrain.transform.position;
            float y = terrain.SampleHeight(worldPos) + tPos.y;
            snappedPos = new Vector3(worldPos.x, y, worldPos.z);

            float normX = Mathf.Clamp01((worldPos.x - tPos.x) / td.size.x);
            float normZ = Mathf.Clamp01((worldPos.z - tPos.z) / td.size.z);
            Vector3 normal = td.GetInterpolatedNormal(normX, normZ);
            Vector3 fwd = Vector3.ProjectOnPlane(baseRot * Vector3.forward, normal);
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.ProjectOnPlane(Vector3.forward, normal);
            alignedRot = Quaternion.LookRotation(fwd.normalized, normal);
        }
    }
}
