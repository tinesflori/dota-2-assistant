using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DotaAssistant
{
    /// <summary>Клиент с таймаутом для скачивания больших файлов (используется только внутри установщика ИИ).</summary>
    public class OllamaWebClient : WebClient
    {
        public int TimeoutMs = 30 * 60 * 1000;

        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest r = base.GetWebRequest(address);
            if (r != null) r.Timeout = TimeoutMs;
            return r;
        }
    }

    /// <summary>
    /// Бесплатная установка локального ИИ: Ollama + модель (gemma3:4b).
    /// Используется и программой (кнопка «Установить бесплатный ИИ»), и установщиком Setup.exe.
    /// </summary>
    public static class OllamaInstaller
    {
        public const string DefaultModel = "gemma3:4b";
        public const string OllamaSetupUrl = "https://github.com/ollama/ollama/releases/download/v0.40.24/OllamaSetup.exe";

        private static void Log(Action<string> log, string msg)
        {
            if (log != null) { try { log(msg); } catch { } }
        }

        private static void Progress(Action<int> progress, int value)
        {
            if (progress != null) { try { progress(Math.Max(0, Math.Min(100, value))); } catch { } }
        }

        public static string FindOllamaExe()
        {
            string[] cands = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama", "ollama.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Ollama", "ollama.exe")
            };
            foreach (string c in cands)
            {
                try { if (File.Exists(c)) return c; } catch { }
            }
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string dir in path.Split(';'))
                {
                    if (dir == null || dir.Trim().Length == 0) continue;
                    try
                    {
                        string p = Path.Combine(dir.Trim(), "ollama.exe");
                        if (File.Exists(p)) return p;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        public static bool IsInstalled { get { return FindOllamaExe() != null; } }

        public static bool IsServerRunning()
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/version");
                req.Timeout = 1500;
                req.ReadWriteTimeout = 1500;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    return resp.StatusCode == HttpStatusCode.OK;
            }
            catch { return false; }
        }

        public static bool HasModel(string model)
        {
            if (string.IsNullOrEmpty(model)) model = DefaultModel;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/tags");
                req.Timeout = 3000;
                req.ReadWriteTimeout = 3000;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = sr.ReadToEnd().ToLowerInvariant();
                    string m = model.ToLowerInvariant();
                    return json.IndexOf("\"" + m + "\"") >= 0 || json.IndexOf("\"model\":\"" + m + "\"") >= 0;
                }
            }
            catch { return false; }
        }

        public static bool EnsureServerRunning(string ollamaExe, int waitSeconds)
        {
            if (IsServerRunning()) return true;
            try
            {
                if (!string.IsNullOrEmpty(ollamaExe))
                {
                    string appExe = Path.Combine(Path.GetDirectoryName(ollamaExe) ?? "", "ollama app.exe");
                    if (File.Exists(appExe))
                    {
                        try
                        {
                            ProcessStartInfo ai = new ProcessStartInfo(appExe);
                            ai.UseShellExecute = true;
                            ai.WindowStyle = ProcessWindowStyle.Hidden;
                            Process.Start(ai);
                        }
                        catch { }
                    }
                    if (!IsServerRunning())
                    {
                        try
                        {
                            ProcessStartInfo si = new ProcessStartInfo(ollamaExe, "serve");
                            si.UseShellExecute = false;
                            si.CreateNoWindow = true;
                            si.WindowStyle = ProcessWindowStyle.Hidden;
                            Process.Start(si);
                        }
                        catch { }
                    }
                }
            }
            catch { }
            DateTime end = DateTime.Now.AddSeconds(waitSeconds);
            while (DateTime.Now < end)
            {
                if (IsServerRunning()) return true;
                Thread.Sleep(500);
            }
            return IsServerRunning();
        }

        /// <summary>Скачивает и тихо устанавливает Ollama (если ещё не установлен).</summary>
        public static bool InstallOllama(Action<string> log, Action<int> progress, out string error)
        {
            error = "";
            string existing = FindOllamaExe();
            if (existing != null)
            {
                Log(log, "Ollama уже установлен: " + existing);
                Progress(progress, 100);
                return true;
            }
            string tmp = Path.Combine(Path.GetTempPath(), "OllamaSetup_DotaAssistant.exe");
            try
            {
                Log(log, "Скачиваю установщик Ollama (~2 ГБ, бесплатно, с GitHub)...");
                Progress(progress, 0);
                using (OllamaWebClient wc = new OllamaWebClient())
                {
                    wc.TimeoutMs = 30 * 60 * 1000;
                    wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant-Setup";
                    wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
                    {
                        Progress(progress, e.ProgressPercentage);
                    };
                    wc.DownloadFileAsync(new Uri(OllamaSetupUrl), tmp);
                    while (wc.IsBusy) Thread.Sleep(120);
                }
            }
            catch (Exception ex)
            {
                error = "Не удалось скачать установщик Ollama: " + ex.Message;
                return false;
            }
            try
            {
                Log(log, "Устанавливаю Ollama (тихая установка, 1–3 минуты)...");
                Progress(progress, 100);
                ProcessStartInfo psi = new ProcessStartInfo(tmp, "/VERYSILENT /NORESTART /SUPPRESSMSGBOXES");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(900000);
                }
            }
            catch (Exception ex)
            {
                error = "Не удалось запустить установщик Ollama: " + ex.Message;
                return false;
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
            Thread.Sleep(1500);
            string exe = FindOllamaExe();
            if (exe == null)
            {
                error = "Ollama установился, но ollama.exe не найден. Установи Ollama вручную с ollama.com";
                return false;
            }
            Log(log, "Ollama установлен: " + exe);
            Progress(progress, 100);
            return true;
        }

        /// <summary>Скачивает модель через "ollama pull" с отображением прогресса.</summary>
        public static bool PullModel(string ollamaExe, string model, Action<string> log, Action<int> progress, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(model)) model = DefaultModel;
            if (!EnsureServerRunning(ollamaExe, 40))
            {
                error = "Сервер Ollama не запустился (порт 11434). Перезагрузи компьютер и попробуй снова.";
                return false;
            }
            if (HasModel(model))
            {
                Log(log, "Модель " + model + " уже загружена.");
                Progress(progress, 100);
                return true;
            }
            Log(log, "Скачиваю модель " + model + " (~3.4 ГБ, один раз, бесплатно)...");
            Progress(progress, 0);
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(ollamaExe, "pull " + model);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                Regex pct = new Regex("(\\d{1,3})%");
                DataReceivedEventHandler handler = delegate(object s, DataReceivedEventArgs e)
                {
                    string line = e.Data;
                    if (string.IsNullOrEmpty(line)) return;
                    Match m = pct.Match(line);
                    if (m.Success)
                    {
                        int v;
                        if (int.TryParse(m.Groups[1].Value, out v)) Progress(progress, Math.Min(99, v));
                    }
                    if (line.IndexOf("success", StringComparison.OrdinalIgnoreCase) >= 0) Log(log, "Загрузка модели завершена.");
                };
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += handler;
                    p.ErrorDataReceived += handler;
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(3600000))
                    {
                        try { p.Kill(); } catch { }
                        error = "Загрузка модели заняла слишком много времени и была остановлена.";
                        return false;
                    }
                    p.WaitForExit();
                    if (p.ExitCode != 0)
                    {
                        error = "ollama pull завершился с ошибкой (код " + p.ExitCode + "). Проверь интернет и попробуй ещё раз.";
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                error = "Не удалось запустить ollama pull: " + ex.Message;
                return false;
            }
            if (!HasModel(model))
            {
                error = "Модель " + model + " не появилась в списке после загрузки.";
                return false;
            }
            Progress(progress, 100);
            Log(log, "Модель " + model + " готова — бесплатный ИИ подключён!");
            return true;
        }

        /// <summary>Полная установка: Ollama (если нет) + запуск сервера + загрузка модели.</summary>
        public static bool InstallAll(string model, Action<string> log, Action<int> progress, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(model)) model = DefaultModel;
            string exe = FindOllamaExe();
            if (exe == null)
            {
                bool ok = InstallOllama(log, delegate(int p) { Progress(progress, p * 35 / 100); }, out error);
                if (!ok) return false;
                exe = FindOllamaExe();
                if (exe == null)
                {
                    error = "ollama.exe не найден после установки.";
                    return false;
                }
            }
            else
            {
                Log(log, "Ollama уже установлен: " + exe);
            }
            Progress(progress, 38);
            if (!EnsureServerRunning(exe, 40))
            {
                error = "Сервер Ollama не запустился (порт 11434). Перезагрузи компьютер и попробуй снова.";
                return false;
            }
            Progress(progress, 42);
            if (HasModel(model))
            {
                Log(log, "Модель " + model + " уже загружена — бесплатный ИИ готов!");
                Progress(progress, 100);
                return true;
            }
            bool pulled = PullModel(exe, model, log, delegate(int p) { Progress(progress, 45 + p * 55 / 100); }, out error);
            if (pulled) Progress(progress, 100);
            return pulled;
        }
    }
}
