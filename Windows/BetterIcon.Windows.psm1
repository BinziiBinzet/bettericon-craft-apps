# BetterIcon-Craft Apps Windows support.
Set-StrictMode -Version Latest
$script:Version = '1.45.1'
$script:SvgArtworkType = $null
# The WebP types (Get-WebpArtworkType), and the program they and the others come from (Get-BuiltProgram).
$script:WebpArtworkType = $null
$script:LibWebPType = $null
$script:BuiltProgram = $null
# Set while artwork is chosen for shared shortcuts: WebP then counts as readable only as BetterIcon running as
# administrator can read it (Invoke-InWebpScope).
$script:SharedWebp = $false
# Why the last read of the Windows Installer log found nothing, if it failed. Empty after a good read.
$script:InstallerLogError = $null
# The file types of BetterIcon's own list, in its order. Use-BetterIconFileTypes adds the published list's further ones.
$script:BuiltinProjectExtensions = [string[]]@((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ProjectFileTypes.json') -Raw | ConvertFrom-Json).Key)
$script:ProjectExtensions = $script:BuiltinProjectExtensions
# File types a system runs, installs or follows when one is opened, on Windows, macOS or Linux. A published list never adds
# one: a pack's art on such a file would make it look like a document. Every app has the same list (PublishedLists.Blocked,
# blockedTypes in the pack helper, BLOCKED_TYPES on Linux, Lists.blocked on the Mac).
$script:BlockedFileTypes = @('.exe','.com','.scr','.pif','.cpl','.msi','.msp','.msc','.bat','.cmd','.ps1','.psm1',
    '.psd1','.vbs','.vbe','.js','.jse','.wsf','.wsh','.hta','.reg','.inf','.lnk','.url','.appref-ms','.application',
    '.gadget','.jar','.dll','.sys','.ocx','.drv','.efi','.appx','.appxbundle','.msix','.msixbundle','.app','.command',
    '.tool','.pkg','.mpkg','.dmg','.workflow','.scpt','.scptd','.applescript','.terminal','.kext','.plugin',
    '.prefpane','.webloc','.inetloc','.fileloc','.sh','.bash','.zsh','.csh','.ksh','.fish','.desktop','.run',
    '.appimage','.flatpakref','.flatpakrepo','.snap','.deb','.rpm','.service','.py','.pyw','.pl','.rb')
. (Join-Path $PSScriptRoot 'BetterIcon.Catalog.ps1')
$script:RepositoryRoot = Split-Path -Parent $PSScriptRoot
# The apps BetterIcon gives icons to, by the names lists show: the apps of ArtCraft Launcher's catalog, ArtCraft Launcher
# itself, and FontCraft, which is no ArtCraft app but which BetterIcon also knows. They are the names in ArtCraftApps.json,
# in its order: the one list every platform's build carries, and the one a newer copy on main adds apps to. Further apps
# come from BETTERICON_APPS, one name per line, which the tray sets from ArtCraft Launcher's own catalog and from that
# newer copy. An app's key is its name without spaces.
$script:BuiltinApplications = [string[]]@(foreach ($app in (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ArtCraftApps.json') -Raw | ConvertFrom-Json)) {
    if ($app.Name -is [string] -and $app.Name.Length -le 40 -and $app.Name -cmatch '^[A-Za-z][A-Za-z0-9]*(?: [A-Za-z0-9]+){0,3}\z') { $app.Name }
})
if ($script:BuiltinApplications.Count -lt 1 -or $script:BuiltinApplications.Count -gt 256) { throw 'The list of ArtCraft apps (ArtCraftApps.json) is missing or damaged.' }

function Get-CustomApplicationKey([string]$Name) {
    # The key of an app the user added, beyond ArtCraft's, or nothing for a name that can be no app's (KnownApps.Key).
    $key = [BetterIcon.Windows.KnownApps]::Key($Name)
    if ($key) { $key }
}

$script:IconsAhead = $null
function Use-BetterIconApplications([string]$Further, [string]$Custom, [object[]]$Added) {
    # The built-in apps, then each further name. A name of the wrong form (up to four words of ASCII letters and digits,
    # the first starting with a letter), one without "Craft", one with an excluded word and one that is already an app,
    # ignoring case and spaces, is left out, as is any name past the 64th. The tray and the pack helper check the same.
    Initialize-BetterIcon
    $names = [Collections.Generic.List[string]]::new()
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($name in $script:BuiltinApplications) { $names.Add($name); $null = $seen.Add($name.Replace(' ', '')) }
    $more = 0
    foreach ($name in @(([string]$Further).Replace([string][char]13, '').Split([char]10))) {
        if ($more -ge 64 -or $name.Length -gt 40 -or $name -cnotmatch '^[A-Za-z][A-Za-z0-9]*(?: [A-Za-z0-9]+){0,3}\z' -or
            !$name.Contains('Craft') -or ($name.ToLowerInvariant() -cmatch '(^|[^0-9a-z])(uninstall|uninstaller|remove|setup|help|documentation)([^0-9a-z]|\z)') -or
            !$seen.Add($name.Replace(' ', ''))) { continue }
        $names.Add($name); $more++
    }
    # What names and shortcuts are told by (KnownApps), which also keeps the answers.
    $script:Known = [BetterIcon.Windows.KnownApps]::new()
    $script:ApplicationNames = [ordered]@{}
    foreach ($name in $names) { $script:ApplicationNames[$name.Replace(' ', '')] = $name; $script:Known.AddOwn($name) }
    # The apps the user added in Settings, beyond ArtCraft's: any program, one name per line as its shortcut has it
    # (BETTERICON_CUSTOM_APPS, which the tray sets while that setting is on). A name that can be no app's, one whose key
    # an ArtCraft app or an earlier name has, and any past the 500th is left out. A shortcut, a pin's program or a pack's
    # image is such an app's when its letters and digits are the key, in any case, so "PhotoCraft with Roodini" is that app
    # and never PhotoCraft.
    # The tray also knows what each of them is (WorkerRequest.AddedApps): its key, which for a second app with the same
    # letters is not those letters alone, and its programs. A shortcut is told by these then.
    $script:CustomApplications = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    $known = $null -ne $Added
    foreach ($app in @(if ($known) { $Added } else { ([string]$Custom).Replace([string][char]13, '').Split([char]10) })) {
        if ($null -eq $app) { continue }
        $name = if ($known) { [string]$app['Name'] } else { $app }
        $letters = Get-CustomApplicationKey $name
        $key = if ($known -and [BetterIcon.Windows.KnownApps]::IsKey($app['Key'])) { $app['Key'] } else { $letters }
        if ($script:CustomApplications.Count -ge [BetterIcon.Windows.KnownApps]::MostCustom -or !$letters -or !$seen.Add($key)) { continue }
        $script:CustomApplications[$key] = $key; $script:ApplicationNames[$key] = $name
        # Null while its programs are not known.
        $programs = if ($known -and $null -ne $app['Programs']) { , [string[]]@(foreach ($program in $app['Programs']) { if ($null -ne $program) { [BetterIcon.Windows.ProgramIdentity]::Of($program['Target'], $program['Arguments']) } }) }
        $script:Known.AddCustom($key, $name, $known, $programs)
    }
    $script:Applications = [string[]]@($script:ApplicationNames.Keys)
    $script:PackList = $null; $script:PackStore = $null
}

function Use-BetterIconFileTypes([string]$Further) {
    # BetterIcon's own file types, then each further one of the published list as the tray names them
    # (BETTERICON_FILETYPES, one extension per line; WorkerRequest.FileTypes). One of the wrong form, one already listed,
    # one Windows runs when it is opened (BlockedFileTypes) and any past the 256th is left out. The tray checks the same
    # before it names one (PublishedLists). What was read with the earlier list is forgotten.
    $keys = [Collections.Generic.List[string]]::new()
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($key in $script:BuiltinProjectExtensions) { $keys.Add($key); $null = $seen.Add($key) }
    $more = 0
    foreach ($key in @(([string]$Further).Replace([string][char]13, '').Split([char]10))) {
        if ($more -ge 256 -or $key -cnotmatch '^\.[a-z0-9][a-z0-9_+-]{0,23}\z' -or $key -in $script:BlockedFileTypes -or !$seen.Add($key)) { continue }
        $keys.Add($key); $more++
    }
    $script:ProjectExtensions = [string[]]$keys.ToArray()
    $script:PackList = $null; $script:PackStore = $null
}

function Get-BetterIconVersion { $script:Version }
function Get-BetterIconRepository { $script:RepositoryRoot }

function Get-BuiltProgram {
    # BetterIcon's program where Setup and the ZIP put it, beside this module: the module's .NET types are built into it. A
    # source checkout has none there and compiles them, and one of another version doesn't count.
    if ($null -eq $script:BuiltProgram) {
        $exe = Join-Path $PSScriptRoot 'BetterIcon-Tray.exe'
        $script:BuiltProgram = if ([IO.File]::Exists($exe) -and [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -ceq "$($script:Version).0") { $exe } else { '' }
    }
    $script:BuiltProgram
}

function Import-Program([string]$Path) {
    # Windows marks the files of a downloaded ZIP, and .NET's LoadFrom refuses a program with that mark.
    [Reflection.Assembly]::UnsafeLoadFrom($Path)
}

function Initialize-BetterIcon {
    # The .NET types the module shares with the program: from that, or in a source checkout compiled here. PowerShell 7 can't
    # compile them, and takes them from the program that is built then.
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'This installer requires Windows.' }
    if ('BetterIcon.Windows.ShellLink' -as [type]) { return }
    if (Get-BuiltProgram) { $null = Import-Program (Get-BuiltProgram); return }
    if ($PSVersionTable.PSEdition -ceq 'Core') { $null = Import-Program (Get-OwnBuild); return }
    $sources = @('BetterIcon.ShellLink.cs','BetterIcon.WebP.cs','BetterIcon.ArtworkScale.cs','BetterIcon.Icons.cs','BetterIcon.Plan.cs','BetterIcon.PackList.cs','BetterIcon.PackDownloads.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ })
    $parameters = [CodeDom.Compiler.CompilerParameters]::new(); $parameters.CompilerOptions = '/define:BETTERICON_WORKER /optimize+'
    foreach ($name in 'System','System.Core','System.Drawing','System.IO.Compression','System.Runtime.Serialization','System.Xml','System.Xml.Linq') { [void]$parameters.ReferencedAssemblies.Add("$name.dll") }
    Add-Type -Path $sources -CompilerParameters $parameters -ErrorAction Stop
}

function Get-OwnBuild {
    # The program a source checkout builds for what only that has, such as the renderer of SVG artwork: once per version, in the
    # folder Start-Tray.ps1 builds the tray in. The test suites name a folder of their own, so their runs leave this account's
    # BetterIcon state alone.
    $output = if ($env:BETTERICON_TRAY_BUILD) { Get-FullPath $env:BETTERICON_TRAY_BUILD } else { Join-Path (Get-BetterIconStateDirectory) ('launcher\' + (Get-BetterIconVersion)) }
    $exe = Join-Path $output 'BetterIcon-Tray.exe'
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        # A separate local build process avoids reimporting this module while
        # its apply/restore functions are executing in the current worker.
        $powershell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $null = & $powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Build-Tray.ps1') -OutputDirectory $output
        if ($LASTEXITCODE -ne 0) { throw 'The local build of the tray program failed.' }
    }
    $exe
}

function Get-FullPath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw 'An empty path is not allowed.' }
    $full = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path))
    if ($full -eq [IO.Path]::GetPathRoot($full)) { return $full }
    $full.TrimEnd('\')
}

function Assert-RegularPath([string]$Path) {
    # Follow no directory junctions or symbolic links during writes or discovery.
    try { [BetterIcon.Windows.FileFacts]::CheckRegular((Get-FullPath $Path)) } catch { throw (Get-FailureText $_) }
}

function Test-RedirectedItem($Item) {
    [bool]($Item.Attributes -band [IO.FileAttributes]::ReparsePoint) -and [BetterIcon.Windows.ShellLink]::IsRedirectedPath($Item.FullName)
}

function Get-PathId([string]$Path) { [BetterIcon.Windows.FileFacts]::PathId((Get-FullPath $Path)) }

function Get-FileDigest([string]$Path) {
    # PowerShell 5.1's Get-FileHash can inherit WhatIf into its path lookup.
    [BetterIcon.Windows.FileFacts]::Digest($Path)
}

function Test-Administrator {
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-BetterIconStateDirectory {
    param([ValidateSet('CurrentUser','AllUsers')][string]$Scope = 'CurrentUser')
    [BetterIcon.Windows.ShortcutPlaces]::Records($Scope)
}

function Get-ShortcutRoots([string]$Scope) { [BetterIcon.Windows.ShortcutPlaces]::Folders($Scope) }

function Get-RegularFiles([string]$Root, [string[]]$Extension, [switch]$AppArtwork) {
    # The files of a folder and its subfolders with these extensions: those of the first, then those of the next.
    try { [BetterIcon.Windows.FileFacts]::Find((Get-FullPath $Root), $Extension, [bool]$AppArtwork) } catch { throw (Get-FailureText $_) }
}

function Get-AppName([string]$Name, [switch]$Icon, [switch]$Own) {
    # The app a name is, or nothing (KnownApps.Named). Own: ArtCraft's apps alone, never one the user added. The pack catalog asks
    # so: what a published path is must not change with the apps that are added on this PC (PackList.Look).
    $app = $script:Known.Named($Name, [bool]$Own)
    if ($app) { $app }
}

function Get-FileApplication([string]$Path) {
    # The app a shortcut file is, or nothing (KnownApps.Of).
    $info = $null
    try { if ([IO.File]::Exists($Path)) { $info = [BetterIcon.Windows.ShellLink]::Read($Path) } }
    catch { Write-Verbose "Cannot read ${Path}: $($_.Exception.Message)" }
    $app = $script:Known.Of([IO.Path]::GetFileNameWithoutExtension($Path), $info)
    if ($app) { $app }
}

function Get-CanonicalApplication([string]$Name) {
    # The app's own spelling of a name given in any case, or nothing for a name that is no ArtCraft app.
    if ($Name) { foreach ($app in $script:Applications) { if ($app -ieq $Name) { return $app } } }
}

function Get-TaskbarDirectory { [BetterIcon.Windows.ShortcutPlaces]::Taskbar }

function Get-ShortcutPlaces([string]$Scope, [string[]]$ShortcutDirectory, [string]$StateDirectory) {
    # The folders of one scope, for the reader (ShortcutPlaces).
    $links = @($ShortcutDirectory | Where-Object { $_ } | ForEach-Object { Get-FullPath $_ })
    [BetterIcon.Windows.ShortcutPlaces]::new($Scope, $(if ($links.Count) { , [string[]]$links }), $(if ($StateDirectory) { Get-FullPath $StateDirectory }),
        [string[]]@(Get-ShortcutRoots 'CurrentUser'), [string[]]@(Get-ShortcutRoots 'AllUsers'), (Get-BetterIconStateDirectory 'CurrentUser'), (Get-BetterIconStateDirectory 'AllUsers'), (Get-TaskbarDirectory))
}

function Get-ShortcutReader([scriptblock]$Busy = { Test-InstallerBusy }) {
    # Reads the shortcuts and the icons of a pack for the apps of this worker (ShortcutReader, which the window has too). It reads
    # each shortcut once, so whoever has to know how they are now makes a new one.
    $null = Get-WebpArtworkType
    [BetterIcon.Windows.ShortcutReader]::new($script:Known, $Busy)
}

function ConvertTo-ShortcutRecord($Entry) {
    # A record as the reader takes one.
    $record = [BetterIcon.Windows.ShortcutRecord]::new()
    foreach ($field in 'Id','Path','OriginalHash','BackupFile','AppliedHash','PendingHash','IconFile') { $record.$field = $Entry.$field }
    if ($Entry.PSObject.Properties['Application']) { $record.Application = $Entry.Application }
    $record.Pending = Test-ReapplyPending $Entry
    $record
}

function Get-ProjectFileArtwork([string]$ThemeRoot) {
    # Formats holds one icon per file format. Applications holds an icon for every file an app opens. Problems names
    # the items left out because no candidate could be used, with the cause of the first WebP that could not. Unlisted
    # names, sorted, the apps whose art in Applications may also draw file types outside the index: every one of its files
    # is named <App>-files (Test-UnlistedFileArtName), as a catalog's source names say for a published pack.
    $art = [pscustomobject]@{ Formats = @{}; Applications = @{}; Problems = [ordered]@{}; Unlisted = [string[]]@() }
    $folder = Join-Path $ThemeRoot 'FileTypes'
    if (!(Test-Path -LiteralPath $folder -PathType Container)) { return $art }
    Assert-RegularPath $folder
    $formats = @{}; $applications = @{}; $named = @{}
    # Precedence order. A second file of one extension for an item keeps today's rule: the last in directory order wins.
    foreach ($ext in '.svg','.ico','.webp','.png') {
        foreach ($asset in @(Get-ChildItem -LiteralPath $folder -File -Filter ('*'+$ext))) {
            if ((Test-RedirectedItem $asset) -or $asset.Extension -ine $ext) { continue }
            $id = '.' + $asset.BaseName.TrimStart('.').ToLowerInvariant()
            $table = $null; $key = $null
            if ($id -in $script:ProjectExtensions) { $table = $formats; $key = $id }
            else {
                # Art for the files of an app beyond ArtCraft's counts once the user has added the app.
                $owner = Get-FileArtOwner $asset.BaseName
                if ($owner -and (!$owner.Beyond -or $script:CustomApplications.ContainsKey($owner.App))) {
                    $app = $owner.App
                    $table = $applications; $key = $app
                    $named[$app] = (Test-UnlistedFileArtName $asset.BaseName $app) -and (!$named.ContainsKey($app) -or $named[$app])
                }
            }
            if ($null -eq $table) { continue }
            if (!$table.ContainsKey($key)) { $table[$key] = [ordered]@{} }
            $table[$key][$ext] = $asset.FullName
        }
    }
    $null = Get-WebpArtworkType
    $unusable = [BetterIcon.Windows.ShortcutReader]::WebpProblems($ThemeRoot)
    foreach ($pair in @(@($formats, $art.Formats, $false), @($applications, $art.Applications, $true))) {
        foreach ($key in @($pair[0].Keys | Sort-Object)) {
            $cause = ''
            $pick = [BetterIcon.Windows.PackStore]::Pick([string[]]@($pair[0][$key].Values), $unusable, [ref]$cause)
            if ($pick) { $pair[1][$key] = $pick }
            elseif ($cause) { $art.Problems[$(if ($pair[2]) { (Get-AppDisplayName $key) + ' files' } else { $key })] = $cause }
        }
    }
    $art.Unlisted = Get-SortedNames @($named.Keys | Where-Object { $named[$_] })
    return $art
}

function Get-WebpArtworkType {
    # WebP checks and decoding: Windows' own decoder, or BetterIcon's libwebp where Windows has none. In a source checkout the
    # worker compiles its own copy, so a cached tray program from an earlier build never stands in for it.
    if ($null -eq $script:WebpArtworkType) {
        $types = [BetterIcon.Windows.ShortcutReader].Assembly
        $space = if ($types.GetType('BetterIcon.Worker.LibWebP')) { 'BetterIcon.Worker' } else { 'BetterIcon.Tray' }
        $script:LibWebPType = $types.GetType("$space.LibWebP", $true); $script:WebpArtworkType = $types.GetType("$space.WebpArtwork", $true)
    }
    # The per-user copy of libwebp is in the pack state folder, which tests and fixtures move. An elevated worker loads it
    # only when these pins and this code can be changed by administrators alone.
    $script:LibWebPType::Configure((Join-Path $PSScriptRoot 'LibWebP.ini'), (Get-PackState), $(if (Get-BuiltProgram) { Get-BuiltProgram } else { Join-Path $PSScriptRoot 'BetterIcon.WebP.cs' }))
    $script:WebpArtworkType
}

function Invoke-InWebpScope([string]$WebpScope, [scriptblock]$WebpScript) {
    # Shared shortcuts change in an elevated pass, which may read WebP only through Windows' own decoder or a WebP support
    # only administrators can change. Their artwork is chosen by that rule wherever it is chosen, so the preview without
    # elevation and the elevated pass after it agree. The script block sees the caller's variables.
    $webpPrior = $script:SharedWebp
    $script:SharedWebp = $WebpScope -eq 'AllUsers'
    try { & $WebpScript } finally { $script:SharedWebp = $webpPrior }
}

function Get-BetterIconTheme {
    [CmdletBinding()]
    param([string]$Repository = $script:RepositoryRoot, [switch]$LocalArtworkOnly)
    $repositoryPath = Get-FullPath $Repository
    if (!$LocalArtworkOnly -and $repositoryPath.TrimEnd('\') -ieq $script:RepositoryRoot.TrimEnd('\') -and
        ([IO.File]::Exists((Join-Path $PSScriptRoot 'OnDemand.tsv')) -or [IO.File]::Exists((Join-Path $PSScriptRoot 'Included.tsv')) -or [IO.File]::Exists((Join-Path (Get-PackState) 'pack-catalog/latest.tsv')))) {
        try { return (Get-PackStore).Available.Values } catch { throw (Get-FailureText $_) }
    }
    foreach ($pack in @(Get-ChildItem -LiteralPath $repositoryPath -Directory -ErrorAction Stop | Where-Object { $_.Name -notlike '.*' })) {
        if (Test-RedirectedItem $pack) { continue }
        $children = @(Get-ChildItem -LiteralPath $pack.FullName -Directory -ErrorAction Stop | Where-Object { $_.Name -notlike '.*' })
        $themes = @($children | Where-Object Name -ne 'FileTypes')
        if ((Test-Path -LiteralPath (Join-Path $pack.FullName 'FileTypes') -PathType Container) -or @(Get-ChildItem -LiteralPath $pack.FullName -File | Where-Object { $_.Extension -in '.ico','.png','.icns','.svg','.webp' -and (Get-AppName $_.BaseName -Icon) }).Count) { $themes = @($pack) + $themes }
        foreach ($theme in $themes) {
            if (Test-RedirectedItem $theme) { continue }
            $icons = @(Get-RegularFiles $theme.FullName '.svg','.ico','.webp','.png' -AppArtwork)
            $icons = @($icons | Where-Object { Get-AppName $_.BaseName -Icon })
            $documents = Get-ProjectFileArtwork $theme.FullName
            # Ignore non-artwork folders, including future tests or documentation.
            if (-not $icons.Count -and !$documents.Formats.Count -and !$documents.Applications.Count) { continue }
            $name = if ($theme.FullName -eq $pack.FullName) { 'Root' } else { $theme.Name }
            # IDs persist in preferences and reviewed plans. Keep them stable when
            # the public artwork directory changes its author name.
            # An expanded pack's ID has the form of any pack's (PackList.Look).
            $expanded = $pack.Name.StartsWith('Expanded-Icons-', [StringComparison]::Ordinal)
            if ($expanded -and $name -eq 'Root') { continue }
            $packId = $pack.Name -replace '^Expanded-Icons-', 'Craft-Icons-'
            if ($packId -eq 'Craft-Icons-OmegaDarling') { $packId = 'Craft-Icons-Zach' }
            $author = if ($packId -eq 'Craft-Icons-Zach') { 'OmegaDarling' } else { $packId -replace '^Craft-Icons-','' }
            # A Komplett pack's app icon is that app's art for all its files, never named <App>-files: such an app does not
            # opt in, as the catalog decides for a published Komplett pack (PackList.Complete).
            $unlisted = $documents.Unlisted
            if ($packId -ceq 'Craft-Icons-Komplett') {
                $drawn = @($icons | ForEach-Object { Get-AppName $_.BaseName -Icon })
                $unlisted = Get-SortedNames @($unlisted | Where-Object { $_ -cnotin $drawn })
            }
            [BetterIcon.Windows.IconPack]@{ Id = "$packId/$name"; Pack = $packId; Author = $author; Name = $name; Expanded = $expanded; Path = $theme.FullName;
                IconCount = @($icons | ForEach-Object { Get-AppName $_.BaseName -Icon } | Sort-Object -Unique).Count; Status = 'Available';
                FileIcons = $documents.Formats; AppFileIcons = $documents.Applications; FileProblems = $documents.Problems; UnlistedFileIconApps = $unlisted }
        }
    }
}

function Resolve-Theme([string]$Theme, [string]$Repository) {
    $Theme = $Theme -replace '^Craft-Icons-OmegaDarling/', 'Craft-Icons-Zach/'
    $catalog = @(Get-BetterIconTheme -Repository $Repository)
    $matches = @($catalog | Where-Object { $_.Id -ieq $Theme -or $_.Name -ieq $Theme })
    if ($Theme -and !$matches.Count) {
        $replacements = @((Get-BetterIconPackAliases).GetEnumerator() | Where-Object {
            $_.Key -ieq $Theme -or $_.Key.Split('/')[-1] -ieq $Theme
        } | ForEach-Object Value | Select-Object -Unique)
        $matches = @($catalog | Where-Object { $_.Id -in $replacements })
    }
    if ($matches.Count -ne 1) { throw "Theme '$Theme' was not found or is ambiguous. Use -ListThemes and a full Pack/Theme ID." }
    $matches[0]
}

function Get-IconMap($Theme, [hashtable]$Problems, [switch]$Listed) {
    # The artwork files of each app in a pack on this computer, by app (ShortcutReader.Icons): more than one are ambiguous. Or with
    # -Listed each app's icon and its preview (PackStore.Icons). Problems gets the apps whose only artwork can't be used, with the
    # cause.
    if ($Theme.Status -eq 'Download') { throw 'This pack has not been downloaded yet. Select it in BetterIcon first.' }
    $causes = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    $reader = Get-ShortcutReader
    try { if ($Listed) { [BetterIcon.Windows.PackStore]::Icons($Theme.Path, $script:Known, [bool]$script:SharedWebp, $causes) } else { $reader.Icons($Theme.Path, [bool]$script:SharedWebp, $causes) } }
    catch { throw (Get-FailureText $_) }
    if ($null -ne $Problems) { foreach ($app in $causes.Keys) { $Problems[$app] = $causes[$app] } }
}

function Get-BetterIconThemeIcon {
    [CmdletBinding(DefaultParameterSetName='ById')]
    param([Parameter(Mandatory,ParameterSetName='ById')][string]$Theme, [Parameter(ParameterSetName='ById')][string]$Repository = $script:RepositoryRoot,
        [Parameter(Mandatory,ParameterSetName='Entry')]$InputObject,
        # Apps left out because their only artwork is WebP that cannot be used, with the cause.
        [hashtable]$Problems)
    $selected = if ($PSCmdlet.ParameterSetName -eq 'Entry') { $InputObject } else { Resolve-Theme $Theme $Repository }
    Get-IconMap $selected $Problems -Listed
}

function Get-SvgArtworkType {
    # The program draws SVG artwork. In a source checkout that is a cached build, which can be older than this module: its copy of the
    # module's other types is never used, since the module's own are loaded first and stay the ones in use.
    if ($null -eq $script:SvgArtworkType) {
        Initialize-BetterIcon
        $script:SvgArtworkType = (Import-Program $(if (Get-BuiltProgram) { Get-BuiltProgram } else { Get-OwnBuild })).GetType('BetterIcon.Tray.SvgArtwork', $true)
    }
    $script:SvgArtworkType
}

function Get-FailureText($Record) {
    # What went wrong, without the words PowerShell puts around the error of a .NET method.
    $failure = $Record.Exception
    while ($failure.InnerException -and ($failure -is [Management.Automation.MethodInvocationException] -or $failure -is [Reflection.TargetInvocationException])) { $failure = $failure.InnerException }
    [string]$failure.Message
}

function Get-ArtworkProblem([string]$Path) {
    # Why an artwork file can't be used, in words for people, or nothing. Windows draws what there is of an image that was
    # cut short, and has no words a person could use for one it can't draw.
    [BetterIcon.Windows.ArtworkFile]::ProblemOf($Path)
}

function Use-Artwork([string[]]$Paths) {
    # Before icons are made of these files. An SVG is drawn by the program, which a source checkout builds only for that.
    $null = Get-WebpArtworkType
    if (@($Paths | Where-Object { [IO.Path]::GetExtension($_) -ieq '.svg' }).Count) { [BetterIcon.Windows.IconFile]::DrawSvgWith((Get-SvgArtworkType).GetMethod('Render')) }
}

function Get-BetterIconBytes {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    Use-Artwork $Path
    try { , [BetterIcon.Windows.IconFile]::Of($Path) } catch { throw (Get-FailureText $_) }
}

function Get-BetterIconApplication {
    # The shortcuts of the apps: what each shows, what it showed before BetterIcon, and whether that can be put back.
    [CmdletBinding()]
    param([string[]]$ShortcutDirectory, [string]$StateDirectory)
    try { $apps = (Get-ShortcutReader).Apps((Get-ShortcutPlaces 'CurrentUser' $ShortcutDirectory $StateDirectory), (Get-ShortcutPlaces 'AllUsers' $null $StateDirectory)) } catch { throw (Get-FailureText $_) }
    $apps | Select-Object Application,Name,Shortcut,Change,Target,Arguments,AppliedIconPath,AppliedIconScope,Scope,IconPath,IconIndex,OriginalIconPath,OriginalIconIndex,RestoreAvailable,UsingDefaultIcon
}

function Get-BetterIconPlan {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Theme,
        [ValidateSet('CurrentUser','AllUsers')][string]$Scope = 'CurrentUser',
        [string[]]$ShortcutDirectory, [string]$Repository = $script:RepositoryRoot, [string]$StateDirectory,
        # Only the shortcuts of these apps, as when the tray gives them the icons the user chose for them.
        [ValidateNotNullOrEmpty()][ValidateScript({ [bool](Get-CanonicalApplication $_) })][string[]]$Application,
        # Where all the files of the pack are, for whoever knows that. The pack list is not read then.
        [string]$PackFolder)
    if ($Application) { $Application = @($Application | ForEach-Object { Get-CanonicalApplication $_ }) }
    $selected = if ($PackFolder) { [pscustomobject]@{ Id = $Theme; Path = $PackFolder; Status = 'Available' } } else { Resolve-Theme $Theme $Repository }
    if ($selected.Status -eq 'Download') { throw 'This pack has not been downloaded yet. Select it in BetterIcon first.' }
    try { $plan = (Get-ShortcutReader).Plan($selected.Id, $selected.Path, (Get-ShortcutPlaces $Scope $ShortcutDirectory $StateDirectory), $Application) } catch { throw (Get-FailureText $_) }
    $plan | Select-Object Application,Shortcut,Icon,Theme,Status,Reason,OriginalHash,Change,Worn
}

function Test-SamePlan([object[]]$Expected, [object[]]$Actual) {
    # Whether a plan is still the one that was confirmed: the same shortcuts, as they were, with the same icons.
    if ($Expected.Count -ne $Actual.Count) { return $false }
    for ($i = 0; $i -lt $Actual.Count; $i++) {
        foreach ($field in 'Shortcut','Icon','Theme','Status','OriginalHash') { if ([string]$Expected[$i].$field -cne [string]$Actual[$i].$field) { return $false } }
    }
    $true
}

function Start-IconsAhead($Plan) {
    # Begins to make the icons of a plan. An Apply takes them, also those begun before the plan was confirmed.
    $paths = [string[]]@($Plan | Where-Object { $_.Status -eq 'Ready' } | ForEach-Object { $_.Icon } | Select-Object -Unique)
    Use-Artwork $paths
    if ($script:IconsAhead) { $script:IconsAhead.Add($paths) } else { $script:IconsAhead = [BetterIcon.Windows.IconBatch]::new($paths) }
}

function Test-PlanInPlace([object[]]$Plan) {
    # Whether an Apply of a preview of both scopes would change nothing (ShortcutReader.InPlace).
    $rows = [BetterIcon.Tray.PlanItem[]]@($Plan | ForEach-Object { [BetterIcon.Tray.PlanItem]@{ Status = $_.Status; Change = $_.Change; Icon = $_.Icon; Worn = $_.Worn } })
    Use-Artwork ([string[]]@($rows | ForEach-Object Icon | Where-Object { $_ }))
    [BetterIcon.Windows.ShortcutReader]::InPlace($rows)
}

function Read-State([string]$Directory, [string]$Scope) {
    $places = Get-ShortcutPlaces $Scope $null $Directory
    $path = Join-Path $Directory 'manifest.json'
    if (-not (Test-Path -LiteralPath $path)) {
        return [pscustomobject]@{ Product = 'BetterIcon-Craft Apps Windows'; SchemaVersion = 1; Version = $script:Version; Scope = $places.Scope; Entries = @() }
    }
    try {
        # Every field is checked before anything goes by it. Here the records are read once more, to be written again.
        if ($null -eq [BetterIcon.Windows.ShortcutRecord]::Read($places)) { throw [IO.InvalidDataException]::new([BetterIcon.Windows.ShortcutRecord]::Unreadable) }
        $state = [IO.File]::ReadAllText($path) | ConvertFrom-Json
    }
    catch { throw (Get-FailureText $_) }
    $state.Entries = @($state.Entries)
    if ($state.PSObject.Properties['KeepOriginal']) {
        # A convenience list that only ever holds BetterIcon back. A name in another case is kept in the app's
        # own spelling, and anything that names no ArtCraft app is dropped, so the records stay readable.
        $state.KeepOriginal = @(@(foreach ($app in @($state.KeepOriginal)) { if ($app -is [string]) { Get-CanonicalApplication $app } }) | Where-Object { $_ } | Sort-Object -Unique)
    }
    if (-not $state.PSObject.Properties['LastApply'] -and $state.Entries.Count) {
        # A manifest from before 1.28.0: only an Apply or a Restore wrote it, so its time is the last Apply.
        # The pack is the one more than half of the records BetterIcon still stands behind carry: shortcuts that
        # still show it, or that changed after that write, as an update does. A shortcut that had already
        # changed when that version last wrote the records was left alone then, by a refused Apply or Restore,
        # and says nothing about the pack. Without such a pack the scope themes nothing new until the next Apply.
        # Derived marks the guess, which a later write keeps: it is not a choice of the original icons.
        $written = (Get-Item -LiteralPath $path -Force).LastWriteTimeUtc
        $standing = @(foreach ($entry in $state.Entries) { if ($entry.Theme -and (Test-StandingRecord $entry $written)) { $entry } })
        $themes = @($standing | Group-Object -Property Theme -CaseSensitive | Sort-Object -Property Count -Descending)
        $theme = if ($themes.Count -and $themes[0].Count * 2 -gt $standing.Count) { [string]$themes[0].Name } else { '' }
        $state | Add-Member -NotePropertyName LastApply -NotePropertyValue ([pscustomobject]@{ Theme = $theme; Utc = $written.ToString('o'); Derived = $true })
    }
    $state
}

$script:RecordsHeld = "BetterIcon can't write its record of the shortcuts (manifest.json) now. Another program may be using it."
function Write-State($State, [string]$Directory, [string]$Instead = 'Nothing more was changed. Try again in a moment.') {
    # Another program, such as a backup, can hold the records for a moment. After half a second a sentence for people says so, what
    # became of the icons and what to do (Instead).
    $path = Join-Path $Directory 'manifest.json'
    $temporary = Join-Path $Directory ('.manifest-' + [guid]::NewGuid().ToString('N') + '.tmp')
    $waited = [Diagnostics.Stopwatch]::StartNew()
    try {
        $bytes = [Text.UTF8Encoding]::new($false).GetBytes(($State | ConvertTo-Json -Depth 8))
        $stream = [IO.File]::Open($temporary, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try { $stream.Write($bytes, 0, $bytes.Length); $stream.Flush($true) } finally { $stream.Dispose() }
        while ($true) {
            # Never without records: a worker that was ended by force then would leave shortcuts nobody knows the originals of.
            try { [BetterIcon.Windows.FileFacts]::Put($temporary, $path); return }
            catch {
                if ($waited.ElapsedMilliseconds -ge 500) { Write-Verbose "Cannot write ${path}: $(Get-FailureText $_)"; throw "$($script:RecordsHeld) $Instead" }
                Start-Sleep -Milliseconds 25
            }
        }
    }
    finally { [IO.File]::Delete($temporary) }
}

function Open-StateLock([string]$Directory, [string]$Scope) {
    Assert-RegularPath $Directory
    if ($Scope -eq 'AllUsers' -and -not (Test-Administrator)) { throw 'All-users changes require an administrator PowerShell window. Preview with -WhatIf is available without elevation.' }
    $null = [IO.Directory]::CreateDirectory($Directory)
    # Elevated writes follow this folder's records, so only administrators may change them.
    if ($Scope -eq 'AllUsers') { Repair-SharedStateAcl $Directory }
    $path = Join-Path $Directory 'operation.lock'
    Assert-RegularPath $path
    # Another BetterIcon operation, a check in the background or a second tray signed in to this PC, holds the
    # lock only while it writes. Wait for it, a little at a time, for up to fifteen seconds.
    $waited = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try { return [IO.File]::Open($path, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
        catch {
            $failure = $_.Exception
            while ($failure.InnerException -and $failure -is [Management.Automation.MethodInvocationException]) { $failure = $failure.InnerException }
            $held = $failure -is [IO.IOException] -and $failure -isnot [IO.FileNotFoundException] -and $failure -isnot [IO.DirectoryNotFoundException]
            if ($held -and $waited.Elapsed.TotalSeconds -lt 15) { Start-Sleep -Milliseconds 100; continue }
            throw "Cannot lock state directory '$Directory'. Another operation may be running, or the directory is not writable."
        }
    }
}

function New-Result([string]$Path, [string]$Status, [string]$Message) {
    [pscustomobject]@{ Shortcut = $Path; Status = $Status; Message = $Message }
}

function Get-BackupPath($Entry, [string]$Directory) {
    $backup = Join-Path (Join-Path $Directory 'backups') $Entry.BackupFile
    Assert-RegularPath $backup
    if (-not (Test-Path -LiteralPath $backup -PathType Leaf) -or (Get-FileDigest $backup) -cne $Entry.OriginalHash) { throw "Original backup is missing or has changed: $backup" }
    return $backup
}

function Test-OwnedHash($Entry, [string]$Hash) {
    $Hash -ceq $Entry.AppliedHash -or ($Entry.PendingHash -and $Hash -ceq $Entry.PendingHash) -or $Hash -ceq $Entry.OriginalHash
}

function Test-StandingRecord($Entry, [DateTime]$Written) {
    # A record of a manifest written before 1.28.0 that BetterIcon still stands behind: its shortcut still shows
    # the pack, or changed after the manifest was last written, as an app update does. Read only.
    try {
        if (-not (Test-Path -LiteralPath $Entry.Path -PathType Leaf)) { return $false }
        $item = Get-Item -LiteralPath $Entry.Path -Force -ErrorAction Stop
        $hash = Get-FileDigest $Entry.Path
        if ($Entry.AppliedHash -cne $Entry.OriginalHash -and ($hash -ceq $Entry.AppliedHash -or ($Entry.PendingHash -and $hash -ceq $Entry.PendingHash))) { return $true }
        return [bool](-not (Test-OwnedHash $Entry $hash) -and $item.LastWriteTimeUtc -gt $Written)
    }
    catch { return $false }
}

function Get-LegacyManifestTime([string]$Directory) {
    # When a manifest written before 1.28.0 was last written: that version's last Apply or Restore. Such a
    # manifest has no record of the last Apply of its own. Null for every other manifest, or none.
    $path = Join-Path $Directory 'manifest.json'
    try {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
        $raw = Get-Content -LiteralPath $path -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
        if ($null -eq $raw -or $raw.PSObject.Properties['LastApply']) { return $null }
        return (Get-Item -LiteralPath $path -Force).LastWriteTimeUtc
    }
    catch { return $null }
}

# ---- Icons after app updates ------------------------------------------------------------------
# An app update, repair or reinstall replaces its shortcut. The icon location tells who wrote it:
# an empty one, or one inside a Windows Installer icon cache, comes from a program, never from a
# person, because Explorer's Change Icon always writes an explicit icon file. Many installers write one
# too. The rest of the shortcut, and when its program was put there, tell theirs from a person's
# (ShortcutFacts.Change).

$script:ReapplyText = @{
    Reapplied = 'Icon put back after an update.'
    Restored = "Shows the app's own icon again. BetterIcon treats it as restored."
    Reverted = "Shows the app's own icon again. BetterIcon releases its record at the next administrator pass."
    NeedsAdministrator = 'Updated by the app. Shared shortcuts need administrator access.'
    NewNeedsAdministrator = 'Installed after the last Apply. Shared shortcuts need administrator access.'
    Refused = 'Windows refused the change: '
    IconMissing = "BetterIcon's saved icon is missing or changed."
    Changed = 'Changed outside BetterIcon. Left as it is.'
    Stale = 'Points to a program that is not installed now.'
    Moved = 'Moved to {0} by an update.'
    InFlux = 'Being updated. BetterIcon tries again later.'
    Skipped = "Skipped at the tray's request."
    Ready = 'Updated by the app. BetterIcon can put its icon back.'
    NewReady = "Installed after the last Apply. BetterIcon can give it the applied pack's icon."
    Damaged = "Installed after the last Apply. The applied pack's icon for it can't be used: "
    Applied = "Installed after the last Apply. BetterIcon gave it the applied pack's icon."
    Guard = 'Outside the shared Start menu and Desktop, or not an ArtCraft shortcut. Left untouched.'
    Busy = 'The shortcut is being updated. Try again in a moment.'
}

function Test-InstallerBusy {
    # The tray's fixture mode names a file that stands for a running installer.
    $file = $env:BETTERICON_INSTALLER_BUSY_FILE
    if ($file) { return [IO.File]::Exists($file) }
    $mutex = $null
    try { if ([Threading.Mutex]::TryOpenExisting('Global\_MSIExecute', [ref]$mutex)) { return $true } }
    catch [UnauthorizedAccessException] { return $true }
    catch { Write-Verbose "Cannot check the Windows Installer mutex: $($_.Exception.Message)" }
    finally { if ($null -ne $mutex) { $mutex.Dispose() } }
    try {
        $service = Get-Service -Name 'msiserver' -ErrorAction Stop
        try { return [bool]($service.Status -eq 'Running' -and $service.CanShutdown) } finally { $service.Dispose() }
    }
    catch { return $false }
}

function Get-ExcludedShortcutRoots {
    # Startup folders start programs at sign-in. BetterIcon never writes there by itself.
    foreach ($name in @('CommonStartup','Startup')) {
        $path = [Environment]::GetFolderPath($name)
        if ($path) { Get-FullPath $path }
    }
}

function Get-AppDisplayName([string]$Application) {
    # How lists name an app, such as ArtCraft Launcher and Craft Anything with their space.
    $canonical = Get-CanonicalApplication $Application
    if ($canonical) { return $script:ApplicationNames[$canonical] }
    $Application
}

function Get-InstallerShortcutNames([string]$Application) {
    # The names the apps' own installers give their shortcuts. SolidCraft's earlier versions used "SolidCraft CAD".
    $Application
    $display = Get-AppDisplayName $Application
    if ($display -cne $Application) { $display }
    if ($Application -eq 'SolidCraft') { 'SolidCraft CAD' }
}

function Test-ReapplyPending($Entry) { [bool]($Entry.PSObject.Properties['ReapplyPending'] -and $Entry.ReapplyPending -eq $true) }

function Set-EntryField($Entry, [string]$Name, $Value) {
    if ($Entry.PSObject.Properties[$Name]) { $Entry.$Name = $Value } else { $Entry | Add-Member -NotePropertyName $Name -NotePropertyValue $Value }
}

function Read-LinkFacts([string]$Path) { [BetterIcon.Windows.LinkFacts]::new([BetterIcon.Windows.ShellLink]::Read($Path)) }

function Get-ShortcutFacts($Entry, $Places, $Reader = (Get-ShortcutReader), [switch]$Background) {
    # How a shortcut BetterIcon changed is now, and by Change what that makes of it (ShortcutFacts).
    $Reader.Facts((ConvertTo-ShortcutRecord $Entry), $Places, [bool]$Background)
}

function Test-RecordedIcon($Entry, [string]$Directory) {
    [bool]$Entry.IconFile -and [BetterIcon.Windows.IconFile]::Verified((Join-Path (Join-Path $Directory 'icons') $Entry.IconFile))
}

function Test-SharedEntryPath($Entry, [string]$Directory, [switch]$Reapply) {
    # Every elevated write that a record drives stays on ArtCraft shortcuts in the shared Start menu and Desktop.
    try {
        $path = Get-FullPath $Entry.Path
        if ([IO.Path]::GetExtension($path) -ine '.lnk') { return $false }
        if (-not [BetterIcon.Windows.FileFacts]::Under($path, [string[]]@(Get-ShortcutRoots 'AllUsers'))) { return $false }
        if ([BetterIcon.Windows.FileFacts]::Under($path, [string[]]@(Get-ExcludedShortcutRoots))) { return $false }
        # By its name, and one that has the letters of an added app and is ArtCraft's by its program.
        $app = Get-EntryApplication $Entry
        if (-not $app -or -not ($script:Known.IsNamed([IO.Path]::GetFileNameWithoutExtension($path), $app) -or (Get-FileApplication $path) -ieq $app)) { return $false }
        if ($Reapply -and -not (Test-RecordedIcon $Entry $Directory)) { return $false }
        return $true
    }
    catch { return $false }
}

function Get-SharedStateTrust {
    # The accounts that may change BetterIcon's shared records, and the owner of that folder: SYSTEM and
    # Administrators. Tests replace this function to stand in for an administrator.
    [pscustomobject]@{ Full = @('S-1-5-18','S-1-5-32-544'); Owner = 'S-1-5-32-544' }
}

function Get-SharedStateItems([string]$Directory) {
    # Everything inside the folder, without following links: a planted junction cannot point at another folder.
    $pending = New-Object 'Collections.Generic.Stack[string]'
    $pending.Push($Directory)
    while ($pending.Count -gt 0) {
        foreach ($child in @(Get-ChildItem -LiteralPath $pending.Pop() -Force -ErrorAction Stop)) {
            if ($child.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
            $child
            if ($child.PSIsContainer) { $pending.Push($child.FullName) }
        }
    }
}

function Get-ItemSecurity($Item, [Security.AccessControl.AccessControlSections]$Sections) {
    if ($Item.PSIsContainer) { [IO.Directory]::GetAccessControl($Item.FullName, $Sections) } else { [IO.File]::GetAccessControl($Item.FullName, $Sections) }
}

function Get-ItemOwnerSid($Item) {
    # The account that owns a file. Tests replace this function to stand in for a file another account created.
    $owner = (Get-ItemSecurity $Item ([Security.AccessControl.AccessControlSections]::Owner)).GetOwner([Security.Principal.SecurityIdentifier])
    if ($null -eq $owner) { return '' }
    $owner.Value
}

function Test-SharedStateAcl([string]$Directory) {
    # True when only the trusted accounts can change the folder and everything in it, and they own all of it.
    $trust = Get-SharedStateTrust
    # Write, delete, permission and ownership rights, plus GENERIC_ALL and GENERIC_WRITE.
    $writeMask = 0x00000002 -bor 0x00000004 -bor 0x00000010 -bor 0x00000040 -bor 0x00000100 -bor 0x00010000 -bor 0x00040000 -bor 0x00080000 -bor 0x10000000 -bor 0x40000000
    $sections = [Security.AccessControl.AccessControlSections]'Access, Owner'
    $security = [IO.Directory]::GetAccessControl($Directory, $sections)
    if (-not $security.AreAccessRulesProtected) { return $false }
    foreach ($item in @($null) + @(Get-SharedStateItems $Directory)) {
        if ($null -ne $item) { $security = Get-ItemSecurity $item $sections }
        $owner = $security.GetOwner([Security.Principal.SecurityIdentifier])
        if ($null -eq $owner -or $owner.Value -notin $trust.Full) { return $false }
        # The folder's own rules, and anything inside that has rules of its own.
        foreach ($rule in $security.GetAccessRules($true, $null -eq $item, [Security.Principal.SecurityIdentifier])) {
            if ($rule.AccessControlType -ne [Security.AccessControl.AccessControlType]::Allow -or $rule.IdentityReference.Value -in $trust.Full) { continue }
            if (([int64]$rule.FileSystemRights -band $writeMask) -ne 0) { return $false }
        }
    }
    return $true
}

function New-SharedStateSecurity($Trust, [string]$CurrentOwner) {
    # The access list Repair-SharedStateAcl gives BetterIcon's shared folder: protected from its parent, full
    # control for the trusted accounts, read and execute for Users, inherited by everything inside. The owner
    # changes only where an untrusted account owns the folder, because changing the owner takes a right of its own.
    $inherit = [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    $none = [Security.AccessControl.PropagationFlags]::None
    $allow = [Security.AccessControl.AccessControlType]::Allow
    $protected = [Security.AccessControl.DirectorySecurity]::new()
    $protected.SetAccessRuleProtection($true, $false)
    foreach ($sid in @($Trust.Full)) {
        $protected.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new([string]$sid), [Security.AccessControl.FileSystemRights]::FullControl, $inherit, $none, $allow))
    }
    $protected.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new('S-1-5-32-545'), [Security.AccessControl.FileSystemRights]::ReadAndExecute, $inherit, $none, $allow))
    if (-not $CurrentOwner -or $CurrentOwner -notin @($Trust.Full)) { $protected.SetOwner([Security.Principal.SecurityIdentifier]::new([string]$Trust.Owner)) }
    return ,$protected
}

function Repair-SharedStateAcl([string]$Directory) {
    # Elevated writes follow the records in this folder, so only SYSTEM and Administrators may change it.
    # Other users keep read access: the icons there are shown to everyone. Never touches the parent folder.
    try {
        if (Test-SharedStateAcl $Directory) { return }
        $trust = Get-SharedStateTrust
        $owner = [Security.Principal.SecurityIdentifier]::new([string]$trust.Owner)
        # Until now other accounts could write here. An icon file one of them created is not BetterIcon's: it moves
        # to 'untrusted', where no record can name it, before ownership below is reset and that sign is gone.
        # Icons BetterIcon made belong to SYSTEM, Administrators, or the administrator running this pass.
        $iconFolder = Join-Path $Directory 'icons'
        if ([IO.Directory]::Exists($iconFolder) -and -not ((Get-Item -LiteralPath $iconFolder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            $trustedOwners = @($trust.Full) + @([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)
            foreach ($file in @(Get-ChildItem -LiteralPath $iconFolder -File -Force)) {
                if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
                if ((Get-ItemOwnerSid $file) -in $trustedOwners) { continue }
                $quarantine = Join-Path $Directory 'untrusted'
                $null = [IO.Directory]::CreateDirectory($quarantine)
                $target = Join-Path $quarantine $file.Name
                if ([IO.File]::Exists($target)) { $target = Join-Path $quarantine ([guid]::NewGuid().ToString('N') + '-' + $file.Name) }
                [IO.File]::Move($file.FullName, $target)
            }
        }
        $folderOwner = [IO.Directory]::GetAccessControl($Directory, [Security.AccessControl.AccessControlSections]::Owner).GetOwner([Security.Principal.SecurityIdentifier])
        $protected = New-SharedStateSecurity $trust $(if ($null -ne $folderOwner) { $folderOwner.Value } else { '' })
        [IO.Directory]::SetAccessControl($Directory, $protected)
        # Everything inside follows the folder and has no rules of its own.
        foreach ($child in @(Get-SharedStateItems $Directory)) {
            $childSecurity = if ($child.PSIsContainer) { [Security.AccessControl.DirectorySecurity]::new() } else { [Security.AccessControl.FileSecurity]::new() }
            $childSecurity.SetAccessRuleProtection($false, $false)
            $childOwner = (Get-ItemSecurity $child ([Security.AccessControl.AccessControlSections]::Owner)).GetOwner([Security.Principal.SecurityIdentifier])
            if ($null -eq $childOwner -or $childOwner.Value -notin $trust.Full) { $childSecurity.SetOwner($owner) }
            if ($child.PSIsContainer) { [IO.Directory]::SetAccessControl($child.FullName, $childSecurity) } else { [IO.File]::SetAccessControl($child.FullName, $childSecurity) }
        }
    }
    catch { throw "Cannot protect BetterIcon's shared folder '$Directory'. No shortcut was changed. $($_.Exception.Message)" }
}

function Save-ShortcutBackup([string]$Directory, [string]$Id, [string]$Path, [string]$Hash) {
    $backupDirectory = Join-Path $Directory 'backups'
    Assert-RegularPath $backupDirectory
    $null = [IO.Directory]::CreateDirectory($backupDirectory)
    $backupFile = "$Id-$Hash.lnk"
    $backup = Join-Path $backupDirectory $backupFile
    Assert-RegularPath $backup
    if (-not (Test-Path -LiteralPath $backup)) {
        # Stage first, so a shortcut that changes while it is copied never leaves a misnamed backup.
        $temporary = Join-Path $backupDirectory ('.backup-' + [guid]::NewGuid().ToString('N') + '.tmp')
        try {
            [IO.File]::Copy($Path, $temporary, $false)
            if ((Get-FileDigest $temporary) -cne $Hash) { throw 'Shortcut changed while BetterIcon saved it. Left untouched.' }
            [IO.File]::Move($temporary, $backup)
        }
        finally { if (Test-Path -LiteralPath $temporary) { [IO.File]::Delete($temporary) } }
    }
    if ((Get-FileDigest $backup) -cne $Hash) { throw 'Original backup failed integrity verification.' }
    $backupFile
}

function Update-ShortcutRecord($Entry, [string]$Directory, [string]$Hash, [string]$Reason, [bool]$ReapplyPending) {
    # Adopt the shortcut an update installed as the new original. The earlier backup stays on disk. The caller writes the records.
    $backupFile = Save-ShortcutBackup $Directory $Entry.Id $Entry.Path $Hash
    $superseded = @(if ($Entry.PSObject.Properties['Superseded']) { @($Entry.Superseded) })
    $superseded += [pscustomobject]@{ OriginalHash = $Entry.OriginalHash; BackupFile = $Entry.BackupFile; RebasedUtc = [DateTime]::UtcNow.ToString('o'); Reason = $Reason }
    Set-EntryField $Entry 'Superseded' $superseded
    $Entry.OriginalHash = $Hash; $Entry.AppliedHash = $Hash; $Entry.BackupFile = $backupFile; $Entry.PendingHash = ''
    Set-EntryField $Entry 'ReapplyPending' $ReapplyPending
}

function Save-ThemeIcon([string]$Directory, [string]$Theme, [string]$Application, [byte[]]$Icon, [string]$ExpectedFile) {
    # Writes the bytes of an icon into BetterIcon's icon folder.
    $file = [BetterIcon.Windows.IconFile]::Name($Theme, $Application, $Icon)
    # Asked for one particular icon: other artwork makes another file, so nothing is written.
    if ($ExpectedFile -and $file -cne $ExpectedFile) { return $null }
    $path = Join-Path (Join-Path $Directory 'icons') $file
    try { [BetterIcon.Windows.IconFile]::Save($path, $Icon) } catch { throw (Get-FailureText $_) }
    [pscustomobject]@{ IconFile = $file; Path = $path }
}

function Set-ExpectedReplacement($State, $Entry, $Next, [string]$Application, [string]$Directory, [string]$IconFile, [string]$Theme, [string]$CurrentHash) {
    # The record names the replacement BEFORE the real shortcut is touched, so that either old or new bytes are recoverable after an
    # interrupted write. A shortcut that has no record gets one, and a backup. Gives the record.
    if ($Next.Failure) { throw $Next.Failure }
    if (-not $Entry) {
        $id = Get-PathId $Next.Shortcut
        $Entry = [pscustomobject]@{ Id = $id; Path = $Next.Shortcut; Application = $Application; OriginalHash = $CurrentHash; BackupFile = (Save-ShortcutBackup $Directory $id $Next.Shortcut $CurrentHash);
            AppliedHash = $CurrentHash; PendingHash = ''; IconFile = ''; Theme = '' }
        $State.Entries = @($State.Entries) + $Entry
    }
    $Entry.PendingHash = $Next.Digest; $Entry.IconFile = $IconFile; $Entry.Theme = $Theme
    # The record names the app whose art the shortcut now has, as after the user added the shortcut's app.
    if ($Application -and $Entry.PSObject.Properties['Application'] -and [string]$Entry.Application -cne $Application) { $Entry.Application = $Application }
    $Entry
}

function Complete-Replacement($Entry, $Next, [string]$CurrentHash, [string]$Directory) {
    # Once the records on the disk name both, the shortcut is replaced.
    $Next.Place($CurrentHash)
    # A program that is newer than this was replaced since (ShortcutFacts.Together).
    try { [IO.File]::SetCreationTimeUtc((Join-Path $Directory "backups\$($Entry.BackupFile)"), [DateTime]::UtcNow) } catch { Write-Verbose "Kept shortcut: $($_.Exception.Message)" }
    $Entry.AppliedHash = $Entry.PendingHash; $Entry.PendingHash = ''
    if ($Entry.PSObject.Properties['ReapplyPending']) { $Entry.PSObject.Properties.Remove('ReapplyPending') }
}

function Set-ShortcutIcon($State, $Entry, [string]$Shortcut, [string]$Application, [string]$Directory, $Icon, [string]$Theme, [string]$CurrentHash) {
    # One shortcut, as a re-apply changes them. An Apply does each step for all of its shortcuts together.
    $next = [BetterIcon.Windows.NextShortcut]::Make([string[]]@($Shortcut), [string[]]@($Icon.Path), [bool[]]@([bool]$Entry))[0]
    if ($next.Same) { return $Entry }
    $Entry = Set-ExpectedReplacement $State $Entry $next $Application $Directory $Icon.IconFile $Theme $CurrentHash
    Write-State $State $Directory
    Complete-Replacement $Entry $next $CurrentHash $Directory
    Write-State $State $Directory
    [BetterIcon.Windows.ShellLink]::Notify($Shortcut)
    $Entry
}

function Install-BetterIconTheme {
    [CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'Medium')]
    param([Parameter(Mandatory)][string]$Theme,
        [ValidateSet('CurrentUser','AllUsers')][string]$Scope = 'CurrentUser',
        [string[]]$ShortcutDirectory, [string]$Repository = $script:RepositoryRoot, [string]$StateDirectory,
        [object[]]$ExpectedPlan,
        # Only the shortcuts of these apps: the others, and the pack that later shortcuts get, stay as they are.
        [ValidateNotNullOrEmpty()][ValidateScript({ [bool](Get-CanonicalApplication $_) })][string[]]$Application,
        # As for Get-BetterIconPlan.
        [string]$PackFolder)
    # Shortcuts that appear after this moment are new to this Apply.
    $started = [DateTime]::UtcNow
    $some = @{}; if ($Application) { $some.Application = $Application }
    $plan = @(Get-BetterIconPlan -Theme $Theme -Scope $Scope -ShortcutDirectory $ShortcutDirectory -Repository $Repository -StateDirectory $StateDirectory -PackFolder $PackFolder @some)
    if ($PSBoundParameters.ContainsKey('ExpectedPlan') -and -not (Test-SamePlan $ExpectedPlan $plan)) { throw 'Your apps changed while this window was open. No icons changed. Choose Apply icons again.' }
    $directory = if ($StateDirectory) { Get-FullPath $StateDirectory } else { Get-BetterIconStateDirectory $Scope }
    $ready = @($plan | Where-Object Status -eq 'Ready')
    foreach ($item in @($plan | Where-Object Status -ne 'Ready')) { New-Result $item.Shortcut $item.Status $item.Reason }
    if (-not $ready.Count) { return }
    if (-not $PSCmdlet.ShouldProcess("$($ready.Count) $Scope shortcut(s)", "Apply theme $Theme (backups: $directory)")) {
        foreach ($item in $ready) { New-Result $item.Shortcut 'Preview' $item.Icon }
        return
    }
    Start-IconsAhead $ready
    $icons = $script:IconsAhead; $script:IconsAhead = $null
    $lock = Open-StateLock $directory $Scope
    try {
        $state = Read-State $directory $Scope
        foreach ($folder in 'backups','icons') { $path = Join-Path $directory $folder; Assert-RegularPath $path; $null = [IO.Directory]::CreateDirectory($path) }
        $places = Get-ShortcutPlaces $Scope $null $directory
        [BetterIcon.Windows.NextShortcut]::RemoveLeft([string[]]$ready.Shortcut, $places)
        $entries = @{}; foreach ($entry in $state.Entries) { $entries[$entry.Id] = $entry }
        # Each shortcut's result, told in the order of the plan once all are done, and the saved icon of each app.
        $results = @{}; $saved = @{}
        $fail = { param($Item, $Record) $results[$Item.Shortcut] = New-Result $Item.Shortcut 'Failed' (Get-FailureText $Record) }
        $work = @(foreach ($item in $ready) {
            try {
                Assert-RegularPath $item.Shortcut; Assert-RegularPath $item.Icon
                $hash = Get-FileDigest $item.Shortcut
                if ($hash -cne $item.OriginalHash) { throw 'Shortcut changed while the icons were applied. Left as it is.' }
                $entry = $entries[(Get-PathId $item.Shortcut)]
                $rebase = ''
                if ($entry -and -not (Test-OwnedHash $entry $hash)) {
                    # An app update or a person put the app's own icon back: save that shortcut as the new original first.
                    $change = (Get-ShortcutFacts $entry $places).Change($script:Known, $false)
                    if ($change -in 'Updated','Reverted') { $rebase = $change }
                    elseif ($change -eq 'InFlux') { throw $script:ReapplyText.Busy }
                    else { throw 'Shortcut changed after installation. Left untouched; original backup retained.' }
                }
                # The chosen pack's icon is ready before the record changes, so artwork that cannot be converted
                # leaves the record as it was. The icon follows at once, so the rebased record waits for nothing:
                # if Windows refuses the write, the record stays at the shortcut as it is, with no earlier pack queued.
                if (-not $saved.ContainsKey($item.Application)) { $saved[$item.Application] = Save-ThemeIcon $directory $item.Theme $item.Application $icons.Of($item.Icon) }
                [pscustomobject]@{ Row = $item; Entry = $entry; Hash = $hash; Rebase = $rebase; Icon = $saved[$item.Application]; Next = $null }
            }
            catch { & $fail $item $_ }
        })
        $next = if ($work.Count) { [BetterIcon.Windows.NextShortcut]::Make([string[]]$work.Row.Shortcut, [string[]]$work.Icon.Path, [bool[]]@(foreach ($one in $work) { [bool]$one.Entry })) }
        $accepted = New-Object 'Collections.Generic.List[string]'; $journal = $false
        $replace = @(for ($i = 0; $i -lt $work.Count; $i++) {
            $one = $work[$i]; $one.Next = $next[$i]
            try {
                if ($one.Rebase) { Update-ShortcutRecord $one.Entry $directory $one.Hash $one.Rebase $false; $journal = $true }
                if ($one.Entry) {
                    $null = Get-BackupPath $one.Entry $directory
                    # An earlier change had replaced this one and could not write that down any more. The record names what is there now, before
                    # it names the next: either is BetterIcon's then, whatever becomes of this change.
                    if ($one.Entry.PendingHash -ceq $one.Hash) { $one.Entry.AppliedHash = $one.Hash; $one.Entry.PendingHash = '' }
                }
                if ($one.Next.Same) { $accepted.Add([string]$one.Row.Application); $results[$one.Row.Shortcut] = New-Result $one.Row.Shortcut 'Unchanged' 'This theme is already applied.'; continue }
                $one.Entry = Set-ExpectedReplacement $state $one.Entry $one.Next $one.Row.Application $directory $one.Icon.IconFile $one.Row.Theme $one.Hash
                $journal = $true; $one
            }
            catch { & $fail $one.Row $_ }
        })
        # One journal for all of them, before the first shortcut is replaced.
        if ($journal) { Write-State $state $directory 'No icons changed. Choose Apply icons again.' }
        foreach ($one in $replace) {
            try {
                Complete-Replacement $one.Entry $one.Next $one.Hash $directory
                $accepted.Add([string]$one.Row.Application); $results[$one.Row.Shortcut] = New-Result $one.Row.Shortcut 'Applied' $one.Row.Theme
            }
            catch { & $fail $one.Row $_ }
        }
        if ($accepted.Count) {
            # Shortcuts an installer adds after this Apply get the same pack (see Get-ReapplyWork), also for
            # apps that had been set back to their own icon one at a time and now carry the pack again.
            $null = Set-KeepOriginal $state @() @($accepted)
            if (-not $Application) { Set-EntryField $state 'LastApply' ([pscustomobject]@{ Theme = [string]$ready[0].Theme; Utc = $started.ToString('o') }) }
            Write-State $state $directory 'Your icons changed. Choose Apply icons again.'
        }
        foreach ($item in $ready) { $results[$item.Shortcut]; if ($results[$item.Shortcut].Status -eq 'Applied') { [BetterIcon.Windows.ShellLink]::Notify($item.Shortcut) } }
    }
    finally { $lock.Dispose() }
}

function Read-ReapplyState([string]$Directory, [string]$Scope) {
    # No manifest, or one that names the other scope (a shared fixture folder), means no records here.
    try { if ($null -eq [BetterIcon.Windows.ShortcutRecord]::Read((Get-ShortcutPlaces $Scope $null $Directory))) { return $null } } catch { throw (Get-FailureText $_) }
    Read-State $Directory $Scope
}

function ConvertTo-UtcTime($Value) {
    if ($Value -is [DateTime]) { return $Value.ToUniversalTime() }
    [DateTime]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
}

function Test-SkipItem([string]$Path, [string]$Hash, [object[]]$Skip) {
    foreach ($item in @($Skip | Where-Object { $null -ne $_ })) {
        if ([string]$item.Path -ieq $Path -and (-not $item.Hash -or [string]$item.Hash -ceq $Hash)) { return $true }
    }
    return $false
}

function Get-InstallerApplication([string]$Name) {
    # The ArtCraft app that a Windows Installer package or product names, such as
    # "solidcraft-0.45.0-windows-x64.msi" or "SolidCraft". Unlike a shortcut name, "setup" is allowed here.
    if ([string]::IsNullOrWhiteSpace($Name)) { return }
    $leaf = $Name.Trim()
    if ($leaf -match '[\\/]') { $leaf = [IO.Path]::GetFileName($leaf) }
    if ($leaf -match '(?i)\.(msi|msp|exe)$') { $leaf = [IO.Path]::GetFileNameWithoutExtension($leaf) }
    foreach ($app in $script:Applications) {
        # An added app's installer is not looked for: its shortcuts are the ones the user chose.
        if ($script:CustomApplications.ContainsKey($app)) { continue }
        $pattern = if ($app -eq 'CraftAnything') { 'Craft[\s_-]*Anything' } elseif ($app -eq 'ArtCraftLauncher') { 'ArtCraft[\s_-]*Launcher' } else { [regex]::Escape($app) }
        if ($leaf -match "(?i)^$pattern(?:[\s_.-].*)?`$") { return $app }
    }
}

function Get-InstallerSessions([DateTime]$Since) {
    # Windows Installer transactions from the Application log. Event 1040 begins one and 1042 ends it, both
    # naming the package and the client process; 1033 and 1035 inside it name each product it installed or
    # reconfigured. Reading the log needs no administrator rights. The tray's fixture mode and the tests
    # name a JSON file of sessions instead.
    $file = $env:BETTERICON_INSTALLER_LOG_FILE
    if ($file) {
        if (-not [IO.File]::Exists($file)) { return }
        # Windows PowerShell passes a JSON array down the pipeline as one object. Keep it, then list its items.
        $parsed = Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($item in @($parsed)) {
            if ($null -eq $item) { continue }
            [pscustomobject]@{ Start = (ConvertTo-UtcTime $item.Start); End = (ConvertTo-UtcTime $item.End); Names = @(@($item.Names) | ForEach-Object { [string]$_ }) }
        }
        return
    }
    $from = $Since.ToUniversalTime().AddMinutes(-10).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    $query = "*[System[Provider[@Name='MsiInstaller'] and (EventID=1040 or EventID=1042 or EventID=1033 or EventID=1035) and TimeCreated[@SystemTime>='$from']]]"
    $open = @{}; $sessions = New-Object 'Collections.Generic.List[object]'
    $reader = $null
    # A log that cannot be read gives no sessions, so nothing new is themed. The reason stays for the checks to see.
    $script:InstallerLogError = $null
    try {
        $reader = [Diagnostics.Eventing.Reader.EventLogReader]::new([Diagnostics.Eventing.Reader.EventLogQuery]::new('Application', [Diagnostics.Eventing.Reader.PathType]::LogName, $query))
        while ($null -ne ($record = $reader.ReadEvent())) {
            try {
                $values = @($record.Properties | ForEach-Object { [string]$_.Value })
                if (-not $values.Count -or $null -eq $record.TimeCreated) { continue }
                $when = ([DateTime]$record.TimeCreated).ToUniversalTime()
                $key = $values[0] + '|' + $(if ($values.Count -gt 1) { $values[1] } else { '' })
                if ($record.Id -eq 1040) {
                    # A transaction that never logged its end is counted for ten minutes.
                    $session = [pscustomobject]@{ Start = $when; End = $when.AddMinutes(10); Names = (New-Object 'Collections.Generic.List[string]') }
                    $session.Names.Add($values[0]); $open[$key] = $session; $sessions.Add($session)
                }
                elseif ($record.Id -eq 1042) { if ($open.ContainsKey($key)) { $open[$key].End = $when; $open.Remove($key) } }
                else { foreach ($session in @($open.Values)) { $session.Names.Add($values[0]) } }
            }
            finally { $record.Dispose() }
        }
    }
    catch { $script:InstallerLogError = $_.Exception.Message; Write-Verbose "Cannot read the Windows Installer log: $($_.Exception.Message)" }
    finally { if ($null -ne $reader) { $reader.Dispose() } }
    foreach ($session in $sessions) { [pscustomobject]@{ Start = $session.Start; End = $session.End; Names = @($session.Names) } }
}

function Test-InstallerEvidence($File, [string]$Application, [object[]]$Sessions) {
    # The app's own Windows Installer transaction was running when the shortcut was created. Creating a
    # shortcut takes a person longer than these few seconds of slack, and none of them happens inside the app's install.
    $created = $File.CreationTimeUtc
    foreach ($session in @($Sessions | Where-Object { $null -ne $_ })) {
        if ($created -lt $session.Start.AddSeconds(-2) -or $created -gt $session.End.AddSeconds(10)) { continue }
        foreach ($name in @($session.Names)) { if ((Get-InstallerApplication $name) -ieq $Application) { return $true } }
    }
    return $false
}

function Set-KeepOriginal($State, [string[]]$Add, [string[]]$Remove) {
    # Apps the user set back to their own icon one at a time. Shortcuts that appear for them later keep the
    # app's icon until an Apply gives that app a pack icon again. Returns whether the list changed.
    # Names are kept in each app's own spelling, whatever case the caller used.
    $current = @(if ($State.PSObject.Properties['KeepOriginal']) { foreach ($app in @($State.KeepOriginal)) { if ($app -is [string]) { Get-CanonicalApplication $app } } })
    $adding = @(foreach ($app in @($Add)) { Get-CanonicalApplication $app }); $removing = @(foreach ($app in @($Remove)) { Get-CanonicalApplication $app })
    $next = @(@($current) + $adding | Where-Object { $_ -and $removing -cnotcontains $_ } | Sort-Object -Unique)
    if (($current -join ',') -ceq ($next -join ',')) { return $false }
    Set-EntryField $State 'KeepOriginal' $next
    return $true
}

function Get-DarwinTarget([string]$Identity) {
    $parts = $Identity.Split('|')
    if ($parts.Count -lt 3) { return '' }
    $parts[1] + '|' + $parts[2]
}

function Find-MovedShortcut($Entry, [string]$Scope, [string]$Application, $Backup) {
    # Scopes are independent, so a shortcut that an update moved to the other scope is reported, not themed.
    $other = if ($Scope -eq 'AllUsers') { 'CurrentUser' } else { 'AllUsers' }
    $own = @(Get-ShortcutRoots $Scope); $others = @(Get-ShortcutRoots $other)
    $name = [IO.Path]::GetFileName($Entry.Path)
    $candidates = New-Object 'Collections.Generic.List[string]'
    for ($i = 0; $i -lt $own.Count -and $i -lt $others.Count; $i++) {
        $root = (Get-FullPath $own[$i]).TrimEnd('\') + '\'
        if ($Entry.Path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { $candidates.Add((Join-Path $others[$i] $Entry.Path.Substring($root.Length))) }
    }
    foreach ($root in $others) { $candidates.Add((Join-Path $root $name)) }
    foreach ($candidate in $candidates) {
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
        try {
            $link = Read-LinkFacts $candidate
            if ($script:Known.Starts($Application, $link.Exe, $link.Arguments) -or ($null -ne $Backup -and $Backup.Exe -ieq $link.Exe -and $Backup.Arguments -ceq $link.Arguments)) { return $candidate }
        }
        catch { Write-Verbose "Cannot read $candidate`: $($_.Exception.Message)" }
    }
}

function Get-PackArtwork([string]$Theme, [string]$Application, [string]$Repository, [string]$PackDirectory, [hashtable]$Cache) {
    # A pack's artwork for one app, from the packs on this computer: personal packs in PackDirectory, the others
    # from the repository or the downloaded packs. Nothing when the pack or its artwork for the app is not there.
    if (-not $Theme -or -not $Application) { return $null }
    if (-not $Cache.ContainsKey($Theme)) {
        $Cache[$Theme] = $null
        try {
            $repository = if ($PackDirectory -and $Theme -cmatch '^[a-f0-9]{32}/[a-f0-9]{32}$') { $PackDirectory } else { $Repository }
            $selected = Resolve-Theme $Theme $repository; $problems = @{}
            $Cache[$Theme] = [pscustomobject]@{ Id = $selected.Id; Map = (Get-IconMap $selected $problems); Problems = $problems }
        }
        catch { Write-Verbose "The pack $Theme is not available: $($_.Exception.Message)" }
    }
    $pack = $Cache[$Theme]
    if ($null -eq $pack -or -not $pack.Map.ContainsKey($Application) -or @($pack.Map[$Application]).Count -ne 1) { return $null }
    [pscustomobject]@{ Theme = $pack.Id; Source = @($pack.Map[$Application])[0] }
}

function Get-NewShortcutArtwork($State, [string]$Directory, [string]$Application, [string]$Theme, [string]$Repository, [string]$PackDirectory, [hashtable]$Cache) {
    # The pack applied last in this scope, the same artwork Apply would use. A record of the same app
    # and pack already holds its converted icon.
    foreach ($entry in @($State.Entries)) {
        if ((Get-EntryApplication $entry) -ieq $Application -and [string]$entry.Theme -ceq $Theme -and (Test-RecordedIcon $entry $Directory)) {
            return [pscustomobject]@{ Theme = $Theme; IconFile = $entry.IconFile; Source = ''; Problem = '' }
        }
    }
    $art = Get-PackArtwork $Theme $Application $Repository $PackDirectory $Cache
    if ($null -eq $art) {
        # A WebP that is damaged is not in the map. One that can't be used for another reason is left out without a word, as before.
        $problem = if ($null -ne $Cache[$Theme]) { [string]$Cache[$Theme].Problems[$Application] } else { '' }
        if (-not [BetterIcon.Windows.ArtworkFile]::IsDamage($problem)) { return $null }
        $art = [pscustomobject]@{ Theme = $Cache[$Theme].Id; Source = '' }
    }
    else { $problem = [string](Get-ArtworkProblem $art.Source) }
    if ($problem) {
        # The image may have been chosen again since that Apply.
        $present = Get-PresentRevision $Theme $PackDirectory
        $now = if ($present) { Get-PackArtwork $present $Application $Repository $PackDirectory $Cache } else { $null }
        if ($null -ne $now -and -not (Get-ArtworkProblem $now.Source)) { $art = $now; $problem = '' }
    }
    [pscustomobject]@{ Theme = $art.Theme; IconFile = ''; Source = $art.Source; Problem = $problem }
}

function Get-PresentRevision([string]$Theme, [string]$PackDirectory) {
    # The revision a personal pack has now, as it was edited since $Theme. Nothing when it wasn't, or is gone.
    if (-not $PackDirectory -or $Theme -cnotmatch '^([a-f0-9]{32})/([a-f0-9]{32})$') { return '' }
    $id = $Matches[1]; $revision = $Matches[2]
    try {
        $list = Get-Content -LiteralPath (Join-Path $PackDirectory 'library.json') -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
        foreach ($group in 'Packs','FileOnlyPacks','MorePacks') {
            if (-not $list.PSObject.Properties[$group]) { continue }
            foreach ($pack in @($list.$group)) {
                if ($null -eq $pack -or -not $pack.PSObject.Properties['Id'] -or -not $pack.PSObject.Properties['Revision'] -or $pack.Id -cne $id) { continue }
                if (($pack.PSObject.Properties['Removed'] -and $pack.Removed) -or $pack.Revision -cnotmatch '^[a-f0-9]{32}$' -or $pack.Revision -ceq $revision) { return '' }
                return $id + '/' + $pack.Revision
            }
        }
    }
    catch { Write-Verbose "Cannot read the list of packs: $($_.Exception.Message)" }
    ''
}

function Get-RecordIcon($Entry, [string]$Directory, [string]$Scope, [string]$Repository, [string]$PackDirectory, [hashtable]$Cache) {
    # The icon a re-apply puts on a record's shortcut: the saved icon, which keeps working after the pack was
    # edited, updated or removed, once its contents match the digest in its name. An administrator pass for shared
    # shortcuts first makes that icon again from the record's pack when the pack is on this computer, which also
    # repairs a saved file someone changed. Icons another account put into the shared folder before BetterIcon
    # protected it were moved aside then (Repair-SharedStateAcl), so no record can name one.
    if ($Scope -eq 'AllUsers' -and $Entry.IconFile -and $Entry.IconFile -match '-[0-9a-f]{16}\.ico$') {
        $application = [string](Get-EntryApplication $Entry)
        $art = Invoke-InWebpScope $Scope { Get-PackArtwork ([string]$Entry.Theme) $application $Repository $PackDirectory $Cache }
        if ($null -ne $art) {
            try { $icon = Save-ThemeIcon $Directory ([string]$Entry.Theme) $application (Get-BetterIconBytes $art.Source) ([string]$Entry.IconFile); if ($null -ne $icon) { return $icon } }
            catch { Write-Verbose "Cannot make the icon of $($Entry.Path) again: $($_.Exception.Message)" }
        }
    }
    if (-not (Test-RecordedIcon $Entry $Directory)) { return $null }
    [pscustomobject]@{ IconFile = [string]$Entry.IconFile; Path = (Join-Path (Join-Path $Directory 'icons') $Entry.IconFile) }
}

function Test-OriginalIconsChosen($State) {
    # Restore app defaults chose the original icons for this scope. A pack guessed from an earlier version's
    # records (Derived) is no such choice, even when no pack could be guessed.
    $last = if ($State.PSObject.Properties['LastApply']) { $State.LastApply } else { $null }
    [bool]($null -ne $last -and -not $last.Theme -and -not ($last.PSObject.Properties['Derived'] -and $last.Derived))
}

function Get-KeptApplications($State) { @(if ($State.PSObject.Properties['KeepOriginal']) { @($State.KeepOriginal) | Where-Object { $_ } }) }

function Test-ReleasedRecord($State, $Facts, $Legacy) {
    # An update brought back the app's own icon on a record the user had already asked to keep that way, so the
    # record is let go instead of themed again: Restore app defaults chose the original icons for this scope, or
    # this app was restored on its own, perhaps while this shortcut was missing. A record an earlier version of
    # BetterIcon had already seen changed when it last wrote the records, refused by its Apply or left by its
    # Restore, is let go too: it waits for the next Apply instead of getting an older pack back. So is the shortcut of
    # another program that had an added app's icon by mistake: it never gets that again. An icon that was chosen for one
    # app after all had their own ones back is newer than that, and stays.
    if ((Test-OriginalIconsChosen $State) -and $Facts.Since -le (ConvertTo-UtcTime $State.LastApply.Utc)) { return $true }
    if ($script:Known.IsStray([string]$Facts.Application, $Facts.Link)) { return $true }
    if ((Get-KeptApplications $State) -contains [string]$Facts.Application) { return $true }
    return [bool]($null -ne $Legacy -and -not $Facts.Owned -and $Facts.Written -le $Legacy)
}

function Get-ReapplyWork([string]$Scope, [string]$Directory, $State, [string[]]$Roots, [string[]]$SkipApplication,
    [string]$Repository, [string]$PackDirectory, [bool]$FindMoved, [bool]$NoNewShortcuts, $Legacy) {
    $places = Get-ShortcutPlaces $Scope $null $Directory
    $busy = [bool](Test-InstallerBusy)
    $reader = Get-ShortcutReader { $busy }.GetNewClosure()
    $pins = $places.Pins
    $last = if ($State.PSObject.Properties['LastApply']) { $State.LastApply } else { $null }
    $since = if ($null -ne $last) { ConvertTo-UtcTime $last.Utc } else { [DateTime]::UtcNow }
    $sessions = $null
    $claimed = @{}
    foreach ($entry in @($State.Entries)) { $claimed[(Get-FullPath $entry.Path).ToLowerInvariant()] = $true }
    $missing = New-Object 'Collections.Generic.List[object]'
    foreach ($entry in @($State.Entries)) {
        $facts = Get-ShortcutFacts $entry $places $reader -Background
        $change = $facts.Change($script:Known, $true)
        # Taskbar pins change only through Apply and Restore. Windows rewrites them, and a person pins an app
        # again, so a pass never writes one. A pin of a program that is no longer installed still gets its hint.
        if ([IO.Path]::GetDirectoryName($entry.Path) -ieq $pins) {
            if ($change -eq 'Stale') { [pscustomobject]@{ Kind = 'Record'; Entry = $entry; Path = $entry.Path; Application = $facts.Application; Change = $change; Hash = $facts.Hash; Detail = ''; Artwork = $null; Fresh = $false; Release = $false } }
            continue
        }
        if ($change -eq 'Owned') { continue }
        if ($change -eq 'Missing') { $missing.Add($entry); continue }
        $release = $change -eq 'Updated' -and (Test-ReleasedRecord $State $facts $Legacy)
        [pscustomobject]@{ Kind = 'Record'; Entry = $entry; Path = $entry.Path; Application = $facts.Application; Change = $change; Hash = $facts.Hash;
            Detail = $(if ($release) { 'Released' } else { '' }); Artwork = $null; Fresh = ($change -eq 'InFlux'); Release = $release }
    }
    $originals = Test-OriginalIconsChosen $State
    $kept = Get-KeptApplications $State
    foreach ($entry in $missing) {
        $app = Get-EntryApplication $entry
        $folder = [IO.Path]::GetDirectoryName($entry.Path)
        $backup = $null
        try { $backup = Read-LinkFacts (Get-BackupPath $entry $Directory) } catch { $backup = $null }
        # Renamed: one unrecorded shortcut beside it that the app's own installer wrote and that starts the same
        # program. An empty icon location alone proves nothing, because Explorer's "Create shortcut" writes none
        # either. So the new file needs the signs a new shortcut needs: the installer's exact name, not a copy of
        # an older file, and that app's own Windows Installer transaction running as it appeared. Nothing is
        # adopted for an app kept at its own icon, or while the original icons are chosen.
        $alone = @($missing | Where-Object { $_.Id -cne $entry.Id -and (Get-EntryApplication $_) -ieq $app -and [IO.Path]::GetDirectoryName($_.Path) -ieq $folder }).Count -eq 0
        $found = @()
        if (-not $originals -and $kept -notcontains $app -and $alone -and $null -ne $backup -and (Test-RecordedIcon $entry $Directory) -and (Test-Path -LiteralPath $folder -PathType Container)) {
            $names = @(Get-InstallerShortcutNames $app)
            $found = @(foreach ($file in @(Get-ChildItem -LiteralPath $folder -File -Filter '*.lnk' -Force -ErrorAction SilentlyContinue)) {
                if ($claimed.ContainsKey($file.FullName.ToLowerInvariant()) -or (Get-AppName $file.BaseName) -ine $app -or $names -notcontains $file.BaseName) { continue }
                if ($file.LastWriteTimeUtc -lt $file.CreationTimeUtc.AddSeconds(-2) -or ($null -ne $Legacy -and $file.LastWriteTimeUtc -le $Legacy)) { continue }
                try {
                    $link = Read-LinkFacts $file.FullName
                    $written = -not $link.IconPath -or $link.ShowsInstallerIcon
                    $same = if ($backup.Identity) { $link.Identity -and (Get-DarwinTarget $link.Identity) -ceq (Get-DarwinTarget $backup.Identity) }
                        else { $link.Exe -and $link.Exe -ieq $backup.Exe -and $link.Arguments -ceq $backup.Arguments }
                    if (-not ($written -and $same)) { continue }
                    if ($null -eq $sessions) { $sessions = @(Get-InstallerSessions $since) }
                    if (Test-InstallerEvidence $file $app $sessions) { $file }
                }
                catch { Write-Verbose "Cannot read $($file.FullName): $($_.Exception.Message)" }
            })
        }
        if ($found.Count -eq 1) {
            $claimed[$found[0].FullName.ToLowerInvariant()] = $true
            $fresh = $busy -or [BetterIcon.Windows.ShortcutFacts]::Fresh($found[0].LastWriteTimeUtc)
            [pscustomobject]@{ Kind = 'Renamed'; Entry = $entry; Path = $found[0].FullName; Application = $app; Change = 'Renamed'; Hash = (Get-FileDigest $found[0].FullName);
                Detail = "Renamed from $($entry.Path)"; Artwork = $null; Fresh = $fresh; Release = $false }
            continue
        }
        # A hint only. Explicit shortcut folders (fixtures) have no matching folder in the other scope.
        $moved = if ($FindMoved) { Find-MovedShortcut $entry $Scope $app $backup }
        if ($moved) { [pscustomobject]@{ Kind = 'Moved'; Entry = $entry; Path = $entry.Path; Application = $app; Change = 'Moved'; Hash = ''; Detail = $moved; Artwork = $null; Fresh = $false; Release = $false } }
    }
    # New shortcuts get the pack applied last in this scope. The installer signs used above say who rewrote
    # a shortcut BetterIcon had themed. They say nothing about a file BetterIcon never saw: Explorer's own
    # "Create shortcut" also writes no icon, and a drag from Start copies an installer's shortcut whole.
    # So a new shortcut is themed only when every rule below holds, and each rule keeps out something a
    # person makes. WINDOWS.md, "New ArtCraft shortcuts", lists them.
    if ($NoNewShortcuts -or $null -eq $last -or -not $last.Theme) { return }
    # Apps the user set back to their own icon one at a time, here or in the tray, keep it on new shortcuts too.
    $keep = @(@($kept) + @($SkipApplication) | Where-Object { $_ })
    $excluded = [string[]]@(Get-ExcludedShortcutRoots)
    $cache = @{}
    foreach ($root in @($Roots)) {
        if (-not (Test-Path -LiteralPath $root -PathType Container)) { continue }
        foreach ($file in @(Get-RegularFiles (Get-FullPath $root) '.lnk' | Sort-Object FullName)) {
            $key = $file.FullName.ToLowerInvariant()
            if ($claimed.ContainsKey($key)) { continue }
            $claimed[$key] = $true
            # Not a taskbar pin and not a Startup entry.
            if ($file.DirectoryName -ieq $pins -or [BetterIcon.Windows.FileFacts]::Under($file.FullName, $excluded)) { continue }
            # 1. The exact name the app's installer uses. Explorer names a person's shortcuts and copies
            #    "... - Shortcut", "... - Copy" or "... (2)", and a personal launcher has a name of its own.
            $app = Get-AppName $file.BaseName
            if (-not $app -or @(Get-InstallerShortcutNames $app) -notcontains $file.BaseName -or $keep -contains $app) { continue }
            # 2. Created after the last Apply. A copy keeps its source's write time, so it is older than its creation.
            if ($file.CreationTimeUtc -le $since -or $file.LastWriteTimeUtc -lt $file.CreationTimeUtc.AddSeconds(-2)) { continue }
            try { $link = Read-LinkFacts $file.FullName } catch { continue }
            # 3. It starts that app's own program, with no arguments. A special launcher is left to its maker.
            if (-not $link.Resolved -or $link.Arguments -or (Get-AppName ([IO.Path]::GetFileNameWithoutExtension($link.Exe))) -ine $app) { continue }
            # 4. It shows the app's own icon as an installer writes it: none of its own, or one in a Windows
            #    Installer cache. An icon somebody chose, BetterIcon's included, stays.
            if ($link.IconPath -and -not $link.ShowsInstallerIcon) { continue }
            # 5. The app's own Windows Installer transaction was running when the file was created, as the
            #    Application log records it. This holds whether or not BetterIcon was running at the time.
            if ($null -eq $sessions) { $sessions = @(Get-InstallerSessions $since) }
            if (-not (Test-InstallerEvidence $file $app $sessions)) { continue }
            # 6. The applied pack draws this app, as this scope can read it.
            $artwork = Invoke-InWebpScope $Scope { Get-NewShortcutArtwork $State $Directory $app ([string]$last.Theme) $Repository $PackDirectory $cache }
            if ($null -eq $artwork) { continue }
            $fresh = $busy -or [BetterIcon.Windows.ShortcutFacts]::Fresh($file.LastWriteTimeUtc)
            [pscustomobject]@{ Kind = 'New'; Entry = $null; Path = $file.FullName; Application = $app; Change = 'New'; Hash = (Get-FileDigest $file.FullName); Detail = ''; Artwork = $artwork; Fresh = $fresh; Release = $false }
        }
    }
}

function Get-ReapplyRow($Item, [string]$Scope, [string]$Status, [string]$Message, [string]$Hash) {
    $detail = if ($Item.Change -in 'Edited','Custom','Replaced') { $Item.Change } else { [string]$Item.Detail }
    [pscustomobject]@{ Shortcut = $Item.Path; Status = $Status; Message = $Message; Application = $Item.Application; Scope = $Scope;
        Change = $(if ($Item.Change -eq 'Renamed') { 'Updated' } else { $Item.Change }); Hash = $(if ($PSBoundParameters.ContainsKey('Hash')) { $Hash } else { $Item.Hash }); Detail = $detail }
}

function Get-ItemProblem($Item) { if ($null -ne $Item.Artwork -and $Item.Artwork.PSObject.Properties['Problem']) { [string]$Item.Artwork.Problem } else { '' } }

function Get-ReapplyStatusRow($Item, [string]$Scope, [bool]$Writable, [object[]]$Skip) {
    # The row a pass reports for an item it does not write.
    $text = $script:ReapplyText
    # A record the user chose to keep at the app's own icon is let go, like one set back by hand.
    if ($Item.Release) { return Get-ReapplyRow $Item $Scope 'Reverted' $(if ($Writable) { $text.Restored } else { $text.Reverted }) }
    switch ($Item.Change) {
        { $_ -in 'Updated','Renamed','New' } {
            if ($Item.Fresh) { return Get-ReapplyRow $Item $Scope 'InFlux' $text.InFlux }
            if (Test-SkipItem $Item.Path $Item.Hash $Skip) { return Get-ReapplyRow $Item $Scope 'Skipped' $text.Skipped }
            if (Get-ItemProblem $Item) { return Get-ReapplyRow $Item $Scope 'Damaged' ($text.Damaged + (Get-ItemProblem $Item)) }
            if (-not $Writable) { return Get-ReapplyRow $Item $Scope 'NeedsAdministrator' $(if ($Item.Change -eq 'New') { $text.NewNeedsAdministrator } else { $text.NeedsAdministrator }) }
            return Get-ReapplyRow $Item $Scope 'Ready' $(if ($Item.Change -eq 'New') { $text.NewReady } else { $text.Ready })
        }
        'Reverted' { return Get-ReapplyRow $Item $Scope 'Reverted' $(if ($Writable) { $text.Restored } else { $text.Reverted }) }
        'Stale' { return Get-ReapplyRow $Item $Scope 'Stale' $text.Stale }
        'Moved' { return Get-ReapplyRow $Item $Scope 'Moved' ($text.Moved -f $Item.Detail) }
        'InFlux' { return Get-ReapplyRow $Item $Scope 'InFlux' $text.InFlux }
        default { return Get-ReapplyRow $Item $Scope 'Changed' $text.Changed }
    }
}

function Get-BetterIconReapplyPlan {
    # Read-only: what a re-apply pass would do after app updates, and shortcuts installed after the last Apply.
    [CmdletBinding()]
    param([ValidateSet('CurrentUser','AllUsers')][string]$Scope = 'CurrentUser', [string]$StateDirectory, [string[]]$ShortcutDirectory,
        [object[]]$Skip, [string[]]$SkipApplication, [switch]$NoNewShortcuts,
        [string]$Repository = $script:RepositoryRoot, [string]$PackDirectory)
    Initialize-BetterIcon
    $directory = if ($StateDirectory) { Get-FullPath $StateDirectory } else { Get-BetterIconStateDirectory $Scope }
    Assert-RegularPath $directory
    $state = Read-ReapplyState $directory $Scope
    if ($null -eq $state) { return }
    $roots = if ($ShortcutDirectory) { @($ShortcutDirectory | ForEach-Object { Get-FullPath $_ }) } else { @(Get-ShortcutRoots $Scope) }
    $writable = $Scope -eq 'CurrentUser' -or (Test-Administrator)
    $legacy = Get-LegacyManifestTime $directory
    foreach ($item in @(Get-ReapplyWork $Scope $directory $state $roots $SkipApplication $Repository $PackDirectory (-not $ShortcutDirectory) ([bool]$NoNewShortcuts) $legacy)) {
        Get-ReapplyStatusRow $item $Scope $writable $Skip
    }
}

function Invoke-BetterIconReapply {
    # Puts each record's own icon back after an app update, releases records a person set back to the
    # app's icon, and gives shortcuts installed after the last Apply the pack applied then.
    [CmdletBinding()]
    param([ValidateSet('CurrentUser','AllUsers')][string]$Scope = 'CurrentUser', [string]$StateDirectory, [string[]]$ShortcutDirectory,
        [object[]]$Skip, [string[]]$SkipApplication, [switch]$NoNewShortcuts,
        [string]$Repository = $script:RepositoryRoot, [string]$PackDirectory)
    Initialize-BetterIcon
    if ($Scope -eq 'AllUsers' -and -not (Test-Administrator)) { throw 'All-users changes require an administrator PowerShell window. Preview with -WhatIf is available without elevation.' }
    $text = $script:ReapplyText
    $directory = if ($StateDirectory) { Get-FullPath $StateDirectory } else { Get-BetterIconStateDirectory $Scope }
    Assert-RegularPath $directory
    $state = Read-ReapplyState $directory $Scope
    if ($null -eq $state) { return }
    # A worker that was ended by force can have left a shortcut half done or, up to 1.42.1, out of its place.
    try { [BetterIcon.Windows.NextShortcut]::RemoveLeft([string[]]@($state.Entries | Where-Object { $_.PendingHash -or -not [IO.File]::Exists($_.Path) } | ForEach-Object Path), (Get-ShortcutPlaces $Scope $null $directory)) }
    catch { Write-Verbose "Cannot look for shortcuts that were left half done: $(Get-FailureText $_)" }
    $roots = if ($ShortcutDirectory) { @($ShortcutDirectory | ForEach-Object { Get-FullPath $_ }) } else { @(Get-ShortcutRoots $Scope) }
    $work = @(Get-ReapplyWork $Scope $directory $state $roots $SkipApplication $Repository $PackDirectory (-not $ShortcutDirectory) ([bool]$NoNewShortcuts) (Get-LegacyManifestTime $directory))
    $writes = New-Object 'Collections.Generic.List[object]'
    foreach ($item in $work) {
        # The skip list stops re-applying only. A record set back to the app's icon, or one the user chose to
        # keep at the app's icon, is still let go.
        if ($item.Change -eq 'Reverted' -or $item.Release -or (-not (Get-ItemProblem $item) -and $item.Change -in 'Updated','Renamed','New' -and -not $item.Fresh -and -not (Test-SkipItem $item.Path $item.Hash $Skip))) { $writes.Add($item) }
        else { Get-ReapplyStatusRow $item $Scope $true $Skip }
    }
    if (-not $writes.Count) { return }
    $lock = Open-StateLock $directory $Scope
    try {
        # Read again under the lock. The earlier version's write time counts only while no write has replaced it.
        $legacy = Get-LegacyManifestTime $directory
        $state = Read-State $directory $Scope
        $places = Get-ShortcutPlaces $Scope $null $directory
        [BetterIcon.Windows.NextShortcut]::RemoveLeft([string[]]@($writes | ForEach-Object Path), $places)
        $packs = @{}
        foreach ($folder in 'backups','icons') { $path = Join-Path $directory $folder; Assert-RegularPath $path; $null = [IO.Directory]::CreateDirectory($path) }
        foreach ($item in $writes) {
            try {
                if ($item.Kind -eq 'Record') {
                    $entry = @($state.Entries | Where-Object Id -ceq $item.Entry.Id) | Select-Object -First 1
                    $facts = if ($entry) { Get-ShortcutFacts $entry $places -Background } else { $null }
                    $change = if ($facts) { $facts.Change($script:Known, $true) } else { 'Missing' }
                    if ($change -cne $item.Change -or $facts.Hash -cne $item.Hash) { Get-ReapplyRow $item $Scope 'InFlux' $text.InFlux; continue }
                    if ($item.Release) {
                        # Let go: no shortcut is written and the backups stay. The decision must still hold now.
                        if (-not (Test-ReleasedRecord $state $facts $legacy)) { Get-ReapplyRow $item $Scope 'InFlux' $text.InFlux; continue }
                        $state.Entries = @($state.Entries | Where-Object Id -cne $entry.Id)
                        Write-State $state $directory
                        Get-ReapplyRow $item $Scope 'Restored' $text.Restored
                        continue
                    }
                    if ($change -eq 'Updated' -and (Test-ReleasedRecord $state $facts $legacy)) { Get-ReapplyRow $item $Scope 'InFlux' $text.InFlux; continue }
                    if ($change -eq 'Reverted') {
                        # A person put the app's own icon back: that counts as restoring this app one at a time. Not so on
                        # the shortcut of another program, which says nothing about the app whose icon it had.
                        $stray = $script:Known.IsStray([string]$facts.Application, $facts.Link)
                        $state.Entries = @($state.Entries | Where-Object Id -cne $entry.Id)
                        if (-not $stray) { $null = Set-KeepOriginal $state @([string](Get-EntryApplication $entry)) @() }
                        Write-State $state $directory
                        Get-ReapplyRow $item $Scope 'Restored' $text.Restored
                        continue
                    }
                    if ($Scope -eq 'AllUsers' -and -not (Test-SharedEntryPath $entry $directory)) { Get-ReapplyRow $item $Scope 'Refused' $text.Guard; continue }
                    if (-not ($facts.Owned -and $facts.Pending)) { Update-ShortcutRecord $entry $directory $facts.Hash 'Updated' $true; Write-State $state $directory }
                    $icon = Get-RecordIcon $entry $directory $Scope $Repository $PackDirectory $packs
                    if ($null -eq $icon) { Get-ReapplyRow $item $Scope 'IconMissing' $text.IconMissing; continue }
                    $done = Set-ShortcutIcon $state $entry $entry.Path (Get-EntryApplication $entry) $directory $icon $entry.Theme $facts.Hash
                    Get-ReapplyRow $item $Scope 'Reapplied' $text.Reapplied $done.AppliedHash
                }
                elseif ($item.Kind -eq 'Renamed') {
                    $old = @($state.Entries | Where-Object Id -ceq $item.Entry.Id) | Select-Object -First 1
                    $id = Get-PathId $item.Path
                    if ($null -eq $old -or (Test-Path -LiteralPath $old.Path) -or @($state.Entries | Where-Object Id -ceq $id).Count -or
                        -not (Test-Path -LiteralPath $item.Path -PathType Leaf) -or (Get-FileDigest $item.Path) -cne $item.Hash) { Get-ReapplyRow $item $Scope 'InFlux' $text.InFlux; continue }
                    $entry = [pscustomobject]@{ Id = $id; Path = $item.Path; Application = $item.Application; OriginalHash = $item.Hash; BackupFile = ''; AppliedHash = $item.Hash;
                        PendingHash = ''; IconFile = $old.IconFile; Theme = $old.Theme
                        Superseded = @([pscustomobject]@{ OriginalHash = $old.OriginalHash; BackupFile = $old.BackupFile; RebasedUtc = [DateTime]::UtcNow.ToString('o'); Reason = "Renamed from $($old.Path)" })
                        ReapplyPending = $true }
                    if ($Scope -eq 'AllUsers' -and -not (Test-SharedEntryPath $entry $directory -Reapply)) { Get-ReapplyRow $item $Scope 'Refused' $text.Guard; continue }
                    $icon = Get-RecordIcon $entry $directory $Scope $Repository $PackDirectory $packs
                    if ($null -eq $icon) { Get-ReapplyRow $item $Scope 'IconMissing' $text.IconMissing; continue }
                    $entry.BackupFile = Save-ShortcutBackup $directory $id $item.Path $item.Hash
                    $state.Entries = @($state.Entries | Where-Object Id -cne $old.Id) + $entry
                    Write-State $state $directory
                    $done = Set-ShortcutIcon $state $entry $entry.Path $item.Application $directory $icon $entry.Theme $item.Hash
                    Get-ReapplyRow $item $Scope 'Reapplied' $text.Reapplied $done.AppliedHash
                }
                else {
                    if (@($state.Entries | Where-Object { $_.Path -ieq $item.Path }).Count -or -not (Test-Path -LiteralPath $item.Path -PathType Leaf) -or
                        (Get-FileDigest $item.Path) -cne $item.Hash) { Get-ReapplyRow $item $Scope 'InFlux' $text.InFlux; continue }
                    $candidate = [pscustomobject]@{ Id = (Get-PathId $item.Path); Path = $item.Path; Application = $item.Application }
                    if ($Scope -eq 'AllUsers' -and -not (Test-SharedEntryPath $candidate $directory)) { Get-ReapplyRow $item $Scope 'Refused' $text.Guard; continue }
                    $artwork = $item.Artwork
                    if ($artwork.IconFile) {
                        if (-not (Test-RecordedIcon ([pscustomobject]@{ IconFile = $artwork.IconFile }) $directory)) { Get-ReapplyRow $item $Scope 'IconMissing' $text.IconMissing; continue }
                        $icon = [pscustomobject]@{ IconFile = $artwork.IconFile; Path = (Join-Path (Join-Path $directory 'icons') $artwork.IconFile) }
                    }
                    else { $icon = Save-ThemeIcon $directory $artwork.Theme $item.Application (Get-BetterIconBytes $artwork.Source) }
                    $done = Set-ShortcutIcon $state $null $item.Path $item.Application $directory $icon $artwork.Theme $item.Hash
                    Get-ReapplyRow $item $Scope 'Applied' $text.Applied $done.AppliedHash
                }
            }
            catch {
                $failure = $_.Exception
                while ($failure.InnerException -and $failure -is [Management.Automation.MethodInvocationException]) { $failure = $failure.InnerException }
                # A sharing violation or a change under the lock means the installer is still at work.
                if ($failure.HResult -in -2147024864, -2147024863 -or $failure.Message -like 'Shortcut changed*' -or $failure.Message.StartsWith($script:RecordsHeld)) { Get-ReapplyRow $item $Scope 'InFlux' $text.InFlux }
                else { Get-ReapplyRow $item $Scope 'Refused' ($text.Refused + $failure.Message) }
            }
        }
    }
    finally { $lock.Dispose() }
}

function Get-EntryApplication($Entry) {
    # The app a record is about (KnownApps.OfRecord), as its shortcut is now.
    $recorded = if ($Entry.PSObject.Properties['Application']) { [string]$Entry.Application } else { [NullString]::Value }
    $script:Known.OfRecord($Entry.Path, $recorded, { param($path) try { [BetterIcon.Windows.ShellLink]::Read($path) } catch { $null } })
}

function Restore-StrayShortcuts([string]$StateDirectory) {
    # The user's own shortcuts that 1.39 to 1.41 gave an added app's icon although they are another program get their own
    # back, without a review. The tray asks once, when it first knows the app's programs. Each row names the app.
    $directory = if ($StateDirectory) { Get-FullPath $StateDirectory } else { Get-BetterIconStateDirectory }
    $apps = @{}
    foreach ($entry in @((Read-State $directory 'CurrentUser').Entries)) { if ($entry.PSObject.Properties['Application']) { $apps[[string]$entry.Path] = [string]$entry.Application } }
    foreach ($row in @(Restore-BetterIcon -StateDirectory $StateDirectory -Stray -Confirm:$false)) { $row | Add-Member -NotePropertyName Application -NotePropertyValue ([string]$apps[$row.Shortcut]) -PassThru }
    # What a shortcut opens can't be told while another program holds the file or while its drive isn't there. It counts as
    # failed then, and the tray asks again.
    foreach ($path in @($apps.Keys)) {
        if (-not $script:Known.Told -or -not $script:Known.IsCustom($apps[$path]) -or -not [IO.File]::Exists($path)) { continue }
        try {
            $link = Read-LinkFacts $path; $drive = if ($link.Exe) { [IO.Path]::GetPathRoot($link.Exe) }
            if (-not $drive -or [IO.Directory]::Exists($drive) -or $script:Known.Starts($apps[$path], $link.Exe, $link.Arguments)) { continue }
        }
        catch { Write-Verbose "Cannot read $path`: $($_.Exception.Message)" }
        New-Result $path 'Failed' 'This shortcut cannot be looked at now.' | Add-Member -NotePropertyName Application -NotePropertyValue $apps[$path] -PassThru
    }
}

function Test-EntrySelected($Entry, [string[]]$Application, [bool]$Stray) {
    # Whether a Restore covers a record: every one, those of these apps, or the strays (KnownApps.IsStray).
    if (-not $Stray) { return [bool](-not $Application -or (Get-EntryApplication $Entry) -in $Application) }
    if (-not $Entry.PSObject.Properties['Application'] -or -not $script:Known.IsCustom([string]$Entry.Application)) { return $false }
    try { return $script:Known.IsStray([string]$Entry.Application, (Read-LinkFacts $Entry.Path)) } catch { return $false }
}

function Restore-BetterIcon {
    [CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'Medium')]
    param([ValidateSet('CurrentUser','AllUsers')][string]$Scope = 'CurrentUser', [string]$StateDirectory, [string]$ExpectedStateHash,
        [ValidateNotNullOrEmpty()][ValidateScript({ [bool](Get-CanonicalApplication $_) })][string[]]$Application,
        # Only the shortcuts of other programs that have an added app's icon (Restore-StrayShortcuts).
        [Parameter(DontShow)][switch]$Stray,
        # The original icons are in use by now, as those of the other scope are back: also where none of these can be restored.
        [Parameter(DontShow)][switch]$Originals)
    Initialize-BetterIcon
    # The parameter accepts any case. Records keep each app's own spelling.
    if ($Application) { $Application = @($Application | ForEach-Object { Get-CanonicalApplication $_ }) }
    $directory = if ($StateDirectory) { Get-FullPath $StateDirectory } else { Get-BetterIconStateDirectory $Scope }
    Assert-RegularPath $directory
    $preview = Read-State $directory $Scope
    $selected = @($preview.Entries | Where-Object { Test-EntrySelected $_ $Application ([bool]$Stray) })
    if (-not $selected.Count) { return }
    $places = Get-ShortcutPlaces $Scope $null $directory
    if (-not $PSCmdlet.ShouldProcess("$($selected.Count) $Scope shortcut(s)", 'Restore original icons and shortcuts')) {
        (Get-ShortcutReader).Restore($places, $Application) | Select-Object Shortcut,Status,Message,Application
        return
    }
    $lock = Open-StateLock $directory $Scope
    try {
        if ($ExpectedStateHash -and $places.RecordsHash -ine $ExpectedStateHash) { throw 'Your apps changed while this window was open. No icons changed.' }
        $state = Read-State $directory $Scope
        [BetterIcon.Windows.NextShortcut]::RemoveLeft([string[]]@($state.Entries | ForEach-Object Path), $places)
        # A shortcut that has its original again is known by its contents, whatever the records say of it. So these are written once,
        # after all of them.
        $done = @{}; $write = $false; $reader = Get-ShortcutReader
        $restoredAny = $false; $worn = $false; $own = New-Object 'Collections.Generic.List[string]'
        foreach ($entry in @($state.Entries)) {
            if (-not (Test-EntrySelected $entry $Application ([bool]$Stray))) { continue }
            $change = ''
            try {
                Assert-RegularPath $entry.Path
                $facts = Get-ShortcutFacts $entry $places $reader
                $change = $facts.Change($script:Known, $false)
                if ($change -eq 'Missing') { $own.Add((Get-EntryApplication $entry)); throw 'Shortcut is missing. Left missing; backup retained.' }
                if ($change -eq 'InFlux') { throw $script:ReapplyText.Busy }
                if ($change -in 'Updated','Reverted') {
                    # The shortcut already shows the app's own icon. Writing the old backup would undo the update.
                    $done[$entry.Id] = $true; $restoredAny = $true; $own.Add((Get-EntryApplication $entry))
                    New-Result $entry.Path 'Restored' "The app's own icon is already in place. BetterIcon cleared its record and kept the backups."
                    continue
                }
                if ($change -ne 'Owned') { throw 'Shortcut changed after installation. Left untouched; original backup retained.' }
                $backup = Get-BackupPath $entry $directory
                $currentHash = $facts.Hash
                if ($currentHash -cne $entry.OriginalHash) {
                    # An elevated write follows the record, so it stays on ArtCraft shortcuts in the shared folders.
                    if ($Scope -eq 'AllUsers' -and -not (Test-SharedEntryPath $entry $directory)) { throw $script:ReapplyText.Guard }
                    # Applies never change launch data, so a genuine backup starts the same program.
                    if ([BetterIcon.Windows.ShellLink]::Read($backup).LaunchFingerprint -cne [BetterIcon.Windows.ShellLink]::Read($entry.Path).LaunchFingerprint) {
                        throw 'The saved original no longer starts the same program as this shortcut. Left untouched; backup retained.'
                    }
                    [BetterIcon.Windows.NextShortcut]::Restore($entry.Path, $backup, $entry.OriginalHash, $currentHash)
                }
                $done[$entry.Id] = $true; $restoredAny = $true; $own.Add((Get-EntryApplication $entry))
                [BetterIcon.Windows.ShellLink]::Notify($entry.Path)
                New-Result $entry.Path 'Restored' 'Original shortcut restored exactly. Backup kept.'
            }
            catch {
                if ($change -in 'Owned','InFlux') { $worn = $true }
                New-Result $entry.Path 'Failed' (Get-FailureText $_)
            }
        }
        if ($done.Count) { $state.Entries = @($state.Entries | Where-Object { -not $done.ContainsKey($_.Id) }); $write = $true }
        # Strays say nothing about the app whose icon they had, nor about the pack.
        if ($Stray) { }
        elseif (-not $Application) {
            # Restoring every app chooses the original icons: shortcuts installed later keep theirs too. Where none came back and
            # BetterIcon's are still there, as while another program holds the shortcuts, the pack stays in use.
            if ($restoredAny -or $Originals -or -not $worn) {
                Set-EntryField $state 'LastApply' ([pscustomobject]@{ Theme = ''; Utc = [DateTime]::UtcNow.ToString('o') })
                $write = $true
            }
        }
        elseif ($own.Count -and (Set-KeepOriginal $state @($own) @())) {
            # An app restored on its own keeps its own icon on shortcuts that appear for it later, and on a
            # shortcut of it that was missing now, should an update bring it back. Of several apps each one goes
            # by its own shortcuts.
            $write = $true
        }
        if ($write) { Write-State $state $directory 'Your icons changed.' }
        # Icons and backups stay available for other pinned/copied shortcuts.
        # Never sweep a directory or delete files by a broad wildcard.
    }
    finally { $lock.Dispose() }
}

Use-BetterIconApplications $env:BETTERICON_APPS $env:BETTERICON_CUSTOM_APPS
Use-BetterIconFileTypes $env:BETTERICON_FILETYPES
Export-ModuleMember -Function Get-BetterIconVersion,Get-BetterIconRepository,Get-BetterIconStateDirectory,Get-BetterIconTheme,Get-BetterIconThemeIcon,Get-BetterIconBytes,Get-BetterIconApplication,Get-BetterIconPlan,Install-BetterIconTheme,Restore-BetterIcon,Install-BetterIconDownloadedPack,Clear-BetterIconDownloadedPack,Update-BetterIconPackCatalog,Get-BetterIconPackAliases,Get-BetterIconReapplyPlan,Invoke-BetterIconReapply
