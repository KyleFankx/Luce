using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Luce
{
    static class Test
    {
        sealed class Redirect : HttpMessageHandler
        {
            internal string Location;
            internal int Requests;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                if (++Requests != 1 || request.Method != HttpMethod.Head ||
                    request.RequestUri.AbsoluteUri != "https://github.com/KyleFankx/Luce-Releases/releases/latest")
                    throw new InvalidOperationException("Unexpected download or redirect");
                var response = new HttpResponseMessage(HttpStatusCode.Found);
                if (Location != null) response.Headers.Location = new Uri(Location, UriKind.RelativeOrAbsolute);
                return Task.FromResult(response);
            }
        }

        static void Check(string url, string expected = null, bool invalid = false)
        {
            var handler = new Redirect { Location = url };
            using (var client = new HttpClient(handler))
            {
                try
                {
                    var actual = Release.Fetch(client, new Version(1, 8, 0, 0), CancellationToken.None).GetAwaiter().GetResult();
                    if (invalid || actual != expected || handler.Requests != 1) throw new Exception("Bad redirect: " + url);
                }
                catch (InvalidDataException) { if (!invalid) throw; }
            }
        }

        static void Main(string[] args)
        {
            Check(Release.Tags + "v1.8.1", "v1.8.1");
            Check("/KyleFankx/Luce-Releases/releases/tag/v2.0.0", "v2.0.0");
            Check(Release.Tags + "v1.8.0");
            Check(Release.Tags + "v1.7.4");
            Check(null, invalid: true);
            Check("https://example.org/v9.0.0", invalid: true);
            foreach (var tag in new[] { "v2.0", "v1.08.1", "v2.0.0-beta", "v2.0.0?next=exe", "2.0.0", "v2.0.0/Luce.exe" })
                Check(Release.Tags + tag, invalid: true);
            Console.WriteLine("Update checks passed. Only one HEAD request per check.");
            if (args.Length == 1 && args[0] == "--live")
                Console.WriteLine(Release.Check(CancellationToken.None).GetAwaiter().GetResult() ?? "No newer release.");
        }
    }
}
