using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DotaAssistant
{
    /// <summary>
    /// Спрайт-лист героев для мини-карты Dota 2 (пиксельные иконки 32×32) и карта «id героя → позиция в листе».
    /// Скачивается один раз с GitHub (бесплатный набор bontscho/dota2-minimap-hero-sprites) в cache\minimap.
    /// </summary>
    public static class MinimapAssets
    {
        public const string SheetUrl = "https://raw.githubusercontent.com/bontscho/dota2-minimap-hero-sprites/master/assets/images/minimap_hero_sheet.png";
        public const string CssUrl = "https://raw.githubusercontent.com/bontscho/dota2-minimap-hero-sprites/master/assets/stylesheets/dota2minimapheroes.css";

        private static readonly object _lock = new object();
        private static bool _started = false;
        private static Dictionary<int, int[]> _map = null; // id -> {x,y} в листе
        private static Bitmap _sheet = null;
        private static readonly Dictionary<int, Bitmap> _iconCache = new Dictionary<int, Bitmap>();

        public static string CacheDir { get { return Path.Combine(AppPaths.CacheDir, "minimap"); } }
        public static string SheetPath { get { return Path.Combine(CacheDir, "heroes_sheet.png"); } }
        public static string CssPath { get { return Path.Combine(CacheDir, "heroes.css"); } }

        public static bool FilesPresent
        {
            get
            {
                try { return File.Exists(SheetPath) && new FileInfo(SheetPath).Length > 50000 && File.Exists(CssPath) && new FileInfo(CssPath).Length > 5000; }
                catch { return false; }
            }
        }

        public static void EnsureAllAsync()
        {
            lock (_lock)
            {
                if (_started) return;
                _started = true;
            }
            ThreadPool.QueueUserWorkItem(delegate { DownloadMissing(); });
        }

        private static void DownloadMissing()
        {
            try { Directory.CreateDirectory(CacheDir); } catch { }
            if (!File.Exists(SheetPath) || new FileInfo(SheetPath).Length < 50000) Download(SheetUrl, SheetPath);
            if (!File.Exists(CssPath) || new FileInfo(CssPath).Length < 5000) Download(CssUrl, CssPath);
        }

        private static void Download(string url, string dest)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using (OllamaWebClient wc = new OllamaWebClient())
                    {
                        wc.TimeoutMs = 15000;
                        wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant";
                        byte[] data = wc.DownloadData(url);
                        if (data != null && data.Length > 200)
                        {
                            string tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
                            File.WriteAllBytes(tmp, data);
                            try { if (File.Exists(dest)) File.Delete(dest); File.Move(tmp, dest); }
                            catch { try { File.Copy(tmp, dest, true); File.Delete(tmp); } catch { } }
                            return;
                        }
                    }
                }
                catch { }
                try { Thread.Sleep(1000 * (attempt + 1)); } catch { }
            }
        }

        private static void EnsureLoaded()
        {
            if (_map != null && _sheet != null) return;
            lock (_lock)
            {
                if (_map != null && _sheet != null) return;
                try
                {
                    if (FilesPresent)
                    {
                        Dictionary<int, int[]> map = new Dictionary<int, int[]>();
                        string css = File.ReadAllText(CssPath, Encoding.UTF8);
                        foreach (Match b in Regex.Matches(css, "([^{}]+)\\{([^}]+)\\}", RegexOptions.Singleline))
                        {
                            string sel = b.Groups[1].Value, body = b.Groups[2].Value;
                            Match hm = Regex.Match(sel, "\\.d2mh\\.hero-(\\d+)");
                            Match pm = Regex.Match(body, "background-position:\\s*-(\\d+)px\\s+-(\\d+)px");
                            if (hm.Success && pm.Success)
                            {
                                int id, x, y;
                                if (int.TryParse(hm.Groups[1].Value, out id) && int.TryParse(pm.Groups[1].Value, out x) && int.TryParse(pm.Groups[2].Value, out y))
                                    map[id] = new int[] { x, y };
                            }
                        }
                        using (FileStream fs = new FileStream(SheetPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (Image img = Image.FromStream(fs))
                            _sheet = new Bitmap(img);
                        _map = map;
                    }
                }
                catch { }
            }
        }

        public static bool IsReady { get { EnsureLoaded(); return _map != null && _sheet != null && _map.Count > 0; } }

        public static bool TryGetIconRect(int heroId, out int x, out int y)
        {
            x = 0; y = 0;
            EnsureLoaded();
            if (_map == null) return false;
            int[] pos;
            if (!_map.TryGetValue(heroId, out pos)) return false;
            x = pos[0]; y = pos[1];
            return true;
        }

        public static bool HasIcon(int heroId)
        {
            int x, y;
            return TryGetIconRect(heroId, out x, out y);
        }

        /// <summary>Все id героев, для которых в спрайт-листе есть иконка мини-карты (отсортировано).</summary>
        public static List<int> GetHeroIds()
        {
            EnsureLoaded();
            List<int> ids = new List<int>();
            if (_map != null) ids.AddRange(_map.Keys);
            ids.Sort();
            return ids;
        }

        public static Bitmap SheetBitmap { get { EnsureLoaded(); return _sheet; } }

        public static Bitmap GetIconBitmap(int heroId)
        {
            EnsureLoaded();
            if (_sheet == null || _map == null) return null;
            lock (_lock)
            {
                Bitmap cached;
                if (_iconCache.TryGetValue(heroId, out cached)) return cached;
                int[] pos;
                if (!_map.TryGetValue(heroId, out pos)) return null;
                try
                {
                    Rectangle r = new Rectangle(pos[0], pos[1], 32, 32);
                    if (r.Right > _sheet.Width || r.Bottom > _sheet.Height) return null;
                    Bitmap bmp = _sheet.Clone(r, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    _iconCache[heroId] = bmp;
                    return bmp;
                }
                catch { return null; }
            }
        }
    }
}
