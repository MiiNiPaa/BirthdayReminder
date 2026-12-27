using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed class ReminderCard : Form
    {
        private const int WindowStyleTopmost = 0x00000008;
        private const int WindowStyleToolWindow = 0x00000080;
        private const int WindowStyleNoActivate = 0x08000000;
        private const int MouseActivate = 0x0021;
        private const int DoNotActivate = 3;
        private const int SettingChanged = 0x001a;
        private const int DisplayChanged = 0x007e;

        private readonly TableLayoutPanel layout;
        private readonly Action dismiss;
        private readonly Action showList;

        public ReminderCard(Action dismiss, Action showList)
        {
            this.dismiss = dismiss;
            this.showList = showList;
            Text = "Birthday Reminder — Daily reminder";
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.FromArgb(239, 234, 245);
            ForeColor = Color.FromArgb(41, 31, 55);
            Padding = new Padding(5);
            Font = new Font("Segoe UI", 10);
            layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 0 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(layout);
        }

        public void UpdateSummary(DateTime date, IList<BirthdayEvent> events, CultureInfo culture, bool russian)
        {
            SuspendLayout();
            layout.SuspendLayout();
            foreach (Control control in layout.Controls.Cast<Control>().ToArray())
                control.Dispose();
            layout.RowStyles.Clear();
            layout.RowCount = 0;

            var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            string day = date.ToString("d MMMM", culture);
            var title = new Label
            {
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(7, 0, 0, 0),
                Text = events.Count == 1 ? day : day + "  ·  " +
                    (russian ? "Дни рождения" : "Birthdays") + " (" + events.Count + ")"
            };
            var close = new CardButton
            {
                Text = "×",
                AccessibleName = russian ? "Закрыть напоминание" : "Dismiss reminder",
                Dock = DockStyle.Right,
                Width = ScalePixels(36)
            };
            close.Click += (sender, args) => dismiss();
            header.Controls.Add(title);
            header.Controls.Add(close);
            AddRow(header, 34);

            foreach (BirthdayEvent birthday in events.Take(3))
            {
                var color = Color.FromArgb(unchecked((int)0xff000000) | birthday.Universe.Color);
                var name = new Label
                {
                    Text = birthday.Character.Name,
                    AccessibleName = birthday.Character.Name + ", " + birthday.Universe.Name,
                    Dock = DockStyle.Fill,
                    AutoEllipsis = true,
                    Font = new Font(Font.FontFamily, 12, FontStyle.Bold),
                    Padding = new Padding(10, 0, 6, 0),
                    Margin = new Padding(0, 0, 0, 2),
                    TextAlign = ContentAlignment.MiddleLeft,
                    BackColor = color,
                    ForeColor = TextColor(color)
                };
                AddRow(name, 40);
            }

            if (events.Count > 3)
            {
                var more = new CardButton
                {
                    Text = (russian ? "Ещё " : "Show ") + (events.Count - 3) + (russian ? "" : " more"),
                    Dock = DockStyle.Fill
                };
                more.Click += (sender, args) => showList();
                AddRow(more, 32);
            }

            int height = layout.RowStyles.Cast<RowStyle>().Sum(row => (int)row.Height) + Padding.Vertical;
            ClientSize = new Size(ScalePixels(350), height);
            PlaceNearTaskbar();
            layout.ResumeLayout(true);
            ResumeLayout(true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= WindowStyleTopmost | WindowStyleToolWindow | WindowStyleNoActivate;
                return parameters;
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == MouseActivate)
            {
                message.Result = new IntPtr(DoNotActivate);
                return;
            }

            base.WndProc(ref message);
            if (message.Msg == SettingChanged || message.Msg == DisplayChanged)
                PlaceNearTaskbar();
        }

        private void PlaceNearTaskbar()
        {
            Screen monitor = Screen.PrimaryScreen;
            if (monitor == null)
                return;
            Rectangle bounds = monitor.Bounds;
            Rectangle work = monitor.WorkingArea;
            int gap = ScalePixels(10);
            bool taskbarOnLeft = work.Left - bounds.Left > bounds.Right - work.Right;
            bool taskbarOnTop = work.Top - bounds.Top > bounds.Bottom - work.Bottom;
            int left = taskbarOnLeft ? work.Left + gap : work.Right - Width - gap;
            int top = taskbarOnTop ? work.Top + gap : work.Bottom - Height - gap;
            Location = new Point(Math.Max(work.Left, left), Math.Max(work.Top, top));
        }

        private void AddRow(Control control, int height)
        {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePixels(height)));
            layout.Controls.Add(control, 0, row);
        }

        private int ScalePixels(int value)
        {
            using (Graphics graphics = CreateGraphics())
                return (int)Math.Round(value * graphics.DpiX / 96f);
        }

        private static Color TextColor(Color background)
        {
            double luminance = 0.2126 * LinearChannel(background.R)
                + 0.7152 * LinearChannel(background.G) + 0.0722 * LinearChannel(background.B);
            return luminance > 0.179 ? Color.Black : Color.White;
        }

        private static double LinearChannel(byte channel)
        {
            double srgb = channel / 255.0;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        private sealed class CardButton : Button
        {
            public CardButton()
            {
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                Margin = Padding.Empty;
            }
        }
    }
}
