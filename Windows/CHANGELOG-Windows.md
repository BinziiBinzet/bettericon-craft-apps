# Windows installer changelog

## 1.46.0 - 2027-01-01

- **Change icons without waiting.** An icon you choose in the Launcher is on its tile at once, and BetterIcon changes the app in the background. Go on with the next one right away: your changes queue up and are done in that order. A thin bar at the bottom shows that BetterIcon is still at it. Where Windows has to ask for permission, it asks once at the end, not once for each app.
- **Put an app's own icon back with one click.** In the Launcher, **Restore ArtCraft default** and **Restore original icon** no longer ask first.
- **Look now doesn't stop you any more.** Keep using BetterIcon while it looks for apps and icon packs. After you add or remove an app, it reads your apps in the background too.
- **The pack lists are menus by creator now.** Open **App icon pack** or **File type icon pack**, and rest the pointer on a creator to see their packs. Creators with a single pack are together under **More creators**. The menu opens where your chosen pack is, and the sample icons still appear beside each pack.
- **Your own packs come first and stand out.** The name of every pack you customized, made or imported is on a field of color that fits BetterIcon's theme, also in the closed list.
- **Six bold colors** for BetterIcon's icon and window: Cobalt, Crimson, Emerald, Fuchsia, Tangerine and Violet, each dark and light. To choose one, click BetterIcon's icon at the lower right of **Manage Icons**. Its menu now has two columns, dark and light.
- **Footer size** in Settings makes the text and the buttons at the bottom of the window smaller or larger.
- **More app updates on Windows keep your icons.** Some updates give an app's shortcut an icon file that the version before didn't have. BetterIcon took that for your own choice. Now it puts your icon back. If an app lost its icon that way before, click **Apply icons...** once.
- **Add app... on Windows no longer gets stuck.** A single shortcut to a shared folder on another PC could keep BetterIcon looking for apps for minutes when that PC didn't answer, and no app could be added. Now the list is there after a few seconds. An app on a PC that doesn't answer is gray and says so.
- **An icon you choose for one app on Windows stays,** also when you had put all apps' own icons back before. The app's next update used to take it away.

## 1.45.1 - 2026-12-30

- **App updates no longer take your icons away.** On Windows, the installers of many apps put the app's own icon back into its shortcut, BetterIcon's own Setup among them. BetterIcon took that for your choice and left the app alone from then on. Now it puts your icon back. If you pick an app's own icon yourself, it stays.
- **An icon you lost that way comes back** when you open **Manage Icons...**, choose the pack it came from and click **Apply icons...**.

## 1.45.0 - 2026-12-30

- **Room for 500 apps of your own.** BetterIcon stopped at 64 added apps and said so only in a small line at the foot of its window, so **Add app...** seemed to do nothing. The new limit applies on Windows, Mac and Linux.
- **When an app can't be added, a window says why.** If you already added the app, BetterIcon says so, and whether you hid it from the Launcher. On Windows and Linux, a search in **Add app...** shows that too. An app you remove and add again shows in the Launcher, even if it was hidden before.
- **More Windows programs can be added.** BetterIcon mistook the icon file of some shortcuts for the program itself. It then refused the app, as with Agisoft Delighter, or added it without a tile in the Launcher.

## 1.44.0 - 2026-12-27

- **Your icons in ArtCraft Launcher.** ArtCraft Launcher 0.21 and later shows the icons your ArtCraft apps have in BetterIcon, from the next time it starts, on all three systems. An icon you picked in its own settings stays.
- **Your icon for every Mac app, in BetterIcon's Launcher.** Apps from the App Store, Apple's own and some that came with an installer belong to the system, so BetterIcon can't change them. Its Launcher now shows your icon for them. In Finder and the Dock, macOS keeps the app's own.
- **Add iPhone and iPad apps, and Safari, on a Mac.** **Add app...** turned them away before.

## 1.43.0 - 2026-12-27

- **Add apps from the Microsoft Store.** On Windows, **Add app...** now also lists apps such as ChatGPT, Claude, Spotify and WhatsApp. They keep their place in the Launcher and your icon when they update. In Start and on the taskbar, Windows keeps the app's own icon.
- **Rename apps in the Launcher.** Right-click an app and choose **Rename...**, on all three systems. Only BetterIcon shows the name you give: the app and its shortcut keep theirs. You can still find it by its own name. Leave the name empty to go back.
- **Each color has its own words and highlights.** The text, switches, sliders, chosen rows and main buttons now show the color of the BetterIcon icon you chose, on all three systems. Everything stays easy to read. Grayscale and High contrast stay without color.
- **Settings is easier to take in.** Every other group stands on a band in the color you chose.
- **The icon size slider and the scroll bars have round ends** on Windows, like the progress bars. The slider is filled up to its thumb, as on the Mac and Linux.

## 1.42.2 - 2026-12-25

- **Your taskbar pins stay.** On Windows, changing an app's icon could break its pin on the taskbar. The pin went blank and opened nothing, or it disappeared after the next sign-in. BetterIcon now writes the new icon into the pin's shortcut and no longer replaces the file. A pin that is blank comes back when this version starts. One that has disappeared already has to be pinned again.
- **Shortcuts on the Windows desktop keep their places** when their icons change.
- **Five more file type packs:** Adwair by kusaida, Gruvbox Plus Dark by SylEleuth, Hatter by Mibea, Icon Lab - Flat by Dead-Pianist and Pixel Icons - Dark by moduldesign, with 295 icons together. BetterIcon now comes with a list of 135 packs, on all three systems.

## 1.42.1 - 2026-12-25

- On Windows, **Change icon now** works on shortcuts such as Bambu Studio and System Informer when Windows adds folder information while saving. BetterIcon still verifies the original launch settings before replacing a shortcut.
- The Windows Launcher recognizes apps such as Parsec that start silently through a service or at sign-in. This extra check skips ambiguous app IDs, profiles and other launch modes.

## 1.42.0 - 2026-12-24

BetterIcon is simpler, quicker and has 62 more icon packs. Unless a point names one system, it is for Windows, the Mac and Linux.

### Simpler

- **Manage Icons has one button under each list.** Everything else you can do with a pack is in the **•••** menu beside the list, and still on a right-click: **Edit pack...**, **Customize...**, **Export ZIP...**, **Remove pack...**, **New pack...**, **Import...** and restoring. What can't be done now isn't there.
- **One window before your icons change.** It says how many of your apps get the icons, and you click **Apply** or **Restore**. The question about **Everywhere**, **Current user** and **All users** is gone, and so are the review and the window with the results. On Windows and the Mac a box leaves out what all users share. File icons use the same window. When nothing would change, none opens.
- **One line tells how it went**, such as **24 apps have Skewd's icons**, and what was left as it is. **Show** on Windows lists that with the reasons, and the line itself does on the Mac and Linux. While there is nothing to tell, the line is empty.
- **The pack lists keep themselves up to date.** New packs come by themselves and say **New**, and a dot marks the list until you open it. The refresh button is gone. **Look now** in Settings looks at once, for apps and for packs.
- **The lists say which pack is in use**, and the line below how far it goes: **Icons for 20 of your 24 apps**.
- **File type packs go by their name alone:** Skewd, not Skewd_filetypes.
- **Settings is shorter.** The rows that did nearly the same are one row, and a row is there only while it has something to do. **Apps you added** opens a list of them, **Removed packs** brings back the packs you took off the lists.
- **The right-click menus say what they do.** **Change icon now...** on a Launcher tile changes the app at once. **Edit icon in pack...** in the preview changes only the pack.
- **Fewer words that need explaining.** The window for the shortcut is called **Launcher shortcut**, Windows "asks for permission", and lists speak of apps and file types.

### New

