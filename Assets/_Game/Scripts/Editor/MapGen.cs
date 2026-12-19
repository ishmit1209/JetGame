using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace JetCombat.Editor
{
    [Serializable] public class MGPath { public List<Vector2> pts = new List<Vector2>(); public float floorStart, floorEnd; }
    [Serializable] public class MGPad { public Vector2 c; public float rx, rz, blend, h; public string kind; public int id; }
    [Serializable]
    public class MGLayout
    {
        public string name, biome; public float size, maxH, baseY, seaLevel;
        public List<MGPath> spines = new List<MGPath>();
        public List<MGPath> canyons = new List<MGPath>();
        public List<MGPath> roads = new List<MGPath>();
        public MGPad shelf; public List<MGPad> bigPads = new List<MGPad>(); public List<MGPad> smallPads = new List<MGPad>();
        public List<Vector3> arches = new List<Vector3>(); // x,z,yawDeg
        public List<Vector3> bridges = new List<Vector3>(); // x,z,yawDeg
    }

    public class MGSpec
    {
        public string name, biome, style; public int seed;
        public float size = 20000f, maxH = 3000f, baseY = -300f, peak = 2400f, seaLevel = -9999f;
        public float valleyR = 650f, valleyFlat = 260f;
        public int smallPads = 26, bigPads = 3, arches = 8;
        public float shelfH = 1000f;
        public List<Vector2[]> spineCtrl = new List<Vector2[]>();
        public List<Vector2[]> canyonCtrl = new List<Vector2[]>();
        public float floorA = 380f, floorB = 30f;
        public float meander = 300f;
        public float terrace = 0f;
    }

    public static class MapGen
    {
        const int Res = 4097;
        // ---------- thread-safe noise ----------
        static int Hash(int x, int y, int s) { unchecked { int h = x * 374761393 + y * 668265263 + s * 1274126177; h = (h ^ (h >> 13)) * 1274126177; return h ^ (h >> 16); } }
        static float G(int ix, int iy, float dx, float dy, int s) { uint h = (uint)Hash(ix, iy, s); float a = (h & 0xFFFF) * (6.2831853f / 65536f); return (float)Math.Cos(a) * dx + (float)Math.Sin(a) * dy; }
        public static float Perlin(float x, float y, int s)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); float fx = x - x0, fy = y - y0;
            float u = fx * fx * fx * (fx * (fx * 6 - 15) + 10), v = fy * fy * fy * (fy * (fy * 6 - 15) + 10);
            float a = G(x0, y0, fx, fy, s), b = G(x0 + 1, y0, fx - 1, fy, s), c = G(x0, y0 + 1, fx, fy - 1, s), d = G(x0 + 1, y0 + 1, fx - 1, fy - 1, s);
            float l1 = a + (b - a) * u, l2 = c + (d - c) * u; return (l1 + (l2 - l1) * v) * 1.41f;
        }
        public static float Fbm(float x, float y, int oct, int s)
        {
            float a = 0.5f, f = 1f, sum = 0, n = 0;
            for (int i = 0; i < oct; i++) { sum += a * Perlin(x * f, y * f, s + i * 31); n += a; a *= 0.5f; f *= 2.02f; }
            return sum / n;
        }
        static float SS(float a, float b, float v) { if (a == b) return v < a ? 0 : 1; float t = Math.Max(0, Math.Min(1, (v - a) / (b - a))); return t * t * (3 - 2 * t); }
        static float Clamp01(float v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        static float Ridged(float x, float z, int oct, int s, float f0)
        {
            float sum = 0, amp = 0.5f, norm = 0, w = 1f, f = f0;
            for (int i = 0; i < oct; i++)
            {
                float sig = 1f - Math.Abs(Perlin(x * f, z * f, s + i * 17)) * 1.5f; sig = Math.Max(0f, sig); sig *= sig;
                sum += sig * amp * w; norm += amp; w = Clamp01(sig * 2f); amp *= 0.5f; f *= 2.05f;
            }
            return sum / norm;
        }

        // ---------- raw terrain by style ----------
        static float Raw(float x, float z, MGSpec sp)
        {
            int s = sp.seed;
            float wx = x + 900f * Fbm(x * 0.00018f, z * 0.00018f, 3, s + 5), wz = z + 900f * Fbm(x * 0.00018f + 40f, z * 0.00018f + 40f, 3, s + 9);
            float macro = 0.5f + 0.9f * Fbm(x * 0.00011f, z * 0.00011f, 3, s + 21);
            float mask = SS(0.15f, 0.8f, macro);
            float detail = Fbm(x * 0.004f, z * 0.004f, 4, s + 40) * 16f;
            float h;
            switch (sp.style)
            {
                case "desert":
                {
                    float r = Ridged(wx, wz, 5, s, 1f / 5200f);
                    float m = (float)Math.Pow(r, 1.1f) * (0.2f + 0.8f * mask);
                    h = 60f + sp.peak * m;
                    if (sp.terrace > 0f) { float t = h / sp.terrace; float fl = (float)Math.Floor(t); float fr = t - fl; h = (fl + SS(0.0f, 0.22f, fr)) * sp.terrace; }
                    return h + detail * 0.5f;
                }
                case "volcanic":
                {
                    float r = Ridged(wx, wz, 6, s, 1f / 4500f);
                    h = 40f + sp.peak * 0.55f * (float)Math.Pow(r, 1.2f) * (0.25f + 0.75f * mask);
                    // big cones
                    float[,] cones = { { -2500f, 2000f, 5200f }, { 5000f, -3500f, 3600f }, { -6500f, -5000f, 2800f } };
                    for (int i = 0; i < 3; i++)
                    {
                        float dx = x - cones[i, 0], dz = z - cones[i, 1]; float d = (float)Math.Sqrt(dx * dx + dz * dz);
                        float R = cones[i, 2]; float cone = Clamp01(1f - d / R); cone = cone * cone * (3f - 2f * cone);
                        float crater = SS(0f, R * 0.12f, d);
                        h += sp.peak * 0.75f * cone * (0.3f + 0.7f * crater) * (i == 0 ? 1f : 0.65f);
                    }
                    return h + detail;
                }
                case "islands":
                {
                    float isl = 0.5f + 0.9f * Fbm(x * 0.00022f, z * 0.00022f, 4, s + 3);
                    float land = SS(0.52f, 0.68f, isl);
                    float r = Ridged(wx, wz, 5, s, 1f / 2600f);
                    h = -120f + land * (140f + sp.peak * (float)Math.Pow(r, 1.15f)) * (0.35f + 0.65f * SS(0.6f, 0.9f, isl));
                    return h + detail * land;
                }
                case "arctic":
                {
                    float r = Ridged(wx, wz, 7, s, 1f / 4200f);
                    h = 30f + sp.peak * (float)Math.Pow(r, 1.3f) * (0.3f + 0.7f * mask);
                    return h + detail;
                }
                default: // alpine
                {
                    float r = Ridged(wx, wz, 7, s, 1f / 4000f);
                    h = 40f + sp.peak * (float)Math.Pow(r, 1.25f) * (0.25f + 0.75f * mask);
                    return h + detail;
                }
            }
        }

        // ---------- helpers ----------
        static float Sample(float[,] H, float cell, float half, float x, float z)
        {
            float fx = (x + half) / cell, fz = (z + half) / cell;
            int ix = Mathf.Clamp((int)fx, 0, Res - 2), iz = Mathf.Clamp((int)fz, 0, Res - 2);
            float tx = Mathf.Clamp01(fx - ix), tz = Mathf.Clamp01(fz - iz);
            float a = H[iz, ix], b = H[iz, ix + 1], c = H[iz + 1, ix], d = H[iz + 1, ix + 1];
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), tz);
        }

        static List<Vector2> MakePath(Vector2[] ctrl, float meander, int seed, float step)
        {
            var pts = new List<Vector2>();
            for (int i = 0; i < ctrl.Length - 1; i++)
            {
                Vector2 p0 = ctrl[Mathf.Max(0, i - 1)], p1 = ctrl[i], p2 = ctrl[i + 1], p3 = ctrl[Mathf.Min(ctrl.Length - 1, i + 2)];
                float len = (p2 - p1).magnitude; int n = Mathf.Max(2, Mathf.CeilToInt(len / step));
                for (int k = 0; k < n; k++)
                {
                    float t = k / (float)n, t2 = t * t, t3 = t2 * t;
                    Vector2 p = 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
                    pts.Add(p);
                }
            }
            pts.Add(ctrl[ctrl.Length - 1]);
            // meander perpendicular
            var res = new List<Vector2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[Mathf.Max(0, i - 1)], b = pts[Mathf.Min(pts.Count - 1, i + 1)];
                Vector2 dir = (b - a).normalized; Vector2 nrm = new Vector2(-dir.y, dir.x);
                float off = meander * Fbm(pts[i].x * 0.0006f, pts[i].y * 0.0006f, 3, seed + 77) * 2f;
                res.Add(pts[i] + nrm * off);
            }
            return res;
        }

        static void Stamp(float[,] W, float[,] T, float cell, float half, Vector2 p, float tgt, float flat, float R, bool steep)
        {
            int cx = (int)((p.x + half) / cell), cz = (int)((p.y + half) / cell); int r = (int)(R / cell) + 1;
            for (int z = Math.Max(0, cz - r); z <= Math.Min(Res - 1, cz + r); z++)
                for (int x = Math.Max(0, cx - r); x <= Math.Min(Res - 1, cx + r); x++)
                {
                    float dx = x * cell - half - p.x, dz = z * cell - half - p.y; float d = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (d >= R) continue;
                    float w = d <= flat ? 1f : 1f - SS(flat, R, d);
                    if (steep) w = (float)Math.Sqrt(w);
                    if (w > W[z, x]) { W[z, x] = w; T[z, x] = tgt; }
                }
        }

        static float[,] Blur(float[,] H, int passes)
        {
            var A = H; var B = new float[Res, Res];
            for (int p = 0; p < passes; p++)
            {
                var src = A; var dst = B;
                Parallel.For(0, Res, z =>
                {
                    for (int x = 0; x < Res; x++)
                    {
                        int x0 = Math.Max(0, x - 1), x1 = Math.Min(Res - 1, x + 1), z0 = Math.Max(0, z - 1), z1 = Math.Min(Res - 1, z + 1);
                        dst[z, x] = (src[z, x] * 4f + src[z, x0] + src[z, x1] + src[z0, x] + src[z1, x]) / 8f;
                    }
                });
                A = dst; B = src;
            }
            return A;
        }

        // ---------- main generation ----------
        public static MGLayout Generate(MGSpec sp, out float[,] Hout)
        {
            float size = sp.size, half = size * 0.5f, cell = size / (Res - 1);
            var L = new MGLayout { name = sp.name, biome = sp.biome, size = size, maxH = sp.maxH, baseY = sp.baseY, seaLevel = sp.seaLevel };
            var H = new float[Res, Res];
            Parallel.For(0, Res, z => { for (int x = 0; x < Res; x++) H[z, x] = Raw(x * cell - half, z * cell - half, sp); });

            // valleys
            var W = new float[Res, Res]; var T = new float[Res, Res];
            for (int si = 0; si < sp.spineCtrl.Count; si++)
            {
                var path = MakePath(sp.spineCtrl[si], sp.meander, sp.seed + si * 13, 30f);
                var mp = new MGPath { floorStart = sp.floorA, floorEnd = sp.floorB };
                for (int i = 0; i < path.Count; i++)
                {
                    float t = i / (float)(path.Count - 1);
                    float fl = Mathf.Lerp(sp.floorA, sp.floorB, t) + 18f * Fbm(path[i].x * 0.001f, path[i].y * 0.001f, 2, sp.seed + 3);
                    Stamp(W, T, cell, half, path[i], fl, sp.valleyFlat, sp.valleyR, false);
                    mp.pts.Add(path[i]);
                }
                L.spines.Add(mp);
            }
            Parallel.For(0, Res, z => { for (int x = 0; x < Res; x++) if (W[z, x] > 0f) H[z, x] += (T[z, x] - H[z, x]) * W[z, x]; });

            // canyons (carve only)
            Array.Clear(W, 0, W.Length);
            for (int ci = 0; ci < sp.canyonCtrl.Count; ci++)
            {
                var path = MakePath(sp.canyonCtrl[ci], 120f, sp.seed + 200 + ci, 25f);
                var mp = new MGPath();
                for (int i = 0; i < path.Count; i++)
                {
                    float hh = Sample(H, cell, half, path[i].x, path[i].y);
                    float tgt = Mathf.Max(sp.seaLevel > -9000f ? sp.seaLevel + 4f : 20f, hh * 0.45f - 40f);
                    Stamp(W, T, cell, half, path[i], tgt, 38f, 170f, true);
                    mp.pts.Add(path[i]);
                }
                L.canyons.Add(mp);
            }
            Parallel.For(0, Res, z => { for (int x = 0; x < Res; x++) if (W[z, x] > 0f && T[z, x] < H[z, x]) H[z, x] += (T[z, x] - H[z, x]) * W[z, x]; });

            // river channel along spines
            Array.Clear(W, 0, W.Length);
            foreach (var sp2 in L.spines)
                for (int i = 0; i < sp2.pts.Count; i += 2)
                {
                    float hh = Sample(H, cell, half, sp2.pts[i].x, sp2.pts[i].y);
                    Stamp(W, T, cell, half, sp2.pts[i], hh - 6f, 16f, 60f, false);
                }
            Parallel.For(0, Res, z => { for (int x = 0; x < Res; x++) if (W[z, x] > 0f) H[z, x] += (T[z, x] - H[z, x]) * W[z, x]; });

            H = Blur(H, 2);

            // ---- pick airbase shelf ----
            var rnd = new System.Random(sp.seed * 7 + 1);
            MGPad shelf = null; float bestScore = -1e9f;
            float rxS = 1520f, rzS = 520f;
            for (float cx = -half * 0.65f; cx <= half * 0.65f; cx += 800f)
                for (float cz = -half * 0.65f; cz <= half * 0.65f; cz += 800f)
                {
                    float m = 0; int n = 0; float mn = 1e9f, mx = -1e9f;
                    for (float dx = -rxS; dx <= rxS; dx += 380f) for (float dz = -rzS; dz <= rzS; dz += 260f) { float v = Sample(H, cell, half, cx + dx, cz + dz); m += v; n++; mn = Mathf.Min(mn, v); mx = Mathf.Max(mx, v); }
                    m /= n;
                    float lowRing = 1e9f, highRing = -1e9f;
                    for (int k = 0; k < 8; k++) { float a = k * Mathf.PI / 4f; float v = Sample(H, cell, half, cx + Mathf.Cos(a) * 2600f, cz + Mathf.Sin(a) * 1600f); lowRing = Mathf.Min(lowRing, v); highRing = Mathf.Max(highRing, v); }
                    float score = -Mathf.Abs(m - sp.shelfH) * 1.0f - (mx - mn) * 0.35f + Mathf.Min(0f, (m - lowRing) - 500f) * 1.5f * -1f * -1f + (highRing - m > 250f ? 150f : 0f) + Mathf.Min(m - lowRing, 700f) * 0.6f;
                    if (score > bestScore) { bestScore = score; shelf = new MGPad { c = new Vector2(cx, cz), rx = rxS, rz = rzS, blend = 300f, h = 0f, kind = "shelf", id = 0 }; }
                }
            L.shelf = shelf;

            // ---- pads ----
            var pads = new List<MGPad>(); pads.Add(shelf);
            Func<Vector2, bool> farFromAll = p => { foreach (var q in pads) if ((q.c - p).magnitude < Mathf.Max(q.rx, q.rz) + 700f) return false; return true; };
            var spinePts = new List<Vector2>(); foreach (var s in L.spines) foreach (var p in s.pts) spinePts.Add(p);
            Func<Vector2, float> distSpine = p => { float best = 1e9f; for (int i = 0; i < spinePts.Count; i += 3) { float d = (spinePts[i] - p).sqrMagnitude; if (d < best) best = d; } return Mathf.Sqrt(best); };
            int id = 1; int tries = 0;
            while (L.bigPads.Count < sp.bigPads && tries++ < 4000)
            {
                var p = new Vector2((float)(rnd.NextDouble() - 0.5) * size * 0.8f, (float)(rnd.NextDouble() - 0.5) * size * 0.8f);
                if (!farFromAll(p)) continue;
                float d = distSpine(p); if (d < 500f || d > 2200f) continue;
                var pad = new MGPad { c = p, rx = 260f, rz = 210f, blend = 160f, kind = "big", id = id++ };
                L.bigPads.Add(pad); pads.Add(pad);
            }
            tries = 0;
            while (L.smallPads.Count < sp.smallPads && tries++ < 12000)
            {
                var p = new Vector2((float)(rnd.NextDouble() - 0.5) * size * 0.9f, (float)(rnd.NextDouble() - 0.5) * size * 0.9f);
                bool ok = true; foreach (var q in pads) if ((q.c - p).magnitude < Mathf.Max(q.rx, q.rz) + 450f) { ok = false; break; }
                if (!ok) continue;
                float h0 = Sample(H, cell, half, p.x, p.y); if (h0 < (sp.seaLevel > -9000f ? sp.seaLevel + 12f : 40f) || h0 > sp.peak * 0.75f) continue;
                float d = distSpine(p); if (d > 4200f && sp.spineCtrl.Count > 0) continue;
                var pad = new MGPad { c = p, rx = 55f + (float)rnd.NextDouble() * 35f, rz = 45f + (float)rnd.NextDouble() * 30f, blend = 70f, kind = "small", id = id++ };
                L.smallPads.Add(pad); pads.Add(pad);
            }
            // apply pads: compute target height as mean of region
            foreach (var pad in pads)
            {
                float m = 0; int n = 0;
                for (float dx = -pad.rx; dx <= pad.rx; dx += pad.rx / 3f) for (float dz = -pad.rz; dz <= pad.rz; dz += pad.rz / 3f) { m += Sample(H, cell, half, pad.c.x + dx, pad.c.y + dz); n++; }
                pad.h = m / n;
                if (pad.kind == "small" && sp.seaLevel > -9000f) pad.h = Mathf.Max(pad.h, sp.seaLevel + 8f);
            }
            foreach (var pad in pads)
            {
                var pd = pad; int cx = (int)((pd.c.x + half) / cell), cz = (int)((pd.c.y + half) / cell); int r = (int)((Mathf.Max(pd.rx, pd.rz) + pd.blend) / cell) + 2;
                for (int z = Math.Max(0, cz - r); z <= Math.Min(Res - 1, cz + r); z++)
                    for (int x = Math.Max(0, cx - r); x <= Math.Min(Res - 1, cx + r); x++)
                    {
                        float dx = Math.Max(0f, Math.Abs(x * cell - half - pd.c.x) - pd.rx), dz = Math.Max(0f, Math.Abs(z * cell - half - pd.c.y) - pd.rz);
                        float d = (float)Math.Sqrt(dx * dx + dz * dz); if (d >= pd.blend) continue;
                        float w = 1f - SS(0f, pd.blend, d);
                        H[z, x] += (pd.h - H[z, x]) * w;
                    }
            }

                        // approach drop valley beyond the runway end (airbase sits on a bench, ground falls away)
            {
                Array.Clear(W, 0, W.Length); float sgn = L.shelf.c.x > 0 ? -1f : 1f; var s0 = L.shelf;
                for (float d = 0; d <= 5200f; d += 25f)
                {
                    float t = d / 5200f; Vector2 pp = new Vector2(s0.c.x + sgn * (s0.rx + 60f + d), s0.c.y + 140f * (float)Math.Sin(d * 0.0012f));
                    if (Math.Abs(pp.x) > half - 300f) break;
                    Stamp(W, T, cell, half, pp, s0.h - 760f * Mathf.Pow(t, 0.75f) - 30f, 120f + 220f * t, 560f + 520f * t, false);
                }
                Parallel.For(0, Res, z => { for (int x = 0; x < Res; x++) if (W[z, x] > 0f && T[z, x] < H[z, x]) H[z, x] += (T[z, x] - H[z, x]) * W[z, x]; });
            }

            // ---- roads: each pad -> nearest spine point, plus main road along spines ----
            Array.Clear(W, 0, W.Length);
            var roads = new List<List<Vector2>>();
            foreach (var s in L.spines)
            {
                var rp = new List<Vector2>();
                for (int i = 0; i < s.pts.Count; i += 3) { Vector2 a = s.pts[Mathf.Max(0, i - 1)], b = s.pts[Mathf.Min(s.pts.Count - 1, i + 1)]; Vector2 dir = (b - a).normalized; rp.Add(s.pts[i] + new Vector2(-dir.y, dir.x) * 150f); }
                roads.Add(rp);
            }
            foreach (var pad in pads)
            {
                if (pad.kind == "shelf") continue;
                float best = 1e9f; Vector2 bp = Vector2.zero;
                foreach (var q in roads) foreach (var p in q) { float d = (p - pad.c).sqrMagnitude; if (d < best) { best = d; bp = p; } }
                if (best > 1e8f || roads.Count == 0) continue;
                var rp = new List<Vector2>(); int n = Mathf.Max(2, Mathf.CeilToInt(Mathf.Sqrt(best) / 40f));
                for (int i = 0; i <= n; i++) { Vector2 p = Vector2.Lerp(pad.c, bp, i / (float)n); float nz = Fbm(p.x * 0.002f, p.y * 0.002f, 2, sp.seed + 5) * 90f; Vector2 dir = (bp - pad.c).normalized; rp.Add(p + new Vector2(-dir.y, dir.x) * nz * Mathf.Sin(Mathf.PI * i / n)); }
                roads.Add(rp);
            }
            foreach (var rp in roads)
            {
                var dense = new List<Vector2>();
                for (int i = 0; i < rp.Count - 1; i++) { int n = Mathf.Max(1, Mathf.CeilToInt((rp[i + 1] - rp[i]).magnitude / 12f)); for (int k = 0; k < n; k++) dense.Add(Vector2.Lerp(rp[i], rp[i + 1], k / (float)n)); }
                dense.Add(rp[rp.Count - 1]);
                var hs = new float[dense.Count]; for (int i = 0; i < dense.Count; i++) hs[i] = Sample(H, cell, half, dense[i].x, dense[i].y);
                var sm = new float[dense.Count]; for (int i = 0; i < dense.Count; i++) { float m = 0; int c = 0; for (int k = -12; k <= 12; k++) { int j = Mathf.Clamp(i + k, 0, dense.Count - 1); m += hs[j]; c++; } sm[i] = m / c; }
                for (int i = 0; i < dense.Count; i += 1) Stamp(W, T, cell, half, dense[i], sm[i], 8f, 36f, false);
                L.roads.Add(new MGPath { pts = dense });
            }
            Parallel.For(0, Res, z => { for (int x = 0; x < Res; x++) if (W[z, x] > 0f) H[z, x] += (T[z, x] - H[z, x]) * W[z, x]; });

            // arches/bridges placement (positions only)
            int ar = 0; tries = 0;
            while (ar < sp.arches && tries++ < 4000)
            {
                var p = new Vector2((float)(rnd.NextDouble() - 0.5) * size * 0.85f, (float)(rnd.NextDouble() - 0.5) * size * 0.85f);
                float h0 = Sample(H, cell, half, p.x, p.y);
                if (h0 < 30f || (sp.seaLevel > -9000f && h0 < sp.seaLevel + 10f)) continue;
                float hx = Sample(H, cell, half, p.x + 120f, p.y) - Sample(H, cell, half, p.x - 120f, p.y), hz = Sample(H, cell, half, p.x, p.y + 120f) - Sample(H, cell, half, p.x, p.y - 120f);
                if (Mathf.Sqrt(hx * hx + hz * hz) > 90f) continue;
                bool bad = false; foreach (var q in pads) if ((q.c - p).magnitude < Mathf.Max(q.rx, q.rz) + 300f) bad = true; foreach (var a in L.arches) if ((new Vector2(a.x, a.y) - p).magnitude < 1500f) bad = true;
                if (bad) continue;
                L.arches.Add(new Vector3(p.x, p.y, (float)rnd.NextDouble() * 360f)); ar++;
            }
            foreach (var s in L.spines)
                for (int k = 1; k <= 3; k++)
                {
                    int i = s.pts.Count * k / 4; Vector2 a = s.pts[Mathf.Max(0, i - 1)], b = s.pts[Mathf.Min(s.pts.Count - 1, i + 1)]; Vector2 dir = (b - a).normalized;
                    if (sp.seaLevel > -9000f && Sample(H, cell, half, s.pts[i].x, s.pts[i].y) < sp.seaLevel + 6f) continue;
                    L.bridges.Add(new Vector3(s.pts[i].x, s.pts[i].y, Mathf.Atan2(-dir.x, dir.y) * Mathf.Rad2Deg));
                }

            // clamp
            float lo = sp.baseY + 1f, hi = sp.baseY + sp.maxH - 5f;
            Parallel.For(0, Res, z => { for (int x = 0; x < Res; x++) { float v = H[z, x]; H[z, x] = v < lo ? lo : (v > hi ? hi : v); } });
            Hout = H; return L;
        }

        // ---------- write terrain asset + preview ----------
        public static TerrainData WriteTerrainData(MGLayout L, float[,] H, string folder)
        {
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            string path = folder + "/" + L.name + "_TerrainData.asset";
            var td = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
            if (td == null) { td = new TerrainData(); AssetDatabase.CreateAsset(td, path); }
            td.heightmapResolution = Res; td.size = new Vector3(L.size, L.maxH, L.size);
            var n = new float[Res, Res];
            float inv = 1f / L.maxH;
            for (int z = 0; z < Res; z++) for (int x = 0; x < Res; x++) n[z, x] = (H[z, x] - L.baseY) * inv;
            td.SetHeights(0, 0, n);
            EditorUtility.SetDirty(td);
            File.WriteAllText(folder + "/" + L.name + "_Layout.json", JsonUtility.ToJson(L, true));
            return td;
        }

        public static void WritePreview(MGLayout L, float[,] H, string pngPath)
        {
            int N = 768; var tex = new Texture2D(N, N, TextureFormat.RGB24, false);
            float cell = L.size / (Res - 1), half = L.size * 0.5f;
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
                {
                    int hx = x * (Res - 1) / (N - 1), hz = y * (Res - 1) / (N - 1);
                    float h = H[hz, hx]; int s = 8;
                    float dx = H[hz, Math.Min(Res - 1, hx + s)] - H[hz, Math.Max(0, hx - s)], dz = H[Math.Min(Res - 1, hz + s), hx] - H[Math.Max(0, hz - s), hx];
                    float shade = Mathf.Clamp01(0.55f + (-dx + dz) * 0.0035f);
                    float t = Mathf.Clamp01((h - L.baseY) / (L.maxH * 0.8f));
                    Color c = Color.Lerp(new Color(0.2f, 0.4f, 0.2f), new Color(0.95f, 0.95f, 0.95f), t);
                    if (L.seaLevel > -9000f && h < L.seaLevel) c = new Color(0.1f, 0.25f, 0.5f);
                    tex.SetPixel(x, y, c * shade);
                }
            foreach (var r in L.roads) foreach (var p in r.pts) { int px = (int)((p.x + half) / L.size * (N - 1)), py = (int)((p.y + half) / L.size * (N - 1)); if (px >= 0 && py >= 0 && px < N && py < N) tex.SetPixel(px, py, Color.yellow); }
            foreach (var p in L.smallPads) { int px = (int)((p.c.x + half) / L.size * (N - 1)), py = (int)((p.c.y + half) / L.size * (N - 1)); for (int a = -2; a <= 2; a++) for (int b = -2; b <= 2; b++) tex.SetPixel(Mathf.Clamp(px + a, 0, N - 1), Mathf.Clamp(py + b, 0, N - 1), Color.red); }
            foreach (var p in L.bigPads) { int px = (int)((p.c.x + half) / L.size * (N - 1)), py = (int)((p.c.y + half) / L.size * (N - 1)); for (int a = -5; a <= 5; a++) for (int b = -5; b <= 5; b++) tex.SetPixel(Mathf.Clamp(px + a, 0, N - 1), Mathf.Clamp(py + b, 0, N - 1), Color.magenta); }
            { var p = L.shelf; int px = (int)((p.c.x + half) / L.size * (N - 1)), py = (int)((p.c.y + half) / L.size * (N - 1)); for (int a = -9; a <= 9; a++) for (int b = -4; b <= 4; b++) tex.SetPixel(Mathf.Clamp(px + a, 0, N - 1), Mathf.Clamp(py + b, 0, N - 1), Color.cyan); }
            tex.Apply(); File.WriteAllBytes(pngPath, tex.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(tex);
        }

        // ---------- map specs ----------
        public static MGSpec GetSpec(string key)
        {
            var s = new MGSpec();
            switch (key)
            {
                case "Alpine":
                    s.name = "Map_AlpineValley"; s.biome = "Alpine"; s.style = "alpine"; s.seed = 11; s.peak = 2500f; s.shelfH = 1000f;
                    s.spineCtrl.Add(new[] { new Vector2(-9300, -7000), new Vector2(-5500, -3500), new Vector2(-1500, -2000), new Vector2(2500, 500), new Vector2(5500, 3500), new Vector2(9300, 6000) });
                    s.spineCtrl.Add(new[] { new Vector2(-8800, 6500), new Vector2(-4500, 3500), new Vector2(-1000, 1000), new Vector2(2500, 500) });
                    s.canyonCtrl.Add(new[] { new Vector2(-6000, 8500), new Vector2(-3000, 5500), new Vector2(1500, 4800), new Vector2(5500, 7500) });
                    s.canyonCtrl.Add(new[] { new Vector2(3000, -8800), new Vector2(4500, -5500), new Vector2(7500, -3000) });
                    break;
                case "Arctic":
                    s.name = "Map_ArcticFjord"; s.biome = "Arctic"; s.style = "arctic"; s.seed = 23; s.peak = 2000f; s.shelfH = 800f; s.seaLevel = 0f; s.floorA = 20f; s.floorB = -70f; s.valleyR = 1100f; s.valleyFlat = 520f; s.meander = 500f;
                    s.spineCtrl.Add(new[] { new Vector2(-9300, 2000), new Vector2(-5000, -1500), new Vector2(-500, 500), new Vector2(4500, -2500), new Vector2(9300, -500) });
                    s.spineCtrl.Add(new[] { new Vector2(-1000, 9300), new Vector2(-300, 4500), new Vector2(-500, 500) });
                    s.canyonCtrl.Add(new[] { new Vector2(2500, 7500), new Vector2(6000, 4500), new Vector2(8500, 2500) });
                    break;
                case "Desert":
                    s.name = "Map_DesertCanyon"; s.biome = "Desert"; s.style = "desert"; s.seed = 37; s.peak = 1500f; s.terrace = 140f; s.shelfH = 650f; s.floorA = 120f; s.floorB = 40f; s.valleyR = 900f; s.valleyFlat = 400f; s.arches = 14;
                    s.spineCtrl.Add(new[] { new Vector2(-9300, -3000), new Vector2(-4000, 1500), new Vector2(1000, -500), new Vector2(6000, 3000), new Vector2(9300, 1500) });
                    s.canyonCtrl.Add(new[] { new Vector2(-7000, 8000), new Vector2(-2500, 4500), new Vector2(2000, 2500), new Vector2(4000, -2000) });
                    s.canyonCtrl.Add(new[] { new Vector2(-2000, -9000), new Vector2(-1000, -5000), new Vector2(1000, -500) });
                    s.canyonCtrl.Add(new[] { new Vector2(6500, -8000), new Vector2(5500, -4500), new Vector2(6000, 3000) });
                    break;
                case "Volcanic":
                    s.name = "Map_VolcanicRidge"; s.biome = "Volcanic"; s.style = "volcanic"; s.seed = 41; s.peak = 2600f; s.shelfH = 900f; s.floorA = 220f; s.floorB = 40f;
                    s.spineCtrl.Add(new[] { new Vector2(-9300, 7000), new Vector2(-5000, 3000), new Vector2(-500, -1000), new Vector2(4000, -5500), new Vector2(9300, -8000) });
                    s.canyonCtrl.Add(new[] { new Vector2(3000, 8500), new Vector2(2500, 4000), new Vector2(5000, 500) });
                    s.canyonCtrl.Add(new[] { new Vector2(-8500, -4500), new Vector2(-5000, -2500), new Vector2(-2000, -1500) });
                    break;
                default:
                    s.name = "Map_OceanicArchipelago"; s.biome = "Islands"; s.style = "islands"; s.seed = 53; s.peak = 900f; s.shelfH = 220f; s.seaLevel = 0f; s.floorA = 30f; s.floorB = 20f; s.smallPads = 30; s.arches = 10;
                    break;
            }
            return s;
        }

        public static void Run(string key)
        {
            var sp = GetSpec(key); float[,] H;
            var L = Generate(sp, out H);
            var td = WriteTerrainData(L, H, "Assets/_Game/Terrain/Maps");
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            WritePreview(L, H, desk + "/MapPreview_" + sp.name + ".png");
            AssetDatabase.SaveAssets();
            Debug.Log("[MapGen] " + sp.name + " shelf=" + L.shelf.c + " h=" + L.shelf.h + " bigPads=" + L.bigPads.Count + " small=" + L.smallPads.Count + " roads=" + L.roads.Count + " arches=" + L.arches.Count);
        }
        [MenuItem("Jet Combat/Maps/Generate Terrain - Alpine")] static void GA() { Run("Alpine"); }
        [MenuItem("Jet Combat/Maps/Generate Terrain - Arctic")] static void GR() { Run("Arctic"); }
        [MenuItem("Jet Combat/Maps/Generate Terrain - Desert")] static void GD() { Run("Desert"); }
        [MenuItem("Jet Combat/Maps/Generate Terrain - Volcanic")] static void GV() { Run("Volcanic"); }
        [MenuItem("Jet Combat/Maps/Generate Terrain - Islands")] static void GI() { Run("Islands"); }
    }
}
