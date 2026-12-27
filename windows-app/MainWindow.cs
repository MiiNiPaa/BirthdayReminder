using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow : Form
    {
        private readonly AppPaths paths;
        private readonly Func<DateTime> now;
        private readonly AppSettings settings;
        private readonly ReminderState reminderState;
        private readonly Action<WindowsToast> sendToast;
        private readonly ITaskbarReminder taskbar;
        private readonly List<string> errors = new List<string>();
        private readonly IContainer components = new Container();
        private readonly Timer timer;
        private readonly Icon windowIcon;
        private readonly Icon trayImage;
        private readonly NotifyIcon trayIcon;
        private readonly ToolStripMenuItem trayOpen;
        private readonly ToolStripMenuItem trayExit;
        private Catalog catalog;
        private CultureInfo culture;
        private DateTime renderedDate;
        private List<BirthdayEvent> today = new List<BirthdayEvent>();
        private DateTime cardDate;
        private List<BirthdayEvent> cardEvents;
        private ReminderCard card;
        private ReminderCard previewCard;
        private bool refreshing;
        private bool reminderStateUnavailable;
        private bool exiting;
        private string toastIssue;
        private DateTime toastAttemptDay;
        private DateTime nextToastAttemptUtc;

        public MainWindow(AppPaths paths, Func<DateTime> now, Action<WindowsToast> sendToast = null, ITaskbarReminder taskbar = null)
        {
            this.paths = paths;
            this.now = now;
            this.sendToast = sendToast;
            this.taskbar = taskbar;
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
            using (Stream artwork = typeof(MainWindow).Assembly.GetManifestResourceStream("BirthdayReminder.AppIcon.ico"))
            {
                windowIcon = new Icon(artwork, SystemInformation.IconSize);
                artwork.Position = 0;
                trayImage = new Icon(artwork, SystemInformation.SmallIconSize);
            }
            Icon = windowIcon;
            trayOpen = new ToolStripMenuItem();
            trayOpen.Click += (sender, args) => RestoreMainWindow();
            trayExit = new ToolStripMenuItem();
            trayExit.Click += (sender, args) => ExitApplication();
            var trayMenu = new ContextMenuStrip(components);
            trayMenu.Items.AddRange(new ToolStripItem[] { trayOpen, new ToolStripSeparator(), trayExit });
            trayIcon = new NotifyIcon(components) { Icon = trayImage, Text = Text, ContextMenuStrip = trayMenu };
            trayIcon.MouseClick += (sender, args) =>
            {
                if (args.Button == MouseButtons.Left)
                    RestoreMainWindow();
            };
            timer = new Timer(components) { Interval = 2000 };
            timer.Tick += (sender, args) => RefreshSchedule();
            Shown += (sender, args) =>
            {
                trayIcon.Visible = true;
                RefreshSchedule();
                timer.Start();
            };
            ReloadCatalog();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!e.Cancel && !exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                trayIcon.Visible = true;
                Hide();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop();
            trayIcon.Visible = false;
            HideCard();
            ClosePreviewCard();
            if (taskbar != null)
                taskbar.Clear();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                components.Dispose();
                if (card != null)
                    card.Dispose();
                ClosePreviewCard();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                if (trayImage != null)
                    trayImage.Dispose();
                if (windowIcon != null)
                    windowIcon.Dispose();
            }
        }

        internal void RestoreMainWindow()
        {
            if (!Visible)
                Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
        }

        internal void ExitApplication()
        {
            exiting = true;
            Close();
        }

        private void ReloadCatalog()
        {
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
            trayOpen.Text = Local("Open", "Открыть");
            trayExit.Text = Local("Exit", "Выход");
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
            RefreshNotificationOptions();

            RebuildCatalogTree();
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

        private void RefreshToday(DateTime? date = null)
        {
            renderedDate = (date ?? now()).Date;
            List<BirthdayEvent> events = Sorted(ReminderRules.Between(catalog, settings, renderedDate, renderedDate.AddDays(30))).ToList();
            today = events.Where(item => item.Date == renderedDate).ToList();
            todayDate.Text = renderedDate.ToString("D", culture);
            FillEvents(todayList, today);
            FillEvents(upcomingList, events.Where(item => item.Date > renderedDate));

            List<Universe> enabledUniverses = catalog.Universes.Where(item => settings.IsUniverseEnabled(item.Id)).ToList();
            bool hasSelection = enabledUniverses.Any(item =>
                item.Series.Any(series => settings.EnabledSeries(item.Id).Contains(series.Id))
                || item.Characters.Any(character => settings.CharacterOverride(item.Id, character.Id) == "include"));
            if (catalog.Universes.Count == 0)
                todaySummary.Text = Local("Import a catalog to choose characters.", "Импортируйте каталог, чтобы выбрать персонажей.");
            else if (enabledUniverses.Count == 0)
                todaySummary.Text = Local("All universes are disabled.", "Все вселенные выключены.");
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
            RefreshTaskbar(current);

            if (!settings.CompactCard && card != null)
                HideCard();
            if (reminderStateUnavailable || today.Count == 0)
                return;

            DailyDelivery delivery = reminderState.For(current.Date);
            if (!delivery.Started || (delivery.Card == Delivery.Pending && delivery.ToastPending))
            {
                DailyDelivery planned = ReminderRules.PlanDelivery(current, settings, today.Count);
                if (planned == null)
                    return;
                if ((planned.Card != delivery.Card || planned.Toast != delivery.Toast) && !SaveDelivery(current.Date, planned))
                    return;
                delivery = planned;
            }

            if (settings.CompactCard && delivery.Card == Delivery.Open && (card == null || cardDate != current.Date))
                ShowCard(current.Date);
            if (delivery.ToastPending && (settings.ToastBanner || settings.NotificationCenter))
                SendScheduledToast(current.Date, delivery);
        }

        private void ShowCard(DateTime date)
        {
            cardDate = date;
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
            if (card != null && SaveDelivery(cardDate, new DailyDelivery(Delivery.Dismissed, reminderState.For(cardDate).Toast)))
                HideCard();
        }

        private void RefreshVisibleCard()
        {
            if (card == null)
                return;

            List<BirthdayEvent> current = Sorted(ReminderRules.Between(catalog, settings, cardDate, cardDate)).ToList();
            if (current.Count == 0)
            {
                HideCard();
            }
            else
            {
                cardEvents = current;
                card.UpdateSummary(cardDate, cardEvents, culture, IsRussian);
            }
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
            OpenSummary(cardDate, cardEvents);
        }

        internal void OpenNotification(DateTime date)
        {
            if (date.Date != now().Date)
            {
                List<BirthdayEvent> events = Sorted(ReminderRules.Between(catalog, settings, date, date)).ToList();
                OpenSummary(date, events);
            }
            else
            {
                RefreshToday();
                OpenSummary(date, today);
            }
        }

        private void OpenSummary(DateTime date, IList<BirthdayEvent> events)
        {
            tabs.SelectedTab = todayTab;
            RestoreMainWindow();
            if (date.Date != now().Date)
            {
                string text = events.Count == 0 ? Local("No birthdays for this date.", "На эту дату нет дней рождения.")
                    : string.Join(Environment.NewLine, events.Select(item => item.Character.Name + " · " + item.Universe.Name));
                MessageBox.Show(this, text, date.ToString("D", culture));
            }
        }

        private void SendScheduledToast(DateTime date, DailyDelivery delivery)
        {
            if (toastAttemptDay == date && DateTime.UtcNow < nextToastAttemptUtc)
                return;
            toastAttemptDay = date;
            nextToastAttemptUtc = DateTime.UtcNow.AddMinutes(1);

            string title = today.Count == 1 ? today[0].Character.Name
                : Local("Birthdays today · ", "Дни рождения сегодня · ") + today.Count;
            string body = today.Count == 1 ? today[0].Universe.Name
                : string.Join(", ", today.Take(3).Select(item => item.Character.Name));
            if (today.Count > 3)
                body += Local(" and ", " и ещё ") + (today.Count - 3) + Local(" more", "");
            bool silent = delivery.Toast != ToastDelivery.Banner || !settings.ToastBanner;
            if (TrySendToast(new WindowsToast(date, title, body, silent)))
                SaveDelivery(date, new DailyDelivery(delivery.Card, ToastDelivery.Sent));
        }

        private bool TrySendToast(WindowsToast toast)
        {
            try
            {
                if (sendToast == null)
                    throw new InvalidOperationException("The Windows notification service is unavailable.");
                sendToast(toast);
                if (toastIssue != null)
                {
                    toastIssue = null;
                    RefreshDiagnostics();
                }
                return true;
            }
            catch (Exception error)
            {
                if (!(StorageError(error) || error is ExternalException || error.GetType() == typeof(Exception) || error is InvalidOperationException
                    || error is System.Security.SecurityException || error is System.Xml.XmlException))
                    throw;
                toastIssue = error.Message;
                RefreshDiagnostics();
                return false;
            }
        }

        private void ChangeNotificationOptions(Action change)
        {
            if (refreshing)
                return;
            change();
            RefreshNotificationOptions();
            SaveSettings();
            nextToastAttemptUtc = DateTime.MinValue;
            nextTaskbarAttemptUtc = DateTime.MinValue;
            if (!settings.CompactCard)
                ClosePreviewCard();
            RefreshSchedule();
        }

        private void RefreshNotificationOptions()
        {
            bool wasRefreshing = refreshing;
            refreshing = true;
            compactCardBox.Checked = settings.CompactCard;
            toastBannerBox.Checked = settings.ToastBanner;
            notificationCenterBox.Checked = settings.NotificationCenter;
            taskbarBandBox.Checked = settings.TaskbarBand;
            taskbarHint.Visible = TaskbarActive;
            bannerHint.Visible = settings.ToastBanner && !settings.NotificationCenter;
            notificationPreview.Enabled = settings.CompactCard || settings.ToastBanner || settings.NotificationCenter || TaskbarActive;
            refreshing = wasRefreshing;
        }

        private void PreviewNotification()
        {
            DateTime day = now().Date;
            string name = Local("Test birthday reminder", "Пробное напоминание");
            var sample = new BirthdayEvent
            {
                Date = day,
                Character = new Character { Name = name },
                Universe = new Universe { Name = Text, Color = 0x65379c }
            };
            var issues = new List<string>();
            if (settings.CompactCard)
            {
                ClosePreviewCard();
                var events = new List<BirthdayEvent> { sample };
                previewCard = new ReminderCard(ClosePreviewCard, () => OpenSummary(day, events));
                previewCard.UpdateSummary(day, events, culture, IsRussian);
                previewCard.Show();
            }
            if ((settings.ToastBanner || settings.NotificationCenter)
                && !TrySendToast(new WindowsToast(day, name, Text, !settings.ToastBanner, preview: true)))
                issues.Add(toastIssue);
            if (TaskbarActive && !PreviewTaskbar(sample))
                issues.Add(taskbarIssue);
            if (issues.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, issues), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ClosePreviewCard()
        {
            if (previewCard == null)
                return;
            previewCard.Dispose();
            previewCard = null;
        }

        private void OpenWindowsNotificationsSettings()
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true });
            }
            catch (Win32Exception error)
            {
                MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private bool SaveDelivery(DateTime date, DailyDelivery delivery)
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
            var issues = errors.Concat(catalog.Issues).Distinct().ToList();
            if (toastIssue != null)
                issues.Add(Local("Windows notifications — ", "Уведомления Windows — ") + toastIssue);
            if (taskbarIssue != null)
                issues.Add(Local("Windows 10 taskbar — ", "Панель задач Windows 10 — ") + taskbarIssue);
            diagnostics.Text = issues.Count == 0
                ? Local("No issues.", "Ошибок нет.")
                : string.Join(Environment.NewLine + Environment.NewLine, issues);
            diagnosticNotice.Visible = issues.Count > 0;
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
                case SelectionReason.UniverseDisabled: return Local("Universe disabled", "Вселенная выключена");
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