- **62 community icon packs**, which makes 130. Among them are 25 styles and palettes of Icon Lab by Dead-Pianist and 23 Themify palettes by MilesRomney. The others are by Aliasfoxkde, Antoine Baudrimont, Gatlin Nicholson, kgagne, kusaida, Mibea, moduldesign, P3DROVFX, SylEleuth, Syvixor, tijptjik and tomtwentysix. Each has icons for at least six apps.
- **Packs say who made them**, below the preview. For a pack of your own that is the **Author** from the pack editor.
- **A click on an app that is already open brings it to the front**, on Windows and Linux. **Shift** with a click or **Enter** opens another window. **Switch to apps that are already open** in Settings turns this off. On the Mac, macOS has always done it.
- **Type any part of an app's name** in the Launcher, also several words. Apps whose name begins with it come first.
- **Find things in the pack editor** by typing, or show only what is assigned.
- **Choose which apps to add.** When a pack has icons for several of your other apps, BetterIcon lists them with check boxes. The ones you add stay if you cancel the icon changes.
- **Add more kinds of apps.** Names in any script work, such as 微信. On Windows, **Browse...** also takes `.com`, `.bat`, `.cmd` and `.msc` files, and the list shows in gray what can't be added, and why. **Remove, keep shortcut** leaves the shortcut that BetterIcon made.
- **Open at login** is in Settings on Linux too. An update leaves your choice alone.
- **An import names the images it didn't use**, and says where they belong. A pack can also have icons only for other apps, or only for files.
- **Esc takes back the icon size you are choosing**, also while you drag the slider.

### Quicker

- **Applying and restoring icons is several times faster**, and so is the question before it on Windows and Linux.
- **On Windows**, so are the first opening of the Launcher after a login, a click on a tile, choosing a pack, changing one icon and imports. BetterIcon does nothing in the background while nothing has changed, and gives memory back five minutes after its window closed.
- **On Linux**, so are the first opening after a login, typing in the Launcher, going from tab to tab, choosing a pack and importing one. With its window open BetterIcon needs less than half the memory.
- **The Launcher goes on working while a pack downloads** or BetterIcon looks for apps. While icons change, everything waits.
- **The first start after an update** shows your apps and packs at once on Windows.

### Corrected

- **An app you added is the one program you chose.** Another program with the same name, or with the same letters, such as Notepad beside Notepad++, no longer gets its icon, and you can add it as well. If 1.41 changed such a program by mistake, it gets its own icon back once, and BetterIcon says so.
- **An app you added stays the same app** when an update moves or renames it, or while its drive isn't connected.
- **Two programs with one name have a tile each**, which you can hide and arrange on its own. Several shortcuts to one program share a tile, whatever options they have, such as Discord's.
- **The image with an app's own name counts first in an import.** Beside `PhotoCraft.png`, an image such as `PhotoCraft with Roodini.svg` is no longer PhotoCraft's. Two kinds of folders that 1.41 imported are now refused, with the reason: those where BetterIcon can't tell which of several images you want.
- **An image named after setup, help or uninstalling** is no app's icon any more, on Windows and Linux as on the Mac.
- **Export ZIP names every image that is missing**, and checks the ZIP before it takes the place of an earlier one.
- **Icons that aren't square** look right at every size on Windows. The first **Apply** after this update therefore writes every icon anew.
- **A shortcut no longer misses its icon** because another program, such as a virus scanner, looks at it at the same moment.
- **On the Mac, a folder that doesn't answer no longer holds up BetterIcon.** A note says which folder it is, and **Skip this folder** goes on without it.
- **On the Mac, a Restore that was cut off** is no longer undone at the next start.
- **On the Mac, renamed and moved apps and folders** keep their icons, and BetterIcon asks for an added app it can't find.
- **On Linux, windows fit on small screens**, BetterIcon's window gets the keys when it opens, and it no longer takes them from another program after an **Apply**.
- **Screen readers on Windows** are told what came of a change, and names that were cut off in the Launcher are whole at every scaling.

## 1.41.0 - 2026-12-21

- **Expanded icon packs.** Thirteen of OmegaDarling's styles now have an expanded pack, such as Ink Expanded: the style's 24 ArtCraft icons and 90 more for other apps, Blender, Discord, Firefox and Notion among them. They are in the app pack list while **Customize icons beyond ArtCraft?** is on. One downloads when you choose it, 3 to 21 MB where the computer reads WebP; Setup's **Optional downloads** leaves them out. The same goes for the Mac and Linux.
- **The setting for other apps has a clearer name.** **Icons beyond ArtCraft** in Settings is now **Customize icons beyond ArtCraft?**.
- **An app that also starts at sign-in has one tile.** An app with a second shortcut in a Startup folder, such as Arke, was in the Launcher and the tray menu twice. It now has the one tile that opens it. Icons still go on both shortcuts, and removing an added app still gives both their own icon back.
- **Such an app's files can have an icon too.** When the Startup shortcut had options of its own, BetterIcon found no file types for an app you added.
- **Whole WebP icons are no longer called damaged.** Since 1.37, BetterIcon for Windows took a WebP picture whose last rows are empty for one that was cut off. That concerned 11 icons of Skewd on Squares and 2 of Skewd: BetterIcon downloaded their larger PNG files instead, and left those icons out of a pack downloaded before 1.37. They are back without a new download.

## 1.40.0 - 2026-12-21

- **Add an app from the Launcher.** With icons beyond ArtCraft on, right-click an empty part of the Launcher and choose **Add app...**. The same goes for the Mac and Linux.
- **Add any program by its file.** **Browse...** in **Add app...** now takes a program file (`.exe`) as well as a shortcut. If no shortcut on the Desktop or in the Start menu starts it, BetterIcon makes one in your Start menu, named for the program, and deletes it again when you remove the app from BetterIcon. On the Mac, **Add app...** takes an app from any folder; on Linux, **Choose program...** takes any program file and gives it a menu entry.

## 1.39.0 - 2026-12-21

- **Icons beyond ArtCraft.** BetterIcon can now give icons to other apps too. It is off until you turn on **Icons beyond ArtCraft** in Settings, and then it changes only the apps you add under **Beyond ArtCraft**: any shortcut on your Desktop or in the Start menu. An added app gets a tile in the Launcher, can be hidden there like any other, and has a row in the pack editor. The same goes for the Mac, with any app in an Applications folder, on the Desktop or in an apps folder you added, and for Linux, with any app your applications menu shows.
- **An added app is an app of its own, by its whole name.** A shortcut such as PhotoCraft with Roodini used to count as PhotoCraft. Once added, it has its own icon. The same goes for the Mac and Linux.
- **Remove from BetterIcon** on an added app's tile, and **Remove...** in Settings, make BetterIcon leave the app alone again: its shortcuts get the icon they came with. Nothing is uninstalled. Turning the setting off does the same for every added app, and remembers the apps. The same goes for the Mac and Linux.
- **An icon chosen on a Launcher tile is on the app's shortcuts at once.** Right-click a tile, choose **Choose icon...**, and that app's shortcuts change right away, with no Apply. The icon is saved in the pack you applied: a personal copy of a built-in pack, the pack itself when it is one of yours, or a pack of your own when the original icons are applied. The Launcher shows that pack from then on, and only that app counts as applied: the others keep the icons they have. In the pack preview of Manage Icons, Choose icon still edits the pack you are looking at, and **Apply icons** puts it to use. The same goes for the Mac and Linux.
- **An added app's files can have an icon too.** A pack's art for them, **<App> files** in the pack editor, draws every file type the app's own program opens; the review lists them first. Types that Windows runs, and ArtCraft's own formats, are never changed, and removing the app gives its file types their icons back. On the Mac the icon goes on the files and folders you choose, for the files that open with that app; on Linux on the file types the app is the default for.
- **A hidden app opens from its faint tile.** With the eye open, a click or Enter on a hidden app opens it, as on any other tile. The same goes for the Mac and Linux.
- **Packs can carry icons for other apps.** They are in the pack's **Beyond** folder, each named for its app, such as `Beyond/Blender.png`, and an app's art for its files is `FileTypes/Blender-files.png`; versions before this one leave both alone. A pack that has some says so beside its icon count. When you apply one and an app it has an icon for is on this PC, BetterIcon offers to add the app; nothing changes until you say yes. The same goes for the Mac and Linux.

