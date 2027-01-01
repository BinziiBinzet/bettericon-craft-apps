// Local native event tests. Launches only a disposable probe through its fixture shortcut.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BetterIcon.Tray;

static class TrayTests
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendMessageRect(IntPtr window, int message, IntPtr wParam, out NativeRect rectangle);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("user32.dll")] static extern bool GetUpdateRect(IntPtr window, IntPtr rectangle, bool erase);
    delegate bool EnumProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(int thread, EnumProc callback, IntPtr data);
    [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out NativeRect area);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr region, int x, int y);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);
    [DllImport("comctl32.dll")] static extern bool ImageList_GetIconSize(IntPtr list, out int width, out int height);
    [DllImport("comctl32.dll")] static extern int ImageList_GetImageCount(IntPtr list);
    [DllImport("comctl32.dll")] static extern bool ImageList_Draw(IntPtr list, int index, IntPtr dc, int x, int y, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int operation);
    // What a control's window shows now, read from the window itself: no paint is asked for.
    static Bitmap WindowPixels(Control control)
    {
        Bitmap frame = new Bitmap(control.ClientSize.Width, control.ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (Graphics graphics = Graphics.FromImage(frame)) {
            IntPtr target = graphics.GetHdc(), source = GetDC(control.Handle);
            try { BitBlt(target, 0, 0, frame.Width, frame.Height, source, 0, 0, 0x00CC0020); }
            finally { ReleaseDC(control.Handle, source); graphics.ReleaseHdc(target); }
        }
        return frame;
    }
    static int DifferentPixels(Bitmap first, Bitmap second)
    {
        int count = 0;
        for (int y = 0; y < Math.Min(first.Height, second.Height); y++)
            for (int x = 0; x < Math.Min(first.Width, second.Width); x++) if (first.GetPixel(x, y) != second.GetPixel(x, y)) count++;
        return count;
    }
    static readonly List<object> checks = new List<object>();
    static void PlainText(LauncherForm form, string text)
    {
        // Reflected character events represent plain typing. Isolate them from
        // stale modifier state in this test thread when another app takes focus.
        // This changes no global state and injects no keyboard input.
        byte[] previous = new byte[256];
        if (!GetKeyboardState(previous)) throw new Exception("Cannot read the test thread's keyboard state.");
        byte[] plain = (byte[])previous.Clone();
        foreach (int key in new[] { 0x11, 0x12, 0xA2, 0xA3, 0xA4, 0xA5 }) plain[key] = 0;
        if (!SetKeyboardState(plain)) throw new Exception("Cannot initialize the test thread's modifiers.");
        try { foreach (char character in text) typeof(LauncherForm).GetMethod("OnKeyPress", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, new object[] { new KeyPressEventArgs(character) }); }
        finally { SetKeyboardState(previous); }
    }
    // The suite in named groups, so its parts can run at once on several PCs. BETTERICON_TRAYUI_GROUPS names the groups
    // to run, separated by commas; without it every group runs. Each check records its group and when it ended.
    static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    static readonly string[] chosen = (Environment.GetEnvironmentVariable("BETTERICON_TRAYUI_GROUPS") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(name => name.Trim()).ToArray();
    static readonly List<object> groups = new List<object>();
    static string group = "";
    static readonly string[] GroupNames = { "launcher", "context", "devbuilds", "startup", "scopes", "filetypes", "reapply", "login", "reapplyfix", "webp", "updates", "eye", "packlist", "saved", "beyond", "speed", "queue", "packmenu", "foot" };
    static bool Selected(string name)
    {
        if (chosen.Length > 0 && !chosen.Contains(name)) return false;
        group = name;
        Console.WriteLine("GROUP " + name + " starts at " + clock.Elapsed.TotalSeconds.ToString("0") + " s");
        return true;
    }
    static void Ended(string name, double started) { groups.Add(new { Group = name, Seconds = Math.Round(clock.Elapsed.TotalSeconds - started, 1) }); }
    static void Group(string name, Action run)
    {
        if (!Selected(name)) return;
        double started = clock.Elapsed.TotalSeconds;
        run();
        Ended(name, started);
    }
    static void Check(bool ok, string name)
    {
        checks.Add(new { Test = name, Passed = ok, Group = group, Seconds = Math.Round(clock.Elapsed.TotalSeconds, 1) });
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS: " + name);
    }
    static void CheckLaunchEntries()
    {
        string menu = @"C:\Fixture\Start Menu\Programs", shared = @"C:\Fixture\ProgramData\Start Menu\Programs";
        string desktop = @"C:\Fixture\Desktop", publicDesktop = @"C:\Fixture\Public\Desktop";
        string effect = @"C:\Program Files\EffectCraft\effectcraft.exe", photo = @"C:\Program Files\PhotoCraft\photocraft.exe";
        Func<string, string, string, string, string, AppEntry> entry = (app, name, shortcut, target, arguments) => new AppEntry {
            Application = app, Name = name, Shortcut = shortcut, Target = target, Arguments = arguments,
            Scope = shortcut.StartsWith(@"C:\Fixture\Public", StringComparison.OrdinalIgnoreCase) || shortcut.StartsWith(@"C:\Fixture\ProgramData", StringComparison.OrdinalIgnoreCase) ? "AllUsers" : "CurrentUser" };
        // As the worker sorts them: by name, then scope, then shortcut. The desktop copy comes first.
        AppEntry effectDesktop = entry("EffectCraft", "EffectCraft", publicDesktop + @"\EffectCraft.lnk", effect, "");
        AppEntry effectMenu = entry("EffectCraft", "EffectCraft", shared + @"\EffectCraft.lnk", effect.ToUpperInvariant(), "");
        AppEntry photoMenu = entry("PhotoCraft", "PhotoCraft", menu + @"\PhotoCraft.lnk", photo, "");
        AppEntry photoShared = entry("PhotoCraft", "PhotoCraft", shared + @"\PhotoCraft.lnk", photo, "");
        AppEntry photoVariant = entry("PhotoCraft", "PhotoCraft with OpenFill", desktop + @"\PhotoCraft with OpenFill.lnk", photo, "--openfill");
        AppEntry photoArguments = entry("PhotoCraft", "PhotoCraft", desktop + @"\PhotoCraft.lnk", photo, "--safe-mode");
        AppEntry noTarget1 = entry("FilmCraft", "FilmCraft", desktop + @"\FilmCraft.lnk", "", ""), noTarget2 = entry("FilmCraft", "FilmCraft", desktop + @"\FilmCraft.lnk", null, "");
        string[] roots = { menu, shared };
        AppEntry[] picked = LaunchEntries.Pick(new[] { effectDesktop, effectMenu }, roots);
        Check(picked.Length == 1 && picked[0] == effectMenu, "An app's Start menu shortcut and its installer's desktop copy share one Launcher entry, and the Start menu's wins");
        picked = LaunchEntries.Pick(new[] { photoShared, photoMenu }, roots);
        Check(picked.Length == 1 && picked[0] == photoMenu, "Of two Start menu copies of a shortcut, the personal one is the Launcher's entry");
        picked = LaunchEntries.Pick(new[] { photoArguments, photoMenu, photoVariant }, roots);
        Check(picked.SequenceEqual(new[] { photoMenu, photoVariant }), "A differently named shortcut keeps its own Launcher entry, and one with the same name that passes the program an option shares its entry");
        // The two shortcuts of Discord's older and newer installer, and one that starts it through its updater.
        string discord = @"C:\Fixture\Local\Discord\Discord.exe";
        AppEntry older = entry("discord", "Discord", menu + @"\Discord Inc\Discord.lnk", discord, "--processStart Discord.exe"), newer = entry("discord", "Discord", menu + @"\Discord.lnk", discord, "");
        AppEntry updater = entry("discord", "Discord", menu + @"\Discord Update\Discord.lnk", @"C:\Fixture\Local\Discord\Update.exe", "--processStart Discord.exe"), sharedDiscord = entry("discord", "Discord", shared + @"\Discord.lnk", discord.ToLowerInvariant(), "");
        AppEntry[][] pairs = { new[] { older, newer }, new[] { newer, older }, new[] { sharedDiscord, updater, older, newer }, new[] { updater, newer } };
        Check(pairs.All(pair => LaunchEntries.Pick(pair, roots).SequenceEqual(new[] { newer })) && LaunchEntries.Pick(new[] { sharedDiscord, older }, roots).SequenceEqual(new[] { sharedDiscord }) &&
            LaunchEntries.Groups(pairs[2], roots).Single().Length == 4, "Two shortcuts of one app that differ in an option are one Launcher entry, which opens the one without options, before a personal one that has some");
        // Two programs of one name are two entries, and so are two web apps of one browser and two scripts of one Python.
        AppEntry[] studios = { entry("studio", "Studio", menu + @"\One\Studio.lnk", @"C:\Fixture\Studio 1\studio.exe", ""), entry("studio", "Studio", menu + @"\Two\Studio.lnk", @"C:\Fixture\Studio 2\studio.exe", "") };
        AppEntry[] mails = new[] { "abc", "xyz" }.Select(id => entry("mail", "Mail", menu + @"\" + id + @"\Mail.lnk", @"C:\Fixture\Browser\chrome_proxy.exe", "--profile-directory=Default --app-id=" + id)).ToArray();
        AppEntry[] scripts = new[] { "a", "b" }.Select(name => entry("tool", "Tool", menu + @"\" + name + @"\Tool.lnk", @"C:\Fixture\Python\pythonw.exe", @"C:\Fixture\" + name + ".py")).ToArray();
        Check(LaunchEntries.Pick(studios.Concat(mails).Concat(scripts), roots).SequenceEqual(studios.Concat(mails).Concat(scripts)) &&
            LaunchEntries.Places(studios.Select(app => app.Target).ToArray(), studios.Select(app => app.Shortcut).ToArray()).SequenceEqual(new[] { "Studio 1", "Studio 2" }) &&
            LaunchEntries.Places(new[] { @"C:\A\App\x.exe", @"C:\B\App\x.exe" }, new[] { "1", "2" }).SequenceEqual(new[] { @"C:\A\App", @"C:\B\App" }) &&
            LaunchEntries.Places(mails.Select(app => app.Target).ToArray(), mails.Select(app => app.Shortcut).ToArray()).SequenceEqual(new[] { menu + @"\abc", menu + @"\xyz" }),
            "Two programs with one name keep an entry each, told apart by the folder they are in");
        // Which program a shortcut starts (ProgramIdentity). Test-Windows.ps1 asks the module the same.
        string[][] same = {
            new[] { discord, "", discord, "--processStart Discord.exe" }, new[] { discord, "", @"C:\Fixture\Local\Discord\Update.exe", "--processStart Discord.exe" },
            new[] { @"C:\a.exe", "", @"""C:\A.EXE""", "--background" }, new[] { @"C:\brave.exe", "--source-shortcut-location=start-menu", @"C:\brave.exe", "--source-shortcut-location=taskbar" },
            new[] { @"%windir%\system32\notepad.exe", "", Environment.ExpandEnvironmentVariables(@"%windir%\System32\NOTEPAD.EXE"), "" } };
        string[][] different = {
            new[] { @"C:\chrome_proxy.exe", "--app-id=abc", @"C:\chrome_proxy.exe", "--app-id=xyz" }, new[] { @"C:\brave.exe", "", @"C:\brave.exe", "--app-id=xyz" }, new[] { @"C:\pythonw.exe", "a.py", @"C:\pythonw.exe", "b.py" },
            new[] { @"C:\notepad.exe", "", @"C:\notepad++.exe", "" }, new[] { discord, "", @"C:\Fixture\Local\Update.exe", "--processStart Discord.exe" }, new[] { @"C:\1\studio.exe", "", @"C:\2\studio.exe", "" } };
        Func<string[], bool> alike = row => BetterIcon.Windows.ProgramIdentity.Of(row[0], row[1]) != null && BetterIcon.Windows.ProgramIdentity.Of(row[0], row[1]) == BetterIcon.Windows.ProgramIdentity.Of(row[2], row[3]);
        Check(same.All(alike) && !different.Any(alike) && new[] { "", null, "photocraft.exe", "-1:", "http://example.test/x" }.All(target => BetterIcon.Windows.ProgramIdentity.Of(target, "") == null),
            "A shortcut's program is its file, however it is spelled and whatever options it gets, except where those say what runs (" + String.Join("; ", same.Where(row => !alike(row)).Concat(different.Where(alike)).Select(row => String.Join(" ", row))) + ")");
        picked = LaunchEntries.Pick(new[] { noTarget1, noTarget2 }, roots);
        Check(picked.Length == 2, "Shortcuts with no known program each keep their own Launcher entry");
        picked = LaunchEntries.Pick(new[] { effectDesktop, effectMenu }, new string[0]);
        Check(picked.Length == 1 && picked[0] == effectDesktop, "Without a Start menu folder, the first of two shared copies is the Launcher's entry");
        picked = LaunchEntries.Pick(new[] { photoShared, entry("PhotoCraft", "PhotoCraft", desktop + @"\PhotoCraft.lnk", photo, "") }, new string[0]);
        Check(picked.Length == 1 && picked[0].Scope == "CurrentUser", "Without a Start menu folder, a personal copy is the Launcher's entry");
        picked = LaunchEntries.Pick(new[] { photoVariant, effectDesktop, photoMenu, effectMenu }, roots);
        Check(picked.SequenceEqual(new[] { photoVariant, photoMenu, effectMenu }), "Launcher entries keep the catalog's order");
        // Shortcuts in the Startup folders start their apps at sign-in. Windows spells the shared folder StartUp.
        string[] startup = { menu + @"\Startup", shared + @"\Startup" };
        AppEntry photoSignIn = entry("PhotoCraft", "PhotoCraft", menu + @"\Startup\PhotoCraft.lnk", photo, "--background");
        AppEntry effectSignIn = entry("EffectCraft", "EffectCraft", shared + @"\StartUp\EffectCraft.lnk", effect, "");
        AppEntry addedMenu = entry("comfydesktop", "Comfy Desktop", shared + @"\Comfy Desktop.lnk", @"C:\Program Files\Comfy\comfy.exe", "");
        AppEntry addedSignIn = entry("comfydesktop", "ComfyDesktop", menu + @"\Startup\ComfyDesktop.lnk", @"C:\Program Files\Comfy\comfy.exe", "--hidden");
        picked = LaunchEntries.Pick(new[] { photoSignIn, photoShared, effectSignIn, effectDesktop, addedSignIn, addedMenu }, roots, startup);
        Check(picked.SequenceEqual(new[] { photoShared, effectDesktop, addedMenu }), "An app that also starts at sign-in has one Launcher entry, its other shortcut, whatever arguments its Startup shortcut has");
        AppEntry agentSignIn = entry("PhotoCraft", "PhotoCraft Agent", menu + @"\Startup\PhotoCraft Agent.lnk", photo, "--agent");
        picked = LaunchEntries.Pick(new[] { effectSignIn, photoMenu, agentSignIn }, roots, startup);
        Check(picked.SequenceEqual(new[] { effectSignIn, photoMenu, agentSignIn }), "A Startup shortcut keeps its Launcher entry when its app has no other shortcut by that name");
    }
    static Point TabDivider(TabControl tabs) { return tabs.PointToScreen(tabs.GetTabRect(1).Location); }
    static IntPtr MousePoint(Rectangle rect)
    {
        return new IntPtr(((rect.Top + rect.Height / 2) << 16) | ((rect.Left + rect.Width / 2) & 0xffff));
    }
    static Bitmap PaintGrid(ListView grid)
    {
        Bitmap frame = new Bitmap(grid.Width, grid.Height);
        grid.Refresh();
        grid.DrawToBitmap(frame, grid.ClientRectangle);
        return frame;
    }
    static void CheckLauncherFeedback(ListView grid, string root)
    {
        Rectangle tile = grid.Items[0].Bounds;
        IntPtr point = MousePoint(grid.GetItemRect(0, ItemBoundsPortion.Icon));
        SendMessage(grid.Handle, 0x02A3, IntPtr.Zero, IntPtr.Zero); // WM_MOUSELEAVE
        using (Bitmap idle = PaintGrid(grid)) {
            SendMessage(grid.Handle, 0x0200, IntPtr.Zero, point);
            using (Bitmap hover = PaintGrid(grid)) {
                Check(grid.SelectedItems.Count == 0, "Hover brightens artwork without committing a selection");
                SendMessage(grid.Handle, 0x02A3, IntPtr.Zero, IntPtr.Zero);
                grid.Items[0].Selected = grid.Items[0].Focused = true;
                using (Bitmap selected = PaintGrid(grid)) {
                    int brighter = 0, changedBackground = 0, different = 0;
                    Rectangle icon = grid.GetItemRect(0, ItemBoundsPortion.Icon);
                    for (int y = tile.Top; y < tile.Bottom; y++)
                        for (int x = tile.Left; x < tile.Right; x++) {
                            Color before = idle.GetPixel(x, y), after = hover.GetPixel(x, y);
                            // Inside the image, antialiased artwork may round to the background RGB.
                            if (!icon.Contains(x, y) && before != after) changedBackground++;
                            if (after.R > before.R + 8 || after.G > before.G + 8 || after.B > before.B + 8) brighter++;
                            if (after != selected.GetPixel(x, y)) different++;
                        }
                    Check(brighter > 50 && changedBackground == 0 && different == 0,
                        "Mouse and keyboard brighten the same artwork with clear padding (" + brighter + " brighter pixels, " +
                        changedBackground + " changed background pixels, " + different + " mouse/keyboard differences)");
                }
            }
        }
        // The receiving shortcut writes one unique receipt per launched process.
        int initial = Directory.GetFiles(root, "launches.txt.*.launched").Length;
        point = MousePoint(grid.GetItemRect(2, ItemBoundsPortion.Label));
        Rectangle cell = grid.GetItemRect(2, ItemBoundsPortion.Icon);
        IntPtr window = grid.Handle;
        // Deliver anything the hover checks left queued before the press begins.
        Application.DoEvents();
        Rectangle restBox, heldBox, backBox; double restLight, heldLight, backLight;
        using (Bitmap resting = PaintGrid(grid)) {
            Artwork(resting, cell, grid.BackColor, out restBox, out restLight);
            // The native list waits in its own loop while the button is down. Look at the grid from inside that loop.
            Bitmap held = null; bool done = false;
            using (System.Windows.Forms.Timer whileDown = new System.Windows.Forms.Timer { Interval = 40 }) {
                whileDown.Tick += delegate { whileDown.Stop(); held = PaintGrid(grid); PostMessage(window, 0x0202, IntPtr.Zero, point); };
                // Release the button anyway if that loop never runs the timer, so a failure cannot hang the suite.
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(3000); if (!done && held == null) PostMessage(window, 0x0202, IntPtr.Zero, point); });
                whileDown.Start();
                SendMessage(window, 0x0201, new IntPtr(1), point);
                done = true;
            }
            Check(held != null, "The grid can be seen while the mouse button is held on an app");
            using (held) Artwork(held, cell, grid.BackColor, out heldBox, out heldLight);
            using (Bitmap released = PaintGrid(grid)) Artwork(released, cell, grid.BackColor, out backBox, out backLight);
        }
        Check(restBox.Width > 12 && heldBox.Width <= restBox.Width - 2 && heldBox.Height <= restBox.Height - 2
            && Math.Abs(heldBox.Left + heldBox.Right - restBox.Left - restBox.Right) <= 2 && Math.Abs(heldBox.Top + heldBox.Bottom - restBox.Top - restBox.Bottom) <= 2
            && heldLight < restLight * 0.95,
            "Holding the mouse button on an app draws its artwork slightly smaller, centered and darker (" + restBox.Size + " to " + heldBox.Size + ", brightness " + (int)restLight + " to " + (int)heldLight + ")");
        Check(backBox.Width >= restBox.Width - 1 && backBox.Height >= restBox.Height - 1 && backLight >= restLight,
            "Releasing the button returns the artwork to full size (" + backBox.Size + ", brightness " + (int)backLight + ")");
        Application.DoEvents();
        for (int retry = 0; retry < 100 && Directory.GetFiles(root, "launches.txt.*.launched").Length == initial; retry++) {
            Application.DoEvents();
            Thread.Sleep(20);
        }
        Check(Directory.GetFiles(root, "launches.txt.*.launched").Length == initial + 1,
            "One left click on the app label opens the fixture shortcut exactly once");
        PostMessage(grid.Handle, 0x0203, new IntPtr(1), point); // second press of a double-click
        PostMessage(grid.Handle, 0x0202, IntPtr.Zero, point);
        Application.DoEvents();
        for (int elapsed = 0; elapsed < SystemInformation.DoubleClickTime + 100; elapsed += 20) {
            Application.DoEvents();
            Thread.Sleep(20);
        }
        Check(Directory.GetFiles(root, "launches.txt.*.launched").Length == initial + 1,
            "The second press of a double-click does not open a duplicate app");

        // A press that turns into a drag carries the app, which stays pressed until it is let go, and opens nothing.
        // Let go on the left half of the first app, the third app goes in front of it.
        Rectangle firstIcon = grid.GetItemRect(0, ItemBoundsPortion.Icon);
        IntPtr away = MousePoint(new Rectangle(firstIcon.Left, firstIcon.Top, firstIcon.Width / 2, firstIcon.Height));
        ListViewItem carried = grid.Items[2];
        string[] usualOrder = grid.Items.Cast<ListViewItem>().Select(item => item.Text).ToArray();
        bool moved = false;
        using (System.Windows.Forms.Timer whileDown = new System.Windows.Forms.Timer { Interval = 40 }) {
            whileDown.Tick += delegate { whileDown.Stop(); moved = true; PostMessage(window, 0x0200, new IntPtr(1), away); };
            ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(3000); if (!moved) PostMessage(window, 0x0202, IntPtr.Zero, point); });
            whileDown.Start();
            SendMessage(window, 0x0201, new IntPtr(1), point);
        }
        // The native list's own loop ends once the press became a drag. A real drag then sends the window a stream of
        // moves with the button held, each through its message handler, wherever the pointer goes: here over the last
        // app first, then back over the first. The app follows them, not where the pointer was when the drag began.
        Rectangle lastIcon = grid.GetItemRect(grid.Items.Count - 1, ItemBoundsPortion.Icon);
        Type gridType = grid.GetType();
        Func<bool> carrying = () => (bool)gridType.GetProperty("Reordering").GetValue(grid, null);
        bool began = carrying();
        SendMessage(window, 0x0200, new IntPtr(1), MousePoint(new Rectangle(lastIcon.Right - 4, lastIcon.Top, 2, lastIcon.Height)));
        SendMessage(window, 0x0200, new IntPtr(1), away);
        Application.DoEvents();
        bool kept = carrying() && grid.Capture;
        SendMessage(window, 0x0202, IntPtr.Zero, away);
        for (int elapsed = 0; elapsed < 300; elapsed += 20) { Application.DoEvents(); Thread.Sleep(20); }
        Check(began && kept && !carrying() && !grid.Capture, "A dragged app stays carried, with the mouse held by the Launcher, while the pointer moves with the button down, and is let go when the button comes up" +
            " (began " + began + ", held " + kept + ")");
        // The pointer is still over the app, which draws it lighter: measured as at rest, with the pointer gone.
        SendMessage(window, 0x02A3, IntPtr.Zero, IntPtr.Zero); Application.DoEvents();
        bool first = grid.Items.Count == usualOrder.Length && grid.Items[0] == carried;
        foreach (ListViewItem item in grid.Items) item.Selected = item.Focused = false;
        Rectangle draggedBox; double draggedLight;
        using (Bitmap dragged = PaintGrid(grid)) Artwork(dragged, grid.GetItemRect(0, ItemBoundsPortion.Icon), grid.BackColor, out draggedBox, out draggedLight);
        Check(moved && first && draggedBox.Width >= restBox.Width - 1 && draggedBox.Height >= restBox.Height - 1
            && Directory.GetFiles(root, "launches.txt.*.launched").Length == initial + 1,
            "An app dragged with the mouse and let go on the first app goes in front of it, is drawn at full size again, and nothing opens (" + draggedBox.Size +
            "; " + String.Join(", ", grid.Items.Cast<ListViewItem>().Select(item => item.Text)) + ")");
        // The checks that follow find the apps in their usual order.
        typeof(LauncherForm).GetMethod("ResetAppOrder", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(grid.FindForm(), null);
        Application.DoEvents();
        Check(grid.Items.Cast<ListViewItem>().Select(item => item.Text).SequenceEqual(usualOrder), "Resetting the order puts the dragged app back in its usual place");
    }
    // The extent and average brightness of the artwork drawn inside one icon cell.
    static void Artwork(Bitmap frame, Rectangle cell, Color background, out Rectangle box, out double brightness)
    {
        cell.Intersect(new Rectangle(Point.Empty, frame.Size));
        int left = Int32.MaxValue, top = Int32.MaxValue, right = -1, bottom = -1, count = 0; long sum = 0;
        for (int y = cell.Top; y < cell.Bottom; y++)
            for (int x = cell.Left; x < cell.Right; x++) {
                Color pixel = frame.GetPixel(x, y);
                if (Math.Abs(pixel.R - background.R) + Math.Abs(pixel.G - background.G) + Math.Abs(pixel.B - background.B) < 24) continue;
                left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y);
                sum += pixel.R + pixel.G + pixel.B; count++;
            }
        box = count == 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        brightness = count == 0 ? 0 : (double)sum / count;
    }
    static void ClickTab(TabControl tabs, int index)
    {
        Rectangle tab = tabs.GetTabRect(index);
        IntPtr point = new IntPtr(((tab.Top + tab.Height / 2) << 16) | (tab.Left + tab.Width / 2));
        SendMessage(tabs.Handle, 0x0201, new IntPtr(1), point);
        SendMessage(tabs.Handle, 0x0202, IntPtr.Zero, point);
    }
    static void ResizePopup(LauncherForm form, Size size)
    {
        SendMessage(form.Handle, 0x0231, IntPtr.Zero, IntPtr.Zero); // WM_ENTERSIZEMOVE
        form.Size = size;
        SendMessage(form.Handle, 0x0232, IntPtr.Zero, IntPtr.Zero); // WM_EXITSIZEMOVE
    }
    static void CheckTabWindowSizes(string root, string source)
    {
        Size compact = new Size(301, 261), manage = new Size(836, 606);
        foreach (Rectangle area in new[] { new Rectangle(-1440, -180, 1440, 850), new Rectangle(40, 60, 640, 480), new Rectangle(-1, -1, 1, 1) }) {
            foreach (Point edge in new[] { area.Location, new Point(area.Right, area.Bottom) }) {
                Rectangle a = PopupPlacement.AtTabDivider(compact, manage, edge, area);
                Point join = new Point(a.Left + a.Width / 2, a.Top);
                Rectangle b = PopupPlacement.AtTabDivider(manage, compact, join, area);
                Check(area.Contains(a) && area.Contains(b) && b.Left + b.Width / 2 == join.X && b.Top == join.Y,
                    "Both tab sizes fit around one divider on work area " + area + " near " + edge);
            }
        }
        string state = Path.Combine(root, "tab-sizes"), path = Path.Combine(state, "tray-preferences.json");
        Directory.CreateDirectory(state);
        File.WriteAllText(path, "{\"Scope\":\"AllUsers\",\"IconSize\":72}");
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { root }, StateDirectory = state, KeepOpenForAutomation = true };
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Rectangle work = Screen.PrimaryScreen.WorkingArea;
        Point middle = new Point(work.Left + work.Width / 2, work.Top + work.Height / 2);
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset)) {
            for (int pass = 0; pass < 2; pass++) using (LauncherForm form = new LauncherForm(source, fixture, true, show, stop)) {
                try {
                    form.ShowAtCursor(middle);
                    TabControl tabs = (TabControl)typeof(LauncherForm).GetField("pages", instance).GetValue(form);
                    if (pass == 0) {
                        Check(form.Bounds == PopupPlacement.CenteredOnCursor(new Size(900, 818), middle, work), "Existing preferences open at the original default size");
                        form.Hide(); form.ToggleAboveTray(middle);
                        Check(tabs.SelectedIndex == 0, "Equal saved sizes open Launcher from the tray");
                        typeof(LauncherForm).GetMethod("UpdateHotkeyHint", instance).Invoke(form, null);
                        ResizePopup(form, new Size(110, 90));
                        LinkLabel shortcut = (LinkLabel)typeof(LauncherForm).GetField("launcherShortcut", instance).GetValue(form);
                        ListView grid = (ListView)typeof(LauncherForm).GetField("apps", instance).GetValue(form);
                        Button toSettings = (Button)typeof(LauncherForm).GetField("launcherSettings", instance).GetValue(form);
                        // How far the shortcut's own text reaches on the lines the Settings gear shares with it.
                        int reach = -1;
                        using (Bitmap drawn = new Bitmap(shortcut.Width, shortcut.Height)) {
                            shortcut.DrawToBitmap(drawn, new Rectangle(Point.Empty, shortcut.Size));
                            Color paper = shortcut.BackColor;
                            for (int y = Math.Max(0, toSettings.Top - shortcut.Top); y < Math.Min(shortcut.Height, toSettings.Bottom - shortcut.Top); y++)
                                for (int x = shortcut.Width - 1; x > reach; x--) {
                                    Color pixel = drawn.GetPixel(x, y);
                                    if (Math.Abs(pixel.R - paper.R) + Math.Abs(pixel.G - paper.G) + Math.Abs(pixel.B - paper.B) > 30) reach = x;
                                }
                        }
                        bool settingsFits = toSettings.Visible && toSettings.Image != null && toSettings.AccessibleName == "Settings" && toSettings.Parent == shortcut.Parent &&
                            toSettings.Parent.ClientRectangle.Contains(toSettings.Bounds) && toSettings.Right == toSettings.Parent.ClientSize.Width - 6 && shortcut.Left == 0 && shortcut.Left + reach < toSettings.Left;
                        Check(settingsFits, "Compact Launcher also fits its Settings gear, at the right of a line the shortcut's text leaves room on" + (settingsFits ? "" :
                            ": gear " + toSettings.Bounds + " in " + toSettings.Parent.ClientRectangle + ", text reaches " + (shortcut.Left + reach) + " of " + shortcut.Bounds));
                        bool compactFits = form.Size == new Size(300, 260) && tabs.GetTabRect(1).Right <= tabs.ClientSize.Width &&
                            shortcut.Visible && shortcut.Text.Contains("unavailable") && shortcut.Parent.ClientRectangle.Contains(shortcut.Bounds) &&
                            shortcut.Height >= shortcut.GetPreferredSize(new Size(shortcut.Width, 0)).Height && grid.Height >= 48;
                        Check(compactFits, "Compact Launcher fits both tab headers, the unavailable-shortcut link and the app grid" + (compactFits ? "" :
                            ": window " + form.Size + ", link " + shortcut.Bounds + " in " + shortcut.Parent.ClientRectangle + ", needs " + shortcut.GetPreferredSize(new Size(shortcut.Width, 0)).Height +
                            ", grid " + grid.Height + ", \"" + shortcut.Text + "\""));
                        ResizePopup(form, compact);
                    }
                    Check(form.Size == compact, "Launcher restores its own odd-sized window, pass " + pass);
                    Point join = TabDivider(tabs);
                    ClickTab(tabs, 1);
                    Check(tabs.SelectedIndex == 1 && TabDivider(tabs) == join && form.MinimumSize == new Size(790, 570),
                        "Clicking Manage Icons keeps the native tab divider fixed and applies its own minimum, pass " + pass);
                    if (pass == 0) {
                        ResizePopup(form, new Size(110, 90));
                        Check(form.Size == new Size(790, 570), "Manage Icons retains its larger minimum after a compact Launcher resize");
                        ResizePopup(form, manage);
                    }
                    Check(form.Size == manage, "Manage Icons restores its own dimensions, pass " + pass);
                    if (pass == 0) {
                        // One switch to Manage Icons, watched: the window's size when the tab shows, the sizes the tab's
                        // contents are arranged at, and what is still to paint when the click is over.
                        ClickTab(tabs, 0);
                        Application.DoEvents();
                        TabPage managePage = tabs.TabPages[1];
                        Control contents = managePage.Controls[0];
                        Size contentsSize = contents.Size, shownAt = Size.Empty;
                        List<Size> arranged = new List<Size>(), windowSizes = new List<Size>();
                        EventHandler shown = delegate { if (managePage.Visible) shownAt = form.Size; };
                        LayoutEventHandler laidOut = delegate { arranged.Add(contents.Size); };
                        EventHandler resized = delegate { windowSizes.Add(form.Size); };
                        managePage.VisibleChanged += shown; contents.Layout += laidOut; form.SizeChanged += resized;
                        try { ClickTab(tabs, 1); }
                        finally { managePage.VisibleChanged -= shown; contents.Layout -= laidOut; form.SizeChanged -= resized; }
                        bool sizedFirst = shownAt == manage && windowSizes.Count == 1 && windowSizes[0] == manage;
                        Check(sizedFirst, "The window takes Manage Icons' size once, before the tab shows" + (sizedFirst ? "" :
                            ": shown at " + shownAt + ", window sizes " + String.Join(", ", windowSizes)));
                        bool once = arranged.Count > 0 && arranged.Count <= 2 && arranged.All(size => size == contentsSize) && contents.Size == contentsSize;
                        Check(once, "Manage Icons is arranged at its own size only when its tab shows, not at the Launcher's" + (once ? "" :
                            ": " + arranged.Count + " times, at " + String.Join(", ", arranged.Distinct()) + ", for " + contentsSize));
                        Func<Control, IEnumerable<Control>> tree = null;
                        tree = control => new[] { control }.Concat(control.Controls.Cast<Control>().SelectMany(child => tree(child)));
                        string[] unpainted = tree(contents).Where(control => control.Visible && control.IsHandleCreated && GetUpdateRect(control.Handle, IntPtr.Zero, false))
                            .Select(control => String.IsNullOrEmpty(control.Name) ? control.GetType().Name : control.Name).ToArray();
                        Check(unpainted.Length == 0, "Manage Icons is painted whole when the click that shows it is over" + (unpainted.Length == 0 ? "" :
                            ": still to paint " + String.Join(", ", unpainted)));
                    }
                    join = TabDivider(tabs);
                    for (int i = 0; i < 4; i++) {
                        int page = i % 2;
                        ClickTab(tabs, page);
                        Check(tabs.SelectedIndex == page && form.Size == (page == 0 ? compact : manage) && TabDivider(tabs) == join,
                            "Repeated tab clicks preserve both sizes and the divider pixel, pass " + pass + ", switch " + i);
                    }
                    form.Hide();
                    form.ToggleAboveTray(new Point(work.Right - 1, work.Bottom - 1));
                    join = TabDivider(tabs);
                    Check(tabs.SelectedIndex == 1 && form.Size == manage && work.Contains(form.Bounds) && work.Bottom - form.Bottom <= 9,
                        "A tray click opens the larger Manage Icons tab adjacent to the taskbar");
                    ClickTab(tabs, 0);
                    Check(TabDivider(tabs) == join && form.Size == compact && work.Contains(form.Bounds), "Launcher fits at the tray edge without moving the divider");
                    ClickTab(tabs, 1); form.ShowAtCursor(middle);
                    Check(tabs.SelectedIndex == 0 && form.Size == compact, "The keyboard shortcut opens Launcher even when Manage Icons is larger and visible");
                    if (pass == 0) {
                        Size wide = new Size(1024, 540);
                        ResizePopup(form, wide); form.Hide(); form.ToggleAboveTray(middle);
                        Check(tabs.SelectedIndex == 0 && form.Size == wide, "The tray chooses Launcher when it has more area but less height than Manage Icons");
                        ResizePopup(form, compact);
                    }
                    Preferences saved = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
                    Check(saved.LauncherWindowSize == compact && saved.ManageWindowSize == manage && saved.IconSize == 72 && saved.Scope == "AllUsers",
                        "Only resized tabs update their saved dimensions and other preferences survive");
                }
                finally { typeof(LauncherForm).GetMethod("RequestExternalStop", instance).Invoke(form, null); }
            }
        }
    }
    static void CheckProjectLink(LinkLabel link, string root)
    {
        string target = (string)link.Links[0].LinkData;
        Check(target == "https://github.com/BinziiBinzet/bettericon-craft-apps" &&
            link.Text == "Better Icon for ArtCraft version " + typeof(LauncherForm).Assembly.GetName().Version.ToString(3),
            "The full version label links to the BetterIcon repository");
        // Use the same shell action with a disposable shortcut so the check cannot open the user's browser.
        int before = Directory.GetFiles(root, "launches.txt.*.launched").Length;
        try {
            link.Links[0].LinkData = Path.Combine(root, "PhotoCraft.lnk");
            ((IButtonControl)link).PerformClick();
            Check(SpinWait.SpinUntil(() => Directory.GetFiles(root, "launches.txt.*.launched").Length == before + 1, 5000),
                "Activating the version link hands its destination to the Windows shell");
        }
        finally { link.Links[0].LinkData = target; }
    }
    static void CheckWindowResizing(LauncherForm form)
    {
        int style = GetWindowLong(form.Handle, -16);
        Check((style & 0x00040000) != 0 && (style & (0x00C00000 | 0x00080000)) == 0,
            "The popup supports native resizing without a caption or window buttons");
        Check(form.ClientSize == form.Size, "The resize frame adds no nonclient inset or title bar");
        int lastX = form.ClientSize.Width - 2, lastY = form.ClientSize.Height - 2;
        Point[] points = { new Point(1, lastY / 2), new Point(lastX, lastY / 2), new Point(lastX / 2, 1), new Point(lastX / 2, lastY),
            new Point(14, 14), new Point(lastX - 13, 14), new Point(14, lastY - 13), new Point(lastX - 13, lastY - 13) };
        int[] expected = { 10, 11, 12, 15, 13, 14, 16, 17 };
        for (int i = 0; i < points.Length; i++) {
            Point screen = form.PointToScreen(points[i]);
            IntPtr position = new IntPtr(unchecked((screen.X & 0xFFFF) | ((screen.Y & 0xFFFF) << 16)));
            int actual = SendMessage(form.Handle, 0x0084, IntPtr.Zero, position).ToInt32(); IntPtr window = WindowFromPoint(screen);
            Check(actual == expected[i] && window == form.Handle,
                "Native resize direction " + expected[i] + " remains reachable along the outline and through child controls (hit=" + actual + ", window=" + window + ", form=" + form.Handle + ", point=" + screen + ", bounds=" + form.Bounds + ", region=" + (form.Region != null && form.Region.IsVisible(points[i])) + ")");
        }
        Point center = form.PointToScreen(new Point(form.ClientSize.Width / 2, form.ClientSize.Height / 2));
        Check(SendMessage(form.Handle, 0x0084, IntPtr.Zero, new IntPtr(unchecked((center.X & 0xFFFF) | ((center.Y & 0xFFFF) << 16)))).ToInt32() == 1,
            "The popup interior stays client content rather than a draggable title bar");
    }
    static bool NativeRoundedOutline(LauncherForm form)
    {
        IntPtr region = CreateRectRgn(0, 0, 0, 0);
        try {
            return GetWindowRgn(form.Handle, region) == 3 && !PtInRegion(region, 0, 0) && !PtInRegion(region, 8, 8) && PtInRegion(region, 16, 6)
                && PtInRegion(region, 32, 1) && PtInRegion(region, form.Width / 2, form.Height / 2)
                && !PtInRegion(region, form.Width - 1, 0) && !PtInRegion(region, 0, form.Height - 1) && !PtInRegion(region, form.Width - 1, form.Height - 1)
                && PtInRegion(region, form.Width - 17, form.Height - 7);
        }
        finally { DeleteObject(region); }
    }
    // Every pixel of the four corners is either the window's own or drawn by its corner, as opaque as the curve covers it.
    static string CornerPixelProblem(Form form, Color color)
    {
        const int radius = 32;
        byte[] covered = WindowCorners.Coverage(radius);
        IntPtr region = CreateRectRgn(0, 0, 0, 0);
        try {
            if (GetWindowRgn(form.Handle, region) == 0) return "no region";
            for (int corner = 0; corner < 4; corner++) using (Bitmap edge = WindowCorners.Draw(corner, form.Size, radius, color, WindowCorners.Shadow.None))
                for (int y = 0; y < radius; y++) for (int x = 0; x < radius; x++) {
                    int alpha = covered[y * radius + x], column = (corner & 1) == 0 ? x : radius - 1 - x, row = (corner & 2) == 0 ? y : radius - 1 - y;
                    bool own = PtInRegion(region, (corner & 1) == 0 ? x : form.Width - 1 - x, (corner & 2) == 0 ? y : form.Height - 1 - y);
                    Color drawn = edge.GetPixel(column, row);
                    if (own != (alpha == 255) || drawn.A != (alpha == 255 ? 0 : alpha)) return "corner " + corner + " pixel " + x + "," + y + ": covered " + alpha + ", window " + own + ", drawn " + drawn;
                    if (drawn.A > 128 && Math.Max(Math.Abs(drawn.R - color.R), Math.Max(Math.Abs(drawn.G - color.G), Math.Abs(drawn.B - color.B))) > 2) return "corner " + corner + " pixel " + x + "," + y + " is " + drawn + ", not " + color;
                }
        }
        finally { DeleteObject(region); }
        return null;
    }
    static List<IntPtr> CornerWindows(Form form)
    {
        List<IntPtr> found = new List<IntPtr>();
        // Layered, click-through, kept off the taskbar and never active (WS_EX_LAYERED, TRANSPARENT, TOOLWINDOW, NOACTIVATE).
        EnumThreadWindows(GetCurrentThreadId(), delegate(IntPtr window, IntPtr data) {
            if (GetWindow(window, 4) == form.Handle && (GetWindowLong(window, -20) & 0x080800A0) == 0x080800A0) found.Add(window);
            return true;
        }, IntPtr.Zero);
        return found;
    }
    static WindowCorners.Shadow SystemShadow(Form form) { return SystemInformation.IsDropShadowEnabled ? WindowCorners.Shadow.For(32, form.DeviceDpi) : WindowCorners.Shadow.None; }
    // The four corners and the four sides of the shadow that show are where they belong, and no others do.
    static bool CornersPlaced(Form form, WindowCorners.Shadow shadow)
    {
        NativeRect at;
        List<Rectangle> places = new List<Rectangle>(), expected = new List<Rectangle>();
        foreach (IntPtr window in CornerWindows(form))
            if (IsWindowVisible(window) && GetWindowRect(window, out at)) places.Add(Rectangle.FromLTRB(at.Left, at.Top, at.Right, at.Bottom));
        for (int edge = 0; edge < 8; edge++) { Rectangle place = WindowCorners.Place(edge, form.Bounds, 32, shadow); if (place.Width > 0 && place.Height > 0) expected.Add(place); }
        return places.Count == expected.Count && expected.All(places.Contains);
    }
    // The eight pictures together against a plain blur of the window's whole shape: how dark each pixel outside it is.
    static string ShadowProblem(Size window, WindowCorners.Shadow shadow)
    {
        const int radius = 32; Color ink = Color.FromArgb(200, 100, 50);
        byte[] covered = WindowCorners.Coverage(radius);
        int reach = shadow.Reach, width = window.Width + reach * 2, height = window.Height + reach * 2;
        Func<int, int, double> shape = (x, y) => {
            int across = Math.Min(x, window.Width - 1 - x), down = Math.Min(y, window.Height - 1 - y);
            return across < 0 || down < 0 ? 0 : across < radius && down < radius ? covered[down * radius + across] / 255.0 : 1;
        };
        double[] weight = new double[reach * 2 + 1], rows = new double[width * height];
        for (int i = 0; i < weight.Length; i++) weight[i] = Math.Exp(-Math.Pow((i - reach) / (reach / 2.8), 2) / 2);
        double sum = weight.Sum();
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) for (int i = 0; i < weight.Length; i++)
            rows[y * width + x] += weight[i] / sum * shape(x - reach + i - reach, y - reach);
        bool[] drawn = new bool[width * (height + shadow.Drop)];
        for (int edge = 0; edge < 8; edge++) {
            Rectangle place = WindowCorners.Place(edge, new Rectangle(Point.Empty, window), radius, shadow);
            using (Bitmap picture = WindowCorners.Draw(edge, window, radius, ink, shadow)) for (int row = 0; row < place.Height; row++) for (int column = 0; column < place.Width; column++) {
                int x = place.X + column, y = place.Y + row, at = (y + reach) * width + x + reach;
                if (drawn[at]) return "two pictures share " + x + "," + y;
                drawn[at] = true;
                double own = shape(x, y), dark = 0;
                for (int i = 0; i < weight.Length; i++) { int line = y - shadow.Drop + i; if (line >= 0 && line < height) dark += weight[i] / sum * rows[line * width + x + reach]; }
                double wanted = own == 1 ? 0 : 255 * (own + 0.4 * dark * (1 - own));
                Color got = picture.GetPixel(column, row);
                if (Math.Abs(got.A - wanted) > 1.5) return "edge " + edge + " pixel " + x + "," + y + " is " + got.A + ", not " + wanted.ToString("0.0");
                if (own == 0 && (got.R | got.G | got.B) != 0) return "the shadow at " + x + "," + y + " is " + got;
            }
        }
        for (int y = -reach + shadow.Drop; y < window.Height + reach + shadow.Drop; y++) for (int x = -reach; x < window.Width + reach; x++)
            if (shape(x, y) < 1 && !drawn[(y + reach) * width + x + reach]) return "nothing draws " + x + "," + y;
        return null;
    }
    static bool CornersHidden(Form form) { return CornerWindows(form).All(window => !IsWindowVisible(window)); }
    static void CheckSmoothCorners(LauncherForm form)
    {
        byte[] covered = WindowCorners.Coverage(32);
        double area = covered.Sum(part => part / 255.0);
        Check(covered.Count(part => part > 0 && part < 255) > 40 && covered.Where(part => part > 0 && part < 255).Distinct().Count() > 20 && Math.Abs(area - Math.PI * 256) < 0.5,
            "The corner's edge fades by how much of each pixel the 32-pixel curve covers (area " + area.ToString("0.00") + " px)");
        Rectangle previous = form.Bounds;
        foreach (Rectangle bounds in new[] { previous, new Rectangle(previous.X + 13, previous.Y + 7, 791, 573), new Rectangle(previous.X + 40, previous.Y + 20, 1100, 800) }) {
            form.Bounds = bounds; Application.DoEvents();
            string problem = CornerPixelProblem(form, form.BackColor);
            Check(problem == null && CornersPlaced(form, SystemShadow(form)), "The window and its four smooth corners share every pixel of the curve at " + bounds + (problem == null ? "" : ": " + problem));
        }
        form.Bounds = previous;
        form.Hide(); bool hidden = CornersHidden(form);
        form.Show(); bool back = CornersPlaced(form, SystemShadow(form));
        form.WindowState = FormWindowState.Minimized; Application.DoEvents(); bool minimized = CornersHidden(form);
        form.WindowState = FormWindowState.Normal; Application.DoEvents();
        Check(hidden && back && minimized && CornersPlaced(form, SystemShadow(form)), "The smooth corners and the shadow hide, minimize and come back with the window (" + hidden + ", " + back + ", " + minimized + ")");
        using (Form dialog = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(form.Location, new Size(200, 120)) }) {
            dialog.Show(form); Application.DoEvents(); form.Activate(); Application.DoEvents();
            List<IntPtr> below = new List<IntPtr>();
            for (IntPtr window = GetWindow(dialog.Handle, 2); window != IntPtr.Zero; window = GetWindow(window, 2)) below.Add(window);
            int own = below.IndexOf(form.Handle);
            Check(own > 0 && CornerWindows(form).All(window => below.IndexOf(window) >= 0 && below.IndexOf(window) < own), "The smooth corners and the shadow lie above the window and under its dialogs");
        }
        // A window made again, and one that changes color, as with the theme.
        using (Form plain = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(previous.Location, new Size(640, 600)), BackColor = Color.White })
        using (WindowCorners corners = new WindowCorners(plain)) {
            FieldInfo drawn = typeof(WindowCorners).GetField("drawnColor", BindingFlags.Instance | BindingFlags.NonPublic);
            WindowCorners.Shadow shadow = WindowCorners.Shadow.For(32, plain.DeviceDpi), none = WindowCorners.Shadow.None;
            plain.Show(); corners.Follow(32, true, true); bool first = CornersPlaced(plain, shadow);
            plain.BackColor = Color.FromArgb(20, 30, 40); corners.Follow(32, true, true); bool recolored = (Color)drawn.GetValue(corners) == plain.BackColor;
            typeof(Control).GetMethod("RecreateHandle", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(plain, null);
            corners.Follow(32, true, true); bool again = CornersPlaced(plain, shadow);
            corners.Follow(32, false, true); bool square = CornersHidden(plain);
            corners.Follow(32, true, false); bool off = CornersPlaced(plain, none);
            corners.Follow(32, true, true); bool on = CornersPlaced(plain, shadow);
            plain.Size = new Size(500, 64 + shadow.Reach * 2 - 1); corners.Follow(32, true, true); bool small = CornersPlaced(plain, none);
            plain.Size = new Size(500, 64 + shadow.Reach * 2); corners.Follow(32, true, true); bool enough = CornersPlaced(plain, shadow);
            Check(off && on && small && enough, "The shadow can be left out, and a window too small for it keeps its corners (" + off + ", " + on + ", " + small + ", " + enough + ")");
            corners.Dispose();
            Check(first && recolored && again && square && CornerWindows(plain).Count == 0, "Smooth corners follow a new color and a window made again, and leave with it (" + first + ", " + recolored + ", " + again + ", " + square + ")");
        }
        object held = typeof(LauncherForm).GetField("corners", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
        Preferences preferences = (Preferences)typeof(LauncherForm).GetField("preferences", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
        MethodInfo appearance = typeof(LauncherForm).GetMethod("ApplyAppearance", BindingFlags.Instance | BindingFlags.NonPublic);
        string mode = preferences.AppearanceMode; List<Color> colors = new List<Color>(); bool same = true;
        foreach (string next in new[] { "Dark", "Light", mode }) {
            preferences.AppearanceMode = next; appearance.Invoke(form, null);
            Color color = (Color)typeof(WindowCorners).GetField("drawnColor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(held);
            colors.Add(color); same &= color == form.BackColor;
        }
        Check(same && colors[0] != colors[1], "The smooth corners take the window's color in each theme");
        foreach (int dpi in new[] { 96, 144 }) {
            WindowCorners.Shadow shadow = WindowCorners.Shadow.For(32, dpi);
            string problem = ShadowProblem(new Size(64 + shadow.Reach * 2 + 37, 64 + shadow.Reach * 2 + 11), shadow);
            Check(problem == null && shadow.Reach == 56 * dpi / 96 && shadow.Drop == 16 * dpi / 96, "The shadow at " + dpi + " dpi is one even blur of the window's shape, with no gap or overlap" + (problem == null ? "" : ": " + problem));
        }
        FieldInfo palette = typeof(LauncherForm).GetField("appearancePalette", BindingFlags.Instance | BindingFlags.NonPublic);
        object theme = palette.GetValue(form); MethodInfo follow = typeof(LauncherForm).GetMethod("SmoothCorners", BindingFlags.Instance | BindingFlags.NonPublic);
        palette.SetValue(form, new AppearancePalette { HighContrast = true }); follow.Invoke(form, null); bool plainer = CornersPlaced(form, WindowCorners.Shadow.None);
        palette.SetValue(form, theme); follow.Invoke(form, null);
        Check(plainer && CornersPlaced(form, SystemShadow(form)), "High contrast leaves the shadow out (" + plainer + ")");
    }
    static void CheckRoundedWindow(LauncherForm form)
    {
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        TabControl pages = (TabControl)typeof(LauncherForm).GetField("pages", instance).GetValue(form);
        Size previous = form.Size;
        Check(NativeRoundedOutline(form), "The real native outline has the selected 32-pixel radius and transparent outer corners");
        foreach (Size size in new[] { new Size(790, 570), new Size(1100, 800) }) {
            form.Size = size; Application.DoEvents();
            Check(NativeRoundedOutline(form), "Resizing to " + size + " rebuilds all rounded edges without leaving the old outline");
        }
        form.Size = previous;
        for (int page = 0; page < 2; page++) {
            pages.SelectedIndex = page; Application.DoEvents();
            Point corner = form.PointToScreen(new Point(14, form.Height - 15));
            Check(WindowFromPoint(corner) == form.Handle, "The " + (page == 0 ? "Launcher" : "Settings") + " corner passes child-control hits to native resizing");
        }
        typeof(Control).GetMethod("RecreateHandle", instance).Invoke(pages, null);
        Point top = form.PointToScreen(new Point(14, 14));
        Check(NativeRoundedOutline(form) && WindowFromPoint(top) == form.Handle, "Recreated child handles retain the rounded-corner resize target");
        pages.SelectedIndex = 0;
    }
    static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls) { yield return child; foreach (Control nested in Descendants(child)) yield return nested; }
    }
    static void CheckAppIconEditing(LauncherForm form, string root, string preferencesPath, JavaScriptSerializer json)
    {
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
        ComboBox themes = (ComboBox)field("themes"); Catalog catalog = (Catalog)field("catalog");
        Preferences preferences = (Preferences)field("preferences"); PackLibrary library = (PackLibrary)field("library");
        ThemeEntry basis = themes.Items.Cast<ThemeEntry>().First(theme => theme.Id == "Craft-Icons-Zach/HyGel");
        string previousTheme = preferences.Theme; string[] previousDefaults = preferences.DefaultShortcuts;
        string previousApplied = preferences.AppliedTheme; Dictionary<string, string> previousAppliedArtwork = preferences.AppliedArtwork;
        MethodInfo reload = typeof(LauncherForm).GetMethod("ReloadLibrary", instance), change = typeof(LauncherForm).GetMethod("ChangeAppIcon", instance);
        MethodInfo remember = typeof(LauncherForm).GetMethod("RememberAppliedTheme", instance), render = typeof(LauncherForm).GetMethod("RenderSelection", instance);
        string png = Path.Combine(root, "context-choice.png"), other = Path.Combine(root, "context-other.png");
        using (Bitmap bitmap = new Bitmap(128, 128)) {
            using (Graphics canvas = Graphics.FromImage(bitmap)) canvas.Clear(Color.Lime);
            bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            using (Graphics canvas = Graphics.FromImage(bitmap)) canvas.Clear(Color.Magenta);
            bitmap.Save(other, System.Drawing.Imaging.ImageFormat.Png);
        }
        AppEntry photo = catalog.Apps.First(app => app.Application == "PhotoCraft"), film = catalog.Apps.First(app => app.Application == "FilmCraft");
        Dictionary<string, byte[]> bundled = basis.Icons.ToDictionary(icon => icon.Application, icon => File.ReadAllBytes(String.IsNullOrEmpty(icon.PreviewPath) ? icon.Path : icon.PreviewPath));
        // A personal pack keeps WebP artwork as PNG, so the copy of an icon whose published file is a WebP twin is that PNG.
        Dictionary<string, byte[]> kept = basis.Icons.ToDictionary(icon => icon.Application, icon =>
            String.Equals(Path.GetExtension(String.IsNullOrEmpty(icon.PreviewPath) ? icon.Path : icon.PreviewPath), ".webp", StringComparison.OrdinalIgnoreCase) ? WebpArtwork.ToPng(bundled[icon.Application]) : bundled[icon.Application]);
        byte[] shortcut = File.ReadAllBytes(Path.Combine(root, "PhotoCraft.lnk"));
        try {
            Check(!Descendants(form).Any(control => control.Text == "Restore one app" || control.Text == "Restore app default..." || control.AccessibleName == "App to restore"),
                "Settings removes the redundant individual restore section");
            reload.Invoke(form, new object[] { basis.Id });
            preferences.DefaultShortcuts = new[] { photo.Shortcut, film.Shortcut };
            string unchangedPreferences = json.Serialize(new { preferences.Scope, preferences.IconSize, preferences.Hotkey, preferences.ShowAppNames, preferences.AppearanceMode, preferences.AppIconStyle, preferences.AppIconVariant });
            int count = library.VisibleThemes(new ThemeEntry[0]).Length;
            Task saving = (Task)change.Invoke(form, new object[] { photo, png });
            Check((bool)field("busy") && ((Control)field("loadingPanel")).Visible && !((ToolStripMenuItem)field("chooseAppIcon")).Enabled,
                "Choosing artwork shows loading and disables further icon edits while saving");
            LoadingTests.Wait(saving);
            ThemeEntry saved = (ThemeEntry)themes.SelectedItem;
            Check(saved.Managed && saved.Author == basis.Author && saved.IconCount == basis.IconCount && library.VisibleThemes(new ThemeEntry[0]).Length == count + 1,
                "Editing a built-in icon creates one complete personal pack with the existing author credit");
            Check(saved.Icons.All(icon => File.ReadAllBytes(icon.Path).SequenceEqual(icon.Application == photo.Application ? File.ReadAllBytes(png) : kept[icon.Application]))
                && basis.Icons.All(icon => File.ReadAllBytes(String.IsNullOrEmpty(icon.PreviewPath) ? icon.Path : icon.PreviewPath).SequenceEqual(bundled[icon.Application])),
                "A context edit replaces only the chosen assignment and leaves bundled source artwork intact");
            List<Bitmap> appImages = (List<Bitmap>)field("appArtwork"), packImages = (List<Bitmap>)field("packArtwork");
            int appIndex = Array.IndexOf(catalog.Apps, photo), packIndex = saved.Icons.OrderBy(icon => icon.Application).ToList().FindIndex(icon => icon.Application == photo.Application);
            Check(appImages[appIndex].GetPixel(64, 64).ToArgb() != Color.Lime.ToArgb() && packImages[packIndex].GetPixel(64, 64).ToArgb() == Color.Lime.ToArgb(),
                "The selected image immediately appears in the Settings preview while the Launcher waits for Apply");
            remember.Invoke(form, new object[] { saved }); render.Invoke(form, null);
            Check(appImages[appIndex].GetPixel(64, 64).ToArgb() == Color.Lime.ToArgb() && preferences.AppliedTheme == saved.Id && preferences.AppliedArtwork[photo.Application] == saved.Icons.Single(icon => icon.Application == photo.Application).Path,
                "Applying the edited pack brings its image to the Launcher");
            Preferences written = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
            Check(written.Theme == saved.Id && written.DefaultShortcuts.SequenceEqual(new[] { film.Shortcut }) && unchangedPreferences == json.Serialize(new { preferences.Scope, preferences.IconSize, preferences.Hotkey, preferences.ShowAppNames, preferences.AppearanceMode, preferences.AppIconStyle, preferences.AppIconVariant }),
                "The edited pack persists, replaces only the edited app's remembered defaults and retains other settings");
            Check(File.ReadAllBytes(Path.Combine(root, "PhotoCraft.lnk")).SequenceEqual(shortcut) && ((Label)field("status")).Text.Contains("Apply icons"),
                "Choosing artwork leaves Windows shortcuts unchanged and explains the separate Apply action");
            LoadingTests.Wait((Task)change.Invoke(form, new object[] { film, other }));
            ThemeEntry edited = (ThemeEntry)themes.SelectedItem;
            Check(edited.LibraryId == saved.LibraryId && edited.Id != saved.Id && edited.Name == saved.Name && library.VisibleThemes(new ThemeEntry[0]).Length == count + 1
                && File.ReadAllBytes(edited.Icons.Single(icon => icon.Application == photo.Application).Path).SequenceEqual(File.ReadAllBytes(png))
                && File.ReadAllBytes(saved.Icons.Single(icon => icon.Application == film.Application).Path).SequenceEqual(kept[film.Application]),
                "A second edit updates the same personal pack while retaining other choices and immutable earlier revisions");
            int filmIndex = Array.IndexOf(catalog.Apps, film);
            Check(appImages[appIndex].GetPixel(64, 64).ToArgb() == Color.Lime.ToArgb() && appImages[filmIndex].GetPixel(64, 64).ToArgb() != Color.Magenta.ToArgb() && preferences.AppliedTheme == saved.Id,
                "A later edit to an applied pack stays out of the Launcher until it is applied again");
            string manifest = Path.Combine(library.Root, "library.json"), invalid = Path.Combine(root, "bad-context-icon.png");
            byte[] beforeManifest = File.ReadAllBytes(manifest), beforePreferences = File.ReadAllBytes(preferencesPath);
            File.WriteAllText(invalid, "Invalid image"); bool rejected = false;
            try { LoadingTests.Wait((Task)change.Invoke(form, new object[] { photo, invalid })); } catch (IOException) { rejected = true; }
            Check(rejected && File.ReadAllBytes(manifest).SequenceEqual(beforeManifest) && File.ReadAllBytes(preferencesPath).SequenceEqual(beforePreferences)
                && ((ThemeEntry)themes.SelectedItem).Id == edited.Id && !(bool)field("busy") && !((Control)field("loadingPanel")).Visible,
                "Invalid artwork leaves the pack and preferences intact and clears loading");
            ThemeEntry duplicate = library.ReplaceAppIcon(basis, photo.Application, png);
            Check(duplicate.LibraryId != saved.LibraryId && duplicate.Name != saved.Name && library.VisibleThemes(new ThemeEntry[0]).Any(theme => theme.Id == edited.Id),
                "Another edit from the same built-in gets a unique name without overwriting a personal pack");
            ThemeEntry defaults = themes.Items.Cast<ThemeEntry>().First(theme => theme.IsDefault);
            ThemeEntry fromDefault = library.ReplaceAppIcon(defaults, photo.Application, png);
            Check(fromDefault.Managed && fromDefault.Icons.Single().Application == photo.Application && defaults.Icons.Length == 0,
                "Choosing artwork from ArtCraft default creates a personal pack without modifying the virtual default");
        }
        finally {
            preferences.DefaultShortcuts = previousDefaults; preferences.AppliedTheme = previousApplied; preferences.AppliedArtwork = previousAppliedArtwork;
            reload.Invoke(form, new object[] { previousTheme });
        }
    }
    static string SettingsLayoutProblem(Control parent)
    {
        // Native list items/scrollbars are not independent layout controls.
        if (parent is ListView) return null;
        Control[] children = parent.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
        for (int i = 0; i < children.Length; i++) {
            Control child = children[i];
            string name = String.IsNullOrEmpty(child.Name) ? child.GetType().Name + " " + child.Text : child.Name;
            if (child.Width <= 0 || child.Height <= 0) return name + " has no usable area";
            ScrollableControl scroll = parent as ScrollableControl;
            if (scroll == null || !scroll.AutoScroll) {
                Rectangle allowed = parent.ClientRectangle; allowed.Inflate(1, 1);
                if (!allowed.Contains(child.Bounds)) return name + " is clipped by " + parent.GetType().Name + ": " + child.Bounds + " outside " + parent.ClientRectangle;
            }
            for (int j = i + 1; j < children.Length; j++) {
                Rectangle overlap = Rectangle.Intersect(child.Bounds, children[j].Bounds);
                if (overlap.Width > 1 && overlap.Height > 1) return name + " overlaps " + children[j].GetType().Name + " " + children[j].Text;
            }
            Button button = child as Button;
            // One pixel of rounding in a shared row does not reach the text.
            if (button != null && button.Text.Length > 0 && button.Width + 1 < button.GetPreferredSize(Size.Empty).Width)
                return name + " cuts off its label: " + button.Width + " of " + button.GetPreferredSize(Size.Empty).Width + " pixels";
            string nested = SettingsLayoutProblem(child);
            if (nested != null) return nested;
        }
        return null;
    }
    static bool SamePixels(Bitmap first, Bitmap second)
    {
        if (first.Size != second.Size) return false;
        for (int y = 0; y < first.Height; y++)
            for (int x = 0; x < first.Width; x++)
                if (first.GetPixel(x, y) != second.GetPixel(x, y)) return false;
        return true;
    }
    static IntPtr GridImages(ListView grid) { return SendMessage(grid.Handle, 0x1002, IntPtr.Zero, IntPtr.Zero); }
    // The size of a grid's icons as its tab shows them. The tab that isn't seen takes a new size as it opens.
    static Size GridImageSize(ListView grid)
    {
        Control page = grid; while (!(page is TabPage)) page = page.Parent;
        typeof(LauncherForm).GetMethod("ReadyPage", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(grid.FindForm(), new object[] { page });
        int width, height;
        if (!ImageList_GetIconSize(GridImages(grid), out width, out height)) throw new Exception("No native icon list attached.");
        return new Size(width, height);
    }
    // The Launcher's icons at the size it draws them. Windows' own list has none of them.
    static Bitmap[] LauncherIcons(ListView launcher) { return (Bitmap[])launcher.GetType().GetField("scaled", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(launcher); }
    // The tray menu as it opens: it is made then.
    internal static ContextMenuStrip TrayMenu(LauncherForm form)
    {
        typeof(LauncherForm).GetMethod("FillTrayMenu", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
        return (ContextMenuStrip)typeof(LauncherForm).GetField("trayMenu", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
    }
    // The icon size in the settings file. A new one is saved once it has stood for a moment.
    internal static int SavedSize(LauncherForm form, string preferencesPath)
    {
        System.Windows.Forms.Timer kept = (System.Windows.Forms.Timer)typeof(LauncherForm).GetField("iconSizeKept", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
        for (int wait = 0; kept.Enabled && wait < 200; wait++) { Application.DoEvents(); Thread.Sleep(10); }
        return AppUpdateTests.Json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).IconSize;
    }
    // An icon as its grid draws it: the Launcher onto its background, and Windows, from the grid's list, here onto lime.
    static Bitmap GridImage(ListView grid, int index)
    {
        Size size = GridImageSize(grid); int width = size.Width, height = size.Height;
        IntPtr list = GridImages(grid);
        Bitmap output = new Bitmap(width, height);
        if (grid.GetType().Name == "LauncherGridView") {
            // At rest: at the top, and with no app in focus.
            foreach (ListViewItem item in grid.Items) item.Selected = item.Focused = false;
            grid.GetType().GetMethod("ClearHover").Invoke(grid, null); grid.GetType().GetProperty("ScrollTop").SetValue(grid, 0, null);
            Rectangle icon = grid.GetItemRect(index, ItemBoundsPortion.Icon);
            using (Bitmap painted = PaintGrid(grid)) using (Graphics canvas = Graphics.FromImage(output)) canvas.DrawImageUnscaled(painted, -icon.Left - (icon.Width - width) / 2, -icon.Top - (icon.Height - height) / 2);
            return output;
        }
        using (Graphics canvas = Graphics.FromImage(output)) {
            canvas.Clear(Color.Lime); IntPtr dc = canvas.GetHdc();
            try { if (!ImageList_Draw(list, index, dc, 0, 0, 1)) throw new Exception("Native icon drawing failed."); }
            finally { canvas.ReleaseHdc(dc); }
        }
        return output;
    }
    static void CheckLargeArtwork(LauncherForm form, string root, string preferencesPath, JavaScriptSerializer json)
    {
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
        PackLibrary library = (PackLibrary)field("library");
        TrackBar slider = (TrackBar)field("iconSizeSlider");
        ListView launcher = (ListView)field("apps"), preview = (ListView)field("packPreview");
        List<Bitmap> cached = (List<Bitmap>)field("appArtwork");
        ComboBox themes = (ComboBox)field("themes");
        TabControl pages = (TabControl)field("pages");
        string file = Path.Combine(root, "high-detail.png");
        using (Bitmap bitmap = new Bitmap(1024, 1024)) {
            using (Graphics canvas = Graphics.FromImage(bitmap)) {
                canvas.Clear(Color.Transparent);
                for (int x = 32; x < 992; x++) canvas.FillRectangle(x % 2 == 0 ? Brushes.Red : Brushes.Blue, x, 32, 1, 960);
            }
            bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        }
        ThemeEntry high = library.Save("High detail fixture", new Dictionary<string, string> { { "PhotoCraft", file } }, null);
        // The Launcher shows the applied pack, so apply the fixture before measuring both grids.
        MethodInfo rememberApplied = typeof(LauncherForm).GetMethod("RememberAppliedTheme", instance), renderAll = typeof(LauncherForm).GetMethod("RenderSelection", instance);
        rememberApplied.Invoke(form, new object[] { high });
        typeof(LauncherForm).GetMethod("ReloadLibrary", instance).Invoke(form, new object[] { high.Id });
        Check(slider.Maximum == 1024 && cached.All(image => image.Width == 128), "The size limit follows available PNG resolution while compact startup keeps small caches");
        slider.Value = 512;
        using (Bitmap app = GridImage(launcher, 0)) using (Bitmap pack = GridImage(preview, 0))
            Check(app.Size == new Size(512, 512) && pack.Size == app.Size, "Both native icon grids display actual 512-pixel images beyond the WinForms ImageList limit");
        pages.SelectedIndex = 0;
        Check(launcher.GetItemRect(0, ItemBoundsPortion.Icon).Width >= 512 && launcher.GetItemRect(0, ItemBoundsPortion.Label).Top >= launcher.GetItemRect(0, ItemBoundsPortion.Icon).Bottom,
            "Large native icons keep their complete hit area and app names underneath");
        slider.Value = 1024;
        using (Bitmap app = GridImage(launcher, 0)) using (Bitmap pack = GridImage(preview, 0)) {
            Check(app.Size == new Size(1024, 1024) && pack.Size == app.Size && cached[0].Width == 1024,
                "Zooming loads full-resolution artwork into both grids");
            Check(new[] { 258, 259, 610, 611 }.All(x => app.GetPixel(x, 200).ToArgb() == (x % 2 == 0 ? Color.Red : Color.Blue).ToArgb()
                && pack.GetPixel(x, 200).ToArgb() == app.GetPixel(x, 200).ToArgb()) && app.GetPixel(0, 0).ToArgb() == launcher.BackColor.ToArgb() && pack.GetPixel(0, 0).ToArgb() == Color.Lime.ToArgb(),
                "Native 1024-pixel rendering preserves one-pixel source detail and transparency instead of enlarging a small thumbnail");
        }
        IntPtr before = SendMessage(launcher.Handle, 0x1002, IntPtr.Zero, IntPtr.Zero);
        typeof(Control).GetMethod("RecreateHandle", instance).Invoke(launcher, null);
        using (Bitmap app = GridImage(launcher, 0)) Check(SendMessage(launcher.Handle, 0x1002, IntPtr.Zero, IntPtr.Zero) == before && app.Width == 1024,
            "Recreating a native grid handle retains ownership and full-size artwork");
        Check(SavedSize(form, preferencesPath) == 1024, "Larger icon sizes persist without the former 128-pixel clamp");
        Bitmap[] sources = cached.ToArray(); slider.Value = 512; slider.Value = 520;
        Check(cached.SequenceEqual(sources), "Nearby zoom steps reuse the larger artwork cache");
        RequestIconMenu(launcher, launcher.Items[0]);
        ContextMenuStrip menu = (ContextMenuStrip)field("iconMenu");
        Check(menu.Visible && ((AppEntry)field("iconMenuTarget")).Application == "PhotoCraft", "Right-click targeting remains correct above 256 pixels");
        menu.Close();
        pages.SelectedIndex = 1;
        Panel scroll = (Panel)field("settingsScroll");
        TableLayoutPanel content = (TableLayoutPanel)field("settingsContent");
        form.PerformLayout(); content.PerformLayout();
        Check(SettingsLayoutProblem(content) == null && content.Width <= scroll.ClientSize.Width && preview.Height >= 520,
            "Larger previews grow within the scrolling Settings layout without overlapping controls");
        themes.SelectedIndex = 0;
        LoadingTests.Wait(form);
        Check(slider.Maximum == 1024 && slider.Value == 520 && GridImageSize(launcher) == new Size(520, 520),
            "Previewing smaller artwork keeps the range that the applied Launcher artwork needs");
        rememberApplied.Invoke(form, new object[] { themes.Items[0] }); renderAll.Invoke(form, null);
        Check(slider.Maximum == 128 && slider.Value == 128 && SavedSize(form, preferencesPath) == 128 && GridImageSize(launcher) == new Size(128, 128) && GridImageSize(preview) == new Size(128, 128),
            "Switching to smaller artwork adjusts the range and replaces oversized artwork in both native grids");
        rememberApplied.Invoke(form, new object[] { high });
        typeof(LauncherForm).GetMethod("ReloadLibrary", instance).Invoke(form, new object[] { high.Id }); slider.Value = 512;
    }
    // Return held down on a button that opens a dialog: the dialog's first button gets the repeats.
    static void CheckHeldReturn()
    {
        int pressed = 0, held;
        using (Form dialog = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), Size = new Size(220, 130) })
        using (Button apply = new Button { Text = "Apply" }) {
            apply.Click += delegate { pressed++; };
            dialog.Controls.Add(apply); dialog.AcceptButton = apply; dialog.Show(); apply.Focus(); Application.DoEvents();
            for (int again = 0; again < 3; again++) PostMessage(apply.Handle, 0x0100, new IntPtr(0x0D), new IntPtr(0x401C0001));
            Application.DoEvents(); held = pressed;
            PostMessage(apply.Handle, 0x0100, new IntPtr(0x0D), new IntPtr(0x001C0001)); Application.DoEvents();
        }
        Check(held == 0 && pressed == 1, "Return held down answers one question, not the next one as well (" + held + ", " + pressed + ")");
    }
    static void CheckIconSizeEditing(LauncherForm form, string preferencesPath, JavaScriptSerializer json)
    {
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
        TrackBar slider = (TrackBar)field("iconSizeSlider");
        TextBox editor = (TextBox)field("iconSizeValue");
        Button reset = (Button)field("resetIconSize");
        ListView launcher = (ListView)field("apps"), preview = (ListView)field("packPreview");
        ComboBox themes = (ComboBox)field("themes");
        TabControl pages = (TabControl)field("pages");
        Panel scroll = (Panel)field("settingsScroll");
        TableLayoutPanel content = (TableLayoutPanel)field("settingsContent");
        Preferences preferences = (Preferences)field("preferences");
        string previousTheme = ((ThemeEntry)themes.SelectedItem).Id, previousAppearance = preferences.AppearanceMode;
        Size previousWindowSize = form.Size; int previousIconSize = slider.Value, previousPage = pages.SelectedIndex;
        MethodInfo appearance = typeof(LauncherForm).GetMethod("ApplyAppearance", instance);
        Func<Keys, bool> command = key => {
            byte[] previous = new byte[256];
            if (!GetKeyboardState(previous)) throw new Exception("Cannot read the test thread's keyboard state.");
            byte[] plain = (byte[])previous.Clone();
            foreach (int modifier in new[] { 0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5 }) plain[modifier] = 0;
            if (!SetKeyboardState(plain)) throw new Exception("Cannot initialize the test thread's modifiers.");
            try {
                Message message = Message.Create(editor.Handle, 0x0100, new IntPtr((int)key), IntPtr.Zero);
                return editor.PreProcessMessage(ref message);
            }
            finally { if (!SetKeyboardState(previous)) throw new Exception("Cannot restore the test thread's keyboard state."); }
        };
        Func<int, bool> synchronized = size => slider.Value == size && editor.Text == size.ToString()
            && GridImageSize(launcher) == new Size(size, size) && GridImageSize(preview) == new Size(size, size)
            && SavedSize(form, preferencesPath) == size;
        try {
            form.ShowManager(); pages.SelectedIndex = 1;
            IntPtr launcherImages = GridImages(launcher), previewImages = GridImages(preview);
            editor.Text = "83";
            Check(!editor.ReadOnly && editor.TabStop && slider.Value == previousIconSize
                && GridImages(launcher) == launcherImages && GridImages(preview) == previewImages
                && SavedSize(form, preferencesPath) == previousIconSize,
                "The size number is editable without resizing or saving incomplete typing");
            Check(command(Keys.Enter) && synchronized(83) && pages.SelectedIndex == 1 && form.Visible,
                "Enter commits an exact pixel size to the slider, both native grids, and saved preferences");
            editor.Text = "91";
            typeof(Control).GetMethod("OnLeave", instance).Invoke(editor, new object[] { EventArgs.Empty });
            Check(synchronized(91), "Leaving the size editor commits its exact value to both grids and preferences");
            launcherImages = GridImages(launcher); previewImages = GridImages(preview);
            editor.Text = " 91 "; command(Keys.Enter);
            Check(synchronized(91) && GridImages(launcher) == launcherImages && GridImages(preview) == previewImages,
                "Committing the unchanged size normalizes the number without rebuilding artwork");
            editor.Text = "121";
            Check(command(Keys.Escape) && synchronized(91) && form.Visible && pages.SelectedIndex == 1
                && GridImages(launcher) == launcherImages && GridImages(preview) == previewImages,
                "Escape cancels size editing without changing artwork, leaving Manage Icons, or closing the popup");
            editor.Focus(); editor.SelectAll();
            SendMessage(editor.Handle, 0x0102, new IntPtr('1'), new IntPtr(1));
            typeof(LauncherForm).GetMethod("RenderSelection", instance).Invoke(form, null);
            SendMessage(editor.Handle, 0x0102, new IntPtr('0'), new IntPtr(1));
            typeof(LauncherForm).GetMethod("RenderSelection", instance).Invoke(form, null);
            SendMessage(editor.Handle, 0x0102, new IntPtr('7'), new IntPtr(1));
            string typed = editor.Text;
            Check(editor.Focused && typed == "107" && command(Keys.Escape) && editor.Text == "91" && slider.Value == 91,
                "A size that is typed while packs arrive stays as it is typed (" + typed + ")");
            launcherImages = GridImages(launcher); previewImages = GridImages(preview);
            CheckHeldReturn();
            editor.Focus();
            bool invalidUnchanged = true;
            foreach (string invalid in new[] { "", "not a size", "999999999999999999999" }) {
                editor.Text = invalid;
                invalidUnchanged &= command(Keys.Enter) && synchronized(91)
                    && GridImages(launcher) == launcherImages && GridImages(preview) == previewImages;
            }
            Check(invalidUnchanged, "Empty, invalid, and overflowing size input revert safely without changing saved size or artwork");
            editor.Text = "0"; command(Keys.Enter);
            Check(synchronized(slider.Minimum), "Typed sizes below the available range clamp to the minimum");
            editor.Text = (slider.Maximum + 100).ToString(); command(Keys.Enter);
            Check(slider.Maximum == 1024 && synchronized(1024), "Typed sizes use the available artwork limit and remain supported above 128 pixels");
            slider.Value = 83;
            Check(synchronized(83), "Moving the slider synchronizes the editable size number");
            bool offered = reset.Visible; reset.PerformClick();
            Check(offered && synchronized(Preferences.DefaultIconSize) && !reset.Visible, "Reset is there while the size is not the default, synchronizes the editable number and both icon grids, and is gone then");
            pages.SelectedIndex = 0;
            SendMessage(launcher.Handle, 0x020A, new IntPtr((120 << 16) | 8), IntPtr.Zero);
            Check(synchronized(Preferences.DefaultIconSize + slider.SmallChange), "Ctrl+wheel synchronizes the editable size number with both grids");
            pages.SelectedIndex = 1;
            typeof(LauncherForm).GetMethod("SetBusy", instance).Invoke(form, new object[] { true, null });
            bool disabled = !editor.Enabled;
            typeof(LauncherForm).GetMethod("SetBusy", instance).Invoke(form, new object[] { false, null });
            Check(disabled && editor.Enabled, "The numeric editor follows the other size controls while an operation is busy");
            // Both grids must hold smaller artwork for the range to shrink, so apply the default too.
            string appliedTheme = preferences.AppliedTheme; Dictionary<string, string> appliedArtwork = preferences.AppliedArtwork;
            slider.Value = 512; preferences.AppliedTheme = ThemeEntry.DefaultThemeId; preferences.AppliedArtwork = null;
            themes.SelectedIndex = 0; LoadingTests.Wait(form);
            typeof(LauncherForm).GetMethod("RenderSelection", instance).Invoke(form, null);
            Check(slider.Maximum == 128 && synchronized(128), "Changing to smaller artwork updates the numeric editor and clamps the saved size");

            preferences.AppliedTheme = appliedTheme; preferences.AppliedArtwork = appliedArtwork;
            typeof(LauncherForm).GetMethod("ReloadLibrary", instance).Invoke(form, new object[] { previousTheme });
            slider.Value = 83;
            Label label = slider.Parent.Controls.OfType<Label>().Single(control => control.Text == "Launcher icon size");
            Check(slider.AccessibleName == "Launcher icon size", "The size slider is named for the Launcher icons it changes");
            Label unit = Descendants(slider.Parent).OfType<Label>().Single(control => control.Text == "px");
            Func<Control, double> center = control => control.PointToScreen(Point.Empty).Y + control.Height / 2.0;
            foreach (string mode in new[] { "Dark", "Light", "System" }) foreach (Size window in new[] { new Size(790, 570), new Size(900, 818), new Size(1100, 900) }) {
                preferences.AppearanceMode = mode; appearance.Invoke(form, null); form.Size = window;
                typeof(Form).GetMethod("OnResizeEnd", instance).Invoke(form, new object[] { EventArgs.Empty });
                scroll.AutoScrollPosition = Point.Empty; form.PerformLayout(); content.PerformLayout(); Application.DoEvents();
                // The channel is drawn around the thumb's middle (AppearanceTests.ChannelProblems).
                NativeRect thumb;
                SendMessageRect(slider.Handle, 0x0419, IntPtr.Zero, out thumb);
                double origin = slider.PointToScreen(Point.Empty).Y;
                double thumbCenter = origin + (thumb.Top + thumb.Bottom) / 2.0;
                Control[] peers = { label, editor, unit, reset };
                double thumbOffset = peers.Max(control => Math.Abs(center(control) - thumbCenter));
                string layoutProblem = SettingsLayoutProblem(content);
                Check(thumb.Bottom > thumb.Top && thumbOffset <= 1.5 && layoutProblem == null,
                    "The slider aligns with the label, editable number, px unit, and Reset in " + mode + " at " + window.Width + "x" + window.Height
                    + " (" + thumbOffset + " px)" + (layoutProblem == null ? "" : ": " + layoutProblem));
            }
            // At the usual size there is no Reset: the unit's last letter ends the row, in line with the lists and buttons above and below it.
            int here0 = slider.Value; slider.Value = Preferences.DefaultIconSize; form.PerformLayout(); content.PerformLayout(); Application.DoEvents(); Control edge = (Control)typeof(LauncherForm).GetField("fileMore", instance).GetValue(form); int wide, words;
            using (Graphics canvas = unit.CreateGraphics()) words = TextRenderer.MeasureText(canvas, unit.Text, unit.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            wide = unit.Width; int off = edge.PointToScreen(new Point(edge.Width, 0)).X - unit.PointToScreen(new Point(unit.Width, 0)).X; bool without = !reset.Visible; slider.Value = here0;
            Check(without && Math.Abs(off) <= 1 && Math.Abs(wide - words) <= 1, "The unit after the number ends at the right edge that the lists and buttons share (" + without + ", " + off + " px from it, " + wide + " px wide for " + words + " px of text)");
            // The slider is placed from its own native thumb, whatever this PC's DPI. Larger text in the row
            // stands in for a larger scale: the slider follows it too.
            float dpi;
            using (Graphics g = form.CreateGraphics()) dpi = g.DpiY;
            Control[] rowPeers = { label, editor, unit, reset };
            Func<double[]> placement = () => {
                scroll.AutoScrollPosition = Point.Empty; form.PerformLayout(); content.PerformLayout(); Application.DoEvents();
                NativeRect thumbNow;
                SendMessageRect(slider.Handle, 0x0419, IntPtr.Zero, out thumbNow);
                double middle = slider.PointToScreen(Point.Empty).Y + (thumbNow.Top + thumbNow.Bottom) / 2.0;
                return new[] { Math.Abs(middle - rowPeers.Average(center)), rowPeers.Max(control => Math.Abs(center(control) - middle)) };
            };
            double[] here = placement(), larger;
            Control sliderRow = slider.Parent;
            sliderRow.Font = new Font(sliderRow.Font.FontFamily, sliderRow.Font.Size * 1.2f);
            try { larger = placement(); }
            finally { sliderRow.ResetFont(); placement(); }
            Check(here[0] <= 1.0 && here[1] <= 1.5 && larger[0] <= 1.0 && larger[1] <= 1.5,
                "The size slider stays on the middle of its row's text at this PC's DPI and when that text grows by a fifth (" + dpi + " DPI: " + here[0] + " px from the middle, " + here[1]
                + " px at most; larger text: " + larger[0] + " and " + larger[1] + " px)");
        }
        finally {
            preferences.AppearanceMode = previousAppearance; appearance.Invoke(form, null);
            typeof(LauncherForm).GetMethod("ReloadLibrary", instance).Invoke(form, new object[] { previousTheme });
            slider.Value = previousIconSize; form.Size = previousWindowSize; pages.SelectedIndex = previousPage;
            scroll.AutoScrollPosition = Point.Empty; form.PerformLayout();
        }
    }
    // Escape while a size is being chosen goes back to the size from before and stays on the page. With nothing to take
    // back it leaves the page, as it did.
    static void CheckIconSizeEscape(LauncherForm form, string preferencesPath, JavaScriptSerializer json)
    {
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
        TrackBar slider = (TrackBar)field("iconSizeSlider"); TextBox editor = (TextBox)field("iconSizeValue");
        Button reset = (Button)field("resetIconSize"); CheckBox names = (CheckBox)field("showAppNames"); TabControl pages = (TabControl)field("pages");
        ListView launcher = (ListView)field("apps");
        MethodInfo popupKey = typeof(LauncherForm).GetMethod("HandlePopupKey", instance);
        Func<Control, Keys, bool> press = (control, key) => {
            byte[] previous = new byte[256], plain; GetKeyboardState(previous); plain = (byte[])previous.Clone();
            foreach (int modifier in new[] { 0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5 }) plain[modifier] = 0;
            SetKeyboardState(plain);
            try { Message message = Message.Create(control.Handle, 0x0100, new IntPtr((int)key), IntPtr.Zero); return control.PreProcessMessage(ref message); }
            finally { SetKeyboardState(previous); }
        };
        Func<int> saved = () => { Application.DoEvents(); return SavedSize(form, preferencesPath); };
        Func<int, bool> at = size => slider.Value == size && editor.Text == size.ToString() && GridImageSize(launcher) == new Size(size, size) && saved() == size;
        Func<string> now = () => " (" + slider.Value + " px, " + saved() + " saved, page " + pages.SelectedIndex + ")";
        // On Manage Icons, with this size, and the keyboard somewhere else than the size row.
        Action<int> begin = size => { form.ShowManager(); pages.SelectedIndex = 1; names.Focus(); slider.Value = size; saved(); };
        Action<int> arrows = times => { slider.Focus(); for (int i = 0; i < times; i++) { SendMessage(slider.Handle, 0x0100, new IntPtr((int)Keys.Right), new IntPtr(1)); SendMessage(slider.Handle, 0x0101, new IntPtr((int)Keys.Right), new IntPtr(1)); } };
        int sizeBefore = slider.Value, pageBefore = pages.SelectedIndex;
        try {
            begin(88); arrows(3);
            Check(slider.Focused && at(112), "The arrow keys change the icon size, a step at a time" + now());
            Check(press(slider, Keys.Escape) && at(88) && pages.SelectedIndex == 1 && form.Visible, "Escape goes back to the icon size from before the first key, and stays on Manage Icons" + now());
            Check(press(slider, Keys.Escape) && at(88) && pages.SelectedIndex == 0 && form.Visible, "With no size to take back, Escape leaves Manage Icons" + now());

            begin(88); arrows(2); names.Focus();
            Check(press(names, Keys.Escape) && at(104) && pages.SelectedIndex == 0, "Once something else was used, the chosen size stays and Escape leaves the page" + now());

            begin(88); reset.Focus(); reset.PerformClick(); bool atDefault = at(Preferences.DefaultIconSize) && !reset.Visible && slider.Focused;
            Check(atDefault && press(slider, Keys.Escape) && at(88) && reset.Visible && pages.SelectedIndex == 1, "Reset goes once it is used and leaves the keyboard on the slider, where Escape takes it back" + now());

            begin(88); editor.Focus(); editor.Text = "120";
            Check(press(editor, Keys.Escape) && editor.Focused && at(88) && pages.SelectedIndex == 1, "Escape in the size box puts what was typed back first, and the box keeps the keyboard" + now());
            Check(press(editor, Keys.Escape) && at(88) && pages.SelectedIndex == 0, "With nothing typed in the size box, Escape leaves the page" + now());
            begin(88); editor.Focus(); editor.Text = "120"; press(editor, Keys.Enter); bool entered = at(120);
            Check(entered && press(editor, Keys.Escape) && at(120) && pages.SelectedIndex == 0, "Enter in the size box settles the size, and Escape then leaves the page" + now());

            // A drag, made of the messages Windows sends. The thread's own key state says that the button is down.
            begin(88);
            byte[] keys = new byte[256], down; GetKeyboardState(keys); down = (byte[])keys.Clone(); down[1] = 0x80;
            NativeRect thumb; SendMessageRect(slider.Handle, 0x0419, IntPtr.Zero, out thumb);
            int x = (thumb.Left + thumb.Right) / 2, y = (thumb.Top + thumb.Bottom) / 2;
            Action<int, int> mouse = (message, left) => SendMessage(slider.Handle, message, message == 0x0202 ? IntPtr.Zero : new IntPtr(1), new IntPtr((y << 16) | (left & 0xFFFF)));
            SetKeyboardState(down);
            try {
                mouse(0x0201, x); mouse(0x0200, x + 20); mouse(0x0200, x + 40);
                int dragged = slider.Value;
                Check(dragged > 88 && slider.Capture && saved() == 88, "Dragging the slider shows the size, and saves it only when it is let go" + now());
                bool back = (bool)popupKey.Invoke(form, new object[] { Keys.Escape });
                Check(back && at(88) && pages.SelectedIndex == 1 && form.Visible, "Escape during a drag goes back to the size from before it, and stays on the page (from " + dragged + now() + ")");
                mouse(0x0200, x + 60); mouse(0x0200, x + 80); mouse(0x0202, x + 80);
                Check(at(88), "What the held button does after that counts for nothing" + now());
                // The same drag, let go: Escape still goes back.
                mouse(0x0201, x); mouse(0x0200, x + 40); mouse(0x0202, x + 40);
                // A second one, given up while the button is held.
                int first = slider.Value; SendMessageRect(slider.Handle, 0x0419, IntPtr.Zero, out thumb); int from = (thumb.Left + thumb.Right) / 2;
                mouse(0x0201, from); mouse(0x0200, from + 20); mouse(0x0200, from + 40); int second = slider.Value;
                bool undone = (bool)popupKey.Invoke(form, new object[] { Keys.Escape }), there = at(first); mouse(0x0202, from + 40);
                Check(first > 88 && second > first && undone && there && at(first) && pages.SelectedIndex == 1, "Escape in a second drag goes back to where that one began, the size the first drag saved (from " + second + " to " + first + now() + ")");
            }
            finally { SetKeyboardState(keys); }
            int kept = slider.Value;
            Check(kept > 88 && at(kept) && press(slider, Keys.Escape) && at(88) && pages.SelectedIndex == 1, "Escape goes back to the size from before a drag also after it was let go (from " + kept + now() + ")");
            Check(press(slider, Keys.Escape) && pages.SelectedIndex == 0 && at(88), "The next Escape leaves the page" + now());

            // Reset comes and goes once the slider is let go: until then the slider keeps its length under the pointer.
            Func<int, int, string> drag = (from, by) => {
                begin(from); string before = reset.Visible + " " + slider.Width, during = null;
                SendMessageRect(slider.Handle, 0x0419, IntPtr.Zero, out thumb); x = (thumb.Left + thumb.Right) / 2;
                SetKeyboardState(down);
                try { mouse(0x0201, x); mouse(0x0200, x + by); if (by < 0) slider.Value = Preferences.DefaultIconSize; during = (slider.Value != from) + " " + reset.Visible + " " + slider.Width; mouse(0x0202, x + by); }
                finally { SetKeyboardState(keys); }
                return before.Split(' ')[0] + ", " + during.Split(' ')[0] + " " + during.Split(' ')[1] + ", " + reset.Visible + ", " + (before.Split(' ')[1] == during.Split(' ')[2] ? "same length" : "other length");
            };
            string away = drag(Preferences.DefaultIconSize, 40), home = drag(88, -8);
            Check(away == "False, True False, True, same length" && home == "True, True True, False, same length", "Reset comes, and goes, only after the slider is let go (" + away + "; " + home + ")");
        }
        finally { slider.Value = sizeBefore; pages.SelectedIndex = pageBefore; }
        // A message with nothing to choose closes with Escape.
        int waited = 0; bool pressed = false, seen = false;
        using (System.Windows.Forms.Timer closing = new System.Windows.Forms.Timer { Interval = 25 }) {
            closing.Tick += delegate {
                Form dialog = form.OwnedForms.FirstOrDefault(other => other.Visible && other.Text == "Nothing to choose");
                if (dialog == null) return;
                if (!seen) { seen = true; pressed = press(dialog.ActiveControl ?? dialog, Keys.Escape); }
                else if (++waited == 20) dialog.Close();
            };
            closing.Start();
            AppAppearance.Message(form, "Nothing to choose", "The shortcut is gone.", (AppearancePalette)field("appearancePalette"));
        }
        Check(seen && pressed && waited < 20, "Escape closes a message that has only OK");
    }
    static void CheckLargeStartup(string root, string source, HotkeySettings unavailable)
    {
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, new FixtureConfig { ShortcutDirectory = new[] { root }, StateDirectory = Path.Combine(root, "state"), KeepOpenForAutomation = true }, true, show, stop))
        using (LauncherContext context = new LauncherContext(form))
        using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 }) {
            Exception failure = null; int ticks = 0;
            timer.Tick += delegate {
                try {
                    BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                    if (++ticks > 600) throw new Exception("Large-icon startup did not finish.");
                    if ((bool)typeof(LauncherForm).GetField("busy", instance).GetValue(form) || typeof(LauncherForm).GetField("catalog", instance).GetValue(form) == null) return;
                    timer.Stop();
                    TrackBar slider = (TrackBar)typeof(LauncherForm).GetField("iconSizeSlider", instance).GetValue(form);
                    ListView launcher = (ListView)typeof(LauncherForm).GetField("apps", instance).GetValue(form), preview = (ListView)typeof(LauncherForm).GetField("packPreview", instance).GetValue(form);
                    List<Bitmap> artwork = (List<Bitmap>)typeof(LauncherForm).GetField("appArtwork", instance).GetValue(form); int large = (LauncherIcons(launcher)[0] ?? artwork[0]).Width;
                    using (Bitmap pack = GridImage(preview, 0))
                        Check(!form.Visible && slider.Value == 512 && slider.Maximum == 1024 && GridImageSize(launcher).Width == 512 && large == 512 && pack.Width == 512, "Hidden startup restores large saved icons in both native grids without a 256-pixel initialization error");
                    Check(!((IconGridView)launcher).ShowAppNames && !((IconGridView)preview).ShowAppNames && !((CheckBox)typeof(LauncherForm).GetField("showAppNames", instance).GetValue(form)).Checked && HiddenLabels(launcher) && HiddenLabels(preview), "A fresh message-loop startup restores icon-only mode in both large-image grids and Settings");
                    LinkLabel shortcutLink = (LinkLabel)typeof(LauncherForm).GetField("launcherShortcut", instance).GetValue(form);
                    // In a window that has not been shown yet the text itself may be one of its short forms.
                    Check(shortcutLink.Enabled && shortcutLink.AccessibleName.EndsWith(unavailable + " (unavailable)") && shortcutLink.Text.Contains("unavailable"),
                        "Startup identifies a saved shortcut held by another window and keeps the editor accessible");
                    // This is the thread's second message loop: scroll bar skins must still follow their bars in it.
                    AppearanceTests.CheckSkinsInLaterLoop(Check);
                    stop.Set();
                }
                catch (Exception error) { failure = error; timer.Stop(); context.ExitThread(); }
            };
            timer.Start(); Application.Run(context); if (failure != null) throw failure;
        }
    }
    static bool HiddenLabels(ListView list) { return (SendMessage(list.Handle, 0x1037, IntPtr.Zero, IntPtr.Zero).ToInt64() & 0x00020000) != 0; }
    static void CheckAppNames(LauncherForm form, string preferencesPath, JavaScriptSerializer json)
    {
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
        CheckBox names = (CheckBox)field("showAppNames");
        IconGridView launcher = (IconGridView)field("apps"), preview = (IconGridView)field("packPreview");
        TrackBar slider = (TrackBar)field("iconSizeSlider"); int previousSize = slider.Value;
        // Start with a fresh, unfiltered popup before choosing a name to type.
        form.Hide(); form.ShowManager();
        ThemeEntry previousTheme = (ThemeEntry)((ComboBox)field("themes")).SelectedItem;
        Check(json.Deserialize<Preferences>("{\"Theme\":\"Satin\"}").ShowAppNames && names.Checked && launcher.ShowAppNames && preview.ShowAppNames, "Existing preferences retain visible app names by default");
        slider.Value = 48; GridImageSize(launcher); GridImageSize(preview);
        Size namedCell = launcher.GridCellSize;
        string[] titles = launcher.Items.Cast<ListViewItem>().Select(item => item.Text).ToArray();
        Check(titles.Length > 0, "The icon-only keyboard test starts with installed fixture apps");
        Bitmap[] artwork = ((List<Bitmap>)field("appArtwork")).ToArray();
        names.Checked = false;
        Check(names.Text == "Show names" && !launcher.ShowAppNames && !preview.ShowAppNames && HiddenLabels(launcher) && HiddenLabels(preview), "Show names switches native visual labels off in both grids");
        Check(launcher.GridCellSize.Width < namedCell.Width && launcher.GridCellSize.Height < namedCell.Height && launcher.GridCellSize == preview.GridCellSize, "Icon-only mode removes unused name space and packs both grids more tightly");
        Check(launcher.Items.Cast<ListViewItem>().Select(item => item.Text).SequenceEqual(titles) && launcher.Items.Cast<ListViewItem>().All(item => !String.IsNullOrWhiteSpace(item.ToolTipText)) && ((List<Bitmap>)field("appArtwork")).SequenceEqual(artwork), "Hiding labels retains accessible item names, hover tooltips and the existing artwork cache");
        Check(!json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).ShowAppNames, "The icon-only choice is saved for subsequent launches");
        string query = titles[0].Substring(0, Math.Min(2, titles[0].Length));
        PlainText(form, query);
        Check(launcher.Items.Count > 0 && launcher.Items.Count == titles.Count(title => title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) && launcher.Items[0].Text.StartsWith(query, StringComparison.OrdinalIgnoreCase) &&
            launcher.Items.Cast<ListViewItem>().All(item => item.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0), "Typing still filters real app names when their visual labels are hidden");
        typeof(LauncherForm).GetMethod("OnKeyDown", instance).Invoke(form, new object[] { new KeyEventArgs(Keys.Escape) });
        ListViewItem first = launcher.Items[0];
        RequestIconMenu(launcher, first);
        Check(((ContextMenuStrip)field("iconMenu")).Visible && ((AppEntry)field("iconMenuTarget")).Shortcut == ((AppEntry)first.Tag).Shortcut, "An icon-only tile retains the correct per-app context-menu target");
        ((ContextMenuStrip)field("iconMenu")).Close();
        foreach (IconGridView grid in new[] { launcher, preview }) typeof(Control).GetMethod("RecreateHandle", instance).Invoke(grid, null);
        Check(HiddenLabels(launcher) && HiddenLabels(preview), "Native handle recreation preserves hidden labels and native image-list ownership");
        names.Checked = true;
        Check(!HiddenLabels(launcher) && !HiddenLabels(preview) && launcher.GridCellSize == namedCell && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).ShowAppNames, "Re-enabling names restores native labels, spacing and the saved preference");
        names.Checked = false;
        ComboBox themes = (ComboBox)field("themes");
        themes.SelectedItem = themes.Items.Cast<ThemeEntry>().First(theme => theme.Id != previousTheme.Id && !theme.IsDefault);
        LoadingTests.Wait(form);
        Check(HiddenLabels(launcher) && HiddenLabels(preview) && !json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).ShowAppNames, "Background pack switching preserves icon-only mode");
        typeof(LauncherForm).GetMethod("ReloadLibrary", instance).Invoke(form, new object[] { previousTheme.Id });
        slider.Value = previousSize;
        // Leave the fixture saved without names so CheckLargeStartup verifies a real restart.
    }
    static void CheckExistingLauncherDefault(LauncherForm form, string root, JavaScriptSerializer json)
    {
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
        Action<string, object[]> call = (name, arguments) => typeof(LauncherForm).GetMethod(name, instance).Invoke(form, arguments);
        Catalog catalog = (Catalog)field("catalog"); AppEntry[] previousApps = catalog.Apps;
        Preferences preferences = (Preferences)field("preferences"); string[] defaults = preferences.DefaultShortcuts;
        string applied = preferences.AppliedTheme; Dictionary<string, string> appliedArtwork = preferences.AppliedArtwork;
        string theme = ((ThemeEntry)((ComboBox)field("themes")).SelectedItem).Id;
        TrackBar slider = (TrackBar)field("iconSizeSlider"); int previousSize = slider.Value;
        string shortcut = Path.Combine(root, "PhotoCraft.lnk"); byte[] bytes = File.ReadAllBytes(shortcut);
        List<Bitmap> artwork = (List<Bitmap>)field("appArtwork"), previewArtwork = (List<Bitmap>)field("packArtwork");
        TabControl pages = (TabControl)field("pages");
        try {
            catalog.Apps = new[] { new AppEntry { Application = "ArtCraftLauncher", Name = "ArtCraft Launcher", Shortcut = shortcut, Scope = "CurrentUser", IconPath = "", OriginalIconPath = Path.Combine(root, "original-red.png"), UsingDefaultIcon = true } };
            preferences.DefaultShortcuts = new string[0]; preferences.AppliedTheme = null; preferences.AppliedArtwork = null; call("RenderSelection", null);
            Check(artwork[0].GetPixel(64, 64).ToArgb() == Color.Red.ToArgb(), "A launcher without an explicit icon path displays its own original instead of BetterIcon's fallback");
            PackLibrary library = (PackLibrary)field("library");
            ThemeEntry custom = library.Save("Launcher preview fixture", new Dictionary<string, string> { { "ArtCraftLauncher", Path.Combine(root, "current-blue.png") } }, null);
            call("ReloadLibrary", new object[] { custom.Id });
            Check(artwork[0].GetPixel(64, 64).ToArgb() == Color.Red.ToArgb() && previewArtwork[0].GetPixel(64, 64).ToArgb() == Color.Blue.ToArgb(),
                "A custom launcher pack previews its artwork in Manage Icons and leaves the Launcher alone");
            call("RememberAppliedTheme", new object[] { custom }); call("RenderSelection", null);
            Check(artwork[0].GetPixel(64, 64).ToArgb() == Color.Blue.ToArgb(), "An applied launcher pack shows its artwork in the Launcher");
            pages.SelectedIndex = 0;
            ListView grid = (ListView)field("apps"); RequestIconMenu(grid, grid.Items[0]);
            ToolStripMenuItem restore = (ToolStripMenuItem)field("restoreIconDefault");
            Check(restore.Enabled && ((AppEntry)field("iconMenuTarget")).Scope == "CurrentUser", "The launcher default action is available without a backup and targets its own locations");
            // There is nothing to change on the disk, so no window asks.
            int windows = ShortcutScopeTests.Answer(form, () => {
                restore.PerformClick(); ((ContextMenuStrip)field("iconMenu")).Close();
                DateTime restoreDeadline = DateTime.UtcNow.AddSeconds(30);
                while (((bool)field("busy") || QueueTests.Waits(form)) && DateTime.UtcNow < restoreDeadline) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                return null;
            }, dialog => dialog.DialogResult = DialogResult.Cancel);
            Check(windows == 0 && artwork[0].GetPixel(64, 64).ToArgb() == Color.Red.ToArgb() && preferences.DefaultShortcuts.Contains(shortcut) && File.ReadAllBytes(shortcut).SequenceEqual(bytes) && ((Label)field("status")).Text == "ArtCraft Launcher has its own icon already.", "Restoring an already-default launcher resets its preview and says that it has its own icon already, without rewriting the shortcut (" + ((Label)field("status")).Text + ")");
            pages.SelectedIndex = 1;
            ListView preview = (ListView)field("packPreview"); RequestIconMenu(preview, preview.Items[0]);
            Check(restore.Enabled, "The Settings context menu also allows selecting a launcher's existing default without a backup");
        }
        finally {
            ((ContextMenuStrip)field("iconMenu")).Close(); catalog.Apps = previousApps; preferences.DefaultShortcuts = defaults;
            preferences.AppliedTheme = applied; preferences.AppliedArtwork = appliedArtwork;
            call("ReloadLibrary", new object[] { theme }); slider.Value = Math.Min(previousSize, slider.Maximum);
        }
    }
    static void RequestIconMenu(ListView grid, ListViewItem item)
    {
        item.EnsureVisible();
        Rectangle icon = item.GetBounds(ItemBoundsPortion.Icon);
        Point screen = grid.PointToScreen(new Point(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2));
        SendMessage(grid.Handle, 0x007B, grid.Handle, new IntPtr(unchecked((screen.Y << 16) | (screen.X & 0xffff))));
    }
    static void CheckIconContextMenus(LauncherForm form)
    {
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
        ListView launcher = (ListView)field("apps"), preview = (ListView)field("packPreview");
        ComboBox themes = (ComboBox)field("themes");
        ContextMenuStrip menu = (ContextMenuStrip)field("iconMenu");
        ToolStripMenuItem restore = (ToolStripMenuItem)field("restoreIconDefault");
        ToolStripMenuItem choose = (ToolStripMenuItem)field("chooseAppIcon");
        TabControl pages = (TabControl)field("pages");
        pages.SelectedIndex = 0;
        launcher.Items[0].Selected = true;
        RequestIconMenu(launcher, launcher.Items[3]);
        AppEntry target = (AppEntry)field("iconMenuTarget");
        Check(menu.Visible && restore.Enabled && target.Application == "FigCraft" && target.Scope == "AllUsers" && launcher.Items[3].Selected,
            "Right-click selects the clicked launcher app before asking where to restore it");
        string filter = (string)field("filterText");
        typeof(LauncherForm).GetMethod("OnKeyPress", instance).Invoke(form, new object[] { new KeyPressEventArgs('p') });
        KeyEventArgs escape = new KeyEventArgs(Keys.Escape);
        typeof(LauncherForm).GetMethod("OnKeyDown", instance).Invoke(form, new object[] { escape });
        Check((string)field("filterText") == filter && !escape.Handled && pages.SelectedIndex == 0 && form.Visible,
            "An open icon menu owns keyboard input without filtering or closing the launcher");
        menu.Close();
        Point blank = launcher.PointToScreen(new Point(launcher.ClientSize.Width - 5, launcher.ClientSize.Height - 5));
        SendMessage(launcher.Handle, 0x007B, launcher.Handle, new IntPtr(unchecked((blank.Y << 16) | (blank.X & 0xffff))));
        Check(!menu.Visible && !choose.Enabled && field("iconMenuTarget") == null, "Right-clicking empty launcher space cannot edit or restore a stale selected app");
        RequestIconMenu(launcher, launcher.Items[2]);
        Check(menu.Visible && choose.Enabled && !restore.Enabled && restore.ToolTipText == "There is nothing to restore for this app." && ((AppEntry)field("iconMenuTarget")).Application == "FilmCraft",
            "An app without a restore backup still offers an icon of its own in its context menu, and says that there is nothing to restore (" + restore.ToolTipText + ")");
        string now = choose.Text + " / " + choose.ToolTipText;
        menu.Close();
        RequestIconMenu(launcher, launcher.Items[0]);
        menu.Close();
        SendMessage(launcher.Handle, 0x007B, launcher.Handle, new IntPtr(-1));
        Check(menu.Visible && restore.Enabled && ((AppEntry)field("iconMenuTarget")).Application == "PhotoCraft",
            "The keyboard context-menu request targets the selected app");
        typeof(LauncherForm).GetMethod("SetBusy", instance).Invoke(form, new object[] { true, null });
        Check(!menu.Visible && !choose.Enabled && !restore.Enabled && field("iconMenuTarget") == null, "Starting an operation closes the icon menu and clears both icon actions");
        RequestIconMenu(launcher, launcher.Items[0]);
        Check(!menu.Visible && field("iconMenuTarget") == null, "Busy operations cannot open a new icon restoration menu");
        typeof(LauncherForm).GetMethod("SetBusy", instance).Invoke(form, new object[] { false, null });
        pages.SelectedIndex = 1;
        RequestIconMenu(preview, preview.Items.Cast<ListViewItem>().First(item => item.Text == "FigCraft"));
        Check(menu.Visible && restore.Enabled && ((AppEntry)field("iconMenuTarget")).Application == "FigCraft",
            "Settings previews find shared restore backups before the operation's location choice");
        string inPack = choose.Text + " / " + choose.ToolTipText;
        Check(now == "Change icon now... / Pick an image of your own for this app. Its icon changes at once." &&
            inPack == "Edit icon in pack... / Change this app's icon in the pack you are looking at. Your app keeps its icon until you apply the pack.",
            "The menu says whether the icon goes onto the app at once or into the pack (" + now + " | " + inPack + ")");
        escape = new KeyEventArgs(Keys.Escape);
        typeof(LauncherForm).GetMethod("OnKeyDown", instance).Invoke(form, new object[] { escape });
        Check(!escape.Handled && pages.SelectedIndex == 1, "Escape in the icon menu stays in Settings");
        menu.Close();
        RequestIconMenu(preview, preview.Items.Cast<ListViewItem>().First(item => item.Text == "PhotoCraft"));
        Check(menu.Visible && restore.Enabled && ((AppEntry)field("iconMenuTarget")).Application == "PhotoCraft",
            "Settings previews find current-user restore backups without a persistent location selector");
        menu.Close(); themes.SelectedIndex = 0; LoadingTests.Wait(form);
        RequestIconMenu(preview, preview.Items.Cast<ListViewItem>().First(item => item.Text == "PhotoCraft"));
        Check(menu.Visible && restore.Enabled && ((AppEntry)field("iconMenuTarget")).Application == "PhotoCraft",
            "ArtCraft default previews retain the same per-app context action");
        menu.Close();
    }
    static void CheckDefaultAndIndividualRestore(LauncherForm form, string root, string preferencesPath, JavaScriptSerializer json)
    {
        // This runs after the existing launcher checks. Only the isolated catalog,
        // library and preferences change; no restore/apply dialog is accepted.
        BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
        Action<string, object[]> call = (name, arguments) => typeof(LauncherForm).GetMethod(name, instance).Invoke(form, arguments);
        ComboBox themes = (ComboBox)field("themes");
        Button apply = (Button)field("apply");
        TabControl pages = (TabControl)field("pages");
        Catalog catalog = (Catalog)field("catalog");
        Preferences preferences = (Preferences)field("preferences");
        List<Bitmap> appArtwork = (List<Bitmap>)field("appArtwork"), packArtwork = (List<Bitmap>)field("packArtwork");
        ListView packPreview = (ListView)field("packPreview");
        ContextMenuStrip menu = (ContextMenuStrip)field("packMenu");
        PackLibrary library = (PackLibrary)field("library");
        ThemeEntry[] bundled = (ThemeEntry[])field("bundledThemes");
        ThemeEntry themed = themes.Items.Cast<ThemeEntry>().First(t => t.Id == "Craft-Icons-Zach/HyGel");
        string original = Path.Combine(root, "original-red.png"), current = Path.Combine(root, "current-blue.png");
        using (Bitmap image = new Bitmap(32, 32)) {
            using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Color.Red);
            image.Save(original, System.Drawing.Imaging.ImageFormat.Png);
            using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Color.Blue);
            image.Save(current, System.Drawing.Imaging.ImageFormat.Png);
        }
        string photo = Path.Combine(root, "Photo primary.lnk"), variant = Path.Combine(root, "Photo alternate.lnk");
        string film = Path.Combine(root, "Film user.lnk"), fig = Path.Combine(root, "Fig shared.lnk");
        catalog.Apps = new[] {
            new AppEntry { Application = "PhotoCraft", Name = "My photo workspace", Shortcut = photo, Scope = "CurrentUser", IconPath = current, OriginalIconPath = original, RestoreAvailable = true },
            new AppEntry { Application = "PhotoCraft", Name = "Photo alternate workspace", Shortcut = variant, Scope = "CurrentUser", IconPath = current, OriginalIconPath = original, RestoreAvailable = true },
            new AppEntry { Application = "FilmCraft", Name = "Custom film workspace", Shortcut = film, Scope = "CurrentUser", IconPath = current, OriginalIconPath = original, RestoreAvailable = false },
            new AppEntry { Application = "FigCraft", Name = "Shared drawing workspace", Shortcut = fig, Scope = "AllUsers", IconPath = current, OriginalIconPath = original, RestoreAvailable = true }
        };
        pages.SelectedIndex = 1;
        // The Launcher follows the pack that was applied, here HyGel, not the one being browsed.
        Action<string> markApplied = id => { preferences.AppliedTheme = id; preferences.AppliedArtwork = null; };
        markApplied(themed.Id);
        call("ReloadLibrary", new object[] { ThemeEntry.DefaultThemeId });
        Check(((ThemeEntry)themes.Items[0]).IsDefault && ((ThemeEntry)themes.Items[0]).Id == ThemeEntry.DefaultThemeId && themes.SelectedIndex == 0,
            "ArtCraft default is the first selectable pack and uses a stable identity");
        Check(json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme == ThemeEntry.DefaultThemeId,
            "The ArtCraft default choice persists in preferences");
        call("ReloadLibrary", new object[] { null });
        Check(themes.SelectedIndex == 0 && ((ThemeEntry)themes.SelectedItem).IsDefault,
            "Refreshing the pack library preserves the default selection");
        call("BuildPackMenu", new object[] { false });
        Check(menu.Items.Cast<ToolStripItem>().Select(item => item.Text).SequenceEqual(new[] { "New pack...", "Import..." }) && menu.Items.Cast<ToolStripItem>().All(item => item.Enabled),
            "The virtual default cannot be customized, edited, exported or removed: its menu has a new pack and importing");
        ToolTip tipTool = (ToolTip)field("appearanceTips");
        string[] untipped = new[] { "themes", "fileThemes", "appMore", "fileMore", "showAppNames",
            "iconSizeSlider", "iconSizeValue", "resetIconSize", "apply", "applyFiles", "appIconButton", "appearanceModeButton", "launcherShortcut", "appVersion", "updateNote", "settingsUpdateNote" }
            .Where(name => String.IsNullOrEmpty(tipTool.GetToolTip((Control)field(name)))).ToArray();
        TabPage[] tabs = { (TabPage)field("launcherPage"), (TabPage)field("settingsPage") };
        Check(untipped.Length == 0 && tabs.All(tab => !String.IsNullOrEmpty(tab.ToolTipText)) && ((TabControl)field("pages")).ShowToolTips,
            "Every control in the window has a tooltip that says what it does" + (untipped.Length == 0 ? "" : ": none on " + String.Join(", ", untipped)));
        call("BuildTrayMenu", null);
        string[] bare = TrayMenu(form).Items.OfType<ToolStripMenuItem>().Concat(menu.Items.OfType<ToolStripMenuItem>())
            .Where(item => String.IsNullOrEmpty(item.ToolTipText)).Select(item => item.Text).ToArray();
        Check(bare.Length == 0 && TrayMenu(form).ShowItemToolTips,
            "Every tray menu and pack menu item has a tooltip that says what it does" + (bare.Length == 0 ? "" : ": none on " + String.Join(", ", bare)));
        Check(apply.Text == "Restore ArtCraft defaults..." && apply.Visible, "Choosing the default makes the button the way back to the original icons, which is there while a pack is in use");
        Check(appArtwork.Count == 4 && !appArtwork.Any(image => image.GetPixel(64, 64).ToArgb() == Color.Red.ToArgb()),
            "Choosing ArtCraft default leaves the Launcher on the applied pack");
        markApplied(ThemeEntry.DefaultThemeId); call("RenderSelection", null); call("UpdatePackButtons", null);
        Check(!apply.Visible, "It is gone once the original icons are in use and BetterIcon has changed nothing");
        Check(appArtwork.Count == 4 && appArtwork.All(image => image.GetPixel(64, 64).ToArgb() == Color.Red.ToArgb()),
            "Default launcher thumbnails use original artwork instead of current shortcut or pack artwork");
        Check(packPreview.Items.Count == 3 && packPreview.Items.Cast<ListViewItem>().Select(item => item.Text).SequenceEqual(new[] { "FigCraft", "FilmCraft", "PhotoCraft" })
            && packArtwork.All(image => image.GetPixel(64, 64).ToArgb() == Color.Red.ToArgb()),
            "Default preview shows original artwork once per canonical installed app");
        foreach (ThemeEntry pack in bundled) library.Remove(pack);
        call("ReloadLibrary", new object[] { null });
        Check(themes.Items.Count > 0 && ((ThemeEntry)themes.Items[0]).IsDefault && themes.Items.Cast<ThemeEntry>().Count(t => t.IsDefault) == 1
            && !themes.Items.Cast<ThemeEntry>().Any(t => !t.Managed && !t.IsDefault),
            "ArtCraft default stays first and available when all bundled packs are hidden");
        library.RestoreBundled();
        call("ReloadLibrary", new object[] { "Craft-Icons-Zach/Cardboard" });
        {
            // Lists show each author's packs together, by name. ArtCraft Launcher leads every grid of app icons.
            string[] listOrder = themes.Items.Cast<ThemeEntry>().Select(t => t.Id).ToArray();
            Func<string, int> placeOf = id => Array.IndexOf(listOrder, id);
            Func<string, bool> groupedBy = prefix => {
                int[] places = Enumerable.Range(0, listOrder.Length).Where(i => listOrder[i].StartsWith(prefix)).ToArray();
                return places.Length > 0 && places.Last() - places[0] == places.Length - 1;
            };
            const string mikeDark = "Craft-Icons-Mike22/CraftApps AIO November - Dark";
            Check(listOrder[0] == ThemeEntry.DefaultThemeId && groupedBy("Craft-Icons-Zach/") && groupedBy("Craft-Icons-Mike22/")
                && placeOf("Craft-Icons-Mains/Stained Glass") < placeOf(mikeDark) && placeOf(mikeDark) < placeOf("Craft-Icons-Zach/Cardboard")
                && placeOf("Craft-Icons-Zach/Cardboard") < placeOf("Craft-Icons-Zach/Ink"), "Packs are listed by author, then by name");
            Check(((ThemeEntry)themes.SelectedItem).Id == "Craft-Icons-Zach/Cardboard" && packPreview.Items.Count == 24
                && packPreview.Items.Cast<ListViewItem>().Take(3).Select(item => item.Text).SequenceEqual(new[] { "ArtCraft Launcher", "AniCraft", "CADCraft" }),
                "ArtCraft Launcher leads a pack's icons when the pack draws it");
            Catalog leadCatalog = new Catalog { Apps = new[] { "AniCraft", "PhotoCraft", "ArtCraftLauncher", "FilmCraft" }.Select(name => new AppEntry { Application = name, Name = name }).ToArray() };
            Check(leadCatalog.Apps.Select(app => app.Application).SequenceEqual(new[] { "ArtCraftLauncher", "AniCraft", "PhotoCraft", "FilmCraft" }),
                "ArtCraft Launcher leads the app grid and the other apps keep their order");
        }
        call("ReloadLibrary", new object[] { themed.Id });
        Check(appArtwork.All(image => image.GetPixel(64, 64).ToArgb() == Color.Red.ToArgb()) && packPreview.Items.Count == themed.Icons.Length,
            "Selecting an icon pack shows its full preview and leaves the Launcher unchanged");
        call("RememberAppliedTheme", new object[] { themed }); call("RenderSelection", null);
        Check(!appArtwork.Any(image => image.GetPixel(64, 64).ToArgb() == Color.Red.ToArgb()) && preferences.AppliedTheme == themed.Id && preferences.AppliedArtwork.Count == themed.Icons.Length,
            "Applying an icon pack gives the Launcher its themed thumbnails");

        // Exercise the real native extractor with different resource indices,
        // independently of whatever artwork is currently selected in the app.
        MethodInfo thumbnail = typeof(LauncherForm).GetMethod("Thumbnail", BindingFlags.Static | BindingFlags.NonPublic);
        string shellLibrary = Path.Combine(Environment.SystemDirectory, "shell32.dll");
        string explorer = Path.Combine(Environment.GetEnvironmentVariable("WINDIR"), "explorer.exe");
        string compressedIcon = Path.Combine(root, "original-compressed.ico");
        using (Bitmap image = new Bitmap(128, 128))
        using (MemoryStream png = new MemoryStream()) {
            using (Graphics canvas = Graphics.FromImage(image)) canvas.Clear(Color.Red);
            image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            byte[] payload = png.ToArray();
            using (BinaryWriter writer = new BinaryWriter(File.Create(compressedIcon))) {
                writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)1);
                writer.Write((byte)128); writer.Write((byte)128); writer.Write((byte)0); writer.Write((byte)0);
                writer.Write((ushort)1); writer.Write((ushort)32); writer.Write((uint)payload.Length); writer.Write((uint)22);
                writer.Write(payload);
            }
        }
        using (Bitmap fallback = (Bitmap)thumbnail.Invoke(null, new object[] { "", SystemIcons.Error, 128, 0 }))
        using (Bitmap first = (Bitmap)thumbnail.Invoke(null, new object[] { shellLibrary, SystemIcons.Error, 128, 0 }))
        using (Bitmap second = (Bitmap)thumbnail.Invoke(null, new object[] { shellLibrary, SystemIcons.Error, 128, 1 }))
        using (Bitmap executable = (Bitmap)thumbnail.Invoke(null, new object[] { explorer, SystemIcons.Error, 128, 0 }))
        using (Bitmap compressed = (Bitmap)thumbnail.Invoke(null, new object[] { compressedIcon, SystemIcons.Error, 128, 0 })) {
            Check(!SamePixels(first, fallback) && !SamePixels(second, fallback) && !SamePixels(first, second),
                "Native DLL thumbnails extract distinct indexed resources instead of the fallback");
            Check(!SamePixels(executable, fallback), "Native EXE thumbnails extract application artwork instead of the fallback");
            Check(new[] { 16, 32, 64, 96, 112 }.All(x => new[] { 16, 32, 64, 96, 112 }.All(y => compressed.GetPixel(x, y).ToArgb() == Color.Red.ToArgb())),
                "PNG-compressed ICO thumbnails retain their artwork instead of gray noise or a fallback");
            catalog.Apps[3].OriginalIconPath = shellLibrary; catalog.Apps[3].OriginalIconIndex = 1;
            markApplied(ThemeEntry.DefaultThemeId);
            call("ReloadLibrary", new object[] { ThemeEntry.DefaultThemeId });
            Check(SamePixels(appArtwork[3], second) && SamePixels(packArtwork[0], second),
                "Default launcher and preview both honor the original native icon resource index");
            catalog.Apps[3].OriginalIconPath = original; catalog.Apps[3].OriginalIconIndex = 0;
            markApplied(themed.Id);
            call("ReloadLibrary", new object[] { themed.Id });
            ThemeIcon themedPhoto = ((ThemeEntry)themes.SelectedItem).Icons.First(icon => icon.Application == "PhotoCraft");
            string previousArtwork = themedPhoto.Path, previousPreview = themedPhoto.PreviewPath, previousCurrentIcon = catalog.Apps[0].IconPath;
            int previousIndex = catalog.Apps[0].IconIndex;
            try {
                themedPhoto.Path = compressedIcon; themedPhoto.PreviewPath = null;
                catalog.Apps[0].IconPath = shellLibrary; catalog.Apps[0].IconIndex = 2;
                call("RenderApps", null); call("RenderPack", null);
                int photoPreview = packPreview.Items.Cast<ListViewItem>().ToList().FindIndex(item => item.Text == "PhotoCraft");
                Check(SamePixels(appArtwork[0], compressed) && SamePixels(packArtwork[photoPreview], compressed),
                    "Pack ICO artwork ignores the current shortcut's native resource index in both grids");
            }
            finally {
                themedPhoto.Path = previousArtwork; themedPhoto.PreviewPath = previousPreview;
                catalog.Apps[0].IconPath = previousCurrentIcon; catalog.Apps[0].IconIndex = previousIndex;
                call("RenderApps", null); call("RenderPack", null);
            }
        }

        Check(json.Deserialize<Preferences>("{\"Theme\":\"Craft-Icons-Zach/Satin\"}").DefaultShortcuts.Length == 0,
            "Older preferences migrate without inventing per-shortcut default overrides");
        call("RememberRestoredShortcuts", new object[] { new[] {
            new ResultItem { Shortcut = photo, Status = "Restored" },
            new ResultItem { Shortcut = photo.ToUpperInvariant(), Status = "Restored" },
            new ResultItem { Shortcut = variant, Status = "Conflict" },
            new ResultItem { Shortcut = film, Status = "Skipped" },
            new ResultItem { Shortcut = fig, Status = "Restored" }
        }, true });
        Preferences restored = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
        Check(restored.DefaultShortcuts.Length == 2 && restored.DefaultShortcuts.Contains(photo, StringComparer.OrdinalIgnoreCase)
            && restored.DefaultShortcuts.Contains(fig, StringComparer.OrdinalIgnoreCase) && restored.Theme == themed.Id,
            "Only successful restorations persist unique per-shortcut defaults without replacing the selected pack");
        call("RenderApps", null);
        Check(appArtwork[0].GetPixel(64, 64).ToArgb() == Color.Red.ToArgb() && appArtwork[3].GetPixel(64, 64).ToArgb() == Color.Red.ToArgb()
            && appArtwork[1].GetPixel(64, 64).ToArgb() != Color.Red.ToArgb() && SamePixels(appArtwork[1], packArtwork[themed.Icons.OrderBy(icon => icon.Application).ToList().FindIndex(icon => icon.Application == "PhotoCraft")]),
            "Restored shortcuts show their originals while other shortcuts and pack previews keep the selected theme");
        call("RememberRestoredShortcuts", new object[] { new[] {
            new ResultItem { Shortcut = photo.ToUpperInvariant(), Status = "Applied" },
            new ResultItem { Shortcut = fig, Status = "Conflict" }
        }, false });
        Check(preferences.DefaultShortcuts.SequenceEqual(new[] { fig }) && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).DefaultShortcuts.SequenceEqual(new[] { fig }),
            "Applying a pack clears only successful shortcut overrides and preserves failed ones");
        call("RememberRestoredShortcuts", new object[] { new[] { new ResultItem { Shortcut = fig, Status = "Unchanged" } }, false });
        Check(preferences.DefaultShortcuts.Length == 0 && json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).DefaultShortcuts.Length == 0,
            "An unchanged successful pack application also clears its default override");
        call("RenderApps", null);
        Check(!appArtwork.Any(image => image.GetPixel(64, 64).ToArgb() == Color.Red.ToArgb()),
            "Themed launcher artwork returns after successful applications clear the overrides");
        CheckIconContextMenus(form);
    }
    static void CheckContextRestore(string root, string source, JavaScriptSerializer json)
    {
        string links = Path.Combine(root, "context-links"), state = Path.Combine(root, "context-state");
        Directory.CreateDirectory(links); Directory.CreateDirectory(state);
        string photo = Path.Combine(links, "PhotoCraft.lnk"), film = Path.Combine(links, "FilmCraft.lnk");
        File.Copy(Path.Combine(root, "PhotoCraft.lnk"), photo); File.Copy(photo, film);
        byte[] originalPhoto = File.ReadAllBytes(photo), originalFilm = File.ReadAllBytes(film);
        FixtureConfig fixture = new FixtureConfig { ShortcutDirectory = new[] { links }, StateDirectory = state, KeepOpenForAutomation = true };
        WorkerClient worker = new WorkerClient(source, fixture);
        WorkerReply plan = worker.Run(new WorkerRequest { Action = "Preview", Scope = "CurrentUser", Theme = "Craft-Icons-Zach/HyGel" }, false).GetAwaiter().GetResult();
        WorkerReply applied = worker.Run(new WorkerRequest { Action = "Apply", Scope = "CurrentUser", Theme = "Craft-Icons-Zach/HyGel", ExpectedPlan = plan.Plan }, false).GetAwaiter().GetResult();
        Check(applied.Results.Length == 2 && applied.Results.All(result => result.Status == "Applied"), "Context-menu integration prepares two isolated themed shortcuts");
        byte[] themedFilm = File.ReadAllBytes(film);
        string preferencesPath = Path.Combine(state, "tray-preferences.json");
        File.WriteAllText(preferencesPath, json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/HyGel", Scope = "AllUsers", Hotkey = new HotkeySettings { Enabled = false } }));
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (LauncherForm form = new LauncherForm(source, fixture, true, show, stop))
        using (LauncherContext context = new LauncherContext(form))
        using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 }) {
            BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            Func<string, object> field = name => typeof(LauncherForm).GetField(name, instance).GetValue(form);
            Exception failure = null; int ticks = 0, phase = 0; bool held = false;
            timer.Tick += delegate {
                try {
                    if (++ticks > 600) throw new Exception("Context restore did not finish within 30 seconds.");
                    if (phase == 0 && !(bool)field("busy") && field("catalog") != null) {
                        phase = 1; form.ShowManager(); ((TabControl)field("pages")).SelectedIndex = 1;
                        ListView preview = (ListView)field("packPreview");
                        RequestIconMenu(preview, preview.Items.Cast<ListViewItem>().First(item => Equals(item.Tag, "FilmCraft")));
                        ((ToolStripMenuItem)field("restoreIconDefault")).PerformClick();
                    }
                    else if (phase == 1) {
                        IconChangeDialog asked = Application.OpenForms.OfType<IconChangeDialog>().FirstOrDefault();
                        if (asked == null) return;
                        string words = ShortcutScopeTests.Words(asked), paths = ((ToolTip)typeof(IconChangeDialog).GetField("tips", instance).GetValue(asked)).GetToolTip(asked.Controls.Find("ChangeSentence", true).Single());
                        Check(words == "Restore FilmCraft's icon? | FilmCraft gets its own icon back." && paths == film,
                            "Clicking Restore ArtCraft default in Manage Icons asks in one window about only the clicked app, despite different Settings locations (" + words + "; " + paths + ")");
                        phase = 2; asked.DialogResult = DialogResult.Cancel;
                    }
                    else if (phase == 2 && !(bool)field("busy")) {
                        phase = 4; ((TabControl)field("pages")).SelectedIndex = 0; ListView launcher = (ListView)field("apps");
                        RequestIconMenu(launcher, launcher.Items.Cast<ListViewItem>().First(item => ((AppEntry)item.Tag).Application == "PhotoCraft"));
                        ((ToolStripMenuItem)field("restoreIconDefault")).PerformClick();
                    }
                    else if (phase == 4) {
                        held |= Application.OpenForms.OfType<IconChangeDialog>().Any() || (bool)field("busy");
                        if (QueueTests.Waits(form)) return;
                        Check(!held, "On the Launcher the same item asks nothing, and nothing holds the window");
                        Check(((Label)field("status")).Text == "PhotoCraft has its own icon back." && !((LinkLabel)field("showLeft")).Visible, "The icon context action completes the restore and says so in the status line, with no further window (" + ((Label)field("status")).Text + ")");
                        phase = 3;
                    }
                    else if (phase == 3) {
                        Catalog updated = (Catalog)field("catalog");
                        Preferences preferences = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                        Check(File.ReadAllBytes(photo).SequenceEqual(originalPhoto) && File.ReadAllBytes(film).SequenceEqual(themedFilm) && !themedFilm.SequenceEqual(originalFilm),
                            "Right-click restore returns only the selected app to its exact original bytes");
                        Check(!updated.Apps.Single(app => app.Application == "PhotoCraft").RestoreAvailable && updated.Apps.Single(app => app.Application == "FilmCraft").RestoreAvailable
                            && preferences.DefaultShortcuts.SequenceEqual(new[] { photo }) && preferences.Scope == "AllUsers",
                            "The completed context restore remembers the chosen app's default while preserving legacy preferences and other backups");
                        timer.Stop(); stop.Set();
                    }
                }
                catch (Exception error) { failure = error; timer.Stop(); context.ExitThread(); }
            };
            timer.Start(); Application.Run(context);
            if (failure != null) throw failure;
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (args[0] == "--disable") return CurlStandIn.Answer(args);
        // The desktop the checks run on never hears that a mouse button was let go which somebody held as they began, or as a window opened
        // here later on (letGo). BetterIcon would wait for that button for good.
        SetKeyboardState(new byte[256]);
        // No check asks GitHub, unless one names what there is.
        BetterIcon.Windows.GitHub.Curl = CurlStandIn.Program;
        string failure = null, root = args[0];
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        DateTime held = DateTime.MaxValue; System.Windows.Forms.Timer letGo = new System.Windows.Forms.Timer { Interval = 500, Enabled = true };
        letGo.Tick += delegate {
            if (Control.MouseButtons == MouseButtons.None) { held = DateTime.MaxValue; return; }
            if (held == DateTime.MaxValue) held = DateTime.UtcNow;
            if (DateTime.UtcNow - held < TimeSpan.FromSeconds(5)) return;
            Console.WriteLine("  " + Control.MouseButtons + " mouse button down for good: let go"); held = DateTime.MaxValue; SetKeyboardState(new byte[256]);
        };
        // The WebP checks run their packs in a process of their own (WebPTests.RunPacks): a process loads WebP support once.
        if (args.Length > 2 && args[2] == "--webp-packs") return WebPTests.RunPacksChild(args[0], args[1]);
        try {
            string unknown = string.Join(", ", chosen.Where(name => !GroupNames.Contains(name)));
            if (unknown.Length > 0) throw new Exception("Unknown groups: " + unknown + ". The groups are " + string.Join(", ", GroupNames) + ".");
            JavaScriptSerializer json = new JavaScriptSerializer();
            double launcherStarted = clock.Elapsed.TotalSeconds;
            if (Selected("launcher")) {
            Rectangle work = new Rectangle(0, 0, 1920, 1040);
            Rectangle bottom = PopupPlacement.AboveTray(new Size(900, 690), new Point(1850, 1060), work);
            Check(work.Contains(bottom) && bottom.Bottom <= 1040 && bottom.Right <= 1920, "Bottom taskbar placement remains above the taskbar");
            work = new Rectangle(-1920, -200, 1920, 1040);
            Rectangle left = PopupPlacement.AboveTray(new Size(900, 690), new Point(-1900, 800), work);
            Check(work.Contains(left), "Negative monitor coordinates stay on the selected screen");
            work = new Rectangle(64, 0, 1280, 800);
            Check(work.Contains(PopupPlacement.AboveTray(new Size(900, 690), new Point(20, 760), work)), "Side taskbar placement stays inside the work area");
            work = new Rectangle(0, 60, 1024, 708);
            Check(work.Contains(PopupPlacement.AboveTray(new Size(900, 690), new Point(1000, 20), work)), "Top taskbar placement stays inside the work area");
            work = new Rectangle(0, 0, 640, 480);
            Check(work.Contains(PopupPlacement.AboveTray(new Size(2000, 1500), new Point(630, 490), work)), "Oversized popup fits a small display");
            work = new Rectangle(0, 0, 1, 1);
            Check(PopupPlacement.AboveTray(new Size(900, 690), Point.Empty, work) == work, "Tiny work area remains valid");

            work = new Rectangle(0, 0, 1920, 1040);
            Check(PopupPlacement.CenteredOnCursor(new Size(900, 690), new Point(960, 520), work) == new Rectangle(510, 175, 900, 690), "Hotkey popup is centered on the cursor away from screen edges");
            foreach (Point corner in new[] { new Point(0, 0), new Point(1919, 0), new Point(0, 1039), new Point(1919, 1039) })
                Check(work.Contains(PopupPlacement.CenteredOnCursor(new Size(900, 690), corner, work)), "Cursor placement clamps corner " + corner);
            work = new Rectangle(-1920, -200, 1920, 1040);
            Check(PopupPlacement.CenteredOnCursor(new Size(900, 690), new Point(-960, 320), work) == new Rectangle(-1410, -25, 900, 690), "Cursor centering supports negative monitor coordinates");
            work = new Rectangle(0, 40, 640, 440);
            Check(work.Contains(PopupPlacement.CenteredOnCursor(new Size(2000, 1500), new Point(638, 478), work)), "Cursor popup shrinks to fit a small working area");
            CheckTabWindowSizes(root, args[1]);
            CheckLaunchEntries();
            Preferences migrated = json.Deserialize<Preferences>("{\"Theme\":\"Satin\",\"Scope\":\"AllUsers\"}");
            Check(migrated.Hotkey.Enabled && migrated.Hotkey.ToString() == "Ctrl+Alt+Shift+A" && migrated.Theme == "Satin" && migrated.Scope == "AllUsers", "Old theme and scope preferences acquire the chosen default hotkey");
            Check(migrated.IconSize == 48 && json.Deserialize<Preferences>("{\"IconSize\":1}").IconSize == 24 && json.Deserialize<Preferences>("{\"IconSize\":99999}").IconSize == 4096 && json.Deserialize<Preferences>("{\"IconSize\":1024}").IconSize == 1024, "Older preferences keep 48-pixel icons while larger saved sizes remain supported and invalid sizes are bounded");
            HotkeySettings first = new HotkeySettings { Key = (int)Keys.F23 }, second = new HotkeySettings { Key = (int)Keys.F22 };
            string hotkeyError;
            int received = 0;
            using (GlobalHotkey binding = new GlobalHotkey(delegate { received++; }))
            using (GlobalHotkey other = new GlobalHotkey(delegate { })) {
                Check(binding.TrySet(first, out hotkeyError) && binding.IsRegistered, "Windows registers a system-wide hotkey on a message-only window");
                int id = (int)typeof(GlobalHotkey).GetField("activeId", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(binding);
                SendMessage(binding.Handle, 0x0312, new IntPtr(id), new IntPtr((first.Key << 16) | (int)first.Modifiers()));
                Check(received == 1, "Registered WM_HOTKEY dispatches its callback");
                Check(other.TrySet(second, out hotkeyError) && !binding.TrySet(second, out hotkeyError) && hotkeyError == "That shortcut is already in use. Choose another combination." && binding.Current.Key == first.Key, "A conflicting shortcut reports failure and preserves the previous binding");
                HotkeySettings disabled = second.Copy(); disabled.Enabled = false;
                Check(other.TrySet(disabled, out hotkeyError) && !other.IsRegistered && binding.TrySet(second, out hotkeyError), "Disabling releases the shortcut immediately for another registration");
                SendMessage(binding.Handle, 0x0312, new IntPtr(id), new IntPtr((first.Key << 16) | (int)first.Modifiers()));
                Check(received == 1, "Queued messages for the replaced shortcut are ignored");
                Check(other.TrySet(first, out hotkeyError), "Changing the shortcut releases the old combination");
                Check(!binding.TrySet(new HotkeySettings { Key = (int)Keys.F12 }, out hotkeyError) && binding.Current.Key == second.Key, "Reserved F12 cannot replace a working hotkey");
                Check(!binding.TrySet(new HotkeySettings { Control = false, Alt = false }, out hotkeyError), "A bare typing key cannot become a global shortcut");
            }
            using (GlobalHotkey released = new GlobalHotkey(delegate { }))
                Check(released.TrySet(second, out hotkeyError), "Disposal releases the registered shortcut");

            string workerState = Path.Combine(root, "worker-state");
            Directory.CreateDirectory(workerState);
            File.WriteAllText(Path.Combine(workerState, "manifest.json"), "{\"Product\":\"BetterIcon-Craft Apps Windows\",\"SchemaVersion\":1,\"Version\":\"1.1.0\",\"Scope\":\"CurrentUser\",\"Entries\":[]}");
            WorkerClient client = new WorkerClient(args[1], new FixtureConfig { ShortcutDirectory = new[] { root }, StateDirectory = workerState });
            WorkerReply catalog = client.Run(new WorkerRequest { Action = "Catalog", Scope = "CurrentUser" }, false).GetAwaiter().GetResult();
            Check(catalog.Success && catalog.Catalog.Themes.Length == 135 && catalog.Catalog.Themes.Count(theme => theme.Expanded) == 13 && catalog.Catalog.Apps.Length == 1 && catalog.Catalog.Apps[0].Application == "PhotoCraft", "Native process invokes the catalog worker with a real fixture shortcut");
            WorkerReply preview = client.Run(new WorkerRequest { Action = "RestorePreview", Scope = "CurrentUser" }, false).GetAwaiter().GetResult();
            Check(preview.Success && preview.StateHash.Length == 64 && preview.Results.Length == 0, "Native restore worker hashes an existing manifest with inherited module paths");
            PackTests.Run(root, args[1], catalog.Catalog, Check);

            string state = Path.Combine(root, "state"), preferencesPath = Path.Combine(state, "tray-preferences.json");
            Directory.CreateDirectory(state);
            File.WriteAllText(preferencesPath, json.Serialize(new Preferences { Theme = "Craft-Icons-Zach/HyGel", Scope = "CurrentUser", IconSize = 72, Hotkey = new HotkeySettings { Enabled = false } }));
            using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (LauncherForm form = new LauncherForm(args[1], new FixtureConfig { ShortcutDirectory = new[] { root }, StateDirectory = Path.Combine(root, "state"), KeepOpenForAutomation = true }, true, show, stop))
            using (LauncherContext context = new LauncherContext(form))
            using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 }) {
                // Exercise the actual NotifyIcon MouseUp subscription. This is an
                // event-level check, not a claim of a physical taskbar click.
                NotifyIcon tray = (NotifyIcon)typeof(LauncherForm).GetField("tray", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                tray.Icon = SystemIcons.Information; tray.Text = "BetterIcon automated tests";
                MethodInfo mouseUp = typeof(NotifyIcon).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic);
                Action click = delegate { mouseUp.Invoke(tray, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 0, 0, 0) }); };
                Exception eventFailure = null;
                int ticks = 0;
                timer.Tick += delegate {
                    try {
                        if (++ticks > 600) throw new Exception("Tray startup did not finish within 30 seconds.");
                        if ((bool)typeof(LauncherForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)) return;
                        timer.Stop();
                        form.Text = "[TEST] BetterIcon native checks";
                        ListView openingGrid = (ListView)typeof(LauncherForm).GetField("apps", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        Check(!form.Visible, "Tray-only startup stays hidden after the real message loop initializes");
                        Check(openingGrid.Items.Count > 0 && openingGrid.SelectedItems.Count == 0, "The initial asynchronous catalog load leaves every launcher icon unselected");
                        click();
                        Check(form.Visible && Screen.FromPoint(Cursor.Position).WorkingArea.Contains(form.Bounds) && openingGrid.SelectedItems.Count == 0, "First tray release shows the popup on the clicked screen without selecting an icon");
                        click(); Check(!form.Visible, "Second tray release hides the popup");
                        click(); click(); Check(!form.Visible, "Rapid double release ends hidden without reopening");
                        mouseUp.Invoke(tray, new object[] { new MouseEventArgs(MouseButtons.Right, 1, 0, 0, 0) });
                        Check(!form.Visible, "Right tray release does not toggle the popup");
                        openingGrid.Items[0].Selected = true;
                        form.ShowManager(); Check(form.Visible && openingGrid.SelectedItems.Count == 0, "Explicit open reopens the existing popup without its previous selection");
                        // Desktop-wide hit tests need an unobscured test window,
                        // independent of other apps or the current cursor monitor.
                        bool wasTopMost = form.TopMost; Point previousLocation = form.Location;
                        try {
                            form.Location = Screen.PrimaryScreen.WorkingArea.Location + new Size(60, 60);
                            form.TopMost = true; form.BringToFront(); Application.DoEvents();
                            CheckWindowResizing(form); CheckRoundedWindow(form); CheckSmoothCorners(form);
                        }
                        finally { form.TopMost = wasTopMost; form.Location = previousLocation; }
                        openingGrid.Items[0].Selected = true;
                        form.Hide(); Check(!form.Visible, "Hide retains the launcher for another tray click");
                        Point center = new Point(Screen.PrimaryScreen.WorkingArea.Left + Screen.PrimaryScreen.WorkingArea.Width / 2, Screen.PrimaryScreen.WorkingArea.Top + Screen.PrimaryScreen.WorkingArea.Height / 2);
                        form.ShowAtCursor(center);
                        Check(form.Visible && form.Bounds == PopupPlacement.CenteredOnCursor(form.Size, center, Screen.FromPoint(center).WorkingArea) && openingGrid.SelectedItems.Count == 0, "The real hidden form opens at the cursor position without its previous selection");
                        Point edge = Screen.PrimaryScreen.WorkingArea.Location;
                        openingGrid.Items[0].Selected = true;
                        form.ShowAtCursor(edge);
                        Check(Screen.PrimaryScreen.WorkingArea.Contains(form.Bounds) && openingGrid.SelectedItems.Count == 1, "Repositioning the visible popup by hotkey clamps it on screen and retains an intentional selection");
                        // Exercise the actual form keyboard handlers and ListView with
                        // distinct app names; the only launch target is our local probe.
                        FieldInfo catalogField = typeof(LauncherForm).GetField("catalog", BindingFlags.Instance | BindingFlags.NonPublic);
                        Catalog fixtureCatalog = (Catalog)catalogField.GetValue(form);
                        AppEntry photo = fixtureCatalog.Apps[0];
                        fixtureCatalog.Apps = new[] { new AppEntry { Application = "FigCraft", Name = "FigCraft", Shortcut = photo.Shortcut }, new AppEntry { Application = "FilmCraft", Name = "FilmCraft", Shortcut = photo.Shortcut }, photo };
                        // An app that was chosen stays chosen (Test-Eye.cs). Here none is.
                        openingGrid.SelectedItems.Clear();
                        typeof(LauncherForm).GetMethod("RenderApps", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
                        ListView list = (ListView)typeof(LauncherForm).GetField("apps", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        Label filter = (Label)typeof(LauncherForm).GetField("filterHint", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        MethodInfo character = typeof(LauncherForm).GetMethod("OnKeyPress", BindingFlags.Instance | BindingFlags.NonPublic);
                        MethodInfo keyDown = typeof(LauncherForm).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
                        Action<string> type = value => PlainText(form, value);
                        Action<Keys> key = delegate(Keys value) { keyDown.Invoke(form, new object[] { new KeyEventArgs(value) }); };
                        Check(list.Items.Count == 3 && list.SelectedItems.Count == 0, "Refreshing blank-filter artwork leaves all launcher icons unselected");
                        key(Keys.Enter);
                        Check(Directory.GetFiles(root, "launches.txt.*.launched").Length == 0 && form.Visible, "Enter before choosing or filtering an app launches nothing");
                        byte[] previousKeyboard = new byte[256];
                        if (!GetKeyboardState(previousKeyboard)) throw new Exception("Cannot read the navigation test thread's keyboard state.");
                        byte[] plainKeyboard = (byte[])previousKeyboard.Clone();
                        foreach (int modifier in new[] { 0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5 }) plainKeyboard[modifier] = 0;
                        if (!SetKeyboardState(plainKeyboard)) throw new Exception("Cannot initialize the navigation test thread's modifiers.");
                        try { list.Focus(); SendMessage(list.Handle, 0x0100, new IntPtr((int)Keys.Right), IntPtr.Zero); }
                        finally { if (!SetKeyboardState(previousKeyboard)) throw new Exception("Cannot restore the navigation test thread's keyboard state."); }
                        Check(list.SelectedItems.Count == 1, "Native arrow navigation deliberately selects an icon from an unselected launcher");
                        form.Hide(); show.Set();
                        for (int retry = 0; retry < 100 && !form.Visible; retry++) { Thread.Sleep(20); Application.DoEvents(); }
                        Check(form.Visible && list.SelectedItems.Count == 0, "The existing-instance show signal reopens the launcher without its previous selection");
                        TabControl pages = (TabControl)typeof(LauncherForm).GetField("pages", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        Check(pages.TabPages.Count == 2 && pages.TabPages[0].Text == "Launcher" && pages.TabPages[1].Text == "Manage Icons", "Launcher and Manage Icons occupy the left and right tabs");
                        TabPage launcherPage = pages.TabPages[0];
                        LinkLabel shortcutLink = Descendants(launcherPage).OfType<LinkLabel>().Single();
                        LinkLabel versionLink = Descendants(pages.TabPages[1]).OfType<LinkLabel>().Single(link => !(link is UpdateTag) && link.Name != "ShowLeft");
                        Rectangle linkBounds = launcherPage.RectangleToClient(shortcutLink.RectangleToScreen(shortcutLink.ClientRectangle));
                        // The shortcut shares its middle with the gear beside it, which is taller.
                        Check(!filter.Visible && shortcutLink.Visible && linkBounds.Left == list.Left && linkBounds.Top >= list.Bottom &&
                            launcherPage.ClientSize.Height - linkBounds.Bottom <= launcherPage.Padding.Bottom + 24 &&
                            linkBounds.Right < launcherPage.ClientSize.Width / 2 &&
                            shortcutLink.Size == shortcutLink.PreferredSize && shortcutLink.Parent.ClientRectangle.Contains(shortcutLink.Bounds),
                            "The shortcut sits at the lower left of the populated Launcher, below the grid, on one line that its foot shows whole" +
                            " (" + shortcutLink.Bounds + " of " + shortcutLink.PreferredSize + " in " + shortcutLink.Parent.ClientSize + ")");
                        Button settingsGear = Descendants(launcherPage).OfType<Button>().Single(button => button.Name == "LauncherSettingsButton");
                        Rectangle gearBounds = launcherPage.RectangleToClient(settingsGear.RectangleToScreen(settingsGear.ClientRectangle));
                        Check(settingsGear.Visible && settingsGear.Image != null && gearBounds.Right == list.Right - 6 && gearBounds.Top >= list.Bottom && gearBounds.Left > linkBounds.Right &&
                            launcherPage.ClientSize.Height - gearBounds.Bottom <= launcherPage.Padding.Bottom + 2,
                            "The Settings gear sits at the lower right of the Launcher, as it does in Manage Icons");
                        Check(shortcutLink.Text.EndsWith("Off") && shortcutLink.Enabled && shortcutLink.TabStop &&
                            versionLink.TabStop && shortcutLink.Font.Equals(versionLink.Font) && shortcutLink.LinkBehavior == LinkBehavior.HoverUnderline &&
                            versionLink.LinkBehavior == shortcutLink.LinkBehavior, "A shortcut that is off remains editable and uses the version link's typography and hover style");
                        TrackBar slider = (TrackBar)typeof(LauncherForm).GetField("iconSizeSlider", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        List<Bitmap> cached = (List<Bitmap>)typeof(LauncherForm).GetField("appArtwork", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        ListView previewGrid = (ListView)typeof(LauncherForm).GetField("packPreview", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        List<Bitmap> previewCached = (List<Bitmap>)typeof(LauncherForm).GetField("packArtwork", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        Check(slider.Value == 72 && GridImageSize(list) == new Size(72, 72) && GridImageSize(previewGrid) == GridImageSize(list), "Hidden startup restores the same saved icon size in both grids and the Settings slider");
                        slider.Value = 80; slider.Value = 72;
                        Check(list.SelectedItems.Count == 0, "Resizing a launcher with no selection does not select its first icon");
                        ComboBox openingThemes = (ComboBox)typeof(LauncherForm).GetField("themes", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        ThemeEntry openingTheme = (ThemeEntry)openingThemes.SelectedItem;
                        openingThemes.SelectedItem = openingThemes.Items.Cast<ThemeEntry>().First(theme => !theme.IsDefault && theme.Id != openingTheme.Id);
                        LoadingTests.Wait(form);
                        bool unselectedAfterPackChange = list.SelectedItems.Count == 0;
                        openingThemes.SelectedItem = openingTheme; LoadingTests.Wait(form);
                        Check(unselectedAfterPackChange && list.SelectedItems.Count == 0, "Asynchronous pack changes keep a blank-filter launcher unselected");
                        Rectangle firstIcon = list.GetItemRect(0, ItemBoundsPortion.Icon), firstLabel = list.GetItemRect(0, ItemBoundsPortion.Label);
                        Check(list.View == View.LargeIcon && firstLabel.Top >= firstIcon.Bottom && list.Items[1].Bounds.Left > list.Items[0].Bounds.Left && list.Items[1].Bounds.Top == list.Items[0].Bounds.Top, "Native launcher lays out a compact row of icons with names underneath");
                        form.ShowManager(); pages.Focus();
                        type("f");
                        // The f of PhotoCraft counts as well, after the names that begin with one.
                        Func<string> matches = () => String.Join(", ", list.Items.Cast<ListViewItem>().Select(item => item.Text));
                        Check(matches() == "FigCraft, FilmCraft, PhotoCraft" && list.ContainsFocus && list.SelectedItems.Count == 1 && list.SelectedItems[0].Text == "FigCraft", "Typing from the launcher tab filters and focuses the highlighted result (matches=" + matches() + ", focused=" + list.ContainsFocus + ", visible=" + form.Visible + ")");
                        form.ShowAtCursor(center);
                        Check(list.Items.Count == 3 && list.AccessibleDescription.Contains("Filter: f.") && list.SelectedItems.Count == 1, "Hotkey repositioning preserves the visible popup's active filter and highlighted result");
                        IntPtr typingImages = GridImages(list); Bitmap[] typingIcons = LauncherIcons(list);
                        type("iL");
                        Check(list.Items.Count == 1 && list.Items[0].Text == "FilmCraft" && list.AccessibleDescription.Contains("fiL"), "Successive characters narrow results and expose the query accessibly");
                        key(Keys.Back);
                        Check(list.Items.Count == 2 && list.AccessibleDescription.Contains("Filter: fi."), "Backspace broadens the list by removing one character");
                        type("zzz");
                        Check(list.Items.Count == 0 && filter.Visible && filter.Text.Contains("No apps match"), "Unmatched text produces an explicit empty result state");
                        key(Keys.Enter);
                        Check(Directory.GetFiles(root, "launches.txt.*.launched").Length == 0, "Enter with no results launches nothing");
                        key(Keys.Escape);
                        Check(form.Visible && list.Items.Count == 3 && list.SelectedItems.Count == 0, "First Escape clears the active filter and selection without closing the popup");
                        type("PH");
                        Check(list.Items.Count == 1 && list.SelectedItems[0].Text == "PhotoCraft", "Typing a new query highlights its matching app");
                        key(Keys.Enter);
                        string[] launchReceipts = new string[0];
                        // The app's window is looked for before the app is opened.
                        for (int retry = 0; retry < 100 && launchReceipts.Length == 0; retry++) { Application.DoEvents(); Thread.Sleep(20); launchReceipts = Directory.GetFiles(root, "launches.txt.*.launched"); }
                        Check(launchReceipts.Length == 1 && File.ReadAllText(launchReceipts[0]) == "PhotoCraft", "Enter launches the highlighted original fixture shortcut exactly once");
                        Check(GridImages(list) == typingImages && LauncherIcons(list) == typingIcons && typingIcons.Length == 3, "Typing reuses the loaded artwork instead of rebuilding image lists");
                        form.Hide(); form.ShowManager();
                        Check(list.Items.Count == 3 && !filter.Visible && list.SelectedItems.Count == 0, "Reopening starts with all apps, no stale filter, and no selected icon");
                        CheckLauncherFeedback(list, root);
                        pages.SelectedIndex = 1; type("fil");
                        Check(list.Items.Count == 3 && pages.SelectedIndex == 1, "Settings keyboard input does not filter the launcher");
                        CheckProjectLink(versionLink, root);
                        Bitmap[] sources = cached.ToArray(), previewSources = previewCached.ToArray();
                        previewGrid.Items[1].Selected = true;
                        foreach (int size in new[] { 24, 128, 32, 96 }) slider.Value = size;
                        Check(GridImageSize(list) == new Size(96, 96) && LauncherIcons(list).Length == 3 && LauncherIcons(list).All(icon => icon.Width == 96) && cached.SequenceEqual(sources) && list.GetItemRect(0, ItemBoundsPortion.Label).Top >= list.GetItemRect(0, ItemBoundsPortion.Icon).Bottom, "Resizing through compact sizes retains cached launcher artwork and labels below icons");
                        Check(GridImageSize(previewGrid) == GridImageSize(list) && ImageList_GetImageCount(GridImages(previewGrid)) == previewGrid.Items.Count && previewCached.SequenceEqual(previewSources) && previewGrid.SelectedItems.Count == 1 && previewGrid.SelectedItems[0].Index == 1 && previewGrid.GetItemRect(0, ItemBoundsPortion.Label).Top >= previewGrid.GetItemRect(0, ItemBoundsPortion.Icon).Bottom, "The Settings preview resizes immediately from cached artwork while retaining its selection and labels below icons");
                        pages.SelectedIndex = 0; type("fi"); list.Items[0].Selected = false; list.Items[1].Selected = true;
                        pages.SelectedIndex = 1; slider.Value = 64;
                        Check(list.Items.Count == 2 && list.AccessibleDescription.Contains("Filter: fi.") && list.SelectedItems.Count == 1 && list.SelectedItems[0].Text == "FilmCraft", "Icon resizing preserves the active filter and selected app");
                        SavedSize(form, preferencesPath); Preferences sized = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                        Check(sized.IconSize == 64 && sized.Theme == "Craft-Icons-Zach/HyGel" && sized.Scope == "CurrentUser" && !sized.Hotkey.Enabled, "Icon size persists without changing theme, scope, or hotkey preferences");
                        ((Button)typeof(LauncherForm).GetField("resetIconSize", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).PerformClick();
                        Check(GridImageSize(list) == new Size(48, 48) && GridImageSize(previewGrid) == GridImageSize(list) && list.Items[1].Bounds.Left - list.Items[0].Bounds.Left < 200 && SavedSize(form, preferencesPath) == 48, "Reset restores and saves compact 48-pixel icons in both grids");
                        pages.SelectedIndex = 0;
                        // Between a new icon size and its next paint the native list asks for its items, straight to the
                        // window and with nothing erased. Artwork drawn then showed every icon twice while the size changed.
                        IList<Bitmap> launcherArtwork = (IList<Bitmap>)typeof(LauncherForm).GetField("appArtwork", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        list.Refresh(); Application.DoEvents();
                        using (Bitmap shown = WindowPixels(list)) {
                            list.BeginUpdate();
                            try { ((IconGridView)list).SetArtwork(launcherArtwork, 88); }
                            finally { list.EndUpdate(); }
                            int early, painted;
                            using (Bitmap unpainted = WindowPixels(list)) early = DifferentPixels(shown, unpainted);
                            list.Refresh();
                            using (Bitmap after = WindowPixels(list)) painted = DifferentPixels(shown, after);
                            Check(early == 0 && painted > 200, "The Launcher's grid draws nothing between a new icon size and its next paint, so no icon shows twice (" + early + " pixels changed before the paint, " + painted + " with it)");
                            list.BeginUpdate();
                            try { ((IconGridView)list).SetArtwork(launcherArtwork, 48); }
                            finally { list.EndUpdate(); }
                            list.Refresh();
                        }
                        Action<int, bool> wheel = delegate(int delta, bool control) { SendMessage(list.Handle, 0x020A, new IntPtr((delta << 16) | (control ? 8 : 0)), IntPtr.Zero); };
                        wheel(120, true);
                        Check(slider.Value == 56 && GridImageSize(list) == new Size(56, 56) && GridImageSize(previewGrid) == GridImageSize(list) && SavedSize(form, preferencesPath) == 56 && list.SelectedItems[0].Text == "FilmCraft" && list.AccessibleDescription.Contains("Filter: fi."), "Native Ctrl+wheel enlarges both grids, updates the slider, saves the size, and retains filter/selection");
                        wheel(-240, true); wheel(60, true);
                        Check(slider.Value == 40, "Ctrl+wheel zooms out and waits for a complete fine-resolution wheel step");
                        wheel(60, true); wheel(120, false);
                        Check(slider.Value == 48, "Partial Ctrl+wheel steps accumulate while ordinary scrolling leaves size unchanged");
                        wheel(32760, true); bool reachedMaximum = slider.Value == slider.Maximum && slider.Maximum > 256;
                        wheel(-32760, true); bool reachedMinimum = slider.Value == 24;
                        typeof(LauncherForm).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, new object[] { true, null });
                        wheel(120, true);
                        Check(reachedMaximum && reachedMinimum && slider.Value == 24, "Ctrl+wheel respects size bounds and cannot resize during a busy operation");
                        typeof(LauncherForm).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, new object[] { false, null });
                        // Manage Icons: over a preview list, and anywhere else on the page through the page's message filter.
                        pages.SelectedIndex = 1; slider.Value = 48;
                        SendMessage(previewGrid.Handle, 0x020A, new IntPtr((120 << 16) | 8), IntPtr.Zero);
                        bool overPreview = slider.Value == 56 && GridImageSize(previewGrid) == new Size(56, 56) && GridImageSize(list) == GridImageSize(previewGrid) && SavedSize(form, preferencesPath) == 56;
                        MethodInfo manageWheel = typeof(LauncherForm).GetMethod("ManageIconSizeWheel", BindingFlags.Instance | BindingFlags.NonPublic);
                        bool onPage = (bool)manageWheel.Invoke(form, new object[] { slider.Handle, -120 }) && slider.Value == 48;
                        bool otherWindow = !(bool)manageWheel.Invoke(form, new object[] { IntPtr.Zero, 120 }) && !(bool)manageWheel.Invoke(form, new object[] { form.Handle, 120 }) && slider.Value == 48;
                        pages.SelectedIndex = 0;
                        bool launcherTab = !(bool)manageWheel.Invoke(form, new object[] { list.Handle, 120 }) && slider.Value == 48;
                        Check(overPreview && onPage && otherWindow && launcherTab, "Ctrl+wheel changes the icon size over a Manage Icons preview and anywhere on that page, and leaves other windows and the Launcher tab to their own handling");
                        pages.SelectedIndex = 0; key(Keys.Control | Keys.Back); pages.SelectedIndex = 1; slider.Value = 80;
                        ComboBox themePicker = (ComboBox)typeof(LauncherForm).GetField("themes", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        Panel settingsScroll = (Panel)typeof(LauncherForm).GetField("settingsScroll", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        TableLayoutPanel settingsContent = (TableLayoutPanel)typeof(LauncherForm).GetField("settingsContent", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        Func<string, object> part = name => typeof(LauncherForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        ComboBox filePicker = (ComboBox)part("fileThemes"); Button appMore = (Button)part("appMore"), fileMore = (Button)part("fileMore"), applyApps = (Button)part("apply"), applyTypes = (Button)part("applyFiles");
                        Check(appMore.Visible && appMore.Enabled && fileMore.Visible && fileMore.Enabled && appMore.Parent == themePicker.Parent && fileMore.Parent == themePicker.Parent
                            && appMore.Top == themePicker.Top && appMore.Height == themePicker.Height && fileMore.Height == filePicker.Height && themePicker.Right <= appMore.Left && appMore.Right < filePicker.Left && filePicker.Right <= fileMore.Left,
                            "Manage Icons has a menu button at the end of each pack list, as high as the list");
                        Check(applyApps.Visible && applyApps.Text == "Apply icons..." && Descendants(settingsContent).OfType<Button>().Where(button => button.Visible).All(button => new[] { appMore, fileMore, applyApps, applyTypes, (Button)part("resetIconSize") }.Contains(button)),
                            "The page has one button under each list and no import, new, remove, restore or utility buttons beside them");
                        Control previewRow = previewGrid.Parent;
                        ListView filePreviewGrid = (ListView)typeof(LauncherForm).GetField("filePreview", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        Check(previewGrid.Dock == DockStyle.Fill && previewRow.Dock == DockStyle.Fill && previewRow.Parent == settingsContent && filePreviewGrid.Parent == previewRow,
                            "The pack preview occupies the flexible middle row of Manage Icons");
                        Check(!filePreviewGrid.Visible && previewGrid.Width >= previewRow.ClientSize.Width - previewGrid.Margin.Horizontal - 1,
                            "The app preview uses the whole row while the original file icons are chosen");
                        Size previousSize = form.Size; int previousIconSize = slider.Value;
                        try {
                            foreach (Size windowSize in new[] { new Size(790, 570), new Size(900, 690), new Size(900, 900) }) foreach (int iconSize in new[] { 24, 128, 184 }) {
                                form.Size = windowSize; slider.Value = iconSize; settingsScroll.AutoScrollPosition = Point.Empty;
                                form.PerformLayout(); settingsContent.PerformLayout(); Application.DoEvents();
                                string layoutProblem = SettingsLayoutProblem(settingsContent);
                                Check(layoutProblem == null && settingsContent.Width <= settingsScroll.ClientSize.Width && !settingsScroll.HorizontalScroll.Visible && previewGrid.Height >= ((IconGridView)previewGrid).GridCellSize.Height,
                                    "Manage Icons fits its controls and at least one complete icon row at " + windowSize.Width + "x" + windowSize.Height + ", " + iconSize + "-pixel icons" + (layoutProblem == null ? "" : ": " + layoutProblem));
                            }
                            slider.Value = 64; form.Size = new Size(900, 690); form.PerformLayout(); Application.DoEvents();
                            int compactPreview = previewGrid.Height;
                            form.Size = new Size(900, 900); form.PerformLayout(); Application.DoEvents();
                            Check(previewGrid.Height >= compactPreview + 190,
                                "Increasing window height gives the pack preview additional visible rows instead of adding empty space");
                        }
                        finally { form.Size = previousSize; slider.Value = previousIconSize; settingsScroll.AutoScrollPosition = Point.Empty; form.PerformLayout(); }
                        ContextMenuStrip packMenu = (ContextMenuStrip)part("packMenu"), trayCommands = TrayMenu(form);
                        typeof(LauncherForm).GetMethod("BuildPackMenu", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, new object[] { false });
                        ToolStripItem[] manageItems = packMenu.Items.Cast<ToolStripItem>().ToArray(); ToolStripMenuItem importItem = (ToolStripMenuItem)manageItems.Last();
                        Check(manageItems.Select(item => item is ToolStripSeparator ? "-" : item.Text).SequenceEqual(new[] { "Customize...", "Restore app defaults...", "Remove pack...", "-", "New pack...", "Import..." }) && manageItems.All(item => item.Enabled)
                            && importItem.DropDownItems.Cast<ToolStripItem>().Select(item => item.Text).SequenceEqual(new[] { "From ZIP...", "From folder..." }),
                            "A published pack's menu offers to customize it, to go back to the original icons while a pack is in use, and to remove it, then a new pack and importing, and leaves out what only personal packs have");
                        Check(!trayCommands.Items.OfType<ToolStripMenuItem>().Any(item => item.Text == "Pack actions") && !manageItems.Any(item => item.Text == "Restore built-in packs"),
                            "What can be done with a pack is in its list's own menu and not in the tray menu, and bringing removed packs back is in Settings alone");
                        ThemeEntry beforeCustomize = (ThemeEntry)themePicker.SelectedItem;
                        SavedSize(form, preferencesPath); byte[] beforeCustomizePreferences = File.ReadAllBytes(preferencesPath);
                        string[] beforeCustomizeThemes = themePicker.Items.Cast<ThemeEntry>().Select(theme => theme.Id).ToArray();
                        PackLibrary fixtureLibrary = (PackLibrary)typeof(LauncherForm).GetField("library", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        Func<string[]> libraryFiles = () => Directory.Exists(fixtureLibrary.Root) ? Directory.GetFileSystemEntries(fixtureLibrary.Root, "*", SearchOption.AllDirectories).OrderBy(path => path).ToArray() : new string[0];
                        string[] beforeCustomizeFiles = libraryFiles();
                        string libraryManifest = Path.Combine(fixtureLibrary.Root, "library.json");
                        Func<string> manifestBytes = () => File.Exists(libraryManifest) ? Convert.ToBase64String(File.ReadAllBytes(libraryManifest)) : null;
                        string beforeCustomizeManifest = manifestBytes();
                        bool customizeSeen = false, customizeTrayDisabled = false, customizeHasBasis = false;
                        Exception customizeFailure = null;
                        DateTime customizeDeadline = DateTime.UtcNow.AddSeconds(10);
                        using (System.Windows.Forms.Timer closeCustomize = new System.Windows.Forms.Timer { Interval = 25 }) {
                            closeCustomize.Tick += delegate {
                                if (DateTime.UtcNow > customizeDeadline) {
                                    customizeFailure = new Exception("Customize did not open the pack editor within ten seconds.");
                                    foreach (Form dialog in form.OwnedForms) { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); }
                                    closeCustomize.Stop(); return;
                                }
                                PackEditor editor = form.OwnedForms.OfType<PackEditor>().FirstOrDefault();
                                if (editor == null) return;
                                customizeSeen = true;
                                customizeTrayDisabled = TrayMenu(form).Items.OfType<ToolStripMenuItem>()
                                    .Where(item => item.Text == "Manage Icons..." || item.Text == "Settings..." || item.Text == "Exit BetterIcon").Count(item => !item.Enabled) == 3;
                                customizeHasBasis = Descendants(editor).OfType<TextBox>().Single(box => box.AccessibleName == "Pack name").Text == beforeCustomize.Name + " custom";
                                closeCustomize.Stop(); ((Button)editor.CancelButton).PerformClick();
                            };
                            closeCustomize.Start();
                            manageItems.Single(item => item.Text == "Customize...").PerformClick();
                            closeCustomize.Stop();
                        }
                        if (customizeFailure != null) throw customizeFailure;
                        trayCommands = TrayMenu(form);
                        Check(customizeSeen && customizeHasBasis, "Customize opens the existing editor with the selected pack as its basis");
                        Check(customizeTrayDisabled && trayCommands.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Exit BetterIcon").Enabled, "The pack editor pauses the tray menu's commands and restores them after cancellation");
                        Check(((ThemeEntry)themePicker.SelectedItem).Id == beforeCustomize.Id && themePicker.Items.Cast<ThemeEntry>().Select(theme => theme.Id).SequenceEqual(beforeCustomizeThemes)
                            && File.ReadAllBytes(preferencesPath).SequenceEqual(beforeCustomizePreferences) && libraryFiles().SequenceEqual(beforeCustomizeFiles) && manifestBytes() == beforeCustomizeManifest,
                            "Canceling customization preserves pack selection, library files and preferences without creating a pack");
                        pages.SelectedIndex = 0;
                        PropertyInfo canFilter = typeof(LauncherForm).GetProperty("CanFilter", BindingFlags.Instance | BindingFlags.NonPublic);
                        ContextMenuStrip brandingMenu = (ContextMenuStrip)typeof(LauncherForm).GetField("appIconMenu", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                        foreach (ContextMenuStrip menu in new[] { packMenu, brandingMenu }) {
                            try {
                                menu.Show(list, new Point(8, 8)); if (menu == packMenu) importItem.ShowDropDown();
                                bool filteringBlocked = !(bool)canFilter.GetValue(form, null);
                                type("zzz");
                                Check(menu.Visible && filteringBlocked && list.Items.Count == 3, (menu == packMenu ? "Pack" : "App icon") + " menu keeps keyboard input out of launcher filtering");
                            }
                            finally { menu.Close(); }
                        }
                        pages.SelectedIndex = 1;
                        themePicker.DroppedDown = true;
                        KeyPressEventArgs dropdownKey = new KeyPressEventArgs('p'); character.Invoke(form, new object[] { dropdownKey });
                        Check(!dropdownKey.Handled && list.Items.Count == 3, "An open theme dropdown keeps its own typing behavior");
                        themePicker.DroppedDown = false;
                        // A tray click during the preceding DoEvents layout checks can hide
                        // the fixture. Establish this keyboard test's own starting state.
                        form.ShowManager(); pages.SelectedIndex = 1;
                        key(Keys.Escape); Check(pages.SelectedIndex == 0 && form.Visible, "Escape from Settings returns to the launcher");
                        form.Enabled = false; type("p"); form.Enabled = true;
                        Check(list.Items.Count == 3, "Modal dialog input cannot alter the app filter");
                        type("pho"); key(Keys.Control | Keys.Back);
                        Check(list.Items.Count == 3 && list.SelectedItems.Count == 0, "Ctrl+Backspace clears the entire filter and selection");
                        key(Keys.Escape); Check(!form.Visible, "Escape with no filter closes the popup");
                        form.ShowManager();
                        bool hotkeyDialogSeen = false, hotkeyTrayDisabled = false; string hotkeyWords = null;
                        using (System.Windows.Forms.Timer closeHotkey = new System.Windows.Forms.Timer { Interval = 25 }) {
                            closeHotkey.Tick += delegate {
                                HotkeySettingsDialog dialog = form.OwnedForms.OfType<HotkeySettingsDialog>().FirstOrDefault();
                                if (dialog == null) return;
                                hotkeyDialogSeen = true; hotkeyTrayDisabled = !trayCommands.Enabled;
                                hotkeyWords = dialog.Text + " | " + String.Join(" | ", Descendants(dialog).Where(child => child.Text.Length > 0 && !(child is ComboBox) && child != dialog).Select(child => child.Text)) + " | " + (ShortcutScopeTests.Trouble(dialog) ?? "whole");
                                dialog.DialogResult = DialogResult.Cancel; dialog.Close();
                            };
                            closeHotkey.Start();
                            SettingsPage.Open(form);
                            SettingsPage.Find(form, "LauncherShortcutSetting").PerformClick();
                            closeHotkey.Stop();
                            SettingsPage.Close(form);
                        }
                        Check(hotkeyDialogSeen, "Change on the Settings page opens the existing configuration and disable dialog");
                        Check(hotkeyWords == "Launcher shortcut | Open the Launcher with a shortcut | Ctrl | Alt | Shift | Key | Off | Cancel | Save | whole", "That dialog speaks of the Launcher shortcut, as the Settings page does, and is whole (" + hotkeyWords + ")");
                        Check(hotkeyTrayDisabled && trayCommands.Enabled, "The hotkey dialog pauses tray commands and restores them after cancellation");
                        MethodInfo saveHotkey = typeof(LauncherForm).GetMethod("SaveHotkey", BindingFlags.Instance | BindingFlags.NonPublic);
                        string themeBefore = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Theme;
                        using (System.Windows.Forms.Timer editShortcut = new System.Windows.Forms.Timer { Interval = 25 }) {
                            editShortcut.Tick += delegate {
                                HotkeySettingsDialog dialog = form.OwnedForms.OfType<HotkeySettingsDialog>().FirstOrDefault();
                                if (dialog == null) return;
                                editShortcut.Stop();
                                Descendants(dialog).OfType<CheckBox>().Single(box => box.Text == "Open the Launcher with a shortcut").Checked = true;
                                ComboBox keys = Descendants(dialog).OfType<ComboBox>().Single();
                                keys.SelectedIndex = keys.FindStringExact(HotkeySettings.KeyName(second.Key));
                                ((Button)dialog.AcceptButton).PerformClick();
                                if (dialog.Visible) dialog.Close();
                            };
                            editShortcut.Start();
                            Check(shortcutLink.Focus(), "The Launcher shortcut can receive keyboard focus");
                            Message enter = Message.Create(shortcutLink.Handle, 0x0100, new IntPtr((int)Keys.Enter), IntPtr.Zero);
                            if (!shortcutLink.PreProcessMessage(ref enter)) SendMessage(enter.HWnd, enter.Msg, enter.WParam, enter.LParam);
                        }
                        Check(pages.SelectedTab == launcherPage && shortcutLink.Text.EndsWith(second.ToString()),
                            "The launcher footer opens the real shortcut editor and shows the saved combination immediately");
                        Preferences saved = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                        Check(saved.Hotkey.Key == second.Key && saved.Hotkey.Enabled && saved.Theme == themeBefore && saved.Scope == "CurrentUser" && saved.IconSize == 80, "Custom hotkey persists without changing theme, scope, or icon size");
                        using (FileStream locked = File.Open(preferencesPath, FileMode.Open, FileAccess.Read, FileShare.None)) {
                            string saveError = (string)saveHotkey.Invoke(form, new object[] { first });
                            GlobalHotkey active = (GlobalHotkey)typeof(LauncherForm).GetField("hotkey", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                            Check(saveError != null && active.Current.Key == second.Key && shortcutLink.Text.EndsWith(second.ToString()), "A settings write failure restores the previous working shortcut and its footer text");
                        }
                        HotkeySettings off = second.Copy(); off.Enabled = false;
                        Check(saveHotkey.Invoke(form, new object[] { off }) == null && !json.Deserialize<Preferences>(File.ReadAllText(preferencesPath)).Hotkey.Enabled &&
                            shortcutLink.Text.EndsWith("Off") && shortcutLink.Enabled, "Disabling the shortcut persists and leaves its footer available for editing");
                        CheckDefaultAndIndividualRestore(form, root, preferencesPath, json);
                        CheckAppIconEditing(form, root, preferencesPath, json);
                        CheckLargeArtwork(form, root, preferencesPath, json);
                        CheckIconSizeEditing(form, preferencesPath, json);
                        CheckIconSizeEscape(form, preferencesPath, json);
                        CheckExistingLauncherDefault(form, root, json);
                        AppearanceTests.Run(form, preferencesPath, args[1], Check);
                        LoadingTests.Run(form, preferencesPath, Check);
                        CheckAppNames(form, preferencesPath, json);
                        SettingsTests.Run(form, preferencesPath, Check);
                        LauncherChoiceTests.Run(form, preferencesPath, Check);
                        stop.Set(); // Exercise normal shutdown through the same message loop.
                    }
                    catch (Exception error) { eventFailure = error; timer.Stop(); context.ExitThread(); }
                };
                timer.Start(); Application.Run(context);
                if (eventFailure != null) throw eventFailure;
            }
            using (GlobalHotkey occupied = new GlobalHotkey(delegate { })) {
                Check(occupied.TrySet(first, out hotkeyError), "The restart fixture reserves the saved shortcut before opening the launcher");
                Preferences restart = json.Deserialize<Preferences>(File.ReadAllText(preferencesPath));
                restart.Hotkey = first; File.WriteAllText(preferencesPath, json.Serialize(restart));
                CheckLargeStartup(root, args[1], first);
            }
            Ended("launcher", launcherStarted);
            }
            Group("context", () => CheckContextRestore(root, args[1], json));
            Group("devbuilds", () => {
                DevBuildTests.Run(root, args[1], json, Check);
                Check(!File.Exists(Path.Combine(root, "state", StartupCatalog.FileName)), "A fixture that does not ask for it keeps no apps and packs for its next start");
                LauncherIconTests.Own(root, Check); LauncherIconTests.Run(root, args[1], json, Check);
            });
            Group("startup", () => { StartupTests.Run(root, args[1], json, Check); StartupTests.Workers(root, args[1], json, Check); StartupTests.Held(root, args[1], json, Check); });
            Group("scopes", () => {
                ShortcutScopeTests.Run(root, args[1], json, Check);
                ShortcutScopeTests.SharedShortcuts(root, args[1], json, Check);
                ShortcutScopeTests.DamagedRecords(root, args[1], json, Check);
                ShortcutScopeTests.Originals(root, args[1], json, Check);
                ShortcutScopeTests.Away(root, args[1], json, Check);
                ShortcutScopeTests.Workers(root, args[1], json, Check);
                ShortcutScopeTests.OneReader(root, args[1], json, Check);
                ShortcutScopeTests.Held(root, args[1], json, Check);
                ReapplyTests.WithoutSwitch(root, Check);
            });
            Group("filetypes", () => { FileTypeTests.RunLists(root, Check); FileTypeTests.Run(root, args[1], json, Check); });
            Group("reapply", () => { ReapplyTests.Run(root, args[1], json, Check); ReapplyTests.Quiet(root, args[1], json, Check); });
            Group("login", () => LoginItemTests.Run(root, args[1], json, Check));
            Group("reapplyfix", () => ReapplyFixTests.Run(root, args[1], json, Check));
            Group("webp", () => WebPTests.Run(root, args[1], json, Check));
            Group("updates", () => AppUpdateTests.Run(root, args[1], Check));
            Group("eye", () => { LauncherEyeTests.Run(root, args[1], Check); LauncherEyeTests.Keyboard(root, args[1], Check); LauncherEyeTests.Typing(root, args[1], Check); LauncherEyeTests.Results(root, args[1], Check); LauncherEyeTests.Renaming(root, args[1], Check); LauncherEyeTests.Switching(root, args[1], Check); });
            Group("packlist", () => { DownloadTests.Run(root, args[1], Check); PackListTests.Run(root, args[1], Check); PackListTests.Words(Check); ManageIconsTests.Run(root, args[1], Check); });
            Group("packmenu", () => PackMenuTests.Run(root, args[1], Check));
            Group("saved", () => SavedDataTests.Run(root, args[1], Check));
            Group("foot", () => FootTests.Run(root, args[1], Check));
            Group("speed", () => SpeedTests.Run(root, args[1], Check));
            Group("queue", () => QueueTests.Run(root, args[1], Check));
            Group("beyond", () => { BeyondTests.Run(root, args[1], Check); BeyondTests.Twins(root, args[1], Check); BeyondTests.Earlier(root, args[1], Check); BeyondTests.Moved(root, args[1], Check); BeyondTests.Places(root, args[1], Check); BeyondTests.Network(root, args[1], Check); BeyondTests.Later(root, args[1], Check); BeyondTests.Made(root, args[1], Check); BeyondTests.Lists(root, args[1], Check); BeyondTests.Store(root, args[1], Check); BeyondTests.Permission(root, args[1], Check); BeyondTests.Foot(root, args[1], Check); });
        }
        catch (Exception error) { failure = error.ToString(); Console.Error.WriteLine(failure); }
        finally { File.WriteAllText(Path.Combine(root, "results.json"), new JavaScriptSerializer().Serialize(new { Passed = failure == null, Error = failure, Checks = checks, Groups = groups, Chosen = chosen, ArtifactDirectory = root })); }
        return failure == null ? 0 : 1;
    }
}
