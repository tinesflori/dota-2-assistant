using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace DotaAssistant
{
    /// <summary>
    /// Встроенный полный набор актуальных пиксельных иконок героев для мини-карты Dota 2 (127 героев, 32×32,
    /// PNG-лист 16×8, включая Ringmaster, Marci, Primal Beast, Muerta, Kez и Largo). Данные лежат в сборке
    /// (MinimapIconsData) — распознавание работает сразу, без интернета и внешних загрузок.
    /// </summary>
    public static class MinimapAssets
    {
        public const int SourceIconSize = 32;

        private static readonly object _lock = new object();
        private static bool _loaded = false;
        private static Dictionary<int, int[]> _map = null; // id -> {x,y} левый верхний угол иконки в листе
        private static Bitmap _sheet = null;
        private static readonly Dictionary<int, Bitmap> _iconCache = new Dictionary<int, Bitmap>();

        public static string CacheDir { get { return Path.Combine(AppPaths.CacheDir, "minimap"); } }
        public static string SheetPath { get { return Path.Combine(CacheDir, "heroes_sheet.png"); } }
        public static string CssPath { get { return Path.Combine(CacheDir, "heroes.css"); } }

        /// <summary>Иконки встроены в сборку, поэтому файлы всегда «на месте».</summary>
        public static bool FilesPresent { get { return MinimapIconsData.SheetChunks != null && MinimapIconsData.SheetChunks.Length > 0; } }

        public static void EnsureAllAsync()
        {
            EnsureLoaded();
        }

        private static void EnsureLoaded()
        {
            if (_loaded && _map != null && _sheet != null) return;
            lock (_lock)
            {
                if (_loaded && _map != null && _sheet != null) return;
                try
                {
                    Dictionary<int, int[]> map = new Dictionary<int, int[]>();
                    string[] parts = (MinimapIconsData.HeroMap ?? "").Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                    int tileIndex = 0;
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string[] kv = parts[i].Split('=');
                        if (kv.Length != 2) continue;
                        int id, idx;
                        if (!int.TryParse(kv[0].Trim(), out id) || id <= 0) continue;
                        if (!int.TryParse(kv[1].Trim(), out idx) || idx < 0) idx = tileIndex;
                        int tx = (idx % MinimapIconsData.Columns) * MinimapIconsData.TileSize;
                        int ty = (idx / MinimapIconsData.Columns) * MinimapIconsData.TileSize;
                        map[id] = new int[] { tx, ty };
                        tileIndex++;
                    }
                    if (map.Count == 0) return;

                    byte[] png = Convert.FromBase64String(string.Concat(MinimapIconsData.SheetChunks));
                    Bitmap sheet;
                    using (MemoryStream ms = new MemoryStream(png))
                    using (Image img = Image.FromStream(ms))
                        sheet = new Bitmap(img);
                    _sheet = sheet;
                    _map = map;
                    _loaded = true;
                }
                catch
                {
                    _loaded = false;
                }
            }
        }

        public static bool IsReady
        {
            get
            {
                EnsureLoaded();
                return _sheet != null && _map != null && _map.Count > 0;
            }
        }

        public static int IconCount
        {
            get
            {
                EnsureLoaded();
                return _map != null ? _map.Count : 0;
            }
        }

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

        /// <summary>Все id героев, для которых есть встроенная иконка (отсортировано).</summary>
        public static List<int> GetHeroIds()
        {
            EnsureLoaded();
            List<int> ids = new List<int>();
            if (_map != null) ids.AddRange(_map.Keys);
            ids.Sort();
            return ids;
        }

        public static Bitmap SheetBitmap
        {
            get
            {
                EnsureLoaded();
                return _sheet;
            }
        }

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
                    Rectangle r = new Rectangle(pos[0], pos[1], MinimapAssets.SourceIconSize, MinimapAssets.SourceIconSize);
                    if (r.Right > _sheet.Width || r.Bottom > _sheet.Height) return null;
                    Bitmap bmp = _sheet.Clone(r, PixelFormat.Format32bppArgb);
                    _iconCache[heroId] = bmp;
                    return bmp;
                }
                catch { return null; }
            }
        }
    }
}
