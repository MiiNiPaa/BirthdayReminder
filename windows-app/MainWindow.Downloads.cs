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
        private readonly Button removeCatalogButton = new MaterialButton(false);
        private readonly Label downloadsStatus = new Label();
        private List<PagesCatalogEntry> onlineCatalog;
        private bool downloadsBusy;

        private sealed class DownloadRow
        {
            public string Id;
            public string Name;
            public PagesCatalogEntry Entry;
            public Universe Local;
            public bool Downloaded;
            public bool Installed;
            public bool CanDownload { get { return Entry != null && !Installed; } }
        }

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
                Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, BackColor = toolbar.Fill
            };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            checkCatalogButton.Anchor = AnchorStyles.Left;
            downloadCatalogButton.Anchor = AnchorStyles.Right;
            removeCatalogButton.Anchor = AnchorStyles.Right;
            checkCatalogButton.Margin = downloadCatalogButton.Margin = Padding.Empty;
            removeCatalogButton.Margin = new Padding(8, 0, 8, 0);
            actions.Controls.Add(checkCatalogButton, 0, 0);
            actions.Controls.Add(removeCatalogButton, 1, 0);
            actions.Controls.Add(downloadCatalogButton, 2, 0);
            TextLabel(downloadsStatus);
            downloadsStatus.ForeColor = Muted;
            downloadsStatus.Margin = new Padding(4, 0, 4, 0);
            actions.Controls.Add(downloadsStatus, 0, 1);
            actions.SetColumnSpan(downloadsStatus, 3);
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
            removeCatalogButton.Click += (sender, args) => ConfirmRemoveSelectedCatalogs();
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
            removeCatalogButton.Text = T("Downloads.RemoveSelected");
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
            var selected = new HashSet<string>(SelectedDownloads().Select(row => row.Id), StringComparer.Ordinal);
            var entries = (onlineCatalog ?? Enumerable.Empty<PagesCatalogEntry>()).ToDictionary(entry => entry.UniverseId, StringComparer.Ordinal);
            var downloaded = new HashSet<string>(paths.Catalogs.DownloadedIds(ui), StringComparer.Ordinal);
            var localDigests = entries.Count == 0 ? new HashSet<string>(StringComparer.Ordinal) : paths.Catalogs.LocalDigests();
            var local = catalog.Universes.ToDictionary(universe => universe.Id, StringComparer.Ordinal);
            var rows = new List<DownloadRow>();
            foreach (string id in entries.Keys.Union(downloaded, StringComparer.Ordinal))
            {
                PagesCatalogEntry entry;
                Universe universe;
                entries.TryGetValue(id, out entry);
                local.TryGetValue(id, out universe);
                bool hasDownload = downloaded.Contains(id);
                rows.Add(new DownloadRow
                {
                    Id = id, Name = entry != null ? entry.Name(settings.Language) : universe == null ? id : universe.Name,
                    Entry = entry, Local = universe, Downloaded = hasDownload,
                    Installed = entry == null || (hasDownload && paths.Catalogs.DownloadedRevision(id) == entry.Revision)
                        || entry.Files.All(file => localDigests.Contains(file.Sha256))
                });
            }
            downloadsList.BeginUpdate();
            downloadsList.Items.Clear();
            foreach (DownloadRow item in rows.OrderBy(row => row.Name, NameComparer()))
            {
                bool installed = item.Installed;
                bool update = !installed && item.Downloaded;
                string status = T(installed ? "Downloads.Installed" : update ? "Downloads.UpdateAvailable" : "Downloads.Available");
                int? characterCount = item.Entry != null ? item.Entry.CharacterCount
                    : item.Local == null ? (int?)null : item.Local.Characters.Count;
                int? birthdayCount = item.Entry != null ? item.Entry.BirthdayCount
                    : item.Local == null ? (int?)null : item.Local.Characters.Count(character => character.Birthday.IsAnnual);
                string unavailable = T("Downloads.BirthdayCountUnavailable");
                string[] cells = { item.Name, characterCount.HasValue ? characterCount.Value.ToString(culture) : unavailable,
                    birthdayCount.HasValue ? birthdayCount.Value.ToString(culture) : unavailable, status };
                var row = new ListViewItem(cells)
                {
                    Tag = item, UseItemStyleForSubItems = false, ToolTipText = string.Join(Environment.NewLine, cells)
                };
                row.SubItems[3].BackColor = installed ? Color.FromArgb(225, 241, 232)
                    : update ? Color.FromArgb(235, 220, 255) : Color.FromArgb(240, 235, 243);
                row.SubItems[3].ForeColor = installed ? Color.FromArgb(35, 83, 60) : update ? Accent : Muted;
                downloadsList.Items.Add(row);
                row.Selected = selected.Contains(item.Id);
            }
            downloadsList.EndUpdate();
            ResizeDownloadColumns();
            UpdateDownloadActions();
        }

        private IEnumerable<DownloadRow> SelectedDownloads()
        {
            return downloadsList.SelectedItems.Cast<ListViewItem>().Select(row => (DownloadRow)row.Tag);
        }

        private void UpdateDownloadActions()
        {
            checkCatalogButton.Enabled = !downloadsBusy;
            downloadsList.Enabled = !downloadsBusy;
            var selected = SelectedDownloads().ToList();
            int count = selected.Count(row => row.CanDownload);
            removeCatalogButton.Enabled = !downloadsBusy && selected.Any(row => row.Downloaded);
            downloadCatalogButton.Enabled = !downloadsBusy && count > 0;
            downloadCatalogButton.Text = selected.Count > 1 && count > 0 ? T("Downloads.DownloadSelected", count)
                : selected.Count == 1 && selected[0].Downloaded && selected[0].Entry != null
                    ? T("Downloads.Update") : T("Downloads.Download");
        }

        private Task CheckForCatalogUpdates()
        {
            return RunCatalogRequest(T("Downloads.Loading"), async () =>
            {
                onlineCatalog = await pagesCatalog.GetIndex();
                if (IsDisposed)
                    return;
                RefreshDownloadRows();
                downloadsStatus.Text = T(downloadsList.Items.Count == 0 ? "Downloads.Empty" : "Downloads.SelectHint");
            });
        }

        private Task DownloadSelectedCatalogs()
        {
            List<PagesCatalogEntry> selected = SelectedDownloads().Where(row => row.CanDownload).Select(row => row.Entry).ToList();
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

        private void ConfirmRemoveSelectedCatalogs()
        {
            var selected = SelectedDownloads().Where(row => row.Downloaded).ToList();
            if (downloadsBusy || selected.Count == 0)
                return;

            if (MessageBox.Show(this, T("Downloads.RemoveConfirm", selected.Count), T("Downloads.RemoveSelected"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                RemoveDownloads(selected.Select(row => row.Id).ToList());
        }

        private void RemoveDownloads(IList<string> ids)
        {
            int removed = 0;
            Exception failure = null;
            foreach (string id in ids)
            {
                try
                {
                    paths.Catalogs.RemoveDownload(id);
                    removed++;
                }
                catch (Exception error)
                {
                    if (!StorageError(error))
                        throw;
                    failure = error;
                }
            }

            if (removed > 0)
            {
                ReloadCatalog();
                RefreshVisibleCard();
            }
            downloadsStatus.Text = failure == null ? T("Downloads.Removed", removed)
                : T("Downloads.RemoveFailed", removed, ids.Count - removed, ui.Message(failure));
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
