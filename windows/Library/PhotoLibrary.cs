using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Luce
{
    // Folder selection and file enumeration run on a worker. Existing Photo instances
    // are only read by path so their edits, rotation and decoded buffers stay intact.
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

        public static FolderBatch Read(string[] paths, Photo[] existing, CancellationToken token)
        {
            var batch = new FolderBatch();
            var folders = new HashSet<string>(Paths);
            var files = new Dictionary<string, Photo>(Paths);
            foreach (var photo in existing) files[photo.FileName] = photo;
            string target = null;
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    string full = FullPath(path);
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
                catch (IOException) { batch.Skipped++; }
                catch (UnauthorizedAccessException) { batch.Skipped++; }
                catch (ArgumentException) { batch.Skipped++; }
                catch (NotSupportedException) { batch.Skipped++; }
            }

            token.ThrowIfCancellationRequested();
            var groups = files.Values.GroupBy(p => p.Folder, Paths).ToList();
            groups.Sort((a, b) => FolderOrder(a.Key, b.Key));
            foreach (var group in groups)
            {
                token.ThrowIfCancellationRequested();
                var items = group.ToList();
                items.Sort((a, b) => NaturalOrder(a.Name, b.Name));
                batch.Photos.AddRange(items);
            }
            if (target != null)
                batch.First = Math.Max(0, batch.Photos.FindIndex(p => Paths.Equals(p.FileName, target)));
            return batch;
        }

        public static FolderBatch ReadFavorites(string[] paths, CancellationToken token)
        {
            var result = new FolderBatch();
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                if (File.Exists(path)) result.Photos.Add(new Photo(path));
            }
            return result;
        }
    }
}
