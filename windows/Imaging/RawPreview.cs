using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

namespace Luce
{
    // Read camera metadata and JPEG byte ranges without scanning sensor data.
    sealed partial class RawPreview
    {
        readonly Stream input;
        bool little;
        long maker;
        public long Offset, Length;
        public int Width, Height;
        public int Orientation, Color;
        public string Camera, Date, Lens;
        double focalLength, aperture, seconds;
        int iso;
        public string Exposure { get { return PhotoData.FormatExposure(focalLength, aperture, seconds, iso); } }
        public bool FullExposure { get { return focalLength > 0 && aperture > 0 && seconds > 0 && iso > 0; } }
        public bool HasPreview { get { return Math.Max(Width, Height) >= 512; } }

        RawPreview(Stream stream)
        {
            input = stream;
        }

        byte[] Read(long offset, int n)
        {
            if (offset < 0 || n < 0 || offset > input.Length - n)
                throw new InvalidDataException();
            input.Position = offset;
            var bytes = new byte[n];
            int pos = 0;
            while (pos < n)
            {
                int got = input.Read(bytes, pos, n - pos);
                if (got == 0)
                    throw new EndOfStreamException();
                pos += got;
            }

            return bytes;
        }

        int Word(byte[] b, int p)
        {
            return little ? b[p] + b[p + 1] * 256 : b[p] * 256 + b[p + 1];
        }

        long Number(byte[] b, int p)
        {
            return little ? Word(b, p) + Word(b, p + 2) * 65536L : Word(b, p) * 65536L + Word(b, p + 2);
        }

        double Rational(long offset)
        {
            if (offset > input.Length - 8) return 0;
            var bytes = Read(offset, 8);
            long divisor = Number(bytes, 4);
            return divisor == 0 ? 0 : (double)Number(bytes, 0) / divisor;
        }

        long Header(long start)
        {
            var h = Read(start, 8);
            little = h[0] == 73;
            if ((!little && h[0] != 77) || h[1] != h[0] || Word(h, 2) != 42)
                throw new InvalidDataException();
            return start + Number(h, 4);
        }

        void Tiff(long origin, bool canonNote = false)
        {
            long root = Header(origin);
            maker = 0;
            var pending = new Queue<long>();
            var seen = new HashSet<long>();
            pending.Enqueue(root);
            while (pending.Count > 0 && seen.Count < 32)
            {
                long ptr = pending.Dequeue();
                if (ptr == origin || !seen.Add(ptr) || ptr > input.Length - 2) continue;
                int count = Word(Read(ptr, 2), 0);
                if (count > 1024 || ptr + count * 12 + 6 > input.Length) continue;
                var table = Read(ptr + 2, count * 12 + 4);
                long jpeg = 0, len = 0, strip = 0, stripSize = 0, compression = 0;
                for (int p = 0; p < count * 12; p += 12)
                {
                    int tag = Word(table, p), type = Word(table, p + 2);
                    long n = Number(table, p + 4), value = Number(table, p + 8);
                    if (type == 3 && n == 1)
                        value = Word(table, p + 8);
                    if (n == 1)
                    {
                        switch (tag)
                        {
                            case 259:
                                compression = value;
                                break;
                            case 273:
                                strip = origin + value;
                                break;
                            case 279:
                                stripSize = value;
                                break;
                            case 513:
                                jpeg = origin + value;
                                break;
                            case 514:
                                len = value;
                                break;
                            case 274:
                                if (ptr == root && value >= 1 && value <= 8)
                                    Orientation = (int)value;
                                break;
                            case 180:
                                if (canonNote && (value == 1 || value == 2)) Color = (int)value;
                                break;
                            case 40965: // DCF interoperability directory
                            case 330:
                            case 34665:
                                pending.Enqueue(origin + value);
                                break;
                            case 33434: if (type == 5) seconds = Rational(origin + value); break;
                            case 33437: if (type == 5) aperture = Rational(origin + value); break;
                            case 37386: if (type == 5) focalLength = Rational(origin + value); break;
                            case 34855: if (type == 3) iso = (int)value; break;
                            case 40961:
                                if (value == 1 || value == 2)
                                    Color = (int)value;
                                break;
                        }
                    }

                    if (tag == 330 && n > 1 && n <= 32 && (type == 4 || type == 13))
                    {
                        var sub = Read(origin + value, (int)n * 4);
                        for (int i = 0; i < sub.Length; i += 4)
                            pending.Enqueue(origin + Number(sub, i));
                    }
                    if (corrections != null)
                    {
                        if (fuji && tag == 0xf000 && type == 13 && n == 1) pending.Enqueue(origin + value);
                        CorrectionTag(tag, type, n, origin + value);
                        continue;
                    }

                    if (tag == 1 && type == 2 && n == 4 && Encoding.ASCII.GetString(table, p + 8, 3) == "R03")
                        Color = 2;
                    if (tag == 37500 && n > 18)
                        maker = origin + value;
                    if ((tag == 272 || tag == 36867 || tag == 42036) && type == 2 && n > 4 && n <= 256)
                    {
                        string text = Encoding.ASCII.GetString(Read(origin + value, (int)n)).TrimEnd('\0', ' ');
                        if (tag == 272)
                            Camera = text;
                        if (tag == 36867)
                            Date = text;
                        if (tag == 42036)
                            Lens = text;
                    }
                }

                pending.Enqueue(origin + Number(table, count * 12));
                if (corrections != null) continue;
                if (jpeg == 0 && (compression == 6 || compression == 7))
                {
                    jpeg = strip;
                    len = stripSize;
                }

                if (jpeg > 0 && len > 1024 && jpeg + len <= input.Length)
                {
                    InspectJpeg(jpeg, len);
                }
            }

            if (maker == 0 || maker > input.Length - 10) return;
            bool nikon = Encoding.ASCII.GetString(Read(maker, 5)) == "Nikon";
            if (!nikon && (Camera == null || !Camera.StartsWith("Canon"))) return;
            long note = nikon ? Header(maker + 10) : maker;
            int entries = Word(Read(note, 2), 0);
            if (entries > 1024) return;
            var tags = Read(note + 2, entries * 12);
            for (int p = 0; p < tags.Length; p += 12)
                if (Word(tags, p) == (nikon ? 30 : 180) && Word(tags, p + 2) == 3)
                {
                    int code = Word(tags, p + 8);
                    if (code == 1 || code == 2)
                        Color = code;
                }
        }

