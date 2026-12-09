using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace StrixLcd
{
    // Builds the 480x480 JPEG the cooler expects for a custom background.
    static class BackgroundImage
    {
        static readonly long[] Qualities = { 95, 85, 75, 60, 40, 25 };
        static byte[] black;

        // A solid black image: the "no animation, no picture" background.
        public static byte[] Black()
        {
            if (black == null)
            {
                using (Bitmap bitmap = new Bitmap(Protocol.ImageSize, Protocol.ImageSize, PixelFormat.Format24bppRgb))
                using (Graphics canvas = Graphics.FromImage(bitmap))
                {
                    canvas.Clear(Color.Black);
                    black = Fit(bitmap);
                }
            }
            return black;
        }

        // Any image GDI+ can read, scaled to fit inside 480x480 (black bars where it does not fill the square).
        public static byte[] FromFile(string path)
        {
            using (Image source = Image.FromFile(path))
            using (Bitmap bitmap = new Bitmap(Protocol.ImageSize, Protocol.ImageSize, PixelFormat.Format24bppRgb))
            using (Graphics canvas = Graphics.FromImage(bitmap))
            {
                canvas.Clear(Color.Black);
                canvas.InterpolationMode = InterpolationMode.HighQualityBicubic;
                double scale = Math.Min((double)Protocol.ImageSize / source.Width, (double)Protocol.ImageSize / source.Height);
                int width = (int)Math.Round(source.Width * scale);
                int height = (int)Math.Round(source.Height * scale);
                canvas.DrawImage(source, (Protocol.ImageSize - width) / 2, (Protocol.ImageSize - height) / 2, width, height);
                return Fit(bitmap);
            }
        }

        // The size field of the upload is 16 bits: lower the quality until the file fits.
        static byte[] Fit(Bitmap bitmap)
        {
            foreach (long quality in Qualities)
            {
                byte[] jpeg = Encode(bitmap, quality);
                if (jpeg.Length <= Protocol.MaxImageBytes) return jpeg;
            }
            throw new InvalidOperationException("the image does not fit in 65535 bytes even at low quality: use a simpler picture");
        }

        public static byte[] Encode(Bitmap bitmap, long quality)
        {
            ImageCodecInfo codec = null;
            foreach (ImageCodecInfo candidate in ImageCodecInfo.GetImageEncoders())
                if (candidate.FormatID == ImageFormat.Jpeg.Guid) codec = candidate;
            if (codec == null) throw new InvalidOperationException("no JPEG encoder available");

            using (EncoderParameters parameters = new EncoderParameters(1))
            using (MemoryStream stream = new MemoryStream())
            {
                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                bitmap.Save(stream, codec, parameters);
                return stream.ToArray();
            }
        }
    }
}
