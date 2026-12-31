using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace BirthdayReminder
{
    internal class CatalogEntry
    {
        public string Id;
        public string Name;
        public string Description;
    }

    internal sealed class Universe : CatalogEntry
    {
        public int Color;
        public List<CatalogEntry> Series = new List<CatalogEntry>();
        public List<Character> Characters = new List<Character>();
    }

    internal sealed class Character : CatalogEntry
    {
        public Birthday Birthday;
        public List<string> SeriesIds;
        public string[] SearchNames;
        public string BirthdaySource;
    }

    internal sealed class Birthday
    {
        public int? Year;
        public int? Month;
        public int? Day;

        public bool IsAnnual { get { return Month.HasValue && Day.HasValue; } }
    }

    internal sealed class Catalog
    {
        public List<Universe> Universes = new List<Universe>();
        public SortedSet<string> Languages = new SortedSet<string>(StringComparer.Ordinal) { "EN-US", "RU-RU" };
        public List<string> Issues = new List<string>();
    }

    internal sealed class CatalogStore
    {
        private const string DownloadPrefix = "catalog-";
        private static readonly Regex DownloadId = new Regex(@"\A[a-z0-9][a-z0-9-]*\z", RegexOptions.CultureInvariant);
        private static readonly Regex TimestampPattern = new Regex(
            @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant);
        private static readonly Regex LanguagePattern = new Regex(
            @"^[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*$", RegexOptions.CultureInvariant);

        private readonly string programDirectory;
        private readonly string userDirectory;
        private readonly string downloadDirectory;

        public CatalogStore(string programDirectory, string userDirectory, string downloadDirectory = null)
        {
            this.programDirectory = Path.GetFullPath(programDirectory);
            this.userDirectory = Path.GetFullPath(userDirectory);
            this.downloadDirectory = downloadDirectory;
        }

        public Catalog Load(string language, UiLocale ui = null)
        {
            ui = ui ?? UiLocale.BuiltIn;
            var catalog = new Catalog();
            var versions = ReadLocalVersions(catalog.Issues, ui);
            foreach (string file in CatalogFiles(downloadDirectory, catalog.Issues, ui))
                versions.AddRange(ReadFile(file, catalog.Issues, ui, downloaded: true));

            var merged = new Dictionary<string, Dictionary<string, MergedUniverse>>(StringComparer.Ordinal);
            foreach (var group in versions.GroupBy(version => new { version.UniverseId, version.Language }))
            {
                var universe = new MergedUniverse();
                foreach (var time in group.GroupBy(version => version.Timestamp).OrderBy(items => items.Key))
                {
                    List<CatalogVersion> distinct = time.ToList();
                    CatalogVersion firstLocal = distinct.FirstOrDefault(version => !version.Downloaded);
                    if (firstLocal != null)
                        distinct.RemoveAll(version => version.Downloaded && JsonFiles.SameValue(firstLocal.Fields, version.Fields));
                    if (distinct.Count > 1)
                    {
                        catalog.Issues.Add(ui.Text("Errors.DuplicateTimestamp",
                            group.Key.UniverseId, group.Key.Language, time.Key,
                            string.Join(", ", distinct.Select(version => version.Location))));
                        continue;
                    }

                    universe.Apply(distinct.Single());
                }

                if (universe.Location == null)
                    continue;
                Dictionary<string, MergedUniverse> translations;
                if (!merged.TryGetValue(group.Key.UniverseId, out translations))
                {
                    translations = new Dictionary<string, MergedUniverse>(StringComparer.Ordinal);
                    merged.Add(group.Key.UniverseId, translations);
                }
                translations.Add(group.Key.Language, universe);
            }

            foreach (var entry in merged)
            {
                MergedUniverse baseVersion;
                if (!entry.Value.TryGetValue("EN-US", out baseVersion))
                    continue;

                Universe universe = BuildUniverse(entry.Key, baseVersion, entry.Value, language, catalog.Issues, ui);
                if (universe != null)
                {
                    catalog.Universes.Add(universe);
                    catalog.Languages.UnionWith(entry.Value.Keys);
                }
            }
            return catalog;
        }

        public HashSet<string> LocalDigests()
        {
            var digests = new HashSet<string>(StringComparer.Ordinal);
            var ignoredIssues = new List<string>();
            foreach (string file in LocalFiles(ignoredIssues, UiLocale.BuiltIn))
            {
                try { digests.Add(PagesCatalogClient.Digest(File.ReadAllBytes(file))); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return digests;
        }

        public string DownloadedRevision(string universeId)
        {
            string file = DownloadPath(universeId);
            if (!File.Exists(file))
                return null;
            try
            {
                return JsonFiles.Text(JsonFiles.Parse(JsonFiles.ReadText(file)) as Dictionary<string, object>, "revision");
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException
                    || error is FormatException || error is OverflowException))
                    throw;
                return null;
            }
        }

        internal static bool IsDownloadId(string id)
        {
            return id != null && DownloadId.IsMatch(id);
        }

        public IEnumerable<string> DownloadedIds(UiLocale ui)
        {
            return CatalogFiles(downloadDirectory, new List<string>(), ui)
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => name.StartsWith(DownloadPrefix, StringComparison.Ordinal))
                .Select(name => name.Substring(DownloadPrefix.Length)).Where(IsDownloadId);
        }

        public void RemoveDownload(string universeId)
        {
            try { File.Delete(DownloadPath(universeId)); }
            catch (DirectoryNotFoundException) { }
        }

        public void StoreDownload(PagesCatalogEntry entry, IList<string> contents, UiLocale ui = null)
        {
            ui = ui ?? UiLocale.BuiltIn;
            var issues = new List<string>();
            var versions = new List<CatalogVersion>();
            for (int index = 0; index < entry.Files.Count; index++)
            {
                string language = entry.Files[index].Language;
                string location = entry.UniverseId + " / " + language;
                var file = JsonFiles.Parse(contents[index]) as Dictionary<string, object>;
                List<CatalogVersion> parsed = ParseRecords(location, file, issues, ui, downloaded: true);
                if (parsed.Count != 1 || parsed[0].UniverseId != entry.UniverseId || parsed[0].Language != language)
                    throw new UiFormatException("Errors.PagesMismatch", location);
                versions.Add(parsed[0]);
            }

            var translations = versions.ToDictionary(version => version.Language, version =>
            {
                var universe = new MergedUniverse();
                universe.Apply(version);
                return universe;
            }, StringComparer.Ordinal);
            BuildUniverse(entry.UniverseId, translations["EN-US"], translations, "EN-US", issues, ui);
            if (issues.Count > 0)
                throw new FormatException(string.Join(Environment.NewLine, issues));

            var local = ReadLocalVersions(new List<string>(), ui).Where(version => version.UniverseId == entry.UniverseId).ToList();
            foreach (CatalogVersion version in versions)
            {
                List<CatalogVersion> sameTime = local.Where(item => item.Language == version.Language && item.Timestamp == version.Timestamp).ToList();
                if (sameTime.Count > 1 || (sameTime.Count == 1 && !JsonFiles.SameValue(sameTime[0].Fields, version.Fields)))
                    throw new UiFormatException("Errors.PagesDuplicate", version.Location, string.Join(", ", sameTime.Select(item => item.Location)));
            }

            JsonFiles.Save(DownloadPath(entry.UniverseId), new Dictionary<string, object>
            {
                { "revision", entry.Revision },
                { "catalogs", versions.Select(version => version.Fields).ToArray() }
            });
        }

        private string DownloadPath(string universeId)
        {
            if (!IsDownloadId(universeId))
                throw new ArgumentException("Invalid downloaded universe ID", "universeId");
            return Path.Combine(downloadDirectory, DownloadPrefix + universeId + ".json");
        }

        private List<CatalogVersion> ReadLocalVersions(List<string> issues, UiLocale ui)
        {
            return LocalFiles(issues, ui).SelectMany(file => ReadFile(file, issues, ui)).ToList();
        }

        private IEnumerable<string> LocalFiles(List<string> issues, UiLocale ui)
        {
            return new[] { programDirectory, userDirectory }.Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(folder => CatalogFiles(folder, issues, ui));
        }

        private static IEnumerable<string> CatalogFiles(string folder, List<string> issues, UiLocale ui)
        {
            if (!Directory.Exists(folder))
                return Enumerable.Empty<string>();
            try
            {
                return Directory.GetFiles(folder, "*.json").Where(file => string.Equals(Path.GetExtension(file), ".json", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(file => file, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException))
                    throw;
                issues.Add(ui.Text("Common.WithDetail", folder, ui.Message(error)));
                return Enumerable.Empty<string>();
            }
        }

        public bool Import(string file, List<string> issues, Func<IList<string>, bool> acceptPartial, UiLocale ui = null)
        {
            ui = ui ?? UiLocale.BuiltIn;
            string contents;
            try
            {
                contents = JsonFiles.ReadText(file);
            }
            catch (IOException error)
            {
                issues.Add(ui.Text("Common.WithDetail", file, ui.Message(error)));
                return false;
            }
            catch (UnauthorizedAccessException error)
            {
                issues.Add(ui.Text("Common.WithDetail", file, ui.Message(error)));
                return false;
            }
            catch (ArgumentException error)
            {
                issues.Add(ui.Text("Common.WithDetail", file, ui.Message(error)));
                return false;
            }

            var validationIssues = new List<string>();
            List<CatalogVersion> versions = ParseVersions(file, contents, validationIssues, ui);
            issues.AddRange(validationIssues);
            if (versions.Count == 0 || (validationIssues.Count != 0 && !acceptPartial(validationIssues)))
                return false;

            string name = Path.GetFileNameWithoutExtension(file);
            for (int number = 1; ; number++)
            {
                string suffix = number == 1 ? "" : "-" + number.ToString(CultureInfo.InvariantCulture);
                string destination = Path.Combine(userDirectory, name + suffix + ".json");
                try
                {
                    JsonFiles.Write(destination, contents, false);
                    return true;
                }
                catch (IOException error)
                {
                    if (!File.Exists(destination))
                    {
                        issues.Add(ui.Text("Common.WithDetail", destination, ui.Message(error)));
                        return false;
                    }
                }
                catch (UnauthorizedAccessException error)
                {
                    issues.Add(ui.Text("Common.WithDetail", destination, ui.Message(error)));
                    return false;
                }
            }
        }

        private static List<CatalogVersion> ReadFile(string file, List<string> issues, UiLocale ui, bool downloaded = false)
        {
            try
            {
                string contents = JsonFiles.ReadText(file);
                if (!downloaded)
                    return ParseVersions(file, contents, issues, ui);
                var package = JsonFiles.Parse(contents) as Dictionary<string, object>;
                var catalogs = JsonFiles.Array(package, "catalogs");
                if (string.IsNullOrEmpty(JsonFiles.Text(package, "revision")) || catalogs == null || catalogs.Count == 0)
                    throw new UiFormatException("Errors.BadPagesPackage");
                return ParseRecords(file, catalogs, issues, ui, downloaded: true);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException
                    || error is FormatException || error is OverflowException))
                    throw;
                issues.Add(ui.Text("Common.WithDetail", file, ui.Message(error)));
            }
            return new List<CatalogVersion>();
        }

        private static List<CatalogVersion> ParseVersions(string path, string json, List<string> issues, UiLocale ui)
        {
            try
            {
                return ParseRecords(path, JsonFiles.Parse(json), issues, ui);
            }
            catch (Exception error)
            {
                if (!(error is FormatException || error is ArgumentException || error is OverflowException))
                    throw;
                issues.Add(ui.Text("Common.WithDetail", path, ui.Message(error)));
                return new List<CatalogVersion>();
            }
        }

        private static List<CatalogVersion> ParseRecords(string path, object root, List<string> issues, UiLocale ui, bool downloaded = false)
        {
            var versions = new List<CatalogVersion>();
            var items = root as List<object>;
            if (items == null)
                items = new List<object> { root };

            for (int index = 0; index < items.Count; index++)
            {
                string location = root is List<object>
                    ? string.Format(CultureInfo.InvariantCulture, "{0} [{1}]", path, index + 1)
                    : path;
                var fields = items[index] as Dictionary<string, object>;
                string id = JsonFiles.Text(fields, "universeId");
                string language = JsonFiles.Text(fields, "language");
                string timestamp = JsonFiles.Text(fields, "timestamp");
                DateTimeOffset instant;
                if (string.IsNullOrWhiteSpace(id) || language == null || !LanguagePattern.IsMatch(language)
                    || timestamp == null || !TimestampPattern.IsMatch(timestamp)
                    || !DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out instant))
                {
                    issues.Add(ui.Text("Errors.CatalogMetadata", location));
                    continue;
                }

                if (!ValidateRecords(fields, "series") || !ValidateRecords(fields, "characters"))
                {
                    issues.Add(ui.Text("Errors.CatalogRecords", location));
                    continue;
                }

                versions.Add(new CatalogVersion
                {
                    UniverseId = id,
                    Language = language.ToUpperInvariant(),
                    Timestamp = instant.ToUniversalTime(),
                    Location = location,
                    Downloaded = downloaded,
                    Fields = fields
                });
            }
            return versions;
        }

        private static bool ValidateRecords(Dictionary<string, object> fields, string key)
        {
            if (!fields.ContainsKey(key))
                return true;
            List<object> records = JsonFiles.Array(fields, key);
            if (records == null)
                return false;

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (object record in records)
            {
                string id = JsonFiles.Text(record as Dictionary<string, object>, "id");
                if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                    return false;
            }
            return true;
        }

        private static Universe BuildUniverse(string id, MergedUniverse source, Dictionary<string, MergedUniverse> versions,
            string language, List<string> issues, UiLocale ui)
        {
            string color = JsonFiles.Text(source.Fields, "backgroundColor");
            int rgb;
            if (string.IsNullOrWhiteSpace(JsonFiles.Text(source.Fields, "name")) || color == null || color.Length != 7
                || color[0] != '#' || !int.TryParse(color.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
            {
                issues.Add(ui.Text("Errors.CatalogNameAndColor", source.Location, id));
                return null;
            }

            MergedUniverse translation;
            versions.TryGetValue(language, out translation);
            var universe = new Universe { Color = rgb };
            FillEntry(universe, id, source.Fields, translation == null ? null : translation.Fields);
            foreach (var series in source.Series)
            {
                if (!HasName(series.Key, series.Value, source.Location, issues, ui))
                    continue;
                var entry = new CatalogEntry();
                FillEntry(entry, series.Key, series.Value, Record(translation == null ? null : translation.Series, series.Key));
                universe.Series.Add(entry);
            }

            var knownSeries = new HashSet<string>(universe.Series.Select(series => series.Id), StringComparer.Ordinal);
            foreach (var character in source.Characters)
            {
                if (!HasName(character.Key, character.Value, source.Location, issues, ui))
                    continue;
                var entry = new Character
                {
                    Birthday = ReadBirthday(character.Value, source.Location, character.Key, issues, ui),
                    SeriesIds = new List<string>(),
                    BirthdaySource = JsonFiles.Text(character.Value, "birthdaySource"),
                    SearchNames = versions.Values
                        .Select(version => JsonFiles.Text(Record(version.Characters, character.Key), "name"))
                        .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal).ToArray()
                };
                FillEntry(entry, character.Key, character.Value, Record(translation == null ? null : translation.Characters, character.Key));
                foreach (object value in JsonFiles.Array(character.Value, "seriesIds") ?? new List<object>())
                {
                    string seriesId = value as string;
                    if (seriesId == null || !knownSeries.Contains(seriesId))
                        issues.Add(ui.Text("Errors.UnknownSeries", source.Location, character.Key, value));
                    else if (!entry.SeriesIds.Contains(seriesId))
                        entry.SeriesIds.Add(seriesId);
                }
                universe.Characters.Add(entry);
            }
            return universe;
        }

        private static bool HasName(string id, Dictionary<string, object> fields, string location, List<string> issues, UiLocale ui)
        {
            if (!string.IsNullOrWhiteSpace(JsonFiles.Text(fields, "name")))
                return true;
            issues.Add(ui.Text("Errors.CatalogName", location, id));
            return false;
        }

        private static Birthday ReadBirthday(Dictionary<string, object> fields, string location, string id, List<string> issues, UiLocale ui)
        {
            var date = JsonFiles.Object(fields, "birthday");
            if (date == null)
                return new Birthday();
            var birthday = new Birthday
            {
                Year = JsonFiles.Integer(date, "year"),
                Month = JsonFiles.Integer(date, "month"),
                Day = JsonFiles.Integer(date, "day")
            };
            if (birthday.Month < 1 || birthday.Month > 12)
            {
                issues.Add(ui.Text("Errors.InvalidBirthMonth", location, id));
                birthday.Month = null;
            }
            if (birthday.Day < 1 || birthday.Day > (birthday.Month.HasValue ? DateTime.DaysInMonth(2000, birthday.Month.Value) : 31))
            {
                issues.Add(ui.Text("Errors.InvalidBirthDay", location, id));
                birthday.Day = null;
            }
            return birthday;
        }

        private static Dictionary<string, object> Record(Dictionary<string, Dictionary<string, object>> entries, string id)
        {
            Dictionary<string, object> record;
            return entries != null && entries.TryGetValue(id, out record) ? record : null;
        }

        private static void FillEntry(CatalogEntry item, string id, Dictionary<string, object> source, Dictionary<string, object> translation)
        {
            item.Id = id;
            string name = JsonFiles.Text(translation, "name");
            item.Name = string.IsNullOrWhiteSpace(name) ? JsonFiles.Text(source, "name") : name;
            item.Description = JsonFiles.Text(translation, "description") ?? JsonFiles.Text(source, "description") ?? "";
        }

        private sealed class CatalogVersion
        {
            public bool Downloaded;
            public string UniverseId;
            public string Language;
            public DateTimeOffset Timestamp;
            public string Location;
            public Dictionary<string, object> Fields;
        }

        private sealed class MergedUniverse
        {
            public string Location;
            public readonly Dictionary<string, object> Fields = new Dictionary<string, object>(StringComparer.Ordinal);
            public readonly Dictionary<string, Dictionary<string, object>> Series = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            public readonly Dictionary<string, Dictionary<string, object>> Characters = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);

            public void Apply(CatalogVersion version)
            {
                Location = version.Location;
                bool structure = version.Language == "EN-US";
                CopyFields(Fields, version.Fields, structure ? new[] { "name", "description", "backgroundColor" } : new[] { "name", "description" });
                MergeRecords(Series, JsonFiles.Array(version.Fields, "series"), new[] { "name", "description" });
                MergeRecords(Characters, JsonFiles.Array(version.Fields, "characters"),
                    structure ? new[] { "name", "description", "birthday", "birthdaySource", "seriesIds" } : new[] { "name", "description" });
            }

            private static void MergeRecords(Dictionary<string, Dictionary<string, object>> entries, List<object> updates, string[] keys)
            {
                if (updates == null)
                    return;
                foreach (Dictionary<string, object> update in updates)
                {
                    string id = JsonFiles.Text(update, "id");
                    Dictionary<string, object> target;
                    if (!entries.TryGetValue(id, out target))
                    {
                        target = new Dictionary<string, object>(StringComparer.Ordinal);
                        entries.Add(id, target);
                    }
                    CopyFields(target, update, keys);
                }
            }

            private static void CopyFields(Dictionary<string, object> target, Dictionary<string, object> source, string[] keys)
            {
                foreach (string key in keys)
                {
                    object value;
                    if (source.TryGetValue(key, out value))
                        target[key] = value;
                }
            }
        }
    }
}
