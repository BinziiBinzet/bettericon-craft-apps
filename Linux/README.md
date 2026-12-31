# BetterIcon for Linux

[BetterIcon Help](https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md) shows how to use BetterIcon. This guide adds what is particular to Linux.

## Install

Extract the archive, open a terminal in its folder and run:

```sh
./install.sh
```

Then open **BetterIcon for ArtCraft** from your applications. The installer needs no password and changes only your account. Run it again from a newer archive to update, or click **Update available** in BetterIcon. Your settings, packs and icons stay.

- **What it needs:** Python 3.11 or newer, PyGObject, GTK 3, WebKitGTK 4.1, and X11 or XWayland, on an ARM64 or x86-64 computer. On Ubuntu 24.04 these packages have it: `python3-venv python3-gi gir1.2-gtk-3.0 gir1.2-webkit2-4.1`.
- **Tray icon:** GNOME needs an AppIndicator extension, such as Ubuntu AppIndicators. On other desktops use a panel with a system tray.
- **Open at login** is on after the first installation. Turn it off in BetterIcon's **Settings**.

| Folder | What is in it |
| --- | --- |
| `~/.local/share/bettericon-desktop` | The program. |
| `~/.local/share/bettericon` | Your packs, the downloaded ones and the backups of your icons. |
| `~/.config/bettericon` | Your settings. |

