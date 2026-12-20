using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DotaAssistant
{
    /// <summary>Пути приложения и поиск установленных Steam / Dota 2.</summary>
    public static class AppPaths
    {
        public static string Root { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }
        public static string SettingsFile { get { return Path.Combine(Root, "settings.json"); } }
        public static string RulesFile { get { return Path.Combine(Root, "rules.json"); } }
        public static string HistoryDir { get { return Path.Combine(Root, "history"); } }
        public static string ScreensDir { get { return Path.Combine(HistoryDir, "screens"); } }
        public static string ReportsDir { get { return Path.Combine(Root, "reports"); } }
        public static string CacheDir { get { return Path.Combine(Root, "cache"); } }
        public static string HeroesCache { get { return Path.Combine(Root, "heroes_cache.json"); } }
        public static string HeroesMetaFile { get { return Path.Combine(CacheDir, "heroes_meta.json"); } }
        public static string ItemsCacheFile { get { return Path.Combine(CacheDir, "items.json"); } }
        public static string BuildCacheFile(int heroId) { return Path.Combine(CacheDir, "popularity_" + heroId + ".json"); }
        public static string TesseractDir { get { return Path.Combine(Root, "tools", "tesseract"); } }
        public static string TesseractExe { get { return Path.Combine(TesseractDir, "tesseract.exe"); } }
        public static string TessdataDir { get { return Path.Combine(TesseractDir, "tessdata"); } }
        public static string IconFile { get { return Path.Combine(Root, "app.ico"); } }
        /// <summary>Локальные обучающие данные (история покупок, профиль ластхита). Никуда не выгружаются.</summary>
        public static string LearningDir { get { return Path.Combine(Root, "learning"); } }

        public static void EnsureDirs()
        {
            try { Directory.CreateDirectory(HistoryDir); } catch { }
            try { Directory.CreateDirectory(ScreensDir); } catch { }
            try { Directory.CreateDirectory(ReportsDir); } catch { }
            try { Directory.CreateDirectory(CacheDir); } catch { }
        }

        /// <summary>Подставляет пути вместо токенов вида {dota}, {steam_logs} и т.п.</summary>
        public static string ExpandTokens(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string dota = SteamLocator.GetDotaPath();
            string steam = SteamLocator.GetSteamPath();
            string s = value;
            s = s.Replace("{dota}", dota);
            s = s.Replace("{dota_game}", dota.Length > 0 ? Path.Combine(dota, "game") : "");
            s = s.Replace("{dota_logs}", dota.Length > 0 ? Path.Combine(dota, "game", "dota") : "");
            s = s.Replace("{dota_bin}", dota.Length > 0 ? Path.Combine(dota, "game", "bin", "win64") : "");
            s = s.Replace("{steam}", steam ?? "");
            s = s.Replace("{steam_logs}", steam != null ? Path.Combine(steam, "logs") : "");
            s = s.Replace("{root}", Root);
            s = s.Replace("{reports}", ReportsDir);
            s = s.Replace("{history}", HistoryDir);
            return s;
        }
    }

    public static class SteamLocator
    {
        public static string GetSteamPath()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (k != null)
                    {
                        string p = k.GetValue("SteamPath") as string;
                        if (!string.IsNullOrEmpty(p))
                        {
                            p = p.Replace('/', '\\');
                            if (Directory.Exists(p)) return Path.GetFullPath(p);
                        }
                    }
                }
            }
            catch { }
            string[] candidates = new string[] { @"C:\Program Files (x86)\Steam", @"C:\Program Files\Steam", @"D:\Steam", @"D:\SteamLibrary" };
            foreach (string c in candidates)
            {
                try { if (File.Exists(Path.Combine(c, "steam.exe"))) return c; } catch { }
            }
            return null;
        }

        public static List<string> GetLibraryFolders()
        {
            List<string> list = new List<string>();
            string steam = GetSteamPath();
            if (steam != null) AddUnique(list, steam);
            if (steam != null)
            {
                try
                {
                    string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                    if (File.Exists(vdf))
                    {
                        string txt = File.ReadAllText(vdf);
                        foreach (Match m in Regex.Matches(txt, "\"path\"\\s+\"([^\"]+)\""))
                        {
                            string p = m.Groups[1].Value.Replace("\\\\", "\\");
                            try { if (Directory.Exists(p)) AddUnique(list, Path.GetFullPath(p)); } catch { }
                        }
                    }
                }
                catch { }
            }
            return list;
        }

        private static void AddUnique(List<string> list, string path)
        {
            foreach (string s in list)
                if (string.Equals(s, path, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(path);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private static readonly object _dotaRunLock = new object();
        private static DateTime _dotaRunCheckedUtc = DateTime.MinValue;
        private static bool _dotaRunValue = false;
        private static DateTime _dotaFgCheckedUtc = DateTime.MinValue;
        private static bool _dotaFgValue = false;

        public static bool IsDotaRunning()
        {
            lock (_dotaRunLock)
            {
                DateTime now = DateTime.UtcNow;
                if (_dotaRunCheckedUtc != DateTime.MinValue && (now - _dotaRunCheckedUtc).TotalMilliseconds < 1000)
                    return _dotaRunValue;
                bool v = false;
                try { v = Process.GetProcessesByName("dota2").Length > 0; } catch { v = false; }
                _dotaRunValue = v;
                _dotaRunCheckedUtc = now;
                return v;
            }
        }

        /// <summary>Активно ли сейчас окно Dota 2 (чтобы не рисовать подсказки поверх других приложений при alt-tab).</summary>
        public static bool IsDotaForeground()
        {
            lock (_dotaRunLock)
            {
                DateTime now = DateTime.UtcNow;
                if (_dotaFgCheckedUtc != DateTime.MinValue && (now - _dotaFgCheckedUtc).TotalMilliseconds < 400)
                    return _dotaFgValue;
                bool v = false;
                try
                {
                    IntPtr h = GetForegroundWindow();
                    if (h != IntPtr.Zero)
                    {
                        uint pid = 0;
                        GetWindowThreadProcessId(h, out pid);
                        if (pid != 0)
                        {
                            using (Process p = Process.GetProcessById((int)pid))
                                v = string.Equals(p.ProcessName, "dota2", StringComparison.OrdinalIgnoreCase);
                        }
                    }
                }
                catch { v = false; }
                _dotaFgValue = v;
                _dotaFgCheckedUtc = now;
                return v;
            }
        }

        public static string GetDotaPath()
        {
            // 1) по запущенному процессу
            try
            {
                foreach (Process p in Process.GetProcessesByName("dota2"))
                {
                    try
                    {
                        string exe = p.MainModule.FileName;
                        if (!string.IsNullOrEmpty(exe))
                        {
                            DirectoryInfo d = Directory.GetParent(exe);          // win64
                            if (d != null && d.Parent != null && d.Parent.Parent != null && d.Parent.Parent.Parent != null)
                            {
                                string root = d.Parent.Parent.Parent.FullName;   // ...\dota 2 beta
                                if (Directory.Exists(Path.Combine(root, "game"))) return root;
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }

            // 2) по библиотекам Steam
            foreach (string lib in GetLibraryFolders())
            {
                try
                {
                    string root = Path.Combine(lib, "steamapps", "common", "dota 2 beta");
                    if (Directory.Exists(root)) return root;
                }
                catch { }
            }

            // 3) типичные места
            try
            {
                foreach (DriveInfo drv in DriveInfo.GetDrives())
                {
                    if (drv.DriveType != DriveType.Fixed || !drv.IsReady) continue;
                    string root = Path.Combine(drv.RootDirectory.FullName, "SteamLibrary", "steamapps", "common", "dota 2 beta");
                    if (Directory.Exists(root)) return root;
                }
            }
            catch { }
            return "";
        }
    }
}
