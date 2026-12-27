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
        public Photo Partner;
        public Photo Jpeg { get { return Partner != null && IsRaw(FileName) ? Partner : this; } }
        public readonly string Key;
        readonly Func<byte[]> readCamera;
        public bool IsCamera { get { return readCamera != null; } }
        public string LocalPath { get { return IsCamera ? null : FileName; } }
        public byte[] CameraBytes()
        {
            if (!IsCamera) return null;
            var bytes = readCamera();
            if (bytes == null || bytes.Length == 0) throw new EndOfStreamException("相机传输中断");
            return bytes;
        }
        public readonly string Name;
        public readonly string Folder;
        public int Stars { get; private set; }
        public int Revision { get; private set; }

        int savedStars;
        // The temporary RAW comparison can have different metadata. Ratings belong to the file.
        public bool Rejected { get { return savedStars == -1; } }
        public bool Unrated { get { return Stars == 0 && savedStars == 0; } }
        public long FileBytes;
        public long LastFrameBytes { get; private set; }
        public int Turns;
        PhotoData metadata;
        public Loaded Inspection;
        public bool EmbeddedFallback { get { return metadata != null && metadata.Embedded; } }
        public BitmapSource DisplayImage { get { return Inspection == null ? Original : Inspection.Image; } }
        public PhotoData Data { get { return Inspection == null ? metadata : Inspection.Data; } }
        public BitmapSource Original, Thumb;
        public bool Broken, ThumbFailed, OriginalThumb;
        public bool LoadFinished { get { return Original != null || Broken; } }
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
        public bool ScanFailed;
        public Photo(string path, string folder = null, string key = null, Func<byte[]> readCamera = null)
        {
            Key = key ?? path;
            this.readCamera = readCamera;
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
            FileBytes = bytes;
            if (metadata != null)
            {
                metadata.SetScore(stars);
                metadata.Bytes = bytes;
            }
        }

        public void RestoreRating()
        {
            Stars = Math.Max(0, savedStars);
        }

        public void ReleaseOriginal()
        {
            if (Original != null) LastFrameBytes = OriginalMemory.Bytes(Original);
            Original = null;
            Bins = null;
            ScanFailed = false;
        }

        public void Apply(PhotoData data)
        {
            metadata = data;
            if (Revision == 0)
            {
                FileBytes = data.Bytes;
                Stars = data.Stars;
                savedStars = data.Rejected ? -1 : Stars;
            }
            else
            {
                data.SetScore(savedStars);
                if (FileBytes > 0)
                    data.Bytes = FileBytes;
            }
        }
    }

    sealed class PhotoData
    {
        public int Width, Height, Orientation, Stars;
        public long Bytes;
        public string Camera, Date, Lens, Exposure, LensCorrection;
        // True only when the decoded samples have not passed through an ICC transform.
        public bool SourcePixels;
        public bool Rejected, Embedded, Sensor;
        public int ExifColor;
        public string ColorName;

        public void SetScore(int score)
        {
            Rejected = score == -1;
            Stars = Math.Max(0, score);
        }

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
            // An explicit XMP rejection overrides older EXIF ratings.
            int score = Number(Tag(m, "/xmp/xmp:Rating"), -2);
            if (score >= -1) return Math.Min(5, score);
            score = Number(Tag(m, ifd + "{ushort=18246}"), -1);
            if (score < 0)
                score = Rating.FromPercent(Number(Tag(m, ifd + "{ushort=18249}") ?? Tag(m, "/xmp/MicrosoftPhoto:Rating"), 0));
            return Math.Min(5, score);
        }

        // Files outside the preload window may never have been decoded in this session.
        internal static int ReadStars(string path)
        {
            if (Photo.IsRaw(path)) return Math.Max(0, Rating.ReadSidecar(path, 0));
            int sidecar = Rating.ReadSidecar(path, -2);
            if (sidecar >= -1) return Math.Max(0, sidecar);
            using (var input = new PhotoStream(path))
            {
                var frame = BitmapFrame.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                    BitmapCacheOption.None);
                return Math.Max(0, Score(frame.Metadata as BitmapMetadata, frame.Decoder is JpegBitmapDecoder ? "/app1/ifd/" : "/ifd/"));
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
            int score = Score(m, ifd);
            data.SetScore(path == null ? score : Rating.ReadSidecar(path, score));
            data.Camera = MetadataText(Tag(m, ifd + "{ushort=272}"));
            data.Lens = MetadataText(exif(42036));
            data.Date = MetadataText(exif(36867) ?? Tag(m, ifd + "{ushort=306}"));
            double f = Ratio(exif(33437)), t = Ratio(exif(33434)), lengthMm = Ratio(exif(37386));
            int iso = Number(exif(34855), 0);
            data.Exposure = FormatExposure(lengthMm, f, t, iso);
            return data;
        }

        internal static string FormatExposure(double lengthMm, double f, double t, int iso)
        {
            return string.Join("   ", new[]
            {
                lengthMm > 0 ? lengthMm.ToString("0.#") + " mm" : null,
                f > 0 ? "ƒ/" + f.ToString("0.#") : null,
                t > 0 ? (t < 0.5 ? "1/" + Math.Round(1 / t) : t.ToString("0.##")) + " s" : null,
                iso > 0 ? "ISO " + iso : null
            }.Where(s => s != null));
        }
    }
}