## 1.38.0 - 2026-12-18

- **Help is a click away.** The **?** beside the gear in the Launcher and in Manage Icons, and at the lower right of Settings, opens the BetterIcon guide in your browser. The same goes for the Mac and Linux.
- **Check now** in Settings looks for a new version of BetterIcon at once, without waiting for the next check, and the status line says what it found. The same goes for the Mac and Linux.
- **Settings no longer lists the hidden apps, and has no Show all.** Click the eye beside the gear to see them, and right-click one and choose **Show in Launcher** to bring it back. **App order** and its **Reset** stay in Settings. The same goes for the Mac and Linux.

## 1.37.1 - 2026-12-18

- **Nothing changes in what BetterIcon does.** This version works as 1.37.0 does. What changed is how it is tested on Windows: the window checks run in groups that each stand alone, and a test setup can shorten the waits of the background checks. Outside a test setup the waits are as before.

## 1.37.0 - 2026-12-17

- **BetterIcon tells you when a new version is out, and updates itself.** **Update available** appears beside the version at the foot of Manage Icons and of Settings. Click it to see what is new since your version, and choose **Update now**, **Later** or **Skip this update**. **Update now** downloads Setup, checks it, closes BetterIcon, installs the new version and opens BetterIcon again. BetterIcon looks for a new version when it starts and every four hours. **Check for BetterIcon updates** in **Settings** turns that off.
- **See your hidden apps in the Launcher.** The new eye beside the gear shows them faintly at their places among the others. Right-click one and choose **Show in Launcher** to bring it back. Click the eye again to tuck away the rest. It is closed each time the Launcher opens.
- A hidden app now keeps its place when you arrange the others, and comes back there.
- On a PC that had been on for 25 days or more, a click on an app in the Launcher could do nothing. That is fixed.
- **A BetterIcon pinned to the taskbar keeps working after an update.** The pin used to name the version it was made from. Setup now points it at the new one.
- **Setup follows Windows' light or dark theme.**
- Apps you opened from BetterIcon right after Setup could not use folders that are junctions, such as a Documents folder moved to another drive that way, until you restarted BetterIcon. They can now.
- Setup takes BetterIcon's own Start menu shortcut for its own also when your account's folder has letters from another script.
- **What you type in the Launcher shows at its foot**, in the shortcut's place: `Apps starting with ‘ph’ · Escape shows all`.
- While the pointer lights up another app, a frame marks the one **Enter** opens.
- **Escape** while you drag an app puts it back and does nothing else. It used to close the Launcher.
- **Damaged settings are kept and named.** BetterIcon used to write over a settings file it couldn't read, without a word. It now keeps it as `tray-preferences.damaged-<date>.json`, starts with new settings and tells you once. **Open at login** stays as it was, and **Check for BetterIcon updates** is off until you turn it on again.
- **One damaged personal pack costs only that pack.** It used to leave the Launcher and both pack lists empty. The status line names the pack. A damaged list of your packs is kept as `library.damaged-<date>.json` and made again from the packs' own folders.
- A personal pack with a missing or damaged image shows its other icons. The status line and **Edit pack** say which image to choose again, also after you save another change to the pack.
- **Apply file icons** leaves a file type as it is when the pack's artwork for it is missing or damaged, and the review says so.
- **Edit pack** lists an app's icon for file types outside BetterIcon's list, such as **Other PhotoCraft files**, so you can replace or clear it.
- **A damaged file of a downloaded pack is repaired when you choose the pack again while online.** Until then its icon is left out, and the status line says so. When the repair fails, it says why.
- Without a connection, a pack marked **Update available** can be chosen as it is on this PC.
- When a pack or the pack list can't be downloaded, the message says why and what to do.
- An import takes an icon's next file when one can't be read, and names the icon when none can. A damaged ZIP gets a plain message too.
- **Export ZIP** remembers the file types you cleared in a pack, so an import no longer fills them again.
- The images that editing or removing a personal pack leaves behind are deleted once nothing uses them. The folder of a pack that is not in your list stays.
- **Everywhere works where only one location has something to change or to restore.** With no shared shortcuts, or none with a backup, it used to stop with an error message.
- When BetterIcon can't read its record of changed shortcuts, it says so before you confirm **Apply icons** or a restore. With **Everywhere**, the location whose record can be read still changes.
- One damaged record of a file icon no longer stops **Apply file icons** and **Restore file icons** for the other file types.
- After the mouse wheel has moved an open pack list, **Enter** takes the pack under the pointer, the one whose preview shows.
- Pack previews, the pack editor and messages say ArtCraft Launcher and Craft Anything, not `ArtCraftLauncher` and `CraftAnything`, and a pack with one icon says "1 icon".
- Messages name circleb's pack as the pack list does. They used to call it "Root".
- A longer message is shown whole instead of being cut off, also with larger text, and the status line takes a second line when it needs one.
- **The keyboard stays where it was.** After **Apply icons...**, a pack or a refresh, **Enter** used to open BetterIcon's page on GitHub, because the version's link had the focus.
- An open pack list stays in place when a pack arrives. It used to jump, so a click could take another pack.
- **Enter** held down on **Apply icons...** no longer goes on through the review.
- A size you are typing stays as you type it while packs arrive.
- The review of **Apply icons...** says beforehand which of the pack's images can't be used.
- A new app whose image in your pack is damaged gets its icon once the pack is repaired.
- The question before a personal pack is removed says that its images are deleted.
- `Install-Windows.cmd` and `Restore-Windows.cmd` know the apps ArtCraft brings out later, as the Launcher does. With `-WhatIf`, `install.ps1` and `uninstall.ps1` only show what would change. They used to change it.
- **On the Mac and Linux, Return in Pack name or Author saves the pack.** It used to throw the draft away. A name that is taken keeps the editor open with everything in it.
- On Linux, the seven file and folder actions, such as **Import…**, **Export ZIP…** and **Choose icon…**, open their chooser again.
- On the Mac and Linux, Return and Space press the button that has the focus in the offer of icon packs. They used to open an app.
- On Linux, a review of **Apply icons…** that is too long for the screen keeps its buttons in view, and its list scrolls.
- **One damaged personal pack or settings file costs only itself** on the Mac and Linux too. BetterIcon keeps the damaged file under another name and says so. On the Mac a damaged list of your packs is made again from the packs' own folders.
- On the Mac and Linux, Shift+F10 and the Menu key open an app's menu in the Launcher, as a right-click does.
- On the Mac, `--app` knows the apps ArtCraft Launcher's catalog adds.
- On the Mac and Linux, the images that editing or removing a personal pack leaves behind are deleted once nothing uses them.
- On Linux, a download that fails offline says that GitHub couldn't be reached, and what to do. An import takes an icon's next file when one can't be read, and a ZIP with a wrong description is refused in plain words. A personal pack named Root keeps its name.
- **On Linux, a damaged file of a downloaded pack is fetched again when you choose the pack**, as on the Mac. On both, the packs in use are looked at after each start, so a damaged file replaces no icon by itself, and a personal pack with a missing image keeps its other icons while the status line names the one to choose again.
- On the Mac, with apps in one location only, the review of **Apply icons…** opens at once for that location. On Linux, **Edit pack** shows the names of the files the artwork came from.
- **On the Mac and Linux, BetterIcon tells you when a new version is out, and updates itself**, as on Windows. **Update now** downloads the release's disk image or archive, checks it, puts the new version in place of yours and opens it. A copy that can't replace itself, such as one opened from the disk image, opens the release's page instead. On the Mac, macOS may ask again for access you gave BetterIcon.
- **On the Mac and Linux, the eye beside the gear shows your hidden apps** in the Launcher, as on Windows, and a hidden app keeps its place when you arrange the others.
- On Linux, the installer of a newer version no longer waits for a BetterIcon that stopped answering. The window opens at the pointer each time: opened again soon after it was closed, it could close by itself or appear where it was before.

