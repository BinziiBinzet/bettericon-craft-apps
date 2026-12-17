using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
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
            public const string LinkTip = "Open at login, the Launcher shortcut, refreshing your apps and icon packs, and more.";
            public const string General = "General", Launcher = "Launcher", Apps = "Apps and icon packs", Shared = "Shared shortcuts", Downloads = "Downloads";
            public const string Login = "Open at login", LoginHint = "Start BetterIcon in the tray when you sign in to Windows.";
            public const string Hotkey = "Launcher shortcut", HotkeyButton = "Change...", HotkeyOff = "The shortcut is turned off.";
            public const string HotkeyOn = "{0} opens the Launcher at your cursor.", HotkeyTaken = "{0} is not available: another app may hold it. Choose another combination.";
            public const string DevBuildsHint = "The nightly versions ArtCraft Launcher installed, in the Launcher and in the tray menu's launch list.";
            public const string DevTagHint = "A small dev tag at the corner of their icons in the Launcher.";
            public const string HiddenApps = "Hidden apps", HiddenNone = "No app is hidden. Right-click an app in the Launcher to hide it.";
            public const string HiddenOne = "1 app is hidden from the Launcher and the tray menu's launch list.", HiddenMany = "{0} apps are hidden from the Launcher and the tray menu's launch list.";
            public const string ShowAll = "Show all", ShowAllTip = "Put every hidden app back in the Launcher.", ShowOne = "Show", ShowOneTip = "Put {0} back in the Launcher.";
            public const string AppOrder = "App order", OrderUsual = "Drag an app in the Launcher to put the apps in your own order.";
            public const string OrderYours = "The Launcher shows the apps in the order you gave them.", OrderButton = "Reset", OrderTip = "Put the Launcher's apps back in their usual order.";
            public const string InstalledApps = "Installed apps", AppsLooking = "Looking for your ArtCraft apps...", AppsOne = "1 app found.", AppsMany = "{0} apps found.";
            public const string AppsAfter = " Refresh after you install or remove an ArtCraft app.";
            public const string Packs = "Available icon packs", PacksOne = "1 pack in the list.", PacksMany = "{0} packs in the list.";
            public const string PacksAfter = " Check for new packs and for updates to the ones you have.", PacksWaitingOne = " 1 new or updated pack is waiting.", PacksWaitingMany = " {0} new or updated packs are waiting.";
            public const string Refresh = "Refresh";
            public const string BuiltIn = "Built-in packs", BuiltInHint = "Bring back the published packs you took off the lists.", BuiltInButton = "Restore";
            public const string BuiltInNone = "Every built-in pack is already on the lists.", BuiltInOne = "1 built-in pack is back on the lists.", BuiltInMany = "{0} built-in packs are back on the lists.";
            public const string AutomaticHint = "After an app update, without asking each time. On this PC Windows gives administrator access without a prompt.";
            public const string SharedOne = "1 shared shortcut waits for your icons", SharedMany = "{0} shared shortcuts wait for your icons", SharedButton = "Apply...";
            public const string SharedHint = "Shared shortcuts need administrator access, so Windows asks before they change.";
            public const string WebP = "WebP support", WebPHint = "Some icons are drawn in WebP, which this PC cannot read yet.", WebPButton = "Install...";
            public const string Setup = "Chosen in Setup", SetupHint = "Some of what you chose in Setup is still to download.", SetupButton = "Download";
        }
        sealed class SettingRow { public TableLayoutPanel Section, Panel; public Label Title, Hint; public Control Control; public bool Offered = true; }
        readonly TableLayoutPanel appSettingsView = new TableLayoutPanel(), appSettingsContent = new TableLayoutPanel();
        readonly Panel appSettingsScroll = new Panel();
        readonly Button appSettingsBack = new Button();
        readonly Label appSettingsStatus = new Label();
        readonly Button launcherSettings = new Button(), manageSettings = new Button();
        readonly LinkLabel appSettingsVersion = new LinkLabel();
        readonly ToggleSwitch loginSwitch = new ToggleSwitch(), devBuildsSwitch = new ToggleSwitch(), devTagSwitch = new ToggleSwitch(), autoSharedSwitch = new ToggleSwitch();
        readonly Button showAllAppsSetting = new Button(), resetOrderSetting = new Button();
        // One line for each hidden app, with a button that shows it again. Rebuilt when the hidden apps change.
        readonly TableLayoutPanel hiddenAppsList = SettingsTable(2);
        string hiddenAppsListed;
        readonly Button hotkeySetting = new Button(), refreshAppsSetting = new Button(), refreshPacksSetting = new Button(), builtInPacksSetting = new Button(),
            sharedShortcutsSetting = new Button(), webpSetting = new Button(), setupDownloadsSetting = new Button();
        readonly Dictionary<string, SettingRow> appSettingsRows = new Dictionary<string, SettingRow>(StringComparer.Ordinal);
        // The tab Back returns to. Null while the page is closed.
        TabPage appSettingsReturn;
        bool AppSettingsOpen { get { return appSettingsReturn != null; } }
        bool appSettingsBuilt;
        // While the page is being built: its tables, each of which is laid out once at the end.
        List<Control> appSettingsPending;
        T Pending<T>(T table) where T : Control { table.SuspendLayout(); appSettingsPending.Add(table); return table; }

        TableLayoutPanel AppSettingsSection(string name, string title)
        {
            TableLayoutPanel section = Pending(SettingsTable(1)); section.Name = name; section.BackColor = Color.White;
            section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            section.Padding = new Padding(16, 14, 16, 2); section.Margin = new Padding(0, 0, 0, 14);
            SettingsRow(section, new Label { Text = title, AutoSize = true, UseMnemonic = false, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 12) });
            SettingsRow(appSettingsContent, section);
            return section;
        }
        // One setting: what it is and a line about it on the left, its switch or button on the right.
        SettingRow AddSetting(TableLayoutPanel section, string name, string title, string hint, Control control)
        {
            TableLayoutPanel panel = Pending(SettingsTable(2)); panel.Name = name; panel.Margin = new Padding(0, 0, 0, 14);
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.RowCount = 2; panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label titleLabel = new Label { Text = title, AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, Margin = new Padding(0, 0, 0, 2) };
            Label hintLabel = new Label { Text = hint, AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, Tag = "SecondaryText", Margin = Padding.Empty };
            panel.Controls.Add(titleLabel, 0, 0); panel.Controls.Add(hintLabel, 0, 1);
            control.Anchor = AnchorStyles.Right; control.AccessibleName = title; control.AccessibleDescription = hint;
            panel.Controls.Add(control, 1, 0); panel.SetRowSpan(control, 2);
            appearanceTips.SetToolTip(control, hint);
            SettingsRow(section, panel);
            SettingRow row = new SettingRow { Section = section, Panel = panel, Title = titleLabel, Hint = hintLabel, Control = control };
            appSettingsRows[name] = row;
            return row;
        }
        static Button SettingButton(Button button, string name, string text)
        {
            button.Name = name; button.Text = text; button.UseMnemonic = false;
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
            appSettingsContent.Padding = new Padding(32, 8, 32, 8); appSettingsContent.Margin = Padding.Empty;
            appSettingsScroll.Controls.Add(appSettingsContent); appSettingsView.Controls.Add(appSettingsScroll, 0, 1);

            TableLayoutPanel general = AppSettingsSection("GeneralSettingsSection", SettingsTexts.General);
            loginSwitch.Name = "OpenAtLoginSwitch";
            AddSetting(general, "OpenAtLoginSetting", SettingsTexts.Login, SettingsTexts.LoginHint, loginSwitch);
            AddSetting(general, "LauncherShortcutSetting", SettingsTexts.Hotkey, SettingsTexts.HotkeyOff, SettingButton(hotkeySetting, "LauncherShortcutButton", SettingsTexts.HotkeyButton));
            appearanceTips.SetToolTip(hotkeySetting, "Change the keyboard shortcut that opens the Launcher.");
            loginSwitch.Click += delegate { if (!busy) ToggleOpenAtLogin(); };
            hotkeySetting.Click += delegate { ChangeHotkey(); };
            updateSwitch.Name = "CheckForUpdatesSwitch";
            AddSetting(general, "CheckForUpdatesSetting", UpdateTexts.Setting, UpdateTexts.SettingHint, updateSwitch);
            AddSetting(general, "NewVersionSetting", UpdateTexts.Version, UpdateTexts.VersionHint, SettingButton(updateSetting, "NewVersionButton", UpdateTexts.VersionButton));
            appearanceTips.SetToolTip(updateSetting, UpdateTexts.VersionTip);
            updateSwitch.Click += delegate { if (!busy) ToggleUpdateChecks(); };
            updateSetting.Click += delegate { OpenUpdate(); };

            TableLayoutPanel launcher = AppSettingsSection("LauncherSettingsSection", SettingsTexts.Launcher);
            devBuildsSwitch.Name = "DeveloperBuildsSwitch"; devTagSwitch.Name = "DevTagSwitch";
            AddSetting(launcher, "DeveloperBuildsSetting", DevBuildsItem, SettingsTexts.DevBuildsHint, devBuildsSwitch);
            AddSetting(launcher, "DevTagSetting", DevTagItem, SettingsTexts.DevTagHint, devTagSwitch);
            devBuildsSwitch.Click += delegate { if (!busy) ToggleDeveloperBuilds(); };
            devTagSwitch.Click += delegate { if (!busy && preferences.ShowDeveloperBuilds) ToggleDevTag(); };
            AddSetting(launcher, "HiddenAppsSetting", SettingsTexts.HiddenApps, SettingsTexts.HiddenNone, SettingButton(showAllAppsSetting, "ShowAllAppsButton", SettingsTexts.ShowAll));
            hiddenAppsList.Name = "HiddenAppsList"; hiddenAppsList.Margin = new Padding(12, 0, 0, 14); hiddenAppsList.Visible = false;
            hiddenAppsList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); hiddenAppsList.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            SettingsRow(launcher, hiddenAppsList);
            AddSetting(launcher, "AppOrderSetting", SettingsTexts.AppOrder, SettingsTexts.OrderUsual, SettingButton(resetOrderSetting, "ResetAppOrderButton", SettingsTexts.OrderButton));
            appearanceTips.SetToolTip(showAllAppsSetting, SettingsTexts.ShowAllTip); appearanceTips.SetToolTip(resetOrderSetting, SettingsTexts.OrderTip);
            showAllAppsSetting.Click += delegate { ShowHiddenApps(null); };
            resetOrderSetting.Click += delegate { ResetAppOrder(); };

            TableLayoutPanel packs = AppSettingsSection("AppsAndPacksSettingsSection", SettingsTexts.Apps);
            AddSetting(packs, "InstalledAppsSetting", SettingsTexts.InstalledApps, SettingsTexts.AppsLooking, SettingButton(refreshAppsSetting, "RefreshAppsButton", SettingsTexts.Refresh));
            AddSetting(packs, "AvailablePacksSetting", SettingsTexts.Packs, SettingsTexts.PacksAfter.Trim(), SettingButton(refreshPacksSetting, "RefreshPacksButton", SettingsTexts.Refresh));
            AddSetting(packs, "BuiltInPacksSetting", SettingsTexts.BuiltIn, SettingsTexts.BuiltInHint, SettingButton(builtInPacksSetting, "BuiltInPacksButton", SettingsTexts.BuiltInButton));
            appearanceTips.SetToolTip(refreshAppsSetting, "Look again for installed ArtCraft apps and their shortcuts."); appearanceTips.SetToolTip(refreshPacksSetting, Tips.Refresh);
            refreshAppsSetting.Click += async delegate { await RefreshInstalledApps(); };
            refreshPacksSetting.Click += async delegate { await ReadCatalog(true); await RestoreChosenPacks(); };
            builtInPacksSetting.Click += delegate {
                if (busy) return;
                try {
                    // The lists are on Manage Icons, under this page: the status line says what came back.
                    int listed = library.VisibleThemes(bundledThemes).Length;
                    library.RestoreBundled(); ReloadLibrary(null);
                    int back = library.VisibleThemes(bundledThemes).Length - listed;
                    status.Text = back <= 0 ? SettingsTexts.BuiltInNone : back == 1 ? SettingsTexts.BuiltInOne : String.Format(SettingsTexts.BuiltInMany, back);
                }
                catch (Exception error) { Report(error); }
            };

            TableLayoutPanel shared = AppSettingsSection("SharedShortcutsSettingsSection", SettingsTexts.Shared);
            autoSharedSwitch.Name = "AutomaticSharedSwitch";
            AddSetting(shared, "AutomaticSharedSetting", ReapplyTexts.Automatic, SettingsTexts.AutomaticHint, autoSharedSwitch);
            AddSetting(shared, "SharedShortcutsSetting", SettingsTexts.SharedOne, SettingsTexts.SharedHint, SettingButton(sharedShortcutsSetting, "SharedShortcutsButton", SettingsTexts.SharedButton));
            appearanceTips.SetToolTip(sharedShortcutsSetting, ReapplyTexts.SharedActionTip);
            autoSharedSwitch.Click += delegate { if (!busy) ToggleAutomaticShared(); };
            sharedShortcutsSetting.Click += async delegate { await ReapplySharedIcons(false); };

            TableLayoutPanel downloads = AppSettingsSection("DownloadsSettingsSection", SettingsTexts.Downloads);
            AddSetting(downloads, "WebPSupportSetting", SettingsTexts.WebP, SettingsTexts.WebPHint, SettingButton(webpSetting, "WebPSupportButton", SettingsTexts.WebPButton));
            AddSetting(downloads, "SetupDownloadsSetting", SettingsTexts.Setup, SettingsTexts.SetupHint, SettingButton(setupDownloadsSetting, "SetupDownloadsButton", SettingsTexts.SetupButton));
            appearanceTips.SetToolTip(webpSetting, DownloadTexts.WebPActionTip); appearanceTips.SetToolTip(setupDownloadsSetting, DownloadTexts.SetupRetryTip);
            // Both go on in Manage Icons, as from the tray menu before: its status line names what loads again, and a download
            // from Setup shows its progress there with Stop beside it.
            webpSetting.Click += async delegate { ShowSettings(); await InstallWebPSupport(false); };
            setupDownloadsSetting.Click += async delegate { ShowSettings(); await ProcessSetupDownloads(true); };

            // The status line of Manage Icons, which this page covers, is repeated here.
            TableLayoutPanel footer = Pending(SettingsTable(3)); footer.Name = "AppSettingsFooter"; footer.Padding = new Padding(28, 6, 28, 12);
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            appSettingsStatus.Name = "AppSettingsStatus"; appSettingsStatus.AutoSize = false; appSettingsStatus.Height = Font.Height + 10; appSettingsStatus.Dock = DockStyle.Fill;
            appSettingsStatus.AutoEllipsis = true; appSettingsStatus.UseMnemonic = false; appSettingsStatus.TextAlign = ContentAlignment.MiddleLeft;
            appSettingsStatus.Margin = new Padding(0, 0, 12, 0); appSettingsStatus.AccessibleName = "Status"; appSettingsStatus.Text = status.Text;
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
            appSettingsView.Controls.Add(footer, 0, 2);

            // Each table is laid out once, the inner ones first.
            for (int index = appSettingsPending.Count - 1; index >= 0; index--) appSettingsPending[index].ResumeLayout(true);
            appSettingsPending = null;
            // Right in front of the tabs, and behind the loading bar that lies over them.
            Controls.Add(appSettingsView); Controls.SetChildIndex(appSettingsView, Controls.GetChildIndex(pages));
            FitVersions();
            if (appearancePalette != null) AppAppearance.Apply(appSettingsView, appearancePalette);
            UpdateAppSettings();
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
        }
        // The gears take the theme's text color. Both are as large as the glyphs beside the one in Manage Icons.
        void UpdateSettingsGlyphs()
        {
            if (appearancePalette == null) return;
            foreach (Button button in new[] { manageSettings, launcherSettings }) {
                Image old = button.Image;
                button.Image = AppSettingsGlyph(appearancePalette.Text, 32);
                if (old != null) old.Dispose();
            }
        }
        // The lines of the hidden apps, when they are not the ones the list shows.
        void ListHiddenApps(string[] hidden, bool idle)
        {
            string listed = String.Join("\n", hidden);
            if (listed != hiddenAppsListed) {
                hiddenAppsListed = listed;
                hiddenAppsList.SuspendLayout();
                try {
                    foreach (Control old in hiddenAppsList.Controls.Cast<Control>().ToArray()) { hiddenAppsList.Controls.Remove(old); old.Dispose(); }
                    hiddenAppsList.RowStyles.Clear(); hiddenAppsList.RowCount = 0;
                    foreach (string key in hidden) {
                        string name = EntryTitle(key), captured = key;
                        Label label = new Label { Text = name, AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 0, 6) };
                        Button show = SettingButton(new Button(), "ShowHiddenAppButton", SettingsTexts.ShowOne);
                        show.Margin = new Padding(12, 0, 0, 6); show.Anchor = AnchorStyles.Right; show.Tag = key;
                        show.AccessibleName = SettingsTexts.ShowOne + " " + name; show.AccessibleDescription = String.Format(SettingsTexts.ShowOneTip, name);
                        appearanceTips.SetToolTip(show, String.Format(SettingsTexts.ShowOneTip, name));
                        show.Click += delegate { ShowHiddenApps(captured); };
                        int row = hiddenAppsList.RowCount++;
                        hiddenAppsList.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                        hiddenAppsList.Controls.Add(label, 0, row); hiddenAppsList.Controls.Add(show, 1, row);
                    }
                    if (appearancePalette != null) AppAppearance.Apply(hiddenAppsList, appearancePalette);
                }
                finally { hiddenAppsList.ResumeLayout(true); }
            }
            hiddenAppsList.Visible = hidden.Length > 0;
            foreach (Button show in hiddenAppsList.Controls.OfType<Button>()) show.Enabled = idle;
        }
        // The page is built when it is first opened or first asked about. Built with the window, it took about 0.2 s of
        // every start on the test PC, and 40 ms more to keep up to date until the window showed.
        void EnsureAppSettings()
        {
            if (appSettingsBuilt || IsDisposed || Disposing) return;
            appSettingsBuilt = true;
            BuildAppSettings();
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
            TabPage from = Visible ? pages.SelectedTab : launcherPage;
            if (Visible) pages.SelectedTab = settingsPage;
            else {
                Rectangle work = Screen.FromPoint(trayAnchor ?? Cursor.Position).WorkingArea;
                ShowPopup(trayAnchor ?? new Point(work.Right, work.Bottom), false, false, settingsPage);
            }
            appSettingsReturn = from;
            UpdateAppSettings();
            appSettingsScroll.AutoScrollPosition = Point.Empty;
            appSettingsView.Visible = true; pages.Visible = false;
            appSettingsBack.Focus();
            TraceFixture("Settings opened");
        }
        // back false leaves the tabs as they are: the window is hiding, or something else chooses the tab.
        void CloseAppSettings(bool back = true)
        {
            if (!AppSettingsOpen) return;
            TabPage tab = appSettingsReturn;
            appSettingsReturn = null;
            pages.Visible = true; appSettingsView.Visible = false;
            if (!back) return;
            if (tab != null) pages.SelectedTab = tab;
            if (pages.SelectedTab == launcherPage) apps.Focus(); else themes.Focus();
            TraceFixture("Settings closed");
        }
        void OfferSetting(string name, bool offered)
        {
            SettingRow row = appSettingsRows[name];
            row.Offered = offered; row.Panel.Visible = offered;
        }
        // A row's texts, also as assistive technology reads them from its switch or button. Null leaves one as it is.
        // A switch's tooltip is its row's line of explanation; a button's says what the button does.
        void DescribeSetting(string name, string title, string hint)
        {
            SettingRow row = appSettingsRows[name];
            if (title != null && row.Title.Text != title) { row.Title.Text = title; row.Control.AccessibleName = title; }
            if (hint == null || row.Hint.Text == hint) return;
            row.Hint.Text = hint; row.Control.AccessibleDescription = hint;
            if (row.Control is ToggleSwitch) appearanceTips.SetToolTip(row.Control, hint);
        }
        // For the checks: whether the page offers a row now. A hidden window reports every control as not visible.
        bool AppSettingOffered(string name)
        {
            EnsureAppSettings();
            SettingRow row;
            return appSettingsRows.TryGetValue(name, out row) && row.Offered;
        }
        // The page follows what it shows: called whenever the tray menu is built, which is whenever any of it changes.
        // Nothing to do until the page exists; building it ends with a call here.
        void UpdateAppSettings()
        {
            if (!appSettingsBuilt || appSettingsPending != null || IsDisposed || Disposing) return;
            bool idle = !busy, login = loginItem != null && loginItem.Available, atLogin = false;
            if (login) { try { atLogin = loginItem.IsEnabled(); } catch (Exception) { atLogin = false; } }
            appSettingsView.SuspendLayout();
            try {
                OfferSetting("OpenAtLoginSetting", login);
                loginSwitch.Checked = atLogin; loginSwitch.Enabled = idle;
                bool registered = hotkey != null && hotkey.IsRegistered;
                DescribeSetting("LauncherShortcutSetting", null, !preferences.Hotkey.Enabled ? SettingsTexts.HotkeyOff
                    : String.Format(registered ? SettingsTexts.HotkeyOn : SettingsTexts.HotkeyTaken, preferences.Hotkey));
                hotkeySetting.Enabled = idle && hotkey != null;
                DescribeUpdates(idle);

                // Offered while a developer build is installed, as in the tray menu before.
                bool builds = developerBuilds.Length > 0;
                OfferSetting("DeveloperBuildsSetting", builds); OfferSetting("DevTagSetting", builds);
                devBuildsSwitch.Checked = preferences.ShowDeveloperBuilds; devBuildsSwitch.Enabled = idle;
                devTagSwitch.Checked = preferences.ShowDevTag; devTagSwitch.Enabled = idle && preferences.ShowDeveloperBuilds;

                string[] hidden = preferences.HiddenApps ?? new string[0];
                DescribeSetting("HiddenAppsSetting", null, hidden.Length == 0 ? SettingsTexts.HiddenNone : hidden.Length == 1 ? SettingsTexts.HiddenOne : String.Format(SettingsTexts.HiddenMany, hidden.Length));
                showAllAppsSetting.Enabled = idle && hidden.Length > 0;
                ListHiddenApps(hidden, idle);
                bool ordered = (preferences.AppOrder ?? new string[0]).Length > 0;
                DescribeSetting("AppOrderSetting", null, ordered ? SettingsTexts.OrderYours : SettingsTexts.OrderUsual);
                resetOrderSetting.Enabled = idle && ordered;

                int found = catalog == null ? 0 : catalog.Apps.Select(app => app.Application).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                DescribeSetting("InstalledAppsSetting", null, catalog == null ? SettingsTexts.AppsLooking
                    : (found == 1 ? SettingsTexts.AppsOne : String.Format(SettingsTexts.AppsMany, found)) + SettingsTexts.AppsAfter);
                int listed = bundledThemes.Length, waiting = packUpdateCheck == null ? 0 : packUpdateCheck.Count;
                DescribeSetting("AvailablePacksSetting", null, (listed == 1 ? SettingsTexts.PacksOne : String.Format(SettingsTexts.PacksMany, listed)) +
                    (waiting == 0 ? SettingsTexts.PacksAfter : waiting == 1 ? SettingsTexts.PacksWaitingOne : String.Format(SettingsTexts.PacksWaitingMany, waiting)));
                refreshAppsSetting.Enabled = refreshPacksSetting.Enabled = builtInPacksSetting.Enabled = idle;

                // The automatic choice exists only where Windows elevates without asking, and nothing waits while it is on.
                bool automatic = AutomaticSharedReapply(false);
                OfferSetting("AutomaticSharedSetting", WindowsElevatesWithoutAsking(false));
                autoSharedSwitch.Checked = automatic; autoSharedSwitch.Enabled = idle;
                DescribeSetting("AutomaticSharedSetting", null, autoSharedOff && (preferences.AutoReapplyShared ?? true) ? ReapplyTexts.AutomaticPaused : SettingsTexts.AutomaticHint);
                OfferSetting("SharedShortcutsSetting", pendingShared.Length > 0 && !automatic);
                DescribeSetting("SharedShortcutsSetting", pendingShared.Length == 1 ? SettingsTexts.SharedOne : String.Format(SettingsTexts.SharedMany, pendingShared.Length), null);
                sharedShortcutsSetting.Enabled = idle && !sharedRunning;

                OfferSetting("WebPSupportSetting", webpOffered); webpSetting.Enabled = idle && !webpInstalling;
                OfferSetting("SetupDownloadsSetting", setupOffered); setupDownloadsSetting.Enabled = !setupDownloading;

                foreach (IGrouping<TableLayoutPanel, SettingRow> section in appSettingsRows.Values.GroupBy(row => row.Section)) section.Key.Visible = section.Any(row => row.Offered);
            }
            finally { appSettingsView.ResumeLayout(true); }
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
            return new[] { "Apps starting with " + typed + all, "Starting with " + typed + all, typed + all, typed };
        }
        string FooterText(string[] forms, int room)
        {
            Font font = launcherShortcut.Font;
            Func<string, bool> fits = text => { List<string> lines = WrappedLines(text, font, room); return lines.Count <= 2 && lines.All(line => LineWidth(line, font) <= room); };
            return forms.FirstOrDefault(fits) ?? forms.Last();
        }
        // The shortcut link on the left, or the filter that was typed, and on the right the eye that shows the hidden apps and the
        // Settings gear, which stands as in Manage Icons. The text takes the lines it needs in the width they leave.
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
                int room = Math.Max(1, width - inset - link.Width - FooterGap - launcherEye.Width - gap);
                bool filtered = filterText.Length > 0;
                string[] forms = filtered ? FilterTexts(filterText) : shortcutForms;
                string words = forms.Length == 0 ? launcherShortcut.Text : FooterText(forms, room);
                if (launcherShortcut.Text != words) launcherShortcut.Text = words;
                // The filter is words to read, the shortcut a link to change it.
                LinkArea area = filtered ? new LinkArea(0, 0) : new LinkArea(0, words.Length);
                if (!launcherShortcut.LinkArea.Equals(area)) launcherShortcut.LinkArea = area;
                string about = filtered ? "" : LauncherTexts.ShortcutTip;
                if (forms.Length > 0) launcherShortcut.AccessibleName = forms[0];
                if (launcherShortcut.AccessibleDescription != about) { launcherShortcut.AccessibleDescription = about; appearanceTips.SetToolTip(launcherShortcut, about); }
                launcherShortcut.MaximumSize = new Size(room, 0);
                Size text = launcherShortcut.GetPreferredSize(Size.Empty);
                int height = Math.Max(text.Height, link.Height);
                // Lifting a limit does not resize a label: it takes its size when it is given its bounds.
                launcherShortcut.Bounds = new Rectangle(new Point(0, top + (height - text.Height) / 2), text);
                launcherSettings.Location = new Point(Math.Max(0, width - inset - link.Width), top + (height - link.Height) / 2);
                launcherEye.Location = new Point(Math.Max(0, launcherSettings.Left - FooterGap - launcherEye.Width), launcherSettings.Top);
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
