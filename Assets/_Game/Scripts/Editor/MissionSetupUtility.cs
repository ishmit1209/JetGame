using JetCombat.Enemies;
using JetCombat.Missions;
using JetCombat.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace JetCombat.Editor
{
    public static class MissionSetupUtility
    {
        [MenuItem("Tools/Jet Combat/Setup Missions & Enemy Base")]
        public static void RunSetup()
        {
            const string missionsDir = "Assets/_Game/Data/Missions";
            if (!AssetDatabase.IsValidFolder(missionsDir))
            {
                AssetDatabase.CreateFolder("Assets/_Game/Data", "Missions");
            }

            var missionAssets = new MissionData[5];
            string[] names =
            {
                "Operation Iron Thunder",
                "Operation Frostbite",
                "Operation Red Canyon",
                "Operation Ashfall",
                "Operation Midnight"
            };
            string[] briefings =
            {
                "Strike the enemy alpine airbase. Destroy all Radar, SAM, and Fuel targets and neutralize 60% of base forces.",
                "Intercept armored supply columns crossing the frozen fjord.",
                "Neutralize deep-canyon SAM batteries under radar silence.",
                "Destroy the geothermal radar hub and escorting interceptors.",
                "Nighttime precision strike on the coastal naval air station."
            };

            for (int i = 0; i < 5; i++)
            {
                string path = $"{missionsDir}/Mission_{i + 1:00}.asset";
                MissionData md = AssetDatabase.LoadAssetAtPath<MissionData>(path);
                if (md == null)
                {
                    md = ScriptableObject.CreateInstance<MissionData>();
                    AssetDatabase.CreateAsset(md, path);
                }

                md.missionNumber = i + 1;
                md.missionTitle = names[i];
                md.missionType = MissionType.Destroy;
                md.objectiveSummary = i == 0 ? "BASE STRIKE (60% + KEY)" : "CLASSIFIED";
                md.missionSubtitle = briefings[i];
                md.comingSoon = i > 0;
                md.requiredBaseKillFraction = 0.6f;
                EditorUtility.SetDirty(md);
                missionAssets[i] = md;
            }

            MenuConfigData menuConfig = AssetDatabase.LoadAssetAtPath<MenuConfigData>("Assets/_Game/Data/DefaultMenuConfig.asset");
            if (menuConfig != null)
            {
                menuConfig.missions = missionAssets;
                EditorUtility.SetDirty(menuConfig);
            }

            GameObject airbaseAssets = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Environment/Airbase_Assets.prefab");
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            string prevScenePath = activeScene.path;
            bool needOpenFlightTest = prevScenePath != "Assets/_Game/Scenes/FlightTest.unity";

            var flightScene = needOpenFlightTest
                ? EditorSceneManager.OpenScene("Assets/_Game/Scenes/FlightTest.unity", OpenSceneMode.Single)
                : activeScene;

            GroundEnemySpawner spawner = Object.FindAnyObjectByType<GroundEnemySpawner>();
            if (spawner != null && airbaseAssets != null)
            {
                SerializedObject so = new SerializedObject(spawner);
                so.FindProperty("airbaseAssetsPrefab").objectReferenceValue = airbaseAssets;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(spawner);
                EditorSceneManager.SaveScene(flightScene);
            }

            if (needOpenFlightTest && !string.IsNullOrEmpty(prevScenePath))
            {
                EditorSceneManager.OpenScene(prevScenePath, OpenSceneMode.Single);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[MissionSetupUtility] Created Mission_01..05, wired DefaultMenuConfig.missions, and wired GroundEnemySpawner.airbaseAssetsPrefab.");
        }
    }
}
