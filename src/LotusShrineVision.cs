using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace DotaAssistant
{
    /// <summary>Найденный на экране Lotus Pool (шрайн лотоса).</summary>
    public class LotusShrineDetection
    {
        public string PoolKey = "";   // "radiant" или "dire" (визуальная тема пула)
        public string ScaleKey = "std"; // "std" (обычный масштаб) или "alt" (увеличенный ракурс)
        public double Score;          // надёжность совпадения (0..1)
        public int CenterX;           // центр пула в координатах экрана
        public int CenterY;
        public int BoxLeft;           // рамка пула в координатах экрана
        public int BoxTop;
        public int BoxWidth;
        public int BoxHeight;
    }

    /// <summary>
    /// Поиск двух Lotus Pool на экране по шаблонам (Radiant/Dire темы) без чтения памяти игры.
    /// Шаблоны — из реальных скриншотов, точки градиентов закодированы в LotusTemplatesData.cs.
    /// Матчинг идёт по карте градиентов в уменьшенном в 8 раз кадре, по 6 плиткам на шаблон
    /// (перекрытые героем/эффектом/HUD плитки не мешают, шаблон может уходить нижней частью
    /// за HUD). Есть два набора масштаба (std и alt) и нормализация под 1080p/1440p.
    /// </summary>
    public static class LotusShrineVision
    {
        private const int K = 8; // коэффициент уменьшения (8 px -> 1 px)
        public const double DefaultThreshold = 0.48;

        private class Tile
        {
            public int[] X;
            public int[] Y;
            public float[] V;   // центрированные значения градиента
            public float Norm;
        }

        private class Template
        {
            public string Key;
            public string Name;
            public string ScaleKey;
            public int W, H;       // размер в уменьшенном виде
            public int Rw, Rh;     // размер в базовом 1080p (с учётом масштаба/сдвига)
            public Tile[] Tiles;
            public int[] X, Y;
            public float[] V;
            public float Norm;
        }

        private static readonly object _initLock = new object();
        private static Template[] _templates = null;

        private static void EnsureTemplates()
        {
            if (_templates != null) return;
            lock (_initLock)
            {
                if (_templates != null) return;
                List<Template> list = new List<Template>();
                // Шаблоны Radiant/Dire в двух ракурсах камеры; у Radiant исключены пиксели героя/HP вверху кадра.
                AddTemplate(list, "radiant", "Radiant", "std", LotusTemplatesData.Radiant);
                AddTemplate(list, "dire", "Dire", "std", LotusTemplatesData.Dire);
                AddTemplate(list, "radiant", "Radiant", "alt", LotusTemplatesData.RadiantAlt);
                AddTemplate(list, "dire", "Dire", "alt", LotusTemplatesData.DireAlt);
                _templates = list.ToArray();
            }
        }

        private static void AddTemplate(List<Template> list, string key, string name, string scaleKey, string base64)
        {
            Template t = DecodeTemplate(key, name, scaleKey, base64);
            if (t != null) list.Add(t);
        }

        private static Template DecodeTemplate(string key, string name, string scaleKey, string base64)
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(base64);
                using (MemoryStream ms = new MemoryStream(bytes))
                using (BinaryReader br = new BinaryReader(ms))
                {
                    Template t = new Template();
                    t.Key = key; t.Name = name; t.ScaleKey = scaleKey;
                    t.Rw = br.ReadInt32(); t.Rh = br.ReadInt32();
                    t.W = br.ReadInt32(); t.H = br.ReadInt32();
                    int tc = br.ReadInt32();
                    br.ReadSingle(); // общее среднее (контрольное значение)
                    br.ReadSingle(); // общая норма (пересчитываем по декодированным значениям)
                    int total = br.ReadInt32();
                    if (tc <= 0 || total <= 0) return null;
                    t.Tiles = new Tile[tc];
                    t.X = new int[total]; t.Y = new int[total]; t.V = new float[total];
                    float[] raw = new float[total];
                    int pos = 0;
                    for (int k = 0; k < tc; k++)
                    {
                        int n = br.ReadInt32();
                        float tileMean = br.ReadSingle();
                        float tileNorm = br.ReadSingle();
                        Tile tile = new Tile();
                        tile.X = new int[n]; tile.Y = new int[n]; tile.V = new float[n];
                        tile.Norm = tileNorm;
                        for (int i = 0; i < n; i++)
                        {
                            int x = br.ReadByte();
                            int y = br.ReadByte();
                            short q = br.ReadInt16();
                            float dv = q / 8f;
                            tile.X[i] = x; tile.Y[i] = y; tile.V[i] = dv;
                            if (pos < total)
                            {
                                t.X[pos] = x; t.Y[pos] = y;
                                raw[pos] = dv + tileMean;
                                pos++;
                            }
                        }
                        t.Tiles[k] = tile;
                    }
                    double gm = 0;
                    for (int i = 0; i < total; i++) gm += raw[i];
                    gm /= total;
                    double gv = 0;
                    for (int i = 0; i < total; i++)
                    {
                        t.V[i] = raw[i] - (float)gm;
                        gv += t.V[i] * t.V[i];
                    }
                    t.Norm = (float)Math.Sqrt(gv);
                    if (t.Norm <= 0.001f) return null;
                    return t;
                }
            }
            catch { return null; }
        }

        // Уменьшение полного кадра 24bpp сразу в серый (среднее по блокам KxK) — без промежуточного Bitmap.
        private static float[] DownscaleGrayFromBitmap(Bitmap bmp, int dw, int dh)
        {
            int w = bmp.Width, h = bmp.Height;
            float[] down = new float[dw * dh];
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = Math.Abs(bd.Stride);
                byte[] data = new byte[stride * h];
                Marshal.Copy(bd.Scan0, data, 0, data.Length);
                for (int dy = 0; dy < dh; dy++)
                {
                    int sy0 = dy * K;
                    int sy1 = Math.Min(h, sy0 + K);
                    for (int dx = 0; dx < dw; dx++)
                    {
                        int sx0 = dx * K;
                        int sx1 = Math.Min(w, sx0 + K);
                        float sum = 0f;
                        int cnt = 0;
                        for (int sy = sy0; sy < sy1; sy++)
                        {
                            int ro = sy * stride;
                            for (int sx = sx0; sx < sx1; sx++)
                            {
                                int o = ro + sx * 3;
                                sum += 0.299f * data[o + 2] + 0.587f * data[o + 1] + 0.114f * data[o];
                                cnt++;
                            }
                        }
                        down[dy * dw + dx] = cnt > 0 ? sum / cnt : 0f;
                    }
                }
            }
            finally { try { bmp.UnlockBits(bd); } catch { } }
            return down;
        }

        private static float[] Gradient(float[] g, int w, int h)
        {
            float[] m = new float[w * h];
            for (int y = 1; y < h - 1; y++)
            {
                int ro = y * w;
                for (int x = 1; x < w - 1; x++)
                {
                    float tl = g[ro - w + x - 1], tc = g[ro - w + x], tr = g[ro - w + x + 1];
                    float ml = g[ro + x - 1], mr = g[ro + x + 1];
                    float bl = g[ro + w + x - 1], bc = g[ro + w + x], br = g[ro + w + x + 1];
                    float gx = (tr + 2f * mr + br) - (tl + 2f * ml + bl);
                    float gy = (bl + 2f * bc + br) - (tl + 2f * tc + tr);
                    m[ro + x] = (float)Math.Sqrt(gx * gx + gy * gy);
                }
            }
            return m;
        }

        /// <summary>NCC плитки; точки, ушедшие за нижний/боковой край кадра, игнорируются (перекрытие HUD).</summary>
        private static float TileNcc(Tile tile, float[] img, int dw, int dh, int ox, int oy, out int inside)
        {
            int n = tile.X.Length;
            double mean = 0;
            int cnt = 0;
            for (int i = 0; i < n; i++)
            {
                int x = ox + tile.X[i], y = oy + tile.Y[i];
                if (x < 0 || y < 0 || x >= dw || y >= dh) continue;
                mean += img[y * dw + x];
                cnt++;
            }
            inside = cnt;
            if (cnt < 20) return -1f;
            mean /= cnt;
            double num = 0, var = 0;
            for (int i = 0; i < n; i++)
            {
                int x = ox + tile.X[i], y = oy + tile.Y[i];
                if (x < 0 || y < 0 || x >= dw || y >= dh) continue;
                double d = img[y * dw + x] - mean;
                num += tile.V[i] * d;
                var += d * d;
            }
            return (float)(num / (tile.Norm * Math.Sqrt(var) + 1e-6));
        }

        private static LotusShrineDetection FindBest(Template t, float[] img, int dw, int dh,
            Rectangle regionScreenRect, double norm, double threshold)
        {
            if (t.W > dw || t.H > dh) return null;
            int maxX = dw - t.W;
            // Разрешаем шаблону уходить нижней частью за границу снятой области (за HUD):
            // должно остаться видимым не менее ~60% высоты шаблона.
            int minVisibleH = Math.Max(20, (int)Math.Round(t.H * 0.60));
            int maxY = dh - minVisibleH;
            if (maxY < 0) maxY = 0;
            int N = t.X.Length;
            const int Cands = 100;
            int[] cx = new int[Cands], cy = new int[Cands];
            float[] cr = new float[Cands];
            int count = 0, minIdx = -1;
            float minR = float.MinValue;
            int[] tx = t.X, ty = t.Y;
            float[] tv = t.V;
            int fullLastY = dh - t.H;
            for (int oy = 0; oy <= maxY; oy++)
            {
                bool clipped = oy > fullLastY;
                for (int ox = 0; ox <= maxX; ox++)
                {
                    float sum = 0f;
                    int baseRow = oy * dw + ox;
                    if (!clipped)
                    {
                        for (int i = 0; i < N; i++) sum += tv[i] * img[baseRow + ty[i] * dw + tx[i]];
                    }
                    else
                    {
                        for (int i = 0; i < N; i++)
                        {
                            int py = oy + ty[i];
                            if (py >= dh) continue;
                            sum += tv[i] * img[py * dw + ox + tx[i]];
                        }
                    }
                    if (count < Cands)
                    {
                        cx[count] = ox; cy[count] = oy; cr[count] = sum;
                        if (count == 0 || sum < minR) { minR = sum; minIdx = count; }
                        count++;
                    }
                    else if (sum > minR)
                    {
                        cx[minIdx] = ox; cy[minIdx] = oy; cr[minIdx] = sum;
                        minIdx = 0; minR = cr[0];
                        for (int k = 1; k < Cands; k++) if (cr[k] < minR) { minR = cr[k]; minIdx = k; }
                    }
                }
            }
            float bestAgg = float.MinValue;
            int bx = 0, by = 0;
            float[] tn = new float[t.Tiles.Length];
            int tileCount = t.Tiles.Length;
            int take = Math.Min(4, tileCount);
            for (int c = 0; c < count; c++)
            {
                int ox = cx[c], oy = cy[c];
                int valid = 0;
                for (int ti = 0; ti < tileCount; ti++)
                {
                    int inside;
                    float v = TileNcc(t.Tiles[ti], img, dw, dh, ox, oy, out inside);
                    tn[ti] = v;
                    if (v > -0.5f && inside * 2 >= t.Tiles[ti].X.Length) valid++;
                }
                if (valid < 4) continue;
                // Берём 4 лучшие плитки из 6: перекрытые героем/эффектом/HUD плитки не мешают.
                float agg = 0f;
                int used = 0;
                for (int k = 0; k < take; k++)
                {
                    int bi = -1; float bv = -1f;
                    for (int i = 0; i < tileCount; i++) if (tn[i] > bv) { bv = tn[i]; bi = i; }
                    if (bi < 0) break;
                    agg += bv; tn[bi] = -2f;
                    used++;
                }
                if (used < take) continue;
                agg /= take;
                if (agg > bestAgg) { bestAgg = agg; bx = ox; by = oy; }
            }
            if (bestAgg < threshold) return null;

            LotusShrineDetection d = new LotusShrineDetection();
            d.PoolKey = t.Key;
            d.ScaleKey = t.ScaleKey;
            d.Score = bestAgg;
            double invNorm = 1.0 / norm;
            d.BoxLeft = regionScreenRect.Left + (int)Math.Round((bx * K) * invNorm);
            d.BoxTop = regionScreenRect.Top + (int)Math.Round((by * K) * invNorm);
            d.BoxWidth = (int)Math.Round(t.Rw * invNorm);
            d.BoxHeight = (int)Math.Round(t.Rh * invNorm);
            d.CenterX = regionScreenRect.Left + (int)Math.Round((bx * K + t.Rw / 2.0) * invNorm);
            d.CenterY = regionScreenRect.Top + (int)Math.Round((by * K + t.Rh / 2.0) * invNorm);
            return d;
        }

        /// <summary>
        /// Найти Lotus Pool на снятой области экрана (regionScreenRect — куда она соответствует на экране).
        /// preferredScale — выученный масштаб ("std"/"alt"), чтобы при видимом шрайне не сканировать все варианты;
        /// stopAfterFirst — остановиться на первой уверенной находке (на карте виден максимум один пул).
        /// </summary>
        public static List<LotusShrineDetection> DetectRegion(Bitmap region, Rectangle regionScreenRect, int fullScreenHeight,
            double threshold = DefaultThreshold, string preferredScale = null, bool stopAfterFirst = false)
        {
            List<LotusShrineDetection> result = new List<LotusShrineDetection>();
            if (region == null) return result;
            EnsureTemplates();
            if (_templates == null || _templates.Length == 0) return result;
            double norm = fullScreenHeight > 0 ? 1080.0 / fullScreenHeight : 1.0;
            int baseW = Math.Max(16, (int)Math.Round(region.Width * norm));
            int baseH = Math.Max(16, (int)Math.Round(region.Height * norm));
            Bitmap work = region;
            Bitmap normBmp = null;
            try
            {
                if (baseW != region.Width || baseH != region.Height)
                {
                    normBmp = new Bitmap(baseW, baseH, PixelFormat.Format24bppRgb);
                    using (Graphics g = Graphics.FromImage(normBmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(region, new Rectangle(0, 0, baseW, baseH), new Rectangle(0, 0, region.Width, region.Height), GraphicsUnit.Pixel);
                    }
                    work = normBmp;
                }
                int dw = baseW / K, dh = baseH / K;
                if (dw < 16 || dh < 16) return result;
                float[] down = DownscaleGrayFromBitmap(work, dw, dh);
                float[] img = Gradient(down, dw, dh);

                // Порядок: сначала предпочтительный масштаб, затем остальные.
                List<Template> order = new List<Template>();
                if (!string.IsNullOrEmpty(preferredScale))
                {
                    for (int i = 0; i < _templates.Length; i++)
                        if (_templates[i].ScaleKey == preferredScale) order.Add(_templates[i]);
                }
                for (int i = 0; i < _templates.Length; i++)
                    if (!order.Contains(_templates[i])) order.Add(_templates[i]);

                for (int i = 0; i < order.Count; i++)
                {
                    Template t = order[i];
                    LotusShrineDetection d = FindBest(t, img, dw, dh, regionScreenRect, norm, threshold);
                    if (d == null) continue;
                    bool replaced = false;
                    for (int k = 0; k < result.Count; k++)
                    {
                        if (result[k].PoolKey == d.PoolKey)
                        {
                            if (d.Score > result[k].Score) result[k] = d;
                            replaced = true;
                            break;
                        }
                    }
                    if (!replaced) result.Add(d);
                    if (stopAfterFirst) break;
                }
            }
            catch { }
            finally { if (normBmp != null) { try { normBmp.Dispose(); } catch { } } }
            return result;
        }

        /// <summary>Найти Lotus Pool на готовом полноэкранном скриншоте (для тестов/офлайн-проверки).</summary>
        public static List<LotusShrineDetection> DetectScreenshot(Bitmap full, double threshold = DefaultThreshold)
        {
            List<LotusShrineDetection> result = new List<LotusShrineDetection>();
            if (full == null) return result;
            int top = (int)Math.Round(full.Height * 0.06);
            int bot = (int)Math.Round(full.Height * 0.81);
            int h = Math.Max(8, bot - top);
            if (h > full.Height - top) h = full.Height - top;
            Rectangle rc = new Rectangle(0, top, full.Width, h);
            try
            {
                using (Bitmap region = full.Clone(rc, PixelFormat.Format24bppRgb))
                    return DetectRegion(region, rc, full.Height, threshold);
            }
            catch { return result; }
        }
    }
}
