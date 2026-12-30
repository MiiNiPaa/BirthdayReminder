using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed class CatalogTreeNode : TreeNode
    {
        public readonly Universe Universe;
        public readonly CatalogEntry Series;
        public readonly Character Character;
        public readonly Tuple<string, string, string> Key;
        public bool IsChecked;
        public string Mark;

        public CatalogTreeNode(Universe universe, CatalogEntry series = null, Character character = null)
            : base(character != null ? character.Name : series != null ? series.Name : universe.Name)
        {
            Universe = universe;
            Series = series;
            Character = character;
            Key = Tuple.Create(universe.Id, series == null ? null : series.Id, character == null ? null : character.Id);
            ToolTipText = Text;
        }

        public bool IsSeries { get { return Series != null && Character == null; } }
        public bool HasCheckbox { get { return Character == null; } }
    }

    internal sealed class CatalogTree : TreeView
    {
        private const int NoHorizontalScroll = 0x8000;
        private const int LeftButtonDown = 0x0201;
        private const int LeftButtonDoubleClick = 0x0203;
        private const string Checkmark = "✓";
        private Font boldFont;

        public event Action<CatalogTreeNode> CheckToggled;

        public CatalogTree()
        {
            Dock = DockStyle.Fill;
            DrawMode = TreeViewDrawMode.OwnerDrawAll;
            FullRowSelect = true;
            ShowLines = false;
            ShowNodeToolTips = true;
            HideSelection = false;
            BackColor = MaterialStyle.Surface;
            BorderStyle = BorderStyle.None;
            SetRowMetrics();
        }

        public IEnumerable<CatalogTreeNode> Rows
        {
            get { return RowsOf(Nodes); }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.Style |= NoHorizontalScroll;
                return parameters;
            }
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            SetRowMetrics();
        }

        private void SetRowMetrics()
        {
            if (boldFont != null)
                boldFont.Dispose();
            boldFont = new Font(Font, FontStyle.Bold);
            ItemHeight = Font.Height * 7 / 4;
            Indent = Math.Max(20, Font.Height * 3 / 2);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && boldFont != null)
                boldFont.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnDrawNode(DrawTreeNodeEventArgs e)
        {
            var node = (CatalogTreeNode)e.Node;
            Rectangle row = new Rectangle(0, e.Bounds.Top, ClientSize.Width, e.Bounds.Height);
            Color background = UniverseColors.Background(node.Universe);
            Color ink = UniverseColors.TextOn(background);
            using (var fill = new SolidBrush(background))
            using (var pen = new Pen(ink, 1.25f))
            {
                e.Graphics.FillRectangle(fill, row);
                if (node == SelectedNode)
                {
                    Color selection = MaterialStyle.Mix(background, ink, 13);
                    MaterialStyle.PaintShape(e.Graphics, Rectangle.Inflate(row, -4, -1), 8, selection, ink);
                    ink = UniverseColors.TextOn(selection);
                    pen.Color = ink;
                }
                if (node.Nodes.Count != 0)
                    DrawExpander(e.Graphics, pen, ExpanderBounds(node, row), node.IsExpanded);
                if (node.HasCheckbox)
                    DrawCheckbox(e.Graphics, pen, CheckboxBounds(node, row), node.IsChecked);
            }

            int left = LeftOf(node);
            int textLeft = left + (node.HasCheckbox ? 2 * Lane + 4 : Lane + 9);
            TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;
            if (!string.IsNullOrEmpty(node.Mark))
            {
                var mark = new Rectangle(left, row.Top, Lane + 7, row.Height);
                DrawMark(e.Graphics, node.Mark, mark, ink);
            }
            if (textLeft + 2 < row.Width)
            {
                var label = Rectangle.FromLTRB(textLeft, row.Top, row.Right - 2, row.Bottom);
                TextRenderer.DrawText(e.Graphics, node.Text, node.Character == null && node.Series == null ? boldFont : Font,
                    label, ink, flags);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            var node = SelectedNode as CatalogTreeNode;
            if (e.KeyCode == Keys.Space && node != null && node.HasCheckbox)
            {
                ToggleCheck(node);
                e.SuppressKeyPress = true;
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == LeftButtonDown || message.Msg == LeftButtonDoubleClick)
            {
                int packed = unchecked((int)message.LParam.ToInt64());
                var point = new Point((short)packed, (short)(packed >> 16));
                CatalogTreeNode node = RowAt(point.Y);
                if (node != null)
                {
                    Focus();
                    bool expander = node.Nodes.Count != 0 && ExpanderBounds(node, node.Bounds).Contains(point);
                    bool checkbox = node.HasCheckbox && CheckboxBounds(node, node.Bounds).Contains(point);
                    if (expander || checkbox)
                    {
                        if (message.Msg == LeftButtonDown)
                        {
                            if (expander)
                            {
                                if (node.IsExpanded && SelectedNode != null && IsBelow(SelectedNode, node))
                                    SelectedNode = node;
                                node.Toggle();
                            }
                            else
                            {
                                ToggleCheck(node);
                            }
                        }
                    }
                    else
                    {
                        SelectedNode = node;
                        if (message.Msg == LeftButtonDoubleClick && node.Nodes.Count != 0)
                            node.Toggle();
                    }
                    return;
                }
            }
            base.WndProc(ref message);
        }

        private void ToggleCheck(CatalogTreeNode node)
        {
            Action<CatalogTreeNode> handlers = CheckToggled;
            if (handlers != null)
                handlers(node);
        }

        private CatalogTreeNode RowAt(int y)
        {
            for (TreeNode node = TopNode; node != null; node = node.NextVisibleNode)
            {
                Rectangle bounds = node.Bounds;
                if (y < bounds.Top)
                    break;
                if (y < bounds.Bottom)
                    return (CatalogTreeNode)node;
            }
            return null;
        }

        private int Lane { get { return Math.Max(19, ItemHeight - 4); } }
        private int LeftOf(TreeNode node) { return 9 + node.Level * Indent; }

        private Rectangle ExpanderBounds(TreeNode node, Rectangle row)
        {
            return new Rectangle(LeftOf(node), row.Top, Lane, row.Height);
        }

        private Rectangle CheckboxBounds(TreeNode node, Rectangle row)
        {
            return new Rectangle(LeftOf(node) + Lane, row.Top, Lane, row.Height);
        }

        private static void DrawExpander(Graphics graphics, Pen pen, Rectangle bounds, bool expanded)
        {
            int x = bounds.Left + bounds.Width / 2;
            int y = bounds.Top + bounds.Height / 2;
            int radius = Math.Max(3, bounds.Width / 5);
            int depth = Math.Max(2, radius / 2);
            Point[] points = expanded
                ? new[] { new Point(x - radius, y - depth), new Point(x, y + depth), new Point(x + radius, y - depth) }
                : new[] { new Point(x - depth, y - radius), new Point(x + depth, y), new Point(x - depth, y + radius) };
            graphics.DrawLines(pen, points);
        }

        private void DrawCheckbox(Graphics graphics, Pen pen, Rectangle bounds, bool isChecked)
        {
            int size = Math.Max(14, bounds.Width * 2 / 3);
            int left = bounds.Left + (bounds.Width - size) / 2;
            int top = bounds.Top + (bounds.Height - size) / 2;
            MaterialStyle.PaintShape(graphics, new Rectangle(left, top, size, size), 3,
                isChecked ? pen.Color : Color.Transparent, pen.Color, pen.Width);
            if (isChecked)
                DrawMark(graphics, Checkmark, bounds, UniverseColors.TextOn(pen.Color));
        }

        private void DrawMark(Graphics graphics, string mark, Rectangle bounds, Color ink)
        {
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
                | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
            TextRenderer.DrawText(graphics, mark, boldFont, bounds, ink, flags);
        }

        private static bool IsBelow(TreeNode node, TreeNode parent)
        {
            for (TreeNode current = node.Parent; current != null; current = current.Parent)
            {
                if (current == parent)
                    return true;
            }
            return false;
        }

        private static IEnumerable<CatalogTreeNode> RowsOf(TreeNodeCollection children)
        {
            foreach (CatalogTreeNode node in children)
            {
                yield return node;
                foreach (CatalogTreeNode child in RowsOf(node.Nodes))
                    yield return child;
            }
        }
    }
}
