using System.Drawing;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private static readonly int[] BirthdayColumnPercentages = { 40, 30 };
        private readonly TabPage todayTab = new TabPage();
        private readonly Label todayDate = new Label();
        private readonly Label todaySummary = new Label();
        private readonly Label upcomingHeading = new Label();
        private readonly Label recentHeading = new Label();
        private readonly Label upcomingEmpty = new Label();
        private readonly Label recentEmpty = new Label();
        private readonly Button todayAction = new MaterialButton(true);
        private readonly Button dismissFromMain = new MaterialButton(false);
        private readonly ListView todayList = new BufferedListView();
        private readonly ListView upcomingList = new BufferedListView();
        private readonly ListView recentList = new BufferedListView();

        private void BuildTodayLayout()
        {
            todayTab.BackColor = MaterialStyle.Canvas;
            var content = PageGrid(todayTab, 2);
            content.Padding = new Padding(16, 14, 16, 14);
            content.ColumnCount = 2;
            content.ColumnStyles[0].Width = 50;
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 57));

            var overviewCard = new MaterialSurface
            {
                Dock = DockStyle.Fill, Fill = MaterialStyle.Field,
                Margin = new Padding(0, 0, 0, 12), Padding = new Padding(16, 10, 16, 10)
            };
            var overview = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3,
                Margin = Padding.Empty, BackColor = overviewCard.Fill
            };
            overview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            overview.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            overview.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            overview.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            overview.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            overview.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            TextLabel(todayDate);
            todayDate.Font = new Font(Font.FontFamily, 19);
            todayDate.ForeColor = Ink;
            TextLabel(todaySummary);
            todaySummary.ForeColor = Muted;
            overview.Controls.Add(todayDate, 0, 0);
            overview.Controls.Add(todaySummary, 0, 1);
            overview.SetColumnSpan(todaySummary, 3);

            todayAction.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            todayAction.Click += (sender, args) =>
            {
                if (catalog.Universes.Count == 0)
                    Import();
                else
                    tabs.SelectedTab = catalogTab;
            };
            dismissFromMain.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            dismissFromMain.Visible = false;
            dismissFromMain.Click += (sender, args) => DismissCard();
            overview.Controls.Add(dismissFromMain, 1, 0);
            overview.Controls.Add(todayAction, 2, 0);

            StyleBirthdayList(todayList, overviewCard.Fill);
            overview.Controls.Add(todayList, 0, 2);
            overview.SetColumnSpan(todayList, 3);
            overviewCard.Controls.Add(overview);
            content.Controls.Add(overviewCard, 0, 0);
            content.SetColumnSpan(overviewCard, 2);

            MaterialSurface upcoming = BuildBirthdaySection(upcomingHeading, upcomingList, upcomingEmpty);
            upcoming.Margin = new Padding(0, 0, 6, 0);
            content.Controls.Add(upcoming, 0, 1);
            MaterialSurface recent = BuildBirthdaySection(recentHeading, recentList, recentEmpty);
            recent.Margin = new Padding(6, 0, 0, 0);
            content.Controls.Add(recent, 1, 1);
        }

        private MaterialSurface BuildBirthdaySection(Label heading, ListView list, Label empty)
        {
            var card = new MaterialSurface
            {
                Dock = DockStyle.Fill, Fill = MaterialStyle.Surface, Padding = new Padding(16, 10, 16, 10)
            };
            var content = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = card.Fill
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Heading(heading);
            content.Controls.Add(heading, 0, 0);
            TextLabel(empty);
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.ForeColor = Muted;
            StyleBirthdayList(list, card.Fill);
            var body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            body.Controls.Add(list);
            body.Controls.Add(empty);
            content.Controls.Add(body, 0, 1);
            card.Controls.Add(content);
            return card;
        }

        private void LocalizeToday()
        {
            todayTab.Text = todayList.AccessibleName = T("Today.Tab");
            dismissFromMain.Text = T("Today.DismissCard");
            upcomingHeading.Text = upcomingList.AccessibleName = T("Today.Upcoming", BirthdayListDays);
            recentHeading.Text = recentList.AccessibleName = T("Today.Recent", BirthdayListDays);
            upcomingEmpty.Text = recentEmpty.Text = T("Today.NoBirthdaysInPeriod");
            foreach (ListView list in new[] { todayList, upcomingList, recentList })
            {
                SetColumns(list, T("Common.Character"), T("Common.Universe"), T("Common.Date"));
                ResizeColumns(list, BirthdayColumnPercentages);
            }
        }

        private void StyleBirthdayList(ListView list, Color surface)
        {
            StyleMaterialList(list, surface, hasLeadingMarker: true);
            list.SizeChanged += (sender, args) => ResizeColumns(list, BirthdayColumnPercentages);
            list.Activation = ItemActivation.OneClick;
            list.ItemActivate += (sender, args) =>
            {
                if (list.SelectedItems.Count == 1)
                    OpenCharacter((BirthdayEvent)list.SelectedItems[0].Tag);
            };
            list.DrawSubItem += (sender, args) =>
            {
                Color fillColor = args.Item.Selected ? MaterialStyle.Mix(surface, Accent, 16) : surface;
                using (var fill = new SolidBrush(fillColor))
                    args.Graphics.FillRectangle(fill, args.Bounds);
                int inset = 5;
                if (args.ColumnIndex == 0)
                {
                    inset = list.Font.Height;
                    int size = list.Font.Height / 2;
                    var birthday = (BirthdayEvent)args.Item.Tag;
                    var marker = new Rectangle(args.Bounds.Left + 3, args.Bounds.Top + (args.Bounds.Height - size) / 2, size, size);
                    MaterialStyle.PaintShape(args.Graphics, marker, 8, UniverseColors.Background(birthday.Universe), Muted);
                }
                DrawListCell(args.Graphics, args.SubItem.Text, list.Font, args.Bounds, inset,
                    args.ColumnIndex == 0 ? Ink : Muted);
            };
        }
    }
}
