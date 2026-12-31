using System;
using System.Drawing;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private static readonly Color Ink = Color.FromArgb(42, 32, 56);
        private static readonly Color Muted = Color.FromArgb(93, 81, 109);
        private static readonly Color Accent = MaterialStyle.Primary;
        private static readonly Color Border = Color.FromArgb(224, 214, 236);
        private readonly TabControl tabs = new TabControl();
        private readonly TabPage catalogTab = new TabPage();
        private readonly Label brand = new Label();
        private readonly Button diagnosticNotice = new Button();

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
            diagnosticNotice.Click += (sender, args) =>
            {
                tabs.SelectedTab = settingsTab;
                settingsTab.ScrollControlIntoView(diagnostics);
            };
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

        private void LocalizeControls()
        {
            Text = brand.Text = T("App.Name");
            catalogTab.Text = T("Catalog.Tab");
            diagnosticNotice.Text = T("Diagnostics.Button");
            LocalizeToday();
            LocalizeCatalog();
            LocalizeSettings();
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

        private void StyleMaterialList(ListView list, Color surface, bool hasLeadingMarker = false)
        {
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.BorderStyle = BorderStyle.None;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.BackColor = surface;
            list.Font = new Font(Font.FontFamily, 11);
            list.ShowItemToolTips = true;
            list.OwnerDraw = true;
            list.DrawColumnHeader += (sender, args) =>
            {
                using (var fill = new SolidBrush(surface))
                    args.Graphics.FillRectangle(fill, args.Bounds);
                int inset = hasLeadingMarker && args.ColumnIndex == 0 ? list.Font.Height : 5;
                DrawListCell(args.Graphics, args.Header.Text, args.Font, args.Bounds, inset, Muted);
                using (var line = new Pen(MaterialStyle.Outline))
                    args.Graphics.DrawLine(line, args.Bounds.Left, args.Bounds.Bottom - 1, args.Bounds.Right, args.Bounds.Bottom - 1);
            };
        }

        private static void DrawListCell(Graphics graphics, string text, Font font, Rectangle bounds, int inset, Color ink)
        {
            bounds.X += inset;
            bounds.Width -= inset + 4;
            if (bounds.Width > 0)
                TextRenderer.DrawText(graphics, text, font, bounds, ink, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
        }

        private static void SetColumns(ListView list, params string[] headers)
        {
            list.Columns.Clear();
            foreach (string title in headers)
                list.Columns.Add(title);
        }

        private static void ResizeColumns(ListView list, int[] leadingColumnPercentages)
        {
            if (list.Columns.Count != leadingColumnPercentages.Length + 1)
                return;
            int width = Math.Max(250, list.ClientSize.Width);
            int remaining = width;
            for (int i = 0; i < leadingColumnPercentages.Length; i++)
            {
                int columnWidth = width * leadingColumnPercentages[i] / 100;
                list.Columns[i].Width = columnWidth;
                remaining -= columnWidth;
            }
            list.Columns[list.Columns.Count - 1].Width = remaining;
        }

    }

    internal sealed class BufferedListView : ListView
    {
        public BufferedListView()
        {
            DoubleBuffered = true;
        }
    }
}
