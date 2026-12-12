using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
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
        public ColorPipeline(int source = 0, string monitor = null)
        {
            Source = source;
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
                        return new WriteableBitmap(new ColorConvertedBitmap(pixels, from, to, PixelFormats.Bgra32));
                    }
                    catch (Exception)
                    {
                        data.ColorName += " · 显示配置异常，使用 sRGB";
                    }
                }

                return new WriteableBitmap(new ColorConvertedBitmap(pixels, from, Input(1), PixelFormats.Bgra32));
            }
            catch (Exception)
            {
                data.ColorName = "颜色转换失败 · 原始预览";
                return pixels;
            }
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
        public static ColorPipeline ForWindow(IntPtr handle, int source)
        {
            var m = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromWindow(handle, 2), ref m)) return new ColorPipeline(source);
            var dc = CreateDC("DISPLAY", m.Device, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return new ColorPipeline(source);
            try
            {
                int n = 1024;
                var name = new StringBuilder(n);
                if (GetICMProfile(dc, ref n, name) && File.Exists(name.ToString()))
                {
                    string filename = name.ToString();
                    if (!string.Equals(Path.GetFileName(filename), "sRGB Color Space Profile.icm", StringComparison.OrdinalIgnoreCase))
                        return new ColorPipeline(source, filename);
                }

                return new ColorPipeline(source);
            }
            finally
            {
                DeleteDC(dc);
            }
        }
    }
}
