using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using JetCombat.Missions;
using JetCombat.UI;

namespace JetCombat.Editor
{
    public static class AirbaseIntegrationSetup
    {
        [MenuItem("Tools/Jet Combat/Setup Airbase Repair Zone & Hangar Scene")]
        public static void Run()
        {
            // 1. Update DefaultServiceZoneData.asset
            var szData = AssetDatabase.LoadAssetAtPath<ServiceZoneData>("Assets/_Game/Data/DefaultServiceZoneData.asset");
            if (szData != null)
            {
                szData.zoneSize = new Vector3(1800f, 150f, 450f);
                szData.maxSpeedForService = 40f;
                szData.maxHoverHeight = 25f;
                EditorUtility.SetDirty(szData);
            }

            string prevScene = EditorSceneManager.GetActiveScene().path;

            // 2. Update FlightTest.unity ServiceZone
            var ftScene = EditorSceneManager.OpenScene("Assets/_Game/Scenes/FlightTest.unity", OpenSceneMode.Single);
            var sz = Object.FindAnyObjectByType<ServiceZone>();
            if (sz != null)
            {
                sz.transform.position = new Vector3(-150f, 75f, -160f);
                sz.transform.rotation = Quaternion.identity;
                var box = sz.GetComponent<BoxCollider>();
                if (box != null)
                {
                    box.isTrigger = true;
                    box.size = new Vector3(1800f, 150f, 450f);
                }
                EditorUtility.SetDirty(sz);
                EditorSceneManager.SaveScene(ftScene);
                Debug.Log("[AirbaseIntegrationSetup] Updated ServiceZone in FlightTest.unity.");
            }

            // 3. Update MenuShowcase.unity with Airbase_Main
            var msScene = EditorSceneManager.OpenScene("Assets/_Game/Scenes/MenuShowcase.unity", OpenSceneMode.Single);
            var director = Object.FindAnyObjectByType<ShowcaseLoopDirector>();
            if (director != null)
            {
                var so = new SerializedObject(director);
                var turntable = so.FindProperty("hangarTurntable").objectReferenceValue as Transform;

                // Ensure Airbase_Main is in MenuShowcase
                GameObject ab = GameObject.Find("Airbase_Main");
                if (ab == null)
                {
                    var abPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Environment/Airbase_Main.prefab");
                    if (abPrefab != null)
                    {
                        ab = PrefabUtility.InstantiatePrefab(abPrefab) as GameObject;
                    }
                }
                if (ab != null)
                {
                    ab.transform.position = Vector3.zero;
                    ab.transform.rotation = Quaternion.identity;
                    ab.transform.localScale = new Vector3(1.75f, 1.75f, 1.75f);
                }

                // Disable fake box meshes in the old hangar rig (keep hangarTurntable & jet visual active!)
                if (turntable != null && turntable.parent != null)
                {
                    Transform rigRoot = turntable.parent;
                    foreach (MeshRenderer mr in rigRoot.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (!mr.transform.IsChildOf(turntable) && mr.transform != turntable)
                        {
                            mr.gameObject.SetActive(false);
                        }
                    }

                    // Position turntable on the apron in front of Zone_Parking / hangar, facing +Z (toward runway)
                    Vector3 apronPos = new Vector3(-946.75f * 1.75f, 1.18f, -110f * 1.75f);
                    if (ab != null)
                    {
                        Transform zp = ab.transform.Find("Zone_Parking");
                        if (zp != null)
                        {
                            apronPos = new Vector3(zp.position.x, 1.18f, zp.position.z + 28f);
                        }
                    }
                    rigRoot.position = Vector3.zero;
                    rigRoot.rotation = Quaternion.identity;
                    turntable.position = apronPos;
                    turntable.rotation = Quaternion.identity;
                    so.FindProperty("fixedTurntableEuler").vector3Value = Vector3.zero;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                EditorUtility.SetDirty(director);
                EditorSceneManager.SaveScene(msScene);
                Debug.Log("[AirbaseIntegrationSetup] Updated MenuShowcase.unity with Airbase_Main hangar showcase.");
            }

            if (!string.IsNullOrEmpty(prevScene) && prevScene != EditorSceneManager.GetActiveScene().path)
            {
                EditorSceneManager.OpenScene(prevScene, OpenSceneMode.Single);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
    }
}
