using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Project127.Linux
{
    internal sealed class SavesForm : Form
    {
        private static readonly Regex Slot = new Regex(@"^SGTA500(?:0[0-9]|1[0-5])$", RegexOptions.IgnoreCase);
        private static readonly string[] SlotNames = Enumerable.Range(0, 16)
            .Select(number => "SGTA500" + number.ToString("00")).ToArray();
        private readonly ComboBox profile = new ComboBox { Dock = DockStyle.Top };
        private readonly ListBox slots = new ListBox { Dock = DockStyle.Fill };
        private readonly Label status = new Label { AutoSize = true };
        private readonly Button export = new Button { Text = "Export selected save…", AutoSize = true };
        private readonly Button import = new Button { Text = "Import save…", AutoSize = true };
        private readonly Button practice = new Button { Text = "&Practice saves…", AutoSize = true };
        private bool downloading;

        public SavesForm(string prefix)
        {
            Text = "GTA V save files";
            ClientSize = new Size(650, 360);
            MinimumSize = new Size(480, 280);
            StartPosition = FormStartPosition.CenterParent;
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 5
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = "GTA V profile folder", AutoSize = true }, 0, 0);
            layout.Controls.Add(profile, 0, 1);
            layout.Controls.Add(slots, 0, 2);
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            var browse = new Button { Text = "Browse profiles…", AutoSize = true };
            actions.Controls.AddRange(new Control[] { browse, import, export, practice });
            layout.Controls.Add(actions, 0, 3);
            layout.Controls.Add(status, 0, 4);
            Controls.Add(layout);

            profile.TextChanged += (_, __) => Safe(RefreshSlots);
            slots.SelectedIndexChanged += (_, __) => export.Enabled = slots.SelectedItem != null;
            import.Click += (_, __) => Safe(Import);
            export.Click += (_, __) => Safe(Export);
            practice.Click += (_, __) => BrowsePracticeSaves();
            browse.Click += (_, __) =>
            {
                using (var dialog = new FolderBrowserDialog { ShowNewFolderButton = false })
                {
                    if (Directory.Exists(profile.Text))
                        dialog.SelectedPath = profile.Text;
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        profile.Text = dialog.SelectedPath;
                }
            };
            Shown += (_, __) => Safe(() =>
            {
                profile.Items.AddRange(GtaProfiles.Discover(prefix));
                if (profile.Items.Count > 0)
                    profile.SelectedIndex = 0;
                RefreshSlots();
            });
        }

        private void RefreshSlots()
        {
            slots.Items.Clear();
            bool valid = Path.IsPathRooted(profile.Text) && Directory.Exists(profile.Text);
            if (valid)
                slots.Items.AddRange(Directory.GetFiles(profile.Text)
                    .Select(Path.GetFileName).Where(name => Slot.IsMatch(name)).OrderBy(name => name).ToArray());
            import.Enabled = valid;
            practice.Enabled = valid && !downloading;
            export.Enabled = false;
            status.Text = valid ? slots.Items.Count + " save files" : "Choose your GTA V profile folder.";
        }

        private void Import()
        {
            using (var dialog = new OpenFileDialog { Title = "Import a GTA V save file", Filter = "GTA V saves (SGTA5*)|SGTA5*|All files|*" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                string filename = Path.GetFileName(dialog.FileName);
                if (!Slot.IsMatch(filename))
                    throw new IOException("Choose a GTA V save file with a slot name such as SGTA50000.");
                string source = FileSystem.CanonicalPath(dialog.FileName);
                SaveToSlot(filename.ToUpperInvariant(), temporary => File.Copy(source, temporary), source);
            }
        }

        private void SaveToSlot(string filename, Action<string> prepare, string source = null)
        {
            string directory = FileSystem.CanonicalPath(profile.Text);
            string target = FileSystem.Find(directory, filename);
            if (target == source)
                throw new IOException("The selected save already belongs to this profile.");
            bool replace = File.Exists(target);
            if (replace && MessageBox.Show(this, "Replace " + Path.GetFileName(target) +
                    "? The current save will be backed up in this profile.", Text,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;

            Launcher.RequireIdle();
            string temporary = Path.Combine(directory, ".p127-save-" + Guid.NewGuid().ToString("N"));
            try
            {
                prepare(temporary);
                if (replace)
                {
                    string backup = target + ".p127-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".bak";
                    File.Copy(target, backup);
                    FileSystem.Rename(temporary, target);
                }
                else
                    File.Move(temporary, target);
            }
            finally
            {
                File.Delete(temporary);
            }
            RefreshSlots();
            status.Text = "Imported " + Path.GetFileName(target);
        }

        private async void BrowsePracticeSaves()
        {
            downloading = true;
            practice.Enabled = false;
            status.Text = "Checking the practice save pack…";
            try
            {
                var saves = await Task.Run(() =>
                {
                    var components = new Components(Path.Combine(Settings.Cache, "components"));
                    return new PracticeSaves(components.PreparePracticeSaves(_ => { }));
                });
                if (!IsDisposed && Path.IsPathRooted(profile.Text) && Directory.Exists(profile.Text))
                    Safe(() => SelectPracticeSave(saves));
            }
            catch (Exception error)
            {
                if (!IsDisposed)
                    MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                downloading = false;
                if (!IsDisposed)
                {
                    practice.Enabled = Path.IsPathRooted(profile.Text) && Directory.Exists(profile.Text);
                    if (status.Text == "Checking the practice save pack…")
                        Safe(RefreshSlots);
                }
            }
        }

        private void SelectPracticeSave(PracticeSaves saves)
        {
            using (var chooser = new Form
            {
                Text = "Practice saves", ClientSize = new Size(630, 410),
                StartPosition = FormStartPosition.CenterParent, MinimumSize = new Size(430, 300)
            })
            {
                var titles = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
                titles.Items.AddRange(saves.Titles());
                titles.SelectedIndex = 0;
                var destination = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                destination.Items.AddRange(SlotNames);
                string available = SlotNames.FirstOrDefault(name => !File.Exists(FileSystem.Find(profile.Text, name)));
                destination.SelectedItem = available ?? SlotNames[0];
                var choose = new Button { Text = "Import", DialogResult = DialogResult.OK, AutoSize = true };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
                var controls = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
                controls.Controls.AddRange(new Control[]
                    { new Label { Text = "Save slot", AutoSize = true }, destination, choose, cancel });
                chooser.Controls.Add(titles);
                chooser.Controls.Add(controls);
                chooser.AcceptButton = choose;
                chooser.CancelButton = cancel;
                if (chooser.ShowDialog(this) == DialogResult.OK)
                    SaveToSlot((string)destination.SelectedItem,
                        path => saves.Extract((string)titles.SelectedItem, path));
            }
        }

        private void Export()
        {
            string filename = (string)slots.SelectedItem;
            using (var dialog = new SaveFileDialog { Title = "Export GTA V save", FileName = filename, AddExtension = false })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                string source = FileSystem.Find(profile.Text, filename);
                if (source == Path.GetFullPath(dialog.FileName))
                    throw new IOException("Choose an export destination outside the active save file.");
                File.Copy(source, dialog.FileName, true);
                status.Text = "Exported " + filename;
            }
        }

        private void Safe(Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
