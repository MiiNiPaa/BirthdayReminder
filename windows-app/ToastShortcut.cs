using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace BirthdayReminder
{
    internal static class ToastShortcut
    {
        private static readonly Guid LinkClass = new Guid("00021401-0000-0000-C000-000000000046");
        private static readonly Guid AppUserModel = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

        public static void Save(string shortcut, string executable, string appId, Guid activator)
        {
            object shellObject = Activator.CreateInstance(Type.GetTypeFromCLSID(LinkClass, true));
            try
            {
                var link = (IShellLink) shellObject;
                link.SetPath(executable);
                link.SetWorkingDirectory(Path.GetDirectoryName(executable));
                link.SetDescription(UiLocale.BuiltIn.Text("App.Name"));

                var store = (IPropertyStore) shellObject;
                var idKey = new PropertyKey { Format = AppUserModel, Id = 5 };
                var activationKey = new PropertyKey { Format = AppUserModel, Id = 26 };
                var idValue = new PropertyValue { Type = 31, Pointer = Marshal.StringToCoTaskMemUni(appId) }; // VT_LPWSTR
                var activationValue = new PropertyValue { Type = 72, Pointer = Marshal.AllocCoTaskMem(16) }; // VT_CLSID
                try
                {
                    Marshal.StructureToPtr(activator, activationValue.Pointer, false);
                    store.SetValue(ref idKey, ref idValue);
                    store.SetValue(ref activationKey, ref activationValue);
                    store.Commit();
                    ((IPersistFile)shellObject).Save(shortcut, true);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(activationValue.Pointer);
                    Marshal.FreeCoTaskMem(idValue.Pointer);
                }
            }
            finally
            {
                Marshal.FinalReleaseComObject(shellObject);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyValue
        {
            public ushort Type;
            private ushort reserved1, reserved2, reserved3;
            public IntPtr Pointer;
            private IntPtr unionPadding;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropertyValue value);
            void SetValue(ref PropertyKey key, ref PropertyValue value);
            void Commit();
        }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, uint flags);
            void GetIDList(out IntPtr idList);
            void SetIDList(IntPtr idList);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder description, int length);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int length);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
            void GetHotkey(out ushort hotkey);
            void SetHotkey(ushort hotkey);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }
}
