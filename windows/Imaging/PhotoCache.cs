using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Luce
{
    // The dispatcher owns the queue and every published bitmap. Workers only decode local data.
    sealed class PhotoCache
    {
        internal const int ThumbnailDecodeEdge = 1536;
        const int ThumbLimit = 160;
        readonly int workers = Math.Max(2, Math.Min(Environment.ProcessorCount / 2, 4));
        readonly Action<Photo> changed;
        readonly HashSet<Photo> running = new HashSet<Photo>();
        readonly HashSet<Photo> originals = new HashSet<Photo>();
        readonly HashSet<Photo> thumbnails = new HashSet<Photo>();
        readonly List<Photo> renderQueue = new List<Photo>();
        readonly List<Photo> visible = new List<Photo>();
        readonly List<Photo> readQueue = new List<Photo>();
        readonly Dictionary<Photo, byte[]> files = new Dictionary<Photo, byte[]>();
        readonly HashSet<Photo> streamOnly = new HashSet<Photo>();
        public PreloadPolicy Policy = new PreloadPolicy();
        List<Photo> collection;
        Photo[] pinned = new Photo[0];
        Photo focus;
        int index, direction, thumbWorkers;
        Photo reading, cameraReading, cameraTile;
        public int MemoryGiB;
        public long Capacity { get; private set; }
        public long Used { get { return OriginalMemory.Resident(originals, files.Values); } }
        public int RenderTarget { get; private set; }
        public int LoadTarget { get; private set; }
        public bool RenderLimited { get { return renderQueue.Count < RenderTarget; } }
        public bool ReadLimited { get { return renderQueue.Count + readQueue.Count < LoadTarget; } }
        public string LimitReason
        {
            get
            {
                if (!atCap) return "为系统和解码预留内存";
                return MemoryGiB == 0 ? "已达自动缓存上限" : "已达缓存上限";
            }
        }
        bool parallelRaw, atCap;
        public int Ready { get { return originals.Count; } }
        public int LoadedCount { get { return Ready + files.Keys.Count(p => p.Original == null); } }
        public int EmbeddedCount { get { return originals.Count(p => p.EmbeddedFallback); } }
        public int FailedCount { get { return renderQueue.Count(p => p.Broken) + readQueue.Count(p => p.Broken); } }
        bool pumping, reschedule;
        public bool ShowHistogram { get; set; }
        public bool LimitedRendering { get; set; }
        public bool FramePressure { get; set; }
        public bool Background { get; set; }

        bool SplitWindow { get { return readQueue.Count > 0; } }
        public int Before { get { return Policy.Before; } }
        public int After { get { return Policy.After; } }
        public ColorPipeline Colors { get; private set; }

        public PhotoCache(Action<Photo> invalidate)
        {
            changed = invalidate;
            Colors = new ColorPipeline();
        }

        public void ChangeColors(ColorPipeline colors)
        {
            bool sameDisplay = colors.SameDisplay(Colors);
            Colors = colors;
            if (!sameDisplay) { ClearImages(); return; }

            // The lens switch changes sensor renders only. Retain encoded files and JPEGs.
            foreach (var photo in originals.Where(p => Photo.IsRaw(p.FileName)).ToArray())
            {
                // Keep an explicitly selected in-camera preview while rebuilding its RAW alternate.
                if (photo.EmbeddedFallback)
                {
                    photo.Inspection = null;
                    continue;
                }
                photo.ReleaseOriginal();
                originals.Remove(photo);
            }
            foreach (var photo in thumbnails.Where(p => p.OriginalThumb && Photo.IsRaw(p.FileName) && !p.EmbeddedFallback).ToArray())
            {
                photo.Thumb = null;
                photo.OriginalThumb = false;
                thumbnails.Remove(photo);
            }
        }

        void ClearImages()
        {
            if (focus != null) focus.Inspection = null;
            foreach (var photo in pinned) photo.Inspection = null;
            foreach (var photo in originals) photo.ReleaseOriginal();
            foreach (var photo in thumbnails) photo.Thumb = null;
            originals.Clear();
            files.Clear();
            streamOnly.Clear();
            readQueue.Clear();
            thumbnails.Clear();
            LoadTarget = RenderTarget = 0;
            Capacity = 0;
        }

        public void Clear()
        {
            ClearImages();
            visible.Clear();
            renderQueue.Clear();
            pinned = new Photo[0];
            focus = null;
            collection = null;
            Policy = Policy.Reset(Policy.Automatic);
        }

        // Only for an additive merge. All current Photo objects remain in the new list.
        public void Reindex(List<Photo> merged)
        {
            collection = merged;
        }

        public void Plan(List<Photo> photos, int selected, int travel, int start, int stop,
            Photo[] onScreen, int pendingIndex = -1, Photo alternate = null)
        {
            if (photos != collection) Clear();
            // Prioritize the requested frame without moving the window until it is shown.
            int target = pendingIndex < 0 ? selected : pendingIndex;
            var current = alternate ?? (target < 0 ? null : photos[target]);
            // Only the temporary Ctrl+R alternate is tied to a visible pane.
            if (focus != null && current != focus && !onScreen.Contains(focus)) focus.Inspection = null;
            foreach (var photo in pinned)
                if (photo != current && !onScreen.Contains(photo)) photo.Inspection = null;
            if (focus != null && current != null && focus != current && target != index)
                Policy.Navigate(Math.Abs(index - target) == 1, current.Original != null || files.ContainsKey(current));

            collection = photos;
            index = selected;
            direction = travel;
            focus = current;
            pinned = onScreen;
            visible.Clear();
            for (int i = Math.Max(0, start); i < Math.Min(photos.Count, stop); i++) visible.Add(photos[i]);
            Rebuild();
            Pump();
        }

        void AddOffset(int offset)
        {
            int i = index + offset;
            if (offset < -Before || offset > After || i < 0 || i >= collection.Count) return;
            var photo = collection[i];
            if (photo == focus || pinned.Contains(photo)) return;
            if (offset >= -Policy.RenderBefore && offset <= Policy.RenderAfter) renderQueue.Add(photo);
            else readQueue.Add(photo);
        }

        void Rebuild()
        {
            renderQueue.Clear();
            readQueue.Clear();
            if (focus == null) return;
            renderQueue.Add(focus);
            foreach (var photo in pinned) if (photo != focus) renderQueue.Add(photo);
            int required = renderQueue.Count;
            for (int distance = 1; distance <= Math.Max(Before, After); distance++)
            {
                AddOffset(distance * direction);
                AddOffset(-distance * direction);
            }
            // Full bitmaps have priority over the outer window of encoded files.
            // A memory shortage never reduces the resolution of a displayed frame.
            RenderTarget = renderQueue.Count;
            LoadTarget = RenderTarget + readQueue.Count;
            Capacity = OriginalMemory.Budget(Used, MemoryGiB, workers, ActiveDecoders > 0, out parallelRaw, out atCap);
            long budget = Capacity;
            OriginalMemory.Trim(renderQueue, required, readQueue, ref budget);
            foreach (var photo in files.Keys.Where(p => !readQueue.Contains(p) && !renderQueue.Contains(p)).ToArray())
                files.Remove(photo);
            streamOnly.RemoveWhere(p => !readQueue.Contains(p) && !renderQueue.Contains(p));
            foreach (var photo in originals.Where(p => !renderQueue.Contains(p)).ToArray())
            {
                photo.ReleaseOriginal();
                originals.Remove(photo);
            }
            // A rendered photo can move back into the file-only window. Reuse its
            // encoded bytes if there is room, never at the expense of another frame.
            foreach (var photo in originals)
            {
                byte[] bytes;
                if (!files.TryGetValue(photo, out bytes)) continue;
                if (SplitWindow && bytes.LongLength <= budget) budget -= bytes.LongLength;
                else files.Remove(photo);
            }
            if (thumbnails.Count <= ThumbLimit) return;
            foreach (var photo in thumbnails.Where(p => !visible.Contains(p) && !renderQueue.Contains(p)).ToArray())
            {
                photo.Thumb = null;
                thumbnails.Remove(photo);
            }
        }

        bool MissingThumb(Photo p)
        {
            return p.Thumb == null && !p.ThumbFailed && !renderQueue.Contains(p) && !p.Broken && !running.Contains(p) &&
                (!p.IsCamera || cameraReading == null || files.ContainsKey(p)) &&
                (!readQueue.Contains(p) || files.ContainsKey(p) || streamOnly.Contains(p));
        }

        void Pump()
        {
            if (focus == null) return;
            if (pumping) { reschedule = true; return; }
            pumping = true;
            try
            {
                // A tiny file can complete synchronously during scheduling.
                do
                {
                    reschedule = false;
                    ScheduleLoads();
                } while (reschedule);
            }
            finally { pumping = false; }
        }

        public void CheckMemory()
        {
            if (focus == null) return;
            Rebuild();
            Pump();
        }

        int WorkerLimit { get { return FramePressure || Background ? 1 : LimitedRendering ? 2 : workers; } }
        int ActiveDecoders { get { return running.Count - (reading == null ? 0 : 1) - (cameraReading == null ? 0 : 1); } }

        // Called on the dispatcher. Workers capture the array, never the mutable dictionary.
        public byte[] Buffered(Photo photo)
        {
            byte[] data;
            return files.TryGetValue(photo, out data) ? data : null;
        }

        bool NeedsRead(Photo p)
        {
            return !files.ContainsKey(p) && !streamOnly.Contains(p) &&
                (p.IsCamera || SplitWindow || Rating.IsJpeg(p.Name) || Photo.IsRaw(p.Name));
        }

        // A slow USB request must not block the local disk reader.
        bool ReaderFree(Photo p)
        {
            return p.IsCamera ? cameraReading == null && cameraTile == null : reading == null;
        }

        void ScheduleLoads()
        {
            int limit = WorkerLimit;
            int active = ActiveDecoders;
            int rawActive = running.Count(p => p != reading && p != cameraReading && Photo.IsRaw(p.Name));
            int rawLimit = parallelRaw && limit > 1 && Environment.ProcessorCount >= 8 ? RawDecoder.MaxParallel : 1;
            if (limit == 2 && renderQueue.Any(p => !p.LoadFinished && !Photo.IsRaw(p.Name))) rawLimit = 1;
            bool nearRead = false;
            int queuedRaw = 0, queuedImages = 0;
            for (int i = 0; i < renderQueue.Count; i++)
            {
                var photo = renderQueue[i];
                if (photo.Original != null || photo.Broken || running.Contains(photo)) continue;
                bool raw = Photo.IsRaw(photo.Name);
                if (NeedsRead(photo))
                {
                    nearRead = true;
                    // Stage one file per RAW worker. A RAW backlog must not starve nearby JPEGs.
                    if (ReaderFree(photo) &&
                        (photo == focus || (raw ? queuedRaw < rawLimit : queuedImages < limit)))
                        ReadAhead(photo);
                    continue;
                }
                if ((raw && rawActive >= rawLimit) || (active >= limit && (photo != focus || active > limit)))
                {
                    if (raw) queuedRaw++;
                    else queuedImages++;
                    continue;
                }
                Decode(photo, false);
                if (raw) rawActive++;
                active++;
            }
            if (!FramePressure && !nearRead)
            {
                var next = readQueue.FirstOrDefault(p => !p.Broken && !running.Contains(p) &&
                    !files.ContainsKey(p) && !streamOnly.Contains(p) && ReaderFree(p));
                if (next != null) ReadAhead(next);
            }
            // A distant filmstrip scroll can request thumbnails outside the original window.
            if (thumbWorkers == 0 && active < limit && !FramePressure)
            {
                var tile = visible.FirstOrDefault(p => MissingThumb(p) && (!Photo.IsRaw(p.Name) || rawActive < rawLimit));
                if (tile != null) Decode(tile, true);
            }
        }

        async void ReadAhead(Photo photo)
        {
            running.Add(photo);
            if (photo.IsCamera) cameraReading = photo;
            else reading = photo;
            byte[] data = null;
            bool failed = false;
            var watch = Stopwatch.StartNew();
            try { data = await Task.Run(() => photo.CameraBytes() ?? PhotoStream.ReadFile(photo.FileName)); }
            catch (Exception error) { failed = true; Trace.TraceWarning("Preload: " + error.Message); }
            finally
            {
                running.Remove(photo);
                if (photo.IsCamera) cameraReading = null;
                else reading = null;
            }

            // Selection may have advanced into the file while it was being read.
            if (focus != null && (readQueue.Contains(photo) || renderQueue.Contains(photo)))
            {
                if (failed)
                {
                    photo.Broken = photo.ThumbFailed = true;
                    changed(photo);
                }
                else if (data == null) streamOnly.Add(photo); // Large local file, use streaming decode.
                else
                {
                    photo.FileBytes = data.LongLength;
                    files[photo] = data;
                    Policy.Observe(watch.Elapsed.TotalMilliseconds);
                    Rebuild();
                }
            }
            Pump();
        }

        async void Decode(Photo photo, bool tileOnly)
        {
            var colors = Colors;
            var encoded = Buffered(photo);
            if (tileOnly && photo.IsCamera && encoded == null) cameraTile = photo;
            bool thumbnail = photo.Thumb == null || !photo.OriginalThumb;
            bool measure = ShowHistogram && !tileOnly;
            running.Add(photo);
            if (tileOnly) thumbWorkers++;
            bool background = photo != focus || Background;
            var watch = new Stopwatch();
            Loaded loaded = null;
            try
            {
                loaded = await Task.Run(() =>
                {
                    var thread = Thread.CurrentThread;
                    var priority = thread.Priority;
                    try
                    {
                        if (background) thread.Priority = ThreadPriority.BelowNormal;
                        watch.Start();
                        return Decoder.Load(photo.FileName, tileOnly ? ThumbnailDecodeEdge : 0,
                            colors, thumbnail: thumbnail, measure: measure, bytes: encoded ?? photo.CameraBytes(), camera: photo.IsCamera);
                    }
                    finally
                    {
                        watch.Stop();
                        if (background) thread.Priority = priority;
                    }
                });
            }
            catch (Exception error)
            {
                Trace.TraceWarning("{0} decode failed for {1}: {2}", tileOnly ? "Thumbnail" : "Original", photo.Name, error.Message);
            }
            finally
            {
                running.Remove(photo);
                if (tileOnly) thumbWorkers--;
                if (cameraTile == photo) cameraTile = null;
            }

            // A stale failure must not mark a new collection or colour profile as broken.
            bool valid = colors == Colors || (!Photo.IsRaw(photo.FileName) && colors.SameDisplay(Colors));
            if (valid && focus != null && (renderQueue.Contains(photo) || (tileOnly && visible.Contains(photo))))
            {
                Publish(photo, loaded, tileOnly, encoded == null ? watch.Elapsed.TotalMilliseconds : 0);
                changed(photo);
            }
            Pump();
        }

        void Publish(Photo photo, Loaded loaded, bool tileOnly, double elapsedMs)
        {
            if (loaded == null)
            {
                if (tileOnly) photo.ThumbFailed = true;
                else
                {
                    files.Remove(photo);
                    photo.Broken = true;
                }
                return;
            }

            photo.Apply(loaded.Data);
            if (loaded.Thumbnail != null)
            {
                photo.Thumb = loaded.Thumbnail;
                photo.OriginalThumb = !tileOnly;
                thumbnails.Add(photo);
            }
            if (tileOnly) return;
            photo.Original = loaded.Image;
            photo.Bins = ShowHistogram ? loaded.Bins : null;
            originals.Add(photo);
            if (elapsedMs > 0) Policy.Observe(elapsedMs);
            Rebuild();
        }
    }
}
