using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;

namespace DotaAssistant
{
    /// <summary>
    /// Чтение среднего урона героя с HUD Dota 2 (число рядом с иконкой меча):
    /// «54» или «72+7» → 54 / 79. В новых раскладках HUD (и при смене масштаба панели)
    /// число может сдвигаться по горизонтали, поэтому снимается широкая полоса HUD-строки
    /// урона (на 1080p: x≈480..840, y≈944..961), в ней ищутся группы ярких «цифровых» колонок,
    /// и Tesseract последовательно распознаёт кандидатов (первым — прошлый удачный сдвиг).
    /// </summary>
    public static class HeroDamageReader
    {
        private static double _lastGoodBandOffset = double.NaN;
        private static double _lastGoodBandRight = double.NaN;
        private static readonly object _cacheLock = new object();

        private class DamageGroup
        {
            public int X0, X1, Top, Bottom, Bright;
            public double CenterOffset;
            public double Score;
        }

        /// <summary>Полоса HUD, в которой может находиться число урона (от центра экрана и низа).</summary>
        public static Rectangle GetDamageBand(Rectangle screen)
        {
            double s = screen.Height / 1080.0;
            if (s < 0.4) s = 0.4;
            if (s > 4.0) s = 4.0;
            int w = Math.Max(160, (int)Math.Round(360 * s));
            int h = Math.Max(12, (int)Math.Round(18 * s));
            int x0 = screen.Left + screen.Width / 2 - (int)Math.Round(480 * s);
            int y0 = screen.Top + screen.Height - (int)Math.Round(136 * s);
            return new Rectangle(x0, y0, w, h);
        }

        public static int ParseDamageText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return 0;
            StringBuilder sb = new StringBuilder();
            foreach (char c in raw)
            {
                if (c >= '0' && c <= '9') sb.Append(c);
                else if (c == '+') sb.Append('+');
                else if (c == ' ' || c == '\r' || c == '\n' || c == '\t') continue;
                else return 0;
            }
            string s = sb.ToString().Trim('+');
            if (s.Length == 0 || s.Length > 12) return 0;
            string[] parts = s.Split('+');
            int sum = 0;
            foreach (string part in parts)
            {
                if (part.Length == 0) continue;
                int v;
                if (!int.TryParse(part, out v)) return 0;
                if (v <= 0 || v > 1500) return 0;
                sum += v;
                if (sum > 2000) return 0;
            }
            if (sum < 5 || sum > 1500) return 0;
            return sum;
        }

