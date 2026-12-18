// BetterIcon's own updates in the window: the note beside the version, what is new since this version, and the update in
// place. Setup does the replacing: it closes BetterIcon, installs the new version and opens BetterIcon again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    public static class UpdateTexts
    {
        public const string Note = "Update available", NoteTip = "BetterIcon {0} is available. Click to see what's new and to update.";
        // The Settings page.
        public const string Setting = "Check for BetterIcon updates", SettingHint = "Look for a newer version when BetterIcon starts and every few hours. Nothing is installed until you choose it.";
        public const string Latest = " You have the latest version.", Offered = " BetterIcon {0} is available.", Skipped = " You skipped BetterIcon {0}.";
        public const string NotReady = " BetterIcon {0} is out, but can't be installed yet.", Unreached = " The last check got no answer.";
        public const string On = "BetterIcon checks for its own updates.", Off = "BetterIcon no longer checks for its own updates.";
        public const string CheckNow = "Look for a new version", CheckNowHint = "Ask GitHub now instead of waiting for the next check.", CheckNowOff = "Turn on Check for BetterIcon updates to use this.";
        public const string CheckNowButton = "Check now", CheckNowBusy = "Checking...", CheckNowTip = "Asks GitHub at once whether a newer BetterIcon is out.";
        public const string Checking = "Looking for a newer version of BetterIcon...", NoAnswer = "GitHub didn't answer. Check your connection and try again.";
        public const string Version = "BetterIcon {0}", VersionHint = "You have {0}. See what's new, and update when you like.", VersionSkipped = "You skipped this one. See what's new, and update when you like.";
        public const string VersionButton = "What's new...", VersionTip = "Shows what is new since your version and offers to update.";
        // The dialog.
        public const string Title = "BetterIcon update", Heading = "BetterIcon {0} is available", Since = "You have {0}. What's new since your version:";
        public const string NotesLoading = "Loading what's new...", NotesFailed = "Couldn't load what's new. Read it on GitHub, or update anyway.", NotesEmpty = "This release has no list of what's new.";
        public const string Page = "All release notes on GitHub", PageTip = "Opens BetterIcon's releases in your browser.";
        public const string Now = "Update now", NowTip = "Downloads BetterIcon {0}, closes BetterIcon, installs it and opens it again. Your settings, packs and icons stay as they are.";
        public const string NotBySetup = "This copy wasn't installed with Setup, so it can't update itself.", Download = "Open download page", DownloadTip = "Opens the page with Setup for BetterIcon {0} in your browser.";
        public const string Later = "Later", LaterTip = "Closes this. Update available stays beside the version.", LaterSkippedTip = "Closes this. BetterIcon {0} stays skipped.";
        public const string Skip = "Skip this update", SkipTip = "Hides Update available until a version after {0} comes out. Settings still offers this one.";
        public const string Unskip = "Stop skipping", UnskipTip = "Closes this and shows Update available beside the version again.";
        public const string SkipDone = "Skipped BetterIcon {0}. Settings still offers it.", SkipUndone = "BetterIcon {0} is offered again.";
        public const string Close = "Close", CloseTip = "Closes this.", Gone = "BetterIcon {0} is no longer offered", Newer = "BetterIcon {0} has come out meanwhile, so this now offers that one.";
        // While it updates.
        public const string Cancel = "Cancel", CancelTip = "Stops the update. Nothing has changed yet.";
        public const string Downloading = "Downloading BetterIcon {0}: {1} of {2}", DownloadingSome = "Downloading BetterIcon {0}: {1}", Connecting = "Downloading BetterIcon {0}...";
        public const string Waiting = "Waiting for BetterIcon to finish with your icons...", Installing = "Installing BetterIcon {0}. It closes and opens again by itself.";
        public const string SetupSlow = "Setup hasn't started yet. Keep waiting, or cancel: nothing has changed so far.";
        // How it ended.
        public const string DownloadFailed = "Couldn't download BetterIcon {0}. {1}", TryAgain = "Check your connection and try again.";
        public const string StillBusy = "BetterIcon is still busy with your icons. Try again in a moment.";
        public const string SetupFailed = "Couldn't install BetterIcon {0}: Setup ended with code {1}. You still have {2}.", SetupBlocked = "Couldn't install BetterIcon {0}. {1}", SetupLog = " Setup's log is {0}.";
        public const string SetupStuck = "Setup didn't start, so you still have BetterIcon {0}. Restarting Windows may help.", WrongSetup = "The file isn't the Setup of BetterIcon {0}.";
        public const string Updated = "BetterIcon is now version {0}.", NotUpdated = "Couldn't install BetterIcon {0}. You still have {1}.";
    }

    // What the running version leaves for the next start while Setup replaces it: <state>\app-update.json.
    public sealed class UpdateHandover
    {
        public string From { get; set; }
        public string To { get; set; }
        // The Setup at work: its process and when that started, in ticks.
        public int Setup { get; set; }
        public long SetupStarted { get; set; }
        public static string PathIn(string state) { return Path.Combine(state, "app-update.json"); }
        static UpdateHandover Read(string state)
        {
            string path = PathIn(state);
            try { return !File.Exists(path) || new FileInfo(path).Length > 4096 ? null : new JavaScriptSerializer().Deserialize<UpdateHandover>(File.ReadAllText(path, Encoding.UTF8)); }
            catch (Exception) { return null; }
        }
        public static UpdateHandover Take(string state)
        {
            UpdateHandover left = Read(state);
            Forget(state);
            return left;
        }
        public void Leave(string state) { File.WriteAllText(PathIn(state), new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false)); }
        public static void Forget(string state) { try { if (File.Exists(PathIn(state))) File.Delete(PathIn(state)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        // A copy of the old version that someone opens while Setup installs the new one would be in its way, so it waits until
        // Setup has ended. When its own files are gone by then, Setup has put the new version in its place, and this is that
        // one's program. Null: this copy starts as usual.
        public static string Replacement(string state, string source)
        {
            UpdateHandover left = Read(state);
            Version to = left == null ? null : ReleaseVersion.Parse(left.To);
            if (to == null || ReleaseVersion.Running >= to) return null;
            try {
                if (left.Setup != 0)
                    using (Process setup = Process.GetProcessById(left.Setup))
                        if (setup.StartTime.ToUniversalTime().Ticks == left.SetupStarted) setup.WaitForExit(120000);
            }
            catch (ArgumentException) { } // It has ended.
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            string windows = source.TrimEnd('\\'), version = Path.GetDirectoryName(windows), versions = version == null ? null : Path.GetDirectoryName(version);
            if (versions == null || File.Exists(Path.Combine(windows, "BetterIcon.TrayWorker.ps1"))) return null;
            string program = Path.Combine(versions, ReleaseVersion.Text(to), "Windows", "BetterIcon-Tray.exe");
            return File.Exists(program) ? program : null;
        }
    }

    // The note that an update is available: a filled tag with round ends, so that it stands out beside the version in every
    // color scheme. To the keyboard and to assistive technology it is a link.
    public sealed class UpdateTag : LinkLabel
    {
        bool hot;
        public UpdateTag()
        {
            AutoSize = true; UseMnemonic = false; LinkBehavior = LinkBehavior.NeverUnderline; Tag = "AccentTag"; Cursor = Cursors.Hand;
            Padding = new Padding(10, 4, 10, 4);
            SetStyle(ControlStyles.ResizeRedraw, true);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        // A link is only as large as its words. The whole tag can be clicked.
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && Links.Count > 0 && PointInLink(e.X, e.Y) == null) OnLinkClicked(new LinkLabelLinkClickedEventArgs(Links[0], e.Button));
        }
        // A link marks its focus in a color for the page it lies on. Here that is the tag's own fill, so the mark is drawn below.
        protected override bool ShowFocusCues { get { return false; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!Focused || !base.ShowFocusCues) return;
            AppearancePalette p = AppAppearance.PaletteOf(this);
            SmoothingMode before = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF ring = new RectangleF(2.5F, 2.5F, Math.Max(1, Width - 5.5F), Math.Max(1, Height - 5.5F));
            using (GraphicsPath path = ScrollSkin.Rounded(ring, ring.Height / 2)) using (Pen pen = new Pen(p == null ? SystemColors.HighlightText : p.AccentText)) e.Graphics.DrawPath(pen, path);
            e.Graphics.SmoothingMode = before;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            AppearancePalette p = AppAppearance.PaletteOf(this);
            using (Brush back = new SolidBrush(Parent == null ? BackColor : Parent.BackColor)) e.Graphics.FillRectangle(back, ClientRectangle);
            Color fill = p == null ? SystemColors.Highlight : !Enabled ? AppAppearance.Mix(p.Accent, p.Surface, 0.4) : hot ? p.AccentHover : p.Accent;
            SmoothingMode before = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF shape = new RectangleF(0.5F, 0.5F, Math.Max(1, Width - 1.5F), Math.Max(1, Height - 1.5F));
            using (GraphicsPath path = ScrollSkin.Rounded(shape, shape.Height / 2)) using (Brush brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, path);
            e.Graphics.SmoothingMode = before;
        }
    }

    // What is new since the running version, and what to do about it: update now, later, or never to this one. The window
    // that opened it does the work, and says here how far it is.
    public sealed class UpdateDialog : Form
    {
        readonly string running;
        readonly bool replaces;
        readonly Label heading = new Label(), since = new Label(), notesState = new Label(), message = new Label(), step = new Label();
        readonly RichTextBox notes = new RichTextBox();
        readonly TableLayoutPanel choices = new TableLayoutPanel(), work = new TableLayoutPanel();
        readonly ProgressBar bar = new ThemedProgressBar();
        readonly Button now = new Button(), later = new Button(), skip = new Button(), cancel = new Button();
        readonly ToolTip tips = new ToolTip();
        // Skip this update, or Stop skipping where that stands, was pressed. Whatever else closes the dialog decides nothing.
        public bool SkipChosen { get; private set; }
        // Update now and Cancel keep the dialog open. Page: the releases on GitHub.
        public event Action UpdateChosen, CancelChosen, PageChosen;
        // An update is under way, and whether it can still be stopped.
        public bool Working { get; private set; }
        public bool Cancellable { get { return Working && cancel.Enabled; } }

        // replaces: whether Setup can replace this copy. Otherwise the new version is on the release page.
        public UpdateDialog(string running, bool replaces, Font font)
        {
            this.running = running; this.replaces = replaces;
            Name = "UpdateDialog"; Text = UpdateTexts.Title; Font = font;
            StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
            // The dialog's fonts follow the display's scaling, and so does its size. The screen is asked: a canvas of the dialog's own
            // would create its window now, which takes the focus from BetterIcon's before the dialog shows.
            float scale; using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero)) scale = screen.DpiX / 96F;
            ClientSize = new Size((int)(640 * scale), (int)(500 * scale)); MinimumSize = new Size((int)(540 * scale), (int)(380 * scale));
            TableLayoutPanel layout = new TableLayoutPanel { Name = "UpdateLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(20) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (SizeType size in new[] { SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize })
                layout.RowStyles.Add(new RowStyle(size, size == SizeType.Percent ? 100 : 0));

            foreach (Label line in new[] { heading, since, notesState, message, step }) { line.AutoSize = true; line.UseMnemonic = false; }
            heading.Name = "UpdateHeading"; heading.Font = new Font(font.FontFamily, font.Size + 3F, FontStyle.Bold); heading.Margin = new Padding(0, 0, 0, 4);
            since.Name = "UpdateSince"; since.Tag = "SecondaryText"; since.Text = String.Format(UpdateTexts.Since, running); since.Margin = new Padding(0, 0, 0, 10);
            layout.Controls.Add(heading, 0, 0); layout.Controls.Add(since, 0, 1);

            notes.Name = "UpdateNotes"; notes.AccessibleName = since.Text; notes.Dock = DockStyle.Fill; notes.ReadOnly = true; notes.DetectUrls = false;
            notes.ScrollBars = RichTextBoxScrollBars.Vertical; notes.BorderStyle = BorderStyle.FixedSingle; notes.Margin = new Padding(0, 0, 0, 10); notes.Visible = false;
            notesState.Name = "UpdateNotesState"; notesState.Margin = new Padding(0, 0, 0, 10); notesState.Text = UpdateTexts.NotesLoading;
            Panel news = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10), TabIndex = 4 };
            news.Controls.Add(notes); news.Controls.Add(notesState);
            layout.Controls.Add(news, 0, 2);

            LinkLabel page = new LinkLabel { Name = "UpdatePage", Text = UpdateTexts.Page, AutoSize = true, UseMnemonic = false, LinkBehavior = LinkBehavior.HoverUnderline,
                AccessibleDescription = UpdateTexts.PageTip, Margin = new Padding(0, 0, 0, 14), TabIndex = 5 };
            tips.SetToolTip(page, UpdateTexts.PageTip);
            page.LinkClicked += delegate { if (PageChosen != null) PageChosen(); };
            layout.Controls.Add(page, 0, 3);

            message.Name = "UpdateMessage"; message.Margin = new Padding(0, 0, 0, 12); message.Visible = false;
            layout.Controls.Add(message, 0, 4);

            choices.Name = "UpdateChoices"; choices.Dock = DockStyle.Fill; choices.AutoSize = true; choices.Margin = Padding.Empty; choices.ColumnCount = 3; choices.RowCount = 1; choices.TabIndex = 0;
            choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); choices.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); choices.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Choice(now, "UpdateNow", replaces ? UpdateTexts.Now : UpdateTexts.Download, 0); now.Tag = "PrimaryAction";
            Choice(later, "UpdateLater", UpdateTexts.Later, 1);
            Choice(skip, "UpdateSkip", UpdateTexts.Skip, 2); skip.Anchor = AnchorStyles.Left; skip.Margin = Padding.Empty;
            choices.Controls.Add(skip, 0, 0); choices.Controls.Add(now, 1, 0); choices.Controls.Add(later, 2, 0);
            layout.Controls.Add(choices, 0, 5);

            work.Name = "UpdateWork"; work.Dock = DockStyle.Fill; work.AutoSize = true; work.Margin = Padding.Empty; work.Visible = false; work.ColumnCount = 2; work.RowCount = 2; work.TabIndex = 0;
            work.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); work.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            work.RowStyles.Add(new RowStyle(SizeType.AutoSize)); work.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            step.Name = "UpdateStep"; step.Margin = new Padding(0, 0, 0, 6);
            bar.Name = "UpdateProgress"; bar.Dock = DockStyle.Top; bar.Height = (int)(12 * scale); bar.Maximum = 1000; bar.Margin = Padding.Empty;
            Choice(cancel, "UpdateCancel", UpdateTexts.Cancel, 0); Explain(cancel, UpdateTexts.CancelTip);
            work.Controls.Add(step, 0, 0); work.Controls.Add(bar, 0, 1); work.Controls.Add(cancel, 1, 0); work.SetRowSpan(cancel, 2);
            Controls.Add(layout);

            skip.Click += delegate { SkipChosen = true; Close(); };
            later.Click += delegate { Close(); };
            now.Click += delegate { if (UpdateChosen != null) UpdateChosen(); };
            cancel.Click += delegate { if (Cancellable && CancelChosen != null) CancelChosen(); };
            Keys(now, later);
            // Longer texts wrap at the width the dialog has.
            layout.ClientSizeChanged += delegate { foreach (Label line in new[] { since, message }) line.MaximumSize = new Size(Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal), 0); };
            Shown += delegate { if (choices.Visible) now.Focus(); else cancel.Focus(); };
        }
        void Choice(Button button, string name, string text, int order)
        {
            button.Name = name; button.Text = text; button.UseMnemonic = false; button.AutoSize = true; button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(100, 34); button.Padding = new Padding(10, 3, 10, 3); button.Margin = new Padding(8, 0, 0, 0); button.Anchor = AnchorStyles.Right; button.TabIndex = order;
        }
        void Explain(Button button, string tip) { button.AccessibleDescription = tip; tips.SetToolTip(button, tip); }
        // What Enter and Escape press. A form closes itself for the button it takes for Escape: here the button decides.
        void Keys(Button enter, Button escape)
        {
            AcceptButton = enter; CancelButton = escape;
            if (escape == cancel) cancel.DialogResult = DialogResult.None;
        }
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // A small or strongly scaled screen.
            Size room = Screen.FromControl(Owner ?? (Control)this).WorkingArea.Size;
            if (Width > room.Width || Height > room.Height) { MinimumSize = Size.Empty; Size = new Size(Math.Min(Width, room.Width), Math.Min(Height, room.Height)); CenterToParent(); }
        }
        // The release it is about. skipped: the user skipped this version before, and opened it again from the Settings page.
        public void Offer(AppUpdate update, bool skipped)
        {
            string version = update.VersionText;
            heading.Text = String.Format(UpdateTexts.Heading, version);
            Explain(now, String.Format(replaces ? UpdateTexts.NowTip : UpdateTexts.DownloadTip, version));
            later.Text = skipped ? UpdateTexts.Close : UpdateTexts.Later; Explain(later, String.Format(skipped ? UpdateTexts.LaterSkippedTip : UpdateTexts.LaterTip, version));
            skip.Text = skipped ? UpdateTexts.Unskip : UpdateTexts.Skip; Explain(skip, String.Format(skipped ? UpdateTexts.UnskipTip : UpdateTexts.SkipTip, version));
            if (!replaces) Say(UpdateTexts.NotBySetup, false);
        }
        // The notes, or what stands in their place. After the theme was applied: it gives a text box one color.
        public void ShowNotes(IList<ReleaseNote> list, string state)
        {
            ReleaseNote[] some = (list ?? new ReleaseNote[0]).Where(note => note.Blocks.Length > 0).ToArray();
            if (some.Length > 0) notes.Rtf = ReleaseNotes.Rtf(some, Font.Name, Font.SizeInPoints, notes.ForeColor, notes.ForeColor); else notesState.Text = state;
            notes.Visible = some.Length > 0; notesState.Visible = some.Length == 0;
        }
        // A line above the buttons. failure: something went wrong.
        void Say(string text, bool failure)
        {
            message.Tag = failure ? "ErrorText" : "SecondaryText"; message.Text = text ?? ""; message.Visible = text != null;
            AppearancePalette palette = AppAppearance.PaletteOf(message);
            if (palette != null) AppAppearance.Apply(message, palette);
        }
        void Swap(bool working)
        {
            TableLayoutPanel layout = (TableLayoutPanel)Controls[0], shown = working ? work : choices, hidden = working ? choices : work;
            Working = working;
            if (shown.Parent == layout) return;
            layout.SuspendLayout();
            layout.Controls.Remove(hidden); hidden.Visible = false;
            layout.Controls.Add(shown, 0, 5); shown.Visible = true;
            AppearancePalette palette = AppAppearance.PaletteOf(layout);
            if (palette != null) AppAppearance.Apply(shown, palette);
            layout.ResumeLayout(true);
        }
        // An update is under way: its step, how much of it is done (0 to 1000, or less than 0 when that is not known), and
        // whether it can still be stopped.
        public void ShowStep(string text, int done, bool stoppable)
        {
            if (step.Text != text) step.Text = bar.AccessibleName = text;
            if (done < 0) { if (bar.Style != ProgressBarStyle.Marquee) bar.Style = ProgressBarStyle.Marquee; bar.MarqueeAnimationSpeed = 30; }
            else { if (bar.Style != ProgressBarStyle.Blocks) bar.Style = ProgressBarStyle.Blocks; bar.Value = Math.Min(bar.Maximum, done); }
            if (cancel.Enabled != stoppable) {
                // Without Cancel the focus goes to the notes: the step is what is heard there.
                notes.AccessibleName = stoppable ? since.Text : text;
                cancel.Enabled = cancel.Visible = stoppable;
                if (stoppable && Working) cancel.Focus();
            }
            if (Working) return;
            Say(null, false); Swap(true); Keys(null, cancel); cancel.Focus();
        }
        // The update ended without one: what went wrong, or null after Cancel, and the choices again.
        public void ShowChoices(string failure)
        {
            bar.MarqueeAnimationSpeed = 0; notes.AccessibleName = since.Text;
            Swap(false); Say(failure, true); Keys(now, later);
            Land(now, failure);
        }
        // Gives a button the focus. What has just happened is heard together with it.
        void Land(Button button, string news)
        {
            string tip = tips.GetToolTip(button);
            button.AccessibleDescription = news == null ? tip : news + " " + tip;
            button.Focus();
        }
        // The offer changed while the dialog was open: to a newer release, or to none.
        public void ShowNewer(AppUpdate update)
        {
            string news = String.Format(UpdateTexts.Newer, update.VersionText);
            ShowChoices(null); Offer(update, false); Say(news, false); Land(now, news);
        }
        public void ShowGone(string version)
        {
            ShowChoices(null);
            heading.Text = String.Format(UpdateTexts.Gone, version);
            now.Visible = skip.Visible = false; later.Text = UpdateTexts.Close; Explain(later, UpdateTexts.CloseTip);
            Keys(later, later); Land(later, heading.Text + ".");
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            // While an update runs, the dialog's X is its Cancel button, and nothing once Setup has started. BetterIcon itself
            // closing takes the dialog with it.
            if (!Working || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            if (Cancellable && CancelChosen != null) CancelChosen();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { tips.Dispose(); choices.Dispose(); work.Dispose(); }
            base.Dispose(disposing);
        }
    }

    public sealed partial class LauncherForm
    {
        // ---- BetterIcon's own updates ---------------------------------------------------------------------------------
        // How often GitHub is asked, and how soon again after an answer that cannot be used.
        static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(4), UpdateRetry = TimeSpan.FromMinutes(15);
        // Beside the version at the foot of Manage Icons and of the Settings page, while there is something to offer.
        readonly UpdateTag updateNote = new UpdateTag(), settingsUpdateNote = new UpdateTag();
        readonly ToggleSwitch updateSwitch = new ToggleSwitch();
        readonly Button updateSetting = new Button(), checkNowSetting = new Button();
        // Check now was pressed: the check that ends next says on the status line what it found.
        bool checkingNow;
        System.Windows.Forms.Timer updateTimer;
        ReleaseFeed updateFeed;
        DateTime nextUpdateCheck;
        Task updateCheck = Task.FromResult(0);
        // The question to GitHub that is under way, if any. Turning the switch, Cancel and closing BetterIcon stop it.
        CancellationTokenSource updateAsking;
        // Whether the last check got an answer. Null before the first one ended.
        bool? updateReached;
        // The release newer than this copy that the last answer named, if any.
        AppUpdate appUpdate;
        UpdateDialog updateDialog;
        // Setup is running and may close BetterIcon although the dialog is open. It has asked to.
        bool setupMayClose, closingForUpdate;
        // How long Setup may take to ask before the dialog offers to give it up. It takes a second or two.
        TimeSpan setupPatience = TimeSpan.FromSeconds(30);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        Func<IntPtr> foregroundWindow = GetForegroundWindow;
        UpdateHandover updateHandover;
        // Why the last update failed, shown where it is offered again.
        string updateProblem;
        bool UpdateReady { get { return appUpdate != null && appUpdate.Ready && preferences.CheckForUpdates; } }
        bool UpdateSkipped
        {
            get {
                Version skipped = ReleaseVersion.Parse(preferences.SkippedUpdate);
                return appUpdate != null && skipped != null && appUpdate.Version <= skipped;
            }
        }
        string UpdateFolder { get { return Path.Combine(stateDirectory, "updates"); } }
        string SetupLog { get { return Path.Combine(UpdateFolder, "setup.log"); } }

        void BuildUpdateNotes()
        {
            updateNote.Name = "UpdateNote"; settingsUpdateNote.Name = "SettingsUpdateNote";
            foreach (UpdateTag note in new[] { updateNote, settingsUpdateNote }) {
                note.Text = UpdateTexts.Note; note.Visible = false; appearanceTips.SetToolTip(note, UpdateTexts.Note);
                note.LinkClicked += delegate(object sender, LinkLabelLinkClickedEventArgs e) { if (e.Button == MouseButtons.Left) OpenUpdate(); };
            }
        }
        void ShowUpdateNote()
        {
            bool shown = UpdateReady && !UpdateSkipped;
            foreach (UpdateTag note in new[] { updateNote, settingsUpdateNote }) {
                if (shown) {
                    string tip = String.Format(UpdateTexts.NoteTip, appUpdate.VersionText);
                    note.AccessibleDescription = tip; appearanceTips.SetToolTip(note, tip);
                }
                note.Visible = shown;
            }
            FitVersions();
            UpdateAppSettings();
        }
        // The version stands before the note in its short form where the whole one leaves too little room: at the foot of Manage
        // Icons on a strongly scaled display, where the buttons would be pushed out of the window, and at the foot of Settings,
        // whose status line would be cut.
        void FitVersions()
        {
            bool shown = UpdateReady && !UpdateSkipped;
            string brief = String.Format(UpdateTexts.Version, ReleaseVersion.Text(ReleaseVersion.Running));
            TableLayoutPanel foot = appVersion.Parent as TableLayoutPanel;
            if (foot == null) return;
            int needed = foot.Padding.Horizontal + foot.Controls.Cast<Control>().Sum(item => item.Margin.Horizontal +
                (item == appVersion ? LineWidth(fullVersion, appVersion.Font) : item is Button ? item.Width : item.GetPreferredSize(Size.Empty).Width));
            string fits = shown && needed > foot.ClientSize.Width ? brief : fullVersion, beside = shown ? brief : fullVersion;
            if (appVersion.Text != fits) appVersion.Text = fits;
            if (appSettingsVersion.Text != beside) appSettingsVersion.Text = beside;
        }
        // What the last check found, as the switch's line ends with it. Empty while the checks are off or none has ended.
        string UpdateFound()
        {
            return !preferences.CheckForUpdates || updateReached == null ? "" : updateReached == false ? UpdateTexts.Unreached : appUpdate == null ? UpdateTexts.Latest
                : String.Format(!appUpdate.Ready ? UpdateTexts.NotReady : UpdateSkipped ? UpdateTexts.Skipped : UpdateTexts.Offered, appUpdate.VersionText);
        }
        // What the Settings page says about updates.
        void DescribeUpdates(bool idle)
        {
            updateSwitch.Checked = preferences.CheckForUpdates; updateSwitch.Enabled = idle;
            DescribeSetting("CheckForUpdatesSetting", null, UpdateTexts.SettingHint + UpdateFound());
            // Check now works while the checks are on. While a question is under way it says so, and another press adds none.
            DescribeSetting("CheckNowSetting", null, preferences.CheckForUpdates ? UpdateTexts.CheckNowHint : UpdateTexts.CheckNowOff);
            checkNowSetting.Text = updateAsking != null ? UpdateTexts.CheckNowBusy : UpdateTexts.CheckNowButton;
            checkNowSetting.Enabled = idle && preferences.CheckForUpdates && updateFeed != null;
            OfferSetting("NewVersionSetting", UpdateReady);
            if (UpdateReady) DescribeSetting("NewVersionSetting", String.Format(UpdateTexts.Version, appUpdate.VersionText),
                UpdateSkipped ? UpdateTexts.VersionSkipped : String.Format(UpdateTexts.VersionHint, ReleaseVersion.Text(ReleaseVersion.Running)));
            updateSetting.Enabled = idle;
        }

        // ---- Asking GitHub ----
        void StartUpdateChecks()
        {
            if (updateTimer != null || IsDisposed || Disposing) return;
            // A fixture asks only the feed it names. Without one it has no updates and asks nobody.
            if (fixtureSettings != null && String.IsNullOrWhiteSpace(fixtureSettings.UpdateFeed)) return;
            updateFeed = new ReleaseFeed(fixtureSettings == null ? null : fixtureSettings.UpdateFeed);
            updateTimer = new System.Windows.Forms.Timer { Interval = 60000 };
            updateTimer.Tick += delegate { if (DateTime.UtcNow >= nextUpdateCheck) CheckForAppUpdate(); };
            updateTimer.Start();
            CheckForAppUpdate();
        }
        void StopUpdateChecks()
        {
            if (updateTimer != null) { updateTimer.Stop(); updateTimer.Dispose(); updateTimer = null; }
            StopAsking();
        }
        void StopAsking()
        {
            CancellationTokenSource asking = updateAsking;
            updateAsking = null;
            if (asking != null) asking.Cancel();
        }
        void CheckForAppUpdate()
        {
            if (updateFeed == null || !preferences.CheckForUpdates || updateDialog != null || !updateCheck.IsCompleted || IsDisposed || Disposing) return;
            updateCheck = AskForAppUpdate();
        }
        async Task AskForAppUpdate()
        {
            nextUpdateCheck = DateTime.UtcNow + UpdateInterval;
            bool? reached = await FindAppUpdate();
            // What Check now asked for is told once, by the check that ends next.
            bool told = checkingNow; checkingNow = false;
            if (IsDisposed || Disposing) return;
            if (reached == null) { if (told) UpdateAppSettings(); return; }
            if (reached == false || (appUpdate != null && !appUpdate.Ready)) nextUpdateCheck = DateTime.UtcNow + UpdateRetry;
            if (told) status.Text = reached == false ? UpdateTexts.NoAnswer : UpdateFound().Trim();
            ShowUpdateNote();
            TraceFixture("Update check: " + (reached == false ? "no answer" : appUpdate == null ? "nothing newer" : appUpdate.VersionText + (appUpdate.Ready ? "" : " not ready")));
            // An update that just failed is offered again at once, with the reason. This check ends before the dialog opens.
            if (updateProblem != null && UpdateReady && Visible && CatalogCanChange()) BeginInvoke(new Action(OpenUpdate));
        }
        // Puts the latest release in appUpdate when it is newer than this copy, and null when it is not. False without an
        // answer: what the last one said then still stands. Null when it was stopped or asked again meanwhile.
        async Task<bool?> FindAppUpdate()
        {
            ReleaseFeed feed = updateFeed; AppUpdate known = appUpdate, found = null; bool reached = false;
            using (CancellationTokenSource asking = new CancellationTokenSource(TimeSpan.FromMinutes(2))) {
                updateAsking = asking;
                try { found = await Task.Run(() => LatestUpdate(feed, known, asking.Token)); reached = true; }
                catch (Exception error) { Trace.WriteLine("BetterIcon update check: " + error.Message); }
                if (updateAsking != asking) return null;
                updateAsking = null;
            }
            if (reached) appUpdate = found;
            updateReached = reached;
            return reached;
        }
        static AppUpdate LatestUpdate(ReleaseFeed feed, AppUpdate known, CancellationToken token)
        {
            Version latest = feed.Latest(token);
            if (latest <= ReleaseVersion.Running) return null;
            AppUpdate update = new AppUpdate { Version = latest, FileName = ReleaseFeed.SetupName(latest), Sha256 = feed.SetupChecksum(latest, token) };
            if (known != null && known.Version == latest) update.Notes = known.Notes;
            if (update.Notes != null || !update.Ready) return update;
            // Without its notes the update is offered all the same. The dialog asks for them again.
            try { update.Notes = feed.Notes(ReleaseVersion.Running, latest, token); }
            catch (IOException error) { Trace.WriteLine("BetterIcon release notes: " + error.Message); }
            catch (System.Xml.XmlException error) { Trace.WriteLine("BetterIcon release notes: " + error.Message); }
            return update;
        }
        void SaveUpdateChoice(string result)
        {
            try { WritePreferences(); status.Text = result; }
            catch (IOException) { status.Text = result + LauncherTexts.NotSaved; }
            catch (UnauthorizedAccessException) { status.Text = result + LauncherTexts.NotSaved; }
            ShowUpdateNote();
        }
        // Check now, on the Settings page: GitHub is asked at once, and the status line says what it found. While a check is
        // under way that one answers.
        void CheckNow()
        {
            if (busy || !preferences.CheckForUpdates || updateFeed == null || updateDialog != null) return;
            checkingNow = true;
            status.Text = UpdateTexts.Checking;
            CheckForAppUpdate();
            UpdateAppSettings();
        }
        async void ToggleUpdateChecks()
        {
            preferences.CheckForUpdates = !preferences.CheckForUpdates;
            StopAsking();
            updateReached = null; appUpdate = null;
            SaveUpdateChoice(preferences.CheckForUpdates ? UpdateTexts.On : UpdateTexts.Off);
            if (!preferences.CheckForUpdates) return;
            // The stopped check ends first.
            await updateCheck;
            CheckForAppUpdate();
        }

        // ---- What is new, and updating ----
        void OpenUpdate()
        {
            if (busy || !UpdateReady || updateDialog != null) return;
            if (DialogOpen) { ActivateDialog(); return; }
            bool replaces = InstalledBySetup(), skip, trayEnabled = trayMenu.Enabled;
            trayMenu.Enabled = false;
            using (UpdateDialog dialog = new UpdateDialog(ReleaseVersion.Text(ReleaseVersion.Running), replaces, Font)) {
                updateDialog = dialog;
                try {
                    dialog.PageChosen += delegate { OpenPage(updateFeed.ReleasesPage); };
                    dialog.UpdateChosen += delegate {
                        if (replaces) { var ignored = UpdateInPlace(dialog); }
                        else { OpenPage(updateFeed.ReleasesPage + "/tag/v" + appUpdate.VersionText); dialog.Close(); }
                    };
                    dialog.Offer(appUpdate, UpdateSkipped);
                    ApplyDialogAppearance(dialog);
                    dialog.ShowNotes(appUpdate.Notes, appUpdate.Notes == null ? UpdateTexts.NotesLoading : UpdateTexts.NotesEmpty);
                    if (updateProblem != null) { dialog.ShowChoices(updateProblem); updateProblem = null; }
                    TraceFixture("Update offered: " + appUpdate.VersionText);
                    var refreshing = RefreshOffer(dialog);
                    dialog.ShowDialog(this);
                    skip = dialog.SkipChosen;
                }
                finally { updateDialog = null; trayMenu.Enabled = trayEnabled; }
            }
            if (closingForUpdate || IsDisposed) return;
            // Without the focus BetterIcon's window would hide.
            if (Visible) Activate();
            if (appUpdate == null || !skip) { ShowUpdateNote(); return; }
            string result = String.Format(UpdateSkipped ? UpdateTexts.SkipUndone : UpdateTexts.SkipDone, appUpdate.VersionText);
            preferences.SkippedUpdate = UpdateSkipped ? null : appUpdate.VersionText;
            SaveUpdateChoice(result);
        }
        // The offer may rest on an answer that is hours old, so GitHub is asked again as the dialog opens and before anything
        // is downloaded. False when the dialog now offers another release, or none.
        async Task<bool> RefreshOffer(UpdateDialog dialog)
        {
            AppUpdate before = appUpdate;
            bool? reached = await FindAppUpdate();
            if (dialog.IsDisposed || updateDialog != dialog) return false;
            if (reached == true && !UpdateReady) { dialog.ShowGone(before.VersionText); return false; }
            AppUpdate offered = appUpdate;
            if (offered.Version != before.Version) dialog.ShowNewer(offered);
            if (offered.Notes == null) dialog.ShowNotes(null, UpdateTexts.NotesFailed);
            else if (offered.Notes != before.Notes) dialog.ShowNotes(offered.Notes, UpdateTexts.NotesEmpty);
            return offered.Version == before.Version;
        }
        void OpenPage(string address)
        {
            TraceFixture("Page opened: " + address);
            if (fixtureSettings != null) { pageOpened = address; return; } // A test opens no browser.
            try { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } }
            catch (System.ComponentModel.Win32Exception error) { status.Text = error.Message; }
        }
        async Task UpdateInPlace(UpdateDialog dialog)
        {
            if (dialog.Working) return;
            string version = appUpdate.VersionText, failure = null, folder = Path.Combine(UpdateFolder, Guid.NewGuid().ToString("N"));
            using (CancellationTokenSource cancel = new CancellationTokenSource()) {
                Action stop = delegate { cancel.Cancel(); StopAsking(); };
                // The user cannot close the dialog now, but Windows does when it shuts down, even if that is then called off.
                FormClosedEventHandler gone = delegate { stop(); };
                dialog.CancelChosen += stop; dialog.FormClosed += gone;
                try {
                    dialog.ShowStep(String.Format(UpdateTexts.Connecting, version), -1, true);
                    if (!await RefreshOffer(dialog)) return;
                    cancel.Token.ThrowIfCancellationRequested();
                    AppUpdate update = appUpdate;
                    string setup = Path.Combine(folder, update.FileName);
                    await DownloadUpdate(dialog, update, setup, cancel.Token);
                    dialog.ShowStep(UpdateTexts.Waiting, -1, true);
                    await QuietForUpdate(cancel.Token);
                    failure = await RunSetup(dialog, update, setup);
                }
                catch (OperationCanceledException) { }
                catch (TimeoutException error) { failure = error.Message; }
                catch (UnreachableException error) { Trace.WriteLine("BetterIcon update: " + error.Message); failure = String.Format(UpdateTexts.DownloadFailed, version, UpdateTexts.TryAgain); }
                catch (Exception error) { failure = String.Format(UpdateTexts.DownloadFailed, version, error.Message); }
                finally { dialog.CancelChosen -= stop; dialog.FormClosed -= gone; }
            }
            if (closingForUpdate) return;
            ClearUpdateFolder(folder);
            TraceFixture("Update ended: " + (failure ?? "cancelled"));
            if (!IsDisposed && !dialog.IsDisposed) dialog.ShowChoices(failure);
        }
        // Setup in a new folder of its own, checked against the checksum published with the release.
        async Task DownloadUpdate(UpdateDialog dialog, AppUpdate update, string setup, CancellationToken token)
        {
            ReleaseFeed feed = updateFeed; string version = update.VersionText;
            Stopwatch shown = null;
            Action<long, long> progress = (done, all) => {
                if (shown != null && shown.ElapsedMilliseconds < 100 && done != all) return;
                shown = Stopwatch.StartNew();
                string text = all > 0 ? String.Format(UpdateTexts.Downloading, version, DownloadSize(done), DownloadSize(all)) : String.Format(UpdateTexts.DownloadingSome, version, DownloadSize(done));
                int part = all > 0 ? (int)(done * 1000 / all) : -1;
                try { BeginInvoke(new Action(delegate { if (!dialog.IsDisposed && dialog.Cancellable) dialog.ShowStep(text, part, true); })); } catch (InvalidOperationException) { }
            };
            await Task.Run(delegate { Directory.CreateDirectory(Path.GetDirectoryName(setup)); feed.Download(update, setup, progress, token); }, token);
        }
        // BetterIcon closes for the update. What it still does with icons and packs ends first, and nothing new starts: the
        // caller takes busy at once. Packs chosen in Setup stop after the current one and are offered again.
        async Task QuietForUpdate(CancellationToken token)
        {
            if (setupDownloading && setupCancel != null) setupCancel.Cancel();
            Stopwatch waited = Stopwatch.StartNew();
            while (busy || reconciling || sharedRunning || webpInstalling || setupDownloading || checkingPackUpdates || packSweep != null || (reapplyTask != null && !reapplyTask.IsCompleted)) {
                if (waited.Elapsed > TimeSpan.FromMinutes(2)) throw new TimeoutException(UpdateTexts.StillBusy);
                await Task.Delay(100, token);
            }
            token.ThrowIfCancellationRequested();
        }
        // Whether a downloaded file says it is the Setup of this release. A fixture starts only a test Setup: a real one
        // would replace the BetterIcon this account uses.
        bool IsSetupOf(string file, AppUpdate update)
        {
            FileVersionInfo about = FileVersionInfo.GetVersionInfo(file);
            return (about.ProductName ?? "").Trim() == (fixtureSettings == null ? "BetterIcon for ArtCraft" : "BetterIcon TEST") && ReleaseVersion.Parse((about.ProductVersion ?? "").Trim()) == update.Version;
        }
        // Returns only when Setup ended while this copy still runs, with what went wrong, or null when the user gave it up.
        // Otherwise Setup asks this copy to close (RequestExternalStop), installs, and opens BetterIcon again.
        // The switches are read by the Setup of whatever version comes next: see "Updates in place" in WINDOWS.md.
        async Task<string> RunSetup(UpdateDialog dialog, AppUpdate update, string setup)
        {
            string version = update.VersionText, running = ReleaseVersion.Text(ReleaseVersion.Running), failure;
            SetBusy(true, String.Format(UpdateTexts.Installing, version));
            dialog.ShowStep(String.Format(UpdateTexts.Installing, version), -1, false);
            try {
                // Held open for reading, the file cannot change between its check and its start.
                using (FileStream held = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (ReleaseFeed.Checksum(held) != update.Sha256 || !IsSetupOf(setup, update)) throw new InvalidDataException(String.Format(UpdateTexts.WrongSetup, version));
                    UpdateHandover handover = new UpdateHandover { From = running, To = version };
                    handover.Leave(stateDirectory);
                    string arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /SP- /RELAUNCH=" + WorkerClient.Quote(Application.ExecutablePath) + " /LOG=" + WorkerClient.Quote(SetupLog);
                    TraceFixture("Setup started: " + version);
                    // What an earlier try left would be taken for the word of this one, should Setup end before it opens its log.
                    try { File.Delete(SetupLog); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    setupMayClose = true;
                    // In its own folder: a program whose current folder is the old version's keeps Setup from removing that.
                    using (Process process = Process.Start(new ProcessStartInfo(setup, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(setup) })) {
                        try { handover.Setup = process.Id; handover.SetupStarted = process.StartTime.ToUniversalTime().Ticks; handover.Leave(stateDirectory); }
                        catch (InvalidOperationException) { } // It has already ended.
                        bool given = await SetupEnded(dialog, process);
                        string reason = given ? null : SetupRefusal(SetupLog);
                        failure = given ? String.Format(UpdateTexts.SetupStuck, running) : reason != null ? String.Format(UpdateTexts.SetupBlocked, version, reason)
                            : String.Format(UpdateTexts.SetupFailed, version, process.ExitCode, running) + LogHint();
                    }
                }
            }
            catch (Exception error) { failure = String.Format(UpdateTexts.SetupBlocked, version, error.Message); }
            setupMayClose = false;
            if (IsDisposed || closingForUpdate) return null;
            UpdateHandover.Forget(stateDirectory);
            SetBusy(false, failure);
            return failure;
        }
        // Why Setup refused to install, in the words it shows when someone runs it by hand. It writes them to its log after this
        // mark (PrepareToInstall in BetterIcon.Setup.iss).
        static string SetupRefusal(string log)
        {
            const string mark = "Update refused: ";
            try {
                if (!File.Exists(log)) return null;
                using (StreamReader reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8)) {
                    string reason = null;
                    for (string line = reader.ReadLine(); line != null; line = reader.ReadLine()) {
                        int at = line.IndexOf(mark, StringComparison.Ordinal);
                        if (at >= 0) reason = line.Substring(at + mark.Length).Trim();
                    }
                    return String.IsNullOrEmpty(reason) ? null : reason;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        string LogHint() { return File.Exists(SetupLog) ? String.Format(UpdateTexts.SetupLog, SetupLog) : ""; }
        // Waits for Setup's end. True when the user gave it up: while it has not asked BetterIcon to close it has changed
        // nothing, so a Setup that hangs before that can be ended.
        async Task<bool> SetupEnded(UpdateDialog dialog, Process setup)
        {
            Task ended = Task.Run(delegate { setup.WaitForExit(); });
            if (await Task.WhenAny(ended, Task.Delay(setupPatience)) == ended || closingForUpdate) { await ended; return false; }
            bool given = false;
            Action giveUp = delegate {
                if (closingForUpdate || given) return;
                given = true; setupMayClose = false;
                // Setup is two programs: the one that was started, and the one that unpacks from it and does the work.
                try {
                    using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/PID " + setup.Id.ToString(CultureInfo.InvariantCulture) + " /T /F") { UseShellExecute = false, CreateNoWindow = true })) { }
                }
                catch (System.ComponentModel.Win32Exception) { }
            };
            dialog.CancelChosen += giveUp;
            if (!dialog.IsDisposed) dialog.ShowStep(UpdateTexts.SetupSlow, -1, true);
            await ended;
            dialog.CancelChosen -= giveUp;
            return given;
        }
        // Setup asks this copy to close. True when that is for an update this copy started, or when only the dialog that offers
        // one is open: there is nothing to lose in it. Closing the window closes what lies over it too.
        bool CloseForUpdate()
        {
            if (!setupMayClose && (updateDialog == null || updateDialog.Working || busy)) return false;
            closingForUpdate = true; busy = false; exiting = true;
            TraceFixture("Closing for Setup");
            Close();
            return true;
        }
        // A download goes once its try is over: at the end of a try that failed while this copy ran, and otherwise at the next
        // start. Setup's log stays until an update works.
        void ClearDownloads()
        {
            try { if (Directory.Exists(UpdateFolder)) foreach (string download in Directory.GetDirectories(UpdateFolder)) ClearUpdateFolder(download); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        void ClearUpdateFolder(string folder)
        {
            Task.Run(delegate {
                // Setup, or a program that looks at new files, may hold it for a moment.
                for (int attempt = 0; attempt < 20; attempt++) {
                    try { if (Directory.Exists(folder)) Directory.Delete(folder, true); return; }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    Thread.Sleep(500);
                }
            });
        }
        // At the start after an update: whether this is the new version. Told once the apps and packs are read.
        void TellUpdateResult()
        {
            UpdateHandover left = updateHandover; updateHandover = null;
            if (IsDisposed || Disposing) return;
            ClearDownloads();
            if (left == null) return;
            Version to = ReleaseVersion.Parse(left.To);
            bool updated = to != null && ReleaseVersion.Running >= to;
            string running = ReleaseVersion.Text(ReleaseVersion.Running), result = updated ? String.Format(UpdateTexts.Updated, running) : String.Format(UpdateTexts.NotUpdated, left.To, running);
            status.Text = result;
            TraceFixture("Update result: " + result);
            // Offered again with this reason as soon as GitHub has been asked, or when the user opens it.
            if (updated) ClearUpdateFolder(UpdateFolder); else updateProblem = result + LogHint();
            // The user may have gone on in another window. BetterIcon's is then behind that one, although it takes itself for
            // the active one.
            IntPtr front = foregroundWindow();
            if (Visible && pages.SelectedTab == settingsPage && (front == IntPtr.Zero || front == Handle)) return;
            if (fixtureLog == null) tray.ShowBalloonTip(5000, "BetterIcon", result, updated ? ToolTipIcon.Info : ToolTipIcon.Warning); else TraceFixture("Update balloon");
        }
    }
}
