using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private void RefreshStartupOnSettingsTab()
        {
            if (tabs.SelectedTab != settingsTab || startup == null)
                return;

            bool wasRefreshing = refreshing;
            refreshing = true;
            try
            {
                startupBox.Checked = startup.IsEnabled();
                startupBox.Enabled = true;
                startupIssue = null;
            }
            catch (Exception error)
            {
                if (!(error is COMException || StorageError(error)))
                    throw;
                startupBox.Checked = false;
                startupBox.Enabled = false;
                startupIssue = error.Message;
            }
            finally
            {
                refreshing = wasRefreshing;
            }
            RefreshDiagnostics();
        }

        private void ChangeStartupOption()
        {
            if (refreshing || startup == null)
                return;

            try
            {
                startup.SetEnabled(startupBox.Checked);
            }
            catch (Exception error)
            {
                if (!(error is COMException || StorageError(error)))
                    throw;
                MessageBox.Show(this, Local("Could not change automatic startup.", "Не удалось изменить автозапуск.")
                    + Environment.NewLine + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            RefreshStartupOnSettingsTab();
        }
    }
}
