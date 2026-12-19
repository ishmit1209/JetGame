using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JetCombat.Editor
{
    public static class MapTextureBuilder
    {
        const string TexFolder = "Assets/_Game/Textures/World";
        const string LayerFolder = "Assets/_Game/Terrain/Layers/Biomes";

        public struct LayerDef { public string tex; public float tile; public float smooth; public LayerDef(string t, float ti, float s) { tex = t; tile = ti; smooth = s; } }

        public static readonly Dictionary<string, LayerDef[]> Biomes = new Dictionary<string, LayerDef[]>
        {
            { "Alpine", new[]{ new LayerDef("Grass001",30,0.1f), new LayerDef("Ground037",20,0.08f), new LayerDef("Ground054",26,0.05f), new LayerDef("Gravel023",18,0.1f),
                               new LayerDef("Rock030",55,0.15f), new LayerDef("Rock064",45,0.12f), new LayerDef("Snow015",34,0.4f), new LayerDef("Gravel043",16,0.25f) } },
            { "Desert", new[]{ new LayerDef("Ground080",30,0.05f), new LayerDef("Ground093C",26,0.05f), new LayerDef("Ground054",28,0.05f), new LayerDef("Gravel023",18,0.08f),
                               new LayerDef("Rock061",50,0.12f), new LayerDef("Rock058",50,0.12f), new LayerDef("Ground111",30,0.08f), new LayerDef("Gravel043",16,0.1f) } },
            { "Arctic", new[]{ new LayerDef("Grass004",28,0.08f), new LayerDef("Ground037",22,0.08f), new LayerDef("Ground068",26,0.05f), new LayerDef("Gravel023",18,0.1f),
                               new LayerDef("Rock030",55,0.15f), new LayerDef("Rock022",50,0.12f), new LayerDef("Snow015",30,0.45f), new LayerDef("Snow006",26,0.5f) } },
            { "Volcanic", new[]{ new LayerDef("Ground068",26,0.05f), new LayerDef("Rock051",30,0.1f), new LayerDef("Ground054",26,0.05f), new LayerDef("Gravel043",18,0.12f),
                                 new LayerDef("Rock063",50,0.15f), new LayerDef("Rock051",45,0.12f), new LayerDef("Ground111",26,0.08f), new LayerDef("Gravel023",16,0.2f) } },
            { "Islands", new[]{ new LayerDef("Grass001",28,0.1f), new LayerDef("ScatteredLeaves009",20,0.08f), new LayerDef("Ground054",26,0.05f), new LayerDef("Ground080",24,0.05f),
                                new LayerDef("Rock064",50,0.14f), new LayerDef("Rock030",50,0.14f), new LayerDef("Ground093C",26,0.05f), new LayerDef("Gravel043",16,0.3f) } },
        };

        static void EnsureTexImport(string path, bool normal)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return;
            bool dirty = false;
            var want = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != want) { imp.textureType = want; dirty = true; }
            if (imp.wrapMode != TextureWrapMode.Repeat) { imp.wrapMode = TextureWrapMode.Repeat; dirty = true; }
            if (imp.anisoLevel < 8) { imp.anisoLevel = 8; dirty = true; }
            if (dirty) imp.SaveAndReimport();
        }

        public static TerrainLayer[] BuildLayers(string biome)
        {
            if (!Directory.Exists(LayerFolder)) Directory.CreateDirectory(LayerFolder);
            var defs = Biomes[biome];
            var res = new TerrainLayer[defs.Length];
            for (int i = 0; i < defs.Length; i++)
            {
                string c = TexFolder + "/" + defs[i].tex + "_Color.jpg", n = TexFolder + "/" + defs[i].tex + "_Normal.jpg";
                AssetDatabase.ImportAsset(c); AssetDatabase.ImportAsset(n);
                EnsureTexImport(c, false); EnsureTexImport(n, true);
                string lp = LayerFolder + "/" + biome + "_" + i + "_" + defs[i].tex + ".terrainlayer";
                var l = AssetDatabase.LoadAssetAtPath<TerrainLayer>(lp);
                if (l == null) { l = new TerrainLayer(); AssetDatabase.CreateAsset(l, lp); }
                l.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(c);
                l.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(n);
                l.tileSize = new Vector2(defs[i].tile, defs[i].tile);
                l.normalScale = 1.0f; l.smoothness = defs[i].smooth; l.metallic = 0;
                EditorUtility.SetDirty(l);
                res[i] = l;
            }
            AssetDatabase.SaveAssets();
            return res;
        }

        static float Fbm(float x, float z, int oct)
        {
            float a = 0.5f, f = 1f, s = 0, n = 0;
            for (int i = 0; i < oct; i++) { s += a * Mathf.PerlinNoise(x * f + 17.3f * i, z * f + 91.7f * i); n += a; a *= 0.5f; f *= 2.03f; }
            return s / n;
        }
        static float SS(float a, float b, float v) { if (a == b) return v < a ? 0 : 1; float t = Mathf.Clamp01((v - a) / (b - a)); return t * t * (3 - 2 * t); }

        public static List<Vector4> Clear = new List<Vector4>();
        public static List<Vector4> Flat = new List<Vector4>();
        static bool InClear(float x, float z) { foreach (var c in Clear) if (Mathf.Abs(x - c.x) < c.z && Mathf.Abs(z - c.y) < c.w) return true; return false; }

        public static void Paint(Terrain terrain, string biome, bool trees, int aRes = 1025, int maxTrees = 40000, int seed = 1)
        {
            var td = terrain.terrainData;
            td.terrainLayers = BuildLayers(biome);
            td.alphamapResolution = aRes;
            int hr = td.heightmapResolution;
            float[,] H = td.GetHeights(0, 0, hr, hr);
            Vector3 size = td.size; Vector3 pos = terrain.transform.position;
            float cell = size.x / (hr - 1);
            int L = td.alphamapLayers;
            float[,,] A = new float[aRes, aRes, L];
            float inv = 1f / (aRes - 1);
            float[] w = new float[8];
            for (int y = 0; y < aRes; y++)
            {
                int hy = Mathf.Min(hr - 1, Mathf.RoundToInt(y * inv * (hr - 1)));
                for (int x = 0; x < aRes; x++)
                {
                    int hx = Mathf.Min(hr - 1, Mathf.RoundToInt(x * inv * (hr - 1)));
                    float h = H[hy, hx] * size.y + pos.y;
                    int s = 3;
                    int x0 = Mathf.Max(0, hx - s), x1 = Mathf.Min(hr - 1, hx + s), y0 = Mathf.Max(0, hy - s), y1 = Mathf.Min(hr - 1, hy + s);
                    float dx = (H[hy, x1] - H[hy, x0]) * size.y / ((x1 - x0) * cell);
                    float dz = (H[y1, hx] - H[y0, hx]) * size.y / ((y1 - y0) * cell);
                    float slope = Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
                    float avg = (H[hy, x0] + H[hy, x1] + H[y0, hx] + H[y1, hx]) * 0.25f * size.y + pos.y;
                    float curv = avg - h;
                    float wx = pos.x + x * inv * size.x, wz = pos.z + y * inv * size.z;
                    float n1 = Fbm(wx * 0.0006f, wz * 0.0006f, 3), n2 = Fbm(wx * 0.004f, wz * 0.004f, 3), n3 = Fbm(wx * 0.03f, wz * 0.03f, 2);
                    Weights(biome, h, slope, curv, n1, n2, n3, wx, wz, w);
                    for (int fi = 0; fi < Flat.Count; fi++) { var fz = Flat[fi]; float ex = Mathf.Max(0f, Mathf.Abs(wx - fz.x) - fz.z), ez = Mathf.Max(0f, Mathf.Abs(wz - fz.y) - fz.w); if (ex > 80f || ez > 80f) continue; float ff = 1f - SS(0f, 70f, Mathf.Sqrt(ex * ex + ez * ez)); if (ff <= 0f) continue; for (int wi = 0; wi < 8; wi++) w[wi] *= (1f - ff); w[0] += ff * 0.55f; w[2] += ff * 0.45f; }
                    float sum = 0; for (int i = 0; i < 8; i++) sum += w[i];
                    if (sum < 1e-4f) { w[0] = 1; sum = 1; }
                    for (int i = 0; i < L && i < 8; i++) A[y, x, i] = w[i] / sum;
                }
            }
            td.SetAlphamaps(0, 0, A);
            if (trees) Scatter(terrain, biome, H, hr, maxTrees, seed);
            EditorUtility.SetDirty(td);
        }

        public static float ForestMask(string biome, float h, float slope, float n1, float n2)
        {
            if (biome == "Alpine") return SS(0.40f, 0.55f, n1 * 0.7f + n2 * 0.3f) * SS(1250f, 900f, h) * SS(-60f, 40f, h) * SS(34f, 20f, slope);
            if (biome == "Arctic") return SS(0.52f, 0.62f, n1) * SS(450f, 250f, h) * SS(5f, 40f, h) * SS(28f, 16f, slope);
            if (biome == "Islands") return SS(0.38f, 0.5f, n1 * 0.6f + n2 * 0.4f) * SS(3f, 20f, h) * SS(500f, 250f, h) * SS(32f, 18f, slope);
            if (biome == "Desert") return SS(0.62f, 0.7f, n1) * SS(250f, 100f, h) * SS(15f, 8f, slope) * 0.25f;
            return 0f;
        }

        static void Weights(string b, float h, float slope, float curv, float n1, float n2, float n3, float wx, float wz, float[] w)
        {
            for (int i = 0; i < 8; i++) w[i] = 0;
            float rockMix = SS(0.4f, 0.6f, n2);
            if (b == "Alpine")
            {
                float forest = ForestMask(b, h, slope, n1, n2);
                float cliff = SS(30f, 44f, slope + (n3 - 0.5f) * 8f);
                float snowLine = 1000f + (n1 - 0.5f) * 450f + (n2 - 0.5f) * 200f;
                float snow = SS(snowLine - 60f, snowLine + 160f, h + curv * 12f) * SS(76f, 54f, slope + (n3 - 0.5f) * 10f);
                float grass = SS(1100f, 600f, h) * SS(26f, 12f, slope) * (1f - forest * 0.85f);
                float dirt = SS(12f, 24f, slope) * SS(1300f, 300f, h) * SS(0.45f, 0.7f, n2) * (1f - cliff);
                float scree = SS(600f, 1300f, h) * SS(18f, 34f, slope) * (1f - cliff) + Mathf.Clamp01(curv * 0.12f) * 0.35f;
                float river = SS(-60f, -100f, h) * SS(14f, 3f, slope);
                w[0] = grass * (0.55f + 0.45f * n2);
                w[1] = forest * 1.3f + 0.04f;
                w[2] = dirt * 0.8f;
                w[3] = scree * 0.9f;
                w[4] = cliff * 1.6f * (1f - rockMix * 0.55f);
                w[5] = cliff * 1.2f * rockMix + SS(0.55f, 0.75f, n3) * 0.15f * SS(25f, 40f, slope);
                w[6] = snow * 2.0f * (1f - cliff * 0.4f);
                w[7] = 0f;
            }
            else if (b == "Desert")
            {
                float cliff = SS(24f, 40f, slope + (n3 - 0.5f) * 8f);
                float band = Mathf.Sin(h * 0.045f + n1 * 6f) * 0.5f + 0.5f;
                w[0] = SS(26f, 10f, slope) * (0.5f + 0.5f * n1) * (1f - n2 * 0.6f);
                w[1] = SS(26f, 10f, slope) * SS(0.45f, 0.75f, n2) * 0.9f;
                w[2] = SS(10f, 22f, slope) * (1f - cliff) * 0.6f;
                w[3] = SS(8f, 20f, slope) * Mathf.Clamp01(curv * 0.15f + 0.2f) * (1f - cliff) * 0.7f;
                w[4] = cliff * 1.6f * (0.35f + 0.65f * band);
                w[5] = cliff * 1.3f * (1f - band) + 0.05f;
                w[6] = SS(0.62f, 0.8f, n2) * SS(20f, 6f, slope) * 0.4f;
                w[7] = Mathf.Clamp01(curv * 0.2f) * SS(10f, 3f, slope) * 0.5f;
            }
            else if (b == "Arctic")
            {
                float cliff = SS(32f, 46f, slope + (n3 - 0.5f) * 8f);
                float snowLine = 120f + (n1 - 0.5f) * 380f;
                float snow = SS(snowLine - 40f, snowLine + 120f, h + curv * 10f) * SS(60f, 38f, slope);
                w[0] = SS(300f, 20f, h) * SS(22f, 8f, slope) * (0.4f + 0.6f * n2) * (1f - snow);
                w[1] = SS(0.45f, 0.7f, n2) * SS(22f, 8f, slope) * SS(200f, 10f, h) * 0.7f;
                w[2] = SS(10f, 22f, slope) * (1f - cliff) * 0.5f;
                w[3] = SS(14f, 32f, slope) * (1f - cliff) * 0.7f;
                w[4] = cliff * 1.5f * (1f - rockMix * 0.5f);
                w[5] = cliff * 1.1f * rockMix;
                w[6] = snow * 1.8f;
                w[7] = SS(0.5f, 0.8f, n3) * snow * 0.5f + SS(3f, -5f, h) * 0.6f;
            }
            else if (b == "Volcanic")
            {
                float cliff = SS(28f, 42f, slope + (n3 - 0.5f) * 8f);
                w[0] = SS(26f, 8f, slope) * (0.5f + 0.5f * n1);
                w[1] = SS(0.4f, 0.65f, n2) * SS(30f, 12f, slope) * 0.8f;
                w[2] = SS(10f, 22f, slope) * (1f - cliff) * 0.4f;
                w[3] = SS(14f, 30f, slope) * (1f - cliff) * 0.9f;
                w[4] = cliff * 1.6f * (1f - rockMix * 0.5f);
                w[5] = cliff * 1.2f * rockMix;
                w[6] = SS(1300f, 1900f, h) * SS(35f, 15f, slope) * 0.8f;
                w[7] = Mathf.Clamp01(curv * 0.15f) * 0.5f;
            }
            else
            {
                float forest = ForestMask(b, h, slope, n1, n2);
                float cliff = SS(30f, 44f, slope + (n3 - 0.5f) * 8f);
                float beach = SS(14f, 3f, h) * SS(20f, 6f, slope);
                w[0] = SS(400f, 120f, h) * SS(24f, 10f, slope) * (1f - forest * 0.8f) * (1f - beach);
                w[1] = forest * 1.3f * (1f - beach);
                w[2] = SS(10f, 22f, slope) * (1f - cliff) * 0.6f * (1f - beach);
                w[3] = beach * 1.6f;
                w[4] = cliff * 1.5f * (1f - rockMix * 0.5f);
                w[5] = cliff * 1.2f * rockMix;
                w[6] = SS(0.6f, 0.8f, n3) * beach * 0.3f;
                w[7] = SS(0f, -12f, h) * 1.5f;
            }
        }

        static void Scatter(Terrain terrain, string biome, float[,] H, int hr, int maxTrees, int seed)
        {
            var td = terrain.terrainData; Vector3 size = td.size; Vector3 pos = terrain.transform.position;
            int np = td.treePrototypes.Length; if (np == 0) return;
            var rnd = new System.Random(seed);
            float spacing = 26f;
            int cells = Mathf.FloorToInt(size.x / spacing);
            float cell = size.x / (hr - 1);
            var cand = new List<TreeInstance>();
            for (int cz = 0; cz < cells; cz++)
                for (int cx = 0; cx < cells; cx++)
                {
                    float px = (cx + (float)rnd.NextDouble()) * spacing, pz = (cz + (float)rnd.NextDouble()) * spacing;
                    float nx = px / size.x, nz = pz / size.z;
                    int hx = Mathf.Clamp(Mathf.RoundToInt(nx * (hr - 1)), 1, hr - 2), hy = Mathf.Clamp(Mathf.RoundToInt(nz * (hr - 1)), 1, hr - 2);
                    float h = H[hy, hx] * size.y + pos.y;
                    float dx = (H[hy, hx + 1] - H[hy, hx - 1]) * size.y / (2 * cell), dz = (H[hy + 1, hx] - H[hy - 1, hx]) * size.y / (2 * cell);
                    float slope = Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
                    float wx = pos.x + px, wz = pos.z + pz;
                    if (InClear(wx, wz)) continue;
                    float n1 = Fbm(wx * 0.0006f, wz * 0.0006f, 3), n2 = Fbm(wx * 0.004f, wz * 0.004f, 3);
                    float f = ForestMask(biome, h, slope, n1, n2);
                    float r = (float)rnd.NextDouble();
                    int proto = -1;
                    if (f > 0.12f && r < f * 0.9f)
                    {
                        float hi = Mathf.Clamp01((h - 500f) / 700f);
                        proto = (np > 1 && (float)rnd.NextDouble() > 0.35f + hi * 0.6f) ? 1 : 0;
                        if ((float)rnd.NextDouble() < 0.08f && np > 2) proto = 2;
                    }
                    else if (np > 3 && slope > 22 && slope < 48 && r < 0.05f && h > 300f) proto = 3;
                    if (proto < 0) continue;
                    float sc = 0.75f + (float)rnd.NextDouble() * 0.6f;
                    cand.Add(new TreeInstance
                    {
                        position = new Vector3(nx, H[hy, hx], nz),
                        prototypeIndex = proto,
                        widthScale = sc * (0.9f + (float)rnd.NextDouble() * 0.2f),
                        heightScale = sc,
                        rotation = (float)rnd.NextDouble() * 6.2832f,
                        color = Color.white,
                        lightmapColor = Color.white
                    });
                }
            if (cand.Count > maxTrees)
            {
                for (int i = cand.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); var t = cand[i]; cand[i] = cand[j]; cand[j] = t; }
                cand.RemoveRange(maxTrees, cand.Count - maxTrees);
            }
            td.SetTreeInstances(cand.ToArray(), false);
            terrain.Flush();
        }

        static void Run(string biome)
        {
            var t = Terrain.activeTerrain; if (t == null) { Debug.LogError("No active terrain"); return; }
            Clear.Clear();
            Clear.Add(new Vector4(-925, 0, 380, 460));
            Clear.Add(new Vector4(0, 5700, 480, 420));
            Paint(t, biome, true);
            var sc = SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(sc); EditorSceneManager.SaveScene(sc); AssetDatabase.SaveAssets();
            Debug.Log("[MapTextureBuilder] Painted " + biome);
        }
        [MenuItem("Jet Combat/Maps/Repaint Terrain - Alpine")] static void MA() { Run("Alpine"); }
        [MenuItem("Jet Combat/Maps/Repaint Terrain - Desert")] static void MD() { Run("Desert"); }
        [MenuItem("Jet Combat/Maps/Repaint Terrain - Arctic")] static void MR() { Run("Arctic"); }
        [MenuItem("Jet Combat/Maps/Repaint Terrain - Volcanic")] static void MV() { Run("Volcanic"); }
        [MenuItem("Jet Combat/Maps/Repaint Terrain - Islands")] static void MI() { Run("Islands"); }
    }
}
