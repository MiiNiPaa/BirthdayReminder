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
                        Rectangle taskbar = BoundsOf(taskbarHandle);
                        Rectangle monitor = Screen.PrimaryScreen.Bounds;
                        Verify(taskbar.Width > 0 && taskbar.Height > 0, "Could not measure the taskbar.");

                        clock = clock.AddMinutes(1);
                        app.RefreshSchedule();
                        var card = Application.OpenForms.OfType<ReminderCard>().Single();
                        Rectangle cardBounds = BoundsOf(card.Handle);
                        bool horizontal = taskbar.Width > taskbar.Height;
                        bool startEdge = horizontal
                            ? taskbar.Top + taskbar.Height / 2 < monitor.Top + monitor.Height / 2
                            : taskbar.Left + taskbar.Width / 2 < monitor.Left + monitor.Width / 2;
                        // Use the taskbar's full thickness even when only its reveal strip is visible.
                        int gap = horizontal
                            ? (startEdge ? cardBounds.Top - monitor.Top - taskbar.Height : monitor.Bottom - taskbar.Height - cardBounds.Bottom)
                            : (startEdge ? cardBounds.Left - monitor.Left - taskbar.Width : monitor.Right - taskbar.Width - cardBounds.Right);
                        Verify(work.Contains(cardBounds) && !taskbar.IntersectsWith(cardBounds) && gap >= 0 && gap <= 32,
                            "The card is outside the working area or away from the taskbar.");

                        Action verifyDesktop = () =>
                        {
                            verifyFocus();
                            Verify(focusLosses == 0, "The editor briefly lost focus.");
                            Verify(Screen.PrimaryScreen.WorkingArea == work && BoundsOf(editor.Handle) == editorBounds,
                                "The working area or maximized editor changed.");
                        };

                        const uint NoSize = 0x0001, NoZOrder = 0x0004, NoActivate = 0x0010;
                        const uint DisplayChanged = 0x007e;
                        int offset = cardBounds.Left < work.Left + work.Width / 2 ? 40 : -40;
                        Verify(SetWindowPos(card.Handle, IntPtr.Zero, cardBounds.X + offset, cardBounds.Y,
                            0, 0, NoSize | NoZOrder | NoActivate), "Could not offset the card for the display-change test.");
                        Verify(BoundsOf(card.Handle) != cardBounds, "The card did not move for the display-change test.");
                        SendMessage(card.Handle, DisplayChanged, IntPtr.Zero, IntPtr.Zero);
                        for (int i = 0; i < 20 && BoundsOf(card.Handle) != cardBounds; i++)
                        {
                            verifyDesktop();
                            await Task.Delay(50);
                        }
                        Verify(BoundsOf(card.Handle) == cardBounds, "Repositioning did not restore the card's anchor.");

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
                        Console.WriteLine("PASS: working area and focus during repositioning, 15-second visibility and mouse dismissal.");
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
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, Input[] inputs, int size);
    }
}
