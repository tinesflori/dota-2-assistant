using System;
using System.Drawing;

namespace DotaAssistant
{
    /// <summary>Сервис захвата экрана: единая точка для скриншотов, JPEG и отпечатков.</summary>
    public interface IScreenCaptureService
    {
        Bitmap CaptureAll();
        Bitmap CaptureAll(ref Bitmap reusableBuffer);
        Bitmap CaptureRegion(ref Bitmap reusableBuffer, Rectangle region);
        byte[] ToJpeg(Bitmap src, int maxWidth, long quality);
        ulong Fingerprint(Bitmap src);
    }

    /// <summary>Реализация захвата экрана через GDI CopyFromScreen с переиспользованием буферов.</summary>
    public sealed class ScreenCaptureService : IScreenCaptureService
    {
        public Bitmap CaptureAll() { return ScreenCapture.CaptureAll(); }
        public Bitmap CaptureAll(ref Bitmap reusableBuffer) { return ScreenCapture.CaptureAll(ref reusableBuffer); }
        public Bitmap CaptureRegion(ref Bitmap reusableBuffer, Rectangle region) { return ScreenCapture.CaptureRegion(ref reusableBuffer, region); }
        public byte[] ToJpeg(Bitmap src, int maxWidth, long quality) { return ScreenCapture.ToJpeg(src, maxWidth, quality); }
        public ulong Fingerprint(Bitmap src) { return ScreenCapture.Fingerprint(src); }
    }

    /// <summary>Сервис OCR: распознавание текста и цифр HUD через Tesseract.</summary>
    public interface IOcrService
    {
        bool IsAvailable(out string error);
        bool IsCoolingDown(out string message);
        OcrResult Recognize(Bitmap bmp, string lang, bool fast);
        OcrResult Recognize(byte[] pngBytes, string lang, bool fast);
        string RecognizeDigits(Bitmap crop);
    }

    /// <summary>Реализация OCR поверх Tesseract (внешний процесс tesseract.exe, без чтения памяти игры).</summary>
    public sealed class TesseractOcrService : IOcrService
    {
        public bool IsAvailable(out string error) { return OcrService.IsAvailable(out error); }
        public bool IsCoolingDown(out string message) { return OcrService.IsCoolingDown(out message); }
        public OcrResult Recognize(Bitmap bmp, string lang, bool fast) { return OcrService.Recognize(bmp, lang, fast); }
        public OcrResult Recognize(byte[] pngBytes, string lang, bool fast) { return OcrService.Recognize(pngBytes, lang, fast); }
        public string RecognizeDigits(Bitmap crop) { return OcrService.RecognizeDigits(crop); }
    }

    /// <summary>Точка доступа к сервисам приложения (захват экрана, OCR).</summary>
    public static class AppServices
    {
        private static IScreenCaptureService _screenCapture = new ScreenCaptureService();
        private static IOcrService _ocr = new TesseractOcrService();

        public static IScreenCaptureService ScreenCapture
        {
            get { return _screenCapture; }
            set { _screenCapture = value ?? new ScreenCaptureService(); }
        }

        public static IOcrService Ocr
        {
            get { return _ocr; }
            set { _ocr = value ?? new TesseractOcrService(); }
        }
    }
}
