# BetterIcon for Windows

[BetterIcon Help](https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md) shows how to use BetterIcon. This guide adds what is particular to Windows, and the details for scripts, pack makers and developers.

| Using it | Details |
| --- | --- |
| [Install, update and remove](#install) | [Packs on your PC](#packs-on-your-pc) |
| [Which icons change](#which-icons-change) | [Command-line use](#command-line-use) |
| [After app updates](#after-app-updates) | [Backups and restoration](#backups-and-restoration) |
| [Icons for files](#icons-for-files) | [Updates in place](#updates-in-place) |
| [Added apps](#added-apps) | [Local development and verification](#local-development-and-verification) |

## Install

Run `BetterIcon-<version>-Windows.exe` on Windows 10 or 11 with .NET Framework 4.8 or later, then open **BetterIcon** from Start. Setup installs for your Windows account and needs no administrator. It isn't signed, so Windows may warn you about an unknown publisher.

**Optional downloads** offers what your PC doesn't have yet, with its size:

- **Standard app icon packs** and **All file type icon packs**, so that each one is ready offline. A pack you skip downloads when you choose it.
- **WebP support**, only where Windows can't read WebP images. See [WebP support](#webp-support).

BetterIcon downloads your choice in the background after Setup. If something is left, **Settings → Chosen in Setup → Download** gets it.

To install without a question, run this. Without `/DOWNLOADS` nothing else is downloaded:

```text
BetterIcon-<version>-Windows.exe /VERYSILENT /DOWNLOADS=webp,app-packs,file-packs
```

**To update**, click **Update available** in BetterIcon or run a newer Setup. Your settings, packs and icons stay. Setup asks BetterIcon to close, and stops if it is still busy or has a window open. It never ends it by force. Close a version older than 1.20 yourself with **Exit BetterIcon**.

**To remove BetterIcon**, use **Settings → Apps → Installed apps** in Windows. Your icons stay as they are, so [restore the original ones](https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md#restore-original-icons) first if you want them.

| Folder | What is in it |
| --- | --- |
| `%LOCALAPPDATA%\Programs\BetterIcon` | The program. |
| `%LOCALAPPDATA%\BetterIcon-Craft Apps` | Your settings, your packs and downloads, and the backups of your shortcuts. It stays when you remove BetterIcon. |
| `%ProgramData%\BetterIcon-Craft Apps` | The icons and backups of the shortcuts all users share. It stays too. |

### Open at login

An installed copy opens at login, hidden in the tray, so that it can put your icons back after updates. Turn that off with **Open at login** in BetterIcon's **Settings** or under **Startup** in Windows' own settings. BetterIcon keeps your choice.

### Use a ZIP or the source

1. Extract the ZIP, or clone the repository, and keep its folders together.
2. Open `Windows\BetterIcon-Tray.exe` from the ZIP. From the source, double-click `Windows\Start-Tray.cmd`, which builds the program the first time.
3. Double-click `Windows\Create-StartMenuShortcut.cmd` to find BetterIcon in Start. Do that again after you move the folder.

`Windows\Stop-Tray.cmd` ends it, and `Start-Tray.ps1 -TrayOnly` starts it in the tray. Such a copy doesn't open at login until you turn that on, and it can't update itself: it offers **Open download page** instead.

## Which icons change

BetterIcon changes the icons of shortcuts: those on the Desktop and in the Start menu, yours and the ones all users share, and your taskbar pins. It never makes, moves or deletes one, except the shortcut it makes for a program you [add](#added-apps).

- **An app needs a shortcut** in one of those places to appear in BetterIcon.
- **A shortcut belongs to an app by its name.** `PhotoCraft` and `PhotoCraft with custom launcher` are PhotoCraft's, and keep their options. Shortcuts for setup, help and uninstalling are left out.
- **Shared shortcuts** need permission. Windows asks once for all of them, after your own have changed. If you answer no, your own stay changed. The same goes for icons you choose one after the other in the Launcher: Windows asks once, after the last of them.
- **Taskbar pins** change when you apply or restore. Starting with 1.42.2, BetterIcon repairs blank pins left by older versions when it starts. If a pin has disappeared, pin the app again from Start.
- **Open windows** of the app show your icon on the taskbar too while BetterIcon runs. Programs that run as an administrator, and some that set their own taskbar icon, can show another.
- **Your apps are found by themselves.** If a new one takes too long, click **Settings → Look now**.

### After app updates

When an app is updated, repaired or installed again, its shortcuts are written anew with the app's own icon. BetterIcon puts yours back, usually within seconds, or the next time it starts.

- **Shared shortcuts** need permission. Where Windows gives it without asking, BetterIcon changes them by itself, and you can turn that off with **Apply icons to shared shortcuts automatically** in Settings. Elsewhere it never asks by itself: click **Apply your icons to shared shortcuts...** in Manage Icons or the tray menu. **Not now** hides the offer until those shortcuts change again.
- **What you changed yourself stays.** If you give a shortcut the app's own icon, BetterIcon treats it as restored. It also leaves a shortcut alone that starts another program now.
- **What you restored stays restored**, also after the next update.
- **ArtCraft Launcher** can put its own copy of your icon on your shortcuts when it starts, if **Update app shortcuts** is on in its settings. BetterIcon puts its icon back, which is sharp in every size.
- **If Windows refuses a change**, BetterIcon says so once and tries again only after that shortcut changes. One that keeps changing back is left alone after three tries in a day, until you click **Apply icons...** again.
- **Taskbar pins** keep their current icons after an app update. Apply the pack again if needed.
- **File icons** of an app installed for your account come back after its update too. An app installed for all users doesn't change them.

BetterIcon saves the shortcut the update made before it changes it, so restoring gives you exactly that one.

### New ArtCraft shortcuts

When you install an ArtCraft app, or an update adds a shortcut, the new shortcut gets the icon of the pack you applied last. Shared ones wait for permission as above.

A person can make a shortcut that looks like an installer's. So BetterIcon changes a new one by itself only when all of this is true:

- It has exactly the name the app's installer uses, such as `PhotoCraft`, not `PhotoCraft - Shortcut` or `PhotoCraft (2)`.
- It starts that app's own program without options.
- It shows the app's own icon, not one that somebody chose.
- It was made after you last applied icons, and isn't a copy of an older file.
- Windows Installer was installing that app when the shortcut appeared, as Windows' Application log says. This also counts while BetterIcon is closed.
- It isn't in a Startup folder or on the taskbar.
- The pack has a good image for the app. If the image is damaged, the shortcut gets it once you repair the pack.

The same goes for a shortcut that an update gave another name. Nothing new changes while the original icons are in use, or for an app you restored on its own.

## Icons for files

Windows shows one icon per file class. Formats that an app registers together, such as PNG and JPEG in PhotoCraft, change together. BetterIcon 1.46.0 includes 104 extensions. **Settings → Look now** checks the [published file list](ProjectFileTypes.json) for additions.

- **ArtCraft's own formats**, such as `.pcraft`, can get an icon even if no app opens them yet.
- **Common formats**, such as PDF, change only while an ArtCraft app opens them by default. That includes an app you chose through **Open with**. Windows has one icon for that choice, so the app's entry in **Open with** menus can change too.
- **A pack can have an icon for one extension, for a group of related formats and for all of an app's files.** The most exact one counts. For a class with several extensions, Windows shows one of them.
- **What can't change stays as it is**, such as a type whose saved original can't be read or whose image in the pack is damaged. The window before the change, and **Show** afterwards, say why.

### File types outside BetterIcon's list

A type outside the list can get artwork from the app that opens it by default. This works for ArtCraft apps and [apps you add](#added-apps). For example, use `FileTypes/Blender-files.png` for eligible unlisted types that Blender opens.

Use `FileTypes/PhotoCraft-files.png` for PhotoCraft. Put exactly one hyphen, space, underscore or period before `files`. Case doesn't matter. Use the same name for the WebP and PNG copies. `FileTypes/PhotoCraft-PSD.png` supplies a default for listed PhotoCraft files only. For PSD and PSB, use `FileTypes/psd.png`. See [how file icons are matched](../docs/HELP.md#how-file-icons-are-matched).

**What Windows changes:**

- A file class counts as an app's when the app registered it, when it is the app's **Open with** entry, or when it opens files with the app's installed program. Another maker's program with the same file name doesn't count.
- The class gets the art only if every extension it opens by default is outside the list. They all change together. A class that also opens a type on the list follows the list's rules.
- The icon belongs to the class. If you give a type to another program, it shows that program's icon at once.
- Classes of Windows itself, and files that Windows runs or installs, never change.
- ArtCraft Launcher opens no files, so art for its files changes nothing.

Applying another pack changes only the classes that pack has art for. Restore the file icons first if you want nothing left of the earlier pack.

## Added apps

With **Customize icons beyond ArtCraft?** on, [you can add any app](https://github.com/BinziiBinzet/bettericon-craft-apps/blob/main/docs/HELP.md#add-other-apps). On Windows:

- **Add app...** lists the apps on your Desktop and in the Start menu that BetterIcon doesn't change yet, with those from the Microsoft Store. The ones it can't add are gray, with the reason.
- **Browse...** takes a program file (`.exe`, `.com`, `.bat`, `.cmd` or `.msc`) or a shortcut. For a program without a shortcut, BetterIcon makes one in your Start menu. **Remove** deletes it again, and **Remove, keep shortcut** leaves it.
- **An added app is one program.** When an update moves it to another folder, BetterIcon follows it.
- **Microsoft Store apps** move to another folder with every update, and so do other apps that come as a package, such as Claude. BetterIcon goes by the ID that Windows knows the app by, so it stays added. With **Browse...** you can also pick its program file. Your icon shows in the Launcher. In Start and on the taskbar, Windows keeps the app's own icon, and the icons of its files don't change either.
- **Its name** can use any script. Use the full app or shortcut name in `Beyond/`. Digits matter, so `Blender 4` and `Blender` match different images.
- **Its files** must be eligible unlisted types that the program opens by default. A shortcut that starts the program with options, such as a script that Python runs, has no file types of its own.

BetterIcon opens a Store app by a shortcut in `%LOCALAPPDATA%\BetterIcon-Craft Apps\store-apps`. Don't move it to the Start menu: while a shortcut to a Store app is there, Windows can show an empty square for the open app on the taskbar.

Removing an app gives its shortcuts and files their own icons back. If shared shortcuts have your icon, Windows asks for permission first. Answer no, and the app stays in BetterIcon.

## Packs on your PC

Your own packs are in `%LOCALAPPDATA%\BetterIcon-Craft Apps\packs`. BetterIcon copies every image into this folder, so you can delete the folder or ZIP you imported. Images that no pack and no shortcut uses any more are deleted later.

If the list of your packs can't be read, BetterIcon keeps it as `library.damaged-<date>.json` and makes a new one from the packs' folders. Packs you had removed can be in it again.

**What an import looks for**

- Put `PhotoCraft.png` at the top level, `Beyond/Blender.png` beside other added apps and `FileTypes/pcraft.png` with other file artwork. See the [sample folder layout](../docs/HELP.md#name-images-for-import).
- Where an app has several images, the one with the app's own name counts. Of several formats, BetterIcon uses SVG first, then ICO, WebP and PNG. Two images of the same format stop the import, because BetterIcon can't tell which one you want.
- An image that can't be read gives way to the next format.
- Images named after setup, help or uninstalling are no app icons.
- A name in `FileTypes` is an extension, such as `pcraft.png`, or an app's name, best with `-files`, such as `PhotoCraft-files.png`.

**Windows limits.** Use at most 4,096 pixels per side and 16 MiB per image. Windows accepts up to 1,024 ZIP entries and 128 MiB unpacked. Leave room for metadata, copies of shared artwork and conversion of still WebP to PNG. The PNG must also fit the image limit. For [cross-platform ZIPs](../docs/HELP.md#check-and-share-a-pack), stay within 512 entries. ICNS files don't work on Windows.

**SVG** files have to be complete: links to other files or websites, scripts and embedded HTML are refused. BetterIcon draws them itself, sharp at any size.

**Export ZIP…** includes `bettericon-pack.json` alongside your images. If you supply it yourself, use one UTF-8 file up to 16 KiB. Give it a name and an optional author credit of up to 64 characters each.

```json
{ "Format": "BetterIcon.IconPack", "Version": 1, "Name": "My pack", "Author": "Me", "ClearedFileTypes": [".pcraft"] }
```

`ClearedFileTypes` is optional. It names the file types that have no icon in the pack although the app has one for all its files. A ZIP without this file works too, and the pack is then called what the ZIP is called.

**Published packs** are in the repository's `Craft-Icons-<creator>` folders, expanded ones in `Expanded-Icons-<creator>`. OmegaDarling's have IDs that begin with `Craft-Icons-Zach/`, from an earlier name of the folder.

### WebP support

Most Windows 10 and 11 PCs can read WebP images. Where one can't, BetterIcon uses a pack's larger PNG files. For icons that exist only as WebP, it offers **Install WebP support** below the preview, in **Settings** and in Setup. Microsoft's free **WebP Image Extensions** from the Microsoft Store do the same.

BetterIcon's WebP support is Google's libwebp, for your account only. It is checked against its published checksum each time it is loaded. Shared shortcuts are changed with an administrator's rights, and there BetterIcon doesn't use it: they get the PNG, or keep their icon if the pack has only a WebP.

## Command-line use

Open PowerShell in the `Windows` folder of the source, which has all the packs, or of the ZIP. With the ZIP, choose a pack in BetterIcon first, so that it is on your PC. `Install-Windows.cmd` and `Restore-Windows.cmd` do the same with questions and answers.

```powershell
# List the packs.
.\install.ps1 -ListThemes

# See what would change.
.\install.ps1 -Theme Cardboard -WhatIf
.\install.ps1 -Theme Cardboard -Scope AllUsers -WhatIf

# Apply. You are asked before anything changes.
.\install.ps1 -Theme Cardboard
.\install.ps1 -Theme 'Craft-Icons-Zach/HyGel' -Scope AllUsers

# Put the original icons back.
.\uninstall.ps1 -WhatIf
.\uninstall.ps1
.\uninstall.ps1 -Scope AllUsers
```

- `-Scope AllUsers` changes the shared shortcuts and needs PowerShell run as an administrator. Without it, only your own change.
- `-Yes` asks nothing, and needs `-Theme` when it applies.
- `-PassThru` returns the results as objects. The exit code is 1 if anything failed.
- `-ShortcutDirectory` looks only in the folders you name, and `-StateDirectory` keeps backups and icons in another folder. Restore with the same two.
- If two packs have the same name, use the whole ID from the list.
- If Windows doesn't run the script, use `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install.ps1` with the same options.

These scripts change ArtCraft's apps only. After you use them, click **Look now** in BetterIcon's Settings. Paths have to be shorter than 260 characters.

## Backups and restoration

Before BetterIcon changes a shortcut, it saves the whole file. Changing the pack keeps that first backup. Restoring puts exactly that file back.

| Shortcuts | Folder |
| --- | --- |
| Yours | `%LOCALAPPDATA%\BetterIcon-Craft Apps` |
| Shared | `%ProgramData%\BetterIcon-Craft Apps` |

Each folder has `manifest.json` with the records, `backups` and `icons`. Only administrators can change the shared one.

- **A shortcut that changed since** stays as it is, and its backup is kept. After an app's update BetterIcon forgets the old backup, because the update's shortcut is the original now.
- **If a backup is damaged**, or starts another program than the shortcut, the shortcut stays as it is.
- **If `manifest.json` can't be read**, the window before the change says so. The other folder's shortcuts can still change.
- **If your settings can't be read** at the start, they are kept as `tray-preferences.damaged-<date>.json`, and BetterIcon starts with new ones and says so. Your packs, icons and backups aren't affected.
- **If a change was cut off**, BetterIcon still knows which shortcuts it had changed, and can restore them.

Backups and icons stay after a restore, because a copied or pinned shortcut may still use them. Once every icon is restored, you can delete these folders yourself. Links to other folders are not followed. Dropbox folders work.

## Updates in place

How **Update now** works, and what every later release has to keep. Copies that are already out cannot be changed: they go on asking, sending and reading what is listed here.

**What a copy asks**, on github.com and without its API:

1. `/releases/latest` leads to the newest release's tag, `v<version>`. A pre-release is not the latest, and neither is a draft.
2. `/releases/download/v<version>/SHA256SUMS.txt` has a line `<SHA-256>  BetterIcon-<version>-Windows.exe`. The release is offered as soon as that line is there, so `SHA256SUMS.txt` goes up together with Setup or after it. While the newest release lacks it, nothing is offered, not even the release before.
3. `/releases.atom` has the release notes. What stands under the heading **What's new**, up to the next heading of that size, is shown for every version since the running one. A point whose words in bold, or first sentence, name only the Mac or Linux comes after the others, and a part with a heading such as **macOS** is left out.
4. `/releases/download/v<version>/BetterIcon-<version>-Windows.exe` is Setup. It is started only when it has the published checksum and carries the product name `BetterIcon for ArtCraft` and that version.

Windows' own `curl.exe` asks first, because programs that guard the network know it, and .NET asks where that gets no answer.

**What a copy sends to Setup**, which it starts in the download's own folder:

```text
/SILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /SP- /RELAUNCH="<the running program>" /LOG="<state>\updates\setup.log"
```

Setup closes BetterIcon as it always does (`--stop-and-wait`), installs, and opens `versions\<version>\Windows\BetterIcon-Tray.exe`. If it cannot install, it opens the program that `/RELAUNCH` names. When it refuses before BetterIcon has closed, it writes `Update refused: <reason>` to its log, and BetterIcon shows that reason. BetterIcon grants Setup's request to close although the update's dialog is open. When Setup has not asked after 30 seconds, the dialog offers to give it up.

**What is left for the next start:** `<state>\app-update.json`, with the two versions and Setup's process. The next start says how the update went. A copy of the old version that is opened while Setup works waits for Setup's end and then opens the new one.

**So a later release must keep** the tag and file names, the checksum line, the **What's new** heading, the product name, the answer to `/RELAUNCH`, the `Update refused:` line, and the folders under `versions`. Its Setup must also keep `RedirectionGuard=no`: programs that Setup starts inherit that protection, and apps opened from BetterIcon could then not use folders behind junctions. `Test-AppInstaller.ps1` runs Setup with the switches above, word for word, and checks what Setup has to keep. `Build-AppInstaller.ps1` stops when Setup does not carry the product name and the version. Nothing checks the tag, the file names, the checksum line and the heading of a release: look at them before you publish it.

**Trying it without a release.** A fixture (`--config`) asks nobody unless its file names an `UpdateFeed`, which must be a web server on this computer that answers like GitHub. `InstalledCopy: true` makes it update as an installed copy does, and it then starts only a Setup with the product name `BetterIcon TEST`. `Test-AppUpdate.cs` has such a server. `BETTERICON_TEST_DIRECT=1` makes `Test-TrayUI.ps1` check the way without curl as well, for which a firewall may ask about the newly built test program.

## Local development and verification

BetterIcon needs Windows PowerShell 5.1 and .NET Framework 4.8. The command-line scripts also run in PowerShell 7. Build and test on your own computers: the repository has no hosted workflow.

```powershell
# The program, a ZIP with it, and Setup made from that ZIP (with Inno Setup, checked with 7.1.1).
.\Build-Tray.ps1 -OutputDirectory 'C:\path\to\local-output'
.\Build-WindowsPackage.ps1 -OutputDirectory 'C:\path\to\local-output'
.\Build-AppInstaller.ps1 -OutputDirectory 'C:\path\to\setup-output' `
  -PackagePath 'C:\path\to\BetterIcon-Craft-Apps-Windows-<version>.zip' `
  -CompilerPath 'C:\path\to\Inno Setup\ISCC.exe'

# Shortcuts, in both PowerShells. -TestInstalledCopies also uses copies of your own shortcuts.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Windows.ps1
pwsh.exe -NoProfile -File .\Test-Windows.ps1

# The window and its worker, file icons, packs, pins and running windows.
.\Test-Tray.ps1 -ArtifactDirectory 'D:\tmp'
.\Test-TrayUI.ps1 -ArtifactDirectory 'D:\tmp'
.\Test-ProjectFileIcons.ps1
.\Test-PackCatalog.ps1 -ArtifactDirectory 'D:\tmp'
.\Test-PackEditions.ps1 -Refresh -ArtifactDirectory 'D:\tmp'
.\Test-TaskbarPins.ps1
.\Test-TaskbarWindows.ps1 -ArtifactDirectory 'D:\tmp'

# Setup: install, update and remove, under a name of its own.
.\Test-AppInstaller.ps1 -PayloadRoot 'C:\path\to\extracted-package' `
  -CompilerPath 'C:\path\to\Inno Setup\ISCC.exe' -ArtifactDirectory 'D:\tmp'
.\Test-InstallerLifecycle.ps1 -ArtifactDirectory 'D:\tmp'
```

The tests use folders of their own, never your shortcuts, and print where they left their files. Give a short local path with `-ArtifactDirectory`. `Test-ProjectFileIcons.ps1` and `Test-PackEditions.ps1` need the built `BetterIcon-Tray.exe` beside them, as in an extracted ZIP.

The first build from the source gets SVG.NET's packages from NuGet, checks their hashes and keeps them in `%LOCALAPPDATA%\BetterIcon-Craft Apps\build-dependencies`. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) has the licenses. Check the [signature of Inno Setup](https://jrsoftware.org/inno-setup/downloads/verify) before you install it. To sign Setup you need a certificate of your own.

The window reads the shortcuts itself and has `BetterIcon.TrayWorker.ps1` change them, through JSON files with a fixed set of actions. `BetterIcon.Windows.psm1` writes the shortcuts and keeps the backups. It looks again before it applies what was agreed to, and stops if something changed since.

Icons chosen in the Launcher wait in a queue (`BetterIcon.Work.cs`) while the window goes on. A copy of each chosen image is in the state folder's `chosen-icons` until the pack has it. One that is left over is removed at the next start. What waits together is saved in the pack as one new revision and written by one worker, whose request names the apps (`Applications`). `RestoreApplications` names apps that get their own icons back in the same run, so that Windows asks once for the shared shortcuts of both. If a step fails, each of its apps is tried once more by itself. Whatever else changes icons or packs waits for the queue (`IconsDone`), and so do the checks after app updates. **Exit BetterIcon** hides the window and ends after the queue. Setup's request to close is refused meanwhile. The shared shortcuts wait for a few seconds after the last choice, so that Windows asks once for several apps.

The window takes its colors from BetterIcon's own icon. The bold, the Grayscale and the High contrast icons are made from the Slate artwork: change a bold color in `Assets\AppIcons\Make-DerivedAppIcons.ps1` and run it. A new color needs its name there, in `Build-Tray.ps1` and in `AppBranding` (`BetterIcon.Appearance.cs`). Build then, and run `Export-Themes.ps1 -Executable <the program>`, which writes `Shared\themes.json` for the Mac and Linux.

The feet of the three pages get their size from `SizeFeet` in `BetterIcon.Foot.cs`. Whoever adds something to a foot names it there, in the call of `SetFoot`, and takes heights and fonts from the controls, never from a number of pixels.

To try the window by itself, start `BetterIcon-Tray.exe` with `--config` and a JSON file that names `ShortcutDirectory` (a list of folders) and `StateDirectory`. It then uses only these folders and writes `tray-events.jsonl` there. `KeepOpenForAutomation: true` keeps the window open when it loses the focus. `--source-folder` says where the scripts are, for a program built somewhere else.

See the [changelog](CHANGELOG-Windows.md) and the [validation record](WINDOWS-VALIDATION.md).

Windows API references: [Shell link icon location](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ishelllinkw-seticonlocation), [MSI shortcut identity](https://learn.microsoft.com/en-us/windows/win32/api/msi/nf-msi-msigetshortcuttargetw), [MSI component path](https://learn.microsoft.com/en-us/windows/win32/api/msi/nf-msi-msigetcomponentpathw), and [taskbar icon behavior](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-appusermodel-relaunchiconresource).
