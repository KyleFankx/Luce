using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Luce
{
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int GetAttributes(uint mask, out uint flags);
    }

    static class ShellItems
    {
        public const uint Folder = 0x20000000, FileSystem = 0x40000000, ParsingName = 0x80028000;
        const string DevicePrefix = @"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}\\\?\";

        [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumShellItems
        {
            [PreserveSig] int Next(uint count, out IShellItem item, out uint fetched);
        }

        [DllImport("shell32.dll", PreserveSig = false)]
        static extern void SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out IntPtr list);
        [DllImport("shell32.dll")]
        static extern uint ILGetSize(IntPtr list);
        [DllImport("shell32.dll", PreserveSig = false)]
        static extern void SHCreateItemFromIDList(byte[] list, ref Guid iid, out IShellItem item);

        public static byte[] Id(IShellItem item)
        {
            IntPtr list;
            SHGetIDListFromObject(item, out list);
            try
            {
                var id = new byte[ILGetSize(list)];
                Marshal.Copy(list, id, 0, id.Length);
                return id;
            }
            finally { Marshal.FreeCoTaskMem(list); }
        }

        public static IShellItem Open(byte[] id)
        {
            IShellItem item;
            var iid = typeof(IShellItem).GUID;
            SHCreateItemFromIDList(id, ref iid, out item);
            return item;
        }

        public static T Bind<T>(IShellItem item, string handler)
        {
            var kind = new Guid(handler);
            var iid = typeof(T).GUID;
            object result;
            item.BindToHandler(IntPtr.Zero, ref kind, ref iid, out result);
            return (T)result;
        }

        public static bool Has(IShellItem item, uint mask)
        {
            uint flags;
            Marshal.ThrowExceptionForHR(item.GetAttributes(mask, out flags));
            return (flags & mask) == mask;
        }

        public static string Name(IShellItem item, uint format)
        {
            string name;
            item.GetDisplayName(format, out name);
            return name;
        }

        public static bool IsDevice(IShellItem item)
        {
            return Has(item, Folder) && !Has(item, FileSystem) &&
                Name(item, ParsingName).StartsWith(DevicePrefix, StringComparison.OrdinalIgnoreCase);
        }

        public static string Component(IShellItem item)
        {
            var name = Name(item, 0x80031001); // SIGDN_PARENTRELATIVEEDITING retains file extensions
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        public static string Label(IShellItem item)
        {
            IShellItem parent;
            item.GetParent(out parent);
            try
            {
                var name = Component(item);
                return IsDevice(parent) ? Path.Combine(Label(parent), name) : name;
            }
            finally { Marshal.ReleaseComObject(parent); }
        }

        // The yielded item is borrowed only until the next MoveNext or Dispose.
        public static IEnumerable<IShellItem> Children(IShellItem parent, CancellationToken token)
        {
            var items = Bind<IEnumShellItems>(parent, "94f60519-2850-4924-aa5a-d15e84868039");
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    uint count;
                    IShellItem child;
                    Marshal.ThrowExceptionForHR(items.Next(1, out child, out count));
                    if (count == 0) yield break;
                    try { yield return child; }
                    finally { Marshal.ReleaseComObject(child); }
                }
            }
            finally { Marshal.ReleaseComObject(items); }
        }
    }
}
