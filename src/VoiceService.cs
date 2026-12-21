using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Speech.Synthesis;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DotaAssistant
{
    /// <summary>Вариант голоса для озвучки подсказок (Piper или голос Windows SAPI).</summary>
    public class VoiceOption
    {
        public string Id;
        public string Title;
        public bool IsPiper;
        public string ModelName;
        public string SapiName;

        public override string ToString()
        {
            return Title ?? Id ?? "";
        }
    }

    /// <summary>
    /// Голосовые подсказки (офлайн, бесплатно):
    /// 1) голоса Windows (SAPI), если установлены русские голоса;
    /// 2) локальный Piper с бесплатными русскими моделями: Ирина (женский), Денис, Дмитрий, Руслан (мужские).
    /// Модели Piper можно скачать прямо из программы (по ~13 МБ) и переключать в окне «Голоса».
    /// Озвучка идёт в отдельном фоновом потоке через очередь: UI-поток никогда не блокируется.
    /// </summary>
    public static class VoiceService
    {
        public const string VoicePackUrl = "https://github.com/tinesflori/dota-2-assistant/releases/latest/download/DotaAssistant_voice_ru.zip";
        public const string VoicePackPrefixUrl = "https://github.com/tinesflori/dota-2-assistant/releases/latest/download/DotaAssistant_voice_";
        public const string DefaultPiperId = "irina";

        private static readonly string[] PiperIds = new string[] { "irina", "denis", "dmitri", "ruslan" };

        private static readonly object _lock = new object();
        private static readonly object _queueLock = new object();
        private static readonly List<string> _queue = new List<string>();
        private static Thread _worker = null;
        private static bool _initTried = false;
        private static bool _available = false;
        private static bool _usePiper = false;
        private static string _activePiperId = DefaultPiperId;
        private static string _activeSapiVoice = null;
        private static string _sapiVoiceRu = null;
        private static string _selectedVoiceId = "auto";
        private static SpeechSynthesizer _sapi = null;
        private static string _lastClean = "";
        private static DateTime _lastSpokenAt = DateTime.MinValue;

        public static string PiperDir { get { return Path.Combine(AppPaths.Root, "tools", "piper"); } }

        public static string SelectedVoiceId { get { return _selectedVoiceId ?? "auto"; } }

        public static string NormalizePiperId(string id)
        {
            string s = (id ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < PiperIds.Length; i++) if (PiperIds[i] == s) return s;
            return DefaultPiperId;
        }

        public static bool IsPiperVoiceId(string id)
        {
            string s = (id ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < PiperIds.Length; i++) if (PiperIds[i] == s) return true;
            return false;
        }

        public static string PiperModelName(string id)
        {
            switch (NormalizePiperId(id))
            {
                case "denis": return "ru_RU-denis-medium";
                case "dmitri": return "ru_RU-dmitri-medium";
                case "ruslan": return "ru_RU-ruslan-medium";
                default: return "ru_RU-irina-medium";
            }
        }

        public static string PiperDisplayName(string id)
        {
            switch (NormalizePiperId(id))
            {
                case "denis": return "Денис (мужской)";
                case "dmitri": return "Дмитрий (мужской)";
                case "ruslan": return "Руслан (мужской)";
                default: return "Ирина (женский)";
            }
        }

        /// <summary>Есть ли движок Piper (piper.exe + данные espeak).</summary>
        public static bool HasPiperEngine
        {
            get
            {
                try { return File.Exists(Path.Combine(PiperDir, "piper.exe")); }
                catch { return false; }
            }
        }

        /// <summary>Установлена ли конкретная модель Piper (файлы .onnx и .onnx.json).</summary>
        public static bool HasPiperModel(string voiceId)
        {
            try
            {
                string modelName = PiperModelName(voiceId);
                return HasPiperEngine &&
                       File.Exists(Path.Combine(PiperDir, "voices", modelName + ".onnx")) &&
                       File.Exists(Path.Combine(PiperDir, "voices", modelName + ".onnx.json"));
            }
            catch { return false; }
        }

        /// <summary>Есть ли хоть один голос Piper (для совместимости со старым кодом).</summary>
        public static bool HasPiper
        {
            get
            {
                for (int i = 0; i < PiperIds.Length; i++) if (HasPiperModel(PiperIds[i])) return true;
                return false;
            }
        }

        /// <summary>Установленные русские голоса Windows (SAPI).</summary>
        public static List<string> GetInstalledSapiRussianVoices()
        {
            List<string> res = new List<string>();
            try
            {
                using (SpeechSynthesizer probe = new SpeechSynthesizer())
                {
                    foreach (InstalledVoice v in probe.GetInstalledVoices())
                    {
                        if (!v.Enabled) continue;
                        string culture = v.VoiceInfo != null && v.VoiceInfo.Culture != null ? v.VoiceInfo.Culture.Name : "";
                        if (culture.StartsWith("ru", StringComparison.OrdinalIgnoreCase) && v.VoiceInfo != null && !string.IsNullOrEmpty(v.VoiceInfo.Name))
                        {
                            if (!res.Contains(v.VoiceInfo.Name)) res.Add(v.VoiceInfo.Name);
                        }
                    }
                }
            }
            catch { }
            return res;
        }

        /// <summary>Установленные английские голоса Windows (SAPI) — используются в English-режиме.</summary>
        public static List<string> GetInstalledSapiEnglishVoices()
        {
            List<string> res = new List<string>();
            try
            {
                using (SpeechSynthesizer probe = new SpeechSynthesizer())
                {
                    foreach (InstalledVoice v in probe.GetInstalledVoices())
                    {
                        if (!v.Enabled) continue;
                        string culture = v.VoiceInfo != null && v.VoiceInfo.Culture != null ? v.VoiceInfo.Culture.Name : "";
                        if (culture.StartsWith("en", StringComparison.OrdinalIgnoreCase) && v.VoiceInfo != null && !string.IsNullOrEmpty(v.VoiceInfo.Name))
                        {
                            if (!res.Contains(v.VoiceInfo.Name)) res.Add(v.VoiceInfo.Name);
                        }
                    }
                }
            }
            catch { }
            return res;
        }

        /// <summary>Список всех доступных вариантов для окна «Голоса» и настроек.</summary>
        public static List<VoiceOption> GetVoiceOptions()
        {
            List<VoiceOption> list = new List<VoiceOption>();
            List<string> sapi = GetInstalledSapiRussianVoices();
            list.Add(new VoiceOption
            {
                Id = "auto",
                Title = sapi.Count > 0 ? "Авто: голос Windows или Ирина" : "Авто: Ирина (женский)",
                IsPiper = false
            });
            foreach (string s in sapi)
                list.Add(new VoiceOption { Id = "sapi:" + s, Title = "Windows: " + s, IsPiper = false, SapiName = s });
            for (int i = 0; i < PiperIds.Length; i++)
            {
                string id = PiperIds[i];
                list.Add(new VoiceOption { Id = id, Title = PiperDisplayName(id), IsPiper = true, ModelName = PiperModelName(id) });
            }
            return list;
        }

        public static VoiceOption FindOption(string id)
        {
            string want = string.IsNullOrEmpty(id) ? "auto" : id;
            List<VoiceOption> all = GetVoiceOptions();
            foreach (VoiceOption o in all)
                if (string.Equals(o.Id, want, StringComparison.OrdinalIgnoreCase)) return o;
            foreach (VoiceOption o in all)
                if (o.Id == "auto") return o;
            return null;
        }

        /// <summary>Установлен ли выбранный вариант голоса.</summary>
        public static bool IsOptionInstalled(VoiceOption opt)
        {
            if (opt == null) return false;
            if (opt.Id == "auto") return HasAnyVoice();
            if (opt.IsPiper) return HasPiperModel(opt.Id);
            if (!string.IsNullOrEmpty(opt.SapiName))
            {
                List<string> sapi = GetInstalledSapiRussianVoices();
                foreach (string s in sapi) if (string.Equals(s, opt.SapiName, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static bool HasAnyVoice()
        {
            if (GetInstalledSapiRussianVoices().Count > 0) return true;
            return HasPiper;
        }

        public static string OptionStatusText(VoiceOption opt)
        {
            if (opt == null) return "";
            if (opt.Id == "auto") return HasAnyVoice() ? "доступен (выбирается автоматически)" : "голос ещё не скачан";
            if (opt.IsPiper) return HasPiperModel(opt.Id) ? "установлен" : "не установлен — скачать ~13 МБ бесплатно";
            return IsOptionInstalled(opt) ? "установлен (голос Windows)" : "не найден в Windows";
        }

        /// <summary>Выбрать голос (id из GetVoiceOptions: auto / sapi:<имя> / irina / denis / dmitri / ruslan).</summary>
        public static void SetVoice(string voiceId)
        {
            string id = (voiceId ?? "").Trim();
            if (id.Length == 0) id = "auto";
            if (string.Equals(id, _selectedVoiceId, StringComparison.OrdinalIgnoreCase)) return;
            _selectedVoiceId = id;
            Reset();
        }

        public static bool IsAvailable
        {
            get { EnsureInit(); return _available; }
        }

        public static string StatusText
        {
            get
            {
                EnsureInit();
                string sel = _selectedVoiceId ?? "auto";
                if (Loc.IsEnglish)
                {
                    if (_available && !string.IsNullOrEmpty(_sapiVoiceRu)) return "Windows voice: " + _sapiVoiceRu;
                    return "English voice not found in Windows — add an English speech voice in Windows settings";
                }
                if (_usePiper)
                {
                    if (_available) return "Piper · " + PiperDisplayName(_activePiperId);
                    return "голос «" + PiperDisplayName(_activePiperId) + "» не установлен — скачай бесплатно (~13 МБ)";
                }
                if (!string.IsNullOrEmpty(_sapiVoiceRu))
                {
                    if (_available) return "голос Windows: " + _sapiVoiceRu;
                    return "голос Windows «" + _sapiVoiceRu + "» недоступен";
                }
                if (IsPiperVoiceId(sel))
                    return "голос «" + PiperDisplayName(sel) + "» не установлен — скачай бесплатно (~13 МБ)";
                return "русский голос не найден — можно скачать бесплатный голос (~13 МБ)";
            }
        }

        public static void Reset()
        {
            lock (_lock)
            {
                _initTried = false;
                _available = false;
                _usePiper = false;
                _activePiperId = DefaultPiperId;
                _activeSapiVoice = null;
                _sapiVoiceRu = null;
                try { if (_sapi != null) _sapi.Dispose(); } catch { }
                _sapi = null;
            }
            lock (_queueLock) { _queue.Clear(); }
        }

        private static void EnsureInit()
        {
            if (_initTried) return;
            lock (_lock)
            {
                if (_initTried) return;
                _initTried = true;
                _usePiper = false;
                _available = false;
                _activePiperId = DefaultPiperId;
                _activeSapiVoice = null;
                _sapiVoiceRu = null;
                string sel = (_selectedVoiceId ?? "auto").Trim();
                if (sel.Length == 0) sel = "auto";

                // English mode: local Windows English SAPI voice only (Piper Russian voices are not used)
                if (Loc.IsEnglish)
                {
                    List<string> eng = GetInstalledSapiEnglishVoices();
                    if (sel.StartsWith("sapi:", StringComparison.OrdinalIgnoreCase))
                    {
                        string wantEn = sel.Substring(5);
                        foreach (string s in eng)
                        {
                            if (string.Equals(s, wantEn, StringComparison.OrdinalIgnoreCase))
                            {
                                _activeSapiVoice = s;
                                _sapiVoiceRu = s;
                                _available = true;
                                return;
                            }
                        }
                        _selectedVoiceId = "auto";
                        sel = "auto";
                    }
                    if (eng.Count > 0)
                    {
                        _activeSapiVoice = eng[0];
                        _sapiVoiceRu = eng[0];
                        _available = true;
                        return;
                    }
                    _available = false;
                    return;
                }

                // 1) конкретный голос Windows (sapi:<имя>)
                if (sel.StartsWith("sapi:", StringComparison.OrdinalIgnoreCase))
                {
                    string want = sel.Substring(5);
                    List<string> sapis = GetInstalledSapiRussianVoices();
                    foreach (string s in sapis)
                    {
                        if (string.Equals(s, want, StringComparison.OrdinalIgnoreCase))
                        {
                            _activeSapiVoice = s;
                            _sapiVoiceRu = s;
                            _available = true;
                            return;
                        }
                    }
                    _selectedVoiceId = "auto";
                    sel = "auto";
                }

                // неизвестный id — как авто
                if (sel != "auto" && !IsPiperVoiceId(sel))
                {
                    _selectedVoiceId = "auto";
                    sel = "auto";
                }

                // 2) авто: русский голос Windows, иначе первый установленный Piper
                if (sel == "auto")
                {
                    List<string> sapis = GetInstalledSapiRussianVoices();
                    if (sapis.Count > 0)
                    {
                        _activeSapiVoice = sapis[0];
                        _sapiVoiceRu = sapis[0];
                        _available = true;
                        return;
                    }
                    for (int i = 0; i < PiperIds.Length; i++)
                    {
                        if (HasPiperModel(PiperIds[i]))
                        {
                            _usePiper = true;
                            _activePiperId = PiperIds[i];
                            _available = true;
                            return;
                        }
                    }
                    return;
                }

                // 3) конкретный голос Piper
                if (IsPiperVoiceId(sel))
                {
                    string pid = NormalizePiperId(sel);
                    _usePiper = true;
                    _activePiperId = pid;
                    _available = HasPiperModel(pid);
                    return;
                }
            }
        }

        private static string CleanForSpeech(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Replace("≈", " примерно ").Replace("—", ", ").Replace("–", ", ");
            StringBuilder sb = new StringBuilder();
            foreach (char c in t)
            {
                if (char.IsLetterOrDigit(c) || c == ' ' || c == ',' || c == '.' || c == '!' || c == '?' || c == ':' || c == ';' || c == '-' || c == '+' || c == '/')
                    sb.Append(c);
                else
                    sb.Append(' ');
            }
            string r = Regex.Replace(sb.ToString(), "\\s+", " ").Trim();
            if (Loc.IsEnglish)
            {
                r = r.Replace(" GPM ", " G P M ").Replace(" XPM ", " X P M ").Replace(" LH/min", " L H per minute");
            }
            else
            {
                r = r.Replace(" GPM ", " джи пи эм ").Replace(" XPM ", " икс пи эм ");
            }
            return r;
        }

        /// <summary>Поставить фразу в очередь озвучки. Не блокирует вызывающий поток.</summary>
        public static void Speak(string text)
        {
            try
            {
                EnsureInit();
                if (!_available || string.IsNullOrEmpty(text)) return;
                string src = Loc.IsEnglish ? Loc.TrText(text) : text;
                string clean = CleanForSpeech(src);
                if (clean.Length < 2) return;
                lock (_queueLock)
                {
                    if (clean == _lastClean && (DateTime.Now - _lastSpokenAt).TotalSeconds < 4) return;
                    _lastClean = clean;
                    _lastSpokenAt = DateTime.Now;
                    // не копим длинную очередь: держим не больше двух последних фраз
                    while (_queue.Count >= 2) _queue.RemoveAt(0);
                    _queue.Add(clean);
                    if (_worker == null || !_worker.IsAlive)
                    {
                        _worker = new Thread(SpeechWorkerLoop);
                        _worker.IsBackground = true;
                        _worker.Name = "VoiceWorker";
                        _worker.Start();
                    }
                    else Monitor.Pulse(_queueLock);
                }
            }
            catch { }
        }

        private static void SpeechWorkerLoop()
        {
            while (true)
            {
                string text = null;
                lock (_queueLock)
                {
                    if (_queue.Count == 0) Monitor.Wait(_queueLock, 30000);
                    if (_queue.Count > 0)
                    {
                        text = _queue[0];
                        _queue.RemoveAt(0);
                    }
                }
                if (text == null) continue;
                try
                {
                    bool usePiper;
                    lock (_lock) { usePiper = _usePiper; }
                    if (usePiper) SpeakPiper(text);
                    else SpeakSapi(text);
                }
                catch { }
            }
        }

        private static void SpeakSapi(string clean)
        {
            try
            {
                lock (_lock)
                {
                    if (_sapi == null && !string.IsNullOrEmpty(_sapiVoiceRu))
                    {
                        _sapi = new SpeechSynthesizer();
                        _sapi.Rate = 1;
                        _sapi.Volume = 100;
                        _sapi.SelectVoice(_sapiVoiceRu);
                    }
                    if (_sapi != null) _sapi.Speak(clean);
                }
            }
            catch { }
        }

        private static void SpeakPiper(string clean)
        {
            string wav = Path.Combine(Path.GetTempPath(), "da_voice_" + Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                string piperDir = PiperDir;
                string exe = Path.Combine(piperDir, "piper.exe");
                string modelName;
                lock (_lock) { modelName = PiperModelName(_activePiperId); }
                string model = Path.Combine(piperDir, "voices", modelName + ".onnx");
                ProcessStartInfo psi = new ProcessStartInfo(exe, "-m \"" + model + "\" -f \"" + wav + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = piperDir;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(clean + "\n");
                    p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    p.StandardInput.BaseStream.Flush();
                    p.StandardInput.Close();
                    var errTask = p.StandardError.ReadToEndAsync();
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(15000))
                    {
                        try { p.Kill(); } catch { }
                        return;
                    }
                    p.WaitForExit();
                }
                if (File.Exists(wav) && new FileInfo(wav).Length > 1000)
                {
                    long bytes = new FileInfo(wav).Length;
                    // примерно 16 кГц/22 кГц моно 16 бит: длительность ≈ байты / 44100, ограничиваем 12 сек
                    int ms = (int)Math.Min(12000, Math.Max(300, bytes / 44100.0 * 1000.0));
                    using (System.Media.SoundPlayer player = new System.Media.SoundPlayer(wav))
                    {
                        player.Play();
                        Thread.Sleep(ms);
                        try { player.Stop(); } catch { }
                    }
                }
            }
            catch { }
            finally
            {
                try { File.Delete(wav); } catch { }
            }
        }

        /// <summary>Надёжная синхронная загрузка файла с прогрессом и повторами (вызывается из фонового потока).</summary>
        private static void DownloadFileWithRetry(string url, string dest, Action<int> percent)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
            Exception last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                    using (WebClientEx wc = new WebClientEx())
                    {
                        wc.TimeoutMs = 30 * 60 * 1000;
                        wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant/" + AppInfo.Version;
                        wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
                        {
                            if (percent != null) { try { percent(e.ProgressPercentage); } catch { } }
                        };
                        wc.DownloadFile(url, dest);
                    }
                    if (File.Exists(dest) && new FileInfo(dest).Length > 1024) return;
                    last = new Exception("Файл не скачан");
                }
                catch (Exception ex)
                {
                    last = ex;
                }
                if (attempt < 2) { try { Thread.Sleep(1500 * (attempt + 1)); } catch { } }
            }
            throw new Exception(last != null ? last.Message : "Не удалось скачать файл");
        }

        /// <summary>Скачивает и распаковывает полный голосовой пак (Piper + русская модель Ирина) в tools\piper (~37 МБ).</summary>
        public static bool DownloadVoicePack(Action<string> log, Action<int> progress, out string error)
        {
            error = "";
            string tmpZip = Path.Combine(Path.GetTempPath(), "DotaAssistant_voice_ru.zip");
            Action<string> L = delegate(string m) { if (log != null) { try { log(m); } catch { } } };
            Action<int> P = delegate(int v) { if (progress != null) { try { progress(Math.Max(0, Math.Min(100, v))); } catch { } } };
            try
            {
                L("Скачиваю голосовой пак (~37 МБ, бесплатно, с GitHub)...");
                P(0);
                DownloadFileWithRetry(VoicePackUrl, tmpZip, delegate(int pr) { P(pr * 85 / 100); });
            }
            catch (Exception ex)
            {
                error = "Не удалось скачать голосовой пак: " + ex.Message;
                return false;
            }
            try
            {
                L("Распаковываю голосовой пак...");
                string toolsDir = Path.Combine(AppPaths.Root, "tools");
                Directory.CreateDirectory(toolsDir);
                string piperDir = Path.Combine(toolsDir, "piper");
                if (Directory.Exists(piperDir))
                {
                    try { Directory.Delete(piperDir, true); } catch { }
                }
                ZipFile.ExtractToDirectory(tmpZip, toolsDir);
                P(100);
            }
            catch (Exception ex)
            {
                error = "Не удалось распаковать голосовой пак: " + ex.Message;
                return false;
            }
            finally
            {
                try { File.Delete(tmpZip); } catch { }
            }
            Reset();
            if (!HasPiperModel(DefaultPiperId))
            {
                error = "После распаковки не найден piper.exe или голос Ирина.";
                return false;
            }
            L("Русский голос установлен: " + PiperDisplayName(DefaultPiperId));
            return true;
        }

        /// <summary>
        /// Скачивает один дополнительный голос Piper (Денис / Дмитрий / Руслан, ~13 МБ) с GitHub прямо из программы.
        /// Для Ирины (или если движок Piper ещё не установлен) скачивает полный базовый пак.
        /// </summary>
        public static bool DownloadVoice(string voiceId, Action<string> log, Action<int> progress, out string error)
        {
            error = "";
            string pid = NormalizePiperId(voiceId);
            string sel = (voiceId ?? "").Trim().ToLowerInvariant();
            if (sel.Length == 0 || sel == "auto" || sel == DefaultPiperId)
                return DownloadVoicePack(log, progress, out error);
            if (!IsPiperVoiceId(pid))
            {
                error = "Неизвестный голос: " + voiceId;
                return false;
            }
            Action<string> L = delegate(string m) { if (log != null) { try { log(m); } catch { } } };
            Action<int> P = delegate(int v) { if (progress != null) { try { progress(Math.Max(4, Math.Min(100, v))); } catch { } } };
            if (HasPiperModel(pid))
            {
                P(100);
                L("Голос уже установлен: " + PiperDisplayName(pid));
                Reset();
                return true;
            }
            int basePct = 0;
            if (!HasPiperEngine || !HasPiperModel(DefaultPiperId))
            {
                L("Сначала скачиваю движок Piper и базовый голос Ирина (~37 МБ)...");
                string baseErr;
                bool baseOk = DownloadVoicePack(L, delegate(int v) { try { if (progress != null) progress(v * 45 / 100); } catch { } }, out baseErr);
                if (!baseOk)
                {
                    error = baseErr;
                    return false;
                }
                basePct = 45;
            }
            string url = VoicePackPrefixUrl + pid + ".zip";
            string tmpZip = Path.Combine(Path.GetTempPath(), "DotaAssistant_voice_" + pid + ".zip");
            try
            {
                L("Скачиваю голос «" + PiperDisplayName(pid) + "» (~13 МБ, бесплатно, с GitHub)...");
                P(basePct);
                DownloadFileWithRetry(url, tmpZip, delegate(int pr) { P(basePct + pr * (90 - basePct) / 100); });
            }
            catch (Exception ex)
            {
                error = "Не удалось скачать голос: " + ex.Message;
                return false;
            }
            try
            {
                L("Распаковываю голос «" + PiperDisplayName(pid) + "»...");
                string toolsDir = Path.Combine(AppPaths.Root, "tools");
                string piperDir = Path.Combine(toolsDir, "piper");
                Directory.CreateDirectory(piperDir);
                string piperFull = Path.GetFullPath(piperDir);
                if (!piperFull.EndsWith(Path.DirectorySeparatorChar.ToString())) piperFull += Path.DirectorySeparatorChar;
                using (ZipArchive zip = ZipFile.OpenRead(tmpZip))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar).TrimStart('\\', '/');
                        if (rel.Length == 0) continue;
                        string full = Path.GetFullPath(Path.Combine(toolsDir, rel));
                        if (!full.StartsWith(piperFull, StringComparison.OrdinalIgnoreCase)) continue;
                        if (entry.Name.Length == 0) { Directory.CreateDirectory(full); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(full));
                        entry.ExtractToFile(full, true);
                    }
                }
                P(100);
            }
            catch (Exception ex)
            {
                error = "Не удалось распаковать голос: " + ex.Message;
                return false;
            }
            finally
            {
                try { File.Delete(tmpZip); } catch { }
            }
            Reset();
            if (!HasPiperModel(pid))
            {
                error = "После распаковки не найден голос «" + PiperDisplayName(pid) + "».";
                return false;
            }
            L("Голос установлен: " + PiperDisplayName(pid));
            return true;
        }
    }
}
