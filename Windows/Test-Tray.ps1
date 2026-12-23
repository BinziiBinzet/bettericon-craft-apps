#Requires -Version 5.1
# Integration coverage for the JSON bridge used by the native tray application.
[CmdletBinding()]
param([string]$ArtifactDirectory = [IO.Path]::GetTempPath())
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'BetterIcon.Windows.psm1') -Force
$root = Join-Path $ArtifactDirectory ('bettericon-tray-tests-' + [guid]::NewGuid().ToString('N'))
$links = Join-Path $root 'links'; $state = Join-Path $root 'state'
# In a source checkout the workers build their SVG renderer here, not in this account's BetterIcon state.
$env:BETTERICON_TRAY_BUILD = Join-Path $root 'tray build'
$null = [IO.Directory]::CreateDirectory($links)
$checks = New-Object 'Collections.Generic.List[object]'
$failure = $null
function Assert([bool]$Condition,[string]$Name) {
    $checks.Add([pscustomobject]@{Test=$Name;Passed=$Condition})
    if (-not $Condition) { throw "FAIL: $Name" }
    Write-Host "PASS: $Name"
}
function Run-Worker([string]$Action, [object[]]$Plan = @(), [string]$StateHash = '', [string]$Application, [string]$Scope = 'CurrentUser', [string]$State = $state, [hashtable]$Extra = @{}) {
    $requestPath = Join-Path $root ('request-' + [guid]::NewGuid().ToString('N') + '.json')
    $responsePath = $requestPath + '.response.json'
    $request = @{Action=$Action;Theme='Cardboard';Scope=$Scope;ShortcutDirectory=@($links);StateDirectory=$State;ExpectedPlan=$Plan;ExpectedStateHash=$StateHash}
    if ($PSBoundParameters.ContainsKey('Application')) { $request.Application = $Application }
    foreach ($key in $Extra.Keys) { $request[$key] = $Extra[$key] }
    [IO.File]::WriteAllText($requestPath,($request | ConvertTo-Json -Depth 12),[Text.UTF8Encoding]::new($false))
    & (Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'BetterIcon.TrayWorker.ps1') -RequestPath $requestPath -ResponsePath $responsePath | Out-Null
    Get-Content -LiteralPath $responsePath -Raw -Encoding UTF8 | ConvertFrom-Json
}
try {
    $shell = New-Object -ComObject WScript.Shell
    try {
        foreach ($name in @('PhotoCraft','SolidCraft CAD')) {
            $shortcut = $shell.CreateShortcut((Join-Path $links ($name + '.lnk')))
            $shortcut.TargetPath = Join-Path $env:WINDIR 'System32\notepad.exe'
            $shortcut.Arguments = ''; $shortcut.IconLocation = (Join-Path $env:WINDIR 'System32\shell32.dll') + ',2'; $shortcut.Save()
            [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut) | Out-Null
        }
    }
    finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    $original = @{}; foreach ($path in @(Get-ChildItem -LiteralPath $links -File)) { $original[$path.FullName] = (Get-FileHash -LiteralPath $path.FullName).Hash }
    $catalog = Run-Worker 'Catalog'
    Assert ($catalog.Success -and $catalog.Catalog.Apps.Count -eq 2 -and $catalog.Catalog.Themes.Count -eq 130 -and @($catalog.Catalog.Themes | Where-Object Expanded).Count -eq 13) 'Tray catalog includes installed fixture apps and all current themes, 13 of them expanded'
    Assert (-not (Test-Path -LiteralPath $state)) 'Catalog does not create an icon installation'
    $preview = Run-Worker 'Preview'
    Assert ($preview.Success -and $preview.Plan.Count -eq 2 -and -not (Test-Path -LiteralPath $state)) 'Tray preview is read-only and returns exact shortcut plans'
    $badPlan = @($preview.Plan | Select-Object *)
    $badPlan[0].OriginalHash = '0' * 64
    $stale = Run-Worker 'Apply' $badPlan
    Assert (-not $stale.Success -and $stale.Error -ceq 'Your apps changed while this window was open. No icons changed. Choose Apply icons again.' -and -not (Test-Path -LiteralPath $state)) 'JSON apply rejects a stale preview before creating state, and says what to do'
    $preview = Run-Worker 'Preview'
    $apply = Run-Worker 'Apply' $preview.Plan
    Assert ($apply.Success -and @($apply.Results | Where-Object Status -eq 'Applied').Count -eq 2) 'Tray JSON apply installs the selected theme'
    $catalog = Run-Worker 'Catalog'
    Assert ($catalog.Success -and @($catalog.Catalog.Apps | Where-Object { -not $_.RestoreAvailable -or $_.OriginalIconPath -ine (Join-Path $env:WINDIR 'System32\shell32.dll') -or $_.OriginalIconIndex -ne 2 }).Count -eq 0) 'Tray catalog supplies verified original icon resources and individual restore availability'
    $rejected = $false
    try { Restore-BetterIcon -StateDirectory $state -ExpectedStateHash ('0' * 64) -Confirm:$false | Out-Null }
    catch { $rejected = $_.Exception.Message -ceq 'Your apps changed while this window was open. No icons changed.' }
    Assert $rejected 'Restore rechecks the confirmed manifest while holding the state lock'
    $restorePreview = Run-Worker 'RestorePreview'
    Assert ($restorePreview.Success -and $restorePreview.Results.Count -eq 2 -and $restorePreview.StateHash) 'Tray restoration provides a reviewable preview'
    $individualPreview = Run-Worker -Action RestorePreview -Application PhotoCraft
    Assert ($individualPreview.Success -and $individualPreview.Results.Count -eq 1 -and $individualPreview.Results[0].Shortcut -eq (Join-Path $links 'PhotoCraft.lnk')) 'Tray individual preview is restricted to the selected canonical app'
    # Several apps at once, as when icons beyond ArtCraft are turned off. A list with an unknown app, or with none, is refused as a whole.
    $severalPreview = Run-Worker -Action RestorePreview -Extra @{ Applications = @('PhotoCraft','SolidCraft') }; $onlySolid = Run-Worker -Action RestorePreview -Extra @{ Applications = @('SolidCraft') }
    $strange = Run-Worker -Action RestorePreview -Extra @{ Applications = @('PhotoCraft','NotAnApp') }; $noApps = Run-Worker -Action RestorePreview -Extra @{ Applications = @() }
    Assert ($severalPreview.Success -and $severalPreview.Results.Count -eq 2 -and $onlySolid.Success -and $onlySolid.Results.Count -eq 1 -and $onlySolid.Results[0].Shortcut -eq (Join-Path $links 'SolidCraft CAD.lnk') -and -not $strange.Success -and -not $noApps.Success) 'The tray can ask for several apps at once, and gets those and no others'
    $manifest = Join-Path $state 'manifest.json'
    $manifestBytes = [IO.File]::ReadAllBytes($manifest)
    [IO.File]::AppendAllText($manifest, ' ')
    $staleRestore = Run-Worker 'Restore' @() $restorePreview.StateHash
    Assert (-not $staleRestore.Success) 'Tray restoration rejects state changed after confirmation'
    [IO.File]::WriteAllBytes($manifest, $manifestBytes)
    $solidPath = Join-Path $links 'SolidCraft CAD.lnk'
    $solidHash = (Get-FileHash -LiteralPath $solidPath).Hash
    $beforeManifestHash = (Get-FileHash -LiteralPath $manifest).Hash
    $wrongScope = Run-Worker -Action RestorePreview -Application PhotoCraft -Scope AllUsers
    Assert (-not $wrongScope.Success -and (Get-FileHash -LiteralPath $manifest).Hash -ceq $beforeManifestHash) 'Individual restore cannot read or mutate another shortcut scope'
    foreach ($invalidApplication in @('NotAnApp','')) {
        $badApplication = Run-Worker -Action Restore -Application $invalidApplication -StateHash $restorePreview.StateHash
        Assert (-not $badApplication.Success -and (Get-FileHash -LiteralPath $manifest).Hash -ceq $beforeManifestHash -and (Get-FileHash -LiteralPath $solidPath).Hash -ceq $solidHash) 'Tray rejects invalid or empty application without restoring all apps'
    }
    # Records that can't be read cost a preview of both locations only their own one. Asked for alone, it fails and says why.
    $sharedSide = @{ SharedShortcutDirectory = @(Join-Path $root 'shared links'); SharedStateDirectory = (Join-Path $root 'shared state') }
    $null = [IO.Directory]::CreateDirectory($sharedSide.SharedShortcutDirectory[0]); $null = [IO.Directory]::CreateDirectory($sharedSide.SharedStateDirectory)
    $cutManifest = [byte[]]$manifestBytes[0..([int]($manifestBytes.Length / 2))]
    [IO.File]::WriteAllBytes((Join-Path $sharedSide.SharedStateDirectory 'manifest.json'), $cutManifest)
    $sharedDamaged = Run-Worker -Action RestorePreview -Scope Both -Extra $sharedSide
    [IO.File]::WriteAllBytes($manifest, $cutManifest)
    $bothDamaged = Run-Worker -Action RestorePreview -Scope Both -Extra $sharedSide
    $aloneDamaged = Run-Worker 'RestorePreview'; $planDamaged = Run-Worker 'Preview'
    $badDamaged = Run-Worker -Action RestorePreview -Scope Both -Application 'NotAnApp' -Extra $sharedSide
    $stayed = [Convert]::ToBase64String([IO.File]::ReadAllBytes($manifest)) -ceq [Convert]::ToBase64String($cutManifest)
    [IO.File]::WriteAllBytes($manifest, $manifestBytes)
    $unread = 'Cannot read the backup manifest (manifest.json)*'
    $sharedRow = @($sharedDamaged.Results | Where-Object Scope -eq 'AllUsers'); $ownRow = @($bothDamaged.Results | Where-Object Scope -eq 'CurrentUser')
    Assert ($sharedDamaged.Success -and $sharedDamaged.Results.Count -eq 3 -and @($sharedDamaged.Results | Where-Object { $_.Scope -eq 'CurrentUser' -and $_.Status -eq 'Preview' }).Count -eq 2 -and
        $sharedRow.Count -eq 1 -and $sharedRow[0].Status -eq 'Unreadable' -and $sharedRow[0].Message -like $unread) 'With both places previewed, shared records that cannot be read leave the own ones to be restored and are named'
    Assert ($bothDamaged.Success -and $bothDamaged.Results.Count -eq 2 -and $ownRow.Count -eq 1 -and $ownRow[0].Status -eq 'Unreadable' -and -not $badDamaged.Success -and
        -not $aloneDamaged.Success -and $aloneDamaged.Error -like $unread -and $planDamaged.Success -and $planDamaged.Plan.Count -eq 2 -and @($planDamaged.Plan | Where-Object { $_.Status -ne 'Unreadable' -or $_.Reason -notlike $unread }).Count -eq 0 -and $stayed) `
        'Records that cannot be read are named before an Apply or a Restore is confirmed, and stay as they are'
    # With both places previewed, one or both may have nothing to change or to restore. Of an Apply the reply says whether every
    # app has the pack's icon already, by the records of its own place: the shared ones here name another folder's icons.
    $noLinks = Join-Path $root 'no links'; $null = [IO.Directory]::CreateDirectory($noLinks)
    $sharedCopy = Join-Path $root 'shared copy'; Copy-Item -LiteralPath $state -Destination $sharedCopy -Recurse
    [IO.File]::WriteAllText((Join-Path $sharedCopy 'manifest.json'), [IO.File]::ReadAllText($manifest).Replace('"CurrentUser"', '"AllUsers"'))
    $nothing = @{ ShortcutDirectory = @($noLinks); StateDirectory = (Join-Path $root 'no state'); SharedShortcutDirectory = @($noLinks); SharedStateDirectory = (Join-Path $root 'no shared state') }
    $ownSide = $nothing.Clone(); $ownSide.ShortcutDirectory = @($links); $ownSide.StateDirectory = $state
    $otherSide = $nothing.Clone(); $otherSide.SharedShortcutDirectory = @($links); $otherSide.SharedStateDirectory = $sharedCopy
    $found = @(foreach ($side in $ownSide, $otherSide, $nothing) {
        foreach ($action in 'Preview', 'RestorePreview') {
            $reply = Run-Worker -Action $action -Scope Both -Extra $side
            $rows = @($(if ($action -eq 'Preview') { $reply.Plan } else { $reply.Results }) | Where-Object { $_ } | ForEach-Object { $_.Scope })
            if ($reply.Success) { "$($rows.Count) $($rows | Select-Object -Unique)".TrimEnd() + $(if ($action -eq 'Preview' -and $reply.InPlace) { ' in place' }) } else { $reply.Error }
        }
    }) -join ', '
    Assert ($found -ceq '2 CurrentUser in place, 2 CurrentUser, 2 AllUsers, 2 AllUsers, 0, 0') "A preview of both places lists what there is where one has nothing to change or to restore, and says when every app has the pack's icon already ($found)"
    $individualRestore = Run-Worker -Action Restore -Application PhotoCraft -StateHash $individualPreview.StateHash
    $remainingManifest = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert ($individualRestore.Success -and $individualRestore.Results.Count -eq 1 -and $individualRestore.Results[0].Status -eq 'Restored' -and $remainingManifest.Entries.Count -eq 1 -and $remainingManifest.Entries[0].Path -eq $solidPath -and (Get-FileHash -LiteralPath $solidPath).Hash -ceq $solidHash) 'Tray restores only selected app and leaves other app managed and unchanged'
    $restorePreview = Run-Worker 'RestorePreview'
    $restored = Run-Worker 'Restore' @() $restorePreview.StateHash
    Assert ($restored.Success -and @($restored.Results | Where-Object Status -eq 'Restored').Count -eq 1) 'Older JSON requests without Application still restore every remaining app'
    foreach ($path in $original.Keys) { Assert ((Get-FileHash -LiteralPath $path).Hash -ceq $original[$path]) 'Tray restore preserves exact original shortcut bytes' }
    $shell = New-Object -ComObject WScript.Shell
    $launcherPath = Join-Path $links 'ArtCraft Launcher.lnk'
    try {
        $link = $shell.CreateShortcut($launcherPath); $link.TargetPath = Join-Path $env:WINDIR 'System32\cmd.exe'; $link.Save()
        [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) | Out-Null
    }
    finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    $launcherHash = (Get-FileHash -LiteralPath $launcherPath).Hash
    $launcherCatalog = Run-Worker 'Catalog'
    $launcher = @($launcherCatalog.Catalog.Apps | Where-Object Application -eq ArtCraftLauncher)
    Assert ($launcherCatalog.Success -and $launcher.Count -eq 1 -and $launcher[0].UsingDefaultIcon -and -not $launcher[0].RestoreAvailable -and $launcher[0].IconPath -ieq (Join-Path $env:WINDIR 'System32\cmd.exe')) 'Tray exposes the launcher executable icon and an existing-default state without requiring a backup'
    $launcherPreview = Run-Worker -Action RestorePreview -Application ArtCraftLauncher
    $launcherNoop = Run-Worker -Action Restore -Application ArtCraftLauncher -StateHash $launcherPreview.StateHash
    Assert ($launcherPreview.Success -and $launcherNoop.Success -and $launcherNoop.Results.Count -eq 0 -and (Get-FileHash -LiteralPath $launcherPath).Hash -ceq $launcherHash) 'The worker accepts ArtCraft Launcher and preserves an already-default shortcut'
    $invalid = Run-Worker 'Execute arbitrary command'
    Assert (-not $invalid.Success -and $invalid.Error -eq 'Unknown tray operation.') 'The tray bridge accepts only defined operations'

    # Checks after app updates go through the same bridge. An update is simulated as an MSI does it: the
    # shortcut is deleted and written again with the app's own icon.
    function Invoke-FakeUpdate([string]$Path) {
        $shell = New-Object -ComObject WScript.Shell
        try {
            $old = $shell.CreateShortcut($Path); $target = $old.TargetPath; $arguments = $old.Arguments
            [Runtime.InteropServices.Marshal]::FinalReleaseComObject($old) | Out-Null
            [IO.File]::Delete($Path)
            $new = $shell.CreateShortcut($Path); $new.TargetPath = $target; $new.Arguments = $arguments; $new.Description = 'Updated by a fake installer.'; $new.Save()
            [Runtime.InteropServices.Marshal]::FinalReleaseComObject($new) | Out-Null
        }
        finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
        [IO.File]::SetLastWriteTimeUtc($Path, [DateTime]::UtcNow.AddMinutes(-1))
    }
    $photoPath = Join-Path $links 'PhotoCraft.lnk'
    $preview = Run-Worker 'Preview'
    $apply = Run-Worker 'Apply' $preview.Plan
    if (-not $apply.Success) { throw "The re-apply fixture did not apply: $($apply.Error)" }
    Invoke-FakeUpdate $photoPath
    $reapply = Run-Worker 'Reapply'
    $photoRow = @($reapply.Results | Where-Object Shortcut -eq $photoPath)
    $photoApp = @($reapply.Apps | Where-Object Shortcut -eq $photoPath)
    Assert ($reapply.Success -and $photoRow.Count -eq 1 -and $photoRow[0].Status -eq 'Reapplied' -and $photoApp.Count -eq 1 -and $photoApp[0].AppliedIconPath -and
        [BetterIcon.Windows.ShellLink]::Read($photoPath).IconPath -ieq $photoApp[0].AppliedIconPath) 'The bridge re-apply puts the recorded artwork back after a fake update and returns the fresh app list'
    $freshState = Join-Path $root 'fresh state'
    $nothing = Run-Worker 'Reapply' -State $freshState
    Assert ($nothing.Success -and @($nothing.Results).Count -eq 0 -and -not (Test-Path -LiteralPath $freshState)) 'The bridge re-apply creates no state when nothing needs fixing'
    Invoke-FakeUpdate $photoPath
    $linkHash = (Get-FileHash -LiteralPath $photoPath).Hash; $manifestHash = (Get-FileHash -LiteralPath $manifest).Hash
    $readOnly = Run-Worker 'ReapplyPreview'
    Assert ($readOnly.Success -and @($readOnly.Results | Where-Object { $_.Shortcut -eq $photoPath -and $_.Status -eq 'Ready' -and $_.Change -eq 'Updated' }).Count -eq 1 -and
        (Get-FileHash -LiteralPath $photoPath).Hash -ceq $linkHash -and (Get-FileHash -LiteralPath $manifest).Hash -ceq $manifestHash) 'The bridge re-apply preview is read-only'
    $shared = Run-Worker 'ReapplyShared' -Scope AllUsers
    # Unelevated, the administrator check refuses; elevated, the refusal of other folders does.
    Assert (-not $shared.Success -and ($shared.Error -like 'All-users changes require an administrator*' -or $shared.Error -ceq 'Shared re-apply does not accept other folders.') -and
        (Get-FileHash -LiteralPath $photoPath).Hash -ceq $linkHash -and (Get-FileHash -LiteralPath $manifest).Hash -ceq $manifestHash) 'Shared re-apply through the bridge refuses without elevation and writes nothing'
    $badSkip = Run-Worker 'Reapply' -Extra @{ Skip = @(@{ Path = 'relative.lnk'; Hash = 'x' }) }
    $badApps = Run-Worker 'Reapply' -Extra @{ SkipApps = @('NotAnApp') }
    Assert (-not $badSkip.Success -and $badSkip.Error -ceq 'Invalid skip list.' -and -not $badApps.Success -and $badApps.Error -ceq 'Unknown ArtCraft app.' -and
        (Get-FileHash -LiteralPath $photoPath).Hash -ceq $linkHash -and (Get-FileHash -LiteralPath $manifest).Hash -ceq $manifestHash) 'The bridge rejects a malformed skip list'
    # An elevated worker inherits none of the tray's environment, so each request names the further apps of ArtCraft
    # Launcher's catalog. The worker knows those, and no others.
    $furtherApps = Run-Worker 'ReapplyPreview' -Extra @{ SkipApps = @('PaperInkCraft'); Apps = @('Paper Ink Craft') }
    $noFurther = Run-Worker 'ReapplyPreview' -Extra @{ SkipApps = @('PaperInkCraft') }
    Assert ($furtherApps.Success -and -not $noFurther.Success -and $noFurther.Error -ceq 'Unknown ArtCraft app.' -and
        (Get-FileHash -LiteralPath $photoPath).Hash -ceq $linkHash -and (Get-FileHash -LiteralPath $manifest).Hash -ceq $manifestHash) 'A worker knows the further apps its request names, and no others'
    # Each request also says what the added apps are: the key of a second one with the same letters, and the programs that tell
    # the two apart. Without the programs a name's letters decide.
    $notepads = @{ 'Notepad++' = (Join-Path $root 'apps\Notepad++\notepad++.exe'); 'Notepad' = (Join-Path $root 'apps\Notepad\notepad.exe') }
    $shell = New-Object -ComObject WScript.Shell
    try {
        foreach ($name in $notepads.Keys) {
            $null = [IO.Directory]::CreateDirectory((Split-Path $notepads[$name])); [IO.File]::Copy((Join-Path $env:WINDIR 'System32\where.exe'), $notepads[$name])
            $link = $shell.CreateShortcut((Join-Path $links "$name.lnk")); $link.TargetPath = $notepads[$name]; $link.Save(); [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) | Out-Null
        }
    }
    finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    $addedApps = @(@{ Key = 'notepad'; Name = 'Notepad++'; Programs = @(@{ Target = $notepads['Notepad++']; Arguments = '' }) }, @{ Key = 'notepadalso2'; Name = 'Notepad'; Programs = @(@{ Target = $notepads['Notepad']; Arguments = '' }) })
    $notepadApps = { param($Reply) @($Reply.Catalog.Apps | Where-Object Name -like 'Notepad*' | ForEach-Object { $_.Name + ' ' + $_.Application } | Sort-Object) -join '|' }
    $two = Run-Worker 'Catalog' -Extra @{ CustomApps = @('Notepad++','Notepad'); AddedApps = $addedApps; ReturnStrays = $true }
    $one = Run-Worker 'Catalog' -Extra @{ CustomApps = @('Notepad++'); AddedApps = @($addedApps[0]) }
    $names = Run-Worker 'Catalog' -Extra @{ CustomApps = @('Notepad++') }
    $kept = Run-Worker 'ReapplyPreview' -Extra @{ CustomApps = @('Notepad++','Notepad'); AddedApps = $addedApps; SkipApps = @('notepadalso2') }
    $unknown = Run-Worker 'ReapplyPreview' -Extra @{ CustomApps = @('Notepad++'); AddedApps = @($addedApps[0]); SkipApps = @('notepadalso2') }
    Assert ((& $notepadApps $two) -ceq 'Notepad notepadalso2|Notepad++ notepad' -and (& $notepadApps $one) -ceq 'Notepad++ notepad' -and (& $notepadApps $names) -ceq 'Notepad notepad|Notepad++ notepad' -and
        $null -ne $two.Strays -and @($two.Strays).Count -eq 0 -and $null -eq $one.Strays -and $kept.Success -and -not $unknown.Success -and $unknown.Error -ceq 'Unknown ArtCraft app.' -and
        (Get-FileHash -LiteralPath $photoPath).Hash -ceq $linkHash -and (Get-FileHash -LiteralPath $manifest).Hash -ceq $manifestHash) "The bridge tells added apps apart by the programs its request names, and looks for wrongly themed shortcuts only when it is asked ($(& $notepadApps $two); $(& $notepadApps $one); $(& $notepadApps $names))"
    foreach ($name in $notepads.Keys) { [IO.File]::Delete((Join-Path $links "$name.lnk")) }
    # A shortcut MailCraft's own install adds after the last Apply, while that install runs, as the installer's log records it.
    $mailExe = Join-Path $root 'apps\MailCraft\mailcraft.exe'
    $null = [IO.Directory]::CreateDirectory((Split-Path $mailExe)); [IO.File]::Copy((Join-Path $env:WINDIR 'System32\notepad.exe'), $mailExe)
    $mailPath = Join-Path $links 'MailCraft.lnk'
    $shell = New-Object -ComObject WScript.Shell
    try { $link = $shell.CreateShortcut($mailPath); $link.TargetPath = $mailExe; $link.Save(); [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) | Out-Null }
    finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
    $created = [DateTime]::UtcNow.AddSeconds(-90)
    [IO.File]::SetCreationTimeUtc($mailPath, $created); [IO.File]::SetLastWriteTimeUtc($mailPath, $created)
    $record = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
    $record.LastApply.Utc = [DateTime]::UtcNow.AddMinutes(-10).ToString('o')
    [IO.File]::WriteAllText($manifest, ($record | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
    $sessions = Join-Path $root 'installer sessions.json'
    [IO.File]::WriteAllText($sessions, (ConvertTo-Json -InputObject @(@{ Start = $created.AddSeconds(-10).ToString('o'); End = $created.AddSeconds(10).ToString('o'); Names = @('C:\Fixture\mailcraft-0.42.0-windows-x64.msi') }) -Depth 4))
    $mailHash = (Get-FileHash -LiteralPath $mailPath).Hash
    $defaults = Run-Worker 'Reapply' -Extra @{ InstallerLogFile = $sessions }
    $untouched = $defaults.Success -and @($defaults.Results | Where-Object Shortcut -eq $mailPath).Count -eq 0 -and (Get-FileHash -LiteralPath $mailPath).Hash -ceq $mailHash
    $themed = Run-Worker 'Reapply' -Extra @{ InstallerLogFile = $sessions; ThemeNew = $true }
    $mailRow = @($themed.Results | Where-Object Shortcut -eq $mailPath)
    Assert ($untouched -and $themed.Success -and $mailRow.Count -eq 1 -and $mailRow[0].Status -eq 'Applied' -and $mailRow[0].Change -eq 'New' -and
        [BetterIcon.Windows.ShellLink]::Read($mailPath).IconPath.StartsWith((Join-Path $state 'icons'), [StringComparison]::OrdinalIgnoreCase)) 'The bridge themes a shortcut an app''s own install adds only while the tray has a pack applied'
    # Another BetterIcon operation, such as a second tray signed in to this PC, holds the records for longer than
    # a pass waits. That is no damage to the records: the tray is told to try again later.
    Invoke-FakeUpdate $photoPath
    $linkHash = (Get-FileHash -LiteralPath $photoPath).Hash
    $held = [IO.File]::Open((Join-Path $state 'operation.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try { $locked = Run-Worker 'Reapply' } finally { $held.Dispose() }
    $lockRows = @($locked.Results | Where-Object { $_.Scope -eq 'CurrentUser' -and -not $_.Shortcut })
    Assert ($locked.Success -and $lockRows.Count -eq 1 -and $lockRows[0].Status -eq 'InFlux' -and $lockRows[0].Detail -eq 'Locked' -and (Get-FileHash -LiteralPath $photoPath).Hash -ceq $linkHash) 'A state lock another operation holds makes the bridge answer still being updated, not unreadable'
    [IO.File]::WriteAllText((Join-Path $root 'fixture.json'), (@{ShortcutDirectory=@($links);StateDirectory=$state}|ConvertTo-Json), [Text.UTF8Encoding]::new($false))

    # A downloaded pack whose artwork is WebP only, in its own state: a refreshed pack list names it beside the seed.
    $module = Get-Module BetterIcon.Windows
    $webpState = Join-Path $root 'webp state'
    $lossless = [Convert]::FromBase64String('UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEA8wPMM9KPMf8BDTEPqXdpsCEf2fAHq95QA=')
    $blob = { param([byte[]]$Bytes) $sha = [Security.Cryptography.SHA1]::Create(); try { [BitConverter]::ToString($sha.ComputeHash([byte[]]([Text.Encoding]::ASCII.GetBytes('blob ' + $Bytes.Length + [char]0) + $Bytes))).Replace('-','').ToLowerInvariant() } finally { $sha.Dispose() } }
    $seedLine = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'PackCatalog.tsv'))[0]
    $webpPack = & $module {
        param($state, $seed, $art, $sha)
        $entries = @(foreach ($path in 'Craft-Icons-WebPFixture/Only/PhotoCraft.webp', 'Craft-Icons-WebPFixture/Only/FileTypes/pcraft.webp') { [pscustomobject]@{ path = $path; sha = $sha; type = 'blob'; mode = '100644'; size = $art.Length } })
        $lines = [string[]](@(('a' * 40) + [char]9 + $seed) + @(ConvertTo-PackCatalogRows $entries))
        Write-PackSnapshot (Join-Path $state 'pack-catalog\latest.tsv') $lines
        $pack = @((Read-PackSnapshot $lines $state).Values)[0]
        [void][IO.Directory]::CreateDirectory((Join-Path $pack.Path 'FileTypes'))
        [IO.File]::WriteAllBytes((Join-Path $pack.Path 'PhotoCraft.webp'), $art); [IO.File]::WriteAllBytes((Join-Path $pack.Path 'FileTypes\pcraft.webp'), $art)
        [IO.File]::WriteAllText((Join-Path $pack.Path '.complete'), $lines[0])
        Write-PackSnapshot (Join-Path (Join-Path $state 'pack-catalog/installed') ((Get-PathId (Join-Path $state $pack.Id)) + '.tsv')) ([string[]](@(('a' * 40)) + $pack.Rows.ToArray()))
        $pack.Id
    } $webpState $seedLine $lossless (& $blob $lossless)
    $packages = $env:BETTERICON_TEST_LIBWEBP
    $priorDecoder = $env:BETTERICON_WEBP_DECODER
    $env:BETTERICON_WEBP_DECODER = 'libwebp'
    try {
        $hidden = @((Run-Worker 'Catalog' -State $webpState).Catalog.Themes | Where-Object Id -eq $webpPack)
        $left = @($hidden | ForEach-Object { $_.LeftOut })
        $offerReason = & $module { (Get-WebpArtworkType)::NoDecoder }
        Assert ($hidden.Count -eq 1 -and $hidden[0].IconCount -eq 0 -and $hidden[0].FileIconCount -eq 0 -and @($hidden[0].Icons).Count -eq 0 -and $left.Count -eq 2 -and
            ($left | Where-Object Kind -eq 'App').Item -ceq 'PhotoCraft' -and ($left | Where-Object Kind -eq 'File').Item -ceq '.pcraft' -and @($left | Where-Object Reason -cne $offerReason).Count -eq 0) 'Without a WebP decoder, the bridge lists a WebP-only pack with each item it leaves out and the reason that offers WebP support'
        if (-not $packages -or -not (Test-Path -LiteralPath (Join-Path $packages 'BetterIcon-libwebp-1.6.0-x64.zip'))) { Write-Host 'SKIP After WebP support is installed, the next request loads the left-out WebP items, without restarting BetterIcon (BETTERICON_TEST_LIBWEBP names no folder with the release zips)' }
        else {
            $priorState = $env:BETTERICON_DOWNLOAD_STATE; $priorSource = $env:BETTERICON_LIBWEBP_SOURCE
            $env:BETTERICON_DOWNLOAD_STATE = $webpState; $env:BETTERICON_LIBWEBP_SOURCE = $packages
            try { & $module { $null = Get-WebpArtworkType; $script:LibWebPType::InstallFromRelease('x64', [Threading.CancellationToken]::None) } }
            finally { $env:BETTERICON_DOWNLOAD_STATE = $priorState; $env:BETTERICON_LIBWEBP_SOURCE = $priorSource }
            $shown = @((Run-Worker 'Catalog' -State $webpState).Catalog.Themes | Where-Object Id -eq $webpPack)
            Assert ($shown.Count -eq 1 -and $shown[0].IconCount -eq 1 -and @($shown[0].Icons).Count -eq 1 -and $shown[0].Icons[0].Path.EndsWith('PhotoCraft.webp') -and $shown[0].FileIcons.'.pcraft'.EndsWith('pcraft.webp') -and
                @($shown[0].LeftOut).Count -eq 0) 'After WebP support is installed, the next request loads the left-out WebP items, without restarting BetterIcon'
        }
    }
    finally { $env:BETTERICON_WEBP_DECODER = $priorDecoder }
}
catch { $failure = $_.Exception.Message; [Console]::Error.WriteLine($_) }
finally {
    $receipt = @{Version=Get-BetterIconVersion;PowerShell=$PSVersionTable.PSVersion.ToString();Passed=($null -eq $failure);Error=$failure;Checks=@($checks.ToArray());Artifacts=$root}
    [IO.File]::WriteAllText((Join-Path $root 'results.json'),($receipt|ConvertTo-Json -Depth 8))
    Write-Host "Tray test receipt: $(Join-Path $root 'results.json')"
}
if ($failure) { exit 1 }
Write-Host "Passed $($checks.Count) tray bridge checks."
exit 0
