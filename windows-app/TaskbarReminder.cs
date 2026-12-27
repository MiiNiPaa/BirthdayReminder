using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace BirthdayReminder
{
    internal interface ITaskbarReminder
    {
        bool Supported { get; }
        void Publish(DateTime date, string text, int background, int foreground);
        bool TakeOpenRequest();
        void Clear();
    }

    internal sealed class TaskbarReminder : ITaskbarReminder, IDisposable
    {
        internal const string StateName = @"Local\BirthdayReminder.TaskbarState.v1";
        internal const string OpenName = @"Local\BirthdayReminder.TaskbarOpen.v1";
        internal const string ClassId = "{2FFC745A-F425-4FCA-915E-9B7F1D0E0541}";
        private const string DeskBandCategory = "{00021492-0000-0000-C000-000000000046}";
        private const int TextCapacity = 160;
        internal const int StateSize = 24 + TextCapacity * 2;
        private readonly string modulePath;
        private readonly int processId;
        private MemoryMappedFile mapping;
        private MemoryMappedViewAccessor view;
        private EventWaitHandle openRequest;
        private int sequence;
        private DateTime displayedDay;
        private string displayedText;
        private int displayedBackground, displayedForeground;

        public bool Supported { get; private set; }

        public TaskbarReminder(string programFolder)
        {
            modulePath = Path.Combine(programFolder, "BirthdayReminder.Taskbar.2.dll");
            using (Process process = Process.GetCurrentProcess())
                processId = process.Id;
            var version = new WindowsVersion { Size = Marshal.SizeOf(typeof(WindowsVersion)) };
            Supported = RtlGetVersion(ref version) == 0 && SupportsVersion(version.Major, version.Build, version.ProductType);
        }

        internal static bool SupportsVersion(int major, int build, byte productType)
        {
            return major == 10 && productType == 1 && build >= 10240 && build < 22000;
        }

        public void Publish(DateTime date, string text, int background, int foreground)
        {
            if (!Supported)
                return;
            date = date.Date;
            if (view != null && displayedDay == date && displayedText == text
                && displayedBackground == background && displayedForeground == foreground)
                return;

            if (view == null)
                OpenChannel();

            var characters = new ushort[TextCapacity];
            int count = Math.Min(text.Length, TextCapacity - 1);
            if (count > 0 && char.IsHighSurrogate(text[count - 1]))
                count--;
            for (int index = 0; index < count; index++)
                characters[index] = text[index];

            // Explorer can read at any time. The sequence is odd while a frame is being written.
            sequence = unchecked(sequence + 1);
            view.Write(0, sequence);
            Thread.MemoryBarrier();
            view.Write(4, 1);
            view.Write(8, date.Year * 10000 + date.Month * 100 + date.Day);
            view.Write(12, background);
            view.Write(16, foreground);
            view.Write(20, processId);
            view.WriteArray(24, characters, 0, characters.Length);
            Thread.MemoryBarrier();
            sequence = unchecked(sequence + 1);
            view.Write(0, sequence);

            displayedDay = date;
            displayedText = text;
            displayedBackground = background;
            displayedForeground = foreground;
        }

        private void OpenChannel()
        {
            RegisterBand();
            try
            {
                openRequest = new EventWaitHandle(false, EventResetMode.AutoReset, OpenName);
                mapping = MemoryMappedFile.CreateOrOpen(StateName, StateSize, MemoryMappedFileAccess.ReadWrite);
                view = mapping.CreateViewAccessor(0, StateSize, MemoryMappedFileAccess.ReadWrite);
                sequence = view.ReadInt32(0) & ~1;
            }
            catch
            {
                Clear();
                throw;
            }
        }

        private void RegisterBand()
        {
            if (!File.Exists(modulePath))
                throw new FileNotFoundException("The Windows 10 taskbar component is missing.", modulePath);

            using (RegistryKey clsid = Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\" + ClassId))
            {
                using (RegistryKey server = clsid.CreateSubKey("InprocServer32"))
                using (RegistryKey category = clsid.OpenSubKey(@"Implemented Categories\" + DeskBandCategory))
                {
                    if (category != null && string.Equals(server.GetValue("") as string, modulePath, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(server.GetValue("ThreadingModel") as string, "Apartment", StringComparison.OrdinalIgnoreCase))
                        return;
                    server.SetValue("", modulePath);
                    server.SetValue("ThreadingModel", "Apartment");
                }
                clsid.SetValue("", "Birthday Reminder");
                using (clsid.CreateSubKey(@"Implemented Categories\" + DeskBandCategory))
                {
                }
            }
            // Refresh Explorer's association cache after adding or moving the per-user component.
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        public bool TakeOpenRequest()
        {
            return openRequest != null && openRequest.WaitOne(0);
        }

        public void Clear()
        {
            if (view != null)
            {
                view.Dispose();
                view = null;
            }
            if (mapping != null)
            {
                mapping.Dispose();
                mapping = null;
            }
            if (openRequest != null)
            {
                openRequest.Dispose();
                openRequest = null;
            }
        }

        public void Dispose() { Clear(); }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowsVersion
        {
            public int Size, Major, Minor, Build, Platform;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string ServicePack;
            public ushort ServicePackMajor, ServicePackMinor, SuiteMask;
            public byte ProductType, Reserved;
        }

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref WindowsVersion version);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
    }
}
