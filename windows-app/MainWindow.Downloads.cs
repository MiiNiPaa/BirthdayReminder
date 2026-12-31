using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private static readonly int[] DownloadColumnPercentages = { 32, 16, 21 };
        private readonly PagesCatalogClient pagesCatalog;
        private readonly TabPage downloadsTab = new TabPage();
        private readonly ListView downloadsList = new BufferedListView();
        private readonly Button checkCatalogButton = new MaterialButton(false);
        private readonly Button downloadCatalogButton = new MaterialButton(true);
        private readonly Label downloadsStatus = new Label();
        private List<PagesCatalogEntry> onlineCatalog;
        private HashSet<string> localCatalogDigests = new HashSet<string>(StringComparer.Ordinal);
        private bool downloadsBusy;

        private void BuildDownloadsLayout()
        {
            downloadsTab.BackColor = MaterialStyle.Canvas;
            var content = PageGrid(downloadsTab, 2);
            content.Padding = new Padding(16, 14, 16, 14);
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 106));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var toolbar = new MaterialSurface
            {
                Dock = DockStyle.Fill, Fill = MaterialStyle.Field,
                Margin = new Padding(0, 0, 0, 12), Padding = new Padding(15, 7, 15, 8)
            };
            var actions = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = toolbar.Fill
            };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            checkCatalogButton.Anchor = AnchorStyles.Left;
            downloadCatalogButton.Anchor = AnchorStyles.Right;
            checkCatalogButton.Margin = downloadCatalogButton.Margin = Padding.Empty;
            actions.Controls.Add(checkCatalogButton, 0, 0);
            actions.Controls.Add(downloadCatalogButton, 1, 0);
            TextLabel(downloadsStatus);
            downloadsStatus.ForeColor = Muted;
            downloadsStatus.Margin = new Padding(4, 0, 4, 0);
            actions.Controls.Add(downloadsStatus, 0, 1);
            actions.SetColumnSpan(downloadsStatus, 2);
            toolbar.Controls.Add(actions);
            content.Controls.Add(toolbar, 0, 0);

            var catalogCard = new MaterialSurface
            {
                Dock = DockStyle.Fill, Fill = MaterialStyle.Surface,
                Margin = Padding.Empty, Padding = new Padding(13, 9, 13, 9)
            };
            StyleMaterialList(downloadsList, catalogCard.Fill);
            downloadsList.MultiSelect = true;
            downloadsList.DrawSubItem += DrawDownloadCell;
            downloadsList.SizeChanged += (sender, args) => ResizeDownloadColumns();
            catalogCard.Controls.Add(downloadsList);
            content.Controls.Add(catalogCard, 0, 1);
            downloadsList.SelectedIndexChanged += (sender, args) => UpdateDownloadActions();
            checkCatalogButton.Click += async (sender, args) => await CheckForCatalogUpdates();
            downloadCatalogButton.Click += async (sender, args) => await DownloadSelectedCatalogs();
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
            SetColumns(downloadsList, T("Common.Universe"), T("Downloads.CharacterCount"),
                T("Downloads.BirthdayCount"), T("Downloads.Status"));
            ResizeDownloadColumns();
            UpdateDownloadActions();
        }

        private void ResizeDownloadColumns()
        {
            ResizeColumns(downloadsList, DownloadColumnPercentages);
        }

        private void DrawDownloadCell(object sender, DrawListViewSubItemEventArgs e)
        {
            Color surface = downloadsList.BackColor;
            int selectionOpacity = downloadsList.Enabled ? 16 : 8;
            Color rowFill = e.Item.Selected ? MaterialStyle.Mix(surface, Accent, selectionOpacity) : surface;
            using (var fill = new SolidBrush(rowFill))
                e.Graphics.FillRectangle(fill, e.Bounds);

            if (e.ColumnIndex == 3)
            {
                int padding = downloadsList.Font.Height / 2;
                int width = TextRenderer.MeasureText(e.SubItem.Text, downloadsList.Font).Width + padding * 2;
                var badge = new Rectangle(e.Bounds.Left + 5, e.Bounds.Top + 2,
                    Math.Min(width, e.Bounds.Width - 10), e.Bounds.Height - 4);
                MaterialStyle.PaintShape(e.Graphics, badge, 10, e.SubItem.BackColor, Color.Transparent);
                DrawListCell(e.Graphics, e.SubItem.Text, downloadsList.Font, badge, padding, e.SubItem.ForeColor);
            }
            else
            {
                if (e.ColumnIndex == 0 && e.Item.Selected)
                {
                    var stripe = new Rectangle(e.Bounds.Left, e.Bounds.Top + 3, 3, e.Bounds.Height - 6);
                    MaterialStyle.PaintShape(e.Graphics, stripe, 2, Accent, Color.Transparent);
                }
                DrawListCell(e.Graphics, e.SubItem.Text, downloadsList.Font, e.Bounds, 5,
                    e.ColumnIndex == 0 ? Ink : Muted);
                if (e.ColumnIndex == 0 && e.Item.Focused && downloadsList.Focused)
                    ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -4, -1), Ink, rowFill);
            }
        }

        private void RefreshDownloadRows()
        {
            if (onlineCatalog == null)
                return;

            var selected = new HashSet<string>(SelectedDownloads().Select(entry => entry.UniverseId), StringComparer.Ordinal);
            localCatalogDigests = paths.Catalogs.LocalDigests();
            downloadsList.BeginUpdate();
            downloadsList.Items.Clear();
            foreach (PagesCatalogEntry entry in onlineCatalog.OrderBy(item => item.Name(settings.Language), NameComparer()))
            {
                string revision = paths.Catalogs.DownloadedRevision(entry.UniverseId);
                bool installed = IsCatalogInstalled(entry, revision);
                bool update = !installed && revision != null;
                string status = T(installed ? "Downloads.Installed" : update ? "Downloads.UpdateAvailable" : "Downloads.Available");
                string birthdayCount = entry.BirthdayCount.HasValue ? entry.BirthdayCount.Value.ToString(culture)
                    : T("Downloads.BirthdayCountUnavailable");
                string[] cells = { entry.Name(settings.Language), entry.CharacterCount.ToString(culture), birthdayCount, status };
                var row = new ListViewItem(cells)
                {
                    Tag = entry, UseItemStyleForSubItems = false, ToolTipText = string.Join(Environment.NewLine, cells)
                };
                row.SubItems[3].BackColor = installed ? Color.FromArgb(225, 241, 232)
                    : update ? Color.FromArgb(235, 220, 255) : Color.FromArgb(240, 235, 243);
                row.SubItems[3].ForeColor = installed ? Color.FromArgb(35, 83, 60) : update ? Accent : Muted;
                downloadsList.Items.Add(row);
                row.Selected = selected.Contains(entry.UniverseId);
            }
            downloadsList.EndUpdate();
            ResizeDownloadColumns();
            UpdateDownloadActions();
        }

        private IEnumerable<PagesCatalogEntry> SelectedDownloads()
        {
            return downloadsList.SelectedItems.Cast<ListViewItem>().Select(row => (PagesCatalogEntry)row.Tag);
        }

        private bool IsCatalogInstalled(PagesCatalogEntry entry, string revision)
        {
            return revision == entry.Revision || entry.Files.All(file => localCatalogDigests.Contains(file.Sha256));
        }

        private void UpdateDownloadActions()
        {
            checkCatalogButton.Enabled = !downloadsBusy;
            downloadsList.Enabled = !downloadsBusy;
            if (downloadsBusy)
            {
                downloadCatalogButton.Enabled = false;
                return;
            }

            var selected = SelectedDownloads().ToList();
            int count = selected.Count(CanDownload);
            downloadCatalogButton.Enabled = count > 0;
            downloadCatalogButton.Text = selected.Count > 1 && count > 0 ? T("Downloads.DownloadSelected", count)
                : selected.Count == 1 && paths.Catalogs.DownloadedRevision(selected[0].UniverseId) != null
                    ? T("Downloads.Update") : T("Downloads.Download");
        }

        private bool CanDownload(PagesCatalogEntry entry)
        {
            return !IsCatalogInstalled(entry, paths.Catalogs.DownloadedRevision(entry.UniverseId));
        }

        private Task CheckForCatalogUpdates()
        {
            return RunCatalogRequest(T("Downloads.Loading"), async () =>
            {
                onlineCatalog = await pagesCatalog.GetIndex();
                if (IsDisposed)
                    return;
                RefreshDownloadRows();
                downloadsStatus.Text = T(onlineCatalog.Count == 0 ? "Downloads.Empty" : "Downloads.SelectHint");
            });
        }

        private Task DownloadSelectedCatalogs()
        {
            List<PagesCatalogEntry> selected = SelectedDownloads().Where(CanDownload).ToList();
            if (selected.Count == 0)
                return Task.FromResult(false);
            return RunCatalogRequest(T("Downloads.CheckingFiles"), async () =>
            {
                var newUniverses = new HashSet<string>(StringComparer.Ordinal);
                var failures = new List<Exception>();
                foreach (PagesCatalogEntry entry in selected)
                {
                    bool firstDownload = paths.Catalogs.DownloadedRevision(entry.UniverseId) == null
                        && !catalog.Universes.Any(universe => universe.Id == entry.UniverseId);
                    try
                    {
                        await pagesCatalog.Download(entry, ui);
                        if (firstDownload)
                            newUniverses.Add(entry.UniverseId);
                    }
                    catch (Exception error)
                    {
                        if (!NetworkRequestError(error))
                            throw;
                        failures.Add(error);
                    }
                    if (IsDisposed)
                        return;
                }

                int installed = selected.Count - failures.Count;
                if (installed > 0)
                    ReloadCatalogWithDownloads(newUniverses);
                if (selected.Count > 1)
                    downloadsStatus.Text = T("Downloads.BatchResult", installed, failures.Count);
                else if (installed > 0)
                    downloadsStatus.Text = T("Downloads.InstalledName", selected[0].Name(settings.Language));
                else
                    downloadsStatus.Text = T("Downloads.Failed", ui.Message(failures[0]));
            });
        }

        private static bool NetworkRequestError(Exception error)
        {
            return StorageError(error) || error is HttpRequestException || error is OperationCanceledException;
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
                if (!NetworkRequestError(error))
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
