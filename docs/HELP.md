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
| [Match artwork to file types](#how-file-icons-are-matched) | [Check a ZIP before sharing](#check-and-share-a-pack) |

## Quick start

1. Open BetterIcon from the tray on Windows or Linux, or from the menu bar on a Mac.
2. Click **Manage Icons** and open the list under **App icon pack**. On Windows, rest the pointer on a creator to see their packs. Rest it on a pack to see its icons, and click one to choose it.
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

Each pack downloads the first time you choose it. To get the standard app packs and file type packs in advance, use **Optional downloads** in Windows Setup or **Download icon packs now?** on first launch on a Mac or Linux. For offline use of an [expanded pack](#add-other-apps), choose it separately while you're online.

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

### Rename apps

Right-click a tile, choose **Rename…** and type the name you want to see. Only BetterIcon shows it, in the Launcher and under **Open an app**. The app and its shortcut or menu entry keep theirs, and typing the app's own name still finds it.

To go back to the app's own name, choose **Rename…** again and leave the field empty.

### Hide apps

Right-click a tile and choose **Hide from Launcher**. The app stays installed and keeps its icon.

To bring it back, click the **eye** at the lower right. Hidden apps appear faintly at their places. Right-click one and choose **Show in Launcher**. A faint tile still opens its app. The eye closes each time you open the Launcher, and is gray while no app is hidden.

[![The Launcher on Windows with the eye open, four faint tiles, and Show in Launcher in the menu of one of them.](screenshots/help/show-in-launcher-windows.png)](screenshots/help/show-in-launcher-windows.png)

*The faint envelope is MailCraft. The last menu item brings it back.*

### Developer builds

Nightly builds from ArtCraft Launcher stand beside your other apps with a **dev** tag. They open with their own settings and show the icon of the app they belong to. Two switches in [Settings](#settings) hide the tag or the builds.

## Choose a pack

The two lists in **Manage Icons** are independent. **App icon pack** is for your apps. **File type icon pack** is for your files, such as PhotoCraft projects (`.pcraft`). A pack with both kinds of artwork is in both lists.

Rest the pointer on a pack to see its icons and who made it. Click it, or press **Enter**, to choose it. In an open list, a letter takes you to the next name that begins with it. A pack that isn't on your computer yet downloads first, and the Launcher goes on working meanwhile.

**On Windows a list opens as a menu.** Your own packs come first, each name on a field of color. Below them are the creators. Rest the pointer on one, or press the right arrow key, to see their packs. Creators with a single pack are together under **More creators**. Beside a creator's name you see when one of their packs is in use, is new or has an update.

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

BetterIcon checks for new packs at startup and about every 30 minutes. A dot marks a list with something new. To check for installed apps, new packs and pack updates right away, go to **Settings → Look for new apps and packs → Look now**. This can also add newly supported apps and file types.

For a matching set, try OmegaDarling's **Skewd on Squares** for apps and **Skewd** for files.

## Change app icons

Choose an app pack and click **Apply icons…**. If there are changes to review, a window tells you how many apps will get an icon. On a Mac and Linux it lists them. On Windows, click the **Show** button, such as **Show the 24 apps**, to see the list. Click **Apply** to go ahead. Apps without matching artwork keep their current icons.

[![The window before Apply on Windows: Apply Skewd on Squares, with the number of apps and the box Also change the shortcuts all users share.](screenshots/help/apply-icons-windows.png)](screenshots/help/apply-icons-windows.png)

| | What changes |
| --- | --- |
| **Windows** | The shortcuts on your Desktop, in the Start menu and on your taskbar. Everyone who uses the PC shares some of them, and Windows asks for permission to change those. Clear **Also change the shortcuts all users share** to leave them alone. |
| **Mac** | The icon of the app itself. If some of your apps are in your own folder and some in the Mac's **Applications** folder, clear **Also change the apps all users share** to leave the latter alone. An app can show its own icon in the Dock while it is open. |
| **Linux** | The apps' menu entries, for your account only. |

Afterwards a line says how it went, such as **24 apps have Skewd's icons.** It also says what was left as it is. On Windows, **Show** lists those apps and why.

**Keep BetterIcon running.** An app's update brings back the app's own icon, and BetterIcon then puts yours back. Apps you install later get the pack's icons too. Where Windows has to ask first, click **Apply your icons to shared shortcuts…** in Manage Icons or the tray menu.

**ArtCraft Launcher shows your icons too**, from the next time it starts. It has to be version 0.21 or later. If you picked an icon in its own settings, under **Appearance → App icons**, that one stays. **Reset** there brings back an app's own icon until you apply another one in BetterIcon.

### Change one icon

Right-click the app's tile in the Launcher, choose **Change icon now…** and pick an image. The app gets it at once.

On Windows you don't have to wait for one change before you make the next. Each icon is on its tile at once, and BetterIcon changes the apps in the background, in the order you chose. A thin bar at the bottom runs until all of them are done. If you exit BetterIcon before that, it finishes them first.

BetterIcon saves the image in the pack that is in use. A pack of your own is changed. A published pack becomes a copy of your own. With the original icons in use, a new pack begins.

To change an icon in a pack without applying it yet, right-click the app in the preview in **Manage Icons** and choose **Edit icon in pack…**. On Linux, finish with **Save pack**.

## Change file icons

Choose a **File type icon pack** and click **Apply file icons…**. The window is like the one for apps, with file types, or on a Mac with files. Your files open in the same apps as before.

| FilmCraft, the app | A FilmCraft project (`.fcproj`) |
| :---: | :---: |
| <img src="../Craft-Icons-OmegaDarling/Skewd%20on%20Squares/FilmCraft.webp" width="132" alt="Purple film reel on a square app tile."> | <img src="../Craft-Icons-OmegaDarling/Skewd_filetypes/FileTypes/FilmCraft-files.webp" width="132" alt="The same purple reel on a document with a folded corner."> |

### Windows and Linux

File icons change for your account. ArtCraft project formats such as `.pcraft` can get an icon even if you haven't chosen an app to open them. Common formats such as PDF change only while an ArtCraft app opens them by default.

- **Windows** has one icon for formats that an app registers together, so PNG and JPEG can change together.
- **Linux** uses one icon per MIME type and follows changes to your default apps. Press **F5** in an open Files window to see the new icons. Pictures can still show a thumbnail.

### Mac

macOS keeps an icon on each file, so BetterIcon asks for files or folders.

- **Files** you choose change once.
- **A folder** you choose is kept up to date: matching files in it and its subfolders get the icons, also new ones while BetterIcon runs. The line under the list counts these folders. Rest the pointer on it to see which they are.
- **To stop**, choose **Restore file icons…** in the **•••** menu and pick the folder. Its files get their own icons back.

For [listed file types](#how-file-icons-are-matched), the app that opens the file doesn't matter. For other files, BetterIcon checks the default app, including an **Open with** choice for one file in Finder.

A file with an icon of its own is left alone. The new icon takes the place of the thumbnail. The file's contents stay the same, but a sync service can notice the change.

## Add other apps

BetterIcon changes only ArtCraft's apps until you add others, and never touches an app you haven't added.

1. In **Settings**, turn on **Customize icons beyond ArtCraft?**
2. Click **Add app…** and choose the app. You can also right-click an empty part of the Launcher and choose **Add app…** there.
3. The app gets a tile in the Launcher. Right-click it and choose **Change icon now…**, or apply a pack that has an icon for it.

| | What **Add app…** offers |
| --- | --- |
| **Windows** | Desktop and Start menu shortcuts, and Microsoft Store apps such as ChatGPT. **Browse…** also accepts a program file (`.exe`, `.com`, `.bat`, `.cmd` or `.msc`). If it needs a shortcut, BetterIcon creates one in Start. |
| **Mac** | Any app, in any folder. That includes iPhone and iPad apps and those that come with macOS. |
| **Linux** | The apps in your applications menu and on your Desktop. **Choose program…** takes any program file, AppImages included. A program without a menu entry gets one. |

An added app is the one program you chose. Another program with the same name is left alone, and you can add it as well. You can add up to 500 apps.

**A Microsoft Store app** shows your icon in the Launcher. In Start and on the taskbar, Windows keeps the app's own icon.

**On a Mac, some apps show your icon in the Launcher only.** BetterIcon can't change apps that belong to the system: those from the App Store, Apple's own and some that came with an installer. In Finder and the Dock, macOS keeps their own icon. The same goes for iPhone and iPad apps.

| To | Do this |
| --- | --- |
| Give the app's files an icon | In your pack, choose an image on the row with the app's name and **files**. Select the pack under **File type icon pack** and click **Apply file icons…**. This covers eligible types outside the [file list](../Windows/ProjectFileTypes.json) that the added app opens by default. Scripts and installers are excluded. |
| Put its own icon back | Right-click its tile and choose **Restore original icon**. |
| Remove it from BetterIcon | Right-click its tile and choose **Remove from BetterIcon…**. All your added apps are in **Settings → Apps you added → Show**. |
| Restore all added apps and their files | Turn off **Customize icons beyond ArtCraft?**. BetterIcon remembers the apps. When you turn it on again, reapply your pack to give them its icons. |

Removing an app restores its icon and its files' icons. The program stays installed. BetterIcon can remove a shortcut or menu entry it created for the app. On Windows, choose **Remove, keep shortcut** to keep the Start menu shortcut.

**Packs can have icons for other apps.** When you apply one, BetterIcon offers to add those it finds on your computer. Check the ones you want, or choose **Not now** to go on without them. An app you add there stays added if you cancel the icon changes.

**Expanded packs** appear under **App icon pack** while the switch is on. [OmegaDarling's 13 expanded styles](../Expanded-Icons-OmegaDarling/README.md) each include 24 ArtCraft icons and 90 others, including Blender, Discord, Firefox and Notion. Each downloads separately and takes 3 to 21 MB, or up to 134 MB on a computer that can't read WebP.

## Restore original icons

| To put back | Do this |
| --- | --- |
| One app's icon | Right-click the app in the Launcher or the preview and choose **Restore ArtCraft default**. For an app you added, it is **Restore original icon**. In the Launcher on Windows this happens at once, without a question. |
| All app icons | Choose **Restore app defaults…** in the **•••** menu of the app packs. |
| File icons | Choose **Restore file icons…** in the **•••** menu of the file type packs. On a Mac, pick the files or folders. |

You can also choose the first entry of a list, **ArtCraft default** or **Original file icons**. The button under it then restores.

An icon that something else changed since stays as it is, and the line at the bottom says so. After you restore all app icons, new apps keep their own icons too.

Removing a pack leaves the icons you applied in place, and so does uninstalling BetterIcon. Restore them first if you want the original ones.

## Make and share packs

In **Manage Icons**, click **•••** beside either pack list, or right-click the list. The menu shows the actions available for the selected pack.

[![The menu beside the app packs on Linux: Edit pack, Customize, Export ZIP, Restore app defaults, Remove pack, New pack and Import.](screenshots/help/pack-menu-linux.png)](screenshots/help/pack-menu-linux.png)

| To | Choose |
| --- | --- |
| Start a new pack | **New pack…** |
| Start from another pack | **Customize…**, which makes a copy of your own |
| Change a pack of your own | **Edit pack…** |
| Share or keep a pack of your own | **Export ZIP…**. Copy a published pack with **Customize…** first. |
| Add a pack somebody gave you | **Import…**, then **From ZIP…** or **From folder…** |

### Create or edit a pack

1. Choose **New pack…** or open a personal pack with **Edit pack…**. Give it a name and, if you like, an **Author** credit for the preview. Each can have up to 64 characters.
2. Type part of an app name or an extension in **Find an app or file type**. Try `photo` to see PhotoCraft and its file types.
3. Click **Choose…** beside **PhotoCraft** for the app and beside **.pcraft** for its projects. You can use any filename when you pick the image yourself. **Clear** removes the assignment.
4. Select **Assigned only** to check your work, then click **Save pack**. [Apply the app icons](#change-app-icons) and [file icons](#change-file-icons) separately.

[![The pack editor on Linux with photo typed in its search field, and an image chosen for PhotoCraft.](screenshots/help/new-pack-linux.png)](screenshots/help/new-pack-linux.png)

*Here PhotoCraft has its app icon. The project row immediately below it is still empty.*

### Import artwork

Download the [Daybreak starter pack](community/daybreak-starter-pack.zip?raw=true). In **Manage Icons**, choose **••• → Import… → From ZIP…** and open the downloaded file. For an unpacked folder, choose **From folder…** instead. Import one pack at a time.

| Daybreak app icon | Daybreak project icon |
| :---: | :---: |
| <img src="screenshots/help/daybreak-app.png" width="112" alt="PhotoCraft app icon with mint mountains and a gold sun."> | <img src="screenshots/help/daybreak-project.png" width="112" alt="PhotoCraft project icon with the same landscape on a gold page."> |
| `PhotoCraft.png` | `FileTypes/pcraft.png` |

Look for **Daybreak** in both pack lists. Choose it on the app side to try the landscape tile, on the file side to try the folded page, or on both sides for the pair. Check the message at the bottom for unused images.

### Name images for import

For a personal ZIP, put ArtCraft icons at the top level. Put icons for [other apps](#add-other-apps) in `Beyond/` and all file icons in `FileTypes/`. The two folders sit side by side. A pack can have just one image.

```text
Mixed/
  PhotoCraft.png
  Beyond/
    Blender.png
  FileTypes/
    pcraft.png
    PhotoCraft-files.png
    Blender-files.png
```

- **ArtCraft apps** use the [published app names](../Windows/ArtCraftApps.json). For example, use `PhotoCraft.png` or `ArtCraft Launcher.png`.
- **Other apps** use the full app or shortcut name. `Beyond/Blender.png` matches Blender. The digits in `Blender 4` make it a different match. Punctuation alone can't distinguish `Notepad` from `Notepad++`.
- **Files** use the extension or the app name followed by `-files`. In this example, `pcraft.png` draws PhotoCraft projects. `PhotoCraft-files.png` supplies the other PhotoCraft file icons. `Blender-files.png` covers eligible unlisted files after you add Blender.

### How file icons are matched

BetterIcon 1.45.1 includes 104 [file extensions](../Windows/ProjectFileTypes.json). For a file such as `scene.fbx`, BetterIcon looks for these images in order.

| First available image | What it covers |
| --- | --- |
| `FileTypes/fbx.png` | FBX files only |
| `FileTypes/obj.png` | The mesh group, including OBJ, FBX, GLB and glTF. A mesh symbol works for all of them. |
| `FileTypes/TextureCraft-files.png` | Remaining TextureCraft formats and eligible unlisted types that TextureCraft opens by default |

Use the same `-files` name for every format of the app's file artwork, including PNG and WebP copies. A single space, underscore or period also works in place of the hyphen.

For a PSD design, use `FileTypes/psd.png`. The name `FileTypes/PhotoCraft-PSD.png` gives **all listed PhotoCraft formats** a default image and can prevent unlisted files from getting one.

Some [desktops group extensions](#change-file-icons) under one icon. In the [Community Guide (PDF)](community/making-icons-for-artcraft.pdf), see page 3 for the 24 app names, pages 8–9 for the 45 default designs and pages 10–11 for the filename index.

### Check and share a pack

For a ZIP that works on Windows, macOS and Linux, use these limits.

| Check | What to use |
| --- | --- |
| Images | PNG, still WebP, static SVG or ICO. Keep each side at or below 4,096 pixels and each image at or below 16 MiB. |
| WebP | Leave room for conversion. BetterIcon stores it as PNG, and that PNG must also fit the image limit. |
| SVG | Use self-contained paths, fills and strokes. Outline text. For artwork with embedded images, style blocks or external resources, export a transparent PNG. |
| ZIP | One style per ZIP, without a password. Keep it under 128 MiB unpacked and allow room for converted images and copies of shared artwork. Count folders and metadata toward the 512-entry limit for Linux. Windows and macOS accept up to 1,024 entries. |
| Optional description | Include one UTF-8 `bettericon-pack.json` at the top level, up to 16 KiB. Without one, the pack takes the folder or ZIP name. |

If you're writing the description yourself, start with [Daybreak](community/daybreak-starter-pack.zip?raw=true) or copy this example.

```json
{
  "Format": "BetterIcon.IconPack",
  "Version": 1,
  "Name": "Mixed",
  "Author": "River"
}
```

For a personal pack, choose **••• → Export ZIP…**. If you're building the ZIP yourself, zip the contents of the pack folder. Keep alternate designs, previews and working files separate. The exported description records the name, author and any file types you deliberately cleared. Keep it with the images.

Try importing the ZIP before sharing. Check the preview and author credit, then try an app and a sample file. [Restore their icons](#restore-original-icons) when you're done.

**To appear in BetterIcon's lists**, [submit the individual images](../README.md#publish-it) with credits and source links. Supply PNGs up to 1,024 pixels per side and matching lossless WebP copies if possible. Page 13 of the [Community Guide](community/making-icons-for-artcraft.pdf) shows the repository folders.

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
- **BetterIcon's own icon** beside it, ![BetterIcon's icon in Sage](../Windows/Assets/AppIcons/32px/betterIcon_icon_sage_dark.png), has ten colors, each dark and light. On Windows there are six bold ones as well: Cobalt, Crimson, Emerald, Fuchsia, Tangerine and Violet. The window takes its colors from the one you choose. **Match app theme** lets it follow Dark and Light again.

On Windows, **Settings → Footer size** makes the text and the buttons at the bottom of the window smaller or larger.

## Settings

Click the **gear** at the lower right. **Back** or **Esc** returns you to where you were. A setting is there only while it applies to your computer.

| Setting | What it does |
| --- | --- |
| **Open at login** | Starts BetterIcon in the tray or menu bar when you log in. |
| **Launcher shortcut** | **Change…** sets the [keys that open the Launcher](#change-the-shortcut). |
| **Check for updates** | Turn on updates to use **Check now**. When a newer version is available, **What's new…** shows the changes and offers the update. |
| **Footer size**, on Windows | Makes the text and the buttons at the bottom of the window smaller or larger, from 70% to 160%. In a small window they grow only as far as they fit. **Esc** takes back the change you are making. |
| **Switch to apps that are already open** | A click brings an open app to the front instead of opening it again. |
| **Show developer builds in the Launcher**, **Show dev tag on developer builds** | Show or hide the [nightly builds](#developer-builds) and their tag. |
| **App order** | **Reset** returns the apps to their usual order. |
| **Look for new apps and packs** | **Look now** checks for installed apps, new packs, pack updates and additions to the app and file lists. On Windows you can go on using BetterIcon while it looks. |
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
| An update of a Windows app took its icon away for good | BetterIcon 1.45.0 and older could take the update for your own choice. Update BetterIcon. Then choose the pack the icon came from in Manage Icons and click **Apply icons…** once. |
| macOS doesn't allow an icon change | Turn on BetterIcon in **System Settings → Privacy & Security → App Management**, then quit and reopen BetterIcon. |
| A pack or image is missing or damaged | Choose the pack again while online to repair it. In a pack of your own, open **Edit pack…** and choose the image again, or clear it. |
| An import skipped an image or found several matches | Check the [names and folders](#name-images-for-import). Two PNGs such as `PhotoCraft.png` and `PhotoCraft Dark.png` can both match PhotoCraft. Put each style in its own ZIP. |
| A pack imported but neither selection changed | If the pack only covers other apps, turn on **Customize icons beyond ArtCraft?** and [add the matching app](#add-other-apps). If several programs share a name, use **Add app…** to pick yours. |
| A ZIP works on one computer but fails on another | Check the [portable limits](#check-and-share-a-pack). A ZIP with more than 512 entries can fail on Linux. For consistent results across desktops, try a single PNG per icon. |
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
