using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace DotaAssistant
{
    public class MinimapDetection
    {
        public int HeroId;
        public float CenterX;
        public float CenterY;
        public double Score;
        public int IconSize;
        // Результат анализа цветной стрелки вокруг иконки (красная — враг, зелёная — союзник/свой герой).
        public bool EnemyArrow;
        public int RedComponent;
        public int GreenComponent;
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

        private static MinimapDetection DetectOne(int id, int W, int H, byte[] R, byte[] G, byte[] B, float scale)
        {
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
            return best;
        }

        /// <summary>Все лучшие совпадения (без порога). Поиск идёт параллельно по героям — на 12 ядрах все 119 героев за ~0.7 с.</summary>
        public static Dictionary<int, MinimapDetection> DetectAll(Bitmap minimap, List<int> heroIds, float scale)
        {
            Dictionary<int, MinimapDetection> res = new Dictionary<int, MinimapDetection>();
            if (minimap == null || heroIds == null || heroIds.Count == 0) return res;
            if (scale <= 0.1f) scale = 1f;
            if (!MinimapAssets.IsReady) return res;
            int W, H; byte[] R, G, B;
            LoadRgb(minimap, out W, out H, out R, out G, out B);
            // Прогреваем кэш шаблонов последовательно (чтобы не трогать Bitmap листа из нескольких потоков).
            foreach (int id in heroIds)
            {
                if (id <= 0) continue;
                foreach (int baseSize in BaseScales) GetRef(id, Math.Max(8, (int)Math.Round(baseSize * scale)), W);
            }
            MinimapDetection[] results = new MinimapDetection[heroIds.Count];
            try
            {
                Parallel.For(0, heroIds.Count, delegate(int i)
                {
                    int id = heroIds[i];
                    if (id <= 0) return;
                    results[i] = DetectOne(id, W, H, R, G, B, scale);
                });
            }
            catch
            {
                for (int i = 0; i < heroIds.Count; i++)
                    if (results[i] == null && heroIds[i] > 0) results[i] = DetectOne(heroIds[i], W, H, R, G, B, scale);
            }
            for (int i = 0; i < heroIds.Count; i++)
                if (results[i] != null) res[heroIds[i]] = results[i];
            return res;
        }

        /// <summary>Сканирует мини-карту по всем известным в спрайт-листе героям (для случая, когда враги ещё не определены).</summary>
        public static Dictionary<int, MinimapDetection> DetectAllHeroes(Bitmap minimap, float scale, List<int> excludeIds)
        {
            List<int> ids = MinimapAssets.GetHeroIds();
            if (excludeIds != null && excludeIds.Count > 0)
                foreach (int ex in excludeIds) ids.Remove(ex);
            return DetectAll(minimap, ids, scale);
        }

        private static int MaxComponent(byte[] mask, int w, int h, int[] qx, int[] qy)
        {
            int best = 0;
            for (int sy = 0; sy < h; sy++)
            {
                for (int sx = 0; sx < w; sx++)
                {
                    int si = sy * w + sx;
                    if (mask[si] == 0) continue;
                    int head = 0, tail = 0;
                    qx[tail] = sx; qy[tail] = sy; tail++;
                    mask[si] = 2;
                    int cnt = 0;
                    while (head < tail)
                    {
                        int px = qx[head], py = qy[head]; head++; cnt++;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int ny = py + dy;
                            if (ny < 0 || ny >= h) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = px + dx;
                                if (nx < 0 || nx >= w) continue;
                                int ni = ny * w + nx;
                                if (mask[ni] != 1) continue;
                                mask[ni] = 2;
                                qx[tail] = nx; qy[tail] = ny; tail++;
                            }
                        }
                    }
                    if (cnt > best) best = cnt;
                }
            }
            return best;
        }

        /// <summary>
        /// Анализирует цвет «стрелки» вокруг найденных иконок: у врагов на мини-карте красная стрелка,
        /// у союзников и своего героя — зелёная. Заполняет EnemyArrow / RedComponent / GreenComponent.
        /// </summary>
        public static void AnalyzeArrows(Bitmap minimap, IEnumerable<MinimapDetection> detections)
        {
            if (minimap == null || detections == null) return;
            List<MinimapDetection> list = new List<MinimapDetection>();
            foreach (MinimapDetection d in detections) if (d != null) list.Add(d);
            if (list.Count == 0) return;
            int W, H; byte[] R, G, B;
            LoadRgb(minimap, out W, out H, out R, out G, out B);
            foreach (MinimapDetection d in list)
            {
                // Стрелка врага выступает за иконку; для маленьких иконок (28px) отступаем чуть больше,
                // чтобы не отсечь её пиксели (масштабируется вместе с областью мини-карты).
                int half = Math.Max(d.IconSize / 2, (int)Math.Round(W * 17f / 256f));
                int cx = (int)Math.Round(d.CenterX), cy = (int)Math.Round(d.CenterY);
                int x0 = Math.Max(0, cx - half - 12), x1 = Math.Min(W - 1, cx + half + 12);
                int y0 = Math.Max(0, cy - half - 12), y1 = Math.Min(H - 1, cy + half + 12);
                int w = x1 - x0 + 1, h = y1 - y0 + 1;
                if (w <= 0 || h <= 0) continue;
                byte[] red = new byte[w * h], green = new byte[w * h];
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        if (x >= cx - half && x <= cx + half && y >= cy - half && y <= cy + half) continue;
                        int p = y * W + x;
                        int r = R[p], g = G[p], b = B[p];
                        int i = (y - y0) * w + (x - x0);
                        if (r > 140 && r > g * 1.55 && r > b * 1.55 && r - g > 55) red[i] = 1;
                        if (g > 130 && g > r * 1.3 && g > b * 1.2 && g - r > 35) green[i] = 1;
                    }
                }
                int[] qx = new int[w * h], qy = new int[w * h];
                d.RedComponent = MaxComponent(red, w, h, qx, qy);
                d.GreenComponent = MaxComponent(green, w, h, qx, qy);
                d.EnemyArrow = d.RedComponent >= 14 && d.RedComponent >= d.GreenComponent * 1.2;
            }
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
