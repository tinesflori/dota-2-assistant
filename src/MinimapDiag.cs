using System;
using System.IO;
using System.Text;

namespace DotaAssistant
{
    /// <summary>
    /// Диагностический лог помощи по мини-карте (включается переменной окружения DOTAASSISTANT_MINIMAP_LOG=1).
    /// Пишет в cache\minimap_diag.log последние события: геометрия, результаты сканов, метки, ошибки.
    /// </summary>
    public static class MinimapDiag
    {
        private static readonly bool _enabled = Environment.GetEnvironmentVariable("DOTAASSISTANT_MINIMAP_LOG") == "1";
        private static readonly object _lock = new object();

        public static bool Enabled { get { return _enabled; } }

        public static void Log(string msg)
        {
            if (!_enabled) return;
            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.CacheDir);
                    string f = Path.Combine(AppPaths.CacheDir, "minimap_diag.log");
                    try { if (File.Exists(f) && new FileInfo(f).Length > 300000) File.Delete(f); } catch { }
                    File.AppendAllText(f, DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + "\r\n", Encoding.UTF8);
                }
                catch { }
            }
        }
    }
}
