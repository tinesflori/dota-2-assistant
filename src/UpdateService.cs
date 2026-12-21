using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    /// <summary>Версия и ссылки программы (используются для проверки обновлений на GitHub).</summary>
    public static class AppInfo
    {
        public const string Version = "1.34.0";
        public const string Repo = "tinesflori/dota-2-assistant";
        public const string GitHubUrl = "https://github.com/" + Repo;
        public const string ReleasesPageUrl = "https://github.com/" + Repo + "/releases/latest";

        public static string VersionLabel { get { return "v" + Version; } }
    }

    public class UpdateAsset
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public long Size { get; set; }
    }

    public class ReleaseInfo
    {
        public string Tag { get; set; }
        public string Name { get; set; }
        public string Notes { get; set; }
        public string HtmlUrl { get; set; }
        public string PublishedAt { get; set; }
        public List<UpdateAsset> Assets { get; set; }
        public UpdateAsset SetupAsset { get; set; }
        /// <summary>Лёгкое обновление: один exe (~64 МБ) вместо полного установщика (~191 МБ).</summary>
        public UpdateAsset ExeAsset { get; set; }
        /// <summary>Файл контрольных сумм SHA-256 (SHA256SUMS.txt) для проверки скачанного обновления.</summary>
        public UpdateAsset ChecksumsAsset { get; set; }

        public ReleaseInfo()
        {
            Tag = "";
            Name = "";
            Notes = "";
            HtmlUrl = "";
            PublishedAt = "";
            Assets = new List<UpdateAsset>();
        }
    }

    public class UpdateCheckResult
    {
        public bool Ok { get; set; }
        public string Error { get; set; }
        public string CurrentVersion { get; set; }
        public ReleaseInfo Latest { get; set; }
        public bool UpdateAvailable { get; set; }

        public UpdateCheckResult()
        {
            Error = "";
            CurrentVersion = "";
            Latest = null;
        }
    }

    /// <summary>
    /// Бесплатное обновление прямо из программы: проверяет последний релиз на GitHub,
    /// скачивает DotaAssistant_Setup.exe и запускает его в тихом режиме обновления.
    /// </summary>
    public static class UpdateService
    {
        public const string LatestApiUrl = "https://api.github.com/repos/" + AppInfo.Repo + "/releases/latest";
        public const string SetupAssetName = "DotaAssistant_Setup.exe";
        public const string ExeAssetName = "DotaAssistant.exe";
        public const string ChecksumsAssetName = "SHA256SUMS.txt";
        public const string DefaultDownloadUrl = "https://github.com/" + AppInfo.Repo + "/releases/latest/download/" + SetupAssetName;
        public const string DefaultExeDownloadUrl = "https://github.com/" + AppInfo.Repo + "/releases/latest/download/" + ExeAssetName;
        public const string ApplyUpdateArg = "--apply-update";

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
            return "";
        }

        /// <summary>Приводит «v1.5.0» / «1.5.0» к «1.5.0».</summary>
        public static string NormalizeVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return "0";
            string s = v.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int cut = s.IndexOfAny(new char[] { '-', '+', ' ' });
            if (cut >= 0) s = s.Substring(0, cut);
            return s.Length == 0 ? "0" : s;
        }

        /// <summary>Сравнение версий по числовым частям: больше 0 — версия a новее b, меньше 0 — старее, 0 — равны.</summary>
        public static int CompareVersions(string a, string b)
        {
            string[] pa = NormalizeVersion(a).Split('.');
            string[] pb = NormalizeVersion(b).Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int va = 0, vb = 0;
                if (i < pa.Length) int.TryParse(pa[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out va);
                if (i < pb.Length) int.TryParse(pb[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out vb);
                if (va != vb) return va > vb ? 1 : -1;
            }
            return 0;
        }

        public static bool IsNewer(string latest, string current)
        {
            return CompareVersions(latest, current) > 0;
        }

        /// <summary>Разбирает JSON ответа GitHub API /releases/latest.</summary>
        public static ReleaseInfo ParseLatest(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            JavaScriptSerializer ser = new JavaScriptSerializer();
            try { ser.MaxJsonLength = 8 * 1024 * 1024; } catch { }
            Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(json);
            if (root == null) return null;
            ReleaseInfo r = new ReleaseInfo();
            r.Tag = Str(root, "tag_name").Trim();
            r.Name = Str(root, "name");
            r.Notes = Str(root, "body");
            r.HtmlUrl = Str(root, "html_url");
            r.PublishedAt = Str(root, "published_at");
            if (r.Tag.Length == 0) return null;
            object assetsObj;
            IEnumerable arr = null;
            if (root.TryGetValue("assets", out assetsObj) && !(assetsObj is string))
            {
                arr = assetsObj as IEnumerable;
            }
            if (arr != null)
            {
                foreach (object a in arr)
                {
                    Dictionary<string, object> ad = a as Dictionary<string, object>;
                    if (ad == null) continue;
                    UpdateAsset ua = new UpdateAsset();
                    ua.Name = Str(ad, "name");
                    ua.Url = Str(ad, "browser_download_url");
                    object so;
                    if (ad.TryGetValue("size", out so) && so != null)
                    {
                        long sz;
                        if (long.TryParse(Convert.ToString(so, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out sz)) ua.Size = sz;
                    }
                    r.Assets.Add(ua);
                    if (string.Equals(ua.Name, SetupAssetName, StringComparison.OrdinalIgnoreCase) && ua.Url.Length > 0) r.SetupAsset = ua;
                    if (string.Equals(ua.Name, ExeAssetName, StringComparison.OrdinalIgnoreCase) && ua.Url.Length > 0) r.ExeAsset = ua;
                    if (string.Equals(ua.Name, ChecksumsAssetName, StringComparison.OrdinalIgnoreCase) && ua.Url.Length > 0) r.ChecksumsAsset = ua;
                }
            }
            return r;
        }

        /// <summary>
        /// Резервная проверка без GitHub API (если API вернул 403/лимит запросов): читает редирект
        /// /releases/latest → /releases/tag/vX.Y.Z. Описание изменений и размер в этом режиме неизвестны.
        /// </summary>
        private static ReleaseInfo TryCheckViaRedirect(int timeoutMs)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://github.com/" + AppInfo.Repo + "/releases/latest");
                req.UserAgent = "DotaAssistant/" + AppInfo.Version;
                req.AllowAutoRedirect = false;
                req.Timeout = Math.Max(4000, timeoutMs);
                req.ReadWriteTimeout = Math.Max(4000, timeoutMs);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    string loc = resp.Headers["Location"] ?? "";
                    int idx = loc.LastIndexOf("/tag/", StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) return null;
                    string tag = Uri.UnescapeDataString(loc.Substring(idx + 5)).Trim('/', ' ');
                    int q = tag.IndexOf('?');
                    if (q >= 0) tag = tag.Substring(0, q);
                    if (tag.Length == 0) return null;
                    ReleaseInfo r = new ReleaseInfo();
                    r.Tag = tag;
                    r.Name = "Dota 2 Assistant " + tag;
                    r.HtmlUrl = loc.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? loc : ("https://github.com" + (loc.StartsWith("/") ? "" : "/") + loc);
                    r.Notes = "";
                    return r;
                }
            }
            catch { return null; }
        }

        /// <summary>Проверяет последний релиз на GitHub (без ключей и токенов).</summary>
        public static UpdateCheckResult CheckLatest(string currentVersion, int timeoutMs)
        {
            if (timeoutMs < 3000) timeoutMs = 12000;
            UpdateCheckResult res = new UpdateCheckResult();
            res.CurrentVersion = string.IsNullOrEmpty(currentVersion) ? AppInfo.Version : currentVersion;
            string lastErr = "";
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
                    using (WebClientEx wc = new WebClientEx())
                    {
                        wc.TimeoutMs = timeoutMs;
                        wc.Encoding = System.Text.Encoding.UTF8;
                        wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant/" + AppInfo.Version;
                        wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                        wc.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                        string json = wc.DownloadString(LatestApiUrl + "?t=" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                        ReleaseInfo latest = ParseLatest(json);
                        if (latest == null) throw new Exception("Пустой ответ GitHub.");
                        res.Ok = true;
                        res.Error = "";
                        res.Latest = latest;
                        res.UpdateAvailable = IsNewer(latest.Tag, res.CurrentVersion);
                        return res;
                    }
                }
                catch (Exception ex)
                {
                    lastErr = ex.Message;
                    Thread.Sleep(700 * (attempt + 1));
                }
            }
            // Если GitHub API вернул ошибку/лимит запросов — пробуем узнать последнюю версию по редиректу страницы релизов.
            ReleaseInfo fallback = TryCheckViaRedirect(timeoutMs);
            if (fallback != null)
            {
                res.Ok = true;
                res.Error = "";
                res.Latest = fallback;
                res.UpdateAvailable = IsNewer(fallback.Tag, res.CurrentVersion);
                return res;
            }
            res.Ok = false;
            res.Error = lastErr;
            return res;
        }

        public static UpdateCheckResult CheckLatest(string currentVersion)
        {
            return CheckLatest(currentVersion, 12000);
        }

        /// <summary>
        /// Скачивает установщик последнего релиза во временную папку (с докачкой и повторами).
        /// Возвращает путь к DotaAssistant_Setup.exe или null при ошибке/отмене.
        /// </summary>
        public static string DownloadSetupFile(ReleaseInfo latest, Action<long, long> progress, Func<bool> isCancelled, out string error)
        {
            UpdateAsset asset = latest != null ? latest.SetupAsset : null;
            string tag = latest != null ? (latest.Tag ?? "") : "";
            Dictionary<string, string> checksums = null;
            if (isCancelled == null || !isCancelled()) checksums = FetchReleaseChecksums(latest);
            return DownloadAssetFile(SetupAssetName, DefaultDownloadUrl, asset, tag, progress, isCancelled, checksums, out error);
        }

        /// <summary>
        /// Скачивает лёгкий файл обновления DotaAssistant.exe (~64 МБ) — без полного установщика.
        /// Если у релиза есть SHA256SUMS.txt — проверяет контрольную сумму скачанного файла.
        /// </summary>
        public static string DownloadExeFile(ReleaseInfo latest, Action<long, long> progress, Func<bool> isCancelled, out string error)
        {
            UpdateAsset asset = latest != null ? latest.ExeAsset : null;
            string tag = latest != null ? (latest.Tag ?? "") : "";
            Dictionary<string, string> checksums = null;
            if (isCancelled == null || !isCancelled()) checksums = FetchReleaseChecksums(latest);
            return DownloadAssetFile(ExeAssetName, DefaultExeDownloadUrl, asset, tag, progress, isCancelled, checksums, out error);
        }

        /// <summary>Можно ли обновляться лёгким путём (в релизе есть ассет DotaAssistant.exe).</summary>
        public static bool CanUseExeUpdate(ReleaseInfo latest)
        {
            return latest != null && latest.ExeAsset != null && !string.IsNullOrEmpty(latest.ExeAsset.Url);
        }

        /// <summary>Разбирает SHA256SUMS.txt: строки «&lt;64 hex&gt;  &lt;имя файла&gt;»; # и пустые строки игнорируются.</summary>
        public static Dictionary<string, string> ParseChecksums(string text)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return map;
            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = (raw ?? "").Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int sp = line.IndexOfAny(new char[] { ' ', '\t' });
                if (sp <= 0) continue;
                string hex = line.Substring(0, sp).Trim().ToLowerInvariant();
                string name = line.Substring(sp + 1).Trim();
                if (name.StartsWith("*")) name = name.Substring(1);
                int slash = name.LastIndexOfAny(new char[] { '/', '\\' });
                if (slash >= 0) name = name.Substring(slash + 1);
                if (hex.Length != 64 || name.Length == 0) continue;
                bool okHex = true;
                foreach (char ch in hex) if (!((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f'))) { okHex = false; break; }
                if (!okHex) continue;
                map[name] = hex;
            }
            return map;
        }

        public static string ComputeSha256Hex(string path)
        {
            try
            {
                using (SHA256 sha = SHA256.Create())
                using (FileStream fs = File.OpenRead(path))
                {
                    byte[] hash = sha.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder(hash.Length * 2);
                    foreach (byte b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }

        public static bool VerifyFileSha256(string path, string expectedHex)
        {
            string exp = (expectedHex ?? "").Trim().ToLowerInvariant();
            if (exp.Length != 64 || string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            string actual = ComputeSha256Hex(path);
            return actual.Length == 64 && string.Equals(actual, exp, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Загружает SHA256SUMS.txt последнего релиза (если он есть). При ошибке возвращает null — обновление продолжится без проверки.</summary>
        public static Dictionary<string, string> FetchReleaseChecksums(ReleaseInfo latest)
        {
            if (latest == null) return null;
            try
            {
                string url = latest.ChecksumsAsset != null && !string.IsNullOrEmpty(latest.ChecksumsAsset.Url) ? latest.ChecksumsAsset.Url : "";
                if (url.Length == 0 && !string.IsNullOrEmpty(latest.Tag))
                    url = "https://github.com/" + AppInfo.Repo + "/releases/download/" + latest.Tag + "/" + ChecksumsAssetName;
                if (url.Length == 0) return null;
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
                using (WebClientEx wc = new WebClientEx())
                {
                    wc.TimeoutMs = 8000;
                    wc.Encoding = Encoding.UTF8;
                    wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant/" + AppInfo.Version;
                    string text = wc.DownloadString(url);
                    Dictionary<string, string> map = ParseChecksums(text);
                    return map.Count > 0 ? map : null;
                }
            }
            catch { return null; }
        }

        private static string ShortHash(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return "?";
            return hex.Length > 12 ? hex.Substring(0, 12) + "…" : hex;
        }

        /// <summary>Проверяет скачанный файл по карте SHA256SUMS (если для него есть запись).</summary>
        public static bool VerifyDownloadedChecksum(string path, string assetName, Dictionary<string, string> checksums, out string error)
        {
            error = "";
            if (checksums == null || checksums.Count == 0) return true;
            string expected;
            if (!checksums.TryGetValue(assetName ?? "", out expected) || string.IsNullOrEmpty(expected)) return true;
            string actual = ComputeSha256Hex(path);
            if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return true;
            error = "Контрольная сумма " + assetName + " не совпадает (ожидалось " + ShortHash(expected) + ", получено " + ShortHash(actual) + "). Файл удалён — попробуй скачать ещё раз.";
            return false;
        }

        private static string DownloadAssetFile(string assetName, string defaultUrl, UpdateAsset asset, string tag,
            Action<long, long> progress, Func<bool> isCancelled, Dictionary<string, string> checksums, out string error)
        {
            error = "";
            string dir = Path.Combine(Path.GetTempPath(), "DotaAssistant_update");
            string finalPath = Path.Combine(dir, assetName);
            string partPath = finalPath + ".part";
            string tagPath = finalPath + ".tag";
            string partTagPath = partPath + ".tag";
            string url = (asset != null && !string.IsNullOrEmpty(asset.Url)) ? asset.Url : defaultUrl;
            long expected = asset != null ? asset.Size : 0;
            string lastErr = "";
            try
            {
                Directory.CreateDirectory(dir);
                if (File.Exists(finalPath))
                {
                    long fl = new FileInfo(finalPath).Length;
                    string cachedTag = "";
                    try { if (File.Exists(tagPath)) cachedTag = File.ReadAllText(tagPath).Trim(); } catch { }
                    bool sameTag = tag.Length == 0 || cachedTag == tag;
                    if (fl >= 5 * 1024 * 1024 && (expected <= 0 || fl == expected) && sameTag)
                    {
                        string csErr;
                        if (VerifyDownloadedChecksum(finalPath, assetName, checksums, out csErr))
                        {
                            if (progress != null) { try { progress(fl, expected > 0 ? expected : fl); } catch { } }
                            return finalPath;
                        }
                        try { File.Delete(finalPath); } catch { }
                        try { if (File.Exists(tagPath)) File.Delete(tagPath); } catch { }
                    }
                    else
                    {
                        try { File.Delete(finalPath); } catch { }
                        try { if (File.Exists(tagPath)) File.Delete(tagPath); } catch { }
                    }
                }
                else
                {
                    try { if (File.Exists(tagPath)) File.Delete(tagPath); } catch { }
                }
                // Частично скачанный файл можно продолжать (докачивать) только если он от того же тега релиза;
                // иначе старый .part от прошлой версии испортит новый установщик.
                if (File.Exists(partPath))
                {
                    string partTag = "";
                    try { if (File.Exists(partTagPath)) partTag = File.ReadAllText(partTagPath).Trim(); } catch { }
                    bool samePartTag = tag.Length == 0 || partTag == tag;
                    long pl = new FileInfo(partPath).Length;
                    if (!samePartTag || (expected > 0 && pl > expected)) { try { File.Delete(partPath); } catch { } }
                }
                else
                {
                    try { if (File.Exists(partTagPath)) File.Delete(partTagPath); } catch { }
                }
                try { if (tag.Length > 0) File.WriteAllText(partTagPath, tag, System.Text.Encoding.UTF8); } catch { }
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
                bool complete = false;
                for (int attempt = 0; attempt < 4 && !complete; attempt++)
                {
                    if (isCancelled != null && isCancelled()) { error = "Загрузка отменена."; return null; }
                    try
                    {
                        long have = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
                        if (expected > 0 && have > expected) { try { File.Delete(partPath); } catch { } have = 0; }
                        if (expected > 0 && have == expected)
                        {
                            complete = true;
                            break;
                        }
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                        req.UserAgent = "DotaAssistant/" + AppInfo.Version;
                        req.Timeout = 30000;
                        req.ReadWriteTimeout = 60000;
                        req.AllowAutoRedirect = true;
                        if (have > 0) req.AddRange(have);
                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        {
                            long total = expected;
                            if (resp.ContentLength > 0) total = resp.StatusCode == HttpStatusCode.PartialContent ? have + resp.ContentLength : resp.ContentLength;
                            if (have > 0 && resp.StatusCode != HttpStatusCode.PartialContent)
                            {
                                have = 0;
                                total = resp.ContentLength > 0 ? resp.ContentLength : expected;
                            }
                            using (Stream rs = resp.GetResponseStream())
                            using (FileStream fs = new FileStream(partPath, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                byte[] buf = new byte[65536];
                                int n;
                                long done = have;
                                if (progress != null) { try { progress(done, total); } catch { } }
                                while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (isCancelled != null && isCancelled()) { error = "Загрузка отменена."; return null; }
                                    fs.Write(buf, 0, n);
                                    done += n;
                                    if (progress != null) { try { progress(done, total); } catch { } }
                                }
                                if (total <= 0) total = done;
                                if (progress != null) { try { progress(done, total); } catch { } }
                            }
                        }
                        long got = new FileInfo(partPath).Length;
                        if (expected > 0 && got != expected) throw new Exception("Размер скачанного файла не совпадает: " + got + " из " + expected + " байт.");
                        if (got < 5 * 1024 * 1024) throw new Exception("Скачанный файл обновления слишком маленький (" + got + " байт).");
                        complete = true;
                    }
                    catch (Exception ex)
                    {
                        lastErr = ex.Message;
                        if (isCancelled != null && isCancelled()) { error = "Загрузка отменена."; return null; }
                        if (attempt < 3) Thread.Sleep(1500 * (attempt + 1));
                    }
                }
                if (!complete)
                {
                    error = "Не удалось скачать файл обновления: " + lastErr;
                    return null;
                }
                try
                {
                    if (File.Exists(finalPath)) File.Delete(finalPath);
                    File.Move(partPath, finalPath);
                }
                catch
                {
                    File.Copy(partPath, finalPath, true);
                }
                try { if (File.Exists(partTagPath)) File.Delete(partTagPath); } catch { }
                try { if (tag.Length > 0) File.WriteAllText(tagPath, tag, System.Text.Encoding.UTF8); } catch { }
                string csError;
                if (!VerifyDownloadedChecksum(finalPath, assetName, checksums, out csError))
                {
                    try { File.Delete(finalPath); } catch { }
                    try { if (File.Exists(tagPath)) File.Delete(tagPath); } catch { }
                    error = csError;
                    return null;
                }
                long finalLen = new FileInfo(finalPath).Length;
                if (progress != null) { try { progress(finalLen, expected > 0 ? expected : finalLen); } catch { } }
                return finalPath;
            }
            catch (Exception ex)
            {
                error = "Не удалось скачать файл обновления: " + ex.Message;
                return null;
            }
        }

        /// <summary>
        /// Запускает скачанный установщик в режиме обновления: тихая установка в ту же папку,
        /// без ярлыка, с ожиданием закрытия текущей программы и последующим её запуском.
        /// </summary>
        public static bool LaunchInstaller(string setupExe, string targetDir, int waitPid, out string error)
        {
            error = "";
            try
            {
                if (string.IsNullOrEmpty(setupExe) || !File.Exists(setupExe)) throw new Exception("Файл установщика не найден: " + setupExe);
                ProcessStartInfo psi = new ProcessStartInfo(setupExe);
                psi.WorkingDirectory = Path.GetDirectoryName(setupExe);
                psi.Arguments = "/dir=\"" + targetDir.TrimEnd('\\') + "\" /auto /noai /noshortcut /autoclose /waitpid=" + waitPid;
                psi.UseShellExecute = false;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>Можно ли установить обновление автоматически (настройка вкл, не демо, Dota 2 не запущена, этот тег ещё не пробовали).</summary>
        public static bool ShouldAutoApply(bool settingEnabled, bool demo, bool updateAvailable, string tag, bool dotaRunning, string lastAutoTag)
        {
            if (!settingEnabled || demo || !updateAvailable) return false;
            if (string.IsNullOrEmpty(tag)) return false;
            if (dotaRunning) return false; // не перезапускаем помощник прямо во время игры
            return !string.Equals(tag, lastAutoTag ?? "", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Аргументы для лёгкого самообновления: --apply-update &lt;pid&gt; "&lt;target exe&gt;".</summary>
        public static string BuildApplyUpdateArgs(int waitPid, string targetExe)
        {
            return ApplyUpdateArg + " " + waitPid.ToString(CultureInfo.InvariantCulture) + " \"" + (targetExe ?? "").Replace("\"", "") + "\"";
        }

        public static bool TryParseApplyUpdateArgs(string[] args, out int waitPid, out string targetExe)
        {
            waitPid = 0;
            targetExe = "";
            if (args == null || args.Length < 3) return false;
            for (int i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], ApplyUpdateArg, StringComparison.OrdinalIgnoreCase)) continue;
                if (i + 2 >= args.Length) return false;
                int pid;
                if (!int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out pid) || pid < 0) return false;
                string target = (args[i + 2] ?? "").Trim().Trim('"');
                if (target.Length == 0) return false;
                waitPid = pid;
                targetExe = target;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Запускает скачанный новый DotaAssistant.exe в режиме самообновления: он дождётся закрытия
        /// текущего процесса, заменит целевой exe и снова запустит программу. Установщик не нужен.
        /// </summary>
        public static bool LaunchExeUpdate(string newExePath, string targetExePath, int waitPid, out string error)
        {
            error = "";
            try
            {
                if (string.IsNullOrEmpty(newExePath) || !File.Exists(newExePath)) throw new Exception("Файл обновления не найден: " + newExePath);
                if (string.IsNullOrEmpty(targetExePath)) throw new Exception("Не определён путь к текущей программе.");
                ProcessStartInfo psi = new ProcessStartInfo(newExePath);
                psi.WorkingDirectory = Path.GetDirectoryName(newExePath);
                psi.Arguments = BuildApplyUpdateArgs(waitPid, targetExePath);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static string CurrentExePath()
        {
            try
            {
                string p = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
            }
            catch { }
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    string f = p.MainModule != null ? p.MainModule.FileName : "";
                    if (!string.IsNullOrEmpty(f) && File.Exists(f)) return f;
                }
            }
            catch { }
            return "";
        }

        private static void AppendUpdateLog(string targetExe, string line)
        {
            try
            {
                string dir = Path.GetDirectoryName(targetExe);
                string reports = Path.Combine(dir ?? "", "reports");
                Directory.CreateDirectory(reports);
                File.AppendAllText(Path.Combine(reports, "update.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + line + Environment.NewLine,
                    new System.Text.UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>
        /// Точка входа лёгкого самообновления (вызывается в самом начале Program.Main):
        /// ждёт выхода старого процесса, заменяет целевой exe новым и запускает его.
        /// Возвращает true, если это был режим применения обновления (дальше UI не запускаем).
        /// </summary>
        public static bool TryApplyPendingUpdate(string[] args)
        {
            int waitPid;
            string targetExe;
            if (!TryParseApplyUpdateArgs(args, out waitPid, out targetExe)) return false;
            string logNote = "обновление до v" + AppInfo.Version + " применено: " + targetExe;
            try
            {
                if (waitPid > 0)
                {
                    try
                    {
                        Process old = Process.GetProcessById(waitPid);
                        if (old != null && !old.HasExited) old.WaitForExit(20000);
                    }
                    catch { }
                }
                string self = CurrentExePath();
                if (string.IsNullOrEmpty(self) || !File.Exists(self))
                {
                    logNote = "не найден скачанный exe для замены (" + targetExe + ")";
                }
                else
                {
                    string dir = Path.GetDirectoryName(targetExe);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    string tmp = targetExe + ".update";
                    Exception last = null;
                    for (int attempt = 0; attempt < 40; attempt++)
                    {
                        try
                        {
                            File.Copy(self, tmp, true);
                            if (File.Exists(targetExe))
                            {
                                try { File.Replace(tmp, targetExe, null, true); }
                                catch { File.Copy(tmp, targetExe, true); try { File.Delete(tmp); } catch { } }
                            }
                            else File.Move(tmp, targetExe);
                            last = null;
                            break;
                        }
                        catch (Exception ex)
                        {
                            last = ex;
                            Thread.Sleep(500);
                        }
                    }
                    if (last != null) logNote = "не удалось заменить exe (" + last.Message + "): " + targetExe;
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
                // Запускаем целевую программу (даже если замена не удалась — тогда стартует старая версия).
                if (File.Exists(targetExe))
                {
                    ProcessStartInfo psi = new ProcessStartInfo(targetExe);
                    psi.WorkingDirectory = Path.GetDirectoryName(targetExe);
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                }
                AppendUpdateLog(targetExe, logNote);
            }
            catch
            {
                try { if (File.Exists(targetExe)) Process.Start(new ProcessStartInfo(targetExe) { WorkingDirectory = Path.GetDirectoryName(targetExe), UseShellExecute = false }); } catch { }
                AppendUpdateLog(targetExe, logNote + " (ошибка применения)");
            }
            return true;
        }
    }
}
