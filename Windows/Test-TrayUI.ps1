#Requires -Version 5.1
[CmdletBinding()]
param([string]$ArtifactDirectory = [IO.Path]::GetTempPath(), [switch]$UsePackagedExecutable, [string]$Groups = '')
$ErrorActionPreference = 'Stop'
$output = Join-Path $ArtifactDirectory ('bettericon-tray-ui-tests-' + [guid]::NewGuid().ToString('N'))
if ($UsePackagedExecutable) {
    $null = [IO.Directory]::CreateDirectory($output)
    $executable = Join-Path $output 'BetterIcon-Tray.exe'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'BetterIcon-Tray.exe') -Destination $executable
    $build = @{ Executable = $executable }
}
else { $build = & (Join-Path $PSScriptRoot 'Build-Tray.ps1') -OutputDirectory $output }
# The workers draw SVG artwork with this tray program. Without it, a source checkout's workers would build their own copy
# in this account's BetterIcon state.
$env:BETTERICON_TRAY_BUILD = $output
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
# Launch only this disposable probe, never a user's installed app or document.
$probeSource = Join-Path $output 'LaunchProbe.cs'
$probe = Join-Path $output 'LaunchProbe.exe'
[IO.File]::WriteAllText($probeSource, 'class LaunchProbe { static void Main(string[] args) { string receipt = args[0] + "." + System.Guid.NewGuid().ToString("N") + ".launched"; System.IO.File.WriteAllText(receipt + ".tmp", args[1]); System.IO.File.Move(receipt + ".tmp", receipt); } }')
& $compiler /nologo /target:winexe /warnaserror+ "/out:$probe" $probeSource
if ($LASTEXITCODE -ne 0) { throw 'Launch probe compilation failed.' }
# For Test-DevBuilds.cs: a stand-in for a developer build. It writes the folder and the arguments it was started with beside
# itself, and names itself the way a nightly program does.
$argumentProbeSource = Join-Path $output 'ArgumentProbe.cs'
$argumentProbe = Join-Path $output 'ArgumentProbe.exe'
[IO.File]::WriteAllText($argumentProbeSource, '[assembly: System.Reflection.AssemblyProduct("PhotoCraft Nightly")] class ArgumentProbe { static void Main(string[] args) { string receipt = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, System.Guid.NewGuid().ToString("N") + ".started"); System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string> { System.Environment.CurrentDirectory }; lines.AddRange(args); System.IO.File.WriteAllLines(receipt + ".tmp", lines); System.IO.File.Move(receipt + ".tmp", receipt); } }')
& $compiler /nologo /target:winexe /warnaserror+ "/out:$argumentProbe" $argumentProbeSource
if ($LASTEXITCODE -ne 0) { throw 'Argument probe compilation failed.' }
# For Test-AppUpdate.cs: a stand-in for BetterIcon's Setup. It writes its folder, its command line and what became of it to a
# receipt, and does what the test asks for: refuse or fail without installing, hang with a program of its own, or ask the test
# copy to close as Setup does. It does nothing without a test's configuration.
$standInSource = Join-Path $output 'SetupStandIn.cs'
$standIn = Join-Path $output 'SetupStandIn.exe'
[IO.File]::WriteAllText($standInSource, @'
using System; using System.Diagnostics; using System.IO; using System.Threading;
[assembly: System.Reflection.AssemblyProduct("BetterIcon TEST")] [assembly: System.Reflection.AssemblyInformationalVersion("9.3.0")]
static class SetupStandIn {
    static string Get(string name) { return Environment.GetEnvironmentVariable("BETTERICON_TEST_SETUP_" + name); }
    static void Note(string text) { for (int attempt = 0; ; attempt++) try { File.AppendAllText(Get("RECEIPT"), text + Environment.NewLine); return; } catch (IOException) { if (attempt > 40) throw; Thread.Sleep(25); } }
    static int Main(string[] args) {
        string config = Get("CONFIG"), mode = Get("MODE");
        if (String.IsNullOrEmpty(Get("RECEIPT")) || String.IsNullOrEmpty(config) || !File.Exists(config)) return 99;
        if (args.Length == 1 && args[0] == "own") { Note("process " + Process.GetCurrentProcess().Id); Thread.Sleep(120000); return 0; }
        Note(mode + Environment.NewLine + Environment.CurrentDirectory + Environment.NewLine + Environment.CommandLine);
        if (mode == "opened") return 0;
        if (mode == "silent") return 1;
        if (mode == "refuses" || mode == "fails") {
            string log = null; foreach (string arg in args) if (arg.StartsWith("/LOG=")) log = arg.Substring(5);
            File.WriteAllText(log, "2026-01-01 00:00:00.000   Setup version\r\n" + (mode == "fails" ? "" : "2026-01-01 00:00:00.000   Update refused: An unrelated shortcut already exists at C:\\Links\\BetterIcon.lnk. Rename or move it.\r\n2026-01-01 00:00:00.000   Log closed.\r\n"), new System.Text.UTF8Encoding(true));
            return mode == "fails" ? 1 : 7;
        }
        if (mode == "hangs") {
            Note("process " + Process.GetCurrentProcess().Id);
            using (Process own = Process.Start(new ProcessStartInfo(typeof(SetupStandIn).Assembly.Location, "own") { UseShellExecute = false })) own.WaitForExit();
            return 0;
        }
        using (Process stop = Process.Start(new ProcessStartInfo(Get("HELPER"), "--stop-and-wait --config \"" + config + "\"") { UseShellExecute = false })) {
            stop.WaitForExit(); Note("stop " + stop.ExitCode); return stop.ExitCode == 0 ? 0 : 7;
        }
    }
}
'@)
& $compiler /nologo /target:winexe /warnaserror+ "/out:$standIn" $standInSource
if ($LASTEXITCODE -ne 0) { throw 'Setup stand-in compilation failed.' }
$shell = New-Object -ComObject WScript.Shell
try {
    $shortcut = $shell.CreateShortcut((Join-Path $output 'PhotoCraft.lnk'))
    $shortcut.TargetPath = $probe
    $shortcut.Arguments = '"' + (Join-Path $output 'launches.txt') + '" "PhotoCraft"'
    $shortcut.Save()
    [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut) | Out-Null
}
finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null }
# For Test-WebP.cs: downloaded packs whose artwork is WebP only, an app pack and a file type pack, in a state of their own,
# named by a refreshed pack list beside the seed, as a download leaves them.
$webpPacks = Join-Path $output 'webp-packs-state'
$lossless = [Convert]::FromBase64String('UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEA8wPMM9KPMf8BDTEPqXdpsCEf2fAHq95QA=')
$sha1 = [Security.Cryptography.SHA1]::Create()
try { $blob = [BitConverter]::ToString($sha1.ComputeHash([byte[]]([Text.Encoding]::ASCII.GetBytes('blob ' + $lossless.Length + [char]0) + $lossless))).Replace('-','').ToLowerInvariant() }
finally { $sha1.Dispose() }
$webpModule = Import-Module (Join-Path $PSScriptRoot 'BetterIcon.Windows.psm1') -Force -PassThru
try {
    & $webpModule {
        param($state, $art, $sha)
        $seed = [IO.File]::ReadAllLines((Get-SeedCatalogPath))[0]
        $entries = @(foreach ($path in 'Craft-Icons-WebPFixture/Apps/PhotoCraft.webp', 'Craft-Icons-WebPFixture/Files/FileTypes/pcraft.webp') { [pscustomobject]@{ path = $path; sha = $sha; type = 'blob'; mode = '100644'; size = $art.Length } })
        $lines = [string[]](@(('a' * 40) + [char]9 + $seed) + @(ConvertTo-PackCatalogRows $entries))
        Write-PackSnapshot (Join-Path $state 'pack-catalog\latest.tsv') $lines
        foreach ($pack in @((Read-PackSnapshot $lines $state).Values)) {
            foreach ($asset in $pack.Assets.Values) {
                $file = Join-Path $pack.Path $asset.File
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file)); [IO.File]::WriteAllBytes($file, $art)
            }
            [IO.File]::WriteAllText((Join-Path $pack.Path '.complete'), $lines[0])
            Write-PackSnapshot (Join-Path (Join-Path $state 'pack-catalog/installed') ((Get-PathId (Join-Path $state $pack.Id)) + '.tsv')) ([string[]](@(('a' * 40)) + $pack.Rows.ToArray()))
        }
    } $webpPacks $lossless $blob
    # For Test-FileTypes.cs: a downloaded published file type pack whose author named PhotoCraft's art
    # FileTypes/PhotoCraft-files.png (purple), beside its pcraft art (red), in a state of its own, named the same way.
    Add-Type -AssemblyName System.Drawing
    $optinArt = @{}
    foreach ($art in @(@('Craft-Icons-OptinFixture/Files/FileTypes/PhotoCraft-files.png', [Drawing.Color]::Purple), @('Craft-Icons-OptinFixture/Files/FileTypes/pcraft.png', [Drawing.Color]::Red))) {
        $bitmap = [Drawing.Bitmap]::new(32, 32); $graphics = [Drawing.Graphics]::FromImage($bitmap); $stream = [IO.MemoryStream]::new()
        try { $graphics.Clear($art[1]); $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png); $optinArt[$art[0]] = $stream.ToArray() }
        finally { $stream.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
    }
    & $webpModule {
        param($state, $art)
        $seed = [IO.File]::ReadAllLines((Get-SeedCatalogPath))[0]
        $sha = [Security.Cryptography.SHA1]::Create()
        try { $entries = @(foreach ($path in $art.Keys) { $bytes = $art[$path]; [pscustomobject]@{ path = $path; sha = [BitConverter]::ToString($sha.ComputeHash([byte[]]([Text.Encoding]::ASCII.GetBytes('blob ' + $bytes.Length + [char]0) + $bytes))).Replace('-','').ToLowerInvariant(); type = 'blob'; mode = '100644'; size = $bytes.Length } }) }
        finally { $sha.Dispose() }
        $lines = [string[]](@(('b' * 40) + [char]9 + $seed) + @(ConvertTo-PackCatalogRows $entries))
        Write-PackSnapshot (Join-Path $state 'pack-catalog\latest.tsv') $lines
        foreach ($pack in @((Read-PackSnapshot $lines $state).Values)) {
            foreach ($asset in $pack.Assets.Values) {
                $file = Join-Path $pack.Path $asset.File
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file)); [IO.File]::WriteAllBytes($file, $art[$asset.Source])
            }
            [IO.File]::WriteAllText((Join-Path $pack.Path '.complete'), $lines[0])
            Write-PackSnapshot (Join-Path (Join-Path $state 'pack-catalog/installed') ((Get-PathId (Join-Path $state $pack.Id)) + '.tsv')) ([string[]](@(('b' * 40)) + $pack.Rows.ToArray()))
        }
    } (Join-Path $output 'optin-packs-state') $optinArt
    # For Test-Packs.cs: app packs downloaded to a state of its own, and the published files in a folder a test fetches from.
    # Worn is here as it is published, Later with an icon of an earlier revision, and New and Soft were never downloaded. New also
    # has art for apps beyond ArtCraft's, and Soft is WebP artwork.
    $published = [ordered]@{ 'Craft-Icons-RepairFixture/Soft/FilmCraft.webp' = $lossless; 'Craft-Icons-RepairFixture/Soft/PhotoCraft.webp' = $lossless }; $downloaded = [ordered]@{}
    $random = [Random]::new(7)
    foreach ($file in 'Worn/ArtCraftLauncher.png', 'Worn/FilmCraft.png', 'Worn/PhotoCraft.png', 'Worn/FileTypes/pcraft.png', 'Worn/FileTypes/psd.png', 'Later/FilmCraft.png', 'Later/PhotoCraft.png', 'Later/earlier', 'New/PhotoCraft.png', 'New/Beyond/Blender.png', 'New/FileTypes/Krita-files.png') {
        # Noise, so that half a file is far from the whole picture.
        $bitmap = [Drawing.Bitmap]::new(48, 48); $stream = [IO.MemoryStream]::new()
        try {
            for ($y = 0; $y -lt 48; $y++) { for ($x = 0; $x -lt 48; $x++) { $bitmap.SetPixel($x, $y, [Drawing.Color]::FromArgb($random.Next(256), $random.Next(256), $random.Next(256))) } }
            $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png); $art = $stream.ToArray()
        }
        finally { $stream.Dispose(); $bitmap.Dispose() }
        if ($file -eq 'Later/earlier') { $downloaded['Craft-Icons-RepairFixture/Later/PhotoCraft.png'] = $art; continue }
        $published['Craft-Icons-RepairFixture/' + $file] = $art
        if ($file -notlike 'New/*') { $downloaded['Craft-Icons-RepairFixture/' + $file] = $art }
    }
    & $webpModule {
        param($state, $tree, $published, $downloaded)
        $seed = [IO.File]::ReadAllLines((Get-SeedCatalogPath))[0]
        $sha = [Security.Cryptography.SHA1]::Create()
        $rows = { param($art) ConvertTo-PackCatalogRows @(foreach ($path in $art.Keys) { $bytes = $art[$path]
            [pscustomobject]@{ path = $path; sha = [BitConverter]::ToString($sha.ComputeHash([byte[]]([Text.Encoding]::ASCII.GetBytes('blob ' + $bytes.Length + [char]0) + $bytes))).Replace('-','').ToLowerInvariant(); type = 'blob'; mode = '100644'; size = $bytes.Length } }) }
        foreach ($path in $published.Keys) {
            $file = Join-Path $tree $path.Replace('/', '\'); [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file)); [IO.File]::WriteAllBytes($file, $published[$path])
        }
        Write-PackSnapshot (Join-Path $state 'pack-catalog\latest.tsv') ([string[]](@(('c' * 40) + [char]9 + $seed) + @(& $rows $published)))
        foreach ($pack in @((Read-PackSnapshot ([string[]](@(('d' * 40) + [char]9 + $seed) + @(& $rows $downloaded))) $state).Values)) {
            foreach ($asset in $pack.Assets.Values) {
                $file = Join-Path $pack.Path $asset.File
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file)); [IO.File]::WriteAllBytes($file, $downloaded[$asset.Source])
            }
            [IO.File]::WriteAllText((Join-Path $pack.Path '.complete'), 'd' * 40)
            Write-PackSnapshot (Join-Path (Join-Path $state 'pack-catalog/installed') ((Get-PathId (Join-Path $state $pack.Id)) + '.tsv')) ([string[]](@('d' * 40) + $pack.Rows.ToArray()))
        }
        $sha.Dispose()
    } (Join-Path $output 'repair-packs-state') (Join-Path $output 'repair-packs-source') $published $downloaded
}
finally { Remove-Module $webpModule }
$test = Join-Path $output 'TrayTests.exe'
& $compiler /nologo /target:exe /warnaserror+ "/out:$test" "/win32manifest:$(Join-Path $PSScriptRoot 'BetterIcon.Tray.manifest')" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll "/reference:$($build.Executable)" (Join-Path $PSScriptRoot 'Test-TrayUI.cs') (Join-Path $PSScriptRoot 'Test-Packs.cs') (Join-Path $PSScriptRoot 'Test-Downloads.cs') (Join-Path $PSScriptRoot 'Test-Shortcuts.cs') (Join-Path $PSScriptRoot 'Test-Svg.cs') (Join-Path $PSScriptRoot 'Test-IconRendering.cs') (Join-Path $PSScriptRoot 'Test-Appearance.cs') (Join-Path $PSScriptRoot 'Test-Loading.cs') (Join-Path $PSScriptRoot 'Test-FileTypes.cs') (Join-Path $PSScriptRoot 'Test-WebP.cs') (Join-Path $PSScriptRoot 'Test-DevBuilds.cs') (Join-Path $PSScriptRoot 'Test-LauncherIcons.cs') (Join-Path $PSScriptRoot 'Test-AppUpdate.cs') (Join-Path $PSScriptRoot 'Test-Eye.cs') (Join-Path $PSScriptRoot 'Test-Beyond.cs') (Join-Path $PSScriptRoot 'Test-Speed.cs') (Join-Path $PSScriptRoot 'Test-Queue.cs') (Join-Path $PSScriptRoot 'Test-OpenList.cs') (Join-Path $PSScriptRoot 'Test-PackMenu.cs') (Join-Path $PSScriptRoot 'Test-Foot.cs')
if ($LASTEXITCODE -ne 0) { throw 'Native tray test compilation failed.' }
# -Groups runs only these groups of the suite, such as 'launcher' or 'updates,eye' (TrayTests.GroupNames).
$env:BETTERICON_TRAYUI_GROUPS = $Groups
& $test $output $PSScriptRoot
if ($LASTEXITCODE -ne 0) { throw "Native tray tests failed. See $output\results.json" }
Write-Host "Native tray test receipt: $output\results.json"
