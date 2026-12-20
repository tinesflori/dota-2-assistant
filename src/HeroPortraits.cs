using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;

namespace DotaAssistant
{
    /// <summary>
    /// Арт героев с бесплатного Steam CDN (256×144 PNG, как в верхней панели Dota 2) для распознавания пиков по экрану.
    /// Скачивается один раз в cache\heroes_img\{id}.png.
    /// </summary>
    public static class HeroPortraits
    {
        private static readonly object _lock = new object();
        private static bool _started = false;

        public static string CacheDir { get { return Path.Combine(AppPaths.CacheDir, "heroes_img"); } }

        public static string PathFor(int heroId)
        {
            return Path.Combine(CacheDir, heroId.ToString() + ".png");
        }

        public static int CachedCount()
        {
            try
            {
                if (!Directory.Exists(CacheDir)) return 0;
                return Directory.GetFiles(CacheDir, "*.png").Length;
            }
            catch { return 0; }
        }

        public static bool HasPortrait(int heroId)
        {
            try
            {
                string p = PathFor(heroId);
                return File.Exists(p) && new FileInfo(p).Length > 200;
            }
            catch { return false; }
        }

        /// <summary>Запускает фоновую загрузку недостающих портретов героев (один раз за запуск).</summary>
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
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
            Dictionary<int, HeroInfo> meta = null;
            try { meta = OpenDota.GetHeroesMeta(); }
            catch { }
            if (meta == null || meta.Count == 0) return;
            List<int> ids = new List<int>(meta.Keys);
            int next = -1;
            object qlock = new object();
            for (int t = 0; t < 4; t++)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    while (true)
                    {
                        int idx;
                        lock (qlock)
                        {
                            next++;
                            if (next >= ids.Count) return;
                            idx = next;
                        }
                        int id = ids[idx];
                        try { DownloadOne(id, meta[id]); } catch { }
                    }
                });
            }
        }

        private static void DownloadOne(int heroId, HeroInfo hi)
        {
            if (hi == null) return;
            string path = PathFor(heroId);
            try { if (File.Exists(path) && new FileInfo(path).Length > 200) return; } catch { }
            string npc = hi.NpcName ?? "";
            if (!npc.StartsWith("npc_dota_hero_", StringComparison.OrdinalIgnoreCase)) return;
            string shortName = npc.Substring("npc_dota_hero_".Length);
            string url = "https://cdn.cloudflare.steamstatic.com/apps/dota2/images/dota_react/heroes/" + shortName + ".png";
            bool ok = false;
            for (int attempt = 0; attempt < 2 && !ok; attempt++)
            {
                try
                {
                    using (TimeoutWebClient wc = new TimeoutWebClient())
                    {
                        wc.TimeoutMs = 12000;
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
                            ok = true;
                        }
                    }
                }
                catch { }
                if (!ok) { try { Thread.Sleep(500); } catch { } }
            }
            try { Thread.Sleep(10); } catch { }
        }

        public static Bitmap LoadBitmap(int heroId)
        {
            try
            {
                string p = PathFor(heroId);
                if (!File.Exists(p)) return null;
                using (FileStream fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (Image img = Image.FromStream(fs))
                    return new Bitmap(img);
            }
            catch { return null; }
        }
    }
}