        // Probe JPEG SOF dimensions without decoding pixels or reading the RAW sensor data.
        void InspectJpeg(long offset, long length)
        {
            if (offset < 0 || length < 32 || offset > input.Length - length) return;
            var header = Read(offset, 2);
            if (header[0] != 255 || header[1] != 216) return;
            // RAF commonly starts with a 64 KiB EXIF segment followed by XMP. Skip their payloads.
            long end = offset + length;
            long pos = offset + 2;
            for (int marker = 0; marker < 128 && pos <= end - 10; marker++)
            {
                var data = Read(pos, 10);
                int code = data[1], size = data[2] * 256 + data[3];
                if (data[0] != 255 || size < 2 || pos + 2 + size > end || code == 218) return;
                if (code >= 192 && code <= 194 && data[4] == 8)
                {
                    int w = data[7] * 256 + data[8], h = data[5] * 256 + data[6];
                    if ((long)w * h > (long)Width * Height)
                    {
                        Offset = offset;
                        Length = length;
                        Width = w;
                        Height = h;
                    }
                    return;
                }
                pos += size + 2;
            }
        }

        long Big(long offset)
        {
            byte[] b = Read(offset, 4);
            return ((long)b[0] << 24) + (b[1] << 16) + (b[2] << 8) + b[3];
        }

        // Canon CR3 uses ISO BMFF. Only follow known container boxes, never search the mdat payload.
        int boxes;
        void Canon(long start, long end, int depth)
        {
            if (depth > 8) return;
            long offset = 0, length = 0;
            while (start <= end - 8 && ++boxes <= 1024)
            {
                long size = Big(start), body = start + 8;
                string type = Encoding.ASCII.GetString(Read(start + 4, 4));
                if (size == 0) size = end - start;
                if (size == 1)
                {
                    if (Big(body) > int.MaxValue) return;
                    size = (Big(body) << 32) | Big(body + 4);
                    body += 8;
                }
                if (size < body - start || size > end - start) return;
                long next = start + size;
                switch (type)
                {
                    case "moov": case "trak": case "mdia": case "minf": case "stbl":
                        Canon(body, next, depth + 1);
                        break;
                    case "uuid":
                        if (next - body < 16) break;
                        string id = BitConverter.ToString(Read(body, 16));
                        if (id == "85-C0-B6-87-82-0F-11-E0-81-11-F4-CE-46-2B-6A-48") Canon(body + 16, next, depth + 1);
                        if (id == "EA-F4-2B-5E-1C-98-4B-88-B9-FB-B7-DC-40-6E-4D-16") Canon(body + 24, next, depth + 1);
                        break;
                    case "CMT1": case "CMT2": case "CMT3":
                        if (body + 8 <= next) Tiff(body, type == "CMT3");
                        break;
                    case "PRVW":
                        if (body + 16 <= next) InspectJpeg(body + 16, Big(body + 12));
                        break;
                    case "stsz":
                        if (body + 12 > next || Big(body + 8) == 0) break;
                        length = Big(body + 4);
                        if (length == 0 && body + 16 <= next) length = Big(body + 12);
                        break;
                    case "co64": case "stco":
                        if (body + (type == "co64" ? 16 : 12) > next || Big(body + 4) == 0) break;
                        offset = type == "co64" ? (Big(body + 8) << 32) | Big(body + 12) : Big(body + 8);
                        break;
                }
                start = next;
            }
            if (offset > 0 && length > 0) InspectJpeg(offset, length);
        }

        public static bool Supports(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".nef": case ".nrw": case ".arw": case ".cr2": case ".cr3": case ".raf": case ".dng": return true;
                default: return false;
            }
        }

        public static RawPreview Find(string path, Stream stream)
        {
            var raw = Parse(path, stream);
            return raw.HasPreview ? raw : null;
        }

        // A RAW can have valid shooting metadata without an embedded preview.
        internal static RawPreview Parse(string path, Stream stream)
        {
            var result = new RawPreview(stream);
            try
            {
                switch (Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".raf":
                        if (Encoding.ASCII.GetString(result.Read(0, 15)) == "FUJIFILMCCD-RAW")
                            result.InspectJpeg(result.Big(84), result.Big(88));
                        break;
                    case ".cr3": result.Canon(0, stream.Length, 0); break;
                    default: result.Tiff(0); break;
                }
            }
            catch (IOException)
            {
            }
            catch (InvalidDataException)
            {
            }

            return result;
        }
    }
}
