using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    // Official libjpeg-turbo 3.2.1 x64 binary. Resolve exports only from the verified file.
    static class Turbo
    {
        const string Hash = "3DD7A8A99DD744B4F53D8C8108CCA703ABE25C99CC526FC6BFC49CE681F975FD";
        delegate IntPtr Initialize(int operation);
        delegate int SetParameter(IntPtr handle, int key, int value);
        delegate int CompressPixels(IntPtr handle, IntPtr source, int width, int pitch, int height, int format, ref IntPtr output, ref UIntPtr size);
        delegate void Release(IntPtr obj);
        static readonly Initialize Init;
        static readonly SetParameter Set;
        static readonly CompressPixels Compress;
        static readonly Release Free, Destroy;
        static Turbo()
        {
            var codec = new NativeCodec("jpeg", "turbojpeg-3.2.1-x64.dll", Hash);
            Init = codec.Export<Initialize>("tj3Init");
            Set = codec.Export<SetParameter>("tj3Set");
            Compress = codec.Export<CompressPixels>("tj3Compress8");
            Free = codec.Export<Release>("tj3Free");
            Destroy = codec.Export<Release>("tj3Destroy");
        }

        public static byte[] Encode(IntPtr pixels, int width, int height, int quality, bool chroma444, bool optimize)
        {
            const int qualityParam = 3, subsamplingParam = 4, optimizeParam = 11, bgr = 1;
            IntPtr handle = Init(0), jpeg = IntPtr.Zero;
            UIntPtr size = UIntPtr.Zero;
            if (handle == IntPtr.Zero)
                throw new IOException("无法初始化 JPEG 编码器");
            try
            {
                if (Set(handle, qualityParam, quality) != 0 ||
                    Set(handle, subsamplingParam, chroma444 ? 0 : 2) != 0 ||
                    Set(handle, optimizeParam, optimize ? 1 : 0) != 0 ||
                    Compress(handle, pixels, width, width * 3, height, bgr, ref jpeg, ref size) != 0)
                    throw new IOException("JPEG 编码失败");
                var bytes = new byte[checked((int)size.ToUInt64())];
                Marshal.Copy(jpeg, bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                if (jpeg != IntPtr.Zero)
                    Free(jpeg);
                Destroy(handle);
            }
        }
    }

    sealed class Compressed
    {
        public byte[] Bytes;
        public int Quality, Width, Height;
        public string Codec;
        public static Compressed Create(BitmapSource image, int quality, long limit, bool chroma444, bool review = false)
        {
            int width = image.PixelWidth, height = image.PixelHeight;
            var bgr = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
            int length = checked(width * height * 3);
            IntPtr rgb = Marshal.AllocHGlobal(length);
            GC.AddMemoryPressure(length);
            try
            {
                bgr.CopyPixels(Int32Rect.Empty, rgb, length, width * 3);
                bool native = true;
                Func<int, byte[]> encode = q =>
                {
                    if (native)
                    {
                        try
                        {
                            return Turbo.Encode(rgb, width, height, q, chroma444, true);
                        }
                        catch (TypeInitializationException)
                        {
                            native = false;
                        }
                    }

                    if (chroma444)
                        throw new IOException("4:4:4 编码器不可用，请切换到标准色度。");
                    var fallback = new JpegBitmapEncoder { QualityLevel = q };
                    fallback.Frames.Add(BitmapFrame.Create(bgr, null, null, null));
                    using (var output = new MemoryStream())
                    {
                        fallback.Save(output);
                        return output.ToArray();
                    }
                };
                var result = new Compressed { Width = width, Height = height };
                int low = review ? 78 : 1, high = quality;
                int qTry = quality;
                while (low <= high)
                {
                    byte[] bytes = encode(qTry);
                    if (limit <= 0 || bytes.Length <= limit || (review && qTry == low && result.Bytes == null))
                    {
                        result.Bytes = bytes;
                        result.Quality = qTry;
                        low = qTry + 1;
                    }
                    else
                        high = qTry - 1;
                    qTry = (low + high) / 2;
                }

                if (result.Bytes == null)
                    throw new InvalidOperationException("目标过小，请提高体积上限。已保留原分辨率。");
                result.Codec = native ? "libjpeg-turbo" : "Windows JPEG";
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(rgb);
                GC.RemoveMemoryPressure(length);
            }
        }

        public void WriteNew(string path)
        {
            if (File.Exists(path))
                throw new IOException("文件已存在，请选择新的文件名。");
            string temp = Path.Combine(Path.GetDirectoryName(path), ".luce-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temp, Bytes);
                File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
    }
}