## 1.36.2 - 2026-12-15

- **On the Mac, icons are the size of the other app icons.** macOS leaves a margin around every app icon, and BetterIcon put artwork on without it, so its icons looked up to a quarter larger than the rest in Spotlight, the Dock and Finder. Artwork now takes the system's size, in the middle of the icon. Icons that are already applied are put on again at that size when the new version starts. Windows and Linux icons stay as they are: the ArtCraft apps' own icons fill the whole icon there, as the packs do.
- **The Windows window has a shadow**, like the one on the Mac. It follows **Show shadows under windows** in Windows' performance options, and stays off in high contrast.

## 1.36.1 - 2026-12-15

- **The window's round corners are smooth.** They used to show jagged steps. Their edges now blend into whatever is behind the window, as on the Mac and Linux. The shape and size are the same.

## 1.36.0 - 2026-12-11

- **New ArtCraft apps and file types arrive by themselves.** BetterIcon now takes its lists of apps and file types from two files in its repository, and fetches newer copies with the pack list: at **Refresh** and at its background check. When ArtCraft brings out an app or a file type, an entry in those files is enough; no new BetterIcon is needed. BetterIcon only adds to its own lists. It never changes an entry it has, and never takes a file type that a system runs when opened, such as `.exe`, `.js`, `.app` or `.desktop`. The Mac and Linux apps take the same entries, and find a developer build of an app ArtCraft does not make by the app's own ID.
- **Downloading a pack is about twice as fast.** A pack's files now arrive over connections that stay open, several at a time, instead of one new connection per file. Skewd took 11 seconds and takes under 5; a 104-file pack takes under 7.
- **The update check no longer uses GitHub's API**, which allows 60 requests an hour for each network address. Several computers behind one address can no longer use that up between them. The pack list itself is asked for compressed: 0.2 MB instead of 1.4 MB.

## 1.35.1 - 2026-12-11

- **Dragging apps in the Launcher works.** In 1.35.0 a drag ended as soon as the pointer moved, so letting go moved nothing. An app now stays carried until you let go, and goes where the bar shows.
- **Eight packs by Pøziel** are in the pack list: Outline and Solid, each in the ArtCraft App and Official App palettes, Dark and Light. The list now has 55 packs.

## 1.35.0 - 2026-12-10

- **Hide apps you don't launch.** Right-click an app in the Launcher and choose **Hide from Launcher**. It leaves the Launcher and the tray menu's launch list; its icons and shortcuts are untouched. **Settings** lists the hidden apps under **Launcher**, with **Show** for each and **Show all**.
- **Put the apps in your own order.** Drag an app in the Launcher: a bar shows where it will go. The tray menu's launch list follows. An app installed later goes after the ones you arranged. **Reset** in **Settings** returns to the usual order. The apps cannot be arranged while a typed filter narrows them.
- **One size for the Settings gear.** The Launcher's gear is as large as the one in Manage Icons and sits at the same place, so it does not jump when you switch tabs. The Launcher's smallest height grew from 240 to 260 pixels to keep room for a row of icons above it.
- A developer build's right-click menu now opens, to hide it; it still has no icon to choose or restore.
- When every app is hidden the Launcher says so and points to Settings.
- **LoopCraft and NoteCraft** are apps BetterIcon knows by itself, with their icons in OmegaDarling's packs, LoopCraft's four project formats (`.loopproj`, `.loopmix`, `.loopchan`, `.loopscript`) and the formats NoteCraft imports (`.one`, `.onepkg`, `.onetoc2`, `.html`). BetterIcon now draws 104 file extensions.

## 1.34.1 - 2026-12-10

- **Switching between Launcher and Manage Icons is quick and steady.** When the two tabs have different sizes, a switch to Manage Icons used to show the window change size and fill in afterwards, which took about a fifth of a second on a test PC. The window now takes the tab's size first and the tab appears whole, in about a fifth of that time. The first switch after a start is as quick as later ones.

## 1.34.0 - 2026-12-10

- **BetterIcon opens ready to use.** Every start used to find your apps and icon packs again before the window could be used, which took about ten seconds on a test PC with 32 downloaded packs. BetterIcon now opens with the apps and packs it showed last, in a little over a second on the same PC, and looks for changes in the background. An app you installed or removed while BetterIcon was closed shows up a few seconds after it opens. The first start after an update still looks before the window can be used.
- **A Settings page, and a short tray menu.** Open **Settings** with the gear at the bottom right of the Launcher or of Manage Icons, or from the tray menu. It holds what the tray's right-click menu used to: **Open at login**, the **Launcher shortcut**, the two developer build switches, **Refresh** for your installed apps and for the available icon packs, **Restore** for the built-in packs, the shared shortcut choices, and the downloads still to do. A row is there only while it applies. **Back** or Escape returns to the tab you came from. The tray menu now holds **Open BetterIcon**, **Launch an ArtCraft app**, **Manage Icons...**, **Settings...** and **Exit BetterIcon**, and **Apply your icons to shared shortcuts...** while some wait. In Manage Icons the version moves to the bottom left, and the appearance button, BetterIcon's own icon and the gear sit at the bottom right.
- The tray menu no longer has **Change icon theme**, with its pack preview, **Pack actions** or **Restore original icons...**. Manage Icons does all three: choose a pack in its lists, right-click the app pack list for the pack actions, and use **Restore app defaults**.
- The Launcher and the previews in Manage Icons fill about twice as fast, because their artwork is now decoded on every processor core at once.

## 1.33.0 - 2026-12-01

- **Apply icons everywhere in one step.** Apply icons and Restore app defaults now offer **Everywhere**, the choice Enter takes. Your own shortcuts change first, and then Windows asks once for administrator access for the shortcuts everyone on the PC shares. ArtCraft's installers put their shortcuts in the shared Start menu, so **Current user** alone changed few of them. Each choice now says how many shortcuts BetterIcon found there. If you decline Windows' request, your own shortcuts stay changed and the results list the shared ones as not changed. Where no shared shortcut would change, Windows is not asked.
- **Square pack previews.** Published app pack rollovers show the full icon set in a 240 × 240 square in Manage Icons and the tray menu.
- **Withdrawn packs can be removed.** A pack you downloaded that is no longer in the pack list, such as Veck, is now labelled **No longer offered**, and **Remove app pack** or **Remove file pack** deletes its files and takes it off the list. Before, both choices in the dialog failed with "This pack is not in the installed catalog", so the pack could not be removed.
- **Ctrl+wheel in Manage Icons.** Hold **Ctrl** and turn the mouse wheel anywhere in Manage Icons to change the icon size, as over the Launcher.
- **No doubled icons while the size changes.** Changing the icon size with Ctrl+wheel or the slider showed each Launcher icon twice until the size settled. Each step now shows the icons once, at the new size.

## 1.32.0 - 2026-11-30

- **StencilCraft and FontCraft get icons.** BetterIcon now gives icons to StencilCraft, and to FontCraft where you installed it yourself, like the other apps. Eleven of OmegaDarling's packs draw StencilCraft, among them the glasswing butterfly of the nine animal styles, and Skewd also has its file icon art. Folder and ZIP imports and the pack editor take StencilCraft and FontCraft artwork too.
- **Apps ArtCraft adds later.** BetterIcon also reads the list of apps in ArtCraft Launcher's catalog, so an app ArtCraft adds gets icons from any pack with art named for it, such as `Paper Ink Craft.png`, without waiting for a BetterIcon update. A published pack's art for such an app arrives with **Refresh available icon packs**.
- **Veck leaves the pack list for now.** OmegaDarling's two Veck packs are no longer offered, in the list that comes with BetterIcon or in a refreshed one. A Veck pack you already downloaded stays in the picker.
- Personal packs keep their art for StencilCraft, FontCraft and the apps ArtCraft adds where BetterIcon 1.31.0 and earlier do not look, so those versions still open your library and leave that art out. A change to personal packs made in one of those versions drops that art from the library.
- macOS and Linux give icons to the same apps.

