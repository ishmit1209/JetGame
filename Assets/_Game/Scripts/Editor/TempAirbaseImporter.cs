using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace JetCombat.Editor
{
    public static class TempAirbaseImporter
    {
        private const string BaseDir = "Assets/_Game/Models/Airbase_Final";
        private const string TexturesDir = BaseDir + "/Textures";
        private const string GeneratedTexDir = TexturesDir + "/Generated";
        private const string MaterialsDir = BaseDir + "/Materials";
        private const string PrefabsDir = "Assets/_Game/Prefabs/Environment";
        private const string MainFbxPath = BaseDir + "/Airbase_Final.fbx";
        private const string AssetsFbxPath = BaseDir + "/Airbase_Assets.fbx";
        private const string JsonPath = BaseDir + "/materials.json";

        private static readonly string[] ColliderKeywords =
        {
            "runway", "apron", "ground", "tarmac", "taxiway", "asphalt", "concrete",
            "road", "hangar", "shelter", "tower", "building", "bunker", "pad", "ramp"
        };

        private static readonly string[] SkipColliderKeywords =
        {
            "prop", "tree", "bush", "wheel", "tire", "tyre", "car", "truck", "vehicle",
            "barrel", "crate", "cone", "sign", "lamp", "light", "pole", "antenna",
            "radar", "mast", "dish", "chair", "table", "box", "pallet", "pipe",
            "wire", "cable", "spawn", "threshold", "zone_"
        };

        private static readonly string[] SmallPropKeywords =
        {
            "prop", "tree", "bush", "barrel", "crate", "cone", "sign", "lamp",
            "pole", "chair", "table", "box", "pallet", "wheel", "tire", "tyre"
        };

        public static void Run()
        {
            // 1. Configure FBX importers
            ConfigureFbxImporter(MainFbxPath);
            ConfigureFbxImporter(AssetsFbxPath);

            // 2. Parse materials.json and build URP Lit materials
            if (!File.Exists(JsonPath))
            {
                Debug.LogError($"[AirbaseImporter] Missing {JsonPath}");
                return;
            }

            string jsonText = File.ReadAllText(JsonPath);
            var rootObj = MiniJson.Deserialize(jsonText) as Dictionary<string, object>;
            if (rootObj == null)
            {
                Debug.LogError("[AirbaseImporter] Failed to parse materials.json");
                return;
            }

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null)
            {
                Debug.LogError("[AirbaseImporter] Universal Render Pipeline/Lit shader not found");
                return;
            }

            EnsureFolder(GeneratedTexDir);
            EnsureFolder(MaterialsDir);
            EnsureFolder(PrefabsDir);

            var matMap = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in rootObj)
            {
                var spec = kvp.Value as Dictionary<string, object>;
                if (spec == null) continue;
                Material mat = CreateOrUpdateMaterial(kvp.Key, spec, urpLit);
                if (mat != null) matMap[kvp.Key] = mat;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // Remap materials onto both FBXs
            RemapFbxMaterials(MainFbxPath, matMap);
            RemapFbxMaterials(AssetsFbxPath, matMap);

            // 3. Build Airbase_Main.prefab
            GameObject mainPrefab = BuildAirbaseMainPrefab(matMap);

            // 4 & 5. Open FlightTest, flatten terrain under Airbase_Main, and place Airbase_Main
            PlaceInFlightTest(mainPrefab);

            // 7. Build Airbase_Assets.prefab
            BuildAirbaseAssetsPrefab(matMap);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AirbaseImporter] Completed Airbase_Final & Airbase_Assets import, terrain flatten, and FlightTest placement.");
        }

        private static void ConfigureFbxImporter(string fbxPath)
        {
            var imp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (imp == null)
            {
                Debug.LogError($"[AirbaseImporter] ModelImporter not found for {fbxPath}");
                return;
            }
            imp.globalScale = 1f;
            imp.useFileScale = true;
            imp.isReadable = false;
            imp.generateSecondaryUV = false;
            imp.materialImportMode = ModelImporterMaterialImportMode.None;
            imp.importNormals = ModelImporterNormals.Import;
            imp.SaveAndReimport();
            Debug.Log($"[AirbaseImporter] Configured FBX importer: {fbxPath}");
        }

        private static Material CreateOrUpdateMaterial(string matName, Dictionary<string, object> spec, Shader urpLit)
        {
            string safeName = SanitizeFileName(matName);
            string matPath = $"{MaterialsDir}/{safeName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(urpLit);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != urpLit)
            {
                mat.shader = urpLit;
            }

            string colorFile = GetString(spec, "color");
            string normalFile = GetString(spec, "normal");
            string roughFile = GetString(spec, "rough");
            string metalFile = GetString(spec, "metal");
            Color baseColor = GetColor(spec, "base", Color.white);
            float metallicScalar = GetFloat(spec, "metallic", 0f);
            float roughnessScalar = GetFloat(spec, "roughness", 0.5f);
            float alpha = GetFloat(spec, "alpha", 1f);
            Vector2 tiling = GetVec2(spec, "tiling", Vector2.one);
            Color? emission = GetOptionalColor(spec, "emission");

            Texture2D colorTex = LoadAndConfigureTexture(colorFile, isNormal: false, isSrgb: true);
            Texture2D normalTex = LoadAndConfigureTexture(normalFile, isNormal: true, isSrgb: false);
            Texture2D roughTex = LoadAndConfigureTexture(roughFile, isNormal: false, isSrgb: false);
            Texture2D metalTex = LoadAndConfigureTexture(metalFile, isNormal: false, isSrgb: false);

            bool isTransparent = matName.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0 || alpha < 0.999f;
            if (isTransparent)
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetFloat("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                mat.SetFloat("_Surface", 0f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_ZWrite", 1f);
                mat.SetFloat("_SrcBlend", (int)BlendMode.One);
                mat.SetFloat("_DstBlend", (int)BlendMode.Zero);
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = (int)RenderQueue.Geometry;
            }

            if (colorTex != null)
            {
                mat.SetTexture("_BaseMap", colorTex);
                mat.SetColor("_BaseColor", new Color(1f, 1f, 1f, alpha));
            }
            else
            {
                mat.SetTexture("_BaseMap", null);
                baseColor.a = alpha;
                mat.SetColor("_BaseColor", baseColor);
            }
            mat.SetTextureScale("_BaseMap", tiling);

            if (normalTex != null)
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetFloat("_BumpScale", 1f);
                mat.SetTextureScale("_BumpMap", tiling);
                mat.EnableKeyword("_NORMALMAP");
            }
            else
            {
                mat.SetTexture("_BumpMap", null);
                mat.DisableKeyword("_NORMALMAP");
            }

            if (roughTex != null || metalTex != null)
            {
                Texture2D packed = BakeMetallicSmoothness(safeName, metalTex, roughTex, metallicScalar, roughnessScalar);
                mat.SetTexture("_MetallicGlossMap", packed);
                mat.SetTextureScale("_MetallicGlossMap", tiling);
                mat.SetFloat("_SmoothnessTextureChannel", 0f); // Metallic Alpha
                mat.SetFloat("_Metallic", 1f);
                mat.SetFloat("_Smoothness", 1f);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                mat.SetTexture("_MetallicGlossMap", null);
                mat.SetFloat("_Metallic", metallicScalar);
                mat.SetFloat("_Smoothness", Mathf.Clamp01(1f - roughnessScalar));
                mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            }

            if (emission.HasValue && (emission.Value.r > 0.001f || emission.Value.g > 0.001f || emission.Value.b > 0.001f))
            {
                mat.SetColor("_EmissionColor", emission.Value);
                mat.EnableKeyword("_EMISSION");
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
            }

            mat.SetFloat("_EnvironmentReflections", 1f);
            mat.SetFloat("_SpecularHighlights", 1f);
            mat.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D LoadAndConfigureTexture(string fileName, bool isNormal, bool isSrgb)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string path = $"{TexturesDir}/{fileName}";
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null)
            {
                Debug.LogWarning($"[AirbaseImporter] Missing texture: {path}");
                return null;
            }

            bool dirty = false;
            var targetType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != targetType) { imp.textureType = targetType; dirty = true; }
            if (imp.sRGBTexture != isSrgb) { imp.sRGBTexture = isSrgb; dirty = true; }
            if (imp.isReadable) { imp.isReadable = false; dirty = true; }
            if (dirty) imp.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D BakeMetallicSmoothness(string safeName, Texture2D metalTex, Texture2D roughTex, float metalFallback, float roughFallback)
        {
            string outPath = $"{GeneratedTexDir}/{safeName}_MetallicSmoothness.png";
            Texture2D refTex = metalTex != null ? metalTex : roughTex;
            int w = Mathf.Min(1024, refTex != null ? refTex.width : 256);
            int h = Mathf.Min(1024, refTex != null ? refTex.height : 256);

            Color[] metalPixels = metalTex != null ? ReadPixelsViaRT(metalTex, w, h) : null;
            Color[] roughPixels = roughTex != null ? ReadPixelsViaRT(roughTex, w, h) : null;

            Texture2D outTex = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            Color[] outPixels = new Color[w * h];
            for (int i = 0; i < outPixels.Length; i++)
            {
                float m = metalPixels != null ? metalPixels[i].r : metalFallback;
                float r = roughPixels != null ? roughPixels[i].r : roughFallback;
                float s = Mathf.Clamp01(1f - r);
                outPixels[i] = new Color(m, m, m, s);
            }
            outTex.SetPixels(outPixels);
            outTex.Apply();

            File.WriteAllBytes(outPath, outTex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(outTex);

            AssetDatabase.ImportAsset(outPath, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(outPath) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = false;
                imp.isReadable = false;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(outPath);
        }

        private static Color[] ReadPixelsViaRT(Texture2D src, int w, int h)
        {
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(src, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            tmp.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tmp.Apply();
            Color[] px = tmp.GetPixels();
            UnityEngine.Object.DestroyImmediate(tmp);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return px;
        }

        private static void RemapFbxMaterials(string fbxPath, Dictionary<string, Material> matMap)
        {
            var imp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (imp == null) return;
            foreach (var kvp in matMap)
            {
                imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), kvp.Key), kvp.Value);
            }
            imp.SaveAndReimport();
        }

        private static GameObject BuildAirbaseMainPrefab(Dictionary<string, Material> matMap)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(MainFbxPath);
            GameObject inst = PrefabUtility.InstantiatePrefab(fbx) as GameObject;
            inst.name = "Airbase_Main";

            int collidersAdded = 0;
            int lodGroupsAdded = 0;

            var filters = inst.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                GameObject go = mf.gameObject;
                string lower = go.name.ToLowerInvariant();
                MeshRenderer mr = go.GetComponent<MeshRenderer>();

                if (ShouldAddCollider(lower) && mf.sharedMesh != null)
                {
                    var mc = go.GetComponent<MeshCollider>();
                    if (mc == null) mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    mc.convex = false;
                    collidersAdded++;
                }

                // Static batching for static geometry
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic);

                // Distance culling LODGroup for small props
                if (mr != null && ContainsAny(lower, SmallPropKeywords))
                {
                    var lodGroup = go.GetComponent<LODGroup>();
                    if (lodGroup == null) lodGroup = go.AddComponent<LODGroup>();
                    lodGroup.SetLODs(new[] { new LOD(0.02f, new Renderer[] { mr }) });
                    lodGroup.RecalculateBounds();
                    lodGroupsAdded++;
                }
            }

            string prefabPath = $"{PrefabsDir}/Airbase_Main.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
            UnityEngine.Object.DestroyImmediate(inst);
            Debug.Log($"[AirbaseImporter] Saved {prefabPath} (MeshColliders={collidersAdded}, PropLODs={lodGroupsAdded})");
            return prefab;
        }

        private static void BuildAirbaseAssetsPrefab(Dictionary<string, Material> matMap)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(AssetsFbxPath);
            if (fbx == null)
            {
                Debug.LogWarning($"[AirbaseImporter] Missing {AssetsFbxPath}");
                return;
            }
            GameObject inst = PrefabUtility.InstantiatePrefab(fbx) as GameObject;
            inst.name = "Airbase_Assets";

            var renderers = inst.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                GameObjectUtility.SetStaticEditorFlags(renderers[i].gameObject, StaticEditorFlags.BatchingStatic);
            }

            string prefabPath = $"{PrefabsDir}/Airbase_Assets.prefab";
            PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
            UnityEngine.Object.DestroyImmediate(inst);
            Debug.Log($"[AirbaseImporter] Saved {prefabPath}");
        }

        private static void PlaceInFlightTest(GameObject mainPrefab)
        {
            string scenePath = "Assets/_Game/Scenes/FlightTest.unity";
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            // Disable old airbase objects until verified
            DisableIfExists("Runway");
            DisableIfExists("RunwayControlTower");
            DisableIfExists("RunwayTowerCab");

            GameObject existing = GameObject.Find("Airbase_Main");
            if (existing != null) UnityEngine.Object.DestroyImmediate(existing);

            GameObject airbase = PrefabUtility.InstantiatePrefab(mainPrefab) as GameObject;
            airbase.name = "Airbase_Main";
            airbase.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            // Compute airbase bounds and flatten terrain to y = 0
            Bounds totalBounds = new Bounds(Vector3.zero, Vector3.zero);
            bool hasBounds = false;
            var renderers = airbase.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!hasBounds) { totalBounds = renderers[i].bounds; hasBounds = true; }
                else totalBounds.Encapsulate(renderers[i].bounds);
            }

            Terrain terrain = Terrain.activeTerrain;
            if (terrain != null && hasBounds)
            {
                FlattenTerrainToZero(terrain, totalBounds, 70f);
            }

            // Place PlayerJet at Spawn_Player facing East (+X = yaw 90 deg)
            Transform spawnPlayer = FindChildRecursive(airbase.transform, "Spawn_Player");
            var playerFc = UnityEngine.Object.FindAnyObjectByType<JetCombat.Flight.FlightController>();
            if (spawnPlayer != null && playerFc != null)
            {
                Vector3 pos = spawnPlayer.position;
                pos.y = 1.15f;
                playerFc.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, 90f, 0f));
                EditorUtility.SetDirty(playerFc.transform);
                Debug.Log($"[AirbaseImporter] Placed PlayerJet at Spawn_Player {pos} facing East (+X).");
            }
            else
            {
                Debug.LogWarning($"[AirbaseImporter] Spawn_Player={spawnPlayer != null}, PlayerJet={playerFc != null}");
            }

            // Place ServiceZone at Zone_Service
            Transform zoneService = FindChildRecursive(airbase.transform, "Zone_Service");
            var sz = UnityEngine.Object.FindAnyObjectByType<JetCombat.Missions.ServiceZone>();
            if (zoneService != null && sz != null)
            {
                sz.transform.position = zoneService.position;
                EditorUtility.SetDirty(sz.transform);
                Debug.Log($"[AirbaseImporter] Moved ServiceZone to Zone_Service {zoneService.position}");
            }

            Transform landingThreshold = FindChildRecursive(airbase.transform, "Landing_Threshold");
            if (landingThreshold != null)
            {
                Debug.Log($"[AirbaseImporter] Landing_Threshold located at {landingThreshold.position}");
            }

            EditorSceneManager.SaveScene(scene);
        }

        private static void FlattenTerrainToZero(Terrain terrain, Bounds bounds, float margin)
        {
            TerrainData td = terrain.terrainData;
            int res = td.heightmapResolution;
            float[,] heights = td.GetHeights(0, 0, res, res);

            Vector3 tPos = terrain.transform.position;
            Vector3 tSize = td.size;
            float targetNorm = Mathf.Clamp01((0f - tPos.y) / tSize.y);

            float minX = bounds.min.x - 10f;
            float maxX = bounds.max.x + 10f;
            float minZ = bounds.min.z - 10f;
            float maxZ = bounds.max.z + 10f;

            for (int z = 0; z < res; z++)
            {
                float worldZ = tPos.z + (z / (float)(res - 1)) * tSize.z;
                float dz = Mathf.Max(0f, Mathf.Max(minZ - worldZ, worldZ - maxZ));
                if (dz > margin) continue;

                for (int x = 0; x < res; x++)
                {
                    float worldX = tPos.x + (x / (float)(res - 1)) * tSize.x;
                    float dx = Mathf.Max(0f, Mathf.Max(minX - worldX, worldX - maxX));
                    if (dx > margin) continue;

                    float dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (dist <= 0.001f)
                    {
                        heights[z, x] = targetNorm;
                    }
                    else if (dist < margin)
                    {
                        float t = dist / margin;
                        float smooth = t * t * (3f - 2f * t);
                        heights[z, x] = Mathf.Lerp(targetNorm, heights[z, x], smooth);
                    }
                }
            }

            td.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(td);
            Debug.Log($"[AirbaseImporter] Flattened terrain under Airbase_Main bounds {bounds} to y=0 (margin={margin}m).");
        }

        private static void DisableIfExists(string name)
        {
            var go = GameObject.Find(name);
            if (go != null)
            {
                go.SetActive(false);
                EditorUtility.SetDirty(go);
            }
        }

        private static Transform FindChildRecursive(Transform root, string exactName)
        {
            if (string.Equals(root.name, exactName, StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindChildRecursive(root.GetChild(i), exactName);
                if (found != null) return found;
            }
            return null;
        }

        private static bool ShouldAddCollider(string lowerName)
        {
            if (ContainsAny(lowerName, SkipColliderKeywords)) return false;
            return ContainsAny(lowerName, ColliderKeywords);
        }

        private static bool ContainsAny(string text, string[] keywords)
        {
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.Contains(keywords[i])) return true;
            }
            return false;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            string folder = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, folder);
        }

        private static string GetString(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out object v) && v is string s ? s : null;

        private static float GetFloat(Dictionary<string, object> d, string key, float fallback) =>
            d.TryGetValue(key, out object v) && v != null ? Convert.ToSingle(v, CultureInfo.InvariantCulture) : fallback;

        private static Color GetColor(Dictionary<string, object> d, string key, Color fallback)
        {
            if (!d.TryGetValue(key, out object v) || !(v is List<object> list) || list.Count < 3) return fallback;
            float r = Convert.ToSingle(list[0], CultureInfo.InvariantCulture);
            float g = Convert.ToSingle(list[1], CultureInfo.InvariantCulture);
            float b = Convert.ToSingle(list[2], CultureInfo.InvariantCulture);
            float a = list.Count >= 4 ? Convert.ToSingle(list[3], CultureInfo.InvariantCulture) : 1f;
            return new Color(r, g, b, a);
        }

        private static Color? GetOptionalColor(Dictionary<string, object> d, string key)
        {
            if (!d.TryGetValue(key, out object v) || v == null) return null;
            return GetColor(d, key, Color.black);
        }

        private static Vector2 GetVec2(Dictionary<string, object> d, string key, Vector2 fallback)
        {
            if (!d.TryGetValue(key, out object v) || !(v is List<object> list) || list.Count < 2) return fallback;
            return new Vector2(Convert.ToSingle(list[0], CultureInfo.InvariantCulture), Convert.ToSingle(list[1], CultureInfo.InvariantCulture));
        }

        // Minimal self-contained JSON parser (zero external package dependencies)
        private sealed class MiniJson
        {
            private readonly StringReader reader;
            private MiniJson(string json) { reader = new StringReader(json); }
            public static object Deserialize(string json) => new MiniJson(json).ParseValue();

            private object ParseValue()
            {
                SkipWhitespace();
                int c = reader.Peek();
                if (c == -1) return null;
                char ch = (char)c;
                if (ch == '{') return ParseObject();
                if (ch == '[') return ParseArray();
                if (ch == '"') return ParseString();
                if (ch == 't' || ch == 'f' || ch == 'n') return ParseLiteral();
                return ParseNumber();
            }

            private Dictionary<string, object> ParseObject()
            {
                var dict = new Dictionary<string, object>();
                reader.Read();
                while (true)
                {
                    SkipWhitespace();
                    if (reader.Peek() == '}') { reader.Read(); return dict; }
                    if (reader.Peek() == ',') { reader.Read(); continue; }
                    string key = ParseString();
                    SkipWhitespace();
                    reader.Read(); // ':'
                    dict[key] = ParseValue();
                }
            }

            private List<object> ParseArray()
            {
                var list = new List<object>();
                reader.Read();
                while (true)
                {
                    SkipWhitespace();
                    if (reader.Peek() == ']') { reader.Read(); return list; }
                    if (reader.Peek() == ',') { reader.Read(); continue; }
                    list.Add(ParseValue());
                }
            }

            private string ParseString()
            {
                var sb = new StringBuilder();
                reader.Read(); // '"'
                while (reader.Peek() != -1)
                {
                    char c = (char)reader.Read();
                    if (c == '"') break;
                    if (c == '\\')
                    {
                        char esc = (char)reader.Read();
                        sb.Append(esc == 'n' ? '\n' : esc == 'r' ? '\r' : esc == 't' ? '\t' : esc);
                    }
                    else sb.Append(c);
                }
                return sb.ToString();
            }

            private object ParseLiteral()
            {
                var sb = new StringBuilder();
                while (reader.Peek() != -1 && char.IsLetter((char)reader.Peek())) sb.Append((char)reader.Read());
                string s = sb.ToString();
                if (s == "true") return true;
                if (s == "false") return false;
                return null;
            }

            private double ParseNumber()
            {
                var sb = new StringBuilder();
                while (reader.Peek() != -1)
                {
                    char c = (char)reader.Peek();
                    if (char.IsDigit(c) || c == '.' || c == '-' || c == '+' || c == 'e' || c == 'E') sb.Append((char)reader.Read());
                    else break;
                }
                return double.TryParse(sb.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0.0;
            }

            private void SkipWhitespace()
            {
                while (reader.Peek() != -1 && char.IsWhiteSpace((char)reader.Peek())) reader.Read();
            }
        }
    }
}
