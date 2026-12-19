using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace DotaAssistant
{
    public static class ScreenCapture
    {
        /// <summary>Снимок всех мониторов (виртуального рабочего стола).</summary>
        public static Bitmap CaptureAll()
        {
            Rectangle b = SystemInformation.VirtualScreen;
            Bitmap bmp = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
            try
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size, CopyPixelOperation.SourceCopy);
                }
            }
            catch
            {
                bmp.Dispose();
                throw;
            }
            return bmp;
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
