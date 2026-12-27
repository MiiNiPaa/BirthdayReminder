using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Windows.UI.Notifications;

namespace BirthdayReminder
{
    internal static class CheckNativeNotifications
    {
        public static void Run()
        {
            Guid classId = Guid.NewGuid();
            string token = classId.ToString("N");
            string appId = WindowsNotifications.AppId + ".Check." + token;
            string name = "Birthday Reminder check " + token;
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (string.IsNullOrEmpty(programs))
                throw new InvalidOperationException("Notification check requires a user Start menu directory.");
            string folder = Path.Combine(programs, name);
            string shortcut = Path.Combine(folder, name + ".lnk");
            DateTime day = DateTime.Today;
            DateTime? activatedDate = null;

            try
            {
                WindowsNotifications.SetProcessIdentity(appId);
                using (var notifications = new WindowsNotifications(appId, classId, name, date => activatedDate = date))
                {
                    var sample = new WindowsToast(day, "Birthday Reminder check", "Quiet notification history check.", true, preview: true);
                    notifications.Send(sample);
                    Stopwatch elapsed = Stopwatch.StartNew();
                    while (!ToastNotificationManager.History.GetHistory(appId).Any(toast => toast.Group == "birthdays" && toast.Tag == "preview"))
                    {
                        if (elapsed.Elapsed >= TimeSpan.FromSeconds(15))
                            throw new InvalidOperationException("Windows accepted the toast but it did not appear in notification history.");
                        Thread.Sleep(250);
                    }
                    Console.WriteLine("PASS: Windows stored the quiet toast in notification history.");

                    object instance = Activator.CreateInstance(Type.GetTypeFromCLSID(classId, true));
                    try
                    {
                        int result = ((IToastActivation)instance).Activate(appId, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            IntPtr.Zero, 0);
                        Marshal.ThrowExceptionForHR(result);
                    }
                    finally
                    {
                        if (Marshal.IsComObject(instance))
                            Marshal.FinalReleaseComObject(instance);
                    }
                    if (activatedDate != day)
                        throw new InvalidOperationException("The Windows activation callback did not receive the reminder date.");
                    Console.WriteLine("PASS: the registered COM activation callback received the reminder date.");
                }
            }
            finally
            {
                try
                {
                    ToastNotificationManager.History.Clear(appId);
                }
                catch (Exception error)
                {
                    // Registration can fail before the temporary app has a notification history.
                    Console.Error.WriteLine("Windows notification history cleanup: " + error.Message);
                }
                try
                {
                    if (File.Exists(shortcut))
                        File.Delete(shortcut);
                    if (Directory.Exists(folder))
                        Directory.Delete(folder);
                }
                finally
                {
                    Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\AppUserModelId\" + appId, false);
                    Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\" + classId.ToString("B"), false);
                }
            }
        }
    }
}
