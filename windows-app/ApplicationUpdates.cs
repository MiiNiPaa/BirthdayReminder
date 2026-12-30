using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace BirthdayReminder
{
    internal sealed class WindowsRelease
    {
        public readonly Version Version;
        public readonly string FileName;
        public readonly int Size;
        public readonly string Digest;

        public WindowsRelease(Version version, string fileName, int size, string digest)
        {
            Version = version;
            FileName = fileName;
            Size = size;
            Digest = digest;
        }

        public bool CanDownload { get { return Digest != null; } }
    }

    internal sealed class ApplicationUpdates
    {
        private const string Repository = "MiiNiPaa/BirthdayReminder";
        private const int ReleasesPerPage = 100;
        private static readonly Regex Sha256Digest = new Regex(@"\Asha256:[a-fA-F0-9]{64}\z", RegexOptions.CultureInvariant);
        private static readonly HttpClient DefaultHttp = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            SslProtocols = SslProtocols.Tls12
        })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        private readonly HttpClient http;

        public ApplicationUpdates(HttpClient http = null)
        {
            this.http = http ?? DefaultHttp;
        }

        public async Task<WindowsRelease> Latest(bool portable, CancellationToken cancel)
        {
            WindowsRelease latest = null;
            for (int page = 1; ; page++)
            {
                var uri = new Uri("https://api.github.com/repos/" + Repository + "/releases?per_page="
                    + ReleasesPerPage.ToString(CultureInfo.InvariantCulture) + "&page=" + page.ToString(CultureInfo.InvariantCulture));
                using (var request = Request(uri))
                {
                    request.Headers.Accept.ParseAdd("application/vnd.github+json");
                    using (var response = await http.SendAsync(request, cancel).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        var releases = JsonFiles.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false)) as List<object>;
                        if (releases == null)
                            throw new UiFormatException("Updates.InvalidReleaseList");
                        foreach (object item in releases)
                        {
                            WindowsRelease candidate = ParseRelease(item as Dictionary<string, object>, portable);
                            if (candidate != null && (latest == null || candidate.Version > latest.Version))
                                latest = candidate;
                        }
                        if (releases.Count < ReleasesPerPage)
                            return latest;
                    }
                }
            }
        }

        private static WindowsRelease ParseRelease(Dictionary<string, object> release, bool portable)
        {
            string tag = JsonFiles.Text(release, "tag_name");
            Version version;
            if (tag == null || !tag.StartsWith("v", StringComparison.Ordinal) || !Version.TryParse(tag.Substring(1), out version)
                || version.Build < 0 || version.Revision >= 0 || tag != "v" + version
                || !Equals(JsonFiles.Field(release, "draft"), false) || !Equals(JsonFiles.Field(release, "prerelease"), false))
                return null;

            string name = "BirthdayReminder-" + version + "-x64" + (portable ? "-portable.zip" : ".msi");
            var assets = JsonFiles.Array(release, "assets") ?? new List<object>();
            var asset = assets.OfType<Dictionary<string, object>>().FirstOrDefault(item =>
                JsonFiles.Text(item, "name") == name && JsonFiles.Text(item, "state") == "uploaded");
            int size = JsonFiles.Integer(asset, "size") ?? 0;
            string digest = JsonFiles.Text(asset, "digest");
            return new WindowsRelease(version, name, size,
                size > 0 && digest != null && Sha256Digest.IsMatch(digest) ? digest.Substring(7).ToLowerInvariant() : null);
        }

        public async Task Download(WindowsRelease release, string destination, CancellationToken cancel)
        {
            if (!release.CanDownload)
                throw new UiFormatException("Updates.PackageUnavailable", release.Version);

            string staging = Path.Combine(Path.GetDirectoryName(destination), Guid.NewGuid().ToString("N") + ".part");
            try
            {
                var uri = new Uri("https://github.com/" + Repository + "/releases/download/v" + release.Version + "/" + release.FileName);
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    timeout.CancelAfter(TimeSpan.FromMinutes(2));
                    using (var response = await GetAsset(uri, timeout.Token).ConfigureAwait(false))
                    using (Stream input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true))
                    {
                        var buffer = new byte[81920];
                        int count;
                        while ((count = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) != 0)
                        {
                            if (output.Length + count > release.Size)
                                throw new UiFormatException("Updates.IntegrityError");
                            await output.WriteAsync(buffer, 0, count, timeout.Token).ConfigureAwait(false);
                        }

                        output.Position = 0;
                        using (SHA256 sha256 = SHA256.Create())
                        {
                            string digest = BitConverter.ToString(sha256.ComputeHash(output)).Replace("-", "").ToLowerInvariant();
                            if (output.Length != release.Size || digest != release.Digest)
                                throw new UiFormatException("Updates.IntegrityError");
                        }
                    }
                }
                cancel.ThrowIfCancellationRequested();
                if (File.Exists(destination))
                    File.Replace(staging, destination, null);
                else
                    File.Move(staging, destination);
            }
            finally
            {
                if (File.Exists(staging))
                    File.Delete(staging);
            }
        }

        private async Task<HttpResponseMessage> GetAsset(Uri uri, CancellationToken cancel)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                using (var request = Request(uri))
                {
                    var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                        return response;
                    using (response)
                    {
                        Uri location = response.Headers.Location;
                        if ((int)response.StatusCode < 300 || (int)response.StatusCode >= 400 || location == null)
                            response.EnsureSuccessStatusCode();
                        Uri next = new Uri(uri, location);
                        if (next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0
                            || (next.Host != "github.com" && next.Host != "release-assets.githubusercontent.com" && next.Host != "objects.githubusercontent.com"))
                            throw new UiFormatException("Updates.InvalidDownload");
                        uri = next;
                    }
                }
            }
            throw new UiFormatException("Updates.InvalidDownload");
        }

        private static HttpRequestMessage Request(Uri uri)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("BirthdayReminder");
            return request;
        }
    }
}
