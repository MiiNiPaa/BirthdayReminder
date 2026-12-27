using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class DesktopCheck
{
    private const string ReportName = "BirthdayReminder.DesktopCheck.log";
    private const string ReminderTitle = "Birthday Reminder Prototype";
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint RootWindow = 2;
    private const int Show = 5;

    [STAThread]
    private static int Main()
    {
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        string prototypePath = Path.Combine(directory, "BirthdayReminder.Prototype.exe");
        using (var report = new StreamWriter(Path.Combine(directory, ReportName)) { AutoFlush = true })
        using (var window = new Form { Text = "Birthday reminder verification", WindowState = FormWindowState.Maximized })
        {
            int exitCode = 1;
            var editor = new TextBox { Text = "Focus verification", Dock = DockStyle.Top };
            window.Controls.Add(editor);
            window.Shown += async (sender, args) =>
            {
                try
                {
                    await Run(window, editor, prototypePath, report);
                    report.WriteLine("PASS");
                    exitCode = 0;
                }
                catch (Exception error)
                {
                    report.WriteLine("FAIL: " + error.Message);
                }
                finally
                {
                    window.Close();
                }
            };
            Application.Run(window);
            return exitCode;
        }
    }

    private static async Task Run(Form window, TextBox editor, string prototypePath, TextWriter report)
    {
        object build = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", "unknown");
        report.WriteLine("Windows build: {0}", build);
        Require(File.Exists(prototypePath), "Place the prototype executable next to this checker.");
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        Require(taskbar != IntPtr.Zero && IsWindowVisible(taskbar), "Run in a signed-in desktop with a visible Explorer taskbar.");
        Require(FindWindow(null, ReminderTitle) == IntPtr.Zero, "Close the existing reminder before starting the check.");

        await PrepareFocusedEditor(window, editor, report);

        int focusLosses = 0;
        editor.LostFocus += (sender, args) => focusLosses++;
        Rectangle initialWorkArea = Screen.PrimaryScreen.WorkingArea;
        Rectangle initialWindow = BoundsOf(window.Handle);
        report.WriteLine("Before: work area {0}, maximized window {1}.", initialWorkArea, initialWindow);

        Action checkState = () =>
        {
            Require(EditorHasFocus(window, editor) && focusLosses == 0,
                "The test editor lost foreground or keyboard focus.");
            Require(Screen.PrimaryScreen.WorkingArea == initialWorkArea && BoundsOf(window.Handle) == initialWindow,
                "The work area or the maximized window changed.");
        };

        using (Process prototype = Process.Start(new ProcessStartInfo(prototypePath) { UseShellExecute = false }))
        {
            try
            {
                IntPtr card = IntPtr.Zero;
                for (int attempt = 0; attempt < 60; attempt++)
                {
                    card = FindWindow(null, ReminderTitle);
                    if (BelongsTo(card, prototype) && IsWindowVisible(card))
                    {
                        break;
                    }
                    await Task.Delay(50);
                }
                Require(BelongsTo(card, prototype) && IsWindowVisible(card), "The reminder did not appear.");
                checkState();
                Rectangle cardBounds = BoundsOf(card);
                Rectangle taskbarBounds = Rectangle.Intersect(BoundsOf(taskbar), Screen.PrimaryScreen.Bounds);
                Require(initialWorkArea.Contains(cardBounds) && IsBeside(cardBounds, taskbarBounds),
                    "The reminder is outside the work area or away from the taskbar. Check with taskbar auto-hide off.");
                report.WriteLine("Shown: card {0}, taskbar {1}. Work area, maximized window and focus unchanged.",
                    cardBounds, taskbarBounds);

                var holdTime = Stopwatch.StartNew();
                while (holdTime.Elapsed < TimeSpan.FromSeconds(15))
                {
                    await Task.Delay(100);
                    Require(IsWindowVisible(card) && BoundsOf(card) == cardBounds, "The reminder disappeared or moved before dismissal.");
                    checkState();
                }
                report.WriteLine("Still visible beside the taskbar after 15 seconds.");

                await ClickClose(cardBounds, prototype, checkState);
                checkState();
                report.WriteLine("Closed by a mouse click. Work area, maximized window and focus unchanged.");
            }
            finally
            {
                if (!prototype.HasExited)
                {
                    prototype.Kill();
                }
            }
        }
    }

    private static async Task PrepareFocusedEditor(Form window, TextBox editor, TextWriter report)
    {
        window.Activate();
        editor.Focus();
        await Task.Delay(300);
        if (EditorHasFocus(window, editor))
        {
            return;
        }

        // A background runner may need an ordinary click to activate its test window.
        // This happens before the prototype is launched or focus loss is measured.
        report.WriteLine("Direct activation did not focus the test editor. Activating the test window before starting the test.");
        if (!IsWindowVisible(window.Handle))
        {
            ShowWindow(window.Handle, Show);
        }
        window.TopMost = true;
        var windowPoint = window.PointToScreen(new Point(window.ClientSize.Width / 2, window.ClientSize.Height / 2));
        Point previousCursor = Cursor.Position;
        try
        {
            IntPtr hit = WindowFromPoint(windowPoint);
            IntPtr hitRoot = GetAncestor(hit, RootWindow);
            report.WriteLine("Setup: window {0}, foreground {1}, bounds {2}, input point {3}, hit {4}, root {5}, visible {6}.",
                window.Handle, GetForegroundWindow(), BoundsOf(window.Handle), windowPoint, hit, hitRoot, IsWindowVisible(window.Handle));
            Require(hitRoot == window.Handle, "The test window is not the input target at its center.");
            Cursor.Position = windowPoint;
            Require(Cursor.Position == windowPoint && GetAncestor(WindowFromPoint(windowPoint), RootWindow) == window.Handle,
                "The cursor is outside the test window.");
            SendMouseClick();
            for (int attempt = 0; attempt < 40 && GetForegroundWindow() != window.Handle; attempt++)
            {
                await Task.Delay(50);
            }
            editor.Focus();
        }
        finally
        {
            window.TopMost = false;
            if (Cursor.Position == windowPoint)
            {
                Cursor.Position = previousCursor;
            }
        }
        Require(EditorHasFocus(window, editor), "The checker could not get foreground and keyboard focus after clicking its window.");
    }

    private static bool EditorHasFocus(Form window, TextBox editor)
    {
        return GetForegroundWindow() == window.Handle && GetFocus() == editor.Handle;
    }

    private static bool IsBeside(Rectangle card, Rectangle taskbar)
    {
        const int maximumGap = 24;
        if (taskbar.Width == 0 || taskbar.Height == 0)
        {
            return false;
        }

        bool shareColumns = card.Left < taskbar.Right && taskbar.Left < card.Right;
        bool shareRows = card.Top < taskbar.Bottom && taskbar.Top < card.Bottom;
        int verticalGap = Math.Min(Math.Abs(card.Bottom - taskbar.Top), Math.Abs(card.Top - taskbar.Bottom));
        int horizontalGap = Math.Min(Math.Abs(card.Right - taskbar.Left), Math.Abs(card.Left - taskbar.Right));
        return !card.IntersectsWith(taskbar) &&
            ((shareColumns && verticalGap <= maximumGap) || (shareRows && horizontalGap <= maximumGap));
    }

    private static async Task ClickClose(Rectangle card, Process prototype, Action checkState)
    {
        // The prototype has a 40-unit close button with an 8-unit right inset.
        var close = new Point(card.Right - card.Width * 28 / 304, card.Top + card.Height / 2);
        Require(BelongsTo(WindowFromPoint(close), prototype), "Another window covers the close button.");
        Point previousCursor = Cursor.Position;
        try
        {
            Cursor.Position = close;
            checkState();
            Require(Cursor.Position == close && BelongsTo(WindowFromPoint(close), prototype),
                "The cursor is outside the prototype.");
            SendMouseClick();
            for (int attempt = 0; attempt < 60 && !prototype.HasExited; attempt++)
            {
                await Task.Delay(50);
            }
            Require(prototype.HasExited && prototype.ExitCode == 0, "The close button did not dismiss the reminder.");
        }
        finally
        {
            if (Cursor.Position == close)
            {
                Cursor.Position = previousCursor;
            }
        }
    }

    private static void SendMouseClick()
    {
        var click = new[]
        {
            new Input { Mouse = new MouseInput { Flags = MouseLeftDown } },
            new Input { Mouse = new MouseInput { Flags = MouseLeftUp } }
        };
        uint sent = SendInput((uint)click.Length, click, Marshal.SizeOf(typeof(Input)));
        Require(sent == click.Length, "Windows rejected the click.");
    }

    private static bool BelongsTo(IntPtr window, Process process)
    {
        uint processId;
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out processId) != 0 && processId == process.Id;
    }

    private static Rectangle BoundsOf(IntPtr window)
    {
        NativeRect bounds;
        Require(GetWindowRect(window, out bounds), "Could not read window bounds.");
        return Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
    }

    private static void Require(bool condition, string error)
    {
        if (!condition)
        {
            throw new InvalidOperationException(error);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public UIntPtr Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string windowName);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
}