## 1.31.0 - 2026-11-30

- **Developer builds in the Launcher.** The Launcher and the tray's **Launch an ArtCraft app** menu now show the developer builds (nightly versions) that ArtCraft Launcher installs beside your stable apps, such as PhotoCraft Nightly. BetterIcon starts one with the separate settings ArtCraft Launcher keeps for it. The list follows what ArtCraft Launcher has installed each time the window or the tray menu opens.
- A developer build shows the applied pack's artwork for its app, with a small **dev** pill at the lower right of its icon. The pill is on by default. To hide it, right-click the tray icon and clear **Show dev tag on developer builds**. To keep developer builds out of the Launcher altogether, clear **Show developer builds in the Launcher** in the same menu.
- macOS and Linux show developer builds the same way, with the same pill, and the same item in the menu bar menu and the tray menu. On Linux, ArtCraft Launcher installs a developer build as a Flatpak or a system package where it can. Such a build's own menu entry gets the pill, and BetterIcon starts it as the launcher does, so it opens with the same settings from either place.
- macOS: BetterIcon no longer takes a developer build that is open or in the Dock for an app to give an icon to. An icon on it breaks the signature ArtCraft Launcher checks, so the launcher stopped opening that build. An icon an earlier version put on one is taken off when this version starts.
- The pack list that ships with BetterIcon now includes three new styles by OmegaDarling: **Skewd**, **Skewd on Squares** and **Veck**, each with app icons and matching document icons. Earlier versions list them after **Refresh available icon packs**.

## 1.30.1 - 2026-11-29

- Returning to an icon pack you have seen is immediate. BetterIcon keeps the artwork it has decoded, up to 64 MB, rather than reading every file again: on a test PC a 96-icon file type pack came back in about 60 ms instead of 1.9 seconds, and a 20-icon app pack in about 35 ms instead of 0.6 seconds. Choosing a pack also no longer redraws the Launcher or the other preview.
- The loading bar is drawn over the bottom of the window, so the page no longer moves when it appears, and it appears only when loading takes longer than 150 ms.
- Dragging the icon size slider no longer stalls the window when it passes 128, 256 or 512 pixels. The icons follow the slider at once, and sharper artwork is read, and the size saved, when you let go.
- Hover previews in the pack lists and the tray menu: a preview stored on this PC is prepared while the pointer rests on its row. Once one is showing, the next row's comes after 60 ms instead of 175, and a preview shown before appears at once, without the window blinking. A preview that has to be downloaded still waits the full pause.
- **Apply icons** and **Restore** no longer start a separate background step afterwards just to read the list of apps again, which took about 4 seconds.
- macOS and Linux get the same loading bar and faster hover previews. Arrow keys no longer redraw the whole Launcher, and Ctrl+scroll zoom saves the size once you stop scrolling. On Linux, returning to a pack takes about 15 ms instead of 50–75 ms, and choosing a pack updates only that pack. On the Mac, BetterIcon checks each downloaded WebP file once per session, and the search for apps after Apply runs in the background.

## 1.30.0 - 2026-11-24

- BetterIcon recognizes artwork for all 96 listed file extensions. All nine OmegaDarling file type packs now include 96 designs, including separate GLB, glTF, and OBJ art. Older packs still cover the extensions of their original file groups.
- Windows Explorer uses one icon per file class. BetterIcon uses the matching extension's artwork when a class opens just that extension.
- An app no longer appears twice in the Launcher when its installer puts a copy of its Start menu shortcut on the desktop. Shortcuts with the same name that open the same program with the same arguments share one entry in the Launcher and in the tray's launch menu, and the Start menu's shortcut is the one shown. A shortcut with another name or other arguments, such as "PhotoCraft with OpenFill", keeps its own entry. **Apply icons** and **Restore** still change every copy.
- Every button, box, field and menu item has a tooltip that says what it does: both tabs, the pack lists and their menus, the size controls, Apply and Restore, the tray menu, and the pack editor, hotkey and location dialogs.
- **Remove app pack** and **Remove file pack** ask, for a published pack downloaded to this PC, whether to **Clear local copy** or **Remove from list**. Clearing deletes the pack's downloaded files and keeps it in the list, marked **Download**, to download again when you choose it; a list that showed it moves to the original icons. Removing from the list deletes them too and hides the pack until **Restore built-in packs**. The applied app pack's copy can't be cleared, because BetterIcon puts icons back after app updates and gives new apps the pack from its files; it can still be hidden, keeping its files. A copy whose files another program has open stays; clear the pack again once they are closed. Personal packs and packs that aren't downloaded are removed as before.
- macOS and Linux get the same changes. On the Mac a Finder alias of a listed app shares that app's tile; on Linux a copy of a desktop entry on the Desktop shares the entry's tile.

## 1.29.1 - 2026-11-24

- Updating a pack fetches only the files that changed. Every file the earlier download already holds, and that still matches its published checksum, is taken from this PC; a damaged file is fetched again. Where this PC can't read WebP, an update of a pack whose PNG files are unchanged fetches nothing.
- Once the updated pack is in place, BetterIcon removes the pack's earlier download. Shortly after each start it also removes the copies that updates with earlier versions left behind. A copy that is in use stays until the pack's next download or the next start.
- Updating the pack you applied now shows its updated artwork in the Launcher at once. Shortcuts keep the earlier artwork until you choose **Apply icons**.
- macOS and Linux get the same update and clean-up. On Linux the scroll bars now take the colors of the chosen BetterIcon app icon and stay visible while a list or page is longer than its area.

## 1.29.0 - 2026-11-23

- Packs download about ten times smaller where this PC reads WebP. Most published icons now also come as a lighter WebP copy, at most 1024 pixels a side, and BetterIcon downloads one file per icon: the WebP where this PC reads WebP, otherwise the PNG. All 41 packs together are then about 42 MB in place of 413 MB, as Setup counts them.
- A PC reads WebP for this purpose through Windows' own decoder (the WebP Image Extensions), which the elevated pass for shared shortcuts can use too. Without it BetterIcon downloads the PNG files, as before.
- A WebP that turns out unreadable brings its PNG in the same download. If Windows' decoder goes away later, a pack downloaded as WebP is listed for download again and then fetches its PNG files.
- Setup's **Optional downloads** page shows the size this PC will actually download.
- Most packs downloaded with an earlier version show **Update available**. Updating one downloads it again: at its smaller size where this PC reads WebP, and as the same PNG files where it can't.
- The largest **Launcher icon size** follows the artwork, so a pack downloaded as WebP offers at most 1024 pixels.
- The parts of the window that Windows drew in its own light grays now take the colors of the chosen BetterIcon app icon: the pack lists' dropdown buttons, the size slider, check boxes, the loading bar, the borders of text boxes, lists and tables, a list's grid lines, a table's buttons, and every scroll bar. High contrast keeps Windows' own colors.

## 1.28.0 - 2026-11-20

