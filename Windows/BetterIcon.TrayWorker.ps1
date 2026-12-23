#Requires -Version 5.1
# Structured bridge for the tray app. No command text is accepted from the UI.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$RequestPath, [Parameter(Mandatory)][string]$ResponsePath)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$reply = @{ Success = $false; Error = ''; Catalog = $null; Plan = @(); Results = @(); StateHash = ''; Strays = $null }
# Komplett draws each app as a document. Its packs theme the files those apps open.
$documentPacks = @('Craft-Icons-Komplett')
function Get-TrayTheme($Pack) {
    # Items whose only artwork is WebP that cannot be used are left out, each with its cause: apps here, file items below.
    $problems = @{}
    $icons = @(if ($Pack.Status -ne 'Download') { Get-BetterIconThemeIcon -InputObject $Pack -Problems $problems })
    $files = if ($Pack.PSObject.Properties['FileIcons'] -and $Pack.FileIcons) { $Pack.FileIcons } else { @{} }
    $appFiles = if ($Pack.PSObject.Properties['AppFileIcons'] -and $Pack.AppFileIcons) { $Pack.AppFileIcons } else { @{} }
    $fileProblems = [ordered]@{}
    $catalogFiles = $Pack.PSObject.Properties['FileIconChoices'] -and $null -ne $Pack.FileIconChoices
    if ($Pack.Status -ne 'Download') {
        if ($catalogFiles) {
            $resolved = & $module { param($p) Resolve-PackFileArtwork $p } $Pack
            $files = $resolved.Formats; $appFiles = $resolved.Applications; $fileProblems = $resolved.Problems
        }
        elseif ($Pack.PSObject.Properties['FileProblems'] -and $Pack.FileProblems) { $fileProblems = $Pack.FileProblems }
    }
    $fileCount = if ($Pack.PSObject.Properties['FileIconCount']) { [int]$Pack.FileIconCount - $fileProblems.Count } else { $files.Count + $appFiles.Count }
    $iconCount = [int]$Pack.IconCount - $problems.Count
    # The apps whose art for all their files may also draw file types outside the index (the catalog's source names).
    $unlisted = @(if ($Pack.PSObject.Properties['UnlistedFileIconApps'] -and $Pack.UnlistedFileIconApps) { $Pack.UnlistedFileIconApps })
    # ArtCraft Launcher first, then the other apps by name.
    $names = & $module { param($apps) $map = @{}; foreach ($app in $apps) { $map[$app] = Get-AppDisplayName $app }; $map } @($problems.Keys)
    $leftOutApps = @($problems.Keys | Sort-Object { $_ -ne 'ArtCraftLauncher' }, { $names[$_] })
    if ($Pack.Pack -in $documentPacks) {
        $appFiles = @{}
        # Prefer the full-size artwork: the installed copy also carries a converted icon.
        foreach ($icon in $icons) { $appFiles[$icon.Application] = $(if ($icon.PreviewPath) { $icon.PreviewPath } else { $icon.Path }) }
        # Komplett draws each app as a document, so its left-out art is file art.
        foreach ($app in $leftOutApps) { $fileProblems[$names[$app] + ' files'] = $problems[$app] }
        $fileCount += $iconCount; $iconCount = 0; $icons = @(); $leftOutApps = @()
    }
    $leftOut = @(foreach ($app in $leftOutApps) { [pscustomobject]@{ Item = [string]$names[$app]; Reason = [string]$problems[$app]; Kind = 'App' } }) +
        @(foreach ($label in @($fileProblems.Keys | Sort-Object)) { [pscustomobject]@{ Item = [string]$label; Reason = [string]$fileProblems[$label]; Kind = 'File' } })
    # Art for apps beyond ArtCraft's that are not added on this PC, by each app's key: its file once the pack is here. The
    # apps' icons, and their art for the files they open.
    $beyond = @{}; $beyondFiles = @{}
    if ($Pack.PSObject.Properties['BeyondApps'] -and $Pack.BeyondApps -and $Pack.PSObject.Properties['Assets']) {
        foreach ($asset in @($Pack.Assets.Values | Where-Object { $_.PSObject.Properties['Beyond'] -and $_.Beyond -and $_.App -cin $Pack.BeyondApps } | Sort-Object File)) {
            $file = if ($Pack.Status -ne 'Download' -and $Pack.Path) { Join-Path $Pack.Path $asset.File } else { '' }
            # SVG, then ICO, WebP and PNG, as everywhere: the first of an app's files in that order stands for it. A download has
            # one of an icon's twins, and that one counts, whatever its format.
            $rank = @('.svg','.ico','.webp','.png').IndexOf([IO.Path]::GetExtension($asset.File).ToLowerInvariant())
            if ($file -and ![IO.File]::Exists($file)) { $rank += 4 }
            $table = if ($asset.Document) { $beyondFiles } else { $beyond }
            if (!$table.ContainsKey($asset.App) -or $rank -lt $table[$asset.App].Rank) { $table[$asset.App] = @{ Rank = $rank; File = $file } }
        }
        foreach ($table in @($beyond, $beyondFiles)) { foreach ($app in @($table.Keys)) { $table[$app] = [string]$table[$app].File } }
    }
    [pscustomobject]@{ Id = $Pack.Id; Name = $Pack.Name; Pack = $Pack.Pack; Author = $Pack.Author; IconCount = $iconCount; FileIconCount = $fileCount; BeyondIcons = $beyond; BeyondFileIcons = $beyondFiles;
        NeedsDownload = ($Pack.Status -eq 'Download'); Downloaded = ($Pack.PSObject.Properties['Downloaded'] -and $Pack.Downloaded);
        UpdateAvailable = ($Pack.PSObject.Properties['UpdateAvailable'] -and $Pack.UpdateAvailable);
        Withdrawn = [bool]($Pack.PSObject.Properties['Withdrawn'] -and $Pack.Withdrawn);
        Expanded = [bool]($Pack.PSObject.Properties['Expanded'] -and $Pack.Expanded);
        PublishedFileIconCount = $(if ($Pack.PSObject.Properties['PublishedFileIconCount']) { [int]$Pack.PublishedFileIconCount } else { 0 });
        Icons = $icons; FileIcons = $files; AppFileIcons = $appFiles; UnlistedFileIconApps = [string[]]@($unlisted); LeftOut = $leftOut }
}
function Save-ProjectIcon([string]$Source, [string]$Cache) {
    $file = Get-Item -LiteralPath $Source
    if ($file.Length -gt 16MB) { throw 'Each project icon must be smaller than 16 MB.' }
    $bytes = Get-BetterIconBytes -Path $file.FullName
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','').ToLowerInvariant() } finally { $sha.Dispose() }
    $dest = Join-Path $Cache ($hash + '.ico')
    if (![IO.File]::Exists($dest)) {
        $temp = Join-Path $Cache ([guid]::NewGuid().ToString('N') + '.tmp')
        try {
            [IO.File]::WriteAllBytes($temp,$bytes)
            try { [IO.File]::Move($temp,$dest) } catch [IO.IOException] { if (![IO.File]::Exists($dest)) { throw } }
        } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($dest)
    try { $actual = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant() } finally { $sha.Dispose(); $stream.Dispose() }
    if ($actual -cne $hash) { throw 'Cached project artwork was modified.' }
    '"' + $dest + '",0'
}
function Get-RequestList([string]$Name) {
    if ($request.PSObject.Properties[$Name] -and $null -ne $request.$Name) { return @($request.$Name | Where-Object { $null -ne $_ }) }
    @()
}
function Get-SkipList {
    # Paths the tray asks a re-apply pass to leave alone. An empty hash means any contents.
    @(foreach ($item in (Get-RequestList 'Skip')) {
        $path = if ($item.PSObject.Properties['Path']) { [string]$item.Path } else { '' }
        $hash = if ($item.PSObject.Properties['Hash'] -and $null -ne $item.Hash) { [string]$item.Hash } else { '' }
        if (-not $path -or -not [IO.Path]::IsPathRooted($path) -or [IO.Path]::GetExtension($path) -ine '.lnk' -or ($hash -and $hash -cnotmatch '^[a-f0-9]{64}$')) { throw 'Invalid skip list.' }
        [pscustomobject]@{ Path = $path; Hash = $hash }
    })
}
function Get-ReapplyOptions {
    # Apps the tray keeps at their own icon, because the user restored them one at a time there.
    $applications = @(& $module { $script:Applications })
    $apps = @(foreach ($app in (Get-RequestList 'SkipApps')) { if ([string]$app -cnotin $applications) { throw 'Unknown ArtCraft app.' }; [string]$app })
    $options = @{ Skip = @(Get-SkipList); SkipApplication = $apps }
    # New shortcuts are themed only when the tray says a pack is applied, not the original icons.
    if (-not ($request.PSObject.Properties['ThemeNew'] -and $request.ThemeNew -eq $true)) { $options.NoNewShortcuts = $true }
    if ($request.StateDirectory) { $options.StateDirectory = [string]$request.StateDirectory }
    if ($directories.Count) { $options.ShortcutDirectory = $directories }
    if ($request.PSObject.Properties['PackDirectory'] -and $request.PackDirectory -and [IO.Path]::IsPathRooted([string]$request.PackDirectory)) { $options.PackDirectory = [string]$request.PackDirectory }
    $options
}
function Invoke-Scope([string]$Scope, [scriptblock]$Pass) {
    # Each scope runs on its own. A read error there is one row, not a failed reply. Another BetterIcon operation
    # that held the records for longer than a pass waits is no damage: the tray tries again later.
    try { @(& $Pass) }
    catch {
        $message = $_.Exception.Message
        $status = if ($message -like 'Cannot lock state directory*') { 'InFlux' } else { 'Unreadable' }
        [pscustomobject]@{ Shortcut = ''; Status = $status; Message = $message; Application = ''; Scope = $Scope; Change = ''; Hash = ''; Detail = $(if ($status -eq 'InFlux') { 'Locked' } else { '' }) }
    }
}
function Get-RestoreRows([hashtable]$Options) {
    # One scope of a preview of both. Records that can't be read cost only their own scope, which is then one row.
    try { @(Restore-BetterIcon @Options -WhatIf) }
    catch {
        if ($_.Exception.Message -notlike 'Cannot read the backup manifest*') { throw }
        [pscustomobject]@{ Shortcut = ''; Status = 'Unreadable'; Message = $_.Exception.Message }
    }
}
function Test-Elevated {
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}
function Add-Scope([string]$Name, $Rows) {
    # A preview of both scopes says which scope each row belongs to: the tray then writes one scope at a time. A scope that
    # has nothing to show comes as null.
    foreach ($row in @($Rows)) { if ($null -ne $row) { $row | Add-Member -NotePropertyName Scope -NotePropertyValue $Name -Force -PassThru } }
}
function Get-SharedSide {
    # The shared half of a preview of both scopes. A request that names its own folders (the tray's fixture mode) never
    # reaches this PC's shared shortcuts or records: its shared half is the folders it names, or nothing.
    $links = @(if ($request.PSObject.Properties['SharedShortcutDirectory']) { $request.SharedShortcutDirectory | Where-Object { $_ } })
    $state = if ($request.PSObject.Properties['SharedStateDirectory'] -and $request.SharedStateDirectory) { [string]$request.SharedStateDirectory } else { '' }
    $named = [bool]$request.StateDirectory -or $directories.Count -gt 0
    if (-not $named -and ($links.Count -or $state)) { throw 'Shared folders belong to a fixture.' }
    foreach ($path in @($links) + @($state | Where-Object { $_ })) { if (-not [IO.Path]::IsPathRooted([string]$path)) { throw 'Invalid fixture folder.' } }
    @{ Named = $named; Links = $links; State = $state }
}
function Get-ManifestHash([string]$State) {
    $manifest = Join-Path $State 'manifest.json'
    if (-not (Test-Path -LiteralPath $manifest)) { return 'missing' }
    # Use .NET directly: an inherited PowerShell 7 module path can hide
    # PS5's Get-FileHash in a worker launched by a native application.
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($manifest)
    try { [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
    finally { $stream.Dispose(); $sha.Dispose() }
}
try {
    $request = Get-Content -LiteralPath $RequestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    # The further apps of ArtCraft Launcher's catalog, which the module reads as it loads. An elevated worker does not
    # inherit the tray's environment, so the request names them. The module checks each name.
    if ($request.PSObject.Properties['Apps']) { $env:BETTERICON_APPS = @(foreach ($app in @($request.Apps)) { if ($app -is [string]) { $app } }) -join "`n" }
    # The apps the user added beyond ArtCraft's, named the same way and for the same reason.
    $env:BETTERICON_CUSTOM_APPS = if ($request.PSObject.Properties['CustomApps']) { @(foreach ($app in @($request.CustomApps)) { if ($app -is [string]) { $app } }) -join "`n" } else { $null }
    # The published list's further file types, named the same way and for the same reason.
    if ($request.PSObject.Properties['FileTypes']) { $env:BETTERICON_FILETYPES = @(foreach ($type in @($request.FileTypes)) { if ($type -is [string]) { $type } }) -join "`n" }
    $module = Import-Module (Join-Path $PSScriptRoot 'BetterIcon.Windows.psm1') -Force -PassThru
    # What the tray knows of the added apps: their keys and programs. An elevated pass takes them too. They name paths, but
    # those are only compared with what a shortcut starts, so they can take shortcuts away from an app and never add one
    # that does not have its name.
    if ($request.PSObject.Properties['AddedApps'] -and $null -ne $request.AddedApps) { & $module { param($Apps) Use-BetterIconApplications $env:BETTERICON_APPS $env:BETTERICON_CUSTOM_APPS $Apps } @($request.AddedApps) }
    # The tray's fixture mode names a file that stands for a running installer and a file of installer
    # sessions. Nothing inherited from the environment takes their place.
    $env:BETTERICON_INSTALLER_BUSY_FILE = $null; $env:BETTERICON_INSTALLER_LOG_FILE = $null
    if ($request.Action -eq 'ReapplyShared') {
        # An elevated pass reads only the shared records, the installer log and this account's own pack
        # folders, never paths from the request file or test settings from the environment.
        if (-not (Test-Elevated)) { throw 'All-users changes require an administrator PowerShell window. Preview with -WhatIf is available without elevation.' }
        if ($request.StateDirectory -or @($request.ShortcutDirectory | Where-Object { $_ }).Count) { throw 'Shared re-apply does not accept other folders.' }
        $env:BETTERICON_DOWNLOAD_STATE = $null; $env:BETTERICON_PACK_SOURCE = $null; $env:BETTERICON_TRAY_BUILD = $null
        # WebP test settings too, whatever a standard user's environment carried into this process.
        foreach ($name in @([Environment]::GetEnvironmentVariables().Keys)) {
            if ([string]$name -like 'BETTERICON_WEBP_*' -or [string]$name -like 'BETTERICON_LIBWEBP_*') { [Environment]::SetEnvironmentVariable([string]$name, $null, 'Process') }
        }
    }
    else {
        if ($request.StateDirectory) { $env:BETTERICON_DOWNLOAD_STATE = [string]$request.StateDirectory }
        elseif ($request.PSObject.Properties['PackDirectory'] -and $request.PackDirectory) { $env:BETTERICON_DOWNLOAD_STATE = Split-Path -Parent ([string]$request.PackDirectory) }
        foreach ($seam in @(@('InstallerBusyFile', 'BETTERICON_INSTALLER_BUSY_FILE'), @('InstallerLogFile', 'BETTERICON_INSTALLER_LOG_FILE'))) {
            if ($request.PSObject.Properties[$seam[0]] -and $request.($seam[0])) {
                if (-not [IO.Path]::IsPathRooted([string]$request.($seam[0]))) { throw 'Invalid fixture file.' }
                [Environment]::SetEnvironmentVariable($seam[1], [string]$request.($seam[0]), 'Process')
            }
        }
    }
    # Both scopes are previewed in one reply. Each is then written with its own request, the shared one elevated.
    $both = $request.Scope -eq 'Both'
    if ($both -and $request.Action -notin 'Preview','RestorePreview') { throw 'Unknown shortcut scope.' }
    $scope = if ($request.Scope -eq 'AllUsers') { 'AllUsers' } elseif ($both -or -not $request.Scope -or $request.Scope -eq 'CurrentUser') { 'CurrentUser' } else { throw 'Unknown shortcut scope.' }
    $options = @{ Scope = $scope }
    if ($request.StateDirectory) { $options.StateDirectory = [string]$request.StateDirectory }
    $directories = @($request.ShortcutDirectory | Where-Object { $_ })
    $themeOptions = @{}
    if ($request.Theme -and ([string]$request.Theme).StartsWith('User/')) {
        if ([string]$request.Theme -cnotmatch '^User/([a-f0-9]{32})/([a-f0-9]{32})$') { throw 'Invalid personal pack identity.' }
        if (-not $request.PackDirectory -or -not [IO.Path]::IsPathRooted([string]$request.PackDirectory)) { throw 'Personal pack library path is missing.' }
        $themeOptions.Repository = [string]$request.PackDirectory
        $request.Theme = ([string]$request.Theme).Substring(5)
    }
    # Before the apps are read or an update's work is undone, once: other programs' shortcuts that have an added app's icon.
    # Records that can't be read are told of elsewhere, and the tray asks again.
    if ($request.Action -in 'Catalog','Reapply' -and $request.PSObject.Properties['ReturnStrays'] -and $request.ReturnStrays -eq $true) {
        try { $reply.Strays = @(& $module { param($State) Restore-StrayShortcuts $State } ([string]$request.StateDirectory)) }
        catch { Write-Verbose "Cannot give shortcuts their own icons back: $($_.Exception.Message)" }
    }
    # A preview or an Apply of one app's shortcuts alone. The module checks the name.
    $oneApp = @{}
    if ($request.Action -in 'Preview','Apply' -and $request.PSObject.Properties['Application'] -and $request.Application) { $oneApp.Application = [string]$request.Application }
    switch ($request.Action) {
        'PrepareProjectIcons' {
            if ($scope -ne 'CurrentUser') { throw 'Project file artwork belongs to the current user.' }
            $state = if ($request.StateDirectory) { $options.StateDirectory } else { Get-BetterIconStateDirectory }
            $cache = Join-Path $state 'project-file-icons\images'
            $null = [IO.Directory]::CreateDirectory($cache)
            $known = @(& $module { $script:ProjectExtensions })
            $applications = @(& $module { $script:Applications })
            $result = @{}; $shared = @{}
            # Artwork that can't be converted leaves only its own item out, with the reason; the others still change.
            $failures = [Collections.Generic.List[object]]::new()
            $failed = { param($Label, $Record)
                $failure = $Record.Exception
                while ($failure.InnerException -and $failure -is [Management.Automation.MethodInvocationException]) { $failure = $failure.InnerException }
                $failures.Add([pscustomobject]@{ Item = [string]$Label; Reason = [string]$failure.Message; Kind = 'File' })
            }
            if ($request.PSObject.Properties['ProjectArtwork'] -and $request.ProjectArtwork) {
                foreach ($item in $request.ProjectArtwork.PSObject.Properties) {
                    if ($item.Name -cnotin $known) { throw 'Unknown ArtCraft project file type.' }
                    try { $result[$item.Name] = Save-ProjectIcon ([string]$item.Value) $cache }
                    catch { & $failed $item.Name $_ }
                }
            }
            if ($request.PSObject.Properties['AppArtwork'] -and $request.AppArtwork) {
                foreach ($item in $request.AppArtwork.PSObject.Properties) {
                    if ($item.Name -cnotin $applications) { throw 'Unknown ArtCraft app.' }
                    try { $shared[$item.Name] = Save-ProjectIcon ([string]$item.Value) $cache }
                    catch { & $failed ((& $module { param($app) Get-AppDisplayName $app } $item.Name) + ' files') $_ }
                }
            }
            # A personal pack's own art for file types outside the index (the tray sends a published pack's as AppArtwork).
            $other = @{}
            if ($request.PSObject.Properties['UnlistedArtwork'] -and $request.UnlistedArtwork) {
                foreach ($item in $request.UnlistedArtwork.PSObject.Properties) {
                    if ($item.Name -cnotin $applications) { throw 'Unknown ArtCraft app.' }
                    try { $other[$item.Name] = Save-ProjectIcon ([string]$item.Value) $cache }
                    catch { & $failed ((& $module { param($app) Get-AppDisplayName $app } $item.Name) + ' files (other file types)') $_ }
                }
            }
            $reply.CachedProjectIcons = $result
            $reply.CachedAppIcons = $shared
            $reply.CachedUnlistedIcons = $other
            $reply.ProjectIconFailures = @($failures.ToArray())
        }
        'CheckPackUpdates' {
            $previous = if ($request.PSObject.Properties['PreviousPackCheck']) { $request.PreviousPackCheck }
            # Whether the lists show expanded packs, which then count among the new ones.
            $expanded = [bool]($request.PSObject.Properties['ExpandedPacks'] -and $request.ExpandedPacks)
            $reply.PackCheck = Get-BetterIconPackUpdates -Previous $previous -Expanded:$expanded
        }
        { $_ -in 'Catalog','RefreshPackCatalog' } {
            if ($request.Action -eq 'RefreshPackCatalog') { Update-BetterIconPackCatalog }
            $themes = @(Get-BetterIconTheme | ForEach-Object { Get-TrayTheme $_ })
            $reply.Catalog = @{ Version = Get-BetterIconVersion; Themes = $themes; PackAliases = Get-BetterIconPackAliases;
                Apps = @(Get-BetterIconApplication -ShortcutDirectory $directories -StateDirectory $request.StateDirectory | Sort-Object Name,Scope,Shortcut) }
        }
        'DownloadPack' {
            if ($scope -ne 'CurrentUser') { throw 'Downloads are stored in the current user account.' }
            Install-BetterIconDownloadedPack -Theme $request.Theme
            $replacement = (Get-BetterIconPackAliases)[$request.Theme]
            $pack = Get-BetterIconTheme | Where-Object { $_.Id -eq $request.Theme -or $_.Id -eq $replacement } | Select-Object -First 1
            # Every app is shown, or left out because its only artwork is WebP that cannot be used here.
            $problems = @{}
            if (@(Get-BetterIconThemeIcon -InputObject $pack -Problems $problems).Count + $problems.Count -ne $pack.IconCount) { throw 'Incomplete downloaded icon pack.' }
            $theme = Get-TrayTheme $pack
            $reply.DownloadedIcons = @($theme.Icons)
            $reply.DownloadedFileIcons = $theme.FileIcons
            $reply.DownloadedAppFileIcons = $theme.AppFileIcons
            $reply.DownloadedBeyondIcons = $theme.BeyondIcons
            $reply.DownloadedBeyondFileIcons = $theme.BeyondFileIcons
            $reply.DownloadedUnlistedFileIconApps = [string[]]@($theme.UnlistedFileIconApps)
            $reply.DownloadedLeftOut = @($theme.LeftOut)
        }
        'RemoveSupersededPacks' {
            # Once per start the tray asks, in the background: the copies of downloaded packs that an update left on disk
            # are removed. Never part of the elevated pass (ReapplyShared), which downloads and removes nothing.
            if ($scope -ne 'CurrentUser') { throw 'Downloads are stored in the current user account.' }
            $reply.RemovedPackCopies = [int](& $module { Remove-SupersededPacks })
        }
        'ClearPack' {
            # Remove pack's "Clear local copy": the pack's downloads and receipt go, so it is listed as Download again.
            if ($scope -ne 'CurrentUser') { throw 'Downloads are stored in the current user account.' }
            $reply.PackCopiesLeft = [int](Clear-BetterIconDownloadedPack -Theme $request.Theme)
        }
        'SetupStatus' {
            # What Setup's optional downloads page offers: the packs of each list that are not on this computer yet, and
            # their download sizes. A pack with both kinds of artwork is in both lists and downloads once. An expanded pack
            # downloads when it is chosen: it repeats its style's own pack, at several times the size.
            if ($scope -ne 'CurrentUser') { throw 'Downloads are stored in the current user account.' }
            $sizes = & $module { Get-PackDownloadSizes }
            $status = @{ AppPacks = @(); FilePacks = @(); AppBytes = [long]0; FileBytes = [long]0; AppUnknown = 0; FileUnknown = 0 }
            foreach ($pack in @(Get-BetterIconTheme)) {
                if ($pack.Status -ne 'Download' -or ($pack.PSObject.Properties['Expanded'] -and $pack.Expanded)) { continue }
                $theme = Get-TrayTheme $pack
                foreach ($list in @(@('App', ($theme.IconCount -gt 0)), @('File', ($theme.FileIconCount -gt 0)))) {
                    if (!$list[1]) { continue }
                    $status[$list[0] + 'Packs'] += $theme.Id
                    if ($sizes.ContainsKey($theme.Id)) { $status[$list[0] + 'Bytes'] += [long]$sizes[$theme.Id] } else { $status[$list[0] + 'Unknown']++ }
                }
            }
            $reply.SetupStatus = $status
        }
        'Preview' {
            $reply.Plan = @(Get-BetterIconPlan -Theme $request.Theme -Scope $scope -ShortcutDirectory $directories -StateDirectory $request.StateDirectory @themeOptions @oneApp)
            if ($both) {
                $reply.Plan = @(Add-Scope 'CurrentUser' $reply.Plan)
                $side = Get-SharedSide
                if (-not $side.Named -or ($side.Links.Count -and $side.State)) {
                    $reply.Plan += @(Add-Scope 'AllUsers' (Get-BetterIconPlan -Theme $request.Theme -Scope AllUsers -ShortcutDirectory $side.Links -StateDirectory $side.State @themeOptions @oneApp))
                }
                # Every app has the pack's icon already: then the tray asks nothing.
                if (-not $oneApp.Count) { $reply.InPlace = [bool](& $module { param($Plan) Test-PlanInPlace $Plan } $reply.Plan) }
            }
        }
        'ReapplyPreview' {
            $reapply = Get-ReapplyOptions
            $reply.Results = @(Invoke-Scope 'CurrentUser' { Get-BetterIconReapplyPlan -Scope CurrentUser @reapply }) + @(Invoke-Scope 'AllUsers' { Get-BetterIconReapplyPlan -Scope AllUsers @reapply })
        }
        'Reapply' {
            # Personal shortcuts are written; shared ones are only read, and wait for an administrator pass.
            $reapply = Get-ReapplyOptions
            $reply.Results = @(Invoke-Scope 'CurrentUser' { Invoke-BetterIconReapply -Scope CurrentUser @reapply }) + @(Invoke-Scope 'AllUsers' { Get-BetterIconReapplyPlan -Scope AllUsers @reapply })
            $reply.Apps = @(Get-BetterIconApplication -ShortcutDirectory $directories -StateDirectory $request.StateDirectory | Sort-Object Name,Scope,Shortcut)
        }
        'ReapplyShared' {
            $reapply = Get-ReapplyOptions
            $reapply.Remove('PackDirectory')
            $own = Join-Path (Get-BetterIconStateDirectory) 'packs'
            if (Test-Path -LiteralPath $own -PathType Container) { $reapply.PackDirectory = $own }
            $reply.Results = @(Invoke-BetterIconReapply -Scope AllUsers @reapply)
            $reply.Apps = @(Get-BetterIconApplication | Sort-Object Name,Scope,Shortcut)
        }
        'Apply' {
            $options.Theme = [string]$request.Theme
            $options.ShortcutDirectory = $directories
            $options.ExpectedPlan = @($request.ExpectedPlan)
            $reply.Results = @(Install-BetterIconTheme @options @themeOptions @oneApp -Confirm:$false)
            # The shortcuts as they are now, so the tray needs no separate Catalog worker to show them.
            $reply.Apps = @(Get-BetterIconApplication -ShortcutDirectory $directories -StateDirectory $request.StateDirectory | Sort-Object Name,Scope,Shortcut)
        }
        { $_ -in 'RestorePreview','Restore' } {
            # Old clients omit Application; null means all apps. Explicit empty
            # or unknown names are passed to validation, never widened to all.
            if ($request.PSObject.Properties['Application'] -and $null -ne $request.Application) {
                $options.Application = [string]$request.Application
            }
            # Several apps at once: Windows is then asked for permission once for all of them.
            if ($request.PSObject.Properties['Applications'] -and $null -ne $request.Applications) { $options.Application = [string[]]@($request.Applications) }
            $state = if ($request.StateDirectory) { [string]$request.StateDirectory } else { Get-BetterIconStateDirectory $scope }
            $stateHash = Get-ManifestHash $state
            $reply.StateHash = $stateHash
            if ($request.Action -eq 'RestorePreview') {
                if (-not $both) { $reply.Results = @(Restore-BetterIcon @options -WhatIf) }
                else {
                    $reply.Results = @(Add-Scope 'CurrentUser' (Get-RestoreRows $options))
                    $side = Get-SharedSide
                    if (-not $side.Named -or $side.State) {
                        $sharedOptions = @{ Scope = 'AllUsers' }
                        if ($side.State) { $sharedOptions.StateDirectory = $side.State }
                        if ($options.ContainsKey('Application')) { $sharedOptions.Application = $options.Application }
                        # The shared records' own hash: the elevated Restore checks it as the personal one checks StateHash.
                        $reply.SharedStateHash = Get-ManifestHash $(if ($side.State) { $side.State } else { Get-BetterIconStateDirectory 'AllUsers' })
                        $reply.Results += @(Add-Scope 'AllUsers' (Get-RestoreRows $sharedOptions))
                    }
                }
            }
            else {
                if ($request.ExpectedStateHash -cne $stateHash) { throw 'Your apps changed while this window was open. No icons changed.' }
                $options.ExpectedStateHash = [string]$request.ExpectedStateHash
                $reply.Results = @(Restore-BetterIcon @options -Confirm:$false)
                $reply.Apps = @(Get-BetterIconApplication -ShortcutDirectory $directories -StateDirectory $request.StateDirectory | Sort-Object Name,Scope,Shortcut)
            }
        }
        default { throw 'Unknown tray operation.' }
    }
    $reply.Success = $true
}
catch { $reply.Error = $_.Exception.Message }
$json = $reply | ConvertTo-Json -Depth 12
[IO.File]::WriteAllText($ResponsePath, $json, [Text.UTF8Encoding]::new($false))
if (-not $reply.Success) { exit 1 }
