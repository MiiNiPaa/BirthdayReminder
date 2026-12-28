using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private readonly PagesCatalogClient pagesCatalog;
        private readonly TabPage downloadsTab = new TabPage();
        private readonly ListView downloadsList = new ListView();
        private readonly Button checkCatalogButton = new Button();
        private readonly Button downloadCatalogButton = new Button();
        private readonly Label downloadsStatus = new Label();
        private List<PagesCatalogEntry> onlineCatalog;
        private HashSet<string> localCatalogDigests = new HashSet<string>(StringComparer.Ordinal);
        private bool downloadsBusy;

        private void BuildDownloadsLayout()
        {
            var content = PageGrid(downloadsTab, 3);
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            StyleButton(checkCatalogButton, false);
            StyleButton(downloadCatalogButton, true);
            actions.Controls.Add(checkCatalogButton);
            actions.Controls.Add(downloadCatalogButton);
            content.Controls.Add(actions, 0, 0);
            TextLabel(downloadsStatus);
            downloadsStatus.ForeColor = Muted;
            content.Controls.Add(downloadsStatus, 0, 1);
            StyleList(downloadsList);
            content.Controls.Add(downloadsList, 0, 2);
            downloadsList.SelectedIndexChanged += (sender, args) => UpdateDownloadActions();
            checkCatalogButton.Click += async (sender, args) => await CheckForCatalogUpdates();
            downloadCatalogButton.Click += async (sender, args) => await DownloadSelectedCatalog();
            tabs.Selected += async (sender, args) =>
            {
                if (args.TabPage == downloadsTab && onlineCatalog == null && !downloadsBusy)
                    await CheckForCatalogUpdates();
            };
        }

        private void LocalizeDownloads()
        {
            downloadsTab.Text = downloadsList.AccessibleName = T("Downloads.Tab");
            checkCatalogButton.Text = T("Downloads.CheckUpdates");
            SetColumns(downloadsList, T("Common.Universe"), T("Downloads.CharacterCount"), T("Downloads.Status"));
            UpdateDownloadActions();
        }

        private void RefreshDownloadRows()
        {
            if (onlineCatalog == null)
                return;

            PagesCatalogEntry selected = SelectedDownload();
            localCatalogDigests = paths.Catalogs.LocalDigests();
            downloadsList.BeginUpdate();
            downloadsList.Items.Clear();
            foreach (PagesCatalogEntry entry in onlineCatalog.OrderBy(item => item.Name(settings.Language), NameComparer()))
            {
                string revision = paths.Catalogs.DownloadedRevision(entry.UniverseId);
                string status = IsCatalogInstalled(entry, revision) ? T("Downloads.Installed")
                    : revision != null ? T("Downloads.UpdateAvailable") : T("Downloads.Available");
                var row = new ListViewItem(new[] { entry.Name(settings.Language), entry.CharacterCount.ToString(culture), status }) { Tag = entry };
                downloadsList.Items.Add(row);
                if (selected != null && selected.UniverseId == entry.UniverseId)
                    row.Selected = true;
            }
            downloadsList.EndUpdate();
            UpdateDownloadActions();
        }

        private PagesCatalogEntry SelectedDownload()
        {
            return downloadsList.SelectedItems.Count == 1 ? (PagesCatalogEntry)downloadsList.SelectedItems[0].Tag : null;
        }

        private bool IsCatalogInstalled(PagesCatalogEntry entry, string revision)
        {
            return revision == entry.Revision || entry.Files.All(file => localCatalogDigests.Contains(file.Sha256));
        }

        private void UpdateDownloadActions()
        {
            PagesCatalogEntry selected = SelectedDownload();
            string revision = selected == null ? null : paths.Catalogs.DownloadedRevision(selected.UniverseId);
            checkCatalogButton.Enabled = !downloadsBusy;
            downloadCatalogButton.Enabled = !downloadsBusy && selected != null && !IsCatalogInstalled(selected, revision);
            downloadCatalogButton.Text = revision != null ? T("Downloads.Update") : T("Downloads.Download");
        }

        private Task CheckForCatalogUpdates()
        {
            return RunCatalogRequest(T("Downloads.Loading"), async () =>
            {
                onlineCatalog = await pagesCatalog.GetIndex();
                if (IsDisposed)
                    return;
                RefreshDownloadRows();
                downloadsStatus.Text = onlineCatalog.Count == 0 ? T("Downloads.Empty") : "";
            });
        }

        private Task DownloadSelectedCatalog()
        {
            PagesCatalogEntry selected = SelectedDownload();
            if (selected == null || IsCatalogInstalled(selected, paths.Catalogs.DownloadedRevision(selected.UniverseId)))
                return Task.FromResult(false);
            return RunCatalogRequest(T("Downloads.CheckingFiles"), async () =>
            {
                await pagesCatalog.Download(selected, ui);
                if (IsDisposed)
                    return;
                ReloadCatalog();
                downloadsStatus.Text = T("Downloads.InstalledName", selected.Name(settings.Language));
            });
        }

        private async Task RunCatalogRequest(string status, Func<Task> action)
        {
            if (downloadsBusy)
                return;
            downloadsBusy = true;
            downloadsStatus.Text = status;
            UpdateDownloadActions();
            try
            {
                await action();
            }
            catch (Exception error)
            {
                if (!(StorageError(error) || error is HttpRequestException || error is OperationCanceledException))
                    throw;
                if (!IsDisposed)
                    downloadsStatus.Text = T("Downloads.Failed", ui.Message(error));
            }
            finally
            {
                downloadsBusy = false;
                if (!IsDisposed)
                    UpdateDownloadActions();
            }
        }
    }
}
