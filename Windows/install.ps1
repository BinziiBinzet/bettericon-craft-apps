#Requires -Version 5.1
<#
.SYNOPSIS
Apply an existing PNG or ICO theme to Windows Desktop and Start-menu shortcuts.
.EXAMPLE
.\install.ps1 -ListThemes
.EXAMPLE
.\install.ps1 -Theme Cardboard -WhatIf
.EXAMPLE
.\install.ps1 -Theme Cardboard -Scope AllUsers
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'Medium')]
param(
    [string]$Theme,
    [ValidateSet('CurrentUser','AllUsers')][string]$Scope = 'CurrentUser',
    [switch]$ListThemes,
    [switch]$Yes,
    [string[]]$ShortcutDirectory,
    [string]$StateDirectory,
    [switch]$PassThru
)
$ErrorActionPreference = 'Stop'
try {
    $module = Import-Module (Join-Path $PSScriptRoot 'BetterIcon.Windows.psm1') -Force -PassThru
    # The tray names the apps that ArtCraft brought out after this version. Here they come from the lists it reads.
    if (-not $env:BETTERICON_APPS) { & $module { param($State) Use-BetterIconApplications (Get-SavedApplicationNames $State) } $StateDirectory }
    Write-Host "BetterIcon-Craft Apps - Windows $(Get-BetterIconVersion)"
    # This script changes ArtCraft's apps alone, for which an expanded pack has its style's own icons. It is not listed.
    if ($ListThemes) {
        Get-BetterIconTheme | Where-Object { !$_.Expanded } | Select-Object Id,Author,IconCount,Status | Format-Table -AutoSize | Out-Host
        return
    }
    if (-not $Theme) {
        if ($Yes -or $WhatIfPreference) { throw 'Specify -Theme, or use -ListThemes to see available choices.' }
        $themes = @(Get-BetterIconTheme | Where-Object { $_.Status -eq 'Available' -and !$_.Expanded })
        if (-not $themes.Count) { throw 'No PNG or ICO themes were found in the repository icon packs.' }
        for ($index = 0; $index -lt $themes.Count; $index++) { Write-Host ('  {0}. {1}' -f ($index + 1), $themes[$index].Id) }
        $choice = Read-Host 'Choose a theme number (Enter to cancel)'
        if (-not $choice) { return }
        $number = 0
        if (-not [int]::TryParse($choice, [ref]$number) -or $number -lt 1 -or $number -gt $themes.Count) { throw 'Invalid theme number.' }
        $Theme = $themes[$number - 1].Id
    }
    Write-Host "Scope: $Scope"
    if ($Scope -eq 'CurrentUser' -and -not $ShortcutDirectory) {
        Write-Host 'Apps installed for everyone: run as administrator with -Scope AllUsers.'
    }
    $plan = @(Get-BetterIconPlan -Theme $Theme -Scope $Scope -ShortcutDirectory $ShortcutDirectory -StateDirectory $StateDirectory)
    if (-not $plan.Count) { Write-Host 'No matching Craft shortcuts found in these locations.'; return }
    $plan | Select-Object @{ Name = 'Application'; Expression = { & $module { param($App) Get-AppDisplayName $App } $_.Application } },Status,Shortcut,Reason | Format-Table -Wrap -AutoSize | Out-Host
    $ready = @($plan | Where-Object Status -eq 'Ready').Count
    if (-not $ready) { Write-Host 'No shortcuts are ready to change.'; exit 1 }
    if (-not $Yes -and -not $WhatIfPreference -and -not $PSBoundParameters.ContainsKey('Confirm')) {
        if ((Read-Host "Apply $Theme to $ready shortcut(s)? [y/N]") -notmatch '^(?i)y(es)?$') { Write-Host 'Cancelled.'; return }
    }
    $options = @{ Theme = $Theme; Scope = $Scope; ShortcutDirectory = $ShortcutDirectory; ExpectedPlan = $plan }
    if ($StateDirectory) { $options.StateDirectory = $StateDirectory }
    if ($PSBoundParameters.ContainsKey('Confirm')) { $options.Confirm = $PSBoundParameters.Confirm }
    # A module does not see the preference of the script that calls it: without this a preview would change the shortcuts.
    if ($WhatIfPreference) { $options.WhatIf = $true }
    $results = @(Install-BetterIconTheme @options)
    foreach ($result in $results) { Write-Host ('{0}: {1}' -f $result.Status, $result.Shortcut); Write-Host ('    ' + $result.Message) }
    if ($PassThru) { $results }
    if (@($results | Where-Object { $_.Status -notin @('Applied','Unchanged','Preview') }).Count) { exit 1 }
    if (-not $WhatIfPreference) {
        Write-Host 'Desktop and Start-menu shortcuts updated. Existing taskbar pins may need to be unpinned and pinned again.'
        Write-Host 'Running apps can display their own icons. Use uninstall.ps1 with the same scope to restore.'
    }
}
catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
