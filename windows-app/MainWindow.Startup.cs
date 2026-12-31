using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private bool updatingStartup;

        private async Task RefreshStartupOnSettingsTab()
        {
            if (tabs.SelectedTab == settingsTab)
                await UpdateStartup();
        }

        private async Task ChangeStartupOption()
        {
            if (!refreshing)
                await UpdateStartup(startupBox.Checked);
        }

        private async Task UpdateStartup(bool? enabled = null)
        {
            if (startup == null || updatingStartup || exiting)
                return;

            updatingStartup = true;
            startupBox.Enabled = false;
            try
            {
                Exception changeError = null;
                if (enabled.HasValue)
                {
                    try
                    {
                        await Task.Run(() => startup.SetEnabled(enabled.Value));
                    }
                    catch (Exception error)
                    {
                        if (!(error is COMException || StorageError(error)))
                            throw;
                        changeError = error;
                    }
                }

                bool registered = false;
                Exception readError = null;
                try
                {
                    registered = await Task.Run(() => startup.IsEnabled());
                }
                catch (Exception error)
                {
                    if (!(error is COMException || StorageError(error)))
                        throw;
                    readError = error;
                }
                if (exiting || IsDisposed || Disposing)
                    return;

                // CheckedChanged also fires when the value comes from Windows.
                startupBox.Checked = registered;
                startupBox.Enabled = readError == null;
                if (startupIssue != readError)
                {
                    startupIssue = readError;
                    RefreshDiagnostics();
                }
                if (changeError != null)
                    MessageBox.Show(this, T("Settings.StartupError")
                        + Environment.NewLine + ui.Message(changeError), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                updatingStartup = false;
            }
        }
    }
}
