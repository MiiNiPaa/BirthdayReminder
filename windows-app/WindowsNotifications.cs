using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace BirthdayReminder
{
    internal sealed class WindowsToast
    {
        public readonly DateTime Date;
        public readonly string Title;
        public readonly string Body;
        public readonly bool Silent;
        public readonly bool Preview;
        public readonly NotificationTarget Target;

        public WindowsToast(DateTime date, string title, string body, bool silent, bool preview = false, NotificationTarget target = null)
        {
            Date = date.Date;
            Title = title;
            Body = body;
            Silent = silent;
            Preview = preview;
            Target = target;
        }

        internal ToastNotification CreateNotification()
        {
            string day = Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var content = new XElement("toast",
                new XAttribute("launch", Target == null ? day : Target.Encode()),
                new XElement("visual", new XElement("binding", new XAttribute("template", "ToastGeneric"),
                    new XElement("text", Title), new XElement("text", Body))));
            if (Silent)
                content.Add(new XElement("audio", new XAttribute("silent", "true")));

            var xml = new XmlDocument();
            xml.LoadXml(content.ToString(SaveOptions.DisableFormatting));
            return new ToastNotification(xml)
            {
                SuppressPopup = Silent,
                Group = "birthdays",
                Tag = Preview ? "preview" : day
            };
        }
    }

    internal sealed class WindowsNotifications : IDisposable
    {
        internal const string AppId = "MiiNiPaa.BirthdayReminder";
        private static readonly Guid ClassId = new Guid("7d38fd3e-1b5e-46e2-8666-c03d3f592928");
        private readonly string appId;
        private readonly Guid classId;
        private readonly string displayName;
        private readonly ToastClassFactory factory;
        private readonly int activationResult;
        private readonly uint cookie;
        private ToastNotifier notifier;

        public WindowsNotifications(Action<NotificationTarget> activate)
            : this(AppId, ClassId, "Birthday Reminder", activate)
        {
        }

        internal WindowsNotifications(string appId, Guid classId, string displayName, Action<NotificationTarget> activate)
        {
            this.appId = appId;
            this.classId = classId;
            this.displayName = displayName;
            Application.OleRequired();
            factory = new ToastClassFactory(appId, activate);
            activationResult = CoRegisterClassObject(ref classId, factory, 4, 1, out cookie);
        }

        public static void SetProcessIdentity(string appId = AppId)
        {
            SetCurrentProcessExplicitAppUserModelID(appId);
        }

        public void Send(WindowsToast request)
        {
            Marshal.ThrowExceptionForHR(activationResult);
            if (notifier == null)
            {
                RegisterInstallation();
                notifier = ToastNotificationManager.CreateToastNotifier(appId);
            }
            NotificationSetting setting;
            try
            {
                setting = notifier.Setting;
            }
            catch (Exception error)
            {
                // Windows may not have a settings entry until the first toast registers with the broker.
                if (error.HResult != unchecked((int)0x80070490))
                    throw;
                setting = NotificationSetting.Enabled;
            }
            if (setting != NotificationSetting.Enabled)
                throw new InvalidOperationException("Windows notifications are disabled (" + setting + ").");
            notifier.Show(request.CreateNotification());
        }

        private void RegisterInstallation()
        {
            string executable = Application.ExecutablePath;
            using (RegistryKey server = Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\" + classId.ToString("B") + @"\LocalServer32"))
            {
                server.SetValue("", "\"" + executable + "\"");
            }
            // Register the unpackaged identity before the first notification, without waiting for Start menu indexing.
            using (RegistryKey identity = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + appId))
            {
                identity.SetValue("DisplayName", displayName);
                identity.SetValue("CustomActivator", classId.ToString("B"));
            }

            // The shell uses this shortcut to associate the app ID with an activator and keep toasts in history.
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (string.IsNullOrEmpty(programs))
                throw new InvalidOperationException("The user's Start menu directory is unavailable.");
            string folder = Path.Combine(programs, displayName);
            Directory.CreateDirectory(folder);
            ToastShortcut.Save(Path.Combine(folder, displayName + ".lnk"), executable, appId, classId);
        }

        public void Dispose()
        {
            if (activationResult >= 0)
                CoRevokeClassObject(cookie);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        [DllImport("ole32.dll")]
        private static extern int CoRegisterClassObject(ref Guid classId, [MarshalAs(UnmanagedType.Interface)] IToastClassFactory factory,
            uint context, uint flags, out uint cookie);

        [DllImport("ole32.dll")]
        private static extern int CoRevokeClassObject(uint cookie);
    }

    [ComVisible(true), Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IToastClassFactory
    {
        [PreserveSig] int CreateInstance(IntPtr outer, ref Guid interfaceId, out IntPtr instance);
        [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool lockServer);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class ToastClassFactory : IToastClassFactory
    {
        private readonly string appId;
        private readonly Action<NotificationTarget> activate;

        internal ToastClassFactory(string appId, Action<NotificationTarget> activate)
        {
            this.appId = appId;
            this.activate = activate;
        }

        public int CreateInstance(IntPtr outer, ref Guid interfaceId, out IntPtr instance)
        {
            instance = IntPtr.Zero;
            if (outer != IntPtr.Zero)
                return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
            IntPtr unknown = Marshal.GetIUnknownForObject(new ToastActivation(appId, activate));
            try { return Marshal.QueryInterface(unknown, ref interfaceId, out instance); }
            finally { Marshal.Release(unknown); }
        }

        public int LockServer(bool lockServer) { return 0; }
    }

    [ComVisible(true), Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IToastActivation
    {
        [PreserveSig]
        int Activate([MarshalAs(UnmanagedType.LPWStr)] string appId, [MarshalAs(UnmanagedType.LPWStr)] string arguments,
            IntPtr input, uint inputCount);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class ToastActivation : IToastActivation
    {
        private readonly string appId;
        private readonly Action<NotificationTarget> activate;

        internal ToastActivation(string appId, Action<NotificationTarget> activate)
        {
            this.appId = appId;
            this.activate = activate;
        }

        public int Activate(string appId, string arguments, IntPtr input, uint inputCount)
        {
            if (string.Equals(appId, this.appId, StringComparison.OrdinalIgnoreCase))
            {
                NotificationTarget target = NotificationTarget.Parse(arguments);
                if (target != null)
                    activate(target);
            }
            return 0;
        }
    }
}
