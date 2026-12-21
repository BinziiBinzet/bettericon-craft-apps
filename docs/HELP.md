# BetterIcon Help

Use **Launcher** to open your installed ArtCraft apps. Use **Manage Icons** to give apps and files a matching look, mix two different packs, or make a pack of your own. You can use Launcher without changing a single icon. BetterIcon looks after ArtCraft apps only, unless you [add other apps](#add-other-apps) yourself.

*Click a screenshot to enlarge it. The examples come from Windows, macOS and Linux. Version numbers and available packs may differ on your computer.*

| Getting started and changing icons | Packs, preferences and support |
| --- | --- |
| [Install and open BetterIcon](#install-and-open-bettericon) | [Make, import or share a pack](#make-and-share-packs) |
| [Launch and arrange apps](#use-the-launcher) | [Update or remove a pack](#manage-downloaded-packs) |
| [Bring back a hidden app](#bring-back-a-hidden-app) | [Change the size, labels or colors](#change-how-bettericon-looks) |
| [Choose a pack](#choose-a-pack) | [Find a setting](#settings) |
| [Change app icons](#change-app-icons) | [Update BetterIcon](#update-bettericon) |
| [Change one icon](#change-one-icon) | [Troubleshoot a problem](#troubleshooting) |
| [Change file icons](#change-file-icons) | [Quit or uninstall](#quit-or-uninstall) |
| [Add other apps](#add-other-apps) | |
| [Restore original icons](#restore-original-icons) | [Use the command line](#command-line) |

## Quick start

1. Open BetterIcon from the system tray on Windows or Linux, or the menu bar on Mac.
2. Click **Manage Icons**. Open **App icon pack** and pause over a pack to see its artwork. Click the pack to load it.
3. Click **Apply icons…**. Choose a location if asked, review the apps that will change, then confirm. Switch to **Launcher** to see the result.
4. To give documents their own look, choose a **File type icon pack** and click **Apply file icons…**. You can leave either side alone.

[![Manage Icons on Mac with HyGel app icons on the left, Skewd file icons on the right and separate Apply and Restore buttons beneath them.](screenshots/help/manage-icons-macos.png)](screenshots/help/manage-icons-macos.png)

*Follow either column down to its buttons. The left pair changes or restores apps. The right pair does the same for files.*

**Just browsing?** Selecting a different pack changes the preview. Launcher keeps showing the last app pack you applied. You can cancel the review without changing any icons. To undo a change you've already confirmed, use [Restore](#restore-original-icons).

## Install and open BetterIcon

Download the installer for your computer from [BetterIcon releases](https://github.com/BinziiBinzet/bettericon-craft-apps/releases/latest).

| Platform | Install | Default Launcher shortcut |
| --- | --- | --- |
| Windows 10 or 11 | Run the Windows `.exe` and open **BetterIcon** from Start. | **Ctrl + Alt + Shift + A** |
| macOS 12.4 or later | Open the `.dmg`, drag **BetterIcon** to **Applications**, then open that copy. | **Control + Option + A** |
| Linux | Extract the `.tar.gz`, open a terminal in the extracted folder and run `./install.sh`. Look for **BetterIcon for ArtCraft** in Applications. | **Ctrl + Alt + A** |

Windows Setup offers **Optional downloads**. On Mac and Linux, look for **Download icon packs now?** the first time you open BetterIcon. In a small Launcher window, click **Get icon packs…** to see the options.

Choose all app packs, all file packs or both if you want to work offline. To download just the packs you use, leave the boxes unchecked in Setup or choose **Not now** on Mac or Linux. Each pack downloads the first time you select it.

The keyboard shortcut opens **Launcher** at your pointer. Clicking the tray or menu bar icon opens the larger of your two saved tabs, with Launcher first if they're equal. Drag a window edge to resize each tab separately. Click the tray or menu bar icon again to hide the window.

Right-click the tray or menu bar icon for **Manage Icons…**, **Settings…** or **Exit BetterIcon**. On Windows and Mac, **Launch an ArtCraft app** opens an app directly from this menu. On Mac you can Control-click wherever this guide says to right-click. Pause over a control to see a short explanation.

[![Windows tray menu with Open BetterIcon, Launch an ArtCraft app, Manage Icons, Settings and Exit BetterIcon.](screenshots/help/tray-menu-windows.png)](screenshots/help/tray-menu-windows.png)

## Use the Launcher

Click an app once to open it, or type the beginning of its name. To open FilmCraft, type `fil` in **Launcher** and press **Enter** or **Return**. The letters appear in the lower left, where the shortcut usually appears.

[![Windows Launcher showing FilmCraft at the end of the top row, the keyboard shortcut at bottom left, and a closed eye and gear at bottom right.](screenshots/help/launcher-windows.png)](screenshots/help/launcher-windows.png)

*Along the bottom, click the shortcut to change it, the eye to reveal hidden apps, or the gear to open Settings.*

BetterIcon finds installed ArtCraft apps automatically. If you see one tile for an app with several identical shortcuts, you can still change all its shortcuts together in **Manage Icons**.

| To do this | Use |
| --- | --- |
| Open another match | Use the arrow keys, then **Enter** or **Return**. |
| Edit the search | **Backspace** deletes one letter. **Esc** clears the search. You can also clear it with **Ctrl + Backspace** or **Command + Delete** on Mac. |
| Open an app's menu | Right-click its tile, or select it and press **Shift + F10** or the Menu key. |
| Return from **Manage Icons** | Press **Esc** with menus closed. |
| Hide the window and keep BetterIcon running | Press **Esc** in Launcher with the search clear. |

### Change the shortcut

Click the shortcut in the lower left of **Launcher**, or open **Settings** and click **Change…** beside **Launcher shortcut**. Check the modifier keys you want, pick a **Key** and click **Save**. To disable it, clear **Enable system-wide hotkey** and save. If the combination is taken, open BetterIcon from the tray or menu bar and choose another.

[![Windows shortcut dialog with Enable system-wide hotkey unchecked and the key choices disabled.](screenshots/help/launcher-shortcut-windows.png)](screenshots/help/launcher-shortcut-windows.png)

*If the keys are gray, check **Enable system-wide hotkey** to edit them.*

### Arrange apps

Clear any search and close the [eye](#bring-back-a-hidden-app) before dragging. Drag a tile until the bar appears where you want it, then release. Press **Esc** during a drag to cancel. Newly installed apps appear after the ones you've arranged.

To return to the usual order, click **Settings → Launcher → App order → Reset**. This keeps your visibility choices.

### Bring back a hidden app

Right-click a tile and choose **Hide from Launcher** to take it out of the grid and, on Windows and Mac, the launch menu. The app stays installed and its shortcuts and icons stay in place.

1. In **Launcher**, clear any search and click the **eye** beside the gear. Hidden apps appear faintly in their usual positions.
2. Right-click the faint tile and choose **Show in Launcher**. The app is back in the grid.
3. Click the eye again to hide the remaining faint tiles. The eye closes each time you reopen Launcher.

[![Windows Launcher with the eye open, several faint icons and Show in Launcher highlighted in the right-click menu.](screenshots/help/show-in-launcher-windows.png)](screenshots/help/show-in-launcher-windows.png)

*Here the faint notebook is NoteCraft. The last menu item brings back just that app.*

A faint tile still opens its app when you click it. The eye is gray when there are no hidden apps to show.

### Use developer builds

Nightly builds installed by ArtCraft Launcher appear alongside stable apps with a **dev** tag. They open with their own settings. A nightly tile follows the main app's artwork. Its right-click menu only lets you hide or show it. The two developer options in [Settings](#settings) appear when a developer build is installed.

## Choose a pack

The two lists in **Manage Icons** work independently. **App icon pack** controls app artwork. **File type icon pack** controls document artwork such as PhotoCraft projects (`.pcraft`) or FilmCraft projects (`.fcproj`). Changing file icons keeps your default apps in place.

Packs are grouped by author. Hover over a name to preview the app set or a sample of file icons. Click the row or press **Enter** or **Return** to select it. Wait for **Downloading** and **Loading** to finish, then compare the two previews. Read the status line below the buttons for any missing artwork.

[![On Linux, hovering over Cryogenn’s dark app pack opens a square preview beside the list. The row still says Download.](screenshots/help/preview-app-pack-linux.png)](screenshots/help/preview-app-pack-linux.png)

*Hover to see the artwork. Click the highlighted row to download the pack.*

For example, try **Skewd on Squares** for apps and **Skewd** for files. A pack with both kinds of artwork appears in both lists. Select it on each side if you want a matching set.

## Change app icons

Choose an app pack in **Manage Icons** and click **Apply icons…**. Review the exact shortcuts, apps or menu entries before confirming. An app without a design in the pack keeps its existing icon.

| Location | Windows | Mac |
| --- | --- | --- |
| **Current user** | Your Desktop, Start menu and matching taskbar pins | Apps and aliases in your home folder, including your Desktop |
| **All users** | The shared Desktop and Start menu | Apps in the main Applications folder and elsewhere outside your home folder |
| **Everywhere** | Both sets of shortcuts | Both locations |

**Windows** puts many ArtCraft shortcuts in the shared Start menu. Choose **Everywhere** to include those alongside your own shortcuts. Click **Apply theme** after reviewing the list. If you decline the administrator request, Windows leaves the shared shortcuts alone and keeps any changes already made to yours.

**Mac** goes straight to review if all your apps are in one location. BetterIcon changes the Finder icon. A running app can display its own Dock icon until you quit it.

**Linux** shows the desktop entries that will change. BetterIcon applies the icons for your account, including personal copies of system menu entries. Other accounts keep their icons.

**After an ArtCraft update**, leave BetterIcon running so it can put your icons back. Newly installed apps can also pick up the last applied pack if it includes their artwork. On Mac this covers the locations you included when you applied the pack. If you add a folder of existing apps later, apply the pack again.

### Change one icon

To change **only PhotoCraft** and leave your other apps alone, make a pack with one image.

1. In **Manage Icons**, click **New pack…** and give the pack a name.
2. Click **Choose…** on the PhotoCraft row and pick an image. Leave the other rows empty.
3. Click **Save pack**. With that pack selected, click **Apply icons…**. Confirm once the review shows that only PhotoCraft will change.

[![Create icon pack on Linux. Pack name and Author sit above a scrollable list with Choose and Clear buttons on each row. Save pack is at the lower right.](screenshots/help/new-pack-linux.png)](screenshots/help/new-pack-linux.png)

*Scroll inside the list to find PhotoCraft. After you choose an image, its filename replaces **Unassigned** on that row.*

**The quick way is the Launcher.** Right-click an app's tile, choose **Choose icon…** and pick an image. The app gets the icon straight away, with no review. BetterIcon keeps it in the pack that is applied: a built-in pack becomes a personal copy, a personal pack is edited in place, and with the original icons applied BetterIcon starts a pack of your own. The Launcher shows that pack from then on. On Windows, expect the administrator request if one of the app's shortcuts is shared.

To replace one design **within a set** without applying it yet, select the app pack you want to start from in **Manage Icons**, right-click the app in the preview and choose **Choose icon…**. Pick an image. Windows and Mac save the choice immediately. On Linux, finish with **Save pack**. A built-in pack becomes a personal copy. An existing personal pack is edited in place. **Apply icons…** reviews the whole resulting pack.

## Change file icons

In **Manage Icons**, choose a **File type icon pack** and click **Apply file icons…**. Review the changes and any skipped items, then confirm.

| FilmCraft app | FilmCraft project (`.fcproj`) |
| :---: | :---: |
| <img src="../Craft-Icons-OmegaDarling/Skewd%20on%20Squares/FilmCraft.webp" width="132" alt="Purple film reel on a square app tile."> | <img src="../Craft-Icons-OmegaDarling/Skewd_filetypes/FileTypes/FilmCraft-files.webp" width="132" alt="Matching purple reel on a document with a folded corner."> |
| Skewd on Squares | Skewd |
| **Apply icons…** | **Apply file icons…** |

### Windows and Linux

File icons apply by type across your account. A native ArtCraft project such as `.pcraft` can get a design even before you've chosen an app to open it. Common formats such as PDF generally need an ArtCraft app as their default opener. For example, a PDF that opens in another reader can keep that reader's icon even when the pack includes PDF artwork.

- **Windows** uses one icon for extensions registered together. If several image formats share one Windows file class, they change together.
- **Linux** assigns icons by MIME type. Common formats follow your default app as it changes. Press **F5** in an open Files window. A thumbnail may still cover the file icon.

### Mac

Finder stores the icon on each file. After clicking **Apply file icons…**, select files or folders, click **Choose**, then review and confirm.

- **Select files** for a one-time change. Listed formats can use the pack's artwork regardless of which app opens them.
- **Select a folder** to include matching files in its subfolders and keep new files up to date. BetterIcon checks while running and catches up at the next launch. Hover over the folder count beneath the file pack to see the paths. A subfolder you've already assigned its own pack keeps that pack.
- **To stop automatic changes**, click **Restore file icons…** and choose the folder. Restoring a single file leaves the folder rule in place.

BetterIcon leaves files with their own custom icons alone. A Finder icon replaces the thumbnail and changes file metadata, so a sync service may notice the change. The file contents stay the same. If you edit or update a pack used by a watched folder, that folder's icons can update automatically.

## Add other apps

BetterIcon changes only ArtCraft apps until you turn on **Settings → Customize icons beyond ArtCraft?**. A **Beyond ArtCraft** section then appears in Settings, and BetterIcon also looks after the apps you add there. It never touches an app you haven't added.

1. Click the **gear**, then turn on **Customize icons beyond ArtCraft?** under **Apps and icon packs**.
2. Under **Beyond ArtCraft**, click **Add app…** and choose the app. You can also right-click an empty part of **Launcher** and choose **Add app…** there.
3. The app gets a tile in **Launcher**. Right-click it and choose **Choose icon…** to give it an icon straight away, or apply a pack that has one for it.

| | Where **Add app…** looks |
| --- | --- |
| **Windows** | Shortcuts on your Desktop and in the Start menu, with a search box. **Browse…** takes a shortcut file from one of those places, or any program file (`.exe`). A program that no shortcut starts gets one in your Start menu, which BetterIcon deletes again when you remove the app. |
| **Mac** | A file panel. Choose any app, in any folder. |
| **Linux** | The apps your applications menu shows, with a search box. **Choose program…** takes any program file, AppImages included. A program with no menu entry gets one, which BetterIcon deletes again when you remove the app. |

An added app goes by its whole name. For example, a shortcut called **PhotoCraft with Roodini** counts as PhotoCraft until you add it, and is an app of its own afterwards. Capital letters, spaces and punctuation don't matter, so **Blender** and **blender** are the same app. You can add up to 64 apps, and you can [hide](#bring-back-a-hidden-app) their tiles like any other.

| To | Do this |
| --- | --- |
| Give the app's files an icon | In a pack of your own, choose artwork on the **<App> files** row, select the pack under **File type icon pack** and click **Apply file icons…**. The icon covers the file types that app opens. File types your system runs, such as scripts and installers, are never changed. |
| Put its own icon back | Right-click its tile and choose **Restore original icon**. |
| Remove the app from BetterIcon | Right-click its tile and choose **Remove from BetterIcon…**, or click **Remove…** in Settings. The app and the files it opens get their own icons back. **The app itself stays installed.** |
| Stop altogether | Turn **Customize icons beyond ArtCraft?** off. Every added app gets its own icons back, and BetterIcon remembers your list for next time. |

**Packs can carry icons for other apps.** A pack that does says so beside its icon count, such as **12 icons + 3 beyond ArtCraft**. When you apply one and it has an icon for an app on this computer that you haven't added, BetterIcon offers to add the app first. **Not now** changes nothing. See [Import artwork](#import-artwork) for how such a pack is laid out.

**Expanded packs have icons for many other apps.** While the switch is on, the **App icon pack** list also has packs such as **Ink Expanded**. Each is one of OmegaDarling's styles with its 24 ArtCraft icons and 90 more, for apps such as Blender, Discord, Firefox and Notion.

- One downloads when you choose it: 3 to 21 MB, or up to 134 MB on a computer that can't read WebP. The offers to download every pack at once leave them out.
- Turn the switch off and they leave the list. ArtCraft apps keep the icons you applied from one, and the pack you had chosen is chosen again when you turn the switch back on.

On Windows, an app's file types are the ones its own program opens, so an app whose shortcut starts another program with a script, such as Python, has none. On Linux they are the types the app is the default for. On Mac, BetterIcon sets the icon on the files and folders you choose, as for ArtCraft files.

## Restore original icons

| What to undo | What to click |
| --- | --- |
| One app | Right-click the app in **Launcher** or the app preview and choose **Restore ArtCraft default**. For an app you added, the item is **Restore original icon**. |
| App icons | In **Manage Icons**, click **Restore app defaults…**. With **ArtCraft default** selected, click **Restore ArtCraft defaults…**. |
| File icons | Click **Restore file icons…**. With **Original file icons** selected, click **Restore original file icons…**. On Mac, choose the files or folders to restore. |

Choose the same location you used to apply the icons, if asked. Review the list and confirm. App and file restores are separate. If you changed an icon yourself or a backup is missing, check the review for items BetterIcon will leave alone.

**Removing a pack leaves applied icons in place.** Use the restore buttons before uninstalling BetterIcon if you want the originals back.

## Make and share packs

### Import artwork

In **Manage Icons**, click **Import… → From ZIP…** or **From folder…** and choose one pack. Try the [Daybreak starter ZIP](community/daybreak-starter-pack.zip) for a PhotoCraft app and project icon. After import, select the pack in each list you want to use and apply the icons.

| Daybreak app icon | Daybreak project icon |
| :---: | :---: |
| <img src="screenshots/help/daybreak-app.png" width="112" alt="PhotoCraft app icon with mint mountains and a gold sun."> | <img src="screenshots/help/daybreak-project.png" width="112" alt="PhotoCraft project icon with the same landscape on a gold page."> |
| `PhotoCraft.png` | `FileTypes/pcraft.png` |

Use the same naming pattern for your own artwork. Name each app image after the app and put file icons in a subfolder called `FileTypes`. Here is a folder you could import as a pack.

```text
My pack/
  PhotoCraft.png
  FilmCraft.png
  FileTypes/
    pcraft.png
    fcproj.png
    PhotoCraft-files.png
```

`pcraft.png` gives PhotoCraft projects their own design. `PhotoCraft-files.png` supplies a fallback for other PhotoCraft formats, including eligible unlisted types that open in PhotoCraft by default. To assign an image with any filename, use **New pack…** instead.

Artwork for [other apps](#add-other-apps) goes in a subfolder called `Beyond`, each image named for its app. Art for the files such an app opens goes in `FileTypes`, named for the app with `-files` after it.

```text
My pack/
  PhotoCraft.png
  Beyond/
    Blender.png
  FileTypes/
    Blender-files.png
```

The pack's own folder is for ArtCraft apps only, so an image for another app is read only from `Beyond`. BetterIcon keeps this artwork with the pack even when the app isn't added on your computer, and exports it again. Versions before this one ignore both.

PNG, still WebP, self-contained SVG and ICO work across platforms. For a pack you can share, keep images within 4,096 pixels per side and 16 MB each, and the unpacked folder under 128 MB. BetterIcon stores imported WebP artwork as PNG. See the [Community Guide (PDF)](community/making-icons-for-artcraft.pdf) for artwork and packaging examples.

### Create, edit and export

Right-click the **selected pack name** at the top of either column for pack actions. Right-clicking an app picture opens that app's menu instead.

| Goal | Steps |
| --- | --- |
| Start from scratch | Click **New pack…**. Enter a name and optional author credit. Use **Choose…** beside any app or file type. Assign at least one image and click **Save pack**. |
| Make a copy | Right-click a pack, choose **Customize…**, give the copy a name and save. |
| Change a personal pack | Right-click it and choose **Edit pack…**. Use **Choose…** to replace an image or **Clear** to remove the assignment. Click **Save pack**. |
| Share or back up a personal pack | Right-click it, choose **Export ZIP…** and save the ZIP. The recipient can import it directly. To export a published pack, customize and save a copy first. |

After saving, use the appropriate **Apply** button for the icons you want to change. **Clear** removes an assignment from the pack. Use [Restore](#restore-original-icons) to undo an icon already applied.

## Manage downloaded packs

BetterIcon checks for new artwork at startup and about every 30 minutes. A dot on the **refresh arrows** beside the pack lists means new or updated packs are available. Click the arrows to refresh the lists. Your selections stay in place.

| Pack label | What to do |
| --- | --- |
| **Download** | Select the pack while online to get its artwork. |
| **Downloaded** | Select it even when offline. |
| **Update available** | Select it to download the changes. Apply again to update existing shortcuts, apps or file icons. |
| **No longer offered** on Windows | Keep the local copy if you still need it. Once removed, it can't be downloaded again from the catalog. |

Select a pack, then click **Remove app pack** or **Remove file pack** under the lists. If a pack supplies both kinds of artwork, removing it affects both lists.

- **Clear local copy** frees space and keeps the pack available to download again. If BetterIcon needs the files to maintain your icons, apply another pack or restore the originals first.
- **Remove from list** hides a published pack and clears any download BetterIcon no longer needs. Bring it back with **Settings → Apps and icon packs → Built-in packs → Restore**, or right-click the app pack name and choose **Restore built-in packs**.
- **Removing a personal pack deletes it from your library.** Export a ZIP first if you may want it again. Restoring built-in packs can't recover it.

## Change how BetterIcon looks

Open **Manage Icons**. These controls change BetterIcon's own display.

- **Show app names** toggles the labels under icons. You can still hover for names or type to search.
- **Launcher icon size** changes both tabs. Drag the slider, type a pixel size and press **Enter**, or click **Reset** for 48 pixels. You can also hold **Ctrl** and scroll in either tab. On Mac, **Command** also works. The maximum depends on the artwork.
- The **appearance button** at the lower right cycles through **Dark**, **Light** and **System**. System follows your desktop's appearance.
- Click **BetterIcon's own icon** beside the gear to choose a color and a light or dark version. This also changes the window colors. Choose **Match app theme** to have the icon follow the appearance setting again.

| BetterIcon icon | Sage | Clay | Teal | High contrast |
| --- | :---: | :---: | :---: | :---: |
| **Dark** | ![Sage Dark](../Windows/Assets/AppIcons/32px/betterIcon_icon_sage_dark.png) | ![Clay Dark](../Windows/Assets/AppIcons/32px/betterIcon_icon_clay_dark.png) | ![Teal Dark](../Windows/Assets/AppIcons/32px/betterIcon_icon_teal_dark.png) | ![High contrast Dark](../Windows/Assets/AppIcons/32px/betterIcon_icon_contrast_dark.png) |
| **Light** | ![Sage Light](../Windows/Assets/AppIcons/32px/betterIcon_icon_sage_light.png) | ![Clay Light](../Windows/Assets/AppIcons/32px/betterIcon_icon_clay_light.png) | ![Teal Light](../Windows/Assets/AppIcons/32px/betterIcon_icon_teal_light.png) | ![High contrast Light](../Windows/Assets/AppIcons/32px/betterIcon_icon_contrast_light.png) |

*These are four of the color choices. Look for this symbol between the appearance button and the **?** in [Manage Icons](#quick-start).*

## Settings

Click the **gear** at the lower right of either tab. **Back** or **Esc** returns to the tab you came from. The **?** beside the gear, and at the lower right of **Settings**, opens this guide. Some options appear only when they apply to your computer.

| Section | Controls |
| --- | --- |
| **General** | **Open at login** starts BetterIcon in the background on Windows and macOS 13 or later. **Launcher shortcut → Change…** sets the shortcut. **Check for BetterIcon updates** controls checks for the app itself, and **Check now** looks at once. |
| **Launcher** | **App order → Reset** restores the usual order. **Show developer builds in the Launcher** includes nightly builds. **Show dev tag on developer builds** controls the badge independently. |
| **Apps and icon packs** | **Installed apps → Refresh** scans for apps. **Available icon packs → Refresh** checks the catalog. **Built-in packs → Restore** brings back removed published packs. **Customize icons beyond ArtCraft?** lets you [add other apps](#add-other-apps) and lists the expanded icon packs. |
| **Beyond ArtCraft**, while that switch is on | **Add app…** adds an app. **Remove…** makes BetterIcon leave an app alone again, and uninstalls nothing. |
| **Apps and icon packs** on Mac and Linux | Click **Add…** beside **Another apps folder** on Mac or **Another applications folder** on Linux. Choose the folder containing the apps on Mac or their `.desktop` entries on Linux. |
| **Shared shortcuts** on Windows | **Apply…** handles pending shared shortcuts. **Apply icons to shared shortcuts automatically** is available where Windows grants access without a prompt. |
| **Downloads** on Windows | **WebP support → Install…** adds image support if needed. **Chosen in Setup → Download** resumes optional downloads after a failure or after you click **Stop**. |

On Mac, use **Open Login Items** if macOS asks you to allow startup. The Linux installer adds BetterIcon to your desktop's startup applications.

## Update BetterIcon

BetterIcon checks for a new version when it starts and every four hours while running. To look right away, click **Check now** in **Settings → General**; the status line says what it found. Click **Update available** beside the version at the bottom of **Manage Icons** or **Settings** to read what's new. Clicking the version text itself opens the project on GitHub.

- **Update now** downloads and checks the installer, installs the new version and reopens BetterIcon with your settings, packs and applied icons. You can cancel while **Cancel** is available.
- **Later** leaves the reminder in place.
- **Skip this update** hides the reminder until a newer version comes out. To reconsider, open **Settings → General → What's new…** and choose **Stop skipping** or **Update now**.

If you see **Open download page**, or you're using a version earlier than 1.37, install the newer release manually. Finish any edits or icon changes first. Turning off **Check for BetterIcon updates** leaves pack checks running.

## Troubleshooting

Start with the status line in **Manage Icons**. It reports download progress, skipped artwork and actions that need your attention.

| Problem | What to try |
| --- | --- |
| An app is missing | Clear the Launcher search. Check the [eye](#bring-back-a-hidden-app), then **Settings → Installed apps → Refresh**. Windows needs a working Desktop or Start menu shortcut. On Mac or Linux, add the folder containing the app or its desktop entry. |
| The preview changed but the app didn't | Apply the pack and check the review. On Windows, check whether the shortcut is shared. On Mac, quit the app to see its Dock icon at rest. |
| A Windows shortcut still has its old icon | Use **Apply your icons to shared shortcuts…** if offered. For a taskbar pin, reapply with **Current user** or **Everywhere**. If the pin is missing from the review, unpin it and pin the updated shortcut from Start. Keep BetterIcon running for open windows. |
| macOS blocked an icon change | Allow BetterIcon under **System Settings → Privacy & Security → App Management** if available, then quit and reopen BetterIcon. |
| A pack or image is missing or damaged | Reselect a downloaded pack while online to repair it. For personal artwork, open **Edit pack…**, replace the flagged image or clear the row, then save. |
| A shortcut or tray icon is unavailable | On Mac, VoiceOver uses **Control + Option + A**. Choose another shortcut. On GNOME, enable an AppIndicator tray extension. On other Wayland desktops, assign `bettericon --launcher` in the desktop's keyboard settings. |

## Quit or uninstall

**Exit BetterIcon** stops the shortcut and background checks. Applied icons stay in place. If you want the originals back, [restore both kinds of icons](#restore-original-icons) before quitting. Export personal packs you want to keep.

- **Windows** — Uninstall BetterIcon from **Settings → Apps**.
- **Mac** — Move **BetterIcon** from Applications to the Trash.
- **Linux** — Run `./uninstall.sh` from the extracted graphical package.

## Command line

- **Windows** — From a source checkout, use `Windows/Start-Tray.cmd` to launch BetterIcon. The [Windows command guide](../Windows/WINDOWS.md#command-line-use) covers listing packs, previewing changes with `-WhatIf`, applying and restoring shortcuts.
- **Mac** — Run `/Applications/BetterIcon.app/Contents/MacOS/BetterIcon --help` for options. Use `--list-apps` or `--list-packs` to see available names. `--apply` and `--restore` preview changes until you add `--yes`.
- **Linux** — Use `bettericon --launcher` or `bettericon --manage` to open a tab, `bettericon --tray` to start in the background, `bettericon --version` to check the version and `bettericon --quit` to exit. If your shell can't find it, use `~/.local/bin/bettericon` as the command.

For platform requirements and installation details, see the [Windows guide](../Windows/WINDOWS.md), [Mac guide](../macOS/README.md) or [Linux guide](../Linux/README.md).
