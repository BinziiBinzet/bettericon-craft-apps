using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BetterIcon.Tray
{
    public sealed partial class LauncherForm
    {
        // ---- The Settings page ---------------------------------------------------------------------------------------
        // What the tray menu used to hold beyond opening, launching and leaving, sorted into sections. The page takes the
        // place of the two tabs in the same window, at the size of Manage Icons, whose page lies under it. Back, or Escape,
        // returns to the tab it was opened from. A row is offered only while it applies, as its menu item was, and a
        // section with no row on offer is hidden.
        public static class SettingsTexts
        {
            public const string Title = "Settings", MenuItem = "Settings...", Back = "Back", BackTip = "Go back to the tab you came from. Escape does the same.";
            public const string Help = "Help", HelpTip = "Open the BetterIcon guide in your browser: changing icons, making packs, settings and more.";
            public const string HelpPage = "https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md";
            public const string LinkTip = "Open at login, the Launcher shortcut, updates, looking for new apps and packs, and more.";
            public const string General = "General", Launcher = "Launcher", Apps = "Apps and icon packs", Shared = "Shared shortcuts", Downloads = "Downloads";
            public const string Login = "Open at login", LoginTip = "Start BetterIcon in the tray when you sign in to Windows.";
            public const string Hotkey = "Launcher shortcut", HotkeyButton = "Change...", HotkeyTip = "Change the keyboard shortcut that opens the Launcher.";
            public const string HotkeyOff = "Off", HotkeyTaken = "{0} is not available: another app may hold it.";
            public const string DevBuildsHint = "The nightly versions that ArtCraft Launcher installed, among your apps.", DevBuildsTip = "Show the developer builds that ArtCraft Launcher installed among your apps, in the Launcher and in the tray menu's launch list.";
            public const string DevTagHint = "A small dev tag at the corner of their icons in the Launcher.", DevTagTip = "Mark developer builds in the Launcher with a small dev tag on their icons.";
            public const string AppOrder = "App order", OrderHint = "You arranged the apps yourself.", OrderButton = "Reset", OrderTip = "Put the Launcher's apps back in their usual order.";
            public const string Look = "Look for new apps and packs", LookButton = "Look now", LookTip = "Looks at once for installed apps, for new icon packs and for updates to the packs you have.";
            public const string LookHint = "{0} and {1}. BetterIcon also looks by itself.", Looking = "Looking for your apps and packs...", LookingNow = "Looking...", OneApp = "1 app", ManyApps = "{0} apps", OnePack = "1 pack", ManyPacks = "{0} packs";
            public const string Removed = "Removed packs", RemovedOne = "1 pack you took off the lists.", RemovedMany = "{0} packs you took off the lists.";
            public const string RemovedButton = "Show again", RemovedTip = "Bring back the published packs you took off the lists.", BackOne = "1 pack is back on the lists.", BackMany = "{0} packs are back on the lists.";
            public const string AutomaticHint = "After app updates, without asking each time.", AutomaticTip = "Give shared shortcuts your icons again after an app update, without asking each time. On this PC Windows gives permission without asking.";
            public const string SharedOne = "1 shared shortcut waits for your icons", SharedMany = "{0} shared shortcuts wait for your icons", SharedButton = "Apply...", SharedHint = "Windows asks for permission.";
            public const string WebP = "WebP support", WebPHint = "Some icons are drawn in WebP, which this PC cannot read yet.", WebPButton = "Install...";
            public const string Setup = "Chosen in Setup", SetupHint = "Some of what you chose in Setup is still to download.", SetupButton = "Download";
            // What assistive technology calls the buttons whose own word says too little, as the page of the Mac and Linux does.
            public const string HotkeyName = "Change the Launcher shortcut", OrderName = "Reset the app order", RemovedName = "Show the removed packs again";
            public const string SharedName = "Apply your icons to shared shortcuts", WebPName = "Install WebP support", SetupName = "Download what you chose in Setup";
        }
        sealed class SettingRow { public SettingsGroup Section; public TableLayoutPanel Panel; public Label Title, Hint; public Control Control; public string Tip; public bool Offered = true; }
        readonly TableLayoutPanel appSettingsView = new TableLayoutPanel(), appSettingsContent = new TableLayoutPanel();
        readonly Panel appSettingsScroll = new Panel();
        readonly Button appSettingsBack = new Button();
        readonly StatusLabel appSettingsStatus = new StatusLabel();
        readonly Button launcherSettings = new Button(), manageSettings = new Button();
        // Help, beside each gear and at the right of the Settings page's foot: the guide on GitHub.
        readonly Button launcherHelp = new Button(), manageHelp = new Button(), settingsHelp = new Button();
        // For the checks: the page a test copy would have opened in the browser.
        string pageOpened;
        readonly LinkLabel appSettingsVersion = new LinkLabel();
        readonly ToggleSwitch loginSwitch = new ToggleSwitch(), openAppsSwitch = new ToggleSwitch(), devBuildsSwitch = new ToggleSwitch(), devTagSwitch = new ToggleSwitch(), autoSharedSwitch = new ToggleSwitch();
        readonly Button resetOrderSetting = new Button();
        readonly Button hotkeySetting = new Button(), lookAgainSetting = new Button(), removedPacksSetting = new Button(),
            sharedShortcutsSetting = new Button(), webpSetting = new Button(), setupDownloadsSetting = new Button();
        // How many published packs the user took off the lists, of those the lists can show (ListedPacks).
        int removedPacks;
        readonly Dictionary<string, SettingRow> appSettingsRows = new Dictionary<string, SettingRow>(StringComparer.Ordinal);
        // The tab Back returns to. Null while the page is closed.
        TabPage appSettingsReturn;
        bool AppSettingsOpen { get { return appSettingsReturn != null; } }
        bool appSettingsBuilt;
        // While the page is being built: its tables, each of which is laid out once at the end.
        List<Control> appSettingsPending;
        T Pending<T>(T table) where T : Control { table.SuspendLayout(); appSettingsPending.Add(table); return table; }

        SettingsGroup AppSettingsSection(string name, string title)
        {
            SettingsGroup section = Pending(SettingsTable(new SettingsGroup(), 1)); section.Name = name; section.BackColor = Color.White;
            section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            section.Padding = new Padding(24, 14, 24, 2); section.Margin = new Padding(0, 0, 0, 14);
            SettingsRow(section, new Label { Text = title, AutoSize = true, UseMnemonic = false, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 12) });
            SettingsRow(appSettingsContent, section);
            return section;
        }
        // One setting: what it is and one short line about it on the left, its switch or button on the right. What takes more
        // words is in the tooltip. beside: a button of its own before a switch. line: the label for the line, where it is a
        // link as well.
        void AddSetting(SettingsGroup section, string name, string title, string hint, string tip, Control control, Button beside = null, LinkLabel line = null)
        {
            int columns = beside == null ? 2 : 3;
            TableLayoutPanel panel = Pending(SettingsTable(columns)); panel.Name = name; panel.Margin = new Padding(0, 0, 0, 14);
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); for (int column = 1; column < columns; column++) panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.RowCount = 2; panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label titleLabel = new Label { Text = title, AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 0, 2) };
            Label hintLabel = line ?? new Label(); hintLabel.AutoSize = true; hintLabel.Dock = DockStyle.Fill; hintLabel.UseMnemonic = false; hintLabel.Tag = "SecondaryText"; hintLabel.Margin = Padding.Empty;
            panel.Controls.Add(titleLabel, 0, 0); panel.Controls.Add(hintLabel, 0, 1);
            if (beside != null) { beside.Anchor = AnchorStyles.Right; panel.Controls.Add(beside, 1, 0); panel.SetRowSpan(beside, 2); }
            control.Anchor = AnchorStyles.Right; if (control is ToggleSwitch) control.AccessibleName = title;
            panel.Controls.Add(control, columns - 1, 0); panel.SetRowSpan(control, 2);
            foreach (Control part in new[] { panel, titleLabel, control }) appearanceTips.SetToolTip(part, tip);
            if (line == null) appearanceTips.SetToolTip(hintLabel, tip);
            SettingsRow(section, panel);
            appSettingsRows[name] = new SettingRow { Section = section, Panel = panel, Title = titleLabel, Hint = hintLabel, Control = control, Tip = tip };
            DescribeSetting(name, null, hint);
        }
        // spoken: what assistive technology calls it, where its text is not enough.
        static Button SettingButton(Button button, string name, string text, string spoken = null)
        {
            button.Name = name; button.Text = text; button.UseMnemonic = false; button.AccessibleName = spoken;
            button.AutoSize = true; button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(110, 32); button.Padding = new Padding(10, 3, 10, 3); button.Margin = new Padding(12, 0, 0, 0);
            return button;
        }
        void BuildAppSettings()
        {
            appSettingsPending = new List<Control>();
            Pending(appSettingsView); Pending(appSettingsScroll); Pending(appSettingsContent);
            appSettingsView.Name = "AppSettingsView"; appSettingsView.Dock = DockStyle.Fill; appSettingsView.Margin = Padding.Empty; appSettingsView.Visible = false;
            appSettingsView.ColumnCount = 1; appSettingsView.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            appSettingsView.RowCount = 3;
            appSettingsView.RowStyles.Add(new RowStyle(SizeType.AutoSize)); appSettingsView.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); appSettingsView.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // The window's corners are round: the header and the footer keep clear of them.
            TableLayoutPanel header = Pending(SettingsTable(2)); header.Name = "AppSettingsHeader"; header.Padding = new Padding(28, 18, 28, 8);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            appSettingsBack.Name = "AppSettingsBack"; appSettingsBack.Text = "\u2190  " + SettingsTexts.Back; appSettingsBack.UseMnemonic = false;
            appSettingsBack.AutoSize = true; appSettingsBack.AutoSizeMode = AutoSizeMode.GrowAndShrink; appSettingsBack.MinimumSize = new Size(0, 32);
            appSettingsBack.Padding = new Padding(10, 3, 10, 3); appSettingsBack.Margin = new Padding(0, 0, 16, 0); appSettingsBack.Anchor = AnchorStyles.Left;
            appSettingsBack.AccessibleName = SettingsTexts.Back; appSettingsBack.AccessibleDescription = SettingsTexts.BackTip;
            appearanceTips.SetToolTip(appSettingsBack, SettingsTexts.BackTip);
            appSettingsBack.Click += delegate { CloseAppSettings(); };
            Label title = new Label { Name = "AppSettingsTitle", Text = SettingsTexts.Title, AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left,
                Font = new Font(Font.FontFamily, Font.Size + 3F, FontStyle.Bold), Margin = Padding.Empty };
            header.Controls.Add(appSettingsBack, 0, 0); header.Controls.Add(title, 1, 0);
            appSettingsView.Controls.Add(header, 0, 0);

            appSettingsScroll.Name = "AppSettingsScroll"; appSettingsScroll.Dock = DockStyle.Fill; appSettingsScroll.AutoScroll = true; appSettingsScroll.Margin = Padding.Empty;
            appSettingsContent.Name = "AppSettingsContent"; appSettingsContent.Dock = DockStyle.Top; appSettingsContent.AutoSize = true; appSettingsContent.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            appSettingsContent.ColumnCount = 1; appSettingsContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            appSettingsContent.Padding = new Padding(24, 8, 24, 8); appSettingsContent.Margin = Padding.Empty;
            appSettingsScroll.Controls.Add(appSettingsContent); appSettingsView.Controls.Add(appSettingsScroll, 0, 1);

            SettingsGroup general = AppSettingsSection("GeneralSettingsSection", SettingsTexts.General);
            loginSwitch.Name = "OpenAtLoginSwitch";
            AddSetting(general, "OpenAtLoginSetting", SettingsTexts.Login, "", SettingsTexts.LoginTip, loginSwitch);
            AddSetting(general, "LauncherShortcutSetting", SettingsTexts.Hotkey, SettingsTexts.HotkeyOff, SettingsTexts.HotkeyTip, SettingButton(hotkeySetting, "LauncherShortcutButton", SettingsTexts.HotkeyButton, SettingsTexts.HotkeyName));
            loginSwitch.Click += delegate { if (!busy) ToggleOpenAtLogin(); };
            hotkeySetting.Click += delegate { ChangeHotkey(); };
            updateSwitch.Name = "CheckForUpdatesSwitch";
            AddSetting(general, "CheckForUpdatesSetting", UpdateTexts.Setting, "", UpdateTexts.SettingTip, updateSwitch, SettingButton(updateSetting, "UpdateButton", UpdateTexts.CheckNowButton));
            updateSwitch.Click += delegate { if (!busy) ToggleUpdateChecks(); };
            updateSetting.Click += delegate { if (UpdateReady) OpenUpdate(); else CheckNow(); };

            SettingsGroup launcher = AppSettingsSection("LauncherSettingsSection", SettingsTexts.Launcher);
            openAppsSwitch.Name = "SwitchToOpenSwitch"; devBuildsSwitch.Name = "DeveloperBuildsSwitch"; devTagSwitch.Name = "DevTagSwitch";
            AddSetting(launcher, "SwitchToOpenSetting", SwitchTexts.Setting, SwitchTexts.SettingHint, SwitchTexts.SettingTip, openAppsSwitch);
            AddSetting(launcher, "DeveloperBuildsSetting", DevBuildsItem, SettingsTexts.DevBuildsHint, SettingsTexts.DevBuildsTip, devBuildsSwitch);
            AddSetting(launcher, "DevTagSetting", DevTagItem, SettingsTexts.DevTagHint, SettingsTexts.DevTagTip, devTagSwitch);
            openAppsSwitch.Click += delegate { if (!busy) ToggleSwitchToOpen(); };
            devBuildsSwitch.Click += delegate { if (!busy) ToggleDeveloperBuilds(); };
            devTagSwitch.Click += delegate { if (!busy && preferences.ShowDeveloperBuilds) ToggleDevTag(); };
            AddSetting(launcher, "AppOrderSetting", SettingsTexts.AppOrder, SettingsTexts.OrderHint, SettingsTexts.OrderTip, SettingButton(resetOrderSetting, "ResetAppOrderButton", SettingsTexts.OrderButton, SettingsTexts.OrderName));
            resetOrderSetting.Click += delegate { ResetAppOrder(); };

            SettingsGroup packs = AppSettingsSection("AppsAndPacksSettingsSection", SettingsTexts.Apps);
            AddSetting(packs, "LookAgainSetting", SettingsTexts.Look, SettingsTexts.Looking, SettingsTexts.LookTip, SettingButton(lookAgainSetting, "LookAgainButton", SettingsTexts.LookButton, SettingsTexts.Look));
            AddSetting(packs, "RemovedPacksSetting", SettingsTexts.Removed, SettingsTexts.RemovedOne, SettingsTexts.RemovedTip, SettingButton(removedPacksSetting, "RemovedPacksButton", SettingsTexts.RemovedButton, SettingsTexts.RemovedName));
            lookAgainSetting.Click += async delegate { await LookAgain(); };
            removedPacksSetting.Click += async delegate {
                if (!await IconsDone() || busy || removedPacks == 0) return;
                // The lists are on Manage Icons, under this page: the status line says what came back.
                try { int back = removedPacks; library.RestoreBundled(); ReloadLibrary(null); status.Text = back == 1 ? SettingsTexts.BackOne : String.Format(SettingsTexts.BackMany, back); }
                catch (Exception error) { Report(error); }
            };
            BuildBeyondSettings(packs);

            SettingsGroup shared = AppSettingsSection("SharedShortcutsSettingsSection", SettingsTexts.Shared);
            autoSharedSwitch.Name = "AutomaticSharedSwitch";
            AddSetting(shared, "AutomaticSharedSetting", ReapplyTexts.Automatic, SettingsTexts.AutomaticHint, SettingsTexts.AutomaticTip, autoSharedSwitch);
            AddSetting(shared, "SharedShortcutsSetting", SettingsTexts.SharedOne, SettingsTexts.SharedHint, SharedTip, SettingButton(sharedShortcutsSetting, "SharedShortcutsButton", SettingsTexts.SharedButton, SettingsTexts.SharedName));
            autoSharedSwitch.Click += delegate { if (!busy) ToggleAutomaticShared(); };
            sharedShortcutsSetting.Click += async delegate { await ReapplySharedIcons(false); };

            SettingsGroup downloads = AppSettingsSection("DownloadsSettingsSection", SettingsTexts.Downloads);
            AddSetting(downloads, "WebPSupportSetting", SettingsTexts.WebP, SettingsTexts.WebPHint, DownloadTexts.WebPActionTip, SettingButton(webpSetting, "WebPSupportButton", SettingsTexts.WebPButton, SettingsTexts.WebPName));
            AddSetting(downloads, "SetupDownloadsSetting", SettingsTexts.Setup, SettingsTexts.SetupHint, DownloadTexts.SetupRetryTip, SettingButton(setupDownloadsSetting, "SetupDownloadsButton", SettingsTexts.SetupButton, SettingsTexts.SetupName));
            // Both go on in Manage Icons, as from the tray menu before: its status line names what loads again, and a download
            // from Setup shows its progress there with Stop beside it.
            webpSetting.Click += async delegate { ShowSettings(); await InstallWebPSupport(false); };
            setupDownloadsSetting.Click += async delegate { ShowSettings(); await ProcessSetupDownloads(true); };

            // The status line of Manage Icons, which this page covers, is repeated here.
            TableLayoutPanel footer = Pending(SettingsTable(4)); footer.Name = "AppSettingsFooter"; footer.Padding = new Padding(28, 6, 28, 12);
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            appSettingsStatus.Name = "AppSettingsStatus"; appSettingsStatus.AutoSize = false; appSettingsStatus.Height = Font.Height + 10; appSettingsStatus.Dock = DockStyle.Fill;
            appSettingsStatus.AutoEllipsis = true; appSettingsStatus.TextAlign = ContentAlignment.MiddleLeft;
            appSettingsStatus.Margin = new Padding(0, 0, 12, 0); appSettingsStatus.Text = status.Text;
            status.TextChanged += delegate { appSettingsStatus.Text = status.Text; };
            appSettingsVersion.Name = "AppSettingsVersion"; appSettingsVersion.Text = fullVersion;
            ConfigureFooterLink(appSettingsVersion, "Open the BetterIcon project on GitHub.");
            appSettingsVersion.Anchor = AnchorStyles.Right; appSettingsVersion.Margin = Padding.Empty;
            appSettingsVersion.LinkClicked += delegate {
                try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo((string)appVersion.Links[0].LinkData) { UseShellExecute = true })) { } }
                catch (System.ComponentModel.Win32Exception error) { Report(error); }
            };
            settingsUpdateNote.Anchor = AnchorStyles.Right; settingsUpdateNote.Margin = new Padding(12, 0, 0, 0);
            footer.Controls.Add(appSettingsStatus, 0, 0); footer.Controls.Add(appSettingsVersion, 1, 0); footer.Controls.Add(settingsUpdateNote, 2, 0);
            // Help at the right, where the tabs have their gear.
            settingsHelp.Anchor = AnchorStyles.Right; settingsHelp.Margin = new Padding(12, 0, 0, 0); footer.Controls.Add(settingsHelp, 3, 0);
            appSettingsView.Controls.Add(footer, 0, 2); WorkAlong(footer);

            // Each table is laid out once, the inner ones first.
            for (int index = appSettingsPending.Count - 1; index >= 0; index--) appSettingsPending[index].ResumeLayout(true);
            appSettingsPending = null;
            // Right in front of the tabs, and behind the loading bar that lies over them.
            Controls.Add(appSettingsView); Controls.SetChildIndex(appSettingsView, Controls.GetChildIndex(pages));
            FitVersions();
            if (appearancePalette != null) AppAppearance.Apply(appSettingsView, appearancePalette);
        }
        // The buttons that open the page, at the lower right of each tab: a gear drawn like the theme glyphs beside it.
        void BuildSettingsLinks()
        {
            foreach (Button button in new[] { launcherSettings, manageSettings }) {
                button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
                button.ImageAlign = ContentAlignment.MiddleCenter; button.Text = ""; button.UseMnemonic = false;
                button.Padding = Padding.Empty;
                button.AccessibleName = SettingsTexts.Title; button.AccessibleDescription = SettingsTexts.LinkTip;
                appearanceTips.SetToolTip(button, SettingsTexts.Title + ": " + SettingsTexts.LinkTip);
                button.Click += delegate { ShowAppSettings(); };
            }
            launcherSettings.Name = "LauncherSettingsButton"; manageSettings.Name = "ManageSettingsButton";
            manageSettings.Size = launcherSettings.Size = launcherEye.Size = new Size(44, 44);
            // Help: as large as the gears and drawn the same way. It opens the guide on GitHub.
            foreach (Button button in new[] { launcherHelp, manageHelp, settingsHelp }) {
                button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
                button.ImageAlign = ContentAlignment.MiddleCenter; button.Text = ""; button.UseMnemonic = false;
                button.Padding = Padding.Empty; button.Size = new Size(44, 44);
                button.AccessibleName = SettingsTexts.Help; button.AccessibleDescription = SettingsTexts.HelpTip;
                appearanceTips.SetToolTip(button, SettingsTexts.Help + ": " + SettingsTexts.HelpTip);
                button.Click += delegate { OpenPage(SettingsTexts.HelpPage); };
            }
            launcherHelp.Name = "LauncherHelpButton"; manageHelp.Name = "ManageHelpButton"; settingsHelp.Name = "SettingsHelpButton";
        }
        // The gears take the theme's text color. Both are as large as the glyphs beside the one in Manage Icons.
        void UpdateSettingsGlyphs()
        {
            if (appearancePalette == null) return;
            foreach (Button button in new[] { manageSettings, launcherSettings, manageHelp, launcherHelp, settingsHelp }) {
                Image old = button.Image;
                button.Image = button == manageSettings || button == launcherSettings ? AppSettingsGlyph(appearancePalette.Text, 32) : AppHelpGlyph(appearancePalette.Text, 32);
                if (old != null) old.Dispose();
            }
        }
        // The page is built when it is first opened or first asked about. Built with the window, it took about 0.2 s of
        // every start on the test PC, and 40 ms more to keep up to date until the window showed.
        void EnsureAppSettings()
        {
            if (appSettingsBuilt || IsDisposed || Disposing) return;
            appSettingsBuilt = true;
            // Its rows as they are now, before it is laid out on screen for the first time.
            BuildAppSettings(); RefreshAppSettings();
        }
        // From either tab's link, or from the tray menu.
        void ShowAppSettings()
        {
            if (busy || hotkey == null) return;
            if (DialogOpen) { ActivateDialog(); return; }
            if (AppSettingsOpen) { Activate(); return; }
            EnsureAppSettings();
            // The window takes the size of Manage Icons, whose page lies under this one. A hidden window opens at that
            // size at once, and Back then shows the Launcher, as Open BetterIcon does.
            TabPage from = Visible ? pages.SelectedTab : launcherPage; underSettings = true;
            // The tabs give the window its size and go. Nobody would see them painted at it.
            bool held = Visible && pages.IsHandleCreated && pages.Visible && !pagesHeld;
            if (held) { pagesHeld = true; SendTabMessage(pages.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); } // WM_SETREDRAW
            try {
                if (Visible) pages.SelectedTab = settingsPage;
                else {
                    Rectangle work = Screen.FromPoint(trayAnchor ?? Cursor.Position).WorkingArea;
                    ShowPopup(trayAnchor ?? new Point(work.Right, work.Bottom), false, false, settingsPage);
                }
                appSettingsReturn = from;
                appSettingsScroll.AutoScrollPosition = Point.Empty;
                appSettingsView.Visible = true;
            }
            finally { if (held) { pagesHeld = false; SendTabMessage(pages.Handle, 0x000B, new IntPtr(1), IntPtr.Zero); } }
            pages.Visible = false;
            // Once it is there: what is set to what it already is costs nothing then. It is painted after this.
            UpdateAppSettings();
            appSettingsBack.Focus();
            TraceFixture("Settings opened");
        }
        // back false leaves the tabs as they are: the window is hiding, or something else chooses the tab.
        void CloseAppSettings(bool back = true)
        {
            if (!AppSettingsOpen) return;
            TabPage tab = appSettingsReturn;
            appSettingsReturn = null; underSettings = false;
            pages.Visible = true; appSettingsView.Visible = false;
            if (!back) return;
            if (tab != null) pages.SelectedTab = tab;
            ReadyPage(pages.SelectedTab);
            if (pages.SelectedTab == launcherPage) apps.Focus(); else themes.Focus();
            TraceFixture("Settings closed");
        }
        void OfferSetting(string name, bool offered)
        {
            SettingRow row = appSettingsRows[name];
            row.Offered = offered; row.Panel.Visible = offered;
        }
        // A row's texts, also as assistive technology reads them from its switch or button, which says what its tooltip does
        // where the row has no line. Null leaves one as it is. Without a line the title stands in the middle of its row.
        void DescribeSetting(string name, string title, string hint)
        {
            SettingRow row = appSettingsRows[name];
            if (title != null && row.Title.Text != title) row.Title.Text = title;
            if (hint == null) return;
            int rows = hint.Length > 0 ? 1 : 2;
            if (row.Hint.Text != hint) row.Hint.Text = hint;
            row.Hint.Visible = rows == 1; row.Control.AccessibleDescription = rows == 1 ? hint : row.Tip;
            if (row.Panel.GetRowSpan(row.Title) != rows) row.Panel.SetRowSpan(row.Title, rows);
        }
        // For the checks: whether the page offers a row now. A hidden window reports every control as not visible.
        bool AppSettingOffered(string name)
        {
            EnsureAppSettings(); RefreshAppSettings();
            SettingRow row;
            return appSettingsRows.TryGetValue(name, out row) && row.Offered;
        }
        // The page follows what it shows while it is open: called with each change of the tray menu, which is whenever any of it
        // changes, and as it opens.
        void UpdateAppSettings() { if (AppSettingsOpen && !IsDisposed && !Disposing) RefreshAppSettings(); }
        void RefreshAppSettings()
        {
            bool idle = !busy, login = loginItem != null && loginItem.Available, atLogin = false;
            if (login) { try { atLogin = loginItem.IsEnabled(); } catch (Exception) { atLogin = false; } }
            SettingRow held = appSettingsRows.Values.FirstOrDefault(row => row.Panel.ContainsFocus);
            appSettingsView.SuspendLayout();
            try {
                OfferSetting("OpenAtLoginSetting", login);
                loginSwitch.Checked = atLogin; loginSwitch.Enabled = idle;
                bool registered = hotkey != null && hotkey.IsRegistered;
                DescribeSetting("LauncherShortcutSetting", null, !preferences.Hotkey.Enabled ? SettingsTexts.HotkeyOff
                    : registered ? preferences.Hotkey.ToString() : String.Format(SettingsTexts.HotkeyTaken, preferences.Hotkey));
                hotkeySetting.Enabled = idle && hotkey != null;
                DescribeUpdates(idle);

                openAppsSwitch.Checked = preferences.SwitchToOpen; openAppsSwitch.Enabled = idle;
                // Offered while a developer build is installed, as in the tray menu before.
                bool builds = developerBuilds.Length > 0;
                OfferSetting("DeveloperBuildsSetting", builds); OfferSetting("DevTagSetting", builds);
                devBuildsSwitch.Checked = preferences.ShowDeveloperBuilds; devBuildsSwitch.Enabled = idle;
                devTagSwitch.Checked = preferences.ShowDevTag; devTagSwitch.Enabled = idle && preferences.ShowDeveloperBuilds;

                OfferSetting("AppOrderSetting", (preferences.AppOrder ?? new string[0]).Length > 0); resetOrderSetting.Enabled = idle;

                // The apps are the Launcher's, the hidden ones too, without developer builds. The packs are those in the two lists.
                int found = appTiles.Count(tile => !tile.Entry.DeveloperBuild), listed = themes.Items.OfType<ThemeEntry>().Union(fileThemes.Items.OfType<ThemeEntry>()).Count(pack => !pack.IsDefault);
                DescribeSetting("LookAgainSetting", null, catalog == null ? SettingsTexts.Looking : String.Format(SettingsTexts.LookHint,
                    found == 1 ? SettingsTexts.OneApp : String.Format(SettingsTexts.ManyApps, found), listed == 1 ? SettingsTexts.OnePack : String.Format(SettingsTexts.ManyPacks, listed)));
                OfferSetting("RemovedPacksSetting", removedPacks > 0);
                DescribeSetting("RemovedPacksSetting", null, removedPacks == 1 ? SettingsTexts.RemovedOne : String.Format(SettingsTexts.RemovedMany, removedPacks));
                removedPacksSetting.Enabled = idle; lookAgainSetting.Enabled = idle && !lookingAgain;
                lookAgainSetting.Text = lookingAgain ? SettingsTexts.LookingNow : SettingsTexts.LookButton;

                // The automatic choice exists only where Windows elevates without asking, and nothing waits while it is on.
                bool automatic = AutomaticSharedReapply(false);
                OfferSetting("AutomaticSharedSetting", WindowsElevatesWithoutAsking(false));
                autoSharedSwitch.Checked = automatic; autoSharedSwitch.Enabled = idle;
                DescribeSetting("AutomaticSharedSetting", null, autoSharedOff && (preferences.AutoReapplyShared ?? true) ? ReapplyTexts.AutomaticPaused : SettingsTexts.AutomaticHint);
                OfferSetting("SharedShortcutsSetting", pendingShared.Length > 0 && !automatic);
                DescribeSetting("SharedShortcutsSetting", pendingShared.Length == 1 ? SettingsTexts.SharedOne : String.Format(SettingsTexts.SharedMany, pendingShared.Length), WindowsElevatesWithoutAsking(false) ? "" : SettingsTexts.SharedHint);
                sharedShortcutsSetting.Enabled = idle && !sharedRunning;

                OfferSetting("WebPSupportSetting", webpOffered); webpSetting.Enabled = idle && !webpInstalling;
                OfferSetting("SetupDownloadsSetting", setupOffered); setupDownloadsSetting.Enabled = !setupDownloading;
                UpdateBeyondSettings(idle);

                // Every other group in view is shaded, from the first one on.
                bool shaded = false;
                foreach (IGrouping<SettingsGroup, SettingRow> section in appSettingsRows.Values.GroupBy(row => row.Section)) {
                    bool offered = section.Any(row => row.Offered);
                    section.Key.Visible = offered;
                    if (offered) section.Key.Shaded = shaded = !shaded;
                }
            }
            finally { appSettingsView.ResumeLayout(true); }
            // The row that had the keys is gone, as Reset is once it was pressed. They go on from the next row, or from Back:
            // Windows Forms leaves them on the button nobody sees any more.
            if (held != null && !held.Offered) (appSettingsRows.Values.SkipWhile(row => row != held).Select(row => row.Control).FirstOrDefault(control => control.CanFocus) ?? appSettingsBack).Focus();
        }

        // ---- The Launcher's foot --------------------------------------------------------------------------------
        readonly Panel launcherFooter = new Panel();
        bool placingLauncherFooter;
        static int LineWidth(string text, Font font) { return TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPrefix).Width; }
        // The lines a label's text takes at a width, as Windows breaks it: between words.
        static List<string> WrappedLines(string text, Font font, int width)
        {
            List<string> lines = new List<string>();
            string line = "";
            foreach (string word in text.Split(' ')) {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && LineWidth(longer, font) > width) { lines.Add(line); line = word; }
                else line = longer;
            }
            lines.Add(line);
            return lines;
        }
        // What the shortcut link says, the longest first. In a narrow window the words before the keys give way, and at last the
        // keys are broken after a plus sign. So the text takes two lines at most, and the smallest window still shows a whole row
        // of icons above it.
        string[] shortcutForms = new string[0];
        static string[] ShortcutTexts(string keys, bool available)
        {
            if (!available) keys += " (unavailable)";
            int at = Enumerable.Range(0, keys.Length).Where(index => keys[index] == '+' && index > 0 && index < keys.Length - 1).OrderBy(index => Math.Abs(2 * index + 1 - keys.Length)).DefaultIfEmpty(-1).First() + 1;
            return new[] { "Launcher shortcut \u00b7 " + keys, "Shortcut \u00b7 " + keys, keys, !available ? "Shortcut unavailable" : at == 0 ? keys : keys.Substring(0, at) + "\n" + keys.Substring(at) };
        }
        // What stands in its place while a typed filter narrows the apps, the longest first as well.
        static string[] FilterTexts(string filter)
        {
            string typed = "\u2018" + (filter.Length > 24 ? filter.Substring(0, 23) + "\u2026" : filter) + "\u2019", all = " \u00b7 Escape shows all";
            return new[] { "Apps matching " + typed + all, "Matching " + typed + all, typed + all, typed };
        }
        string FooterText(string[] forms, int room)
        {
            Font font = launcherShortcut.Font;
            Func<string, bool> fits = text => { List<string> lines = WrappedLines(text, font, room); return lines.Count <= 2 && lines.All(line => LineWidth(line, font) <= room); };
            return forms.FirstOrDefault(fits) ?? forms.Last();
        }
        // ---- What an action on the Launcher came to ---
        // The status line is in Manage Icons. What is begun on the Launcher ends there as well: its result stands at the foot in
        // the shortcut's place, until something else is done there and for nine seconds at most. Nobody has read what came while
        // another program was in front: it stays as long again once this window is back. One that left something as it is stays
        // until Show has listed it, or the next thing is begun.
        string launcherResult;
        AppRow[] launcherLeft;
        // The same words behind the link that shows them, for a screen reader to say: a link's can't be marked for that.
        readonly StatusLabel launcherSaid = new StatusLabel { Bounds = new Rectangle(0, 20, 1, 1), Visible = false };
        // Letters were typed since it came. One that waits for Show stands back behind them then.
        bool launcherResultAside;
        // It came while the window was hidden, as when a pack can't be downloaded after the window was left: it is there at the next opening.
        bool launcherResultUnseen;
        readonly System.Windows.Forms.Timer launcherResultTimer = new System.Windows.Forms.Timer { Interval = 9000 };
        Func<bool> inFront;
        // Runs what was chosen on the Launcher and shows there what the status line says of it.
        async Task FromLauncher(Func<Task> action)
        {
            ForgetResult(true);
            int lines = status.Written;
            await action();
            if (status.Written != lines) TellLauncher(status.Text, ShowsLeft ? leftApps : null);
        }
        void TellLauncher(string result, AppRow[] left = null)
        {
            // A hidden window opens on either tab next.
            if (IsDisposed || Disposing || String.IsNullOrEmpty(result) || (Visible && pages.SelectedTab != launcherPage)) return;
            launcherResult = result.Replace("\r\n", " "); launcherLeft = left; launcherResultAside = false; launcherResultUnseen = !Visible;
            launcherResultTimer.Stop();
            if (launcherLeft == null) launcherResultTimer.Start();
            PlaceLauncherFooter();
            launcherSaid.Visible = true; launcherSaid.Text = launcherResult;
            if (busy) ShowLoading(loadingWanted, null);
        }
        // all: also a result that waits for Show.
        void ForgetResult(bool all)
        {
            if (launcherResult == null || ((launcherLeft != null || launcherResultUnseen) && !all)) return;
            launcherResultTimer.Stop();
            launcherResult = null; launcherLeft = null; launcherSaid.Visible = false;
            PlaceLauncherFooter();
            if (busy) ShowLoading(loadingWanted, null);
        }
        void ShowLauncherLeft()
        {
            string result = launcherResult; AppRow[] left = launcherLeft;
            ForgetResult(true); apps.Focus();
            ShowLeft(result, left);
        }
        // As much of a result as fits: all of it, as many of its sentences as there is room for, or the beginning of the first
        // one. A second line is used where it does not make the foot higher, which would move the apps, or where not even one
        // sentence fits on one. The whole of it is in the tooltip.
        string ResultText(string result, bool left, int room)
        {
            Font font = launcherShortcut.Font;
            string after = left ? " \u00b7 " + ChangeTexts.Left : "";
            Func<string, int, bool> fits = (text, most) => { List<string> lines = WrappedLines(text + after, font, room); return lines.Count <= most && lines.All(line => LineWidth(line, font) <= room); };
            List<string> forms = new List<string> { result };
            for (int end = result.LastIndexOf(". ", StringComparison.Ordinal); end > 0; end = result.LastIndexOf(". ", end - 1, StringComparison.Ordinal))
                if (result.IndexOf(' ') < end) forms.Add(result.Substring(0, end + 1));
            string found = forms.FirstOrDefault(text => fits(text, 2 * font.Height + 6 <= launcherSettings.Height ? 2 : 1)) ?? forms.FirstOrDefault(text => fits(text, 2));
            string[] words = forms.Last().Split(' ');
            for (int count = words.Length - 1; found == null && count > 0; count--) { string cut = String.Join(" ", words.Take(count)).TrimEnd(',') + "\u2026"; if (count == 1 || fits(cut, 2)) found = cut; }
            return (found ?? forms.Last()) + after;
        }
        // The shortcut link on the left, or the result of what was begun here, or the filter that was typed, or what goes on beside the
        // window (WorkText), and on the right the eye that shows the hidden apps, Help and the Settings gear, which stands as in Manage Icons. The text takes the lines
        // it needs in the width they leave.
        void PlaceLauncherFooter()
        {
            if (placingLauncherFooter || launcherFooter.ClientSize.Width <= 0) return;
            placingLauncherFooter = true;
            try {
                // As Manage Icons' foot: 6 above the gear, and the gear 6 in from the tab's own edge.
                const int top = 6, gap = 12, inset = 6;
                int width = launcherFooter.ClientSize.Width;
                Size link = launcherSettings.Size;
                // The shortcut takes the lines it needs beside the gear, and the two share their middle.
                // Help steps aside where the shortcut's words would not have the room of two of them beside three buttons. It is
                // still in Manage Icons and on the Settings page.
                bool help = width - inset - link.Width - 2 * FooterGap - launcherHelp.Width - launcherEye.Width - gap >= LineWidth("Launcher shortcut", launcherShortcut.Font);
                if (launcherHelp.Visible != help) launcherHelp.Visible = help;
                int room = Math.Max(1, width - inset - link.Width - FooterGap - launcherEye.Width - gap - (help ? launcherHelp.Width + FooterGap : 0));
                bool told = launcherResult != null && (filterText.Length == 0 || !launcherResultAside), filtered = !told && filterText.Length > 0, left = told && launcherLeft != null;
                string said = told ? launcherResult : filtered ? null : WorkText;
                string[] forms = filtered ? FilterTexts(filterText) : said != null ? new[] { said } : shortcutForms;
                string words = said != null ? ResultText(said, left, room) : forms.Length == 0 ? launcherShortcut.Text : FooterText(forms, room);
                if (launcherShortcut.Text != words) launcherShortcut.Text = words;
                // The filter and a result are words to read, the shortcut a link to change it, and Show one to what was left. A
                // link's place is counted in whole characters, of which an app's name can have some that take two.
                LinkArea area = left ? new LinkArea(new System.Globalization.StringInfo(words).LengthInTextElements - ChangeTexts.Left.Length, ChangeTexts.Left.Length)
                    : filtered || said != null ? new LinkArea(0, 0) : new LinkArea(0, words.Length);
                if (!launcherShortcut.LinkArea.Equals(area)) launcherShortcut.LinkArea = area;
                launcherShortcut.LinkBehavior = left ? LinkBehavior.AlwaysUnderline : LinkBehavior.HoverUnderline;
                // A result reads as the text it is; the shortcut and the filter stand back.
                string role = told ? null : "SecondaryText";
                if (!Object.Equals(launcherShortcut.Tag, role)) { launcherShortcut.Tag = role; if (appearancePalette != null) AppAppearance.Apply(launcherShortcut, appearancePalette); }
                string about = left ? ChangeTexts.LeftTip : filtered || said != null ? "" : LauncherTexts.ShortcutTip, tip = said != null ? said + (left ? Environment.NewLine + about : "") : about;
                if (forms.Length > 0) launcherShortcut.AccessibleName = forms[0];
                if (launcherShortcut.AccessibleDescription != about) launcherShortcut.AccessibleDescription = about;
                if (appearanceTips.GetToolTip(launcherShortcut) != tip) appearanceTips.SetToolTip(launcherShortcut, tip);
                launcherShortcut.MaximumSize = new Size(room, 0);
                Size text = launcherShortcut.GetPreferredSize(Size.Empty);
                int height = Math.Max(text.Height, link.Height);
                // Lifting a limit does not resize a label: it takes its size when it is given its bounds.
                launcherShortcut.Bounds = new Rectangle(new Point(0, top + (height - text.Height) / 2), text);
                launcherSettings.Location = new Point(Math.Max(0, width - inset - link.Width), top + (height - link.Height) / 2);
                launcherHelp.Location = new Point(Math.Max(0, launcherSettings.Left - FooterGap - launcherHelp.Width), launcherSettings.Top);
                launcherEye.Location = new Point(Math.Max(0, (help ? launcherHelp.Left : launcherSettings.Left) - FooterGap - launcherEye.Width), launcherSettings.Top);
                launcherFooter.Height = top + height;
            }
            finally { placingLauncherFooter = false; }
        }
        // ---- The window's round corners and its edges ------------------------------------------------------------
        const int WindowCornerRadius = 32;
        readonly Dictionary<Control, ResizeHitWindow> resizeWindows = new Dictionary<Control, ResizeHitWindow>();
        bool roundedWindowReady, outlinedSquare;
        Size outlinedSize;
        WindowCorners corners;

        int CornerRadius { get { return Math.Min(WindowCornerRadius, Math.Min(ClientSize.Width, ClientSize.Height) / 2); } }
        void InitializeRoundedWindow()
        {
            roundedWindowReady = true; corners = new WindowCorners(this);
            ControlAdded += RoundedControlAdded;
            foreach (Control child in Controls) HookResizeControl(child);
            UpdateWindowOutline();
        }
        void RoundedControlAdded(object sender, ControlEventArgs e) { HookResizeControl(e.Control); }
        void HookResizeControl(Control control)
        {
            if (!roundedWindowReady || control == null || control.IsDisposed || resizeWindows.ContainsKey(control)) return;
            resizeWindows.Add(control, new ResizeHitWindow(this, control));
            foreach (Control child in control.Controls) HookResizeControl(child);
        }
        void UpdateWindowOutline()
        {
            if (!roundedWindowReady || IsDisposed || Disposing || ClientSize.Width < 1 || ClientSize.Height < 1) return;
            bool square = WindowState != FormWindowState.Normal;
            if (outlinedSize == ClientSize && outlinedSquare == square) return;
            // Set the cache before assigning Region: SetWindowRgn may cause layout.
            outlinedSize = ClientSize; outlinedSquare = square;
            Region previous = Region;
            Region = square ? null : WindowCorners.Inside(ClientSize, CornerRadius);
            if (previous != null) previous.Dispose();
            SmoothCorners();
        }
        bool SystemColorsOnly { get { return appearancePalette == null ? SystemInformation.HighContrast : appearancePalette.HighContrast; } }
        // Windows draws no shadow for a window with a region. "Show shadows under windows" in its settings decides about this one too.
        void SmoothCorners()
        {
            if (roundedWindowReady && IsHandleCreated && !IsDisposed && !Disposing)
                corners.Follow(CornerRadius, WindowState == FormWindowState.Normal, SystemInformation.IsDropShadowEnabled && !SystemColorsOnly);
        }
        protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); SmoothCorners(); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); UpdateWindowOutline(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); outlinedSize = Size.Empty; UpdateWindowOutline(); }
        static Point HitTestPoint(IntPtr value)
        {
            long point = value.ToInt64();
            return new Point(unchecked((short)(point & 0xFFFF)), unchecked((short)((point >> 16) & 0xFFFF)));
        }
        int ResizeHitTest(Point screen)
        {
            if (!IsHandleCreated || WindowState != FormWindowState.Normal) return 1;
            Point point = PointToClient(screen);
            if (!ClientRectangle.Contains(point) || (Region != null && !Region.IsVisible(point))) return 0;
            int border = Math.Max(6, Padding.Left), corner = Math.Max(border, CornerRadius);
            bool left = point.X < corner, right = point.X >= ClientSize.Width - corner;
            if (point.Y < corner) { if (left) return 13; if (right) return 14; }
            if (point.Y >= ClientSize.Height - corner) { if (left) return 16; if (right) return 17; }
            if (point.X < border) return 10;
            if (point.X >= ClientSize.Width - border) return 11;
            if (point.Y < border) return 12;
            if (point.Y >= ClientSize.Height - border) return 15;
            return 1;
        }
        protected override CreateParams CreateParams
        {
            get {
                CreateParams value = base.CreateParams;
                value.Style = (value.Style | 0x00040000) & ~0x00C00000;
                return value;
            }
        }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0083) { message.Result = IntPtr.Zero; return; } // Full-client WM_NCCALCSIZE.
            if (message.Msg == 0x0084 && WindowState == FormWindowState.Normal) {
                message.Result = new IntPtr(ResizeHitTest(HitTestPoint(message.LParam))); return;
            }
            if (WindowState == FormWindowState.Normal && !SystemColorsOnly) {
                // WS_THICKFRAME keeps native edge resizing, but Windows can still
                // paint its frame during activation/redraw even with no client inset.
                // The popup paints the entire surface; retain the system frame only
                // in high contrast. DWM border-color suppression alone is insufficient.
                if (message.Msg == 0x0085) { message.Result = IntPtr.Zero; return; } // WM_NCPAINT.
                // -1 preserves native activation bookkeeping without painting the frame.
                if (message.Msg == 0x0086) message.LParam = new IntPtr(-1); // WM_NCACTIVATE.
            }
            base.WndProc(ref message);
            if (message.Msg == 0x0047) SmoothCorners(); // WM_WINDOWPOSCHANGED: moved, resized, shown or hidden.
        }
        void DisposeRoundedWindow()
        {
            roundedWindowReady = false; ControlAdded -= RoundedControlAdded;
            foreach (ResizeHitWindow hook in resizeWindows.Values) hook.Dispose();
            resizeWindows.Clear();
            if (corners != null) corners.Dispose();
            Region previous = Region; Region = null;
            if (previous != null) previous.Dispose();
        }

        // Controls fill most of the client area. Let resize hits on the curved
        // corners reach their parent instead of turning into tab or button clicks.
        sealed class ResizeHitWindow : NativeWindow, IDisposable
        {
            readonly LauncherForm owner;
            readonly Control control;
            IntPtr procedure;
            bool detached;
            public ResizeHitWindow(LauncherForm owner, Control control)
            {
                this.owner = owner; this.control = control;
                control.HandleCreated += HandleCreated;
                control.ControlAdded += owner.RoundedControlAdded;
                if (control.IsHandleCreated) Attach();
            }
            void Attach() { AssignHandle(control.Handle); procedure = WindowHooks.Procedure(Handle); }
            // The hook lets go of a destroyed window by itself (see WindowHooks). One it still holds when the control
            // gets a new window went without telling it.
            void HandleCreated(object sender, EventArgs e)
            {
                if (Handle != IntPtr.Zero && Handle != control.Handle) ReleaseHandle();
                if (Handle == IntPtr.Zero) Attach();
            }
            protected override void WndProc(ref Message message)
            {
                if (!detached && message.Msg == 0x0084 && owner.Enabled && !owner.IsDisposed) {
                    int hit = owner.ResizeHitTest(HitTestPoint(message.LParam));
                    if (hit >= 10 && hit <= 17) { message.Result = new IntPtr(-1); return; } // HTTRANSPARENT, same UI thread.
                }
                base.WndProc(ref message);
            }
            public void Dispose()
            {
                detached = true;
                control.HandleCreated -= HandleCreated;
                control.ControlAdded -= owner.RoundedControlAdded;
                WindowHooks.LetGo(this, procedure);
            }
        }
    }

    // The popup's round corners and its shadow. Windows cuts a window along a region, which takes or leaves whole pixels, so
    // a curve comes out as steps; the corners it rounds smoothly itself are 8 pixels, not 32. So the window's region keeps
    // only the pixels that lie wholly within the curve. The pixels the curve crosses are drawn by four small windows, one for
    // each corner, which Windows blends with whatever is behind them. The shadow around the window, which Windows leaves out
    // for a window with a region, is drawn by the same four and by four more along the sides. They belong to the popup, so
    // they stay just above it and under its dialogs, and they take neither clicks nor the focus.
    public sealed class WindowCorners : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Operation, Flags, Alpha, Format; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect area);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int count);
        [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr batch, IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
        [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr batch);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point position, ref Size size, IntPtr source, ref Point origin, int key, ref Blend blend, int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr device);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr device);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr device, IntPtr item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);

        readonly Form owner;
        // The corners: top left, top right, bottom left, bottom right. Then the shadow between them: left, right, top, bottom.
        readonly Edge[] edges = { new Edge(), new Edge(), new Edge(), new Edge(), new Edge(), new Edge(), new Edge(), new Edge() };
        readonly Size[] drawn = new Size[8];
        bool shown, disposed; Rectangle placed; int drawnRadius; Color drawnColor; Shadow drawnShadow;
        public WindowCorners(Form owner) { this.owner = owner; }

        static byte[] coverage; static int coverageRadius = -1;
        // How much of each pixel in the top left corner lies within the curve, row by row: 0 is outside, 255 is all of it.
        public static byte[] Coverage(int radius)
        {
            if (coverageRadius == radius) return coverage;
            const int Lines = 32;
            double[] part = new double[radius * radius];
            for (int line = 0; line < radius * Lines; line++) {
                double up = radius - (line + 0.5) / Lines, left = radius - Math.Sqrt((double)radius * radius - up * up);
                for (int x = (int)left; x < radius; x++) part[line / Lines * radius + x] += Math.Min(1, x + 1 - left) / Lines;
            }
            byte[] result = new byte[radius * radius];
            // The curve is the same both ways across the diagonal.
            for (int y = 0; y < radius; y++) for (int x = 0; x < radius; x++)
                result[y * radius + x] = (byte)Math.Round(255 * (part[y * radius + x] + part[x * radius + y]) / 2);
            coverage = result; coverageRadius = radius;
            return result;
        }
        // The pixels of a window this size that lie wholly within its round corners.
        public static Region Inside(Size size, int radius)
        {
            byte[] covered = Coverage(radius);
            List<Rectangle> rows = new List<Rectangle>();
            if (size.Height > radius * 2) rows.Add(new Rectangle(0, radius, size.Width, size.Height - radius * 2));
            for (int y = 0; y < radius; y++) {
                int inset = 0;
                while (inset < radius && covered[y * radius + inset] < 255) inset++;
                if (size.Width <= inset * 2) continue;
                rows.Add(new Rectangle(inset, y, size.Width - inset * 2, 1));
                rows.Add(new Rectangle(inset, size.Height - 1 - y, size.Width - inset * 2, 1));
            }
            using (GraphicsPath path = new GraphicsPath()) {
                if (rows.Count > 0) path.AddRectangles(rows.ToArray());
                return new Region(path);
            }
        }
        // A shadow like the Mac's: black, reaching 56 pixels out from the window's shape at 100% scaling, 16 pixels lower.
        public sealed class Shadow
        {
            const double Strength = 0.4;
            public static readonly Shadow None = new Shadow();
            static Shadow last = None;
            public readonly int Reach, Drop;
            readonly int radius, size; readonly byte[] alpha;
            Shadow() { }
            Shadow(int radius, int reach, int drop)
            {
                Reach = reach; Drop = drop; this.radius = radius; size = radius + reach * 2; alpha = new byte[size * size];
                // A Gaussian blur of one corner and the sides beside it, out to where neither changes any more. A square
                // corner's blur is the one across times the one down; what the curve cuts off is blurred and taken away.
                double spread = reach / 2.8, sum = 0;
                double[] weight = new double[reach * 2 + 1], side = new double[size], cut = new double[radius * size];
                for (int i = 0; i < weight.Length; i++) sum += weight[i] = Math.Exp(-(i - reach) * (i - reach) / (2 * spread * spread));
                for (int i = 0; i < weight.Length; i++) weight[i] /= sum;
                for (int i = 0; i < size; i++) side[i] = (i == 0 ? 0 : side[i - 1]) + (i < weight.Length ? weight[i] : 0);
                byte[] covered = Coverage(radius);
                for (int y = 0; y < radius; y++) for (int x = 0; x < radius; x++) {
                    double missing = 1 - covered[y * radius + x] / 255.0;
                    if (missing > 0) for (int i = 0; i < weight.Length; i++) cut[y * size + x + i] += missing * weight[i];
                }
                for (int down = 0; down < size; down++) for (int across = 0; across < size; across++) {
                    double part = side[across] * side[down];
                    for (int y = Math.Max(0, down - reach * 2); y < radius && y <= down; y++) part -= cut[y * size + across] * weight[down - y];
                    alpha[down * size + across] = (byte)Math.Round(255 * Strength * Math.Max(0, part));
                }
            }
            // The same one while the window's corners and the scaling stay as they are.
            public static Shadow For(int radius, int dpi)
            {
                int reach = (int)Math.Round(56 * dpi / 96.0), drop = (int)Math.Round(16 * dpi / 96.0);
                if (last.radius != radius || last.Reach != reach) last = new Shadow(radius, reach, drop);
                return last;
            }
            // How dark it is this far into its shape from the nearest side and from the nearest of top and bottom.
            public int At(int across, int down)
            {
                across = Math.Min(across + Reach, size - 1); down = Math.Min(down + Reach, size - 1);
                return alpha == null || across < 0 || down < 0 ? 0 : alpha[down * size + across];
            }
        }
        // Where each of the eight lies around a window. Without a shadow the corners are the curve's own and the sides are empty.
        public static Rectangle Place(int edge, Rectangle window, int radius, Shadow shadow)
        {
            int corner = radius + shadow.Reach * 2;
            Rectangle outer = new Rectangle(window.Left - shadow.Reach, window.Top - shadow.Reach + shadow.Drop, window.Width + shadow.Reach * 2, window.Height + shadow.Reach * 2);
            if (edge < 4) return new Rectangle((edge & 1) == 0 ? outer.Left : outer.Right - corner, (edge & 2) == 0 ? outer.Top : outer.Bottom - corner, corner, corner);
            if (edge < 6) return new Rectangle(edge == 4 ? outer.Left : window.Right, outer.Top + corner, shadow.Reach, outer.Height - corner * 2);
            return edge == 6 ? Rectangle.FromLTRB(outer.Left + corner, outer.Top, outer.Right - corner, window.Top)
                : Rectangle.FromLTRB(outer.Left + corner, window.Bottom, outer.Right - corner, outer.Bottom);
        }
        // What one of them shows: the pixels the curve crosses, as opaque as it covers them, over the shadow. The pixels
        // wholly within the curve are the window's own and stay clear.
        public static Bitmap Draw(int edge, Size window, int radius, Color color, Shadow shadow)
        {
            byte[] covered = Coverage(radius);
            Rectangle area = Place(edge, new Rectangle(Point.Empty, window), radius, shadow);
            int[] pixels = new int[area.Width * area.Height];
            for (int row = 0; row < area.Height; row++) for (int column = 0; column < area.Width; column++) {
                int left = area.Left + column, top = area.Top + row;
                int x = Math.Min(left, window.Width - 1 - left), y = Math.Min(top, window.Height - 1 - top);
                int own = x < 0 || y < 0 ? 0 : x < radius && y < radius ? covered[y * radius + x] : 255;
                if (own == 255) continue;
                int dark = shadow.At(x, Math.Min(top - shadow.Drop, window.Height - 1 + shadow.Drop - top));
                int alpha = own + (dark * (255 - own) + 127) / 255;
                pixels[row * area.Width + column] = alpha << 24 | (color.R * own + 127) / 255 << 16 | (color.G * own + 127) / 255 << 8 | (color.B * own + 127) / 255;
            }
            Bitmap bitmap = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            System.Drawing.Imaging.BitmapData data = bitmap.LockBits(new Rectangle(Point.Empty, area.Size), System.Drawing.Imaging.ImageLockMode.WriteOnly, bitmap.PixelFormat);
            try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); } // Four bytes a pixel: the rows have no gaps.
            finally { bitmap.UnlockBits(data); }
            return bitmap;
        }

        // Puts the corners and the shadow where the window is now, in its color, or hides them with it.
        public void Follow(int radius, bool round, bool shade)
        {
            if (disposed || !owner.IsHandleCreated) return;
            // Made with the window, before any dialog: a window that comes later lies above them.
            foreach (Edge edge in edges) if (edge.Handle == IntPtr.Zero) { edge.Create(owner.Handle); shown = false; drawnRadius = 0; }
            Rect area;
            if (!round || radius < 1 || !IsWindowVisible(owner.Handle) || !GetWindowRect(owner.Handle, out area)) {
                if (shown) foreach (Edge edge in edges) ShowWindow(edge.Handle, 0);
                shown = false; return;
            }
            Rectangle at = Rectangle.FromLTRB(area.Left, area.Top, area.Right, area.Bottom);
            Shadow shadow = shade ? Shadow.For(radius, owner.DeviceDpi) : Shadow.None;
            // Opposite corners of a smaller window would meet. The popup never gets that small.
            if (Math.Min(at.Width, at.Height) < (radius + shadow.Reach) * 2) shadow = Shadow.None;
            Color color = owner.BackColor;
            if (drawnRadius != radius || drawnColor != color || drawnShadow != shadow) {
                Array.Clear(drawn, 0, drawn.Length);
                drawnRadius = radius; drawnColor = color; drawnShadow = shadow; shown = false;
            }
            if (shown && at == placed) return;
            // All in one step, so that none is seen apart from the others.
            IntPtr batch = BeginDeferWindowPos(edges.Length);
            for (int edge = 0; edge < edges.Length; edge++) {
                Rectangle place = Place(edge, at, radius, shadow);
                bool empty = place.Width < 1 || place.Height < 1;
                // A corner always looks the same. A side changes with the window's size.
                if (!empty && drawn[edge] != place.Size) {
                    using (Bitmap picture = Draw(edge, at.Size, radius, color, shadow)) Paint(edges[edge].Handle, picture, place.Location);
                    drawn[edge] = place.Size;
                }
                if (batch != IntPtr.Zero) batch = DeferWindowPos(batch, edges[edge].Handle, IntPtr.Zero, place.X, place.Y, 0, 0,
                    0x0001 | 0x0004 | 0x0010 | 0x0200 | (empty ? 0x0080 : 0x0040)); // NOSIZE, NOZORDER, NOACTIVATE, NOOWNERZORDER, HIDEWINDOW or SHOWWINDOW
            }
            shown = batch != IntPtr.Zero && EndDeferWindowPos(batch); placed = at;
        }
        static void Paint(IntPtr window, Bitmap picture, Point place)
        {
            IntPtr bitmap = picture.GetHbitmap(Color.FromArgb(0)), device = CreateCompatibleDC(IntPtr.Zero), before = SelectObject(device, bitmap);
            try {
                Size size = picture.Size; Point origin = Point.Empty;
                Blend blend = new Blend { Alpha = 255, Format = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
                UpdateLayeredWindow(window, IntPtr.Zero, ref place, ref size, device, ref origin, 0, ref blend, 2); // ULW_ALPHA
            }
            finally { SelectObject(device, before); DeleteDC(device); DeleteObject(bitmap); }
        }
        public void Dispose() { disposed = true; foreach (Edge edge in edges) edge.DestroyHandle(); }

        // Windows destroys these with the window they belong to, and NativeWindow then lets go of them.
        sealed class Edge : NativeWindow
        {
            internal void Create(IntPtr owner)
            {
                CreateHandle(new CreateParams { Parent = owner, Style = unchecked((int)0x80000000), // WS_POPUP
                    ExStyle = 0x80000 | 0x20 | 0x80 | 0x08000000 }); // WS_EX_LAYERED, TRANSPARENT, TOOLWINDOW, NOACTIVATE
            }
            protected override void WndProc(ref Message message)
            {
                if (message.Msg == 0x0084) { message.Result = new IntPtr(-1); return; } // WM_NCHITTEST: HTTRANSPARENT
                base.WndProc(ref message);
            }
        }
    }

    // WinForms takes a NativeWindow off a window by putting back the window procedure it replaced. When another subclass
    // came after it, such as the one a ToolTip adds to each control it explains, that cannot be done, and WinForms gives
    // the window DefWindowProc instead: everything beneath is cut out, the control's own procedure too. The control never
    // hears that its window is destroyed, and later tries to destroy it again, which fails as a call from another thread.
    // So a hook lets go of a live window only while it is still the window's outermost procedure. Otherwise it stays and
    // passes everything on, and NativeWindow lets go by itself as the window is destroyed (WM_NCDESTROY), after the
    // procedures beneath it have seen that message.
    static class WindowHooks
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr64(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern IntPtr GetWindowLong32(IntPtr window, int index);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        // The window's outermost procedure (GWLP_WNDPROC); a hook reads it just after taking the window.
        internal static IntPtr Procedure(IntPtr window) { return IntPtr.Size == 8 ? GetWindowLongPtr64(window, -4) : GetWindowLong32(window, -4); }
        internal static void LetGo(NativeWindow hook, IntPtr procedure)
        {
            IntPtr window = hook.Handle;
            // A window that is already gone has no chain left to cut.
            if (window != IntPtr.Zero && (!IsWindow(window) || Procedure(window) == procedure)) hook.ReleaseHandle();
        }
    }
}
