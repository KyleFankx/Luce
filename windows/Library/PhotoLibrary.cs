using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Luce
{
    // Enumerate on a worker. Existing photos are merged by identity so their edits,
    // rotation and decoded buffers survive an addition.
    sealed class FolderBatch
    {
        public readonly List<Photo> Photos = new List<Photo>();
        public int Skipped, First;
    }

    static class PhotoLibrary
    {
        internal static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        static readonly HashSet<string> Extensions = new HashSet<string>(Photo.Types.Split(' '), Paths);

        public static bool IsPhoto(string path)
        {
            return Extensions.Contains(Path.GetExtension(path));
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int StrCmpLogicalW(string a, string b);

        static int NaturalOrder(string a, string b)
        {
            int order = StrCmpLogicalW(a, b);
            return order != 0 ? order : Paths.Compare(a, b);
        }

        public static string FolderName(string path)
        {
            string name = Path.GetFileName(path);
            return string.IsNullOrEmpty(name) ? path : name;
        }

        static int FolderOrder(string a, string b)
        {
            int order = NaturalOrder(FolderName(a), FolderName(b));
            return order != 0 ? order : NaturalOrder(a, b);
        }

        static string FullPath(string path)
        {
            string full = Path.GetFullPath(path);
            return full.Length == Path.GetPathRoot(full).Length ? full : full.TrimEnd(Path.DirectorySeparatorChar);
        }

        public static FolderBatch Read(LibrarySource[] paths, Photo[] existing, CancellationToken token)
        {
            var batch = new FolderBatch();
            var folders = new HashSet<string>(Paths);
            var files = new Dictionary<string, Photo>(Paths);
            foreach (var photo in existing) files[photo.Key] = photo;
            string target = null;
            foreach (var source in paths)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (source.CameraId != null)
                    {
                        foreach (var photo in CameraFile.Enumerate(source.CameraId, token))
                            if (!files.ContainsKey(photo.Key)) files.Add(photo.Key, photo);
                        continue;
                    }
                    string full = FullPath(source.Path);
                    if ((File.GetAttributes(full) & FileAttributes.Directory) == 0)
                    {
                        if (!IsPhoto(full)) continue;
                        // One file opens its siblings. An explicit multi-file selection stays exact.
                        if (paths.Length > 1 || existing.Length > 0)
                        {
                            if (!files.ContainsKey(full)) files.Add(full, new Photo(full));
                            continue;
                        }
                        target = full;
                        full = Path.GetDirectoryName(full);
                    }
                    if (!folders.Add(full)) continue;
                    foreach (string file in Directory.EnumerateFiles(full))
                    {
                        token.ThrowIfCancellationRequested();
                        if (IsPhoto(file) && !files.ContainsKey(file))
                            files.Add(file, new Photo(file, full));
                    }
                }
                catch (COMException) { batch.Skipped++; }
                catch (IOException) { batch.Skipped++; }
                catch (UnauthorizedAccessException) { batch.Skipped++; }
                catch (ArgumentException) { batch.Skipped++; }
                catch (NotSupportedException) { batch.Skipped++; }
            }

            token.ThrowIfCancellationRequested();
            batch.Photos.AddRange(Sorted(files.Values, token));
            if (target != null)
                batch.First = Math.Max(0, batch.Photos.FindIndex(p => Paths.Equals(p.FileName, target)));
            return batch;
        }

        public static List<Photo> Sorted(IEnumerable<Photo> files, CancellationToken token)
        {
            var sorted = new List<Photo>();
            var groups = files.GroupBy(p => p.Folder, Paths).ToList();
            groups.Sort((a, b) => FolderOrder(a.Key, b.Key));
            foreach (var group in groups)
            {
                token.ThrowIfCancellationRequested();
                var items = group.ToList();
                items.Sort((a, b) => NaturalOrder(a.Name, b.Name));
                sorted.AddRange(items);
            }
            return sorted;
        }

        public static FolderBatch ReadFavorites(LibrarySource[] paths, CancellationToken token)
        {
            var result = new FolderBatch();
            foreach (var source in paths)
            {
                token.ThrowIfCancellationRequested();
                if (File.Exists(source.Path)) result.Photos.Add(new Photo(source.Path));
            }
            return result;
        }
    }
}
