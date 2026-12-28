using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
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
        private const int DpiChangedMessage = 0x02e0;
        private const uint NoZOrder = 0x0004;
        private const uint NoActivate = 0x0010;
        private static readonly IntPtr PerMonitorV2 = new IntPtr(-4);
        private static readonly IntPtr PerMonitorV1 = new IntPtr(-3);
        private static readonly Color DefaultCardBackground = Color.FromArgb(239, 234, 245);

        private readonly TableLayoutPanel layout;
        private readonly Timer placementTimer;
        private readonly Action dismiss;
        private readonly Action showList;
        private readonly Action<BirthdayEvent> showCharacter;
        private IList<BirthdayEvent> events;
        private UiLocale ui = UiLocale.BuiltIn;
        private DateTime date;
        private bool placementQueued;
        private int layoutDpi;
        private Font baseFont, nameFont;
        private Size preferredCardSize;

        public ReminderCard(Action dismiss, Action showList, Action<BirthdayEvent> showCharacter)
        {
            this.dismiss = dismiss;
            this.showList = showList;
            this.showCharacter = showCharacter;
            Text = ui.Text("Card.WindowTitle", ui.Text("App.Name"));
            StartPosition = FormStartPosition.Manual;
            Location = Point.Empty;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = DefaultCardBackground;
            ForeColor = UniverseColors.TextOn(BackColor);
            layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 0 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(layout);
            // Explorer can finish moving the taskbar after its settings notification.
            placementTimer = new Timer { Interval = 400 };
            placementTimer.Tick += (sender, args) => PlaceNearTaskbar();
        }

        public void UpdateSummary(DateTime date, IList<BirthdayEvent> events, UiLocale locale)
        {
            this.date = date;
            this.events = events;
            UpdateLocale(locale);
        }

        public void UpdateLocale(UiLocale locale)
        {
            ui = locale;
            Text = ui.Text("Card.WindowTitle", ui.Text("App.Name"));
            PlaceNearTaskbar(rebuild: true);
        }

        private void RebuildSummary(int dpi)
        {
            SuspendLayout();
            layout.SuspendLayout();
            foreach (Control control in layout.Controls.Cast<Control>().ToArray())
                control.Dispose();
            layout.RowStyles.Clear();
            layout.RowCount = 0;
            BackColor = events.Count == 0 ? DefaultCardBackground : UniverseColors.Background(events[0].Universe);
            ForeColor = UniverseColors.TextOn(BackColor);

            if (layoutDpi != dpi)
            {
                layoutDpi = dpi;
                Font oldBaseFont = baseFont;
                Font oldNameFont = nameFont;
                baseFont = new Font("Segoe UI", 10 * dpi / 72f, GraphicsUnit.Pixel);
                nameFont = new Font("Segoe UI", 12 * dpi / 72f, FontStyle.Bold, GraphicsUnit.Pixel);
                Font = baseFont;
                Padding = new Padding(ScalePixels(5));
                if (oldBaseFont != null)
                    oldBaseFont.Dispose();
                if (oldNameFont != null)
                    oldNameFont.Dispose();
            }

            var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            string day = ui.Text("Birthday.MonthDay", date);
            var title = new Label
            {
                Dock = DockStyle.Fill,
                Cursor = Cursors.Hand,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(ScalePixels(7), 0, 0, 0),
                Text = events.Count == 1 ? day : ui.Text("Card.Header", day, events.Count)
            };
            title.Click += (sender, args) => showList();
            var close = new CardButton
            {
                Text = "×",
                AccessibleName = ui.Text("Card.Dismiss"),
                Dock = DockStyle.Right,
                Width = ScalePixels(36)
            };
            close.Click += (sender, args) => dismiss();
            header.Controls.Add(title);
            header.Controls.Add(close);
            AddRow(header, 34);

            foreach (BirthdayEvent birthday in events.Take(3))
            {
                Color color = UniverseColors.Background(birthday.Universe);
                var name = new Label
                {
                    Text = birthday.Character.Name,
                    AccessibleName = ui.Text("Card.CharacterAndUniverse", birthday.Character.Name, birthday.Universe.Name),
                    Dock = DockStyle.Fill,
                    Cursor = Cursors.Hand,
                    AutoEllipsis = true,
                    Font = nameFont,
                    Padding = new Padding(ScalePixels(10), 0, ScalePixels(6), 0),
                    Margin = new Padding(0, 0, 0, ScalePixels(2)),
                    TextAlign = ContentAlignment.MiddleLeft,
                    BackColor = color,
                    ForeColor = UniverseColors.TextOn(color)
                };
                name.Click += (sender, args) => showCharacter(birthday);
                AddRow(name, 40);
            }

            if (events.Count > 3)
            {
                var more = new CardButton
                {
                    Text = ui.Text("Card.More", events.Count - 3),
                    Dock = DockStyle.Fill
                };
                more.Click += (sender, args) => showList();
                AddRow(more, 32);
            }

            preferredCardSize = new Size(ScalePixels(350),
                layout.RowStyles.Cast<RowStyle>().Sum(row => (int)row.Height) + Padding.Vertical);
            layout.ResumeLayout(true);
            ResumeLayout(true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void CreateHandle()
        {
            IntPtr previous = BeginPerMonitorDpi();
            try { base.CreateHandle(); }
            finally { RestoreDpiContext(previous); }
        }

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

            if (message.Msg == DpiChangedMessage)
            {
                // Re-anchor on the primary monitor instead of accepting Windows' suggested rectangle.
                QueuePlacement();
                message.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref message);
            if (message.Msg == SettingChanged || message.Msg == DisplayChanged)
                QueuePlacement();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (placementTimer != null && !Disposing && !IsDisposed)
                placementTimer.Enabled = Visible;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && placementTimer != null)
                placementTimer.Stop();
            base.Dispose(disposing);
            if (disposing)
            {
                if (placementTimer != null)
                    placementTimer.Dispose();
                if (baseFont != null)
                    baseFont.Dispose();
                if (nameFont != null)
                    nameFont.Dispose();
            }
        }

        private void QueuePlacement()
        {
            if (placementQueued || !IsHandleCreated || Disposing || IsDisposed)
                return;
            placementQueued = true;
            BeginInvoke(new Action(() =>
            {
                placementQueued = false;
                PlaceNearTaskbar();
            }));
        }

        private void PlaceNearTaskbar(bool rebuild = false)
        {
            if (events == null || Disposing || IsDisposed)
                return;

            IntPtr previous = BeginPerMonitorDpi();
            try
            {
                IntPtr window = Handle;
                int dpi = previous == IntPtr.Zero ? 0 : GetDpiForWindow(window);
                if (dpi <= 0)
                {
                    using (Graphics graphics = CreateGraphics())
                        dpi = (int)Math.Round(graphics.DpiX);
                }
                if (rebuild || layoutDpi != dpi)
                    RebuildSummary(dpi);

                CardPlacement placement;
                if (!CardPlacement.TryGetForPrimaryMonitor(out placement))
                    return;

                Rectangle target = placement.Fit(preferredCardSize, ScalePixels(10));
                bool scroll = target.Height < preferredCardSize.Height;
                if (layout.AutoScroll != scroll)
                    layout.AutoScroll = scroll;
                Size scrollSize = scroll ? new Size(0, preferredCardSize.Height - Padding.Vertical) : Size.Empty;
                if (layout.AutoScrollMinSize != scrollSize)
                    layout.AutoScrollMinSize = scrollSize;
                if (Bounds != target)
                    SetWindowPos(window, IntPtr.Zero, target.X, target.Y, target.Width, target.Height, NoZOrder | NoActivate);
            }
            finally
            {
                RestoreDpiContext(previous);
            }
        }

        private void AddRow(Control control, int height)
        {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePixels(height)));
            layout.Controls.Add(control, 0, row);
        }

        private int ScalePixels(int value)
        {
            return (int)Math.Round(value * layoutDpi / 96f);
        }

        private static IntPtr BeginPerMonitorDpi()
        {
            try
            {
                IntPtr previous = SetThreadDpiAwarenessContext(PerMonitorV2);
                return previous != IntPtr.Zero ? previous : SetThreadDpiAwarenessContext(PerMonitorV1);
            }
            catch (EntryPointNotFoundException)
            {
                return IntPtr.Zero;
            }
        }

        private static void RestoreDpiContext(IntPtr previous)
        {
            if (previous != IntPtr.Zero)
                SetThreadDpiAwarenessContext(previous);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        [DllImport("user32.dll")]
        private static extern int GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        private sealed class CardButton : Button
        {
            public CardButton()
            {
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                UseVisualStyleBackColor = false;
                Margin = Padding.Empty;
            }
        }
    }
}
