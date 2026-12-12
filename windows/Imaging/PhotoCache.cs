using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Luce
{
    // The dispatcher owns the queue and every published bitmap. Workers only decode local data.
    sealed class PhotoCache
    {
        internal const int PreviewEdge = 1536;
        const int ThumbLimit = 160;
        enum Layer { Thumbnail, Preview, Detail }

        readonly int workers = Math.Max(2, Math.Min(Environment.ProcessorCount / 2, 4));
        readonly Action<Photo, bool> changed;
        readonly HashSet<Photo> running = new HashSet<Photo>();
        readonly HashSet<Photo> previews = new HashSet<Photo>();
        readonly HashSet<Photo> thumbnails = new HashSet<Photo>();
        readonly List<Photo> priority = new List<Photo>();
        readonly List<Photo> visible = new List<Photo>();
        // Only the current selection and visible comparison panes may own originals.
        // The key is added when requested. A null value means loading or failed.
        readonly Dictionary<Photo, BitmapSource> details = new Dictionary<Photo, BitmapSource>();
        readonly HashSet<Photo> failedDetails = new HashSet<Photo>();
        public PreloadPolicy Policy = new PreloadPolicy();
        List<Photo> collection;
        Photo[] pinned = new Photo[0];
        Photo focus;
        int index, direction, thumbWorkers, detailWorkers;
        bool pumping;
        public bool ShowHistogram { get; set; }
        public bool LimitedRendering { get; set; }
        public bool FramePressure { get; set; }

        public int Before { get { return Policy.Before; } }
        public int After { get { return Policy.After; } }
        public ColorPipeline Colors { get; private set; }

        public PhotoCache(Action<Photo, bool> invalidate)
        {
            changed = invalidate;
            Colors = new ColorPipeline();
        }

        public BitmapSource Detail(Photo photo)
        {
            BitmapSource image;
            return photo != null && details.TryGetValue(photo, out image) ? image : null;
        }

        public bool WantsOriginal(Photo photo)
        {
            return details.ContainsKey(photo);
        }

        public bool LoadingOriginal(Photo photo)
        {
            return WantsOriginal(photo) && Detail(photo) == null && !failedDetails.Contains(photo);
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
            foreach (var photo in previews) photo.ReleasePreview();
            foreach (var photo in thumbnails) photo.Thumb = null;
            previews.Clear();
            thumbnails.Clear();
            details.Clear();
            failedDetails.Clear();
        }

        public void Clear()
        {
            ClearImages();
            visible.Clear();
            priority.Clear();
            pinned = new Photo[0];
            focus = null;
            collection = null;
            Policy = new PreloadPolicy(Policy.BeforeCount, Policy.AfterCount, Policy.Automatic);
        }

        void UpdateDetails(List<Photo> targets)
        {
            foreach (var photo in details.Keys.ToArray())
            {
                if (targets.Contains(photo)) continue;
                details.Remove(photo);
                failedDetails.Remove(photo);
            }
            foreach (var photo in targets)
                if (!details.ContainsKey(photo)) details.Add(photo, null);
        }

        // Only for an additive merge. All current Photo objects remain in the new list.
        public void Reindex(List<Photo> merged)
        {
            collection = merged;
        }

        public void Plan(List<Photo> photos, int selected, int travel, int start, int stop,
            Photo[] onScreen, List<Photo> detailTargets)
        {
            if (photos != collection) Clear();
            var current = selected < 0 ? null : photos[selected];
            // Sensor frames live only while their photo is on screen.
            if (focus != null && current != focus && !onScreen.Contains(focus)) focus.Inspection = null;
            foreach (var photo in pinned)
                if (photo != current && !onScreen.Contains(photo)) photo.Inspection = null;
            if (focus != null && current != null && focus != current)
                Policy.Navigate(Math.Abs(index - selected) == 1, current.Preview != null);

            collection = photos;
            index = selected;
            direction = travel;
            focus = current;
            pinned = onScreen;
            visible.Clear();
            for (int i = Math.Max(0, start); i < Math.Min(photos.Count, stop); i++) visible.Add(photos[i]);
            UpdateDetails(detailTargets);
            Rebuild();
            Pump();
        }

        void AddOffset(int offset)
        {
            int i = index + offset;
            if (offset < -Before || offset > After || i < 0 || i >= collection.Count) return;
            if (!pinned.Contains(collection[i])) priority.Add(collection[i]);
        }

        void Rebuild()
        {
            priority.Clear();
            if (focus == null) return;
            priority.Add(focus);
            foreach (var photo in pinned) if (photo != focus) priority.Add(photo);
            for (int distance = 1; distance <= Math.Max(Before, After); distance++)
            {
                AddOffset(distance * direction);
                AddOffset(-distance * direction);
            }
            foreach (var photo in previews.Where(p => !priority.Contains(p)).ToArray())
            {
                photo.ReleasePreview();
                previews.Remove(photo);
            }
            if (thumbnails.Count <= ThumbLimit) return;
            foreach (var photo in thumbnails.Where(p => !visible.Contains(p) && !priority.Contains(p)).ToArray())
            {
                photo.Thumb = null;
                thumbnails.Remove(photo);
            }
        }

        bool MissingThumb(Photo p)
        {
            return p.Thumb == null && !p.ThumbFailed && !p.Broken && !running.Contains(p) && !priority.Contains(p);
        }

        void Pump()
        {
            if (focus == null || pumping) return;
            // A failed decode can complete synchronously. Avoid re-entering the queue while iterating it.
            pumping = true;
            try { ScheduleLoads(); }
            finally { pumping = false; }
        }

        void ScheduleLoads()
        {
            // A jump can use one extra lane while older requests finish.
            if (focus.Preview == null && !focus.Broken && !running.Contains(focus) && running.Count <= workers)
                Start(focus, Layer.Preview);
            foreach (var photo in pinned)
            {
                if (running.Count >= workers) break;
                if (!photo.Broken && photo.Preview == null && !running.Contains(photo)) Start(photo, Layer.Preview);
            }
            // Limit simultaneous texture uploads and leave capacity for navigation on slower adapters.
            int limit = !LimitedRendering && !FramePressure && workers >= 3 ? 2 : 1;
            // Give the selected pane first access to a free worker.
            foreach (var photo in priority.Take(Math.Max(1, pinned.Length)))
            {
                if (running.Count >= workers || detailWorkers >= limit) break;
                if (photo.Preview == null || !LoadingOriginal(photo) || running.Contains(photo)) continue;
                // Avoid overlapping two very large allocations (e.g. 100 MP files).
                if (detailWorkers > 0 && (long)photo.Data.W * photo.Data.H > 50000000) break;
                Start(photo, Layer.Detail);
            }
            int backgroundLimit = FramePressure ? Math.Max(1, workers / 2) : workers;
            foreach (var photo in priority)
            {
                if (running.Count >= backgroundLimit) break;
                if (photo.Broken || running.Contains(photo) || photo.Preview != null) continue;
                if (running.Count == workers - 1 && thumbWorkers == 0 && visible.Any(MissingThumb)) break;
                Start(photo, Layer.Preview);
            }
            foreach (var photo in visible)
            {
                if (running.Count >= backgroundLimit || thumbWorkers >= 2) break;
                if (MissingThumb(photo)) Start(photo, Layer.Thumbnail);
            }
        }

        // Validate failures as well as successful decodes. A late result must never poison a new request.
        bool StillWanted(Photo photo, ColorPipeline colors, Layer layer)
        {
            if (colors != Colors || focus == null) return false;
            if (layer == Layer.Thumbnail) return visible.Contains(photo) || priority.Contains(photo);
            if (layer == Layer.Preview) return priority.Contains(photo);
            return WantsOriginal(photo);
        }

        async void Start(Photo photo, Layer layer)
        {
            var colors = Colors;
            bool thumbnail = photo.Thumb == null || (!photo.OriginalThumb && layer == Layer.Detail);
            bool measure = ShowHistogram && layer != Layer.Thumbnail && !photo.ExactBins;
            running.Add(photo);
            if (layer == Layer.Thumbnail) thumbWorkers++;
            if (layer == Layer.Detail) detailWorkers++;
            var watch = new Stopwatch();
            Loaded loaded = null;
            try
            {
                loaded = await Task.Run(() =>
                {
                    watch.Start();
                    // The same colour-managed source feeds every filmstrip tile, even far
                    // from the current image. Never substitute an unverified EXIF thumbnail.
                    var image = Decoder.Load(photo.FileName, layer == Layer.Detail ? 0 : PreviewEdge,
                        colors, thumbnail: thumbnail, measure: measure);
                    watch.Stop();
                    return image;
                });
            }
            catch (Exception error)
            {
                Trace.TraceWarning("{0} decode failed for {1}: {2}", layer, photo.Name, error.Message);
            }
            finally
            {
                running.Remove(photo);
                if (layer == Layer.Thumbnail) thumbWorkers--;
                if (layer == Layer.Detail) detailWorkers--;
            }
            if (StillWanted(photo, colors, layer))
            {
                Publish(photo, layer, loaded, watch.Elapsed.TotalMilliseconds);
                changed(photo, layer == Layer.Detail);
            }
            Pump();
        }

        void Publish(Photo photo, Layer layer, Loaded loaded, double elapsedMs)
        {
            if (loaded != null && loaded.Thumbnail != null)
            {
                photo.Thumb = loaded.Thumbnail;
                photo.OriginalThumb = loaded.Image.PixelWidth == loaded.Data.W && loaded.Image.PixelHeight == loaded.Data.H;
                thumbnails.Add(photo);
            }
            if (layer == Layer.Detail)
            {
                if (loaded == null)
                {
                    failedDetails.Add(photo);
                    return;
                }
                details[photo] = loaded.Image;
                if (loaded.Bins != null && ShowHistogram)
                {
                    photo.Bins = loaded.Bins;
                    photo.ExactBins = true;
                }
                return;
            }
            if (loaded == null)
            {
                if (layer == Layer.Thumbnail) photo.ThumbFailed = true;
                else photo.Broken = true;
                return;
            }
            photo.Apply(loaded.Data);
            if (layer == Layer.Thumbnail) return;
            photo.Preview = loaded.Image;
            photo.Bins = ShowHistogram ? loaded.Bins : null;
            photo.ExactBins = photo.Bins != null && (loaded.Data.Sensor || Math.Max(loaded.Data.W, loaded.Data.H) <= PreviewEdge);
            previews.Add(photo);
            if (Policy.Observe(elapsedMs)) Rebuild();
        }
    }
}
