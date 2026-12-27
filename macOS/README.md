# BetterIcon for Mac

[BetterIcon Help](https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md) shows how to use BetterIcon. This guide adds what is particular to the Mac.

## Install

BetterIcon runs on Apple silicon and Intel Macs with macOS 12.4 or later.

1. Open the disk image `BetterIcon-<version>-macOS.dmg` and drag **BetterIcon** to **Applications**.
2. Open it there. It appears in the menu bar.

BetterIcon isn't notarized by Apple. If macOS won't open it, go to **System Settings → Privacy & Security** and click **Open Anyway**.

**To update**, click **Update available** in BetterIcon, or drag a newer version over the old one. Your settings, packs and icons stay. macOS may ask again for access you gave BetterIcon, because each version is signed on its own.

**To remove BetterIcon**, move it to the Trash. Your icons stay as they are, so [restore the original ones](https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md#restore-original-icons) first if you want them. Your settings, your packs and the original icons are in `~/Library/Application Support/BetterIcon`. Keep this folder as long as you use the icons.

### Open at login

On macOS 13 and later BetterIcon opens at login from its first start on, without showing its window. Turn that off with **Open at login** in BetterIcon's **Settings**, or in **System Settings → General → Login Items & Extensions**. BetterIcon keeps your choice. If macOS wants you to allow it first, a note under the tabs has **Open Login Items**.

On macOS 12, add BetterIcon yourself in **System Preferences → Users & Groups → Login Items**.

### VoiceOver

**Control + Option + A** is also VoiceOver's key for **Read All**. While VoiceOver is on, BetterIcon leaves the keys to it. You can [choose other keys](https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md#change-the-shortcut) for the Launcher.

## Which apps BetterIcon finds

BetterIcon looks in both Applications folders, on the Desktop, in the Dock, among the apps that are open and in the folders you add under **Settings → Another apps folder**. An alias of an app shares its tile and gets the same icon.

macOS can ask whether BetterIcon may open a folder. If a folder doesn't answer, a note under the tabs says which one, and **Skip this folder** goes on without it.

**Nightly builds** from ArtCraft Launcher show the icon of the app they belong to, but only in BetterIcon. The app itself stays as it is: ArtCraft Launcher checks its signature and wouldn't open a build that was changed.

## App icons

BetterIcon sets the icon of the app itself, as you can in Finder's **Get Info** window. It draws the artwork at the size of the Mac's own app icons. The program and its signed files stay as they are, although a strict signature check reports the added icon until you restore it.

- **The Dock** shows an open app's own picture for many ArtCraft apps, and your icon again once you quit them. ArtCraft Launcher's list has pictures of its own.
- **If macOS doesn't allow a change**, turn on BetterIcon in **System Settings → Privacy & Security → App Management**, then quit and reopen BetterIcon.
- **Some apps show your icon in the Launcher only.** BetterIcon can't change apps that belong to the system: those from the App Store, Apple's own and some that came with an installer. Finder and the Dock keep their own icon. The same goes for iPhone and iPad apps. The question before **Apply** says which apps these are.
- **After an app's update** BetterIcon puts your icon back within seconds, or the next time it starts. An icon you gave the app yourself stays, and an app you restored keeps its own.
- **A new app** gets your pack's icon if it appears in a folder that your last **Apply** covered. Apps in a folder you added since wait until you apply again.
- **A renamed or moved app** keeps its icon, and BetterIcon can still restore it.

## Icons for files

macOS takes a file's icon from the app that opens it, so BetterIcon gives each file an icon of its own. That is why **Apply file icons…** asks for files or folders.

- **Listed formats** can get their icons regardless of the app that opens them. BetterIcon 1.43.0 includes 104 extensions. **Settings → Look now** checks for additions to the [file list](../Windows/ProjectFileTypes.json).
- **A folder you choose is kept up to date** while BetterIcon runs, and when it starts. You can rename or move it. A folder inside it that you gave another pack keeps that pack.
- **Some things never change:** hidden files and folders, apps, and packages that Finder shows as one file, such as a Photos library.
- **A file with an icon of its own** is left alone. If you put an icon over BetterIcon's, yours stays.
- **The file's contents and date stay the same**, but iCloud Drive, Dropbox and the like can notice the new icon.

To take the icons off again, choose **Restore file icons…** and pick the same files or folders. BetterIcon then stops keeping those folders up to date.

### Other file types

For an unlisted type, BetterIcon checks which app opens the file, including a choice you made for just that file in **Get Info → Open with**. Use `FileTypes/PhotoCraft-files.png` for PhotoCraft or `FileTypes/Blender-files.png` for Blender after [adding it](../docs/HELP.md#add-other-apps). Added apps can cover eligible unlisted types only.

- Between the app's name and `files` stands exactly one space, underscore, dot or hyphen. If a pack has several images for all of an app's files, each needs such a name.
- `FileTypes/PhotoCraft-PSD.png` supplies a default for listed PhotoCraft files. Use `FileTypes/psd.png` for the PSD and PSB group and add `FileTypes/psb.png` to give PSB its own icon.
- When another app opens the file later, BetterIcon takes the icon off the next time it looks at the file.

## Packs

In **Manage Icons**, use **••• → Import…** beside either list. The [folder example](../docs/HELP.md#name-images-for-import) shows where to put ArtCraft icons, other apps and file icons.

- **ZIP limits** are 1,024 entries and 128 MiB unpacked on the Mac. Allow room for metadata and conversion to PNG. Use images up to 4,096 pixels a side and 16 MiB each. Follow the [portable limits](../docs/HELP.md#check-and-share-a-pack) when sharing with Windows or Linux.
- **Images** can be SVG, ICO, WebP, PNG or ICNS. Where an app has several, the one with exactly its name counts, then the first in this order that can be read. BetterIcon for Windows can't read ICNS, so **Export ZIP…** turns it into PNG.
- **A damaged image** in a downloaded pack is repaired when you choose the pack again while online. In a pack of your own it shows as **Missing or damaged** until you choose another. Your apps and files keep the icons they have.

**Data that can't be read** is never overwritten. If your settings or the list of your packs are damaged, BetterIcon asks whether to start with new ones or to quit. The damaged file stays beside the new one, for example as `preferences.damaged.json`. After that, apply your packs again and choose your folders again.

## Command line

```sh
"/Applications/BetterIcon.app/Contents/MacOS/BetterIcon" --help
```

- `--list-packs` and `--list-apps` show the packs and your apps.
- `--apply PACK` and `--restore` only show what would change. Add `--yes` to do it.
- `--app PhotoCraft` changes that app alone. Use the app's own name, also for a copy you renamed.
- `--scope` is `shared` for the apps all users share, `personal` for those in your home folder, or `all`. Without it, only the shared ones change.

If BetterIcon's own data is damaged, the command says so, changes nothing and ends with status 1.

## Updates in place

How **Update now** works on the Mac, and what every later release has to keep. Copies that are already out cannot be changed: they go on asking and reading what is listed here. Windows asks the same pages; see [Updates in place](../Windows/WINDOWS.md#updates-in-place) there.

**What a copy asks**, on github.com and without its API, at its start, every four hours and when you click **Check now** in Settings, and a quarter of an hour after an answer it can't use:

1. `/releases/latest` leads to the newest release's tag, `v<version>`.
2. `/releases/download/v<version>/SHA256SUMS.txt` has a line `<SHA-256>  BetterIcon-<version>-macOS.dmg`. The release is offered once that line is there.
3. `/releases.atom` has the release notes. What stands under the heading **What's new** is shown for every version since the running one, with the points about the Mac first and the parts that are only about Windows or Linux left out or put after.
4. `/releases/download/v<version>/BetterIcon-<version>-macOS.dmg` is the disk image. It is used only when it has the published checksum and holds `BetterIcon.app` at its root, with the bundle identifier `com.omegadarling.bettericon`, that version as `CFBundleShortVersionString`, and a signature that `codesign --verify --deep --strict` accepts.

**What it does then:** it mounts the disk image read-only, copies the app beside the running one as `.BetterIcon-<version>-<id>.app`, and exchanges the two: the running copy becomes `.BetterIcon-old-<id>.app`. Before that it makes sure this Mac can run the new version: its `LSMinimumSystemVersion` and its architectures. It leaves `app-update.json` in its state folder, with the two versions and the old copy, and quits. A small shell waits for its end and opens the new copy with `open -n`, again until it runs. The new copy removes the old one and says at its start how the update went. A start without `app-update.json` removes what an update that was cut short left: the `updates` folder and the hidden copies beside the app. When a step fails before BetterIcon quits, the old copy is back in its place and the dialog says why.

**A copy that can't replace itself** offers the release's page: one that macOS runs from elsewhere (App Translocation), one on a disk image, and one whose folder or bundle this account can't change.

**So a later release must keep** the tag and file names, the checksum line, the **What's new** heading, `BetterIcon.app` at the root of the disk image, the bundle identifier, and the reading of `app-update.json`.

**Trying it without a release.** `BETTERICON_UPDATE_FEED=none` turns the checks off. A fixture (`--fixture`) asks nobody unless `BETTERICON_UPDATE_FEED`, or the file `update-feed.txt` in its folder, names a web server on this computer that answers like GitHub (`http://127.0.0.1:<port>`). A copy outside a fixture asks GitHub only.

## Local builds and checks

Build on a Mac with Xcode Command Line Tools and Go 1.25:

```sh
macOS/build.sh "$HOME/Downloads/BetterIcon"
macOS/test.sh "$HOME/Downloads/BetterIcon/BetterIcon.app"
```

This makes the Universal app and its disk image, signed on this Mac only. The packs themselves stay out of it: BetterIcon downloads them. After `Windows/PackCatalog.tsv` changes, run `python3 macOS/pack-sizes.py` on a checkout with the packs, which writes their download sizes to `PackSizes.tsv`. The build warns, and the checks fail, while that table is for another catalog. The colors in `Shared/themes.json` come from the Windows app, by `Windows/Export-Themes.ps1`.

The checks use apps, packs and settings of their own, and stand-ins for macOS's login items and for downloads. Two of them are off unless you ask:

- `BETTERICON_TEST_HOTKEY=1` also takes the real shortcut for a moment. Use it where ⌃⌥A is free and VoiceOver is off.
- `BETTERICON_TEST_OPENER` names an empty folder outside the temporary folders, such as one under `~/Library/Caches`. The checks then register two throwaway apps there with macOS, to test which app opens a file, and remove them at the end.

Apple's pages on what BetterIcon uses: [custom icons](https://developer.apple.com/documentation/appkit/nsworkspace/seticon%28_%3Aforfile%3Aoptions%3A%29) · [signing and added metadata](https://developer.apple.com/library/archive/qa/qa1940/_index.html) · [VoiceOver's reading commands](https://support.apple.com/guide/voiceover/read-text-vo2706/mac)
