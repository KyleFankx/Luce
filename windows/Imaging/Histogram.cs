using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    static class Histogram
    {
        // Worker-local strip storage avoids a fresh large allocation on every preload.
        [ThreadStatic] static byte[] strip;

        // Keep three 256-bin channels in source space, independent of the monitor profile.
        public static int[] Measure(BitmapSource source, CancellationToken token = default(CancellationToken))
        {
            bool opaque = source.Format == PixelFormats.Bgr32;
            if (!opaque && source.Format != PixelFormats.Bgra32)
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = source.PixelWidth * 4;
            const int stripSize = 256 * 1024;
            int rows = Math.Max(1, stripSize / stride);
            if (strip == null) strip = new byte[stripSize];
            var pixels = stride <= stripSize ? strip : new byte[stride];
            var bins = new int[768];
            for (int y = 0; y < source.PixelHeight; y += rows)
            {
                token.ThrowIfCancellationRequested();
                int height = Math.Min(rows, source.PixelHeight - y);
                source.CopyPixels(new Int32Rect(0, y, source.PixelWidth, height), pixels, stride, 0);
                for (int i = 0; i < height * stride; i += 4)
                {
                    if (!opaque && pixels[i + 3] == 0) continue;
                    bins[pixels[i + 2]]++;
                    bins[256 + pixels[i + 1]]++;
                    bins[512 + pixels[i]]++;
                }
            }

            return bins;
        }

        // Decode in strips before the display transform, without keeping another full-size frame.
        static int[] ReadPixels(Stream stream, CancellationToken token)
        {
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if ((long)frame.PixelWidth * frame.PixelHeight > 260000000)
                throw new InvalidDataException();
            return Measure(frame, token);
        }

        public static int[] ReadFull(string path, CancellationToken token)
        {
            using (var file = new PhotoStream(path))
            {
                if (!Photo.IsRaw(path)) return ReadPixels(file, token);
                if (RawPreview.Supports(path))
                {
                    var preview = RawPreview.Find(path, file);
                    if (preview != null)
                        using (var jpg = new PhotoStream(path, preview.Offset, preview.Length))
                            return ReadPixels(jpg, token);
                }

                file.Position = 0;
                using (var jpg = Decoder.FindPreview(file))
                {
                    if (jpg == null)
                        throw new InvalidDataException();
                    return ReadPixels(jpg, token);
                }
            }
        }

        // A shared vertical scale preserves the proportions of the overlapping channels.
        static readonly Color[] palette =
        {
            Color.FromRgb(255, 72, 67),
            Color.FromRgb(68, 247, 90),
            Color.FromRgb(79, 103, 255)
        };
        public static DrawingImage Draw(int[] bins, int channel = 0, bool extended = false)
        {
            if (bins == null) return null;
            int height = extended ? 90 : 60;
            int count = extended ? 512 : 256;
            int stride = bins.Length / 3;
            int peak = 1;
            for (int i = 0; i < bins.Length; i++)
                if ((channel == 0 || i / stride == channel - 1) && i % stride > 0 && i % stride != 255 && i % stride != 511)
                    peak = Math.Max(peak, bins[i]);
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(-1, -1, count + 1, height + 2));
                var curves = new StreamGeometry[3];
                for (int c = 0; c < 3; c++)
                {
                    if (channel != 0 && c != channel - 1) continue;
                    var path = curves[c] = new StreamGeometry();
                    using (var g = path.Open())
                    {
                        g.BeginFigure(new Point(0, height), true, false);
                        for (int x = 0; x < Math.Min(count, stride); x++)
                        {
                            double y = height - Math.Min(height, (double)bins[c * stride + x] * height / peak);
                            g.LineTo(new Point(x, y), x > 0, true);
                        }

                        g.LineTo(new Point(Math.Min(count, stride) - 1, height), false, false);
                    }

                    var color = palette[c];
                    color.A = 58;
                    dc.DrawGeometry(new SolidColorBrush(color), null, path);
                }

                for (int c = 2; c >= 0; c--)
                {
                    if (curves[c] == null) continue;
                    var stroke = new Pen(new SolidColorBrush(palette[c]), extended ? 2.9 : 1.55) { LineJoin = PenLineJoin.Round };
                    dc.DrawGeometry(null, stroke, curves[c]);
                }
            }

            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
