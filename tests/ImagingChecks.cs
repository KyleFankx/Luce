using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    // Offline checks. No camera, user library or remote provider is required.
    static class Test
    {
        [STAThread]
        static int Main(string[] args)
        {
            var app = new Application();
            int result = 1;
            app.Startup += async delegate
            {
                try
                {
                    CheckBudget();
                    CheckMetadata();
                    CheckSidecar();
                    CheckGrouping();
                    CheckDngPreview();
                    CheckCorrections();
                    CheckColor();
                    if (args.Length > 0) CheckPortrait(args[0]);
                    await CheckReaders();
                    await CheckCancelledWait();
                    result = 0;
                }
                catch (Exception error) { Console.Error.WriteLine(error); }
                finally { app.Shutdown(); }
            };
            app.Run();
            return result;
        }

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static void CheckBudget()
        {
            const long GiB = 1L << 30;
            Require(OriginalMemory.Capacity(24 * GiB, 20 * GiB, 3 * GiB, 0, 4, false) == 16 * GiB,
                "Automatic memory cap");
            Require(OriginalMemory.Capacity(24 * GiB, 20 * GiB, 3 * GiB, 2, 4, false) == 2 * GiB,
                "User cap was ignored");
            Require(OriginalMemory.Capacity(24 * GiB, GiB, 3 * GiB, 0, 4, true) == 3 * GiB &&
                OriginalMemory.Capacity(24 * GiB, 2 * GiB, 3 * GiB, 0, 4, false) == 3 * GiB,
                "Transient pressure evicted a completed bitmap");
            Require(OriginalMemory.Capacity(24 * GiB, GiB / 4, 3 * GiB, 0, 4, false) < 3 * GiB,
                "Emergency did not release distant images");
            var batch = Enumerable.Range(0, 25).Select(i => new Photo("frame.jpg")).ToList();
            batch[0].Apply(new PhotoData { Width = 2172, Height = 724 });
            batch[1].Apply(new PhotoData { Width = 8256, Height = 5504 });
            long budget = 512L << 20;
            Require(OriginalMemory.Trim(batch, 1, new List<Photo>(), ref budget) && batch.Count == 3,
                "Small current image underestimated its unmeasured neighbours");
            var small = new Photo("near.nef") { FileBytes = 20L << 20 };
            var large = new List<Photo> { batch[0], small };
            var outer = new List<Photo>();
            budget = 32L << 20;
            OriginalMemory.Trim(large, 1, outer, ref budget);
            Require(large.Count == 1 && outer.Single() == small, "Eviction lost the file prefetch");
            var preview = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Rgb24, null, new byte[6], 6);
            var current = new Photo("test.nef") { Original = preview, Inspection = new Loaded { Image = preview } };
            budget = 16;
            OriginalMemory.Trim(new List<Photo> { current }, 1, new List<Photo>(), ref budget);
            Require(budget == 0, "Inspection memory missing");
            var deep = new Photo("deep.tif");
            deep.Apply(new PhotoData { Width = 4, Height = 4 });
            deep.Original = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Rgba64, null, new byte[128], 32);
            deep.ReleaseOriginal();
            budget = 16 + 64;
            var retry = new List<Photo> { current, deep };
            Require(OriginalMemory.Trim(retry, 1, new List<Photo>(), ref budget) && retry.Count == 1,
                "Eviction lost measured high-bit-depth cost");
            Console.WriteLine("Mixed dimensions, high-bit-depth eviction and RAW inspection budget passed.");
        }

        static void CheckMetadata()
        {
            try
            {
                XmpDocument.Parse(System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE test><test/>"));
                throw new Exception("Unexpected DTD acceptance");
            }
            catch (System.Xml.XmlException) { }
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            string valid = @"[{""id"":1,""stars"":4,""pick"":true,""reason"":""ok""}]";
            foreach (var text in new[] { valid, "```json" + valid + "```", "```JSON\n" + valid + "\n```" })
            {
                string response = json.Serialize(new { choices = new[] { new { message = new { content = text } } } });
                Require(ReviewClient.Parse(response, 1).Single().Stars == 4, "Response framing");
                try { ReviewClient.Parse(response, 2); throw new Exception("Wrong review count accepted"); }
                catch (InvalidDataException) { }
            }
            var m = new BitmapMetadata("jpg");
            m.SetQuery("/app1/ifd/{ushort=18246}", (ushort)5);
            m.SetQuery("/xmp/xmp:Rating", "-1");
            var image = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgr24, null, new byte[192], 24);
            var jpeg = new JpegBitmapEncoder();
            jpeg.Frames.Add(BitmapFrame.Create(image, null, m, null));
            using (var stream = new MemoryStream())
            {
                jpeg.Save(stream);
                var data = Decoder.Load("reject.jpg", 0, bytes: stream.ToArray(), camera: true).Data;
                Require(data.Stars == 0 && data.Rejected, "Rejected XMP fell back to the previous EXIF rating");
            }
            Console.WriteLine("Restricted XMP, rejection precedence and strict review responses passed.");
        }

        static void CheckSidecar()
        {
            var raw = Path.GetFullPath(Path.Combine(".build", Guid.NewGuid().ToString("N") + ".nef"));
            var sidecar = Rating.Sidecar(raw);
            const string header = "<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#' xmlns:xmp='http://ns.adobe.com/xap/1.0/'>";
            const string other = "<rdf:Description rdf:about='other' xmp:Rating='3'/>";
            try
            {
                File.WriteAllBytes(raw, new byte[4]);
                File.WriteAllText(sidecar, header + other + "<rdf:Description rdf:about=''><xmp:Rating>5</xmp:Rating>" +
                    "<xmp:Related><rdf:Description xmp:Rating='2'/></xmp:Related></rdf:Description></rdf:RDF>");
                Require(PhotoData.ReadStars(raw) == 5, "Read the rating of a different resource");
                Rating.Save(raw, 4);
                var xml = File.ReadAllText(sidecar);
                Require(PhotoData.ReadStars(raw) == 4 && xml.Contains("xmp:Rating=\"2\"") && xml.Contains("xmp:Rating=\"3\""),
                    "Saving a score changed a related resource");
                File.WriteAllText(sidecar, header + other + "</rdf:RDF>");
                Rating.Save(raw, 1);
                Require(PhotoData.ReadStars(raw) == 1, "Single named XMP subject");
                var ambiguous = header + other + "<rdf:Description rdf:about='another'/></rdf:RDF>";
                File.WriteAllText(sidecar, ambiguous);
                try { Rating.Save(raw, 1); throw new Exception("Overwrote ambiguous XMP"); }
                catch (InvalidDataException) { }
                Require(File.ReadAllText(sidecar) == ambiguous, "Ambiguous metadata changed");
            }
            finally { File.Delete(sidecar); File.Delete(raw); }
            Console.WriteLine("Main XMP subject, nested ratings and ambiguous sidecar preservation passed.");
        }

        static void CheckGrouping()
        {
            // Use distinct paths to exercise the collector's real deduplication and File.Exists checks.
            string[] paths = { "windows/Assets/cover.jpg", "windows/Assets/viewer.ico", "VERSION", "LICENSE" };
            var items = paths.Select(path => new RatingStack.Entry(new Photo(path))).ToArray();
            int errors = 0;
            var groups = RatingStack.Collect(items, CancellationToken.None, path =>
            {
                if (path != paths[3]) errors++;
                if (path == paths[0]) throw new InvalidDataException();
                if (path == paths[1]) throw new System.Runtime.InteropServices.COMException();
                if (path == paths[2]) throw new ArgumentException();
                return 4;
            });
            Require(errors == 3 && groups.Sum(g => g.Count) == 1 && groups[4].Cover.FileName == paths[3], "Per-file errors stopped grouping");
            try
            {
                RatingStack.Collect(items, CancellationToken.None, path => { throw new OperationCanceledException(); });
                throw new Exception("Grouping swallowed cancellation");
            }
            catch (OperationCanceledException) { }
            Console.WriteLine("Metadata errors isolated. Cancellation still propagates.");
        }

        static void CheckDngPreview()
        {
            const int offset = 65 << 20;
            byte[] jpeg = File.ReadAllBytes("windows/Assets/cover.jpg");
            var bytes = new byte[offset + jpeg.Length];
            using (var writer = new BinaryWriter(new MemoryStream(bytes)))
            {
                writer.Write(0x002A4949);
                writer.Write(8);
                writer.Write((ushort)6);
                foreach (int tag in new[] { 513, 514 })
                {
                    writer.Write((ushort)tag);
                    writer.Write((ushort)4);
                    writer.Write(1);
                    writer.Write(tag == 513 ? offset : jpeg.Length);
                }
                int ptr = 128;
                foreach (int tag in new[] { 33434, 33437, 37386, 34855 })
                {
                    writer.Write((ushort)tag);
                    writer.Write((ushort)(tag == 34855 ? 3 : 5));
                    writer.Write(1);
                    writer.Write(tag == 34855 ? 800 : ptr);
                    ptr += 8;
                }
                writer.Write(0);
                writer.BaseStream.Position = 128;
                foreach (int value in new[] { 1, 250, 4, 1, 88, 1 }) writer.Write(value);
            }
            using (var stream = new MemoryStream(bytes))
            {
                var info = RawPreview.Parse("test.nef", stream);
                Require(!info.HasPreview && info.Exposure == "88 mm   ƒ/4   1/250 s   ISO 800", "RAW shooting parameters");
            }
            Buffer.BlockCopy(jpeg, 0, bytes, offset, jpeg.Length);
            var preview = Decoder.Load("test.dng", 256, embeddedOnly: true, bytes: bytes, camera: true);
            Require(preview.Data.Embedded && preview.Image.PixelWidth == 256, "DNG preview after 64 MiB");
            Console.WriteLine("Indexed DNG preview beyond 64 MiB passed.");
        }

        static byte[] TiffTag(ushort tag, ushort type, int count, byte[] payload)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(0x002A4949);
                writer.Write(8);
                writer.Write((ushort)1);
                writer.Write(tag);
                writer.Write(type);
                writer.Write(count);
                writer.Write(26);
                writer.Write(0);
                writer.Write(payload);
                return stream.ToArray();
            }
        }

        static void CheckCorrections()
        {
            Require(PhotoData.FormatExposure(24, 8, .0125f, 64) == "24 mm   ƒ/8   1/80 s   ISO 64", "RAW exposure formatting");
            var samples = new short[17];
            samples[0] = 11;
            samples[11] = -1024;
            var values = new byte[34];
            Buffer.BlockCopy(samples, 0, values, 0, values.Length);
            var sony = TiffTag(0x7037, 8, 17, values);
            var curve = RawPreview.ReadCorrections(null, sony);
            Require(curve != null && curve.Scale(1) < .99 && curve.Gain(1) == 1, "Padded embedded distortion curve");
            sony[26] = 17;
            Require(RawPreview.ReadCorrections(null, sony) == null, "Invalid embedded count accepted");
            Require(RawPreview.ReadCorrections(null, sony.Take(30).ToArray()) == null, "Truncated correction");
            var invalid = new LensProfile();
            invalid.Set(true, r => double.NaN);
            invalid.Set(true, r => 1 - .48 * r * r);
            invalid.Set(false, r => double.PositiveInfinity);
            Require(invalid.Empty, "Non-finite or folded radial map accepted");

            // One big-endian DNG FixVignetteRadial opcode in a little-endian IFD.
            var op = new byte[76];
            op[3] = 1;
            op[7] = 3;
            op[9] = 3;
            op[19] = 56;
            foreach (int offset in new[] { 20, 60, 68 })
            {
                op[offset] = 0x3f;
                op[offset+1] = 0xe0; // .5
            }
            var dng = TiffTag(51022, 7, op.Length, op);
            var profile = RawPreview.ReadCorrections(null, dng);
            Require(profile != null && !profile.HasDistortion && profile.Gain(0) == 1 &&
                profile.Gain(1) == 1.5, "Embedded DNG gain");
            // Append a centered, single-plane WarpRectilinear. A damaged second
            // opcode must not invalidate the first, independently verified one.
            Array.Resize(ref op, 160);
            op[3] = 2;
            op[79] = 1;
            op[81] = 3;
            op[91] = 68;
            op[95] = 1;
            op[96] = 0x3f; op[97] = 0xf0; // k0 = 1
            op[104] = 0xbf; op[105] = 0xb0; // k1 = -1/16
            Array.Copy(op, 60, op, 144, 16);
            var both = RawPreview.ReadCorrections(null, TiffTag(51022, 7, op.Length, op));
            Require(both != null && both.Scale(1) == .9375 && both.Gain(1) == 1.5, "DNG warp and gain");
            op[91]++;
            var partial = RawPreview.ReadCorrections(null, TiffTag(51022, 7, op.Length, op));
            Require(partial != null && !partial.HasDistortion && partial.Gain(1) == 1.5, "Damaged DNG tail");
            var rgb = Enumerable.Range(0, 63).Select(i => (byte)(32 + 32 * (i % 3))).ToArray();
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(rgb, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                foreach (var lens in new[] { profile, curve })
                {
                    var image = LensRenderer.Render(handle.AddrOfPinnedObject(), 7, 3, lens);
                    var pixels = new byte[7 * 3 * 4];
                    image.CopyPixels(pixels, 28, 0);
                    Require(image.IsFrozen && pixels[40] == 96 && pixels[41] == 64 && pixels[42] == 32 &&
                        pixels.Min() > 0 && pixels[0] == pixels[80] && (pixels[0] > 96) == (lens == profile),
                        "Lens render changed center, swapped channels, lost edges or applied the wrong correction");
                }
                Require(rgb[0] == 32 && rgb[62] == 96, "Source pixels modified");
            }
            finally { handle.Free(); }
            Console.WriteLine("Embedded-only RAW correction, padded samples, DNG gain, borders and malformed input passed.");
        }

        static void CheckColor()
        {
            var pixels = Enumerable.Range(0, 17 * 11 * 3).Select(n => (byte)(n * 43)).ToArray();
            var source = BitmapSource.Create(17, 11, 96, 96, PixelFormats.Bgr24, null, pixels, 51);
            source.Freeze();
            var colors = new ColorPipeline();
            var profile = ColorPipeline.Input(2);
            var before = colors.Convert(source, profile, new PhotoData());
            Require(before != source, "Missing test ICC transform");
            for (int orientation = 1; orientation <= 8; orientation++)
            {
                var expected = Decoder.Prepare(Decoder.Orient(before, orientation), true);
                var oriented = Decoder.Orient(source, orientation);
                var after = colors.Convert(oriented, profile, new PhotoData());
                Compare(expected, Decoder.Prepare(after, true));
                Compare(expected, ColorPipeline.ConvertBands(oriented, profile, ColorPipeline.Input(1), 4));
            }
            var sensor = BitmapSource.Create(17, 11, 96, 96, PixelFormats.Rgb24, null, pixels, 51);
            sensor.Freeze();
            Compare(colors.Convert(sensor, profile, new PhotoData()),
                ColorPipeline.ConvertBands(sensor, profile, ColorPipeline.Input(1), 4));
            Console.WriteLine("Single and parallel ICC outputs matched for RAW RGB and all eight orientations.");
        }

        static void CheckPortrait(string path)
        {
            var colors = new ColorPipeline(2);
            var current = Decoder.Load(path, 0, colors, measure: true);
            using (var input = File.OpenRead(path))
            {
                var frame = BitmapFrame.Create(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                var pixels = new CachedBitmap(frame, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                var before = new WriteableBitmap(new ColorConvertedBitmap(pixels, ColorPipeline.Input(2),
                    ColorPipeline.Input(1), PixelFormats.Bgra32));
                Require(current.Data.Swapped && !current.Data.SourcePixels && current.Bins.SequenceEqual(Histogram.Measure(pixels)),
                    "Expected a rotated, colour-managed photo with a source-space graph");
                Compare(Decoder.Prepare(Decoder.Orient(before, current.Data.Orientation), true), current.Image);
            }
            Console.WriteLine("Full-size portrait matched, {0} x {1}.", current.Data.W, current.Data.H);
        }

        static void Compare(BitmapSource a, BitmapSource b)
        {
            int w = a.PixelWidth, h = a.PixelHeight;
            Require(w == b.PixelWidth && h == b.PixelHeight && a.Format == b.Format, "ICC output format");
            int stride = w * 4;
            byte[] left = new byte[stride * 32], right = new byte[left.Length];
            for (int y = 0; y < h; y += 32)
            {
                var area = new Int32Rect(0, y, w, Math.Min(32, h - y));
                a.CopyPixels(area, left, stride, 0);
                b.CopyPixels(area, right, stride, 0);
                Require(left.SequenceEqual(right), "ICC pixels changed");
            }
        }

        static async Task CheckCancelledWait()
        {
            var jpeg = File.ReadAllBytes("windows/Assets/cover.jpg");
            var cache = new PhotoCache(p => { }) { Policy = new PreloadPolicy(1, 1) };
            var images = Enumerable.Range(0, 6).Select(i => new Photo(i + ".jpg", readCamera: () => jpeg)).ToList();
            cache.Plan(images, 1, 1, 0, 0, new Photo[0]);
            for (int i = 0; i < 300 && cache.Ready != 3; i++) await Task.Delay(20);
            var frames = images.Take(3).Select(p => p.Original).ToArray();
            Require(frames.All(f => f != null), "Originals not ready");
            cache.Plan(images, 1, 1, 0, 0, new[] { images[1] }, 5);
            cache.Plan(images, 1, 1, 0, 0, new Photo[0]);
            await Task.Delay(120);
            Require(frames.SequenceEqual(images.Take(3).Select(p => p.Original)) && cache.Ready == 3,
                "Cancelled wait evicted the active window");
            cache.Clear();
            Console.WriteLine("Cancelled wait retained every original in the current window.");
        }

        static async Task CheckReaders()
        {
            var jpeg = File.ReadAllBytes("windows/Assets/cover.jpg");
            var cache = new PhotoCache(p => { })
            {
                Policy = new PreloadPolicy(0, 8, false, 0, 7), LimitedRendering = true
            };
            int farReads = 0;
            // Hold the real LibRaw gate on a different thread. Clear the cache
            // before releasing it to verify late failures cannot affect a new list.
            var slots = (SemaphoreSlim)typeof(RawDecoder).GetField("slots", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var batch = Enumerable.Range(0, 7).Select(i => new Photo(i + ".nef", readCamera: () => new byte[16])).ToList();
            var next = new Photo("next.jpg", readCamera: () => jpeg);
            batch.Add(next);
            batch.Add(new Photo("far.jpg", readCamera: delegate { Interlocked.Increment(ref farReads); return jpeg; }));
            for (int i = 0; i < RawDecoder.MaxParallel; i++) Require(slots.Wait(5000), "Could not pause RAW development");
            try
            {
                cache.Plan(batch, 0, 1, 0, 0, new Photo[0]);
                for (int i = 0; i < 400 && next.Original == null; i++) await Task.Delay(20);
                Require(next.Original != null && batch[0].Original == null && !batch[0].Broken && farReads == 0,
                    "RAW decoding stalled JPEG work or let the outer window read first");
            }
            finally { cache.Clear(); slots.Release(RawDecoder.MaxParallel); }
            Console.WriteLine("JPEG decoded while RAW was blocked. Outer preload did not run ahead.");
        }
    }
}
