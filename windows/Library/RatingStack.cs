using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Luce
{
    // One short-lived snapshot of the open filmstrip. No catalogue or folder traversal.
    sealed class RatingStack
    {
        public enum Format { Both, Jpeg, Raw }

        public static IEnumerable<string> Files(Photo item, Format format)
        {
            foreach (var photo in PhotoPairs.Expand(new[] { item.Jpeg }))
            {
                string path = photo.FileName;
                if (format == Format.Jpeg && !Rating.IsJpeg(path)) continue;
                if (format == Format.Raw && !Photo.IsRaw(path)) continue;
                yield return path;
            }
        }

        public readonly List<string> Paths = new List<string>();
        public Photo Cover;
        public readonly List<Photo> Items = new List<Photo>();
        public int Count { get { return Items.Count; } }

        // Snapshot UI-owned state before doing file I/O. A preview may finish at any time.
        public struct Entry
        {
            public readonly Photo Item;
            public readonly int? Stars;
            public readonly bool HasThumb;
            public readonly string[] Files;
            public Entry(Photo item, Format format = Format.Both)
            {
                Files = RatingStack.Files(item, format).ToArray();
                Item = item.Jpeg;
                Stars = Item.Revision > 0 || Item.Data != null ? (int?)Item.Stars : null;
                HasThumb = Item.Thumb != null;
            }
        }

        public static RatingStack[] Collect(Entry[] items, CancellationToken token, Func<string, int> readStars = null)
        {
            if (readStars == null) readStars = PhotoData.ReadStars;
            var groups = Enumerable.Range(0, 6).Select(i => new RatingStack()).ToArray();
            var seen = new HashSet<string>(PhotoLibrary.Paths);
            foreach (var entry in items)
            {
                token.ThrowIfCancellationRequested();
                if (entry.Files.Length == 0 || entry.Files.Any(f => seen.Contains(f) || !File.Exists(f))) continue;
                int stars;
                try { stars = entry.Stars ?? readStars(entry.Item.FileName); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                catch (NotSupportedException) { continue; }
                catch (FormatException) { continue; }
                catch (COMException) { continue; }
                catch (InvalidDataException) { continue; }
                catch (ArgumentException) { continue; }
                var group = groups[stars];
                group.Items.Add(entry.Item);
                if (group.Cover == null || entry.HasThumb) group.Cover = entry.Item;
                foreach (string path in entry.Files)
                {
                    seen.Add(path);
                    group.Paths.Add(path);
                    if (Rating.IsJpeg(path)) continue;
                    string sidecar = Rating.Sidecar(path);
                    if (File.Exists(sidecar) && seen.Add(sidecar)) group.Paths.Add(sidecar);
                }
            }
            return groups;
        }
    }
}
