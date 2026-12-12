using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Luce
{
    // Count bytes returned to the decoder, including partial RAW reads and OS cache hits.
    sealed class PhotoStream : Stream
    {
        static long total;
        public static long Total { get { return Interlocked.Read(ref total); } }

        readonly FileStream file;
        readonly long start, length;
        public PhotoStream(string path, long offset = 0, long count = -1)
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
            start = offset;
            length = count < 0 ? file.Length : count;
            file.Position = start;
        }

        public override bool CanRead
        {
            get { return true; }
        }

        public override bool CanSeek
        {
            get { return true; }
        }

        public override bool CanWrite
        {
            get { return false; }
        }

        public override long Length
        {
            get { return length; }
        }

        public override long Position
        {
            get { return file.Position - start; }

            set
            {
                if (value < 0)
                    throw new IOException();
                file.Position = checked(start + value);
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = checked(offset + (origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? Position : length));
            return Position;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int bytes = file.Read(buffer, offset, (int)Math.Min(count, Math.Max(0, length - Position)));
            Interlocked.Add(ref total, bytes);
            return bytes;
        }

        public override void Flush()
        {
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                file.Dispose();
            base.Dispose(disposing);
        }
    }

    sealed class PreloadPolicy
    {
        public const int DefaultCount = 25, MaxCount = 100;
        public readonly int BeforeCount, AfterCount;
        public readonly bool Automatic;
        public PreloadPolicy(int before = DefaultCount, int after = DefaultCount, bool automatic = false)
        {
            BeforeCount = Math.Max(0, Math.Min(MaxCount, before));
            AfterCount = Math.Max(0, Math.Min(MaxCount, after));
            Automatic = automatic;
        }
        const double TargetMs = 300;
        readonly Stopwatch clock = Stopwatch.StartNew();
        long lastMove, lastSlow;
        int misses, slow, fast;
        bool expanded;
        public int Before { get { return expanded ? Math.Max(45, BeforeCount) : BeforeCount; } }

        public int After { get { return expanded ? Math.Max(30, AfterCount) : AfterCount; } }

        void Expand()
        {
            expanded = true;
            lastSlow = clock.ElapsedMilliseconds;
            fast = 0;
        }

        public void Navigate(bool adjacent, bool ready)
        {
            if (!Automatic) return;
            long now = clock.ElapsedMilliseconds;
            if (adjacent && !ready && now - lastMove <= TargetMs * 1.5)
                misses++;
            else
                misses = 0;
            if (misses >= 2)
                Expand();
            lastMove = now;
        }

        // Hysteresis prevents repeated expansion/eviction on a borderline card.
        public bool Observe(double elapsedMs)
        {
            if (!Automatic) return false;
            bool previous = expanded;
            if (elapsedMs >= TargetMs)
            {
                fast = 0;
                if (++slow >= 3)
                    Expand();
            }
            else
            {
                slow = 0;
                if (elapsedMs <= TargetMs * .65)
                    fast++;
                else
                    fast = 0;
                if (fast >= 16 && clock.ElapsedMilliseconds - lastSlow >= 10000 && misses == 0)
                    expanded = false;
            }

            return previous != expanded;
        }
    }
}
