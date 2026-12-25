#Requires -Version 5.1
# Real Shell links, isolated Desktop/Start/taskbar directories, no shell pin verbs.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$module = Import-Module (Join-Path $PSScriptRoot 'BetterIcon.Windows.psm1') -Force -PassThru
$root = Join-Path ([IO.Path]::GetTempPath()) ('bi-pins-' + [guid]::NewGuid().ToString('N'))
$user = Join-Path $root 'user'; $common = Join-Path $root 'common'; $pins = Join-Path $root 'pins'
$state = Join-Path $root 'state'; $packs = Join-Path $root 'packs'
$photo = Join-Path $root 'PhotoCraft.exe'; $film = Join-Path $root 'FilmCraft.exe'
foreach ($dir in @($user,$common,$pins)) { $null = [IO.Directory]::CreateDirectory($dir) }
foreach ($exe in @($photo,$film)) { [IO.File]::Copy((Join-Path $env:WINDIR 'System32\where.exe'), $exe) }
& $module {
    param($Personal,$Shared,$Pins)
    $script:testRoots = @{ CurrentUser = $Personal; AllUsers = $Shared; Pins = $Pins }
    function script:Get-ShortcutRoots([string]$Scope) { $script:testRoots[$Scope] }
    function script:Get-TaskbarDirectory { $script:testRoots.Pins }
} $user $common $pins

function Check([bool]$Success, [string]$Name) {
    if (-not $Success) { throw "FAILED $Name ($root)" }
    Write-Host "PASS $Name"
}

function Make-Link([string]$Folder, [string]$Name, [string]$Target, [string]$Arguments = '') {
    $path = Join-Path $Folder ($Name + '.lnk')
    $shell = New-Object -ComObject WScript.Shell
    try {
        $link = $shell.CreateShortcut($path)
        try { $link.TargetPath = $Target; $link.Arguments = $Arguments; $link.WorkingDirectory = $root; $link.Save() }
        finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) }
    }
    finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
    $path
}

function Hash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }

