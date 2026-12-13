using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Luce
{
    // The latest stable release redirects to its tag. No API token or release page parsing.
    static class Release
    {
        const string Releases = "https://github.com/KyleFankx/Luce-Releases/releases/";
        const string Signer = "818952D38C8AE505903DC24943564D11A72E03ABDB8D0079E758A0E5926427CC";

        public static string NewerTag(string tag, Version current)
        {
            Version version;
            if (string.IsNullOrEmpty(tag) || !Version.TryParse(tag.Substring(1), out version) ||
                version.Build < 0 || tag != "v" + version.ToString(3))
                throw new InvalidDataException();
            return version > current ? tag : null;
        }

        public static string Hash(byte[] bytes)
        {
            using (var input = new MemoryStream(bytes, false)) return Hash(input);
        }

        public static string Hash(Stream input)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        public static string Verify(byte[] manifest, string tag, bool installed)
        {
            var cms = new SignedCms();
            cms.Decode(manifest);
            if (cms.SignerInfos.Count != 1 || cms.SignerInfos[0].Certificate == null ||
                Hash(cms.SignerInfos[0].Certificate.RawData) != Signer ||
                cms.SignerInfos[0].DigestAlgorithm.Value != "2.16.840.1.101.3.4.2.1")
                throw new CryptographicException();
            cms.CheckSignature(true); // Trust only the pinned key, without changing Windows trust.
            var lines = Encoding.ASCII.GetString(cms.ContentInfo.Content).Split('\n');
            if (lines.Length != 3 || lines[0] != tag) throw new InvalidDataException();
            return lines[installed ? 2 : 1];
        }

        public static async Task<Update> Fetch(HttpClient client, Version current, bool installed, CancellationToken token)
        {
            string tag;
            using (var latest = await client.GetAsync(Releases + "latest", HttpCompletionOption.ResponseHeadersRead, token))
            {
                latest.EnsureSuccessStatusCode();
                const string prefix = Releases + "tag/";
                string url = latest.RequestMessage.RequestUri.AbsoluteUri;
                if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                tag = NewerTag(url.Substring(prefix.Length), current);
            }
            if (tag == null) return null;
            string folder = Releases + "download/" + tag + "/";
            string hash = Verify(await Read(client, folder + "Luce-update.p7m", token), tag, installed);
            string name = installed ? "Luce-" + tag.Substring(1) + "-x64.msi" : "Luce.exe";
            byte[] package = await Read(client, folder + name, token);
            token.ThrowIfCancellationRequested();
            if (package.Length == 0 || Hash(package) != hash) throw new InvalidDataException();
            return new Update(tag, installed, package);
        }

        static async Task<byte[]> Read(HttpClient client, string url, CancellationToken token)
        {
            using (var response = await client.GetAsync(url, token))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync();
            }
        }
    }
}
