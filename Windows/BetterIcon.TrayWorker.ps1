#Requires -Version 5.1
# Structured bridge for the tray app. No command text is accepted from the UI.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$RequestPath, [Parameter(Mandatory)][string]$ResponsePath,
    # Get ready for the request, and do nothing before the tray says on the standard input which one it is to be (WorkerClient.Run).
    [switch]$Wait)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$reply = @{ Success = $false; Error = ''; Catalog = $null; Plan = @(); Results = @(); StateHash = ''; Strays = $null }
function Get-RequestList([string]$Name) { @($request[$Name] | Where-Object { $null -ne $_ }) }
function Get-SkipList {
    # Paths the tray asks a re-apply pass to leave alone. An empty hash means any contents.
    @(foreach ($item in (Get-RequestList 'Skip')) {
        $path = [string]$item['Path']; $hash = [string]$item['Hash']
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
    if ($request['ThemeNew'] -ne $true) { $options.NoNewShortcuts = $true }
    if ($state) { $options.StateDirectory = $state }
    if ($directories.Count) { $options.ShortcutDirectory = $directories }
    if ($request['PackDirectory'] -and [IO.Path]::IsPathRooted([string]$request.PackDirectory)) { $options.PackDirectory = [string]$request.PackDirectory }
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
    $links = @($request['SharedShortcutDirectory'] | Where-Object { $_ })
    $state = [string]$request['SharedStateDirectory']
    $named = [bool]$request['StateDirectory'] -or $directories.Count -gt 0
    if (-not $named -and ($links.Count -or $state)) { throw 'Shared folders belong to a fixture.' }
    foreach ($path in @($links) + @($state | Where-Object { $_ })) { if (-not [IO.Path]::IsPathRooted([string]$path)) { throw 'Invalid fixture folder.' } }
    @{ Named = $named; Links = $links; State = $state }
}
function Get-RecordsHash([string]$Scope, [string]$State) { & $module { param($Scope, $State) (Get-ShortcutPlaces $Scope $null $State).RecordsHash } $Scope $State }
# Reads the request and what follows from it, in this script's own scope: once, and again where the tray puts another in its place.
$readRequest = {
    $request = [BetterIcon.Windows.JsonText]::Read($RequestPath)
    # The further apps of ArtCraft Launcher's catalog, the apps the user added beyond ArtCraft's, and the published list's further
    # file types. An elevated worker does not inherit the tray's environment, so the request names them. The module checks each name.
    # What the tray knows of the added apps are their keys and programs. An elevated pass takes them too. They name paths, but
    # those are only compared with what a shortcut starts, so they can take shortcuts away from an app and never add one
    # that does not have its name.
    & $module { param($Request)
        Use-BetterIconApplications $(if ($Request.ContainsKey('Apps')) { $Request.Apps -join "`n" } else { $env:BETTERICON_APPS }) ($Request['CustomApps'] -join "`n") $Request['AddedApps']
        if ($Request.ContainsKey('FileTypes')) { Use-BetterIconFileTypes ($Request.FileTypes -join "`n") }
    } $request
    # The tray's fixture mode names a file that stands for a running installer and a file of installer
    # sessions. Nothing inherited from the environment takes their place.
    $env:BETTERICON_INSTALLER_BUSY_FILE = $null; $env:BETTERICON_INSTALLER_LOG_FILE = $null
    if ($request.Action -eq 'ReapplyShared') {
        # An elevated pass reads only the shared records, the installer log and this account's own pack
        # folders, never paths from the request file or test settings from the environment.
        if (-not (Test-Elevated)) { throw 'All-users changes require an administrator PowerShell window. Preview with -WhatIf is available without elevation.' }
        if ($request['StateDirectory'] -or @($request['ShortcutDirectory'] | Where-Object { $_ }).Count) { throw 'Shared re-apply does not accept other folders.' }
        $env:BETTERICON_DOWNLOAD_STATE = $null; $env:BETTERICON_PACK_SOURCE = $null; $env:BETTERICON_TRAY_BUILD = $null
        # WebP test settings too, whatever a standard user's environment carried into this process.
        foreach ($name in @([Environment]::GetEnvironmentVariables().Keys)) {
            if ([string]$name -like 'BETTERICON_WEBP_*' -or [string]$name -like 'BETTERICON_LIBWEBP_*') { [Environment]::SetEnvironmentVariable([string]$name, $null, 'Process') }
        }
    }
    else {
        if ($request['StateDirectory']) { $env:BETTERICON_DOWNLOAD_STATE = [string]$request.StateDirectory }
        elseif ($request['PackDirectory']) { $env:BETTERICON_DOWNLOAD_STATE = Split-Path -Parent ([string]$request.PackDirectory) }
        foreach ($seam in @(@('InstallerBusyFile', 'BETTERICON_INSTALLER_BUSY_FILE'), @('InstallerLogFile', 'BETTERICON_INSTALLER_LOG_FILE'))) {
            if ($request[$seam[0]]) {
                if (-not [IO.Path]::IsPathRooted([string]$request[$seam[0]])) { throw 'Invalid fixture file.' }
                [Environment]::SetEnvironmentVariable($seam[1], [string]$request[$seam[0]], 'Process')
            }
        }
    }
    # Both scopes are previewed in one reply. Each is then written with its own request, the shared one elevated.
    $both = $request['Scope'] -eq 'Both'
    if ($both -and $request.Action -notin 'Preview','RestorePreview') { throw 'Unknown shortcut scope.' }
    $scope = if ($request['Scope'] -eq 'AllUsers') { 'AllUsers' } elseif ($both -or $request['Scope'] -in $null, '', 'CurrentUser') { 'CurrentUser' } else { throw 'Unknown shortcut scope.' }
    $options = @{ Scope = $scope }
    # The fixture's own folder of records and icons, or an empty text for this PC's.
    $state = [string]$request['StateDirectory']
    if ($state) { $options.StateDirectory = $state }
    $directories = @($request['ShortcutDirectory'] | Where-Object { $_ })
    $themeOptions = @{}
    if (([string]$request['Theme']).StartsWith('User/')) {
        if ([string]$request.Theme -cnotmatch '^User/([a-f0-9]{32})/([a-f0-9]{32})$') { throw 'Invalid personal pack identity.' }
        if (-not $request['PackDirectory'] -or -not [IO.Path]::IsPathRooted([string]$request.PackDirectory)) { throw 'Personal pack library path is missing.' }
        $themeOptions.Repository = [string]$request.PackDirectory
        $request.Theme = ([string]$request.Theme).Substring(5)
    }
    # Where the tray found all the files of the pack. Without it the pack is looked up in the pack list, which takes longer and says
    # what is wrong with it.
    if ($request['PackFolder']) {
        if (-not [IO.Path]::IsPathRooted([string]$request.PackFolder)) { throw 'Invalid pack folder.' }
        $themeOptions.PackFolder = [string]$request.PackFolder
    }
    # Which apps' shortcuts alone. Old clients omit Application; null means all apps. Explicit empty or unknown names are passed to
    # the module's validation, never widened to all.
    $someApps = @{}
    if ($null -ne $request['Application']) { $someApps.Application = [string]$request.Application }
    # Several apps at once: Windows is then asked for permission once for all of them.
    if ($null -ne $request['Applications']) { $someApps.Application = [string[]]@($request.Applications) }
}
try {
    $module = Import-Module (Join-Path $PSScriptRoot 'BetterIcon.Windows.psm1') -Force -PassThru
    . $readRequest
    if ($Wait) {
        # The user still reads what would change, or chooses a picture. Everything is read and checked again after the answer, as
        # without the wait. Having done it once makes it quick, and the icons are made meanwhile. With the answer there, the rest of
        # getting ready would only take time.
        $answer = [IO.StreamReader]::new([Console]::OpenStandardInput()).ReadLineAsync()
        $stages = if ($request.Action -eq 'Restore') { { Restore-BetterIcon @options @someApps -WhatIf } }
            else { { Get-BetterIconPlan -Theme $request.Theme @options -ShortcutDirectory $directories @themeOptions @someApps }, { & $module { param($Plan) Start-IconsAhead $Plan } @(Get-RequestList 'ExpectedPlan') } }
        # One that is there already takes a moment to arrive.
        $null = $answer.Wait(20)
        foreach ($stage in $stages) {
            if ($answer.IsCompleted) { break }
            try { $null = . $stage } catch { Write-Verbose "Not ready ahead: $($_.Exception.Message)" }
        }
        switch ($answer.Result) { 'go' { } 'again' { . $readRequest } default { exit 0 } }
    }
    # Before the apps are read or an update's work is undone, once: other programs' shortcuts that have an added app's icon.
    # Records that can't be read are told of elsewhere, and the tray asks again.
    if ($request.Action -in 'Catalog','Reapply' -and $request['ReturnStrays'] -eq $true) {
        try { $reply.Strays = @(& $module { param($State) Restore-StrayShortcuts $State } $state) }
        catch { Write-Verbose "Cannot give shortcuts their own icons back: $($_.Exception.Message)" }
    }
    switch ($request.Action) {
        'PrepareProjectIcons' {
            if ($scope -ne 'CurrentUser') { throw 'Project file artwork belongs to the current user.' }
            $cache = Join-Path $(if ($state) { $state } else { Get-BetterIconStateDirectory }) 'project-file-icons\images'
            $null = [IO.Directory]::CreateDirectory($cache)
            $files = [string[]]@(Get-RequestList 'Artwork')
            $icons = & $module { param($Paths) Use-Artwork $Paths; [BetterIcon.Windows.IconBatch]::new($Paths) } $files
            $reply.FileIcons = @{}; $reply.FileIconProblems = @{}
            foreach ($file in $files) {
                try {
                    if ((Get-Item -LiteralPath $file).Length -gt 16MB) { throw 'Each project icon must be smaller than 16 MB.' }
                    $icon = $icons.Of($file)
                    # A file named for its bytes, and the value a file type's icon gets for it.
                    $path = Join-Path $cache ([BetterIcon.Windows.FileFacts]::Digest($icon) + '.ico')
                    [BetterIcon.Windows.IconFile]::Save($path, $icon)
                    $reply.FileIcons[$file] = '"' + $path + '",0'
                }
                # Artwork that can't be used leaves only its own item out, with the reason; the others still change.
                catch { $reply.FileIconProblems[$file] = & $module { param($Record) Get-FailureText $Record } $_ }
            }
        }
        { $_ -in 'Catalog','RefreshPackCatalog' } {
            if ($request.Action -eq 'RefreshPackCatalog') { Update-BetterIconPackCatalog }
            $themes = @(& $module { $packs = @(Get-BetterIconTheme); foreach ($pack in $packs) { (Get-PackStore).Listed($pack) } })
            $reply.Catalog = @{ Version = Get-BetterIconVersion; Themes = $themes; PackAliases = Get-BetterIconPackAliases;
                Apps = @(Get-BetterIconApplication -ShortcutDirectory $directories -StateDirectory $state) }
        }
        'Preview' {
            $reply.Plan = @(Get-BetterIconPlan -Theme $request.Theme @options -ShortcutDirectory $directories @themeOptions @someApps)
            if ($both) {
                $reply.Plan = @(Add-Scope 'CurrentUser' $reply.Plan)
                $side = Get-SharedSide
                if (-not $side.Named -or ($side.Links.Count -and $side.State)) {
                    $reply.Plan += @(Add-Scope 'AllUsers' (Get-BetterIconPlan -Theme $request.Theme -Scope AllUsers -ShortcutDirectory $side.Links -StateDirectory $side.State @themeOptions @someApps))
                }
                # Every app has the pack's icon already: then the tray asks nothing.
                if (-not $someApps.Count) { $reply.InPlace = [bool](& $module { param($Plan) Test-PlanInPlace $Plan } $reply.Plan) }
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
        }
        'ReapplyShared' {
            $reapply = Get-ReapplyOptions
            $reapply.Remove('PackDirectory')
            $own = Join-Path (Get-BetterIconStateDirectory) 'packs'
            if (Test-Path -LiteralPath $own -PathType Container) { $reapply.PackDirectory = $own }
            $reply.Results = @(Invoke-BetterIconReapply -Scope AllUsers @reapply)
        }
        'Apply' {
            # Apps that get their own icons back in the same run. The others change in any case then.
            if ($null -ne $request['RestoreApplications']) {
                if ([string]$request['ExpectedStateHash'] -cne (Get-RecordsHash $scope $state)) { throw 'Your apps changed while this window was open. No icons changed.' }
                $reply.Results = @(Restore-BetterIcon @options -Application ([string[]]@($request.RestoreApplications)) -ExpectedStateHash $request.ExpectedStateHash -Confirm:$false)
            }
            $expected = @(Get-RequestList 'ExpectedPlan')
            try { $reply.Results += @(Install-BetterIconTheme -Theme $request.Theme @options -ShortcutDirectory $directories -ExpectedPlan $expected @themeOptions @someApps -Confirm:$false) }
            catch {
                if (-not $reply.Results.Count) { throw }
                $reply.Results += @(foreach ($item in $expected) { if ($item['Status'] -eq 'Ready') { @{ Shortcut = $item['Shortcut']; Status = 'Failed'; Message = $_.Exception.Message } } })
            }
        }
        { $_ -in 'RestorePreview','Restore' } {
            $reply.StateHash = Get-RecordsHash $scope $state
            if ($request.Action -eq 'RestorePreview') {
                if (-not $both) { $reply.Results = @(Restore-BetterIcon @options @someApps -WhatIf) }
                else {
                    $reply.Results = @(Add-Scope 'CurrentUser' (Get-RestoreRows ($options + $someApps)))
                    $side = Get-SharedSide
                    if (-not $side.Named -or $side.State) {
                        $sharedOptions = @{ Scope = 'AllUsers' } + $someApps
                        if ($side.State) { $sharedOptions.StateDirectory = $side.State }
                        # The shared records' own hash: the elevated Restore checks it as the personal one checks StateHash.
                        $reply.SharedStateHash = Get-RecordsHash 'AllUsers' $side.State
                        $reply.Results += @(Add-Scope 'AllUsers' (Get-RestoreRows $sharedOptions))
                    }
                }
            }
            else {
                if ([string]$request['ExpectedStateHash'] -cne $reply.StateHash) { throw 'Your apps changed while this window was open. No icons changed.' }
                $reply.Results = @(Restore-BetterIcon @options @someApps -ExpectedStateHash $request.ExpectedStateHash -Originals:($request['Originals'] -eq $true) -Confirm:$false)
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
