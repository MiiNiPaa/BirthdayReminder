using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace BirthdayReminder
{
    internal sealed class PagesCatalogFile
    {
        public string Language;
        public string Sha256;
    }

    internal sealed class PagesCatalogEntry
    {
        public string UniverseId;
        public Dictionary<string, string> Names;
        public int CharacterCount;
        public int? BirthdayCount;
        public List<PagesCatalogFile> Files;

        public string Name(string language)
        {
            string name;
            return Names.TryGetValue(language, out name) ? name : Names["EN-US"];
        }

        public string Revision
        {
            get { return string.Join("|", Files.OrderBy(file => file.Language, StringComparer.Ordinal)
                .Select(file => file.Language + ":" + file.Sha256)); }
        }
    }

    internal sealed class PagesCatalogClient
    {
        internal static readonly Uri IndexUrl = new Uri("https://miinipaa.github.io/BirthdayReminder-Catalog/catalog.json");
        private static readonly Regex UniverseId = new Regex(@"\A[a-z0-9][a-z0-9-]*\z", RegexOptions.CultureInvariant);
        private static readonly Regex Language = new Regex(@"\A[A-Z]{2,8}(-[A-Z0-9]{1,8})*\z", RegexOptions.CultureInvariant);
        private static readonly Regex Sha256 = new Regex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant);
        private static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 16 * 1024 * 1024
        };

        private readonly CatalogStore store;
        private readonly Func<Uri, Task<byte[]>> read;

        public PagesCatalogClient(CatalogStore store, Func<Uri, Task<byte[]>> read = null)
        {
            this.store = store;
            this.read = read ?? Http.GetByteArrayAsync;
        }

        public async Task<List<PagesCatalogEntry>> GetIndex()
        {
            byte[] contents = await read(IndexUrl).ConfigureAwait(false);
            var root = JsonFiles.Parse(JsonFiles.Decode(contents)) as Dictionary<string, object>;
            var universes = JsonFiles.Array(root, "universes");
            if (JsonFiles.Integer(root, "schemaVersion") != 1 || universes == null)
                throw new UiFormatException("Errors.BadPagesIndex");

            var entries = new List<PagesCatalogEntry>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (object value in universes)
            {
                var record = value as Dictionary<string, object>;
                string id = JsonFiles.Text(record, "universeId");
                int? count = JsonFiles.Integer(record, "characterCount");
                int? birthdayCount = JsonFiles.Integer(record, "birthdayCount");
                var names = JsonFiles.Object(record, "names");
                var files = JsonFiles.Array(record, "files");
                if (id == null || !UniverseId.IsMatch(id) || !ids.Add(id) || !count.HasValue || count.Value < 0
                    || string.IsNullOrWhiteSpace(JsonFiles.Text(names, "EN-US")) || files == null)
                    throw new UiFormatException("Errors.BadPagesUniverse", id);

                var entry = new PagesCatalogEntry
                {
                    UniverseId = id, CharacterCount = count.Value,
                    BirthdayCount = birthdayCount >= 0 && birthdayCount <= count ? birthdayCount : null,
                    Names = names.Where(pair => Language.IsMatch(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value as string))
                        .ToDictionary(pair => pair.Key, pair => (string)pair.Value, StringComparer.Ordinal),
                    Files = new List<PagesCatalogFile>()
                };
                var languages = new HashSet<string>(StringComparer.Ordinal);
                foreach (object item in files)
                {
                    var file = item as Dictionary<string, object>;
                    string language = JsonFiles.Text(file, "language");
                    string hash = JsonFiles.Text(file, "sha256");
                    if (language == null || !Language.IsMatch(language) || !languages.Add(language) || hash == null || !Sha256.IsMatch(hash))
                        throw new UiFormatException("Errors.BadPagesFile", id);
                    entry.Files.Add(new PagesCatalogFile { Language = language, Sha256 = hash });
                }
                if (!languages.Contains("EN-US"))
                    throw new UiFormatException("Errors.PagesMissingEnglish", id);
                entries.Add(entry);
            }
            return entries;
        }

        public async Task Download(PagesCatalogEntry entry, UiLocale ui = null)
        {
            var catalogs = new List<string>();
            foreach (PagesCatalogFile file in entry.Files)
            {
                byte[] bytes = await read(new Uri(IndexUrl, "files/" + file.Sha256 + ".json")).ConfigureAwait(false);
                if (!string.Equals(file.Sha256, Digest(bytes), StringComparison.Ordinal))
                    throw new UiFormatException("Errors.PagesChecksum", entry.UniverseId, file.Language);
                catalogs.Add(JsonFiles.Decode(bytes));
            }
            store.StoreDownload(entry, catalogs, ui);
        }

        internal static string Digest(byte[] bytes)
        {
            using (SHA256 algorithm = SHA256.Create())
                return string.Concat(algorithm.ComputeHash(bytes).Select(value => value.ToString("x2", CultureInfo.InvariantCulture)));
        }
    }
}
