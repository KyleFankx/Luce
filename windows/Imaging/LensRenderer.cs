using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    static class LensRenderer
    {
        static readonly float[] linear = Enumerable.Range(0, 256).Select(i => (float)(65535 * Srgb.Linear(i / 255.0))).ToArray();
        static readonly byte[] encoded = Enumerable.Range(0, 65536).Select(i => Srgb.Encode(i / 65535.0)).ToArray();

        // The perimeter spans every radius from the nearest edge to the far corner.
        // Find the widest view whose entire perimeter maps inside the source.
        static double Fit(LensProfile profile, double edge)
        {
            if (!profile.HasDistortion) return 1;
            double lo = .5, hi = 1.25;
            for (int i = 0; i < 22; i++)
            {
                double zoom = (lo + hi) / 2;
                bool fits = true;
                for (int j = 0; j <= 128 && fits; j++)
                {
                    double radius = edge + (1 - edge) * j / 128;
                    double scale = zoom * profile.Scale(zoom * radius);
                    fits = scale > 0 && scale <= 1;
                }
                if (fits) lo = zoom;
                else hi = zoom;
            }
            return lo;
        }

        // RGB24 belongs to LibRaw until the caller frees the frame. Write directly
        // into the final BGR32 bitmap, without retaining another full-sized buffer.
        public static unsafe BitmapSource Render(IntPtr rgb, int width, int height, LensProfile profile)
        {
            if (rgb == IntPtr.Zero || width < 2 || height < 2 || (long)width * height > 150000000)
                throw new ArgumentException("Invalid RAW dimensions");
            double cx = (width - 1) * .5, cy = (height - 1) * .5;
            double diagonal = Math.Sqrt(cx * cx + cy * cy);
            double zoom = Fit(profile, Math.Min(cx, cy) / diagonal);
            var output = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
            output.Lock();
            try
            {
                IntPtr destination = output.BackBuffer;
                int stride = output.BackBufferStride;
                var options = new ParallelOptions { MaxDegreeOfParallelism = RawDecoder.Threads };
                Parallel.For(0, height, options, y =>
                {
                    byte* pixel = (byte*)destination + y * stride;
                    double dy = y - cy;
                    for (int x = 0; x < width; x++, pixel += 4)
                    {
                        double dx = x - cx;
                        double radius = Math.Sqrt(dx * dx + dy * dy) / diagonal;
                        double scale = zoom * profile.Scale(zoom * radius);
                        float gain = (float)profile.Gain(radius * scale);
                        if (!profile.HasDistortion)
                        {
                            byte* src = (byte*)rgb + 3 * (y * width + x);
                            for (int channel = 0; channel < 3; channel++)
                                pixel[2 - channel] = Encode(gain * linear[src[channel]]);
                            pixel[3] = 255;
                            continue;
                        }
                        double sx = Math.Max(0, Math.Min(width - 1, cx + dx * scale));
                        double sy = Math.Max(0, Math.Min(height - 1, cy + dy * scale));
                        Sample((byte*)rgb, width, height, sx, sy, gain, pixel);
                    }
                });
                output.AddDirtyRect(new Int32Rect(0, 0, width, height));
            }
            finally { output.Unlock(); }
            output.Freeze();
            return output;
        }

        static byte Encode(float value)
        {
            return encoded[Math.Max(0, Math.Min(65535, (int)(value + .5f)))];
        }

        // Catmull-Rom interpolation in linear light, with replicated boundary pixels.
        static float Cubic(float a, float b, float c, float d, float t)
        {
            return b + .5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
        }

        static unsafe float Row(byte* b, int a, int c, int d, float t)
        {
            return Cubic(linear[b[a]], linear[*b], linear[b[c]], linear[b[d]], t);
        }

        static unsafe void Sample(byte* rgb, int w, int h, double sx, double sy, float gain, byte* target)
        {
            int x = (int)sx, y = (int)sy, stride = w * 3;
            float u = (float)(sx - x), v = (float)(sy - y);
            int left = x > 0 ? -3 : 0, right = x + 1 < w ? 3 : 0, last = x + 2 < w ? 6 : right;
            byte* b = rgb + y * stride + x * 3;
            byte* a = y > 0 ? b - stride : b;
            byte* c = y + 1 < h ? b + stride : b;
            byte* d = y + 2 < h ? c + stride : c;
            for (int i = 0; i < 3; i++)
            {
                float value = gain * Cubic(Row(a + i, left, right, last, u), Row(b + i, left, right, last, u),
                    Row(c + i, left, right, last, u), Row(d + i, left, right, last, u), v);
                target[2 - i] = Encode(value);
            }
            target[3] = 255;
        }
    }
}
