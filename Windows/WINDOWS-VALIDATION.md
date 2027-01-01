# Windows validation

Each section tells of the version it names. What has been replaced since is in the newest one.

## 1.46.0: icon changes beside the window, packs by creator - 2027-01-01

**Changes queue up.** A chosen picture goes onto the tile first. `ChangeIcons` (`BetterIcon.Work.cs`) then works off what waits, in its order, with one pack revision and one worker for everything that waits together. Whatever else changes icons or packs waits for that first. Exit hides the window and ends after the last change. Shortcuts all users share wait until four seconds after the last choice, so Windows asks for permission once.

**How long the window was held**, with 65 added apps and all packs on one PC:

| | 1.45.1 | 1.46.0 |
| --- | ---: | ---: |
| Each of five icons chosen one after the other | 597 to 644 ms | 40 to 67 ms |
| All five chosen and applied | 13 to 18 s | 6 to 11 s |
| The end of **Look now** | 0.35 to 0.46 s | about 0.2 s |

**Apps on other PCs.** **Add app...** no longer asks whether a folder or document on a network path is there, because it can't be an app. For programs on the network it asks each place once, on a thread of its own, and waits three seconds at most for all of them together. One shortcut to a PC that didn't answer held the list for more than 25 minutes before.

**Checks** (`Test-Queue.cs`, `Test-PackMenu.cs`, `Test-Foot.cs`, `Test-Beyond.cs`): the order of changes and what happens when one fails or BetterIcon is closed meanwhile, apps moved in the Launcher before a change, the menus by mouse and keyboard, and every footer size from 70% to 160% in the smallest window. The numbers of the release's own run are in its pull request.

**What can still go wrong.** If one of your own apps, or an icon file, is on a PC that doesn't answer, BetterIcon's window, **Look now** and **Apply icons...** can wait for it. An icon file that you put into a program's folder yourself within an hour of its update is taken for the update's, once.

**Not checked:** Windows 10, and other builds of Windows 11.

## 1.45.1: app updates keep your icons - 2026-12-30

**Who changed the shortcut.** Installers such as Inno Setup's and Squirrel's name the app's own icon when they write its shortcut again. BetterIcon 1.45.0 took that for somebody who had put that icon back by hand, forgot its own and left the app alone from then on. On one PC, 29 of 64 shortcuts, not counting taskbar pins, would have gone that way with the next update of their apps. The rest of the shortcut now tells:

| The app's own icon is back, and | BetterIcon |
| --- | --- |
| the shortcut was written anew: what it says about the program and its folders, with sizes and times, has changed | puts your icon back |
| the shortcut is otherwise as it was, but the program was replaced after the shortcut got your icon, within an hour of when the shortcut was saved | puts your icon back |
| neither, as after **Change Icon...** in Windows' own window | leaves it, and the app counts as restored |

**Checks** (`Test-Windows.ps1`): each way an update writes a shortcut, and each way a person changes one. Beside them, probes of their own read copies of 490 shortcuts of one PC, went through Windows' own **Change Icon...** window in six situations, and compared the shortcuts before and after two real updates, BetterIcon 1.44.0 to 1.45.0 and Fireflies 2.1.2 to 2.1.3. Each got the answer it should.

**Shortcuts all users share** wait for permission. If you gave one the app's own icon, that now also lasts through the app's next update, as long as the BetterIcon of every Windows account has seen it by then. One that hasn't can put the pack's icon back, for everyone.

**What can still go wrong.** An installer can open the old shortcut, save it again and copy a program that was built more than an hour before: the icon goes, and **Apply icons...** with its pack brings it back. An app can write the same shortcut a second time later on. And if you pick an app's own icon within an hour of an update that ran unseen, or while BetterIcon isn't running and the app is updated before it runs again, BetterIcon undoes that once. An update can also give its shortcut an icon file that is neither the program nor the one from before. BetterIcon takes that for your own choice, and so does **Apply icons...**. Choose the program's icon in Windows' **Change Icon...** window first, then click **Apply icons...**.

**The numbers** of the release's own run are in its pull request.

**Not checked:** Windows 10, and other builds of Windows 11.

## 1.45.0: room for 500 added apps - 2026-12-30

**Every app of one PC**, by a probe of its own on a private desktop, with copies of the PC's 590 shortcuts and none of its settings. **Add app...** listed 454 apps, 58 of them from the Microsoft Store. The first 64 were added, then one more in the window as a user does it, then all the others. Every app got its tile and none was refused. 82 more rows are gray, each with its reason. Most are documents and folders. That PC has 64 added apps of its own. A search for the name of each shows it as added, 12 of them beside another row with the same words in its name.

**500 apps** (groups `beyond` and `saved`). The names of the added apps reach the worker in one environment variable, which holds 32,767 characters. 500 names of 64 characters, the longest allowed, are 32,499. With 520 made-up apps on a test PC a look at the apps takes 1.8 s with 500 of them added, and 1.2 s with 64.

**Windows Installer's shortcuts** (group `beyond`). `MsiGetShortcutTargetW` answers only on a thread with a COM apartment of its own (STA). BetterIcon also reads shortcuts on other threads, where the picture on such a shortcut then passed for its program. It now asks on a thread that gets an answer. 627 shortcuts of one PC, 13 of them Windows Installer's, read the same on both kinds of thread. Apps that were remembered by such a picture are mended at the next look.

**A mouse button that somebody holds as the checks begin.** The checks run on a desktop of their own, which never hears that the button was let go, and BetterIcon waits for that before it changes its tiles. `Test-PackEditions.ps1` once stood still at its first window for that reason. The suites now begin with no button held. On the desktop a user sees, a program hears it at once, as one written for this question showed.

**The numbers** of the release's own run are in its pull request.

**Not checked:** Windows 10, and other builds of Windows 11.

## 1.44.0: icons in ArtCraft Launcher - 2026-12-27

**ArtCraft Launcher** (`Test-LauncherIcons.cs`, group `devbuilds`). From version 0.21 on it shows a picture of the user's choice for an app, from `%APPDATA%\ai.storyteller.artcraft-launcher\data\app-icon-overrides`, and reads that folder as it starts. BetterIcon fills it a moment after icons change. With **Update app shortcuts** on, the Launcher also puts a copy of its picture on the user's own shortcuts. The suite plays its part, by the source of version 0.21.3.

**Beside the real Launcher**, a portable copy of version 0.21.3 with a profile of its own, on a test PC with Windows 11:

| The Launcher starts | What happens |
| --- | --- |
| With BetterIcon's pictures | It puts its copy on the test shortcut after about a second. BetterIcon puts its own shortcut back, byte for byte |
| Once more | The same |
| After the original icons were restored | The shortcut is as it was before BetterIcon, none of BetterIcon's pictures is left, and the Launcher changes nothing |

**Its cards** then show the pack's icons, sharp and in their own colors, and in gray for the apps that aren't installed. That was looked at with a pack of 24 icons and eight apps it took for installed.

**The numbers** before the version number was set: `Test-TrayUI.ps1`, all 16 groups, 1,654 and `Test-Tray.ps1` 38, `Test-Windows.ps1` 239, `Test-TaskbarPins.ps1` 20, `Test-TaskbarWindows.ps1` 36, `Test-ProjectFileIcons.ps1` 94, `Test-PackEditions.ps1` 116 and with `-Refresh` 18, `Test-PackCatalog.ps1` 80, `Test-AppInstaller.ps1` 488 and `Test-InstallerLifecycle.ps1` 14, none failed. Those of the release's own run are in its pull request.

**Not checked:** Windows 10, and other builds of Windows 11.

## 1.43.0: Microsoft Store apps, names of your own, colors - 2026-12-27

**Microsoft Store apps** (group `beyond`, with `loading` and `Test-TrayUI.cs`). Every update moves such an app to another folder, so BetterIcon goes by the ID that Windows knows it by, such as `Microsoft.WindowsCalculator_8wekyb3d8bbwe!App`. Where the shortcut may be was tried on the real taskbar of a test PC with Windows 11 build 26300, with Calculator:

| Where a shortcut to the app is | What happens |
| --- | --- |
| In the Start menu, of any kind and with any icon | The open app's button on the taskbar is an empty gray square, until the shortcut is gone |
| In the Start menu, as `explorer.exe shell:AppsFolder\<ID>` with the app's own ID | It opens itself without end: about 90 Explorer processes in 20 seconds |
| In a folder of BetterIcon's own, as now | Start and the taskbar show the app as before |

- **Opening one** was tried by hand on that PC's own desktop, with the code of the built program. From BetterIcon's shortcut Calculator opened in 0.7 s, again after the shortcut had another icon, and no Explorer process stayed behind. A click then brought the open app in front of another window, as it does Notepad. The suites can't do this, because Windows opens these apps on the visible desktop only. They check everything up to that point, with the Settings app that is part of Windows.
- **The list of them** takes 0.8 s on a PC with 576 programs, beside the shortcuts. One app is looked up by its ID alone.

**Names of your own** (`eye`, `loading`, `devbuilds`). A name shows on the tile, in its tooltip and in the tray's list. The shortcut isn't written, and the packs go by the app's own name. The usual order follows the names that show, the user's own order stays, and typing finds an app by both names.

**Colors** (`Test-Appearance.cs`). In all 20 looks the words keep a contrast of at least 7:1 and everything else at least 4.5:1, on the page and on a band in Settings. Grayscale and High contrast stay without color.

**The numbers** before the version number was set: `Test-TrayUI.ps1`, all 16 groups, 1,645 and `Test-Tray.ps1` 38, `Test-Windows.ps1` 239, `Test-TaskbarPins.ps1` 20, `Test-TaskbarWindows.ps1` 36, `Test-ProjectFileIcons.ps1` 94, `Test-PackEditions.ps1` 116 and with `-Refresh` 18, `Test-PackCatalog.ps1` 80, `Test-AppInstaller.ps1` 488 and `Test-InstallerLifecycle.ps1` 14, none failed. Those of the release's own run are in its pull request.

**Not checked:** Windows 10, and other builds of Windows 11.

## 1.42.2: shortcuts are written in place - 2026-12-25

**What was wrong.** Up to 1.42.1 a change put a new file in the place of a shortcut (`File.Replace`). Windows first gives the old one another name, such as `PhotoCraft.lnk~RF1a2b3c.TMP`, and then deletes it. Explorer follows a file that gets another name, so its list of the taskbar pins named a file that was gone.

**On a real taskbar**, a test PC with Windows 11 build 26300, with pinned stand-ins whose icons are plain colors, so that a picture of the taskbar tells which icon it shows:

| How the icon was changed | The pin | Its place on the desktop | The new icon on the taskbar |
| --- | --- | --- | --- |
| `File.Replace`, as 1.42.1 does | lost 21 of 21 times | lost | mostly |
| Written into the file that is there, as now | kept 36 of 36 times, also three at once | kept | 36 of 36 times, within a second or so |

- **What Explorer is told.** For a pin that shows an icon, the message for a changed file (`SHCNE_UPDATEITEM`) does nothing, also after Windows' own way to save a shortcut. The one for another name (`SHCNE_RENAMEITEM`), with the pin's own name twice, makes the taskbar draw it. An empty icon needs the first message. BetterIcon sends both, the name first (`ShellLink.News`).
- **Lost pins** (`TaskbarPins`). At its start BetterIcon looks for names with `~RF` in Explorer's list whose shortcut is still in the folder, and tells Explorer that the file has its own name again. That brought a lost pin back 13 of 13 times, and no file is touched. Two of them had been blank for hours, on the PC where this was found. Once Explorer has started anew, as after a sign-in, it has let go of the pin, and pinning the app again is what helps.
- **The Start menu** keeps an icon for longer, whichever way the shortcut was written. This is as before.

**Ended by force.** A program that did nothing but write shortcuts was ended 150 times in the middle, with the old way and the new. The old one left 12 shortcuts missing and 58 moved aside. The new one left none of either, but 27 with a rest of longer old contents behind the new ones. They open and show the right icon, and the next look after app updates cuts the rest off (`NextShortcut.RemoveLeft`). The real worker was ended 60 times, ten of them in the middle of a change. The next look and Apply put everything in order, and every original came back byte for byte.

**Checks.** `Test-Windows.ps1`: an Apply and a Restore write into 12 shortcuts, and none is moved aside, renamed or made anew; two half done shortcuts are finished. `Test-TaskbarPins.ps1`: the names of lost pins in a list of made-up bytes, and the two messages. No suite pins anything: Windows lets only a person do that, so the taskbar was tried by hand.

**The numbers** on 1.42.1 with this change, before the version number was set: `Test-TrayUI.ps1`, all 16 groups, 1,547 and `Test-Tray.ps1` 39, `Test-Windows.ps1` 239, `Test-TaskbarPins.ps1` 20, `Test-TaskbarWindows.ps1` 36, `Test-ProjectFileIcons.ps1` 94, `Test-PackEditions.ps1` 116, `Test-PackCatalog.ps1` 80, `Test-AppInstaller.ps1` 488 and `Test-InstallerLifecycle.ps1` 14, none failed. Those of the release's own run are in its pull request.

**Not checked:** Windows 10, and other builds of Windows 11.

## 1.42.0: one window before a change, and a quicker app - 2026-12-24

**One window before a change** (groups `scopes` and `filetypes`). An Apply or a Restore of app or file icons is asked for in `IconChangeDialog`: the sentence and its count, the box for the shortcuts all users share, the list with the reason for everything that stays, each whole at four text sizes. No window opens where nothing would change. After a No to Windows the shared shortcuts, the records and the settings are the same byte for byte, and Windows is asked once for all apps that leave together (`beyond`).

**Switching to open apps.** A tile brings its app's window forward (`RunningApp`). The checks use windows of stand-in programs: which window belongs to which app, also behind a linked folder and for apps that start through an updater, one that can't be told apart, one that is minimized, and Shift for another one.

**Added apps are programs** (`beyond`). Two programs with one name or the same letters, a program that moved, one on a drive that isn't there, and shortcuts that 1.39 to 1.41 changed by mistake, which get their own icon back once.

**The window reads the shortcuts itself.** `BetterIcon.Plan.cs` has the rules once, for the window and the worker. Both are asked about the same shortcuts in every state and have to give the same answer (`scopes`). The worker for a change starts with the question, changes nothing without a yes and reads everything again after it (`Test-Tray.ps1`).

**Speed is counted, not timed** (`Test-Speed.cs`, group `speed`). How often a picture is decoded, a grid painted, a shortcut read or a worker started, and which timers run while the window is hidden. Each check was seen to fail with its change taken out. The scaler that makes the icons is compared with Windows' own at every size from 16 to 256 pixels, with pictures that aren't square among them.

**Timed once** on a test PC with 24 threads on December 24, 2026, with 69 apps, 74 shortcuts and a pack of 74 icons, against `ee2c277a`, the last commit before the work on speed. Medians of five runs or more.

| What a person does | Before | After |
| --- | ---: | ---: |
| Log in, until a click opens an app | 2.19 s | 0.52 s |
| Open the Launcher for the first time | 146 ms | 33 ms |
| Click a tile, until its app comes forward | 510 ms | 4 ms |
| Open Settings just after that first time | 294 ms | 196 ms |
| Choose another pack of 74 icons | 1.46 s | 0.16 s |
| Apply, until the question | 5.95 s | 0.11 s |
| Apply, after the yes | 9.44 s | 0.50 s |
| Restore, until the question | 1.92 s | 0.08 s |
| Restore, after the yes | 1.99 s | 0.42 s |
| Change one app's icon | 5.29 s | 0.84 s |
| Start with nothing new, until all work has ended | 18.9 s | 2.0 s |
| Memory after five minutes out of sight | 120 MB | 73 MB |
| Open Manage Icons in the first seven seconds after a login | 219 ms | **374 ms** |

The last row is slower on purpose: a start draws the Launcher alone, and Manage Icons some seconds later.

**The numbers of the last whole run**, December 24, 2026, before the version number was set. Those of the release's own run are in its pull request.

| Suite | Passed | Failed | Computer |
| --- | ---: | ---: | --- |
| `Test-TrayUI.ps1`, all 16 groups | 1,545 | 0 | two test PCs |
| `Test-Tray.ps1` | 39 | 0 | a test PC (38 where PowerShell 7 is missing) |
| `Test-Windows.ps1` | 233 | 0 | a test PC |
| `Test-ProjectFileIcons.ps1` | 94 | 0 | a PC, from the built installer |
| `Test-PackCatalog.ps1` | 80 | 0 | a PC, from the built installer |
| `Test-PackEditions.ps1`, and with `-Refresh` | 116 and 18 | 0 | a PC, from the built installer |
| `Test-TaskbarPins.ps1` | 18 | 0 | a PC, from the built installer |
| `Test-TaskbarWindows.ps1` | 33 | 0 | a PC, from the built installer |
| `Test-AppInstaller.ps1` | 488 | 0 | a PC, from the built installer |
| `Test-InstallerLifecycle.ps1` | 14 | 0 | a PC, from the built installer |
| The Mac's suite | 1,383 | 0 | a test Mac |
| Linux' suite, and with `--mutter-resize` | 764 and 35 | 0 | a Linux PC with ARM64 |

**What older sections call otherwise.** The dialog with **Everywhere**, **Current user** and **All users**, the reviews and the windows with results are gone. So are the refresh buttons: the lists follow by themselves, and **Look now** in Settings looks at once. The item **Choose icon...** is **Change icon now...** on a tile and **Edit icon in pack...** in the preview. A hidden app opens from its faint tile. A click counts as the button comes up, not after the time for a second one. The kept list of apps and packs has a number for its form and also serves the first start after an update.

**Known and left.** A shortcut that another program holds for longer than half a second keeps the icon it has, and BetterIcon says why.

**Not checked:** a screen reader, a real high contrast theme, and a start right after Windows has started.

## 1.37.0: the findings of the QA session - 2026-12-16

**What Windows had too.** Of the 14 bugs the QA session found on the Mac and Linux (`BetterIcon QA 2026-12-16/FIX_HANDOFF.md` in the workspace), BI-05, BI-06, BI-09, BI-11, BI-12 and BI-14, and BI-08, BI-10 and BI-13 in a related form. Of the usability points UX-01, UX-02, UX-03 and UX-06, and Escape during a drag. All are fixed, as on the other two systems.

**What the reviews found.** Two reviews by somebody who had not written the fixes found 28 more faults, real ones all, and all fixed. Among them: after every piece of work the keys were on the version's link, so Return opened GitHub, and an open pack list jumped when a pack arrived, both since earlier versions; the clean-up would have deleted the only good copy of an image a personal pack had lost; a new app whose image in the pack was damaged got Windows' refusal as its reason; and a whole SVG from Illustrator, a PNG named `.ico` and a ZIP with a password were called damaged.

**Also in 1.36.2, fixed.** **Everywhere** stopped with an error when one location had nothing to change. `install.ps1 -WhatIf` and `uninstall.ps1 -WhatIf` changed shortcuts. Return held down on **Apply icons...** went on through the review. With larger text the question before a downloaded pack is removed was cut off.

**Checks.** The whole run on the final state, `Test-TrayUI.ps1` 1,189, `Test-Tray.ps1` 33, `Test-Windows.ps1` 198, `Test-AppInstaller.ps1` 488, `Test-PackEditions.ps1` 110 and 21 with `-Refresh`, `Test-PackCatalog.ps1` 80, `Test-ProjectFileIcons.ps1` 94, `Test-TaskbarPins.ps1` 14 and `Test-TaskbarWindows.ps1` 22, none failing. The reviewers' own probes ran against it again: the keys after work, a pack arriving under the pointer, the editor by keyboard, every message at 100 to 250% scaling, whole each time.

**Known and left.** A downloaded file is judged by its beginning and its end, so one that changed in the middle is still taken for good. Linux and the Mac read the whole file.

**Not checked:** Narrator, a real high contrast theme, and scaling of 150% or more on a screen.

## 1.37.0: hidden apps in the Launcher - 2026-12-16

**The eye.** `EyeToggle` in `BetterIcon.Eye.cs` is a check box drawn as a button, 8 pixels left of the gear and as large. Its state, `revealHidden`, belongs to the open window: `ShowPopup` closes it, and nothing saves it. A click filters the tiles there are and repaints. It reads no app or artwork, writes no preference and does not build the tray menu.

**One list of tiles.** `RenderApps` makes a tile for every app in the user's order, the hidden ones too (`OrderedLauncherEntries`, `LauncherTile`). The grid shows those that match the filter and are not hidden, or all of them while the eye is open. The tray menu goes on with `LauncherEntries`, which leaves the hidden ones out. Hiding and showing an app mark its tile. Before, showing one read every icon again.

**Faint, also in black and white.** `LauncherGridView` draws a hidden app's icon in gray at 32% over the background, so its light and its dark parts both move toward it. Its name takes the faintest mix of text and background with a contrast of at least 4.5. Under the pointer and in focus a frame marks it and the icon stays as it is.

**It does not open.** `LaunchSelected` and `Launch` both refuse a hidden app. The second click of a double-click that made the tiles change places is not taken for a click on the app that is there then (`Settle`). That is decided as the button goes down (`strayPress`): Windows' list reports a click on an app only after the double-click time, half a second, when the moment in question has long passed. Windows' own list, which screen readers read, holds the name with ", hidden".

