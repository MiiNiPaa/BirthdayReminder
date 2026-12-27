using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static void Main()
        {
            string user = WindowsIdentity.GetCurrent().User.Value;
            bool firstInstance;
            using (var instance = new Mutex(true, @"Local\BirthdayReminder-" + user, out firstInstance))
            {
                if (!firstInstance)
                {
                    MessageBox.Show("Birthday Reminder is already running.", "Birthday Reminder",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                SetProcessDPIAware();
                WindowsNotifications.SetProcessIdentity();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BirthdayReminder");
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BirthdayReminder");
                var paths = new AppPaths(AppDomain.CurrentDomain.BaseDirectory, roaming, local);
                MainWindow window = null;
                NotificationTarget pendingActivation = null;
                using (var taskbar = new TaskbarReminder(AppDomain.CurrentDomain.BaseDirectory))
                using (var notifications = new WindowsNotifications(target =>
                {
                    if (window != null && window.IsHandleCreated && !window.IsDisposed)
                        window.BeginInvoke(new Action(() => window.OpenNotification(target)));
                    else
                        pendingActivation = target;
                }))
                using (window = new MainWindow(paths, () => DateTime.Now, notifications.Send, taskbar))
                {
                    window.Shown += (sender, args) =>
                    {
                        if (pendingActivation != null)
                            window.OpenNotification(pendingActivation);
                    };
                    Application.Run(window);
                }
            }
        }
    }
}
