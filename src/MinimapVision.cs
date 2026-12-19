using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        public bool RedTouchesBox; // красная стрелка вплотную примыкает к иконке (враг стоит вплотную/поверх неё)
    }

    /// <summary>
    /// Быстрое распознавание иконок героев на мини-карте: маскированная цветовая кросс-корреляция
    /// с пиксельными иконками героев (32×32, альфа-маска), несколько масштабов, шаг 3 + уточнение.
    /// Для поиска неизвестных врагов — быстрый двухэтапный проход: уменьшенное в 2 раза изображение
    /// (все герои, параллельно) + полноразмерное уточнение только лучших кандидатов.
    /// </summary>
    public static class MinimapVision
    {
        public const double MinScore = 0.58;
        private static readonly int[] BaseScales = new int[] { 28, 34, 36 };
        private static readonly int[] HalfScales = new int[] { 14, 17, 18 };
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

        private class HalfRef
        {
            public int Size;
            public int[] Off;   // dy * W2 + dx
            public float[] T;   // нормированная яркость (mean-subtracted, unit length)
            public int Count;
        }

        private static readonly object _lock = new object();
        private static readonly Dictionary<string, IconRef> _refs = new Dictionary<string, IconRef>();
        private static readonly Dictionary<string, HalfRef> _halfRefs = new Dictionary<string, HalfRef>();

        private static void LoadRgb(Bitmap bmp, out int W, out int H, out byte[] R, out byte[] G, out byte[] B)
        {
            W = bmp.Width; H = bmp.Height;
            R = new byte[W * H]; G = new byte[W * H]; B = new byte[W * H];
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = bd.Stride;
                int absStride = Math.Abs(stride);
                byte[] data = new byte[absStride * H];
                Marshal.Copy(bd.Scan0, data, 0, data.Length);
                for (int y = 0; y < H; y++)
                {
                    int row = (stride >= 0 ? y : (H - 1 - y)) * absStride;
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

        private static HalfRef GetHalfRef(int heroId, int halfSize, int W2)
        {
            string key = heroId + "|" + halfSize + "|" + W2;
            lock (_lock)
            {
                HalfRef cached;
                if (_halfRefs.TryGetValue(key, out cached)) return cached;
            }
            int sx, sy;
            if (!MinimapAssets.TryGetIconRect(heroId, out sx, out sy)) return null;
            Bitmap sheet = MinimapAssets.SheetBitmap;
            if (sheet == null) return null;
            List<int> offs = new List<int>();
            List<float> vals = new List<float>();
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    int gx = sx + x, gy = sy + y;
                    if (gx < 0 || gy < 0 || gx >= sheet.Width || gy >= sheet.Height) continue;
                    Color c = sheet.GetPixel(gx, gy);
                    if (c.A < 128) continue;
                    int dx = (int)Math.Round((x + 0.5) * halfSize / 32.0 - 0.5);
                    int dy = (int)Math.Round((y + 0.5) * halfSize / 32.0 - 0.5);
                    offs.Add(dy * W2 + dx);
                    vals.Add((float)(0.299 * c.R + 0.587 * c.G + 0.114 * c.B));
                }
            }
            int n = vals.Count;
            if (n < 40) return null;
            double mean = 0; for (int i = 0; i < n; i++) mean += vals[i]; mean /= n;
            double norm = 0; float[] t = new float[n];
            for (int i = 0; i < n; i++) { double v = vals[i] - mean; t[i] = (float)v; norm += v * v; }
            norm = Math.Sqrt(norm);
            if (norm < 1) return null;
            float inv = (float)(1.0 / norm);
            for (int i = 0; i < n; i++) t[i] *= inv;
            HalfRef hr = new HalfRef();
            hr.Size = halfSize; hr.Off = offs.ToArray(); hr.T = t; hr.Count = n;
            lock (_lock) { _halfRefs[key] = hr; }
            return hr;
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

        private static double ScoreHalf(byte[] gray, int basePos, HalfRef r)
        {
            int n = r.Count;
            int[] off = r.Off;
            float[] t = r.T;
            double sum = 0, sum2 = 0, dot = 0;
            for (int i = 0; i < n; i++)
            {
                double v = gray[basePos + off[i]];
                sum += v; sum2 += v * v; dot += v * t[i];
            }
            double var = sum2 - sum * sum / n;
            if (var < 100.0) return 0;
            return dot / Math.Sqrt(var);
        }

        private static byte[] MakeHalfGray(Bitmap src, out int w2, out int h2)
        {
            w2 = Math.Max(1, src.Width / 2);
            h2 = Math.Max(1, src.Height / 2);
            using (Bitmap half = new Bitmap(w2, h2, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(half))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, w2, h2), new Rectangle(0, 0, src.Width, src.Height), GraphicsUnit.Pixel);
                }
                BitmapData bd = half.LockBits(new Rectangle(0, 0, w2, h2), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                byte[] gray = new byte[w2 * h2];
                try
                {
                    int stride = bd.Stride;
                    int absStride = Math.Abs(stride);
                    byte[] data = new byte[absStride * h2];
                    Marshal.Copy(bd.Scan0, data, 0, data.Length);
                    for (int y = 0; y < h2; y++)
                    {
                        int row = (stride >= 0 ? y : (h2 - 1 - y)) * absStride;
                        int dstRow = y * w2;
                        for (int x = 0; x < w2; x++)
                        {
                            int p = row + x * 3;
                            gray[dstRow + x] = (byte)((data[p + 2] * 77 + data[p + 1] * 150 + data[p] * 29) >> 8);
                        }
                    }
                }
                finally { half.UnlockBits(bd); }
                return gray;
            }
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

        /// <summary>Все лучшие совпадения по указанным героям (без порога), параллельно по героям.</summary>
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
            // Не занимаем все ядра: два потока оставляем игре/системе, чтобы фоновая разметка не подвешивала ПК.
            ParallelOptions po = new ParallelOptions();
            po.MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 2);
            try
            {
                Parallel.For(0, heroIds.Count, po, delegate(int i)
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

        private class Peak
        {
            public int Id;
            public double Score;
            public int X2, Y2, ScaleIdx;
        }

        /// <summary>
        /// Калибровка размера иконок героев на мини-карте (у игроков разный «Minimap Hero Size» 50–200%,
        /// разрешение и HUD-масштаб): ищет иконку указанного героя (обычно своего) в уменьшенном вдвое
        /// изображении по диапазону размеров, затем уточняет в полном разрешении.
        /// sizeHintPx — ожидаемый размер иконки в пикселях (0 — искать широко 12..86 px).
        /// Возвращает лучшее совпадение (IconSize — реальный размер шаблона в пикселях) или null.
        /// </summary>
        public static MinimapDetection CalibrateIconSize(Bitmap minimap, int heroId, float sizeHintPx)
        {
            if (minimap == null || heroId <= 0 || !MinimapAssets.IsReady) return null;
            if (!MinimapAssets.HasIcon(heroId)) return null;
            int W, H; byte[] R, G, B;
            LoadRgb(minimap, out W, out H, out R, out G, out B);
            int W2, H2;
            byte[] gray2 = MakeHalfGray(minimap, out W2, out H2);
            int minFull, maxFull;
            if (sizeHintPx > 6f)
            {
                minFull = (int)Math.Round(sizeHintPx * 0.65f);
                maxFull = (int)Math.Round(sizeHintPx * 1.45f);
                if (minFull < 10) minFull = 10;
                if (maxFull > 96) maxFull = 96;
            }
            else
            {
                minFull = 12;
                maxFull = 86;
            }
            int hsMin = Math.Max(5, minFull / 2), hsMax = Math.Min(Math.Min(W2, H2) - 2, (maxFull + 1) / 2);
            if (hsMax < hsMin) return null;
            double bestHalf = -2; int bestHs = 0, bx = 0, by = 0;
            for (int hs = hsMin; hs <= hsMax; hs++)
            {
                HalfRef r = GetHalfRef(heroId, hs, W2);
                if (r == null) continue;
                int maxX = W2 - hs, maxY = H2 - hs;
                if (maxX < 0 || maxY < 0) continue;
                for (int y = 0; y <= maxY; y += 2)
                {
                    int rowBase = y * W2;
                    for (int x = 0; x <= maxX; x += 2)
                    {
                        double s = ScoreHalf(gray2, rowBase + x, r);
                        if (s > bestHalf) { bestHalf = s; bestHs = hs; bx = x; by = y; }
                    }
                }
            }
            if (bestHs <= 0) return null;
            int centerX = bx * 2 + bestHs;
            int centerY = by * 2 + bestHs;
            double best = -2; int fl = 0, ft = 0, fsz = 0;
            int fsMin = Math.Max(10, bestHs * 2 - 4), fsMax = Math.Min(Math.Min(W, H) - 1, bestHs * 2 + 4);
            for (int sz = fsMin; sz <= fsMax; sz++)
            {
                IconRef r = GetRef(heroId, sz, W);
                if (r == null) continue;
                int l0 = centerX - sz / 2, t0 = centerY - sz / 2;
                for (int dy = -6; dy <= 6; dy++)
                {
                    for (int dx = -6; dx <= 6; dx++)
                    {
                        int l = l0 + dx, t = t0 + dy;
                        if (l < 0 || t < 0 || l + sz > W || t + sz > H) continue;
                        double s = ScoreAt(R, G, B, t * W + l, r);
                        if (s > best) { best = s; fl = l; ft = t; fsz = sz; }
                    }
                }
            }
            if (fsz <= 0 || best < 0.52) return null;
            MinimapDetection d = new MinimapDetection();
            d.HeroId = heroId;
            d.Score = best;
            d.IconSize = fsz;
            d.CenterX = fl + fsz * 0.5f;
            d.CenterY = ft + fsz * 0.5f;
            return d;
        }

        /// <summary>
        /// Быстрое сканирование мини-карты по всем известным в спрайт-листе героям (когда враги ещё не определены):
        /// 1) уменьшенная вдвое картинка, все герои × 3 масштаба, параллельно, шаг 2 — только лучший пик на героя;
        /// 2) полноразмерное RGB-уточнение лучших кандидатов вокруг найденных пиков (±6 px, 3 масштаба).
        /// </summary>
        public static Dictionary<int, MinimapDetection> DetectAllHeroes(Bitmap minimap, float scale, List<int> excludeIds)
        {
            Dictionary<int, MinimapDetection> res = new Dictionary<int, MinimapDetection>();
            if (minimap == null || !MinimapAssets.IsReady) return res;
            if (scale <= 0.1f) scale = 1f;
            List<int> ids = MinimapAssets.GetHeroIds();
            if (excludeIds != null && excludeIds.Count > 0)
                foreach (int ex in excludeIds) ids.Remove(ex);
            if (ids.Count == 0) return res;
            return DetectCoarseRefine(minimap, ids, scale);
        }

        /// <summary>
        /// Быстрый проход для небольшого списка героев (враги из драфта + свой герой): та же двухэтапная
        /// схема «полуразмерный грубый поиск → полноразмерное уточнение», что и DetectAllHeroes, но без
        /// сканирования всех 121 героя. В разы дешевле полного DetectAll на каждом тике мини-карты.
        /// </summary>
        public static Dictionary<int, MinimapDetection> DetectFast(Bitmap minimap, List<int> heroIds, float scale)
        {
            Dictionary<int, MinimapDetection> res = new Dictionary<int, MinimapDetection>();
            if (minimap == null || heroIds == null || heroIds.Count == 0 || !MinimapAssets.IsReady) return res;
            if (scale <= 0.1f) scale = 1f;
            List<int> ids = new List<int>();
            HashSet<int> seen = new HashSet<int>();
            foreach (int id in heroIds) if (id > 0 && seen.Add(id)) ids.Add(id);
            if (ids.Count == 0) return res;
            return DetectCoarseRefine(minimap, ids, scale);
        }

        private static Dictionary<int, MinimapDetection> DetectCoarseRefine(Bitmap minimap, List<int> ids, float scale)
        {
            Dictionary<int, MinimapDetection> res = new Dictionary<int, MinimapDetection>();
            if (minimap == null || ids == null || ids.Count == 0 || !MinimapAssets.IsReady) return res;
            if (scale <= 0.1f) scale = 1f;
            int W, H; byte[] R, G, B;
            LoadRgb(minimap, out W, out H, out R, out G, out B);
            int W2, H2;
            byte[] gray2 = MakeHalfGray(minimap, out W2, out H2);
            int[] halfSizes = new int[HalfScales.Length];
            for (int i = 0; i < HalfScales.Length; i++) halfSizes[i] = Math.Max(6, (int)Math.Round(HalfScales[i] * scale));
            // Прогреваем кэши последовательно (Bitmap листа иконок не трогаем из параллельных потоков).
            foreach (int id in ids)
            {
                foreach (int baseSize in BaseScales) GetRef(id, Math.Max(8, (int)Math.Round(baseSize * scale)), W);
                for (int i = 0; i < halfSizes.Length; i++) GetHalfRef(id, halfSizes[i], W2);
            }
            try
            {
                Peak[] peaks = new Peak[ids.Count];
                ParallelOptions po = new ParallelOptions();
                po.MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 2);
                Parallel.For(0, ids.Count, po, delegate(int idx)
                {
                    int id = ids[idx];
                    double best = -2; int bx = 0, by = 0, bsi = -1;
                    for (int si = 0; si < halfSizes.Length; si++)
                    {
                        int sz = halfSizes[si];
                        HalfRef r = GetHalfRef(id, sz, W2);
                        if (r == null) continue;
                        int maxX = W2 - sz, maxY = H2 - sz;
                        if (maxX < 0 || maxY < 0) continue;
                        for (int y = 0; y <= maxY; y += 2)
                        {
                            int rowBase = y * W2;
                            for (int x = 0; x <= maxX; x += 2)
                            {
                                double s = ScoreHalf(gray2, rowBase + x, r);
                                if (s > best) { best = s; bx = x; by = y; bsi = si; }
                            }
                        }
                    }
                    if (bsi >= 0 && best >= 0.40)
                    {
                        Peak p = new Peak();
                        p.Id = id; p.Score = best; p.X2 = bx; p.Y2 = by; p.ScaleIdx = bsi;
                        peaks[idx] = p;
                    }
                });
                List<Peak> cand = new List<Peak>();
                foreach (Peak p in peaks) if (p != null) cand.Add(p);
                cand.Sort(delegate(Peak a, Peak b) { return b.Score.CompareTo(a.Score); });
                if (cand.Count > 90) cand.RemoveRange(90, cand.Count - 90);
                MinimapDetection[] refined = new MinimapDetection[cand.Count];
                Parallel.For(0, cand.Count, po, delegate(int ci)
                {
                    Peak p = cand[ci];
                    double fine = -2; int fl = 0, ft = 0, fsz = 0;
                    int centerFullX = p.X2 * 2 + halfSizes[p.ScaleIdx];
                    int centerFullY = p.Y2 * 2 + halfSizes[p.ScaleIdx];
                    foreach (int baseSize in BaseScales)
                    {
                        int sz = Math.Max(8, (int)Math.Round(baseSize * scale));
                        IconRef r = GetRef(p.Id, sz, W);
                        if (r == null) continue;
                        int l0 = centerFullX - sz / 2, t0 = centerFullY - sz / 2;
                        for (int dy = -6; dy <= 6; dy++)
                        {
                            for (int dx = -6; dx <= 6; dx++)
                            {
                                int l = l0 + dx, t = t0 + dy;
                                if (l < 0 || t < 0 || l + sz > W || t + sz > H) continue;
                                double s = ScoreAt(R, G, B, t * W + l, r);
                                if (s > fine) { fine = s; fl = l; ft = t; fsz = sz; }
                            }
                        }
                    }
                    if (fine > -1.5 && fsz > 0)
                    {
                        MinimapDetection d = new MinimapDetection();
                        d.HeroId = p.Id; d.Score = fine;
                        d.CenterX = fl + fsz * 0.5f; d.CenterY = ft + fsz * 0.5f; d.IconSize = fsz;
                        refined[ci] = d;
                    }
                });
                foreach (MinimapDetection d in refined)
                {
                    if (d == null) continue;
                    MinimapDetection cur;
                    if (!res.TryGetValue(d.HeroId, out cur) || d.Score > cur.Score) res[d.HeroId] = d;
                }
                return res;
            }
            catch
            {
                // Редкий сбой параллельного прохода — надёжный последовательный запасной вариант.
                Dictionary<int, MinimapDetection> full = DetectAll(minimap, ids, scale);
                return full;
            }
        }

        private static int MaxComponent(byte[] mask, int w, int h, int[] qx, int[] qy, int innerL, int innerT, int innerR, int innerB, out bool touches)
        {
            int best = 0;
            touches = false;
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
                    bool compTouches = false;
                    while (head < tail)
                    {
                        int px = qx[head], py = qy[head]; head++; cnt++;
                        if (px >= innerL - 1 && px <= innerR + 1 && py >= innerT - 1 && py <= innerB + 1) compTouches = true;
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
                    if (cnt > best) { best = cnt; touches = compTouches; }
                }
            }
            return best;
        }

        /// <summary>
        /// Анализирует цвет «стрелки» вокруг найденных иконок: у врагов на мини-карте красная стрелка,
        /// у союзников и своего героя — зелёная. Заполняет EnemyArrow / RedComponent / GreenComponent / RedTouchesBox.
        /// </summary>
        public static void AnalyzeArrows(Bitmap minimap, IEnumerable<MinimapDetection> detections)
        {
            AnalyzeArrows(minimap, detections, 1f);
        }

        public static void AnalyzeArrows(Bitmap minimap, IEnumerable<MinimapDetection> detections, float iconScale)
        {
            if (minimap == null || detections == null) return;
            List<MinimapDetection> list = new List<MinimapDetection>();
            foreach (MinimapDetection d in detections) if (d != null) list.Add(d);
            if (list.Count == 0) return;
            int W, H; byte[] R, G, B;
            LoadRgb(minimap, out W, out H, out R, out G, out B);
            float sc = iconScale > 0.1f ? iconScale : 1f;
            foreach (MinimapDetection d in list)
            {
                // Стрелка врага выступает за иконку; для маленьких иконок (28px) отступаем чуть больше,
                // чтобы не отсечь её пиксели. Масштаб берём по реальному размеру иконок на карте
                // (Minimap Hero Size / разрешение): эталон — half 17 px при эталонных 34 px.
                int half = Math.Max(d.IconSize / 2, (int)Math.Round(17f * sc));
                int pad = Math.Max(6, (int)Math.Round(12f * sc));
                int cx = (int)Math.Round(d.CenterX), cy = (int)Math.Round(d.CenterY);
                int x0 = Math.Max(0, cx - half - pad), x1 = Math.Min(W - 1, cx + half + pad);
                int y0 = Math.Max(0, cy - half - pad), y1 = Math.Min(H - 1, cy + half + pad);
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
                int innerL = (cx - half) - x0, innerT = (cy - half) - y0, innerR = (cx + half) - x0, innerB = (cy + half) - y0;
                bool rt, gt;
                d.RedComponent = MaxComponent(red, w, h, qx, qy, innerL, innerT, innerR, innerB, out rt);
                d.GreenComponent = MaxComponent(green, w, h, qx, qy, innerL, innerT, innerR, innerB, out gt);
                d.RedTouchesBox = rt;
                // Порог размера красной стрелки масштабируется вместе с размером иконок героев
                // (при стандартном Minimap Hero Size 600 иконки ~20 px и стрелка меньше).
                int minRed = Math.Max(5, (int)Math.Round(11f * sc));
                d.EnemyArrow = d.RedComponent >= minRed && d.RedComponent >= d.GreenComponent * 1.2;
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
