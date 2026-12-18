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
    /// <summary>
    /// Голосовые подсказки (офлайн, бесплатно):
    /// 1) русский голос Windows (SAPI), если он установлен в системе;
    /// 2) иначе — локальный Piper с русской моделью ru_RU-irina (Bet: голосовой пак ~37 МБ).
    /// Озвучка идёт в отдельном фоновом потоке через очередь: UI-поток никогда не блокируется.
    /// </summary>
    public static class VoiceService
    {
        public const string VoicePackUrl = "https://github.com/tinesflori/dota-2-assistant/releases/latest/download/DotaAssistant_voice_ru.zip";
        private const string PiperModelName = "ru_RU-irina-medium";

        private static readonly object _lock = new object();
        private static readonly object _queueLock = new object();
        private static readonly List<string> _queue = new List<string>();
        private static Thread _worker = null;
        private static bool _initTried = false;
        private static bool _available = false;
        private static bool _usePiper = false;
        private static string _sapiVoiceRu = null;
        private static SpeechSynthesizer _sapi = null;
        private static string _lastClean = "";
        private static DateTime _lastSpokenAt = DateTime.MinValue;

        public static string PiperDir { get { return Path.Combine(AppPaths.Root, "tools", "piper"); } }

        public static bool HasPiper
        {
            get
            {
                try
                {
                    return File.Exists(Path.Combine(PiperDir, "piper.exe")) &&
                           File.Exists(Path.Combine(PiperDir, "voices", PiperModelName + ".onnx")) &&
                           File.Exists(Path.Combine(PiperDir, "voices", PiperModelName + ".onnx.json"));
                }
                catch { return false; }
            }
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
                if (_usePiper) return "Piper · русский голос " + PiperModelName;
                if (!string.IsNullOrEmpty(_sapiVoiceRu)) return "голос Windows: " + _sapiVoiceRu;
                return "русский голос не найден — можно скачать бесплатный голосовой пак (~37 МБ)";
            }
        }

        public static void Reset()
        {
            lock (_lock)
            {
                _initTried = false;
                _available = false;
                _usePiper = false;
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
                // 1) пробуем русский голос Windows (SAPI)
                try
                {
                    using (SpeechSynthesizer probe = new SpeechSynthesizer())
                    {
                        foreach (InstalledVoice v in probe.GetInstalledVoices())
                        {
                            if (!v.Enabled) continue;
                            string culture = v.VoiceInfo != null && v.VoiceInfo.Culture != null ? v.VoiceInfo.Culture.Name : "";
                            if (culture.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
                            {
                                _sapiVoiceRu = v.VoiceInfo.Name;
                                break;
                            }
                        }
                    }
                    if (!string.IsNullOrEmpty(_sapiVoiceRu))
                    {
                        _available = true;
                        return;
                    }
                }
                catch { }
                // 2) иначе — локальный Piper
                if (HasPiper)
                {
                    _usePiper = true;
                    _available = true;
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
            r = r.Replace(" GPM ", " джи пи эм ").Replace(" XPM ", " икс пи эм ");
            return r;
        }

        /// <summary>Поставить фразу в очередь озвучки. Не блокирует вызывающий поток.</summary>
        public static void Speak(string text)
        {
            try
            {
                EnsureInit();
                if (!_available || string.IsNullOrEmpty(text)) return;
                string clean = CleanForSpeech(text);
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
                string model = Path.Combine(piperDir, "voices", PiperModelName + ".onnx");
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

        /// <summary>Скачивает и распаковывает голосовой пак (Piper + русская модель) в tools\piper.</summary>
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
                using (OllamaWebClient wc = new OllamaWebClient())
                {
                    wc.TimeoutMs = 30 * 60 * 1000;
                    wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant";
                    wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e) { P(e.ProgressPercentage * 85 / 100); };
                    wc.DownloadFileAsync(new Uri(VoicePackUrl), tmpZip);
                    while (wc.IsBusy) Thread.Sleep(120);
                }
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
            if (!HasPiper)
            {
                error = "После распаковки не найден piper.exe.";
                return false;
            }
            L("Русский голос установлен: " + PiperModelName);
            return true;
        }
    }
}
