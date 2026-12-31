// The size of the text and the buttons at the bottom of the window. The Launcher, Manage Icons and Settings each have a foot there, and
// the user sets one size for all three in Settings.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    public sealed partial class LauncherForm
    {
        public static class FooterTexts
        {
            public const string Setting = "Footer size", SettingHint = "The text and buttons at the bottom of the window: {0}%", SettingTip = "Make the text and the buttons at the bottom of the window smaller or larger.";
            public const string NotSaved = "Footer size changed for this session, but could not be saved.";
        }
        // ---- The feet ----
        // The sizes the feet have now, in percent. They are smaller than the user's choice where a window is too small for that. The Settings
        // page lies over Manage Icons at the same size, so the two have one.
        int launcherFootSize, manageFootSize;
        // A button is 44 pixels at 100%, with a picture of 32 in it. The picture lies in the middle on whole pixels at every size.
        static int FootPicture(int percent) { return (int)Math.Round(32 * percent / 100.0); }
        static int FootButton(int percent) { return FootPicture(percent) + 2 * (int)Math.Round(6 * percent / 100.0); }
        readonly Dictionary<int, Font> footFonts = new Dictionary<int, Font>();
        Font FootFont(int percent)
        {
            if (percent == 100) return Font;
            Font font;
            if (!footFonts.TryGetValue(percent, out font)) footFonts[percent] = font = new Font(Font.FontFamily, Font.SizeInPoints * percent / 100F, Font.Style);
            return font;
        }
        // The note that an update is available keeps its round ends clear of its words.
        static Padding NotePadding(int percent) { return new Padding(10 * percent / 100, 4 * percent / 100, 10 * percent / 100, 4 * percent / 100); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); footFonts.Clear(); SizeFeet(); }
        void BuildFeet()
        {
            // A lower Launcher has less room above its foot, although the foot itself stays as it is.
            launcherPage.SizeChanged += delegate { PlaceLauncherFooter(); };
            footerSizeKept.Tick += delegate { if (!footerSizeSlider.Capture) SaveFooterSize(); };
            Disposed += delegate { footerSizeKept.Dispose(); };
            SizeFeet();
        }
        void SizeFeet()
        {
            if (launcherFooter.Parent == null) return;
            PlaceLauncherFooter(); FitVersions();
            // The loading strip lies over the whole foot, with its words and its bar at the bottom of the window.
            int height = Math.Max(52, FootButton(preferences.FooterSize) + 8);
            loadingPanel.Padding = new Padding(16, 6 + height - 52, 16, 8);
            loadingPanel.SetBounds(loadingPanel.Left, loadingPanel.Bottom - height, loadingPanel.Width, height);
        }
        // Gives what stands in a foot its size.
        void SetFoot(int percent, params Control[] parts)
        {
            foreach (Control part in parts) {
                ButtonBase button = part as ButtonBase; UpdateTag note = part as UpdateTag;
                if (note != null) note.Padding = NotePadding(percent);
                // Null is the window's own font.
                if (button == null) { part.Font = percent == 100 ? null : FootFont(percent); continue; }
                Size size = new Size(FootButton(percent), FootButton(percent));
                if (button.Size == size) continue;
                button.Size = size;
                if (button == launcherEye) launcherEye.PictureSize = FootPicture(percent); else DrawFootButton(button);
            }
        }
        // The pictures of the buttons, each drawn at the size it has, in the theme's text color.
        void DrawFootButtons() { foreach (ButtonBase button in new[] { launcherSettings, launcherHelp, appearanceModeButton, appIconButton, manageHelp, manageSettings, settingsHelp }) DrawFootButton(button); }
        void DrawFootButton(ButtonBase button)
        {
            if (appearancePalette == null) return;
            int size = FootPicture(button == launcherSettings || button == launcherHelp ? launcherFootSize : manageFootSize); Color ink = appearancePalette.Text; Image old = button.Image;
            button.Image = button == launcherSettings || button == manageSettings ? AppSettingsGlyph(ink, size)
                : button == appearanceModeButton ? AppThemeGlyph(preferences.AppearanceMode, ink, size)
                : button == appIconButton ? AppBranding.Preview(preferences.AppIconStyle, AppBranding.Variant(preferences.AppIconVariant, appearancePalette.Dark), size) : AppHelpGlyph(ink, size);
            if (old != null) old.Dispose();
        }
        static bool InTwoLines(string text, Font font, int room) { List<string> lines = WrappedLines(text, font, room); return lines.Count <= 2 && lines.All(line => LineWidth(line, font) <= room); }
        // The Launcher's foot has the chosen size where the shortcut then stands whole beside the eye and the gear, in two lines at most. One
        // that is larger than usual also leaves the words the room for which Help steps aside, so that a result can say something, and a row of
        // icons of the usual size above it. In a smaller window the foot is as large as that allows.
        // room: for the words and the two buttons. above: what is above them in the foot.
        void SizeLauncherFoot(int room, int above)
        {
            int percent = preferences.FooterSize, page = launcherPage.ClientSize.Height - launcherPage.Padding.Vertical - above, row = apps.GridCellSize.Height - apps.IconSize + Preferences.DefaultIconSize;
            for (; percent > Preferences.MinimumFooterSize; percent -= Preferences.FooterSizeStep) {
                Font font = FootFont(percent); int button = FootButton(percent), beside = room - 2 * button;
                string words = shortcutForms.Length == 0 ? "" : shortcutForms.FirstOrDefault(form => InTwoLines(form, font, beside));
                if (words == null) continue;
                int lines = TextRenderer.MeasureText(words, font, new Size(beside, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                if (percent <= 100 || (beside >= LineWidth("Launcher shortcut", font) && page - Math.Max(button, lines) >= row)) break;
            }
            launcherFootSize = percent;
            SetFoot(percent, launcherShortcut, launcherEye, launcherHelp, launcherSettings);
        }
        bool NoteShown { get { return UpdateReady && !UpdateSkipped; } }
        static string ShortVersion { get { return String.Format(UpdateTexts.Version, ReleaseVersion.Text(ReleaseVersion.Running)); } }
        // The foot of Manage Icons has the chosen size where the version in its short form then fits beside the note, while there is one, and
        // the buttons, which would be pushed out of the window otherwise. In a smaller window it is as large as that allows. The version has
        // its long form where there is room for that.
        void FitVersions()
        {
            TableLayoutPanel foot = appVersion.Parent as TableLayoutPanel;
            if (foot == null) return;
            // The room is the window's: Settings hides the tabs, which only get a new width once they are back.
            int room = foot.ClientSize.Width + DisplayRectangle.Width - pages.Width;
            Func<string, int, int> needed = (version, percent) => foot.Padding.Horizontal + LineWidth(version, FootFont(percent)) + foot.Controls.Cast<Control>().Where(item => item != updateNote || NoteShown)
                .Sum(item => item.Margin.Horizontal + (item is Button ? FootButton(percent) : item == updateNote ? LineWidth(UpdateTexts.Note, FootFont(percent)) + NotePadding(percent).Horizontal : 0));
            int size = preferences.FooterSize;
            while (size > Preferences.MinimumFooterSize && needed(ShortVersion, size) > room) size -= Preferences.FooterSizeStep;
            manageFootSize = size;
            // Each of the two feet is laid out once, with everything in it at its new size.
            Control[] feet = new[] { foot, appSettingsVersion.Parent }.Where(one => one != null).ToArray();
            foreach (Control one in feet) one.SuspendLayout();
            SetFoot(size, appVersion, updateNote, appearanceModeButton, appIconButton, manageHelp, manageSettings, appSettingsStatus, appSettingsVersion, settingsUpdateNote, settingsHelp);
            string fits = needed(fullVersion, size) > room ? ShortVersion : fullVersion;
            if (appVersion.Text != fits) appVersion.Text = fits;
            FitSettingsFoot();
            foreach (Control one in feet) one.ResumeLayout(true);
        }
        // The foot of Settings repeats the status line, and its words come first there. The version has its short form beside the note, and
        // where the long one would cut the words. They take a second line where one is not enough, and where they need all of the room the
        // version makes way.
        int settingsWordsHeight;
        void FitSettingsFoot()
        {
            TableLayoutPanel foot = appSettingsVersion.Parent as TableLayoutPanel;
            if (foot == null) return;
            string words = appSettingsStatus.Text; Font font = appSettingsStatus.Font;
            int room = foot.ClientSize.Width - foot.Padding.Horizontal - appSettingsStatus.Margin.Horizontal - settingsHelp.Width - settingsHelp.Margin.Horizontal
                - (NoteShown ? settingsUpdateNote.GetPreferredSize(Size.Empty).Width + settingsUpdateNote.Margin.Horizontal : 0);
            string fits = NoteShown || LineWidth(words, font) > room - LineWidth(fullVersion, font) ? ShortVersion : fullVersion;
            if (appSettingsVersion.Text != fits) appSettingsVersion.Text = fits;
            int beside = room - LineWidth(fits, font); bool version = words.Length == 0 || InTwoLines(words, font, beside);
            appSettingsVersion.Visible = version;
            // What the row gives the words at least. They fill the row, so their own height doesn't tell whether that has changed.
            int height = (LineWidth(words, font) > (version ? beside : room) ? 2 : 1) * font.Height + 10;
            if (settingsWordsHeight != height) appSettingsStatus.Height = settingsWordsHeight = height;
        }

        // ---- The setting ----
        readonly ThemedTrackBar footerSizeSlider = new ThemedTrackBar();
        // The size from before the change that is being made with the slider, and from before its thumb was taken up: Escape goes back to
        // them. The change lasts until it is saved, or the keys are elsewhere. 0 while there is none.
        int footerSizeBefore, footerSizeBeforeDrag;
        // A new size is saved once the slider has been let go, and has stood for a moment when it is moved with the keys.
        readonly System.Windows.Forms.Timer footerSizeKept = new System.Windows.Forms.Timer { Interval = 400 };
        void BuildFooterSetting(SettingsGroup section)
        {
            // Its places are the steps, so that the thumb stands only where a size is.
            footerSizeSlider.Name = "FooterSizeSlider"; footerSizeSlider.AccessibleName = FooterTexts.Setting; footerSizeSlider.Says = place => place * Preferences.FooterSizeStep + "%";
            footerSizeSlider.Minimum = Preferences.MinimumFooterSize / Preferences.FooterSizeStep; footerSizeSlider.Maximum = Preferences.MaximumFooterSize / Preferences.FooterSizeStep;
            footerSizeSlider.SmallChange = 1; footerSizeSlider.LargeChange = 2;
            footerSizeSlider.TickStyle = TickStyle.None; footerSizeSlider.AutoSize = false; footerSizeSlider.Size = new Size(180, 28); footerSizeSlider.Margin = new Padding(12, 0, 0, 0);
            AddSetting(section, "FooterSizeSetting", FooterTexts.Setting, "", FooterTexts.SettingTip, footerSizeSlider);
            footerSizeSlider.ValueChanged += delegate { ChangeFooterSize(); };
            footerSizeSlider.MouseDown += delegate { footerSizeSlider.Focus(); };
            footerSizeSlider.Leave += delegate { footerSizeBefore = 0; };
            footerSizeSlider.MouseCaptureChanged += delegate { if (!footerSizeSlider.Capture) footerSizeBeforeDrag = 0; };
            // The wheel scrolls the page, also with the slider under the pointer.
            footerSizeSlider.MouseWheel += delegate(object sender, MouseEventArgs e) { ((HandledMouseEventArgs)e).Handled = true; SendTabMessage(appSettingsScroll.Handle, 0x020A, new IntPtr(e.Delta << 16), IntPtr.Zero); };
        }
        void UpdateFooterSetting(bool idle)
        {
            footerSizeSlider.Enabled = idle; footerSizeSlider.Value = preferences.FooterSize / Preferences.FooterSizeStep;
            DescribeSetting("FooterSizeSetting", null, String.Format(FooterTexts.SettingHint, preferences.FooterSize));
        }
        void ChangeFooterSize()
        {
            int size = footerSizeSlider.Value * Preferences.FooterSizeStep;
            if (size == preferences.FooterSize) return;
            if (footerSizeBefore == 0) footerSizeBefore = preferences.FooterSize;
            if (footerSizeSlider.Capture && footerSizeBeforeDrag == 0) footerSizeBeforeDrag = preferences.FooterSize;
            preferences.FooterSize = size;
            SizeFeet(); UpdateFooterSetting(true);
            // The foot of this page shows the new size now: a paint waits behind the messages of a thumb that is dragged.
            appSettingsView.Update(); foreach (Control part in settingsHelp.Parent.Controls) part.Update();
            footerSizeKept.Stop(); footerSizeKept.Start();
        }
        // Escape takes the size back while the slider has the keys. False when nothing has changed: Escape then does what it does otherwise.
        // A drag goes back to where it began. What a change before it began with is left to the next Escape.
        bool GiveUpFooterSize()
        {
            bool held = footerSizeSlider.Capture; int now = preferences.FooterSize, before = !held ? footerSizeBefore : footerSizeBeforeDrag > 0 ? footerSizeBeforeDrag : now;
            if (!footerSizeSlider.Focused || before == 0 || (!held && before == now)) return false;
            // A thumb that is held moves nothing after that.
            footerSizeSlider.Capture = false; footerSizeSlider.Value = before / Preferences.FooterSizeStep;
            if (before == footerSizeBefore) footerSizeBefore = 0;
            return true;
        }
        void SaveFooterSize()
        {
            footerSizeKept.Stop(); footerSizeBefore = 0;
            try { WritePreferences(); if (status.Text == FooterTexts.NotSaved) status.Text = ""; }
            catch (IOException) { status.Text = FooterTexts.NotSaved; }
            catch (UnauthorizedAccessException) { status.Text = FooterTexts.NotSaved; }
        }
    }
}
