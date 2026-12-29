// The Checkup window: pick the game, see every check as a card with a tick box,
// fix the ticked ones, undo the last fix. All work runs off the UI thread.
// Admin rights are asked for only when the ticked fixes must write somewhere
// Windows protects; then the program restarts itself elevated with --apply.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TvCheckup
{
    sealed class Row
    {
        public FixResult R;
        public TableLayoutPanel Card;
        public CheckBox Box;
        public Label Title, Summary, Pill;
        public LinkLabel More;
    }

    sealed class MainForm : Form
    {
        readonly string startGame;
        List<string> autoApply;
        bool autoUndo;

        Context ctx;
        readonly List<Row> rows = new List<Row>();
        readonly List<string> known = new List<string>();
        ComboBox gameBox;
        Button browseBtn, checkBtn, undoBtn, fixBtn;
        Label infoLabel, statusLabel;
        Panel scroll;
        bool busy, fillingCombo, gameRunning;

        float k = 1f;
        internal static float TestScale;   // tests only: Mono has no DPI scaling
        int S(int v) { return (int)Math.Round(v * k); }

        public MainForm(string game, List<string> apply, bool undo)
        {
            startGame = game; autoApply = apply; autoUndo = undo;

            SuspendLayout();
            TvStyle.ApplyForm(this, AppInfo.Name + " " + AppInfo.Version + (Platform.IsElevated() ? "  (administrator)" : ""), AppInfo.AppIcon());
            AutoScaleDimensions = new SizeF(96f, 96f);
            ClientSize = new Size(880, 680);
            MinimumSize = new Size(640, 480);

            // Middle: the list of checks.
            scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(14, 8, 14, 4) };
            scroll.Resize += (s, e) => FitText();
            Resize += (s, e) => FitText();
            Controls.Add(scroll);

            // Bottom: status line and the buttons.
            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 4, RowCount = 1, Padding = new Padding(14, 10, 14, 12), BackColor = Color.White };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusLabel = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = TvStyle.Muted, AutoEllipsis = true };
            checkBtn = TvStyle.SecondaryButton("Check again");
            undoBtn = TvStyle.SecondaryButton("Undo last fix");
            fixBtn = TvStyle.PrimaryButton("Fix selected");
            fixBtn.Width = 160;
            // A flat button keeps its colour when disabled, so grey it out by hand.
            fixBtn.EnabledChanged += (s, e) => fixBtn.BackColor = fixBtn.Enabled ? TvStyle.Accent : Color.FromArgb(205, 205, 205);
            foreach (var b in new[] { checkBtn, undoBtn, fixBtn }) b.Margin = new Padding(8, 0, 0, 0);
            bottom.Controls.Add(statusLabel, 0, 0);
            bottom.Controls.Add(checkBtn, 1, 0);
            bottom.Controls.Add(undoBtn, 2, 0);
            bottom.Controls.Add(fixBtn, 3, 0);
            bottom.Paint += (s, e) => { using (var p = new Pen(TvStyle.CardLine)) e.Graphics.DrawLine(p, 0, 0, bottom.Width, 0); };
            Controls.Add(bottom);

            // Under the header: which install we are checking.
            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 2, Padding = new Padding(14, 12, 14, 2) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var gameLabel = new Label { Text = "Game folder:", AutoSize = true, Anchor = AnchorStyles.Left, Font = TvStyle.Ui(9.5f, FontStyle.Bold), Margin = new Padding(0, 0, 8, 0) };
            gameBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 8, 0) };
            browseBtn = TvStyle.SecondaryButton("Browse...");
            browseBtn.Height = 28; browseBtn.Width = 100; browseBtn.Margin = new Padding(0);
            infoLabel = new Label { AutoSize = true, ForeColor = TvStyle.Muted, Margin = new Padding(0, 6, 0, 0) };
            top.Controls.Add(gameLabel, 0, 0);
            top.Controls.Add(gameBox, 1, 0);
            top.Controls.Add(browseBtn, 2, 0);
            top.Controls.Add(infoLabel, 0, 1);
            top.SetColumnSpan(infoLabel, 3);
            Controls.Add(top);

            Controls.Add(TvStyle.MakeHeader(AppInfo.Name,
                "Checks your game for the community's settings and fixes what you tick. Everything is backed up first.",
                Logo.Render(96)));

            ResumeLayout(false);
            PerformLayout();

            gameBox.SelectedIndexChanged += (s, e) => { if (!fillingCombo && gameBox.SelectedItem != null) Rescan(gameBox.SelectedItem.ToString()); };
            browseBtn.Click += (s, e) => Browse();
            checkBtn.Click += (s, e) => Rescan(ctx != null ? ctx.Game : startGame);
            undoBtn.Click += (s, e) => Undo(false);
            fixBtn.Click += (s, e) => Fix(false);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            k = TestScale > 0 ? TestScale : CurrentAutoScaleDimensions.Width / 96f;
            if (k <= 0) k = 1f;
            // Never open bigger than the screen (small laptops at 125%+).
            var wa = Screen.FromControl(this).WorkingArea;
            if (Width > wa.Width || Height > wa.Height)
            {
                Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
                Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Rescan(startGame);
        }

        // ------------------------------------------------------------ checking
        void SetBusy(bool on, string text)
        {
            busy = on;
            UseWaitCursor = on;
            foreach (var c in new Control[] { gameBox, browseBtn, checkBtn, undoBtn, fixBtn }) c.Enabled = !on;
            foreach (var r in rows) r.Box.Enabled = !on && r.R.Status == FixStatus.Fix;
            if (text != null) statusLabel.Text = text;
            if (!on) UpdateButtons();
        }

        async void Rescan(string game)
        {
            if (busy) return;
            SetBusy(true, "Checking your game...");
            Context c = null; List<FixResult> res = null; Exception err = null; bool running = false, mustPick = false;
            await Task.Run(() =>
            {
                try
                {
                    c = Engine.BuildContext(game);
                    // Several installs and no choice made yet: the player picks, we don't guess.
                    mustPick = string.IsNullOrEmpty(game) && c.Games.Count > 1;
                    if (c.HasGame && !mustPick)
                    {
                        res = Engine.Scan(c);
                        running = Platform.IsGameRunning(Engine.Sub(c.Game, "Program/Bin/" + Engine.ExeName));
                    }
                }
                catch (Exception ex) { err = ex; }
            });
            ctx = mustPick ? null : c; gameRunning = running;
            if (err != null) { SetBusy(false, "The check failed: " + err.Message); ShowRows(null); return; }
            if (mustPick)
            {
                foreach (string g in c.Games)
                    if (!known.Any(x => string.Equals(x, g, StringComparison.OrdinalIgnoreCase))) known.Add(g);
                fillingCombo = true;
                gameBox.Items.Clear();
                foreach (string g in known) gameBox.Items.Add(g);
                gameBox.SelectedIndex = -1;
                fillingCombo = false;
                ShowRows(null);
                infoLabel.Text = c.Games.Count + " Tribes installs found. Pick the one you play in the list above: nothing is checked or changed until you do.";
                infoLabel.ForeColor = TvStyle.Warn;
                SetBusy(false, "Waiting for you to pick an install.");
                string chosen;
                using (var pick = new PickInstallDialog(c.Games, c.Shortcuts))
                    chosen = pick.ShowDialog(this) == DialogResult.OK ? pick.Chosen : null;
                if (chosen != null) Rescan(chosen);
                return;
            }

            foreach (string g in c.Games.Concat(new[] { c.Game }))
                if (!string.IsNullOrEmpty(g) && !known.Any(x => string.Equals(x, g, StringComparison.OrdinalIgnoreCase))) known.Add(g);
            fillingCombo = true;
            gameBox.Items.Clear();
            foreach (string g in known) gameBox.Items.Add(g);
            int idx = c.HasGame ? known.FindIndex(x => string.Equals(x, c.Game, StringComparison.OrdinalIgnoreCase)) : -1;
            gameBox.SelectedIndex = idx;
            fillingCombo = false;

            ShowRows(res);
            if (!c.HasGame)
            {
                infoLabel.Text = "Couldn't find Tribes: Vengeance. Click Browse and pick the game's folder (the one with the Program folder inside).";
                infoLabel.ForeColor = TvStyle.Bad;
                SetBusy(false, "");
                return;
            }

            var notes = new List<string>();
            if (known.Count > 1) notes.Add("Checking the install you picked (" + known.Count + " found; switch above).");
            string from = Engine.RelocatedFrom(c.Game);
            if (from != "") notes.Add("This is the copy the Checkup made from " + from + ". Start it with the \"" + System.IO.Path.GetFileNameWithoutExtension(Engine.ShortcutName) + "\" shortcut on your desktop.");
            if (c.ExistingCopy != "") notes.Add("The Checkup already copied this install to " + c.ExistingCopy + ": play and fix that one instead.");
            if (c.InProgramFiles) notes.Add("This copy is in a folder Windows protects.");
            if (running) notes.Add("Tribes is running from here: close it before fixing, or it will overwrite the changes when it quits.");
            infoLabel.Text = notes.Count > 0 ? string.Join("  ", notes) : "Found the game.";
            infoLabel.ForeColor = running ? TvStyle.Bad : TvStyle.Muted;

            int todo = res.Count(r => r.Status == FixStatus.Fix);
            SetBusy(false, todo == 0 ? "Everything checks out." : todo + " thing(s) can be fixed. The ticked ones are what we recommend.");

            // Restarted with admin rights to finish a fix or undo the person already asked for.
            if (autoApply != null)
            {
                var ids = autoApply; autoApply = null;
                foreach (var r in rows) if (r.R.Status == FixStatus.Fix) r.Box.Checked = ids.Contains(r.R.Id);
                Fix(true);
            }
            else if (autoUndo) { autoUndo = false; Undo(true); }
        }

        // ------------------------------------------------------------ the cards
        void ShowRows(List<FixResult> results)
        {
            scroll.SuspendLayout();
            foreach (Control c in scroll.Controls.Cast<Control>().ToList()) c.Dispose();
            scroll.Controls.Clear();
            rows.Clear();
            if (results != null)
            {
                // Things to fix first, then the optional ones, then what's already fine.
                var ordered = results.Where(r => r.Status == FixStatus.Fix && r.DefaultOn)
                    .Concat(results.Where(r => r.Status == FixStatus.Fix && !r.DefaultOn))
                    .Concat(results.Where(r => r.Status != FixStatus.Fix)).ToList();
                foreach (var r in ordered) rows.Add(MakeRow(r));
                // Dock=Top stacks in reverse order of adding.
                for (int i = rows.Count - 1; i >= 0; i--)
                {
                    scroll.Controls.Add(rows[i].Card);
                    if (i > 0) scroll.Controls.Add(new Panel { Dock = DockStyle.Top, Height = S(8) });
                }
            }
            scroll.ResumeLayout(true);
            FitText();
            scroll.AutoScrollPosition = new Point(0, 0);
            UpdateButtons();
        }

        Row MakeRow(FixResult r)
        {
            var row = new Row { R = r };
            bool fix = r.Status == FixStatus.Fix;
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, RowCount = 3, BackColor = TvStyle.Card, Padding = new Padding(S(10), S(9), S(12), S(9)) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.Paint += (s, e) => { using (var p = new Pen(fix ? (r.DefaultOn ? TvStyle.Warn : TvStyle.CardLine) : TvStyle.CardLine)) e.Graphics.DrawRectangle(p, 0, 0, t.Width - 1, t.Height - 1); };
            if (fix && r.DefaultOn) t.Paint += (s, e) => { using (var b = new SolidBrush(TvStyle.Warn)) e.Graphics.FillRectangle(b, 0, 0, S(4), t.Height); };

            row.Box = new CheckBox { AutoSize = true, Enabled = fix, Checked = fix && r.DefaultOn, Margin = new Padding(S(2), S(3), S(8), 0) };
            row.Title = new Label { Text = r.Title, AutoSize = true, Font = TvStyle.Ui(10f, FontStyle.Bold), ForeColor = fix ? Color.FromArgb(25, 25, 25) : Color.FromArgb(80, 80, 80), Margin = new Padding(0, S(2), S(8), 0) };
            row.Summary = new Label { Text = Cap(r.Summary), AutoSize = true, ForeColor = fix ? Color.FromArgb(60, 60, 60) : TvStyle.Muted, Margin = new Padding(0, S(3), 0, 0) };
            row.More = new LinkLabel { Text = "What is this?", AutoSize = true, LinkColor = TvStyle.AccentDark, ActiveLinkColor = TvStyle.Accent, Margin = new Padding(0, S(3), 0, 0) };
            row.Pill = MakePill(r);

            t.Controls.Add(row.Box, 0, 0);
            t.Controls.Add(row.Title, 1, 0);
            t.Controls.Add(row.Pill, 2, 0);
            t.Controls.Add(row.Summary, 1, 1);
            t.SetColumnSpan(row.Summary, 2);
            t.Controls.Add(row.More, 1, 2);
            row.Card = t;

            EventHandler toggle = (s, e) => { if (row.Box.Enabled) row.Box.Checked = !row.Box.Checked; };
            row.Title.Click += toggle;
            row.Summary.Click += toggle;
            if (fix) { row.Title.Cursor = Cursors.Hand; row.Summary.Cursor = Cursors.Hand; }
            row.Box.CheckedChanged += (s, e) => UpdateButtons();
            row.More.LinkClicked += (s, e) => Explain(r);
            return row;
        }

        Label MakePill(FixResult r)
        {
            string text; Color back, fore = Color.White;
            if (r.Status == FixStatus.Ok) { text = "OK"; back = TvStyle.Ok; }
            else if (r.Status == FixStatus.NotApplicable) { text = "SKIPPED"; back = Color.FromArgb(150, 150, 150); }
            else if (r.DefaultOn) { text = "NEEDS FIXING"; back = TvStyle.Warn; }
            else { text = "CHECK THIS"; back = Color.FromArgb(255, 238, 214); fore = TvStyle.Warn; }
            return new Label { Text = text, AutoSize = true, BackColor = back, ForeColor = fore, Font = TvStyle.Ui(8.5f, FontStyle.Bold), Padding = new Padding(S(8), S(2), S(8), S(3)), Margin = new Padding(0, S(1), 0, 0), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        }

        static string Cap(string s) { return string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        // Long titles and summaries wrap to the window's width.
        void FitText()
        {
            if (infoLabel != null) infoLabel.MaximumSize = new Size(Math.Max(S(200), ClientSize.Width - S(28)), 0);
            if (rows.Count == 0) return;
            int inner = scroll.ClientSize.Width - scroll.Padding.Horizontal;
            foreach (var row in rows)
            {
                int boxW = row.Box.PreferredSize.Width + row.Box.Margin.Horizontal;
                int textW = Math.Max(S(120), inner - row.Card.Padding.Horizontal - boxW - 2);
                int pillW = row.Pill.PreferredSize.Width + row.Pill.Margin.Horizontal;
                row.Title.MaximumSize = new Size(Math.Max(S(100), textW - pillW - row.Title.Margin.Horizontal), 0);
                row.Summary.MaximumSize = new Size(textW - row.Summary.Margin.Horizontal, 0);
            }
        }

        void UpdateButtons()
        {
            if (busy) return;
            bool has = ctx != null && ctx.HasGame;
            fixBtn.Enabled = has && rows.Any(r => r.Box.Enabled && r.Box.Checked);
            undoBtn.Enabled = has && SafeCanUndo(ctx.Game);
            checkBtn.Enabled = true;
            browseBtn.Enabled = true;
            gameBox.Enabled = known.Count > 0;
        }

        static bool SafeCanUndo(string game) { try { return Engine.CanUndo(game); } catch { return false; } }

        void Explain(FixResult r)
        {
            string body = r.Why;
            if (!string.IsNullOrEmpty(r.Detail)) body += "\r\n\r\nWhat the check found on your PC:\r\n" + r.Detail;
            using (var d = new TextDialog(r.Title, body, null, null)) d.ShowDialog(this);
        }

        void Browse()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Pick the Tribes: Vengeance folder (the one with the Program folder inside).", ShowNewFolderButton = false })
            {
                if (ctx != null && ctx.HasGame) dlg.SelectedPath = ctx.Game;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                // Accept the game folder, its Program folder, or Program\Bin.
                string p = dlg.SelectedPath;
                for (int i = 0; i < 3 && p != null; i++)
                {
                    if (Engine.IsGame(p)) { Rescan(p); return; }
                    var parent = Directory.GetParent(p); p = parent != null ? parent.FullName : null;
                }
                MessageBox.Show(this, "That folder doesn't have Program\\Bin\\" + Engine.ExeName + " in it.\r\nPick the main Tribes Vengeance folder.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ------------------------------------------------------------ fixing
        static string Quote(string path) { return "\"" + path.TrimEnd('\\') + "\""; }

        bool RunningNow()
        {
            bool running = false;
            try { running = Platform.IsGameRunning(Engine.Sub(ctx.Game, "Program/Bin/" + Engine.ExeName)); } catch { }
            if (running)
                MessageBox.Show(this, "Tribes: Vengeance is running from this folder.\r\nClose the game first: it saves its settings when it quits, which would undo the fixes.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return running;
        }

        async void Fix(bool already)
        {
            if (busy || ctx == null || !ctx.HasGame) return;
            var chosen = rows.Where(r => r.Box.Enabled && r.Box.Checked).ToList();
            if (chosen.Count == 0) { statusLabel.Text = "Tick at least one fix first."; return; }
            if (RunningNow()) return;
            var ids = chosen.Select(r => r.R.Id).ToList();

            bool admin;
            try { admin = Engine.NeedsAdmin(ctx, ids); } catch { admin = false; }
            if (!already)
            {
                string msg = "These will be fixed:\r\n\r\n" + string.Join("\r\n", chosen.Select(r => "  - " + r.R.Title));
                if (Engine.Relocating(ctx, ids))
                {
                    msg += "\r\n\r\nThe game will be copied to " + ctx.Destination + " first, and the fixes go into the copy. Your original install isn't changed." +
                           "\r\n\r\nAfterwards, play the copy with the new desktop shortcut \"" + Path.GetFileNameWithoutExtension(Engine.ShortcutName) + "\".";
                    var old = Engine.OwnShortcutsFor(ctx.Game, ctx.Shortcuts);
                    if (old.Count > 0) msg += " Your own shortcut" + (old.Count > 1 ? "s (" : " (") + string.Join(", ", old.Select(o => Path.GetFileNameWithoutExtension(o.Path))) + ") will still start the old copy in Program Files.";
                }
                msg += "\r\n\r\nEverything is backed up first. Undo last fix puts it all back.";
                if (admin) msg += "\r\n\r\n" + (ids.Contains("hosts") || ids.Contains("hostsadd") ? "Windows' hosts file" : "The game's folder") + " is protected by Windows, so Windows will ask for admin permission for this step.";
                if (MessageBox.Show(this, msg, AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            }
            if (admin)
            {
                var p = Platform.RelaunchElevated("--game " + Quote(ctx.Game) + " --apply " + string.Join(",", ids));
                if (p == null) { statusLabel.Text = "Admin permission was declined, so nothing was changed."; return; }
                Close();
                return;
            }

            SetBusy(true, "Fixing...");
            ApplyResult res = null; Exception err = null;
            var c = ctx;
            Action<string> progress = s => BeginInvoke((Action)(() => statusLabel.Text = s));
            await Task.Run(() => { try { res = Engine.Apply(c, ids, progress); } catch (Exception ex) { err = ex; } });
            SetBusy(false, null);

            if (err != null)
            {
                string backup = SafeCanUndo(c.Game) ? "\r\n\r\nAnything changed before the error was backed up. Undo last fix puts it back." : "";
                MessageBox.Show(this, "The fix stopped with an error:\r\n\r\n" + err.Message + backup, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Rescan(c.Game);
                return;
            }
            string text = string.Join("\r\n", res.Log.Select(l => "- " + l)) + "\r\n\r\nBackup of everything changed:\r\n" + res.BackupRoot;
            bool moved = !string.Equals(res.Game, c.Game, StringComparison.OrdinalIgnoreCase);
            if (moved)
            {
                // What to play from now on goes first, where it can't be missed.
                string top = "YOUR FIXED GAME IS THE COPY IN:\r\n  " + res.Game + "\r\n\r\n";
                if (res.ShortcutMade != "")
                    top += "START IT WITH THE NEW DESKTOP SHORTCUT \"" + Path.GetFileNameWithoutExtension(res.ShortcutMade) + "\":\r\n  " + res.ShortcutMade;
                else
                    top += "The desktop shortcut couldn't be made (see below). Make one to:\r\n  " + Engine.Sub(res.Game, "Program/Bin/" + Engine.ExeName);
                top += Engine.OldShortcutNote(c.Game, c.Shortcuts) + "\r\n\r\n" + Engine.OldInstallNote(c.Game, res.CopiedBytes);
                text = top + "\r\n\r\n------------------------------\r\nWhat was done:\r\n" + text;
            }
            string backupRoot = res.BackupRoot, made = res.ShortcutMade;
            string head = res.Failed.Count == 0 ? "Done" : "Done, but " + res.Failed.Count + " fix(es) failed (see below)";
            using (var d = moved && made != ""
                ? new TextDialog(head, text, "Show the new shortcut", () => ShowFile(made))
                : new TextDialog(head, text, "Open backup folder", () => OpenFolder(backupRoot))) d.ShowDialog(this);
            Rescan(res.Game);
        }

        async void Undo(bool already)
        {
            if (busy || ctx == null || !ctx.HasGame || !SafeCanUndo(ctx.Game)) return;
            if (RunningNow()) return;
            if (!already && MessageBox.Show(this, "Put back everything the last fix changed in\r\n" + ctx.Game + " ?", AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            bool undoAdmin;
            try { undoAdmin = Engine.UndoNeedsAdmin(ctx.Game); } catch { undoAdmin = false; }
            if (undoAdmin)
            {
                var p = Platform.RelaunchElevated("--game " + Quote(ctx.Game) + " --undo");
                if (p == null) { statusLabel.Text = "Admin permission was declined, so nothing was changed."; return; }
                Close();
                return;
            }
            SetBusy(true, "Undoing...");
            List<string> lines = null; Exception err = null; string game = ctx.Game;
            await Task.Run(() => { try { lines = Engine.UndoLast(game); } catch (Exception ex) { err = ex; } });
            SetBusy(false, null);
            if (err != null) MessageBox.Show(this, "Undo stopped with an error:\r\n\r\n" + err.Message + "\r\n\r\nThe backup copies are still in the tv-checkup-backup folder inside the game.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            else using (var d = new TextDialog("Undone", string.Join("\r\n", lines.Select(l => "- " + l)), null, null)) d.ShowDialog(this);
            Rescan(game);
        }

        // Opens the folder with the file selected.
        static void ShowFile(string path)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); } catch { }
        }

        static void OpenFolder(string path)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); } catch { }
        }
    }

    // Shown when the game is installed more than once: the player says which copy
    // to check. Nothing is preselected, and each copy lists the shortcuts that start it.
    sealed class PickInstallDialog : Form
    {
        public string Chosen;

        public PickInstallDialog(List<string> games, List<ShortcutInfo> shortcuts)
        {
            SuspendLayout();
            TvStyle.ApplyForm(this, "Which Tribes do you play?", null);
            AutoScaleDimensions = new SizeF(96f, 96f);
            ShowIcon = false; ShowInTaskbar = false; MinimizeBox = false; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(700, 520);
            MinimumSize = new Size(480, 360);

            var list = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, Padding = new Padding(16, 10, 16, 6) };
            list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var ok = TvStyle.PrimaryButton("Check this one"); ok.Width = 150; ok.Enabled = false;
            ok.EnabledChanged += (s, e) => ok.BackColor = ok.Enabled ? TvStyle.Accent : Color.FromArgb(205, 205, 205);
            ok.BackColor = Color.FromArgb(205, 205, 205);
            var radios = new List<RadioButton>();
            foreach (string g in games)
            {
                var lines = new List<string>();
                var scs = Engine.ShortcutsFor(g, shortcuts);
                if (scs.Count == 0) lines.Add("No shortcut starts this copy.");
                foreach (var sc in scs)
                    lines.Add("Shortcut \"" + Path.GetFileNameWithoutExtension(sc.Path) + "\"" + (Engine.IsOurShortcut(sc) ? " (made by the Checkup)" : "") +
                              ":  " + (string.IsNullOrEmpty(sc.Arguments) ? "no options" : sc.Arguments) + "\r\n      " + sc.Path);
                var last = Engine.LastRun(g);
                lines.Add(last > DateTime.MinValue ? "Last started: " + last.ToLocalTime().ToString("d MMM yyyy, HH:mm") : "No sign it has been started.");
                if (Engine.IsProtected(g)) lines.Add("In a folder Windows protects (Program Files).");
                string from = Engine.RelocatedFrom(g);
                if (from != "") lines.Add("A copy the Checkup made from " + from + ".");

                var rb = new RadioButton { Text = g, AutoSize = true, Font = TvStyle.Ui(10f, FontStyle.Bold), Checked = false, Margin = new Padding(0, 8, 0, 0) };
                var info = new Label { Text = string.Join("\r\n", lines), AutoSize = true, ForeColor = Color.FromArgb(70, 70, 70), Margin = new Padding(20, 2, 0, 6), MaximumSize = new Size(640, 0) };
                string game = g;
                rb.CheckedChanged += (s, e) => { if (rb.Checked) { Chosen = game; ok.Enabled = true; } };
                info.Click += (s, e) => rb.Checked = true;
                list.Controls.Add(rb); list.Controls.Add(info);
                radios.Add(rb);
            }
            Controls.Add(list);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12, 10, 12, 12), BackColor = Color.White };
            ok.DialogResult = DialogResult.OK;
            var cancel = TvStyle.SecondaryButton("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(ok); bar.Controls.Add(cancel);
            Controls.Add(bar);

            var intro = new Label { Text = "Tribes is installed more than once on this PC. Pick the copy you actually play: only that one gets checked and fixed. The others aren't touched.", Dock = DockStyle.Top, AutoSize = false, Height = 52, Padding = new Padding(16, 10, 16, 0), ForeColor = Color.FromArgb(40, 40, 40) };
            var head = new Label { Text = "Which Tribes do you play?", Dock = DockStyle.Top, Height = 44, Padding = new Padding(16, 0, 12, 0), TextAlign = ContentAlignment.MiddleLeft, Font = TvStyle.Ui(12f, FontStyle.Bold), ForeColor = TvStyle.HeaderText, BackColor = TvStyle.HeaderBack };
            var line = new Panel { Dock = DockStyle.Top, Height = 3, BackColor = TvStyle.Accent };
            Controls.Add(intro); Controls.Add(line); Controls.Add(head);
            AcceptButton = ok; CancelButton = cancel;
            ResumeLayout(false);
            PerformLayout();
            // Labels wrap to the dialog's width.
            Resize += (s, e) => { foreach (Control c in list.Controls) if (c is Label) c.MaximumSize = new Size(Math.Max(200, list.ClientSize.Width - list.Padding.Horizontal - c.Margin.Horizontal - SystemInformation.VerticalScrollBarWidth), 0); };
            OnResize(EventArgs.Empty);
        }
    }

    // A simple read-only text window in the same style: the "What is this?" help and results.
    sealed class TextDialog : Form
    {
        public TextDialog(string title, string body, string extraText, Action extra)
        {
            SuspendLayout();
            TvStyle.ApplyForm(this, title, null);
            AutoScaleDimensions = new SizeF(96f, 96f);
            ShowIcon = false; ShowInTaskbar = false; MinimizeBox = false; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(640, 440);
            MinimumSize = new Size(420, 300);

            var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Color.White, Font = TvStyle.Ui(10f), Text = body.Replace("\r\n", "\n").Replace("\n", "\r\n") };
            var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 12, 10), BackColor = Color.White };
            holder.Controls.Add(box);
            Controls.Add(holder);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12, 10, 12, 12) };
            var ok = TvStyle.PrimaryButton("OK"); ok.Width = 110; ok.DialogResult = DialogResult.OK;
            bar.Controls.Add(ok);
            if (extra != null)
            {
                var b = TvStyle.SecondaryButton(extraText); b.Width = 170; b.Click += (s, e) => extra();
                bar.Controls.Add(b);
            }
            Controls.Add(bar);

            var head = new Label { Text = title, Dock = DockStyle.Top, Height = 44, Padding = new Padding(16, 0, 12, 0), TextAlign = ContentAlignment.MiddleLeft, Font = TvStyle.Ui(12f, FontStyle.Bold), ForeColor = TvStyle.HeaderText, BackColor = TvStyle.HeaderBack, AutoEllipsis = true };
            var line = new Panel { Dock = DockStyle.Top, Height = 3, BackColor = TvStyle.Accent };
            Controls.Add(line);
            Controls.Add(head);
            AcceptButton = ok; CancelButton = ok;
            ResumeLayout(false);
            PerformLayout();
            box.SelectionStart = 0; box.SelectionLength = 0;
        }
    }
}
