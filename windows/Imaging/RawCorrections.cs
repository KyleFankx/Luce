using System;
using System.IO;
using System.Text;

namespace Luce
{
    sealed partial class RawPreview
    {
        LensProfile corrections;
        bool fuji;
        int blocks;

        // Use the same bounded TIFF reader for local files and camera buffers.
        // Do not depend on an embedded JPEG being present.
        internal static LensProfile ReadCorrections(string path, byte[] buffer)
        {
            using (var file = new PhotoStream(path, bytes: buffer))
            {
                var reader = new RawPreview(file) { corrections = new LensProfile() };
                try
                {
                    var signature = reader.Read(0, 16);
                    if (Encoding.ASCII.GetString(signature, 0, 15) == "FUJIFILMCCD-RAW")
                    {
                        reader.fuji = true;
                        reader.Tiff(reader.Big(100));
                    }
                    else if (signature[0] == 73 || signature[0] == 77) reader.Tiff(0);
                }
                catch (InvalidDataException) { return null; }
                catch (EndOfStreamException) { return null; }
                return reader.corrections.Empty ? null : reader.corrections;
            }
        }

        void CorrectionTag(int tag, int type, long count, long offset)
        {
            // Limit repeated tags in malformed TIFFs, even if every directory points to a new block.
            int width = type == 8 ? 2 : type == 10 ? 8 : 1;
            if (blocks >= 8 || offset > input.Length - count * width) return;
            if (tag == 0xc7d5 && type == 7 && count >= 32 && count <= 65536)
                Nikon(Read(offset, (int)count));
            else if ((tag == 0x7037 || tag == 0x7032) && type == 8 && count >= 3 && count <= 17)
                Sony(Read(offset, (int)count * 2), tag == 0x7037);
            else if (fuji && (tag == 0xf00b || tag == 0xf010) && type == 10 && (count == 19 || count == 23))
                Fuji(Read(offset, (int)count * 8), tag == 0xf00b);
            else if (tag == 51022 && type == 7 && count >= 20 && count <= 65536)
                Opcodes(Read(offset, (int)count));
            else return;
            blocks++;
        }

        double Rational(byte[] bytes, int p)
        {
            return (int)Number(bytes, p) / (double)(int)Number(bytes, p + 4);
        }

        // Tag layout references are in docs/Build.md.
        // NEFInfo 0100 stores descending powers. The radial displacement is
        // measured at the source, whereas vignette coefficients are linear gains.
        void Nikon(byte[] bytes)
        {
            if (!little || Encoding.ASCII.GetString(bytes, 0, 6) != "Nikon\0" || bytes[6] != 1 ||
                Number(bytes, 10) != 0x002a4949 || Number(bytes, 14) != 8) return;
            int count = Word(bytes, 18);
            if (count > 64 || 20 + count * 12 > bytes.Length) return;
            for (int i = 0; i < count; i++)
            {
                int p = 20 + 12 * i, tag = Word(bytes, p);
                long size = Number(bytes, p + 4), start = 10 + Number(bytes, p + 8);
                if (Word(bytes, p + 2) != 7 || start + size > bytes.Length ||
                    !((tag == 5 && size == 84) || (tag == 6 && size == 116))) continue;
                int pos = (int)start;
                if (Encoding.ASCII.GetString(bytes, pos, 4) != "0100" || bytes[pos+4] == 0) continue;
                int order = tag == 5 ? 4 : 8;
                if (Number(bytes, pos + 16) != order) continue;
                var k = new double[order + 1];
                for (int j = 0; j <= order; j++) k[j] = Rational(bytes, pos + 20 + 8 * j);
                if (tag == 5 && k[3] == 0 && k[4] == 0)
                    corrections.Set(true, r => 1 / (1 - r * r * (k[2] + r * (k[1] + r * k[0]))), true);
                if (tag == 6 && k[8] == 1 && k[1] == 0 && k[3] == 0 && k[5] == 0 && k[7] == 0)
                    corrections.Set(false, r => 1 + r * r * (k[6] + r * r * (k[4] + r * r * (k[2] + r * r * k[0]))));
            }
        }

        void Sony(byte[] bytes, bool geometry)
        {
            int n = Word(bytes, 0);
            if (n < 2 || n > bytes.Length / 2 - 1) return; // Some cameras pad 11 samples to 16.
            var knots = new double[n];
            var values = new double[n];
            for (int i = 0; i < n; i++)
            {
                knots[i] = (i + .5) / (n - 1);
                int v = (short)Word(bytes, 2 + 2 * i);
                values[i] = geometry ? 1 + v / 16384.0 : Math.Pow(2, Math.Pow(2, v / 8192.0 - 1) - .5);
            }
            corrections.Set(geometry, r => LensProfile.Interpolate(knots, values, r));
        }

        void Fuji(byte[] bytes, bool geometry)
        {
            int n = (bytes.Length / 8 - 1) / 2;
            var knots = new double[n + 1];
            var values = new double[n + 1];
            values[0] = 1;
            for (int i = 1; i <= n; i++)
            {
                knots[i] = Rational(bytes, 8 * i);
                if (!(knots[i] >= 0 && knots[i] <= 2) || (i > 1 && knots[i] <= knots[i - 1])) return;
                double value = Rational(bytes, 8 * (n + i)) / 100;
                if (double.IsNaN(value) || double.IsInfinity(value)) return;
                values[i] = geometry ? 1 + value : 1 / value;
            }
            corrections.Set(geometry, r => LensProfile.Interpolate(knots, values, r), geometry);
        }

        // DNG OpcodeList3 is big-endian even in a little-endian TIFF.
        // Only centered, radial WarpRectilinear and FixVignetteRadial are supported.
        void Opcodes(byte[] bytes)
        {
            bool saved = little;
            little = false;
            try
            {
                long count = Number(bytes, 0);
                if (count > 64) return;
                int p = 4;
                for (int i = 0; i < count; i++)
                {
                    // A broken tail has no safe next offset. Keep earlier validated curves.
                    if (p > bytes.Length - 16) return;
                    long op = Number(bytes, p), size = Number(bytes, p + 12);
                    p += 16;
                    if (size > bytes.Length - p) return;
                    int end = p + (int)size;
                    if (op == 1 && size == 68 && Number(bytes, p) == 1 && Centered(bytes, end))
                    {
                        var k = Doubles(bytes, p + 4, 6);
                        if (k[4] == 0 && k[5] == 0)
                            corrections.Set(true, r => k[0] + r * r * (k[1] + r * r * (k[2] + r * r * k[3])));
                    }
                    if (op == 3 && size == 56 && Centered(bytes, end))
                    {
                        var k = Doubles(bytes, p, 5);
                        corrections.Set(false, r => 1 + r * r * (k[0] + r * r * (k[1] + r * r * (k[2] + r * r * (k[3] + r * r * k[4])))));
                    }
                    p = end;
                }
            }
            finally { little = saved; }
        }

        bool Centered(byte[] bytes, int end)
        {
            var center = Doubles(bytes, end - 16, 2);
            return center[0] == .5 && center[1] == .5;
        }

        double[] Doubles(byte[] bytes, int p, int count)
        {
            var result = new double[count];
            for (int i = 0; i < count; i++, p += 8)
                result[i] = BitConverter.Int64BitsToDouble((Number(bytes, p) << 32) | Number(bytes, p + 4));
            return result;
        }
    }
}
