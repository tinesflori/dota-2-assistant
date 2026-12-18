using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DotaAssistant
{
    public class MinimapDetection
    {
        public int HeroId;
        public float CenterX;
        public float CenterY;
        public double Score;
        public int IconSize;
    }

    /// <summary>
    /// Быстрое распознавание вражеских иконок героев на мини-карте: маскированная цветовая кросс-корреляция
    /// с пиксельными иконками героев (32×32, альфа-маска), несколько масштабов, шаг 3 + уточнение.
    /// </summary>
    public static class MinimapVision
    {
        public const double MinScore = 0.60;
        private static readonly int[] BaseScales = new int[] { 28, 34, 36 };
        private const int CoarseStep = 3;

        private class IconRef
        {
            public int HeroId;
            public int Size;
            public int[] Off;   // dy * W + dx
            public float[] Tr;
            public float[] Tg;
            public float[] Tb;
            public int Count;
        }

        private static readonly object _lock = new object();
        private static readonly Dictionary<string, IconRef> _refs = new Dictionary<string, IconRef>();

        private static void LoadRgb(Bitmap bmp, out int W, out int H, out byte[] R, out byte[] G, out byte[] B)
        {
            W = bmp.Width; H = bmp.Height;
            R = new byte[W * H]; G = new byte[W * H]; B = new byte[W * H];
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = bd.Stride;
                byte[] data = new byte[stride * H];
                Marshal.Copy(bd.Scan0, data, 0, data.Length);
                for (int y = 0; y < H; y++)
                {
                    int row = y * stride;
                    int dstRow = y * W;
                    for (int x = 0; x < W; x++)
                    {
                        int p = row + x * 3;
                        int d = dstRow + x;
                        B[d] = data[p];
                        G[d] = data[p + 1];
                        R[d] = data[p + 2];
                    }
                }
            }
            finally { bmp.UnlockBits(bd); }
        }

        private static IconRef GetRef(int heroId, int size, int W)
        {
            string key = heroId + "|" + size + "|" + W;
            lock (_lock)
            {
                IconRef cached;
                if (_refs.TryGetValue(key, out cached)) return cached;
            }
            int sx, sy;
            if (!MinimapAssets.TryGetIconRect(heroId, out sx, out sy)) return null;
            Bitmap sheet = MinimapAssets.SheetBitmap;
            if (sheet == null) return null;
            List<int> offs = new List<int>();
            List<double> rs = new List<double>(), gs = new List<double>(), bs = new List<double>();
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    int gx = sx + x, gy = sy + y;
                    if (gx < 0 || gy < 0 || gx >= sheet.Width || gy >= sheet.Height) continue;
                    Color c = sheet.GetPixel(gx, gy);
                    if (c.A < 128) continue;
                    int dx = (int)Math.Round((x + 0.5) * size / 32.0 - 0.5);
                    int dy = (int)Math.Round((y + 0.5) * size / 32.0 - 0.5);
                    offs.Add(dy * W + dx);
                    rs.Add(c.R); gs.Add(c.G); bs.Add(c.B);
                }
            }
            int n = rs.Count;
            if (n < 40) return null;
            double mr = 0, mg = 0, mb = 0;
            for (int i = 0; i < n; i++) { mr += rs[i]; mg += gs[i]; mb += bs[i]; }
            mr /= n; mg /= n; mb /= n;
            double norm = 0;
            float[] tr = new float[n], tg = new float[n], tb = new float[n];
            for (int i = 0; i < n; i++)
            {
                double a = rs[i] - mr, b = gs[i] - mg, cc = bs[i] - mb;
                norm += a * a + b * b + cc * cc;
                tr[i] = (float)a; tg[i] = (float)b; tb[i] = (float)cc;
            }
            norm = Math.Sqrt(norm);
            if (norm < 1) return null;
            float inv = (float)(1.0 / norm);
            for (int i = 0; i < n; i++) { tr[i] *= inv; tg[i] *= inv; tb[i] *= inv; }
            IconRef ir = new IconRef();
            ir.HeroId = heroId; ir.Size = size; ir.Off = offs.ToArray();
            ir.Tr = tr; ir.Tg = tg; ir.Tb = tb; ir.Count = n;
            lock (_lock) { _refs[key] = ir; }
            return ir;
        }

        private static double ScoreAt(byte[] R, byte[] G, byte[] B, int basePos, IconRef r)
        {
            int n = r.Count;
            int[] off = r.Off;
            float[] tr = r.Tr, tg = r.Tg, tb = r.Tb;
            double sr = 0, sg = 0, sb = 0, s2 = 0, dot = 0;
            for (int i = 0; i < n; i++)
            {
                int p = basePos + off[i];
                double cr = R[p], cg = G[p], cb = B[p];
                sr += cr; sg += cg; sb += cb;
                s2 += cr * cr + cg * cg + cb * cb;
                dot += cr * tr[i] + cg * tg[i] + cb * tb[i];
            }
            double var = s2 - (sr * sr + sg * sg + sb * sb) / n;
            if (var < 100.0) return 0;
            return dot / Math.Sqrt(var);
        }

        /// <summary>Все лучшие совпадения (без порога) — для отладки/тестов.</summary>
        public static Dictionary<int, MinimapDetection> DetectAll(Bitmap minimap, List<int> heroIds, float scale)
        {
            Dictionary<int, MinimapDetection> res = new Dictionary<int, MinimapDetection>();
            if (minimap == null || heroIds == null || heroIds.Count == 0) return res;
            if (scale <= 0.1f) scale = 1f;
            if (!MinimapAssets.IsReady) return res;
            int W, H; byte[] R, G, B;
            LoadRgb(minimap, out W, out H, out R, out G, out B);
            foreach (int id in heroIds)
            {
                if (id <= 0) continue;
                MinimapDetection best = new MinimapDetection();
                best.HeroId = id;
                best.Score = -2;
                foreach (int baseSize in BaseScales)
                {
                    int size = Math.Max(8, (int)Math.Round(baseSize * scale));
                    IconRef r = GetRef(id, size, W);
                    if (r == null) continue;
                    int maxX = W - size, maxY = H - size;
                    if (maxX < 0 || maxY < 0) continue;
                    double bestCoarse = -2;
                    int bx = 0, by = 0;
                    for (int y = 0; y <= maxY; y += CoarseStep)
                    {
                        int rowBase = y * W;
                        for (int x = 0; x <= maxX; x += CoarseStep)
                        {
                            double s = ScoreAt(R, G, B, rowBase + x, r);
                            if (s > bestCoarse) { bestCoarse = s; bx = x; by = y; }
                        }
                    }
                    double bestFine = bestCoarse;
                    int fx = bx, fy = by;
                    int x0 = Math.Max(0, bx - CoarseStep - 1), x1 = Math.Min(maxX, bx + CoarseStep + 1);
                    int y0 = Math.Max(0, by - CoarseStep - 1), y1 = Math.Min(maxY, by + CoarseStep + 1);
                    for (int y = y0; y <= y1; y++)
                    {
                        int rowBase = y * W;
                        for (int x = x0; x <= x1; x++)
                        {
                            if (x == bx && y == by) continue;
                            double s = ScoreAt(R, G, B, rowBase + x, r);
                            if (s > bestFine) { bestFine = s; fx = x; fy = y; }
                        }
                    }
                    if (bestFine > best.Score)
                    {
                        best.Score = bestFine;
                        best.CenterX = fx + size * 0.5f;
                        best.CenterY = fy + size * 0.5f;
                        best.IconSize = size;
                    }
                }
                res[id] = best;
            }
            return res;
        }

        public static Dictionary<int, MinimapDetection> Detect(Bitmap minimap, List<int> heroIds, float scale)
        {
            Dictionary<int, MinimapDetection> all = DetectAll(minimap, heroIds, scale);
            Dictionary<int, MinimapDetection> res = new Dictionary<int, MinimapDetection>();
            foreach (KeyValuePair<int, MinimapDetection> kv in all)
                if (kv.Value != null && kv.Value.Score >= MinScore) res[kv.Key] = kv.Value;
            return res;
        }

        public static Dictionary<int, MinimapDetection> Detect(Bitmap minimap, List<int> heroIds)
        {
            return Detect(minimap, heroIds, 1f);
        }
    }
}
