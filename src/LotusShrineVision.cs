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
    /// Шаблоны — из реальных скриншотов, встроены в exe как ресурсы; сравнение идёт по карте
    /// градиентов в уменьшенном в 8 раз кадре, по 6 плиткам на шаблон (устойчиво к перекрытию
    /// героем/полоской HP и к смене дня/ночи). Возвращает до двух находок за ~15–25 мс.
    /// </summary>
    public static class LotusShrineVision
    {
        private const int K = 8; // коэффициент уменьшения (8 px -> 1 px)
        private const double DefaultThreshold = 0.48;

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
            public int W, H;       // размер в уменьшенном виде
            public int Rw, Rh;     // размер исходного шаблона при 1080p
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
                // Шаблоны Radiant/Dire закодированы в LotusTemplatesData.cs (точки градиентов по 6 плиткам):
                // у Radiant исключены пиксели героя/полоски HP вверху кадра.
                Template rad = DecodeTemplate("radiant", "Radiant", LotusTemplatesData.Radiant);
                if (rad != null) list.Add(rad);
                Template dire = DecodeTemplate("dire", "Dire", LotusTemplatesData.Dire);
                if (dire != null) list.Add(dire);
                _templates = list.ToArray();
            }
        }

        private static Template DecodeTemplate(string key, string name, string base64)
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(base64);
                using (MemoryStream ms = new MemoryStream(bytes))
                using (BinaryReader br = new BinaryReader(ms))
                {
                    Template t = new Template();
                    t.Key = key; t.Name = name;
                    t.Rw = br.ReadInt32(); t.Rh = br.ReadInt32();
                    t.W = br.ReadInt32(); t.H = br.ReadInt32();
                    int tc = br.ReadInt32();
                    float storedMean = br.ReadSingle();
                    float storedNorm = br.ReadSingle();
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
                    // Полный набор точек: центрируем по общему среднему (как при построении шаблона).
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
                    // storedMean/storedNorm — контрольные значения исходного шаблона (не обязательны для матчинга).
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

        private static float[] DownscaleGray(float[] src, int sw, int sh, int x0, int y0, int w, int h, int k)
        {
            int dw = w / k, dh = h / k;
            float[] d = new float[dw * dh];
            for (int y = 0; y < dh; y++)
            {
                for (int x = 0; x < dw; x++)
                {
                    float s = 0f;
                    int n = 0;
                    for (int yy = 0; yy < k; yy++)
                    {
                        int sy = y0 + y * k + yy;
                        if (sy < 0 || sy >= sh) continue;
                        int ro = sy * sw;
                        for (int xx = 0; xx < k; xx++)
                        {
                            int sx = x0 + x * k + xx;
                            if (sx < 0 || sx >= sw) continue;
                            s += src[ro + sx];
                            n++;
                        }
                    }
                    d[y * dw + x] = n > 0 ? s / n : 0f;
                }
            }
            return d;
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

        private static float TileNcc(Tile tile, float[] img, int dw, int ox, int oy)
        {
            int n = tile.X.Length;
            double mean = 0;
            for (int i = 0; i < n; i++) mean += img[(oy + tile.Y[i]) * dw + ox + tile.X[i]];
            mean /= n;
            double num = 0, var = 0;
            for (int i = 0; i < n; i++)
            {
                double d = img[(oy + tile.Y[i]) * dw + ox + tile.X[i]] - mean;
                num += tile.V[i] * d;
                var += d * d;
            }
            return (float)(num / (tile.Norm * Math.Sqrt(var) + 1e-6));
        }

        private static LotusShrineDetection FindBest(Template t, float[] img, int dw, int dh,
            Rectangle regionScreenRect, double norm, double threshold)
        {
            if (t.W > dw || t.H > dh) return null;
            int maxX = dw - t.W, maxY = dh - t.H;
            int N = t.X.Length;
            const int Cands = 60;
            int[] cx = new int[Cands], cy = new int[Cands];
            float[] cr = new float[Cands];
            int count = 0, minIdx = -1;
            float minR = float.MinValue;
            int[] tx = t.X, ty = t.Y;
            float[] tv = t.V;
            for (int oy = 0; oy <= maxY; oy++)
            {
                for (int ox = 0; ox <= maxX; ox++)
                {
                    float sum = 0f;
                    int baseRow = oy * dw + ox;
                    for (int i = 0; i < N; i++) sum += tv[i] * img[baseRow + ty[i] * dw + tx[i]];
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
            int take = Math.Min(4, t.Tiles.Length);
            for (int c = 0; c < count; c++)
            {
                int ox = cx[c], oy = cy[c];
                for (int ti = 0; ti < t.Tiles.Length; ti++) tn[ti] = TileNcc(t.Tiles[ti], img, dw, ox, oy);
                // Берём 4 лучшие плитки из 6: перекрытые героем/эффектом плитки не мешают.
                float agg = 0f;
                for (int k = 0; k < take; k++)
                {
                    int bi = -1; float bv = float.MinValue;
                    for (int i = 0; i < tn.Length; i++) if (tn[i] > bv) { bv = tn[i]; bi = i; }
                    agg += bv; tn[bi] = float.MinValue;
                }
                agg /= take;
                if (agg > bestAgg) { bestAgg = agg; bx = ox; by = oy; }
            }
            if (bestAgg < threshold) return null;

            LotusShrineDetection d = new LotusShrineDetection();
            d.PoolKey = t.Key;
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

        /// <summary>Найти Lotus Pool на снятой области экрана (regionScreenRect — куда она соответствует на экране).</summary>
        public static List<LotusShrineDetection> DetectRegion(Bitmap region, Rectangle regionScreenRect, int fullScreenHeight, double threshold = DefaultThreshold)
        {
            List<LotusShrineDetection> result = new List<LotusShrineDetection>();
            if (region == null) return result;
            EnsureTemplates();
            if (_templates == null || _templates.Length == 0) return result;
            double norm = fullScreenHeight > 0 ? 1080.0 / fullScreenHeight : 1.0; // к базовому 1080p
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
                for (int i = 0; i < _templates.Length; i++)
                {
                    LotusShrineDetection d = FindBest(_templates[i], img, dw, dh, regionScreenRect, norm, threshold);
                    if (d != null) result.Add(d);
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
