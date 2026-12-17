using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace Luce
{
    static class OriginalMemory
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public long Total, Available, Commit, FreeCommit, Virtual, FreeVirtual, Extended;
        }

        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        // Budget at least four bytes per pixel, including RGB frames converted for display.
        internal static long Bytes(BitmapSource image)
        {
            return (long)image.PixelWidth * image.PixelHeight * Math.Max(4, (image.Format.BitsPerPixel + 7) / 8);
        }

        static long FrameBytes(Photo photo)
        {
            if (photo.Original != null) return Bytes(photo.Original);
            // Width and height alone underestimate high-bit-depth frames after eviction.
            if (photo.LastFrameBytes > 0) return photo.LastFrameBytes;
            return photo.Data == null ? 0 : (long)photo.Data.W * photo.Data.H * 4;
        }

        static long AlternateBytes(Photo photo)
        {
            return photo.Inspection == null ? 0 : Bytes(photo.Inspection.Image);
        }

        public static long Budget(IEnumerable<Photo> resident, IEnumerable<byte[]> files, int workers)
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            long budget = 1024L << 20;
            if (GlobalMemoryStatusEx(ref status))
            {
                // Leave space for Windows, other applications and transient decoder buffers.
                long free = Math.Min(status.Available, status.FreeCommit);
                long reserve = Math.Min(2048L << 20, status.Total / 5);
                // Reserve codec scratch space and up to 256 MiB per parallel ICC input.
                long transient = (long)workers * (256L << 20);
                long retained = resident.Sum(p => FrameBytes(p) + AlternateBytes(p)) + files.Sum(b => b.LongLength);
                budget = Math.Min(status.Total * 2 / 3, retained + free - reserve) - transient;
            }
            return budget;
        }

        // Spend the budget on display frames and the outer preload window first.
        public static bool Trim(List<Photo> render, int pinned, List<Photo> preload, ref long budget)
        {
            // A small current JPEG says little about the next unmeasured RAW frame.
            long typical = Math.Max(128L << 20, render.Max(p => FrameBytes(p)));
            int count = Fit(render, pinned, ref budget, photo =>
            {
                long size = FrameBytes(photo);
                return (size > 0 ? size : typical) + AlternateBytes(photo);
            });
            // Remember measured sizes after eviction so oversized files are not retried every tick.
            int loaded = Fit(preload, 0, ref budget, p => p.FileBytes > 0 ? p.FileBytes : 32L << 20);
            bool limited = count < render.Count || loaded < preload.Count;
            render.RemoveRange(count, render.Count - count);
            preload.RemoveRange(loaded, preload.Count - loaded);
            return limited;
        }

        static int Fit(List<Photo> order, int pinned, ref long budget, Func<Photo, long> cost)
        {
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i].Broken) continue;
                long size = cost(order[i]);
                if (i >= pinned && size > budget) return i;
                budget -= size;
            }
            return order.Count;
        }
    }
}
