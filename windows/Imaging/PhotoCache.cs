using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
        public bool MemoryLimited { get; private set; }
        public int Ready { get { return originals.Count; } }
        public int LoadedCount { get { return Ready + files.Keys.Count(p => p.Original == null); } }
        public int EmbeddedCount { get { return originals.Count(p => p.EmbeddedFallback); } }
        bool pumping, reschedule;
        public bool ShowHistogram { get; set; }
        public bool LimitedRendering { get; set; }
        public bool FramePressure { get; set; }

        bool SplitWindow { get { return Before > Policy.RenderBefore || After > Policy.RenderAfter; } }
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
            Colors = colors;
            ClearImages();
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
            MemoryLimited = false;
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
            Photo[] onScreen)
        {
            if (photos != collection) Clear();
            var current = selected < 0 ? null : photos[selected];
            // Only the temporary Ctrl+R alternate is tied to a visible pane.
            if (focus != null && current != focus && !onScreen.Contains(focus)) focus.Inspection = null;
            foreach (var photo in pinned)
                if (photo != current && !onScreen.Contains(photo)) photo.Inspection = null;
            if (focus != null && current != null && focus != current)
                Policy.Navigate(Math.Abs(index - selected) == 1, current.Original != null || files.ContainsKey(current));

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
            if (pinned.Contains(photo)) return;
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
            long budget = OriginalMemory.Budget(originals, files.Values, Math.Max(WorkerLimit, ActiveDecoders));
            MemoryLimited = OriginalMemory.Trim(renderQueue, required, readQueue, ref budget);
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
            if (focus == null || running.Count > 0) return;
            Rebuild();
            Pump();
        }

        int WorkerLimit { get { return FramePressure ? 1 : LimitedRendering ? 2 : workers; } }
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
            bool rawBusy = running.Any(p => p != reading && p != cameraReading && Photo.IsRaw(p.Name));
            bool rawBuffered = false, nearRead = false;
            int queuedImages = 0;
            for (int i = 0; i < renderQueue.Count; i++)
            {
                var photo = renderQueue[i];
                if (photo.Original != null || photo.Broken || running.Contains(photo)) continue;
                bool raw = Photo.IsRaw(photo.Name);
                if (NeedsRead(photo))
                {
                    nearRead = true;
                    // One RAW may wait behind LibRaw. Keep searching for JPEG work.
                    if (ReaderFree(photo) &&
                        (photo == focus || (raw ? !rawBuffered : queuedImages < limit)))
                        ReadAhead(photo);
                    continue;
                }
                if ((raw && rawBusy) || (active >= limit && (photo != focus || active > limit)))
                {
                    if (raw) rawBuffered = true;
                    else queuedImages++;
                    continue;
                }
                Decode(photo, false);
                if (raw) rawBusy = true;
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
                var tile = visible.FirstOrDefault(MissingThumb);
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
            var watch = new Stopwatch();
            Loaded loaded = null;
            try
            {
                loaded = await Task.Run(() =>
                {
                    watch.Start();
                    // The same colour-managed source feeds every filmstrip tile, even far
                    // from the current image. Never substitute an unverified EXIF thumbnail.
                    var image = Decoder.Load(photo.FileName, tileOnly ? ThumbnailDecodeEdge : 0,
                        colors, thumbnail: thumbnail, measure: measure, bytes: encoded ?? photo.CameraBytes(), camera: photo.IsCamera);
                    watch.Stop();
                    return image;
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
            if (colors == Colors && focus != null && (renderQueue.Contains(photo) || (tileOnly && visible.Contains(photo))))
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
