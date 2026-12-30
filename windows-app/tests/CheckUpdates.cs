using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal static class CheckUpdates
    {
        public static void Run(AppPaths paths)
        {
            string root = Path.GetDirectoryName(paths.SettingsFile);
            Directory.CreateDirectory(root);
            var newer = new Version(typeof(MainWindow).Assembly.GetName().Version.Major + 1, 10, 0);
            var package = new byte[] { 11, 22, 33 };
            var apiPageOne = Enumerable.Repeat(Release("android-v99.0.0", false), 99)
                .Concat(new[] { Release("v" + new Version(newer.Major, 9, 0), false) }).ToArray();
            var apiPageTwo = new[]
            {
                Release("v" + newer, false, package),
                Release("v" + new Version(newer.Major + 1, 0, 0), true, package),
                Release("v" + new Version(newer.Major + 2, 0, 0) + "-rc.1", false, package)
            };
            string path = Path.Combine(root, "releases.json");
            JsonFiles.Save(path, apiPageOne);
            string firstPage = JsonFiles.ReadText(path);
            JsonFiles.Save(path, apiPageTwo);
            string secondPage = JsonFiles.ReadText(path);
            bool corrupt = false;
            bool unsafeRedirect = false;
            bool sawZipRequest = false;
            using (var http = new HttpClient(new FixtureHandler(uri =>
            {
                if (uri.Host == "api.github.com")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(uri.Query.EndsWith("&page=1", StringComparison.Ordinal) ? firstPage : secondPage)
                    };
                if (uri.Host == "github.com")
                {
                    sawZipRequest = uri.AbsolutePath.EndsWith("-portable.zip", StringComparison.Ordinal);
                    Require(uri.AbsolutePath.Contains("/download/v" + newer + "/"), "Download uses the selected release");
                    var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                    redirect.Headers.Location = new Uri(unsafeRedirect ? "https://example.test/file"
                        : "https://release-assets.githubusercontent.com/file");
                    return redirect;
                }
                Require(uri.Host == "release-assets.githubusercontent.com", "Only the expected asset host is requested");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(corrupt ? new byte[] { 0, 22, 33 } : package)
                };
            })))
            {
                var client = new ApplicationUpdates(http);
                WindowsRelease msi = client.Latest(false, CancellationToken.None).GetAwaiter().GetResult();
                WindowsRelease zip = client.Latest(true, CancellationToken.None).GetAwaiter().GetResult();
                Require(msi.Version == newer && msi.CanDownload && msi.FileName.EndsWith("-x64.msi", StringComparison.Ordinal)
                    && zip.Version == newer && zip.CanDownload && zip.FileName.EndsWith("-portable.zip", StringComparison.Ordinal),
                    "GitHub releases are paginated and sorted by stable Windows version, with separate MSI and ZIP assets");

                string destination = Path.Combine(root, "update.zip");
                client.Download(zip, destination, CancellationToken.None).GetAwaiter().GetResult();
                Require(sawZipRequest && File.ReadAllBytes(destination).SequenceEqual(package), "The checked ZIP is saved");
                corrupt = true;
                ExpectDownloadFailure(client, zip, destination, "Updates.IntegrityError");
                Require(File.ReadAllBytes(destination).SequenceEqual(package), "A bad download does not replace an existing file");
                unsafeRedirect = true;
                ExpectDownloadFailure(client, zip, destination, "Updates.InvalidDownload");
                Require(!Directory.GetFiles(root, "*.part").Any(), "Rejected downloads leave no partial package");

                var settings = new AppSettings(paths.SettingsFile) { Language = "RU-RU" };
                settings.Save();
                using (var window = new MainWindow(paths, () => new DateTime(2026, 7, 1), applicationUpdates: client))
                {
                    window.Show();
                    var tabs = Descendants(window).OfType<TabControl>().Single();
                    tabs.SelectedIndex = 2;
                    var controls = Descendants(tabs.SelectedTab).ToArray();
                    var check = controls.OfType<Button>().Single(button => button.Text == "Проверить обновления приложения");
                    var install = controls.OfType<Button>().Single(button => button.Text == "Скачать и установить");
                    Require(!install.Visible, "The installer action starts hidden");
                    check.PerformClick();
                    Application.DoEvents();
                    Require(install.Visible && install.Enabled
                        && controls.OfType<Label>().Any(label => label.Text == "Доступна версия " + newer + "."),
                        "The Settings button exposes the verified update route for the installed version");
                    window.ExitApplication();
                }
            }
            Console.WriteLine("PASS: stable Windows updates, MSI and ZIP selection, digest checks and Settings.");
        }

        private static object Release(string tag, bool preview, byte[] package = null)
        {
            var assets = new List<object>();
            foreach (string suffix in new[] { ".msi", "-portable.zip" })
            {
                if (package != null)
                    assets.Add(new { name = "BirthdayReminder-" + tag.Substring(1) + "-x64" + suffix, state = "uploaded",
                        size = package.Length, digest = "sha256:" + PagesCatalogClient.Digest(package) });
            }
            return new { tag_name = tag, draft = false, prerelease = preview, assets };
        }

        private static void ExpectDownloadFailure(ApplicationUpdates client, WindowsRelease release, string path, string key)
        {
            try
            {
                client.Download(release, path, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (UiFormatException error)
            {
                Require(error.Key == key, "The update is rejected for the expected reason");
                return;
            }
            throw new InvalidOperationException("An unverified package was accepted");
        }

        private static IEnumerable<Control> Descendants(Control control)
        {
            foreach (Control child in control.Controls)
            {
                yield return child;
                foreach (Control nested in Descendants(child))
                    yield return nested;
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private sealed class FixtureHandler : HttpMessageHandler
        {
            private readonly Func<Uri, HttpResponseMessage> reply;

            public FixtureHandler(Func<Uri, HttpResponseMessage> reply)
            {
                this.reply = reply;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(reply(request.RequestUri));
            }
        }
    }
}
