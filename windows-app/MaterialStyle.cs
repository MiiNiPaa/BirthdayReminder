using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal static class MaterialStyle
    {
        public static readonly Color Canvas = Color.FromArgb(250, 247, 252);
        public static readonly Color Surface = Color.FromArgb(255, 251, 254);
        public static readonly Color Field = Color.FromArgb(241, 234, 249);
        public static readonly Color Primary = Color.FromArgb(101, 55, 156);
        public static readonly Color Outline = Color.FromArgb(202, 190, 212);

        public static void PaintShape(Graphics graphics, Rectangle bounds, int radius, Color fill, Color stroke, float strokeWidth = 1)
        {
            if (bounds.Width < 2 || bounds.Height < 2)
                return;
            float diameter = Math.Min(Math.Min(bounds.Width, bounds.Height), radius * 2 * graphics.DpiX / 96);
            RectangleF edge = RectangleF.Inflate(bounds, -0.5f, -0.5f);
            using (var shape = new GraphicsPath())
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(stroke, strokeWidth))
            {
                diameter = Math.Min(diameter, Math.Min(edge.Width, edge.Height));
                shape.AddArc(edge.Left, edge.Top, diameter, diameter, 180, 90);
                shape.AddArc(edge.Right - diameter, edge.Top, diameter, diameter, 270, 90);
                shape.AddArc(edge.Right - diameter, edge.Bottom - diameter, diameter, diameter, 0, 90);
                shape.AddArc(edge.Left, edge.Bottom - diameter, diameter, diameter, 90, 90);
                shape.CloseFigure();
                SmoothingMode smoothing = graphics.SmoothingMode;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.FillPath(brush, shape);
                if (stroke.A != 0)
                    graphics.DrawPath(pen, shape);
                graphics.SmoothingMode = smoothing;
            }
        }

        public static Color Mix(Color background, Color overlay, int percent)
        {
            int remainder = 100 - percent;
            return Color.FromArgb(
                (background.R * remainder + overlay.R * percent) / 100,
                (background.G * remainder + overlay.G * percent) / 100,
                (background.B * remainder + overlay.B * percent) / 100);
        }

        public static void StyleComboBox(ComboBox box)
        {
            box.FlatStyle = FlatStyle.Flat;
            box.BackColor = Field;
            box.DrawMode = DrawMode.OwnerDrawFixed;
            box.ItemHeight = box.Font.Height + 6;
            box.FontChanged += (sender, args) => box.ItemHeight = box.Font.Height + 6;
            box.DrawItem += DrawComboItem;
        }

        private static void DrawComboItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0)
                return;
            var box = (ComboBox)sender;
            bool isListItem = (e.State & DrawItemState.ComboBoxEdit) == 0;
            if (isListItem)
            {
                e.DrawBackground();
            }
            else
            {
                using (var fill = new SolidBrush(Field))
                    e.Graphics.FillRectangle(fill, e.Bounds);
            }
            var label = Rectangle.Inflate(e.Bounds, -4, 0);
            Color ink = isListItem ? e.ForeColor : box.Enabled ? box.ForeColor : SystemColors.GrayText;
            TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), e.Font,
                label, ink, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        }
    }

    internal sealed class MaterialSurface : Panel
    {
        public Color Fill { get; set; }
        public bool HighlightFocus { get; set; }

        public MaterialSurface()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            TabStop = false;
        }

        protected override void OnEnter(EventArgs e)
        {
            base.OnEnter(e);
            Invalidate();
        }

        protected override void OnLeave(EventArgs e)
        {
            base.OnLeave(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            bool highlighted = HighlightFocus && ContainsFocus;
            MaterialStyle.PaintShape(e.Graphics, ClientRectangle, 14, Fill,
                highlighted ? MaterialStyle.Primary : MaterialStyle.Outline, highlighted ? 2 : 1);
        }
    }

    internal sealed class MaterialButton : Button
    {
        private readonly bool primary;
        private bool hovered;
        private bool pressed;

        public MaterialButton(bool primary)
        {
            this.primary = primary;
            AutoSize = true;
            MinimumSize = new Size(96, 36);
            Padding = new Padding(14, 0, 14, 0);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            pressed = e.Button == MouseButtons.Left;
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
            {
                pressed = false;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var background = new SolidBrush(Parent == null ? BackColor : Parent.BackColor))
                e.Graphics.FillRectangle(background, ClientRectangle);

            Color fill = primary ? MaterialStyle.Primary : MaterialStyle.Surface;
            Color ink = primary ? Color.White : MaterialStyle.Primary;
            if (hovered)
                fill = MaterialStyle.Mix(fill, ink, pressed ? 18 : 9);
            if (!Enabled)
            {
                fill = MaterialStyle.Field;
                ink = SystemColors.GrayText;
            }

            bool showFocus = Focused && ShowFocusCues;
            Color stroke = primary ? Color.Transparent : MaterialStyle.Outline;
            MaterialStyle.PaintShape(e.Graphics, Rectangle.Inflate(ClientRectangle, -2, -2), 22, fill, stroke);
            if (showFocus)
                MaterialStyle.PaintShape(e.Graphics, Rectangle.Inflate(ClientRectangle, -1, -1), 22,
                    Color.Transparent, MaterialStyle.Primary, 2);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ink, TextFormatFlags.HorizontalCenter
                | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                | TextFormatFlags.PreserveGraphicsClipping);
        }
    }
}
