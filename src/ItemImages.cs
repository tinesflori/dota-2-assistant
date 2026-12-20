using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;

namespace DotaAssistant
{
    /// <summary>
    /// Картинки предметов Dota 2 (PNG со Steam CDN). Скачиваются один раз и кэшируются в cache\items_img.
    /// </summary>
    public static class ItemImages
    {
        private static readonly object _lock = new object();
        private static readonly HashSet<string> _downloading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string CacheDir { get { return Path.Combine(AppPaths.CacheDir, "items_img"); } }

        public static string PathFor(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            char[] arr = key.ToCharArray();
            for (int i = 0; i < arr.Length; i++)
            {
                char c = arr[i];
                if (!(char.IsLetterOrDigit(c) || c == '_')) arr[i] = '_';
            }
            return Path.Combine(CacheDir, new string(arr) + ".png");
        }

        /// <summary>Возвращает копию картинки из кэша или null (без сетевых запросов).</summary>
        public static Image GetCached(string key)
        {
            try
            {
                string p = PathFor(key);
                if (p.Length > 0 && File.Exists(p) && new FileInfo(p).Length > 200)
                {
                    using (FileStream fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (Image img = Image.FromStream(fs))
                    {
                        return new Bitmap(img);
                    }
                }
            }
            catch { }
            return null;
        }

        public static string IconUrl(string key, ItemInfo info)
        {
            if (info != null && !string.IsNullOrEmpty(info.Img))
            {
                string rel = info.Img;
                int q = rel.IndexOf('?');
                if (q >= 0) rel = rel.Substring(0, q);
                if (rel.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return rel;
                return "https://cdn.cloudflare.steamstatic.com" + (rel.StartsWith("/") ? rel : "/" + rel);
            }
            return "https://cdn.cloudflare.steamstatic.com/apps/dota2/images/dota_react/items/" + (key ?? "") + ".png";
        }

        /// <summary>
        /// Скачивает иконку в фоне, если её ещё нет в кэше.
        /// onReady вызывается ТОЛЬКО когда иконка реально скачана (один раз, из фонового потока);
        /// если иконка уже в кэше — ничего не вызывает (читайте её через GetCached).
        /// </summary>
        public static void EnsureAsync(string key, Action<string> onReady)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (_lock) { if (_present.Contains(key)) return; }
            string path = PathFor(key);
            if (File.Exists(path) && new FileInfo(path).Length > 200)
            {
                lock (_lock) { _present.Add(key); }
                return;
            }
            try { Directory.CreateDirectory(CacheDir); } catch { }
            lock (_lock)
            {
                if (_present.Contains(key) || _failed.Contains(key) || _downloading.Contains(key)) return;
                _downloading.Add(key);
            }
            ItemInfo info = null;
            try { info = OpenDota.FindItemByKey(key); } catch { }
            string url = IconUrl(key, info);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                bool downloaded = false;
                // до 3 попыток: Steam CDN иногда сбрасывает TLS-соединение
                for (int attempt = 0; attempt < 3 && !downloaded; attempt++)
                {
                    try
                    {
                        using (TimeoutWebClient wc = new TimeoutWebClient())
                        {
                            wc.TimeoutMs = 15000;
                            wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant";
                            byte[] data = wc.DownloadData(url);
                            if (data != null && data.Length > 200)
                            {
                                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                                File.WriteAllBytes(tmp, data);
                                try
                                {
                                    if (File.Exists(path)) File.Delete(path);
                                    File.Move(tmp, path);
                                }
                                catch
                                {
                                    try { File.Copy(tmp, path, true); File.Delete(tmp); } catch { }
                                }
                                downloaded = true;
                            }
                        }
                    }
                    catch { }
                    if (!downloaded) Thread.Sleep(attempt == 0 ? 1200 : 2500);
                }
                bool ok = false;
                try { ok = File.Exists(path) && new FileInfo(path).Length > 200; } catch { }
                if (!ok)
                {
                    lock (_lock) { _downloading.Remove(key); _failed.Add(key); }
                    return;
                }
                lock (_lock) { _downloading.Remove(key); _present.Add(key); }
                if (onReady != null) { try { onReady(key); } catch { } }
            });
        }
    }
}