- Manage Icons has two pickers side by side: **App icon pack** and **File type icon pack**. One refresh button updates both lists.
- File type packs now cover common formats that an ArtCraft app opens, such as PDF, PSD, Word and Excel files, as well as the ArtCraft project formats. A file type changes only when its ArtCraft app is the default app for it.
- A pack can draw one icon for a format or one icon for every file type an app opens. Komplett's five packs and the file type sets in Mike22's three packs appear in the file type list.
- **Apply file icons** and **Restore file icons** sit beside the app buttons and replace the File icons dialog.
- **Remove app pack** and **Remove file pack** each remove the pack chosen in their own list. **Restore all defaults** is now **Restore app defaults**.
- A listed file type given to an ArtCraft app through **Open with** takes the pack's icon too. One outside the list does only with a pack's `<App>-files` art.
- There is one installer. It carries the pack list and a preview of each pack, and a pack downloads when you choose it. The Bundled edition is retired.
- Once it has installed, Setup removes the folders of earlier BetterIcon versions, which could each hold every pack.
- After an upgrade from an edition that carried every pack, BetterIcon downloads the packs you had chosen again at the first start, so both pickers open as you left them. Without a connection it keeps your choices and tries again at the next start or pack refresh.
- A pack you downloaded before it gained file type icons is listed as a file type pack straight away, marked **Update available**. Choosing it there downloads the update.
- The file type list previews a pack's file icons. A pack with both kinds of artwork showed its app icons there.
- Packs are listed by author, then by name. ArtCraft Launcher leads the Launcher and each pack's icons.
- Personal packs accept WebP artwork and keep it as PNG.
- Packs may carry WebP artwork. It is preferred over a PNG of the same icon and needs Windows' WebP Image Extensions, or BetterIcon's own WebP support where Windows has none. Personal-pack WebP import now uses Windows' decoder, which keeps transparency that the previous decoder lost.
- A WebP icon that can't be read gives way to its PNG twin. Without one, the icon is left out and the status line names it with the reason. When the reason is that this PC can't read WebP, **Install WebP support** appears beside it and in the tray menu: a download of about 110-170 KB, checked against its published SHA-256, after which the icons load and apply without a restart. An import or a chosen icon whose WebP can't be read offers it too.
- Shared shortcuts read WebP through Windows' own decoder only: BetterIcon running as administrator never loads WebP support installed for one account. Without Windows' WebP Image Extensions, shared shortcuts use the PNG twin, as their review shows.
- Setup offers **Optional downloads** after it installs, each with its size: WebP support on a PC that can't read WebP, **All app icon packs** and **All file type icon packs**. BetterIcon downloads them once Setup has finished and offers again whatever did not arrive. A silent install downloads only what `/DOWNLOADS=` asks for.
- The size slider is now **Launcher icon size**. It sizes BetterIcon's own icons and leaves Windows icon sizes alone.
- Button rows in Manage Icons take two rows in a narrow window so every label stays complete.
- The app takes its colors from the BetterIcon app icon you choose. Slate Dark gives a dark slate window, Clay Light a light clay one. Text and buttons are adjusted to stay readable.
- Two new app icons, each in Dark and Light: **Grayscale** and **High contrast** (black and white).
- Clicking an app in the Launcher makes its icon slightly smaller and darker until you release the mouse button.
- The Launcher keeps the pack you last applied. Choosing a pack in Manage Icons previews it there, and the Launcher changes when you choose **Apply icons**.
- An app icon pack no longer supplies file icons by itself. File icons applied earlier stay in place and can still be restored.
- BetterIcon puts your icons back after an app update, repair or reinstall, and after an ArtCraft Launcher update. Your own shortcuts are fixed by themselves. Shared shortcuts are fixed by themselves where Windows grants administrator access without asking; everywhere else they are one click away, with one administrator approval.
- A shortcut that a newly installed app or an update adds gets the icon of the pack you applied last, with a backup, so **Restore app defaults** still returns it exactly. Shortcuts a person makes, apps you set back to their own icon one at a time, and apps the pack has no artwork for keep their own icon.
- **Apply icons** and **Restore app defaults** work after an app update instead of reporting a conflict. Restore returns the shortcut the update installed.
- BetterIcon opens at login, hidden in the tray. Turn this off with **Open at login** in the tray menu.
- File icons of an app installed for your account only come back after its update.
- Only administrators can change BetterIcon's shared backup folder, and Restore checks that a saved shortcut still starts the same program before writing it back.
- After **Restore app defaults** or restoring one app, a shortcut an update brings back keeps the app's own icon, also after an upgrade from 1.27. Taskbar pins change only through **Apply icons** and **Restore app defaults**, and a shortcut you make is never taken for one an update renamed.
- File icons of apps installed for all users, and of types given to an app through **Open with**, are left as you set them after Apply.
- Icons another account put into BetterIcon's shared folder before it was protected are moved aside and never used. The shared action always ends with a word on the status line, and a check that waits for a shortcut still being written waits longer each time.
- File types outside BetterIcon's list change on their own only when a pack's author names the art `FileTypes/<App>-files.<ext>`, such as `PhotoCraft-files.png`, and only where that app's own file class is their default and opens no listed type. The class changes as a whole, and the review lists all its file types, marked **(other file types)**. Art named for a format, such as Mike22's `PhotoCraft-PSD.png`, and Komplett's app icons never reach such a class. A type outside the list that shares its file class with a listed type changes with that class, under the list's rules, as before. Before this, a type given to an app through **Open with** that the list does not name took the pack's art for all of that app's files, whatever its name.
- Personal packs keep `<App>-files` art as an item of its own through import, edits, **Export ZIP** and a reimport.
- **Restore file icons** and the re-apply after app updates cover those classes. The re-apply puts the art back only while the class still qualifies: a class another program took over, one that now also opens a listed type, or one whose app was uninstalled is reported and left alone.
- The registry part of a file icon review takes about 0.4 s on the PC where it was measured. Before, every review after the first one in a session took about 3.4 s there, because listing every file type through Windows' merged view of the registry slows down after the first time. **Apply file icons** first prepares the pack's artwork, which took a further 1 to 2 s there; **Restore file icons** has no such step.
- App names in pack files and in shortcut names are read as the Mac and Linux apps read them: a no-break space or a dotted capital I no longer passes for a space or an i.
- A download Setup handed over that fails while the window shows the Launcher is told in a balloon, as it is while BetterIcon waits in the tray.

## 1.27.0 - 2026-11-19

- Open a launcher app with one click. Hovering or selecting with the keyboard lightens the icon artwork and preserves its transparent edges.

## 1.26.4 - 2026-11-19

- Smooth clipped SVG artwork in the launcher, pack previews, and generated Windows icons.

## 1.26.3 - 2026-11-19

- BetterIcon checks for icon pack changes at startup and about every 30 minutes while running. A dot on the refresh button signals new or updated packs. Click Refresh to see the changes, then select any pack you want to download.

## 1.26.2 - 2026-11-19

- Refresh available icon packs from the repeat-arrow button beside the pack picker in Manage Icons.

## 1.26.1 - 2026-11-19

- The eight Modern Flat variants are now one pack with 13 app icons, including the Wand for EffectCraft and the Knob for SoundCraft.
- Saved pack selections move to Modern Flat on upgrade. A matching download works offline. An older cached design shows **Update available** until you select the pack.

## 1.26.0 - 2026-11-18

- Choose **Refresh available icon packs** from the tray menu to find newly published packs and artwork updates. The app keeps the refreshed list available offline.
- Both editions start with 39 packs covering 543 app icons. Select a pack to download its artwork or update an existing copy.

## 1.25.0 - 2026-11-18

- Hover over a pack in either dropdown or the tray pack menu to preview up to three icons. ArtCraft Launcher appears first when the pack includes it.
- The on-demand edition fetches the hovered pack's small WebP and caches it for offline use. The preview appears after decoding and disappears when the pointer leaves. Selecting a pack remains a separate click or Enter action.

## 1.24.0 - 2026-11-18

- Choose between a full installer with all 15 packs and a smaller on-demand installer. Download a pack once to reuse it offline in either picker.
- Click a pack or highlight it and press Enter to start its download. Both pickers and the tray menu label packs **Download**, **Downloaded**, or **Included**.
- The bottom progress bar names the pack and shows when BetterIcon is downloading its artwork or loading local previews.
- Choose separate packs for app shortcuts and ArtCraft project files. Preview and restore Explorer icons for native formats such as `.pcraft` and `.scraft`.
- Import, edit, and share packs containing app icons, project-file icons, or both.

