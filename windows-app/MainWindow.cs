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
        private const int BirthdayListDays = 30;
        private readonly AppPaths paths;
        private readonly Func<DateTime> now;
        private readonly AppSettings settings;
        private readonly ReminderState reminderState;
        private readonly Action<WindowsToast> sendToast;
        private readonly ITaskbarReminder taskbar;
        private readonly IStartupRegistration startup;
        private readonly TestBirthday testBirthday;
        private readonly List<Tuple<string, Exception>> errors = new List<Tuple<string, Exception>>();
        private readonly IContainer components = new Container();
        private readonly Timer timer;
        private readonly Icon windowIcon;
        private readonly Icon trayImage;
        private readonly NotifyIcon trayIcon;
        private readonly ToolStripMenuItem trayOpen;
        private readonly ToolStripMenuItem trayExit;
        private Catalog catalog;
        private CultureInfo culture;
        private UiLocale ui = UiLocale.BuiltIn;
        private DateTime renderedDate;
        private List<BirthdayEvent> today = new List<BirthdayEvent>();
        private List<BirthdayEvent> scheduledToday = new List<BirthdayEvent>();
        private DateTime cardDate;
        private List<BirthdayEvent> cardEvents;
        private ReminderCard card;
        private ReminderCard previewCard;
        private bool refreshing;
        private bool reminderStateUnavailable;
        private bool exiting;
        private Exception toastIssue;
        private Exception startupIssue;
        private DateTime toastAttemptDay;
        private DateTime nextToastAttemptUtc;

        public MainWindow(AppPaths paths, Func<DateTime> now, Action<WindowsToast> sendToast = null,
            ITaskbarReminder taskbar = null, Func<long> testTimestamp = null, IStartupRegistration startup = null,
            PagesCatalogClient pagesCatalog = null, ApplicationUpdates applicationUpdates = null)
        {
            this.paths = paths;
            this.now = now;
            this.sendToast = sendToast;
            this.taskbar = taskbar;
            this.startup = paths.IsPortable ? null : startup;
            this.pagesCatalog = pagesCatalog ?? new PagesCatalogClient(paths.Catalogs);
            this.applicationUpdates = applicationUpdates ?? new ApplicationUpdates();
            testBirthday = new TestBirthday(testTimestamp);
            try
            {
                settings = new AppSettings(paths.SettingsFile);
            }
            catch (Exception error)
            {
                if (!StorageError(error))
                    throw;
                errors.Add(Tuple.Create(paths.SettingsFile, error));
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
                errors.Add(Tuple.Create(paths.DeviceStateFile, error));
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
            Shown += (sender, args) => StartReminders();
            Activated += async (sender, args) => await RefreshStartupOnSettingsTab();
            tabs.SelectedIndexChanged += async (sender, args) => await RefreshStartupOnSettingsTab();
            ReloadCatalog();
        }

        internal void StartInTray()
        {
            if (!IsHandleCreated)
                CreateHandle();
            BeginInvoke(new Action(StartReminders));
        }

        private void StartReminders()
        {
            if (timer.Enabled)
                return;
            trayIcon.Visible = true;
            RefreshSchedule();
            timer.Start();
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
                if (birthdayCharacterTab.Parent == null)
                    birthdayCharacterTab.Dispose();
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
            ReloadCatalogWithDownloads(null);
        }

        private void ReloadCatalogWithDownloads(ISet<string> newDownloads)
        {
            ui = new UiLocale(paths.LocalesFolder, settings.Language);
            culture = ui.Culture;
            Catalog previous = catalog;
            catalog = paths.Catalogs.Load(settings.Language, ui);
            if (newDownloads != null && newDownloads.Count > 0)
            {
                var previousIds = new HashSet<string>(previous.Universes.Select(universe => universe.Id), StringComparer.Ordinal);
                bool selectionChanged = false;
                foreach (Universe universe in catalog.Universes)
                {
                    if (newDownloads.Contains(universe.Id) && !previousIds.Contains(universe.Id))
                        selectionChanged |= settings.InitializeSeries(universe);
                }
                if (selectionChanged)
                    SaveSettings();
            }
            testBirthday.Localize(ui);

            refreshing = true;
            LocalizeControls();
            trayOpen.Text = T("Tray.Open");
            trayExit.Text = T("Tray.Exit");
            trayIcon.Text = Text.Substring(0, Math.Min(Text.Length, 63));
            languageBox.Items.Clear();
            var languages = new SortedSet<string>(catalog.Languages, StringComparer.Ordinal);
            languages.UnionWith(UiLocale.AvailableLanguages(paths.LocalesFolder));
            languages.Add(settings.Language);
            foreach (string language in languages)
                languageBox.Items.Add(new Choice(language, ui.LanguageLabel(language)));
            languageBox.SelectedItem = languageBox.Items.Cast<Choice>().First(choice => choice.Id == settings.Language);
            timePicker.Value = DateTime.Today.Add(settings.ReminderTime);
            leapDayBox.SelectedIndex = settings.LeapDayPolicy == "mar1" ? 1 : settings.LeapDayPolicy == "skip" ? 2 : 0;
            RefreshNotificationOptions();

            RebuildCatalogTree();
            RefreshToday();
            RefreshDownloadRows();
            RefreshDiagnostics();
            refreshing = false;
            if (card != null)
            {
                List<BirthdayEvent> localized = Sorted(ReminderRules.Between(catalog, settings, cardDate, cardDate)).ToList();
                if (localized.Count > 0)
                    cardEvents = localized;
                card.UpdateSummary(cardDate, cardEvents, ui);
            }
            if (previewCard != null)
                previewCard.UpdateLocale(ui);
            if (Visible)
                RefreshSchedule();
        }

        private void Import()
        {
            using (var dialog = new OpenFileDialog
            {
                Filter = T("Import.FileType") + "|*.json",
                Multiselect = true,
                Title = T("Import.FileDialog")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                var issues = new List<string>();
                int imported = 0;
                foreach (string file in dialog.FileNames)
                {
                    if (paths.Catalogs.Import(file, issues, partial => MessageBox.Show(this,
                        T("Import.PartialConfirmation") +
                        Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, partial),
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes, ui))
                        imported++;
                }
                ReloadCatalog();
                tabs.SelectedTab = catalogTab;
                if (issues.Count > 0)
                {
                    MessageBox.Show(this, T("Import.Count", imported) +
                        Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, issues),
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception error)
            {
                if (!(StorageError(error) || error is System.ComponentModel.Win32Exception))
                    throw;
                MessageBox.Show(this, ui.Message(error), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RefreshToday(DateTime? date = null)
        {
            renderedDate = (date ?? now()).Date;
            testBirthday.Expire(renderedDate);
            List<BirthdayEvent> events = Sorted(ReminderRules.Between(catalog, settings,
                renderedDate.AddDays(-BirthdayListDays), renderedDate.AddDays(BirthdayListDays))).ToList();
            scheduledToday = events.Where(item => item.Date == renderedDate).ToList();
            today = new List<BirthdayEvent>(scheduledToday);
            BirthdayEvent test = testBirthday.For(renderedDate);
            if (test != null)
                today.Insert(0, test);
            todayDate.Text = renderedDate.ToString("D", culture);
            FillEvents(todayList, today);
            FillEvents(upcomingList, events.Where(item => item.Date > renderedDate), upcomingEmpty);
            FillEvents(recentList, events.Where(item => item.Date < renderedDate).OrderByDescending(item => item.Date), recentEmpty);
            UpdateOpenedCharacter();

            List<Universe> enabledUniverses = catalog.Universes.Where(item => settings.IsUniverseEnabled(item.Id)).ToList();
            bool hasSelection = enabledUniverses.Any(item =>
                item.Series.Any(series => settings.EnabledSeries(item.Id).Contains(series.Id))
                || item.Characters.Any(character => settings.CharacterOverride(item.Id, character.Id) == "include"));
            if (today.Count > 0)
                todaySummary.Text = T("Today.Count", today.Count);
            else if (catalog.Universes.Count == 0)
                todaySummary.Text = T("Today.ImportToChoose");
            else if (enabledUniverses.Count == 0)
                todaySummary.Text = T("Today.AllUniversesDisabled");
            else if (!hasSelection)
                todaySummary.Text = T("Today.ChooseSeries");
            else
                todaySummary.Text = T("Today.Empty");

            todayAction.Visible = !hasSelection && today.Count == 0;
            todayAction.Text = catalog.Universes.Count == 0
                ? T("Catalog.Import") : T("Today.OpenCatalog");
        }

        private void FillEvents(ListView list, IEnumerable<BirthdayEvent> events, Label empty = null)
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (BirthdayEvent item in events)
            {
                string date = T("Birthday.MonthDay", item.Date);
                if (item.Character.Birthday.Month == 2 && item.Character.Birthday.Day == 29 && item.Date.Day != 29)
                    date = T("Birthday.MovedFromLeapDay", date);
                string[] columns = { item.Character.Name, item.Universe.Name, date };
                list.Items.Add(new ListViewItem(columns) { Tag = item, ToolTipText = string.Join(Environment.NewLine, columns) });
            }
            list.EndUpdate();
            bool hasEvents = list.Items.Count != 0;
            list.Visible = hasEvents;
            if (hasEvents)
                ResizeColumns(list, BirthdayColumnPercentages);
            if (empty != null)
                empty.Visible = !hasEvents;
        }

        private IOrderedEnumerable<BirthdayEvent> Sorted(IEnumerable<BirthdayEvent> events)
        {
            return events.OrderBy(entry => entry.Date).ThenBy(entry => entry.Character.Name, NameComparer())
                .ThenBy(entry => entry.Universe.Name, NameComparer()).ThenBy(entry => entry.Character.Id, StringComparer.Ordinal);
        }

        internal void RefreshSchedule()
        {
            DateTime current = now();
            if (current.Date != renderedDate || testBirthday.Expire(current.Date))
                RefreshToday(current.Date);
            RefreshTaskbar(current);

            if (!settings.CompactCard && card != null)
                HideCard();
            if (reminderStateUnavailable || scheduledToday.Count == 0)
                return;

            DailyDelivery delivery = reminderState.For(current.Date);
            if (!delivery.Started || (delivery.Card == Delivery.Pending && delivery.ToastPending))
            {
                DailyDelivery planned = ReminderRules.PlanDelivery(current, settings, scheduledToday.Count);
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
            cardEvents = scheduledToday;
            if (card == null)
                card = new ReminderCard(DismissCard, ShowCardList, OpenCharacter);
            DisplayCard(card, cardDate, cardEvents);
            dismissFromMain.Visible = true;
        }

        private void DisplayCard(ReminderCard window, DateTime date, IList<BirthdayEvent> events)
        {
            window.UpdateSummary(date, events, ui);
            if (!window.Visible)
                window.Show();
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
                card.UpdateSummary(cardDate, cardEvents, ui);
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
            OpenCardDestination(cardDate, cardEvents);
        }

        private void OpenCardDestination(DateTime date, IList<BirthdayEvent> events)
        {
            if (events.Count == 1)
                OpenCharacter(events[0]);
            else
                OpenSummary(date, EventsForNotification(date));
        }

        internal void OpenNotification(DateTime date)
        {
            IList<BirthdayEvent> events = EventsForNotification(date);
            if (events.Count == 1)
                OpenCharacter(events[0]);
            else
                OpenSummary(date, events);
        }

        internal void OpenNotification(NotificationTarget target)
        {
            if (target.Destination == NotificationDestination.TestCharacter)
            {
                RefreshToday();
                OpenCharacter(testBirthday.EventOn(target.Date));
                return;
            }
            if (target.Destination == NotificationDestination.Character)
            {
                Universe universe;
                Character character = FindCharacter(target.UniverseId, target.CharacterId, out universe);
                if (character != null)
                {
                    OpenCharacter(new BirthdayEvent { Date = target.Date, Universe = universe, Character = character });
                    return;
                }
            }
            if (target.Destination == NotificationDestination.Live)
                OpenNotification(target.Date);
            else
                OpenSummary(target.Date, EventsForNotification(target.Date));
        }

        private IList<BirthdayEvent> EventsForNotification(DateTime date)
        {
            if (date.Date != now().Date)
                return Sorted(ReminderRules.Between(catalog, settings, date, date)).ToList();
            RefreshToday();
            return today;
        }

        private void OpenSummary(DateTime date, IList<BirthdayEvent> events)
        {
            tabs.SelectedTab = todayTab;
            RestoreMainWindow();
            if (date.Date != now().Date)
            {
                string text = events.Count == 0 ? T("Today.NoBirthdaysOnDate")
                    : string.Join(Environment.NewLine, events.Select(item => T("Common.WithUniverse", item.Character.Name, item.Universe.Name)));
                MessageBox.Show(this, text, date.ToString("D", culture));
            }
        }

        private void SendScheduledToast(DateTime date, DailyDelivery delivery)
        {
            if (toastAttemptDay == date && DateTime.UtcNow < nextToastAttemptUtc)
                return;
            toastAttemptDay = date;
            nextToastAttemptUtc = DateTime.UtcNow.AddMinutes(1);

            bool silent = delivery.Toast != ToastDelivery.Banner || !settings.ToastBanner;
            if (TrySendToast(CreateToast(date, scheduledToday, silent)))
                SaveDelivery(date, new DailyDelivery(delivery.Card, ToastDelivery.Sent));
        }

        private WindowsToast CreateToast(DateTime date, IList<BirthdayEvent> events, bool silent, bool preview = false)
        {
            string title = events.Count == 1 ? events[0].Character.Name
                : T("Notification.SummaryTitle", events.Count);
            string body = events.Count == 1 ? events[0].Universe.Name
                : string.Join(", ", events.Take(3).Select(item => item.Character.Name));
            if (events.Count > 3)
                body = T("Notification.WithRemaining", body, events.Count - 3);
            return new WindowsToast(date, title, body, silent, preview, NotificationTarget.ForSummary(date, events));
        }

        private bool TrySendToast(WindowsToast toast)
        {
            try
            {
                if (sendToast == null)
                    throw new UiFormatException("Errors.NotificationsUnavailable");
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
                toastIssue = error;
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
            DateTime current = now();
            DateTime day = current.Date;
            testBirthday.Start(day);
            RefreshToday(day);
            IList<BirthdayEvent> events = today;
            var issues = new List<string>();
            if (settings.CompactCard)
            {
                ClosePreviewCard();
                previewCard = new ReminderCard(ClosePreviewCard, () => OpenCardDestination(day, events), OpenCharacter);
                DisplayCard(previewCard, day, events);
            }
            if ((settings.ToastBanner || settings.NotificationCenter)
                && !TrySendToast(CreateToast(day, events, !settings.ToastBanner, preview: true)))
                issues.Add(ui.Message(toastIssue));
            if (TaskbarActive)
            {
                nextTaskbarAttemptUtc = DateTime.MinValue;
                RefreshTaskbar(current);
                if (taskbarIssue != null)
                    issues.Add(ui.Message(taskbarIssue));
            }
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
                MessageBox.Show(this, ui.Message(error), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
                errors.Add(Tuple.Create(paths.DeviceStateFile, error));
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
                MessageBox.Show(this, T("Settings.SaveError") +
                    Environment.NewLine + ui.Message(error), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RefreshDiagnostics()
        {
            var issues = errors.Select(error => T("Common.WithDetail", error.Item1, ui.Message(error.Item2)))
                .Concat(catalog.Issues).Concat(ui.Issues).Distinct().ToList();
            if (toastIssue != null)
                issues.Add(T("Diagnostics.Notifications", ui.Message(toastIssue)));
            if (taskbarIssue != null)
                issues.Add(T("Diagnostics.Taskbar", ui.Message(taskbarIssue)));
            if (startupIssue != null)
                issues.Add(T("Diagnostics.Startup", ui.Message(startupIssue)));
            diagnostics.Text = issues.Count == 0
                ? T("Diagnostics.Empty")
                : string.Join(Environment.NewLine + Environment.NewLine, issues);
            diagnosticNotice.Visible = issues.Count > 0;
        }

        private string FormatBirthday(Birthday birthday)
        {
            var parts = new List<string>();
            if (birthday.IsAnnual)
                parts.Add(T("Birthday.MonthDay", new DateTime(2000, birthday.Month.Value, birthday.Day.Value)));
            else if (birthday.Month.HasValue)
                parts.Add(culture.DateTimeFormat.GetMonthName(birthday.Month.Value));
            else if (birthday.Day.HasValue)
                parts.Add(T("Birthday.Day", birthday.Day.Value));
            if (birthday.Year.HasValue)
                parts.Add(birthday.Year.Value.ToString(culture));
            if (parts.Count == 0)
                return T("Birthday.Unknown");
            if (!birthday.IsAnnual)
                parts.Add(birthday.Month.HasValue ? T("Birthday.DayUnknown")
                    : birthday.Day.HasValue ? T("Birthday.MonthUnknown")
                    : T("Birthday.DayAndMonthUnknown"));
            return string.Join(" ", parts);
        }

        private string FormatReason(SelectionReason reason, Character character)
        {
            switch (reason)
            {
                case SelectionReason.UniverseDisabled: return T("Selection.UniverseDisabled");
                case SelectionReason.Included: return T("Selection.ManualInclude");
                case SelectionReason.Excluded: return T("Selection.ManualExclude");
                case SelectionReason.SelectedSeries: return T("Selection.BySeries");
                case SelectionReason.NoSelectedSeries: return T("Selection.NoSeries");
                default:
                    return character.Birthday.Day.HasValue || character.Birthday.Month.HasValue || character.Birthday.Year.HasValue
                        ? T("Birthday.Partial") : T("Birthday.Unknown");
            }
        }

        private StringComparer NameComparer() { return StringComparer.Create(culture, true); }
        private string T(string key, params object[] arguments) { return ui.Text(key, arguments); }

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
