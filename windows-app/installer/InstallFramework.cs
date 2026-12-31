using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class InstallFramework
{
    private const int MinimumRelease = 528040;
    // Microsoft fwlink 2085155, resolved to its signed .NET Framework 4.8 web redistributable.
    private const string DownloadUrl = "https://download.visualstudio.microsoft.com/download/pr/2d6bb6b2-226a-4baa-bdec-798822606ff1/9b7b8746971ed51a1770ae4293618187/ndp48-web.exe";
    private const string DownloadSha256 = "0BBA3094588C4BFEC301939985222A20B340BF03431563DEC8B2B4478B06FFFA";

    [STAThread]
    private static int Main(string[] args)
    {
        if (IsInstalled())
            return 0;

        bool russian = args.Length > 0 && args[0] == "1049";
        string title = russian ? "Установка Birthday Reminder" : "Birthday Reminder Setup";
        string prompt = russian
            ? "Для Birthday Reminder требуется .NET Framework 4.8. Скачать и установить его с сайта Microsoft?"
            : "Birthday Reminder requires .NET Framework 4.8. Download and install it from Microsoft now?";
        if (MessageBox.Show(prompt, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            return 1;

        string work = Path.Combine(Path.GetTempPath(), "BirthdayReminder-" + Guid.NewGuid().ToString("N"));
        string installer = Path.Combine(work, "ndp48-web.exe");
        try
        {
            Directory.CreateDirectory(work);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            using (var client = new WebClient())
                client.DownloadFile(DownloadUrl, installer);

            int result;
            // Keep the verified file open for reading until the installer has finished using it.
            using (var file = File.Open(installer, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                string digest = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                if (!string.Equals(digest, DownloadSha256, StringComparison.Ordinal))
                    throw new InvalidDataException(russian
                        ? "Скачанный установщик .NET Framework не совпадает с проверенным файлом Microsoft."
                        : "The downloaded .NET Framework installer did not match Microsoft's verified file.");

                var start = new ProcessStartInfo(installer, "/passive /norestart")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = work
                };
                using (Process process = Process.Start(start))
                {
                    process.WaitForExit();
                    result = process.ExitCode;
                }
            }
            if (result == 3010 || result == 1641)
            {
                string restart = russian
                    ? "Перезагрузите Windows и снова запустите установщик Birthday Reminder."
                    : "Restart Windows and run Birthday Reminder Setup again to finish the installation.";
                MessageBox.Show(restart, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            if (result != 0 || !IsInstalled())
                throw new InvalidOperationException((russian
                    ? "Установка .NET Framework не завершилась. Код завершения: "
                    : ".NET Framework setup did not complete. Exit code: ") + result);
            return 0;
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            try
            {
                File.Delete(installer);
                if (Directory.Exists(work))
                    Directory.Delete(work);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool IsInstalled()
    {
        using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (RegistryKey framework = machine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
        {
            object release = framework == null ? null : framework.GetValue("Release");
            return release is int && (int)release >= MinimumRelease;
        }
    }
}
