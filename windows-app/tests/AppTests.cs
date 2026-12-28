using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal static class AppTests
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string root = Path.Combine(Path.GetTempPath(), "BirthdayReminder-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(root);
                if (args.Contains("--notification"))
                {
                    CheckNativeNotifications.Run();
                    return 0;
                }
                if (args.Contains("--desktop"))
                {
                    var paths = TestPaths(root);
                    ImportLuckyStar(paths, args[0]);
                    CheckDesktop.Run(paths);
                    return 0;
                }
                CheckJson();
                CheckLuckyStar(Path.Combine(root, "lucky-star"), args[0]);
                CheckPatches(Path.Combine(root, "patches"));
                CheckSettingsAndRules(Path.Combine(root, "settings"));
                CheckCardPlacement();
                CheckWindow(Path.Combine(root, "window"), args[0]);
                CheckStartup(Path.Combine(root, "startup"));
                CheckCatalogView(Path.Combine(root, "catalog-view"), args[0]);
                CheckWindowsNotifications(Path.Combine(root, "notifications"), args[0]);
                CheckTaskbarOptions(Path.Combine(root, "taskbar-options"), args[0]);
                CheckHiddenTestBirthday(Path.Combine(root, "test-birthday"), args[0]);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        private static void CheckJson()
        {
            var example = (Dictionary<string, object>)JsonFiles.Parse(
                "{\"with space\":{},\"x:y\":[],\"words\":\"Счастливая звезда\",\"month\":2}");
            Require(JsonFiles.Object(example, "with space").Count == 0, "JSON object key with a space");
            Require(JsonFiles.Array(example, "x:y").Count == 0, "JSON array and colon in key");
            Require(JsonFiles.Text(example, "words") == "Счастливая звезда" && JsonFiles.Integer(example, "month") == 2,
                "JSON Unicode and numeric fields");
            foreach (string invalid in new[] { "", "{} {}", "{unquoted:1}", "{'key':1}", "{\"key\":1,}", "[{},]", "{\"key\":01}" })
            {
                bool rejected = false;
                try { JsonFiles.Parse(invalid); }
                catch (FormatException) { rejected = true; }
                Require(rejected, "Rejected malformed JSON: " + invalid);
            }
            Console.WriteLine("PASS: JSON syntax and UTF-8.");
        }

        private static void CheckLuckyStar(string root, string fixtures)
        {
            var paths = TestPaths(root);
            ImportLuckyStar(paths, fixtures);
            Catalog english = paths.Catalogs.Load("EN-US");
            Catalog russian = paths.Catalogs.Load("RU-RU");
            Universe universe = russian.Universes.Single();
            Require(english.Issues.Count == 0 && russian.Issues.Count == 0, string.Join(Environment.NewLine, russian.Issues));
            Require(universe.Name == "Счастливая звезда" && universe.Characters.Count == 41, "Lucky Star localized universe");
            Require(universe.Characters.Count(character => character.SeriesIds.Contains("manga")) == 31, "Lucky Star manga count");
            Require(universe.Characters.Count(character => character.SeriesIds.Contains("tv-anime")) == 35, "Lucky Star anime count");
            Require(english.Universes.Single().Characters.Select(character => character.Id).OrderBy(id => id)
                .SequenceEqual(universe.Characters.Select(character => character.Id).OrderBy(id => id)), "Localized IDs");

            var settings = new AppSettings(paths.SettingsFile);
            DateTime july = new DateTime(2026, 7, 7);
            Require(On(russian, settings, july).Count == 0, "First launch has no enabled series");
            settings.SetSeries(universe.Id, "tv-anime", true);
            settings.SetSeries(universe.Id, "manga", true);
            Require(On(russian, settings, july).Select(item => item.Character.Name).OrderBy(name => name)
                .SequenceEqual(new[] { "Кагами Хиираги", "Цукаса Хиираги" }), "One birthday per twin despite two selected series");
            DateTime february = new DateTime(2026, 2, 3);
            settings.SetSeries(universe.Id, "manga", false);
            Require(On(russian, settings, february).Count == 0, "Manga-only birthday stays out of TV selection");
            settings.SetCharacterOverride(universe.Id, "kou-yasaka", "include");
            Require(On(russian, settings, february).Single().Character.Name == "Ко Ясака", "Manual inclusion");
            settings.SetSeries(universe.Id, "manga", true);
            settings.SetCharacterOverride(universe.Id, "kou-yasaka", "exclude");
            Require(On(russian, settings, february).Count == 0, "Manual exclusion");
            settings.SetCharacterOverride(universe.Id, "kou-yasaka", null);
            Require(On(russian, settings, february).Single().Character.Id == "kou-yasaka", "Return to series selection");
            settings.SetCharacterOverride(universe.Id, "misao-kusakabe", "include");
            Character misao = universe.Characters.Single(character => character.Id == "misao-kusakabe");
            Require(ReminderRules.Reason(universe, misao, settings) == SelectionReason.UnknownDate, "Missing birthday cannot be forced in");

            settings.SetCharacterOverride(universe.Id, "kagami-hiiragi", "include");
            settings.SetCharacterOverride(universe.Id, "tsukasa-hiiragi", "exclude");
            settings.SetUniverseEnabled(universe.Id, false);
            Require(On(russian, settings, july).Count == 0, "Disabled universe filters out both series and manual inclusions");
            Require(settings.EnabledSeries(universe.Id).Count() == 2
                && settings.CharacterOverride(universe.Id, "kagami-hiiragi") == "include"
                && settings.CharacterOverride(universe.Id, "tsukasa-hiiragi") == "exclude", "Disabling preserves both kinds of preferences");
            settings.SetUniverseEnabled(universe.Id, true);
            Require(On(russian, settings, july).Single().Character.Id == "kagami-hiiragi", "Re-enabled universe uses the same selection");
            Console.WriteLine("PASS: Lucky Star imports, localization, series and overrides.");
        }

        private static void CheckPatches(string root)
        {
            string bundled = Path.Combine(root, "bundled");
            string imported = Path.Combine(root, "imported");
            string input = Path.Combine(root, "update.json");
            var store = new CatalogStore(bundled, imported);
            JsonFiles.Write(Path.Combine(bundled, "arbitrary.json"), @"[
                {""universeId"":""u"",""language"":""EN-US"",""timestamp"":""2026-07-01T00:00:00Z"",""name"":""World"",
                ""backgroundColor"":""#65379C"",""series"":[{""id"":""s"",""name"":""Series""}],
                ""characters"":[{""id"":""c"",""name"":""Base"",""description"":""EN description"",
                ""seriesIds"":[""s"",""unknown""],""birthday"":{""year"":2000,""month"":2,""day"":28}}]},
                {""universeId"":""u"",""language"":""EN-US"",""timestamp"":""2026-07-03T00:00:00Z"",""name"":""Ignore this""},
                false,
                {""universeId"":""v"",""language"":""EN-US"",""timestamp"":""2026-07-03T00:00:00Z"",""name"":""Other world"",
                ""backgroundColor"":""#65379C"",""series"":[],""characters"":[]}
            ]", false);
            JsonFiles.Write(input, @"[
                {""universeId"":""u"",""language"":""EN-US"",""timestamp"":""2026-07-02T09:30:00+02:00"",
                ""characters"":[{""id"":""c"",""birthday"":{""month"":2,""day"":29}},{""id"":""d"",""name"":""Additional""}]},
                {""universeId"":""u"",""language"":""EN-US"",""timestamp"":""2026-07-02T22:00:00-02:00"",""name"":""Ignore this too""},
                {""universeId"":""u"",""language"":""ru-ru"",""timestamp"":""2026-07-04T00:00:00Z"",
                ""characters"":[{""id"":""c"",""name"":""Перевод"",""seriesIds"":[""ignored""],""birthday"":{""month"":7,""day"":7}},
                {""id"":""ghost"",""name"":""Пропустить""}]}
            ]", false);
            var issues = new List<string>();
            Require(store.Import(input, issues, partial => true) && issues.Count == 0, "Import versioned catalog");
            Catalog catalog = store.Load("RU-RU");
            Require(catalog.Universes.Count == 2, "Unrelated universe loads despite conflict and invalid sibling");
            Universe universe = catalog.Universes.Single(item => item.Id == "u");
            Require(universe.Name == "World" && universe.Characters.Count == 2, "Conflict excluded while patch adds entries");
            Character character = universe.Characters.Single(item => item.Id == "c");
            Require(character.Name == "Перевод" && character.Description == "EN description", "Localized field fallback");
            Require(character.SearchNames.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(new[] { "Base", "Перевод" }),
                "Search names come from the merged language versions");
            Require(character.Birthday.Day == 29 && !character.Birthday.Year.HasValue && character.SeriesIds.SequenceEqual(new[] { "s" }),
                "Replace full birthday, ignore translated structure, skip unknown association");
            Require(catalog.Issues.Any(issue => issue.Contains("duplicate timestamp") && issue.Contains("[2]"))
                && catalog.Issues.Any(issue => issue.Contains("[3]")) && catalog.Issues.Any(issue => issue.Contains("unknown series")),
                "Catalog diagnostics identify failing objects and links");
            JsonFiles.Write(input, "[{}, false]", true);
            Require(!store.Import(input, issues, partial => true) && Directory.GetFiles(imported, "*.json").Length == 1,
                "Do not import a file with no valid objects");
            JsonFiles.Write(input, @"[false,{""universeId"":""w"",""language"":""EN-US"",""timestamp"":""2026-07-04T00:00:00Z"",
                 ""name"":""Third"", ""backgroundColor"":""#65379C""}]", true);
            Require(!store.Import(input, issues, partial => false), "Declined partial import");
            Require(store.Import(input, issues, partial => true) && File.Exists(Path.Combine(imported, "update-2.json")),
                "Accept partial import without overwriting the old file");
            Console.WriteLine("PASS: catalog patches, timestamp conflicts, partial import and fallback.");
        }

        private static void CheckSettingsAndRules(string root)
        {
            Directory.CreateDirectory(root);
            string portable = Path.Combine(root, "portable.json");
            JsonFiles.Write(portable, @"{""notifications"":{""channels"":{""windows"":[],""android"":[""systemNotification""]}}}", false);
            var paths = new AppPaths(root, Path.Combine(root, "roaming"), Path.Combine(root, "device"));
            Require(paths.SettingsFile == portable && paths.DeviceStateFile != portable, "Separate portable settings and device state");
            var settings = new AppSettings(portable);
            Require(!settings.CompactCard && settings.ReminderTime == TimeSpan.FromHours(9), "Manual mode and default time");
            Require(settings.IsUniverseEnabled("temporarily-missing"), "Profiles without a universe setting keep universes enabled");
            settings.SetSeries("temporarily-missing", "s", true);
            settings.SetUniverseEnabled("temporarily-missing", false);
            settings.CompactCard = true;
            settings.ReminderTime = TimeSpan.FromHours(10.5);
            settings.Save();
            var reloaded = new AppSettings(portable);
            var saved = (Dictionary<string, object>)JsonFiles.Parse(JsonFiles.ReadText(portable));
            var channels = JsonFiles.Object(JsonFiles.Object(saved, "notifications"), "channels");
            Require(JsonFiles.Array(channels, "android").SequenceEqual(new[] { "systemNotification" }), "Keep other platform settings");
            Require(reloaded.CompactCard && reloaded.EnabledSeries("temporarily-missing").Single() == "s"
                && reloaded.ReminderTime == TimeSpan.FromHours(10.5), "Persist settings and unknown series IDs");
            Require(!reloaded.IsUniverseEnabled("temporarily-missing") && reloaded.IsUniverseEnabled("another"),
                "Portable profiles retain per-universe switches");

            var february29 = new Birthday { Month = 2, Day = 29 };
            Require(ReminderRules.BirthdayInYear(february29, 2025, "feb28") == new DateTime(2025, 2, 28), "Leap day to February 28");
            Require(ReminderRules.BirthdayInYear(february29, 2025, "mar1") == new DateTime(2025, 3, 1), "Leap day to March 1");
            Require(ReminderRules.BirthdayInYear(february29, 2025, "skip") == null
                && ReminderRules.BirthdayInYear(february29, 2024, "skip") == new DateTime(2024, 2, 29), "Leap day skip rule");
            Require(ReminderRules.BirthdayInYear(new Birthday { Month = 2, Year = 2000 }, 2026, "feb28") == null,
                "Partial date");
            DateTime day = new DateTime(2026, 7, 7);
            var state = new ReminderState(paths.DeviceStateFile);
            Require(ReminderRules.PlanDelivery(day.AddHours(10), reloaded, 2) == null, "Before schedule");
            Require(ReminderRules.PlanDelivery(day.AddHours(11), reloaded, 2).Card == Delivery.Open, "Late start");
            JsonFiles.Save(paths.DeviceStateFile, new Dictionary<string, object> { { "2026-07-07", "open" } });
            state = new ReminderState(paths.DeviceStateFile);
            Require(state.For(day).Card == Delivery.Open && state.For(day).Toast == ToastDelivery.None, "Restore legacy open summary");
            state.Save(day, new DailyDelivery(Delivery.Dismissed, ToastDelivery.Sent));
            state = new ReminderState(paths.DeviceStateFile);
            Require(state.For(day).Card == Delivery.Dismissed && state.For(day).Toast == ToastDelivery.Sent
                && !state.For(day.AddDays(1)).Started, "Persist independent card and toast outcomes by date");
            Require(ReminderRules.PlanDelivery(day.AddDays(1).AddHours(16), reloaded, 0) == null, "No past events or empty summary");
            reloaded.CompactCard = false;
            Require(ReminderRules.PlanDelivery(day.AddHours(11), reloaded, 2) == null, "Manual mode disables automatic reminder");
            Console.WriteLine("PASS: settings, portable mode, leap day and delivery state.");
        }

        private static void CheckCardPlacement()
        {
            var monitor = new Rectangle(0, 0, 1600, 900);
            var size = new Size(350, 170);
            Rectangle[] visibleTaskbars =
            {
                new Rectangle(0, 0, 48, 900),
                new Rectangle(0, 0, 1600, 48),
                new Rectangle(1552, 0, 48, 900),
                new Rectangle(0, 852, 1600, 48)
            };
            Rectangle[] hiddenTaskbars =
            {
                new Rectangle(-46, 0, 48, 900),
                new Rectangle(0, -46, 1600, 48),
                new Rectangle(1598, 0, 48, 900),
                new Rectangle(0, 898, 1600, 48)
            };
            var workAreas = new[]
            {
                Rectangle.FromLTRB(48, 0, 1600, 900),
                Rectangle.FromLTRB(0, 48, 1600, 900),
                Rectangle.FromLTRB(0, 0, 1552, 900),
                Rectangle.FromLTRB(0, 0, 1600, 852)
            };
            var positions = new[] { new Point(58, 720), new Point(1240, 58), new Point(1192, 720), new Point(1240, 672) };
            for (int index = 0; index < visibleTaskbars.Length; index++)
            {
                var expected = new Rectangle(positions[index], size);
                var visible = CardPlacement.FromTaskbarRectangle(monitor, workAreas[index], visibleTaskbars[index]);
                var hidden = CardPlacement.FromTaskbarRectangle(monitor, monitor, hiddenTaskbars[index]);
                var registered = new CardPlacement(monitor, monitor, (TaskbarEdge)index, 48);
                Require(visible.Fit(size, 10) == expected && hidden.Fit(size, 10) == expected
                    && registered.Fit(size, 10) == expected, "Card stays clear of the taskbar even when it auto-hides: " + (TaskbarEdge)index);
            }

            var smallMonitor = new Rectangle(-640, -200, 640, 240);
            var smallWork = Rectangle.FromLTRB(-640, -180, -48, 40);
            var moved = new CardPlacement(smallMonitor, smallWork, TaskbarEdge.Right, 48);
            var largeCard = new Size(875, 425);
            Require(moved.Fit(largeCard, 25) == smallWork, "High-DPI card is clamped to the new screen and the usable work area");
            var noTaskbar = CardPlacement.FromTaskbarRectangle(smallMonitor, smallWork, visibleTaskbars[3]);
            Require(noTaskbar.Fit(size, 10) == new Rectangle(-408, -140, 350, 170),
                "A different monitor's taskbar does not override this monitor's work area");
            Console.WriteLine("PASS: compact card placement for four edges, auto-hide and smaller high-DPI work areas.");
        }

        private static void CheckStartup(string root)
        {
            var paths = TestPaths(root);
            var startup = new TestStartup();
            DateTime clock = new DateTime(2026, 7, 7, 8, 0, 0);
            JsonFiles.Write(paths.SettingsFile, @"{""language"":""RU-RU""}", false);
            string initialSettings = JsonFiles.ReadText(paths.SettingsFile);
            using (var window = new MainWindow(paths, () => clock, startup: startup))
            {
                bool closed = false;
                window.FormClosed += (sender, args) => closed = true;
                window.StartInTray();
                Application.DoEvents();
                Require(!paths.IsPortable && !window.Visible, "Automatic startup leaves the window hidden");
                window.RestoreMainWindow();
                Require(window.Visible, "Window can be opened after automatic startup");
                var tabs = Descendants(window).OfType<TabControl>().Single();
                var options = tabs.TabPages.Cast<TabPage>().Single(page => page.Text == "Настройки");
                tabs.SelectedTab = options;
                var box = Descendants(options).OfType<CheckBox>().Single(item => item.Text == "Автоматический запуск");
                Require(box.Enabled && !box.Checked, "Checkbox reflects absent startup registration");
                box.Checked = true;
                Require(startup.Enabled && startup.Changes == 1, "Checkbox enables Windows startup");
                startup.Enabled = false;
                tabs.SelectedIndex = 0;
                tabs.SelectedTab = options;
                Require(!box.Checked && startup.Changes == 1, "Returning to Settings reflects changes made outside the app");
                box.Checked = true;
                box.Checked = false;
                Require(!startup.Enabled && startup.Changes == 3, "Checkbox disables Windows startup");
                Require(JsonFiles.ReadText(paths.SettingsFile) == initialSettings, "Startup changes do not write settings.json");
                window.ExitApplication();
                Require(closed, "An app started in the notification area can exit");
            }

            string portableFile = Path.Combine(root, "app", "portable.json");
            JsonFiles.Write(portableFile, initialSettings, false);
            paths = TestPaths(root);
            var portableStartup = new TestStartup { Enabled = true };
            using (var window = new MainWindow(paths, () => clock, startup: portableStartup))
            {
                window.Show();
                var tabs = Descendants(window).OfType<TabControl>().Single();
                tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().Single(page => page.Text == "Настройки");
                Require(paths.IsPortable && HasLabel(tabs.SelectedTab, "Автозапуск недоступен в портативной версии")
                    && !Descendants(tabs.SelectedTab).OfType<CheckBox>().Any(box => box.Text == "Автоматический запуск"),
                    "Portable settings show the unavailable message in place of the checkbox");
                Require(portableStartup.Reads == 0 && portableStartup.Changes == 0 && JsonFiles.ReadText(portableFile) == initialSettings,
                    "Portable launch leaves Windows startup and portable.json untouched");
                window.ExitApplication();
            }
            Console.WriteLine("PASS: automatic startup, direct state refresh, tray startup and portable mode.");
        }

        private sealed class TestStartup : IStartupRegistration
        {
            public bool Enabled;
            public int Reads, Changes;

            public bool IsEnabled()
            {
                Reads++;
                return Enabled;
            }

            public void SetEnabled(bool enabled)
            {
                Changes++;
                Enabled = enabled;
            }
        }

        private static void CheckWindow(string root, string fixtures)
        {
            var paths = TestPaths(root);
            ImportLuckyStar(paths, fixtures);
            JsonFiles.Write(Path.Combine(paths.CatalogFolder, "other.json"), @"{
                ""universeId"":""other"",""language"":""EN-US"",""timestamp"":""2026-07-01T00:00:00Z"",
                ""name"":""Other World"",""backgroundColor"":""#FFDDB5"",
                ""characters"":[{""id"":""walker"",""name"":""Walker"",""birthday"":{""month"":7,""day"":7}}]
            }", false);
            var settings = new AppSettings(paths.SettingsFile);
            settings.Language = "RU-RU";
            settings.SetSeries("lucky-star", "manga", true);
            settings.SetCharacterOverride("other", "walker", "include");
            settings.Save();
            DateTime clock = new DateTime(2026, 7, 7, 8, 59, 0);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var window = new MainWindow(paths, () => clock))
            {
                bool closed = false;
                window.FormClosed += (sender, args) => closed = true;
                window.Show();
                Application.DoEvents();
                var today = Descendants(window).OfType<ListView>().Single(view => view.AccessibleName == "Сегодня");
                Require(today.Items.Count == 3 && !Application.OpenForms.OfType<ReminderCard>().Any(), "Today view before reminder time");
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                window.Close();
                Require(!window.Visible && !closed && !window.IsDisposed, "Closing the main window hides it without exiting");
                clock = clock.AddMinutes(1);
                Stopwatch wait = Stopwatch.StartNew();
                while (!Application.OpenForms.OfType<ReminderCard>().Any() && wait.Elapsed < TimeSpan.FromSeconds(5))
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(25);
                }
                Require(!window.Visible && Application.OpenForms.OfType<ReminderCard>().Any(),
                    "The scheduler displays the reminder while the main window is hidden");
                var card = Application.OpenForms.OfType<ReminderCard>().Single();
                Require(card.Visible && work.Contains(card.Bounds) && Screen.PrimaryScreen.WorkingArea == work,
                    "Card appears inside unchanged work area");
                window.RestoreMainWindow();
                Require(window.Visible && !closed, "The tray open action restores the same window");
                var names = Descendants(card).OfType<Label>().Where(label => label.BackColor.ToArgb() == Color.FromArgb(101, 55, 156).ToArgb())
                    .Select(label => label.Text).OrderBy(name => name).ToArray();
                Require(names.SequenceEqual(new[] { "Кагами Хиираги", "Цукаса Хиираги" }), "Correct names and universe color");
                var tabs = Descendants(window).OfType<TabControl>().Single();
                tabs.SelectedIndex = 1;
                Application.DoEvents();
                var tree = Descendants(window).OfType<CatalogTree>().Single();
                var lucky = tree.Nodes.Cast<CatalogTreeNode>().Single(node => node.Universe.Id == "lucky-star");
                var other = tree.Nodes.Cast<CatalogTreeNode>().Single(node => node.Universe.Id == "other");
                ClickTreeLane(tree, lucky, 1);
                Require(today.Items.Count == 1 && today.Items[0].Text == "Walker" && card.Visible
                    && Descendants(card).OfType<Label>().Any(label => label.Text == "Walker")
                    && !Descendants(card).OfType<Label>().Any(label => names.Contains(label.Text)),
                    "Disabling a universe removes its characters from Today and the visible card");
                ClickTreeLane(tree, other, 1);
                Require(today.Items.Count == 0 && !Application.OpenForms.OfType<ReminderCard>().Any()
                    && Descendants(window).OfType<Label>().Any(label => label.Text == "Все вселенные выключены.")
                    && new ReminderState(paths.DeviceStateFile).For(clock).Card == Delivery.Open,
                    "Disabling the final universe hides the card without dismissing the daily summary");
                ClickTreeLane(tree, lucky, 1);
                Require(today.Items.Count == 2 && Application.OpenForms.OfType<ReminderCard>().Single().Visible,
                    "Re-enabling restores the existing eligible summary");
                window.ExitApplication();
                Require(closed && window.IsDisposed && !Application.OpenForms.OfType<ReminderCard>().Any(),
                    "The tray exit action closes the window and cleans up the reminder");
            }

            using (var restarted = new MainWindow(paths, () => clock))
            {
                restarted.Show();
                Application.DoEvents();
                Require(Application.OpenForms.OfType<ReminderCard>().Single().Visible, "Open card restored on restart");
                var dismiss = Descendants(restarted).OfType<Button>().Single(button => button.Text == "Закрыть карточку");
                dismiss.PerformClick();
                Require(!Application.OpenForms.OfType<ReminderCard>().Any(), "Dismissed via the main window");
                restarted.ExitApplication();
            }

            using (var restarted = new MainWindow(paths, () => clock.AddHours(1)))
            {
                restarted.Show();
                Application.DoEvents();
                var today = Descendants(restarted).OfType<ListView>().Single(view => view.AccessibleName == "Сегодня");
                Require(today.Items.Count == 2 && !Application.OpenForms.OfType<ReminderCard>().Any(),
                    "Dismissed card stays closed after restart while Today retains both events");
                restarted.ExitApplication();
            }
            Console.WriteLine("PASS: close to tray, background reminders, restore, exit and restart.");
        }

        private static IEnumerable<Control> Descendants(Control control)
        {
            foreach (Control child in control.Controls)
            {
                yield return child;
                foreach (Control descendant in Descendants(child))
                    yield return descendant;
            }
        }

        private static void CheckCatalogView(string root, string fixtures)
        {
            var paths = TestPaths(root);
            ImportLuckyStar(paths, fixtures);
            JsonFiles.Write(Path.Combine(paths.CatalogFolder, "third-language.json"), @"{
                ""universeId"":""lucky-star"",""language"":""JA-JP"",""timestamp"":""2026-07-01T00:00:00Z"",
                ""characters"":[{""id"":""konata-izumi"",""name"":""泉こなた""}]
            }", false);
            JsonFiles.Write(Path.Combine(paths.CatalogFolder, "other.json"), @"{
                ""universeId"":""other"",""language"":""EN-US"",""timestamp"":""2026-07-01T00:00:00Z"",
                ""name"":""Other World"",""backgroundColor"":""#FFDDB5"",
                ""characters"":[{""id"":""walker"",""name"":""Walker""}]
            }", false);

            using (var window = new MainWindow(paths, () => new DateTime(2026, 7, 7, 8, 59, 0)))
            {
                window.Show();
                Application.DoEvents();
                var tabs = Descendants(window).OfType<TabControl>().Single();
                tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().Single(page => page.Text == "Catalog");
                Application.DoEvents();
                var controls = Descendants(tabs.SelectedTab).ToArray();
                var tree = controls.OfType<CatalogTree>().Single();
                var search = controls.OfType<TextBox>().Single();
                var mode = controls.OfType<ComboBox>().Single();
                var luckyStar = tree.Rows.Single(node => node.Key.Equals(Tuple.Create<string, string, string>("lucky-star", null, null)));
                var other = tree.Rows.Single(node => node.Key.Equals(Tuple.Create<string, string, string>("other", null, null)));
                Require(tree.Nodes.Count == 2 && !luckyStar.IsExpanded && !other.IsExpanded, "Each universe starts as a collapsed root");
                Require(other.Nodes.Count == 1 && ((CatalogTreeNode)other.Nodes[0]).Character.Id == "walker", "Unlinked characters remain accessible");
                Rectangle searchBounds = search.RectangleToScreen(search.ClientRectangle);
                var actions = controls.OfType<Button>().Where(button => button.Text == "Import JSON" || button.Text == "Reload").ToArray();
                Require(actions.Length == 2 && actions.All(button =>
                {
                    Rectangle bounds = button.RectangleToScreen(button.ClientRectangle);
                    return bounds.Left >= searchBounds.Right && bounds.Top < searchBounds.Bottom && bounds.Bottom > searchBounds.Top;
                }),
                    "Search and both catalog actions share one toolbar row");
                using (var bitmap = new Bitmap(tree.ClientSize.Width, tree.ClientSize.Height))
                {
                    tree.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    int x = bitmap.Width - 20;
                    Require(bitmap.GetPixel(x, luckyStar.Bounds.Top + luckyStar.Bounds.Height / 2).ToArgb() == UniverseColors.Background(luckyStar.Universe).ToArgb()
                        && bitmap.GetPixel(x, other.Bounds.Top + other.Bounds.Height / 2).ToArgb() == UniverseColors.Background(other.Universe).ToArgb(),
                        "Universe rows use their own full-width colors");
                }

                var manga = tree.Rows.Single(node => node.IsSeries && node.Series.Id == "manga");
                var anime = tree.Rows.Single(node => node.IsSeries && node.Series.Id == "tv-anime");
                Require(luckyStar.IsChecked && !luckyStar.IsExpanded, "The universe is enabled by default without expanding");
                ClickTreeLane(tree, luckyStar, 1);
                Require(!luckyStar.IsChecked && !luckyStar.IsExpanded && other.IsChecked, "Disabling a universe leaves other universes and expansion alone");
                ClickTreeLane(tree, luckyStar, 1);
                Require(luckyStar.IsChecked && luckyStar.IsExpanded && manga.Nodes.Count == 31 && anime.Nodes.Count == 35,
                    "Enabling a universe expands its series");
                Require(!manga.IsExpanded && !manga.IsChecked && !anime.IsChecked, "Enabling the universe does not check or expand any series");
                Require(KonataRows(tree).All(row => row.Mark == ""), "No mark without a reminder");
                ClickTreeLane(tree, manga, 1);
                Require(manga.IsChecked && !manga.IsExpanded && KonataRows(tree).All(row => row.Mark == "✓"),
                    "Checking a series leaves it collapsed and updates duplicate reminders");
                ClickTreeLane(tree, manga, 0);
                anime.Expand();
                Require(manga.IsExpanded && anime.IsExpanded && !anime.IsChecked, "Expand independently of the checkbox");

                CatalogTreeNode mangaKonata = KonataRows(tree).Single(row => row.Parent == manga);
                mangaKonata.EnsureVisible();
                ClickTree(tree, tree.ClientSize.Width - 25, mangaKonata.Bounds.Top + mangaKonata.Bounds.Height / 2);
                Application.DoEvents();
                var heading = controls.OfType<Label>().Single(label => label.Visible && label.Text == "Konata Izumi");
                Require(tree.SelectedNode == mangaKonata && heading.PointToScreen(Point.Empty).X > tree.PointToScreen(Point.Empty).X
                    && mode.PointToScreen(Point.Empty).X > heading.PointToScreen(Point.Empty).X, "Click opens the card with mode on the right");
                var cardPanel = mode.Parent.Parent.Parent;
                Require(tree.Parent.Top == cardPanel.Top && tree.Parent.Height == cardPanel.Height,
                    "Tree and character card have aligned top and bottom edges");
                Require(controls.OfType<LinkLabel>().Single().Visible
                    && controls.OfType<Label>().Any(label => label.Visible && label.Text == "28 May")
                    && controls.OfType<Label>().Any(label => label.Visible && label.Text.Contains("Original manga") && label.Text.Contains("TV anime")),
                    "Card displays birthday, both series and source");
                Require(!controls.OfType<Label>().Any(label => label.Visible && (label.Text == "Reminders" || label.Text == "Character ID"
                    || label.Text == "konata-izumi")), "Card omits the redundant reminder field and internal ID");

                mode.SelectedIndex = 2;
                Require(KonataRows(tree).All(row => row.Mark == "×"), "Manual exclusion affects both occurrences");
                mode.SelectedIndex = 1;
                Require(KonataRows(tree).All(row => row.Mark == "✓✓"), "Manual inclusion affects both occurrences");
                luckyStar.EnsureVisible();
                ClickTreeLane(tree, luckyStar, 1);
                Require(!luckyStar.IsChecked && manga.IsChecked && mode.SelectedIndex == 1 && KonataRows(tree).All(row => row.Mark == ""),
                    "Disabling the universe clears effective marks while preserving the series check and the override");
                ClickTreeLane(tree, luckyStar, 1);
                Require(luckyStar.IsChecked && manga.IsChecked && mode.SelectedIndex == 1 && KonataRows(tree).All(row => row.Mark == "✓✓"),
                    "Re-enabling restores the saved character marks");
                mode.SelectedIndex = 0;
                Require(KonataRows(tree).All(row => row.Mark == "✓"), "Return to series selection");

                foreach (string query in new[] { "кОНАТА", "泉こなた", "Konata Идзуми" })
                {
                    search.Text = query;
                    Require(tree.Nodes.Count == 1 && tree.Rows.Where(row => row.Character != null).SequenceEqual(KonataRows(tree))
                        && KonataRows(tree).Count() == 2 && KonataRows(tree).All(row => row.Text == "Konata Izumi" && row.Parent.IsExpanded),
                        "Search all loaded languages and preserve both localized-display appearances: " + query);
                }
                search.Text = "zz-no-characters";
                Require(tree.Nodes.Count == 0 && controls.OfType<Label>().Any(label => label.Visible && label.Text == "No matching characters."),
                    "Empty search result is clear");
                search.Clear();
                Require(tree.Nodes.Count == 2 && tree.Rows.Where(row => row.IsSeries).All(row => row.IsExpanded)
                    && ((CatalogTreeNode)tree.SelectedNode).Character.Id == "konata-izumi", "Clear search restores expanded branches and selection");
                window.ExitApplication();
            }
            Console.WriteLine("PASS: catalog tree, independent controls, character card and multilingual search.");
        }

        private static IEnumerable<CatalogTreeNode> KonataRows(CatalogTree tree)
        {
            return tree.Rows.Where(row => row.Character != null && row.Character.Id == "konata-izumi");
        }

        private static void CheckWindowsNotifications(string root, string fixtures)
        {
            var paths = TestPaths(root);
            ImportLuckyStar(paths, fixtures);
            var settings = new AppSettings(paths.SettingsFile);
            settings.SetSeries("lucky-star", "manga", true);
            settings.Save();

            DateTime clock = new DateTime(2026, 7, 7, 8, 59, 0);
            var sent = new List<WindowsToast>();
            using (var window = new MainWindow(paths, () => clock, sent.Add))
            {
                window.Show();
                Application.DoEvents();
                var tabs = Descendants(window).OfType<TabControl>().Single();
                tabs.SelectedIndex = 2;
                var checks = Descendants(tabs.SelectedTab).OfType<CheckBox>().ToDictionary(box => box.Text);
                CheckBox compact = checks["Compact card near the taskbar"];
                CheckBox banner = checks["Windows notification banner"];
                CheckBox center = checks["Windows notification center"];
                Require(compact.Checked && !banner.Checked && !center.Checked, "Only the card is selected by default");
                var preview = Descendants(tabs.SelectedTab).OfType<Button>().Single(button => button.Text == "Send a test notification");
                preview.PerformClick();
                var compactPreview = Application.OpenForms.OfType<ReminderCard>().Single();
                Require(sent.Count == 0 && compactPreview.Visible && !new ReminderState(paths.DeviceStateFile).For(clock).Started,
                    "The default card can be tested on its own without touching daily delivery");
                compactPreview.Close();

                center.Checked = true;
                Require(compact.Checked && center.Checked && !banner.Checked, "The card and center can be combined");
                preview.PerformClick();
                Require(sent.Count == 1 && sent[0].Preview && sent[0].Silent && Application.OpenForms.OfType<ReminderCard>().Single().Visible
                    && sent[0].Body.Contains("Тестовна") && sent[0].Body.Contains("Kagami Hiiragi")
                    && !new ReminderState(paths.DeviceStateFile).For(clock).Started,
                    "The test shows both the card and silent toast without using daily delivery");
                Application.OpenForms.OfType<ReminderCard>().Single().Close();

                clock = clock.AddMinutes(1);
                window.RefreshSchedule();
                Require(sent.Count == 2 && !sent[1].Preview && sent[1].Silent && sent[1].Body.Contains("Kagami Hiiragi")
                    && sent[1].Body.Contains("Tsukasa Hiiragi") && !sent[1].Body.Contains("Тестовна")
                    && Application.OpenForms.OfType<ReminderCard>().Single().Visible,
                    "Card and center receive the same daily birthday summary");
                banner.Checked = true;
                Require(!compact.Checked && banner.Checked && center.Checked && sent.Count == 2
                    && !Application.OpenForms.OfType<ReminderCard>().Any(),
                    "Enabling the banner turns off the card and preserves the center without resending");

                clock = clock.AddYears(1);
                window.RefreshSchedule();
                Require(sent.Count == 3 && !sent[2].Silent, "Banner plus center produces a single Windows toast");
                center.Checked = false;
                Require(sent.Count == 3 && banner.Checked, "Changing channels after delivery does not resend");
                compact.Checked = true;
                Require(compact.Checked && !banner.Checked && !Application.OpenForms.OfType<ReminderCard>().Any(),
                    "Enabling the card turns off the banner without reopening a notified date");
                banner.Checked = true;
                window.OpenNotification(clock);
                Require(tabs.SelectedIndex == 0 && window.Visible, "Activation opens Today for a notification on the current date");
                window.ExitApplication();
            }
            using (var restarted = new MainWindow(paths, () => clock, sent.Add))
            {
                restarted.Show();
                Application.DoEvents();
                Require(sent.Count == 3 && new AppSettings(paths.SettingsFile).ToastBanner, "Restart keeps the preference and does not send again");
                var tabs = Descendants(restarted).OfType<TabControl>().Single();
                tabs.SelectedIndex = 2;
                var checks = Descendants(tabs.SelectedTab).OfType<CheckBox>().ToDictionary(box => box.Text);
                checks["Windows notification banner"].Checked = false;
                checks["Windows notification center"].Checked = true;
                clock = clock.AddYears(1);
                restarted.RefreshSchedule();
                Require(sent.Count == 4 && sent[3].Silent && !Application.OpenForms.OfType<ReminderCard>().Any(),
                    "Center-only mode sends one silent toast without opening a card");
                restarted.ExitApplication();
            }

            var silent = new WindowsToast(clock, "<Name & name>", "Universe", true).CreateNotification();
            var shown = new WindowsToast(clock, "Name", "Universe", false).CreateNotification();
            Require(silent.SuppressPopup && silent.Content.GetXml().Contains("silent=\"true\"")
                && silent.Content.GetXml().Contains("&lt;Name &amp; name&gt;")
                && !shown.SuppressPopup && shown.Tag == silent.Tag && shown.Group == silent.Group,
                "Native toast flags and stable daily identity");
            string shortcut = Path.Combine(root, "notification-check.lnk");
            ToastShortcut.Save(shortcut, Application.ExecutablePath, WindowsNotifications.AppId, Guid.NewGuid());
            Require(File.Exists(shortcut) && new FileInfo(shortcut).Length > 76, "The shell can serialize a Start menu shortcut with app and activator IDs");
            Console.WriteLine("PASS: system notification options, scheduling, deduplication, activation and native payload.");
        }

        private static void CheckTaskbarOptions(string root, string fixtures)
        {
            Require(TaskbarReminder.SupportsVersion(10, 19045, 1) && !TaskbarReminder.SupportsVersion(10, 22000, 1)
                && !TaskbarReminder.SupportsVersion(10, 26200, 1) && !TaskbarReminder.SupportsVersion(10, 20348, 3),
                "DeskBand is limited to Windows 10 client builds");
            using (var native = new TaskbarReminder(root))
            using (var os = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int build = int.Parse((string)os.GetValue("CurrentBuildNumber"), System.Globalization.CultureInfo.InvariantCulture);
                byte productType = (string)os.GetValue("InstallationType") == "Client" ? (byte)1 : (byte)0;
                Require(native.Supported == TaskbarReminder.SupportsVersion(10, build, productType), "Native OS detection sees past WinForms version virtualization");
            }

            string appDirectory = Path.Combine(root, "app");
            Directory.CreateDirectory(appDirectory);
            JsonFiles.Write(Path.Combine(appDirectory, "portable.json"), "{}", false);
            var paths = TestPaths(root);
            ImportLuckyStar(paths, fixtures);
            var settings = new AppSettings(paths.SettingsFile);
            settings.SetSeries("lucky-star", "manga", true);
            settings.CompactCard = false;
            settings.TaskbarBand = true;
            settings.Save();

            DateTime clock = new DateTime(2026, 7, 6, 23, 59, 0);
            var sent = new List<WindowsToast>();
            var windows10 = new RecordedTaskbar(true);
            using (var window = new MainWindow(paths, () => clock, sent.Add, windows10))
            {
                window.Show();
                Application.DoEvents();
                var tabs = Descendants(window).OfType<TabControl>().Single();
                tabs.SelectedIndex = 2;
                var checks = Descendants(tabs.SelectedTab).OfType<CheckBox>().ToDictionary(box => box.Text);
                Require(checks["Reminder inside the Windows 10 taskbar"].Checked, "Windows 10 shows and reads the taskbar option");
                clock = clock.AddMinutes(1);
                window.RefreshSchedule();
                Require(windows10.Date == clock.Date && windows10.Text == "Kagami Hiiragi +1" && windows10.Background == 0x65379c
                    && !new ReminderState(paths.DeviceStateFile).For(clock).Started && sent.Count == 0,
                    "The taskbar updates at midnight without consuming the scheduled reminder");
                window.Close();
                windows10.OpenRequested = true;
                window.RefreshSchedule();
                Require(window.Visible && tabs.SelectedIndex == 0, "Taskbar activation restores the window on Today");
                tabs.SelectedIndex = 2;
                var preview = Descendants(tabs.SelectedTab).OfType<Button>().Single(button => button.Text == "Send a test notification");
                preview.PerformClick();
                Require(windows10.Text == "Тестовна +2" && sent.Count == 0 && !Application.OpenForms.OfType<ReminderCard>().Any(),
                    "The taskbar can be tested on its own");
                checks["Windows notification center"].Checked = true;
                checks["Compact card near the taskbar"].Checked = true;
                preview.PerformClick();
                Require(sent.Count == 1 && sent[0].Preview && sent[0].Silent && windows10.Text == "Тестовна +2"
                    && Application.OpenForms.OfType<ReminderCard>().Single().Visible
                    && !new ReminderState(paths.DeviceStateFile).For(clock).Started, "All three compatible methods receive one preview");
                checks["Windows notification center"].Checked = false;
                checks["Compact card near the taskbar"].Checked = false;
                window.ExitApplication();
            }

            // The same portable file is then opened on Windows 11 and taken back to Windows 10.
            var windows11 = new RecordedTaskbar(false);
            using (var native = new TaskbarReminder(appDirectory))
            using (var window = new MainWindow(paths, () => clock.AddHours(10), sent.Add, native.Supported ? (ITaskbarReminder)windows11 : native))
            {
                window.Show();
                Application.DoEvents();
                var tabs = Descendants(window).OfType<TabControl>().Single();
                tabs.SelectedIndex = 2;
                Require(!Descendants(tabs.SelectedTab).OfType<CheckBox>().Any(box => box.Text.Contains("inside the Windows 10 taskbar"))
                    && !Descendants(tabs.SelectedTab).OfType<Button>().Single(button => button.Text == "Send a test notification").Enabled
                    && windows11.Published == 0 && sent.Count == 1 && !Application.OpenForms.OfType<ReminderCard>().Any(),
                    "A taskbar-only Windows 10 profile falls back to manual mode on Windows 11");
                var banner = Descendants(tabs.SelectedTab).OfType<CheckBox>().Single(box => box.Text == "Windows notification banner");
                banner.Checked = true;
                banner.Checked = false;
                window.ExitApplication();
            }
            Require(new AppSettings(paths.SettingsFile).TaskbarBand, "Saving another Windows option preserves the unavailable taskbar setting");
            using (var window = new MainWindow(paths, () => clock, sent.Add, windows10))
            {
                window.Show();
                Application.DoEvents();
                Require(windows10.Text == "Kagami Hiiragi +1", "Returning the portable profile to Windows 10 restores the taskbar option");
                window.ExitApplication();
            }
            Console.WriteLine("PASS: preview for every enabled channel, Windows 10 taskbar scheduling and Windows 11 portable settings.");
        }

        private static void CheckHiddenTestBirthday(string root, string fixtures)
        {
            var paths = TestPaths(root);
            ImportLuckyStar(paths, fixtures);
            var settings = new AppSettings(paths.SettingsFile);
            settings.SetSeries("lucky-star", "manga", true);
            settings.NotificationCenter = true;
            settings.TaskbarBand = true;
            settings.Save();
            DateTime clock = new DateTime(2026, 7, 7, 8, 0, 0);
            long testTimestamp = 0;
            var sent = new List<WindowsToast>();
            var taskbar = new RecordedTaskbar(true);
            NotificationTarget single;
            using (var window = new MainWindow(paths, () => clock, sent.Add, taskbar, () => testTimestamp))
            {
                window.Show();
                Application.DoEvents();
                var tabs = Descendants(window).OfType<TabControl>().Single();
                var today = Descendants(tabs.TabPages[0]).OfType<ListView>().Single(list => list.AccessibleName == "Today");
                tabs.SelectedIndex = 2;
                var button = Descendants(tabs.SelectedTab).OfType<Button>().Single(item => item.Text == "Send a test notification");
                Require(today.Items.Count == 2 && taskbar.Text == "Kagami Hiiragi +1", "No built-in birthday before pressing Preview");
                button.PerformClick();
                ReminderCard card = Application.OpenForms.OfType<ReminderCard>().Single();
                Require(today.Items.Cast<ListViewItem>().Select(item => item.Text).SequenceEqual(new[] { "Тестовна", "Kagami Hiiragi", "Tsukasa Hiiragi" })
                    && sent.Count == 1 && sent[0].Target.Destination == NotificationDestination.Summary && sent[0].Body.StartsWith("Тестовна,")
                    && taskbar.Text == "Тестовна +2", "A single test event joins the normal summary on every enabled channel");
                Require(Descendants(card).OfType<Label>().Any(label => label.Text == "Тестовна")
                    && Descendants(card).OfType<Label>().Any(label => label.Text == "Tsukasa Hiiragi"), "Compact card shows the test and real names");
                Require(!new ReminderState(paths.DeviceStateFile).For(clock).Started, "Test delivery stays separate from the scheduled delivery");

                tabs.SelectedIndex = 1;
                var tree = Descendants(tabs.SelectedTab).OfType<CatalogTree>().Single();
                var search = Descendants(tabs.SelectedTab).OfType<TextBox>().Single();
                Require(tree.Nodes.Count == 1 && tree.Rows.All(row => row.Universe.Name != "Тест"), "Test universe is absent from the catalog");
                search.Text = "Тестовна";
                Require(tree.Nodes.Count == 0, "Catalog search cannot see the built-in character");
                search.Clear();

                window.OpenNotification(NotificationTarget.Parse(sent[0].Target.Encode()));
                Require(tabs.SelectedIndex == 0 && today.Items.Count == 3, "Clicking a grouped toast opens the birthday list");
                ActivateBirthdayRow(today, 0);
                Require(tabs.SelectedTab.Text == "Character"
                    && HasLabel(tabs.SelectedTab, "Тестовна") && HasLabel(tabs.SelectedTab, "День рождения сегодня. Любого дня.")
                    && HasLabel(tabs.SelectedTab, "Тест") && HasLabel(tabs.SelectedTab, "Тестовая")
                    && HasLabel(tabs.SelectedTab, "7 July"), "The birthday list opens the built-in card with its real details");

                testTimestamp = 59 * Stopwatch.Frequency;
                window.RefreshSchedule();
                Require(today.Items.Count == 3 && taskbar.Text == "Тестовна +2", "The test stays active for the whole minute");
                testTimestamp = 60 * Stopwatch.Frequency;
                window.RefreshSchedule();
                Require(today.Items.Count == 2 && taskbar.Text == "Kagami Hiiragi +1" && sent.Count == 1
                    && card.Visible && HasLabel(card, "Тестовна") && HasLabel(tabs.SelectedTab, "Birthday unknown"),
                    "Expiry clears the live birthday and taskbar without closing the card or touching the sent toast");
                window.OpenNotification(sent[0].Target);
                Require(tabs.SelectedIndex == 0 && today.Items.Count == 2, "The old grouped toast still opens the live list without expired records");
                ActivateBirthdayRow(today, 0);
                Require(HasLabel(tabs.SelectedTab, "Kagami Hiiragi") && Descendants(tabs.SelectedTab).OfType<ComboBox>().Single().Enabled,
                    "Regular birthdays open the same character card with editable reminder options");

                clock = clock.AddDays(-1);
                window.RefreshSchedule();
                tabs.SelectedIndex = 2;
                button.PerformClick();
                single = NotificationTarget.Parse(sent[1].Target.Encode());
                Require(sent.Count == 2 && sent[1].Title == "Тестовна" && single.Destination == NotificationDestination.TestCharacter
                    && today.Items.Count == 1 && taskbar.Text == "Тестовна", "The normal single-birthday payload links directly to the test character");
                taskbar.OpenRequested = true;
                window.RefreshSchedule();
                Require(tabs.SelectedIndex == 0 && today.Items.Count == 1, "The taskbar opens the list even for a single birthday");
                window.OpenNotification(single);
                Require(HasLabel(tabs.SelectedTab, "Тестовна") && HasLabel(tabs.SelectedTab, "6 July"), "Single toast opens the active test card");
                testTimestamp += 60 * Stopwatch.Frequency;
                window.RefreshSchedule();
                Require(today.Items.Count == 0 && taskbar.Text == "" && sent.Count == 2, "A test-only day clears completely after expiry");
                window.ExitApplication();
            }
            using (var restarted = new MainWindow(paths, () => clock, sent.Add))
            {
                restarted.Show();
                Application.DoEvents();
                restarted.OpenNotification(single);
                var tabs = Descendants(restarted).OfType<TabControl>().Single();
                Require(HasLabel(tabs.SelectedTab, "Тестовна") && HasLabel(tabs.SelectedTab, "Birthday unknown")
                    && sent.Count == 2, "The previously sent toast still opens the hidden character after a restart");
                restarted.ExitApplication();
            }
            Console.WriteLine("PASS: hidden test birthday, shared summary, click targets and one-minute expiry.");
        }

        private static bool HasLabel(Control parent, string text)
        {
            return Descendants(parent).OfType<Label>().Any(label => label.Text == text);
        }

        private static void ActivateBirthdayRow(ListView list, int index)
        {
            list.Items[index].Selected = true;
            typeof(ListView).GetMethod("OnItemActivate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(list, new object[] { EventArgs.Empty });
        }

        private sealed class RecordedTaskbar : ITaskbarReminder
        {
            public bool Supported { get; private set; }
            public int Published;
            public DateTime Date;
            public string Text;
            public int Background;
            public bool OpenRequested;

            public RecordedTaskbar(bool supported) { Supported = supported; }

            public void Publish(DateTime date, string text, int background, int foreground)
            {
                Published++;
                Date = date;
                Text = text;
                Background = background;
            }

            public bool TakeOpenRequest()
            {
                bool requested = OpenRequested;
                OpenRequested = false;
                return requested;
            }
            public void Clear() { Text = null; }
        }

        private static void ClickTreeLane(CatalogTree tree, CatalogTreeNode row, int lane)
        {
            int width = Math.Max(19, tree.ItemHeight - 4);
            ClickTree(tree, 9 + row.Level * tree.Indent + lane * width + width / 2, row.Bounds.Top + row.Bounds.Height / 2);
        }

        private static void ClickTree(CatalogTree tree, int x, int y)
        {
            SendMessage(tree.Handle, 0x0201, new IntPtr(1), new IntPtr((y << 16) | x));
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        private static List<BirthdayEvent> On(Catalog catalog, AppSettings settings, DateTime day)
        {
            return ReminderRules.Between(catalog, settings, day, day);
        }

        private static AppPaths TestPaths(string root)
        {
            return new AppPaths(Path.Combine(root, "app"), Path.Combine(root, "roaming"), Path.Combine(root, "device"));
        }

        private static void ImportLuckyStar(AppPaths paths, string fixtures)
        {
            var diagnostics = new List<string>();
            foreach (string language in new[] { "EN-US", "RU-RU" })
            {
                Require(paths.Catalogs.Import(Path.Combine(fixtures, language + "-Lucky-Star.json"), diagnostics, partial => false),
                    "Import " + language + " fixture");
            }
            Require(diagnostics.Count == 0, "Lucky Star fixture diagnostics");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}
