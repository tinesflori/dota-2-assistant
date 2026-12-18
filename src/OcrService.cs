using System;
using System.Diagnostics;
using System.IO;
using System.Text;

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
            OcrResult res = new OcrResult();
            Stopwatch sw = Stopwatch.StartNew();
            string tmpBase = Path.Combine(Path.GetTempPath(), "dotaassistant_" + Guid.NewGuid().ToString("N"));
            string tmpPng = tmpBase + ".png";
            try
            {
                File.WriteAllBytes(tmpPng, pngBytes);

                // 1) обычный режим: страница целиком
                string best = RunTesseract(tmpPng, lang, 3, tmpBase);

                // 2) если текста почти нет — пробуем разреженный и блочный режимы
                //    (небольшой диалог на пустом тёмном фоне авто-сегментация иногда пропускает)
                if (LettersInLongWords(best) < 6)
                {
                    string sparse = RunTesseract(tmpPng, lang, 11, tmpBase);
                    if (Score(sparse) > Score(best)) best = sparse;

                    if (LettersInLongWords(best) < 6)
                    {
                        string block = RunTesseract(tmpPng, lang, 6, tmpBase);
                        if (Score(block) > Score(best)) best = block;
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
                try { File.Delete(tmpPng); } catch { }
                try { File.Delete(tmpBase + "_out.txt"); } catch { }
            }
            sw.Stop();
            res.Seconds = sw.Elapsed.TotalSeconds;
            return res;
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

        private static string RunTesseract(string imagePath, string lang, int psm, string tmpBase)
        {
            string outBase = tmpBase + "_out";
            string outTxt = outBase + ".txt";
            try { if (File.Exists(outTxt)) File.Delete(outTxt); } catch { }

            string args = string.Format("--tessdata-dir \"{0}\" \"{1}\" \"{2}\" -l {3} --psm {4}",
                AppPaths.TessdataDir, imagePath, outBase, lang, psm);
            ProcessStartInfo psi = new ProcessStartInfo(AppPaths.TesseractExe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = AppPaths.TesseractDir;

            using (Process p = Process.Start(psi))
            {
                if (!p.WaitForExit(90000))
                {
                    try { p.Kill(); } catch { }
                    return "";
                }
                p.WaitForExit();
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
