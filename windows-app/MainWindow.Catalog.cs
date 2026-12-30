using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private readonly Button importButton = new MaterialButton(true);
        private readonly Button reloadButton = new MaterialButton(false);
        private readonly Label searchLabel = new Label();
        private readonly TextBox catalogSearch = new TextBox();
        private readonly CatalogTree catalogTree = new CatalogTree();
        private readonly Label treePlaceholder = new Label();
        private readonly Label characterPlaceholder = new Label();
        private CharacterSheet characterSheet;

        private HashSet<Tuple<string, string, string>> expandedBeforeSearch;
        private Tuple<string, string, string> selectedBeforeSearch;
        private bool searchActive;

        private void BuildCatalogLayout()
        {
            catalogTab.BackColor = MaterialStyle.Canvas;
            var content = PageGrid(catalogTab, 2);
            content.Padding = new Padding(16, 14, 16, 14);
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var toolbar = CatalogColumns();
            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false
            };
            importButton.Margin = new Padding(6, 0, 0, 0);
            reloadButton.Margin = new Padding(6, 0, 0, 0);
            importButton.Click += (sender, args) => Import();
            reloadButton.Click += (sender, args) => ReloadCatalog();
            actions.Controls.Add(importButton);
            actions.Controls.Add(reloadButton);
            toolbar.Controls.Add(actions, 1, 0);
            content.Controls.Add(toolbar, 0, 0);

            var searchField = new MaterialSurface
            {
                Dock = DockStyle.Fill, Fill = MaterialStyle.Field, HighlightFocus = true, Padding = new Padding(13, 4, 13, 4),
                Margin = new Padding(0, 0, 7, 12)
            };
            var search = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = MaterialStyle.Field
            };
            search.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            search.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            search.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            searchLabel.AutoSize = true;
            searchLabel.Anchor = AnchorStyles.Left;
            searchLabel.ForeColor = Muted;
            searchLabel.Margin = new Padding(0, 0, 10, 0);
            searchLabel.Click += (sender, args) => catalogSearch.Focus();
            search.Click += (sender, args) => catalogSearch.Focus();
            catalogSearch.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            catalogSearch.BorderStyle = BorderStyle.None;
            catalogSearch.BackColor = MaterialStyle.Field;
            catalogSearch.ForeColor = Ink;
            catalogSearch.Margin = Padding.Empty;
            catalogSearch.TextChanged += (sender, args) => RebuildCatalogTree();
            catalogSearch.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Escape && catalogSearch.TextLength > 0)
                {
                    catalogSearch.Clear();
                    args.SuppressKeyPress = true;
                }
            };
            search.Controls.Add(searchLabel, 0, 0);
            search.Controls.Add(catalogSearch, 1, 0);
            searchField.Controls.Add(search);
            toolbar.Controls.Add(searchField, 0, 0);

            var panes = CatalogColumns();
            content.Controls.Add(panes, 0, 1);

            var treePanel = new MaterialSurface
            {
                Dock = DockStyle.Fill, Fill = MaterialStyle.Surface, Padding = new Padding(5, 9, 5, 9),
                Margin = new Padding(0, 0, 7, 0)
            };
            TextLabel(treePlaceholder);
            treePlaceholder.TextAlign = ContentAlignment.MiddleCenter;
            treePlaceholder.ForeColor = Muted;
            treePlaceholder.BackColor = MaterialStyle.Surface;
            treePlaceholder.Padding = new Padding(14, 0, 14, 0);
            catalogTree.AfterSelect += (sender, args) =>
            {
                if (!refreshing)
                    UpdateCharacterCard();
            };
            catalogTree.CheckToggled += ToggleCatalogCheck;
            treePanel.Controls.Add(catalogTree);
            treePanel.Controls.Add(treePlaceholder);
            panes.Controls.Add(treePanel, 0, 0);

            var cardPanel = CreateCharacterSurface();
            cardPanel.Margin = new Padding(7, 0, 0, 0);
            TextLabel(characterPlaceholder);
            characterPlaceholder.TextAlign = ContentAlignment.MiddleCenter;
            characterPlaceholder.ForeColor = Muted;
            characterPlaceholder.BackColor = MaterialStyle.Surface;
            characterSheet = new CharacterSheet(this);
            characterSheet.OverrideChanged += mode =>
            {
                var node = catalogTree.SelectedNode as CatalogTreeNode;
                if (node != null && node.Character != null)
                    ChangeCharacterOverride(node.Universe, node.Character, mode);
            };
            cardPanel.Controls.Add(characterSheet);
            cardPanel.Controls.Add(characterPlaceholder);
            panes.Controls.Add(cardPanel, 1, 0);
        }

        private static TableLayoutPanel CatalogColumns()
        {
            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            return columns;
        }

        private void LocalizeCatalog()
        {
            importButton.Text = T("Catalog.Import");
            reloadButton.Text = T("Catalog.Reload");
            searchLabel.Text = T("Catalog.Search");
            catalogSearch.AccessibleName = T("Catalog.SearchNames");
            catalogTree.AccessibleName = T("Catalog.Tree");
            characterPlaceholder.Text = T("Catalog.SelectCharacter");
            characterSheet.UpdateLocale();
        }

        private void RebuildCatalogTree()
        {
            string[] terms = catalogSearch.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            bool filtering = terms.Length != 0;
            var selected = catalogTree.SelectedNode as CatalogTreeNode;
            var selectedKey = selected == null ? null : selected.Key;
            var expanded = new HashSet<Tuple<string, string, string>>(
                catalogTree.Rows.Where(row => row.IsExpanded).Select(row => row.Key));
            if (filtering && !searchActive)
            {
                expandedBeforeSearch = expanded;
                selectedBeforeSearch = selectedKey;
            }
            else if (!filtering && searchActive)
            {
                expanded = expandedBeforeSearch;
                selectedKey = selectedKey ?? selectedBeforeSearch;
            }
            searchActive = filtering;

            bool wasRefreshing = refreshing;
            refreshing = true;
            catalogTree.BeginUpdate();
            try
            {
                catalogTree.Nodes.Clear();
                foreach (Universe universe in catalog.Universes.OrderBy(item => item.Name, NameComparer()))
                {
                    CatalogTreeNode root = UniverseTree(universe, terms);
                    if (root != null)
                        catalogTree.Nodes.Add(root);
                }
                UpdateCatalogMarks();
                var rows = catalogTree.Rows.ToArray();
                foreach (CatalogTreeNode row in rows)
                {
                    if (filtering || expanded.Contains(row.Key))
                        row.Expand();
                }

                if (selectedKey != null)
                {
                    CatalogTreeNode match = rows.FirstOrDefault(row => row.Key.Equals(selectedKey));
                    if (match == null && selectedKey.Item3 != null)
                        match = rows.FirstOrDefault(row => row.Key.Item1 == selectedKey.Item1 && row.Key.Item3 == selectedKey.Item3);
                    if (match != null)
                    {
                        match.EnsureVisible();
                        catalogTree.SelectedNode = match;
                    }
                }
            }
            finally
            {
                catalogTree.EndUpdate();
                refreshing = wasRefreshing;
            }

            catalogTree.Visible = catalogTree.Nodes.Count != 0;
            treePlaceholder.Visible = catalogTree.Nodes.Count == 0;
            treePlaceholder.Text = catalog.Universes.Count == 0 ? T("Catalog.Empty") : T("Catalog.NoMatches");
            UpdateCharacterCard();
        }

        private CatalogTreeNode UniverseTree(Universe universe, string[] terms)
        {
            CompareInfo compare = CultureInfo.InvariantCulture.CompareInfo;
            const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            List<Character> matches = universe.Characters
                .Where(character => terms.All(term => character.SearchNames.Any(name => compare.IndexOf(name, term, options) >= 0)))
                .OrderBy(character => character.Name, NameComparer()).ToList();
            bool filtering = terms.Length != 0;
            if (filtering && matches.Count == 0)
                return null;

            var bySeries = matches.SelectMany(character => character.SeriesIds.Select(id => new { Id = id, Character = character }))
                .ToLookup(entry => entry.Id, entry => entry.Character);
            var root = new CatalogTreeNode(universe);
            foreach (CatalogEntry series in universe.Series.OrderBy(item => item.Name, NameComparer()))
            {
                if (filtering && !bySeries.Contains(series.Id))
                    continue;

                var branch = new CatalogTreeNode(universe, series);
                branch.Nodes.AddRange(bySeries[series.Id].Select(character => new CatalogTreeNode(universe, series, character)).ToArray());
                branch.Text = T("Catalog.SeriesWithCount", series.Name, branch.Nodes.Count);
                branch.ToolTipText = branch.Text;
                root.Nodes.Add(branch);
            }
            foreach (Character character in matches.Where(item => item.SeriesIds.Count == 0))
                root.Nodes.Add(new CatalogTreeNode(universe, character: character));
            return root;
        }

        private void ToggleCatalogCheck(CatalogTreeNode node)
        {
            bool enabled = !node.IsChecked;
            if (node.IsSeries)
            {
                settings.SetSeries(node.Universe.Id, node.Series.Id, enabled);
            }
            else
            {
                settings.SetUniverseEnabled(node.Universe.Id, enabled);
                if (enabled)
                    node.Expand();
            }
            CatalogSelectionChanged(universeChanged: !node.IsSeries);
        }

        private void CatalogSelectionChanged(bool universeChanged = false)
        {
            SaveSettings();
            UpdateCatalogMarks();
            UpdateCharacterCard();
            RefreshToday();
            if (universeChanged)
                RefreshVisibleCard();
            RefreshSchedule();
        }

        private void UpdateCatalogMarks()
        {
            foreach (CatalogTreeNode row in catalogTree.Rows)
            {
                if (row.IsSeries)
                {
                    row.IsChecked = settings.EnabledSeries(row.Universe.Id).Contains(row.Series.Id);
                    string state = row.IsChecked ? T("Selection.SeriesEnabled") : T("Selection.SeriesDisabled");
                    if (!settings.IsUniverseEnabled(row.Universe.Id))
                        state = T("Selection.WithDisabledUniverse", state);
                    row.ToolTipText = T("Common.WithDetail", row.Text, state);
                }
                else if (row.HasCheckbox)
                {
                    row.IsChecked = settings.IsUniverseEnabled(row.Universe.Id);
                    row.ToolTipText = T("Common.WithDetail", row.Text,
                        T(row.IsChecked ? "Selection.UniverseEnabled" : "Selection.UniverseDisabled"));
                }
                else
                {
                    string mode = settings.CharacterOverride(row.Universe.Id, row.Character.Id);
                    SelectionReason reason = ReminderRules.Reason(row.Universe, row.Character, settings);
                    row.Mark = reason == SelectionReason.UniverseDisabled ? "" :
                        mode == "exclude" ? "×" : mode == "include" ? "✓✓" : reason == SelectionReason.SelectedSeries ? "✓" : "";
                    row.ToolTipText = T("Common.WithDetail", row.Text, FormatReason(reason, row.Character));
                }
            }
            catalogTree.Invalidate();
        }

        private void UpdateCharacterCard()
        {
            var node = catalogTree.SelectedNode as CatalogTreeNode;
            Character character = node == null ? null : node.Character;
            characterSheet.Visible = character != null;
            characterPlaceholder.Visible = character == null;
            if (character != null)
                characterSheet.Bind(node.Universe, character);
        }
    }
}
