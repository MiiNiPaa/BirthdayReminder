using System;
using System.Drawing;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private static readonly Color Ink = Color.FromArgb(42, 32, 56);
        private static readonly Color Muted = Color.FromArgb(93, 81, 109);
        private static readonly Color Accent = Color.FromArgb(101, 55, 156);
        private static readonly Color Border = Color.FromArgb(224, 214, 236);
        private readonly TabControl tabs = new TabControl();
        private readonly TabPage todayTab = new TabPage();
        private readonly TabPage catalogTab = new TabPage();
        private readonly TabPage settingsTab = new TabPage();
        private readonly Label brand = new Label();
        private readonly Button diagnosticNotice = new Button();
        private readonly Label todayDate = new Label();
        private readonly Label todaySummary = new Label();
        private readonly Label upcomingHeading = new Label();
        private readonly Label recentHeading = new Label();
        private readonly Button todayAction = new Button();
        private readonly Button dismissFromMain = new Button();
        private readonly ListView todayList = new ListView();
        private readonly ListView upcomingList = new ListView();
        private readonly ListView recentList = new ListView();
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
        private readonly Button notificationPreview = new Button();
        private readonly LinkLabel windowsNotificationsLink = new LinkLabel();
        private readonly Button folderButton = new Button();
        private readonly Button translationsFolderButton = new Button();
        private readonly Label diagnosticsHeading = new Label();
        private readonly TextBox diagnostics = new TextBox();

        private void BuildLayout()
        {
            Text = T("App.Name");
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(246, 242, 250);
            ForeColor = Ink;
            MinimumSize = new Size(760, 560);
            ClientSize = new Size(960, 660);
            StartPosition = FormStartPosition.CenterScreen;

            var frame = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 8, 16, 12), ColumnCount = 1, RowCount = 2 };
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var header = new Panel { Dock = DockStyle.Fill };
            brand.Dock = DockStyle.Fill;
            brand.TextAlign = ContentAlignment.MiddleLeft;
            brand.Font = new Font(Font.FontFamily, 22, FontStyle.Bold);
            brand.ForeColor = Ink;
            StyleButton(diagnosticNotice, false);
            diagnosticNotice.Dock = DockStyle.Right;
            diagnosticNotice.Height = 34;
            diagnosticNotice.Width = 122;
            diagnosticNotice.Click += (sender, args) => tabs.SelectedTab = settingsTab;
            header.Controls.Add(brand);
            header.Controls.Add(diagnosticNotice);
            frame.Controls.Add(header, 0, 0);
            frame.Controls.Add(tabs, 0, 1);
            tabs.Dock = DockStyle.Fill;
            tabs.TabPages.AddRange(new[] { todayTab, catalogTab, settingsTab, downloadsTab });
            foreach (TabPage page in tabs.TabPages)
                page.BackColor = Color.White;
            Controls.Add(frame);

            BuildTodayLayout();
            BuildCatalogLayout();
            BuildSettingsLayout();
            BuildDownloadsLayout();
        }

        private void BuildTodayLayout()
        {
            var content = PageGrid(todayTab, 5);
            content.ColumnCount = 2;
            content.ColumnStyles[0].Width = 50;
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 57));
            Heading(todayDate);
            content.Controls.Add(todayDate, 0, 0);
            content.SetColumnSpan(todayDate, 2);

            var tools = new Panel { Dock = DockStyle.Fill };
            TextLabel(todaySummary);
            todaySummary.ForeColor = Muted;
            StyleButton(todayAction, true);
            todayAction.Dock = DockStyle.Right;
            todayAction.Click += (sender, args) =>
            {
                if (catalog.Universes.Count == 0)
                    Import();
                else
                    tabs.SelectedTab = catalogTab;
            };
            StyleButton(dismissFromMain, false);
            dismissFromMain.Dock = DockStyle.Right;
            dismissFromMain.Visible = false;
            dismissFromMain.Click += (sender, args) => DismissCard();
            tools.Controls.Add(todaySummary);
            tools.Controls.Add(dismissFromMain);
            tools.Controls.Add(todayAction);
            content.Controls.Add(tools, 0, 1);
            content.SetColumnSpan(tools, 2);

            foreach (ListView list in new[] { todayList, upcomingList, recentList })
            {
                StyleList(list);
                list.ShowItemToolTips = true;
                list.Activation = ItemActivation.OneClick;
                list.ItemActivate += (sender, args) =>
                {
                    if (list.SelectedItems.Count == 1)
                        OpenCharacter((BirthdayEvent)list.SelectedItems[0].Tag);
                };
            }
            content.Controls.Add(todayList, 0, 2);
            content.SetColumnSpan(todayList, 2);
            Heading(upcomingHeading);
            Heading(recentHeading);
            content.Controls.Add(upcomingHeading, 0, 3);
            content.Controls.Add(recentHeading, 1, 3);
            content.Controls.Add(upcomingList, 0, 4);
            content.Controls.Add(recentList, 1, 4);
        }

        private void BuildSettingsLayout()
        {
            var content = PageGrid(settingsTab, 6);
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, TaskbarAvailable ? 211 : 164));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            settingsTab.AutoScroll = true;
            settingsTab.AutoScrollMinSize = new Size(0, TaskbarAvailable ? 510 : 460);
            Heading(settingsHeading);
            content.Controls.Add(settingsHeading, 0, 0);

            var preferences = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
            preferences.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
            preferences.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
            for (int row = 0; row < 3; row++)
                preferences.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
            preferences.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            TextLabel(languageLabel);
            TextLabel(timeLabel);
            TextLabel(leapDayLabel);
            StyleCombo(languageBox);
            languageBox.SelectedIndexChanged += (sender, args) =>
            {
                if (refreshing || languageBox.SelectedItem == null)
                    return;
                settings.Language = ((Choice)languageBox.SelectedItem).Id;
                SaveSettings();
                ReloadCatalog();
            };
            timePicker.Format = DateTimePickerFormat.Custom;
            timePicker.CustomFormat = "HH:mm";
            timePicker.ShowUpDown = true;
            timePicker.Dock = DockStyle.Fill;
            timePicker.ValueChanged += (sender, args) =>
            {
                if (refreshing)
                    return;
                settings.ReminderTime = timePicker.Value.TimeOfDay;
                SaveSettings();
                RefreshSchedule();
            };
            StyleCombo(leapDayBox);
            leapDayBox.SelectedIndexChanged += (sender, args) =>
            {
                if (refreshing || leapDayBox.SelectedIndex < 0)
                    return;
                settings.LeapDayPolicy = leapDayBox.SelectedIndex == 1 ? "mar1" : leapDayBox.SelectedIndex == 2 ? "skip" : "feb28";
                SaveSettings();
                RefreshToday();
                RefreshSchedule();
            };
            preferences.Controls.Add(languageLabel, 0, 0);
            preferences.Controls.Add(languageBox, 1, 0);
            preferences.Controls.Add(timeLabel, 0, 1);
            preferences.Controls.Add(timePicker, 1, 1);
            preferences.Controls.Add(leapDayLabel, 0, 2);
            preferences.Controls.Add(leapDayBox, 1, 2);
            Control startupControl;
            if (paths.IsPortable)
            {
                TextLabel(startupUnavailable);
                startupUnavailable.ForeColor = Muted;
                startupControl = startupUnavailable;
            }
            else
            {
                startupBox.Dock = DockStyle.Fill;
                startupBox.Enabled = false;
                startupBox.CheckedChanged += (sender, args) => ChangeStartupOption();
                startupControl = startupBox;
            }
            preferences.Controls.Add(startupControl, 0, 3);
            preferences.SetColumnSpan(startupControl, 2);
            content.Controls.Add(preferences, 0, 1);

            content.Controls.Add(BuildNotificationOptions(), 0, 2);
            StyleButton(folderButton, false);
            StyleButton(translationsFolderButton, false);
            folderButton.Click += (sender, args) => OpenFolder(paths.CatalogFolder);
            translationsFolderButton.Click += (sender, args) => OpenFolder(paths.LocalesFolder);
            var folderButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            folderButtons.Controls.AddRange(new Control[] { folderButton, translationsFolderButton });
            content.Controls.Add(folderButtons, 0, 3);
            Heading(diagnosticsHeading);
            content.Controls.Add(diagnosticsHeading, 0, 4);
            ReadOnlyText(diagnostics, true);
            content.Controls.Add(diagnostics, 0, 5);
        }

        private TableLayoutPanel BuildNotificationOptions()
        {
            var options = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = TaskbarAvailable ? 8 : 6 };
            options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            int checkboxes = TaskbarAvailable ? 4 : 3;
            for (int row = 1; row <= checkboxes; row++)
                options.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            if (TaskbarAvailable)
                options.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            options.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Heading(notificationHeading);
            options.Controls.Add(notificationHeading, 0, 0);
            foreach (CheckBox box in new[] { compactCardBox, toastBannerBox, notificationCenterBox })
                box.Dock = DockStyle.Fill;
            compactCardBox.CheckedChanged += (sender, args) => ChangeNotificationOptions(() => settings.CompactCard = compactCardBox.Checked);
            toastBannerBox.CheckedChanged += (sender, args) => ChangeNotificationOptions(() => settings.ToastBanner = toastBannerBox.Checked);
            notificationCenterBox.CheckedChanged += (sender, args) => ChangeNotificationOptions(() => settings.NotificationCenter = notificationCenterBox.Checked);
            options.Controls.Add(compactCardBox, 0, 1);
            options.Controls.Add(toastBannerBox, 0, 2);
            options.Controls.Add(notificationCenterBox, 0, 3);
            if (TaskbarAvailable)
            {
                taskbarBandBox.Dock = DockStyle.Fill;
                taskbarBandBox.CheckedChanged += (sender, args) => ChangeNotificationOptions(() => settings.TaskbarBand = taskbarBandBox.Checked);
                options.Controls.Add(taskbarBandBox, 0, 4);
            }
            TextLabel(bannerHint);
            bannerHint.ForeColor = Muted;
            int hintRow = checkboxes + 1;
            options.Controls.Add(bannerHint, 0, hintRow++);
            if (TaskbarAvailable)
            {
                TextLabel(taskbarHint);
                taskbarHint.ForeColor = Muted;
                options.Controls.Add(taskbarHint, 0, hintRow++);
            }

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            StyleButton(notificationPreview, false);
            notificationPreview.Click += (sender, args) => PreviewNotification();
            windowsNotificationsLink.AutoSize = true;
            windowsNotificationsLink.LinkColor = Accent;
            windowsNotificationsLink.Margin = new Padding(12, 9, 0, 0);
            windowsNotificationsLink.LinkClicked += (sender, args) => OpenWindowsNotificationsSettings();
            actions.Controls.Add(notificationPreview);
            actions.Controls.Add(windowsNotificationsLink);
            options.Controls.Add(actions, 0, hintRow);
            return options;
        }

        private void LocalizeControls()
        {
            Text = brand.Text = T("App.Name");
            todayTab.Text = T("Today.Tab");
            catalogTab.Text = T("Catalog.Tab");
            settingsTab.Text = T("Settings.Tab");
            diagnosticNotice.Text = T("Diagnostics.Button");
            dismissFromMain.Text = T("Today.DismissCard");
            upcomingHeading.Text = T("Today.Upcoming", BirthdayListDays);
            recentHeading.Text = T("Today.Recent", BirthdayListDays);
            LocalizeCatalog();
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
            folderButton.Text = T("Settings.OpenCatalogFolder");
            translationsFolderButton.Text = T("Settings.OpenTranslations");
            diagnosticsHeading.Text = diagnostics.AccessibleName = T("Diagnostics.Heading");
            todayList.AccessibleName = todayTab.Text;
            upcomingList.AccessibleName = upcomingHeading.Text;
            recentList.AccessibleName = recentHeading.Text;
            foreach (ListView list in new[] { todayList, upcomingList, recentList })
                SetColumns(list, T("Common.Character"), T("Common.Universe"), T("Common.Date"));
            LocalizeDownloads();
        }

        private static TableLayoutPanel PageGrid(TabPage page, int rows)
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows, Padding = new Padding(13, 11, 13, 10)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.Controls.Add(layout);
            return layout;
        }

        private static void Heading(Label label)
        {
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
            label.ForeColor = Ink;
            label.Font = new Font("Segoe UI", 12, FontStyle.Bold);
        }

        private static void TextLabel(Label label)
        {
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
        }

        private static void StyleButton(Button button, bool primary)
        {
            button.AutoSize = true;
            button.MinimumSize = new Size(112, 31);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = primary ? Accent : Border;
            button.BackColor = primary ? Accent : Color.White;
            button.ForeColor = primary ? Color.White : Ink;
            button.Padding = new Padding(9, 0, 9, 0);
            button.UseVisualStyleBackColor = false;
        }

        private static void StyleCombo(ComboBox box)
        {
            box.Dock = DockStyle.Fill;
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.ForeColor = Ink;
        }

        private static void StyleList(ListView list)
        {
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.SizeChanged += (sender, args) => ResizeColumns(list);
        }

        private static void SetColumns(ListView list, params string[] headers)
        {
            list.Columns.Clear();
            foreach (string title in headers)
                list.Columns.Add(title);
            ResizeColumns(list);
        }

        private static void ResizeColumns(ListView list)
        {
            if (list.Columns.Count != 3)
                return;
            int width = Math.Max(250, list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
            list.Columns[0].Width = width * 40 / 100;
            list.Columns[1].Width = width * 30 / 100;
            list.Columns[2].Width = width - list.Columns[0].Width - list.Columns[1].Width;
        }

        private static void ReadOnlyText(TextBox box, bool border)
        {
            box.Dock = DockStyle.Fill;
            box.Multiline = true;
            box.ReadOnly = true;
            box.ScrollBars = ScrollBars.Vertical;
            box.BackColor = Color.White;
            box.ForeColor = Muted;
            box.BorderStyle = border ? BorderStyle.FixedSingle : BorderStyle.None;
        }
    }
}
