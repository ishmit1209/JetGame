using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;

namespace JetCombat.Editor
{
    public static class MapScene
    {
        const string Folder = "Assets/_Game/Terrain/Maps";
        static Terrain terr;
        static float Hy(float x, float z) { return terr.SampleHeight(new Vector3(x, 0, z)) + terr.transform.position.y; }

        static Material MakeLit(string path, string colorTex, string normalTex, float tile, Color tint, float smooth)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            var c = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Game/Textures/World/" + colorTex + "_Color.jpg");
            var n = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Game/Textures/World/" + normalTex + "_Normal.jpg");
            m.SetTexture("_BaseMap", c); m.SetTextureScale("_BaseMap", new Vector2(tile, tile));
            if (n != null) { m.SetTexture("_BumpMap", n); m.SetTextureScale("_BumpMap", new Vector2(tile, tile)); m.EnableKeyword("_NORMALMAP"); }
            m.SetColor("_BaseColor", tint); m.SetFloat("_Smoothness", smooth); m.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(m); return m;
        }

        static Mesh Strip(List<Vector3> pts, float width, float vScale, bool snapUp, float yOff)
        {
            var verts = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            float dist = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 a = pts[Mathf.Max(0, i - 1)], b = pts[Mathf.Min(pts.Count - 1, i + 1)];
                Vector3 d = b - a; d.y = 0; d = d.normalized; Vector3 left = Vector3.Cross(Vector3.up, d);
                Vector3 p = pts[i]; if (i > 0) dist += (pts[i] - pts[i - 1]).magnitude;
                Vector3 l = p - left * width * 0.5f, r = p + left * width * 0.5f;
                if (snapUp) { l.y = Hy(l.x, l.z) + yOff; r.y = Hy(r.x, r.z) + yOff; } else { l.y = p.y; r.y = p.y; }
                verts.Add(l); verts.Add(r); uvs.Add(new Vector2(0, dist / vScale)); uvs.Add(new Vector2(1, dist / vScale));
            }
            for (int i = 0; i < pts.Count - 1; i++) { int k = i * 2; tris.Add(k); tris.Add(k + 2); tris.Add(k + 1); tris.Add(k + 1); tris.Add(k + 2); tris.Add(k + 3); }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 }; mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            if (mesh.normals.Length > 0 && mesh.normals[0].y < 0) { for (int i = 0; i < tris.Count; i += 3) { int t = tris[i + 1]; tris[i + 1] = tris[i + 2]; tris[i + 2] = t; } mesh.SetTriangles(tris, 0); mesh.RecalculateNormals(); }
            return mesh;
        }

        static Mesh MakeArch(int seed, float R, float thick, float depth)
        {
            int N = 64, M = 18; var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            float th0 = -0.16f * Mathf.PI, th1 = 1.16f * Mathf.PI; float len = 0;
            Vector3 prev = Vector3.zero;
            for (int i = 0; i <= N; i++)
            {
                float th = Mathf.Lerp(th0, th1, i / (float)N); float cs = Mathf.Cos(th), sn = Mathf.Sin(th);
                float a = thick * (0.55f + 0.55f * Mathf.Abs(cs)), b = depth * (0.55f + 0.45f * Mathf.Abs(cs));
                Vector3 cen = new Vector3(cs * R, sn * R, 0); if (i > 0) len += (cen - prev).magnitude; prev = cen;
                for (int j = 0; j <= M; j++)
                {
                    float ph = j / (float)M * Mathf.PI * 2f; float rr = a * Mathf.Cos(ph), zz = b * Mathf.Sin(ph);
                    Vector3 p = new Vector3(cs * (R + rr), sn * (R + rr), zz);
                    float nz = MapGen.Perlin(p.x * 0.045f + 3f, p.y * 0.045f + p.z * 0.03f, seed) * 9f + MapGen.Perlin(p.x * 0.14f, p.y * 0.14f + p.z * 0.1f, seed + 5) * 3.5f;
                    p += new Vector3(cs, sn, 0.4f * Mathf.Sin(ph)) * nz;
                    v.Add(p); uv.Add(new Vector2(len / 40f, j / (float)M * 3f));
                }
            }
            for (int i = 0; i < N; i++) for (int j = 0; j < M; j++) { int k = i * (M + 1) + j; t.Add(k); t.Add(k + 1); t.Add(k + M + 1); t.Add(k + 1); t.Add(k + M + 2); t.Add(k + M + 1); }
            var m = new Mesh { indexFormat = IndexFormat.UInt32 }; m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0); m.RecalculateNormals();
            // orientation check: first outer vertex normal should point away from section center
            int test = (N / 2) * (M + 1); Vector3 outward = (v[test] - new Vector3(Mathf.Cos(Mathf.PI * 0.5f) * R, R, 0)).normalized;
            if (Vector3.Dot(m.normals[test], outward) < 0) { for (int i = 0; i < t.Count; i += 3) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; } m.SetTriangles(t, 0); m.RecalculateNormals(); }
            m.RecalculateBounds(); return m;
        }

        static void SetDefaultsOnPad(Transform root, GameObject[] props, MGPad pad, System.Random rnd, int count, float spacing)
        {
            if (props.Length == 0) return;
            int placed = 0, tries = 0; var used = new List<Vector2>();
            while (placed < count && tries++ < count * 30)
            {
                float x = pad.c.x + (float)(rnd.NextDouble() * 2 - 1) * (pad.rx - 14f), z = pad.c.y + (float)(rnd.NextDouble() * 2 - 1) * (pad.rz - 14f);
                bool ok = true; foreach (var u in used) if ((u - new Vector2(x, z)).magnitude < spacing) { ok = false; break; }
                if (!ok) continue; used.Add(new Vector2(x, z));
                var pf = props[rnd.Next(props.Length)]; if (pf == null) continue;
                var go = PrefabUtility.InstantiatePrefab(pf, root) as GameObject;
                go.transform.position = new Vector3(x, pad.h, z); go.transform.rotation = Quaternion.Euler(0, (float)rnd.NextDouble() * 360f, 0);
                placed++;
            }
        }

        public static void Build(string key)
        {
            var sp = MapGen.GetSpec(key); string name = sp.name;
            var L = JsonUtility.FromJson<MGLayout>(File.ReadAllText(Folder + "/" + name + "_Layout.json"));
            var td = AssetDatabase.LoadAssetAtPath<TerrainData>(Folder + "/" + name + "_TerrainData.asset");
            string src = "Assets/_Game/Scenes/FlightTest.unity", dst = "Assets/_Game/Scenes/" + name + ".unity";
            EditorSceneManager.SaveOpenScenes();
            EditorSceneManager.OpenScene(src, OpenSceneMode.Single);
            AssetDatabase.DeleteAsset(dst); AssetDatabase.CopyAsset(src, dst);
            var scene = EditorSceneManager.OpenScene(dst, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects().ToList();
            Func<string, GameObject> R = n => roots.FirstOrDefault(g => g != null && g.name == n);

            terr = UnityEngine.Object.FindFirstObjectByType<Terrain>();
            var oldProtos = terr.terrainData.treePrototypes;
            var waterMat = R("LakeWater") != null ? R("LakeWater").GetComponent<MeshRenderer>().sharedMaterial : null;
            td.treePrototypes = oldProtos; td.detailPrototypes = new DetailPrototype[0];
            terr.terrainData = td; terr.GetComponent<TerrainCollider>().terrainData = td;
            terr.transform.position = new Vector3(-L.size / 2f, L.baseY, -L.size / 2f);
            terr.heightmapPixelError = 5f; terr.basemapDistance = 9000f; terr.treeDistance = 3500f; terr.treeBillboardDistance = 900f; terr.treeMaximumFullLODCount = 150; terr.shadowCastingMode = ShadowCastingMode.Off; terr.detailObjectDistance = 0f; terr.drawInstanced = true;

            foreach (var n in new[] { "Landmarks", "LakeWater", "AlpineWaterAndVillages" }) { var g = R(n); if (g != null) UnityEngine.Object.DestroyImmediate(g); }

            // tree/rock clear zones then paint
            MapTextureBuilder.Clear.Clear();
            Action<MGPad, float> addClear = (p, m) => MapTextureBuilder.Clear.Add(new Vector4(p.c.x, p.c.y, p.rx + m, p.rz + m));
            MapTextureBuilder.Flat.Clear(); MapTextureBuilder.Flat.Add(new Vector4(L.shelf.c.x, L.shelf.c.y, L.shelf.rx + 30f, L.shelf.rz + 30f)); foreach (var fp in L.bigPads) MapTextureBuilder.Flat.Add(new Vector4(fp.c.x, fp.c.y, fp.rx, fp.rz)); foreach (var fp in L.smallPads) MapTextureBuilder.Flat.Add(new Vector4(fp.c.x, fp.c.y, fp.rx, fp.rz));
            addClear(L.shelf, 120f); foreach (var p in L.bigPads) addClear(p, 40f); foreach (var p in L.smallPads) addClear(p, 25f);
            foreach (var r in L.roads) for (int i = 0; i < r.pts.Count; i += 4) MapTextureBuilder.Clear.Add(new Vector4(r.pts[i].x, r.pts[i].y, 12f, 12f));
            MapTextureBuilder.Paint(terr, L.biome, true, 2048, 60000, sp.seed);

            // move airbase + player stuff onto the shelf
            Vector3 off = new Vector3(L.shelf.c.x, L.shelf.h, L.shelf.c.y + 130f);
            foreach (var n in new[] { "Airbase_Main", "PlayerJet", "ServiceZone", "GroundTargets", "TargetDrones", "GroundTarget_Vehicle", "GroundTarget_Radar", "GroundTarget_Crate", "GroundTarget_Bunker", "HOTAS", "SkyReflectionProbe", "Runway" })
            { var g = R(n); if (g != null) g.transform.position += off; }
            var aim = new GameObject("Spawn_Air"); aim.transform.position = new Vector3(L.shelf.c.x - 1500f, L.shelf.h + 1200f, L.shelf.c.y + 2500f); aim.transform.rotation = Quaternion.Euler(0, 90, 0);

            var propsRoot = new GameObject("MapProps").transform;
            // enemy base on first big pad
            var eb = R("EnemyBase");
            GameObject[] props = new GameObject[0];
            if (eb != null)
            {
                var spawner = eb.GetComponent<MonoBehaviour>();
                var so = new SerializedObject(spawner);
                var list = new List<GameObject>();
                foreach (var f in new[] { "propBunker", "propAntenna", "propBarracks", "propFuelTank", "propTruck", "propShelter", "propHangarSmall", "propFuelCistern", "propHumvee", "propApc", "propCommsMast" })
                { var pr = so.FindProperty(f); if (pr != null && pr.objectReferenceValue != null) list.Add(pr.objectReferenceValue as GameObject); }
                props = list.ToArray();
                if (L.bigPads.Count > 0)
                {
                    var bp = L.bigPads[0]; eb.transform.position = new Vector3(bp.c.x, bp.h, bp.c.y);
                    var wp = so.FindProperty("baseWorldPosition"); if (wp != null) wp.vector3Value = new Vector3(bp.c.x, 0f, bp.c.y);
                    so.ApplyModifiedProperties();
                }
            }
            var rnd = new System.Random(sp.seed + 99);
            for (int i = 1; i < L.bigPads.Count; i++) SetDefaultsOnPad(propsRoot, props, L.bigPads[i], rnd, 26, 42f);
            foreach (var pad in L.smallPads) SetDefaultsOnPad(propsRoot, props, pad, rnd, 4, 22f);

            // roads
            var roadMat = MakeLit(Folder + "/Road_Mat.mat", "Ground054", "Ground054", 1f, new Color(0.62f, 0.58f, 0.52f), 0.05f);
            var roadsGo = new GameObject("Roads");
            int ri = 0;
            foreach (var r in L.roads)
            {
                var pts = new List<Vector3>(); for (int i = 0; i < r.pts.Count; i += 2) pts.Add(new Vector3(r.pts[i].x, 0, r.pts[i].y));
                if (pts.Count < 2) continue;
                var go = new GameObject("Road_" + (ri++)); go.transform.SetParent(roadsGo.transform, false);
                var m = Strip(pts, 9f, 8f, true, 0.25f); go.AddComponent<MeshFilter>().sharedMesh = m; var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = roadMat; mr.shadowCastingMode = ShadowCastingMode.Off;
            }
            // rivers and sea
            var riversGo = new GameObject("Rivers");
            if (waterMat != null)
            {
                int rvi = 0;
                foreach (var s in L.spines)
                {
                    var pts = new List<Vector3>(); for (int i = 0; i < s.pts.Count; i += 2) pts.Add(new Vector3(s.pts[i].x, Hy(s.pts[i].x, s.pts[i].y) + 1.8f, s.pts[i].y));
                    var sm = new List<Vector3>(); for (int i = 0; i < pts.Count; i++) { float y = 1e9f; for (int k = -6; k <= 6; k++) y = Mathf.Min(y, pts[Mathf.Clamp(i + k, 0, pts.Count - 1)].y); sm.Add(new Vector3(pts[i].x, y, pts[i].z)); }
                    if (L.seaLevel > -9000f) { for (int i = 0; i < sm.Count; i++) if (sm[i].y < L.seaLevel) sm[i] = new Vector3(sm[i].x, L.seaLevel, sm[i].z); }
                    var go = new GameObject("River_" + (rvi++)); go.transform.SetParent(riversGo.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = Strip(sm, 80f, 40f, false, 0f); var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = waterMat; mr.shadowCastingMode = ShadowCastingMode.Off;
                }
                if (L.seaLevel > -9000f)
                {
                    var sea = GameObject.CreatePrimitive(PrimitiveType.Plane); sea.name = "Sea"; UnityEngine.Object.DestroyImmediate(sea.GetComponent<Collider>());
                    sea.transform.position = new Vector3(0, L.seaLevel, 0); sea.transform.localScale = new Vector3(L.size / 10f * 3f, 1, L.size / 10f * 3f); sea.GetComponent<MeshRenderer>().sharedMaterial = waterMat; sea.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                }
            }
            // bridges
            var bridgePf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Models/Environment/Bridge_Truss.fbx");
            var bridgeMat = MakeLit(Folder + "/Bridge_Mat.mat", "Rock064", "Rock064", 6f, new Color(0.8f, 0.8f, 0.78f), 0.1f);
            if (bridgePf != null)
                foreach (var b in L.bridges)
                {
                    var go = PrefabUtility.InstantiatePrefab(bridgePf) as GameObject; go.name = "Bridge";
                    float yaw = b.z * Mathf.Deg2Rad; Vector3 dirRiver = new Vector3(-Mathf.Sin(yaw), 0, Mathf.Cos(yaw)); Vector3 perp = new Vector3(-dirRiver.z, 0, dirRiver.x);
                    go.transform.localScale = Vector3.one * 3.4f; go.transform.position = new Vector3(b.x, Hy(b.x, b.y) + 5.5f, b.y); go.transform.right = perp;
                    foreach (var mr in go.GetComponentsInChildren<MeshRenderer>()) mr.sharedMaterial = bridgeMat;
                    foreach (var mf in go.GetComponentsInChildren<MeshFilter>()) { var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; }
                    go.transform.SetParent(propsRoot, true);
                }
            // arches
            string rockTex = L.biome == "Desert" ? "Rock061" : L.biome == "Volcanic" ? "Rock063" : L.biome == "Islands" ? "Rock064" : "Rock030";
            var rockMat = MakeLit(Folder + "/Arch_" + L.biome + ".mat", rockTex, rockTex, 1f, L.biome == "Desert" ? new Color(1f, 0.62f, 0.45f) : Color.white, 0.12f);
            var archRoot = new GameObject("RockArches").transform; int ai = 0;
            foreach (var a in L.arches)
            {
                float rad = 55f + (float)rnd.NextDouble() * 55f; var mesh = MakeArch(sp.seed + ai, rad, 16f + rad * 0.12f, 22f + rad * 0.15f); AssetDatabase.CreateAsset(mesh, Folder + "/" + name + "_Arch" + ai + ".asset");
                var go = new GameObject("Arch_" + ai++); go.transform.SetParent(archRoot, false);
                go.transform.position = new Vector3(a.x, Hy(a.x, a.y) - 6f, a.y); go.transform.rotation = Quaternion.Euler(0, a.z, 0);
                go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = rockMat; go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }

            // camera + build settings + map data
            foreach (var cam in UnityEngine.Object.FindObjectsByType<UnityEngine.Camera>(FindObjectsInactive.Include)) cam.farClipPlane = Mathf.Max(cam.farClipPlane, 40000f);
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            var bs = EditorBuildSettings.scenes.ToList(); if (!bs.Any(s => s.path == dst)) { bs.Add(new EditorBuildSettingsScene(dst, true)); EditorBuildSettings.scenes = bs.ToArray(); }
            AssetDatabase.SaveAssets();
            Debug.Log("[MapScene] built " + dst + " props=" + props.Length + " roads=" + roadsGo.transform.childCount);
        }

        public static void Unlock(string mapAsset, string sceneName)
        {
            var g = AssetDatabase.FindAssets(mapAsset + " t:ScriptableObject");
            foreach (var id in g)
            {
                var o = AssetDatabase.LoadAssetAtPath<ScriptableObject>(AssetDatabase.GUIDToAssetPath(id)); if (o == null || o.name != mapAsset) continue;
                var so = new SerializedObject(o); so.FindProperty("sceneName").stringValue = sceneName; so.FindProperty("isLocked").boolValue = false; so.ApplyModifiedProperties(); EditorUtility.SetDirty(o);
            }
        }

        [MenuItem("Jet Combat/Maps/Build Scene - Alpine")] static void BA() { Build("Alpine"); Unlock("Map_01_AlpineValley", "Map_AlpineValley"); }
        [MenuItem("Jet Combat/Maps/Build Scene - Arctic")] static void BR() { Build("Arctic"); Unlock("Map_02_ArcticFjord", "Map_ArcticFjord"); }
        [MenuItem("Jet Combat/Maps/Build Scene - Desert")] static void BD() { Build("Desert"); Unlock("Map_03_DesertCanyon", "Map_DesertCanyon"); }
        [MenuItem("Jet Combat/Maps/Build Scene - Volcanic")] static void BV() { Build("Volcanic"); Unlock("Map_04_VolcanicRidge", "Map_VolcanicRidge"); }
        [MenuItem("Jet Combat/Maps/Build Scene - Islands")] static void BI() { Build("Islands"); Unlock("Map_05_OceanicArchipelago", "Map_OceanicArchipelago"); }
    }
}
