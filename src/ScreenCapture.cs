using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    public static class ScreenCapture
    {
        /// <summary>Снимок всех мониторов (виртуального рабочего стола).</summary>
        public static Bitmap CaptureAll()
        {
            Rectangle b = SystemInformation.VirtualScreen;
            return CaptureRegion(new Rectangle(b.Left, b.Top, b.Width, b.Height));
        }

        /// <summary>Снимок всего рабочего стола в переиспользуемый буфер (без новой аллокации, если размер не изменился).</summary>
        public static Bitmap CaptureAll(ref Bitmap reusableBuffer)
        {
            Rectangle b = SystemInformation.VirtualScreen;
            return CaptureRegion(ref reusableBuffer, new Rectangle(b.Left, b.Top, b.Width, b.Height));
        }

        /// <summary>Снимок области экрана (новый Bitmap).</summary>
        public static Bitmap CaptureRegion(Rectangle region)
        {
            Bitmap buffer = null;
            return CaptureRegion(ref buffer, region);
        }

        /// <summary>
        /// Снимок области экрана в переиспользуемый буфер: буфер создаётся/пересоздаётся только при
        /// смене размера области, иначе копирование идёт в уже существующий Bitmap (меньше давления на GC).
        /// Вызывающий владеет буфером и освобождает его, когда он больше не нужен.
        /// </summary>
        public static Bitmap CaptureRegion(ref Bitmap reusableBuffer, Rectangle region)
        {
            if (region.Width <= 0 || region.Height <= 0) throw new ArgumentException("Пустая область захвата экрана");
            if (reusableBuffer != null &&
                (reusableBuffer.Width != region.Width || reusableBuffer.Height != region.Height ||
                 reusableBuffer.PixelFormat != PixelFormat.Format24bppRgb))
            {
                try { reusableBuffer.Dispose(); } catch { }
                reusableBuffer = null;
            }
            if (reusableBuffer == null)
                reusableBuffer = new Bitmap(region.Width, region.Height, PixelFormat.Format24bppRgb);
            try
            {
                using (Graphics g = Graphics.FromImage(reusableBuffer))
                {
                    g.CopyFromScreen(region.Left, region.Top, 0, 0, region.Size, CopyPixelOperation.SourceCopy);
                }
            }
            catch
            {
                try { reusableBuffer.Dispose(); } catch { }
                reusableBuffer = null;
                throw;
            }
            return reusableBuffer;
        }

        /// <summary>
        /// Быстрый «отпечаток» картинки для пропуска повторного OCR, когда экран не изменился:
        /// выборка 64×36 точек по сетке (≈2300 чтений), без копирования всего изображения.
        /// </summary>
        public static ulong Fingerprint(Bitmap src)
        {
            if (src == null) return 0;
            const int gx = 64, gy = 36;
            int W = src.Width, H = src.Height;
            if (W <= 0 || H <= 0) return 0;
            BitmapData bd = null;
            try
            {
                bd = src.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                int stride = bd.Stride;
                long scan0 = bd.Scan0.ToInt64();
                ulong hash = 14695981039346656037UL;
                for (int j = 0; j < gy; j++)
                {
                    int y = j == 0 ? 0 : (j == gy - 1 ? H - 1 : (int)((long)j * (H - 1) / (gy - 1)));
                    long row = scan0 + (long)y * stride;
                    for (int i = 0; i < gx; i++)
                    {
                        int x = i == 0 ? 0 : (i == gx - 1 ? W - 1 : (int)((long)i * (W - 1) / (gx - 1)));
                        int p = x * 3;
                        int b = Marshal.ReadByte(new IntPtr(row + p));
                        int g = Marshal.ReadByte(new IntPtr(row + p + 1));
                        int r = Marshal.ReadByte(new IntPtr(row + p + 2));
                        hash ^= (ulong)((r << 16) | (g << 8) | b);
                        hash *= 1099511628211UL;
                    }
                }
                return hash;
            }
            catch { return 0; }
            finally { if (bd != null) { try { src.UnlockBits(bd); } catch { } } }
        }

        public static byte[] ToPng(Bitmap src)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                src.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        /// <summary>JPEG с ограничением ширины (для отправки в ИИ и хранения истории).</summary>
        public static byte[] ToJpeg(Bitmap src, int maxWidth, long quality)
        {
            Bitmap work = src;
            bool scaled = false;
            if (src.Width > maxWidth)
            {
                int h = (int)Math.Round(src.Height * (maxWidth / (double)src.Width));
                if (h < 1) h = 1;
                work = new Bitmap(maxWidth, h, PixelFormat.Format24bppRgb);
                using (Graphics g = Graphics.FromImage(work))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, maxWidth, h);
                }
                scaled = true;
            }
            try
            {
                ImageCodecInfo jpg = null;
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                    if (c.FormatID == ImageFormat.Jpeg.Guid) { jpg = c; break; }
                using (EncoderParameters ep = new EncoderParameters(1))
                {
                    using (EncoderParameter q = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality))
                    {
                        ep.Param[0] = q;
                        using (MemoryStream ms = new MemoryStream())
                        {
                            if (jpg != null) work.Save(ms, jpg, ep);
                            else work.Save(ms, ImageFormat.Jpeg);
                            return ms.ToArray();
                        }
                    }
                }
            }
            finally
            {
                if (scaled) work.Dispose();
            }
        }
    }
}
