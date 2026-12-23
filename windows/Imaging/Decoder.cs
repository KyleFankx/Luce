using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    sealed class Loaded
    {
        public PhotoData Data;
        public BitmapSource Image, Thumbnail;
        public int[] Bins;
    }

    static class Decoder
    {
        internal static BitmapSource Orient(BitmapSource source, int orientation)
        {
            if (orientation <= 1 || orientation > 8) return source;
            Matrix m = Matrix.Identity;
            if (orientation == 2 || orientation == 4 || orientation == 5 || orientation == 7)
                m.Scale(-1, 1);
            if (orientation == 3 || orientation == 4)
                m.Rotate(180);
            if (orientation == 5 || orientation == 8)
                m.Rotate(270);
            if (orientation == 6 || orientation == 7)
                m.Rotate(90);
            var rotated = new TransformedBitmap(source, new MatrixTransform(m));
            rotated.Freeze();
            return rotated;
        }

        // Materialize rotation and RGB conversion before publishing to the dispatcher.
        // Keep alpha and high-bit-depth sources in their original pixel formats.
        internal static BitmapSource Prepare(BitmapSource image, bool original, bool detach = false)
        {
            if (original && (image.Format == PixelFormats.Bgr24 || image.Format == PixelFormats.Rgb24))
                image = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
            if ((detach && !(image is WriteableBitmap)) ||
                (original && (image is TransformedBitmap || image is FormatConvertedBitmap)))
                image = new WriteableBitmap(image);
            if (!image.IsFrozen) image.Freeze();
            return image;
        }

        [ThreadStatic] static byte[] thumbnailBuffer;

        // Detach tiny thumbnails from WIC decoders and their original, much larger buffers.
        internal static BitmapSource Thumbnail(BitmapSource source)
        {
            double scale = Math.Min(1, Math.Min(204.0 / source.PixelWidth, 148.0 / source.PixelHeight));
            if (scale < 1)
                source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            var b = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            int w = b.PixelWidth, h = b.PixelHeight, stride = w * 4;
            if (thumbnailBuffer == null || thumbnailBuffer.Length < stride * h)
                thumbnailBuffer = new byte[Math.Max(204 * 148 * 4, stride * h)];
            b.CopyPixels(thumbnailBuffer, stride, 0);
            var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, thumbnailBuffer, stride);
            result.Freeze();
            return result;
        }

        static Loaded Read(string path, Stream input, int edge, long bytes, bool embedded, ColorPipeline colors, bool thumbnail, bool measure, RawPreview raw = null)
        {
            var frame = BitmapFrame.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var data = PhotoData.Read(path, frame, bytes);
            data.Embedded = embedded;
            if (raw != null)
            {
                if (raw.Orientation != 0) data.Orientation = raw.Orientation;
                data.Camera = raw.Camera ?? data.Camera;
                data.Lens = raw.Lens ?? data.Lens;
                data.Date = raw.Date ?? data.Date;
                if (raw.FullExposure || string.IsNullOrEmpty(data.Exposure)) data.Exposure = raw.Exposure;
                if (raw.Color != 0)
                    data.ExifColor = raw.Color;
            }

            if ((long)data.Width * data.Height > 260000000)
                throw new InvalidDataException("照片尺寸过大。");
            ColorContext icc = null;
            try
            {
                if (frame.ColorContexts != null)
                    icc = frame.ColorContexts.FirstOrDefault();
            }
            catch (Exception)
            {
            }

            BitmapSource pixels = null;
            // Reuse the WIC frame for full-resolution JPEGs. A reduced decode still
            // uses DecodePixelWidth/Height so WIC can scale directly in the codec.
            if (frame.Decoder is JpegBitmapDecoder &&
                (edge == 0 || edge >= Math.Max(data.Width, data.Height)))
                pixels = new CachedBitmap(frame, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);

            if (pixels == null)
            {
                input.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = input;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (edge > 0 && Math.Max(data.Width, data.Height) > edge)
                {
                    if (data.Width >= data.Height)
                        bitmap.DecodePixelWidth = edge;
                    else
                        bitmap.DecodePixelHeight = edge;
                }

                bitmap.EndInit();
                bitmap.Freeze();
                pixels = bitmap;
            }

            // Sample before the monitor transform. A full decode can serve both
            // the image and its histogram without reading the file a second time.
            int[] bins = measure ? Histogram.Measure(pixels) : null;
            // Orient the lazy source so ICC conversion materializes only one output.
            var oriented = Orient(pixels, data.Orientation);
            var image = colors.Convert(oriented, icc, data);
            data.SourcePixels = image == oriented;
            image = Prepare(image, edge == 0, input is MemoryStream);
            return new Loaded
            {
                Data = data,
                Image = image,
                Bins = bins,
                Thumbnail = thumbnail ? Thumbnail(image) : null
            };
        }

        // Some cameras keep exposure and lens tags only in the embedded JPEG.
        // Read the header without decoding or retaining a second bitmap.
        static void ReadCameraInfo(string path, byte[] bytes, RawPreview raw, PhotoData data)
        {
            try
            {
                using (var slice = new PhotoStream(path, raw.Offset, raw.Length, bytes))
                {
                    var frame = BitmapFrame.Create(slice, BitmapCreateOptions.DelayCreation |
                        BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    var info = PhotoData.Read(null, frame, data.Bytes);
                    data.Camera = data.Camera ?? info.Camera;
                    data.Lens = data.Lens ?? info.Lens;
                    data.Date = data.Date ?? info.Date;
                    if (string.IsNullOrEmpty(data.Exposure)) data.Exposure = info.Exposure;
                }
            }
            catch (Exception e) { System.Diagnostics.Trace.TraceWarning("RAW metadata: " + e.Message); }
        }

        // Most camera RAW formats contain one or more JPEGs, even without the optional RAW codec.
        internal static MemoryStream FindPreview(Stream stream)
        {
            stream.Position = 0;
            byte[] bytes = new byte[(int)Math.Min(stream.Length, 64L * 1024 * 1024)];
            int total = 0, n;
            while (total < bytes.Length && (n = stream.Read(bytes, total, bytes.Length - total)) > 0)
                total += n;
            int best = -1, length = 0;
            for (int i = 0; i < total - 4; i++)
            {
                if (bytes[i] != 255 || bytes[i + 1] != 216 || bytes[i + 2] != 255) continue;
                int p = i + 2;
                while (p + 4 < total && bytes[p] == 255 && bytes[p + 1] != 218)
                {
                    int skip = bytes[p + 2] * 256 + bytes[p + 3];
                    if (skip < 2) break;
                    p += 2 + skip;
                }

                if (p + 4 >= total || bytes[p] != 255 || bytes[p + 1] != 218) continue;
                while (p + 1 < total && (bytes[p] != 255 || bytes[p + 1] != 217))
                    p++;
                if (p + 1 < total && p + 2 - i > length)
                {
                    best = i;
                    length = p + 2 - i;
                }

                i = p;
            }

            return best < 0 ? null : new MemoryStream(bytes, best, length, false);
        }

        public static Loaded Load(string path, int edge, ColorPipeline colors = null, bool embeddedOnly = false,
            bool thumbnail = false, bool measure = false, byte[] bytes = null, bool camera = false)
        {
            if (colors == null)
                colors = new ColorPipeline();
            string localPath = camera ? null : path;
            using (var file = new PhotoStream(path, bytes: bytes))
            {
                if (!Photo.IsRaw(path))
                    return Read(localPath, file, edge, file.Length, false, colors, thumbnail, measure);
                // Background originals use sensor pixels. Embedded JPEGs remain
                // available for the filmstrip, AI, manual comparison and unsupported RAWs.
                bool known = RawPreview.Supports(path);
                var metadata = known ? RawPreview.Parse(path, file) : null;
                var raw = metadata != null && metadata.HasPreview ? metadata : null;
                // DNG may contain a TIFF-indexed JPEG or a nonstandard preview.
                bool generic = !known || string.Equals(Path.GetExtension(path), ".dng", StringComparison.OrdinalIgnoreCase);
                if (edge == 0 && !embeddedOnly)
                {
                    try
                    {
                        var sensor = RawDecoder.Load(localPath, edge, colors, thumbnail, measure, metadata, bytes);
                        if (raw != null && (sensor.Data.Camera == null || sensor.Data.Date == null ||
                            sensor.Data.Lens == null || !raw.FullExposure))
                            ReadCameraInfo(path, bytes, raw, sensor.Data);
                        return sensor;
                    }
                    catch (Exception e)
                    {
                        if (e is OutOfMemoryException || (!generic && raw == null)) throw;
                        System.Diagnostics.Trace.TraceWarning("RAW sensor: " + e.GetBaseException().Message);
                    }
                }
                if (raw != null)
                {
                    using (var slice = new PhotoStream(path, raw.Offset, raw.Length, bytes))
                    {
                        try { return Read(localPath, slice, edge, file.Length, true, colors, thumbnail, measure, raw); }
                        catch (Exception e) { System.Diagnostics.Trace.TraceWarning("RAW preview: " + e.Message); }
                    }
                }
                if (!generic)
                {
                    if (embeddedOnly || edge == 0) throw new InvalidDataException("RAW 缺少可用的内嵌 JPEG。");
                    return RawDecoder.Load(localPath, edge, colors, thumbnail, measure, raw, bytes);
                }
                if (edge > 0 || embeddedOnly)
                {
                    using (var embeddedJpeg = FindPreview(file))
                    {
                        if (embeddedJpeg != null && embeddedJpeg.Length > 50000)
                        {
                            try
                            {
                                return Read(localPath, embeddedJpeg, edge, file.Length, true, colors, thumbnail, measure);
                            }
                            catch (Exception)
                            {
                            }
                        }
                    }
                }

                if (embeddedOnly)
                    throw new InvalidDataException("RAW 缺少可用的内嵌 JPEG。");
                file.Position = 0;
                try
                {
                    return Read(localPath, file, edge, file.Length, false, colors, thumbnail, measure);
                }
                catch (Exception)
                {
                    if (edge > 0)
                        throw;
                    using (var embeddedJpeg = FindPreview(file))
                    {
                        if (embeddedJpeg == null)
                            throw;
                        return Read(localPath, embeddedJpeg, edge, file.Length, true, colors, thumbnail, measure);
                    }
                }
            }
        }
    }
}
