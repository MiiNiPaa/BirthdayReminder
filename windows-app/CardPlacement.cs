using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace BirthdayReminder
{
    internal enum TaskbarEdge : uint
    {
        Left, Top, Right, Bottom
    }

    internal struct CardPlacement
    {
        private const uint GetTaskbarState = 4;
        private const uint GetTaskbarPosition = 5;
        private const uint GetAutoHideBar = 11;
        private const long AutoHide = 1;
        private const uint DefaultToPrimaryMonitor = 1;
        private static readonly uint AppBarDataSize = (uint)Marshal.SizeOf(typeof(AppBarData));
        private readonly TaskbarEdge edge;
        private readonly Rectangle available;

        internal CardPlacement(Rectangle monitor, Rectangle workArea, TaskbarEdge edge, int thickness)
        {
            this.edge = edge;
            Rectangle work = Rectangle.Intersect(monitor, workArea);
            if (work.Width <= 0 || work.Height <= 0)
                work = monitor;

            // The work area can include the entire reveal strip while the taskbar is hidden.
            switch (edge)
            {
                case TaskbarEdge.Left:
                    work = Rectangle.FromLTRB(Math.Min(work.Right - 1, Math.Max(work.Left, monitor.Left + thickness)),
                        work.Top, work.Right, work.Bottom);
                    break;
                case TaskbarEdge.Top:
                    work = Rectangle.FromLTRB(work.Left, Math.Min(work.Bottom - 1, Math.Max(work.Top, monitor.Top + thickness)),
                        work.Right, work.Bottom);
                    break;
                case TaskbarEdge.Right:
                    work.Width = Math.Max(1, Math.Min(work.Right, monitor.Right - thickness) - work.Left);
                    break;
                case TaskbarEdge.Bottom:
                    work.Height = Math.Max(1, Math.Min(work.Bottom, monitor.Bottom - thickness) - work.Top);
                    break;
            }
            available = work;
        }

        internal Rectangle Fit(Size preferredSize, int gap)
        {
            int width = Math.Min(preferredSize.Width, available.Width);
            int height = Math.Min(preferredSize.Height, available.Height);
            int horizontalGap = Math.Min(gap, available.Width - width);
            int verticalGap = Math.Min(gap, available.Height - height);
            int left = edge == TaskbarEdge.Left ? available.Left + horizontalGap : available.Right - width - horizontalGap;
            int top = edge == TaskbarEdge.Top ? available.Top + verticalGap : available.Bottom - height - verticalGap;
            return new Rectangle(left, top, width, height);
        }

        internal static bool TryGetForPrimaryMonitor(out CardPlacement placement)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromPoint(Point.Empty, DefaultToPrimaryMonitor), ref info))
            {
                placement = default(CardPlacement);
                return false;
            }

            Rectangle monitor = info.Monitor.ToRectangle();
            Rectangle work = info.Work.ToRectangle();
            var position = new AppBarData { Size = AppBarDataSize };
            bool haveTaskbar = SHAppBarMessage(GetTaskbarPosition, ref position) != IntPtr.Zero;
            Rectangle taskbar = position.Bounds.ToRectangle();
            var state = new AppBarData { Size = AppBarDataSize };
            bool autoHide = (SHAppBarMessage(GetTaskbarState, ref state).ToInt64() & AutoHide) != 0;

            // Unlike the working area, the auto-hide registration identifies the edge even
            // while the taskbar window is almost entirely outside the monitor.
            if ((autoHide || (haveTaskbar && work == monitor)) && TryGetAutoHidePlacement(info, taskbar, out placement))
                return true;

            if (!haveTaskbar)
                taskbar = Rectangle.Empty;
            placement = FromTaskbarRectangle(monitor, work, taskbar);
            return true;
        }

        internal static CardPlacement FromTaskbarRectangle(Rectangle monitor, Rectangle work, Rectangle taskbar)
        {
            if (taskbar.Width > 0 && taskbar.Height > 0 && monitor.IntersectsWith(taskbar))
            {
                bool horizontal = taskbar.Width > taskbar.Height;
                TaskbarEdge edge = horizontal
                    ? (taskbar.Top + taskbar.Height / 2 < monitor.Top + monitor.Height / 2 ? TaskbarEdge.Top : TaskbarEdge.Bottom)
                    : (taskbar.Left + taskbar.Width / 2 < monitor.Left + monitor.Width / 2 ? TaskbarEdge.Left : TaskbarEdge.Right);
                return new CardPlacement(monitor, work, edge, horizontal ? taskbar.Height : taskbar.Width);
            }

            TaskbarEdge inferredEdge = TaskbarEdge.Bottom;
            int inset = Math.Max(0, monitor.Bottom - work.Bottom);
            if (monitor.Right - work.Right > inset)
            {
                inferredEdge = TaskbarEdge.Right;
                inset = monitor.Right - work.Right;
            }
            if (work.Top - monitor.Top > inset)
            {
                inferredEdge = TaskbarEdge.Top;
                inset = work.Top - monitor.Top;
            }
            if (work.Left - monitor.Left > inset)
                inferredEdge = TaskbarEdge.Left;
            return new CardPlacement(monitor, work, inferredEdge, 0);
        }

        private static bool TryGetAutoHidePlacement(MonitorInfo info, Rectangle mainTaskbar, out CardPlacement placement)
        {
            var className = new StringBuilder(32);
            for (TaskbarEdge edge = TaskbarEdge.Left; edge <= TaskbarEdge.Bottom; edge++)
            {
                var query = new AppBarData { Size = AppBarDataSize, Bounds = info.Monitor, Edge = edge };
                IntPtr window = SHAppBarMessage(GetAutoHideBar, ref query);
                if (window == IntPtr.Zero || GetClassName(window, className, className.Capacity) == 0)
                    continue;
                string name = className.ToString();
                if (name != "Shell_TrayWnd" && name != "Shell_SecondaryTrayWnd")
                    continue;

                NativeRectangle bounds;
                Rectangle bar = GetWindowRect(window, out bounds) ? bounds.ToRectangle() : Rectangle.Empty;
                bool horizontal = edge == TaskbarEdge.Top || edge == TaskbarEdge.Bottom;
                int thickness = horizontal ? bar.Height : bar.Width;
                if (name == "Shell_TrayWnd")
                    thickness = Math.Max(thickness, horizontal ? mainTaskbar.Height : mainTaskbar.Width);
                placement = new CardPlacement(info.Monitor.ToRectangle(), info.Work.ToRectangle(), edge, Math.Max(0, thickness));
                return true;
            }
            placement = default(CardPlacement);
            return false;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRectangle
        {
            public int Left, Top, Right, Bottom;

            public Rectangle ToRectangle() { return Rectangle.FromLTRB(Left, Top, Right, Bottom); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRectangle Monitor, Work;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AppBarData
        {
            public uint Size;
            public IntPtr Window;
            public uint CallbackMessage;
            public TaskbarEdge Edge;
            public NativeRectangle Bounds;
            public IntPtr Parameter;
        }

        [DllImport("shell32.dll")]
        private static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point point, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int length);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRectangle bounds);
    }
}
