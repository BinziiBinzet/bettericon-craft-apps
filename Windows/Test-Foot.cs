// The feet of the window's three pages at every size the user can give them, and the setting for it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterIcon.Tray;

static class FootTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic, Static = BindingFlags.Static | BindingFlags.NonPublic;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    static object Field(LauncherForm form, string name) { return AppUpdateTests.Field(form, name); }
    static object Call(LauncherForm form, string name, params object[] arguments) { return AppUpdateTests.Call(form, name, arguments); }
    static readonly int[] Sizes = Enumerable.Range(0, 10).Select(step => 70 + 10 * step).ToArray();
    static int Picture(int percent) { return (int)typeof(LauncherForm).GetMethod("FootPicture", Static).Invoke(null, new object[] { percent }); }
    static int Side(int percent) { return (int)typeof(LauncherForm).GetMethod("FootButton", Static).Invoke(null, new object[] { percent }); }
    static int Line(string text, Font font) { return TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPrefix).Width; }

    public static void Run(string root, string source, Action<bool, string> check)
    {
        Preferences early = AppUpdateTests.Json.Deserialize<Preferences>("{\"Theme\":\"Craft-Icons-Zach/Satin\",\"IconSize\":64}"), kept = AppUpdateTests.Json.Deserialize<Preferences>("{\"FooterSize\":130}");
        int[] given = { 0, 69, 70, 104, 106, 160, 161, Int32.MaxValue, Int32.MinValue }, taken = given.Select(size => new Preferences { FooterSize = size }.FooterSize).ToArray();
        check(early.FooterSize == 100 && kept.FooterSize == 130 && AppUpdateTests.Json.Deserialize<Preferences>(AppUpdateTests.Json.Serialize(kept)).FooterSize == 130 && taken.SequenceEqual(new[] { 70, 70, 70, 100, 110, 160, 160, 160, 70 }),
            "Settings without a size for the feet have 100%, and one that is out of range or between two steps is brought into it (" + String.Join(", ", taken) + ")");
        Pictures(source, check);
        FixtureConfig fixture = LauncherEyeTests.Fixture(root, "feet", new[] { "NoteCraft" });
        Preferences last = AppUpdateTests.Saved(fixture); last.FooterSize = 130; File.WriteAllText(Path.Combine(fixture.StateDirectory, "tray-preferences.json"), AppUpdateTests.Json.Serialize(last));
        AppUpdateTests.Session(source, fixture, false, async form => {
            ButtonBase[] saved = new[] { "launcherEye", "launcherSettings", "appIconButton", "manageSettings", "settingsHelp" }.Select(name => (ButtonBase)Field(form, name)).ToArray();
            check(Trouble(saved, 130) == null && ((Control)Field(form, "launcherShortcut")).Font.SizeInPoints > form.Font.SizeInPoints * 1.25F, "BetterIcon starts with the size that was saved (" + (Trouble(saved, 130) ?? "130%") + ")");
            AppUpdateTests.Set(form, "trayAnchor", (Point?)Screen.PrimaryScreen.WorkingArea.Location);
            form.ShowManager(); form.TopMost = true; await Task.Delay(200);
            Feet(form, check);
            await Setting(form, fixture, check);
            return false;
        });
    }

    // BetterIcon's own icon has a picture of its own for some sizes only. At the others it is made smaller from the largest, and not
    // stretched from the nearest: the artwork itself, made smaller as well as can be, tells the two apart.
    static void Pictures(string source, Action<bool, string> check)
    {
        List<string> wrong = new List<string>(); double worst = 0; int made = 0;
        foreach (int size in Sizes.Select(Picture)) foreach (string look in new[] { "slate dark", "violet light" }) {
            string style = look.Split(' ')[0], variant = look.Split(' ')[1];
            using (Bitmap artwork = new Bitmap(Path.Combine(source, "Assets", "AppIcons", "betterIcon_icon_" + style + "_" + variant + ".png"))) using (Bitmap best = new Bitmap(size, size)) using (Bitmap drawn = AppBranding.Preview(style, variant, size)) {
                using (Graphics canvas = Graphics.FromImage(best)) { canvas.InterpolationMode = InterpolationMode.HighQualityBicubic; canvas.PixelOffsetMode = PixelOffsetMode.HighQuality; canvas.DrawImage(artwork, new Rectangle(0, 0, size, size)); }
                if (drawn.Size != new Size(size, size)) wrong.Add(look + " " + size + " is " + drawn.Size);
                using (Icon nearest = AppBranding.Load(style, variant, size)) using (Bitmap pulled = new Bitmap(size, size)) {
                    if (nearest.Width == size) continue;
                    using (Graphics canvas = Graphics.FromImage(pulled)) canvas.DrawIcon(nearest, new Rectangle(0, 0, size, size));
                    double apart = Apart(best, drawn), stretched = Apart(best, pulled); made++; worst = Math.Max(worst, apart);
                    if (apart * 2 > stretched) wrong.Add(look + " " + size + " is " + apart.ToString("0.0") + " from the artwork, stretched " + stretched.ToString("0.0"));
                }
            }
        }
        check(wrong.Count == 0 && worst < 4 && made == 16, "BetterIcon's own icon is drawn at each size the feet have, and not stretched to it (" + worst.ToString("0.0") + " of 255 from the artwork" + String.Concat(wrong.Select(one => "; " + one)) + ")");
    }
    // How far two pictures are from each other on a white page: the mean over all pixels, of 255.
    static double Apart(Bitmap first, Bitmap second)
    {
        double sum = 0;
        for (int y = 0; y < first.Height; y++) for (int x = 0; x < first.Width; x++) {
            Color a = first.GetPixel(x, y), b = second.GetPixel(x, y);
            Func<Color, int, double> shown = (color, part) => 255 - color.A + part * color.A / 255.0;
            sum += Math.Abs(shown(a, a.R) - shown(b, b.R)) + Math.Abs(shown(a, a.G) - shown(b, b.G)) + Math.Abs(shown(a, a.B) - shown(b, b.B));
        }
        return sum / (3.0 * first.Width * first.Height);
    }

    // What is wrong with a row of parts in a foot: each lies inside it, none on another, and its words are whole.
    static string Trouble(Control foot, IEnumerable<Control> parts)
    {
        Control[] seen = parts.Where(part => part.Visible).OrderBy(part => part.Left).ToArray();
        foreach (Control part in seen) {
            if (!foot.ClientRectangle.Contains(part.Bounds)) return part.Name + " " + part.Bounds + " lies outside " + foot.ClientSize;
            if (part.AutoSize && (part.Width < part.GetPreferredSize(Size.Empty).Width || part.Height < part.GetPreferredSize(Size.Empty).Height)) return "\"" + part.Text + "\" is cut: " + part.Size + " of " + part.GetPreferredSize(Size.Empty);
        }
        for (int at = 1; at < seen.Length; at++) if (seen[at].Left < seen[at - 1].Right) return seen[at].Name + " " + seen[at].Bounds + " lies on " + seen[at - 1].Name + " " + seen[at - 1].Bounds;
        return null;
    }
    // The foot lies at the lower edge of its page, as high as what it holds, and nothing of the page runs under it.
    static string Low(Control foot)
    {
        Control page = foot.Parent; int edge = page.ClientSize.Height - page.Padding.Bottom;
        if (foot.Bottom != edge) return foot.Name + " ends at " + foot.Bottom + " and the page at " + edge;
        Control under = page.Controls.Cast<Control>().FirstOrDefault(part => part != foot && part.Visible && part.Bottom > foot.Top);
        return under == null ? null : under.GetType().Name + " ends at " + under.Bottom + " under the foot, which begins at " + foot.Top;
    }
    static string Trouble(IEnumerable<ButtonBase> buttons, int percent)
    {
        foreach (ButtonBase button in buttons) {
            Size picture = button is EyeToggle ? new Size(((EyeToggle)button).PictureSize, ((EyeToggle)button).PictureSize) : button.Image == null ? Size.Empty : button.Image.Size;
            if (button.Size != new Size(Side(percent), Side(percent)) || picture != new Size(Picture(percent), Picture(percent))) return button.Name + " is " + button.Size + " with a picture of " + picture + " at " + percent + "%";
        }
        return null;
    }
    static void Feet(LauncherForm form, Action<bool, string> check)
    {
        TabControl pages = (TabControl)Field(form, "pages"); Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status"), repeated = (Label)Field(form, "appSettingsStatus");
        Panel foot = (Panel)Field(form, "launcherFooter"); LinkLabel link = (LinkLabel)Field(form, "launcherShortcut"); EyeToggle eye = (EyeToggle)Field(form, "launcherEye"); ListView grid = (ListView)Field(form, "apps");
        Button gear = (Button)Field(form, "launcherSettings"), help = (Button)Field(form, "launcherHelp"), moon = (Button)Field(form, "appearanceModeButton"), brand = (Button)Field(form, "appIconButton"), manageHelp = (Button)Field(form, "manageHelp"), manageGear = (Button)Field(form, "manageSettings"), settingsHelp = (Button)Field(form, "settingsHelp");
        LinkLabel version = (LinkLabel)Field(form, "appVersion"), settingsVersion = (LinkLabel)Field(form, "appSettingsVersion"); UpdateTag note = (UpdateTag)Field(form, "updateNote"), settingsNote = (UpdateTag)Field(form, "settingsUpdateNote");
        string whole = version.Text, brief = "BetterIcon " + ReleaseVersion.Text(ReleaseVersion.Running); object shortcuts = Field(form, "shortcutForms");
        Action<Size> window = size => { form.MinimumSize = Size.Empty; form.Size = size; Application.DoEvents(); };
        Action<int> feet = percent => { live.FooterSize = percent; Call(form, "SizeFeet"); Application.DoEvents(); };
        Func<int> launcherNow = () => (int)Field(form, "launcherFootSize"), manageNow = () => (int)Field(form, "manageFootSize");
        Action<string, bool> keys = (shortcut, available) => { AppUpdateTests.Set(form, "shortcutForms", typeof(LauncherForm).GetMethod("ShortcutTexts", Static).Invoke(null, new object[] { shortcut, available })); Call(form, "PlaceLauncherFooter"); Application.DoEvents(); };
        Action<bool> offer = offered => { AppUpdateTests.Set(form, "appUpdate", offered ? new AppUpdate { Version = new Version(9, 3, 0), Sha256 = "x" } : null); Call(form, "ShowUpdateNote"); Application.DoEvents(); };
        Size launcherSmallest = (Size)typeof(LauncherForm).GetField("LauncherMinimum", Static).GetValue(null), manageSmallest = (Size)typeof(LauncherForm).GetField("ManageMinimum", Static).GetValue(null), usualWindow = form.Size;
        Font usual = form.Font; AutoScaleMode scaling = form.AutoScaleMode; float dpi; using (Graphics canvas = form.CreateGraphics()) dpi = canvas.DpiX;
        // On a scaled display only the words are larger. A form that is open would scale itself along with them.
        form.AutoScaleMode = AutoScaleMode.None;
        Action<float> display = scale => { form.Font = new Font(usual.FontFamily, usual.SizeInPoints * scale * 96F / dpi, usual.Style); Application.DoEvents(); };
        live.IconSize = 48; Call(form, "ResizeAppIcons", false);
        // ---- The Launcher ----
        Func<string> launcher = () => {
            int now = launcherNow(), lines = link.Height / link.Font.Height;
            return Low(foot) ?? Trouble(foot, new Control[] { link, eye, help, gear }) ?? Trouble(new ButtonBase[] { eye, help, gear }, now)
                ?? (now > live.FooterSize ? "larger than chosen" : gear.Right != foot.ClientSize.Width - 6 ? "the gear is not at its corner" : lines > 2 ? "the words take " + lines + " lines" : link.GetPreferredSize(link.MaximumSize).Height > link.Height ? "the words are cut below"
                : link.Text.Split('\n').SelectMany(line => line.Split(' ')).Any(word => Line(word, link.Font) > link.MaximumSize.Width) ? "a word of \"" + link.Text + "\" is wider than its room of " + link.MaximumSize.Width : null);
        };
        List<string> wrong = new List<string>(), cut = new List<string>(), smaller = new List<string>(), told = new List<string>(); int looked = 0; pages.SelectedIndex = 0;
        string[][] shown = { new[] { "Ctrl+Alt+Shift+A", "yes" }, new[] { "Ctrl+Alt+Shift+Space", "yes" }, new[] { "Ctrl+Alt+Shift+F24", "" }, new[] { "Off", "yes" } };
        foreach (float scale in new[] { 1F, 1.25F, 1.5F, 2F }) {
            display(scale);
            foreach (Size size in new[] { launcherSmallest, new Size(620, launcherSmallest.Height), new Size(620, 440), new Size(1200, 700) }) {
                window(size); bool row = false;
                foreach (int percent in new[] { 100 }.Concat(Sizes)) {
                    feet(percent);
                    foreach (string[] shortcut in shown) {
                        keys(shortcut[0], shortcut[1] == "yes"); string at = scale + " " + size.Width + " " + percent + "% " + shortcut[0], trouble = launcher(); looked++;
                        if (trouble != null) wrong.Add(at + ": " + trouble);
                        // The usual foot leaves a whole row of icons, and so does a larger one then.
                        bool there = grid.Items[0].Bounds.Bottom <= grid.ClientSize.Height;
                        if (percent == 100 && shortcut == shown[0]) row = there; else if (row && !there) cut.Add(at);
                        if (size.Height > launcherSmallest.Height ? launcherNow() != percent : scale <= 1.5F && launcherNow() < Math.Min(100, percent)) smaller.Add(at + " has " + launcherNow());
                    }
                    // What was typed, and what an action came to, take the same place.
                    keys("Ctrl+Alt+Shift+A", true); Call(form, "SetFilter", "ph"); string trouble1 = launcher(); Call(form, "SetFilter", "");
                    Call(form, "TellLauncher", "DeckCraft is hidden from the Launcher. The eye beside Settings still shows it.", null); string trouble2 = launcher(); Call(form, "ForgetResult", true);
                    if ((trouble1 ?? trouble2) != null) told.Add(scale + " " + size.Width + " " + percent + "%: " + (trouble1 ?? trouble2));
                }
            }
        }
        check(looked == 4 * 4 * 11 * 4 && wrong.Count == 0, "At every size and scaling the Launcher's foot shows the shortcut whole beside its buttons, also in the smallest window and where the shortcut is a long one (" + looked + " looked at, " + wrong.Count + " wrong" + String.Concat(wrong.Take(4).Select(one => "; " + one)) + ")");
        check(told.Count == 0, "So it does what was typed and what an action came to (" + String.Join("; ", told.Take(4)) + ")");
        check(cut.Count == 0, "A larger foot leaves the row of icons whole that the usual one leaves whole (" + String.Join("; ", cut.Take(4)) + ")");
        check(smaller.Count == 0, "It has the chosen size but in the smallest windows, where it is no smaller than the usual one (" + String.Join("; ", smaller.Take(4)) + ")");
        // A lower window has less room for it, and a higher one gives it back.
        display(1.25F); feet(160); keys("Ctrl+Alt+Shift+A", true); window(new Size(620, 440)); int high = launcherNow(); window(new Size(620, launcherSmallest.Height)); int low = launcherNow(); window(new Size(620, 440));
        check(high == 160 && low < 160 && low >= 100 && launcherNow() == 160, "It follows the window's height as well as its width (" + high + ", " + low + ", " + launcherNow() + ")");
        // Names make a row of icons higher, and it stays whole then as well.
        CheckBox names = (CheckBox)Field(form, "showAppNames"); List<string> late = new List<string>(); int gaveWay = 0;
        for (int height = launcherSmallest.Height; height <= 440; height += 10) {
            window(new Size(620, height)); names.Checked = false; int without = launcherNow(); names.Checked = true; int with = launcherNow(); Call(form, "PlaceLauncherFooter");
            if (launcherNow() != with) late.Add(height + ": " + with + " and then " + launcherNow());
            if (with < without) gaveWay++;
        }
        check(gaveWay > 0 && late.Count == 0, "It makes room for the names under the icons as soon as they are shown (" + gaveWay + " heights where it has to" + String.Concat(late.Select(one => "; " + one)) + ")");

        // The user drags the window's edge with the size as it is: the foot goes along.
        List<string> dragged = new List<string>(); Size[] drags = { new Size(1200, 700), launcherSmallest, new Size(620, 440), new Size(launcherSmallest.Width, 700), new Size(1200, launcherSmallest.Height) };
        foreach (float scale in new[] { 1F, 1.5F, 2F }) { display(scale); foreach (int percent in new[] { 70, 100, 130, 160 }) { feet(percent); foreach (Size size in drags) { window(size); string trouble = launcher(); if (trouble != null) dragged.Add(scale + " " + percent + "% " + size + ": " + trouble); } } }
        check(dragged.Count == 0, "A window whose size changes takes the Launcher's foot along, whatever its size (" + dragged.Count + " wrong" + String.Concat(dragged.Take(4).Select(one => "; " + one)) + ")");

        // ---- Manage Icons and Settings ----
        SettingsPage.Open(form); SettingsPage.Close(form); pages.SelectedIndex = 1; Application.DoEvents();
        Control manageFoot = manageGear.Parent, settingsFoot = settingsHelp.Parent;
        string[] said = { "", "You have the latest version.", "24 apps have Satin's icons. 2 shared shortcuts are as they were, because Windows' question was answered with No." };
        // The words of Settings' foot stand in the middle of the row, beside the version and Help.
        Func<string> manage = () => Low(manageFoot) ?? Trouble(manageFoot, manageFoot.Controls.Cast<Control>()) ?? Trouble(new ButtonBase[] { moon, brand, manageHelp, manageGear }, manageNow()),
            settings = () => Low(settingsFoot) ?? Trouble(settingsFoot, settingsFoot.Controls.Cast<Control>()) ?? Trouble(new ButtonBase[] { settingsHelp }, manageNow())
                ?? (Math.Abs(2 * repeated.Top + repeated.Height - 2 * settingsHelp.Top - settingsHelp.Height) > 2 ? "the words " + repeated.Bounds + " are not in the middle beside " + settingsHelp.Bounds : null);
        wrong.Clear(); smaller.Clear(); List<string> cutWords = new List<string>(), versions = new List<string>(); looked = 0;
        foreach (bool offered in new[] { false, true }) {
            offer(offered);
            foreach (float scale in new[] { 1F, 1.25F, 1.5F, 2F }) {
                display(scale);
                foreach (Size size in new[] { manageSmallest, new Size(1500, 818) }) {
                    window(size);
                    foreach (int percent in Sizes) {
                        feet(percent); string at = scale + " " + size.Width + " " + percent + "%" + (offered ? " with the note" : ""); int now = manageNow(); looked++;
                        string trouble = manage() ?? (now > percent ? "larger than chosen" : null)
                            ?? (version.Text != whole && version.Text != brief ? "the version reads " + version.Text : manageGear.Right != manageFoot.ClientSize.Width - manageFoot.Padding.Right ? "the gear is not at its corner" : note.Visible != offered ? "the note" : null)
                            ?? (!pages.TabPages[1].ClientRectangle.Contains(pages.TabPages[1].RectangleToClient(manageFoot.RectangleToScreen(manageFoot.ClientRectangle))) ? "the foot is cut" : null);
                        if (trouble != null) wrong.Add(at + ": " + trouble);
                        if (size.Width > 1000 || (percent <= 100 && scale <= 1.5F) || !offered ? now != percent : now < Math.Min(percent, 100)) smaller.Add(at + " has " + now);
                        // The long form of the version stands wherever it fits.
                        int free = manageFoot.ClientSize.Width - manageFoot.Padding.Horizontal - manageFoot.Controls.Cast<Control>().Where(part => part.Visible).Sum(part => part.Margin.Horizontal + (part == version ? 0 : part.Width));
                        if ((version.Text == whole) != (Line(whole, version.Font) <= free)) versions.Add(at + ": " + version.Text + " in " + free);
                        SettingsPage.Open(form);
                        foreach (string words in said) {
                            status.Text = words; Application.DoEvents();
                            trouble = settings() ?? (repeated.Font.Height != version.Font.Height ? "the two feet differ" : null);
                            if (trouble != null) wrong.Add(at + ", Settings, \"" + words + "\": " + trouble);
                            // As the label breaks them. A long sentence may end in an ellipsis once it has two lines and the version's room.
                            Size needs = TextRenderer.MeasureText(words, repeated.Font, new Size(repeated.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                            if (words.Length > 0 && needs.Height > repeated.Height && (words != said[2] || settingsVersion.Visible || repeated.Height < 2 * repeated.Font.Height)) cutWords.Add(at + " \"" + words + "\": " + needs + " in " + repeated.Size);
                            if (words.Length == 0 && !settingsVersion.Visible) versions.Add(at + ": no version in Settings");
                        }
                        status.Text = ""; SettingsPage.Close(form);
                    }
                }
            }
        }
        check(looked == 160 && wrong.Count == 0, "At every size and scaling the feet of Manage Icons and Settings show all they hold, also in the smallest window and with the note that an update is available (" + looked + " looked at, " + wrong.Count + " wrong" + String.Concat(wrong.Take(4).Select(one => "; " + one)) + ")");
        check(smaller.Count == 0, "They have the chosen size but where the smallest window has no room beside the note (" + String.Join("; ", smaller.Take(4)) + ")");
        check(versions.Count == 0, "The version stands in its long form wherever that fits (" + String.Join("; ", versions.Take(4)) + ")");
        check(cutWords.Count == 0, "The words of the status line are whole in Settings' foot: they take a second line, and the version gives way before they are cut (" + String.Join("; ", cutWords.Take(4)) + ")");

        dragged.Clear(); offer(true);
        foreach (float scale in new[] { 1F, 1.5F, 2F }) {
            display(scale);
            foreach (int percent in new[] { 70, 100, 130, 160 }) {
                List<int> tab = new List<int>(), over = new List<int>();
                foreach (bool page in new[] { false, true }) {
                    if (page) { SettingsPage.Open(form); status.Text = said[2]; }
                    feet(percent);
                    foreach (Size size in new[] { new Size(1500, 818), manageSmallest, new Size(1000, 640), new Size(1500, 818) }) { window(size); (page ? over : tab).Add(manageNow()); string trouble = page ? settings() : manage(); if (trouble != null) dragged.Add(scale + " " + percent + "% " + size + (page ? " Settings" : "") + ": " + trouble); }
                    if (page) { status.Text = ""; SettingsPage.Close(form); }
                }
                // Settings hides the tabs, which don't get the window's new width meanwhile.
                if (!over.SequenceEqual(tab)) dragged.Add(scale + " " + percent + "%: Settings has " + String.Join(", ", over) + " where Manage Icons has " + String.Join(", ", tab));
            }
        }
        check(dragged.Count == 0, "So it does the feet of Manage Icons and Settings (" + dragged.Count + " wrong" + String.Concat(dragged.Take(4).Select(one => "; " + one)) + ")");

        // ---- The usual size ----
        form.Font = usual; form.AutoScaleMode = scaling; offer(false); feet(100); window(usualWindow); pages.SelectedIndex = 0; Application.DoEvents();
        Control[] text = { link, version, note, settingsVersion, settingsNote, repeated };
        check(Picture(100) == 32 && Side(100) == 44 && Trouble(new ButtonBase[] { eye, gear, help, moon, brand, manageHelp, manageGear, settingsHelp }, 100) == null && text.All(part => part.Font.Equals(form.Font)) && note.Padding == new Padding(10, 4, 10, 4)
            && gear.Top == 6 && foot.Height == 6 + Math.Max(44, link.Height), "At 100% the feet have pictures of 32 in buttons of 44, and words in the window's font (" + foot.Height + ", " + link.Font.SizeInPoints + ")");
        // The loading strip lies over the lower part of the window. The buttons it covers look out above it no further than at 100%.
        Control strip = (Control)Field(form, "loadingPanel"); List<string> looksOut = new List<string>(); int usualStrip = 0;
        foreach (int percent in Sizes) {
            feet(percent); Call(form, "SetBusy", true, "Loading..."); Application.DoEvents(); Rectangle over = form.RectangleToClient(strip.RectangleToScreen(strip.ClientRectangle)), at = form.RectangleToClient(gear.RectangleToScreen(gear.ClientRectangle));
            Control words = (Control)Field(form, "loadingMessage"), bar = (Control)Field(form, "loadingProgress");
            if (!strip.Visible || over.Top - at.Top > 8 || over.Bottom != form.ClientSize.Height - form.Padding.Bottom || words.Height != 24 || bar.Height != 14) looksOut.Add(percent + "%: " + over + " over " + at + ", words " + words.Bounds + ", bar " + bar.Bounds);
            if (percent == 100) usualStrip = strip.Height;
            Call(form, "SetBusy", false, null);
        }
        status.Text = "";
        check(looksOut.Count == 0 && usualStrip == 52, "The loading strip covers the buttons at every size, with its words and its bar below (" + usualStrip + String.Concat(looksOut.Select(one => "; " + one)) + ")");
        feet(100); AppUpdateTests.Set(form, "shortcutForms", shortcuts); Call(form, "PlaceLauncherFooter"); Call(form, "WritePreferences");
    }

    // The slider in Settings.
    static async Task Setting(LauncherForm form, FixtureConfig fixture, Action<bool, string> check)
    {
        TabControl pages = (TabControl)Field(form, "pages"); Preferences live = (Preferences)Field(form, "preferences"); Label status = (Label)Field(form, "status"); ToolTip tips = (ToolTip)Field(form, "appearanceTips");
        System.Windows.Forms.Timer kept = (System.Windows.Forms.Timer)Field(form, "footerSizeKept"); ThemedTrackBar slider = (ThemedTrackBar)Field(form, "footerSizeSlider"); Button help = (Button)Field(form, "settingsHelp");
        Func<string, SettingsPage.Row> row = name => SettingsPage.Any(form, name); Func<int> saved = () => AppUpdateTests.Saved(fixture).FooterSize;
        Func<Keys, Task> key = async pressed => { PostMessage(slider.Handle, 0x0100, new IntPtr((int)pressed), IntPtr.Zero); PostMessage(slider.Handle, 0x0101, new IntPtr((int)pressed), new IntPtr(0xC0000001L)); await Task.Delay(60); };
        SettingsPage.Open(form); Application.DoEvents();
        SettingsPage.Row own = row("FooterSizeSetting");
        check(own.Control == slider && SettingsPage.Offered(form, "FooterSizeSetting") && SettingsPage.Above(row("CheckForUpdatesSetting"), own) && own.Text == "Footer size" && own.Hint.Text == "The text and buttons at the bottom of the window: 100%" && slider.Value == 10 && slider.Minimum == 7 && slider.Maximum == 16
            && tips.GetToolTip(slider) == "Make the text and the buttons at the bottom of the window smaller or larger.", "Settings has the size of the feet under the updates, from 70 to 160% in steps of 10 (" + own.Hint.Text + ", " + slider.Minimum + " to " + slider.Maximum + ")");
        // It stands beside the row's words and over none of them.
        Rectangle panel = own.Panel.ClientRectangle; int middle = slider.Top + slider.Height / 2;
        check(panel.Contains(slider.Bounds) && !slider.Bounds.IntersectsWith(own.Title.Bounds) && !slider.Bounds.IntersectsWith(own.Hint.Bounds) && Math.Abs(middle - (own.Title.Top + own.Hint.Bottom) / 2) <= 2, "The slider stands at the right of the row, in its middle (" + slider.Bounds + " in " + panel + ")");
        // The second key goes straight to the slider, so that nothing else can happen before the saved size is read.
        slider.Focus(); int before = help.Height; await key(Keys.Right); await AppUpdateTests.Until(() => !kept.Enabled, 10); SendMessage(slider.Handle, 0x0100, new IntPtr((int)Keys.Right), IntPtr.Zero); bool pending = kept.Enabled; int unsaved = saved();
        int gearNow = ((Control)Field(form, "launcherSettings")).Height, brandNow = ((Button)Field(form, "appIconButton")).Image.Height, helpNow = help.Height; bool stood = await AppUpdateTests.Until(() => !kept.Enabled, 10);
        check(before == 44 && live.FooterSize == 120 && helpNow == Side(120) && gearNow == Side(120) && brandNow == Picture(120) && own.Hint.Text.EndsWith(": 120%", StringComparison.Ordinal), "The keys change it a step at a time, and all three feet follow at once (" + live.FooterSize + ", " + helpNow + ", " + gearNow + ", " + brandNow + ")");
        check(pending && unsaved == 110 && stood && saved() == 120 && status.Text == "", "It is saved once it has stood for a moment, and not at each step (" + pending + ", " + unsaved + ", " + saved() + ")");
        // All of a foot changes in one go. It is laid out once for what it holds, and once for the height it gets from that.
        int laid = 0; LayoutEventHandler counted = delegate { laid++; }; Control[] both = { help.Parent, ((Control)Field(form, "manageSettings")).Parent };
        foreach (Control foot in both) foot.Layout += counted; slider.Value = 13; int once = laid; slider.Value = 12; foreach (Control foot in both) foot.Layout -= counted;
        check(once > 0 && once <= 4 && help.Height == Side(120), "A step lays out the feet of Manage Icons and Settings once, and not for each of their parts (" + once + ")"); await AppUpdateTests.Until(() => !kept.Enabled, 10);
        AccessibleObject heard = slider.AccessibilityObject;
        check(heard.Name == "Footer size" && heard.Value == "120%" && heard.Role == AccessibleRole.Slider && slider.AccessibleDescription == own.Hint.Text && slider.TabStop, "A screen reader hears the setting's name and its percent (" + heard.Name + ", " + heard.Value + ", " + heard.Role + ")");
        // Escape goes back to the size from before the change, until that is saved. It isn't here, however long the keys take.
        kept.Interval = 60000; await key(Keys.End); int largest = live.FooterSize; bool took = (bool)Call(form, "HandlePopupKey", Keys.Escape); int after = live.FooterSize; bool open = SettingsPage.IsOpen(form); kept.Interval = 400; await AppUpdateTests.Until(() => !kept.Enabled, 10); int written = saved();
        check(largest == 160 && took && after == 120 && slider.Value == 12 && help.Height == Side(120) && open && written == 120, "Escape takes the change back while the slider has the keys, and leaves the page open (" + largest + ", " + after + ", saved " + written + ")");
        kept.Interval = 60000; await key(Keys.Right); slider.Capture = true; slider.Value = 15; int pulled = live.FooterSize; bool dropped = (bool)Call(form, "HandlePopupKey", Keys.Escape) && !slider.Capture; int began = live.FooterSize; bool undone = (bool)Call(form, "HandlePopupKey", Keys.Escape); int first = live.FooterSize;
        check(pulled == 150 && dropped && began == 130 && undone && first == 120 && SettingsPage.IsOpen(form), "Escape during a drag goes back to where that began, and the next Escape to the size from before the first key (" + pulled + ", " + began + ", " + first + ")");
        await key(Keys.Left); Control back = (Control)Field(form, "appSettingsBack"); back.Focus(); Application.DoEvents(); slider.Focus(); bool closes = (bool)Call(form, "HandlePopupKey", Keys.Escape);
        check(closes && !SettingsPage.IsOpen(form) && live.FooterSize == 110, "Once the keys were elsewhere the size stays, and Escape closes the page (" + live.FooterSize + ")");
        // The keys are still on the slider, as after a drag, but the size is saved: Escape is the way out again, and not the way back.
        kept.Interval = 400; SettingsPage.Open(form); slider.Focus(); await key(Keys.Left); await key(Keys.Left); await AppUpdateTests.Until(() => !kept.Enabled, 10); bool still = slider.Focused, leaves = (bool)Call(form, "HandlePopupKey", Keys.Escape);
        check(still && leaves && !SettingsPage.IsOpen(form) && live.FooterSize == 90 && saved() == 90, "A size that was saved stays, and Escape closes the page (" + still + ", " + leaves + ", " + live.FooterSize + ", saved " + saved() + ")");
        // The page's wheel is the page's, also over the slider.
        SettingsPage.Open(form); form.Size = new Size(790, 570); Application.DoEvents(); await AppUpdateTests.Until(() => !kept.Enabled, 10); Panel scroll = (Panel)Field(form, "appSettingsScroll"); slider.Focus(); scroll.AutoScrollPosition = Point.Empty;
        SendMessage(slider.Handle, 0x020A, new IntPtr(-120 << 16), IntPtr.Zero); Application.DoEvents();
        check(live.FooterSize == 90 && scroll.VerticalScroll.Visible && scroll.AutoScrollPosition.Y < 0, "The wheel over the slider scrolls the page and changes no size (" + live.FooterSize + ", " + scroll.AutoScrollPosition + ")");
        // Held with the mouse it is saved when it is let go.
        scroll.AutoScrollPosition = Point.Empty; Application.DoEvents(); slider.Capture = true; slider.Value = 13; await Task.Delay(600); bool held = kept.Enabled; int whileHeld = saved(); slider.Capture = false; await AppUpdateTests.Until(() => !kept.Enabled, 10);
        check(held && whileHeld == 90 && saved() == 130, "While the thumb is held nothing is written, and once it is let go it is (" + held + ", " + whileHeld + ", " + saved() + ")");
        // An operation, a window that hides and a file that can't be written.
        slider.Value = 14; Call(form, "SetBusy", true, "Saving test artwork..."); bool waits = !slider.Enabled && saved() == 140; Call(form, "SetBusy", false, null); bool again = slider.Enabled;
        slider.Value = 15; form.Hide(); bool hid = saved() == 150; form.ShowManager(); SettingsPage.Open(form);
        object trouble = Field(form, "settingsTrouble"); AppUpdateTests.Set(form, "settingsTrouble", "Unread"); slider.Value = 16; await AppUpdateTests.Until(() => !kept.Enabled, 10); string lost = status.Text; int stays = live.FooterSize;
        AppUpdateTests.Set(form, "settingsTrouble", trouble); slider.Value = 10; await AppUpdateTests.Until(() => !kept.Enabled, 10);
        check(waits && again && hid, "Work that begins and a window that hides don't wait for that moment, and the slider pauses during the work (" + waits + ", " + again + ", " + hid + ")");
        check(lost == "Footer size changed for this session, but could not be saved." && stays == 160 && status.Text == "" && saved() == 100, "A size that could not be saved holds for the session, and the status line says so until one is saved (" + lost + ")");
        SettingsPage.Close(form); pages.SelectedIndex = 0;
    }
}