Add-Type -AssemblyName System.Drawing
foreach ($pack in @('First','Second')) {
    $folder = Join-Path $packs $pack
    $null = [IO.Directory]::CreateDirectory($folder)
    $icon = if ($pack -eq 'First') { [Drawing.SystemIcons]::Information } else { [Drawing.SystemIcons]::Error }
    foreach ($app in @('PhotoCraft','FilmCraft')) {
        $stream = [IO.File]::Create((Join-Path $folder ($app + '.ico')))
        try { $icon.Save($stream) } finally { $stream.Dispose() }
    }
}
$source = Make-Link $user 'PhotoCraft' $photo '--workspace A'
$shared = Make-Link $common 'FilmCraft' $film
$pinned = Make-Link $pins 'My photo workspace' $photo '--workspace A'
$sharedPin = Make-Link $pins 'My edits' $film
$differentArgs = Make-Link $pins 'PhotoCraft secondary' $photo '--workspace a'
$unrelated = Make-Link $pins 'FilmCraft' (Join-Path $env:WINDIR 'System32\where.exe')
$sourceHash = Hash $source; $sharedHash = Hash $shared; $pinHash = Hash $pinned; $sharedPinHash = Hash $sharedPin
$otherHash = Hash $unrelated; $argsHash = Hash $differentArgs
$options = @{ Repository = $packs; Theme = 'First/Root'; Scope = 'CurrentUser' }
$plan = @(Get-BetterIconPlan @options)
Check ($plan.Count -eq 3 -and @($plan | Where-Object Reason -eq 'Existing taskbar pin').Count -eq 2) 'Preview includes exactly two verified pins, including a personal pin of a shared app'
Check (@(Get-BetterIconPlan @options -ShortcutDirectory $user).Count -eq 1) 'Explicit shortcut roots stay isolated'
$all = @(Get-BetterIconPlan -Repository $packs -Theme 'First/Root' -Scope AllUsers)
Check ($all.Count -eq 1 -and $all[0].Shortcut -eq $shared) 'Shared scope excludes personal pins'
$oldLocation = Join-Path $pins 'Moved pin.lnk'
[IO.File]::Move($pinned,$oldLocation)
$rejected = $false
try { $null = Install-BetterIconTheme @options -StateDirectory $state -ExpectedPlan $plan -Confirm:$false } catch { $rejected = $true }
Check ($rejected -and -not (Test-Path -LiteralPath $state)) 'A changed set of reviewed pins cancels before any writes'
[IO.File]::Move($oldLocation,$pinned)
$results = @(Install-BetterIconTheme @options -StateDirectory $state -ExpectedPlan $plan -Confirm:$false)
Check (@($results | Where-Object Status -eq 'Applied').Count -eq 3) 'Applying changes the source and both pins'
Check ((Hash $shared) -eq $sharedHash -and (Hash $unrelated) -eq $otherHash -and (Hash $differentArgs) -eq $argsHash) 'Shared source, same-name impostor and different launch arguments are preserved'
$firstIcon = [BetterIcon.Windows.ShellLink]::Read($pinned).IconPath
$options.Theme = 'Second/Root'
$results = @(Install-BetterIconTheme @options -StateDirectory $state -Confirm:$false)
Check (@($results | Where-Object Status -eq 'Applied').Count -eq 3 -and [BetterIcon.Windows.ShellLink]::Read($pinned).IconPath -ine $firstIcon) 'A second pack updates the existing pins in place'
$catalog = @(Get-BetterIconApplication -StateDirectory $state)
$filmTile = $catalog | Where-Object Application -eq 'FilmCraft'
Check ($catalog.Count -eq 2 -and $filmTile.Target -eq $film -and $filmTile.AppliedIconPath -eq [BetterIcon.Windows.ShellLink]::Read($sharedPin).IconPath -and $filmTile.RestoreAvailable) 'The shared app exposes its verified personal pin artwork on a single launcher tile'
Check ($filmTile.Scope -eq 'AllUsers' -and $filmTile.AppliedIconScope -eq 'CurrentUser') 'Running artwork inherited from a pin retains its personal scope on a shared shortcut'
$restored = @(Restore-BetterIcon -Application PhotoCraft -StateDirectory $state -Confirm:$false)
Check (@($restored | Where-Object Status -eq 'Restored').Count -eq 2 -and (Hash $pinned) -eq $pinHash -and (Hash $source) -eq $sourceHash) 'Restoring one app restores its renamed pin and source byte-for-byte'
$managed = [BetterIcon.Windows.ShellLink]::Read($sharedPin).IconPath
$iconBytes = [IO.File]::ReadAllBytes($managed)
[IO.File]::WriteAllBytes($managed,[byte[]]@(1,2,3))
$tile = Get-BetterIconApplication -StateDirectory $state | Where-Object Application -eq 'FilmCraft'
Check (-not $tile.AppliedIconPath -and -not $tile.AppliedIconScope) 'A changed ICO is withheld from running-window synchronization'
[IO.File]::WriteAllBytes($managed,$iconBytes)
[IO.File]::Move($sharedPin,$oldLocation)
$missing = @(Restore-BetterIcon -StateDirectory $state -Confirm:$false)
Check ($missing.Count -eq 1 -and $missing[0].Status -eq 'Failed' -and -not (Test-Path -LiteralPath $sharedPin)) 'Unpinning never causes a missing shortcut to be recreated'
[IO.File]::Move($oldLocation,$sharedPin)
$restored = @(Restore-BetterIcon -StateDirectory $state -Confirm:$false)
Check ($restored.Count -eq 1 -and $restored[0].Status -eq 'Restored' -and (Hash $sharedPin) -eq $sharedPinHash) 'Restore all returns the remaining pin to its original bytes'
$conflicting = Make-Link $user 'FilmCraft test' $photo '--workspace A'
Check (@(Get-BetterIconPlan @options | Where-Object Shortcut -eq $pinned).Count -eq 0) 'Conflicting reference identities prevent pin edits'
# Apps the user added are told apart by their programs: a pin of Notepad is none of Notepad++, whose name has the same letters.
$plusExe = Join-Path $root 'Plus\notepad++.exe'; $plainExe = Join-Path $root 'Plain\notepad.exe'
foreach ($exe in @($plusExe,$plainExe)) { $null = [IO.Directory]::CreateDirectory((Split-Path $exe)); [IO.File]::Copy((Join-Path $env:WINDIR 'System32\where.exe'), $exe) }
$null = [IO.Directory]::CreateDirectory((Join-Path $packs 'Second\Beyond'))
foreach ($key in @('notepad','notepadalso2')) { [IO.File]::Copy((Join-Path $packs 'Second\PhotoCraft.ico'), (Join-Path $packs "Second\Beyond\$key.ico")) }
$null = Make-Link $user 'Notepad++' $plusExe; $null = Make-Link $user 'Notepad' $plainExe
$null = Make-Link $pins 'My editor' $plusExe; $plainPin = Make-Link $pins 'Notepad' $plainExe; $plainPinHash = Hash $plainPin
$plusApp = @{ Key = 'notepad'; Name = 'Notepad++'; Programs = @(@{ Target = $plusExe; Arguments = '' }) }
$plainApp = @{ Key = 'notepadalso2'; Name = 'Notepad'; Programs = @(@{ Target = $plainExe; Arguments = '' }) }
function Get-Editors([object[]]$Added) {
    & $module { param($Apps) Use-BetterIconApplications '' '' $Apps } $Added
    @(Get-BetterIconPlan @options | Where-Object Application -like 'notepad*' | ForEach-Object { (Split-Path -Leaf (Split-Path -Parent $_.Shortcut)) + ' ' + (Split-Path -Leaf $_.Shortcut) + ' ' + $_.Application + ' ' + $_.Status } | Sort-Object) -join '|'
}
$one = Get-Editors @($plusApp)
Check ($one -ceq 'pins My editor.lnk notepad Ready|user Notepad++.lnk notepad Ready') "The pins of an added app are those that start its program ($one)"
$null = @(Install-BetterIconTheme @options -StateDirectory $state -Application notepad -Confirm:$false)
Check ((Hash $plainPin) -eq $plainPinHash) 'A pin of another program whose name has the same letters keeps its icon'
$both = Get-Editors @($plusApp, $plainApp); $second = Get-Editors @($plainApp)
Check ($both -ceq 'pins My editor.lnk notepad Ready|pins Notepad.lnk notepadalso2 Ready|user Notepad.lnk notepadalso2 Ready|user Notepad++.lnk notepad Ready' -and
    $second -ceq 'pins Notepad.lnk notepadalso2 Ready|user Notepad.lnk notepadalso2 Ready') "A second app with the same letters has its own pins, also when it is the only one ($both; $second)"
