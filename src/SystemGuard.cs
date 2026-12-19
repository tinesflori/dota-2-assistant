using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DotaAssistant
{
    /// <summary>
    /// Защита от перегрузки ПК: следит за загрузкой CPU и доступной памятью.
    /// Когда система на пределе, фоновые тяжёлые задачи (OCR, авто-ИИ, полное сканирование мини-карты)
    /// временно пропускаются, чтобы не подвесить компьютер; событие пишется в reports\safety.log.
    /// </summary>
    public static class SystemGuard
    {
        [StructLayout(LayoutKind.Sequential)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

        private static readonly object _lock = new object();
        private static readonly object _logLock = new object();
        private static DateTime _lastCpuAt = DateTime.MinValue;
        private static ulong _lastIdle, _lastKernel, _lastUser;
        private static double _cpuPercent = 0;
        private static DateTime _lastLogAt = DateTime.MinValue;
        private static string _lastLogLabel = "";

        public static double CpuPercent { get { Sample(); return _cpuPercent; } }
        public static uint MemoryLoadPercent { get { uint l; ulong a; Mem(out l, out a); return l; } }
        public static ulong AvailablePhysMB { get { uint l; ulong a; Mem(out l, out a); return a; } }

        private static ulong ToUlong(FILETIME ft) { return ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime; }

        private static void Mem(out uint load, out ulong availMB)
        {
            load = 0; availMB = 0;
            try
            {
                MEMORYSTATUSEX m = new MEMORYSTATUSEX();
                m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(m))
                {
                    load = m.dwMemoryLoad;
                    availMB = m.ullAvailPhys / (1024UL * 1024UL);
                }
            }
            catch { }
        }

        private static void Sample()
        {
            try
            {
                lock (_lock)
                {
                    FILETIME i, k, u;
                    if (!GetSystemTimes(out i, out k, out u)) return;
                    ulong ni = ToUlong(i), nk = ToUlong(k), nu = ToUlong(u);
                    DateTime now = DateTime.UtcNow;
                    if (_lastCpuAt != DateTime.MinValue && (now - _lastCpuAt).TotalMilliseconds >= 400)
                    {
                        ulong di = ni - _lastIdle, dk = nk - _lastKernel, du = nu - _lastUser;
                        ulong total = dk + du; // kernel time includes idle
                        if (total > 0)
                        {
                            double busy = 100.0 * (double)(total - di) / (double)total;
                            if (busy < 0) busy = 0; if (busy > 100) busy = 100;
                            _cpuPercent = busy;
                        }
                        _lastCpuAt = now; _lastIdle = ni; _lastKernel = nk; _lastUser = nu;
                    }
                    else if (_lastCpuAt == DateTime.MinValue)
                    {
                        _lastCpuAt = now; _lastIdle = ni; _lastKernel = nk; _lastUser = nu;
                    }
                }
            }
            catch { }
        }

        /// <summary>Система под тяжёлой нагрузкой: CPU ≥ 90%, память ≥ 92% или свободно меньше 1.2 ГБ ОЗУ.</summary>
        public static bool IsHighLoad()
        {
            Sample();
            uint load; ulong avail;
            Mem(out load, out avail);
            double cpu = _cpuPercent;
            if (cpu >= 90.0) return true;
            if (load >= 92) return true;
            if (avail > 0 && avail < 1200) return true;
            return false;
        }

        /// <summary>Проверка для авто-задач: если система перегружена — пишет причину в reports\safety.log и возвращает true (задачу нужно пропустить).</summary>
        public static bool AutoPaused(string label)
        {
            if (!IsHighLoad()) return false;
            try
            {
                lock (_logLock)
                {
                    if (_lastLogLabel == label && (DateTime.Now - _lastLogAt).TotalSeconds < 45) return true;
                    _lastLogLabel = label; _lastLogAt = DateTime.Now;
                    uint load; ulong avail; Mem(out load, out avail);
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " пауза фоновой задачи «" + label + "»: CPU " + _cpuPercent.ToString("0") + "%, память " + load + "%, свободно " + avail + " МБ";
                    Directory.CreateDirectory(AppPaths.ReportsDir);
                    File.AppendAllText(Path.Combine(AppPaths.ReportsDir, "safety.log"), line + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { }
            return true;
        }
    }
}
