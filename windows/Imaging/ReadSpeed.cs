using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Luce
{
    // Count device and file reads once, excluding replays of encoded buffers in RAM.
    sealed class PhotoStream : Stream
    {
        static long total;
        public static long Total { get { return Interlocked.Read(ref total); } }

        public static void CountTransfer(int bytes) { Interlocked.Add(ref total, bytes); }

        public static byte[] ReadFile(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan))
            {
                if (stream.Length == 0) throw new EndOfStreamException();
                if (stream.Length > (512L << 20)) return null;
                var data = new byte[(int)stream.Length];
                for (int at = 0; at < data.Length;)
                {
                    int n = stream.Read(data, at, data.Length - at);
                    if (n == 0) throw new EndOfStreamException();
                    CountTransfer(n);
                    at += n;
                }
                return data;
            }
        }

        Stream file;
        readonly long start, length;
        public PhotoStream(string path, long offset = 0, long count = -1, byte[] bytes = null)
        {
            file = bytes == null
                ? (Stream)new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536)
                : new MemoryStream(bytes, false);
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
            if (file == null) throw new ObjectDisposedException("PhotoStream");
            int bytes = file.Read(buffer, offset, (int)Math.Min(count, Math.Max(0, length - Position)));
            if (file is FileStream) Interlocked.Add(ref total, bytes);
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
            if (disposing && file != null)
            {
                file.Dispose();
                file = null; // A WIC frame may retain this wrapper after OnLoad.
            }
            base.Dispose(disposing);
        }
    }

    sealed class PreloadPolicy
    {
        public const int DefaultCount = 25, MaxCount = 100;
        public readonly int BeforeCount, AfterCount, RenderBefore, RenderAfter;
        public readonly bool Automatic;
        public PreloadPolicy(int before = DefaultCount, int after = DefaultCount, bool automatic = false,
            int? renderBefore = null, int? renderAfter = null)
        {
            BeforeCount = Math.Max(0, Math.Min(MaxCount, before));
            AfterCount = Math.Max(0, Math.Min(MaxCount, after));
            RenderBefore = Math.Max(0, Math.Min(BeforeCount, renderBefore ?? BeforeCount));
            RenderAfter = Math.Max(0, Math.Min(AfterCount, renderAfter ?? AfterCount));
            Automatic = automatic;
        }
        // Editing the render range grows the read range when needed. Reducing
        // the read range instead clamps the dependent render range on that side.
        public PreloadPolicy WithCounts(bool render, int before, int after)
        {
            if (render)
                return new PreloadPolicy(Math.Max(before, BeforeCount), Math.Max(after, AfterCount),
                    Automatic, before, after);
            return new PreloadPolicy(before, after, Automatic, RenderBefore, RenderAfter);
        }

        public PreloadPolicy Reset(bool automatic)
        {
            return new PreloadPolicy(BeforeCount, AfterCount, automatic, RenderBefore, RenderAfter);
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
        public void Observe(double elapsedMs)
        {
            if (!Automatic) return;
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
        }
    }
}
