using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DotaAssistant
{
    /// <summary>Сбор технической информации о ПК, Steam и Dota 2 для отчёта.</summary>
    public static class Diagnostics
    {
        public static string Collect()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== ДИАГНОСТИКА DOTA 2 ПОМОЩНИК ===");
            sb.AppendLine("Дата сбора: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"));
            sb.AppendLine();

            Section(sb, "Система", CollectSystem);
            Section(sb, "Процессы", CollectProcesses);
            Section(sb, "Установка Dota 2 и Steam", CollectDota);
            Section(sb, "Сеть", CollectNetwork);
            Section(sb, "Ошибки в логах Steam (последние строки)", CollectSteamLogs);
            Section(sb, "Visual C++ Redistributable", CollectVcRedist);
            return sb.ToString();
        }

        private static void Section(StringBuilder sb, string title, Action<StringBuilder> fill)
        {
            sb.AppendLine("--- " + title + " ---");
            try { fill(sb); }
            catch (Exception ex) { sb.AppendLine("(не удалось собрать раздел: " + ex.Message + ")"); }
            sb.AppendLine();
        }

        private static void CollectSystem(StringBuilder sb)
        {
            string caption = "", version = "", build = "", arch = "";
            double totalRamGb = 0, freeRamGb = 0;
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber, OSArchitecture, TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        caption = Str(mo["Caption"]);
                        version = Str(mo["Version"]);
                        build = Str(mo["BuildNumber"]);
                        arch = Str(mo["OSArchitecture"]);
                        try
                        {
                            totalRamGb = Convert.ToDouble(mo["TotalVisibleMemorySize"]) / 1024.0 / 1024.0;
                            freeRamGb = Convert.ToDouble(mo["FreePhysicalMemory"]) / 1024.0 / 1024.0;
                        }
                        catch { }
                        break;
                    }
                }
            }
            catch { }
            sb.AppendLine("ОС: " + caption + " " + version + " (сборка " + build + "), " + arch);
            try
            {
                sb.AppendLine("Процессор: " + WmiFirst("SELECT Name FROM Win32_Processor", "Name").Trim());
            }
            catch { }
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, Loc.T("ОЗУ: всего {0:0.0} ГБ, свободно {1:0.0} ГБ"), totalRamGb, freeRamGb));

            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion, DriverDate, AdapterRAM FROM Win32_VideoController"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        string name = Str(mo["Name"]);
                        if (name.Length == 0) continue;
                        string drv = Str(mo["DriverVersion"]);
                        string date = "";
                        try
                        {
                            if (mo["DriverDate"] != null)
                                date = ManagementDateTimeConverter.ToDateTime(Str(mo["DriverDate"])).ToString("dd.MM.yyyy");
                        }
                        catch { }
                        // Объём памяти из WMI AdapterRAM для карт >4 ГБ определяется неверно, поэтому не выводим его
                        sb.AppendLine("Видеокарта: " + name + " | драйвер " + drv + (date.Length > 0 ? " (" + date + ")" : ""));
                    }
                }
            }
            catch { }

            try
            {
                Screen sc = Screen.PrimaryScreen;
                sb.AppendLine("Основной экран: " + sc.Bounds.Width + "x" + sc.Bounds.Height + ", всего экранов: " + Screen.AllScreens.Length);
            }
            catch { }

            try { sb.AppendLine(".NET: " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription); } catch { }
            try { sb.AppendLine("Системный .NET Framework: " + DotNetVersion()); } catch { }
            sb.AppendLine("Антивирус (SecurityCenter2): " + SafeAntivirus());
        }

        private static string DotNetVersion()
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
            {
                if (k != null)
                {
                    object rel = k.GetValue("Release");
                    if (rel != null)
                    {
                        int r = Convert.ToInt32(rel);
                        if (r >= 533320) return "4.8.1+ (" + r + ")";
                        if (r >= 528040) return "4.8 (" + r + ")";
                        if (r >= 461808) return "4.7.2 (" + r + ")";
                        if (r >= 460798) return "4.7 (" + r + ")";
                        return "4.6.x или ниже (" + r + ")";
                    }
                }
            }
            return "не определено";
        }

        private static string SafeAntivirus()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT DisplayName FROM AntivirusProduct"))
                {
                    List<string> names = new List<string>();
                    foreach (ManagementObject mo in s.Get()) names.Add(Str(mo["DisplayName"]));
                    return names.Count > 0 ? string.Join(", ", names.ToArray()) : "не обнаружен";
                }
            }
            catch { return "нет данных"; }
        }

        private static void CollectProcesses(StringBuilder sb)
        {
            sb.AppendLine("Dota 2: " + ProcessInfo("dota2"));
            sb.AppendLine("Steam: " + ProcessInfo("steam"));
        }

        private static string ProcessInfo(string name)
        {
            try
            {
                Process[] ps = Process.GetProcessesByName(name);
                if (ps.Length == 0) return "не запущена";
                StringBuilder sb = new StringBuilder();
                sb.Append("запущена (PID " + ps[0].Id);
                try { if (!string.IsNullOrEmpty(ps[0].MainModule.FileName)) sb.Append(", " + ps[0].MainModule.FileName); } catch { }
                sb.Append(")");
                return sb.ToString();
            }
            catch { return "не удалось определить"; }
        }

        private static void CollectDota(StringBuilder sb)
        {
            string steam = SteamLocator.GetSteamPath();
            string dota = SteamLocator.GetDotaPath();
            sb.AppendLine("Steam: " + (steam ?? "не найден"));
            sb.AppendLine("Dota 2: " + (dota.Length > 0 ? dota : "не найдена"));
            sb.AppendLine("Библиотеки Steam: " + string.Join("; ", SteamLocator.GetLibraryFolders().ToArray()));

            if (dota.Length > 0)
            {
                try
                {
                    DriveInfo di = new DriveInfo(Path.GetPathRoot(dota));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, Loc.T("Диск {0}: свободно {1:0.0} ГБ из {2:0.0} ГБ"), di.Name, di.AvailableFreeSpace / 1024.0 / 1024.0 / 1024.0, di.TotalSize / 1024.0 / 1024.0 / 1024.0));
                }
                catch { }

                string acf = Path.Combine(Path.GetDirectoryName(dota), "..", "appmanifest_570.acf");
                try
                {
                    if (File.Exists(acf))
                    {
                        string txt = File.ReadAllText(acf);
                        string flags = AcfValue(txt, "StateFlags");
                        string size = AcfValue(txt, "SizeOnDisk");
                        string lastUpd = AcfValue(txt, "LastUpdated");
                        string flagsText = flags;
                        if (flags == "4") flagsText = "4 (установлена полностью)";
                        else if (flags == "6") flagsText = "6 (нужно обновление)";
                        else if (flags == "2") flagsText = "2 (обновляется)";
                        double sizeGb = 0;
                        long sz;
                        if (long.TryParse(size, out sz)) sizeGb = sz / 1024.0 / 1024.0 / 1024.0;
                        string updText = lastUpd;
                        long unix;
                        if (long.TryParse(lastUpd, out unix))
                            updText = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unix).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, Loc.T("appmanifest_570.acf: StateFlags={0}, размер {1:0.0} ГБ, обновлено {2}"), flagsText, sizeGb, updText));
                    }
                    else sb.AppendLine("appmanifest_570.acf: не найден рядом с папкой игры");
                }
                catch (Exception ex) { sb.AppendLine("appmanifest_570.acf: ошибка чтения — " + ex.Message); }

                // Папка rpt (отчёты о падениях)
                try
                {
                    string rpt = Path.Combine(dota, "game", "dota", "rpt");
                    if (Directory.Exists(rpt))
                    {
                        string[] dirs = Directory.GetDirectories(rpt);
                        Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                        string last = dirs.Length > 0 ? dirs[dirs.Length - 1] : "";
                        int files = last.Length > 0 ? Directory.GetFiles(last).Length : 0;
                        sb.AppendLine("Отчёты о падениях (rpt): " + (last.Length > 0 ? Path.GetFileName(last) + ", файлов: " + files : "папок нет"));
                    }
                    else sb.AppendLine("Отчёты о падениях (rpt): папка отсутствует");
                }
                catch { }

                // Параметры запуска
                sb.AppendLine("Параметры запуска Dota 2: " + GetLaunchOptions(steam));
            }
        }

        private static string Str(object o)
        {
            return o == null ? "" : o.ToString();
        }

        private static string WmiFirst(string query, string prop)
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(query))
            {
                foreach (ManagementObject mo in s.Get()) return Str(mo[prop]);
            }
            return "";
        }

        private static string AcfValue(string txt, string key)
        {
            Match m = Regex.Match(txt, "\"" + Regex.Escape(key) + "\"\\s+\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : "";
        }

        public static string DetectActiveUserDataId()
        {
            try
            {
                string steam = SteamLocator.GetSteamPath();
                if (steam == null) return "";
                string userdata = Path.Combine(steam, "userdata");
                if (!Directory.Exists(userdata)) return "";
                string best = "";
                DateTime bestTime = DateTime.MinValue;
                foreach (string dir in Directory.GetDirectories(userdata))
                {
                    string name = Path.GetFileName(dir);
                    long tmp;
                    if (!long.TryParse(name, out tmp)) continue;
                    string lc = Path.Combine(dir, "config", "localconfig.vdf");
                    DateTime t = File.Exists(lc) ? File.GetLastWriteTime(lc) : Directory.GetLastWriteTime(dir);
                    if (t > bestTime) { bestTime = t; best = name; }
                }
                return best;
            }
            catch { return ""; }
        }

        private static string GetLaunchOptions(string steam)
        {
            try
            {
                if (steam == null) return "(Steam не найден)";
                string id = DetectActiveUserDataId();
                if (id.Length == 0) return "(активный аккаунт не определён)";
                string lc = Path.Combine(steam, "userdata", id, "config", "localconfig.vdf");
                if (!File.Exists(lc)) return "(localconfig.vdf не найден)";
                string[] lines = File.ReadAllLines(lc);
                int appsLine = -1;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (Regex.IsMatch(lines[i], "^\\s*\"apps\"\\s*$")) { appsLine = i; break; }
                }
                if (appsLine < 0) return "(блок apps не найден)";
                int app570 = -1;
                for (int i = appsLine + 1; i < lines.Length; i++)
                {
                    if (Regex.IsMatch(lines[i], "^\\s*\"570\"\\s*$")) { app570 = i; break; }
                }
                if (app570 < 0) return "(Dota 2 не запускалась из этого аккаунта)";
                for (int i = app570 + 1; i < lines.Length && i < app570 + 160; i++)
                {
                    if (Regex.IsMatch(lines[i], "^\\s*\"\\d+\"\\s*$")) break; // начался блок другого приложения
                    Match m = Regex.Match(lines[i], "^\\s*\"LaunchOptions\"\\s+\"(.*)\"\\s*$");
                    if (m.Success)
                    {
                        string v = m.Groups[1].Value.Trim();
                        return v.Length > 0 ? v : "(не заданы)";
                    }
                }
                return "(не заданы)";
            }
            catch (Exception ex) { return "(ошибка чтения: " + ex.Message + ")"; }
        }

        private static void CollectNetwork(StringBuilder sb)
        {
            sb.AppendLine("Пинг api.steampowered.com: " + PingHost("api.steampowered.com"));
            sb.AppendLine("Пинг steamcommunity.com: " + PingHost("steamcommunity.com"));
            sb.AppendLine("Пинг 8.8.8.8: " + PingHost("8.8.8.8"));
        }

        private static string PingHost(string host)
        {
            try
            {
                using (Ping ping = new Ping())
                {
                    int ok = 0, lost = 0;
                    long sum = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        try
                        {
                            PingReply r = ping.Send(host, 1500);
                            if (r != null && r.Status == IPStatus.Success) { ok++; sum += r.RoundtripTime; }
                            else lost++;
                        }
                        catch { lost++; }
                    }
                    if (ok == 0) return string.Format(CultureInfo.InvariantCulture, Loc.T("нет ответа (потери {0}%)"), lost * 100 / 3);
                    return string.Format(CultureInfo.InvariantCulture, Loc.T("средний {0} мс, потери {1}%"), sum / ok, lost * 100 / 3);
                }
            }
            catch (Exception ex) { return "ошибка проверки: " + ex.Message; }
        }

        private static void CollectSteamLogs(StringBuilder sb)
        {
            string steam = SteamLocator.GetSteamPath();
            if (steam == null) { sb.AppendLine("Steam не найден"); return; }
            string logs = Path.Combine(steam, "logs");
            if (!Directory.Exists(logs)) { sb.AppendLine("Папка логов Steam не найдена: " + logs); return; }
            string[] files = new string[] { "content_log.txt", "connection_log.txt" };
            Regex errRx = new Regex("error|fail|unable|warn|timed?\\s*out|denied|refused", RegexOptions.IgnoreCase);
            foreach (string f in files)
            {
                string path = Path.Combine(logs, f);
                if (!File.Exists(path)) { sb.AppendLine(f + ": файл не найден"); continue; }
                string tail = ReadTail(path, 120000);
                string[] lines = tail.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                List<string> errs = new List<string>();
                for (int i = lines.Length - 1; i >= 0 && errs.Count < 8; i--)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0) continue;
                    if (line.IndexOf("No Error", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (errRx.IsMatch(line))
                    {
                        if (line.Length > 260) line = line.Substring(0, 260) + "…";
                        errs.Add(line);
                    }
                }
                sb.AppendLine(f + ": " + (errs.Count == 0 ? "ошибок в последних строках не найдено" : ""));
                for (int i = errs.Count - 1; i >= 0; i--) sb.AppendLine("  " + errs[i]);
            }
        }

        private static string ReadTail(string path, int maxBytes)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    long start = Math.Max(0, len - maxBytes);
                    fs.Seek(start, SeekOrigin.Begin);
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                        return sr.ReadToEnd();
                }
            }
            catch { return ""; }
        }

        private static void CollectVcRedist(StringBuilder sb)
        {
            List<string> names = new List<string>();
            try
            {
                using (RegistryKey baseKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (baseKey != null)
                        foreach (string sub in baseKey.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey k = baseKey.OpenSubKey(sub))
                                {
                                    if (k == null) continue;
                                    string dn = Str(k.GetValue("DisplayName"));
                                    if (dn.IndexOf("Visual C++", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                        dn.IndexOf("Redistributable", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        string ver = Str(k.GetValue("DisplayVersion"));
                                        names.Add(dn + (ver.Length > 0 ? " (" + ver + ")" : ""));
                                    }
                                }
                            }
                            catch { }
                        }
                }
            }
            catch { }
            if (names.Count == 0) sb.AppendLine("Visual C++ Redistributable не найдены в реестре (это может быть причиной ошибок DLL).");
            else
            {
                names.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string n in names) sb.AppendLine("- " + n);
            }
        }
    }
}