# As 1.41 left them, by the letters alone: all four had Notepad++'s icon. Its own pin has another name and keeps it.
$null = @(Restore-BetterIcon -StateDirectory $state -Confirm:$false)
& $module { Use-BetterIconApplications '' 'Notepad++' }
$byLetters = @(Install-BetterIconTheme @options -StateDirectory $state -Application notepad -Confirm:$false | Where-Object Status -eq 'Applied').Count
& $module { param($Apps) Use-BetterIconApplications '' '' $Apps } @($plusApp)
$returned = @(& $module { param($State) Restore-StrayShortcuts $State } $state | ForEach-Object { (Split-Path -Leaf (Split-Path -Parent $_.Shortcut)) + ' ' + (Split-Path -Leaf $_.Shortcut) + ' ' + $_.Status } | Sort-Object) -join '|'
Check ($byLetters -eq 4 -and $returned -ceq 'pins Notepad.lnk Restored|user Notepad.lnk Restored' -and (Hash $plainPin) -eq $plainPinHash) "The pin of another program gets its own icon back with its shortcut, and a renamed pin of the added app keeps the app's ($byLetters; $returned)"
# Up to 1.42.1 Explorer's list followed a shortcut that was moved aside for a moment. The names of the list below stand at even and odd places
# among other bytes: two lost pins, one of them a second time, one in order, one whose shortcut has gone as well, and what only looks alike.
$real = Join-Path $root 'User Pinned\TaskBar'; $null = [IO.Directory]::CreateDirectory($real); $named = ([char]0xDC).ToString() + 'bung (2).lnk'
foreach ($name in 'PhotoCraft.lnk','My edits.lnk','Craft.lnk',$named) { [IO.File]::WriteAllText((Join-Path $real $name), 'x') }
$list = [Collections.Generic.List[byte]]::new(); $list.AddRange([byte[]]@(0,7,1,0,0))
foreach ($name in 'PhotoCraft.lnk~RF23607936.TMP','My edits.lnk',"$named~RFa1.TMP",'Gone.lnk~RF2b.TMP','PhotoCraft.lnk~RF23607936.TMP','My edits.lnk~RF.TMP','My edits.lnk~RF12.') {
    $list.AddRange([Text.Encoding]::Unicode.GetBytes($name)); $list.AddRange([byte[]]@(0,0,0x1D,0,0xEF))
}
$list.Add(255)
$lost = @([BetterIcon.Windows.TaskbarPins]::Lost($list.ToArray(), $real) | ForEach-Object { Split-Path -Leaf $_ } | Sort-Object) -join '|'
$none = @([BetterIcon.Windows.TaskbarPins]::Lost($null, $real)).Count + @([BetterIcon.Windows.TaskbarPins]::Lost([byte[]]@(255), $real)).Count + @([BetterIcon.Windows.TaskbarPins]::Lost($list.ToArray(), (Join-Path $root 'nowhere'))).Count
# Craft.lnk ends as PhotoCraft.lnk does: Explorer has no pin of that name, so nothing comes of it.
Check ($lost -ceq "Craft.lnk~RF23607936.TMP|PhotoCraft.lnk~RF23607936.TMP|$named~RFa1.TMP" -and $none -eq 0) "Pins that Explorer lists under the name of a shortcut moved aside are found by it ($lost)"
$news = { param($Path) [BetterIcon.Windows.ShellLink]::News($Path) -join ' ' }
Check ((& $news (Join-Path $real 'PhotoCraft.lnk')) -ceq '1 8192' -and (& $news $source) -ceq '8192') 'The taskbar is told of a new icon with the message that makes it draw a pin again, every other place that the shortcut changed'
# All passed, so there is nothing left to look at. A failed check ends the run before this line, and its folder stays.
[IO.Directory]::Delete($root, $true)
