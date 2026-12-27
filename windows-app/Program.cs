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
        public static void Main(string[] args)
        {
            bool fromStartup = Array.IndexOf(args, StartupRegistration.Argument) >= 0;
            string user;
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                user = identity.User.Value;
            bool firstInstance;
            using (var instance = new Mutex(true, @"Local\BirthdayReminder-" + user, out firstInstance))
            {
                if (!firstInstance)
                {
                    if (!fromStartup)
                        MessageBox.Show("Birthday Reminder is already running.", "Birthday Reminder",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BirthdayReminder");
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BirthdayReminder");
                var paths = new AppPaths(AppDomain.CurrentDomain.BaseDirectory, roaming, local);
                if (fromStartup && paths.IsPortable)
                    return;

                SetProcessDPIAware();
                WindowsNotifications.SetProcessIdentity();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                var startup = paths.IsPortable ? null : new StartupRegistration(Application.ExecutablePath, user);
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
                using (window = new MainWindow(paths, () => DateTime.Now, notifications.Send, taskbar, startup: startup))
                {
                    Action openPending = () =>
                    {
                        NotificationTarget target = pendingActivation;
                        pendingActivation = null;
                        if (target != null)
                            window.OpenNotification(target);
                    };
                    if (fromStartup)
                    {
                        using (var context = new ApplicationContext())
                        {
                            window.FormClosed += (sender, eventArgs) => context.ExitThread();
                            window.StartInTray();
                            window.BeginInvoke(openPending);
                            Application.Run(context);
                        }
                    }
                    else
                    {
                        window.Shown += (sender, eventArgs) => openPending();
                        Application.Run(window);
                    }
                }
            }
        }
    }
}
