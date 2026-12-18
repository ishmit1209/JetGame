using System.Collections.Generic;
using JetCombat.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JetCombat.Editor
{
    public static class AlpineWaterAndVillageBuilder
    {
        [MenuItem("Jet Combat/Terrain/Build Water, Roads & Villages")]
        public static void BuildWaterAndDetails()
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("[AlpineWater] No active Terrain found.");
                return;
            }

            TerrainBiomeProfile profile = TerrainHeightmapImporter.LoadOrCreateDefaultProfile();

            Shader waterShader = Shader.Find("JetCombat/ValleyWaterURP");
            const string matPath = "Assets/_Game/Data/Terrain/Textures/LakeWaterMat.mat";
            Material waterMat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (waterMat == null)
            {
                waterMat = new Material(waterShader != null ? waterShader : Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(waterMat, matPath);
            }
            else if (waterShader != null)
            {
                waterMat.shader = waterShader;
            }
            EditorUtility.SetDirty(waterMat);

            GameObject existing = GameObject.Find("AlpineWaterAndVillages");
            if (existing != null) Object.DestroyImmediate(existing);

            var root = new GameObject("AlpineWaterAndVillages");

            // 1. Valley River Ribbon along the carved east valley channel
            BuildRiverRibbon(root.transform, terrain, profile, waterMat);

            // 2. Alpine Lakes in valley basins
            CreateLakeQuad(root.transform, "AlpineLake_South", new Vector3(1150f, profile.baseElevationOffset + profile.riverLevel - 16f, -1800f), new Vector2(460f, 360f), waterMat);
            CreateLakeQuad(root.transform, "AlpineLake_North", new Vector3(-950f, profile.baseElevationOffset + profile.riverLevel - 14f, 3400f), new Vector2(380f, 310f), waterMat);

            // 3. Small Low-Poly Valley Village on flat valley floor
            BuildValleyVillage(root.transform, terrain, new Vector3(-680f, 0f, 2100f));

            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[AlpineWater] Built flowing valley river, alpine lakes, and valley village.");
        }

        private static void BuildRiverRibbon(Transform parent, Terrain terrain, TerrainBiomeProfile profile, Material waterMat)
        {
            var go = new GameObject("ValleyRiver");
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = waterMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            const int segments = 120;
            const float halfWidth = 42f;
            float startZ = profile.terrainOriginXZ.y + 400f;
            float endZ = profile.terrainOriginXZ.y + profile.terrainSizeMeters - 400f;

            var verts = new List<Vector3>((segments + 1) * 2);
            var uvs = new List<Vector2>((segments + 1) * 2);
            var cols = new List<Color>((segments + 1) * 2);
            var tris = new List<int>(segments * 6);

            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float wz = Mathf.Lerp(startZ, endZ, t);
                float cx = 720f + Mathf.Sin(wz * 0.0008f) * 340f;
                float terrainH = terrain.SampleHeight(new Vector3(cx, 0f, wz)) + terrain.transform.position.y;
                float wy = terrainH + 2.2f;

                verts.Add(new Vector3(cx - halfWidth, wy, wz));
                verts.Add(new Vector3(cx + halfWidth, wy, wz));
                uvs.Add(new Vector2(0f, t * 24f));
                uvs.Add(new Vector2(1f, t * 24f));
                cols.Add(new Color(0.9f, 0f, 0f, 0.25f));
                cols.Add(new Color(0.9f, 0f, 0f, 0.25f));

                if (i < segments)
                {
                    int idx = i * 2;
                    tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
                    tris.Add(idx + 1); tris.Add(idx + 2); tris.Add(idx + 3);
                }
            }

            Mesh m = new Mesh { name = "ValleyRiverMesh" };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetColors(cols);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            mf.sharedMesh = m;
        }

        private static void CreateLakeQuad(Transform parent, string name, Vector3 pos, Vector2 size, Material waterMat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Plane);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = new Vector3(size.x * 0.1f, 1f, size.y * 0.1f);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = waterMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static void BuildValleyVillage(Transform parent, Terrain terrain, Vector3 centerXZ)
        {
            var village = new GameObject("ValleyVillage");
            village.transform.SetParent(parent, false);

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material wallMat = new Material(lit) { color = new Color(0.84f, 0.80f, 0.72f, 1f), enableInstancing = true };
            Material roofMat = new Material(lit) { color = new Color(0.55f, 0.22f, 0.16f, 1f), enableInstancing = true };

            Vector3[] offsets =
            {
                new Vector3(-35f, 0f, -20f), new Vector3(0f, 0f, -22f), new Vector3(36f, 0f, -18f),
                new Vector3(-30f, 0f, 24f), new Vector3(12f, 0f, 28f), new Vector3(44f, 0f, 24f)
            };

            for (int i = 0; i < offsets.Length; i++)
            {
                Vector3 wp = centerXZ + offsets[i];
                wp.y = terrain.SampleHeight(wp) + terrain.transform.position.y;
                var house = new GameObject($"VillageHouse_{i}");
                house.transform.SetParent(village.transform, false);
                house.transform.SetPositionAndRotation(wp, Quaternion.Euler(0f, (i * 37f) % 360f, 0f));

                var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.transform.SetParent(house.transform, false);
                body.transform.localPosition = new Vector3(0f, 2.2f, 0f);
                body.transform.localScale = new Vector3(9f, 4.4f, 7f);
                body.GetComponent<MeshRenderer>().sharedMaterial = wallMat;
                body.isStatic = true;

                var roof = GameObject.CreatePrimitive(PrimitiveType.Cube);
                roof.transform.SetParent(house.transform, false);
                roof.transform.localPosition = new Vector3(0f, 5.0f, 0f);
                roof.transform.localRotation = Quaternion.Euler(0f, 0f, 12f);
                roof.transform.localScale = new Vector3(10.2f, 1.4f, 8.2f);
                Object.DestroyImmediate(roof.GetComponent<Collider>());
                roof.GetComponent<MeshRenderer>().sharedMaterial = roofMat;
                roof.isStatic = true;
            }
            StaticBatchingUtility.Combine(village);
        }
    }
}
