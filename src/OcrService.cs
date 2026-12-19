using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;

namespace DotaAssistant
{
    public class OcrResult
    {
        public string Text = "";
        public string Error = "";
        public double Seconds = 0;
        public bool Ok { get { return Error.Length == 0; } }
    }

    /// <summary>Распознавание текста со скриншота через Tesseract OCR (rus+eng).</summary>
    public static class OcrService
    {
        // Один проход Tesseract обычно занимает 0.3–2 с; 20 с — аварийный предел, после которого процесс снимается.
        private const int RunTimeoutMs = 20000;
        // В автоматическом (фоновом) режиме не тратим время на дополнительные PSM-проходы, если первый был медленным.
        private const long AutoFallbackBudgetMs = 3500;

        private static readonly object _gate = new object();
        private static int _consecutiveFailures = 0;
        private static DateTime _lastFailureAt = DateTime.MinValue;
        private static DateTime _backoffUntil = DateTime.MinValue;

        /// <summary>Идёт ли сейчас пауза после сбоя OCR-движка (чтобы не запускать tesseract каждые пару секунд).</summary>
        public static bool IsCoolingDown(out string message)
        {
            message = "";
            try
            {
                if (DateTime.Now < _backoffUntil)
                {
                    int sec = Math.Max(1, (int)Math.Ceiling((_backoffUntil - DateTime.Now).TotalSeconds));
                    message = "OCR временно на паузе после сбоя движка (ещё " + sec + " сек)";
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void RecordFailure(string why)
        {
            DateTime now = DateTime.Now;
            if ((now - _lastFailureAt).TotalMinutes > 2.0) _consecutiveFailures = 0;
            _consecutiveFailures++;
            _lastFailureAt = now;
            int backoff = Math.Min(120, 20 * Math.Max(1, _consecutiveFailures));
            _backoffUntil = now.AddSeconds(backoff);
            try
            {
                Directory.CreateDirectory(AppPaths.ReportsDir);
                File.AppendAllText(Path.Combine(AppPaths.ReportsDir, "safety.log"),
                    now.ToString("yyyy-MM-dd HH:mm:ss") + " OCR: " + why + " — автопроверка приостановлена на " +
                    backoff + " сек" + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void RecordSuccess()
        {
            _consecutiveFailures = 0;
            _backoffUntil = DateTime.MinValue;
        }

        public static bool IsAvailable(out string error)
        {
            error = "";
            if (!File.Exists(AppPaths.TesseractExe))
            {
                error = "Не найден OCR-движок: " + AppPaths.TesseractExe;
                return false;
            }
            string[] data = new string[] { "rus.traineddata", "eng.traineddata" };
            foreach (string d in data)
            {
                if (!File.Exists(Path.Combine(AppPaths.TessdataDir, d)))
                {
                    error = "Не найден языковой файл OCR: " + Path.Combine(AppPaths.TessdataDir, d);
                    return false;
                }
            }
            return true;
        }

        public static OcrResult Recognize(byte[] pngBytes, string lang)
        {
            return Recognize(pngBytes, lang, false);
        }

        /// <summary>
        /// Распознать PNG-байты. fast=true — щадящий автоматический режим: меньше дополнительных проходов Tesseract,
        /// чтобы частая фоновая проверка не загружала ПК (ручная проверка по-прежнему пробует все режимы).
        /// Все вызовы выполняются строго по одному: одновременно работает только один tesseract.exe.
        /// </summary>
        public static OcrResult Recognize(byte[] pngBytes, string lang, bool fast)
        {
            return RecognizeCore(lang, fast, ".png", delegate(string path)
            {
                File.WriteAllBytes(path, pngBytes);
            });
        }

        /// <summary>
        /// Распознать уже готовый Bitmap напрямую (без промежуточного PNG-сжатия): сохраняем быстрый BMP
        /// во временный файл — это заметно дешевле по CPU, чем кодировать полноэкранный PNG на каждой проверке.
        /// </summary>
        public static OcrResult Recognize(Bitmap bmp, string lang, bool fast)
        {
            if (bmp == null)
            {
                OcrResult empty = new OcrResult();
                empty.Error = "Нет изображения для OCR";
                return empty;
            }
            return RecognizeCore(lang, fast, ".bmp", delegate(string path)
            {
                bmp.Save(path, ImageFormat.Bmp);
            });
        }

        private static OcrResult RecognizeCore(string lang, bool fast, string imageExt, Action<string> writeImage)
        {
            OcrResult res = new OcrResult();
            Stopwatch sw = Stopwatch.StartNew();
            Monitor.Enter(_gate);
            try
            {
                DateTime now = DateTime.Now;
                if (now < _backoffUntil)
                {
                    int sec = Math.Max(1, (int)Math.Ceiling((_backoffUntil - now).TotalSeconds));
                    res.Error = "OCR временно на паузе после сбоя движка (ещё " + sec + " сек)";
                    return res;
                }
                string tmpBase = Path.Combine(Path.GetTempPath(), "dotaassistant_" + Guid.NewGuid().ToString("N"));
                string tmpImg = tmpBase + imageExt;
                try
                {
                    writeImage(tmpImg);

                    bool fatal; string fatalMsg;
                    // 1) обычный режим: страница целиком
                    Stopwatch firstSw = Stopwatch.StartNew();
                    string best = RunTesseract(tmpImg, lang, 3, tmpBase, out fatal, out fatalMsg);
                    firstSw.Stop();
                    if (fatal)
                    {
                        res.Error = fatalMsg;
                        return res;
                    }

                    // 2) если текста почти нет — пробуем разреженный (и в ручном режиме блочный) проходы.
                    //    Небольшой диалог на пустом тёмном фоне авто-сегментация иногда пропускает.
                    if (LettersInLongWords(best) < 6)
                    {
                        bool allowFallback = !fast || firstSw.ElapsedMilliseconds < AutoFallbackBudgetMs;
                        if (allowFallback)
                        {
                            string sparse = RunTesseract(tmpImg, lang, 11, tmpBase, out fatal, out fatalMsg);
                            if (fatal) { res.Error = fatalMsg; return res; }
                            if (Score(sparse) > Score(best)) best = sparse;

                            if (!fast && LettersInLongWords(best) < 6)
                            {
                                string block = RunTesseract(tmpImg, lang, 6, tmpBase, out fatal, out fatalMsg);
                                if (fatal) { res.Error = fatalMsg; return res; }
                                if (Score(block) > Score(best)) best = block;
                            }
                        }
                    }
                    res.Text = (best ?? "").Trim();
                }
                catch (Exception ex)
                {
                    res.Error = ex.Message;
                }
                finally
                {
                    try { File.Delete(tmpImg); } catch { }
                    try { File.Delete(tmpBase + "_out.txt"); } catch { }
                }
            }
            finally
            {
                sw.Stop();
                res.Seconds = sw.Elapsed.TotalSeconds;
                Monitor.Exit(_gate);
            }
            return res;
        }

        /// <summary>
        /// Распознать только цифры/плюс с маленького HUD-кропа (урон героя) в отдельном потоке-движке Tesseract.
        /// Использует тот же single-flight замок, что и OCR ошибок, но не сбрасывает паузу после сбоя OCR.
        /// </summary>
        public static string RecognizeDigits(Bitmap crop)
        {
            if (crop == null) return "";
            // Не ждём занятый OCR ошибок (иначе помощник ластхита подвисал бы на ~1 с): пробуем без ожидания.
            if (!Monitor.TryEnter(_gate)) return "";
            try
            {
                if (DateTime.Now < _backoffUntil) return "";
                string tmpBase = Path.Combine(Path.GetTempPath(), "dotaassistant_dmg_" + Guid.NewGuid().ToString("N"));
                string tmpImg = tmpBase + ".bmp";
                try
                {
                    crop.Save(tmpImg, ImageFormat.Bmp);
                    bool fatal; string fatalMsg;
                    string txt = RunTesseract(tmpImg, "eng", 7, tmpBase, out fatal, out fatalMsg,
                        "0123456789+", 8000, false);
                    return (txt ?? "").Trim();
                }
                catch { return ""; }
                finally
                {
                    try { File.Delete(tmpImg); } catch { }
                    try { File.Delete(tmpBase + "_out.txt"); } catch { }
                }
            }
            finally { Monitor.Exit(_gate); }
        }

        private static int Score(string text)
        {
            // вес: буквы в длинных словах + небольшой бонус за общую длину
            return LettersInLongWords(text) * 10 + Letters(text);
        }

        private static int LettersInLongWords(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int sum = 0;
            foreach (string w in text.Split(new char[] { ' ', '\n', '\r', '\t', ',', '.', ':', ';', '|', '(', ')', '[', ']', '"', '\'' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int n = 0;
                foreach (char c in w) if (char.IsLetter(c)) n++;
                if (n >= 4) sum += n;
            }
            return sum;
        }

        private static int Letters(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int n = 0;
            foreach (char c in text) if (char.IsLetter(c)) n++;
            return n;
        }

        private static string RunTesseract(string imagePath, string lang, int psm, string tmpBase, out bool fatal, out string fatalMsg,
            string whitelist = null, int timeoutMs = RunTimeoutMs, bool trackFailure = true)
        {
            fatal = false; fatalMsg = "";
            if (timeoutMs < 1000) timeoutMs = 1000;
            string outBase = tmpBase + "_out";
            string outTxt = outBase + ".txt";
            try { if (File.Exists(outTxt)) File.Delete(outTxt); } catch { }

            string args = string.Format("--tessdata-dir \"{0}\" \"{1}\" \"{2}\" -l {3} --psm {4}",
                AppPaths.TessdataDir, imagePath, outBase, lang, psm);
            if (!string.IsNullOrEmpty(whitelist)) args += " -c tessedit_char_whitelist=" + whitelist;
            ProcessStartInfo psi = new ProcessStartInfo(AppPaths.TesseractExe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = AppPaths.TesseractDir;

            try
            {
                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        fatal = true;
                        fatalMsg = "Не удалось запустить OCR-движок";
                        if (trackFailure) RecordFailure(fatalMsg);
                        return "";
                    }
                    // OCR — фоновая задача: не даём ей забирать приоритет у игры и системы
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(2000); } catch { }
                        fatal = true;
                        fatalMsg = "OCR-движок не ответил за " + Math.Max(1, timeoutMs / 1000) + " сек (процесс остановлен)";
                        if (trackFailure) RecordFailure(fatalMsg);
                        return "";
                    }
                    p.WaitForExit();
                    int code = 0;
                    try { code = p.ExitCode; } catch { }
                    if (code != 0)
                    {
                        fatal = true;
                        fatalMsg = "OCR-движок аварийно завершился (код 0x" + code.ToString("X8") + ")";
                        if (trackFailure) RecordFailure(fatalMsg);
                        return "";
                    }
                }
                if (trackFailure) RecordSuccess();
            }
            catch (Exception ex)
            {
                fatal = true;
                fatalMsg = "Не удалось запустить OCR-движок: " + ex.Message;
                if (trackFailure) RecordFailure(fatalMsg);
                return "";
            }
            try
            {
                if (File.Exists(outTxt)) return File.ReadAllText(outTxt, Encoding.UTF8);
            }
            catch { }
            return "";
        }
    }
}