## 1.23.1 - 2026-11-18

- Clicking the tray icon opens the tab with the larger saved window area. The global keyboard shortcut always opens Launcher. Equal sizes open Launcher.

## 1.23.0 - 2026-11-18

- Resize Launcher and Manage Icons independently. Each tab remembers its window size after restarting. Launcher can shrink to 300 × 240 pixels.
- Switching tabs expands or shrinks the window around the divider between the two tabs.

## 1.22.0 - 2026-11-18

- Show the current launcher shortcut at the lower left of the Launcher tab. Click it to change or disable the shortcut.
- Open the BetterIcon GitHub project from the version text on Manage Icons.

## 1.21.0 - 2026-11-17

- Include matching personal taskbar shortcuts in the Current user Apply and Restore review. Changing a pack updates those pins in place and preserves their original backups.
- Show applied artwork on matching running ArtCraft windows while BetterIcon is in the tray, including windows opened after the pack was applied.

## 1.20.0 - 2026-11-17

- Add an offline per-user Setup EXE with Start-menu and optional desktop shortcuts, normal Windows uninstall registration, and upgrades that retain settings, personal packs, cached shortcut icons, and backups.
- Wait for a graceful launcher shutdown before install or uninstall; refuse to continue while it is busy or has an open modal dialog. Never force-terminate the app.
- Suppress Windows' transient outer frame repaint during activation while retaining 32-pixel rounded corners and native edge/corner resizing.
- Include local build and isolated install, upgrade, uninstall, and shutdown validation scripts.

## 1.19.3 - 2026-11-17

- Give the icon-pack dropdown a consistent theme-colored outline, including on the white Light-mode background.

## 1.19.2 - 2026-11-17

- Smooth the dark-mode moon glyph with an antialiased crescent while preserving its transparent background and theme color.

## 1.19.1 - 2026-11-17

- Open the launcher without selecting an app automatically. Preserve explicit selections during resizing and select the first matching result when typing to filter.

## 1.19.0 - 2026-11-17

- Center the icon-size slider track with its label, value, and Reset button.
- Type an exact pixel size in the value field. Enter or leaving the field applies it to both grids; Escape cancels. Keep slider, wheel zoom, Reset, artwork-based limits and saved preferences synchronized.
- Use the active HyGel artwork in operational test fixtures, preserving legacy preference migration coverage.

## 1.18.3 - 2026-11-17

- Keep the divider between Launcher and Manage Icons straight, round only their two outer upper corners, and dim the inactive tab label. Retain the continuous window surface, keyboard focus cues, high-contrast colors, and resizing.

## 1.18.2 - 2026-11-17

- Match the approved mockup with 32-pixel rounded upper tab corners and square lower joins. Keep the tab/page outlines removed, native tab navigation, keyboard focus cues, and window resizing.
- Match the popup's resize margin to its page surface so rectangular content no longer interrupts the top or bottom window curves. Keep dialog palettes and high-contrast behavior unchanged.

## 1.18.1 - 2026-11-17

- Remove the light native outlines around the main popup and tab pages. Paint the tab strip in the selected app theme while retaining native tab navigation, accessibility, 32-pixel corners, and edge/corner resizing.
- Preserve system border behavior in Windows high contrast mode.

## 1.18.0 - 2026-11-17

- Replace Settings with the cleaner Manage Icons layout: pack selection, direct Import/New pack/Remove pack actions, a growing preview grid, app-name and size controls, and Apply/Restore.
- Give extra window height to the pack preview while retaining at least one complete icon row. Keep scrolling available when large artwork or a small screen cannot fit the controls and preview together.
- Move BetterIcon's own icon control to the bottom right. Open an upward image-and-name menu with all 16 Dark/Light variants and Match app theme; update the tray and window icons immediately and remember the selection.
- Replace the appearance dropdown with one button that cycles Dark, Light, and System. Preserve live system-theme updates, automatic icon pairing, and high contrast colors.
- Move hotkey configuration to Change hotkey in the tray menu. Keep Customize, Edit pack, Export ZIP, and Restore built-in packs under the tray's Pack actions menu and the pack selector's right-click menu. Refresh and Exit remain available from the tray.
- Retain native icon rendering, 32-pixel rounded corners, edge/corner resizing, themed loading states, and per-operation shortcut review and restoration.

## 1.17.0 - 2026-11-17

- Remove the persistent shortcut-location dropdown from Settings. Ask Current user or All users each time Apply or Restore is invoked, including one-app context actions and the tray restore command.
- Explain that All users requires administrator privileges before previewing or confirming a write. Retain exact shortcut review, backups, restoration checks and elevation only for shared writes.
- Canceling the choice leaves preferences and shortcuts unchanged. Preserve older scope preferences for compatibility without using them to choose an operation's locations.

## 1.16.0 - 2026-11-17

- Apply the selected 32-pixel rounded outline to the main popup and update it as the window resizes.
- Preserve native edge and curved-corner resizing, including corners covered by child controls, minimum-size tracking and the hidden title bar.
- Support SVG artwork in bundled and personal packs, folder/ZIP imports, custom assignments and per-app icon pickers. Prefer SVG over matching ICO/PNG files, retain vectors in shared ZIPs, render previews at the selected size, and convert vectors locally into Windows shortcut ICOs.
- Bundle a pinned SVG.NET renderer and its license notices inside the executable; packaged SVG use works offline.
- Preserve translucent icon edges through direct native DIB uploads at every size, with explicit Common Controls v6 activation. Remove the managed image-list and HICON conversions that caused pale or dark outlines.
- Keep native appearance pickers within their Settings row at scaled display DPI.

## 1.15.1 - 2026-11-16

- Keep Launcher and Settings grid backgrounds, labels and artwork in the selected Dark, Light or System theme while saving or loading.
- Pause grid input without using Windows' native disabled colors. Resume normal mouse, keyboard, context-menu and wheel interactions when the operation finishes.
- Preserve saved Windows pack IDs after the upstream OmegaDarling directory rename, accept the new public path as an alias, and retain public directory names in Windows ZIPs.

## 1.15.0 - 2026-11-16

- Remove the redundant Restore one app section from Settings; keep individual restoration in either icon grid's right-click menu.
- Add Choose icon to that menu. Pick PNG or ICO artwork, update both grids, and save the assignment in a personal pack. Built-ins get a custom copy; personal packs retain their name, author, and other assignments.
- Keep artwork edits separate from reviewed Windows shortcut application, with loading feedback and image validation.

## 1.14.2 - 2026-11-16

- Restore resizing from all four edges and corners while keeping the main popup's title bar and window buttons hidden.
- Keep native minimum-size tracking and a narrow resize margin clear of child controls; update tab widths after resizing finishes.

## 1.14.1 - 2026-11-16

- Remove the main popup's title bar, frame, and window buttons so Launcher and Settings begin at the top of the window.
- Retain tray/hotkey positioning, Escape and focus-loss dismissal, and explicit Exit/Stop controls.

## 1.14.0 - 2026-11-16

- Add Show app names in Settings > Launcher. Turn it off for tighter icon-only grids in Launcher and the Settings preview.
- Retain full hover/accessibility names, typing, keyboard selection, and per-app context actions. Remember the choice across restarts, native handle recreation and pack changes, with names on by default.

## 1.13.0 - 2026-11-16

- Show the current operation and an animated loading bar below both tabs while BetterIcon is busy.
- Load selected-pack artwork in the background so the popup can keep painting. Retain old previews until the new artwork is prepared, update both grids together, and save the selection after success.
- Disable conflicting actions while loading, prevent overlapping pack changes, and restore the last successful selection if preparation fails.

## 1.12.1 - 2026-11-16

- Add a per-user Start menu shortcut creator. Launch the native app directly with its own icon, reopen an existing tray instance, and support normal Windows pinning.
- Refresh the managed shortcut on subsequent launches from the same source folder. Explicit creation can repair it after moving the folder; preserve unrelated shortcuts.

