using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace Luce
{
    // JPEG gain maps with Adobe HDRGM XMP, or Apple XMP carrying an explicit headroom value.
    sealed class GainMap
    {
        readonly double[][] gains = new double[3][];
        readonly double[] sdrOffset = new double[3], hdrOffset = new double[3];
        BitmapSource map;
        internal readonly int[] Bins = new int[3 * 512];
        internal BitmapSource Preview;
        static double Parameter(XElement xml, XName name, int c, double fallback)
        {
            var attr = xml.DescendantsAndSelf().Attributes(name).FirstOrDefault();
            var element = xml.Descendants(name).FirstOrDefault();
            if (attr == null && element == null) return fallback;
            var values = element == null ? null : element.Descendants().Where(x => x.Name.LocalName == "li").ToArray();
            string value = attr != null ? attr.Value : values.Length == 3 ? values[c].Value : element.Value;
            double n = double.Parse(value, CultureInfo.InvariantCulture);
            if (double.IsNaN(n) || n < -64 || n > 64)
                throw new InvalidDataException();
            return n;
        }

        void Parse(XElement xml)
        {
            XNamespace adobe = "http://ns.adobe.com/hdr-gain-map/1.0/", apple = "http://ns.apple.com/HDRGainMap/1.0/";
            double headroom = Parameter(xml, apple + "HDRGainMapHeadroom", 0, 0);
            bool ios = headroom > 0;
            if (!ios && Parameter(xml, adobe + "Version", 0, 0) != 1)
                throw new InvalidDataException();
            if (xml.DescendantsAndSelf().Attributes(adobe + "BaseRenditionIsHDR").Any(a => a.Value.Equals("True", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException();
            for (int c = 0; c < 3; c++)
            {
                double min = Parameter(xml, adobe + "GainMapMin", c, 0);
                double max = Parameter(xml, adobe + "GainMapMax", c, ios ? headroom : 1);
                double gamma = Parameter(xml, adobe + "Gamma", c, 1);
                if (min > max || gamma <= 0 || max > 16)
                    throw new InvalidDataException();
                sdrOffset[c] = Parameter(xml, adobe + "OffsetSDR", c, ios ? 0 : 1.0 / 64);
                hdrOffset[c] = Parameter(xml, adobe + "OffsetHDR", c, ios ? 0 : 1.0 / 64);
                gains[c] = new double[256];
                for (int i = 0; i < 256; i++)
                    gains[c][i] = Math.Pow(2, min + (max - min) * Math.Pow(i / 255.0, 1 / gamma));
            }
        }

        static long Secondary(Stream file, CancellationToken token)
        {
            var buf = new byte[65536];
            int state = 0, count;
            while ((count = file.Read(buf, 0, buf.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < count; i++)
                {
                    state = ((state << 8) | buf[i]) & 0xffffff;
                    if (state == 0xffd8ff && file.Position - count + i > 2)
                        return file.Position - count + i - 2;
                }
            }

            return -1;
        }

        static GainMap Find(Stream file, CancellationToken token)
        {
            var header = new byte[65536];
            int n = file.Read(header, 0, header.Length);
            string lead = Encoding.ASCII.GetString(header, 0, n);
            if (!lead.Contains("MPF\0") && !lead.Contains("hdr-gain-map") && !lead.Contains("GainMap")) return null;
            file.Position = 3;
            for (int tries = 0; tries < 12; tries++)
            {
                long first = Secondary(file, token);
                if (first < 0) return null;
                file.Position = first;
                n = file.Read(header, 0, header.Length);
                string prefix = Encoding.UTF8.GetString(header, 0, n);
                int end = prefix.IndexOf("</x:xmpmeta>", StringComparison.Ordinal);
                int start = prefix.IndexOf("<x:xmpmeta", StringComparison.Ordinal);
                file.Position = first + 3;
                if (start < 0 || end < start || start > 4096) continue;
                var xml = XmpDocument.Parse(Encoding.UTF8.GetBytes(prefix.Substring(start, end + 12 - start))).Root;
                if (!xml.DescendantsAndSelf().Any(x => x.Attributes().Any(a => a.IsNamespaceDeclaration && (a.Value == "http://ns.adobe.com/hdr-gain-map/1.0/" || a.Value == "http://ns.apple.com/HDRGainMap/1.0/")))) continue;
                var result = new GainMap();
                result.Parse(xml);
                using (var slice = new MemoryStream())
                {
                    if (file.Length - first > 64000000) return null;
                    file.Position = first;
                    file.CopyTo(slice);
                    slice.Position = 0;
                    var frame = BitmapFrame.Create(slice, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    if ((long)frame.PixelWidth * frame.PixelHeight > 65000000) return null;
                    result.map = new WriteableBitmap(new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0));
                }

                return result;
            }

            return null;
        }

        static double Linear(double x)
        {
            return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        }

        static byte Encode(double x)
        {
            x = Math.Max(0, Math.Min(1, x));
            return (byte)Math.Round(255 * (x < .0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - .055));
        }

        // LUTs map each (gain, component) pair to both an exposure bin and a display value.
        void Render(BitmapSource source, PhotoData data, ColorPipeline colors, ColorContext profile, CancellationToken token)
        {
            var bins = new ushort[3 * 65536];
            var display = new byte[bins.Length];
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < 65536; i++)
                {
                    double intensity = (Linear((i & 255) / 255.0) + sdrOffset[c]) * gains[c][i >> 8] - hdrOffset[c];
                    int address = c * 65536 + i;
                    bins[address] = intensity <= 1 ? Encode(intensity) : (ushort)Math.Min(511, 256 + (int)(64 * Math.Log(intensity, 2)));
                    // Smooth shoulder above middle grey for an SDR desktop composition surface.
                    double t = Math.Max(0, intensity - .55);
                    display[address] = Encode(intensity <= .55 ? intensity : .55 + .45 * t / (.45 + t));
                }

            int w = source.PixelWidth, h = source.PixelHeight;
            if ((long)w * h > 120000000 || Math.Abs((double)w * map.PixelHeight / (h * (double)map.PixelWidth) - 1) > .05)
                throw new InvalidDataException();
            int mw = map.PixelWidth, mh = map.PixelHeight;
            var mapBytes = new byte[mw * mh * 3];
            map.CopyPixels(mapBytes, mw * 3, 0);
            // Preserve every sample for magnified HDR inspection. Write straight
            // into the destination instead of allocating a second full-size array.
            var output = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr24, null);
            BitmapSource original = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
            int rows = Math.Max(1, 1048576 / (3 * w));
            var strip = new byte[rows * 3 * w];
            int[] left = new int[w], right = new int[w], weight = new int[w];
            for (int x = 0; x < w; x++)
            {
                double pos = Math.Max(0, (x + .5) * mw / w - .5);
                left[x] = 3 * (int)pos;
                right[x] = Math.Min(3 * mw - 3, left[x] + 3);
                weight[x] = (int)((pos - (int)pos) * 256);
            }

            for (int y = 0; y < h; y++)
            {
                if (y % rows == 0)
                {
                    token.ThrowIfCancellationRequested();
                    original.CopyPixels(new Int32Rect(0, y, w, Math.Min(rows, h - y)), strip, w * 3, 0);
                }

                double py = Math.Max(0, (y + .5) * mh / h - .5);
                int top = (int)py * mw * 3, bottom = Math.Min(mh - 1, (int)py + 1) * mw * 3, wy = (int)((py - (int)py) * 256);
                for (int x = 0; x < w; x++)
                {
                    int wx = weight[x], src = 3 * (w * (y % rows) + x);
                    for (int c = 0; c < 3; c++)
                    {
                        int l = left[x] + c, r = right[x] + c;
                        int a = mapBytes[top + l] * (256 - wx) + mapBytes[top + r] * wx;
                        int b = mapBytes[bottom + l] * (256 - wx) + mapBytes[bottom + r] * wx;
                        int gain = (a * (256 - wy) + b * wy + 32768) >> 16;
                        int address = (2 - c) * 65536 + gain * 256 + strip[src + c];
                        Bins[(2 - c) * 512 + bins[address]]++;
                        strip[src + c] = display[address];
                    }
                }
                if ((y + 1) % rows == 0 || y + 1 == h)
                    output.WritePixels(new Int32Rect(0, y - y % rows, w, y % rows + 1), strip, w * 3, 0);
            }

            output.Freeze();
            var oriented = Decoder.Orient(output, data.Orientation);
            Preview = Decoder.Prepare(colors.Convert(oriented, profile, new PhotoData { ExifColor = data.ExifColor }), true);
            map = null;
        }

        internal static GainMap Read(Photo item, ColorPipeline colors, CancellationToken token, byte[] bytes = null)
        {
            if (!Rating.IsJpeg(item.FileName)) return null;
            using (var file = new PhotoStream(item.FileName, bytes: bytes ?? item.CameraBytes()))
            {
                var gain = Find(file, token);
                if (gain == null) return null;
                file.Position = 0;
                var frame = BitmapFrame.Create(file, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                ColorContext profile = null;
                try
                {
                    if (frame.ColorContexts != null)
                        profile = frame.ColorContexts.FirstOrDefault();
                }
                catch (Exception)
                {
                }

                gain.Render(frame, item.Data, colors, profile, token);
                return gain;
            }
        }
    }
}
