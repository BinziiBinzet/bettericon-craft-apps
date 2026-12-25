# BetterIcon Help

Open your apps from the **Launcher**. Give your apps and files a matching look in **Manage Icons**, with a ready-made icon pack or one of your own. You can use the Launcher without changing a single icon.

*Click a picture to enlarge it. The pictures come from Windows, macOS and Linux, and details can differ on your computer.*

| Getting started and changing icons | Packs, settings and help |
| --- | --- |
| [Install and open BetterIcon](#install-and-open-bettericon) | [Make, import or share a pack](#make-and-share-packs) |
| [Open and arrange apps](#use-the-launcher) | [Remove a pack](#remove-a-pack) |
| [Choose a pack](#choose-a-pack) | [Change the size, names or colors](#change-how-bettericon-looks) |
| [Change app icons](#change-app-icons) | [Find a setting](#settings) |
| [Change one icon](#change-one-icon) | [Update BetterIcon](#update-bettericon) |
| [Change file icons](#change-file-icons) | [Solve a problem](#troubleshooting) |
| [Add other apps](#add-other-apps) | [Quit or uninstall](#quit-or-uninstall) |
| [Restore original icons](#restore-original-icons) | [Use the command line](#command-line) |

## Quick start

1. Open BetterIcon from the tray on Windows or Linux, or from the menu bar on a Mac.
2. Click **Manage Icons** and open the list under **App icon pack**. Rest the pointer on a pack to see its icons, and click one to choose it.
3. Click **Apply icons…**. A window says how many of your apps get the icons. Click **Apply** there.
4. For your files, choose a **File type icon pack** and click **Apply file icons…**. You can leave either side alone.

[![Manage Icons on a Mac: HyGel app icons on the left, Skewd file icons on the right, and one Apply button under each.](screenshots/help/manage-icons-macos.png)](screenshots/help/manage-icons-macos.png)

*Apps are on the left, files on the right. The **•••** button beside each list has everything else you can do with a pack.*

**Just looking?** Choosing a pack only changes the preview. Your icons change when you apply it, and you can [put the original ones back](#restore-original-icons) at any time.

## Install and open BetterIcon

Download the installer for your computer from [BetterIcon releases](https://github.com/BinziiBinzet/bettericon-craft-apps/releases/latest).

| | Install | Keys that open the Launcher |
| --- | --- | --- |
| **Windows** 10 or 11 | Run the `.exe`, then open **BetterIcon** from Start. | **Ctrl + Alt + Shift + A** |
| **macOS** 12.4 or later | Open the `.dmg`, drag **BetterIcon** to **Applications** and open it there. | **Control + Option + A** |
| **Linux** | Extract the `.tar.gz`, open a terminal in its folder and run `./install.sh`. Then open **BetterIcon for ArtCraft** from your applications. | **Ctrl + Alt + A** |

Each icon pack downloads when you choose it. To have them all ready offline, choose them under **Optional downloads** in Windows Setup, or click **Download** where a new installation on a Mac or Linux asks **Download icon packs now?**

The keys open the **Launcher** at your pointer. A click on the icon in the tray or menu bar opens the larger of your two tabs. Another click hides the window, and so does a click elsewhere. BetterIcon goes on in the background.

Right-click the icon in the tray or menu bar for **Manage Icons…**, **Settings…** and **Exit BetterIcon**. On Windows and a Mac, **Open an app** opens one of your apps from there.

[![The tray menu on Windows: Open BetterIcon, Open an app, Manage Icons, Settings and Exit BetterIcon.](screenshots/help/tray-menu-windows.png)](screenshots/help/tray-menu-windows.png)

Drag an edge to resize the window. Each tab keeps its own size. Rest the pointer on a button, list or menu item to read what it does. On a Mac, Control-click works wherever this guide says right-click.

## Use the Launcher

Click an app to open it, or type any part of its name and press **Enter**. For FilmCraft, `fil` is enough. An app that is already open comes to the front.

[![The Launcher on Windows. At the bottom are the shortcut on the left and a closed eye, a question mark and a gear on the right.](screenshots/help/launcher-windows.png)](screenshots/help/launcher-windows.png)

*At the bottom: the shortcut, which you can click to change it, the eye for hidden apps, **?** for this guide and the gear for Settings.*

| To | Do this |
| --- | --- |
| Open another window of an app, on Windows and Linux | Hold **Shift** while you click it or press **Enter**. |
| Pick another match | Use the arrow keys, then press **Enter**. |
| Change what you typed | **Backspace** deletes a letter. **Esc** clears it all. |
| See what you can do with an app | Right-click its tile, or select it and press **Shift + F10** or the Menu key. |
| Go back from **Manage Icons** | Press **Esc**. |
| Hide the window | Press **Esc** in the Launcher with nothing typed. |

BetterIcon finds your ArtCraft apps by itself, also those you install later. An app has one tile, even with several shortcuts. Two programs with one name have a tile each.

Where BetterIcon can't tell which window is an app's, the app opens again. If you want that every time, turn off **Settings → Switch to apps that are already open**. A Mac has no such switch: macOS brings open apps to the front by itself.

### Change the shortcut

Click the shortcut at the lower left of the Launcher. Check the keys to hold down, choose a **Key** and click **Save**. To do without a shortcut, clear **Open the Launcher with a shortcut**.

[![The window Launcher shortcut on Windows, with Ctrl, Alt and Shift checked and the key A.](screenshots/help/launcher-shortcut-windows.png)](screenshots/help/launcher-shortcut-windows.png)

### Arrange apps

Drag a tile until the bar appears where you want it, then let go. **Esc** during the drag puts the tile back. This works while nothing is typed and the eye is closed. Apps you install later go to the end.

To return to the usual order, click **Settings → App order → Reset**.

### Hide apps

Right-click a tile and choose **Hide from Launcher**. The app stays installed and keeps its icon.

To bring it back, click the **eye** at the lower right. Hidden apps appear faintly at their places. Right-click one and choose **Show in Launcher**. A faint tile still opens its app. The eye closes each time you open the Launcher, and is gray while no app is hidden.

[![The Launcher on Windows with the eye open, four faint tiles, and Show in Launcher in the menu of one of them.](screenshots/help/show-in-launcher-windows.png)](screenshots/help/show-in-launcher-windows.png)

*The faint envelope is MailCraft. The last menu item brings it back.*

### Developer builds

Nightly builds from ArtCraft Launcher stand beside your other apps with a **dev** tag. They open with their own settings and show the icon of the app they belong to. Two switches in [Settings](#settings) hide the tag or the builds.

## Choose a pack

The two lists in **Manage Icons** are independent. **App icon pack** is for your apps. **File type icon pack** is for your files, such as PhotoCraft projects (`.pcraft`). A pack with both kinds of artwork is in both lists.

Rest the pointer on a pack to see its icons and who made it. Click it, or press **Enter**, to choose it. In an open list, a letter takes you to the next pack that begins with it. A pack that isn't on your computer yet downloads first, and the Launcher goes on working meanwhile.

[![On Linux the list of app packs is open. Beside it are the icons of Cryogenn’s dark pack with the line Created by Cryogenn.](screenshots/help/preview-app-pack-linux.png)](screenshots/help/preview-app-pack-linux.png)

*Rest the pointer on a pack to look at it. Click it to choose it.*

The line under a list says how much the pack covers, such as **Icons for 20 of your 24 apps**. Rest the pointer on it to see how many icons the pack has in all. If one of its images can't be used, the line at the bottom of the window says which, and why.

| Label | Meaning |
| --- | --- |
| **In use** | You applied this pack last. |
| **Download** | It downloads when you choose it. |
| **Downloaded** | It is on your computer and works offline. |
| **New** | It came since you last opened the list. |
| **Update available** | Choose it to get the changes, then apply it again. |
| **No longer offered** (Windows) | You have a copy, but it can't be downloaded again once you remove it. |

The lists keep themselves up to date. BetterIcon looks for new packs when it starts and about every 30 minutes, and a dot marks a list with something new. Nothing downloads until you choose it. To look at once, click **Settings → Look now**.

For a matching set, try **Skewd on Squares** for apps and **Skewd** for files.

## Change app icons

Choose an app pack and click **Apply icons…**. A window says how many of your apps get the pack's icons. On a Mac and Linux it lists them. On Windows, click **Show the 24 apps** to see them. Click **Apply** to go ahead. An app the pack has no icon for keeps its own.

[![The window before Apply on Windows: Apply Skewd on Squares, with the number of apps and the box Also change the shortcuts all users share.](screenshots/help/apply-icons-windows.png)](screenshots/help/apply-icons-windows.png)

| | What changes |
| --- | --- |
| **Windows** | The shortcuts on your Desktop, in the Start menu and on your taskbar. Everyone who uses the PC shares some of them, and Windows asks for permission to change those. Clear **Also change the shortcuts all users share** to leave them alone. |
| **Mac** | The icon of the app itself. If some of your apps are in your own folder and some in the Mac's **Applications** folder, clear **Also change the apps all users share** to leave the latter alone. An app can show its own icon in the Dock while it is open. |
| **Linux** | The apps' menu entries, for your account only. |

Afterwards a line says how it went, such as **24 apps have Skewd's icons.** It also says what was left as it is. On Windows, **Show** lists those apps and why.

**Keep BetterIcon running.** An app's update brings back the app's own icon, and BetterIcon then puts yours back. Apps you install later get the pack's icons too. Where Windows has to ask first, click **Apply your icons to shared shortcuts…** in Manage Icons or the tray menu.

### Change one icon

Right-click the app's tile in the Launcher, choose **Change icon now…** and pick an image. The app gets it at once.

BetterIcon saves the image in the pack that is in use. A pack of your own is changed. A published pack becomes a copy of your own. With the original icons in use, a new pack begins.

To change an icon in a pack without applying it yet, right-click the app in the preview in **Manage Icons** and choose **Edit icon in pack…**. On Linux, finish with **Save pack**.

## Change file icons

Choose a **File type icon pack** and click **Apply file icons…**. The window is like the one for apps, with file types, or on a Mac with files. Your files open in the same apps as before.

| FilmCraft, the app | A FilmCraft project (`.fcproj`) |
| :---: | :---: |
| <img src="../Craft-Icons-OmegaDarling/Skewd%20on%20Squares/FilmCraft.webp" width="132" alt="Purple film reel on a square app tile."> | <img src="../Craft-Icons-OmegaDarling/Skewd_filetypes/FileTypes/FilmCraft-files.webp" width="132" alt="The same purple reel on a document with a folded corner."> |

### Windows and Linux

Icons go onto file types, for your account. ArtCraft's own formats, such as `.pcraft`, can always change. Common formats, such as PDF, change only while an ArtCraft app opens them by default: a PDF that opens in another reader keeps that reader's icon.

- **Windows** has one icon for formats that an app registers together, so PNG and JPEG can change together.
- **Linux** follows your default apps when they change. Press **F5** in an open Files window to see the new icons. Pictures can go on showing a thumbnail.

### Mac

macOS keeps an icon on each file, so BetterIcon asks for files or folders.

- **Files** you choose change once.
- **A folder** you choose is kept up to date: matching files in it and its subfolders get the icons, also new ones while BetterIcon runs. The line under the list counts these folders. Rest the pointer on it to see which they are.
- **To stop**, choose **Restore file icons…** in the **•••** menu and pick the folder. Its files get their own icons back.

A file with an icon of its own is left alone. The new icon takes the place of the thumbnail. The file's contents stay the same, but a sync service can notice the change.

## Add other apps

BetterIcon changes only ArtCraft's apps until you add others, and never touches an app you haven't added.

1. In **Settings**, turn on **Customize icons beyond ArtCraft?**
2. Click **Add app…** and choose the app. You can also right-click an empty part of the Launcher and choose **Add app…** there.
3. The app gets a tile in the Launcher. Right-click it and choose **Change icon now…**, or apply a pack that has an icon for it.

| | What **Add app…** offers |
| --- | --- |
| **Windows** | The shortcuts on your Desktop and in the Start menu. **Browse…** takes any program file. A program without a shortcut gets one in your Start menu. |
| **Mac** | Any app, in any folder. |
| **Linux** | The apps in your applications menu and on your Desktop. **Choose program…** takes any program file, AppImages included. A program without a menu entry gets one. |

An added app is the one program you chose. Another program with the same name is left alone, and you can add it as well. BetterIcon keeps up to 64 added apps.

| To | Do this |
| --- | --- |
| Give the app's files an icon | In a pack of your own, choose artwork on the row with the app's name and **files**. Then choose that pack under **File type icon pack** and click **Apply file icons…**. Scripts, installers and other files your system runs never change. |
| Put its own icon back | Right-click its tile and choose **Restore original icon…**. |
| Remove it from BetterIcon | Right-click its tile and choose **Remove from BetterIcon…**. All your added apps are in **Settings → Apps you added → Show**. |
| Leave them all alone | Turn **Customize icons beyond ArtCraft?** off. BetterIcon remembers your apps for the next time. |

An app that leaves BetterIcon gets its own icon back, and so do its files. **Nothing is uninstalled.** Only a shortcut or menu entry that BetterIcon made for it is deleted.

**Packs can have icons for other apps.** When you apply one, BetterIcon offers to add those it finds on your computer. Check the ones you want, or choose **Not now** to go on without them. An app you add there stays added if you cancel the icon changes.

**Expanded packs**, such as **Ink Expanded**, are in the list of app packs while the switch is on. Each has a style's 24 ArtCraft icons and 90 more, for apps such as Blender, Discord, Firefox and Notion. One is 3 to 21 MB, or up to 134 MB on a computer that can't read WebP.

## Restore original icons

| To put back | Do this |
| --- | --- |
| One app's icon | Right-click the app in the Launcher or the preview and choose **Restore ArtCraft default…**. For an app you added, it is **Restore original icon…**. |
| All app icons | Choose **Restore app defaults…** in the **•••** menu of the app packs. |
| File icons | Choose **Restore file icons…** in the **•••** menu of the file type packs. On a Mac, pick the files or folders. |

You can also choose the first entry of a list, **ArtCraft default** or **Original file icons**. The button under it then restores.

An icon that something else changed since stays as it is, and the line at the bottom says so. After you restore all app icons, new apps keep their own icons too.

Removing a pack leaves the icons you applied in place, and so does uninstalling BetterIcon. Restore them first if you want the original ones.

## Make and share packs

Click **•••** beside either list, or right-click the list.

[![The menu beside the app packs on Linux: Edit pack, Customize, Export ZIP, Restore app defaults, Remove pack, New pack and Import.](screenshots/help/pack-menu-linux.png)](screenshots/help/pack-menu-linux.png)

| To | Choose |
| --- | --- |
| Start a new pack | **New pack…** |
| Start from another pack | **Customize…**, which makes a copy of your own |
| Change a pack of your own | **Edit pack…** |
| Share or keep a pack of your own | **Export ZIP…**. Copy a published pack with **Customize…** first. |
| Add a pack somebody gave you | **Import…**, then **From ZIP…** or **From folder…** |

### Create or edit a pack

1. Give the pack a name. The **Author** is who the preview says it was created by. You can leave it empty.
2. Find the app or file type. Type in **Find an app or file type** to get there quickly.
3. Click **Choose…** beside it and pick an image. **Clear** takes it out of the pack again.
4. Click **Save pack**, then apply the pack as usual.

[![The pack editor on Linux with photo typed in its search field, and an image chosen for PhotoCraft.](screenshots/help/new-pack-linux.png)](screenshots/help/new-pack-linux.png)

*Apps and file types without an image keep the icon they have. **Assigned only** shows what is in the pack.*

### Import artwork

Import one pack at a time. To try it, use the [Daybreak starter pack](community/daybreak-starter-pack.zip) for PhotoCraft and its projects.

| Daybreak app icon | Daybreak project icon |
| :---: | :---: |
| <img src="screenshots/help/daybreak-app.png" width="112" alt="PhotoCraft app icon with mint mountains and a gold sun."> | <img src="screenshots/help/daybreak-project.png" width="112" alt="PhotoCraft project icon with the same landscape on a gold page."> |
| `PhotoCraft.png` | `FileTypes/pcraft.png` |

For a pack of your own, name each image after its app and put artwork for files in a folder called `FileTypes`. Icons for [other apps](#add-other-apps) go in a folder called `Beyond`.

```text
My pack/
  PhotoCraft.png
  FilmCraft.png
  Beyond/
    Blender.png
  FileTypes/
    pcraft.png
    PhotoCraft-files.png
    Blender-files.png
```

`pcraft.png` is for one file type. `PhotoCraft-files.png` is for the other files PhotoCraft opens. An image with any other name can go into a pack through **New pack…**.

PNG, WebP, SVG and ICO work on every system. Keep each image within 4,096 pixels a side and 16 MB, and the whole pack under 128 MB. WebP has to be a still image, and BetterIcon keeps it as PNG. An SVG has to hold everything it needs itself. After the import, a line names the images that were not used. The [Community Guide (PDF)](community/making-icons-for-artcraft.pdf) has more on drawing and packaging icons.

### Remove a pack

Choose the pack, then **Remove pack…** in its **•••** menu. The icons you applied stay.

- **A published pack** you downloaded can go in two ways. **Clear local copy** frees the space and keeps the pack in the list. **Remove from list** takes it off the list too. To bring it back, click **Settings → Removed packs → Show again**.
- **A pack of your own** is deleted. Export it first if you may want it again.
- **A pack in use** keeps its files, because BetterIcon needs them to put your icons back.

## Change how BetterIcon looks

These controls are in **Manage Icons**. They change BetterIcon only, not the icons on your computer.

- **Show names** shows or hides the names under the icons.
- **Launcher icon size** is for both tabs. Drag the slider, or click the number and type a size. Or hold **Ctrl**, on a Mac also **Command**, and scroll. **Reset** goes back to 48 pixels, and **Esc** takes back the change you are making.
- The **moon, sun or screen** at the lower right switches between **Dark**, **Light** and **System**, which follows your computer.
- **BetterIcon's own icon** beside it, ![BetterIcon's icon in Sage](../Windows/Assets/AppIcons/32px/betterIcon_icon_sage_dark.png), has ten colors, each dark and light. The window takes its colors from the one you choose. **Match app theme** lets it follow Dark and Light again.

## Settings

Click the **gear** at the lower right. **Back** or **Esc** returns you to where you were. A setting is there only while it applies to your computer.

| Setting | What it does |
| --- | --- |
| **Open at login** | Starts BetterIcon in the tray or menu bar when you log in. |
| **Launcher shortcut** | **Change…** sets the [keys that open the Launcher](#change-the-shortcut). |
| **Check for updates** | **Check now** looks for a newer BetterIcon at once. The switch turns the regular checks on or off. |
| **Switch to apps that are already open** | A click brings an open app to the front instead of opening it again. |
| **Show developer builds in the Launcher**, **Show dev tag on developer builds** | Show or hide the [nightly builds](#developer-builds) and their tag. |
| **App order** | **Reset** returns the apps to their usual order. |
| **Look for new apps and packs** | **Look now** looks at once. BetterIcon also looks by itself. |
| **Another apps folder**, on a Mac and Linux | **Add…** lets BetterIcon look for apps in one more folder. On Linux, choose the folder with their `.desktop` files. |
| **Removed packs** | **Show again** brings back the published packs you removed. |
| **Customize icons beyond ArtCraft?** | Lets you [add other apps](#add-other-apps) and lists the expanded packs. |
| **Apps you added** | **Add app…** adds one. **Show** lists them, each with **Remove…**. |
| **Shared shortcuts**, on Windows | **Apply…** puts your icons on shared shortcuts that wait for them. **Apply icons to shared shortcuts automatically** is there if Windows gives permission without asking. |
| **Downloads**, on Windows | **Install…** adds WebP support if your PC needs it. **Download** gets what is left of your choices in Setup. |

On a Mac, click **Open Login Items** if macOS wants you to allow BetterIcon to open at login.

## Update BetterIcon

BetterIcon looks for a newer version when it starts and every four hours. **Update available** then appears beside the version at the bottom of the window. Click it to read what's new.

- **Update now** downloads the new version, installs it and opens BetterIcon again. Your settings, packs and icons stay.
- **Later** changes nothing. The reminder stays.
- **Skip this update** hides the reminder until a later version comes out. **What's new…** in Settings still offers it.

If you see **Open download page** instead, or your version is older than 1.37, install the new version yourself.

## Troubleshooting

Start with the line at the bottom of **Manage Icons**. It says what BetterIcon left out or couldn't do, and what helps.

| Problem | What to try |
| --- | --- |
| An app is missing | Clear what you typed, then check the [eye](#hide-apps). Click **Settings → Look now**. Windows needs a shortcut on the Desktop or in the Start menu. On a Mac or Linux, add its folder under **Another apps folder**. |
| BetterIcon still looks for apps in a folder (Mac) | macOS may be asking whether BetterIcon can open the folder. Answer it, or click **Skip this folder**. |
| The preview changed but the app didn't | Click **Apply icons…**. On a Mac, quit the app to see its icon in the Dock. |
| A Windows shortcut has its old icon | Click **Apply your icons to shared shortcuts…** if BetterIcon offers it, else **Apply icons…**. If a pin on the taskbar stays the same, unpin it and pin the app again from Start. |
| A pin on the Windows taskbar is blank, opens nothing or has disappeared | BetterIcon 1.42.1 and older could cause this when they changed the pin's icon. Update BetterIcon: a blank pin comes back when it starts. If the pin has disappeared, pin the app again from Start. |
| macOS doesn't allow an icon change | Turn on BetterIcon in **System Settings → Privacy & Security → App Management**, then quit and reopen BetterIcon. |
| A pack or image is missing or damaged | Choose the pack again while online to repair it. In a pack of your own, open **Edit pack…** and choose the image again, or clear it. |
| The shortcut doesn't work | Another program may use it. Choose other keys. On a Mac, VoiceOver uses **Control + Option + A**. On Linux with Wayland, other desktops than GNOME can run `bettericon --launcher` from their own keyboard settings. |
| There is no tray icon (Linux) | GNOME needs an AppIndicator extension for it. |
| Windows or macOS warns you when you install or first open BetterIcon | BetterIcon isn't signed by a company that Microsoft or Apple knows. Make sure the file comes from [its releases](https://github.com/BinziiBinzet/bettericon-craft-apps/releases). Then click **More info** and **Run anyway** on Windows. On a Mac, click **Open Anyway** in **System Settings → Privacy & Security**. |

## Quit or uninstall

**Exit BetterIcon** stops the shortcut and the background checks. The icons you applied stay, but BetterIcon doesn't put them back after updates until it runs again.

Before you uninstall, [restore the original icons](#restore-original-icons) if you want them, and export the packs you want to keep.

- **Windows:** uninstall BetterIcon in Windows' own **Settings → Apps**.
- **Mac:** move **BetterIcon** from Applications to the Trash.
- **Linux:** run `./uninstall.sh` from the extracted folder.

## Command line

- **Windows:** the [Windows guide](../Windows/WINDOWS.md#command-line-use) shows how to list packs, and to apply and restore them.
- **Mac:** run `/Applications/BetterIcon.app/Contents/MacOS/BetterIcon --help`. `--apply` and `--restore` only show what would change until you add `--yes`.
- **Linux:** `bettericon --launcher` and `bettericon --manage` open a tab, `bettericon --tray` starts in the background and `bettericon --quit` ends BetterIcon. If your shell can't find it, use `~/.local/bin/bettericon`.

More about each system is in the [Windows guide](../Windows/WINDOWS.md), the [Mac guide](../macOS/README.md) and the [Linux guide](../Linux/README.md).
