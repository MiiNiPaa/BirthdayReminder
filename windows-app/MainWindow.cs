using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow : Form
    {
        private readonly AppPaths paths;
        private readonly Func<DateTime> now;
        private readonly AppSettings settings;
        private readonly ReminderState reminderState;
        private readonly List<string> errors = new List<string>();
        private readonly Timer timer;
        private Catalog catalog;
        private CultureInfo culture;
        private Universe universe;
        private DateTime renderedDate;
        private List<BirthdayEvent> today = new List<BirthdayEvent>();
        private DateTime cardDate;
        private List<BirthdayEvent> cardEvents;
        private ReminderCard card;
        private bool refreshing;
        private bool reminderStateUnavailable;

        public MainWindow(AppPaths paths, Func<DateTime> now)
        {
            this.paths = paths;
            this.now = now;
            try
            {
                settings = new AppSettings(paths.SettingsFile);
            }
            catch (Exception error)
            {
                if (!StorageError(error))
                    throw;
                errors.Add(paths.SettingsFile + " — " + error.Message);
                settings = AppSettings.SessionDefaults();
            }
            try
            {
                reminderState = new ReminderState(paths.DeviceStateFile);
            }
            catch (Exception error)
            {
                if (!StorageError(error))
                    throw;
                errors.Add(paths.DeviceStateFile + " — " + error.Message);
                reminderStateUnavailable = true;
            }

            BuildLayout();
            timer = new Timer { Interval = 2000 };
            timer.Tick += (sender, args) => RefreshSchedule();
            Shown += (sender, args) =>
            {
                RefreshSchedule();
                timer.Start();
            };
            ReloadCatalog();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Dispose();
            HideCard();
            base.OnFormClosed(e);
        }

        private void ReloadCatalog()
        {
            string universeId = universe == null ? null : universe.Id;
            try
            {
                culture = CultureInfo.GetCultureInfo(settings.Language);
            }
            catch (CultureNotFoundException)
            {
                culture = CultureInfo.GetCultureInfo("en-US");
            }
            catalog = paths.Catalogs.Load(settings.Language);

            refreshing = true;
            LocalizeControls();
            languageBox.Items.Clear();
            catalog.Languages.Add(settings.Language);
            foreach (string language in catalog.Languages)
            {
                string label = language == "EN-US" ? "English · EN-US" : language == "RU-RU" ? "Русский · RU-RU" : language;
                languageBox.Items.Add(new Choice(language, label));
            }
            languageBox.SelectedItem = languageBox.Items.Cast<Choice>().First(choice => choice.Id == settings.Language);
            timePicker.Value = DateTime.Today.Add(settings.ReminderTime);
            leapDayBox.SelectedIndex = settings.LeapDayPolicy == "mar1" ? 1 : settings.LeapDayPolicy == "skip" ? 2 : 0;
            compactCardBox.Checked = settings.CompactCard;

            universeBox.Items.Clear();
            var ordered = catalog.Universes.OrderBy(item => item.Name, NameComparer()).ToList();
            foreach (Universe item in ordered)
                universeBox.Items.Add(new Choice(item.Id, item.Name));
            universe = ordered.FirstOrDefault(item => item.Id == universeId) ?? ordered.FirstOrDefault();
            universeBox.SelectedIndex = universe == null ? -1 : ordered.IndexOf(universe);
            PopulateUniverse();
            RefreshToday();
            RefreshDiagnostics();
            refreshing = false;
            if (card != null)
            {
                List<BirthdayEvent> localized = Sorted(ReminderRules.Between(catalog, settings, cardDate, cardDate)).ToList();
                if (localized.Count > 0)
                    cardEvents = localized;
                card.UpdateSummary(cardDate, cardEvents, culture, IsRussian);
            }
            if (Visible)
                RefreshSchedule();
        }

        private void Import()
        {
            using (var dialog = new OpenFileDialog
            {
                Filter = "JSON (*.json)|*.json",
                Multiselect = true,
                Title = Local("Import catalog files", "Импорт файлов каталога")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                var issues = new List<string>();
                int imported = 0;
                foreach (string file in dialog.FileNames)
                {
                    if (paths.Catalogs.Import(file, issues, partial => MessageBox.Show(this,
                        Local("Import this file with its valid entries?", "Импортировать пригодные записи из этого файла?") +
                        Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, partial),
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes))
                        imported++;
                }
                ReloadCatalog();
                tabs.SelectedTab = catalogTab;
                if (issues.Count > 0)
                {
                    MessageBox.Show(this, Local("Files imported: ", "Файлов импортировано: ") + imported +
                        Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, issues),
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void OpenCatalogFolder()
        {
            try
            {
                Directory.CreateDirectory(paths.CatalogFolder);
                Process.Start(new ProcessStartInfo { FileName = paths.CatalogFolder, UseShellExecute = true });
            }
            catch (Exception error)
            {
                if (!(StorageError(error) || error is System.ComponentModel.Win32Exception))
                    throw;
                MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SelectUniverse()
        {
            if (refreshing)
                return;
            var choice = universeBox.SelectedItem as Choice;
            universe = choice == null ? null : catalog.Universes.First(item => item.Id == choice.Id);
            refreshing = true;
            PopulateUniverse();
            refreshing = false;
        }

        private void PopulateUniverse()
        {
            seriesBox.Items.Clear();
            characterList.Items.Clear();
            if (universe != null)
            {
                foreach (CatalogEntry series in universe.Series.OrderBy(item => item.Name, NameComparer()))
                {
                    int total = universe.Characters.Count(character => character.SeriesIds.Contains(series.Id));
                    seriesBox.Items.Add(new Choice(series.Id, series.Name + " (" + total + ")"),
                        settings.EnabledSeries(universe.Id).Contains(series.Id));
                }
                foreach (Character character in universe.Characters.OrderBy(item => item.Name, NameComparer()))
                {
                    var row = new ListViewItem(character.Name) { Tag = character };
                    row.SubItems.Add(FormatBirthday(character.Birthday));
                    row.SubItems.Add("");
                    characterList.Items.Add(row);
                }
            }
            UpdateReasons();
            SelectCharacter();
        }

        private void ToggleSeries(ItemCheckEventArgs args)
        {
            if (refreshing || universe == null)
                return;
            var series = (Choice)seriesBox.Items[args.Index];
            settings.SetSeries(universe.Id, series.Id, args.NewValue == CheckState.Checked);
            SaveSettings();
            UpdateReasons();
            RefreshToday();
            RefreshSchedule();
        }

        private void SelectCharacter()
        {
            Character selected = SelectedCharacter();
            bool wasRefreshing = refreshing;
            refreshing = true;
            overrideBox.Enabled = selected != null;
            overrideBox.SelectedIndex = -1;
            if (selected == null)
            {
                characterHeading.Text = Local("Select a character for details.", "Выберите персонажа для просмотра карточки.");
                description.Text = "";
            }
            else
            {
                characterHeading.Text = selected.Name + "  ·  " + FormatBirthday(selected.Birthday);
                string appearances = string.Join(", ", universe.Series
                    .Where(series => selected.SeriesIds.Contains(series.Id)).Select(series => series.Name));
                description.Text = string.Join(Environment.NewLine, new[]
                {
                    selected.Description,
                    appearances
                }.Where(line => !string.IsNullOrWhiteSpace(line)));
                string choice = settings.CharacterOverride(universe.Id, selected.Id);
                overrideBox.SelectedIndex = choice == "include" ? 1 : choice == "exclude" ? 2 : 0;
            }
            refreshing = wasRefreshing;
        }

        private void ChangeOverride()
        {
            Character selected = SelectedCharacter();
            if (refreshing || selected == null || overrideBox.SelectedIndex < 0)
                return;
            string mode = overrideBox.SelectedIndex == 1 ? "include" : overrideBox.SelectedIndex == 2 ? "exclude" : null;
            settings.SetCharacterOverride(universe.Id, selected.Id, mode);
            SaveSettings();
            UpdateReasons();
            RefreshToday();
            RefreshSchedule();
        }

        private Character SelectedCharacter()
        {
            return characterList.SelectedItems.Count == 1 ? (Character)characterList.SelectedItems[0].Tag : null;
        }

        private void UpdateReasons()
        {
            int selected = 0;
            foreach (ListViewItem row in characterList.Items)
            {
                Character character = (Character)row.Tag;
                SelectionReason reason = ReminderRules.Reason(universe, character, settings);
                if (ReminderRules.IsSelected(reason))
                    selected++;
                row.SubItems[2].Text = FormatReason(reason, character);
            }
            selectionCount.Text = universe == null
                ? Local("Import a catalog to see its series and characters.", "Импортируйте каталог, чтобы увидеть серии и персонажей.")
                : Local("Included in reminders: ", "В напоминаниях: ") + selected + " / " + universe.Characters.Count;
        }

        private void RefreshToday(DateTime? date = null)
        {
            renderedDate = (date ?? now()).Date;
            List<BirthdayEvent> events = Sorted(ReminderRules.Between(catalog, settings, renderedDate, renderedDate.AddDays(30))).ToList();
            today = events.Where(item => item.Date == renderedDate).ToList();
            todayDate.Text = renderedDate.ToString("D", culture);
            FillEvents(todayList, today);
            FillEvents(upcomingList, events.Where(item => item.Date > renderedDate));

            bool hasSelection = catalog.Universes.Any(item =>
                item.Series.Any(series => settings.EnabledSeries(item.Id).Contains(series.Id))
                || item.Characters.Any(character => settings.CharacterOverride(item.Id, character.Id) == "include"));
            if (catalog.Universes.Count == 0)
                todaySummary.Text = Local("Import a catalog to choose characters.", "Импортируйте каталог, чтобы выбрать персонажей.");
            else if (!hasSelection)
                todaySummary.Text = Local("Choose a series or include individual characters.", "Выберите серию или включите отдельных персонажей.");
            else if (today.Count == 0)
                todaySummary.Text = Local("No birthdays today.", "Сегодня дней рождения нет.");
            else
                todaySummary.Text = Local("Birthdays today: ", "Дни рождения сегодня: ") + today.Count;

            todayAction.Visible = !hasSelection;
            todayAction.Text = catalog.Universes.Count == 0
                ? Local("Import JSON", "Импортировать JSON") : Local("Open catalog", "Открыть каталог");
        }

        private void FillEvents(ListView list, IEnumerable<BirthdayEvent> events)
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (BirthdayEvent item in events)
            {
                string date = item.Date.ToString("d MMMM", culture);
                if (item.Character.Birthday.Month == 2 && item.Character.Birthday.Day == 29 && item.Date.Day != 29)
                    date += Local(" (from Feb 29)", " (перенос с 29 февраля)");
                list.Items.Add(new ListViewItem(new[] { item.Character.Name, item.Universe.Name, date }));
            }
            list.EndUpdate();
        }

        private IOrderedEnumerable<BirthdayEvent> Sorted(IEnumerable<BirthdayEvent> events)
        {
            return events.OrderBy(entry => entry.Date).ThenBy(entry => entry.Character.Name, NameComparer())
                .ThenBy(entry => entry.Universe.Name, NameComparer()).ThenBy(entry => entry.Character.Id, StringComparer.Ordinal);
        }

        internal void RefreshSchedule()
        {
            DateTime current = now();
            if (current.Date != renderedDate)
                RefreshToday(current.Date);

            if (!settings.CompactCard)
            {
                HideCard();
                return;
            }
            if (reminderStateUnavailable)
                return;

            Delivery delivery = reminderState.For(current.Date);
            if ((card != null && cardDate == current.Date) || !ReminderRules.ShouldShow(current, settings, delivery, today.Count))
                return;
            if (delivery == Delivery.Pending && !SaveDelivery(current.Date, Delivery.Open))
                return;

            cardDate = current.Date;
            cardEvents = today;
            if (card == null)
                card = new ReminderCard(DismissCard, ShowCardList);
            card.UpdateSummary(cardDate, cardEvents, culture, IsRussian);
            if (!card.Visible)
                card.Show();
            dismissFromMain.Visible = true;
        }

        private void DismissCard()
        {
            if (card != null && SaveDelivery(cardDate, Delivery.Dismissed))
                HideCard();
        }

        private void HideCard()
        {
            if (card != null)
            {
                card.Dispose();
                card = null;
            }
            dismissFromMain.Visible = false;
        }

        private void ShowCardList()
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            tabs.SelectedTab = todayTab;
            Activate();
            if (cardDate != now().Date)
            {
                MessageBox.Show(this, string.Join(Environment.NewLine, cardEvents.Select(item =>
                    item.Character.Name + " · " + item.Universe.Name)), cardDate.ToString("D", culture));
            }
        }

        private bool SaveDelivery(DateTime date, Delivery delivery)
        {
            try
            {
                reminderState.Save(date, delivery);
                return true;
            }
            catch (Exception error)
            {
                if (!StorageError(error))
                    throw;
                reminderStateUnavailable = true;
                errors.Add(paths.DeviceStateFile + " — " + error.Message);
                RefreshDiagnostics();
                return false;
            }
        }

        private void SaveSettings()
        {
            try
            {
                settings.Save();
            }
            catch (Exception error)
            {
                if (!StorageError(error))
                    throw;
                MessageBox.Show(this, Local("Could not save the settings.", "Не удалось сохранить настройки.") +
                    Environment.NewLine + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RefreshDiagnostics()
        {
            var issues = errors.Concat(catalog.Issues).Distinct().ToArray();
            diagnostics.Text = issues.Length == 0
                ? Local("No catalog or storage issues.", "Ошибок каталога и хранилища нет.")
                : string.Join(Environment.NewLine + Environment.NewLine, issues);
            diagnosticNotice.Visible = issues.Length > 0;
        }

        private string FormatBirthday(Birthday birthday)
        {
            var parts = new List<string>();
            if (birthday.IsAnnual)
                parts.Add(new DateTime(2000, birthday.Month.Value, birthday.Day.Value).ToString("d MMMM", culture));
            else if (birthday.Month.HasValue)
                parts.Add(culture.DateTimeFormat.GetMonthName(birthday.Month.Value));
            else if (birthday.Day.HasValue)
                parts.Add(Local("Day ", "День ") + birthday.Day.Value);
            if (birthday.Year.HasValue)
                parts.Add(birthday.Year.Value.ToString(culture));
            if (parts.Count == 0)
                return Local("Birthday unknown", "Дата рождения неизвестна");
            if (!birthday.IsAnnual)
                parts.Add(birthday.Month.HasValue ? Local("(day unknown)", "(день неизвестен)")
                    : birthday.Day.HasValue ? Local("(month unknown)", "(месяц неизвестен)")
                    : Local("(day and month unknown)", "(день и месяц неизвестны)"));
            return string.Join(" ", parts);
        }

        private string FormatReason(SelectionReason reason, Character character)
        {
            switch (reason)
            {
                case SelectionReason.Included: return Local("Included manually", "Включён вручную");
                case SelectionReason.Excluded: return Local("Excluded manually", "Исключён вручную");
                case SelectionReason.SelectedSeries: return Local("Included by series", "Включён по серии");
                case SelectionReason.NoSelectedSeries: return Local("No matching series selected", "Ни одна из его серий не выбрана");
                default:
                    return character.Birthday.Day.HasValue || character.Birthday.Month.HasValue || character.Birthday.Year.HasValue
                        ? Local("Partial birthday", "Дата рождения неполная") : Local("Birthday unknown", "Дата рождения неизвестна");
            }
        }

        private StringComparer NameComparer() { return StringComparer.Create(culture, true); }
        private bool IsRussian { get { return culture.TwoLetterISOLanguageName == "ru"; } }
        private string Local(string english, string russian) { return IsRussian ? russian : english; }

        private static bool StorageError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is FormatException
                || error is ArgumentException || error is OverflowException;
        }

        private sealed class Choice
        {
            public readonly string Id;
            private readonly string text;

            public Choice(string id, string text)
            {
                Id = id;
                this.text = text;
            }

            public override string ToString() { return text; }
        }
    }
}