**Order.** An app that is moved changes places among the apps that are shown (`PlaceShown`). A hidden app, and one that is not installed at the moment, keeps its own place in the saved order. The orders that 1.35 and 1.36 saved leave out the apps that were hidden then. Each of those gets a place after the app that usually comes before it (`PlaceHiddenInOrder`), or the eye would show them all at the end, out of sight. When the eye opens and no hidden app is in view, the grid goes to the first one.

**In a narrow window** the shortcut's text takes two lines at most: "Launcher shortcut" with the keys, then "Shortcut" with them, then the keys alone, at last broken after a plus sign, or "Shortcut unavailable". The smallest window still shows a whole row of icons.

**The apps read again.** The app in focus and the place the grid is scrolled to are there again afterwards (`HoldPlace`, `ReturnToPlace`). Before, the grid went to the top and nothing was selected.

**Also fixed.** After 25 days without a restart Windows' clock turns negative. `OnItemActivate` compared it with a sign, and a click on an app then opened nothing, for up to 25 days or until an app was dragged. That was so since 1.35.0.

**Checks.** `Test-Eye.cs` has 32, with 24 apps of which four are hidden, as in the design: 20, 24 and 21 apps with the tray menu's count; what a click on the eye leaves alone; clicks, double-clicks and Enter on hidden and other apps against a probe's receipts, also right after the apps changed places and with Windows' clock past its turn; the menu by pointer and by key, also when the app changed meanwhile; Space, Enter, typed letters and Escape; the pixels of a white, a black and a red icon; the place the grid is scrolled to; busy, refresh, tabs, a new window and a new start; hiding, arranging and showing again; an order saved by 1.36, an app installed since, and two apps with one name; no hidden app, the last one, all of them, one that is not installed, and a developer build beside its stable app; the foot at 1800, 1000 and 300 pixels. The pictures were compared with the four mockups in dark and light with Skewd and Ink, with names off and with 160-pixel icons. A turn of the eye with its paint takes 16 ms.

**Not checked:** Narrator, a real high contrast theme, and scaling of 150% or more on a screen.

## 1.37.0: updates from within BetterIcon - 2026-12-16

**What was built.** `BetterIcon.Updates.cs` reads the project's release pages: the newest tag, the checksum of its Setup and the notes since the running version. `BetterIcon.Updates.UI.cs` has the note beside the version, the dialog, and the update: download, checksum, Setup, and what the next start says. Setup got the other half: `/RELAUNCH`, a refusal's reason in its log, and the old version opened again when the new one cannot be installed. WINDOWS.md, **Updates in place**, lists what later releases must keep.

**A whole update, with the real Setup.** Two isolated test Setups, 1.36.2 and the same program as 1.37.0, and a stand-in for GitHub on this computer. The program was pressed from outside on a private desktop. From **Update now** to the new version's window took 8 to 11 seconds, of which BetterIcon was closed for 6 to 7. The settings, the login entry and a taskbar pin followed. With a file of the new version held open, Setup failed, the old version opened again and offered the update with the reason, and a second try worked. A copy of the old version opened while Setup was at work made way for the new one.

**What the reviews found**, all of it fixed and now checked:

- A proxy that refuses to connect answers in its own name, before any certificate. .NET handed that answer on like GitHub's, so a hostile one could have named a release, its checksum and its file. Curl, which asks first, never did.
- Inno Setup's protection against junctions passes to the programs it starts. A BetterIcon opened by Setup, and every app opened from it, could not use folders behind junctions.
- Escape in the dialog undid an earlier skip. A dialog that Windows closed left the download running. The window hid when the dialog closed, if another window of the program had been active.
- At 200% scaling the note pushed the gear out of the window. The version now takes a short form there.
- Setup read shortcuts through WScript.Shell, which cannot read one in a folder whose name has letters outside the PC's code page. It would have refused every update there.

**Checks.** `Test-AppUpdate.cs` has 66, in `Test-TrayUI.ps1`. A server on this computer answers like GitHub, through Windows' own HTTP service, so a firewall has no new program to ask about. `BETTERICON_TEST_DIRECT=1` adds 14 for the way without curl, among them eight proxies that refuse. `Test-AppInstaller.ps1` has 82 more (488): an update in place with the exact switches a copy sends, one that fails, the try after it, the login entry, taskbar pins, and the processes' protection.

**Not checked:** a real taskbar pin, an update from the published GitHub release (the pages were read, and a published Setup was downloaded and checked, but not run), and Windows 10.

## 1.36.2: the window's shadow, and icon sizes - 2026-12-15

**The shadow.** Windows draws none for a window with a region, so `WindowCorners` draws it. The four corner windows grew to hold the shadow around their corner, and four more lie along the sides. `WindowCorners.Shadow` is a Gaussian blur of the window's shape: black at 40%, reaching 56 pixels at 100% scaling and 16 pixels lower than the window, the known extent of a Mac window's shadow. It grows with the display scaling. The window's own pixels stay clear, and the pixels the curve crosses lie over the shadow. It is left out when **Show shadows under windows** is off, in high contrast, and for a window too small for its corners to stay apart.

**Checks.** `CheckSmoothCorners` in `Test-TrayUI.cs` has four new ones: the eight pictures together against a plain blur of the whole shape at 96 and 144 dpi, with no gap and no overlap; leaving the shadow out; a window too small for it; high contrast. The earlier ones now look at all eight windows. A probe showed a plain window with the shadow on the real desktop over two backdrops and read it back: at most 1 of 255 from the intended shadow, before and after a move and a resize, and nothing left behind when it hid. A resize takes about 4 ms. Not checked: the popup itself on the screen, and a second monitor with another scaling.

**Icon sizes, reported for the Mac.** Measured as the longer side of what shows of an icon, as a share of its canvas:

| | System's app icons | ArtCraft's own icons | App packs |
|---|---|---|---|
| macOS | 0.805, every one | 0.805 | 0.774 to 1.000 |
| Windows | no common size, half of them 0.91 to 1.00 | 0.855 to 1.000 | the same |
| Linux (Yaru) | 0.875 | 0.854 to 1.000 | the same |

On Windows and Linux BetterIcon puts artwork on as it is drawn, and it matches the icons it replaces. On the Mac those have the system's margin and the artwork did not get one. `Artwork.png(fill:)` now gives it one for apps. All 851 app images of the packs come out between 0.803 and 0.806 there, centered to 0.001. File type icons stay as drawn: most fill 0.83 to 0.94 of the height, and the Mac's own document icons 0.857 to 0.925.

## 1.36.1: smooth round corners - 2026-12-15

**What was wrong.** The window's outline was a window region. A region takes or leaves whole pixels, so the 32-pixel curve came out as steps. The corners Windows rounds smoothly by itself are 8 pixels, and it leaves a window with a region alone.

**What changed.** `WindowCorners` works out how much of each corner pixel the curve covers (`Coverage`). The region keeps the pixels covered whole (`Inside`). The 59 pixels the curve crosses in each corner are drawn by a 32-pixel layered window of their own, in the window's color and as opaque as they are covered (`Draw`), which Windows blends with what is behind. The four belong to the popup: they lie just above it and under its dialogs, take neither clicks nor the focus, stay off the taskbar, and follow it when it moves, changes size, hides, or changes theme (`Follow`, called at `WM_WINDOWPOSCHANGED` and `OnBackColorChanged`).

**Checks.** Eight in `Test-TrayUI.cs` (`CheckSmoothCorners`): the curve's area, every corner pixel drawn once by the window or its corner at three sizes, hiding, minimizing and returning, the place under dialogs, a window made again, and the color in each theme. Those run on a private desktop and do not read the blended screen. A separate probe showed a plain window with these corners on the real desktop and read it back: no pixel of the curve was more than 1 of 255 from a smooth one, over a dark and a light backdrop, before and after a move and a resize, and nothing was left behind when it hid.

## 1.36.0: lists that grow by themselves, and faster downloads - 2026-12-11

**Apps and file types from two files.** `ArtCraftApps.json` names BetterIcon's apps, with the identifiers ArtCraft Launcher's catalog gives each, and `ProjectFileTypes.json` its file types. The module reads both beside itself and the tray carries both inside its program, so the five written-out lists of apps are one. A refresh and the background check fetch main's copies of the two files at the revision they found (`Update-PublishedLists`), by the raw files, and keep them under `pack-catalog\published`. The tray adds what its own lists lack (`PublishedLists`, `ArtCraftApps.Use`, `ProjectFormat.Use`) and tells every worker (`WorkerRequest.Apps` and `FileTypes`).

