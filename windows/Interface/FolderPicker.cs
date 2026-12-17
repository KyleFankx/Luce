using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Luce
{
    partial class Viewer
    {
        void OpenFolder()
        {
            var paths = ChooseFolders("打开文件夹（可多选）", true);
            if (paths.Length > 0) LoadLibrary(paths, LibraryAction.Open);
        }

        void AddFolders()
        {
            var paths = ChooseFolders("添加文件夹（可多选）", true);
            if (paths.Length > 0) AddSources(paths);
        }

        // Export always has exactly one destination.
        string ChooseFolder()
        {
            var paths = ChooseFolders("选择导出文件夹", false);
            return paths.Length == 0 ? null : paths[0].Path;
        }

        LibrarySource[] ChooseFolders(string title, bool multiple)
        {
            Stop();
            try
            {
                return FolderPicker.Show(new WindowInteropHelper(this).Handle, title, multiple);
            }
            catch (Exception e)
            {
                Error("无法打开文件夹", e);
                return new LibrarySource[0];
            }
        }
    }

    static class FolderPicker
    {
        const uint PickFolders = 0x20, FileSystem = 0x40, AllShellItems = 0x80, AllowMultiSelect = 0x200;
        const uint PathMustExist = 0x800, FileMustExist = 0x1000;
        const int Cancelled = unchecked((int)0x800704C7);
        // Include virtual MTP/PTP folders only when browsing, never for export.
        internal const uint BrowseOptions = PickFolders | AllShellItems | AllowMultiSelect;
        internal const uint ExportOptions = PickFolders | FileSystem | PathMustExist | FileMustExist;

        public static LibrarySource[] Show(IntPtr owner, string title, bool multiple)
        {
            var dialog = (IFileOpenDialog)new FolderDialog();
            IShellItemArray items = null;
            try
            {
                dialog.SetOptions(multiple ? BrowseOptions : ExportOptions);
                dialog.SetTitle(title);
                int hr = dialog.Show(owner);
                if (hr == Cancelled) return new LibrarySource[0];
                Marshal.ThrowExceptionForHR(hr);
                dialog.GetResults(out items);
                uint count;
                items.GetCount(out count);
                var paths = new LibrarySource[count];
                for (uint i = 0; i < count; i++)
                {
                    IShellItem item;
                    items.GetItemAt(i, out item);
                    try { paths[i] = LibrarySource.FromItem(item, multiple); }
                    finally { Marshal.ReleaseComObject(item); }
                }
                return paths;
            }
            finally
            {
                if (items != null) Marshal.ReleaseComObject(items);
                Marshal.ReleaseComObject(dialog);
            }
        }

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FolderDialog { }

        // Keep all slots before GetResults in IModalWindow/IFileDialog order.
        [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes();
            void SetFileTypeIndex();
            void GetFileTypeIndex();
            void Advise();
            void Unadvise();
            void SetOptions(uint flags);
            void GetOptions();
            void SetDefaultFolder();
            void SetFolder();
            void GetFolder();
            void GetCurrentSelection();
            void SetFileName();
            void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel();
            void SetFileNameLabel();
            void GetResult();
            void AddPlace();
            void SetDefaultExtension();
            void Close();
            void SetClientGuid();
            void ClearClientData();
            void SetFilter();
            void GetResults(out IShellItemArray items);
        }

        [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray
        {
            void BindToHandler();
            void GetPropertyStore();
            void GetPropertyDescriptionList();
            void GetAttributes();
            void GetCount(out uint count);
            void GetItemAt(uint index, out IShellItem item);
        }
    }
}
