using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using JetCombat.Missions;
using JetCombat.UI;

namespace JetCombat.Editor
{
    public static class AirbaseIntegrationSetup
    {
        [MenuItem("Tools/Jet Combat/Sync Gameplay Environment To Showcase")]
        public static void SyncGameplayEnvironmentToShowcase()
        {
            string prevScene = EditorSceneManager.GetActiveScene().path;

            // 1. Read exact gameplay environment from FlightTest.unity
            EditorSceneManager.OpenScene("Assets/_Game/Scenes/FlightTest.unity", OpenSceneMode.Single);

            Material skybox = RenderSettings.skybox;
            AmbientMode ambMode = RenderSettings.ambientMode;
            float ambInt = RenderSettings.ambientIntensity;
            Color ambSky = RenderSettings.ambientSkyColor;
            Color ambEq = RenderSettings.ambientEquatorColor;
            Color ambGnd = RenderSettings.ambientGroundColor;
            bool fog = RenderSettings.fog;
            FogMode fogMode = RenderSettings.fogMode;
            Color fogCol = RenderSettings.fogColor;
            float fogDens = RenderSettings.fogDensity;
            float fogStart = RenderSettings.fogStartDistance;
            float fogEnd = RenderSettings.fogEndDistance;
            DefaultReflectionMode reflMode = RenderSettings.defaultReflectionMode;
            float reflInt = RenderSettings.reflectionIntensity;

            var ftSun = RenderSettings.sun ?? GameObject.Find("Directional Light")?.GetComponent<Light>();
            Quaternion sunRot = ftSun != null ? ftSun.transform.rotation : Quaternion.Euler(44f, 325f, 0f);
            Color sunCol = ftSun != null ? ftSun.color : new Color(1f, 0.965f, 0.9f);
            float sunInt = ftSun != null ? ftSun.intensity : 1.65f;
            LightShadows sunShadows = ftSun != null ? ftSun.shadows : LightShadows.Soft;
            float sunShadowStrength = ftSun != null ? ftSun.shadowStrength : 1f;

            var ftVol = Object.FindAnyObjectByType<Volume>();
            VolumeProfile volProfile = ftVol != null ? ftVol.sharedProfile : AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/VolumeProfiles/DefaultVolumeProfile.asset");

            var ftCam = UnityEngine.Camera.main;
            float camFov = ftCam != null ? ftCam.fieldOfView : 40f;
            float camNear = ftCam != null ? ftCam.nearClipPlane : 0.3f;
            float camFar = ftCam != null ? ftCam.farClipPlane : 5000f;
            bool camHdr = ftCam == null || ftCam.allowHDR;

            var ftTerrain = Object.FindAnyObjectByType<Terrain>();
            Vector3 terPos = ftTerrain != null ? ftTerrain.transform.position : new Vector3(-10000f, -180f, -10000f);
            TerrainData terData = ftTerrain != null ? ftTerrain.terrainData : AssetDatabase.LoadAssetAtPath<TerrainData>("Assets/_Game/Data/Terrain/FlightTestTerrainData.asset");
            float terTreeDist = ftTerrain != null ? ftTerrain.treeDistance : 1500f;
            float terTreeBb = ftTerrain != null ? ftTerrain.treeBillboardDistance : 300f;
            float terDetailDist = ftTerrain != null ? ftTerrain.detailObjectDistance : 150f;
            float terPixErr = ftTerrain != null ? ftTerrain.heightmapPixelError : 3f;
            float terBaseDist = ftTerrain != null ? ftTerrain.basemapDistance : 2000f;

            var ftAirbase = GameObject.Find("Airbase_Main");
            Vector3 abPos = ftAirbase != null ? ftAirbase.transform.position : Vector3.zero;
            Quaternion abRot = ftAirbase != null ? ftAirbase.transform.rotation : Quaternion.identity;
            Vector3 abScale = ftAirbase != null ? ftAirbase.transform.localScale : new Vector3(1.75f, 1.75f, 1.75f);

            // 2. Apply to MenuShowcase.unity
            var msScene = EditorSceneManager.OpenScene("Assets/_Game/Scenes/MenuShowcase.unity", OpenSceneMode.Single);

            var fakeShowcase = GameObject.Find("AirbaseHangarShowcase");
            if (fakeShowcase != null) Object.DestroyImmediate(fakeShowcase);

            RenderSettings.skybox = skybox;
            RenderSettings.ambientMode = ambMode;
            RenderSettings.ambientIntensity = ambInt;
            RenderSettings.ambientSkyColor = ambSky;
            RenderSettings.ambientEquatorColor = ambEq;
            RenderSettings.ambientGroundColor = ambGnd;
            RenderSettings.fog = fog;
            RenderSettings.fogMode = fogMode;
            RenderSettings.fogColor = fogCol;
            RenderSettings.fogDensity = fogDens;
            RenderSettings.fogStartDistance = fogStart;
            RenderSettings.fogEndDistance = fogEnd;
            RenderSettings.defaultReflectionMode = reflMode;
            RenderSettings.reflectionIntensity = reflInt;

            var msSun = GameObject.Find("Directional Light")?.GetComponent<Light>();
            if (msSun != null)
            {
                msSun.transform.rotation = sunRot;
                msSun.color = sunCol;
                msSun.intensity = sunInt;
                msSun.shadows = sunShadows;
                msSun.shadowStrength = sunShadowStrength;
                RenderSettings.sun = msSun;
            }

            var msVol = Object.FindAnyObjectByType<Volume>();
            if (msVol != null && volProfile != null)
            {
                msVol.sharedProfile = volProfile;
            }

            var msCam = UnityEngine.Camera.main;
            if (msCam != null)
            {
                msCam.fieldOfView = camFov;
                msCam.nearClipPlane = camNear;
                msCam.farClipPlane = camFar;
                msCam.allowHDR = camHdr;
            }

            // Real Airbase_Main
            var msAirbase = GameObject.Find("Airbase_Main");
            if (msAirbase == null)
            {
                var abPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Environment/Airbase_Main.prefab");
                if (abPrefab != null) msAirbase = PrefabUtility.InstantiatePrefab(abPrefab) as GameObject;
            }
            if (msAirbase != null)
            {
                msAirbase.transform.SetPositionAndRotation(abPos, abRot);
                msAirbase.transform.localScale = abScale;
                // Disable any gameplay ServiceZone inside Airbase_Main if present
                foreach (var sz in msAirbase.GetComponentsInChildren<ServiceZone>(true))
                {
                    sz.gameObject.SetActive(false);
                }
            }

            // Real FlightTerrain
            var msTerrain = Object.FindAnyObjectByType<Terrain>();
            if (msTerrain == null && terData != null)
            {
                GameObject terGo = Terrain.CreateTerrainGameObject(terData);
                terGo.name = "FlightTerrain";
                msTerrain = terGo.GetComponent<Terrain>();
            }
            if (msTerrain != null)
            {
                msTerrain.transform.position = terPos;
                msTerrain.terrainData = terData;
                msTerrain.treeDistance = terTreeDist;
                msTerrain.treeBillboardDistance = terTreeBb;
                msTerrain.detailObjectDistance = terDetailDist;
                msTerrain.heightmapPixelError = terPixErr;
                msTerrain.basemapDistance = terBaseDist;
                msTerrain.gameObject.isStatic = true;
            }

            // Place jet on actual Airbase_Main apron in front of hangar shelter
            var director = Object.FindAnyObjectByType<ShowcaseLoopDirector>();
            if (director != null)
            {
                var so = new SerializedObject(director);
                var turntable = so.FindProperty("hangarTurntable").objectReferenceValue as Transform;
                var jetVis = so.FindProperty("hangarJetVisual").objectReferenceValue as GameObject;
                if (turntable != null)
                {
                    if (turntable.parent != null)
                    {
                        turntable.parent.gameObject.SetActive(true);
                        turntable.parent.position = Vector3.zero;
                        turntable.parent.rotation = Quaternion.identity;
                        foreach (MeshRenderer mr in turntable.parent.GetComponentsInChildren<MeshRenderer>(true))
                        {
                            if (!mr.transform.IsChildOf(turntable) && mr.transform != turntable)
                                mr.gameObject.SetActive(false);
                        }
                    }

                    if (jetVis == null)
                    {
                        var pj = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/PlayerJet.prefab");
                        Transform v2 = pj != null ? pj.transform.Find("Visual_V2") : null;
                        if (v2 != null)
                        {
                            jetVis = Object.Instantiate(v2.gameObject, turntable, false);
                            jetVis.name = "HangarJet_Visual_V2";
                            jetVis.transform.localPosition = Vector3.zero;
                            so.FindProperty("hangarJetVisual").objectReferenceValue = jetVis;
                        }
                    }

                    if (jetVis != null)
                    {
                        foreach (Renderer r in jetVis.GetComponentsInChildren<Renderer>(true))
                        {
                            r.shadowCastingMode = ShadowCastingMode.On;
                            r.receiveShadows = true;
                        }
                    }

                    Vector3 apronSpot = new Vector3(-1656.81f, 0f, -195f);
                    if (msAirbase != null)
                    {
                        Transform zp = msAirbase.transform.Find("Zone_Parking");
                        if (zp != null)
                        {
                            apronSpot = new Vector3(zp.position.x, 0.5f, zp.position.z + 26f);
                        }
                    }
                    turntable.position = apronSpot;
                    turntable.rotation = Quaternion.identity;
                    so.FindProperty("fixedTurntableEuler").vector3Value = Vector3.zero;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    director.SnapJetToGround();

                    var probe = GameObject.Find("SkyReflectionProbe")?.GetComponent<ReflectionProbe>();
                    if (probe != null)
                    {
                        probe.transform.position = turntable.position + Vector3.up * 3.5f;
                        probe.size = new Vector3(60f, 30f, 60f);
                    }
                }
            }

            DynamicGI.UpdateEnvironment();
            EditorSceneManager.SaveScene(msScene);
            Debug.Log("[AirbaseIntegrationSetup] Synced FlightTest gameplay environment to MenuShowcase.unity.");

            if (!string.IsNullOrEmpty(prevScene) && prevScene != EditorSceneManager.GetActiveScene().path)
            {
                EditorSceneManager.OpenScene(prevScene, OpenSceneMode.Single);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
    }
}
