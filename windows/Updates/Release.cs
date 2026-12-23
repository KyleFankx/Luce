using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace Luce
{
    // Resolve only the stable tag. Never follow the redirect or request an asset.
    static class Release
    {
        internal const string Tags = "https://github.com/KyleFankx/Luce-Releases/releases/tag/";
        const string Latest = "https://github.com/KyleFankx/Luce-Releases/releases/latest";

        internal static string NewerTag(string tag, Version current)
        {
            Version version;
            if (string.IsNullOrEmpty(tag) || !Version.TryParse(tag.Substring(1), out version) ||
                version.Build < 0 || tag != "v" + version.ToString(3))
                throw new InvalidDataException();
            return version > current ? tag : null;
        }

        public static async Task<string> Check(CancellationToken token)
        {
            using (var client = new HttpClient(new HttpClientHandler
            {
                UseCookies = false, AllowAutoRedirect = false, SslProtocols = SslProtocols.Tls12
            }))
            {
                client.Timeout = TimeSpan.FromSeconds(12);
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Luce/" + version.ToString(3));
                return await Fetch(client, version, token).ConfigureAwait(false);
            }
        }

        internal static async Task<string> Fetch(HttpClient client, Version current, CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Head, Latest))
            using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                var location = response.Headers.Location;
                if (response.StatusCode != HttpStatusCode.Found || location == null) throw new InvalidDataException();
                string url = new Uri(request.RequestUri, location).AbsoluteUri;
                if (!url.StartsWith(Tags, StringComparison.Ordinal)) throw new InvalidDataException();
                return NewerTag(url.Substring(Tags.Length), current);
            }
        }
    }
}