**To uninstall**, run `./uninstall.sh` in the extracted folder, or `python3 ~/.local/share/bettericon-desktop/uninstall.py --uninstall`. Your packs and settings stay, and so do the icons you applied. [Restore the original icons](https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md#restore-original-icons) first: a menu entry that keeps a pack's icon no longer follows the app's updates.

## Open and switch apps

BetterIcon shows the ArtCraft apps in your applications menu, on your Desktop and in the folders you add under **Settings → Another apps folder**. It opens each one by its menu entry.

- **An open app comes to the front** where BetterIcon can find its window. Under Wayland that works for apps that run in XWayland, and for apps that show themselves when they are asked. The others open again.
- **The keys that open the Launcher** are **Ctrl + Alt + A**. GNOME and the X11 desktops need nothing more. On another Wayland desktop, let its keyboard settings run `bettericon --launcher`.
- **Nightly builds** that ArtCraft Launcher installs as a package or a Flatpak have a menu entry of their own, and get icons like any app. A build it only unpacks has none. Its tile shows the icon of the app it belongs to.

## App icons

An app's icon is in its menu entry. For an app that everybody on the computer has, BetterIcon puts an entry of your own in `~/.local/share/applications`. Restoring removes it again.

- **An icon you choose on the Launcher** shows there at once, and goes into the menu entry while you go on. If you exit meanwhile, BetterIcon finishes that first, for ten seconds at most.
- **After an app's update** your entry follows the new one and keeps the icon. When the app is removed, your entry goes too.
- **ArtCraft Launcher** can put its own copy of your icon in the menu entry of an AppImage when it starts, if **Update app shortcuts** is on in its settings. BetterIcon puts its icon back.
- **New apps** get the pack you applied last, also those you put on your Desktop later.
- **An entry you edited yourself** stays as it is.
- **An entry that is away**, as on a drive that isn't connected, is restored once it is back.

BetterIcon looks at once when a folder with apps changes, when it starts and every half hour. The line at the bottom of Manage Icons says what it did.

## Icons for files

BetterIcon gives each file type an icon in your account, in every icon theme you have. It never changes which app opens your files.

- **ArtCraft's own formats**, such as `.pcraft`, can get an icon even when you haven't chosen a default app.
- **Common formats**, such as PDF, change while an ArtCraft app opens them by default. If you choose another app, the pack's icon goes away at the next check, and it comes back when you return to the ArtCraft app.
- **Files shows previews** of pictures and some other files instead of their icon.
- **Press F5** in an open Files window to see new icons.

BetterIcon 1.45.1 includes 104 extensions. **Settings → Look now** checks for additions to the [file list](../Windows/ProjectFileTypes.json). Extensions Linux groups under one MIME type share an icon.

### Other file types

For eligible unlisted types, BetterIcon uses artwork for the app that opens them by default. Use `FileTypes/TextureCraft-files.png` for TextureCraft or `FileTypes/Blender-files.png` for Blender after [adding it](../docs/HELP.md#add-other-apps). Added apps can cover eligible unlisted types only.

- Between the app's name and `files` stands exactly one space, underscore, dot or hyphen. If a pack has several images for all of an app's files, each needs such a name.
- `FileTypes/PhotoCraft-PSD.png` supplies a default for listed PhotoCraft files. Use `FileTypes/psd.png` for the PSD and PSB group and add `FileTypes/psb.png` to give PSB its own icon where Linux distinguishes the two.
- Very general types never change, such as plain text, ZIP archives and folders. Neither does a type that shares its file names with a known one.
- The window before **Apply** lists each type with the file names it stands for.

## Packs

In **Manage Icons**, use **••• → Import…** beside either list. The [folder example](../docs/HELP.md#name-images-for-import) shows where to put ArtCraft icons, other apps and file icons.

- **ZIPs** can contain up to 512 entries, including directories and metadata. Use images up to 4,096 pixels a side and 16 MiB each. For [sharing across desktops](../docs/HELP.md#check-and-share-a-pack), keep the pack under 128 MiB unpacked and leave room for PNG conversion.
- **SVGs** need to be static and self-contained. Omit style blocks, embedded images, scripts and external references. For complex artwork, export a transparent PNG.
- **Images** can be WebP, PNG, SVG, ICO, ICNS or JPEG. Where an app has several, the one with exactly its name counts, then the first in this order that can be read.
- **WebP** needs nothing more: WebKitGTK brings what reads it. The installer says if your computer can't.
- **A damaged image** in a downloaded pack is repaired when you choose the pack again while online. In a pack of your own it shows as **Missing or damaged** until you choose another. The apps and files it drew keep the icon they have.

**Data that can't be read** is never overwritten. Damaged settings are kept as `preferences.damaged.json`, and BetterIcon starts with new ones and says so. If `desktop-backups.json` is damaged, with the backups of your apps' entries, no app icon changes until it is repaired.

## A known problem

On some NVIDIA computers with Ubuntu 24.04, a GNOME Remote Login session can close when an X11 app opens a window. Set `XWAYLAND_NO_GLAMOR=1` for the remote GNOME Shell session, so that XWayland uses shared memory. [Ubuntu's report](https://bugs.launchpad.net/bugs/2164959) · [XWayland manual](https://manpages.ubuntu.com/manpages/noble/man1/Xwayland.1.html)

## Updates in place

How **Update now** works on Linux, and what every later release has to keep. Copies that are already out cannot be changed: they go on asking, running and reading what is listed here. Windows asks the same pages; see [Updates in place](../Windows/WINDOWS.md#updates-in-place) there.

**What a copy asks**, on github.com and without its API, at its start, every four hours and when you click **Check now** in Settings, and a quarter of an hour after an answer it can't use:

1. `/releases/latest` leads to the newest release's tag, `v<version>`.
2. `/releases/download/v<version>/SHA256SUMS.txt` has a line `<SHA-256>  BetterIcon-<version>-Linux.tar.gz`. The release is offered once that line is there.
3. `/releases.atom` has the release notes. What stands under the heading **What's new** is shown for every version since the running one, with the points about Linux first and the parts that are only about Windows or the Mac left out or put after.
4. `/releases/download/v<version>/BetterIcon-<version>-Linux.tar.gz` is the archive. It is used only when it has the published checksum and holds one folder, `BetterIcon-<version>-Linux`, with only files and folders in it, `app/VERSION` naming that version, `install.sh` and `setup-desktop.py`.

**What it does then:** it unpacks the archive in `~/.local/share/bettericon/updates/<id>`, leaves `app-update.json` with the two versions in `~/.local/share/bettericon`, and runs `sh install.sh --no-start` there, with the desktop's own environment and its output in `updates/setup.log`. Then the shell runs `~/.local/bin/bettericon --manage`. The installer verifies the package, copies the new version, asks the running BetterIcon to quit with `bettericon --quit`, which BetterIcon allows while its update runs, and installs. That command ends once BetterIcon has: with icon changes under way that takes up to ten seconds, and the installer waits a little longer. The new version opens Manage Icons and says how the update went. Where the installer could not reach BetterIcon, it installs all the same; BetterIcon then sees that in the log, quits, and the new version opens. A start without `app-update.json` removes the `updates` folder that an update cut short left. When the installer refuses before BetterIcon has quit, it writes its reason on a line that starts with `BetterIcon setup: `, which the dialog shows, and BetterIcon stays as it was.

**A copy that can't replace itself** offers the release's page: one that doesn't run from the `versions` folder of an installation that `install.sh` set up.

**So a later release must keep** the tag and file names, the checksum line, the **What's new** heading, the archive's folder and files, `install.sh --no-start`, the answer to `--quit` and `--manage`, and the `BetterIcon setup: ` line.

**Trying it without a release.** `BETTERICON_UPDATE_FEED=none` turns the checks off. In a test home, one with the file `.bettericon-test-home`, `BETTERICON_UPDATE_FEED` can name a web server on this computer that answers like GitHub (`http://127.0.0.1:<port>`). A copy anywhere else asks GitHub only. The checks in `test-desktop.sh` turn them off unless a check names its own server, and update a copy for real in a home of their own.

## Build from source

You need Go 1.25 and Python 3.11 or newer. In a virtual environment for the project, run:

```sh
python Linux/build-desktop.py /path/to/output
```

This makes the archive and its SHA-256 checksum. The packs themselves stay out of it: BetterIcon downloads them. After `Windows/PackCatalog.tsv` changes, run `python3 macOS/pack-sizes.py` on a checkout with the packs, which writes their download sizes to `macOS/PackSizes.tsv`. The colors in `Shared/themes.json` come from the Windows app, by `Windows/Export-Themes.ps1`.

`bash Linux/test-desktop.sh /path/to/extracted-package` tests a package in a home and a display of its own. Add `--mutter-resize` on a computer with Mutter and XWayland to also test resizing in GNOME. The checks of file icons need `gir1.2-gtk-4.0`.

`Linux/install.sh` and `Linux/uninstall.sh` in the source are older scripts for a terminal. They ask for a pack and change the menu entries without the app.
