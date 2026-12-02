using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Project127.Linux
{
    internal sealed class MainForm : Form
    {
        private readonly TextBox game = new TextBox();
        private readonly TextBox prefix = new TextBox();
        private readonly ComboBox retailer = Choices(Settings.Retailers);
        private readonly ComboBox version = Choices(Settings.Versions);
        private readonly ComboBox runner = Choices(Settings.Runners);
        private readonly Label state = new Label { AutoSize = true };
        private readonly TextBox activity = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical
        };
        private readonly Button downgrade = new Button { Text = "Downgrade", AutoSize = true };
        private readonly Button restore = new Button { Text = "Restore original files", AutoSize = true };
        private readonly Button launch = new Button { Text = "&Launch GTA V", AutoSize = true };
        private readonly TableLayoutPanel layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 3, RowCount = 9
        };
        private bool busy;
        private NotesForm notesWindow;

        private static ComboBox Choices(string[] items)
        {
            var control = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            control.Items.AddRange(items);
            control.SelectedIndex = 0;
            return control;
        }

        public MainForm()
        {
            Text = "Project 1.27";
            ClientSize = new Size(710, 410);
            MinimumSize = new Size(600, 360);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int row = 0; row < 8; row++)
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            AddField(0, "GTA V Legacy folder", game, BrowseButton(game));
            AddField(1, "Wine / Proton prefix", prefix, BrowseButton(prefix));
            AddField(2, "Retailer", retailer);
            AddField(3, "Downgrade version", version);
            AddField(4, "Game runner", runner);

            var settingsActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            var detect = new Button { Text = "Detect Steam", AutoSize = true };
            detect.Click += (_, __) => Safe(() =>
            {
                var detected = Settings.Discover();
                if (detected == null)
                    throw new IOException("Steam has no detected GTA V Legacy installation.");
                DisplaySettings(detected);
                ReadSettings().Save();
                RefreshState();
            });
            var save = new Button { Text = "Save settings", AutoSize = true };
            save.Click += (_, __) => Safe(() =>
            {
                ReadSettings().Save();
                Append("Settings saved.");
                RefreshState();
            });
            var saves = new Button { Text = "Save &files…", AutoSize = true };
            saves.Click += (_, __) => Safe(() =>
            {
                using (var dialog = new SavesForm(ReadSettings().Prefix))
                    dialog.ShowDialog(this);
            });
            var notes = new Button { Text = "&Notes…", AutoSize = true };
            notes.Click += (_, __) =>
            {
                if (notesWindow == null || notesWindow.IsDisposed)
                {
                    notesWindow = new NotesForm();
                    notesWindow.Show();
                }
                else
                    notesWindow.Activate();
            };
            var recoverSocialClub = new Button { Text = "Restore Social Club", AutoSize = true };
            recoverSocialClub.Click += (_, __) =>
            {
                if (Confirm("Restore the original Social Club files in the selected Wine or Proton prefix?"))
                    Run(launcher => launcher.RestoreSocialClub(), announceCompletion: false);
            };
            settingsActions.Controls.AddRange(new Control[] { detect, save, saves, notes, recoverSocialClub });
            AddWide(settingsActions, 5);
            state.Margin = new Padding(3, 8, 3, 4);
            AddWide(state, 6);

            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            downgrade.Click += (_, __) =>
            {
                if (Confirm("Apply the selected downgrade? Project 1.27 will keep the original installation files so you can restore them."))
                    Run(launcher => launcher.Downgrade());
            };
            restore.Click += (_, __) =>
            {
                if (Confirm("Restore the GTA V and Social Club files saved by Project 1.27?"))
                    Run(launcher => launcher.Restore());
            };
            launch.Click += (_, __) => Run(launcher => launcher.Launch(warning =>
                (bool)Invoke(new Func<string, bool>(ConfirmOfflineLaunch), warning)), announceCompletion: false);
            var verify = new Button { Text = "Verify downgrade", AutoSize = true };
            verify.Click += (_, __) => Run(launcher => launcher.Verify(), announceCompletion: false);
            actions.Controls.AddRange(new Control[] { launch, downgrade, verify, restore });
            AddWide(actions, 7);
            AddWide(activity, 8);
            Controls.Add(layout);

            game.TextChanged += (_, __) => RefreshState();
            retailer.SelectedIndexChanged += (_, __) =>
            {
                if ((string)retailer.SelectedItem == "Rockstar" && (string)runner.SelectedItem == "steam")
                    runner.SelectedItem = "umu-run";
            };
            Shown += (_, __) => Safe(() =>
            {
                DisplaySettings(Settings.Load());
                RefreshState();
            });
            FormClosing += (_, arguments) => arguments.Cancel = busy;
        }

        private void AddField(int row, string label, Control control, Button browse = null)
        {
            layout.Controls.Add(new Label { Text = label, Anchor = AnchorStyles.Left, AutoSize = true }, 0, row);
            control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            layout.Controls.Add(control, 1, row);
            if (browse != null)
                layout.Controls.Add(browse, 2, row);
        }

        private void AddWide(Control control, int row)
        {
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 3);
        }

        private Button BrowseButton(TextBox field)
        {
            var button = new Button { Text = "Browse…", AutoSize = true };
            button.Click += (_, __) =>
            {
                using (var dialog = new FolderBrowserDialog { ShowNewFolderButton = false })
                {
                    if (Directory.Exists(field.Text))
                        dialog.SelectedPath = field.Text;
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        field.Text = dialog.SelectedPath;
                }
            };
            return button;
        }

        private void DisplaySettings(Settings settings)
        {
            game.Text = settings.Game;
            prefix.Text = settings.Prefix;
            retailer.SelectedItem = Settings.Retailers.Contains(settings.Retailer) ? settings.Retailer : "Steam";
            version.SelectedItem = Settings.Versions.Contains(settings.Version) ? settings.Version : "127";
            runner.SelectedItem = Settings.Runners.Contains(settings.Runner) ? settings.Runner : "steam";
        }

        private Settings ReadSettings()
        {
            return new Settings
            {
                Game = game.Text.Trim(), Prefix = prefix.Text.Trim(), Retailer = (string)retailer.SelectedItem,
                Version = (string)version.SelectedItem, Runner = (string)runner.SelectedItem
            };
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this, message, Text, MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question) == DialogResult.OK;
        }

        private bool ConfirmOfflineLaunch(string warning)
        {
            return MessageBox.Show(this, warning + Environment.NewLine + "Try to launch anyway?",
                "Rockstar offline sign-in", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void Append(string message)
        {
            activity.AppendText(message + Environment.NewLine);
        }

        private void RefreshState()
        {
            if (busy)
                return;
            try
            {
                state.Text = new Launcher(ReadSettings(), Append).Describe();
            }
            catch (Exception error)
            {
                state.Text = error.Message;
            }
        }

        private void Safe(Action action)
        {
            try { action(); }
            catch (Exception error) { ShowError(error); }
        }

        private void ShowError(Exception error)
        {
            Append(error.Message);
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private async void Run(Action<Launcher> operation, bool announceCompletion = true)
        {
            if (busy)
                return;
            busy = true;
            layout.Enabled = false;
            try
            {
                Settings configuration = ReadSettings();
                var progress = new Progress<string>(Append);
                await Task.Run(() =>
                {
                    configuration.Save();
                    operation(new Launcher(configuration, ((IProgress<string>)progress).Report));
                });
                if (announceCompletion)
                    Append("Done.");
            }
            catch (Exception error)
            {
                ShowError(error);
            }
            finally
            {
                layout.Enabled = true;
                busy = false;
                RefreshState();
            }
        }
    }
}
