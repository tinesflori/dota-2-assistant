using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    /// <summary>Версия и ссылки программы (используются для проверки обновлений на GitHub).</summary>
    public static class AppInfo
    {
        public const string Version = "1.12.1";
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
        public const string DefaultDownloadUrl = "https://github.com/" + AppInfo.Repo + "/releases/latest/download/" + SetupAssetName;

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
            error = "";
            string dir = Path.Combine(Path.GetTempPath(), "DotaAssistant_update");
            string finalPath = Path.Combine(dir, SetupAssetName);
            string partPath = finalPath + ".part";
            string tag = latest != null ? (latest.Tag ?? "") : "";
            string tagPath = finalPath + ".tag";
            string partTagPath = partPath + ".tag";
            string url = (latest != null && latest.SetupAsset != null && !string.IsNullOrEmpty(latest.SetupAsset.Url)) ? latest.SetupAsset.Url : DefaultDownloadUrl;
            long expected = (latest != null && latest.SetupAsset != null) ? latest.SetupAsset.Size : 0;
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
                        if (progress != null) { try { progress(fl, expected > 0 ? expected : fl); } catch { } }
                        return finalPath;
                    }
                    try { File.Delete(finalPath); } catch { }
                    try { if (File.Exists(tagPath)) File.Delete(tagPath); } catch { }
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
                        if (got < 5 * 1024 * 1024) throw new Exception("Скачанный установщик слишком маленький (" + got + " байт).");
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
                    error = "Не удалось скачать установщик: " + lastErr;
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
                long finalLen = new FileInfo(finalPath).Length;
                if (progress != null) { try { progress(finalLen, expected > 0 ? expected : finalLen); } catch { } }
                return finalPath;
            }
            catch (Exception ex)
            {
                error = "Не удалось скачать установщик: " + ex.Message;
                return null;
            }
        }

        /// <summary>
        /// Запускает скачанный установщик в режиме обновления: тихая установка в ту же папку,
        /// без ИИ и ярлыка, с ожиданием закрытия текущей программы и последующим её запуском.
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
    }
}
