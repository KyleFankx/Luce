using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Luce
{
    // Run against an actual locally signed release. No network or MSI installation.
    sealed class Test : HttpMessageHandler
    {
        string folder, tag;
        bool tamperManifest, tamperPackage;

        static int Main(string[] args)
        {
            var test = new Test { folder = Path.GetFullPath(args[0]), tag = "v" + File.ReadAllText("VERSION").Trim() };
            test.Run().GetAwaiter().GetResult();
            return 0;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string name = Path.GetFileName(request.RequestUri.AbsolutePath);
            var result = new HttpResponseMessage(HttpStatusCode.OK);
            if (name == "latest")
                result.RequestMessage = new HttpRequestMessage(HttpMethod.Get, new Uri(request.RequestUri, "tag/" + tag));
            else
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(folder, name));
                if (name == "Luce-update.p7m" ? tamperManifest : tamperPackage) bytes[bytes.Length - 1] ^= 1;
                result.Content = new ByteArrayContent(bytes);
            }
            return Task.FromResult(result);
        }

        async Task Run()
        {
            using (var client = new HttpClient(this))
            {
                foreach (bool installed in new[] { false, true })
                {
                    Func<Task<Update>> fetch = () => Release.Fetch(client, new Version(1, 5, 1), installed, CancellationToken.None);
                    var next = await fetch();
                    if (next == null || next.Tag != tag) throw new Exception("Valid update rejected");
                    tamperPackage = true;
                    try { await fetch(); throw new Exception("Modified package accepted"); }
                    catch (InvalidDataException) { }
                    tamperPackage = false;
                    tamperManifest = true;
                    try { await fetch(); throw new Exception("Modified signature accepted"); }
                    catch (CryptographicException) { }
                    tamperManifest = false;
                }
                tag = "v99.0.0";
                try
                {
                    await Release.Fetch(client, new Version(1, 5, 1), false, CancellationToken.None);
                    throw new Exception("An old signed manifest was accepted for a new tag");
                }
                catch (InvalidDataException) { }
            }
            Console.WriteLine("Signed EXE and MSI accepted. Bad signatures, changed payloads and relabeled releases rejected.");
        }
    }
}
