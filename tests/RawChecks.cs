using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    // Optional local camera fixtures. No downloads, writes or customer images in the test suite.
    static class Test
    {
        [STAThread]
        public static int Main(string[] paths)
        {
            new Application();
            int failed = 0;
            foreach (var path in paths)
            {
                try { Check(Path.GetFullPath(path)); }
                catch (Exception e)
                {
                    Console.Error.WriteLine("{0}: {1}", path, e.GetBaseException().Message);
                    failed++;
                }
            }
            return paths.Length == 0 ? 1 : failed;
        }

        static void Check(string path)
        {
            RawPreview raw;
            using (var input = File.OpenRead(path)) raw = RawPreview.Find(path, input);
            if (raw == null) throw new InvalidDataException("Missing camera preview");
            var colors = new ColorPipeline(lensCorrection: false);
            var preview = Decoder.Load(path, PhotoCache.ThumbnailDecodeEdge, colors, thumbnail: true);
            var detail = Decoder.Load(path, 0, colors, embeddedOnly: true, measure: true);
            if (!preview.Data.Embedded || preview.Thumbnail == null || preview.Data.ColorName != detail.Data.ColorName ||
                detail.Image.PixelWidth != detail.Data.W || detail.Image.PixelHeight != detail.Data.H ||
                !detail.Bins.SequenceEqual(Histogram.ReadFull(path, CancellationToken.None)))
                throw new InvalidDataException("Preview, detail or histogram mismatch");
            if (raw.Color == 2 && detail.Data.ColorName == ColorPipeline.Names[2])
            {
                var reference = Decoder.Load(path, 0, new ColorPipeline(2), embeddedOnly: true);
                if (!Rgb(reference.Image).SequenceEqual(Rgb(detail.Image)))
                    throw new InvalidDataException("Adobe RGB interpretation mismatch");
            }
            var sensor = Decoder.Load(path, 0, colors, measure: true);
            if (!sensor.Image.IsFrozen || !sensor.Data.Sensor || sensor.Data.ExifColor != 1 ||
                sensor.Bins.Sum() != 3 * sensor.Data.W * sensor.Data.H ||
                !sensor.Data.SourcePixels || !sensor.Bins.SequenceEqual(Histogram.Measure(sensor.Image)))
                throw new InvalidDataException("RAW decode or histogram mismatch");
            var corrected = Decoder.Load(path, 0, measure: true);
            if (string.Equals(Path.GetExtension(path), ".nef", StringComparison.OrdinalIgnoreCase))
            {
                var memory = Decoder.Load(path, 0, measure: true, bytes: File.ReadAllBytes(path));
                if (!memory.Data.Sensor || !memory.Bins.SequenceEqual(corrected.Bins))
                    throw new InvalidDataException("Buffered NEF differs from disk decode");
            }
            var profile = RawPreview.ReadCorrections(path, null);
            if (!corrected.Data.Sensor || sensor.Data.Exposure != corrected.Data.Exposure || corrected.Data.W != sensor.Data.W || corrected.Data.H != sensor.Data.H ||
                !corrected.Bins.SequenceEqual(Histogram.Measure(corrected.Image)) ||
                (profile == null ? !sensor.Bins.SequenceEqual(corrected.Bins) : corrected.Data.LensCorrection != profile.Description))
                throw new InvalidDataException("Embedded RAW correction mismatch");
            Console.WriteLine("{0}  {1}  {2}  {3}x{4}  {5}  {6}", Path.GetFileName(path), preview.Data.Camera,
                preview.Data.ColorName, sensor.Data.W, sensor.Data.H, corrected.Data.LensCorrection, corrected.Data.Exposure);
        }

        static byte[] Rgb(BitmapSource image)
        {
            var converted = new FormatConvertedBitmap(image, PixelFormats.Rgb24, null, 0);
            int stride = image.PixelWidth * 3;
            var result = new byte[image.PixelHeight * stride];
            converted.CopyPixels(result, stride, 0);
            return result;
        }
    }
}
