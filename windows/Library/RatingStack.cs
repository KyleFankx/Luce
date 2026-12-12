using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Luce
{
    // One short-lived snapshot of the open filmstrip. No catalogue or folder traversal.
    sealed class RatingStack
    {
        public readonly List<string> Paths = new List<string>();
        public Photo Cover;
        public int Count;

        // Snapshot UI-owned state before doing file I/O. A preview may finish at any time.
        public struct Entry
        {
            public readonly Photo Item;
            public readonly int? Stars;
            public readonly bool HasThumb;
            public Entry(Photo item)
            {
                Item = item;
                Stars = item.Revision > 0 || item.Data != null ? (int?)item.Stars : null;
                HasThumb = item.Thumb != null;
            }
        }

        public static RatingStack[] Collect(Entry[] items, CancellationToken token)
        {
            var groups = Enumerable.Range(0, 6).Select(i => new RatingStack()).ToArray();
            var seen = new HashSet<string>(PhotoLibrary.Paths);
            foreach (var entry in items)
            {
                token.ThrowIfCancellationRequested();
                string path = entry.Item.FileName;
                if (!seen.Add(path) || !File.Exists(path)) continue;
                int stars;
                try { stars = entry.Stars ?? PhotoData.ReadStars(path); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                catch (NotSupportedException) { continue; }
                catch (FormatException) { continue; }
                var group = groups[stars];
                group.Paths.Add(path);
                group.Count++;
                if (group.Cover == null || entry.HasThumb) group.Cover = entry.Item;
                if (!Rating.IsJpeg(path))
                {
                    string sidecar = Rating.Sidecar(path);
                    if (File.Exists(sidecar) && seen.Add(sidecar)) group.Paths.Add(sidecar);
                }
            }
            return groups;
        }

        public DataObject FileDrop()
        {
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, Paths.ToArray());
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy)));
            return data;
        }
    }
}
