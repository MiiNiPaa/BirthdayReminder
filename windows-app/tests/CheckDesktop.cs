using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal static class CheckDesktop
    {
        public static void Run(AppPaths paths)
        {
            var settings = new AppSettings(paths.SettingsFile);
            settings.SetSeries("lucky-star", "manga", true);
            settings.Save();
            DateTime clock = new DateTime(2026, 7, 7, 8, 59, 0);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Exception failure = null;
            using (var app = new MainWindow(paths, () => clock))
            using (var editor = new Form { Text = "Birthday Reminder — Focus check", WindowState = FormWindowState.Maximized })
            {
                var field = new TextBox { Dock = DockStyle.Top, Text = "Focus check" };
                editor.Controls.Add(field);
                app.Show();
                editor.Shown += async (sender, args) =>
                {
                    try
                    {
                        editor.Activate();
                        field.Focus();
                        await Task.Delay(250);
                        Action verifyFocus = () => Verify(GetForegroundWindow() == editor.Handle && GetFocus() == field.Handle,
                            "The test editor does not have keyboard focus.");
                        verifyFocus();
                        int focusLosses = 0;
                        field.LostFocus += (control, change) => focusLosses++;
                        Rectangle work = Screen.PrimaryScreen.WorkingArea;
                        Rectangle editorBounds = BoundsOf(editor.Handle);
                        IntPtr taskbarHandle = FindWindow("Shell_TrayWnd", null);
                        Verify(taskbarHandle != IntPtr.Zero, "The Explorer taskbar is unavailable.");
                        Rectangle taskbar = Rectangle.Intersect(BoundsOf(taskbarHandle), Screen.PrimaryScreen.Bounds);
                        Verify(taskbar.Width > 0 && taskbar.Height > 0, "The taskbar is outside the primary screen.");

                        clock = clock.AddMinutes(1);
                        app.RefreshSchedule();
                        var card = Application.OpenForms.OfType<ReminderCard>().Single();
                        Rectangle cardBounds = BoundsOf(card.Handle);
                        bool horizontal = taskbar.Width > taskbar.Height;
                        int gap = horizontal
                            ? Math.Min(Math.Abs(taskbar.Top - cardBounds.Bottom), Math.Abs(cardBounds.Top - taskbar.Bottom))
                            : Math.Min(Math.Abs(taskbar.Left - cardBounds.Right), Math.Abs(cardBounds.Left - taskbar.Right));
                        Verify(work.Contains(cardBounds) && !taskbar.IntersectsWith(cardBounds) && gap <= 32,
                            "The card is outside the working area or away from the taskbar.");

                        Action verifyDesktop = () =>
                        {
                            verifyFocus();
                            Verify(focusLosses == 0, "The editor briefly lost focus.");
                            Verify(Screen.PrimaryScreen.WorkingArea == work && BoundsOf(editor.Handle) == editorBounds,
                                "The working area or maximized editor changed.");
                        };
                        Stopwatch duration = Stopwatch.StartNew();
                        do
                        {
                            verifyDesktop();
                            Verify(card.Visible && BoundsOf(card.Handle) == cardBounds, "The card moved or disappeared.");
                            await Task.Delay(100);
                        } while (duration.Elapsed < TimeSpan.FromSeconds(15));

                        Button close = card.Controls[0].Controls[0].Controls.OfType<Button>().Single(button => button.Text == "×");
                        Point click = close.PointToScreen(new Point(close.Width / 2, close.Height / 2));
                        IntPtr handle = card.Handle;
                        Point oldCursor = Cursor.Position;
                        try
                        {
                            Cursor.Position = click;
                            verifyDesktop();
                            Verify(Cursor.Position == click && GetAncestor(WindowFromPoint(click), 2) == handle,
                                "The reminder close button is covered by another window.");
                            SendClick();
                            for (int i = 0; i < 20 && !card.IsDisposed; i++)
                                await Task.Delay(50);
                            Verify(card.IsDisposed, "Clicking the close button did not dismiss the card.");
                            verifyDesktop();
                        }
                        finally
                        {
                            if (Cursor.Position == click)
                                Cursor.Position = oldCursor;
                        }
                        Console.WriteLine("PASS: working area, 15-second visibility and focus before and after mouse dismissal.");
                    }
                    catch (Exception error)
                    {
                        failure = error;
                    }
                    finally
                    {
                        editor.Close();
                    }
                };
                Application.Run(editor);
                app.ExitApplication();
            }
            if (failure != null)
                throw new InvalidOperationException("The interactive desktop check failed.", failure);
        }

        private static void SendClick()
        {
            var input = new[]
            {
                new Input { Mouse = new MouseInput { Flags = 0x0002 } },
                new Input { Mouse = new MouseInput { Flags = 0x0004 } }
            };
            Verify(SendInput((uint)input.Length, input, Marshal.SizeOf(typeof(Input))) == input.Length,
                "Windows did not deliver the click.");
        }

        private static Rectangle BoundsOf(IntPtr handle)
        {
            NativeRectangle rectangle;
            Verify(GetWindowRect(handle, out rectangle), "Could not read window bounds.");
            return Rectangle.FromLTRB(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
        }

        private static void Verify(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRectangle
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public MouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int X, Y;
            public uint Data, Flags, Time;
            public UIntPtr ExtraInfo;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern IntPtr GetFocus();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr handle, out NativeRectangle rectangle);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, Input[] inputs, int size);
    }
}
