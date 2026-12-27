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
        private static readonly Regex TimestampPattern = new Regex(
            @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant);
        private static readonly Regex LanguagePattern = new Regex(
            @"^[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*$", RegexOptions.CultureInvariant);

        private readonly string programDirectory;
        private readonly string userDirectory;

        public CatalogStore(string programDirectory, string userDirectory)
        {
            this.programDirectory = Path.GetFullPath(programDirectory);
            this.userDirectory = Path.GetFullPath(userDirectory);
        }

        public Catalog Load(string language)
        {
            var catalog = new Catalog();
            var versions = new List<CatalogVersion>();
            foreach (string folder in new[] { programDirectory, userDirectory }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(folder))
                    continue;

                try
                {
                    foreach (string file in Directory.GetFiles(folder, "*.json").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
                    {
                        if (!string.Equals(Path.GetExtension(file), ".json", StringComparison.OrdinalIgnoreCase))
                            continue;
                        versions.AddRange(ReadFile(file, catalog.Issues));
                    }
                }
                catch (IOException error)
                {
                    catalog.Issues.Add(folder + " — " + error.Message);
                }
                catch (UnauthorizedAccessException error)
                {
                    catalog.Issues.Add(folder + " — " + error.Message);
                }
            }

            var merged = new Dictionary<string, Dictionary<string, MergedUniverse>>(StringComparer.Ordinal);
            foreach (var group in versions.GroupBy(version => new { version.UniverseId, version.Language }))
            {
                var universe = new MergedUniverse();
                foreach (var time in group.GroupBy(version => version.Timestamp).OrderBy(items => items.Key))
                {
                    if (time.Count() > 1)
                    {
                        catalog.Issues.Add(string.Format(CultureInfo.InvariantCulture,
                            "{0} / {1} — duplicate timestamp {2:O}: {3}",
                            group.Key.UniverseId, group.Key.Language, time.Key,
                            string.Join(", ", time.Select(version => version.Location))));
                        continue;
                    }

                    universe.Apply(time.Single());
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

                Universe universe = BuildUniverse(entry.Key, baseVersion, entry.Value, language, catalog.Issues);
                if (universe != null)
                {
                    catalog.Universes.Add(universe);
                    catalog.Languages.UnionWith(entry.Value.Keys);
                }
            }
            return catalog;
        }

        public bool Import(string file, List<string> issues, Func<IList<string>, bool> acceptPartial)
        {
            string contents;
            try
            {
                contents = JsonFiles.ReadText(file);
            }
            catch (IOException error)
            {
                issues.Add(file + " — " + error.Message);
                return false;
            }
            catch (UnauthorizedAccessException error)
            {
                issues.Add(file + " — " + error.Message);
                return false;
            }
            catch (ArgumentException error)
            {
                issues.Add(file + " — " + error.Message);
                return false;
            }

            var validationIssues = new List<string>();
            List<CatalogVersion> versions = ParseVersions(file, contents, validationIssues);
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
                        issues.Add(destination + " — " + error.Message);
                        return false;
                    }
                }
                catch (UnauthorizedAccessException error)
                {
                    issues.Add(destination + " — " + error.Message);
                    return false;
                }
            }
        }

        private static List<CatalogVersion> ReadFile(string file, List<string> issues)
        {
            try
            {
                return ParseVersions(file, JsonFiles.ReadText(file), issues);
            }
            catch (IOException error)
            {
                issues.Add(file + " — " + error.Message);
            }
            catch (UnauthorizedAccessException error)
            {
                issues.Add(file + " — " + error.Message);
            }
            catch (ArgumentException error)
            {
                issues.Add(file + " — " + error.Message);
            }
            return new List<CatalogVersion>();
        }

        private static List<CatalogVersion> ParseVersions(string path, string json, List<string> issues)
        {
            var versions = new List<CatalogVersion>();
            object root;
            try
            {
                root = JsonFiles.Parse(json);
            }
            catch (Exception error)
            {
                if (!(error is FormatException || error is ArgumentException || error is OverflowException))
                    throw;
                issues.Add(path + " — " + error.Message);
                return versions;
            }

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
                    issues.Add(location + " — expected universeId, language and an ISO 8601 timestamp with a time zone.");
                    continue;
                }

                if (!ValidateRecords(fields, "series") || !ValidateRecords(fields, "characters"))
                {
                    issues.Add(location + " — series and characters must be arrays of objects with distinct IDs.");
                    continue;
                }

                versions.Add(new CatalogVersion
                {
                    UniverseId = id,
                    Language = language.ToUpperInvariant(),
                    Timestamp = instant.ToUniversalTime(),
                    Location = location,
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
            string language, List<string> issues)
        {
            string color = JsonFiles.Text(source.Fields, "backgroundColor");
            int rgb;
            if (string.IsNullOrWhiteSpace(JsonFiles.Text(source.Fields, "name")) || color == null || color.Length != 7
                || color[0] != '#' || !int.TryParse(color.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
            {
                issues.Add(source.Location + " — " + id + " requires an EN-US name and a #RRGGBB backgroundColor.");
                return null;
            }

            MergedUniverse translation;
            versions.TryGetValue(language, out translation);
            var universe = new Universe { Color = rgb };
            FillEntry(universe, id, source.Fields, translation == null ? null : translation.Fields);
            foreach (var series in source.Series)
            {
                if (!HasName(series.Key, series.Value, source.Location, issues))
                    continue;
                var entry = new CatalogEntry();
                FillEntry(entry, series.Key, series.Value, Record(translation == null ? null : translation.Series, series.Key));
                universe.Series.Add(entry);
            }

            var knownSeries = new HashSet<string>(universe.Series.Select(series => series.Id), StringComparer.Ordinal);
            foreach (var character in source.Characters)
            {
                if (!HasName(character.Key, character.Value, source.Location, issues))
                    continue;
                var entry = new Character
                {
                    Birthday = ReadBirthday(character.Value, source.Location, character.Key, issues),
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
                        issues.Add(source.Location + " — " + character.Key + " refers to an unknown series: " + value);
                    else if (!entry.SeriesIds.Contains(seriesId))
                        entry.SeriesIds.Add(seriesId);
                }
                universe.Characters.Add(entry);
            }
            return universe;
        }

        private static bool HasName(string id, Dictionary<string, object> fields, string location, List<string> issues)
        {
            if (!string.IsNullOrWhiteSpace(JsonFiles.Text(fields, "name")))
                return true;
            issues.Add(location + " — " + id + " requires an EN-US name.");
            return false;
        }

        private static Birthday ReadBirthday(Dictionary<string, object> fields, string location, string id, List<string> issues)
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
                issues.Add(location + " — " + id + " has an invalid birth month.");
                birthday.Month = null;
            }
            if (birthday.Day < 1 || birthday.Day > (birthday.Month.HasValue ? DateTime.DaysInMonth(2000, birthday.Month.Value) : 31))
            {
                issues.Add(location + " — " + id + " has an invalid birth day.");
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
