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
            // An embedded JPEG thumbnail can be much smaller than the RAW sensor.
            return photo.Data == null || photo.EmbeddedFallback ? 0 : (long)photo.Data.W * photo.Data.H * 4;
        }

        static long AlternateBytes(Photo photo)
        {
            return photo.Inspection == null ? 0 : Bytes(photo.Inspection.Image);
        }

        const long MiB = 1L << 20;
        internal const int MaxGiB = 512;

        internal static long Resident(IEnumerable<Photo> resident, IEnumerable<byte[]> files)
        {
            return resident.Sum(p => FrameBytes(p) + AlternateBytes(p)) + files.Sum(b => b.LongLength);
        }

        public static long Budget(long retained, int limitGiB, int workers, bool decoding, out bool parallelRaw, out bool atCap)
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            parallelRaw = atCap = false;
            if (!GlobalMemoryStatusEx(ref status)) return 1024 * MiB;
            long free = Math.Min(status.Available, status.FreeCommit);
            parallelRaw = free >= (3L << 30) && (limitGiB == 0 || limitGiB >= 3);
            long budget = Capacity(status.Total, free, retained, limitGiB, workers, decoding);
            atCap = budget == Limit(status.Total, limitGiB);
            return budget;
        }

        static long Limit(long total, int limitGiB)
        {
            return limitGiB > 0 ? (long)limitGiB << 30 : total * 2 / 3;
        }

        // Leave a gap between growing the window and evicting existing frames.
        // Decoder scratch space can temporarily reduce free commit while work is in flight.
        internal static long Capacity(long total, long free, long retained, int limitGiB, int workers, bool decoding)
        {
            long reserve = Math.Min(2048 * MiB, total / 5);
            long growth = free - reserve - workers * 256 * MiB;
            long emergency = decoding ? reserve / 4 : reserve / 2;
            long change = free < emergency ? free - emergency : Math.Max(0, growth);
            return Math.Max(0, Math.Min(Limit(total, limitGiB), retained + change));
        }

        // A frame that no longer fits can still keep its smaller encoded file.
        public static bool Trim(List<Photo> render, int pinned, List<Photo> preload, ref long budget)
        {
            // A small current JPEG says little about the next unmeasured RAW frame.
            long typical = Math.Max(128L << 20, render.Max(p => FrameBytes(p)));
            int count = Fit(render, pinned, ref budget, photo =>
            {
                long size = FrameBytes(photo);
                if (size == 0) size = typical;
                if (photo.Original == null) size = Math.Max(size, photo.FileBytes);
                return size + AlternateBytes(photo);
            });
            if (count < render.Count)
                preload.InsertRange(0, render.GetRange(count, render.Count - count));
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
