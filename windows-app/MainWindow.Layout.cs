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
        private readonly Button diagnosticNotice = new Button();
        private readonly Label todayDate = new Label();
        private readonly Label todaySummary = new Label();
        private readonly Label upcomingHeading = new Label();
        private readonly Button todayAction = new Button();
        private readonly Button dismissFromMain = new Button();
        private readonly ListView todayList = new ListView();
        private readonly ListView upcomingList = new ListView();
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
        private readonly Label diagnosticsHeading = new Label();
        private readonly TextBox diagnostics = new TextBox();

        private void BuildLayout()
        {
            Text = "Birthday Reminder";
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
            var brand = new Label
            {
                Text = Text,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(Font.FontFamily, 22, FontStyle.Bold),
                ForeColor = Ink
            };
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
            tabs.TabPages.AddRange(new[] { todayTab, catalogTab, settingsTab });
            foreach (TabPage page in tabs.TabPages)
                page.BackColor = Color.White;
            Controls.Add(frame);

            BuildTodayLayout();
            BuildCatalogLayout();
            BuildSettingsLayout();
        }

        private void BuildTodayLayout()
        {
            var content = PageGrid(todayTab, 5);
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 57));
            Heading(todayDate);
            content.Controls.Add(todayDate, 0, 0);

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

            StyleList(todayList);
            StyleList(upcomingList);
            foreach (ListView list in new[] { todayList, upcomingList })
            {
                list.Activation = ItemActivation.OneClick;
                list.ItemActivate += (sender, args) =>
                {
                    if (list.SelectedItems.Count == 1)
                        OpenCharacter((BirthdayEvent)list.SelectedItems[0].Tag);
                };
            }
            content.Controls.Add(todayList, 0, 2);
            Heading(upcomingHeading);
            content.Controls.Add(upcomingHeading, 0, 3);
            content.Controls.Add(upcomingList, 0, 4);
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
            folderButton.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            folderButton.Click += (sender, args) => OpenCatalogFolder();
            content.Controls.Add(folderButton, 0, 3);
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
            todayTab.Text = Local("Today", "Сегодня");
            catalogTab.Text = Local("Catalog", "Каталог");
            settingsTab.Text = Local("Settings", "Настройки");
            diagnosticNotice.Text = Local("Diagnostics", "Диагностика");
            dismissFromMain.Text = Local("Dismiss reminder", "Закрыть карточку");
            upcomingHeading.Text = Local("Next 30 days", "Ближайшие 30 дней");
            LocalizeCatalog();
            settingsHeading.Text = Local("Reminders and language", "Напоминания и язык");
            languageLabel.Text = languageBox.AccessibleName = Local("Language", "Язык");
            timeLabel.Text = timePicker.AccessibleName = Local("Reminder time", "Время напоминания");
            leapDayLabel.Text = leapDayBox.AccessibleName = Local("February 29 in non-leap years", "29 февраля в невисокосные годы");
            leapDayBox.Items.Clear();
            leapDayBox.Items.AddRange(new object[] { Local("February 28", "28 февраля"),
                Local("March 1", "1 марта"), Local("Skip the year", "Пропускать год") });
            startupBox.Text = Local("Automatic startup", "Автоматический запуск");
            startupUnavailable.Text = Local("Automatic startup is unavailable in the portable version.",
                "Автозапуск недоступен в портативной версии");
            notificationHeading.Text = Local("Notification methods", "Способы показа");
            compactCardBox.Text = Local("Compact card near the taskbar", "Компактная карточка у панели задач");
            toastBannerBox.Text = Local("Windows notification banner", "Всплывающее системное уведомление");
            notificationCenterBox.Text = Local("Windows notification center", "Центр уведомлений Windows");
            taskbarBandBox.Text = Local("Reminder inside the Windows 10 taskbar", "Напоминание в панели задач Windows 10");
            bannerHint.Text = Local("Windows may keep the banner in notification history.", "Windows может сохранить баннер в центре уведомлений.");
            taskbarHint.Text = Local("Taskbar context menu → Toolbars → Birthday Reminder", "Меню панели задач → Панели → Birthday Reminder");
            notificationPreview.Text = Local("Send a test notification", "Отправить пробное уведомление");
            windowsNotificationsLink.Text = Local("Windows notification settings", "Настройки уведомлений Windows");
            folderButton.Text = Local("Open catalog folder", "Открыть папку каталога");
            diagnosticsHeading.Text = diagnostics.AccessibleName = Local("Catalog and storage diagnostics", "Диагностика каталога и хранилища");
            todayList.AccessibleName = todayTab.Text;
            upcomingList.AccessibleName = upcomingHeading.Text;
            SetColumns(todayList, Local("Character", "Персонаж"), Local("Universe", "Вселенная"), Local("Date", "Дата"));
            SetColumns(upcomingList, Local("Character", "Персонаж"), Local("Universe", "Вселенная"), Local("Date", "Дата"));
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
