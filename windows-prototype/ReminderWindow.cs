using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class ReminderWindow : Form
{
    private const int WindowStyleTopmost = 0x00000008;
    private const int WindowStyleToolWindow = 0x00000080;
    private const int WindowStyleNoActivate = 0x08000000;
    private const int MouseActivate = 0x0021;
    private const int DoNotActivate = 3;
    private const int SettingChanged = 0x001A;
    private const int DisplayChanged = 0x007E;
    private const int EdgeGap = 10;

    public ReminderWindow()
    {
        Text = "Birthday Reminder Prototype";
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        ClientSize = new Size(304, 56);
        Padding = new Padding(16, 8, 8, 8);
        BackColor = Color.FromArgb(22, 99, 90);
        ForeColor = Color.White;

        var name = new Label
        {
            Text = "Мира Вейл",
            Font = new Font("Segoe UI", 15, FontStyle.Bold),
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var close = new CloseButton
        {
            Text = "×",
            AccessibleName = "Закрыть напоминание",
            Font = new Font("Segoe UI", 16),
            FlatStyle = FlatStyle.Flat,
            Dock = DockStyle.Right,
            Width = 40
        };
        close.FlatAppearance.BorderSize = 0;
        close.FlatAppearance.MouseOverBackColor = Color.FromArgb(17, 79, 72);
        close.FlatAppearance.MouseDownBackColor = Color.FromArgb(13, 65, 59);
        close.Click += (sender, args) => Close();

        Controls.Add(name);
        Controls.Add(close);
        PlaceNearTaskbar();
    }

    protected override bool ShowWithoutActivation
    {
        get { return true; }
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
            // Deliver the click while keeping the current foreground window active.
            message.Result = new IntPtr(DoNotActivate);
            return;
        }

        base.WndProc(ref message);

        if (message.Msg == SettingChanged || message.Msg == DisplayChanged)
        {
            PlaceNearTaskbar();
        }
    }

    private void PlaceNearTaskbar()
    {
        Screen monitor = Screen.PrimaryScreen;
        Rectangle bounds = monitor.Bounds;
        Rectangle workArea = monitor.WorkingArea;

        // Infer the primary taskbar's edge from the space reserved by the shell.
        bool useLeft = workArea.Left - bounds.Left > bounds.Right - workArea.Right;
        bool useTop = workArea.Top - bounds.Top > bounds.Bottom - workArea.Bottom;
        int left = useLeft ? workArea.Left + EdgeGap : workArea.Right - Width - EdgeGap;
        int top = useTop ? workArea.Top + EdgeGap : workArea.Bottom - Height - EdgeGap;

        Location = new Point(Math.Max(workArea.Left, left), Math.Max(workArea.Top, top));
    }

    private sealed class CloseButton : Button
    {
        public CloseButton()
        {
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }
    }

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new ReminderWindow());
    }
}
