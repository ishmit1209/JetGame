using UnityEngine;
using UnityEngine.InputSystem;
using JetCombat.Flight;
using JetCombat.Missions;
using JetCombat.Weapons;

namespace JetCombat.Enemies
{
    public sealed class GroundEnemySpawner : MonoBehaviour
    {
        [SerializeField] private GameObject radarPrefab, gunPrefab, strykerPrefab;
        [SerializeField] private float distance = 3000f;
        private bool spawned;

        private void Update()
        {
            if (!spawned && Keyboard.current != null && Keyboard.current.f6Key.wasPressedThisFrame) Spawn();
        }

        public void Spawn()
        {
            FlightController player = FindFirstObjectByType<FlightController>();
            if (player == null) return;
            Vector3 origin = player.transform.position + player.transform.forward * distance;
            SpawnOne(radarPrefab, origin + player.transform.right * -35f);
            SpawnOne(gunPrefab, origin);
            SpawnOne(strykerPrefab, origin + player.transform.right * 35f);
            spawned = true;
        }

        private static void SpawnOne(GameObject prefab, Vector3 position)
        {
            if (prefab != null)
            {
                GameObject instance = Object.Instantiate(prefab, position, Quaternion.identity);
                GroundTarget target = instance.GetComponent<GroundTarget>();
                MissionManager mission = Object.FindFirstObjectByType<MissionManager>();
                if (mission != null) mission.RegisterGroundTarget(target);
            }
        }
    }
}
