#Requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$output = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory))
# The module takes its types from a program beside it, and one in use can't be replaced.
if ([IO.Directory]::Exists($output)) { [IO.File]::Delete((Join-Path $output 'BetterIcon-Tray.exe')) }
Import-Module (Join-Path $PSScriptRoot 'BetterIcon.Windows.psm1') -Force
. (Join-Path $PSScriptRoot 'Build-AppIcon.ps1')
$null = [IO.Directory]::CreateDirectory($output)
$compiler = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The local .NET Framework C# compiler is unavailable. Build with Windows PowerShell 5.1.' }
$version = Get-BetterIconVersion
$svgDependencies = @(& (Join-Path $PSScriptRoot 'Restore-SvgDependencies.ps1'))
$metadata = Join-Path $output 'TrayAssemblyInfo.cs'
$source = '[assembly: System.Reflection.AssemblyTitle("BetterIcon for ArtCraft")]' + [Environment]::NewLine +
    '[assembly: System.Reflection.AssemblyVersion("' + $version + '.0")]' + [Environment]::NewLine +
    '[assembly: System.Reflection.AssemblyFileVersion("' + $version + '.0")]'
[IO.File]::WriteAllText($metadata, $source)
$icon = Join-Path $output 'BetterIcon-Tray.ico'
$resources = @("/resource:$(Join-Path $PSScriptRoot 'ProjectFileTypes.json'),BetterIcon.ProjectFileTypes.json",
    "/resource:$(Join-Path $PSScriptRoot 'ArtCraftApps.json'),BetterIcon.ArtCraftApps.json")
$projectSources = @((Join-Path $PSScriptRoot 'BetterIcon.ProjectFiles.cs'),(Join-Path $PSScriptRoot 'BetterIcon.ProjectFiles.UI.cs'))
foreach ($dependency in $svgDependencies) { $resources += "/resource:$($dependency.Path),BetterIcon.Dependencies.$($dependency.Name).dll" }
$svgReference = ($svgDependencies | Where-Object Name -EQ 'Svg').Path
$projectSources += (Join-Path $PSScriptRoot 'BetterIcon.PackPreviews.cs')
# The two pack lists, and the menu each opens.
$projectSources += (Join-Path $PSScriptRoot 'BetterIcon.PackMenu.cs')
# WebP artwork through Windows' decoder or BetterIcon's libwebp, and the optional downloads that bring them.
$projectSources += @((Join-Path $PSScriptRoot 'BetterIcon.WebP.cs'), (Join-Path $PSScriptRoot 'BetterIcon.Downloads.UI.cs'))
# The developer builds ArtCraft Launcher installs, and the pill that marks them in the Launcher.
$projectSources += (Join-Path $PSScriptRoot 'BetterIcon.DevBuilds.cs')
# The Launcher's eye, which shows hidden apps in place, hiding, showing and arranging them, and the names the user gives them.
$projectSources += @((Join-Path $PSScriptRoot 'BetterIcon.Eye.cs'), (Join-Path $PSScriptRoot 'BetterIcon.Names.cs'))
# The size of the text and the buttons at the bottom of the window.
$projectSources += (Join-Path $PSScriptRoot 'BetterIcon.Foot.cs')
# Icons beyond ArtCraft's apps: the apps the user adds.
$projectSources += @((Join-Path $PSScriptRoot 'BetterIcon.Beyond.cs'), (Join-Path $PSScriptRoot 'BetterIcon.StoreApps.cs'))
# What the window reads of the shortcuts by itself.
$projectSources += (Join-Path $PSScriptRoot 'BetterIcon.OwnReading.cs')
# What goes on beside the window: the queue of icon changes, and the thin bar.
$projectSources += (Join-Path $PSScriptRoot 'BetterIcon.Work.cs')
# The icons ArtCraft Launcher shows for its apps.
$projectSources += (Join-Path $PSScriptRoot 'BetterIcon.LauncherIcons.cs')
# What the worker's module uses as well: the scaler of all artwork, the icons made with it, the readers of the shortcuts and of the
# pack list, and the downloads of packs.
$projectSources += @('BetterIcon.ArtworkScale.cs', 'BetterIcon.Icons.cs', 'BetterIcon.Plan.cs', 'BetterIcon.PackList.cs', 'BetterIcon.PackDownloads.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ })
$resources += @('/reference:System.Xml.dll', '/reference:System.Xml.Linq.dll', '/reference:System.Runtime.Serialization.dll')
# BetterIcon's own updates: the release pages, what is new, and the update in place.
$projectSources += @((Join-Path $PSScriptRoot 'BetterIcon.Updates.cs'), (Join-Path $PSScriptRoot 'BetterIcon.Updates.UI.cs'))
$resources += '/reference:' + ($svgDependencies | Where-Object Name -EQ 'SixLabors.ImageSharp').Path
foreach ($style in @('clay','copper','mauve','ochre','sage','slate','stone','teal','cobalt','crimson','emerald','fuchsia','tangerine','violet','grayscale','contrast')) {
    foreach ($mode in @('dark','light')) {
        $png = Join-Path $PSScriptRoot ('Assets\AppIcons\betterIcon_icon_' + $style + '_' + $mode + '.png')
        if (-not (Test-Path -LiteralPath $png -PathType Leaf)) { throw "Missing approved app icon: $png" }
        $converted = Join-Path $output ('betterIcon_icon_' + $style + '_' + $mode + '.ico')
        $small = Join-Path $PSScriptRoot ('Assets\AppIcons\32px\betterIcon_icon_' + $style + '_' + $mode + '.png')
        [IO.File]::WriteAllBytes($converted, (Get-BetterIconAppIconBytes -LargePath $png -SmallPath $small))
        $resources += "/resource:$converted,BetterIcon.AppIcons.$style.$mode.ico"
        if ($style -eq 'sage' -and $mode -eq 'dark') { [IO.File]::Copy($converted,$icon,$true) }
    }
}
$exe = Join-Path $output 'BetterIcon-Tray.exe'
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /warnaserror+ "/out:$exe" "/win32icon:$icon" "/win32manifest:$(Join-Path $PSScriptRoot 'BetterIcon.Tray.manifest')" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll "/reference:$svgReference" @resources @projectSources (Join-Path $PSScriptRoot 'BetterIcon.Tray.cs') (Join-Path $PSScriptRoot 'BetterIcon.Taskbar.cs') (Join-Path $PSScriptRoot 'BetterIcon.Window.cs') (Join-Path $PSScriptRoot 'BetterIcon.Svg.cs') (Join-Path $PSScriptRoot 'BetterIcon.NativeArtwork.cs') (Join-Path $PSScriptRoot 'BetterIcon.Appearance.cs') (Join-Path $PSScriptRoot 'BetterIcon.Loading.cs') (Join-Path $PSScriptRoot 'BetterIcon.Hotkey.cs') (Join-Path $PSScriptRoot 'BetterIcon.Packs.cs') (Join-Path $PSScriptRoot 'BetterIcon.Packs.UI.cs') (Join-Path $PSScriptRoot 'BetterIcon.Shortcuts.UI.cs') (Join-Path $PSScriptRoot 'BetterIcon.ShellLink.cs') $metadata
if ($LASTEXITCODE -ne 0) { throw 'Tray compilation failed.' }
[pscustomobject]@{ Executable = $exe; Version = $version; SHA256 = (Get-FileHash -LiteralPath $exe).Hash }
