using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Collections.Generic;
using System.Windows.Media.Imaging;

namespace Luce
{
    sealed class Photo
    {
        public const string Raw = ".nef .nrw .cr2 .cr3 .arw .raf .rw2 .orf .dng .pef .srw .raw";
        public const string Types = ".jpg .jpeg .jfif .jpe .png .bmp .webp .tif .tiff .gif .heic .heif .avif " + Raw;
        public readonly string FileName;
        public readonly string Name;
        public readonly string Folder;
        public int Stars { get; private set; }
        public int Revision { get; private set; }

        int savedStars;
        long savedBytes;
        public int Turns;
        PhotoData metadata;
        public Loaded Inspection;
        public BitmapSource DisplayImage(BitmapSource detail)
        {
            return Inspection != null ? Inspection.Image : detail ?? Preview ?? Thumb;
        }
        public PhotoData Data { get { return Inspection == null ? metadata : Inspection.Data; } }
        public BitmapSource Preview, Thumb;
        public bool Broken, ThumbFailed, OriginalThumb;
        // EXIF orientation is already applied by PhotoData. Turns belongs to this viewing session.
        public Size DisplaySize
        {
            get
            {
                if (Data == null) return Size.Empty;
                return Turns % 2 == 0 ? new Size(Data.W, Data.H) : new Size(Data.H, Data.W);
            }
        }

        public int[] Bins;
        public bool ExactBins, ScanFailed;
        public Photo(string path, string folder = null)
        {
            FileName = path;
            Name = Path.GetFileName(path);
            Folder = folder ?? Path.GetDirectoryName(path);
        }

        static readonly HashSet<string> RawExtensions = new HashSet<string>(Raw.Split(' '), StringComparer.OrdinalIgnoreCase);
        public static bool IsRaw(string path)
        {
            return RawExtensions.Contains(Path.GetExtension(path));
        }

        public int EditRating(int stars)
        {
            Stars = stars;
            return ++Revision;
        }

        public void ConfirmRating(int stars, long bytes)
        {
            savedStars = stars;
            savedBytes = bytes;
            if (metadata != null)
            {
                metadata.Stars = stars;
                metadata.Bytes = bytes;
            }
        }

        public void RestoreRating()
        {
            Stars = savedStars;
        }

        public void ReleasePreview()
        {
            Preview = null;
            Bins = null;
            ExactBins = ScanFailed = false;
        }

        public void Apply(PhotoData data)
        {
            metadata = data;
            if (Revision == 0)
                Stars = savedStars = data.Stars;
            else
            {
                data.Stars = savedStars;
                if (savedBytes > 0)
                    data.Bytes = savedBytes;
            }
        }
    }

    sealed class PhotoData
    {
        public int Width, Height, Orientation, Stars;
        public long Bytes;
        public string Camera, Date, Lens, Exposure;
        public bool Embedded, Sensor;
        public int ExifColor;
        public string ColorName;
        public bool Swapped { get { return Orientation >= 5 && Orientation <= 8; } }

        public int W { get { return Swapped ? Height : Width; } }

        public int H { get { return Swapped ? Width : Height; } }

        public string Size
        {
            get
            {
                return Bytes < 1000000 ? (Bytes / 1000.0).ToString("0.#") + " KB" : (Bytes / 1000000.0).ToString("0.#") + " MB";
            }
        }

        static object Tag(BitmapMetadata m, string key)
        {
            if (m == null) return null;
            try
            {
                return m.GetQuery(key);
            }
            catch
            {
                return null;
            }
        }

        internal static string MetadataText(object value)
        {
            var strings = value as string[];
            if (strings != null)
                return string.Join(" ", strings.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim(' ', '\0')));
            return value is Array ? "" : Convert.ToString(value).Trim(' ', '\0');
        }

        static int Number(object value, int fallback)
        {
            int n;
            return int.TryParse(Convert.ToString(value), out n) ? n : fallback;
        }

        static double Ratio(object value)
        {
            if (!(value is ulong)) return 0;
            ulong word = (ulong)value;
            uint denominator = (uint)(word >> 32);
            return denominator == 0 ? 0 : (uint)word / (double)denominator;
        }

        static int Score(BitmapMetadata m, string ifd)
        {
            int score = Number(Tag(m, "/xmp/xmp:Rating"), -1);
            if (score < 0) score = Number(Tag(m, ifd + "{ushort=18246}"), -1);
            if (score < 0)
                score = Rating.FromPercent(Number(Tag(m, ifd + "{ushort=18249}") ?? Tag(m, "/xmp/MicrosoftPhoto:Rating"), 0));
            return Math.Min(5, score);
        }

        // Files outside the preload window may never have been decoded in this session.
        internal static int ReadStars(string path)
        {
            if (Photo.IsRaw(path)) return Rating.ReadSidecar(path, 0);
            int sidecar = Rating.ReadSidecar(path, -1);
            if (sidecar >= 0) return sidecar;
            using (var input = new PhotoStream(path))
            {
                var frame = BitmapFrame.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                    BitmapCacheOption.None);
                return Score(frame.Metadata as BitmapMetadata, frame.Decoder is JpegBitmapDecoder ? "/app1/ifd/" : "/ifd/");
            }
        }

        internal static PhotoData Read(string path, BitmapFrame frame, long length)
        {
            var data = new PhotoData
            {
                Width = frame.PixelWidth,
                Height = frame.PixelHeight,
                Bytes = length
            };
            BitmapMetadata m = null;
            try
            {
                m = frame.Metadata as BitmapMetadata;
            }
            catch
            {
            }

            string ifd = frame.Decoder is JpegBitmapDecoder ? "/app1/ifd/" : "/ifd/";
            Func<int, object> exif = tag => Tag(m, ifd + "exif/{ushort=" + tag + "}");
            data.Orientation = Number(Tag(m, ifd + "{ushort=274}"), 1);
            data.ExifColor = Number(exif(40961), 0);
            if (data.ExifColor == 65535 && Convert.ToString(Tag(m, ifd + "exif/{ushort=40965}/{ushort=1}")) == "R03")
                data.ExifColor = 2;
            data.Stars = Rating.ReadSidecar(path, Score(m, ifd));
            data.Camera = MetadataText(Tag(m, ifd + "{ushort=272}"));
            data.Lens = MetadataText(exif(42036));
            data.Date = MetadataText(exif(36867) ?? Tag(m, ifd + "{ushort=306}"));
            double f = Ratio(exif(33437)), t = Ratio(exif(33434)), lengthMm = Ratio(exif(37386));
            int iso = Number(exif(34855), 0);
            data.Exposure = string.Join("   ", new[]
            {
                lengthMm > 0 ? lengthMm.ToString("0.#") + " mm" : null,
                f > 0 ? "ƒ/" + f.ToString("0.#") : null,
                t > 0 ? (t < 0.5 ? "1/" + Math.Round(1 / t) : t.ToString("0.##")) + " s" : null,
                iso > 0 ? "ISO " + iso : null
            }.Where(s => s != null));
            return data;
        }
    }
}
