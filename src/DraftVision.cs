using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DotaAssistant
{
    public class DraftVisionFrame
    {
        public int[] Left = new int[5];
        public int[] Right = new int[5];
    }

    /// <summary>
    /// Быстрое распознавание пиков по верхней панели Dota 2 (для All Pick, где GSI-драфт часто пуст).
    /// Слоты портретов берутся как доли экрана (16:9), кропы сравниваются с артом героев со Steam CDN
    /// по косинусной близости (нормированная кросс-корреляция 64×40). Без ИИ и без задержек.
    /// </summary>
    public static class DraftVision
    {
        private const int DW = 64;
        private const int DH = 40;
        private const int SZ = DW * DH * 3;

        // Геометрия верхней панели (измерена на 1920×1080, доли экрана).
        private const double PORTRAIT_WIDTH = 116.0 / 1920.0;
        private const double SLOT_PITCH = 124.0 / 1920.0;
        private const double LEFT_TEAM_START = 210.0 / 1920.0;
        private const double RIGHT_TEAM_START = 1098.0 / 1920.0;
        private const double SLOT_TOP = 6.0 / 1080.0;
        private const double PORTRAIT_HEIGHT = 66.0 / 1080.0;

        // Пороги из измерений на реальных драфтах: настоящий портрет 0.78–0.92 (запас 0.35–0.63),
        // пустой слот 0.10–0.36 (запас 0.001–0.05). В сомнении — не угадываем.
        public const double MinSimilarity = 0.55;
        public const double MinMargin = 0.18;

        private class HeroRef
        {
            public int Id;
            public float[] Vec;
        }

        private static readonly object _lock = new object();
        private static List<HeroRef> _refs = null;
        private static int _refsFileCount = -1;

        private static float[] MakeDescriptor(Bitmap small)
        {
            Rectangle rect = new Rectangle(0, 0, DW, DH);
            BitmapData bd = small.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = bd.Stride;
                byte[] data = new byte[stride * DH];
                Marshal.Copy(bd.Scan0, data, 0, data.Length);
                float[] vals = new float[SZ];
                double sumR = 0, sumG = 0, sumB = 0;
                int idx = 0;
                for (int y = 0; y < DH; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < DW; x++)
                    {
                        int p = row + x * 3;
                        float b = data[p], g = data[p + 1], r = data[p + 2];
                        vals[idx++] = r; vals[idx++] = g; vals[idx++] = b;
                        sumR += r; sumG += g; sumB += b;
                    }
                }
                int pixels = DW * DH;
                float mr = (float)(sumR / pixels), mg = (float)(sumG / pixels), mb = (float)(sumB / pixels);
                double norm = 0;
                for (int i = 0; i < SZ; i += 3)
                {
                    vals[i] -= mr; vals[i + 1] -= mg; vals[i + 2] -= mb;
                    norm += vals[i] * vals[i] + vals[i + 1] * vals[i + 1] + vals[i + 2] * vals[i + 2];
                }
                norm = Math.Sqrt(norm);
                if (norm < 2.55) return null; // плоский пустой слот/фон
                float inv = (float)(1.0 / norm);
                for (int i = 0; i < SZ; i++) vals[i] *= inv;
                return vals;
            }
            finally { small.UnlockBits(bd); }
        }

        public static float[] DescriptorFromBitmap(Bitmap src, Rectangle crop)
        {
            try
            {
                Rectangle safe = Rectangle.Intersect(new Rectangle(0, 0, src.Width, src.Height), crop);
                if (safe.Width <= 1 || safe.Height <= 1) return null;
                using (Bitmap small = new Bitmap(DW, DH, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.DrawImage(src, new Rectangle(0, 0, DW, DH), safe, GraphicsUnit.Pixel);
                    }
                    return MakeDescriptor(small);
                }
            }
            catch { return null; }
        }

        public static float[] DescriptorFromBitmap(Bitmap src)
        {
            if (src == null) return null;
            return DescriptorFromBitmap(src, new Rectangle(0, 0, src.Width, src.Height));
        }

        private static void EnsureRefs()
        {
            int count = HeroPortraits.CachedCount();
            lock (_lock)
            {
                if (_refs != null && _refsFileCount == count) return;
                List<HeroRef> list = new List<HeroRef>();
                try
                {
                    if (Directory.Exists(HeroPortraits.CacheDir))
                    {
                        foreach (string file in Directory.GetFiles(HeroPortraits.CacheDir, "*.png"))
                        {
                            int id;
                            if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out id) || id <= 0) continue;
                            try
                            {
                                using (Bitmap bmp = new Bitmap(file))
                                {
                                    float[] v = DescriptorFromBitmap(bmp);
                                    if (v == null) continue;
                                    HeroRef hr = new HeroRef();
                                    hr.Id = id;
                                    hr.Vec = v;
                                    list.Add(hr);
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
                _refs = list;
                _refsFileCount = count;
            }
        }

        public static int ReferenceCount()
        {
            EnsureRefs();
            lock (_lock) { return _refs != null ? _refs.Count : 0; }
        }

        private static double Dot(float[] a, float[] b)
        {
            double sum = 0;
            for (int i = 0; i < SZ; i++) sum += a[i] * b[i];
            return sum;
        }

        public static Rectangle SlotBox(int screenWidth, int screenHeight, bool leftTeam, int index)
        {
            int portraitW = (int)Math.Round(PORTRAIT_WIDTH * screenWidth);
            double pitch = SLOT_PITCH * screenWidth;
            int portraitH = (int)Math.Round(PORTRAIT_HEIGHT * screenHeight);
            int top = (int)Math.Round(SLOT_TOP * screenHeight);
            double origin = (leftTeam ? LEFT_TEAM_START : RIGHT_TEAM_START) * screenWidth;
            int left = (int)Math.Round(origin + index * pitch);
            return new Rectangle(left, top, portraitW, portraitH);
        }

        /// <summary>Распознаёт один кроп портрета: возвращает id героя или 0, если не уверен.</summary>
        public static int IdentifyCrop(float[] v, out double bestScore, out double margin)
        {
            bestScore = 0;
            margin = 0;
            if (v == null) return 0;
            EnsureRefs();
            List<HeroRef> refs;
            lock (_lock) { refs = _refs; }
            if (refs == null || refs.Count == 0) return 0;
            double best = -2, second = -2;
            int bestId = 0;
            foreach (HeroRef r in refs)
            {
                double sim = Dot(v, r.Vec);
                if (sim > best) { second = best; best = sim; bestId = r.Id; }
                else if (sim > second) second = sim;
            }
            bestScore = best;
            margin = best - second;
            if (best >= MinSimilarity && best - second >= MinMargin) return bestId;
            return 0;
        }

        /// <summary>Один кадр: читает 5+5 слотов верхней панели (без голосования).</summary>
        public static DraftVisionFrame ReadFrame(Bitmap screen)
        {
            if (screen == null) return new DraftVisionFrame();
            return ReadFrame(screen, screen.Width, screen.Height);
        }

        /// <summary>
        /// Кадр из верхней полосы экрана: координаты слотов считаются по полному экрану (fullWidth×fullHeight),
        /// а картинка surface может быть только верхней полосой — это в разы дешевле полноэкранного скриншота.
        /// </summary>
        public static DraftVisionFrame ReadFrame(Bitmap surface, int fullWidth, int fullHeight)
        {
            DraftVisionFrame frame = new DraftVisionFrame();
            if (surface == null || fullWidth <= 0 || fullHeight <= 0) return frame;
            for (int team = 0; team < 2; team++)
            {
                bool left = team == 0;
                for (int i = 0; i < 5; i++)
                {
                    Rectangle box = SlotBox(fullWidth, fullHeight, left, i);
                    float[] v = DescriptorFromBitmap(surface, box);
                    if (v == null) continue;
                    double score, margin;
                    int id = IdentifyCrop(v, out score, out margin);
                    if (id > 0)
                    {
                        if (left) frame.Left[i] = id; else frame.Right[i] = id;
                    }
                }
            }
            return frame;
        }
    }

    /// <summary>Голосование по кадрам: слот принимается, когда один и тот же герой победил не меньше 2 раз из последних 4.</summary>
    public class DraftVisionTracker
    {
        private readonly Dictionary<string, List<int>> _votes = new Dictionary<string, List<int>>();
        private readonly int _history;
        private readonly int _votesNeeded;

        public DraftVisionTracker() : this(2, 4) { }

        public DraftVisionTracker(int votesNeeded, int history)
        {
            _votesNeeded = Math.Max(1, votesNeeded);
            _history = Math.Max(_votesNeeded, history);
        }

        public void Reset()
        {
            _votes.Clear();
        }

        private int Vote(string key, int id)
        {
            List<int> list;
            if (!_votes.TryGetValue(key, out list)) { list = new List<int>(); _votes[key] = list; }
            if (id > 0)
            {
                list.Add(id);
                if (list.Count > _history) list.RemoveAt(0);
            }
            if (list.Count == 0) return 0;
            Dictionary<int, int> counts = new Dictionary<int, int>();
            int bestId = 0, bestCount = 0;
            foreach (int x in list)
            {
                int c;
                counts.TryGetValue(x, out c);
                c++;
                counts[x] = c;
                if (c > bestCount) { bestCount = c; bestId = x; }
            }
            return bestCount >= _votesNeeded ? bestId : 0;
        }

        /// <summary>Добавляет кадр в голосование и возвращает устойчивые слоты.</summary>
        public DraftVisionFrame Vote(DraftVisionFrame frame)
        {
            DraftVisionFrame res = new DraftVisionFrame();
            if (frame == null) return res;
            for (int i = 0; i < 5; i++)
            {
                res.Left[i] = Vote("L" + i, frame.Left[i]);
                res.Right[i] = Vote("R" + i, frame.Right[i]);
            }
            return res;
        }
    }
}
