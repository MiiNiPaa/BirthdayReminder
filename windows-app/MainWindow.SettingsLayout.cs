using System.Drawing;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private readonly TabPage settingsTab = new TabPage();
        private readonly Label settingsHeading = new Label();
        private readonly ComboBox languageBox = new ComboBox();
        private readonly Label languageLabel = new Label();
        private readonly Label timeLabel = new Label();
        private readonly DateTimePicker timePicker = new DateTimePicker();
        private readonly Label leapDayLabel = new Label();
        private readonly ComboBox leapDayBox = new ComboBox();
        private readonly CheckBox startupBox = new CheckBox();
        private readonly Label startupUnavailable = new Label();
        private readonly Label notificationHeading = new Label();
        private readonly CheckBox compactCardBox = new CheckBox();
        private readonly CheckBox toastBannerBox = new CheckBox();
        private readonly CheckBox notificationCenterBox = new CheckBox();
        private readonly CheckBox taskbarBandBox = new CheckBox();
        private readonly Label bannerHint = new Label();
        private readonly Label taskbarHint = new Label();
        private readonly Button notificationPreview = new MaterialButton(true);
        private readonly LinkLabel windowsNotificationsLink = new LinkLabel();
        private readonly Label filesHeading = new Label();
        private readonly Button downloadedCatalogFolderButton = new MaterialButton(false);
        private readonly Button translationsFolderButton = new MaterialButton(false);
        private readonly Label diagnosticsHeading = new Label();
        private readonly TextBox diagnostics = new TextBox();

        private void BuildSettingsLayout()
        {
            settingsTab.BackColor = MaterialStyle.Canvas;
            settingsTab.AutoScroll = true;
            var content = SettingsGrid();
            content.Padding = new Padding(16, 14, 16, 14);
            content.ColumnCount = 2;
            content.ColumnStyles[0].Width = 50;
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            settingsTab.Controls.Add(content);

            var preferencesColumn = SettingsGrid();
            preferencesColumn.Margin = new Padding(0, 0, 6, 0);
            preferencesColumn.Controls.Add(BuildPreferences());
            preferencesColumn.Controls.Add(BuildSettingsFiles());
            content.Controls.Add(preferencesColumn, 0, 0);

            var notificationsColumn = SettingsGrid();
            notificationsColumn.Margin = new Padding(6, 0, 0, 0);
            notificationsColumn.Controls.Add(BuildNotificationOptions());
            notificationsColumn.Controls.Add(BuildApplicationUpdates());
            content.Controls.Add(notificationsColumn, 1, 0);

            TableLayoutPanel body;
            var diagnosticsCard = SettingsCard(diagnosticsHeading, MaterialStyle.Surface, out body);
            diagnostics.Dock = DockStyle.Top;
            diagnostics.Margin = Padding.Empty;
            diagnostics.Multiline = true;
            diagnostics.ReadOnly = true;
            diagnostics.ScrollBars = ScrollBars.Vertical;
            diagnostics.BackColor = MaterialStyle.Field;
            diagnostics.ForeColor = Ink;
            diagnostics.BorderStyle = BorderStyle.FixedSingle;
            diagnostics.Height = 94;
            body.Controls.Add(diagnostics);
            diagnosticsCard.Margin = Padding.Empty;
            content.Controls.Add(diagnosticsCard, 0, 1);
            content.SetColumnSpan(diagnosticsCard, 2);
        }

        private MaterialSurface BuildPreferences()
        {
            TableLayoutPanel body;
            var card = SettingsCard(settingsHeading, MaterialStyle.Surface, out body);
            StyleCombo(languageBox);
            MaterialStyle.StyleComboBox(languageBox);
            languageBox.SelectedIndexChanged += (sender, args) =>
            {
                if (refreshing || languageBox.SelectedItem == null)
                    return;
                settings.Language = ((Choice)languageBox.SelectedItem).Id;
                SaveSettings();
                ReloadCatalog();
            };
            AddSettingsField(body, languageLabel, languageBox);

            timePicker.Format = DateTimePickerFormat.Custom;
            timePicker.CustomFormat = "HH:mm";
            timePicker.ShowUpDown = true;
            timePicker.ValueChanged += (sender, args) =>
            {
                if (refreshing)
                    return;
                settings.ReminderTime = timePicker.Value.TimeOfDay;
                SaveSettings();
                RefreshSchedule();
            };
            AddSettingsField(body, timeLabel, timePicker);
            timePicker.Dock = DockStyle.None;
            timePicker.Anchor = AnchorStyles.Left;
            timePicker.Width = 126;

            StyleCombo(leapDayBox);
            MaterialStyle.StyleComboBox(leapDayBox);
            leapDayBox.SelectedIndexChanged += (sender, args) =>
            {
                if (refreshing || leapDayBox.SelectedIndex < 0)
                    return;
                settings.LeapDayPolicy = leapDayBox.SelectedIndex == 1 ? "mar1" : leapDayBox.SelectedIndex == 2 ? "skip" : "feb28";
                SaveSettings();
                RefreshToday();
                RefreshSchedule();
            };
            AddSettingsField(body, leapDayLabel, leapDayBox);

            if (paths.IsPortable)
            {
                StyleSettingsLabel(startupUnavailable);
                startupUnavailable.ForeColor = Muted;
                startupUnavailable.Margin = new Padding(0, 8, 0, 0);
                body.Controls.Add(startupUnavailable);
            }
            else
            {
                AddSettingsCheck(body, startupBox);
                startupBox.Enabled = false;
                startupBox.CheckedChanged += (sender, args) => ChangeStartupOption();
            }
            return card;
        }

        private MaterialSurface BuildSettingsFiles()
        {
            TableLayoutPanel body;
            var card = SettingsCard(filesHeading, MaterialStyle.Surface, out body);
            downloadedCatalogFolderButton.Click += (sender, args) => OpenFolder(paths.CatalogDownloadsFolder);
            translationsFolderButton.Click += (sender, args) => OpenFolder(paths.LocalesFolder);
            downloadedCatalogFolderButton.Margin = Padding.Empty;
            translationsFolderButton.Margin = new Padding(0, 4, 0, 0);
            body.Controls.Add(downloadedCatalogFolderButton);
            body.Controls.Add(translationsFolderButton);
            return card;
        }

        private MaterialSurface BuildNotificationOptions()
        {
            TableLayoutPanel body;
            var card = SettingsCard(notificationHeading, MaterialStyle.Field, out body);
            compactCardBox.CheckedChanged += (sender, args) => ChangeNotificationOptions(() => settings.CompactCard = compactCardBox.Checked);
            toastBannerBox.CheckedChanged += (sender, args) => ChangeNotificationOptions(() => settings.ToastBanner = toastBannerBox.Checked);
            notificationCenterBox.CheckedChanged += (sender, args) => ChangeNotificationOptions(() => settings.NotificationCenter = notificationCenterBox.Checked);
            AddSettingsCheck(body, compactCardBox);
            AddSettingsCheck(body, toastBannerBox);
            AddSettingsCheck(body, notificationCenterBox);
            AddSettingsHint(body, bannerHint);
            if (TaskbarAvailable)
            {
                taskbarBandBox.CheckedChanged += (sender, args) => ChangeNotificationOptions(() => settings.TaskbarBand = taskbarBandBox.Checked);
                AddSettingsCheck(body, taskbarBandBox);
                AddSettingsHint(body, taskbarHint);
            }

            notificationPreview.Margin = new Padding(0, 12, 0, 3);
            notificationPreview.Click += (sender, args) => PreviewNotification();
            body.Controls.Add(notificationPreview);
            StyleSettingsLabel(windowsNotificationsLink);
            windowsNotificationsLink.LinkColor = Accent;
            windowsNotificationsLink.Margin = new Padding(3, 6, 0, 3);
            windowsNotificationsLink.LinkClicked += (sender, args) => OpenWindowsNotificationsSettings();
            body.Controls.Add(windowsNotificationsLink);
            return card;
        }

        private static TableLayoutPanel SettingsGrid()
        {
            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return grid;
        }

        private static MaterialSurface SettingsCard(Label heading, Color tone, out TableLayoutPanel body)
        {
            var card = new MaterialSurface
            {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Fill = tone,
                Margin = new Padding(0, 0, 0, 12), Padding = new Padding(16, 12, 16, 13)
            };
            body = SettingsGrid();
            body.BackColor = tone;
            body.SizeChanged += (sender, args) =>
            {
                var grid = (TableLayoutPanel)sender;
                foreach (Control child in grid.Controls)
                {
                    if (child is Label)
                        child.MaximumSize = new Size(System.Math.Max(1, grid.ClientSize.Width - child.Margin.Horizontal), 0);
                }
            };
            Heading(heading);
            heading.AutoSize = true;
            heading.Dock = DockStyle.Top;
            heading.Margin = new Padding(0, 0, 0, 7);
            body.Controls.Add(heading);
            card.Controls.Add(body);
            return card;
        }

        private static void StyleSettingsLabel(Label label)
        {
            TextLabel(label);
            label.AutoSize = true;
            label.AutoEllipsis = false;
            label.Dock = DockStyle.Top;
        }

        private static void AddSettingsField(TableLayoutPanel body, Label label, Control field)
        {
            StyleSettingsLabel(label);
            label.ForeColor = Muted;
            label.Margin = new Padding(0, 5, 0, 3);
            body.Controls.Add(label);
            field.Dock = DockStyle.Top;
            field.Margin = new Padding(0, 0, 0, 4);
            body.Controls.Add(field);
        }

        private static void AddSettingsHint(TableLayoutPanel body, Label hint)
        {
            StyleSettingsLabel(hint);
            hint.ForeColor = Muted;
            hint.Margin = new Padding(19, 0, 0, 6);
            body.Controls.Add(hint);
        }

        private static void AddSettingsCheck(TableLayoutPanel body, CheckBox check)
        {
            check.Dock = DockStyle.Top;
            check.FlatStyle = FlatStyle.Flat;
            check.AutoSize = true;
            check.Margin = new Padding(0, 4, 0, 4);
            check.Padding = new Padding(0, 2, 0, 2);
            body.Controls.Add(check);
        }

        private void LocalizeSettings()
        {
            settingsTab.Text = T("Settings.Tab");
            settingsHeading.Text = T("Settings.Heading");
            languageLabel.Text = languageBox.AccessibleName = T("Settings.Language");
            timeLabel.Text = timePicker.AccessibleName = T("Settings.ReminderTime");
            leapDayLabel.Text = leapDayBox.AccessibleName = T("Settings.LeapDay");
            leapDayBox.Items.Clear();
            leapDayBox.Items.AddRange(new object[] { T("Settings.LeapFeb28"),
                T("Settings.LeapMar1"), T("Settings.LeapSkip") });
            startupBox.Text = T("Settings.AutoStartup");
            startupUnavailable.Text = T("Settings.PortableStartup");
            notificationHeading.Text = T("Settings.Notifications");
            compactCardBox.Text = T("Settings.CompactCard");
            toastBannerBox.Text = T("Settings.ToastBanner");
            notificationCenterBox.Text = T("Settings.NotificationCenter");
            taskbarBandBox.Text = T("Settings.Taskbar");
            bannerHint.Text = T("Settings.BannerHint");
            taskbarHint.Text = T("Settings.TaskbarHint");
            notificationPreview.Text = T("Settings.Preview");
            windowsNotificationsLink.Text = T("Settings.WindowsNotifications");
            filesHeading.Text = T("Settings.Files");
            downloadedCatalogFolderButton.Text = T("Settings.OpenCatalogFolder");
            translationsFolderButton.Text = T("Settings.OpenTranslations");
            diagnosticsHeading.Text = diagnostics.AccessibleName = T("Diagnostics.Heading");
            LocalizeApplicationUpdates();
        }
    }
}
