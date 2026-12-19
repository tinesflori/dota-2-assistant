using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;

namespace DotaAssistant
{
    /// <summary>
    /// Чтение среднего урона героя с HUD Dota 2 (число рядом с иконкой меча):
    /// «54» или «72+7» → 54 / 79. Кроп маленький (80×28 при 1080p), поэтому Tesseract
    /// запускается редко (при смене предметов/уровня и периодически, только когда рядом крипы).
    /// </summary>
    public static class HeroDamageReader
    {
        // Координаты проверены на 1920×1080 (HUD по умолчанию):
        // число урона x=642..722, y=938..966.
        // HUD привязан к низу по центру, поэтому считаем от центра экрана и низа.
        public static Rectangle GetDamageCrop(Rectangle screen)
        {
            double s = screen.Height / 1080.0;
            if (s < 0.4) s = 0.4;
            int cw = Math.Max(40, (int)Math.Round(80 * s));
            int ch = Math.Max(14, (int)Math.Round(28 * s));
            int cx = screen.Left + screen.Width / 2 - (int)Math.Round(278 * s);
            int x0 = cx - cw / 2;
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
            if (crop == null) return 0;
            try
            {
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
