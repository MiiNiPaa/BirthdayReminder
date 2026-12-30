using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace BirthdayReminder
{
    internal sealed partial class MainWindow
    {
        private readonly TabPage birthdayCharacterTab = new TabPage();
        private CharacterSheet birthdayCharacterSheet;
        private BirthdayEvent openedCharacter;

        private void OpenCharacter(BirthdayEvent birthday)
        {
            openedCharacter = birthday;
            if (birthdayCharacterSheet == null)
            {
                birthdayCharacterSheet = new CharacterSheet(this);
                birthdayCharacterSheet.OverrideChanged += mode =>
                    ChangeCharacterOverride(openedCharacter.Universe, openedCharacter.Character, mode);
                birthdayCharacterTab.BackColor = MaterialStyle.Canvas;
                birthdayCharacterTab.Padding = new Padding(16, 14, 16, 14);
                var card = CreateCharacterSurface();
                card.Controls.Add(birthdayCharacterSheet);
                birthdayCharacterTab.Controls.Add(card);
                tabs.SelectedIndexChanged += (sender, args) =>
                {
                    if (tabs.SelectedTab != birthdayCharacterTab && tabs.TabPages.Contains(birthdayCharacterTab))
                    {
                        tabs.TabPages.Remove(birthdayCharacterTab);
                        openedCharacter = null;
                    }
                };
            }
            UpdateOpenedCharacter();
            if (!tabs.TabPages.Contains(birthdayCharacterTab))
                tabs.TabPages.Add(birthdayCharacterTab);
            tabs.SelectedTab = birthdayCharacterTab;
            RestoreMainWindow();
        }

        private static MaterialSurface CreateCharacterSurface()
        {
            return new MaterialSurface
            {
                Dock = DockStyle.Fill, Fill = MaterialStyle.Surface, Padding = new Padding(19, 17, 18, 13)
            };
        }

        private void UpdateOpenedCharacter()
        {
            if (openedCharacter == null)
                return;
            Universe universe = openedCharacter.Universe;
            Character character = openedCharacter.Character;
            if (!openedCharacter.IsTest)
            {
                Universe currentUniverse;
                Character current = FindCharacter(universe.Id, character.Id, out currentUniverse);
                if (current != null)
                {
                    universe = currentUniverse;
                    character = current;
                }
            }
            birthdayCharacterTab.Text = T("Common.Character");
            birthdayCharacterSheet.UpdateLocale();
            birthdayCharacterSheet.Bind(universe, character, !openedCharacter.IsTest);
        }

        private Character FindCharacter(string universeId, string characterId, out Universe universe)
        {
            universe = catalog.Universes.FirstOrDefault(item => item.Id == universeId);
            return universe == null ? null : universe.Characters.FirstOrDefault(item => item.Id == characterId);
        }

        private void ChangeCharacterOverride(Universe universe, Character character, string mode)
        {
            if (refreshing)
                return;
            settings.SetCharacterOverride(universe.Id, character.Id, mode);
            CatalogSelectionChanged();
        }

        private sealed class CharacterSheet : TableLayoutPanel
        {
            private readonly MainWindow owner;
            private readonly Label heading = new Label();
            private readonly ComboBox overrideBox = new ComboBox();
            private readonly Label birthdayLabel = new Label();
            private readonly Label birthdayValue = new Label();
            private readonly Label universeLabel = new Label();
            private readonly Label universeValue = new Label();
            private readonly Label appearancesLabel = new Label();
            private readonly Label appearancesValue = new Label();
            private readonly Label descriptionLabel = new Label();
            private readonly Label descriptionValue = new Label();
            private readonly LinkLabel birthdaySource = new LinkLabel();
            private bool binding;

            public event Action<string> OverrideChanged;

            public CharacterSheet(MainWindow owner)
            {
                this.owner = owner;
                Dock = DockStyle.Fill;
                BackColor = MaterialStyle.Surface;
                ColumnCount = 1;
                RowCount = 2;
                ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                RowStyles.Add(new RowStyle(SizeType.AutoSize));
                RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 0, 0, 16) };
                header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
                heading.AutoEllipsis = true;
                heading.UseMnemonic = false;
                heading.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                heading.Font = new Font(owner.Font.FontFamily, 18);
                heading.ForeColor = Ink;
                StyleCombo(overrideBox);
                overrideBox.Dock = DockStyle.None;
                overrideBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                MaterialStyle.StyleComboBox(overrideBox);
                overrideBox.Margin = new Padding(3, 6, 3, 0);
                birthdayValue.ForeColor = MaterialStyle.Primary;
                birthdayValue.Font = new Font(owner.Font.FontFamily, 11, FontStyle.Bold);
                overrideBox.SelectedIndexChanged += (sender, args) =>
                {
                    if (!binding && overrideBox.Enabled && overrideBox.SelectedIndex >= 0 && OverrideChanged != null)
                        OverrideChanged(overrideBox.SelectedIndex == 1 ? "include" : overrideBox.SelectedIndex == 2 ? "exclude" : null);
                };
                header.Controls.Add(heading, 0, 0);
                header.Controls.Add(overrideBox, 1, 0);
                heading.SizeChanged += (sender, args) => FitHeading();
                heading.TextChanged += (sender, args) => FitHeading();
                heading.FontChanged += (sender, args) => FitHeading();
                FitHeading();
                Controls.Add(header, 0, 0);

                var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
                var facts = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 4, 0, 0) };
                facts.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
                facts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                AddFact(facts, birthdayLabel, birthdayValue, 0);
                AddFact(facts, universeLabel, universeValue, 1);
                AddFact(facts, appearancesLabel, appearancesValue, 2);
                AddFact(facts, descriptionLabel, descriptionValue, 3);
                birthdaySource.AutoSize = true;
                birthdaySource.LinkColor = Accent;
                birthdaySource.Margin = new Padding(3, 8, 3, 0);
                birthdaySource.LinkClicked += (sender, args) => OpenBirthdaySource();
                facts.Controls.Add(birthdaySource, 1, 4);
                facts.SizeChanged += (sender, args) =>
                {
                    int[] widths = facts.GetColumnWidths();
                    if (widths.Length > 1)
                    {
                        int width = Math.Max(95, widths[1] - 24);
                        foreach (Label value in new[] { birthdayValue, universeValue, appearancesValue, descriptionValue })
                            value.MaximumSize = new Size(width, 0);
                    }
                };
                scroll.Controls.Add(facts);
                Controls.Add(scroll, 0, 1);
            }

            public void UpdateLocale()
            {
                overrideBox.AccessibleName = owner.T("Character.ReminderPreference");
                binding = true;
                overrideBox.Items.Clear();
                overrideBox.Items.AddRange(new object[] { owner.T("Character.BySeries"),
                    owner.T("Character.Always"), owner.T("Character.Never") });
                binding = false;
                birthdayLabel.Text = owner.T("Character.Birthday");
                universeLabel.Text = owner.T("Common.Universe");
                appearancesLabel.Text = owner.T("Character.Series");
                descriptionLabel.Text = owner.T("Character.Description");
                birthdaySource.Text = owner.T("Character.BirthdaySource");
            }

            public void Bind(Universe universe, Character character, bool editable = true)
            {
                heading.Text = character.Name;
                birthdayValue.Text = owner.FormatBirthday(character.Birthday);
                universeValue.Text = universe.Name;
                appearancesValue.Text = string.Join(Environment.NewLine, universe.Series
                    .Where(series => character.SeriesIds.Contains(series.Id)).OrderBy(series => series.Name, owner.NameComparer()).Select(series => series.Name));
                if (appearancesValue.Text.Length == 0)
                    appearancesValue.Text = owner.T("Character.NoSeries");
                descriptionValue.Text = character.Description;
                descriptionLabel.Visible = descriptionValue.Visible = !string.IsNullOrWhiteSpace(character.Description);
                Uri source;
                bool hasSource = Uri.TryCreate(character.BirthdaySource, UriKind.Absolute, out source)
                    && (source.Scheme == Uri.UriSchemeHttp || source.Scheme == Uri.UriSchemeHttps);
                birthdaySource.Visible = hasSource;
                birthdaySource.Tag = hasSource ? source : null;

                binding = true;
                overrideBox.Enabled = editable;
                string mode = editable ? owner.settings.CharacterOverride(universe.Id, character.Id)
                    : character.Birthday.IsAnnual ? "include" : null;
                overrideBox.SelectedIndex = mode == "include" ? 1 : mode == "exclude" ? 2 : 0;
                binding = false;
            }

            private void FitHeading()
            {
                var available = new Size(Math.Max(1, heading.Width), 0);
                int naturalHeight = TextRenderer.MeasureText(heading.Text, heading.Font, available,
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                heading.Height = Math.Min(heading.Font.Height * 2 + 2, Math.Max(heading.Font.Height + 2, naturalHeight));
            }

            private static void AddFact(TableLayoutPanel facts, Label caption, Label value, int row)
            {
                caption.AutoSize = true;
                caption.ForeColor = Muted;
                caption.Margin = new Padding(3, 4, 4, 11);
                value.AutoSize = true;
                value.Margin = new Padding(3, 4, 3, 11);
                facts.Controls.Add(caption, 0, row);
                facts.Controls.Add(value, 1, row);
            }

            private void OpenBirthdaySource()
            {
                var source = birthdaySource.Tag as Uri;
                if (source == null)
                    return;
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = source.AbsoluteUri, UseShellExecute = true });
                }
                catch (Win32Exception error)
                {
                    MessageBox.Show(owner, owner.ui.Message(error), owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
    }
}
