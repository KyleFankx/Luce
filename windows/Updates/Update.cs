using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace Luce
{
    sealed class Update
    {
        static readonly Assembly App = Assembly.GetExecutingAssembly();
        readonly bool installed;
        readonly byte[] package;
        public readonly string Tag;

        public Update(string tag, bool installed, byte[] package)
        {
            Tag = tag;
            this.installed = installed;
            this.package = package;
        }

        public static async Task<Update> Check(CancellationToken token)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Luce", "Luce.exe");
            bool installed = string.Equals(App.Location, path, StringComparison.OrdinalIgnoreCase);
            using (var client = new HttpClient(new HttpClientHandler { UseCookies = false, SslProtocols = SslProtocols.Tls12 }))
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Luce/" + App.GetName().Version.ToString(3));
                client.MaxResponseContentBufferSize = 64 * 1024 * 1024;
                return await Release.Fetch(client, App.GetName().Version, installed, token);
            }
        }

        // Called only after the window has actually closed and pending photo writes have drained.
        public void Apply(string directory)
        {
            if (AssemblyName.GetAssemblyName(App.Location).Version != App.GetName().Version) return;
            if (!installed)
            {
                ReplacePortable(App.Location);
                return;
            }
            var folder = Directory.CreateDirectory(Path.Combine(directory, "Updates"));
            string msi = Path.Combine(folder.FullName, "Luce-x64.msi");
            WritePackage(msi, null);
            using (var file = File.OpenRead(msi))
            {
                if (Release.Hash(file) != Release.Hash(package)) throw new InvalidDataException();
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                    "/i \"" + msi + "\" /passive /norestart") { UseShellExecute = false }).Dispose();
            }
        }

        public void ReplacePortable(string target)
        {
            string backup = target + ".previous";
            if (File.Exists(backup) && FileVersionInfo.GetVersionInfo(backup).ProductName != "Luce")
                throw new IOException("Backup path already in use");
            WritePackage(target, backup);
        }

        void WritePackage(string target, string backup)
        {
            string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(package, 0, package.Length);
                    file.Flush(true);
                }
                if (backup == null && !File.Exists(target)) File.Move(temp, target);
                else File.Replace(temp, target, backup);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
