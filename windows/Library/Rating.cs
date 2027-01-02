using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Luce
{
    static class XmpDocument
    {
        public static XDocument Parse(byte[] bytes)
        {
            using (var input = new MemoryStream(bytes)) return Load(input);
        }

        public static XDocument ReadFile(string path)
        {
            using (var input = File.OpenRead(path)) return Load(input);
        }

        static XDocument Load(Stream input)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16777216
            };
            using (var reader = XmlReader.Create(input, settings))
                return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
    }

    // Store JPEG ratings without asking an image encoder to re-compress the photograph.
    static class Rating
    {
        static readonly byte[] XmpHeader = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");
        static readonly int[] Percent = { 0, 1, 25, 50, 75, 99 };
        static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";
        static readonly XNamespace Microsoft = "http://ns.microsoft.com/photo/1.0/";
        static readonly XNamespace Meta = "adobe:ns:meta/";
        internal static bool IsJpeg(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".jpg" || ext == ".jpeg" || ext == ".jpe" || ext == ".jfif";
        }

        internal static string Sidecar(string path)
        {
            return Photo.IsRaw(path) ? Path.ChangeExtension(path, ".xmp") : path + ".xmp";
        }

        internal static int FromPercent(int pct)
        {
            return pct < 1 ? 0 : pct < 13 ? 1 : pct < 38 ? 2 : pct < 63 ? 3 : pct < 88 ? 4 : 5;
        }

        // Read and write the same top-level subject. Related resources can have their own ratings.
        static XElement[] PhotoDescriptions(XDocument doc)
        {
            var rdf = doc.Descendants(Rdf + "RDF").FirstOrDefault();
            if (rdf == null) throw new InvalidDataException("缺少 XMP 数据。");
            var groups = rdf.Elements(Rdf + "Description")
                .GroupBy(d => (string)d.Attribute(Rdf + "about") ?? "").ToArray();
            var main = groups.FirstOrDefault(g => g.Key == "");
            if (main != null) return main.ToArray();
            if (groups.Length == 1) return groups[0].ToArray();
            throw new InvalidDataException("无法确定 XMP 中的照片，未修改评分。");
        }

        internal static int ReadSidecar(string path, int fallback)
        {
            if (IsJpeg(path)) return fallback;
            string sidecar = Sidecar(path);
            if (!File.Exists(sidecar)) return fallback;
            try
            {
                var descriptions = PhotoDescriptions(XmpDocument.ReadFile(sidecar));
                var value = descriptions.Attributes(Xmp + "Rating").Select(a => a.Value)
                    .Concat(descriptions.Elements(Xmp + "Rating").Select(e => e.Value)).FirstOrDefault();
                int n;
                if (int.TryParse(value, out n)) return Math.Max(-1, Math.Min(5, n));
            }
            catch (Exception)
            {
            }

            return fallback;
        }

        static void Set(XElement[] descriptions, XNamespace ns, string prefix, int value)
        {
            XName key = ns + "Rating";
            var attrs = descriptions.Attributes(key).ToList();
            var elements = descriptions.Elements(key).ToList();
            foreach (var a in attrs)
                a.SetValue(value);
            foreach (var e in elements)
                e.SetValue(value);
            if (attrs.Count + elements.Count == 0)
            {
                var description = descriptions[0];
                if (description.GetNamespaceOfPrefix(prefix) == null)
                    description.SetAttributeValue(XNamespace.Xmlns + prefix, ns.NamespaceName);
                description.SetAttributeValue(key, value);
            }
        }

        static byte[] Update(XDocument old, int stars)
        {
            var doc = old ?? new XDocument(
                new XElement(Meta + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", Meta.NamespaceName),
                    new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName),
                        new XElement(Rdf + "Description", new XAttribute(Rdf + "about", "")))));
            var descriptions = PhotoDescriptions(doc);
            Set(descriptions, Xmp, "xmp", stars);
            Set(descriptions, Microsoft, "MicrosoftPhoto", Percent[stars]);
            return new UTF8Encoding(false).GetBytes(doc.ToString(SaveOptions.DisableFormatting));
        }

        // Only change existing inline SHORT entries. Keeping all offsets intact preserves MakerNotes.
        static void UpdateExif(byte[] segment, int stars)
        {
            if (segment.Length < 16 || Encoding.ASCII.GetString(segment, 0, 6) != "Exif\0\0") return;
            bool little = segment[6] == 73;
            if (!little && segment[6] != 77) return;
            Func<int, int> word = p => little ? segment[p] + 256 * segment[p + 1] : segment[p + 1] + 256 * segment[p];
            if (word(8) != 42 || word(little ? 12 : 10) != 0) return;
            int table = 6 + word(little ? 10 : 12);
            if (table < 14 || table + 2 > segment.Length) return;
            int count = word(table);
            if (table + 2 + count * 12 > segment.Length) return;
            for (int i = 0; i < count; i++)
            {
                int p = table + 2 + i * 12;
                int tag = word(p);
                if (tag != 18246 && tag != 18249) continue;
                if (word(p + 2) != 3 || word(p + (little ? 4 : 6)) != 1 || word(p + (little ? 6 : 4)) != 0)
                    throw new InvalidDataException("已有 EXIF 评分格式异常。");
                segment[p + (little ? 8 : 9)] = (byte)(tag == 18246 ? stars : Percent[stars]);
                segment[p + (little ? 9 : 8)] = 0;
            }
        }

        static void PutXmp(Stream output, byte[] original, int stars)
        {
            var xml = Update(original == null ? null : XmpDocument.Parse(original), stars);
            int size = 2 + XmpHeader.Length + xml.Length;
            if (size > 65535)
                throw new InvalidDataException("这张照片的 XMP 已超出 JPEG 元数据段的容量。");
            output.Write(new byte[] { 255, 225, (byte)(size >> 8), (byte)size }, 0, 4);
            output.Write(XmpHeader, 0, XmpHeader.Length);
            output.Write(xml, 0, xml.Length);
        }

        // MPF stores the primary length and secondary offsets relative to the TIFF header.
        // XMP can precede or follow that header, so the two adjustments can differ.
        static void UpdateMpf(byte[] data, long growth, long headerShift)
        {
            var invalid = new InvalidDataException("多图 JPEG 索引异常，无法安全保存星级。");
            if (data.Length < 14)
                throw invalid;
            bool little = data[4] == 73 && data[5] == 73;
            if (!little && (data[4] != 77 || data[5] != 77))
                throw invalid;
            Func<int, int> word = p => little ? data[p] + 256 * data[p + 1] : data[p + 1] + 256 * data[p];
            Func<int, long> read = p => little ? word(p) + 65536L * word(p + 2) : word(p + 2) + 65536L * word(p);
            Action<int, long> write = (p, n) =>
            {
                if (n <= 0 || n > uint.MaxValue)
                    throw invalid;
                for (int i = 0; i < 4; i++)
                    data[p + (little ? i : 3 - i)] = (byte)(n >> (8 * i));
            };
            long offset = 4 + read(8);
            if (word(6) != 42 || offset < 12 || offset + 2 > data.Length)
                throw invalid;
            int end = (int)offset + 2 + 12 * word((int)offset);
            if (end > data.Length)
                throw invalid;
            for (int entry = (int)offset + 2; entry < end; entry += 12)
            {
                if (word(entry) != 0xB002) continue;
                long size = read(entry + 4), start = 4 + read(entry + 8);
                if (size < 16 || size % 16 != 0 || start < end || start + size > data.Length)
                    throw invalid;
                int first = (int)start;
                if (read(first + 8) != 0)
                    throw invalid;
                write(first + 4, read(first + 4) + growth);
                for (int at = first + 16; at < start + size; at += 16)
                    write(at + 8, read(at + 8) + growth - headerShift);
                return;
            }

            throw invalid;
        }

        static void Jpeg(Stream input, Stream output, int stars)
        {
            var r = new BinaryReader(input);
            if (r.ReadByte() != 255 || r.ReadByte() != 216)
                throw new InvalidDataException("JPEG 文件头异常。");
            output.WriteByte(255);
            output.WriteByte(216);
            bool wrote = false;
            long insertAt = output.Position;
            long oldMpf = 0, newMpf = 0;
            byte[] mpf = null;
            while (true)
            {
                if (r.ReadByte() != 255)
                    throw new InvalidDataException("JPEG 数据段异常。");
                byte marker = r.ReadByte();
                while (marker == 255)
                {
                    output.WriteByte(255);
                    marker = r.ReadByte();
                }

                if (marker == 218)
                {
                    if (!wrote)
                    {
                        // Place a new packet alongside APP0/EXIF before the JPEG coding tables.
                        if (output.Position - insertAt > 16777216)
                            throw new InvalidDataException("照片元数据过大。");
                        var tail = new byte[(int)(output.Position - insertAt)];
                        output.Position = insertAt;
                        if (output.Read(tail, 0, tail.Length) != tail.Length)
                            throw new EndOfStreamException();
                        output.Position = insertAt;
                        PutXmp(output, null, stars);
                        if (mpf != null && newMpf > insertAt)
                            newMpf += output.Position - insertAt;
                        output.Write(tail, 0, tail.Length);
                    }

                    output.WriteByte(255);
                    output.WriteByte(marker);
                    input.CopyTo(output, 262144);
                    if (mpf != null)
                    {
                        UpdateMpf(mpf, output.Length - input.Length, newMpf - oldMpf);
                        output.Position = newMpf;
                        output.Write(mpf, 0, mpf.Length);
                    }

                    return;
                }

                int n = r.ReadByte() * 256 + r.ReadByte();
                if (n < 2 || marker == 217)
                    throw new InvalidDataException("JPEG 数据不完整。");
                byte[] data = r.ReadBytes(n - 2);
                if (data.Length != n - 2)
                    throw new EndOfStreamException();
                if (marker == 225 && data.Take(XmpHeader.Length).SequenceEqual(XmpHeader))
                {
                    if (wrote)
                        throw new InvalidDataException("检测到多个主 XMP 数据段。");
                    PutXmp(output, data.Skip(XmpHeader.Length).ToArray(), stars);
                    wrote = true;
                    continue;
                }

                if (marker == 225)
                    UpdateExif(data, stars);
                if (marker == 226 && data.Length >= 4 && Encoding.ASCII.GetString(data, 0, 4) == "MPF\0")
                {
                    if (mpf != null)
                        throw new InvalidDataException("JPEG 包含多个 MPF 索引。");
                    oldMpf = input.Position - data.Length;
                    newMpf = output.Position + 4;
                    mpf = data;
                }

                output.Write(new byte[] { 255, marker, (byte)(n >> 8), (byte)n }, 0, 4);
                output.Write(data, 0, data.Length);
                if (marker == 224 || marker == 225)
                    insertAt = output.Position;
            }
        }

        // Only the sidecar needs rollback. The JPEG is replaced last, never in place.
        internal static long SavePair(string jpg, string raw, int stars, out long rawBytes)
        {
            string target = Sidecar(raw);
            string backup = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            byte[] written;
            if (!IsJpeg(jpg) || !Photo.IsRaw(raw) ||
                !PhotoLibrary.Paths.Equals(Path.GetFileNameWithoutExtension(jpg), Path.GetFileNameWithoutExtension(raw)))
                throw new ArgumentException("无效的 JPG 和 RAW 配对。");
            bool existed = File.Exists(target);
            rawBytes = Save(raw, stars, backup, out written);
            long size;
            try { size = Save(jpg, stars); }
            catch (Exception error)
            {
                if (!File.ReadAllBytes(target).SequenceEqual(written))
                    throw new IOException("XMP 已被其他程序更改，请检查两份评分。", error);
                if (File.Exists(backup)) File.Replace(backup, target, null);
                else if (!existed) File.Delete(target);
                else throw new IOException("无法还原 XMP，请检查两份评分。", error);
                throw;
            }
            try { File.Delete(backup); }
            catch (IOException e) { System.Diagnostics.Trace.TraceWarning(e.Message); }
            catch (UnauthorizedAccessException e) { System.Diagnostics.Trace.TraceWarning(e.Message); }
            return size;
        }

        public static long Save(string path, int stars)
        {
            byte[] ignored;
            return Save(path, stars, null, out ignored);
        }

        static long Save(string path, int stars, string backup, out byte[] written)
        {
            written = null;
            if (stars < 0 || stars > 5)
                throw new ArgumentOutOfRangeException("stars");
            bool jpeg = IsJpeg(path);
            string target = jpeg ? path : Sidecar(path);
            string temp = Path.Combine(Path.GetDirectoryName(path), ".luce-" + Guid.NewGuid().ToString("N") + ".tmp");
            var info = new FileInfo(target);
            bool replace = info.Exists;
            var modified = info.LastWriteTimeUtc;
            long photoBytes = 0;
            if (replace && (info.Attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("文件只读或为链接。");
            if (!File.Exists(path))
                throw new FileNotFoundException("照片已移动。");
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 262144))
                {
                    if (jpeg)
                    {
                        using (var input = File.OpenRead(path))
                            Jpeg(input, output, stars);
                    }
                    else
                    {
                        written = Update(replace ? XmpDocument.ReadFile(target) : null, stars);
                        output.Write(written, 0, written.Length);
                    }

                    output.Flush(true);
                    photoBytes = jpeg ? output.Length : new FileInfo(path).Length;
                }

                if (replace)
                {
                    if (File.GetLastWriteTimeUtc(target) != modified)
                        throw new IOException("其他程序正在修改此文件，请重新打开照片。");
                    File.Replace(temp, target, backup);
                }
                else
                    File.Move(temp, target);
                return photoBytes;
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
    }
}