## 1.12.0 - 2026-11-16

- Add System, Dark, and Light appearance across the launcher, Settings, menus, and dialogs, with live Windows app-theme updates and high contrast colors.
- Use OmegaDarling's approved Sage Dark artwork as the executable icon and embed all 16 approved app icons.
- Use the dedicated 32px artwork for 16/24/32-pixel frames and tray rendering, retaining the larger originals for larger frames and previews.
- Add eight app icon colors and automatic or pinned Dark/Light variants in Settings > Appearance. Update window/tray artwork immediately and remember the choices without changing ArtCraft packs or shortcuts.

## 1.11.1 - 2026-11-16

- Show an app's executable icon when its shortcut has no explicit icon path, fixing ArtCraft Launcher displaying BetterIcon's fallback artwork.
- Allow Restore ArtCraft default to select an already-default icon without a backup or shortcut rewrite, with clear status feedback in Launcher and Settings.
- Recognize ArtCraft Launcher consistently in personal packs, imports, shortcut plans, and selective restore. Preserve the normal reviewed backup restoration for custom launcher icons.

## 1.11.0 - 2026-11-16

- Replace the 128-pixel display ceiling with a range based on available artwork, including the bundled 1024–1254-pixel PNGs and larger custom PNGs.
- Use full-size native image lists above 256 pixels while retaining grid labels, keyboard selection, scrolling, filtering, and right-click restoration.
- Grow preview caches as needed when zooming, reuse them for nearby slider/wheel steps, and retain larger saved sizes across restarts.
- Include original PNGs alongside shortcut ICOs in the Windows ZIP. Prefer the larger preview when customizing a built-in pack.

## 1.10.0 - 2026-11-16

- Right-click an icon in Launcher or the Settings preview to restore that app's ArtCraft default through the existing review and backup workflow.
- Target the clicked launch shortcut's locations independently of the Settings selection. Preview icons use the selected Settings locations; unavailable backups disable the action.
- Support Shift+F10 and the keyboard menu key, keep the popup open while its icon menu is in use, and prevent menu keys from changing the launcher filter.

## 1.9.0 - 2026-11-16

- Put ArtCraft default first in the pack menu, with original installed-app icons and a reviewed restore-all action. Keep this option available independently of hidden or personal packs.
- Add Restore one app in Settings, limited to the chosen shortcut locations. Preserve other apps, backups, later shortcut edits, and launch metadata.
- Remember successfully restored individual icons in the Launcher; a later successful pack application replaces only affected defaults.
- Decode native EXE/DLL icon resources and compressed ICO frames through the Windows Shell so original icon previews render correctly.

## 1.8.0 - 2026-11-16

- Organize Settings into Icon pack, Launcher, and Windows shortcuts sections with consistent spacing and automatically sized rows.
- Replace the crowded pack toolbar with Import, New pack, and Pack actions. Retain all pack operations, with unavailable actions disabled.
- Scroll the settings content vertically as needed and keep status and footer buttons in separate rows. Open pack menus retain focus and cannot trigger launcher filtering.

## 1.7.0 - 2026-11-16

- Arrange launcher icons in a compact grid with centered app names underneath, retaining native selection, keyboard navigation, filtering, and launch behavior.
- Make the icon-size slider update both the Launcher and the Settings pack preview, including saved-size startup and Reset.
- Add Ctrl+mouse wheel resizing in the Launcher, with 8-pixel steps, support for fine-resolution wheels, and the same saved size and limits as the slider.
- Cache Settings artwork at full preview resolution for smooth resizing and keep room for a complete icon/name row at large sizes.

## 1.6.0 - 2026-11-16

- Add a 24–128 pixel Launcher icon-size slider in Settings, with a live size label and Reset to the compact 48-pixel default.
- Resize artwork and tiles together, preserving the active filter and selected app. Cache source thumbnails so dragging does not reread icon files.
- Save the size per user across restarts, preserving theme, scope, and hotkey preferences. Keep pack previews and installed shortcut icons unchanged.

## 1.5.0 - 2026-11-16

- Export personal icon packs as ZIPs containing portable name/author metadata and original PNG/ICO artwork. Import keeps those details across machines and ZIP renames; existing image-only packs still work.
- Add an editable public author field to the pack editor. Credit OmegaDarling for the seven remaining themes in the legacy Craft-Icons-Zach folder while retaining stable theme IDs.
- Give the selected tab a solid blue background and bold white label, with a darker unselected tab and Windows high-contrast support.
- Retire Oil Slick: remove its 19 icons and overview sheet from current repository artwork. The bundled catalog and Windows ZIP now contain 13 themes and 218 icons.

## 1.4.0 - 2026-11-16

- Separate the popup into Launcher and Settings tabs. Keep Launcher limited to app icons and names, with direct typing, arrow navigation, and Enter to launch.
- Manage packs in Settings: import a theme folder or ZIP, create a custom pack, copy a built-in pack, edit personal artwork, remove packs, and restore hidden built-ins.
- Store personal artwork locally in immutable revisions. Removing a pack preserves already-applied icons and prior previews; original repository artwork stays unchanged.
- Keep icon previews, shortcut scope, apply/restore, hotkey configuration, refresh, and exit controls together in Settings. Apply personal packs through the existing preview and shortcut-preservation workflow.

## 1.3.0 - 2026-11-16

- Type directly in the popup to filter by app-name prefix, with automatic result selection, arrow navigation, and Enter to launch.
- Replace the search field and launch button with a compact filter hint. Refresh remains in the tray menu.
- Backspace edits; Ctrl+Backspace or Escape clears the filter. Escape with no filter closes the popup; reopening shows all apps. Reuse loaded artwork while filtering and preserve dropdown/dialog keyboard behavior.

## 1.2.0 - 2026-11-16

- Open the popup from any app with Ctrl+Alt+Shift+A, centered on the mouse cursor and clamped to the selected monitor's working area.
- Add Settings in the popup and tray menu to customize or disable the system-wide hotkey, with persistent preferences and immediate updates.
- Report shortcut conflicts without losing the previous binding; release registrations when disabled or exiting. Preserve tray-click positioning and the compact app grid.

## 1.1.1 - 2026-11-16

- Fit more apps in the default tray popup with three columns, 48-pixel icons, and tighter tile spacing.
- Remove the repeated shared/my-shortcut labels. Keep the app name visible and the shortcut path in its tooltip.

## 1.1.0 - 2026-11-16

- Add a native Windows tray launcher for installed ArtCraft apps, with a searchable app list, theme previews, review-before-apply, and original-icon restoration.
- Open the popup above the clicked tray icon, close it on a second click or Escape, and dismiss it on focus loss. Keep placement inside the selected monitor's working area.
- Preserve one running launcher per user, reopen it on a second launch, and provide Exit and Stop-Tray.cmd controls.
- Discover apps through existing Desktop/Start-menu shortcuts, including MSI shortcuts, custom launchers, and ArtCraft Launcher.
- Support the maintainer's Windows/ directory layout and all 14 current themes. Convert PNG artwork locally into seven-size Windows ICOs without editing shared source artwork.
- Build the native executable and a ZIP with 237 ICO assets entirely locally. Add JSON bridge integration tests and native popup event/placement tests.

## 1.0.0 - 2026-11-15

- Add PowerShell install/restore scripts and double-click CMD launchers alongside the existing Linux scripts.
- Reuse the eight existing ICO themes; identify PNG-only themes as requiring conversion.
- Support separate current-user and all-users scopes, explicit folder selection, preview, and confirmation.
- Preserve shortcut launch settings, MSI advertisement, and application property data while applying icons.
- Keep original shortcut backups, stable icon copies, integrity checks, operation locking, and recovery journaling.
- Preserve later user edits and report conflicts or partial failures.
- Add local integration tests, Windows documentation, and a local ZIP packaging script.
