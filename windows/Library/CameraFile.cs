using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using IStream = System.Runtime.InteropServices.ComTypes.IStream;

namespace Luce
{
    sealed class LibrarySource
    {
        public readonly string Path;
        public readonly byte[] CameraId;

        LibrarySource(string path, byte[] cameraId = null)
        {
            Path = path;
            CameraId = cameraId;
        }

        public static LibrarySource[] Local(IEnumerable<string> paths)
        {
            return paths.Select(path => new LibrarySource(path)).ToArray();
        }

        public static LibrarySource FromItem(IShellItem item, bool allowCamera)
        {
            if (ShellItems.Has(item, ShellItems.FileSystem))
                return new LibrarySource(ShellItems.Name(item, 0x80058000)); // SIGDN_FILESYSPATH
            if (allowCamera && ShellItems.IsDevice(item))
                return new LibrarySource(null, ShellItems.Id(item));
            throw new NotSupportedException("请选择磁盘文件夹或「此电脑」中的相机。");
        }
    }

    // Device paths are display labels only. Neither a path nor a COM object is
    // passed between apartments to reopen a camera file. Shell IDs stay in memory.
    static class CameraFile
    {
        static readonly object transfer = new object();

        public static IEnumerable<Photo> Enumerate(byte[] folderId, CancellationToken token)
        {
            var folder = ShellItems.Open(folderId);
            try
            {
                if (!ShellItems.IsDevice(folder)) throw new IOException("相机不可用");
                foreach (var photo in Walk(folder, ShellItems.Label(folder), token, 0))
                    yield return photo;
            }
            finally { Marshal.ReleaseComObject(folder); }
        }

        static IEnumerable<Photo> Walk(IShellItem folder, string path, CancellationToken token, int depth)
        {
            if (depth > 32) throw new IOException("相机目录层级过多");
            foreach (var child in ShellItems.Children(folder, token))
            {
                if (ShellItems.Has(child, ShellItems.FileSystem)) continue;
                if (ShellItems.Has(child, ShellItems.Folder))
                {
                    string next = Path.Combine(path, ShellItems.Component(child));
                    foreach (var photo in Walk(child, next, token, depth + 1)) yield return photo;
                }
                else
                {
                    string name = ShellItems.Component(child);
                    if (PhotoLibrary.IsPhoto(name))
                    {
                        var id = ShellItems.Id(child);
                        var key = ShellItems.Name(child, ShellItems.ParsingName);
                        yield return new Photo(Path.Combine(path, name), path, key, () => Read(id));
                    }
                }
            }
        }

        // Portable devices typically support one transfer at a time. Release the
        // stream before decoding so the camera does not wait for pixel conversion.
        static byte[] Read(byte[] id)
        {
            lock (transfer)
            {
                var item = ShellItems.Open(id);
                try
                {
                    var stream = ShellItems.Bind<IStream>(item, "1cebb3ab-7c10-499a-a417-92ca16c4cb83");
                    try { return ReadStream(stream); }
                    finally { Marshal.ReleaseComObject(stream); }
                }
                finally { Marshal.ReleaseComObject(item); }
            }
        }

        static byte[] ReadStream(IStream stream)
        {
            System.Runtime.InteropServices.ComTypes.STATSTG info;
            stream.Stat(out info, 1);
            if (info.cbSize <= 0 || info.cbSize > (512L << 20)) throw new InvalidDataException("相机文件大小异常");
            var bytes = new byte[(int)info.cbSize];
            var chunk = new byte[65536];
            IntPtr count = Marshal.AllocCoTaskMem(sizeof(int));
            try
            {
                for (int at = 0; at < bytes.Length;)
                {
                    int take = Math.Min(chunk.Length, bytes.Length - at);
                    stream.Read(chunk, take, count);
                    int n = Marshal.ReadInt32(count);
                    if (n <= 0 || n > take) throw new EndOfStreamException("相机传输中断");
                    PhotoStream.CountTransfer(n);
                    Buffer.BlockCopy(chunk, 0, bytes, at, n);
                    at += n;
                }
                return bytes;
            }
            finally { Marshal.FreeCoTaskMem(count); }
        }
    }
}