        private static List<DamageGroup> FindGroups(Bitmap band, double s)
        {
            int W = band.Width, H = band.Height;
            int[] colCount = new int[W];
            int[] colTop = new int[W];
            int[] colBottom = new int[W];
            for (int x = 0; x < W; x++) { colTop[x] = H; colBottom[x] = -1; }
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    Color c = band.GetPixel(x, y);
                    int mx = Math.Max(c.R, Math.Max(c.G, c.B));
                    if (mx < 150) continue;
                    colCount[x]++;
                    if (y < colTop[x]) colTop[x] = y;
                    if (y > colBottom[x]) colBottom[x] = y;
                }
            }
            // Яркие колонки -> пробеги -> склейка соседних глифов (внутри числа зазор ≤ ~4 px).
            List<int[]> runs = new List<int[]>();
            int st = -1;
            for (int x = 0; x <= W; x++)
            {
                bool on = x < W && colCount[x] > 0;
                if (on && st < 0) st = x;
                if (!on && st >= 0) { runs.Add(new int[] { st, x - 1 }); st = -1; }
            }
            int maxGap = Math.Max(2, (int)Math.Round(4 * s));
            List<int[]> merged = new List<int[]>();
            for (int i = 0; i < runs.Count; i++)
            {
                if (merged.Count > 0 && runs[i][0] - merged[merged.Count - 1][1] - 1 <= maxGap)
                    merged[merged.Count - 1][1] = runs[i][1];
                else merged.Add(new int[] { runs[i][0], runs[i][1] });
            }

            int minW = Math.Max(6, (int)Math.Round(10 * s));
            int maxW = Math.Max(minW + 4, (int)Math.Round(85 * s));
            int minH = Math.Max(4, (int)Math.Round(6 * s));
            int maxH = Math.Max(minH + 2, (int)Math.Round(16 * s));
            double lastOff, lastRight;
            lock (_cacheLock) { lastOff = _lastGoodBandOffset; lastRight = _lastGoodBandRight; }
            List<DamageGroup> groups = new List<DamageGroup>();
            for (int i = 0; i < merged.Count; i++)
            {
                int x0 = merged[i][0], x1 = merged[i][1];
                int w = x1 - x0 + 1;
                if (w < minW || w > maxW) continue;
                int top = H, bottom = -1, bright = 0;
                for (int x = x0; x <= x1; x++)
                {
                    if (colCount[x] <= 0) continue;
                    if (colTop[x] < top) top = colTop[x];
                    if (colBottom[x] > bottom) bottom = colBottom[x];
                    bright += colCount[x];
                }
                int h = bottom - top + 1;
                if (top < 0 || bottom < 0 || h < minH || h > maxH) continue;
                if (bright < Math.Max(8, (int)Math.Round(10 * s * s))) continue;
                double density = bright / (double)Math.Max(1, w * h);
                // Компактная строка цифр: средняя плотность ярких пикселей, не сплошной белый блок.
                if (density < 0.08 || density > 0.72) continue;
                DamageGroup g = new DamageGroup();
                g.X0 = x0; g.X1 = x1; g.Top = top; g.Bottom = bottom; g.Bright = bright;
                g.CenterOffset = (x0 + x1) / 2.0 - W / 2.0;
                g.Score = -Math.Abs(w - 42 * s) * 0.6 - Math.Abs(h - 10 * s) * 3.0;
                // Число урона прижато к иконке меча справа: при смене разряда/бонуса («54» → «208+32»)
                // его центр смещается, а правый край остаётся на месте — поэтому основной якорь правый край.
                bool nearLastOffset = !double.IsNaN(lastOff) && Math.Abs(g.CenterOffset - lastOff) <= 6 * s;
                bool nearLastRight = !double.IsNaN(lastRight) && Math.Abs((x1 + 1) - lastRight) <= 10 * s;
                if (nearLastOffset || nearLastRight) g.Score += 1000;
                groups.Add(g);
            }
            groups.Sort(delegate(DamageGroup a, DamageGroup b) { return b.Score.CompareTo(a.Score); });
            return groups;
        }

        private static Bitmap BinarizeForOcr(Bitmap src, int threshold)
        {
            int w = src.Width, h = src.Height;
            Bitmap dst = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = src.GetPixel(x, y);
                    int mx = Math.Max(c.R, Math.Max(c.G, c.B));
                    dst.SetPixel(x, y, mx >= threshold ? Color.White : Color.Black);
                }
            }
            return dst;
        }

        private static int RecognizeCrop(Bitmap crop)
        {
            if (crop == null || crop.Width < 8 || crop.Height < 6) return 0;
            try
            {
                // Кроп уже вырезан по группе ярких цифр с фиксированными полями (без повторной обрезки,
                // чтобы не захватить соседний меч/иконку и не «поплыть» по ширине).
                int w = crop.Width * 6;
                int h = crop.Height * 6;
                using (Bitmap scaled = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(scaled))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(crop, new Rectangle(0, 0, w, h), new Rectangle(0, 0, crop.Width, crop.Height), GraphicsUnit.Pixel);
                    }
                    // Бинаризация помогает Tesseract не путать зелёный «+» с цифрой «4» в новом HUD («91+2» -> «9142»).
                    // Если по ч/б не распознали — пробуем исходный цветной кроп.
                    string text = "";
                    using (Bitmap bin = BinarizeForOcr(scaled, 140))
                        text = AppServices.Ocr.RecognizeDigits(bin);
                    int parsed = ParseDamageText(text);
                    if (parsed > 0) return parsed;
                    text = AppServices.Ocr.RecognizeDigits(scaled);
                    return ParseDamageText(text);
                }
            }
            catch { return 0; }
        }

        /// <summary>Резкое изменение урона (в 1.28+ раза) — почти всегда OCR-ошибка, а не реальный урон.</summary>
        public static bool IsSuspiciousChange(int oldDamage, int newDamage)
        {
            if (oldDamage <= 0 || newDamage <= 0) return false;
            double ratio = newDamage / (double)oldDamage;
            return ratio < 0.78 || ratio > 1.28;
        }

        private static int RecognizeBand(Bitmap band, double s, int expectedDamage)
        {
            if (band == null) return 0;
            try
            {
                List<DamageGroup> groups = FindGroups(band, s);
                double lastOff, lastRight;
                lock (_cacheLock) { lastOff = _lastGoodBandOffset; lastRight = _lastGoodBandRight; }
                List<DamageGroup> candidates = groups;
                if (groups.Count > 0 && (!double.IsNaN(lastOff) || !double.IsNaN(lastRight)))
                {
                    // Позиция числа урона уже известна: читаем только группы рядом с ней (по правому краю — он
                    // не смещается при смене ширины числа, — или по центру). Так цифры кулдаунов/зарядов на
                    // соседних иконках способностей не подменяют урон, если основное число в кадре мигнуло.
                    // Если рядом ничего нет (сменилась раскладка HUD) — ищем по всей полосе, как раньше.
                    List<DamageGroup> near = new List<DamageGroup>();
                    foreach (DamageGroup g in groups)
                    {
                        bool byCenter = !double.IsNaN(lastOff) && Math.Abs(g.CenterOffset - lastOff) <= 6 * s;
                        bool byRight = !double.IsNaN(lastRight) && Math.Abs((g.X1 + 1) - lastRight) <= 10 * s;
                        if (byCenter || byRight) near.Add(g);
                    }
                    if (near.Count > 0) candidates = near;
                }
                // Сначала пробуем группы рядом с запомненной позицией числа. Если ни одна не распозналась
                // (например, изменилась ширина/появился бонус «+N» и якорь указывает на бонус) — пробуем все
                // группы полосы, чтобы не застрять с нулевым уроном навсегда.
                int padL = Math.Max(2, (int)Math.Round(4 * s));
                int padR = Math.Max(1, (int)Math.Round(1 * s));
                int padT = Math.Max(2, (int)Math.Round(4 * s));
                int padB = Math.Max(2, (int)Math.Round(4 * s));
                List<DamageGroup> order = new List<DamageGroup>();
                if (!ReferenceEquals(candidates, groups))
                {
                    foreach (DamageGroup g in candidates) order.Add(g);
                    foreach (DamageGroup g in groups) if (!order.Contains(g)) order.Add(g);
                }
                else foreach (DamageGroup g in groups) order.Add(g);
                for (int i = 0; i < order.Count; i++)
                {
                    DamageGroup g = order[i];
                    // В новом HUD бонусный урон стоит отдельной группой через небольшой пробел: «91 +2».
                    // Расширяем кроп на соседние группы с той же высотой и зазором ≤10px, чтобы OCR прочитал
                    // всё число целиком («91+2» = 93), а не только базу или только бонус.
                    int ex0 = g.X0, ex1 = g.X1;
                    bool grew = true;
                    int guard = 0;
                    while (grew && guard++ < 6)
                    {
                        grew = false;
                        for (int j = 0; j < groups.Count; j++)
                        {
                            DamageGroup h = groups[j];
                            if (ReferenceEquals(h, g)) continue;
                            if (Math.Abs(h.Top - g.Top) > 2 || Math.Abs(h.Bottom - g.Bottom) > 2) continue;
                            if (h.X1 < ex0)
                            {
                                int gap = ex0 - h.X1 - 1;
                                if (gap >= 0 && gap <= (int)Math.Round(10 * s) && (ex1 - h.X0 + 1) <= (int)Math.Round(90 * s))
                                { ex0 = h.X0; grew = true; }
                            }
                            else if (h.X0 > ex1)
                            {
                                int gap = h.X0 - ex1 - 1;
                                if (gap >= 0 && gap <= (int)Math.Round(10 * s) && (h.X1 - ex0 + 1) <= (int)Math.Round(90 * s))
                                { ex1 = h.X1; grew = true; }
                            }
                        }
                    }
                    int x0 = Math.Max(0, ex0 - padL);
                    int y0 = Math.Max(0, g.Top - padT);
                    int x1 = Math.Min(band.Width - 1, ex1 + padR);
                    int y1 = Math.Min(band.Height - 1, g.Bottom + padB);
                    if (x1 - x0 < 8 || y1 - y0 < 5) continue;
                    int value = 0;
                    using (Bitmap crop = band.Clone(new Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1), PixelFormat.Format24bppRgb))
                        value = RecognizeCrop(crop);
                    if (value > 0)
                    {
                        // Подозрительный скачок без смены экипировки/уровня не должен сдвигать якорь:
                        // иначе одно ложное чтение «уводит» OCR на чужую группу цифр навсегда.
                        bool suspicious = expectedDamage > 0 && IsSuspiciousChange(expectedDamage, value);
                        if (!suspicious)
                        {
                            lock (_cacheLock)
                            {
                                _lastGoodBandOffset = (ex0 + ex1) / 2.0 - band.Width / 2.0;
                                _lastGoodBandRight = ex1 + 1;
                            }
                        }
                        return value;
                    }
                }
            }
            catch { }
            return 0;
        }

        /// <summary>Сбросить запомненную позицию числа урона (смена раскладки HUD / тесты).</summary>
        public static void ResetLayoutAnchor()
        {
            lock (_cacheLock) { _lastGoodBandOffset = double.NaN; _lastGoodBandRight = double.NaN; }
        }

        /// <summary>Считать урон с готового полноэкранного скриншота (для тестов/офлайн-проверки).</summary>
        public static int ReadFromScreenshot(Bitmap full)
        {
            if (full == null) return 0;
            Rectangle screen = new Rectangle(0, 0, full.Width, full.Height);
            Rectangle bandRect = GetDamageBand(screen);
            Rectangle safe = Rectangle.Intersect(screen, bandRect);
            if (safe.Width < 20 || safe.Height < 6) return 0;
            try
            {
                using (Bitmap band = full.Clone(safe, PixelFormat.Format24bppRgb))
                    return RecognizeBand(band, full.Height / 1080.0, 0);
            }
            catch { return 0; }
        }

        /// <summary>
        /// Считать полосу HUD с экрана и распознать урон. expectedDamage &gt; 0 — ожидаемый текущий урон:
        /// если OCR выдал резко другое число, якорь позиции не сдвигается (защита от «уезда» на чужую группу цифр).
        /// </summary>
        public static int CaptureAndRead(Rectangle screen, int expectedDamage = 0)
        {
            try
            {
                Rectangle rc = GetDamageBand(screen);
                rc = Rectangle.Intersect(rc, new Rectangle(screen.Left, screen.Top, Math.Max(1, screen.Width), Math.Max(1, screen.Height)));
                if (rc.Width < 20 || rc.Height < 6) return 0;
                using (Bitmap band = new Bitmap(rc.Width, rc.Height, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(band))
                        g.CopyFromScreen(rc.Left, rc.Top, 0, 0, rc.Size, CopyPixelOperation.SourceCopy);
                    return RecognizeBand(band, screen.Height / 1080.0, expectedDamage);
                }
            }
            catch { return 0; }
        }
    }
}
