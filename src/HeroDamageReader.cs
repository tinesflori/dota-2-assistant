using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;

namespace DotaAssistant
{
    /// <summary>
    /// Чтение среднего урона героя с HUD Dota 2 (число рядом с иконкой меча):
    /// «54» или «72+7» → 54 / 79. Снимаем узкий кроп области между портретом и мечом
    /// (48×28 при 1080p), затем обрезаем по ярким пикселям текста и увеличиваем в 6 раз.
    /// Tesseract запускается редко (при смене предметов/уровня и периодически, только когда рядом крипы).
    /// </summary>
    public static class HeroDamageReader
    {
        // Координаты проверены на 1920×1080 (HUD по умолчанию):
        // число урона прижато вправо к иконке меча и занимает x≈632..679, y=948..956.
        // HUD привязан к низу по центру, поэтому считаем от центра экрана и низа.
        public static Rectangle GetDamageCrop(Rectangle screen)
        {
            double s = screen.Height / 1080.0;
            if (s < 0.4) s = 0.4;
            // Область только с цифрами/плюсом: портрет слева (до x≈630) и меч справа (с x≈681) исключены.
            // Так Tesseract не сбивается на портрет при разной ширине кадра (1917–1920).
            int cw = Math.Max(24, (int)Math.Round(48 * s));
            int ch = Math.Max(14, (int)Math.Round(28 * s));
            int x0 = screen.Left + screen.Width / 2 - (int)Math.Round(328 * s);
            int y0 = screen.Top + screen.Height - (int)Math.Round(142 * s);
            return new Rectangle(x0, y0, cw, ch);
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

        private static int RecognizeCrop(Bitmap crop)
        {
            if (crop == null || crop.Width < 8 || crop.Height < 6) return 0;
            try
            {
                // Обрезаем кроп ровно по яркому тексту (+ поля 4 px): фиксированное поле вокруг
                // глифов делает распознавание устойчивым к сдвигу HUD на 1–3 px.
                int minX = crop.Width, maxX = -1, minY = crop.Height, maxY = -1;
                for (int y = 0; y < crop.Height; y++)
                {
                    for (int x = 0; x < crop.Width; x++)
                    {
                        Color c = crop.GetPixel(x, y);
                        int mx = Math.Max(c.R, Math.Max(c.G, c.B));
                        if (mx < 120) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
                if (maxX < minX || maxY < minY) return 0;

                int pad = 4;
                int bx0 = Math.Max(0, minX - pad);
                int by0 = Math.Max(0, minY - pad);
                int bx1 = Math.Min(crop.Width - 1, maxX + pad);
                int by1 = Math.Min(crop.Height - 1, maxY + pad);
                int sw = bx1 - bx0 + 1;
                int sh = by1 - by0 + 1;
                int w = sw * 6;
                int h = sh * 6;
                using (Bitmap scaled = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(scaled))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(crop, new Rectangle(0, 0, w, h), new Rectangle(bx0, by0, sw, sh), GraphicsUnit.Pixel);
                    }
                    string text = OcrService.RecognizeDigits(scaled);
                    return ParseDamageText(text);
                }
            }
            catch { return 0; }
        }

        /// <summary>Считать урон с готового полноэкранного скриншота (для тестов/офлайн-проверки).</summary>
        public static int ReadFromScreenshot(Bitmap full)
        {
            if (full == null) return 0;
            Rectangle cropRect = GetDamageCrop(new Rectangle(0, 0, full.Width, full.Height));
            Rectangle safe = Rectangle.Intersect(new Rectangle(0, 0, full.Width, full.Height), cropRect);
            if (safe.Width < 10 || safe.Height < 6) return 0;
            try
            {
                using (Bitmap crop = full.Clone(safe, PixelFormat.Format24bppRgb))
                    return RecognizeCrop(crop);
            }
            catch { return 0; }
        }

        /// <summary>Снять маленький кроп HUD с экрана и распознать урон (вызывается из фонового потока).</summary>
        public static int CaptureAndRead(Rectangle screen)
        {
            try
            {
                Rectangle rc = GetDamageCrop(screen);
                if (rc.Width < 10 || rc.Height < 6) return 0;
                using (Bitmap crop = new Bitmap(rc.Width, rc.Height, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(crop))
                        g.CopyFromScreen(rc.Left, rc.Top, 0, 0, rc.Size, CopyPixelOperation.SourceCopy);
                    return RecognizeCrop(crop);
                }
            }
            catch { return 0; }
        }
    }
}
