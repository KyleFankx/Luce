using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    // Each worker owns one LibRaw context from init through close.
    static class RawDecoder
    {
        internal const int MaxParallel = 2;
        static readonly SemaphoreSlim slots = new SemaphoreSlim(MaxParallel);

        // vcomp140 is already loaded as a dependency of the verified LibRaw module.
        [DllImport("vcomp140.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern void omp_set_num_threads(int count);
        [DllImport("vcomp140.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int omp_get_max_threads();

        delegate IntPtr Init(uint flags);
        delegate IntPtr ImageInfo(IntPtr state);
        delegate int Open(IntPtr state, [MarshalAs(UnmanagedType.LPWStr)] string path);
        delegate int OpenBuffer(IntPtr state, IntPtr data, UIntPtr length);
        delegate int Step(IntPtr state);
        delegate float Multiplier(IntPtr state, int index);
        delegate void Parameter(IntPtr state, int index, float value);
        delegate void Set(IntPtr state, int value);
        delegate IntPtr MakeImage(IntPtr state, out int error);
        delegate void Release(IntPtr pointer);

        static NativeCodec LoadCodec()
        {
            const string file = "libraw-74d0fbeeed5a-x64.dll";
            const string hash = "74D0FBEEED5AC320A11AD480AD4D39094347C7BE42D988EC1BA25B20787E5253";
            try { return new NativeCodec("raw", file, hash); }
            catch (System.ComponentModel.Win32Exception error)
            {
                // Missing DLL or entry point. Preload the verified runtime by absolute path
                // without changing the process DLL search path or installing anything.
                if (error.NativeErrorCode != 126 && error.NativeErrorCode != 127) throw;
                new NativeCodec("openmp", @"14.51.36231\vcomp140.dll",
                    "F96F3A14D88D8846F31F3AB38A490304CE7D6E4F70FAE4304C63E59C7AEA2D30");
                return new NativeCodec("raw", file, hash);
            }
        }

        // Load the verified codec and its runtime before resolving the OpenMP imports.
        static RawDecoder() { }
        static readonly NativeCodec codec = LoadCodec();
        static readonly Init init = codec.Export<Init>("libraw_init");
        static readonly Open open = codec.Export<Open>("libraw_open_wfile");
        static readonly OpenBuffer openBuffer = codec.Export<OpenBuffer>("libraw_open_buffer");
        static readonly Step unpack = codec.Export<Step>("libraw_unpack"), process = codec.Export<Step>("libraw_dcraw_process");
        static readonly Step width = codec.Export<Step>("libraw_get_raw_width"), height = codec.Export<Step>("libraw_get_raw_height");
        static readonly ImageInfo imageInfo = codec.Export<ImageInfo>("libraw_get_imgother");
        static readonly Multiplier white = codec.Export<Multiplier>("libraw_get_cam_mul");
        static readonly Parameter balance = codec.Export<Parameter>("libraw_set_user_mul"), gamma = codec.Export<Parameter>("libraw_set_gamma");
        static readonly Set color = codec.Export<Set>("libraw_set_output_color"), bits = codec.Export<Set>("libraw_set_output_bps");
        static readonly MakeImage make = codec.Export<MakeImage>("libraw_dcraw_make_mem_image");
        static readonly Release free = codec.Export<Release>("libraw_dcraw_clear_mem"), close = codec.Export<Release>("libraw_close");

        static void Check(int error)
        {
            if (error != 0) throw new InvalidDataException("LibRaw 无法解码该文件 (" + error + ")。");
        }

        internal static int Threads { get { return Math.Max(1, Math.Min(6, Environment.ProcessorCount / 4)); } }

        static BitmapSource Develop(string path, byte[] buffer, PhotoData data, bool correct)
        {
            var state = init(0);
            if (state == IntPtr.Zero) throw new OutOfMemoryException();
            IntPtr image = IntPtr.Zero;
            GCHandle pinned = default(GCHandle);
            try
            {
                if (buffer == null) Check(open(state, path));
                else
                {
                    pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                    Check(openBuffer(state, pinned.AddrOfPinnedObject(), (UIntPtr)buffer.Length));
                }
                if ((long)width(state) * height(state) > 150000000) throw new InvalidDataException("RAW 尺寸过大。");
                Check(unpack(state));
                // The embedded JPEG can omit exposure tags. libraw_imgother_t starts
                // with four floats in the pinned ABI: ISO, shutter, aperture, focal length.
                IntPtr info = imageInfo(state);
                if (info != IntPtr.Zero)
                {
                    var values = new float[4];
                    Marshal.Copy(info, values, 0, values.Length);
                    data.Exposure = PhotoData.FormatExposure(values[3], values[2], values[1], (int)Math.Round(values[0]));
                }
                // The RAW white balance multipliers apply to sensor channels, before the camera matrix.
                if (white(state, 0) > 0 && white(state, 1) > 0 && white(state, 2) > 0)
                    for (int i = 0; i < 4; i++)
                        balance(state, i, white(state, i) > 0 ? white(state, i) : white(state, 1));
                color(state, 1);
                gamma(state, 0, 1f / 2.4f);
                gamma(state, 1, 12.92f);
                bits(state, 8);
                Check(process(state));
                int error;
                image = make(state, out error);
                Check(error);
                if (image == IntPtr.Zero) throw new InvalidDataException();
                // make() owns a separate RGB buffer. Drop sensor memory before copying it to WPF.
                close(state);
                state = IntPtr.Zero;
                // libraw_processed_image_t: bitmap, height, width, channels, bits, byte count, RGB.
                int w = (ushort)Marshal.ReadInt16(image, 6), h = (ushort)Marshal.ReadInt16(image, 4);
                int bytes = Marshal.ReadInt32(image, 12);
                if (Marshal.ReadInt32(image) != 2 || Marshal.ReadInt16(image, 8) != 3 || Marshal.ReadInt16(image, 10) != 8
                    || w == 0 || h == 0 || bytes != (long)w * h * 3) throw new InvalidDataException("RAW 像素格式异常。");
                var rgb = IntPtr.Add(image, 16);
                if (correct && w > 1 && h > 1)
                {
                    // An unavailable profile must never turn a valid sensor render into a JPEG fallback.
                    try
                    {
                        var profile = RawPreview.ReadCorrections(path, buffer);
                        data.LensCorrection = profile == null ? "无可用的内嵌校正数据" : profile.Description;
                        if (profile != null) return LensRenderer.Render(rgb, w, h, profile);
                    }
                    catch (Exception failure)
                    {
                        if (failure.GetBaseException() is OutOfMemoryException) throw;
                        data.LensCorrection = "校正失败，显示未校正画面";
                        System.Diagnostics.Trace.TraceWarning("Lens correction: " + failure.GetBaseException().Message);
                    }
                }
                return BitmapSource.Create(w, h, 96, 96, PixelFormats.Rgb24, null, rgb, bytes, w * 3);
            }
            finally
            {
                if (image != IntPtr.Zero) free(image);
                if (state != IntPtr.Zero) close(state);
                if (pinned.IsAllocated) pinned.Free();
            }
        }

        public static Loaded Load(string path, int edge, ColorPipeline colors, bool thumbnail, bool measure, RawPreview raw, byte[] buffer = null)
        {
            var data = new PhotoData { Sensor = true, Orientation = 1, ExifColor = 1 };
            BitmapSource pixels;
            slots.Wait();
            try
            {
                // Do not let two developments each occupy every logical processor.
                int previous = omp_get_max_threads();
                omp_set_num_threads(Math.Min(previous, Threads));
                try { pixels = Develop(path, buffer, data, colors.LensCorrection); }
                finally { omp_set_num_threads(previous); }
            }
            finally { slots.Release(); }
            if (!pixels.IsFrozen) pixels.Freeze();
            data.Width = pixels.PixelWidth;
            data.Height = pixels.PixelHeight;
            data.Bytes = buffer == null ? new FileInfo(path).Length : buffer.Length;
            if (path != null) data.SetScore(Rating.ReadSidecar(path, 0));
            if (raw != null)
            {
                data.Camera = raw.Camera;
                data.Date = raw.Date;
                data.Lens = raw.Lens;
                if (raw.FullExposure || string.IsNullOrEmpty(data.Exposure)) data.Exposure = raw.Exposure;
            }
            var bins = measure ? Histogram.Measure(pixels) : null;
            if (edge > 0 && Math.Max(data.W, data.H) > edge)
            {
                double factor = edge / (double)Math.Max(data.W, data.H);
                pixels = new WriteableBitmap(new TransformedBitmap(pixels, new ScaleTransform(factor, factor)));
            }
            var converted = colors.Convert(pixels, null, data);
            data.SourcePixels = converted == pixels;
            var image = Decoder.Prepare(converted, edge == 0);
            return new Loaded { Image = image, Data = data, Bins = bins, Thumbnail = thumbnail ? Decoder.Thumbnail(image) : null };
        }
    }
}
