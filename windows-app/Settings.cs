using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BirthdayReminder
{
    internal sealed class AppPaths
    {
        public readonly string CatalogFolder;
        public readonly string CatalogDownloadsFolder;
        public readonly string LocalesFolder;
        public readonly string SettingsFile;
        public readonly string DeviceStateFile;
        public readonly CatalogStore Catalogs;
        public readonly bool IsPortable;

        public AppPaths(string programFolder, string roamingFolder, string deviceFolder)
        {
            CatalogFolder = Path.Combine(roamingFolder, "data");
            LocalesFolder = Path.Combine(programFolder, "locales");
            string portable = Path.Combine(programFolder, "portable.json");
            IsPortable = File.Exists(portable);
            SettingsFile = IsPortable ? portable : Path.Combine(roamingFolder, "settings.json");
            DeviceStateFile = Path.Combine(deviceFolder, "reminder-state.json");
            CatalogDownloadsFolder = Path.Combine(IsPortable ? programFolder : roamingFolder, "catalog-downloads");
            Catalogs = new CatalogStore(Path.Combine(programFolder, "data"), CatalogFolder, CatalogDownloadsFolder);
        }
    }

    internal sealed class AppSettings
    {
        private readonly string path;
        private readonly Dictionary<string, object> fields;

        public AppSettings(string path)
        {
            this.path = path;
            fields = File.Exists(path)
                ? JsonFiles.Parse(JsonFiles.ReadText(path)) as Dictionary<string, object>
                : new Dictionary<string, object>(StringComparer.Ordinal);
            if (fields == null)
                throw new UiFormatException("Errors.SettingsObject");
            object version = JsonFiles.Field(fields, "schemaVersion");
            if (version != null && JsonFiles.Integer(fields, "schemaVersion") != 1)
                throw new UiFormatException("Errors.SettingsVersion");
        }

        private AppSettings()
        {
            fields = new Dictionary<string, object>(StringComparer.Ordinal);
        }

        public static AppSettings SessionDefaults()
        {
            return new AppSettings();
        }

        public string Language
        {
            get
            {
                return UiLocale.NormalizeCode(JsonFiles.Text(fields, "language"));
            }
            set { fields["language"] = value; }
        }

        public TimeSpan ReminderTime
        {
            get
            {
                DateTime time;
                return DateTime.TryParseExact(JsonFiles.Text(Notifications, "time"), "HH:mm", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out time) ? time.TimeOfDay : TimeSpan.FromHours(9);
            }
            set { Notifications["time"] = value.ToString(@"hh\:mm", CultureInfo.InvariantCulture); }
        }

        public string LeapDayPolicy
        {
            get
            {
                string value = JsonFiles.Text(Notifications, "leapDayPolicy");
                return value == "mar1" || value == "skip" ? value : "feb28";
            }
            set { Notifications["leapDayPolicy"] = value; }
        }

        public bool CompactCard
        {
            get
            {
                List<object> windows = JsonFiles.Array(JsonFiles.Object(Notifications, "channels"), "windows");
                return windows == null || windows.Contains("compactCard");
            }
            set { SetWindowsChannel("compactCard", value, "toastBanner"); }
        }

        public bool ToastBanner
        {
            get
            {
                List<object> windows = JsonFiles.Array(JsonFiles.Object(Notifications, "channels"), "windows");
                return windows != null && windows.Contains("toastBanner") && !CompactCard;
            }
            set { SetWindowsChannel("toastBanner", value, "compactCard"); }
        }

        public bool NotificationCenter
        {
            get
            {
                List<object> windows = JsonFiles.Array(JsonFiles.Object(Notifications, "channels"), "windows");
                return windows != null && windows.Contains("notificationCenter");
            }
            set { SetWindowsChannel("notificationCenter", value); }
        }

        public bool TaskbarBand
        {
            get
            {
                List<object> windows = JsonFiles.Array(JsonFiles.Object(Notifications, "channels"), "windows");
                return windows != null && windows.Contains("taskbarBand");
            }
            set { SetWindowsChannel("taskbarBand", value); }
        }

        private void SetWindowsChannel(string channel, bool enabled, string incompatible = null)
        {
            var channels = Section(Notifications, "channels");
            var windows = JsonFiles.Array(channels, "windows") ?? new List<object> { "compactCard" };
            windows.RemoveAll(mode => object.Equals(mode, channel));
            if (enabled)
            {
                if (incompatible != null)
                    windows.RemoveAll(mode => object.Equals(mode, incompatible));
                windows.Add(channel);
            }
            channels["windows"] = windows;
        }

        public bool IsUniverseEnabled(string universeId)
        {
            List<object> disabled = JsonFiles.Array(JsonFiles.Object(fields, "selection"), "disabledUniverses");
            return disabled == null || !disabled.Contains(universeId);
        }

        public void SetUniverseEnabled(string universeId, bool enabled)
        {
            var selection = Section(fields, "selection");
            var disabled = JsonFiles.Array(selection, "disabledUniverses") ?? new List<object>();
            disabled.RemoveAll(id => object.Equals(id, universeId));
            if (!enabled)
                disabled.Add(universeId);

            if (disabled.Count == 0)
                selection.Remove("disabledUniverses");
            else
                selection["disabledUniverses"] = disabled;
        }

        public IEnumerable<string> EnabledSeries(string universeId)
        {
            var selection = JsonFiles.Object(fields, "selection");
            var entries = JsonFiles.Array(JsonFiles.Object(selection, "enabledSeries"), universeId);
            return entries == null ? Enumerable.Empty<string>() : entries.OfType<string>();
        }

        public void SetSeries(string universeId, string seriesId, bool enabled)
        {
            var all = Section(Section(fields, "selection"), "enabledSeries");
            var ids = JsonFiles.Array(all, universeId) ?? new List<object>();
            ids.RemoveAll(id => object.Equals(id, seriesId));
            if (enabled)
                ids.Add(seriesId);

            all[universeId] = ids;
        }

        public bool InitializeSeries(Universe universe)
        {
            var all = Section(Section(fields, "selection"), "enabledSeries");
            if (all.ContainsKey(universe.Id) || universe.Series.Count == 0)
                return false;

            all[universe.Id] = universe.Series.Select(series => (object)series.Id).ToList();
            return true;
        }

        public string CharacterOverride(string universeId, string characterId)
        {
            var selection = JsonFiles.Object(fields, "selection");
            var all = JsonFiles.Object(selection, "characterOverrides");
            string mode = JsonFiles.Text(JsonFiles.Object(all, universeId), characterId);
            return mode == "include" || mode == "exclude" ? mode : null;
        }

        public void SetCharacterOverride(string universeId, string characterId, string mode)
        {
            var all = Section(Section(fields, "selection"), "characterOverrides");
            var entries = Section(all, universeId);
            if (mode == null)
                entries.Remove(characterId);
            else
                entries[characterId] = mode;
            if (entries.Count == 0)
                all.Remove(universeId);
        }

        public void Save()
        {
            if (path == null)
                throw new UiFormatException("Errors.SettingsRepair");
            fields["schemaVersion"] = 1;
            JsonFiles.Save(path, fields);
        }

        private Dictionary<string, object> Notifications
        {
            get { return Section(fields, "notifications"); }
        }

        private static Dictionary<string, object> Section(Dictionary<string, object> parent, string key)
        {
            var value = JsonFiles.Object(parent, key);
            if (value == null)
            {
                value = new Dictionary<string, object>(StringComparer.Ordinal);
                parent[key] = value;
            }
            return value;
        }
    }

    internal enum Delivery
    {
        Pending,
        Open,
        Dismissed
    }

    internal enum ToastDelivery
    {
        None,
        Silent,
        Banner,
        Sent
    }

    internal sealed class DailyDelivery
    {
        public readonly Delivery Card;
        public readonly ToastDelivery Toast;

        public DailyDelivery(Delivery card, ToastDelivery toast)
        {
            Card = card;
            Toast = toast;
        }

        public bool Started { get { return Card != Delivery.Pending || Toast != ToastDelivery.None; } }
        public bool ToastPending { get { return Toast == ToastDelivery.Silent || Toast == ToastDelivery.Banner; } }
    }

    internal sealed class ReminderState
    {
        private readonly string path;
        private readonly Dictionary<string, object> dates;

        public ReminderState(string path)
        {
            this.path = path;
            dates = File.Exists(path)
                ? JsonFiles.Parse(JsonFiles.ReadText(path)) as Dictionary<string, object>
                : new Dictionary<string, object>(StringComparer.Ordinal);
            if (dates == null)
                throw new UiFormatException("Errors.ReminderState");
        }

        public DailyDelivery For(DateTime date)
        {
            string key = Key(date);
            var state = JsonFiles.Object(dates, key);
            string card = JsonFiles.Text(state, "card") ?? JsonFiles.Text(dates, key);
            string toast = JsonFiles.Text(state, "toast");
            var cardState = card == "open" ? Delivery.Open : card == "dismissed" ? Delivery.Dismissed : Delivery.Pending;
            var toastState = toast == "sent" ? ToastDelivery.Sent :
                toast == "banner" ? ToastDelivery.Banner : toast == "silent" ? ToastDelivery.Silent : ToastDelivery.None;
            return new DailyDelivery(cardState, toastState);
        }

        public void Save(DateTime date, DailyDelivery state)
        {
            string key = Key(date);
            var updated = new Dictionary<string, object>(dates, StringComparer.Ordinal);
            updated[key] = new Dictionary<string, object>
            {
                { "card", state.Card == Delivery.Open ? "open" : state.Card == Delivery.Dismissed ? "dismissed" : null },
                { "toast", state.Toast.ToString().ToLowerInvariant() }
            };
            JsonFiles.Save(path, updated);
            dates[key] = updated[key];
        }

        private static string Key(DateTime date)
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }
}
