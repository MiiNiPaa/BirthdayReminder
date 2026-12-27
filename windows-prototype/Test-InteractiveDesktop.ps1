$ErrorActionPreference = 'Stop'

$session = [System.Diagnostics.Process]::GetCurrentProcess().SessionId
"Process session $session, user interactive: $([Environment]::UserInteractive)"
if ($session -eq 0 -or -not [Environment]::UserInteractive) {
    throw 'The job is running in a service session or on a noninteractive window station.'
}

Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

public static class ReminderDesktopProbe
{
    private const int ConnectState = 8;
    private const int Active = 0;
    private const int UserObjectName = 2;
    private const uint DesktopReadObjects = 0x0001;

    public static void CheckSession(int sessionId)
    {
        IntPtr buffer;
        int bytes;
        if (!WTSQuerySessionInformation(IntPtr.Zero, sessionId, ConnectState, out buffer, out bytes))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read the session connection state.");
        }
        try
        {
            if (bytes < sizeof(int) || Marshal.ReadInt32(buffer) != Active)
            {
                throw new InvalidOperationException("The job's Windows session is not active.");
            }
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    public static string CheckDesktop()
    {
        IntPtr inputDesktop = OpenInputDesktop(0, false, DesktopReadObjects);
        if (inputDesktop == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not access the desktop currently receiving input.");
        }

        try
        {
            string inputName = DesktopName(inputDesktop);
            string threadName = DesktopName(GetThreadDesktop(GetCurrentThreadId()));
            if (!String.Equals(inputName, threadName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The job's desktop is not the input desktop; Windows may be locked.");
            }

            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar))
            {
                throw new InvalidOperationException("The input desktop has no visible Explorer taskbar.");
            }
            return inputName;
        }
        finally
        {
            CloseDesktop(inputDesktop);
        }
    }

    private static string DesktopName(IntPtr desktop)
    {
        var name = new StringBuilder(256);
        int required;
        if (!GetUserObjectInformation(desktop, UserObjectName, name, name.Capacity * sizeof(char), out required))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not identify the desktop.");
        }
        return name.ToString();
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int info, out IntPtr buffer, out int bytes);
    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr buffer);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder value, int length, out int required);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string windowName);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
}
'@

[ReminderDesktopProbe]::CheckSession($session)
$desktop = [ReminderDesktopProbe]::CheckDesktop()
"Active input desktop '$desktop' with a visible Explorer taskbar."
