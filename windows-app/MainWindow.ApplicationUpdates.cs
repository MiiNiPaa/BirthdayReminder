using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private readonly ApplicationUpdates applicationUpdates;
        private readonly Label updatesHeading = new Label();
        private readonly Label applicationVersionLabel = new Label();
        private readonly Label updatesStatus = new Label();
        private readonly Button checkApplicationUpdates = new MaterialButton(false);
        private readonly Button downloadApplicationUpdate = new MaterialButton(true);
        private WindowsRelease availableRelease;
        private bool updating;
        private string updateStatusKey;
        private object[] updateStatusArguments = new object[0];
        private string pendingInstaller;

        private static Version CurrentApplicationVersion()
        {
            Version version = typeof(MainWindow).Assembly.GetName().Version;
            return new Version(version.Major, version.Minor, version.Build);
        }

        private MaterialSurface BuildApplicationUpdates()
        {
            TableLayoutPanel body;
            var card = SettingsCard(updatesHeading, MaterialStyle.Surface, out body);
            StyleSettingsLabel(applicationVersionLabel);
            StyleSettingsLabel(updatesStatus);
            applicationVersionLabel.ForeColor = updatesStatus.ForeColor = Muted;
            body.Controls.Add(applicationVersionLabel);
            body.Controls.Add(checkApplicationUpdates);
            body.Controls.Add(updatesStatus);
            body.Controls.Add(downloadApplicationUpdate);
            updatesStatus.Visible = downloadApplicationUpdate.Visible = false;
            checkApplicationUpdates.Click += async (sender, args) => await CheckApplicationUpdates();
            downloadApplicationUpdate.Click += async (sender, args) => await DownloadApplicationUpdate();
            return card;
        }

        private void LocalizeApplicationUpdates()
        {
            updatesHeading.Text = T("Updates.Heading");
            applicationVersionLabel.Text = T("Updates.CurrentVersion", CurrentApplicationVersion());
            checkApplicationUpdates.Text = T("Updates.Check");
            downloadApplicationUpdate.Text = T(paths.IsPortable ? "Updates.DownloadZip" : "Updates.Install");
            UpdateApplicationStatus();
        }

        private void UpdateApplicationStatus()
        {
            updatesStatus.Text = updateStatusKey == null ? "" : T(updateStatusKey, updateStatusArguments);
            updatesStatus.Visible = updateStatusKey != null;
            checkApplicationUpdates.Enabled = !updating;
            downloadApplicationUpdate.Enabled = !updating;
            downloadApplicationUpdate.Visible = availableRelease != null;
        }

        private void ReportUpdateStatus(string key, params object[] arguments)
        {
            updateStatusKey = key;
            updateStatusArguments = arguments;
            UpdateApplicationStatus();
        }

        private Task CheckApplicationUpdates()
        {
            availableRelease = null;
            return RunUpdateRequest("Updates.Checking", async cancel =>
            {
                WindowsRelease latest = await applicationUpdates.Latest(paths.IsPortable, cancel);
                if (exiting)
                    return;
                if (latest == null)
                    ReportUpdateStatus("Updates.NoRelease");
                else if (latest.Version <= CurrentApplicationVersion())
                    ReportUpdateStatus("Updates.UpToDate");
                else if (!latest.CanDownload)
                    ReportUpdateStatus("Updates.PackageUnavailable", latest.Version);
                else
                {
                    availableRelease = latest;
                    ReportUpdateStatus("Updates.Available", latest.Version);
                }
            });
        }

        private async Task DownloadApplicationUpdate()
        {
            WindowsRelease release = availableRelease;
            if (release == null)
                return;

            string destination;
            if (paths.IsPortable)
            {
                using (var dialog = new SaveFileDialog
                {
                    FileName = release.FileName, Filter = T("Updates.ZipFilter"), DefaultExt = "zip"
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                        return;
                    destination = dialog.FileName;
                }
            }
            else
            {
                destination = Path.Combine(Path.GetTempPath(), "BirthdayReminder-update-" + Guid.NewGuid().ToString("N"), release.FileName);
            }

            await RunUpdateRequest("Updates.Downloading", async cancel =>
            {
                if (!paths.IsPortable)
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                await applicationUpdates.Download(release, destination, cancel);
                if (exiting)
                    return;
                if (paths.IsPortable)
                    ReportUpdateStatus("Updates.ZipSaved");
                else
                {
                    pendingInstaller = destination;
                    ExitApplication();
                }
            });
        }

        private async Task RunUpdateRequest(string status, Func<CancellationToken, Task> action)
        {
            if (updating)
                return;
            updating = true;
            ReportUpdateStatus(status);
            using (var cancel = new CancellationTokenSource())
            {
                FormClosedEventHandler closing = (sender, args) => cancel.Cancel();
                FormClosed += closing;
                try
                {
                    await action(cancel.Token);
                }
                catch (Exception error)
                {
                    if (!NetworkRequestError(error))
                        throw;
                    if (!exiting)
                        ReportUpdateStatus("Updates.Failed", ui.Message(error));
                }
                finally
                {
                    FormClosed -= closing;
                    updating = false;
                    if (!exiting)
                        UpdateApplicationStatus();
                }
            }
        }

        internal void LaunchPendingInstaller()
        {
            if (pendingInstaller == null)
                return;
            try
            {
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                    "/i \"" + pendingInstaller + "\"") { UseShellExecute = false };
                using (Process installer = Process.Start(start)) { }
            }
            catch (Win32Exception error)
            {
                MessageBox.Show(T("Updates.InstallerFailed", pendingInstaller, ui.Message(error)),
                    T("App.Name"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
