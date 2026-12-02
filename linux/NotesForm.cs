using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Project_127.Overlay;

namespace Project127.Linux
{
    internal sealed class NotesForm : Form
    {
        private readonly RichTextBox body = new RichTextBox
        {
            Dock = DockStyle.Fill, ReadOnly = true, WordWrap = true, DetectUrls = false,
            ScrollBars = RichTextBoxScrollBars.Vertical
        };
        private readonly Label chapter = new Label { AutoSize = true, Margin = new Padding(4, 7, 4, 0) };
        private readonly Button previous = new Button { Text = "Previous chapter", AutoSize = true, Enabled = false };
        private readonly Button next = new Button { Text = "Next chapter", AutoSize = true, Enabled = false };
        private readonly Button reload = new Button { Text = "Reload", AutoSize = true, Enabled = false };
        private readonly Timer refreshClock = new Timer { Interval = 1000 };
        private readonly Font readingFont;
        private DynamicText notes;
        private string currentFile;

        static NotesForm()
        {
            DynamicText.registerVarGetter("ctime", () => DateTime.Now.ToLongTimeString());
        }

        public NotesForm()
        {
            Text = "Speedrun notes";
            ClientSize = new Size(660, 480);
            MinimumSize = new Size(440, 300);
            StartPosition = FormStartPosition.CenterScreen;
            readingFont = new Font(Font.FontFamily, 12);
            body.Font = readingFont;
            body.AccessibleName = "Chapter text";

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 2
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var controls = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            var open = new Button { Text = "&Open…", AutoSize = true };
            var example = new Button { Text = "&Example", AutoSize = true };
            var pin = new CheckBox { Text = "Always on top", AutoSize = true, Margin = new Padding(6, 7, 4, 0) };
            controls.Controls.AddRange(new Control[] { open, example, reload, previous, next, pin, chapter });
            layout.Controls.Add(controls, 0, 0);
            layout.Controls.Add(body, 0, 1);
            Controls.Add(layout);

            open.Click += (_, __) => OpenNotes();
            example.Click += (_, __) => LoadNotes(null);
            reload.Click += (_, __) => LoadNotes(currentFile, keepChapter: true);
            previous.Click += (_, __) => MoveChapter(false);
            next.Click += (_, __) => MoveChapter(true);
            pin.CheckedChanged += (_, __) => TopMost = pin.Checked;
            refreshClock.Tick += (_, __) =>
            {
                if (body.SelectionLength == 0)
                    RenderChapter(false);
            };
        }

        internal static DynamicText Parse(string text)
        {
            var parsed = new DynamicText();
            parsed.parse(text.Replace("\r\n", "\n").Replace('\r', '\n'));
            return parsed;
        }

        private void OpenNotes()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "Open speedrun notes", Filter = "Note files (*.txt)|*.txt|All files|*"
            })
            {
                if (currentFile != null)
                    dialog.InitialDirectory = Path.GetDirectoryName(currentFile);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    LoadNotes(dialog.FileName);
            }
        }

        private void LoadNotes(string path, bool keepChapter = false)
        {
            try
            {
                string contents;
                if (path == null)
                {
                    using (var source = typeof(NotesForm).Assembly.GetManifestResourceStream("ExampleNote.txt"))
                    using (var reader = new StreamReader(source))
                        contents = reader.ReadToEnd();
                }
                else
                    contents = File.ReadAllText(path);

                var loaded = Parse(contents);
                if (keepChapter && notes != null)
                    loaded.getChapterByName(notes.getChapterName());
                notes = loaded;
                currentFile = path;
                Text = (path == null ? "Example note file" : Path.GetFileName(path)) + " — Speedrun notes";
                previous.Enabled = next.Enabled = reload.Enabled = true;
                refreshClock.Enabled = contents.Contains("$ctime");
                RenderChapter(true);
                body.Focus();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                MessageBox.Show(this, error.Message, "Speedrun notes", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void MoveChapter(bool forward)
        {
            if (notes == null)
                return;
            if (forward)
                notes.nextChapter();
            else
                notes.prevChapter();
            RenderChapter(true);
            body.Focus();
        }

        private void RenderChapter(bool newChapter)
        {
            if (notes == null)
                return;
            string content = notes.frame();
            string name = notes.getChapterName();
            chapter.Text = name == "base" ? "Start" : name;
            if (newChapter || !string.Equals(body.Text, content, StringComparison.Ordinal))
            {
                int firstVisible = newChapter ? 0 : body.GetCharIndexFromPosition(new Point(2, 2));
                body.Text = content;
                body.Select(Math.Min(firstVisible, body.TextLength), 0);
                body.ScrollToCaret();
            }
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            switch (keys)
            {
                case Keys.Control | Keys.Left: MoveChapter(false); return true;
                case Keys.Control | Keys.Right: MoveChapter(true); return true;
                case Keys.Control | Keys.O: OpenNotes(); return true;
                case Keys.Control | Keys.R:
                    if (notes != null)
                        LoadNotes(currentFile, keepChapter: true);
                    return true;
                default: return base.ProcessCmdKey(ref message, keys);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                refreshClock.Dispose();
            base.Dispose(disposing);
            if (disposing)
                readingFont?.Dispose();
        }
    }
}