**What a published entry may do.** It may add an app whose name has the form of an ArtCraft app's, and a file type that BetterIcon does not list, for an app it knows. A file type is refused when a system runs, installs or follows it when opened (73 extensions across Windows, macOS and Linux, among them `.exe`, `.lnk`, `.js`, `.ps1`, `.app`, `.command` and `.desktop`; the same list in every app), when a file class it names is not an ArtCraft app's own (each must carry "craft" in its name, as all 46 of BetterIcon's do), or when its fallback or an alias is not free. An entry for a file type BetterIcon lists is ignored whole. At most 64 apps and 256 file types are added.

**The pack list follows the lists.** `latest.tsv` holds the artwork of the apps and file types the worker knew when it read main's file list. `latest-lists.txt` keeps what it was read with; a refresh with other lists reads it again at the same revision, and the tray asks for that once when a refresh brought new lists.

**One run of curl for a pack.** `Install-BetterIconDownloadedPack` hands every file a download still needs to `Invoke-PackFetch`: one `curl.exe`, eight files at a time where it is 7.66 or later, reading the addresses from a list in the download's own folder. A file that did not arrive whole is asked for again by itself, as every file was before. Measured in the worker the tray starts, with a state folder of its own: Skewd (24 files, 4.7 MB) 11.0 s before and 4.7 s after; Pøziel's Solid ArtCraft App Dark (14 files, 0.1 MB) 7.8 s and 4.6 to 5.5 s; Cardboard's file types (104 files, 7.1 MB) 6.6 s after. Of what is left, about a second is Windows PowerShell and the module starting and 1.4 s the first reading of the 3,277-line pack list.

**Read once.** A worker read the pack list before and after a download, 1.2 s each time. `Read-PackSnapshot` now keeps a long list it has read, by its text, and gives each caller pack objects of its own (0.06 s for the second reading). `Get-AppName` and `Get-CatalogAsset` keep their answers until the apps or the file types are set again.

**On the Mac and Linux.** The pack helper reads its apps from the staged `Catalog/ArtCraftApps.json` (a compiled copy stands in where it is missing, and a Go test keeps the two equal), keeps main's lists in `pack-cache/published` at `refresh` and `check-updates`, takes the same entries (`useLists`, `publishedFormats`) and reads the file list again at a refresh when what they add changed (`catalog-<seed>.lists`). Linux (`use_known_apps`, `further_formats`) and the Mac (`Craft.useKnown`, `Lists.further`) add the same apps and file types; the Mac takes new file types as it starts. Developer builds of an app ArtCraft does not make are found by the IDs its entry gives: `<MacBundleId>.nightly` on the Mac, `<FlatpakId>.nightly` for a Flatpak or a package's menu entry on Linux. The helper fetches a download's files eight at a time and reads the revision from Git's listing too.

**The revision without the API.** `Get-PublishedBranchRevision` reads Git's own listing of the branches (`info/refs?service=git-upload-pack`, 11 KB, 0.2 to 0.3 s), which serves main and the previews branch in one request, and asks GitHub's API only when the listing cannot be had or does not name the branch. The list of every published file still comes from the API, once per revision.

**Checks.** `Test-PackCatalog.ps1` has nine more (78): the kept answers, a list read twice, what one run of curl is not asked for, the two files as the lists, a further file type, the kept lists and the ones that are refused, the pack list read again, and the revision from the listing. `Test-FileTypes.cs` has eight for what the tray takes from published lists and what it refuses.

## 1.35.1: a drag that holds - 2026-12-11

**What was wrong.** WinForms' `ListView.WndProc` (.NET Framework 4.8) sets `CaptureInternal = false` as it handles messages, among them `WM_MOUSEMOVE`. `LauncherGridView` took the mouse in `OnItemDrag`, and the first move of a real drag released it: `OnMouseCaptureChanged` ended the drag, and the button coming up found nothing carried. The checks passed because none sent a move through the window after the drag began.

**What changed.** While an app is carried, `LauncherGridView.WndProc` handles `WM_MOUSEMOVE` itself, without the base handler, and `WM_LBUTTONUP` before it. The drag check in `CheckLauncherFeedback` now sends two moves through the window after the drag began, the first to a wrong place, and requires the app to stay carried with the mouse held; before the fix it failed. The user confirmed the fix on the test PC.

**The pack list** also gained eight Pøziel packs (pull request 90), 14 app icons each: 55 packs, 39 of them app packs, 626 app icons. `Test-Packs.cs` and the catalog check in `Test-TrayUI.cs` follow.

## 1.35.0: hidden apps, the user's order, and one gear - 2026-12-10

**What is kept.** `Preferences.HiddenApps` and `Preferences.AppOrder`, lists of `LauncherForm.EntryKey`: an entry's name in the Launcher, with `dev:` in front for a developer build, compared without regard to case. A name, not a shortcut's path: the Launcher's entry for an app can move between its Start menu and desktop shortcuts. `LauncherEntries` leaves the hidden out and sorts the rest by their place in the order; an entry the order does not name follows, in its usual place among such. The tray menu's launch list is built from the same entries.

**Nothing is read again.** Hiding takes the app's tile out of `appTiles`, and a move changes its place there; `FilterApps` then puts the tiles back in the grid with the artwork they have (`HideApp`, `ReorderApps`). Showing an app again and resetting the order do render the apps, since a tile that was not there needs its artwork. Neither is on the path of a tab switch: `D:\tmp\bi-dev\tabprobe` gives the same medians as for 1.34.1 (to Manage Icons 46 ms against 50, to the Launcher 23 against 26, in runs minutes apart).

**The drag.** The native list reports a press that became a drag (`OnItemDrag`). `LauncherGridView` then takes the mouse, shows a bar where the app would go (`DropIndex`, `DropMark`: in front of the first app whose middle is right of the pointer on its row), and raises `Reordered` when the button comes up. The carried app is drawn pressed. Letting go is not a click: `OnItemActivate` is skipped for a quarter second. Off while a filter is typed (`CanReorder`) and while an operation runs. Not done: the grid does not scroll by itself when an app is carried to its edge.

**The Settings rows.** `HiddenAppsSetting` with **Show all**, the list `HiddenAppsList` under it with one **Show** per app (rebuilt only when the hidden apps change), and `AppOrderSetting` with **Reset**. They are part of the page that is built when it is first opened. The Launcher's section is therefore always shown.

**The gears.** Both are 44 x 44 with a 32 pixel picture. The Launcher's foot is as tall as the gear, the shortcut shares its middle and wraps beside it, and the tab's lower padding is 12 as Manage Icons' foot has, so the two gears are equally far from the window's corner (a check compares them).

**Checks.** `LauncherChoiceTests` (12), the gear check in `SettingsTests`, and `CheckLauncherFeedback`, whose press that turns into a drag now moves the third app in front of the first with real mouse messages. Changed with the behavior: a developer build's menu, the compact Launcher's size, the rows that are always offered. Test-TrayUI: 963.

**macOS and Linux** have the same three changes in their shared page (`macOS/Web`): the menu item, a drag by pointer events with a bar (`#dropMark`), the two Settings rows, and a gear of the size and place of the one in Manage Icons. The apps keep `hiddenApps` and `appOrder` in their preferences by the same names as here, and the menu bar's launch list follows on the Mac. The Mac's Launcher also shrinks to 300 x 260 now; Linux keeps 300 x 240. Their suites: macOS 614, Linux 394 and 16.

## 1.34.1: a tab switch that is drawn once - 2026-12-10

**What was wrong.** With different saved sizes for the two tabs, a click on **Manage Icons** showed the tab at the Launcher's size, then resized the window, then set the tab headers' width. `TabControl.ItemSize` applies a width by resizing the whole control twice. The tab's contents were laid out about seven times, twice at the Launcher's size, and the window stood at its new size with old pixels in it until that was over.

**What changed.**
- The window takes the incoming tab's bounds in `TabControl.Selecting`, before the tab shows (`RestorePageAtDivider(e.TabPage)`), no longer in `SelectedIndexChanged`.
- `ApplyPageBounds` holds the layout of the window, the tab control and every container of the tab, sets the bounds before the new minimum size (a larger minimum set first resized the window by itself), and then lets each container lay out once: from the inside out when the tab has the size it was last arranged at, from the outside in when it has a new one (`arrangedAt`).
- `SizeTabs` sends `TCM_SETITEMSIZE` itself instead of setting `ItemSize`.
- The tab control's painting is held (`WM_SETREDRAW`) until the layout is over, and then the window and all its children are painted in one call (`RedrawWindow` with update now). The tab control is a child window that covers the window but for its edge: holding the painting of the top window itself would let what is behind it show through.
- `PrepareManageIcons`: 400 ms after the window first shows on the Launcher, Manage Icons' controls get their windows and are arranged at the size the tab will have, so the first switch does not pay for either.

**Measured,** with `D:\tmp\bi-dev\tabprobe` (a private desktop, copies of this PC's 16 ArtCraft shortcuts and downloaded packs, Launcher 840 x 648, Manage Icons 1076 x 807, icon size 104; from the click until the last paint, median of 8 switches, several runs):

| Switch | 1.34.0 | 1.34.1 |
|---|---|---|
| To Manage Icons | 215 to 265 ms | 41 to 47 ms |
| To Manage Icons, the first after a start | 229 to 327 ms | 73 to 76 ms |
| To Launcher | 32 to 43 ms | 20 to 25 ms |

In 1.34.0 a switch to Manage Icons ran 233 layouts and painted 35 windows one after another once the click was over. In 1.34.1 it runs 20 layouts and everything is painted before the click returns.

**Checks.** Three new ones in `CheckTabWindowSizes`: the window takes Manage Icons' size once, before the tab shows; Manage Icons is arranged at its own size only; it is painted whole when the click is over. The first of them found the minimum-size resize.

**Not measured:** a screen's own frames. The times are of the program's work, not of what a camera would see.

## 1.34.0: a Settings page, and a short tray menu - 2026-12-09

**What moved.** The tray's right-click menu had grown to some twenty items. It now holds **Open BetterIcon**, **Launch an ArtCraft app**, **Manage Icons...**, **Settings...** and **Exit BetterIcon**, and **Apply your icons to shared shortcuts...** only while shared shortcuts wait (`BuildTrayMenu`, `AddSharedReapplyItem`). The Settings page (`BuildAppSettings` in `BetterIcon.Window.cs`) holds the rest in five sections: General (Open at login, the Launcher shortcut), Launcher (the two developer build switches), Apps and icon packs (Refresh for the installed apps and for the available packs, Restore for the built-in packs), Shared shortcuts (the automatic choice, and Apply while some wait) and Downloads (WebP support, what was chosen in Setup). Each row runs what its menu item ran: `ToggleOpenAtLogin`, `ChangeHotkey`, `ToggleDeveloperBuilds`, `ToggleDevTag`, `RefreshInstalledApps`, `ReadCatalog(true)` with `RestoreChosenPacks`, `RestoreBundled`, `ToggleAutomaticShared`, `ReapplySharedIcons`, and, after opening Manage Icons as the menu did, `InstallWebPSupport` and `ProcessSetupDownloads`. **Change icon theme** with its pack preview, **Pack actions** and **Restore original icons...** left the tray without a new place: Manage Icons has the two pack lists, the app pack list's own menu and **Restore app defaults**. The user approved this layout and the menu before and after on December 9, before any of it was built.

**The page.** `appSettingsView` is one more child of the window, docked to fill it as the tabs are, and shown in their place. `ShowAppSettings` remembers the tab it came from, selects Manage Icons underneath so that the window takes that tab's size, and hides the tabs. A hidden window opens on the page at that size at once: `ShowPopup` takes the tab to open on. **Back** and Escape (`HandlePopupKey`) call `CloseAppSettings`, which shows the tabs again and selects the remembered one. A window that hides leaves the page, and so do `ShowPopup` and `ShowSettings`, which choose the tab themselves. While the page is open, typing filters nothing and Ctrl with the wheel changes no icon size. The loading bar stays in front of the page, and the page's foot repeats the status line of Manage Icons, which it covers. A gear at the lower right of each tab opens the page: a button that draws its picture as the theme glyphs beside it are drawn (`AppSettingsGlyph`), in the theme's text color.

**The feet of the two tabs.** The user laid them out on December 9, after trying the first build: Settings at the lower right of both tabs, as a picture that matches the theme glyphs and not as the word; the Launcher's shortcut written out at its lower left, as in earlier versions; and in Manage Icons the version at the left, with the appearance button, BetterIcon's own icon and the gear at the right, evenly spaced (three buttons of 44 pixels, 8 apart). The smallest Launcher window (300 by 240) shows one row of icons above a shortcut text of two lines, and has no height to spare: beside a Settings control in a column of its own, the text wrapped into three lines and left 25 pixels for the icons, which the compact-window check caught in the first full run. `PlaceLauncherFooter` therefore places the link and the gear itself. The gear is as tall as one line of the text, so the foot is no taller for it. Both are on one line where they fit. Otherwise the shortcut's text wraps over the whole width, as it did before, and the gear takes the room at the right of its last line, or else of its first, worked out by breaking the text between words as Windows does (`WrappedLines`) and used only when the text's height agrees with that count of lines. Only when neither line leaves room is the text made narrower, which can cost a line. The two overlap as controls where the gear sits beside a line of the text; the gear is the front one, and the text's window clips its siblings, so the screen shows the gear. `Control.DrawToBitmap` draws a container's children in reverse order, so a picture made that way shows the text over it. The link's fixed place brought one trap: clearing `MaximumSize` does not resize a label, and a label resizes itself only when its bounds are set, so the link kept the two lines of a narrow window in a wide one, with the second line cut off. The picture of the wide Launcher showed it. `PlaceLauncherFooter` now gives the link its bounds each time, and the check of the link's place also requires the link to have its preferred size and to lie inside its foot.

**Built on first use.** The page is built when it is first opened (`EnsureAppSettings`), not with the window. Built with the window it took about 185 of the 305 milliseconds of `BuildWindow` on the test PC, and its updates another 40 until the window showed (temporary timing lines, since removed): the starts of that build took about 0.25 s longer than those of the faster start alone. Built on first use, six starts with kept apps and packs took 1.4 to 1.7 s, and six of the faster start alone, taken in turn with them, 1.4 to 1.7 s. The first opening of the page takes about 0.27 s and later ones about 0.06 s, measured by the tool that draws the pictures. `UpdateAppSettings` does nothing until the page exists, and building it ends with one update. The tables of the page are laid out once each at the end of the build, the inner ones first.

**Rows follow the menu.** `UpdateAppSettings` runs at the end of every `BuildTrayMenu`, which the tray already rebuilt whenever one of these things changed (an operation starting or ending, the hotkey, a developer build, shared shortcuts, a download offer), after a check for pack updates, and when a rebuild waits for an open menu to close. A row is offered under the condition its menu item had, and a section with no offered row is hidden. A switch (`ToggleSwitch`, a check box that draws a track and a thumb in the theme's colors, and in Windows' own colors in high contrast) does not change by itself: a click runs the routine, and the page then shows the saved value. The rows for the Launcher shortcut, the installed apps and the available packs say what BetterIcon has now: the combination, how many apps and packs, how many pack updates wait. **Restore** says on the status line how many built-in packs came back. Each switch and button carries its row's name and line of explanation for assistive technology. While an operation runs, the rows, the two links and the tray's **Settings...** wait for it; the page can still be left.

**Checks.** `SettingsTests` (`Test-Loading.cs`) runs 19 checks on the main fixture's window: the two gears, and the three buttons at the right of the Manage Icons foot, evenly spaced with their pictures in the middle; the page in the tabs' place at the size of Manage Icons; the repeated status line; no icon size change from Ctrl and the wheel; rows and whole sections offered and hidden as developer builds, waiting shared shortcuts and the two downloads come and go, with the tray menu beside them (five items, and the shared shortcuts' item only while some wait); every switch and button named for assistive technology and with a tooltip; the switch's two states in the theme's colors, read from its pixels; the rows' counts of apps and packs; Escape and Back to the tab the page was opened from; the hidden window opened on the page from the tray menu; the page left when the window hides or the tray's **Manage Icons...** is chosen; the rows, both gears and the tray's item waiting for an operation while Escape still leaves the page; no preference changed by any of it; **Restore** bringing back a pack taken off the lists and saying so; and **Refresh** reading the installed apps again with the page still open. The checks that read the tray menu's items now read the page's rows: the developer build switches (`Test-DevBuilds.cs`), Open at login and the automatic shared choice (`Test-Shortcuts.cs`), the two download offers (`Test-WebP.cs`), the Launcher shortcut's dialog and the pack actions, which the test now takes from the pack list's own menu (`Test-TrayUI.cs`), and Refresh for the available packs (`Test-PackEditions.cs`). The three checks of the tray's pack preview went with the tray's pack list, so Test-PackEditions has 110 checks where it had 113. The compact-window check also looks for the gear at the right of a line the shortcut's text leaves free, judged by the text's own pixels, and `StartupTests` checks that a start builds no Settings page. Every Windows suite passes on build `D:\tmp\bi128\set10`, made from the working tree with both of this day's changes on `4901cd4`, before this section was added: Test-TrayUI 950, Test-Tray 30, Test-Windows 192, Test-AppInstaller 406, Test-PackEditions 110 and its refresh run 21, Test-PackCatalog 69, Test-ProjectFileIcons 87, Test-TaskbarPins 14 and Test-TaskbarWindows 22. Before that the UI suite failed twice: at the compact-window check, and at two lines that expected a single link on each tab. A full run also passed on the build that still made the page with the window (`D:\tmp\bi128\set8`, Test-TrayUI 949).

**After the footers changed.** Build `D:\tmp\bi128\set14`, from the working tree with the footers above. A full run passed Test-Tray 30, Test-Windows 192, Test-AppInstaller 406, Test-PackEditions 110 and its refresh run 21, Test-PackCatalog 69, Test-ProjectFileIcons 87, Test-TaskbarPins 14 and Test-TaskbarWindows 22. In that run Test-TrayUI stopped at check 913, "An app update that lands while BetterIcon is busy is checked once it is done", which waits 30 seconds for a check of the shortcuts and does not touch the page or the footers: the PC was also staging and copying the Mac and Linux builds at the time. Run alone on the same sources, before that run and after it, Test-TrayUI passed all 946 checks.

**Not covered.** macOS and Linux follow in the same working tree, after the user approved the Windows build: the project notes say how they were checked. The page was looked at in pictures drawn off screen from a fixture, in light and dark, at the default size and at the smallest window, and not on this account's own desktop. No check drives the page with the mouse or the keyboard through Windows itself: the checks call the same handlers a click or a key press reaches.

## 1.34.0: a start that shows the kept apps and packs - 2026-12-09

**What was slow.** A start read the apps and packs through the worker before the window could be used: `ReadCatalog` set `busy`, and the Launcher stayed empty meanwhile. On a PC with 32 downloaded packs and 16 app shortcuts the worker's `Catalog` action took about 8 seconds (1.2 s for PowerShell itself, 0.6 s to load the module, 5.5 s to list the packs, 0.9 s for the shortcuts), and drawing the three grids took 1.2 s more. The window could be used 9 to 11 seconds after the process started.

**Kept apps and packs.** `StartupCatalog` (`BetterIcon.Loading.cs`) keeps the apps and packs that are on screen in `tray-catalog.json` in the state folder: two seconds after they last changed (after an operation, a reply that changes the apps, a pack download), and as the tray closes. The file names the build it belongs to (`BuildOf`: the program and the four worker scripts, each by path, length and time of writing). An update moves the program folder, so the first start after one finds no file it can use and reads first, as every start did. `Start` calls `ShowSavedCatalog`. With a file of this build, `ShowCatalog(saved, false)` draws it before the window opens, and `ConfirmCatalog` reads the apps and packs again without setting `busy`. `RestoreChosenPacks`, Setup's downloads, the update watch, the pack sweep and the pack checks start once that reading is done, as they started after the blocking one. Running windows take their taskbar icons from a reading only (`ShowTaskbarIcons`).

**Comparing two readings.** `ConfirmCatalog` compares signatures, not the serializer's text. `JavaScriptSerializer` writes a class's properties in the order `Type.GetProperties` returns them, and .NET returns the declared order on the first call and, on later calls, the order in which earlier lookups by name cached them. The same catalog serialized twice in one process differed in the first pack's property order, and every start redrew the window. `StartupCatalog.Signature` walks the properties that can be set, sorted by name, and a table's entries sorted by key, and writes each text with its length. An unchanged reading leaves the window as it is: the same `Catalog` object, the same tiles, no change to the status line. A different one is shown through the same `ShowCatalog` as a blocking read, at a moment when no operation, dialog, open list, menu or held mouse button is in the way (`CatalogCanChange`).

**Operations meanwhile.** `catalogEpoch` counts every `SetBusy(true)`, every reading that is shown and every reply that changes the apps or a pack in memory. A reading in the background that ends while an operation runs, or after one began, is dropped, and the apps and packs are read again once the operation is over. A blocking read (**Refresh installed apps**, the read that ends an Apply) confirms the kept apps and packs itself and ends the loop. Apply, Restore and the downloads ask the worker, which reads the shortcuts and records as they are, so an operation that starts from kept apps and packs acts on what is there now. A reading that fails is reported as a failed start was (`Report`), and the kept apps and packs stay on screen.

**Fixtures.** `FixtureConfig.SavedCatalog` turns this on for a fixture. The suites' fixtures leave it off and start as before.

**Artwork on every core.** `DecodeAhead` decodes the artwork a grid is about to add on all processors at once, into the thumbnail cache, and the grid then finds it there. `RenderApps` takes each tile's artwork from `TileArtwork`, which holds the choice the loop made before. SVG artwork is left to the grid, since its renderer is used from one thread at a time. On the test PC the 47 pieces of the three grids (15 app tiles and 20 file icons from 1,024-pixel WebP, 12 preview icons) took 1.23 s one after the other and 0.66 s together. GDI+ does not scale two images at once, which is why the gain is no larger.

**Measured.** On that PC, with a copy of its state folder and its own shortcut folders (read only), the packaged program of the tested build, started on a private desktop by `D:\tmp\bi-134\startup\run-app.ps1` under Windows PowerShell 5.1: with nothing kept, the window opened empty 0.6 to 0.8 s after the process was started and could be used after about 9 s. With kept apps and packs it opened complete after 1.3 to 1.7 s (nine starts), and the reading in the background ended 7.5 to 9.8 s after the start and changed nothing. Development builds timed earlier the same day were about 0.3 s quicker throughout: 0.45 s for the empty window, 1.0 to 1.2 s for the complete one.

**Checks.** `StartupTests` (`Test-Loading.cs`) starts the tray seven times on a fixture with `SavedCatalog`: with nothing kept, where it reads first and keeps what it showed; with kept apps and packs that are unchanged, where the window is filled before the reading ends and nothing is drawn again; with an app added while it was closed, which appears once the reading ends; with an operation during the reading, which is read again afterwards; with **Refresh installed apps** during it; with another build's file; and with a damaged file, both of which read first. It also checks that two readings of the same apps and packs have the same signature whatever order their properties come in. The main fixture checks that a fixture without `SavedCatalog` writes no file. Every Windows suite passes on build `D:\tmp\bi128\start8`, made from this change alone on `4901cd4`: Test-TrayUI 930, Test-Tray 30, Test-Windows 192, Test-AppInstaller 406, Test-PackEditions 113 and its refresh run 21, Test-PackCatalog 69, Test-ProjectFileIcons 87, Test-TaskbarPins 14 and Test-TaskbarWindows 22.

**Not covered.** macOS and Linux are unchanged. The worker's `Catalog` action is as slow as it was, so **Refresh installed apps**, the read after **Clear local copy** and the first start after an update take as long as before. No suite starts the tray on this account's own state folder: the timings above are from the manual runs named there.

## 1.33.0 release build - 2026-12-01

**What the release changes.** Version 1.33.0 in `Linux/desktop/VERSION` and `macOS/Info.plist` (CFBundleVersion 20); Windows has had it since the square previews came in. The version lines of `WINDOWS.md` and of the Mac and Linux READMEs, which now count 47 packs, the root README's feature text, and the changelog heading `1.33.0 - 2026-12-01`. The sections below describe what the release holds: Everywhere in Apply and Restore, the removal of withdrawn packs, Ctrl+wheel in Manage Icons, icons drawn once while the size changes, and the square app pack previews on all three platforms.

**The preview pin.** `Windows/PreviewArtworkRevision.txt` moves from `7f644ca` to `8287c2f`, a commit of main with the same strips and with the square previews. It is the revision of the previews that come with each app, so a strip or a square preview that is missing from an installed app can now be fetched from it; the old pin was older than `PackPreviews/LargeApps`, and a missing square preview fell back to the strip. GitHub serves `PackPreviews/LargeApps/catalog.tsv` from the new commit. The pin is not the preview branch's head, so a refresh still reads that branch's index.

**Checks.** On the release tree before this section was added: every Windows suite passes on build `D:\tmp\bi128\rel133`: Test-PackEditions 113 and its refresh run 21, Test-PackCatalog, Test-ProjectFileIcons, Test-TrayUI 910, Test-Tray 30, Test-Windows 192, Test-AppInstaller 406, Test-TaskbarPins 14 and Test-TaskbarWindows 22. macOS passes 589 checks and Linux 374 and the 16 Mutter resize checks, with the helper's Go tests on both hosts; the disk image and the Linux archive carry 1.33.0 in their names and hold 81 preview images each. The installers that are published are built again from the merged commit.

## 1.33.0 square app pack previews on macOS and Linux - 2026-12-01

**What is shared.** macOS and Linux use one helper, `Shared/packstore`, and one picker, `macOS/Web`. `Shared/prepare_packs.py` now puts the square previews into both packages as the Windows package has them: the 31 images under `Previews/LargeApps` and their index as `Catalog/large-previews.tsv`, with the strips' revision as its first line. Each package grows by about 2 MB.

**The helper.** It reads that index, and a refreshed copy kept as `large-previews-<catalog revision>` in its state folder, by the rules of the Windows reader: five fields, the last one the SHA-256 of the pack's strip; at most 256 KiB for an image; a square preview is used only while its last field equals the checksum of the strip the list names, so both sizes show the same artwork; an index that is missing or cannot be read leaves every pack its strip. `preview <pack>` gives the square preview from the app, from the cache or from the published copy at the index's revision, and the strip when the square one cannot be had. `preview <pack> files` still gives the strip of a pack's file type artwork, and the new `preview <pack> strip` gives a pack's own strip where a square preview exists: the file type list asks that way for a pack of file artwork alone, so that list shows strips only. A refresh asks the preview branch for `PackPreviews/LargeApps/catalog.tsv` after the strips' index, keeps it when it can be read, and succeeds without it.

**Where it shows.** In the pack lists of Manage Icons, `packPreview` gives the preview box the image's size, 250 × 250 for a square preview (240 × 240 inside the padding and border) and 214 × 74 for a strip, and places it beside the list, on the list's other side, or below or above the hovered row, inside the window. The menus of the menu bar on macOS and of the tray on Linux, which listed the packs until 1.34.0, drew every preview in a strip's box; their panel and window took the image's size as well.

**Checks.** The helper's Go tests pass on both hosts. `TestLargePreviews` is new: a square preview read from the app; the strip when it is asked for and in the file type list; a square preview made beside another strip left out; a square preview that is not in the app fetched once from the index's revision and kept; the strip when that fetch fails or brings other bytes; eight unreadable indexes refused and an image of exactly 256 KiB accepted; an unreadable and a missing index in the app; and three refreshes, from a branch without the index, with it, and with one that cannot be read. `TestSeedCatalog` now reads the real index: each of the 31 square previews names the strip the bundled index lists for its pack and is the file its row describes. macOS passes 589 checks, three of them new: in the app list a pack's square preview is shown whole at 240 × 240, in a 250 × 250 box inside the window and clear of the hovered row; a strip shown after it has the strip's box again; and the menu bar preview of an app pack is in a panel of 250 × 250. Linux passes 374 checks, three of them new for the same three things, the tray preview decoded without a GdkPixbuf WebP loader, and the 16 Mutter resize checks. Each package holds 81 preview images; the disk image is 27 MB (25 before) and the Linux archive 23 MB (21 before). No Windows program file changed, so the Windows suites were not run again; the section below records them. An earlier run of this change, before the two menus were corrected, failed the Linux tray check, which expected a strip.

**Not covered.** When this was written the index's revision, `Windows/PreviewArtworkRevision.txt`, was a commit older than the square previews, so a square preview missing from an installed app could not be fetched and the strip was shown, on all three platforms. The release build moves the pin (above). Neither the preview branch nor main's earlier revisions publish the square previews' index yet, so no suite fetches one from GitHub: the helper's tests stand in for the server.

## 1.33.0 square app pack previews on Windows, joined with main - 2026-12-01

**What is joined.** `55c9e66` merges `codex/windows-larger-app-rollovers` at `3956cbf` (Codex's work) into main at `927c0c2`, which holds Everywhere, the removal of withdrawn packs and the wheel changes described below. `Windows/CHANGELOG-Windows.md` was the only conflict; its five entries share the heading `1.33.0 - Unreleased`. The branch sets the Windows version to 1.33.0. `macOS/Info.plist` and `Linux/desktop/VERSION` still say 1.32.0 and move with the release commit.

**The square previews.** A published app pack shows its full set in a 240 × 240 preview beside the pack list in Manage Icons and in the tray menu. The 31 images are WebPs in `PackPreviews/LargeApps` with an index of their own, `catalog.tsv`, whose last field is the SHA-256 of the same pack's compact preview. `PackPreviewStore` reads the bundled compact index, the bundled large index and the refreshed copy of each (`pack-catalog\large-app-previews.tsv` for the large one), and uses a large preview only when that checksum equals the compact entry's, so the two sizes always show the same artwork. A large preview may be up to 256 KiB (the largest is 89,920 bytes); a compact one stays within 64 KiB. When the large image cannot be read or fetched, the compact one is shown. File type packs keep their compact previews. A pack list refresh also asks the preview branch for `LargeApps/catalog.tsv` and carries on without it; on December 1 neither that branch nor main publishes one, so a refreshed pack falls back to its compact preview until it is published. `Build-WindowsPackage.ps1` checks every image of both folders against its index before packing, 81 images in all.

**Checks.** Every Windows suite passes on build `D:\tmp\bi128\comb1`, made from `55c9e66`: Test-PackEditions 113 checks, which include the hover preview checks of `Test-HoverPreviews.cs` (the preview beside the open list and in the tray menu, within the display's working area, nothing fetched for a bundled image, a late or corrupt download, and a retry), and its refresh run 21; Test-TrayUI 910, Test-Tray 30, Test-Windows 192, Test-AppInstaller 406, Test-TaskbarPins 14, Test-TaskbarWindows 22, Test-PackCatalog and Test-ProjectFileIcons. macOS passes 586 checks and Linux 371 and the 16 Mutter resize checks on the same commit; their packages carry no preview file from `PackPreviews` by path and are the same size as before to within about 50 bytes. The build was installed over 1.32.0 on the test PC with Setup: the installed program matches the tested one, the 1,497 saved state files are unchanged, and 81 preview images are installed, 31 of them and their index in `PackPreviews\LargeApps`. The user approved the square layout on December 1, after that install.

**Not covered.** macOS and Linux do not show the square previews yet; the port follows. No suite here fetches a large preview from GitHub, since none is published; the fixtures of `Test-HoverPreviews.cs` stand in for the server.

## 1.33.0 Ctrl+wheel in Manage Icons, and icons drawn once while the size changes - 2026-12-01

**The doubled icons.** `LauncherGridView` draws its own items. When its image list or its icon spacing changes (`LVM_SETIMAGELIST`, `LVM_SETICONSPACING`), the native list asks for its items at once: straight to the window, outside any paint, with nothing erased, and even between `BeginUpdate` and `EndUpdate`. The grid drew its artwork then, on top of what the window still showed, so a changing icon size showed each icon in its old and its new place until the next paint. `WndProc` now marks the time inside `WM_PAINT`, `WM_PRINT` and `WM_PRINTCLIENT`, and `OnDrawItem` outside that time only invalidates the item's bounds, so the item waits for the paint that follows. `ChangeIconSize` then calls `Update` on the Launcher's grid and the two preview lists: a paint otherwise waits behind the wheel's or the slider's next messages, and the grid would stand still while the size changes.

**Ctrl+wheel in Manage Icons.** `ManageWheelFilter` is a message filter that the form adds when it is built and removes when it is disposed. It takes `WM_MOUSEWHEEL` with `MK_CONTROL` when the form is shown, Manage Icons is the selected page and the message's window is a child of the form (`IsChild`), and passes the wheel's delta to `ChangeIconSizeFromWheel`, which the Launcher's grid already called. The two preview lists also raise `IconSizeWheel` themselves, as the Launcher's grid does, for a wheel message that is sent to them and never passes a filter. `CanChangeIconSize` is the old `CanFilter` without its Launcher-page condition (not busy, no pack list, appearance menu or other menu open), and `CanFilter` is `CanChangeIconSize` on the Launcher page, so typing to filter is unchanged. A pack list's dropdown, a menu and a dialog are windows of their own, not children of the form, and keep the wheel. Without Ctrl the wheel scrolls as before.

**Mac and Linux.** Both use `macOS/Web/popup.js`. One handler, `zoom`, now serves the Launcher and the Manage Icons page; it leaves the wheel alone while the app is working or a menu or pack list is open. Separately, saving a new size rendered the page again with new images, each empty until its artwork at that size had loaded, so the icons vanished for a moment. `grid` and `fileTiles` now hand each rebuilt tile the image its app or file type already shows (`pictures`, `picture`); when the artwork's address differs, the new image loads off screen and replaces the old one once it is decoded, unless a later size has asked for another.

**Merged tree.** The branch holds main through #76. #71 (DomiSkew) left two Windows counts behind, corrected in `1b167cd`: thirteen OmegaDarling packs give StencilCraft its icon and two give it file type art (`Test-Packs.cs`), and thirteen OmegaDarling app themes are available (`Test-Windows.ps1`). #74 and #76 changed no count.

**Checks.** Every Windows suite passes on build `D:\tmp\bi128\wheelA`, made from `3bab4a3`: Test-TrayUI 910 checks, two of them new. One reads the Launcher grid's own window between a new icon size and the next paint and finds no pixel changed (0 before the paint, 12,028 with it). The other sends the wheel with Ctrl to a Manage Icons preview list (the size goes from 48 to 56 in both grids and in the saved preferences), then asks the page's filter about a control on the page (taken, and back to 48), about no window and about the form itself (left alone), and about the Launcher's grid with the Launcher tab selected (left alone). Test-Tray 30, Test-Windows 192, Test-AppInstaller 406, Test-TaskbarPins 14, Test-TaskbarWindows 22, Test-PackEditions and its refresh run, Test-PackCatalog and Test-ProjectFileIcons. macOS passes 586 checks, two of them new: a mutation observer counts the images without a picture while both grids are rebuilt for a new size (none), and a wheel event with Control on the Manage Icons page takes the size from 112 to 120 and back, while the same event without Control changes nothing. Linux passes 371 checks, two of them new for the same wheel, which also wait for the saved size, and the 16 Mutter resize checks. Not covered: a physical wheel or trackpad, since the checks send the wheel message or a synthetic wheel event. Two earlier Mac and Linux runs of this code stopped at the suites' one live refresh from GitHub with "Artwork service returned HTTP 403"; the same endpoints answered 200 minutes later, and the runs counted here passed that check.

## 1.33.0 Everywhere in Apply and Restore, and removing withdrawn packs - 2026-12-01

**Everywhere.** A dialog, which `IconChangeDialog` has replaced since, offered three choices: **Everywhere** (scope `Both`, the accept button), **Current user** and **All users**. It got the shortcuts Manage Icons lists, by scope, so each choice showed how many shortcuts were found; taskbar pins came on top of the user's own. The worker's `Preview` and `RestorePreview` take the scope `Both` and return both scopes' rows in one reply, each row with its `Scope`, and `RestorePreview` returns the shared records' hash as `SharedStateHash`. `Apply` and `Restore` still take one scope and refuse `Both`. `ApplyTheme` and `RestoreIcons` write the user's own scope first with an unelevated worker, then the shared one through `RunShared`, elevated unless BetterIcon runs as an administrator, and only when that scope has something to write: a ready shortcut for Apply, a backup for Restore. A scope with nothing to write adds its preview rows to the results as listed. A declined or failed administrator request after the user's own scope was written is not an error: the results list the shared rows as **Not changed** with the reason, and the status line says that only the user's own shortcuts changed. With nothing of the user's own written, it is reported as before. Fixture mode never starts an elevated helper for the shared scope, also for **All users**: `ElevationProbe` stands in for Windows' answer ("Allow" reports the rows as done without writing them), and `SharedShortcutDirectory` and `SharedStateDirectory` name the folders that stand in for the shared Desktop and Start menu and for the shared records. A fixture that names neither has no shared scope, and a request without a fixture's own folders may not name them.

**Withdrawn packs.** A downloaded pack that the pack list no longer names stays listed (`AvailableCatalog`) and now carries `Withdrawn`. `Clear-BetterIconDownloadedPack` looked the pack up in the pack list only and threw `This pack is not in the installed catalog.` for such a pack, and the tray calls it before either choice of its Remove dialog, so the pack could not be removed. It now falls back to the listed copy when that copy's folder is under the pack state's `downloads`, never to artwork beside the app. The tray labels the pack **No longer offered** and asks once whether to remove it and delete its downloaded files, saying it can't be downloaded again; the status line then says it is no longer in the pack list. Reproduced with the 1.32.0 payload on a copy of a pack state holding three withdrawn packs: all three failed before the change and were removed after it.

**Counts.** #68 gave Cardboard and Pop FontCraft art, so their previews hold 22 icons. `Test-TrayUI.cs`, `Test-FileTypes.cs` and two Mac checks expected 21 and failed on main; they now expect 22.

**Checks.** Every Windows suite passes on build `D:\tmp\bi128\everywhere2`: Test-TrayUI 908 checks, among them 15 for Everywhere (the prompt's default and counts, both scopes with no shared shortcut, a shared shortcut with a declined and an allowed request, Restore with shared backups, and shared backups alone) and 3 for a withdrawn pack (its label, a canceled Remove, and a Remove that deletes its copy and receipt); Test-Tray 30, Test-Windows 192, Test-AppInstaller 406, Test-TaskbarPins 14, Test-TaskbarWindows 22, Test-PackEditions and its refresh run, Test-PackCatalog with three new checks for a withdrawn pack, and Test-ProjectFileIcons. The Mac passes 584 checks with the corrected counts and Linux 369, its installed-app checks and the 16 Mutter resize checks; neither app changed. A real administrator request is not covered by a test: the elevated request is the one **All users** already sent.

## 1.32.0 icons for StencilCraft, FontCraft and the apps ArtCraft Launcher lists - 2026-11-30

**The apps.** `ArtCraftApps` (`BetterIcon.Packs.cs`) holds the 22 built-in apps: the 20 that 1.31.0 knows, StencilCraft and FontCraft. `Use` adds the names of ArtCraft Launcher's catalog (`%LOCALAPPDATA%\ArtCraft Launcher\launcher-catalog.json`), read when the tray starts and at each catalog read. A name is taken with the rules of the Go helper and the Mac and Linux apps: up to four words of ASCII letters and digits, the first starting with a letter, at most 40 characters, with `Craft` in it, no excluded word, not already an app ignoring case and spaces, and no more than 64 of them. An app's key is its name without spaces. Each app's two patterns (its art and its `<App>-files` art) are compiled once per list, and when two names match the longer wins, so `ArtCraft Launcher` stays ArtCraft Launcher beside a further app named ArtCraft. `PackLibrary.Applications` is now a property over that list. The catalog file is another program's: a link, a file over 8 MB, damaged JSON or a missing file gives no names. On this PC the catalog names 20 apps, all built in.

**The workers.** The module reads `BETTERICON_APPS` (one name per line) when it loads and checks each name the same way, keeping each app's spelling longest key first. Every worker request carries the further apps (`WorkerRequest.Apps`), and the worker puts them in its environment before it loads the module, because an elevated worker inherits none of the tray's environment. A worker finds a further app's shortcut, such as `Paper Ink Craft.lnk`, and a personal pack's art for it, such as `PaperInkCraft.png`.

**The library.** 1.31.0 reads `library.json` strictly: an app it does not know in a pack's `Icons` or `UnlistedFileIcons`, or a pack with neither app icons nor file icons, makes the whole library unreadable to it. Art for the apps it does not know therefore goes in `MoreIcons` and `MoreUnlistedFileIcons`, and a pack with only such art goes in a `MorePacks` list; 1.31.0's reader ignores all three. A pack's art for an app that is no longer one, as when the catalog stops naming it, stays stored and unused. A change to personal packs made in 1.31.0 rewrites the library without those fields, as earlier versions did with `UnlistedFileIcons` and `FileOnlyPacks`.

**The catalog.** `PackCatalog.tsv` gains StencilCraft rows: the app icon in the OmegaDarling packs that draw it and `StencilCraft-files` in the file packs that have it; the copies four folders deep stay out, as for every app. Built at `9db853a`, after three packs were withdrawn (below), it has 22 of them (the app icon in 11 packs, `StencilCraft-files` in Skewd), 2,704 assets, 433 app icons and 996 file items. The bundled list is filtered with the built-in apps when it is built, so a published pack's art for a further app arrives with **Refresh available icon packs**. The Mac size table was rebuilt (44 packs).

**Withdrawn packs.** Three packs left the published list. BetterIcon reads that list from main's `Craft-Icons-*` folders, so a refresh offers them no more, and 1.32.0's bundled list has none of them. A pack already downloaded stays in the picker: `BetterIcon.OnDemand.ps1` keeps a downloaded pack the list no longer names. The suites' pins moved to 44 packs, 29 with app icons (433 icons), 18 with file type art (996 designs), 21 under `Craft-Icons-Zach` and eleven OmegaDarling app packs.

**Checks.** Every Windows suite passes: Test-TrayUI 890 checks, among them StencilCraft and FontCraft as apps, a further app from a catalog file, the name rules, the cap of 64, files the catalog reader refuses, a library 1.31.0 still reads, and a worker that finds and plans a further app's shortcut only while the tray names the app; Test-Tray 30, with a worker that knows the further apps its request names and no others; Test-Windows 192, with the module's apps with and without `BETTERICON_APPS`; Test-AppInstaller 406, Test-TaskbarPins 14, Test-TaskbarWindows 22, Test-PackEditions, Test-PackCatalog and Test-ProjectFileIcons. The Mac passes 584 checks, Linux 369, its installed-app checks and the Mutter resize checks (16), and the Go helper's tests pass. Two Mutter runs on the Linux test computer crashed while ComfyUI held its GPU memory (the NVIDIA driver logged `NV_ERR_NO_MEMORY`); the same build passed every later run, and one later run hit the known flake in “the Launcher opens again after the pointer moved” and passed twice when rerun. After main's artwork was merged in, every suite on the three platforms passed again, and so did the 1.32.0 tree without the withdrawn packs, with the same counts (build `D:\tmp\bi128\rel132c`), and the tree with main's #64 merged in (`f5d37fa`, build `D:\tmp\bi128\rel132f`). The download suites read the catalog's artwork revision from GitHub, so they ran after the branch was pushed; before that they failed with HTTP 404. The first runs without them also found count pins the first sweep missed (the tray's file type list, the Mac and Linux pack kinds, and the Linux download offer); they were moved to the 45-pack list.

## 1.31.0 developer builds in the Launcher - 2026-11-30

**Where they are.** ArtCraft Launcher 0.20 installs developer builds (nightly versions) beside the stable apps, as unpacked copies with no shortcuts, under `%LOCALAPPDATA%\ArtCraft Launcher\pre-release\v1`: `installed.json` lists them, `apps\<id>\<id>.exe` is the program and `profiles\<id>` holds the settings the launcher gives it. The launcher starts one from the program's folder with `--launch-profile nightly-v1 --profile-root <profiles\id> --` (`launch_arguments` in the `craft-nightly` library, called from the launcher's `nightly_profile.rs`).

**Finding and starting them.** `DeveloperBuilds` (`BetterIcon.DevBuilds.cs`) reads that list in the tray program. The PowerShell workers and the shortcut catalog are unchanged, so Apply, Restore and the checks after app updates never see a developer build. A record counts only with a lower-case id of letters, digits, dots, hyphens and underscores, a version whose pre-release part starts with `nightly`, and the kind `PortableZip`. The program is `apps\<id>\<id>.exe` under the root, and that folder and program must be there themselves, not as links. The recorded path must name that program: a plain path on a drive, ending in `apps\<id>\<id>.exe`, that is the same path or the path Windows gives for where the program really is (`GetFinalPathNameByHandle`). The launcher records where a folder really is, so the two differ when the account's folders are reached through a link. Nothing the list names is opened to tell. A path on a network share, a roundabout path, another file of the same name, and a record the launcher marked `needs_root` are refused. The program started is always the one under the root, never a path taken from the list. Its name is the product name the program carries ("PhotoCraft Nightly"), or the app's name with "Nightly" when it carries none; reading it takes 2 to 7 ms for the two builds here. The profile argument is the recorded path's own root with `profiles\<id>`, long-path prefix included, which is what the launcher passes. A list that is missing, damaged, larger than 8 MB, a link or not the launcher's gives no developer builds, and whatever goes wrong while reading it, BetterIcon's own apps and packs still load. BetterIcon writes nothing under the launcher's folder: the app makes its own profile.

**In the Launcher.** `DeveloperBuilds.Merge` places each build by its name among the entries `LaunchEntries.Pick` chose, which keep their order, and drops a shortcut that targets a build's program in favor of the build's own entry. A build of ArtCraft Launcher stays with ArtCraft Launcher at the head of the entries. A build's tile shows the applied pack's artwork for its app. It shows its program's own icon with the original icons, when every shortcut of the stable app shows its own, or when the pack has no art for the app. A build's tile has no icon menu. The list's size and time are compared before the window opens, when the right mouse button goes down on the tray icon, and when the tray menu opens, and the tiles and the menu are rebuilt when they changed; the catalog read, and so **Refresh installed apps**, reads the list too. The mouse-down check lets Windows place a menu that gained or lost the dev tag item at its final size; a menu opened from the keyboard right after the list changed may sit one row off, once. A fixture reads only `FixtureConfig.DeveloperBuildsDirectory`.

**The pill.** `DevTag` draws it when a tile is painted, so it is sharp at every icon size: 1.9 times the square root of the icon size in height and at least 11 pixels (13 at 48 pixels, 30 at 256), never wider than the icon, in the palette's accent color with a ring of the list's background. `Preferences.ShowDevTag` is on unless it was saved off, also for preferences saved by an earlier version. The tray menu has **Show dev tag on developer builds** while a developer build is installed.

**Hiding them.** The tray menu also has **Show developer builds in the Launcher** while a developer build is installed, saved as `Preferences.ShowDeveloperBuilds` and on unless it was saved off. Off, `LauncherEntries` returns the shortcuts alone, so the Launcher and the tray's launch menu hold no developer build, a shortcut someone made to a build's program shows as a shortcut again, and the dev tag item is unavailable. The list is still read, so the two items stay in the menu. The Mac menu bar menu and the Linux tray menu have the same item (`Preferences.devBuilds`, `prefs["devBuilds"]`). On Linux the menu entries of the builds that are packages leave the Launcher too.

**Not covered.** BetterIcon does not repeat ArtCraft Launcher's check of a build's signature and version before starting it, and does not pass the launch flags set in the launcher. The builds of a portable ArtCraft Launcher are not looked for.

**A change to expect.** The launcher's source was read again at 0.20.7 (2026-11-30). It still passes `profiles\<id>` under its own folder, which is what BetterIcon passes. Its `craft-nightly` library gives a build started without these arguments another settings folder (`%LOCALAPPDATA%\ArtCraft\Nightly\<id>`, `~/Library/Application Support/ai.storyteller.<id>.nightly`, `~/.local/share/ai.storyteller.<id>.nightly`), and its README says the launcher is to move to that folder after a migration of existing profiles. When a launcher does, BetterIcon must pass the same folder, or a build opened from BetterIcon keeps the old one.

**On this PC.** Read without changing anything, ArtCraft Launcher 0.20.6's list gives this account's two developer builds, FilmCraft Nightly and PhotoCraft Nightly, each with the launcher's profile for it. PhotoCraft Nightly, started once with these arguments on a private desktop, logged the launcher's profile as its settings folder and refused another contract name; FilmCraft Nightly answered a version query under them. That start was not intended: `-- --version` is a file name to PhotoCraft, so it opened and rewrote its own settings before it was closed through its window. A real developer build must not be started in tests.

Results on the final code, build `D:\tmp\bi128\dev3`, with the libwebp fixture set: `Test-DevBuilds.cs` adds 36 checks to the native tray suite, which now has 878. They use a folder that stands in for the launcher's, with probe programs, one of them reached through a directory link the check makes and removes. The real Setup passes 393 lifecycle checks, the tray bridge 29, the shortcut suite 191, the pack edition suite 108, the catalog suite 66, the file icon suite 87, Test-TaskbarPins 14, Test-TaskbarWindows 22 and the pack list refresh 21; no fixture key was left. The trial installed on this PC earlier the same day is the build before the review changes below.

**macOS and Linux.** Both apps show developer builds through the page they share: the pill is an element over the icon's lower right corner, sized by the same rule, and `body.noDevTag` hides it. A developer build's tile has no icon menu. Neither test machine has a developer build: ArtCraft publishes Linux builds for x86_64 only and the Linux test computer is ARM, and the Mac has no launcher data. Both are checked with stand-in files and programs, never a real build.

- **macOS** (`DevBuilds.swift`). The list is `~/Library/Application Support/ArtCraft Launcher/pre-release/v1/installed.json`. A record counts with the kind `PortableZip`, not marked `needs_root`, a recorded path that ends in `apps/<id>/<Name> Nightly.app/Contents/MacOS/<program>` and is the app's own path or the path of where it really is (`realpath`), the bundle ID `ai.storyteller.<id>.nightly`, and that program as the bundle's executable. The list is opened without following a link and without waiting on a pipe, and read no further than 8 MB.
  - BetterIcon opens the app through macOS (`NSWorkspace`, with the launcher's arguments). The launcher runs the program as its own child. A child of BetterIcon would ask for its permissions in BetterIcon's name and take over BetterIcon's App Management grant, so BetterIcon does not. The app is opened by the path the launcher recorded, which is how the launcher tells that a build is running (`pgrep -f`). It starts in `/`, not in its program's folder; nothing in `craft-nightly` reads the working folder. This start is not exercised by a check: the checks replace it and compare the app and arguments it is given.
  - An app inside the launcher's folder is never an entry for Apply and Restore, by whichever path it is reached: the folders above where it really is are compared with the root by file identity. An `Icon\r` file in the bundle fails the signature check the launcher runs before it opens a build (`verify_mac_signature`).
  - 1.30.1 and earlier took a build that was open or in the Dock for an app and could give it the pack's icon. At start, this version restores any developer build BetterIcon still holds an icon record for, once per run.
- **Linux** (`catalog.py`). The list is `~/.local/share/artcraft-launcher/pre-release/v1/installed.json`, read the same guarded way. The launcher installs a Flatpak or a system package where it can, and an unpacked copy otherwise.
  - An unpacked copy (`TarGz`, `AppImage`) gets a tile of its own. It is started by the path the launcher recorded, from its folder, with the launcher's arguments.
  - A package is known by its menu entry `ai.storyteller.<id>.nightly.desktop`, which discovery finds like any entry, so Apply themes it as it did before this change. Its tile gets the pill. While the list holds its record (`Deb`, `Rpm`, `ArchPkg`: `/usr/bin/<id>-nightly`, marked `needs_root`; `Flatpak`: the ID with the app's hyphens as underscores), the tile starts it the launcher's way: the package's program, or `flatpak run --user --filesystem=<profile> <ID>` after making `profiles/<id>` as the launcher does, without following a link. The entry itself would start the build with its other settings folder. When the list changes, the entries are looked for again.
  - As the launcher does, BetterIcon watches a started build for one second and reports one that stops with an error. A build that will not start is reported in a dialog, because the Launcher tab has no status line.

Results from one stage (source tar `fa3759e38f09d99c1b906e5dbc2ea0380327f51d8cfa42b2baf64bc4530f3184`): on a test Mac the Mac suite passes 576 checks, 27 of them in `developerBuildChecks`; disk image `174344d35eacd985a0318f2ef37fecae7084855b552293b135fe3552ea45077b`. On the Linux test computer the desktop suite passes 370 checks, 34 of them in `developer_builds_check`, and the Mutter suite 16; archive `e4d83212fc6daa79adbc96cf089f0fe5ffce0063db156a2232029fb97f0e8177`. In the first Linux run of the day the check "first panel click loads the packaged WebKit interface" failed once, before any developer build check, with nothing logged. It passed in the five runs since, and now names what the window and the page were doing if it fails.

**Independent review** (two subagents, one per platform) led to these changes: the list is read without following a link, waiting on a pipe or reading past its limit; no path the list names is opened or looked at; the Mac app is opened through macOS rather than as a child; an app is recognized as inside the launcher's folder by where it really is; the icon an earlier Mac version put on a build is taken off; a Flatpak's settings folder is made without following a link; the Linux entries are looked for again when the list changes; a build that stops at once is reported; and a build of ArtCraft Launcher stays at the head of the tiles. The Windows code took the same rule for the recorded path, the `needs_root` rule and the order.

**The 1.31.0 sources.** 1.31.0 is prepared on main at `711dde4`, which published the Skewd packs. The catalog now lists 43 packs: 28 with app icons (402 icons) and 18 with file type art (995 designs). That publication left two things behind, both corrected here. `macOS/PackSizes.tsv` was still keyed to the earlier catalog, and the Mac and Linux apps do not use a size table made for another catalog; it was written again with `macOS/pack-sizes.py`. The suites pinned the earlier counts (41 packs, 27 and 17, 382 and 976, and "15 of 17" downloads) in `Test-Packs.cs`, `Test-PackEditions.cs`, `Test-FileTypes.cs`, `Test-TrayUI.cs`, `Test-AppInstaller.ps1`, `Test-Tray.ps1`, `Test-Windows.ps1`, `Linux/test-desktop.py` and `macOS/Tests/Checks.swift`. The Mac and Linux guides then said 43 packs.

**The catalog moved again.** While the pull request for 1.31.0 was open, main gained four packs, Skewd on Squares for apps among them, and merging the pull request gave `27bcf03`. The catalog there lists 47 packs: 30 with app icons (442 icons) and 20 with file type art (1,033 designs). Two later publications, StencilCraft icons for the animal styles among them, kept the 47 packs and brought main to `609cba4`, with a size table written for that catalog. The same checks and the two guides were brought up to 47 packs there. A pack publication changes these three things each time: the size table, the pinned counts and the guides' count.

## 1.30.1 thumbnail cache, the loading bar over the page, and quicker hover previews - 2026-11-29

**Thumbnail cache.** `ThumbnailCache` (`BetterIcon.Loading.cs`) keeps decoded artwork across pack changes, 64 MB at most, least recently used first out. An entry names the file by its full path, length and last write time, with the icon index and the decoded size (128, 256, 512 or more pixels, as `DecodedSize` picks from the icon size), so a changed or updated file is decoded again. Callers get their own copy of each image; a copy is made from the pixels, never a GDI+ clone. A pack whose artwork is all in the cache is prepared on the window thread without `SetBusy`; otherwise the loading path decodes on the thread pool and fills the cache. After a pack change only its own grid is resized, unless the new artwork changed the shared icon size. `RenderSelection`, after Refresh, Apply, Restore and Remove pack, takes its artwork from the cache too. PNG sizes come from the IHDR header, no longer from a full decode. While the size slider's thumb is held, the grids are rescaled from the artwork they have; larger artwork is read, and the preferences written, when it is released.

**The loading bar.** `loadingPanel` is no longer docked: it is anchored over the bottom of the window, above the pages, so the pages keep their size. It appears 150 ms after an operation starts; `FixtureConfig.LoadingIndicatorDelay` sets the wait in fixtures, which show it at once without it. `Test-Loading` checks the overlay, the delay and that a pack seen before returns without the loading state; `Test-PackEditions` expects its two revisits to come from the cache.

**Hover previews.** A strip on disk is read while the pointer rests on its row; one that must be downloaded is fetched only after the full 175 ms. Once a preview has shown, the next row waits 60 ms. A strip that was shown is kept by its SHA-256 and replaces the last one at once in the same window, which is no longer hidden first; a row without such a strip still clears the last row's artwork at once. ImageSharp, which decodes the strips, is warmed up on the thread pool when Manage Icons, a pack list or the tray menu opens.

**Apply and Restore.** Their workers return the app list, as Reapply does, so the tray no longer starts a catalog worker afterwards (4.3 to 4.5 s each on this PC). An elevated worker's list is not used, since it may run under another account; the catalog is read again then.

**Measured** on this PC against the installed 1.30.0, alternating two rounds at 128 px from copies of saved state: revisiting a 20-icon app pack went from 561–567 ms to 35 ms and a 96-icon file pack from 1.87–1.88 s to 55–59 ms, without the loading state; a hover's next row from 187–203 to 65–74 ms, a row shown before from about 190 to 1 ms, and the first hover from 625–642 to 433–439 ms. A worker's two compiles took about 90 and 110 ms here, so the shortcut code was not taken from the tray program as first planned.

Results on the 1.30.1 sources, with the libwebp fixture set: the real Setup 393 lifecycle checks, the native tray suite 842, the tray bridge 29, the shortcut suite 190, the pack edition suite 108 (two revisits now take one check fewer each), the catalog suite 66, the file icon suite 87, Test-TaskbarPins 14, Test-TaskbarWindows 22 and the pack list refresh 21; no fixture key was left. The Mac passes 549 checks and Linux 336 GUI checks and 16 Mutter checks; `go vet` and `go test` pass on both.

Not tested: frame-by-frame capture on a physical display; slider drags with a real pointer (the suites set the slider's value); macOS timings.

## 1.30.0 a design for every file format, each app once, tooltips, and Clear local copy - 2026-11-24

**A design for every file format.** BetterIcon reads a `FileTypes` design for each of the 96 extensions in `ProjectFileTypes.json`, and all nine OmegaDarling file type packs carry 96. On Windows a file class that opens just one listed extension takes that extension's design; a class that opens several keeps its group design. Since 1.29.1 the published catalog only gained 118 files in each of the nine packs, and no app pack changed. A pack's signature hashes its file list, so a copy of one of the nine downloaded earlier reports **Update available**.

**Each app once.** `LaunchEntries.Pick` merges shortcuts with the same name, program and arguments into one Launcher and tray entry, and shows the Start menu's copy. A shortcut with no program keeps its own entry, and Apply and Restore still change every copy. The Mac merges a Finder alias with its app's tile and Linux a Desktop copy of a desktop entry with the entry's tile.

**Tooltips and Remove pack.** Every control and menu item has a tooltip, and the tray UI suite fails on any that has none. For a published pack downloaded to this PC, Remove asks whether to clear the local copy (the `ClearPack` worker action; a copy whose files another program has open stays) or remove the pack from the list. The applied app pack can't be cleared. On the Mac and Linux the shared helper's new `forget` deletes the pack's own files that no other pack's receipt names, then folders left empty, so a signature folder two packs share keeps the other pack's files.

**A fault the pack edition suite found.** Every control in the Launcher has a `ResizeHitWindow` hook (a NativeWindow) so resize hits on the rounded corners reach the window. The new tooltips on the pack lists and the Apply buttons were set after those hooks, so each ToolTip's subclass sat above them. On close, `DisposeRoundedWindow` let go of the hooks while the windows still existed. WinForms can't unhook from beneath another subclass, so it gave each of those windows DefWindowProc. The control then never heard that its window was destroyed, and failed when it destroyed the window again ("Cross-thread operation not valid"). `WindowHooks.LetGo` lets go only while the hook is the window's outermost procedure; otherwise NativeWindow lets go at WM_NCDESTROY, after the control has seen it. A standalone program showed the failure without the rule and none with it. The pack list's dropdown hook follows the same rule.

Results on the combined sources, with the libwebp fixture set: the real Setup 393 lifecycle checks, the native tray suite 839, the tray bridge 29, the shortcut suite 190, the pack edition suite 110, the catalog suite 66, the file icon suite 87, Test-TaskbarPins 14, Test-TaskbarWindows 22 and the pack list refresh 21; no fixture key was left. The Mac passes 549 checks and Linux 336 GUI checks and 16 Mutter checks; `go vet` and `go test` pass on both.

Not tested: a tooltip under a real pointer on this PC's desktop (the suites read each control's and menu item's tooltip text); Explorer drawing the new per-extension designs on a real desktop, beyond the registry the file icon suite checks.

## 1.29.1 one copy per pack after an update, and themed Linux scroll bars - 2026-11-24

**Updates reuse and remove.** `Install-BetterIconDownloadedPack` takes a file from another copy of the same pack when that file passes `Test-PackAsset` in the stage folder, the check a fetched file gets: the pack's current folder, its folder under every other signature (the 1.24 layout's included), the folders of the packs it replaced and `.replaced-`/`.removing-` leftovers. A file taken that way is made an ordinary file, since `File.Copy` keeps a read-only attribute. Once the new copy and its receipt are in place, `Remove-SupersededPackCopies` removes the other copies and the receipts of replaced packs whose folder is gone. A copy stays while its `.lock` is held or while Windows refuses to rename its folder (a file in it is open), and goes at the pack's next download or the next start. `Remove-PackCopy` never removes the copy the pack's receipt names, and reads that receipt with the copy's own lock held, so it cannot remove a copy an update has just finished. The shared helper does the same for the Mac and Linux: `acquire` takes unchanged files from earlier downloads before it fetches, and the new `prune` removes signature folders that hold only one pack's artwork, that no receipt names and that are not newer than the pack's receipt.

**Removal after start.** About 30 seconds after a start, in the background and once, each app removes the copies that updates left behind before 1.29.1, by the same code. It waits while the app is busy, a download runs, a review or a system dialog is open; on Windows a download waits for it to end. Real artwork with a local source: Cardboard, downloaded as 46.9 MB of PNG with the 1.28.0 list, updated with the 1.29.0 list, fetched nothing where this PC can't read WebP and only its 20 WebP files where it can, and left one copy of 46.9 MB or 3.2 MB.

**The Launcher.** After an update of the applied pack, the Windows and Linux Launcher shows the updated artwork, since the copy recorded at Apply is gone; shortcuts and desktop entries keep the earlier artwork until the next Apply. The Mac's Launcher draws each app's own applied copy and does not change. New apps on the Mac and Linux get the applied pack's updated artwork where the file recorded at Apply is gone.

**Linux scroll bars.** `Export-Themes.ps1` also adds `scrollThumbHot` and `scrollThumbPressed` to `Shared/themes.json`. The Linux app no longer keeps WebKitGTK's own scroll bars, as 1.29.0 did: under `data-gtk` the page draws 12 px bars itself (`::-webkit-scrollbar` in `popup.css`), with the thumb in `scrollThumb` at rest, `scrollThumbHot` under the pointer and `scrollThumbPressed` while held, rounded so the track stays inside a scroller's rounded corners, and every scroller keeps the 12 px strip free so nothing moves when a bar appears. In all 20 schemes the thumb against its track has a contrast of at least 2.32 at rest, 3.12 under the pointer and 4.27 held. The Mac is unchanged: no rule applies without `data-gtk`.

**Review.** An independent review confirmed five faults in the first version, each fixed with a check that fails without its fix: the removal after start on Windows could remove a copy an update had just finished; a read-only file in an earlier copy blocked every update on Windows; on the Mac and Linux a removal could run under an open Apply review or dialog; and the Linux scroll bar's track covered the rounded corners of pack lists, menus and dialogs under the pointer.

Results on the combined sources, with the libwebp fixture set: the real Setup 393 lifecycle checks, the native tray suite 830, the tray bridge 29, the shortcut suite 189, the pack edition suite 110, the catalog suite 63, the file icon suite 84, Test-TaskbarPins 14, Test-TaskbarWindows 22 and the pack list refresh 21; no fixture key was left. The Mac passes 542 checks and Linux 332 GUI checks and 16 Mutter checks; `go vet` and `go test` pass on both.

Not tested: a real screen and pointer for the Linux scroll bars (Xvfb with software rendering) or for the removal after start; a real GitHub update of a 1.28.0 download on the Mac and Linux (fixtures and a local source only); a second BetterIcon process on Windows updating a pack while the removal after start runs (the check hands the removal an earlier receipt). A `.loading-` folder left by a killed download stays, as before.

## 1.29.0 one file per icon, and the theme's colors on every control - 2026-11-23

**Downloads.** 675 of the 787 published PNG icons gained a lighter WebP copy beside the PNG, at most 1024 pixels a side (`Build-WebPTwins.ps1`; no copy for 108 PNGs under 32 KB or for 4 where WebP saved too little). The pack list is pinned at `e2705d5`: 1,502 rows for 827 icons. Files whose names differ only in extension are one icon, and a download fetches one of them: the WebP where every part of BetterIcon on this PC reads WebP, otherwise the PNG. "Reads WebP" is `WebpArtwork.SharedDecoder`, Windows' own decoder or a libwebp that only administrators can change, because the elevated pass for shared shortcuts cannot load the per-user libwebp. A receipt still records every row of the pack's entry, so its signature, folder and update check are unchanged. A pack counts as downloaded when every icon has a usable file: one that is not WebP, or its WebP where WebP is readable and the file is not listed in `.webp-problems`. A WebP that fails its full decode brings its PNG in the same download, and a pack downloaded as WebP is offered again once the decoder is gone. `Select-PackArtwork` skips candidates that are not on disk. `PackSizes.tsv` carries both sizes, and Setup's **Optional downloads** page shows the one for this PC: all 41 packs are 43,979,942 bytes with WebP and 432,712,739 without.

Measured end to end with a local pack source and the 1,502-row list: Mascots came down as 1.3 MB in place of 54.8 MB, Irridiant as 7.0 in place of 41.1, Komplett's Dunkel as 0.3 in place of 7.6 and Cardboard's file types as 1.6 in place of 24.3. Every icon converted to ICO, and with WebP turned off the same packs came down as PNG.

**Colors.** The parts Windows drew in its own light grays in every theme take the palette of the chosen BetterIcon app icon (`AppearancePalette` gains the control, channel and scroll colors): the pack lists' dropdown buttons, the icon size slider (`ThemedTrackBar`, through NM_CUSTOMDRAW), check boxes, the loading bar (`ThemedProgressBar`, user-painted with its own marquee), the frames of text boxes, lists and tables (`FrameBorder`), a details list's rows and grid lines, a table's header lines and buttons, and every scroll bar. A scroll bar keeps its native control: `ScrollSkin` lays a click-through window exactly over it and draws from GetScrollBarInfo, so the real bar still scrolls and assistive tools still find it. High contrast keeps Windows' colors and none of this drawing.

**One paint per part.** The first build of the colors flickered under the pointer, because a part reached the screen twice, as Windows' drawing and then the themed drawing. A pack list now paints into a buffer and sends the finished picture once (a memory device in the paint message's wParam, blitted inside BeginPaint; WM_ERASEBKGND is swallowed). For a frame, Windows is handed a region without the ring BetterIcon draws, and a single-border text box has its four border lines validated before Windows paints. Details lists and tables are double buffered. The slider invalidates its thumb alone, without erasing.

**Review.** An independent review of the color code confirmed three faults, each fixed here with checks of its own. A table's buttons, drawn by BetterIcon, no longer showed the pointer over them, a press or the keyboard focus: they now take the selection color under the pointer and the pressed color while the mouse or Space holds them down, and the current one shows the focus rectangle. A details list's focus rectangle was drawn with the row's first cell and painted over by the cells after it, and showed after a mouse click: each cell now draws the part that crosses it, and only once the keyboard is in use, as Windows does. The skin over a scrolling panel's bar kept its old thumb when the page grew or the program scrolled it, because WinForms then gives the bar its new range through SetScrollInfo and Windows redraws the real bar with no message to the panel: every skin is now also brought up to date each time the thread runs out of messages (`Application.Idle`).

A second review, of those fixes and of this release, confirmed two more faults in them. The mark Space leaves on a table's button stayed when another window took the focus, where Space's release then goes, so the button was drawn pressed again on return: the table now lets go of it when it loses the focus. And a skin made in a thread's second message loop was never brought up to date, because WinForms keeps a thread's Idle handlers with its message loop and drops them when `Application.Run` returns: each new skin now asks again. BetterIcon runs one message loop, so only the test program met the second.

**The Mac and Linux.** `Export-Themes.ps1` adds `controlFace`, `scrollTrack` and `scrollThumb` to `Shared/themes.json` from the same palette. Their window draws its loading bars from them, and the Mac's draws its scroll bars from them where the system's web view can color scroll bars. The Linux app keeps WebKitGTK's own scroll bars: that engine shades a colored thumb by itself, lighter under the pointer and darker while dragged, which in these schemes is the track's color.

Results, on the release build of these sources, with the libwebp fixture set so that no WebP check is skipped: the pack edition suite passes 106 checks, the catalog suite 47, the file icon suite 84, the native tray suite 830, the tray bridge 29, the shortcut suite 189 and the real Setup 393 lifecycle checks. Test-TaskbarPins passes 14, Test-TaskbarWindows 22 and the pack list refresh 21. No fixture key was left. Run alone, the appearance checks pass 317 of 317, and the check for a later message loop passes too. Against the build before the first review's fixes (`rc129a`), the 8 checks first added for them fail and the other 307 of that round pass, and one of them measures the cause of the third fault: the skin is out of step until the thread goes idle. Against the build before the second review's fixes, the 3 checks added for those fail and the other 315 pass.

On an installed build of 23 November, from before the reviews' fixes, the user confirmed on this PC's screen that the flicker is gone.

Not tested: the look of the reviews' fixes on a real screen and with a real pointer (the checks drive the table's own mouse handling and read printed pictures, on a private desktop); a screen reader with the scroll bar skins; a PC without Windows' WebP decoder through Setup's wizard by hand (the suites switch the decoder off through their fixture); and Windows 10.

## 1.28.0 file types outside the list - 2026-11-23

A file type outside `ProjectFileTypes.json` (96 extensions) now changes on its own only where an ArtCraft app's own file class is its real default, that class opens no listed type, and the pack's author named that app's art `FileTypes/<App>-files.<ext>`. Windows keeps one icon per file class, so the rule works per class: a catch-all class belongs to an app (one of its classes in the list, its Open with entry while it runs the app's installed program, or another class whose open command runs that program), is the real default of at least one unlisted extension, and of no listed one. A class that opens any listed format keeps the list's rules for all its extensions, legacy art included, so an unlisted type that shares such a class changes with it whatever the art is named (for example `.mp4` given to FilmCraft through Open with beside `.fcproj` takes a Mike22 pack's FCPROJ-labelled art); any other such class stays untouched. Only a listed format writes an extension's own key. This also closes a gap in the earlier 1.28.0 builds, where an Open with entry or class whose extensions were all unlisted took the app's art whatever its source, Mike22's format-labelled art included.

- **The opt-in.** The name test is the shared helper's `allFiles`: the stem of the published file name is the app's name as the catalog reads it, one ASCII space, underscore, dot or hyphen, then `files`, with letters matched as Go folds them. Published packs take it from the catalog's source column (`Get-UnlistedFileIconApps`, reported next to `AppFileIcons` as `UnlistedFileIconApps`); every app-level source must pass, twins included, so Mike22's 42 normalized rows, Komplett's app icons and mixed twins stay out. A Komplett pack draws its apps from their app icons alone, as before, so `<App>-files` art in one, which the catalog reports as the helper does, changes nothing on Windows; no published Komplett pack has such art. A download that is up to date answers as the catalog does, also when a file only changed its published name, and also after a refresh of the pack list: a record that the installed list and the refreshed one share (same files and blobs) takes the refreshed list's answer, and a download keeps the refreshed list's rows in its receipt. An older download ("Update available") answers from its own record. A pack folder in a source checkout decides the same way from its file names. Personal packs keep the art as a stored item (`UnlistedFileIcons` in `library.json`, `FileTypes/<App>-files.<ext>` in the revision) through import, edits, Export and reimport; packs stored earlier have none, and the previous build reads a library with one (checked with round W's program: the pack opens with its app icon and all three PhotoCraft formats).
- **The installed program.** A program counts when one of the app's classes in the list runs it, or when the app's Open with entry runs it from a folder named for the app; either way under the app's exact file name (`photocraft.exe`), and only while the file exists. An Open with entry, which Windows keys by a program's file name alone, never vouches for a program by itself, and for types outside the list the entry counts only while it runs such a program. On this PC that finds 11 programs, all in folders named for their app under `C:\Program Files`. Another vendor's `photocraft.exe` in a folder of its own, even one `Applications\photocraft.exe` runs, or a tool named `PhotoCraft Helper.exe`, never makes a class PhotoCraft's. A different product installed as `PhotoCraft\photocraft.exe` and opened through Open with would count. The ArtCraft Launcher's program (`artcraft-launcher.exe`) is never found: no class in the list runs it, and Windows names its Open with entry after that file, which is not an app's name, so the launcher's classes take no art for other file types.
- **Safety.** A class name read from the registry is used only when it is a plain ProgID (a letter or digit, then letters, digits, `.`, `_`, `+`, `-` or space, at most 255 characters, no `..`, no trailing dot or space, no device name) or an ArtCraft Open with entry, and never a shell class such as `*`, `Directory` or `Folder`. Backup file names stay one to one: an Open with entry keeps its earlier name, a plus sign in any other name is written `%2B`, and a name of more than 120 characters is stored under its SHA-256. The index's classes and the extensions keep their earlier backup names, and backups an earlier version wrote are found and restored. Writes go only to targets the current review, Restore or check after updates identified.
- **Restore and updates.** Restore lists and restores every catch-all class BetterIcon changed; a class that no file type opens with any more shows the types stored with its backup. The check after app updates re-applies a catch-all class of an app installed for this account only while a review would still give it that art (its open command runs that app's installed program, and it opens types outside the list and no listed one), and reports the others, as for the index's classes: a class another program took over, one that now also opens a listed format, and one whose app was uninstalled are left alone. Apply changes only the classes the chosen pack draws, so a class keeps an earlier pack's art until Restore, as every file class does.
- **Cost.** A review lists the extension keys from the user's and the machine's classes instead of Windows' merged view, whose listing slows down after the first time a process asks, and reads each class's opener once. It also reads the OpenWithProgids of each extension that has no choice and no default naming an existing class (the only ones Windows opens through an offer), and checks the offered class when there is exactly one. On this PC (1,568 extension keys, 641 user choices), twelve reviews in one process with round W's program took 295 ms for the first and a median of 3,389 ms for the next eleven. With the final program the median was 368-412 ms over four such runs, against 288-311 ms for this round's first program, which did not read OpenWithProgids, with the same 39 rows. **Apply file icons** first runs the worker step that prepares the pack's artwork, 1.1-2.0 s there; Restore has none.
- **Names.** `Get-AppName` and its C# twin read names as the helper's `craftName` does: words after the app name follow an ASCII space, underscore, dot or hyphen (never `\s`), letters match as Go folds them, and only an ASCII letter or digit is part of a word next to the excluded words. Culture-aware .NET matching took a dotted capital I for an i, and a non-ASCII letter before `help` hid the excluded word: names the catalog would publish and the Mac and Linux catalogs would refuse. `Build-PackCatalog.ps1` writes `PackCatalog.tsv` byte for byte (494 rows at the pinned revision), and the old and new code make identical rows from all 38 trees in the local repository (14,231 rows). None of the 574 shortcut names on this PC changes its app.
- **Setup's downloads.** A download Setup handed over that fails while the window shows the Launcher is told in one balloon, as one that fails while BetterIcon is hidden; the balloon opens Manage Icons, where the reason and the offer are.

Parity with the shared helper, run on the Linux test computer (go1.25.14, a private temporary folder removed afterwards): one fixture catalog of 12 packs with explicit art, Mike22-style labels, twins, mixed twins, a Komplett pack, the OmegaDarling mapping, a root pack, near names, a download that is up to date, one whose file kept its blob under a new name, two older downloads and one the catalog no longer lists. The helper's `UnlistedFileIconApps` and Windows' opted-in apps agree for all 12, and `identify()` with `allFiles()` agrees with Windows' catalog reading and name test for 75 source names, including the no-break space, the dotted capital I, the Kelvin sign, the long s and a letter before an excluded word.

Live check on this desktop: a made-up extension `.bettericontest<random>` whose class `BetterIconTest.<random>` (both new keys under `HKCU\Software\Classes`) opens with a fixture program, taken for PhotoCraft only through the store's test seam, with a private state folder. The review held that one class and nothing else. After Apply, the shell's association returned the pack's ICO as the type's icon and Explorer drew it (centre pixel the art's purple); with the type's default moved to another made-up class, Explorer drew that class's icon at once, and the art again when it moved back; after Restore the value (a `REG_EXPAND_SZ`) and Explorer's drawing were the original, pixel for pixel. On this Windows build neither names a file: `SHGetFileInfo` with `SHGFI_ICONLOCATION` returns an empty name and an image list index (for ordinary `.txt` and `.pdf` files too), and the file's icon handler answers `*` and an index (`GIL_PERCLASS | GIL_NOTFILENAME`), so the check read the shell's association and its drawn icon instead. Every key and file was removed afterwards, and `reg query` finds nothing named BetterIconTest.

Survey of this PC (read only): the installed ArtCraft apps register no extension outside the list: their classes, `Capabilities\FileAssociations` (WordCraft, PdfCraft, GridCraft, MailCraft), `OpenWithProgids` and the `SupportedTypes` of their Open with entries name only listed extensions. Four classes outside the list run an ArtCraft program, `fcproj_auto_file` (FilmCraft), `figcraft` (FigCraft) and MailCraft's two `mailto` link classes, and none is the default of an extension; `.fcproj` opens with `Applications\filmcraft.exe` and `.svg` with `Applications\vectorcraft.exe`, both listed. So no catch-all class exists here, and the published packs have no explicit `<App>-files` art (0 of 494 seed rows): nothing changes on this PC until a pack opts in.

Results: the file icon suite passes 76 checks (27 new), the catalog suite 42 (6 new) and the native tray suite 717 (3 new); the pack edition suite passes 106, the tray bridge 29, the shortcut suite 188 and the real Setup 380 lifecycle checks, none of them new. Test-TaskbarPins passes 14 and Test-TaskbarWindows 22. Every earlier check passes with its title unchanged. BetterIcon was not running on this PC, so the Setup suite had no running copy to guard.

Against the code before this round (`wc-before`; round W's tray program, built from the same sources), with every assertion soft: every earlier check still passes with the new test files, and 35 of the 36 new checks do not pass. Where the old code has the behaviour, it gets it wrong: Mike22-style app art reaches an Open with entry that opens only an unlisted type; personal-pack imports, edits and exports keep no item; all six catalog checks fail (the old name match even stops the catalog with "Duplicate icon" for a no-break space beside an ordinary space); the tray takes a no-break space or a dotted capital I in a shortcut name for the app; and the three native checks find no catch-all row, nothing to restore and no balloon while the Launcher shows. The other new file icon checks call what the old code does not have (the store's review and commit with art for other file types, `PackLibrary.UnlistedFileArtName`, `ProjectIconStore.AcceptedClass`) and stop there; the check of hostile names cannot even be evaluated. One passes there and only adds coverage: a backup an earlier version wrote is still found and restored, which the old code did for its own backups and the new backup naming must keep doing.

Not tested: a real per-user install of an ArtCraft app that registers a class outside the list (stood in for by fixture hives), a published pack with explicit art in the real pack list (none exists; a fixture pack downloaded the way the tray takes one is tested in the native window), the editor's handling of the item through its window (its save path is tested; the editor does not show the item), and Setup's page in an interactive install.

Review fixes, the same night. An independent review confirmed 14 findings; each is fixed, and the ones that are only documentation are corrected above and in `WINDOWS.md` and the changelog.

- **Programs.** An Open with entry no longer vouches for a program: before, `Applications\photocraft.exe` running another vendor's `photocraft.exe` made that vendor's own classes PhotoCraft's, with or without PhotoCraft installed, and an entry that is the default of an unlisted type was taken whatever it ran. The installed programs now come from the index's classes, plus an Open with entry's program only in a folder named for the app; for types outside the list an Open with entry must run such a program. Listed formats keep the earlier rule. The ArtCraft Launcher's classes are documented as out of reach.
- **Refreshed pack list.** When the installed list and a refreshed one share a pack's files and blobs, the installed list's record is still used for the download, but with the refreshed list's opt-in, and a download's receipt keeps the refreshed rows, so a later "Update available" answers with the names of the list that was current when the pack was downloaded. Before, a same-blob rename to or from `<App>-files` was ignored after a refresh.
- **After app updates.** A class with art for other file types is re-applied only while a review would still give it that art; the program check uses the installed programs, not a name match. Before, a class taken over by `PhotoCraft Helper.exe` or a `photocraft.exe` elsewhere was "Rebased" and got PhotoCraft's art over the new program's icon, a class that had come to open `.png` got its art back after its installer reset it, and the class of an uninstalled app was created again.
- **OpenWithProgids.** An extension with no choice and no default naming an existing class, whose OpenWithProgids offers exactly one class, is counted for that class when the class opens no listed type; a class reached only that way is found. Before, such a type changed with the class without being listed, or its class was missed. Classes that open a listed format keep exactly their earlier rows.
- **Review rows.** The Details column widens to the longest detail when the dialog is shown, a row that is not ready keeps its mark beside the reason (`Already applied: PhotoCraft (other file types)`), the Apply review shows the note whenever such a row is listed (Restore rows carry the mark without the note), and a Restore row for a class no type opens with any more shows the types stored with its backup instead of the class name.

Checks: the file icon suite gains 8 (an Open with entry running another vendor's program, the exact name and file rules, the three update cases, OpenWithProgids, a published pack's opt-in fed to a review, and the Restore row), the catalog suite 1 (a same-blob rename in both directions across two refreshes and a download between them), and the native tray suite 5 (the Open with mark shown whole, the applied art's colour, the preview tooltip, the unchanged row's mark, and a published fixture pack downloaded and applied the way the tray does). Against this round's first code (the wc2 build), with soft assertions, every earlier check still passes and the new checks for the fixed behaviour fail: 6 of the 8 file icon checks, the catalog check and 2 of the 5 native checks. The other 5 guard code that was already right; each fails on a build with that part deliberately broken (the published-pack branch of `ProjectFormat.Artwork`, the exact-name anchor, the file-exists test, the art Apply hands a catch-all class, the preview tooltip). Against round W's code all 9 new console checks fail or stop, and all 5 new native checks fail. Results with the fixes: the file icon suite passes 84 checks (8 new), the catalog suite 43 (1 new) and the native tray suite 722 (5 new); the pack edition suite passes 106, the tray bridge 29, the shortcut suite 188, the real Setup 380, Test-TaskbarPins 14 and Test-TaskbarWindows 22, none of them new. Every earlier check passes with its title unchanged.

Parity with the shared helper on the Linux test computer (go1.25.14, a private temporary folder removed afterwards): a refreshed pack list fixture of 7 packs (renamed to and from `<App>-files` before any download, downloaded before the refresh, downloaded after it, and a control whose blob changed) agrees in all 21 pack states over three phases (after the refresh, after two downloads, after a second refresh that makes those downloads older), and round C's fixture, rebuilt with the fixed module, still agrees for its 12 packs and 75 source names.

Live check on this desktop, again under the BetterIconTest exception: a class `BetterIconTest.<random>` that opens with a fixture program (PhotoCraft through the test seam), the default of one made-up type and the only OpenWithProgids entry of another; a second class offered alone by a third type; and a fourth type offered both a BetterIconTest class and another. Round C's program reviewed only the first type. The fixed program listed the first two on the class, found the second class with the third type, and left the fourth alone (Windows answers Unknown for it). After Apply, Explorer drew the art for the three types; after Restore it drew each one's original pixels, and the class's `REG_EXPAND_SZ` value came back. Every key and file was removed, and `reg query` finds nothing named BetterIconTest in `Classes` or `FileExts`.

## 1.28.0 WebP review fixes - 2026-11-22

Three reviews of the WebP round raised 21 confirmed findings (5 data, 8 flow, 8 UX). All are fixed. Each bug and risk has a check that fails on the code before the fixes and passes now; the nits are fixed where the fix was small.

- **An elevated BetterIcon and WebP support.** An elevated process follows `LibWebP.ini` and runs `BetterIcon.WebP.cs` from the install folder, which Setup puts in the user's profile. It now loads libwebp only when both files can be changed by administrators alone (an installation in Program Files, say), and even then only a copy in the administrators-only shared folder. So BetterIcon's own Setup never loads the DLL elevated; shared shortcuts read WebP through Windows' decoder only, and use the PNG twin without it. The shared copy takes the verified DLL alone: the licence files it used to copy came from the user's folder, where a standard user could make `COPYING` a link to a file only administrators may read, and the copy then let every user read it. The decoder seam is ignored in a really elevated process, and the elevated shared pass clears every inherited `BETTERICON_WEBP_*` and `BETTERICON_LIBWEBP_*` setting.
- **All-users Apply.** Artwork for shared shortcuts is chosen by the rule the elevated Apply follows, also in the preview without elevation (`WebpArtwork.SharedDecoder`, which loads nothing). On a PC without Windows' decoder and with WebP support installed for the account, the preview used to promise the WebP and the elevated Apply then failed with "contents changed since preview" every time. Now both use the PNG twin and leave a WebP-only icon out with a reason that points to Microsoft's WebP Image Extensions, not to a download that would not help.
- **WebP downloaded without a decoder.** Such a download names its WebP files in `.webp-unchecked`. Once a decoder exists, they get the full decode before anything chooses them, and a damaged one joins `.webp-problems`, so it never takes the place of its PNG twin. Apply file icons converts each item on its own: one file that can't be converted leaves only that item out, with its reason in the review, and the rest change.
- **ZIP import.** Candidates are read only when they are tried, so an import holds only the artwork it keeps, and the bytes the entries actually inflate to count toward the 128 MB limit, whatever sizes they claim. A ZIP of 18 apps in four formats, each entry claiming 10 bytes and inflating to 16 MiB, peaked at 2,117 MB with the old program and at 305 MB now.
- **The offer.** The link is usable after a pack loads the usual way and after start (the busy state used to leave it greyed). The tray menu offers WebP support and Setup's failed downloads from their own state, also while the window is hidden or shows the Launcher, and a failure while hidden is told once in a balloon; an offer that ended while hidden no longer comes back. One Not now puts away the offer of both chosen packs, until another pack is chosen. The status line names what the chosen packs leave out at start and after every reading of the packs. An import, Choose icon or new pack whose WebP this PC can't read offers WebP support. WebP support installed while another task runs reads the packs again when that task ends, and the status line says so meanwhile.
- **Smaller fixes.** Setup's page words each pack choice through the installed program: "1 pack", and "at least" or "size unknown" when some sizes are not known. A tray whose first look found no Windows decoder looks again when it reads the packs, so the Store extension installed meanwhile is found. The Setup suite's upgrade phase names an empty local release, so a wrong offer can never reach GitHub. `WINDOWS.md` lists WebP for Choose icon and New pack.

Results: the shortcut suite passes 188 checks (3 new), the native tray suite 714 (15 new; nine of them run in a process of their own, because a process loads WebP support once), the tray bridge 29, the file icon suite 49 (1 new), the catalog suite 36 (1 new), the pack edition suite 106 and the real Setup 380 lifecycle checks (1 new). Test-TaskbarPins passes 14 and Test-TaskbarWindows 22. BetterIcon was not running on this PC, so the Setup suite had no running copy to guard.

Against the code before these fixes, with soft checks: the three new shortcut-suite checks fail (the elevated child loaded the DLL from the checkout's pins; the shared copy held `COPYING` with the linked file's contents; the elevated Apply threw "contents changed since preview"), the new catalog check fails (no `.webp-unchecked`; the damaged WebP was chosen), the new file icon check fails (the whole request failed with "The WebP file is damaged or incomplete."), and all 15 new native checks fail against the previous build's tray program, while the eight earlier WebP checks run in the same program still pass there. The new Setup check needs the new tray program's wording and was not run against the old Setup.

Not tested: a real elevated pass (stood in for by the seams, with a protected copy of the module standing in for an installation only administrators can change), Windows' decoder appearing while BetterIcon runs, and Setup's page in an interactive install.

## 1.28.0 WebP artwork, WebP support and Setup's optional downloads - 2026-11-22

Pack artwork may now be WebP. Windows' own decoder (WIC) reads it, and where Windows has none, Google's libwebp 1.6.0, which BetterIcon installs only when asked. Whether Windows can read WebP is decided once per process by decoding the spec's 16 x 16 fixture A4 through WIC, never from the registry. This PC has WIC's decoder, so the paths without it ran through seams: `BETTERICON_WEBP_DECODER=none` stands in for a PC with no decoder at all and `=libwebp` for one without WIC's decoder, and the libwebp release zips came from a local folder (`BETTERICON_TEST_LIBWEBP`, `BETTERICON_LIBWEBP_SOURCE`), never from GitHub, where the release does not exist yet.

Results: the shortcut suite passes 185 checks (16 new), the native tray suite 699 (18 new), the tray bridge 29 (2 new), the file icon suite 48 (1 new), the catalog suite 35 (10 new), the pack edition suite 106 (1 new) and the real Setup 379 lifecycle checks (77 new: 17 for the optional downloads, and 60 that the user's files stay untouched through the three new install phases). BetterIcon was not running on this PC, so, as in the previous round, the Setup suite had no running copy to guard. Test-TaskbarPins passes 14 and Test-TaskbarWindows 22. The native suite now passes without exceptions: the nine slider checks that read 2 px in the last round read 1 px for the channel and 1.5 px for the thumb at every size.

- **Spec checks.** All 27 of the spec's Windows checks are in place with their exact titles: ten in the native pack library checks (one of them, "A folder import prefers WebP over a PNG of the same icon", replaces the check that a PNG wins), eight in the catalog suite, seven in the shortcut suite, and one each in the file icon suite and the hover previews of the pack edition suite. They ran with Windows' decoder, and the no-decoder checks through the seam.
- **libwebp.** Nine shortcut-suite checks run each case in a fresh Windows PowerShell, since a process loads the DLL at most once: refused with the offer when it is not installed; installed only from a zip that matches its pinned SHA-256; decoded exactly (A4's four known pixels) through the DLL loaded by its full path, with a decoy of the same name first on PATH and in the working folder never loaded; the x64 build in 64-bit and the x86 build in 32-bit Windows PowerShell; the ARM64 build chosen for an ARM64 process, a genuine ARM64 DLL by its PE header that this x64 PC cannot load (error 193), so WebP falls back; a DLL changed by one bit refused before it loads; and, for an elevated process, no load from the per-user folder, a load from an administrators-only folder after copying the verified DLL there, and a refusal once other users can change that folder.
- **Left-out artwork and the offer.** A WebP that can't be read gives way to its PNG twin; without one, the item is left out and the status line names it with the reason, three names at most. Where the reason is that this PC can't read WebP, **Install WebP support** appears beside the status line and in the tray menu, never in a dialog, and other reasons offer nothing. After the install the left-out items load at once, in the tray and through the bridge, without a restart.
- **Setup's optional downloads.** The installed program answers what to offer: `--probe-webp` by exit code, `--setup-status` with the packs still to download and their sizes. The real Setup, run silently, logs each decision: WebP support hidden where Windows decodes WebP and offered with its size where the seam says it cannot, both pack lists offered with the sizes the package measured, nothing downloaded or started without `/DOWNLOADS`, a failed download (an empty release folder) that lets Setup finish while BetterIcon keeps the request and offers it again, the pinned library installed from the local release, and an upgrade that does not offer WebP support already installed. The pack sizes come from `PackSizes.tsv`, which `Build-WindowsPackage.ps1` writes from the artwork it checked; all 32 packs match the sizes `macOS/pack-sizes.py` measured.
- **The slider.** This PC's display reports 144 DPI while Windows applies 120 to the app. At that scale the label, number box, unit and Reset button sit on half pixels that change with the window's state, so fixed margins put the slider's channel anywhere from 0.5 to 2 px off: a fresh window measured 0.5 px with the old program, the full suite 2 px. The slider is now placed after each layout from its own native channel and thumb rectangles onto the middle of the row's text. A new check also makes the row's text a fifth larger and finds the slider 0.25 px off the middle.
- **Other fixes found on the way.** A folder import again ignores duplicate files of a format it does not use (two PNGs beside an SVG), which an early version of the WebP import had made ambiguous. The Setup suite asked the app to stop while it was still reading the packs again after installing WebP support; the app refuses Setup's stop request while it is busy, by design, so the suite now asks up to three times, and the app notes the downloads as finished only once the packs are read again. The file type suite waits for the program to be idle before starting each operation and answers each review dialog once; it had reported "A file icon operation must show one review" now and then.

Against the code before this change (an unchanged copy of `Windows/`, and the previous build's payload for the suites that run on it), with every assertion made soft so each check reports on its own: all earlier checks still pass with the new test files (169 shortcut, 27 tray bridge, 25 catalog and 47 file icon checks), and 35 of the 41 new checks that can run there fail or stop with an error first. The native ones ran as small programs compiled against each build's own `BetterIcon-Tray.exe`: seven of the ten new pack library checks fail on the old program (its decoder kept 902 of the ring's 9,216 pixels), the local preview draws the fallback icon instead of the WebP, and the new slider check reads 1.125 px off the middle of the row (1.5 px with larger text) against 0.125 px (0.25 px) now. The six that pass there only add coverage, because the old code ignored WebP in packs or already did the same: a truncated WebP's PNG twin applies, a pack with WebP and PNG twins counts each icon once, downloaded WebP rows verify by Git blob, a damaged WebP gives way to its PNG in an import, one-frame animated WebP is refused, and a WebP-imported pack exports PNG only. The eight tray checks of the WebP offer and Setup's hand-over do not compile against the old program, which has none of these features. The old Setup was not run: its program answers `--probe-webp` with an error box, and its script has no optional downloads.

`Build-PackCatalog.ps1` rewrites `PackCatalog.tsv` byte for byte. Run with `-Revision -CheckOnly` against a throwaway Git repository, it reports a damaged WebP and stops, warns about a WebP without a PNG, and checks by header only when the seam hides the decoder.

Not tested: a PC without WIC's WebP decoder (stood in for by the seam), loading the ARM64 build (checked by its PE header only), a real elevated pass, the GitHub release download (the release does not exist; every download came from a local folder), Setup's page in an interactive install (the silent runs exercise the same decisions), and the pack downloads Setup hands over, which run the same worker download as choosing a pack but would need GitHub.

## 1.28.0 review fixes for icons after app updates - 2026-11-22

A review with verification confirmed 27 findings in the first build of this feature. All were fixed, each with a check that fails on that build's sources (or, for the two checks that could not fail, on code broken on purpose) and passes now:

- A record Restore app defaults or a one-app restore could only leave behind, because its shortcut was missing, is let go instead of themed again when an update brings the shortcut back. A one-app restore now also keeps that app at its own icon when its only shortcut was missing. Records an earlier version kept after a partly refused Restore app defaults are let go too, and its records no longer suggest a pack for new shortcuts.
- A shortcut a person makes beside a missing one is no longer taken for an update's rename: a rename needs the same signs as a new shortcut. Taskbar pins are never written by a pass. A name typed in another case for a one-app restore no longer makes the records unreadable. A failed Apply after a shortcut was set back by hand leaves no earlier pack waiting.
- File icons are re-applied only for apps installed for the current account; a change to the icon of an app installed for all users, or of an Open with entry, is reported and left alone.
- Icons another account put into the shared folder before it was protected are moved aside at the first protected pass. A saved shared icon whose file was changed is made again from its pack, and the saved icon is used when the pack is not on the PC.
- An empty or damaged recorded shortcut is reported as changed by Restore and Apply while Windows Installer is idle. A shortcut written with a time ahead of the clock is not left waiting. The state lock waits up to 15 seconds, and a lock held longer is answered as still being updated.
- The tray keeps shortcut events that arrive while it is busy or checking and looks at them afterwards, telling its own writes apart by their contents; due times run on a steady clock. A shortcut that stays in flux is checked after 1, 2, 5 and 15 minutes, then only with its next change. The shared action always ends with a word on the status line and offers the shortcuts again when they were still being written. All-users Apply and Restore take the shared offer away until a check looks again. A held lock does not turn the automatic shared option off, and after Windows refuses, the option shows off and one click turns it back on. Unreadable records are reported once for each reason. A shared shortcut set back by hand is written down once. The notices of one check are shown together, and the tooltip goes with its notice. A shortcut that keeps changing back stays alone until Apply icons, as its notice says. The status line under the buttons speaks only of what they do. Open at login shows off when its entry starts a copy of BetterIcon that is gone, and Setup's copy takes such an entry over.

Two existing checks got more realistic fixtures: the rename check now records the update's Windows Installer session and the renamed shortcut's creation, and the check of a record written by an earlier version now dates that record before the update. The Windows Installer log check now compares the sessions with the log's own transaction events and reports a read error instead of passing on an empty list. The file icon suite registers its per-user app in the user's own classes, as such an install does.

While testing the event fix, the tray turned out to see `PhotoCraft.lnk~RF1a2b3c.TMP`, the name Windows gives a file for a moment while it replaces one, as an ArtCraft shortcut. The earlier ten seconds of ignored events had hidden that; the tray now looks only at names that end in `.lnk`, and the burst check shows that BetterIcon's own writes start no second check.

Results: the shortcut suite passes 169 checks (12 new), the tray bridge 27 (1 new) and the file icon suite 47 (1 new). The pack edition suite passes 105, the catalog suite 25 and the real Setup 302 lifecycle checks, none of them new. Test-TaskbarPins passes 14 and Test-TaskbarWindows 22. The native tray suite has 681 checks (25 new). In the build before the last, the slider checks below passed, and that run stopped later on the burst check that found the `.TMP` name above. In the last runs, after a display change on this PC (the session now reports a 2560 x 1440 display at 144 DPI, while the user setting is 120), the nine checks that measure how the native size slider's channel lines up with its label, number, unit and Reset button read 2 px against a limit of 1.5 px. The previous build's own code and tests fail the same check with the same numbers on this PC now, so the cause is the display, not this change. With those nine reported and the run carried on, the other 672 native checks pass, all 25 new ones included.

Against the previous build's sources (`w11-reapply`), with every assertion soft: every earlier check still passes, and all 14 new console checks fail. Of the 25 new native checks, the 17 for these findings fail on that build's program; the 8 that only add coverage (the balloon trace and a click on a balloon, the manual shared action that succeeds, Refresh installed apps after Not now, file icons coming back and the notices for a shortcut set back or given another icon, and the real login entries) pass there too. The strengthened Windows Installer log check and the new check of the shared folder's production access list were also run on code broken on purpose: with a log query that finds nothing, the old assertion still passed and the new one fails; with every signed-in account added to the trust list, the check that runs on a seam still passed and the new one fails.

The shortcut suite passes 157 checks, 60 of them new. An update is simulated as an MSI performs one: new program files, then the shortcut deleted and written again with the app's own icon, either with no icon of its own or with one in Windows Installer's cache. The checks cover re-applying the recorded icon with the updated launch settings intact, the updated shortcut becoming the new original, Restore and Apply after an update, an ArtCraft Launcher self-update with its app ID, an update that moves the program or renames the shortcut, and shortcuts a person edited, gave another icon, set back to the app's own icon or pointed at another program, which are all left alone. They also cover Windows Installer running, shortcuts written seconds ago or held open, read-only shortcuts, skipped shortcuts, a missing saved icon, the catalog's running-window icons, ten classifier decisions for advertised shortcuts, and a damaged manifest.

Shared shortcuts run on disposable folders standing in for the shared Start menu and Desktop. Elevation is stood in for by seams in a normal run, so the all-users pass, its path guard, the Restore guard against a saved original that starts another program and the protected access list of BetterIcon's own folder are exercised without administrator rights. A junction planted inside that folder is not followed.

New shortcuts are themed only when the app's own Windows Installer transaction was running as the file appeared. The checks feed the installer's log from a file and show that shortcuts made by a person are refused by their own signs even while that install runs: Explorer's copy names, launch arguments, any chosen icon including the app's own, copies, files older than the last Apply, another program and a Startup folder. One check reads this PC's real Application log, read only.

The tray bridge passes 26 checks, six new: re-apply, a read-only preview, no state created when nothing needs fixing, the shared action refused without elevation, malformed skip lists and new shortcuts only while a pack is applied. The file icon suite passes 46, five new, for an app installed for this account only whose update rewrites or removes its own class icon.

The native tray suite passes 656 checks on a private desktop, 27 new: a check at start with no window, dialog or prompt, the five-second quiet period, one check for a burst of changes, a watcher overflow, waiting for Windows Installer, the three-a-day limit, a new shortcut themed silently, no writes when nothing needs fixing, the Launcher showing a changed shortcut's own icon, Setup's stop request during a check, a refused shortcut and a missing saved icon each reported once and not retried until the shortcut changes, Apply waiting for a running check, the shared action and Not now, a new shared shortcut offered by the same action, the automatic option offered only where Windows elevates without asking and used without a click, the wording of the notices for one app with several shortcuts, and Open at login with fixture keys in place of the Run and StartupApproved keys. No elevated helper is started in fixture mode.

The real Setup passes 302 lifecycle checks, five new: no login entry from Setup itself, the entry added once at the installed copy's first start, pointed at the new version by an upgrade, removed by uninstall, and the real Run and StartupApproved values left untouched. The previous build's run counted 307, ten of them checks that the user's running BetterIcon kept its process ID through each phase; BetterIcon was not running on this PC during this run, so the suite had no such process to guard. The pack edition suite (105) and the catalog suite (25) have no new checks.

Against the sources of the previous build (folder `1.28.0`), with every assertion made soft so each check reports on its own: all 97 earlier shortcut checks, 20 tray bridge checks and 41 file icon checks still pass with the new test files, and every new console check fails, except the ten classifier decisions, which stop with an error first because that build has no `Get-ShortcutChange`. The new native checks do not compile against its program, which lacks the new fixture switches, result fields, `AppEntry.Change` and `Preferences.OpenAtLogin`. Its Setup and payload fail the three login checks that expect an entry; the two that expect none pass there, since that build writes no login entry at all.

Not tested: a real elevated pass on the shared shortcuts of this PC, a real ArtCraft Launcher self-update, a real app install that adds a shortcut, and the balloon itself. Until the review fixes below, no check covered the balloon at all; since then fixture mode's balloon trace and a click on a balloon are checked, but not the balloon Windows draws on the interactive desktop.

## 1.28.0 file type packs - 2026-11-20

The native tray suite passes 623 checks from source and on the packaged Bundled executable. It ran on a private Windows desktop, so no test window opened on the interactive desktop. New checks choose packs in both pickers, confirm that browsing leaves the Launcher on the applied pack, and apply, cancel and restore file icons through the review. They also use both remove buttons, and check at 790 × 570, 900 × 690 and 900 × 900 that no button label is cut off.

File icon tests write only to disposable keys under `HKCU\Software\BetterIcon-Fixtures` and `HKCU\Software\BetterIcon-ProjectFileTests`. The 41 registry checks cover extensions that share a file class, a format that follows another ArtCraft app, artwork drawn once per app, file types given to an app through Open with, and exact restoration. A read-only review of this PC's real registry listed 24 file classes as ready, including the Open with entries for `.fcproj` and `.svg`, and 15 as skipped, each with a reason.

The Bundled payload also passed 73 edition checks, 97 shortcut checks, 20 tray bridge checks, 23 catalog checks and 295 isolated installer lifecycle checks.

Earlier Bundled packages held only the ArtCraft Launcher icon for Edgework and Foldmark. Those packs keep editable copies in `svg/` and `png/` subfolders, and the package scan treated each app's two SVGs as ambiguous. The pack folder's own files now win. New checks compare every theme's icons with the apps it lists, in the source checkout and in the packaged edition, and the package build stops if a pack is short of its catalog entry.

The suite holds the mouse button down on a Launcher app from inside the native list's own loop. It reads the artwork drawn smaller, centered and darker, then at full size after release and after a press that turns into a drag.

Each of the 20 app icon choices is selected in turn. The checks confirm that the app takes that icon's own dark or light tone as its background, that the window, grids, menus and primary buttons follow, and that every text and button pairing meets a 4.5:1 contrast ratio, with main text at 7:1 or more. Seven schemes were also rendered off-screen and inspected.

Not tested: the On-demand edition, which needs the three Mike22 file type sets published and pinned first. No file icon was written to the real registry or checked in Explorer.

## 1.23.1 tray opening behavior

The native tray suite opens each tab from the tray, checks ties and differing proportions, and measures the gap above the bottom taskbar. It also opens Launcher by shortcut while the larger Manage Icons page is visible.

## 1.23.0 independent tab sizes - 2026-11-18

The native tray suite resizes each tab, sends clicks to the Windows tab control, and reads the divider’s actual screen coordinates after each switch. It closes and reopens the fixture to check that both dimensions persist. It also exercises the compact Launcher footer, the larger Manage Icons minimum, tray placement at a screen edge, and work areas with negative coordinates or less space than the saved sizes.

## 1.22.0 launcher links - 2026-11-18

The native tray suite checks the Launcher shortcut's position, both links' typography and theme colors, and keyboard access to the shortcut editor. It saves a new binding in disposable preferences, disables it, and exercises startup with a saved binding held by another window. For the version link, the suite verifies the repository URL and activates the same shell handler with a disposable launch target.

## 1.21.0 taskbar shortcuts and running apps - 2026-11-17

Disposable Windows shell links exercised two icon packs, renamed pins, exact executable
and argument matching, changed links, individual restore, and byte-for-byte recovery.
The fixture uses a private taskbar folder. The existing shortcut suite also passed
against copies of installed ArtCraft shortcuts, including MSI-advertised targets.

Separate WinForms processes exercised already-open and newly opened windows. The
tests read the installed small and large icons back from those windows and checked
the property Windows uses for an explicit taskbar group's icon. They also checked
that group identity survived switching and restoring artwork. The fixture did not
create or update real pins. Explorer's rendered taskbar button was unavailable for
visual inspection on the test host.

## 1.20.0 app installer and outer window frame - 2026-11-17

The native outer-frame fixture passed 76 checks across activation, forced
nonclient redraw, hide/show, minimize/restore, handle recreation, Dark/Light/System,
high contrast, and resize/rounded-region geometry. The normal nonclient frame
paint is suppressed while activation and native resizing remain enabled.
Computer Use showed clean Dark-mode edges in Launcher and Manage Icons; the user
stopped the inspection before Light/System and repeated focus checks. DWM border
attribute readback is unavailable on this host, so automated geometry and message
checks do not establish the absence of every transient compositor frame.

The new app installer has dedicated local lifecycle checks in
`Test-AppInstaller.ps1`, using its real Setup definition with an isolated identity.
The complete native suite passes 455 checks on the packaged 1.20.0 executable.
`Test-InstallerLifecycle.ps1` passes 17 focused checks covering busy and modal
refusal, delayed startup, absent instances, errors, and leaving a real older
release untouched. Compiler-only
checks pass for public and isolated identities, spaces/apostrophes in fixture
paths, and rejection of incomplete test isolation defines. Final package and
installation test receipts are emitted by those scripts alongside their artifacts.

## 1.19.3 visible dropdown outline - 2026-11-17

Native print rendering matches the theme's border color around the entire
dropdown in 25 combinations of light/dark/system/high-contrast palettes and
normal/focused/disabled/resized/recreated states. Arrow-key selection and
opening/closing the native dropdown pass. The normal paint path was exercised;
offscreen window-DC pixels are unavailable, so these captures establish native
print rendering rather than desktop visual inspection. No Computer Use was used.

## 1.19.2 smooth dark-mode glyph - 2026-11-17

Offscreen comparisons of the real 32px glyph show 78 partially transparent edge
pixels instead of a binary edge. The crescent retains transparent margins and
the existing silhouette. Sun and System glyphs are pixel-identical across four
palette colors. Native-size and enlarged generated images were inspected;
Computer Use was not performed.

## 1.19.1 unselected launcher opening - 2026-11-17

Native checks cover opening from the tray, cursor hotkey and show signal with
no app selected, Enter without a selection, intentional keyboard selection,
type-to-filter selection and preserving an explicit choice during resizing.
Empty-filter rebuilds do not manufacture a selection. The focused run passed
147 checks, including eight new selection checks. Computer Use inspection was
not performed.

## 1.19.0 aligned slider and exact size entry - 2026-11-17

Local native checks measure the slider's actual channel and thumb against the
size-row text and Reset button. Typed-size coverage includes Enter, focus loss,
Escape, invalid values, artwork limits, persistence and synchronization with
slider, reset and wheel changes. Both icon grids retain native rendering.

The focused run passed 33 checks, including 22 new size-editor checks. Across
Dark, Light and System at minimum, default and tall window sizes, the channel
center differed from the row controls by at most one pixel. The existing
pointed native thumb differs by at most 2.5 pixels. Enter and Escape are tested
through native keyboard preprocessing. Installer and JSON bridge checks passed
95 and 20 checks respectively using disposable shortcuts and active HyGel art.
These are automated native fixtures; Computer Use inspection was not performed.

## 1.18.3 straight tab divider - 2026-11-17

The native header checks now require square inner corners at the shared divider
and 32-pixel outer upper corners, while retaining all window-surface, keyboard,
high-contrast, theme and resize coverage. Inactive labels use the muted palette
color; high contrast keeps system text colors.

The synthetic grid-navigation test saves and restores its own thread's keyboard
state around its unmodified Right-arrow check. Controlled Ctrl and Shift cases
reproduce the previous fixture failure and pass with that isolation; no global
keyboard state or production input handling changes.

## 1.18.2 rounded tab corners - 2026-11-17

Native rendered-pixel checks verify the 32-pixel upper tab curves, square lower
joins and absence of light outlines in Dark, Light and System, with either tab
selected at minimum/default/tall sizes and after handle recreation. Native tab
navigation and the existing window-resize checks remain in the full local suite.
Full-popup pixel checks also cover the outer resize margin and all four rounded
corners so a contrasting rectangular content surface cannot interrupt the curves.
Computer Use remains skipped; these checks use isolated native test controls.

## 1.18.1 flat window and tab edges - 2026-11-17

Native rendered-pixel checks cover the tab headers and page perimeter in Dark,
Light and System, at minimum/default/tall sizes, with either tab selected and
after handle recreation. The previous 1.18.0 executable fails the border-pixel
checks, detecting its white/gray native outlines. DWM border-color readback is
unavailable on the local host (HRESULT 80070057) and is explicitly skipped;
the main popup requests no decorative DWM border while high contrast keeps the
system default. Existing native edge/corner hit-test,
rounded-region, keyboard, layout and menu checks remain in the full suite.

Computer Use remains skipped. The paint regression uses isolated native test
controls and does not capture or operate the user's desktop.

## 1.18.0 Manage Icons redesign - 2026-11-17

Local native regression coverage exercises the direct Remove pack button and
default-pack protection; the renamed Manage Icons tab; footer app-icon selection
and persistence for all sixteen variants; automatic dark/light pairing; the
Dark, Light, System cycle; menu placement and input guards; and tray hotkey and
pack-command dialogs, including cancellation and recovery of tray input.

Layout checks cover 790x570, 900x690 and 900x900 windows at 24, 128 and 184-pixel
icon sizes, plus larger artwork and label visibility. Vertical growth goes to
the pack preview, which retains at least one complete icon/name row. Short
windows and oversized artwork use the surrounding scroll area without overlapping
the controls or footer. Existing SVG, native alpha rendering, loading, shortcut
location choice, and exact restoration checks remain in the suite.

The user requested skipping Computer Use. These are automated native fixture
checks on disposable packs and shortcuts, not physical mouse/keyboard inspection.
No installed ArtCraft shortcut is modified by this validation. The shortcut
installer backend is unchanged from the previously tested version.

## 1.17.0 shortcut locations chosen per operation - 2026-11-17

All 21 focused native checks passed for the new location flow. Settings has no
location dropdown and fits at 790x570 and 900x690. Settings Apply/Restore, tray
Restore and applying the virtual default each open a fresh Current user / All
users prompt. Both prompts state that All users requires administrator privileges,
fit their native controls at the shipping display DPI, and pause parent/tray input.

Canceling a location choice leaves preferences, shortcuts and backup state
unchanged. A current-user Apply/Restore round trip restores both disposable
shortcuts byte-for-byte even with an opposite legacy scope preference. All-users
Apply/Restore reviews show shared locations and administrator requirements;
canceling either review leaves the prior installation intact and avoids elevation.
The selected location is local to that operation. Existing scope preferences are
retained for compatibility. The backend's scope, review and elevation protections
are unchanged. One-app restoration continues to filter to the clicked application.

The user requested skipping Computer Use for this update. Verification uses local
native event/worker tests and disposable shortcuts. No real shared shortcut was
modified and no new UAC interaction was exercised during these checks.

## 1.16.0 SVG packs, rounded resizing and clean icon edges - 2026-11-17

All 308 local native checks passed from source. New coverage includes SVG-only
packs, format preference independent of ZIP order, original-vector ZIP sharing,
custom/per-app edits, fresh large-vector rendering, paths/CSS/gradients/clipping,
embedded PNGs, harmless doctypes without external resolution, and invalid/linked
artwork rejection before library mutation. The real PowerShell worker applies an
SVG pack as a seven-frame Windows ICO and restores the disposable shortcut's
original bytes. All 133 CLI checks passed on both PowerShell 5.1 and 7, including
SVG discovery, selection, conversion, application and restoration.

Native outline tests verify the selected 32-pixel radius, transparent cutouts,
all eight edge/corner resize directions through child controls, minimum/large
window sizes and recreated handles. The test executable now uses the shipping
DPI-aware manifest. Settings controls fit at 790x570 and 900x690, including the
native appearance pickers at the machine's scaled display DPI.

Both grids now upload straight BGRA through native DIBs and Common Controls v6
at every size. Independent mathematical alpha-compositing checks on the actual
grid pass for RGBA/PArgb artwork at 24/136/512 pixels on black, white, dark and
selection backgrounds, within one channel value. Repeated replacement, clearing
and disposal leaves the native GDI object count unchanged. Existing 1024-pixel
detail, labels, filtering, context actions, busy themes, loading, hotkeys and
backup/restore checks remain passing. No source artwork is recolored or rewritten.

Builds, dependency restoration and all verification run locally. SVG dependencies
are version/hash locked and embedded in the executable with license notices.
Windows 10, ARM64 and per-monitor DPI transitions remain unverified.

## 1.15.1 themed busy grids - 2026-11-16

All 270 local native checks passed from source. New coverage measures painted grid background pixels and native text/background colors while busy in Dark, Light and System, including appearance notifications and input recovery. Native mouse selection, keyboard activation/navigation, context actions and wheel zoom remain paused; handle recreation and a simulated System-to-Light update preserve painting and the input pause. Existing real save, loading, error cleanup, large-image, launcher and restore checks remain passing.

With approval, Computer Use inspected both tabs in Dark, Light and System using an external isolated test host that held the launcher's actual shared busy state visible. Backgrounds, labels and artwork retained the selected palette; System followed the machine's current dark setting. The test used 14 disposable probe shortcuts and its own settings. All 14 fixture shortcuts and 14 installed shortcuts remained byte-identical; production preferences and pack metadata were unchanged. All test processes were closed. No OS appearance setting was changed.

The checkout incorporates upstream's OmegaDarling artwork-directory rename. Windows retains saved preference/plan IDs, accepts the public directory name as an alias, and packages artwork under its physical public directory. Both names resolve to the same artwork. All 126 installer checks passed on PowerShell 5.1 and 7, and all 20 bridge checks passed locally. Windows 10, ARM64 and per-monitor DPI transitions remain unverified.

## 1.15.0 per-app icon editing - 2026-11-16

All 253 local native checks passed from source. Coverage replaces the removed Settings restore-picker checks with per-app artwork editing: context actions remain available without a restore backup, empty-space and busy states clear both actions, built-ins become complete personal copies, only the chosen assignment changes, both grids update immediately, and personal edits retain names, authors, other assignments and immutable earlier revisions. The selected pack and per-app default choices persist without altering unrelated preferences or Windows shortcuts. Invalid artwork preserves the library and preferences and clears loading. Repeated built-in copies get unique names, and editing from ArtCraft default creates a personal pack without modifying the default.

Existing right-click restoration, Settings layout, resizing, pack sharing, appearance, loading and launcher checks remain passing. Eight checks for the removed individual restore controls were retired; their selective-restore backend and context-menu coverage remains. The native tests exercise the assignment command directly; the Windows file-picker click-through has not been visually inspected for this version. All builds and validation run locally.

## 1.14.2 borderless resizing - 2026-11-16

All 250 local native checks passed from source. New checks verify all eight resize hit targets, that child controls leave those targets reachable, native sizing support without a caption or window buttons, a full client area, and ordinary client interaction in the interior. Existing Settings layout, placement, keyboard, pack, appearance and shortcut checks remain passing.

With the user's permission, Computer Use inspected an isolated window containing 14 disposable probe shortcuts. A bottom-right drag changed its bounds from 900x690 to 815x615; a left-edge drag stopped at the 790-pixel minimum width; another corner drag enlarged it to 793x618. Settings reflowed without overlap and no title bar appeared. The fixture used its own settings with the global hotkey disabled. No installed shortcut or production preference was changed by inspection. This does not verify per-monitor DPI transitions or Windows 10.

## 1.14.1 borderless popup - 2026-11-16

All 239 existing local native checks passed from source after removing the main popup frame. Coverage includes tray toggling, hidden startup, cursor/tray placement and screen clamping, Escape handling, Settings layout at both tested sizes, loading feedback, icon-only mode, large images, pack changes, hotkeys, and restoration. The popup keeps its 900x690 content area while its title bar and frame are removed. No new tests were added for this small appearance change; native window-style metadata provides a direct caption/control check after installation. No Computer Use was performed. All builds, tests, and package validation run locally.

## 1.14.0 optional app names - 2026-11-16

All 239 local native checks passed from source. Eleven new checks cover older-preference defaults, the Show app names control updating both native grids, tighter cells, retained item names/tooltips/artwork caches, saved choice, typing with names hidden, the correct context-menu target, handle recreation, re-enabling names, asynchronous pack changes, and a fresh message-loop startup with names disabled and 512-pixel images. Existing loading, layout, appearance, keyboard, sharing, and restoration checks remain passing.

Visual labels use the native hidden-label style; item text and metadata stay intact. No custom item rendering or artwork conversion is involved. No Computer Use was performed. Installer and bridge behavior is unchanged apart from version; prior baselines remain applicable. All builds, tests, and package validation run locally.

## 1.13.0 loading feedback - 2026-11-16

All 228 local native checks passed from source. Ten new checks exercise the real pack selector: immediate named loading feedback, an active marquee bar, disabled conflicting actions, retained old artwork and preferences, separate indicator layout, prevention of overlapping loads, UI heartbeat messages during decoding, successful completion and persistence, preservation of other settings, and failure cleanup restoring the last successful pack. Cross-thread control checks are enabled during these tests. The failure fixture changes only in-memory metadata and dismisses its test error dialog; it does not change installed packs or shortcuts.

The two earlier synchronous selection checks now wait for completion while pumping the native window's messages. Existing large-image, default restoration, hotkey, appearance, pack sharing, and full shortcut apply/restore checks remain passing. Image preparation uses detached bitmaps and an owned fallback icon on a worker; native controls and image lists are updated on the window thread. No Computer Use was performed. Installer and bridge behavior is unchanged; their earlier baselines remain applicable. Builds, tests, and packages run locally.

## 1.12.1 Start menu shortcut - 2026-11-16

Local shortcut validation uses the real per-user Start menu entry and Windows Shell metadata. The shortcut targets the native executable directly, supplies the source/helper folder explicitly, and uses its embedded icon. Launching it while BetterIcon runs reuses that process; cold-launch and managed-shortcut refresh checks use the same entry. Creation does not enable start at login or change ArtCraft shortcuts, preferences, packs, or backups. No Computer Use is needed for these checks.

The native UI and installer implementation are unchanged; the 1.12.0 native and 1.11.1 installer/bridge baselines below remain applicable. The version, launch script, shortcut command, package contents, and documentation changed. Build and package validation run locally.

## 1.12.0 appearance and app identity - 2026-11-16

All 218 local native checks passed from source. Appearance checks cover migration from old preferences, invalid-value fallback, System/Dark/Light resolution, the current Windows app theme and its notification callback, high contrast colors, and normal-text contrast. They select all 16 app icons through Settings and verify the window, small tray frame, preview, and saved choices. They also verify automatic pairing, an independently pinned variant, unchanged existing preferences, busy controls, and Dark/Light hotkey and pack-editor dialogs. Existing launcher, restore, sharing, large-icon, keyboard, and nonoverlapping Settings checks remain passing.

All 16 embedded 32-pixel icon frames preserve the dedicated 32px sources' opaque pixels exactly. Local package checks compare all 32 approved PNG sources byte for byte, verify the 16 embedded multi-size conversions, and inspect all seven Win32 default-icon frames against Sage Dark. Small frames use the dedicated artwork; larger frames retain the original source detail. Packages retain 218 ArtCraft shortcut ICOs and their original PNG previews, plus both BetterIcon source sets for local rebuilding.

An approved Computer Use inspection briefly displayed the isolated Dark launcher before the user stopped it with physical Escape. No further Computer Use followed. In-process native rendering fixtures subsequently confirmed separate grid positions and corrected dropdown spacing. Full physical inspection of Light/System and a real OS-theme transition remains unverified; automated checks exercise those palette decisions and the notification callback without changing Windows settings.

Installer and worker behavior is unchanged apart from the Windows version; the 1.11.1 baseline below remains applicable. Builds, tests, and packaging run locally. Windows 10, ARM64, per-monitor DPI transitions, and live elevated shared-folder writes remain unverified.

## 1.11.1 ArtCraft Launcher defaults - 2026-11-16

All 178 local native checks passed. Added checks cover personal Launcher artwork and spaced-name imports, implicit executable icons, reviewed custom-icon restoration through the native worker, correct fallback artwork, and selecting an already-default icon from the right-click menu or Settings without rewriting the shortcut. A preview-only custom icon can return to its original, and other launcher behavior remains passing.

All 126 installer checks passed on Windows PowerShell 5.1 and PowerShell 7, including the Launcher identity, read-only discovery, missing bundled artwork, metadata-preserving custom icon application, no-write selective preview, and byte-for-byte restoration of an implicit-icon shortcut. Installed-copy checks preserved their originals. All 20 JSON bridge checks passed, including the existing-default flag and accepting the Launcher selector.

Read-only inspection of the installed ArtCraft Launcher showed an empty icon location and an existing executable target, with no BetterIcon backup. Its shortcut already used the executable's default icon; the popup's fallback and backup-only availability checks caused the reported issue. The fix resolves implicit icons and distinguishes an existing default from an unavailable backup. No Computer Use or new visual inspection was performed. Builds, packaging, and validation ran locally.

## 1.11.0 larger artwork - 2026-11-16

All 168 local native checks passed. New checks verify source-dependent slider limits, original PNG availability, native 512/1024-pixel images in both grids, complete icon bounds with labels underneath, exact one-pixel source detail and transparency, cache reuse, native handle recreation, right-click targeting above 256 pixels, clean scrolling Settings, range reduction when changing packs, and hidden startup with a saved 512-pixel size. Existing native wheel checks reach the actual bundled-artwork maximum instead of the former 128-pixel ceiling.

The bundle contains 218 original PNG previews alongside 218 shortcut ICOs. All PNG bytes match their source artwork; source dimensions are 1024, 1083, or 1254 pixels square. Windows shortcut installation still uses the native ICO files. Personal PNGs retain the existing 4096-pixel limit. Native rendering is used above the WinForms ImageList limit, with explicit ownership and cleanup. Compact views start with small caches that grow only as needed.

All 120 installer checks passed on both Windows PowerShell 5.1 and PowerShell 7, including installed shortcut copies with originals unchanged. All 18 JSON bridge checks passed. Builds, packaging, pixel checks, native event checks, and fixture restoration ran locally. No Computer Use or new visual inspection was performed for this version.

## 1.10.0 icon context menus - 2026-11-16

All 155 local native checks passed. New checks dispatch native context-menu messages to both icon grids, verify the clicked app and location rather than an earlier selection, reject empty-space and busy requests, disable missing backups, support keyboard requests, and keep menu keys from filtering or switching tabs. Settings and default-pack previews use the selected shortcut locations.

A full native integration check applies a theme to two disposable shortcuts, invokes the icon's restore action while Settings points to a different scope, verifies the review contains only the clicked app, and accepts the fixture restoration. The selected shortcut returns byte-for-byte to its original state; the other shortcut and backup remain themed. The catalog and saved default refresh correctly without changing Settings locations. This is native event and fixture-dialog coverage, not a physical right-click or visual inspection. Test windows use the fixture-only focus-dismiss bypass to avoid unrelated focus changes disrupting the checks.

Installer and worker logic is unchanged apart from the Windows version. The 1.9.0 baseline below remains applicable: 120 installer checks on Windows PowerShell 5.1 and PowerShell 7, plus 18 bridge checks. All builds, tests, and packaging ran locally.

## 1.9.0 ArtCraft defaults and individual restore - 2026-11-16

All 138 local native checks passed, including default-first ordering and persistence, protection from pack-management actions, original artwork in both grids, EXE/DLL resource indices, compressed ICO decoding, scoped individual-restore availability, dropdown keyboard behavior, and successful-only per-shortcut default preferences. Existing layout, launcher, wheel, hotkey, and pack-sharing checks remain passing.

All 120 installer checks passed on both Windows PowerShell 5.1 and PowerShell 7. Selective-restore checks cover aliases, exact restored bytes, untouched other apps and manifest entries, no-write preview, invalid/empty selectors, conflicts, verified original icon resources, and safe fallback with corrupt backups. Each run tested 12 installed shortcut copies (10 MSI-advertised); installed originals stayed unchanged. All 18 JSON bridge checks passed, including selective preview/restore and invalid selector handling.

Approved visual inspection used an isolated native test app. ArtCraft default appeared first, original icons rendered correctly in both grids, and 80-pixel previews and the per-app restore section remained separated while scrolling. The default option showed one full-width restore-all action. Selecting EffectCraft enabled its restore button and opened a review listing only its one fixture shortcut; the review was cancelled. All 14 installed shortcut hashes remained unchanged. The final Escape guard is covered by native tests. Builds and checks ran locally; elevated writes to live shared folders remain untested.

## 1.8.0 Settings layout - 2026-11-16

All 110 local native checks passed. Eight new checks cover the three Settings sections, nonoverlapping controls and horizontal fit at 790x570 and 900x690 with both 24- and 128-pixel icons, built-in pack action availability, and keyboard isolation while either pack menu is open. Existing launcher, wheel, shared-size, pack and worker checks remain passing.

Visual inspection of the isolated native test app confirmed separated sections, accessible shortcut controls through vertical scrolling, a separate status/footer area, and a growing 128-pixel preview without overlap into the next section. Pack actions opened and closed correctly, and Reset restored 48 pixels. No installed shortcut icons or personal packs were changed. Installer/bridge logic is unchanged except its version; the 1.5.0 baseline remains applicable. Builds and validation ran locally.

## 1.7.0 compact grids and wheel resizing - 2026-11-16

All 102 local native checks passed. Native item rectangles confirm that launcher labels sit below the icons and items form compact rows. The Settings pack preview uses the same saved image size, updates immediately from cached artwork, retains its selection, and resets with the launcher. Existing filtering, keyboard launch, tray, hotkey, pack-management, sharing, and worker regressions also pass.

Native WM_MOUSEWHEEL checks cover Ctrl+wheel enlarging and shrinking both grids through the shared slider, persistence, retaining the active filter/selection, fine-resolution partial steps, 24/128-pixel bounds, and refusing size changes while busy. Ordinary wheel input leaves the size unchanged. These exercise actual native window-message dispatch; physical mouse-wheel input and final visual inspection of this version remain unverified.

The installer/bridge implementation changed only its version number; their 1.5.0 validation below remains the baseline. All builds and validation ran locally.

## 1.6.0 adjustable launcher icons - 2026-11-16

All 96 local native checks passed, including saved-size startup, migration from older preferences, bounds enforcement, resizing native image lists from cached artwork, preserving the active filter and selection, and resetting to the original compact layout. Theme, shortcut scope, and hotkey preferences remain intact when saving the size; saving a hotkey also retains the chosen icon size.

In the isolated native UI fixture, the Settings slider reached 24 and 128 pixels. Small icons showed all 14 app shortcuts, large icons remained readable in a scrollable grid, and the 128-pixel setting survived a full process restart. Reset restored 48 pixels and the original three-column layout with all 14 shortcuts visible. The Settings controls fit the default popup. These checks used disposable launch-probe shortcuts and did not apply icons to installed shortcuts.

The installer and JSON bridge implementation changed only its version number; the 1.5.0 installer and bridge results below remain their baseline. All builds and validation ran locally.

## 1.5.0 pack sharing, credits, and retirement - 2026-11-16

All 90 local native checks passed, including 14 additional catalog/author/sharing checks. Export/import into independent libraries preserves Unicode pack names, public author credits, and both PNG and ICO bytes. Renaming the ZIP or importing its extracted folder preserves metadata. Checks also cover explicit overwrite, failed export preserving an existing ZIP, stale selection rejection, unsupported metadata rejection without changing the library, and older personal libraries without author fields. The catalog contains 13 themes and 218 icons; the seven themes using legacy Craft-Icons-Zach IDs are credited to OmegaDarling, and Oil Slick is absent.

The 12 JSON bridge checks and all 104 installer checks passed locally on both Windows PowerShell 5.1 and PowerShell 7, including copies of 12 installed shortcuts (10 MSI-advertised). Installed originals remained unchanged. Oil Slick's 19 source icons and overview sheet were removed; no Linux installer code changed.

Native UI inspection confirmed solid blue selected tabs with white bold text, a darker unselected tab, and OmegaDarling in the built-in pack selector. Customize prefilled OmegaDarling in the editable author field. Saving a custom pack enabled Export ZIP; saving through the Windows dialog produced a valid ZIP with 19 images and the expected name/author metadata. Tests use a separate fixture library and disposable launcher shortcuts, with the default global hotkey disabled.

## 1.4.0 tabs and personal packs - 2026-11-16

All 76 local native checks passed: the prior startup, tray, hotkey, filtering, and worker coverage plus 24 checks for tabs and pack management. These cover an app-only Launcher, Settings keyboard isolation, creating and reopening personal packs, immutable edits, applying previously reviewed artwork, removal without breaking applied icons, byte-exact shortcut restoration, hiding/restoring built-ins, folder/ZIP imports, duplicate names, ambiguous files, unsafe ZIP paths, invalid images, unsupported apps, removed-pack edits, and oversized PNG dimensions. The 12 existing JSON bridge checks also passed.

The actual native UI displayed all 14 fixture app names in the clean Launcher grid. Typing `f` still narrowed it to FigCraft and FilmCraft. In Settings, Customize opened the per-app artwork editor; naming and saving a copy added a 19-icon personal pack, selected it, enabled Edit pack, and persisted its metadata and copied artwork. Settings remains scrollable when the popup is made smaller. These UI checks used isolated preferences, artwork, and disposable launch-probe shortcuts; no installed app or document was opened.

Personal packs use the existing installer through a worker request carrying the original user's pack directory, including when shared writes are elevated. Actual elevated shared-folder writes remain untested. The broader 104-check installer results below remain the baseline; the installer implementation changed only its version number for this update.

## 1.3.0 type-to-filter launcher - 2026-11-16

All 52 local native checks passed, including 14 new keyboard/filter checks. Coverage includes typing from a focused button, case-insensitive prefix narrowing, selection, Backspace, empty results, Escape clearing versus closing, fresh results after reopening, dropdown/modal isolation, and Ctrl+Backspace. Enter launched a disposable probe through its original fixture shortcut exactly once; Enter with no results launched nothing. Filtering reuses the loaded artwork.

The actual native popup displayed 14 fixture app names without scrolling, with no search field or Open selected button. Windows keyboard input narrowed `f` to FigCraft and FilmCraft, then `fil` to FilmCraft. Arrow navigation highlighted the second result; Enter produced exactly one FilmCraft launch receipt from the isolated probe. Backspace restored the two `fi` matches. No installed app or document was opened by these checks. Refresh remains available in the tray menu, and the global hotkey/settings are retained.

## 1.2.0 configurable global hotkey - 2026-11-16

All 38 local native checks passed on Windows 11, including the existing startup/tray/worker checks plus cursor centering, edge clamps, negative coordinates, small screens, preference migration, native registration and release, conflicts preserving the old binding, stale-message rejection, reserved-key validation, persistence, and rollback after a settings write failure. Registration tests use isolated function-key combinations and do not take the user's default hotkey.

The actual Settings dialog was inspected with 14 disposable app shortcuts: changing modifiers and disabling the shortcut saved successfully, and disabled state survived a full process restart. A configured shortcut was invoked through Windows keyboard input while File Explorer had focus. The popup moved to the cursor center; after hiding it, another invocation near the top edge reopened it with its top clamped to the screen's eight-pixel margin. Fixture logs confirmed the cursor, bounds, and working area. All 14 apps still fit without scrolling. The default is Ctrl+Alt+Shift+A; Settings is accessible from both the popup and tray menu.

Shortcut installer and worker behavior did not change; their broader 1.1.0 results below remain the baseline. No icon themes were applied to installed shortcuts for this feature. Negative-coordinate and small-screen coverage is automated geometry testing, not physical monitor or DPI-transition testing.

## 1.1.1 compact layout - 2026-11-16

The locally compiled 1.1.1 launcher passed all 15 existing native startup, tray-event, placement, and worker checks. Visual inspection at the unchanged default popup size showed all 14 current launch shortcuts in three columns and five rows without a scrollbar. The long custom PhotoCraft launcher name remained readable. Tiles use 48-pixel icons and omit shared/my-shortcut subtitles; the full name and shortcut path remain in the tooltip. No shortcut icons were changed for this layout check.

The installer and bridge logic are unchanged from the baseline below; their tests were not repeated for this layout-only update.

## 1.1.0 baseline

Validated locally on **2026-11-16**, on Windows 11 build **26300**, with a non-administrator token. No GitHub-hosted builds, tests, packaging, or validation jobs were used.

## Automated integration checks

| Runtime | Fixture location | Result |
| --- | --- | --- |
| Windows PowerShell 5.1.26100.9818 | Local D: drive; installed originals on C: | 104 installer checks passed |
| PowerShell 7.6.9 | Local D: drive; installed originals on C: | 104 installer checks passed |
| Windows PowerShell 5.1 / JSON worker | Disposable shortcuts and state on D: | 12 bridge checks passed |
| Native .NET Framework event/placement tests | Locally compiled application and fixtures | 15 checks passed |

Both runs used `Test-Windows.ps1 -TestInstalledCopies`. They exercised real Shell `.lnk` files, not mocked COM objects. The machine had 12 recognized shared Start-menu shortcuts, including 10 MSI-advertised shortcuts; only disposable copies were modified. SHA-256 comparisons confirmed the installed originals were untouched.

Coverage includes theme discovery, aliases/custom launcher names, Unicode/spaces/brackets in paths, no-write preview, icon installation, launch/installer metadata preservation, repeated apply, theme switching, exact restoration, interrupted journal recovery, later user edits, missing shortcuts, corrupt backups/manifests, concurrent-operation locking, stale preview rejection, invalid/ambiguous/missing icons, overlong path refusal, and the non-administrator all-users guard.

Version 1.1 checks also cover all 14 themes, installed-app discovery, seven-size PNG conversion, transparency/aspect ratio through native icon rendering, unchanged source artwork, JSON apply/restore, stale restoration review rejection both before and inside the state lock, and unknown-action rejection. A native-process worker regression test covers inherited PowerShell module paths: the restore helper hashes its manifest through .NET rather than depending on Get-FileHash discovery.

The native tests exercise the real NotifyIcon MouseUp subscription: first release opens, second release hides, a rapid pair ends hidden, and right-click does not toggle. Placement checks cover bottom/top/side taskbars, negative monitor coordinates, and small working areas. These are native event/geometry tests, not physical taskbar-click automation.

Each test run writes a JSON receipt and retains its fixtures. Run the same commands in [WINDOWS.md](WINDOWS.md) to obtain a receipt on another machine. Installed-copy counts vary with the apps installed.

## Manual Windows checks

- Opened the tray popup with an isolated configuration containing 14 copied launch shortcuts (13 distinct apps, including ArtCraft Launcher and a custom PhotoCraft launcher). Inspected the Satin artwork, search results, and placement on the current desktop.
- Observed focus-loss dismissal. For subsequent dialog automation, enabled the documented fixture-only KeepOpenForAutomation option because the automation host takes focus between calls.
- Applied Satin through the UI's review dialog to all 13 supported Craft shortcut copies. ArtCraft Launcher remained launch-only because it has no matching theme icon.
- Restored all 13 through the UI's restoration dialog. Verified every one of the 14 copied shortcuts matched its original bytes and all 14 installed originals were unchanged.
- Double-clicked PhotoCraft in the popup and observed its normal home screen. Closed that test instance without opening or editing a document.
- Verified a second executable invocation exited successfully while retaining the original launcher, and the scoped --stop control ended the test instance.

The 1.0 validation also checked themed icons in Explorer and launched a themed MSI PhotoCraft shortcut. Those historical checks do not imply that every 1.1 theme was visually inspected in Explorer.

## Limits of this validation

- No elevated writes to the actual shared Desktop/Start-menu folders were performed. The all-users permission guard was tested, and actual shared shortcut formats were tested through copies.
- Start-menu pinned tiles, existing taskbar pins, running-window icons, and app-update behavior have not been validated visually. They can use application-owned icons independently of a `.lnk` file.
- Windows 10, other Windows builds, managed organizational policies, network shares, and ARM64 were not tested.
- Multi-monitor and alternate-taskbar placement has automated geometry coverage; physical clicks and per-monitor DPI transitions across different hardware configurations still need broader user testing.
- The Linux scripts and shared artwork are unchanged. No Linux runtime test was performed for this Windows-only addition.

The Windows ZIP is produced locally by `Build-WindowsPackage.ps1`. It includes the native executable, Windows source, documentation, license, tests, and 218 ICO assets generated from the current shared artwork. PNG/ICNS artwork and Linux scripts remain in the full repository and are omitted from this Windows package. The build emits a SHA-256 sidecar for the ZIP.

The extracted package also passed the 104 installer, 12 bridge, and 15 native checks. Its 23 source/documentation files matched the checkout byte-for-byte.
