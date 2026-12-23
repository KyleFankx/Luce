using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    static class Srgb
    {
        internal static double Linear(double x)
        {
            return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        }

        internal static byte Encode(double x)
        {
            x = Math.Max(0, Math.Min(1, x));
            return (byte)Math.Round(255 * (x < .0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - .055));
        }
    }

    sealed class ColorPipeline
    {
        public static readonly string[] Names =
        {
            "自动识别",
            "sRGB",
            "Adobe RGB (1998)",
            "Display P3",
            "ProPhoto RGB",
            "Rec. 709",
            "Rec. 2020"
        };
        // RGB profiles from saucecontrol/Compact-ICC-Profiles (CC0), revision bdd8466.
        static readonly string[] profiles =
        {
            null,
            null,
            "adobecompat-v2.icc",
            "displayp3compat-v2-magic.icc",
            "prophoto-v2-magic.icc",
            "rec709-v2-magic.icc",
            "rec2020compat-v2-magic.icc"
        };
        public readonly int Source;
        public readonly string Monitor;
        public readonly DateTime Modified;
        public readonly bool LensCorrection;

        public bool SameDisplay(ColorPipeline other)
        {
            return Source == other.Source && Monitor == other.Monitor && Modified == other.Modified;
        }

        public ColorPipeline(int source = 0, string monitor = null, bool lensCorrection = true)
        {
            Source = source;
            LensCorrection = lensCorrection;
            Monitor = monitor;
            if (monitor != null)
                Modified = File.GetLastWriteTimeUtc(monitor);
        }

        public string DisplayName { get { return Monitor == null ? "sRGB · 系统默认" : Path.GetFileName(Monitor); } }

        public static ColorContext Input(int space)
        {
            if (space <= 1)
                return new ColorContext(PixelFormats.Bgra32);
            return new ColorContext(new Uri("pack://application:,,,/" + profiles[space]));
        }

        public BitmapSource Convert(BitmapSource pixels, ColorContext embedded, PhotoData data)
        {
            int space = data.Sensor ? 1 : Source == 0 ? data.ExifColor : Source;
            if (space != 2 && Source == 0)
                space = 1;
            bool useEmbedded = Source == 0 && embedded != null;
            data.ColorName = useEmbedded ? "嵌入 ICC" : Names[space];
            if (Monitor == null && space == 1 && !useEmbedded) return pixels;
            try
            {
                var from = useEmbedded ? embedded : Input(space);
                if (Monitor != null)
                {
                    try
                    {
                        var to = new ColorContext(new Uri(Monitor));
                        return Transform(pixels, from, to);
                    }
                    catch (Exception)
                    {
                        data.ColorName += " · 显示配置异常，使用 sRGB";
                    }
                }

                return Transform(pixels, from, Input(1));
            }
            catch (Exception)
            {
                data.ColorName = "颜色转换失败 · 原始预览";
                return pixels;
            }
        }

        static BitmapSource Transform(BitmapSource pixels, ColorContext from, ColorContext to)
        {
            // Bound temporary input copies to 256 MiB per decoder, even for BGR32.
            long area = (long)pixels.PixelWidth * pixels.PixelHeight;
            int parts = Math.Min(8, Environment.ProcessorCount / 3);
            if (parts >= 3 && area >= 16000000 && area <= 64000000 && pixels.PixelHeight >= parts &&
                pixels.IsFrozen && (pixels.Format == PixelFormats.Bgr32 || pixels.Format == PixelFormats.Bgr24 || pixels.Format == PixelFormats.Rgb24))
            {
                try { return ConvertBands(pixels, from, to, parts); }
                catch (AggregateException error)
                {
                    System.Diagnostics.Trace.TraceWarning("Retrying ICC conversion: " + error.GetBaseException().Message);
                }
            }
            return new WriteableBitmap(new ColorConvertedBitmap(pixels, from, to, PixelFormats.Bgra32));
        }

        // Each worker runs the same WIC transform on disjoint rows, without resampling.
        internal static BitmapSource ConvertBands(BitmapSource pixels, ColorContext from, ColorContext to, int parts)
        {
            int w = pixels.PixelWidth, h = pixels.PixelHeight;
            var output = new WriteableBitmap(w, h, pixels.DpiX, pixels.DpiY, PixelFormats.Bgra32, null);
            output.Lock();
            try
            {
                IntPtr buffer = output.BackBuffer;
                int stride = output.BackBufferStride;
                Parallel.For(0, parts, i =>
                {
                    int y = (int)((long)i * h / parts);
                    int rows = (int)((long)(i + 1) * h / parts) - y;
                    var area = new Int32Rect(0, y, w, rows);
                    var destination = IntPtr.Add(buffer, checked(y * stride));
                    int length = checked(rows * stride);
                    pixels.CopyPixels(area, destination, length, stride);
                    // Snapshot the input before WIC writes the converted rows to the same region.
                    var rgb = BitmapSource.Create(w, rows, 96, 96, pixels.Format, null, destination, length, stride);
                    var converted = new ColorConvertedBitmap(rgb, from, to, PixelFormats.Bgra32);
                    converted.CopyPixels(Int32Rect.Empty, destination, length, stride);
                });
                output.AddDirtyRect(new Int32Rect(0, 0, w, h));
            }
            finally { output.Unlock(); }
            return output;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfo
        {
            public int Size;
            public int Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string Device;
        }

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateDC(string driver, string device, string port, IntPtr mode);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetICMProfile(IntPtr dc, ref int length, StringBuilder path);
        [DllImport("gdi32.dll")]
        static extern bool DeleteDC(IntPtr dc);
        public static ColorPipeline ForWindow(IntPtr handle, int source, bool lensCorrection)
        {
            var m = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromWindow(handle, 2), ref m)) return new ColorPipeline(source, null, lensCorrection);
            var dc = CreateDC("DISPLAY", m.Device, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return new ColorPipeline(source, null, lensCorrection);
            try
            {
                int n = 1024;
                var name = new StringBuilder(n);
                if (GetICMProfile(dc, ref n, name) && File.Exists(name.ToString()))
                {
                    string filename = name.ToString();
                    if (!string.Equals(Path.GetFileName(filename), "sRGB Color Space Profile.icm", StringComparison.OrdinalIgnoreCase))
                        return new ColorPipeline(source, filename, lensCorrection);
                }

                return new ColorPipeline(source, null, lensCorrection);
            }
            finally
            {
                DeleteDC(dc);
            }
        }
    }
}
