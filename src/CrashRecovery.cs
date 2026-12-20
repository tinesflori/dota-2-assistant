using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace DotaAssistant
{
    /// <summary>
    /// Восстановление после сбоев: пишет подробности в error.log, при первом падении перезапускает
    /// программу, а при повторном падении за 10 минут — в «безопасном режиме» (без оверлея, OCR,
    /// ластхита и сканирования экрана). Повторное падение уже в безопасном режиме автоперезапуск
    /// не запускает (защита от бесконечного цикла).
    /// </summary>
    public static class CrashRecovery
    {
        public const string SafeModeArg = "--safe-mode";
        public const string AfterCrashArg = "--after-crash";
        public const double RepeatWindowMinutes = 10.0;
        public const string CrashEventsLogName = "crash_events.log";

        /// <summary>Текущий процесс запущен в безопасном режиме (оверлей/OCR отключены).</summary>
        public static bool SafeModeActive = false;
        /// <summary>Текущий процесс был автоматически перезапущен после сбоя.</summary>
        public static bool RestartedAfterCrash = false;

        private static int _handling = 0;

        public static bool HasArg(string[] args, string flag)
        {
            if (args == null || string.IsNullOrEmpty(flag)) return false;
            foreach (string a in args)
                if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static void Configure(string[] args)
        {
            SafeModeActive = HasArg(args, SafeModeArg);
            RestartedAfterCrash = HasArg(args, AfterCrashArg);
        }

        public static string CrashEventsPath
        {
            get { return Path.Combine(AppPaths.ReportsDir, CrashEventsLogName); }
        }

        public static int CountRecentCrashes(IEnumerable<DateTime> timesUtc, DateTime nowUtc, double windowMinutes)
        {
            int count = 0;
            if (timesUtc == null) return 0;
            double windowSec = Math.Max(0.1, windowMinutes) * 60.0;
            foreach (DateTime t in timesUtc)
            {
                DateTime u = t.Kind == DateTimeKind.Utc ? t : t.ToUniversalTime();
                double age = (nowUtc - u).TotalSeconds;
                if (age >= -5 && age <= windowSec) count++;
            }
            return count;
        }

        public static bool ShouldUseSafeModeForRestart(int crashesInWindow)
        {
            return crashesInWindow >= 2;
        }

        public static string[] BuildRestartArgs(bool safeMode, bool afterCrash)
        {
            List<string> args = new List<string>();
            if (afterCrash) args.Add(AfterCrashArg);
            if (safeMode) args.Add(SafeModeArg);
            return args.ToArray();
        }

        public static void LogError(string message)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                File.AppendAllText(Path.Combine(AppPaths.Root, "error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + (message ?? "") + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private static List<DateTime> ReadCrashTimes()
        {
            List<DateTime> list = new List<DateTime>();
            try
            {
                if (!File.Exists(CrashEventsPath)) return list;
                foreach (string raw in File.ReadAllLines(CrashEventsPath, Encoding.UTF8))
                {
                    string line = (raw ?? "").Trim();
                    if (line.Length == 0) continue;
                    int sep = line.IndexOf('|');
                    string s = sep > 0 ? line.Substring(0, sep) : line;
                    DateTime dt;
                    if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                    {
                        if (dt.Kind == DateTimeKind.Unspecified) dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
                        list.Add(dt.ToUniversalTime());
                    }
                }
            }
            catch { }
            return list;
        }

        private static void AppendCrashEvent(DateTime utc, string source, string message)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.ReportsDir);
                string m = (message ?? "").Replace("\r", " ").Replace("\n", " ");
                if (m.Length > 200) m = m.Substring(0, 200);
                File.AppendAllText(CrashEventsPath,
                    utc.ToString("o", CultureInfo.InvariantCulture) + "|" + (source ?? "") + "|" + m + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private static string QuoteArg(string a)
        {
            if (string.IsNullOrEmpty(a)) return "\"\"";
            if (a.IndexOf(' ') < 0 && a.IndexOf('"') < 0) return a;
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        private static bool LaunchRestart(string[] args)
        {
            try
            {
                string exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.WorkingDirectory = AppPaths.Root;
                psi.UseShellExecute = false;
                StringBuilder sb = new StringBuilder();
                if (args != null)
                {
                    foreach (string a in args)
                    {
                        if (sb.Length > 0) sb.Append(' ');
                        sb.Append(QuoteArg(a));
                    }
                }
                psi.Arguments = sb.ToString();
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Обработать необработанное исключение. Возвращает true, если запущен автоперезапуск
        /// (текущему процессу нужно завершиться). false — перезапуск не запускался.
        /// </summary>
        public static bool HandleCrash(Exception ex, string source)
        {
            // Обрабатываем только первое исключение (ThreadException + UnhandledException могут сработать парой).
            if (Interlocked.Exchange(ref _handling, 1) != 0) return true;
            bool started = false;
            try
            {
                string detail = ex != null ? ex.ToString() : "неизвестная ошибка";
                LogError("СБОЙ (" + (source ?? "?") + "): " + detail);
                DateTime now = DateTime.UtcNow;
                List<DateTime> times = ReadCrashTimes();
                times.Add(now);
                AppendCrashEvent(now, source, ex != null ? ex.Message : "");
                int count = CountRecentCrashes(times, now, RepeatWindowMinutes);
                if (SafeModeActive)
                {
                    LogError("Повторный сбой в безопасном режиме (" + (source ?? "?") + ", сбоев за " + ((int)RepeatWindowMinutes) + " мин: " + count + ") — автоперезапуск остановлен. Перезапусти программу вручную; настройки не изменены.");
                    return false;
                }
                bool safe = ShouldUseSafeModeForRestart(count);
                string[] args = BuildRestartArgs(safe, true);
                if (LaunchRestart(args))
                {
                    LogError((safe ? "Автоперезапуск в безопасном режиме" : "Автоперезапуск после сбоя") +
                             " (" + (source ?? "?") + ", сбоев за " + ((int)RepeatWindowMinutes) + " мин: " + count + ")");
                    started = true;
                    return true;
                }
                LogError("Не удалось автоматически перезапустить программу (" + (source ?? "?") + ").");
                return false;
            }
            catch
            {
                return started;
            }
            finally
            {
                if (!started) Interlocked.Exchange(ref _handling, 0);
            }
        }

        public static void LogSafeModeStart()
        {
            LogError("Запуск в безопасном режиме после повторного сбоя: оверлей, OCR, помощник ластхита и сканирование экрана отключены (настройки на диске не изменены).");
        }

        /// <summary>Сброс внутреннего флага обработки (только для автотеста реального перезапуска).</summary>
        public static void ResetHandlingForTests()
        {
            Interlocked.Exchange(ref _handling, 0);
        }
    }
}
