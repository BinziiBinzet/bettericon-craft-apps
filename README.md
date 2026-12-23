# BetterIcon for ArtCraft

Launch your installed ArtCraft apps from the Windows or Linux system tray or the macOS menu bar. Give your apps and their files different looks with independent icon packs.

**[Download BetterIcon for Windows, macOS, or Linux](https://github.com/BinziiBinzet/bettericon-craft-apps/releases/latest)** · **[BetterIcon Help](docs/HELP.md)**

The features below are from **BetterIcon 1.41.0**, and the screenshots from 1.30.0. To make your own icons, read the [Community Guide (PDF)](docs/community/making-icons-for-artcraft.pdf) and try the [Daybreak starter pack](docs/community/daybreak-starter-pack.zip?raw=true).

## BetterIcon in action

### Pick separate app and file type icons

Open **Manage Icons** and choose an **App icon pack** and a **File type icon pack**. The two previews sit side by side. Choose **Apply icons…** or **Apply file icons…** to review and apply the artwork. Use **Restore app defaults…** and **Restore file icons…** to undo either change independently. On Windows, **Everywhere** applies or restores your own shortcuts and the ones every account shares in one step, with one request for administrator access. Rest the pointer on any button, list, or menu item to see what it does.

<img src="docs/screenshots/1.30.0/manage-icons-windows.png" width="900" alt="BetterIcon on Windows showing OmegaDarling’s colorful Irridiant app icons next to Komplett’s translucent document icons.">

*Windows Manage Icons with Irridiant by OmegaDarling and Transparent-hell by Komplett.*

### Customize the icons for your files

BetterIcon 1.41.0 recognizes **104 file extensions, each with its own optional design**, from native ArtCraft projects to common formats. A pack can give GLB, glTF, and OBJ models separate icons, or use one design for a group of related formats, as packs made for earlier versions do. Pack authors can also provide artwork for unlisted types that open by default in an ArtCraft app. The source catalog adds four LoopCraft formats for song projects, mixer states, channel states and scripts. Applying icons keeps your default apps in place.

- **Windows** applies one icon per file class in File Explorer. Formats that an app registers together, such as the images PhotoCraft opens, change as a group. A class that opens just one listed extension uses that extension’s design. An ArtCraft app’s class qualifies for catch-all artwork when it is the default for at least one unlisted extension and no listed extension. If the class also opens a listed type by default, that type’s icon rules apply to the whole class.
- **Linux** applies icons per MIME type for your account. Artwork for other file types applies to eligible MIME types that no listed extension uses. BetterIcon removes the icon when the default opener moves away from the ArtCraft app and brings it back if the app becomes the default again. Press **F5** to refresh an open GNOME Files window. File managers may still show content thumbnails.
- **macOS** applies custom Finder icons to the files you select or to matching files in folders you choose to keep up to date. BetterIcon checks new and changed files while it runs and catches up at the next launch. For unlisted types, BetterIcon uses each file’s opener, including its **Open with** setting in Get Info. Listed types can use their pack artwork with any opener. **Restore file icons…** covers these icons too. Restoring a folder also stops watching it.

On Windows and Linux, listed common formats such as PDF generally qualify when an ArtCraft app is the default opener. Review the affected types before applying.

<img src="docs/screenshots/1.30.0/file-type-picker-linux.png" width="800" alt="BetterIcon on Linux with the file type picker open and a hover preview showing DXF, PPT, and DCraft file icons from Mike22 Light.">

*Linux preview of the Light edition of Mike22’s CraftApps AIO November file type pack.*

### Preview packs before downloading

Hover over a published app pack to see its full icon set in a 240 × 240 preview in Manage Icons. The file type picker shows sample file icons. **Download**, **Downloaded**, and **Update available** show the status of each pack. Select a pack to download or update its artwork. Click the refresh button beside the pickers to check for catalog changes. The installer includes the catalog and its hover previews. **Remove app pack** and **Remove file pack** ask whether to clear a downloaded pack’s files, keeping it in the list to download again, or to remove the pack from the list. On Windows, a downloaded pack that has left the pack list is marked **No longer offered** and can be removed.

### Launch apps with one click

Open **Launcher** from the tray or menu bar, or use the configurable keyboard shortcut. Click an app to open it, or type the start of its name and press **Enter** or **Return**. Each app appears once, even when its installer adds a copy of its shortcut to the desktop. Developer builds (nightly versions) that ArtCraft Launcher installs appear beside your stable apps with a small **dev** tag and start with the settings ArtCraft Launcher keeps for them. **Settings** can hide the tag or keep developer builds out of Launcher. The icon brightens when you hover over it or select it with the keyboard. Launcher shows the last applied app pack, with ArtCraft Launcher first when installed. The two tabs remember their window sizes separately. You can also change icon size, show or hide app names, and choose BetterIcon’s own icon and light or dark appearance. Click the gear at the lower right of either tab, or choose **Settings…** in the tray or menu bar menu, for the Launcher shortcut, opening at login, refreshing your apps and icon packs, and more. Hold **Ctrl** (Control or Command on a Mac) and turn the wheel over the Launcher or anywhere in Manage Icons to change the icon size.

**Hide and arrange.** Right-click an app in the Launcher and choose **Hide from Launcher** to take it off the Launcher and the launch list of the tray or menu bar menu. Its icons and shortcuts stay as they are. The eye beside the gear shows the hidden apps faintly at their places; a hidden app still opens from its faint tile, and you right-click one and choose **Show in Launcher** to bring it back. Drag an app to put the apps in your own order; a bar shows where it will go. **Settings** has **Reset** under **Launcher**, which returns the apps to the usual order. An app you install later goes after the ones you arranged.

**Other apps.** BetterIcon changes only ArtCraft apps until you turn on **Customize icons beyond ArtCraft?** in Settings. Then **Add app…** under **Beyond ArtCraft**, or in the menu of the Launcher's empty space, adds any app of yours, also one you point to by its program file: it gets a tile in the Launcher, an icon of its own from **Choose icon…** or from a pack that has one, and an icon for the files it opens. **Remove from BetterIcon…** gives the app its own icons back and uninstalls nothing. A pack carries such artwork in a `Beyond` folder. While the switch is on, the app pack list also has the [expanded packs](#expanded-packs), with icons for 90 other apps each. The [guide](docs/HELP.md#add-other-apps) has the steps.

<img src="docs/screenshots/1.30.0/launcher-macos.png" width="600" alt="BetterIcon’s macOS Launcher in light appearance showing 19 installed apps with OmegaDarling’s Cardboard artwork.">

*macOS Launcher with Cardboard by OmegaDarling.*

### Keep your app icons after updates

BetterIcon puts your icons back when an ArtCraft app or ArtCraft Launcher update replaces them. New ArtCraft apps also get your applied pack automatically. BetterIcon gives icons to ArtCraft’s apps, ArtCraft Launcher, StencilCraft, and FontCraft, and reads the list of apps in ArtCraft Launcher’s catalog, so an app ArtCraft adds later gets icons from any pack with art named for it, without waiting for a BetterIcon update. On Windows this covers shortcuts created by the app’s installer, on macOS it covers locations included in your last **Apply icons…**, and on Linux it covers new app menu entries.

## How to Run

Each platform has one installer. BetterIcon downloads pack artwork as you choose it and keeps the downloaded packs available offline. [GitHub Releases](https://github.com/BinziiBinzet/bettericon-craft-apps/releases)

Windows Setup’s **Optional downloads** page lets you request all app icon packs, all file type icon packs, or both. It also offers **WebP support** on PCs that need it. BetterIcon downloads your selections in the background after Setup. On a new macOS or Linux installation, BetterIcon offers the two pack collections once at first launch. **Not now** leaves the packs available for individual download.

### Linux

- Extract the graphical Linux package and run `./install.sh` to add **BetterIcon for ArtCraft** to Applications and the system tray. It starts in the tray when you log in. [Linux guide](Linux/README.md)
- The original terminal installer, `Linux/install.sh`, reports which apps it finds and backs up their desktop entries. Run `Linux/uninstall.sh` to restore them.

### Windows

- Run Windows Setup to add BetterIcon and its Start menu shortcut. Click the tray icon to open or close the popup. A source checkout also includes `Windows/Start-Tray.cmd`.
- BetterIcon fixes shared shortcuts automatically after updates when Windows grants administrator access without a prompt. Otherwise, choose **Apply your icons to shared shortcuts…** in **Manage Icons** or the tray menu to approve the repair once.
- The installed app starts hidden in the tray at login by default. Turn it off with **Open at login** in BetterIcon's **Settings** or in Windows **Settings > Apps > Startup**. The command-line installers remain available as `Windows/Install-Windows.cmd` and `Windows/Restore-Windows.cmd`. [Windows guide](Windows/WINDOWS.md)

<img src="docs/screenshots/1.30.0/optional-downloads-windows.png" width="800" alt="Windows Setup showing optional downloads with separate unchecked choices for 10 app icon packs and 8 file type icon packs.">

*This PC was missing 10 app packs and 8 file type packs. Setup counts the packs still to download.*

### macOS

- Open the disk image, drag **BetterIcon** into Applications, then open it. On macOS 13 and later, BetterIcon starts in the menu bar at login by default. Turn it off or on with **Open at login** in BetterIcon's **Settings**, or manage it in **System Settings > General > Login Items & Extensions** (**Login Items** on macOS 13 and 14).
- In **Manage Icons**, choose an app icon pack and click **Apply icons…**. Review the application paths before applying. If macOS blocks an icon change, enable BetterIcon under **System Settings > Privacy & Security > App Management**, then quit and reopen it. **Restore app defaults…** restores the original app icons. Choose a file type pack beside the app pack to change file icons. [Mac guide](macOS/README.md)

## Make an icon pack

The **BetterIcon Community Guide** covers small-icon design, artwork names, WebP, app-level file artwork, ZIP packaging, and testing. It maps the 96 listed extensions to the 37 group designs that packs made for earlier versions use. [Read the Community Guide PDF](docs/community/making-icons-for-artcraft.pdf)

Try a working example with a PhotoCraft app icon and a matching project-file icon. In **Manage Icons**, choose **Import…** and pick the ZIP. [Download the Daybreak starter pack](docs/community/daybreak-starter-pack.zip?raw=true)

### Name your artwork

Put app icons at the top level, named for the app, such as `PhotoCraft.png`, `StencilCraft.png`, or `ArtCraft Launcher.png`, and document icons in `FileTypes/`, named for their extension, such as `FileTypes/pcraft.png` or `FileTypes/glb.png`. A group’s artwork key still covers the whole group. For example, `FileTypes/obj.png` covers `.fbx`, `.gltf`, and the OBJ group’s other extensions that have no design of their own, so an “OBJ” badge drawn into it appears on FBX files too. A mesh or 3D model symbol works across the group. On Windows, a file class that opens several listed extensions shows one design for all of them.

To supply a catch-all, add `FileTypes/TextureCraft-files.png`. It fills in TextureCraft’s listed formats that have no design of their own or from their group, and covers eligible unlisted types that open in TextureCraft by default. The same rule works for other apps. On a Mac where VectorCraft opens `.afdesign`, a selected `.afdesign` file can use `FileTypes/VectorCraft-files.png`.

Use the original `<App>-files` name for every artwork format you supply. BetterIcon accepts one ASCII space, underscore, period, or hyphen before `files`. Capitalization is flexible. A legacy filename such as `FileTypes/PhotoCraft-PSD.png` supplies artwork only under the listed-format rules. Exporting and reimporting a personal pack preserves its catch-all.

### Choose an image format

Artwork may be PNG, WebP, SVG, or ICO. Name WebP files like PNG files, for example `PhotoCraft.webp`, `FileTypes/pcraft.webp`, or `FileTypes/TextureCraft-files.webp`. BetterIcon 1.28.0 and later prefer WebP when a pack has both WebP and PNG for the same icon. Keep the matching PNG for earlier versions. WebP artwork must be still, at most 4,096 pixels per side, and no larger than 16 MB. Use lossless WebP for transparency, keep previews and source sheets outside the pack folder, and supply only one image per icon in each format.

BetterIcon falls back to a matching PNG when a WebP cannot be used. If there’s no usable artwork, the status line reports the skipped icon and why. On macOS, a damaged WebP with an intact header can appear blank if the system decoder accepts it. Personal imports store WebP artwork as PNG for sharing. On Windows, **Install WebP support** is available in BetterIcon's **Settings** when needed. Applying icons for all users uses Windows’ own WebP decoder or the matching PNG.

Export personal packs as ZIPs to share them, or submit your artwork in a pull request with creator credits and any relevant source links.

## Community icon packs

**Skewd by OmegaDarling** gives ArtCraft apps the look of physical tools, from a calendar envelope for MailCraft to a weeding hook for StencilCraft. It includes 24 app icons and 22 matching catch-all document icons. LoopCraft uses violet drum pads and SoundCraft uses a cyan waveform editor. In BetterIcon 1.30.1 and later, refresh the catalog in **Manage Icons** to find the app and file type packs. BetterIcon 1.32.0 and later apply the FontCraft and StencilCraft app icons and the StencilCraft file type icon. Earlier versions can use those PNGs from the ZIPs manually. [Preview Skewd](Craft-Icons-OmegaDarling/Skewd.png) · [App icon ZIP](Craft-Icons-OmegaDarling/Skewd/Skewd.zip?raw=1) · [File type ZIP](Craft-Icons-OmegaDarling/Skewd_filetypes/Skewd_filetypes.zip?raw=1)

**Skewd on Squares** pairs 24 physical tools and objects with smaller, app-tinted satin ceramic tiles. The objects extend past the tile edges. Choose Skewd on Squares in the app picker and Skewd in the file type picker for the matching catch-all files. [Preview the apps](Craft-Icons-OmegaDarling/Skewd%20on%20Squares.png) · [App icon ZIP](Craft-Icons-OmegaDarling/Skewd%20on%20Squares/Skewd%20on%20Squares.zip?raw=1) · [Skewd file type ZIP](Craft-Icons-OmegaDarling/Skewd_filetypes/Skewd_filetypes.zip?raw=1)

**Skewd on Circles** puts the same 24 objects on satin circles that are 25% wider than the square tiles. Refresh the catalog in **Manage Icons** to find it in the app icon pack picker. [Preview the apps](Craft-Icons-OmegaDarling/Skewd%20on%20Circles.png) · [App icon ZIP](Craft-Icons-OmegaDarling/Skewd%20on%20Circles/Skewd%20on%20Circles.zip?raw=1)

**DomiSkew by OmegaDarling** redraws Skewd’s tools with broader shapes and larger details for 32-pixel shortcuts. The two packs have 24 app icons and 22 catch-all document icons that match Skewd’s coverage. Refresh the catalog in **Manage Icons** to find DomiSkew in both pickers. [App preview](Craft-Icons-OmegaDarling/DomiSkew.png) · [App icon ZIP](Craft-Icons-OmegaDarling/DomiSkew/DomiSkew.zip?raw=1) · [File type preview](Craft-Icons-OmegaDarling/DomiSkew_filetypes/Preview.png) · [File type ZIP](Craft-Icons-OmegaDarling/DomiSkew_filetypes/DomiSkew_filetypes.zip?raw=1)

OmegaDarling’s nine animal styles each include 24 app icons and 104 file extensions, plus a NoteCraft Markdown alternate. NoteCraft uses a koala, LoopCraft a woodpecker, StencilCraft a glasswing butterfly, and FontCraft a platypus. BetterIcon 1.32.0 and later apply the glasswing with the pack. The ZIPs include full-size PNGs for manual use. Most community icons also come as a lighter WebP copy, at most 1,024 pixels per side. BetterIcon 1.29.0 and later download the WebP where the computer can read it and the PNG otherwise. [Browse and download OmegaDarling’s packs](Craft-Icons-OmegaDarling/)

Existing `Craft-Icons-Zach` theme IDs remain compatible.

#### Expanded packs

Thirteen of OmegaDarling’s styles also come as an expanded pack: Cardboard, DomiSkew, Edgework, Foldmark, HyGel, Ink, Irridiant, KnivesAndFeathers, NegativeSpace, Pop, Skewd, Skewd on Circles and Skewd on Squares. Each has the style’s 24 ArtCraft icons and 90 more for other apps, such as Blender, Discord, Firefox and Notion. BetterIcon lists them in the app icon pack picker while **Customize icons beyond ArtCraft?** is on in **Settings**, and gives icons only to the apps you add there. Each one downloads when you choose it: 3 to 21 MB, or up to 134 MB on a computer that can’t read WebP. [Browse the artwork](Expanded-Icons-OmegaDarling/).

#### Community collections

In **Manage Icons**, choose **Refresh available icon packs** to see the latest packs. Hover over a pack to preview its icons. The 62 new packs include 25 Icon Lab combinations and 23 Themify palettes. Each new pack covers at least six apps.

| Creator | Collection |
| --- | --- |
| 𝕸𝖆𝖎𝖓𝖘 | [Five styles](Craft-Icons-Mains/) |
| kristofp | [Engraved Animals](Craft-Icons-kristofp/) |
| circleb | [Existing icons and Origami Animals](Craft-Icons-circleb/) |
| 4NovemberKilo | [Mascots](Craft-Icons-4NovemberKilo/) |
| kOdeNeRA | [Minimal Symbols](Craft-Icons-kOdeNeRA/) |
| หมาแดนซ์ | [Mascots](Craft-Icons-%E0%B8%AB%E0%B8%A1%E0%B8%B2%E0%B9%81%E0%B8%94%E0%B8%99%E0%B8%8B%E0%B9%8C/) |
| Devil Blanky | [Mascots and Cat Variant](Craft-Icons-Devil%20Blanky/) |
| VimiummuimiV | [Modern Flat](Craft-Icons-VimiummuimiV/) |
| Cryogenn | [ArtCraft iconPackage](Craft-Icons-Cryogenn/) |
| Mike22 | [CraftApps AIO November](Craft-Icons-Mike22/) |
| Pøziel | [Outline and Solid, eight app packs](Craft-Icons-P%C3%B8ziel/) |
| Komplett | [Five file type icon packs](Craft-Icons-Komplett/) |
| Aliasfoxkde | [WebOS](Craft-Icons-Aliasfoxkde/) |
| Antoine Baudrimont | [Monochrome Icons](Craft-Icons-Antoine%20Baudrimont/) |
| Gatlin Nicholson | [GlassGloss](Craft-Icons-Gatlin%20Nicholson/) |
| kgagne | [limDE](Craft-Icons-kgagne/) |
| kusaida | [Adwair](Craft-Icons-kusaida/) |
| P3DROVFX | [ii icon pack](Craft-Icons-P3DROVFX/) |
| SylEleuth | [Gruvbox Plus Dark](Craft-Icons-SylEleuth/) |
| Syvixor | [Skills Icons](Craft-Icons-Syvixor/) |
| tijptjik | [Rose Punk](Craft-Icons-tijptjik/) |
| tomtwentysix | [Craft Adwaita](Craft-Icons-tomtwentysix/) |
| Mibea | [2 Hatter styles](Craft-Icons-Mibea/) |
| moduldesign | [2 Pixel Icons themes](Craft-Icons-moduldesign/) |
| MilesRomney | [23 Themify palettes](Craft-Icons-MilesRomney/) |
| Dead-Pianist | [25 Icon Lab styles and palettes](Craft-Icons-Dead-Pianist/) |

The circleb Origami Animals set is available as an import ZIP. VimiummuimiV’s Modern Flat combines the eight earlier variants into one 13-icon pack.

Code fixes and improvements are welcome through pull requests.

## License

The software is licensed under MIT © BinziiBinzet. See [LICENSE](LICENSE) for details.

Community artwork retains its own licenses. The new pack folders and import ZIPs include creator credits, source links, and license notices. The six GPLv3 packs include their editable sources in Sources.zip inside each import ZIP.
