using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Luce
{
    // Resolve codec exports only from the bundled, hash-verified binary.
    sealed class NativeCodec
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr reserved, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        static extern IntPtr GetProcAddress(IntPtr library, string name);
        readonly IntPtr module;

        public T Export<T>(string name) where T : class
        {
            var address = GetProcAddress(module, name);
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        public NativeCodec(string resource, string filename, string hash)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Luce", "codec", filename);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (!File.Exists(path))
            {
                string temp = path + Guid.NewGuid().ToString("N");
                try
                {
                    using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
                    using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write))
                        input.CopyTo(output);
                    try
                    {
                        File.Move(temp, path);
                    }
                    catch (IOException)
                    {
                        if (!File.Exists(path))
                            throw;
                    }
                }
                finally
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
            }

            using (var input = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != hash)
                    throw new InvalidDataException("编码库校验失败");
                module = LoadLibraryEx(path, IntPtr.Zero, 0x800);
                if (module == IntPtr.Zero)
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
        }
    }
}
