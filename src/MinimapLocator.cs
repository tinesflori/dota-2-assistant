using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DotaAssistant
{
    /// <summary>
    /// Подсказки из настроек Dota 2 (Steam userdata ...\570\local\cfg\user_convars_0_slot0.vcfg):
    /// с какой стороны мини-карта (dota_minimap_position_option / dota_hud_flip), размер иконок героев
    /// (dota_minimap_hero_size, по умолчанию 600) и включён ли «Use Extra Large Minimap».
    /// Используются как запасной вариант, если визуально рамка мини-карты не распознана.
    /// </summary>
    public class MinimapConfigHints
    {
        public int Side = 0;          // -1 слева, +1 справа, 0 неизвестно
        public double HeroSize = 0;   // dota_minimap_hero_size (default 600)
        public bool ExtraLarge = false;
        public string Source = "";

        // На этом ПК при hero_size ≈ 986.9 (≈165% от дефолтных 600) и 1080p эталонные шаблоны
        // лучше всего совпадали с иконками в полный размер 34 px. Отсюда пересчёт для других настроек.
        public const double HeroSizeRef = 986.89655;

        public float IconSizeHintPx(int screenHeight)
        {
            if (HeroSize <= 1) return 0f;
            double h = screenHeight > 0 ? screenHeight / 1080.0 : 1.0;
            return (float)(34.0 * (HeroSize / HeroSizeRef) * h);
        }

        public float IconScaleHint(int screenHeight)
        {
            if (HeroSize <= 1) return 0f;
            double h = screenHeight > 0 ? screenHeight / 1080.0 : 1.0;
            return (float)((HeroSize / HeroSizeRef) * h);
        }

        private static readonly object _lock = new object();
        private static MinimapConfigHints _cached = null;
        private static DateTime _cachedAt = DateTime.MinValue;
        private static string _cachedAccount = null;

        public static MinimapConfigHints Read(string accountId)
        {
            string acc = (accountId ?? "").Trim();
            lock (_lock)
            {
                if (_cached != null && _cachedAccount == acc && (DateTime.UtcNow - _cachedAt).TotalSeconds < 5.0)
                    return _cached;
            }
            MinimapConfigHints h = ReadUncached(acc);
            lock (_lock)
            {
                _cached = h;
                _cachedAccount = acc;
                _cachedAt = DateTime.UtcNow;
            }
            return h;
        }

        private static MinimapConfigHints ReadUncached(string accountId)
        {
            MinimapConfigHints h = new MinimapConfigHints();
            try
            {
                string steam = SteamLocator.GetSteamPath();
                if (string.IsNullOrEmpty(steam)) return h;
                string ud = Path.Combine(steam, "userdata");
                if (!Directory.Exists(ud)) return h;
                string bestFile = "";
                DateTime bestTime = DateTime.MinValue;
                List<string> dirs = new List<string>();
                if (accountId.Length > 0)
                {
                    string d = Path.Combine(ud, accountId);
                    if (Directory.Exists(Path.Combine(d, "570"))) dirs.Add(d);
                }
                if (dirs.Count == 0)
                {
                    try
                    {
                        foreach (string d in Directory.GetDirectories(ud))
                            if (Directory.Exists(Path.Combine(d, "570"))) dirs.Add(d);
                    }
                    catch { }
                }
                foreach (string d in dirs)
                {
                    string cfg = Path.Combine(d, "570", "local", "cfg");
                    if (!Directory.Exists(cfg)) continue;
                    try
                    {
                        foreach (string f in Directory.GetFiles(cfg, "user_convars_0_slot*.vcfg"))
                        {
                            if (f.EndsWith("_lastclouded", StringComparison.OrdinalIgnoreCase)) continue;
                            DateTime t = File.GetLastWriteTimeUtc(f);
                            if (t > bestTime) { bestTime = t; bestFile = f; }
                        }
                    }
                    catch { }
                }
                if (bestFile.Length == 0) return h;
                string txt = File.ReadAllText(bestFile);
                h.Source = bestFile;
                Match mPos = Regex.Match(txt, "\"dota_minimap_position_option\"\\s+\"?(\\d+)", RegexOptions.IgnoreCase);
                if (mPos.Success)
                {
                    int v = 1;
                    int.TryParse(mPos.Groups[1].Value, out v);
                    h.Side = v == 0 ? -1 : 1;
                }
                if (h.Side == 0)
                {
                    Match mFlip = Regex.Match(txt, "\"dota_hud_flip\"\\s+\"?(true|false|1|0)", RegexOptions.IgnoreCase);
                    if (mFlip.Success)
                    {
                        string v = mFlip.Groups[1].Value.ToLowerInvariant();
                        h.Side = (v == "true" || v == "1") ? 1 : -1;
                    }
                }
                Match mSize = Regex.Match(txt, "\"dota_minimap_hero_size\"\\s+\"?([0-9]+(?:\\.[0-9]+)?)", RegexOptions.IgnoreCase);
                if (mSize.Success)
                {
                    double v;
                    if (double.TryParse(mSize.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 1)
                        h.HeroSize = v;
                }
                Match mXL = Regex.Match(txt, "\"dota_hud_extra_large_minimap\"\\s+\"?(\\d+)", RegexOptions.IgnoreCase);
                if (mXL.Success)
                {
                    int v = 0;
                    int.TryParse(mXL.Groups[1].Value, out v);
                    h.ExtraLarge = v != 0;
                }
            }
            catch { }
            return h;
        }
    }

    public class MinimapGeometry
    {
        public string Side = "right";
        public Rectangle Rect;       // внутренний квадрат мини-карты (координаты в переданном bitmap)
        public bool Strong = false;  // золотая/красная рамка мини-карты уверенно распознана
        public int EdgePeak = 0;
        public int OppPeak = 0;
        public int Margin = 0;
        public double Confidence = 0;
    }

    /// <summary>
    /// Автоопределение положения мини-карты на экране: слева или справа внизу, её размера (обычная /
    /// увеличенная, другое разрешение) по характерной тёплой золото-красной рамке (колонны по бокам карты).
    /// Если рамка не распознана (нестандартный HUD/перекрыто окном) — запасной вариант по настройкам Dota 2
    /// (или справа по умолчанию, как в современной Dota 2).
    /// </summary>
    public static class MinimapLocator
    {
        private static bool IsWarm(int r, int g, int b)
        {
            return r >= 45 && r * 100 >= g * 160 && r * 100 >= b * 230;
        }

        private static MinimapGeometry TrySide(byte[] data, int absStride, bool bottomUp, int W, int H, bool right, int y0, int cornerW)
        {
            MinimapGeometry geo = new MinimapGeometry();
            geo.Side = right ? "right" : "left";
            int y1 = H;
            int[] cnt = new int[cornerW];
            int peak = 0;
            for (int d = 0; d < cornerW; d++)
            {
                int x = right ? W - 1 - d : d;
                int c = 0;
                for (int y = y0; y < y1; y++)
                {
                    int row = bottomUp ? (H - 1 - y) : y;
                    int p = row * absStride + x * 3;
                    if (IsWarm(data[p + 2], data[p + 1], data[p])) c++;
                }
                cnt[d] = c;
                if (c > peak) peak = c;
            }
            geo.EdgePeak = peak;
            if (peak < (int)(H * 0.075)) return null; // нет характерной яркой рамки (например, старый/нестандартный HUD)
            int edgeZone = Math.Max(12, (int)(H * 0.05));
            int thresh = Math.Max(35, (int)(peak * 0.55));
            int lo = (int)(thresh * 0.75);
            // Ищем ближайшую к краю экрана колонну рамки.
            int eStart = -1, eEnd = -1;
            for (int d = 0; d <= Math.Min(cornerW - 1, edgeZone + 16); d++)
            {
                if (cnt[d] < thresh) continue;
                int a = d; while (a > 0 && cnt[a - 1] >= lo) a--;
                int b = d; while (b + 1 < cornerW && cnt[b + 1] >= lo) b++;
                if (a <= edgeZone + 8)
                {
                    int len = b - a + 1;
                    if (len >= 2 && len <= Math.Max(10, (int)(H * 0.08))) { eStart = a; eEnd = b; }
                }
                break;
            }
            if (eStart < 0) return null;
            int margin = eEnd + 1;
            int minMap = Math.Max(46, (int)(H * 0.11));
            int maxMap = (int)(H * 0.43);
            int dStart = margin + minMap;
            int oppStart = -1, oppPeak = 0;
            for (int d = dStart; d < cornerW - 2; d++)
            {
                if (cnt[d] < lo) continue;
                int a = d; while (a > dStart && cnt[a - 1] >= lo) a--;
                int b = d; while (b + 1 < cornerW && cnt[b + 1] >= lo) b++;
                int pk = 0; for (int k = a; k <= b; k++) if (cnt[k] > pk) pk = cnt[k];
                int len = b - a + 1;
                int mapW = a - margin;
                if (len >= 2 && len <= Math.Max(10, (int)(H * 0.08)) && pk >= (int)(peak * 0.5) && mapW >= minMap && mapW <= maxMap)
                {
                    oppStart = a;
                    oppPeak = pk;
                    break;
                }
                d = b;
            }
            if (oppStart < 0) return null;
            int wm = oppStart - margin;
            int top = H - margin - wm;
            if (wm < minMap || wm > maxMap || top < (int)(H * 0.40) || top > H - 20) return null;
            int left = right ? W - margin - wm : margin;
            geo.Rect = new Rectangle(left, top, wm, wm);
            geo.Margin = margin;
            geo.OppPeak = oppPeak;
            geo.Strong = true;
            geo.Confidence = Math.Min(1.0, (double)Math.Min(peak, oppPeak) / Math.Max(1, (int)(H * 0.20)));
            return geo;
        }

        private static MinimapGeometry Fallback(MinimapConfigHints hints, int W, int H)
        {
            MinimapGeometry g = new MinimapGeometry();
            g.Strong = false;
            bool right = !(hints != null && hints.Side == -1);
            g.Side = right ? "right" : "left";
            double xl = (hints != null && hints.ExtraLarge) ? 1.25 : 1.0;
            int wm = (int)Math.Round(H * 0.2065 * xl);
            if (wm < 64) wm = 64;
            int margin = (int)Math.Round(H * 0.0116);
            g.Margin = margin;
            g.Rect = new Rectangle(right ? W - margin - wm : margin, H - margin - wm, wm, wm);
            g.Confidence = 0;
            return g;
        }

        public static MinimapGeometry Detect(Bitmap screen, MinimapConfigHints hints)
        {
            if (screen == null) return Fallback(hints, 1920, 1080);
            int W = screen.Width, H = screen.Height;
            if (W < 64 || H < 64) return Fallback(hints, Math.Max(64, W), Math.Max(64, H));
            try
            {
                BitmapData bd = screen.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                byte[] data;
                int absStride;
                bool bottomUp;
                try
                {
                    int stride = bd.Stride;
                    bottomUp = stride < 0;
                    absStride = Math.Abs(stride);
                    data = new byte[absStride * H];
                    Marshal.Copy(bd.Scan0, data, 0, data.Length);
                }
                finally { screen.UnlockBits(bd); }
                int y0 = Math.Max(0, H - (int)(H * 0.42));
                int cornerW = Math.Min(W / 2, (int)(H * 0.50));
                MinimapGeometry right = TrySide(data, absStride, bottomUp, W, H, true, y0, cornerW);
                MinimapGeometry left = TrySide(data, absStride, bottomUp, W, H, false, y0, cornerW);
                MinimapGeometry best = null;
                if (right != null && left != null) best = right.EdgePeak >= left.EdgePeak ? right : left;
                else if (right != null) best = right;
                else if (left != null) best = left;
                if (best != null) return best;
            }
            catch { }
            return Fallback(hints, W, H);
        }
    }
}
