# The list BetterIcon was installed with and the one last fetched share the same format.
# Each row identifies a Git blob, its installed filename, its source, and an optional SHA-256.
$script:PublishedPackApi = 'https://api.github.com/repos/BinziiBinzet/bettericon-craft-apps/git'
# Git's own listing of the repository's branches, as "git ls-remote" asks for it (Get-PublishedBranchRevision).
$script:PublishedPackRefs = 'https://github.com/BinziiBinzet/bettericon-craft-apps.git/info/refs?service=git-upload-pack'
$script:PublishedRefsText = $null
$script:PublishedRefsRead = [DateTime]::MinValue
# Why nothing arrived when GitHub gave no answer: no connection, no answer in time, or a proxy or certificate in the way.
$script:GitHubUnreachable = "BetterIcon couldn't reach GitHub"

function Get-CurlCause([int]$Code, [string]$Status) {
    # Why curl brought no file, in a few plain words.
    if ($Code -eq 22 -and $Status -match '^\d{3}$') { return 'GitHub answered with HTTP ' + $Status }
    if ($Code -eq 23) { return "the file couldn't be saved on this PC" }
    if ($Code -eq 63) { return 'the file is larger than it should be' }
    $script:GitHubUnreachable
}

function Get-WebCause($Record) {
    # The same for .NET's own request, where Windows has no curl.
    $failure = $Record.Exception
    while ($null -ne $failure -and $failure -isnot [Net.WebException]) { $failure = $failure.InnerException }
    if ($null -eq $failure) { return Get-FailureText $Record }
    if ($failure.Response -is [Net.HttpWebResponse]) { return 'GitHub answered with HTTP ' + [int]$failure.Response.StatusCode }
    $script:GitHubUnreachable
}

function Get-FileCause($Record) {
    # Why a pack's files on this PC could not be changed. Windows' own words name a path and no cause a person could use.
    $failure = $Record.Exception
    while ($failure.InnerException) { $failure = $failure.InnerException }
    $code = '{0:X8}' -f $failure.HResult
    if ($code -in '80070027', '80070070') { return 'the disk is full' }
    # A folder can't be renamed while a file in it is open. Windows calls that access denied.
    if ($code -in '80070005', '80070020', '80070021') { return 'another program may have one of its files open' }
    Get-FailureText $Record
}

function Get-FetchFailure([string]$What, [string]$Cause, [string]$Again) {
    # "Couldn't download Ink / Zach: BetterIcon couldn't reach GitHub. Check your internet connection, then choose the pack
    # again.": what failed, why in a few words and what to do about it, as the Mac and Linux apps say it.
    if ($Cause -ceq $script:GitHubUnreachable) { return "${What}: $Cause. Check your internet connection, then $Again again." }
    $Cause = $Cause.Trim().TrimEnd('.')
    # The sentence goes on after the colon: "The service" becomes "the service", "HTTP" stays.
    if ($Cause -cmatch '^[A-Z][a-z]' -and -not $Cause.StartsWith('GitHub')) { $Cause = $Cause.Substring(0, 1).ToLowerInvariant() + $Cause.Substring(1) }
    "${What}: $Cause. " + $Again.Substring(0, 1).ToUpperInvariant() + $Again.Substring(1) + ' again to retry.'
}

function Get-PackTitle($Pack) {
    # A pack's name and author, as lists show them. A pack that is its artist's whole folder has no name of its own.
    if ($Pack.Name -ceq 'Root') { return [string]$Pack.Author }
    if ($Pack.Author) { $Pack.Name + ' / ' + $Pack.Author } else { [string]$Pack.Name }
}

function Get-BetterIconPackAliases {
    $flat = 'Craft-Icons-VimiummuimiV/Modern Flat'
    $aliases = [ordered]@{}
    foreach ($effect in 'Wand','Bolt','Spark','Sliders') {
        foreach ($sound in 'Knob','Sliders') { $aliases["$flat - $effect - $sound"] = $flat }
    }
    return $aliases
}

function Test-PackPathPart([string]$Part) {
    $Part.Length -gt 0 -and $Part.Length -le 120 -and $Part -notmatch '[<>:"/\\|?*\x00-\x1f]|[. ]$|^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)'
}

function Test-UnlistedFileArtName([string]$Stem, [string]$App) {
    # Whether FileTypes art for an app opts in to file types outside the index: the stem of its published file name is the
    # app's name as the catalog reads it, then exactly one ASCII space, underscore, dot or hyphen, then "files". This is the
    # shared helper's allFilesNames, ^<App>[ _.-]files$ ignoring case, with ArtCraft[ _-]*Launcher and Craft[ _-]*Anything
    # for the two names artists may split. Letters match as Go folds them, which also takes the Kelvin sign for k and the long
    # s for s and nothing else beyond ASCII. Never \s: in .NET it also takes Unicode spaces, which the helper refuses. The
    # personal-pack import has the same test (ArtCraftApps.MatchFiles).
    if (!$Stem -or $App -cnotin $script:Applications) { return $false }
    # An added app's: its whole name, then the separator and "files".
    if ($script:CustomApplications.ContainsKey($App)) { return ((Get-FoldedName $Stem) -cmatch '^.+[ _.-]files\z' -and (Get-CustomApplicationKey $Stem.Substring(0, $Stem.Length - 6)) -ceq $App) }
    $spelling = Get-AppSpelling $App
    [regex]::IsMatch((Get-FoldedName $Stem), '^' + $spelling + '[ _.-]files\z', [Text.RegularExpressions.RegexOptions]::CultureInvariant)
}

function Get-FileArtOwner([string]$Stem) {
    # Whose art an image in a FileTypes folder is, by the stem of its name, for one that names no file type: an ArtCraft
    # app's, or that of an app beyond them (Beyond), whether or not it is added on this PC. Art for all of an app's files has
    # the app's whole name, one ASCII space, underscore, dot or hyphen, then "files", in any case: what stands before that
    # says whose it is, so "PhotoCraft with Roodini-files" is not PhotoCraft's. Any other name that starts with an ArtCraft
    # app, such as PhotoCraft-PSD, is that app's icon for every listed file type it opens. The pack helper has the same rule
    # (identify), and so has the import of a personal pack (PackLibrary.AppForFile). Nothing for a name that is nobody's.
    $folded = Get-FoldedName $Stem
    if ($folded -cmatch '^.+[ _.-]files\z') {
        foreach ($app in $script:ApplicationSpellings.GetEnumerator()) {
            if ($folded -cmatch ('^' + $app.Value + '[ _.-]files\z')) { return [pscustomobject]@{ App = [string]$app.Key; Beyond = $false } }
        }
        $key = Get-CustomApplicationKey $Stem.Substring(0, $Stem.Length - 6)
        if ($key -and ($script:CustomApplications.ContainsKey($key) -or !(Get-CanonicalApplication $key))) { return [pscustomobject]@{ App = $key; Beyond = $true } }
    }
    $app = Get-AppName $Stem -Icon -Own
    if ($app) { [pscustomobject]@{ App = $app; Beyond = $false } }
}

function Get-SortedNames([string[]]$Names) {
    # Sorted by character code, as Go's sort.Strings sorts the helper's lists.
    $sorted = [string[]]@($Names | Where-Object { $_ })
    [Array]::Sort($sorted, [StringComparer]::Ordinal)
    return ,$sorted
}

function Get-UnlistedFileIconApps($Assets, [bool]$Documents) {
    # The helper's unlistedFileIconApps: sorted, the apps whose app-level file art opts in in every file, whatever its
    # format. App-level art is an app's art in FileTypes, or, in a Komplett pack, an app icon. Every such file must be in
    # FileTypes and published under a name Test-UnlistedFileArtName accepts, so a Komplett app icon, art normalized to
    # <App>-files from a format-labelled source such as PhotoCraft-PSD.png, or one twin of that kind, keeps the app out.
    $explicit = @{}
    foreach ($asset in @($Assets)) {
        if (!($asset.AppFiles -or ($Documents -and !$asset.Document))) { continue }
        $file = $asset.Source.Substring($asset.Source.LastIndexOf('/') + 1)
        $dot = $file.LastIndexOf('.')
        $stem = if ($dot -ge 0) { $file.Substring(0, $dot) } else { $file }
        $named = [bool]$asset.AppFiles -and (Test-UnlistedFileArtName $stem $asset.App)
        $explicit[$asset.App] = $named -and (!$explicit.ContainsKey($asset.App) -or $explicit[$asset.App])
    }
    Get-SortedNames @($explicit.Keys | Where-Object { $explicit[$_] })
}

function Get-CatalogAsset([string]$Path) {
    # What a published path is, kept for this run: the installed list, the refreshed one and the record of each download
    # name the same few thousand paths, and the answer depends on the path, the apps and the file types alone. Nothing
    # changes the object it gives. A path that is no artwork is kept as null, and still gives no output.
    $known = $null
    if ($script:CatalogAssets.TryGetValue($Path, [ref]$known)) { if ($null -ne $known) { return $known }; return }
    if ($script:CatalogAssets.Count -ge 50000) { $script:CatalogAssets.Clear(); $script:CatalogFolders.Clear() }
    $known = Read-CatalogAsset $Path
    $script:CatalogAssets[$Path] = $known
    if ($null -ne $known) { return $known }
}

function Read-CatalogAsset([string]$Path) {
    $p = $Path.Split('/')
    if ($p.Length -lt 2 -or $p.Length -gt 4) { return }
    # A folder at the top of the repository holds one author's packs. Those in an Expanded-Icons- folder are for people who
    # customize icons beyond ArtCraft's, and BetterIcon lists them only then. A folder of their own keeps them from versions
    # before 1.41, which take only a Craft-Icons- one. The pack helper of the Mac and Linux apps has the same rule.
    $expanded = $p[0].StartsWith('Expanded-Icons-', [StringComparison]::Ordinal)
    $author = if ($expanded) { $p[0].Substring(15) } elseif ($p[0].StartsWith('Craft-Icons-', [StringComparison]::Ordinal)) { $p[0].Substring(12) } else { '' }
    if (!$author) { return }
    # Whether a folder's names are allowed is asked once: the thousands of files in the pack list share a few hundred folders.
    $folder = $Path.Substring(0,$Path.LastIndexOf('/') + 1)
    $allowed = $false
    if (!$script:CatalogFolders.TryGetValue($folder, [ref]$allowed)) {
        $allowed = $true
        foreach ($part in $p[0..($p.Length - 2)]) { if (!(Test-PackPathPart $part)) { $allowed = $false; break } }
        $script:CatalogFolders[$folder] = $allowed
    }
    if (!$allowed -or !(Test-PackPathPart $p[-1])) { return }
    $ext = [IO.Path]::GetExtension($p[-1]).ToLowerInvariant()
    if ($ext -notin '.png','.svg','.ico','.webp') { return }
    $base = [IO.Path]::GetFileNameWithoutExtension($p[-1])
    $doc = $p[-2] -ceq 'FileTypes'
    # A pack's Beyond folder holds its art for apps beyond ArtCraft's, each image named for its app: Beyond/Blender.png.
    # Versions before 1.39, and the pack helper of the Mac and Linux apps, take such a path for no artwork.
    $beyond = $p[-2] -ceq 'Beyond'
    $depth = if ($doc -or $beyond) { $p.Length - 1 } else { $p.Length }
    # An expanded pack has a name of its own: art right in its author's folder would be the author's Root pack.
    if ($depth -notin 2,3 -or ($expanded -and $depth -ne 3)) { return }
    if ($beyond) {
        # The key of the app's name, whether or not the app is added on this PC, so that the answer never depends on
        # which apps are. Whose art it then is, the pack's reader decides (Read-PackSnapshotLines).
        $key = Get-CustomApplicationKey $base
        if (!$key) { return }
        return [pscustomobject]@{ Group=$p[0]; Author=$author; Expanded=$expanded; Name=$(if ($depth -eq 2) { 'Root' } else { $p[1] }); File='Beyond/' + $key + $ext;
            Canonical=$folder + $key + $ext; App=$key; Document=$false; AppFiles=$false; Beyond=$true }
    }
    # In FileTypes, an extension names one format. Any other name is that of an app's art for its files. As with the Beyond
    # folder, an app beyond ArtCraft's need not be added on this PC, and whose art it then is the pack's reader decides.
    $appFiles = $false
    if ($doc) {
        $app = $base.TrimStart('.').ToLowerInvariant()
        if ('.' + $app -notin $script:ProjectExtensions) {
            $owner = Get-FileArtOwner $base
            if (!$owner) { return }
            $app = $owner.App; $beyond = $owner.Beyond; $appFiles = $true
        }
    } else {
        $app = Get-AppName $base -Icon -Own
        if (!$app) { return }
    }
    $name = if ($depth -eq 2) { 'Root' } else { $p[1] }
    $stem = if ($appFiles) { $app + '-files' } else { $app }
    [pscustomobject]@{ Group=$p[0]; Author=$author; Expanded=$expanded; Name=$name; File=$(if ($doc) { 'FileTypes/' + $stem + $ext } else { $stem + $ext });
        Canonical=$folder + $stem + $ext; App=$app; Document=$doc; AppFiles=$appFiles; Beyond=$beyond }
}

function ConvertTo-PackCatalogRows($Entries) {
    $rows = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $Entries) {
        if ($entry.type -cne 'blob' -or $entry.mode -notin '100644','100755') { continue }
        $asset = Get-CatalogAsset $entry.path
        if (!$asset) { continue }
        if ($entry.sha -cnotmatch '^[0-9a-f]{40}$' -or $entry.size -le 0 -or $entry.size -gt 16MB) { throw 'Unsupported artwork in the published catalog.' }
        if ($rows.ContainsKey($asset.Canonical)) { throw ('Duplicate icon in the published catalog: ' + $asset.Canonical) }
        $rows.Add($asset.Canonical, ($entry.sha, $asset.Canonical, $entry.path, '-' -join [char]9))
    }
    if (!$rows.Count) { throw 'The published pack list is empty.' }
    $rows.Values
}

function Read-PackSnapshot([string[]]$Lines, [string]$State) {
    # A long list is read once in a run, by its text and the state folder its packs' paths are under: a download asks for
    # the whole list before and after, and each reading took over a second. Each caller gets pack objects of its own,
    # since Get-DownloadCatalog marks them; the tables inside a pack are shared, and nothing changes those.
    if ($Lines.Count -lt 500) { return Read-PackSnapshotLines $Lines $State }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $key = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($State + [char]10 + [string]::Join([string][char]10, $Lines)))) } finally { $sha.Dispose() }
    $read = $null
    if (!$script:PackSnapshots.TryGetValue($key, [ref]$read)) {
        $read = Read-PackSnapshotLines $Lines $State
        if ($script:PackSnapshots.Count -ge 6) { $script:PackSnapshots.Clear() }
        $script:PackSnapshots[$key] = $read
    }
    $packs = [ordered]@{}
    foreach ($id in $read.Keys) { $packs[$id] = $read[$id].PSObject.Copy() }
    return $packs
}

function Read-PackSnapshotLines([string[]]$Lines, [string]$State) {
    if ($Lines.Count -lt 2 -or $Lines.Count -gt 20000 -or $Lines[0] -cnotmatch '^[a-f0-9]{40}(\t[a-f0-9]{40})?$') { throw 'Invalid pack catalog.' }
    $revision = $Lines[0].Split([char]9)[0]
    $packs = [ordered]@{}
    foreach ($line in $Lines[1..($Lines.Count-1)]) {
        $f = $line.Split([char]9)
        if ($f.Length -ne 4 -or $f[0] -cnotmatch '^[a-f0-9]{40}$' -or ($f[3] -ne '-' -and $f[3] -cnotmatch '^[a-f0-9]{64}$')) { throw 'Invalid pack checksum.' }
        $asset = Get-CatalogAsset $f[2]
        if (!$asset -or $asset.Canonical -cne $f[1]) { throw 'Invalid artwork path in the pack catalog.' }
        # An expanded pack's ID has the form of any pack's: the preview index takes no other.
        $group = 'Craft-Icons-' + $(if ($asset.Author -eq 'OmegaDarling') { 'Zach' } else { $asset.Author })
        $id = $group + '/' + $asset.Name
        if ($packs.Contains($id) -and $packs[$id].Expanded -ne $asset.Expanded) {
            # Two folders never make one pack. The name is the pack's that every version lists.
            if ($asset.Expanded) { continue }
            $packs.Remove($id)
        }
        if (!$packs.Contains($id)) {
            $packs[$id] = [pscustomobject]@{ Id=$id; Name=$asset.Name; Author=$asset.Author; Pack=$group; Expanded=$asset.Expanded;
                Folder=$asset.Group; Revision=$revision; Signature=''; Assets=[ordered]@{}; IconCount=0; FileIconCount=0; Path=''; Status='Download';
                Downloaded=$false; UpdateAvailable=$false; PublishedFileIconCount=0; FileIcons=@{}; AppFileIcons=@{}; FileIconChoices=@{}; AppFileIconChoices=@{};
                UnlistedFileIconApps=[string[]]@(); BeyondApps=[string[]]@(); Rows=[Collections.Generic.List[string]]::new() }
        }
        $pack = $packs[$id]
        if ($pack.Assets.Contains($asset.File)) { throw 'Duplicate artwork in the pack catalog.' }
        $pack.Assets[$asset.File] = [pscustomobject]@{ File=$asset.File; Source=$f[2]; Blob=$f[0]; Hash=$f[3]; Document=$asset.Document; App=$asset.App; AppFiles=$asset.AppFiles; Beyond=$asset.Beyond }
        $pack.Rows.Add($line)
    }
    # Plain loops from here on: pipelines over every file took a tenth of a second of each reading.
    $added = $script:CustomApplications
    $own = [Collections.Generic.HashSet[string]]::new([string[]]@($script:Applications), [StringComparer]::OrdinalIgnoreCase)
    foreach ($pack in $packs.Values) {
        $names = [string[]]$pack.Assets.Keys
        [Array]::Sort($names,[StringComparer]::Ordinal)
        $identity = @(foreach ($name in $names) { $name + [char]9 + $pack.Assets[$name].Blob }) -join [char]10
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $pack.Signature = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($identity))).Replace('-','').ToLowerInvariant() } finally { $sha.Dispose() }
        $pack.Path = Join-Path (Join-Path (Join-Path (Join-Path $State 'downloads') $pack.Signature) $pack.Folder) $pack.Name
        # Art in the Beyond folder is an app's icon once the user has added the app. Until then the pack only names the app
        # (BeyondApps), so that the tray can offer to add it. For an ArtCraft app the Beyond folder is no place.
        $drawn = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $others = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($asset in $pack.Assets.Values) {
            if (!$asset.Beyond) { if (!$asset.Document) { [void]$drawn.Add($asset.App) }; continue }
            if (!$asset.Document -and $added.ContainsKey($asset.App)) { [void]$drawn.Add($added[$asset.App]) }
            if (!$own.Contains($asset.App)) { [void]$others.Add($asset.App) }
        }
        $pack.IconCount = $drawn.Count
        $pack.BeyondApps = [string[]]@($others | Sort-Object)
        Set-PackFileIcons $pack
        # Known before a download, so a pack can be listed as file artwork right away.
        $pack.FileIconCount = $pack.FileIcons.Count + $pack.AppFileIcons.Count
        # From these rows' source names, the third column: the catalog's answer, or a download's own from its record.
        $pack.UnlistedFileIconApps = Get-UnlistedFileIconApps @($pack.Assets.Values) ($pack.Pack -ceq 'Craft-Icons-Komplett')
    }
    return $packs
}

function Set-PackFileIcons($Pack) {
    # Every file of an item is a candidate, in the order SVG, ICO, WebP, PNG. FileIcons and AppFileIcons name the first,
    # so answers before a download do not depend on row order; Resolve-PackFileArtwork picks the usable one afterwards.
    $rank = @{ '.svg' = 0; '.ico' = 1; '.webp' = 2; '.png' = 3 }
    $formats = @{}; $applications = @{}
    foreach ($asset in $Pack.Assets.Values) {
        if (!$asset.Document) { continue }
        # Art for the files of an app beyond ArtCraft's counts once the user has added the app.
        if ($asset.Beyond -and !$script:CustomApplications.ContainsKey($asset.App)) { continue }
        $path = Join-Path $Pack.Path $asset.File
        $table = if ($asset.AppFiles) { $applications } else { $formats }
        $key = if ($asset.AppFiles) { $asset.App } else { '.' + $asset.App }
        if (!$table.ContainsKey($key)) { $table[$key] = [Collections.Generic.List[string]]::new() }
        $table[$key].Add($path)
    }
    $Pack.FileIcons = @{}; $Pack.AppFileIcons = @{}; $Pack.FileIconChoices = @{}; $Pack.AppFileIconChoices = @{}
    foreach ($pair in @(@($formats, $Pack.FileIcons, $Pack.FileIconChoices), @($applications, $Pack.AppFileIcons, $Pack.AppFileIconChoices))) {
        foreach ($key in @($pair[0].Keys)) {
            $ordered = $pair[0][$key].ToArray()
            if ($ordered.Length -gt 1) { $ordered = [string[]]@($ordered | Sort-Object { $rank[[IO.Path]::GetExtension($_).ToLowerInvariant()] }, { $_ }) }
            $pair[2][$key] = $ordered
            $pair[1][$key] = $ordered[0]
        }
    }
}

function Read-RefreshedPackSnapshot([string]$Path, [string]$State, [string]$Seed, [string]$ExpectedRevision) {
    if (![IO.File]::Exists($Path)) { return }
    $lines = [IO.File]::ReadAllLines($Path)
    if ($lines.Count -lt 2 -or $lines[0] -cnotmatch '^[a-f0-9]{40}\t[a-f0-9]{40}$') { return }
    $revision, $savedSeed = $lines[0].Split([char]9)
    if ($savedSeed -cne $Seed -or ($ExpectedRevision -and $revision -cne $ExpectedRevision)) { return }
    try {
        $packs = Read-PackSnapshot $lines $State
        [pscustomobject]@{ Revision=$revision; Packs=$packs }
    } catch { Write-Verbose $_.Exception.Message }
}

function Get-PackState {
    if ($env:BETTERICON_DOWNLOAD_STATE) { return Get-FullPath $env:BETTERICON_DOWNLOAD_STATE }
    Get-BetterIconStateDirectory
}

function Write-PackSnapshot([string]$Path, [string[]]$Lines) {
    Assert-RegularPath $Path
    $parent = [IO.Path]::GetDirectoryName($Path)
    [void][IO.Directory]::CreateDirectory($parent)
    $temp = Join-Path $parent ([guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::WriteAllLines($temp,$Lines,[Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($Path)) { [IO.File]::Replace($temp,$Path,[System.Management.Automation.Language.NullString]::Value) }
        else { [IO.File]::Move($temp,$Path) }
    } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
}

function Get-PublishedPackText([string]$Url) {
    $curl = Join-Path $env:SystemRoot 'System32\curl.exe'
    if ([IO.File]::Exists($curl)) {
        $temp = [IO.Path]::GetTempFileName()
        try {
            # Compressed where this curl can: the list of every published file is 1.4 MB as it is and 0.2 MB compressed.
            # The curl Windows 10 first came with cannot, and says so by ending with 2. It is then asked plainly.
            $status = & $curl --disable --silent --fail --compressed --proto '=https' --user-agent 'BetterIcon' --connect-timeout 6 --max-time 25 --max-filesize 8388608 --write-out '%{http_code}' --output $temp $Url
            if ($LASTEXITCODE -eq 2) {
                $status = & $curl --disable --silent --fail --proto '=https' --user-agent 'BetterIcon' --connect-timeout 6 --max-time 25 --max-filesize 8388608 --write-out '%{http_code}' --output $temp $Url
            }
            if ($LASTEXITCODE) { throw (Get-CurlCause $LASTEXITCODE ([string]$status)) }
            return [IO.File]::ReadAllText($temp,[Text.Encoding]::UTF8)
        } finally { [IO.File]::Delete($temp) }
    }
    $request = [Net.HttpWebRequest]::Create($Url)
    $request.UserAgent='BetterIcon'; $request.Timeout=$request.ReadWriteTimeout=25000
    try { $response=$request.GetResponse() } catch { throw (Get-WebCause $_) }
    try {
        $reader=[IO.StreamReader]::new($response.GetResponseStream(),[Text.Encoding]::UTF8)
        try {
            $buffer=[char[]]::new(16384); $text=[Text.StringBuilder]::new()
            while (($read=$reader.Read($buffer,0,$buffer.Length)) -gt 0) {
                if ($text.Length + $read -gt 8MB) { throw 'The published pack list is too large.' }
                [void]$text.Append($buffer,0,$read)
            }
            return $text.ToString()
        } finally { $reader.Dispose() }
    } finally { $response.Dispose() }
}

function Get-PublishedBranchRevision([string]$Branch) {
    # The commit a branch of the published repository is at. Git's own listing of the branches is asked first: one small
    # request that is none to GitHub's API, which answers 60 an hour for a network address, and BetterIcon's checks on a
    # few computers behind one address would use those up between them. One listing serves the branches asked about
    # within a minute. GitHub's API is asked when the listing cannot be had or does not name the branch.
    try {
        if ($null -eq $script:PublishedRefsText -or ([DateTime]::UtcNow - $script:PublishedRefsRead).TotalSeconds -gt 60) {
            $script:PublishedRefsText = $null
            $text = [string](Get-PublishedPackText $script:PublishedPackRefs)
            if ($text.Length -lt 4MB) { $script:PublishedRefsText = $text; $script:PublishedRefsRead = [DateTime]::UtcNow }
        }
        # A line of the listing: four digits of its length, the commit, a space and the branch's full name.
        # The first line after the listing's header starts with its flush, 0000.
        $found = [regex]::Match([string]$script:PublishedRefsText, '(?m)^(?:0000)?[0-9a-f]{4}([0-9a-f]{40}) refs/heads/' + [regex]::Escape($Branch) + '\r?$')
        if ($found.Success) { return $found.Groups[1].Value }
    } catch { Write-Verbose ('The listing of the published branches was not read: ' + $_.Exception.Message) }
    $ref = (Get-PublishedPackText ($script:PublishedPackApi + '/ref/heads/' + $Branch) | ConvertFrom-Json).object
    if ($ref.type -ne 'commit' -or $ref.sha -cnotmatch '^[a-f0-9]{40}$') { throw 'Invalid published artwork revision.' }
    [string]$ref.sha
}

function Get-PublishedPackRevision { Get-PublishedBranchRevision 'main' }

function Get-PublishedPackSnapshot([string]$Revision, [string]$Seed, [string]$State) {
    $tree = Get-PublishedPackText ($script:PublishedPackApi + '/trees/' + $Revision + '?recursive=1') | ConvertFrom-Json
    if ($tree.truncated -ne $false -or !$tree.tree) { throw 'The published pack list was incomplete.' }
    $lines = [string[]](@($Revision + [char]9 + $Seed) + @(ConvertTo-PackCatalogRows $tree.tree))
    $packs = Read-PackSnapshot $lines $State
    [pscustomobject]@{ Lines=$lines; Packs=$packs }
}

function Get-BetterIconPackUpdates {
    # How many packs are new or changed on main. Expanded packs count only while the lists show them (-Expanded). The
    # baseline says so too, so an answer kept from before the setting changed is not used again.
    [CmdletBinding()]
    param([object]$Previous, [switch]$Expanded)
    $revision = Get-PublishedPackRevision
    $state = Get-PackState
    # A new app or file type on main reaches this computer with the background check, without a refresh by hand.
    Update-PublishedLists $revision (Join-Path $state 'pack-catalog')
    $seed = [IO.File]::ReadAllLines((Get-SeedCatalogPath))
    $path = Join-Path $state 'pack-catalog/latest.tsv'
    $baseline = Read-RefreshedPackSnapshot $path $state $seed[0]
    if (!$baseline) {
        $baseline = [pscustomobject]@{ Revision=$seed[0]; Packs=(Read-PackSnapshot $seed $state) }
    }

    $ids = [string[]]$baseline.Packs.Keys
    [Array]::Sort($ids, [StringComparer]::OrdinalIgnoreCase)
    $identity = (@($ids | ForEach-Object { $_.ToUpperInvariant() + [char]9 + $baseline.Packs[$_].Signature }) + @(if ($Expanded) { 'Expanded-Icons-' })) -join [char]10
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $fingerprint = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($identity))).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose() }
    $result = [pscustomobject]@{ Revision=$revision; Baseline=$fingerprint; Count=0 }

    # The list on this PC was made from this very revision.
    if ($revision -ceq $baseline.Revision) { return $result }
    if ($Previous -and $Previous.PSObject.Properties['Revision'] -and $Previous.PSObject.Properties['Baseline'] -and
        $Previous.PSObject.Properties['Count'] -and $Previous.Revision -ceq $revision -and $Previous.Baseline -ceq $fingerprint -and
        ($Previous.Count -is [int] -or $Previous.Count -is [long]) -and $Previous.Count -ge 0 -and $Previous.Count -lt 20000) {
        $result.Count = [int]$Previous.Count
        return $result
    }
    $published = Get-PublishedPackSnapshot $revision $seed[0] $state
    foreach ($pack in $published.Packs.Values) {
        if ($pack.Expanded -and !$Expanded) { continue }
        $known = $baseline.Packs[$pack.Id]
        if (!$known -or $known.Signature -cne $pack.Signature) { $result.Count++ }
    }
    return $result
}

function Get-SavedApplicationNames([string]$StateDirectory) {
    # The further apps the tray would name (BETTERICON_APPS), for a command line that no tray tells: those of ArtCraft
    # Launcher's own catalog, then those of the published list the tray keeps beside the pack list. Nothing here checks a
    # name; Use-BetterIconApplications does. A run with a state folder of its own reads nothing else of this account.
    $names = [Collections.Generic.List[string]]::new()
    try {
        $catalog = if ($StateDirectory) { '' } else { Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ArtCraft Launcher\launcher-catalog.json' }
        if ($catalog -and [IO.File]::Exists($catalog) -and ([IO.FileInfo]::new($catalog)).Length -le 8MB) {
            $document = [IO.File]::ReadAllText($catalog) | ConvertFrom-Json
            $inside = $false
            # The name of each [[apps]] table of the catalog's TOML. Keys of an app's own tables are not the app's.
            if ($document.PSObject.Properties['catalog'] -and $document.catalog -is [string]) {
                foreach ($line in $document.catalog.Split([char]10)) {
                    $line = $line.Trim()
                    if ($line.StartsWith('[')) { $inside = $line -ceq '[[apps]]' }
                    elseif ($inside -and $line -cmatch '^name\s*=\s*"([^"\\]*)"\s*(?:#.*)?\z') { $names.Add($Matches[1]); $inside = $false }
                }
            }
        }
    } catch { Write-Verbose ("ArtCraft Launcher's catalog was not read: " + $_.Exception.Message) }
    try {
        $state = if ($StateDirectory) { $StateDirectory } else { Get-BetterIconStateDirectory }
        $published = Join-Path $state 'pack-catalog\published\ArtCraftApps.json'
        if ([IO.File]::Exists($published) -and ([IO.FileInfo]::new($published)).Length -le 1MB) {
            foreach ($entry in ([IO.File]::ReadAllText($published) | ConvertFrom-Json)) {
                if ($null -ne $entry -and $entry.PSObject.Properties['Name'] -and $entry.Name -is [string]) { $names.Add($entry.Name) }
            }
        }
    } catch { Write-Verbose ('The published list of apps was not read: ' + $_.Exception.Message) }
    $names -join [char]10
}

function Get-KnownListsFingerprint {
    # The apps and file types this worker reads pack lists with, as one value.
    $sha = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($script:Applications -join [char]10) + [char]9 + ($script:ProjectExtensions -join [char]10)))).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Update-PublishedLists([string]$Revision, [string]$Folder) {
    # Main's lists of apps and file types at this revision (Windows/ArtCraftApps.json and Windows/ProjectFileTypes.json),
    # kept beside the pack list. The tray adds what its own lists lack (PublishedLists in BetterIcon.Packs.cs), so an app
    # or a file type ArtCraft brings out needs an entry on main and no new BetterIcon. Fetched once per revision, by the
    # raw files, which is no request to GitHub's API. A list that is missing, too long or no list of entries changes
    # nothing, and neither does a failure: the pack list does not wait on these.
    $target = Join-Path $Folder 'published'
    $mark = Join-Path $target 'revision.txt'
    try {
        if ($Revision -cnotmatch '^[a-f0-9]{40}$') { return }
        if ([IO.File]::Exists($mark) -and ([IO.File]::ReadAllText($mark)).Trim() -ceq $Revision) { return }
        $root = 'https://raw.githubusercontent.com/BinziiBinzet/bettericon-craft-apps/' + $Revision + '/Windows/'
        $texts = [ordered]@{}
        foreach ($name in 'ArtCraftApps.json','ProjectFileTypes.json') {
            $text = [string](Get-PublishedPackText ($root + $name))
            if (!$text -or $text.Length -gt 1MB) { throw ('The published ' + $name + ' is empty or too long.') }
            # A list of entries, each with fields of its own: text that is one entry, or a list of plain values, is none.
            $entries = @(if ($text.TrimStart().StartsWith('[')) { foreach ($entry in ($text | ConvertFrom-Json)) { $entry } })
            $plain = 0; foreach ($entry in $entries) { if ($entry -isnot [System.Management.Automation.PSCustomObject]) { $plain++ } }
            if (!$entries.Count -or $entries.Count -gt 4096 -or $plain) { throw ('The published ' + $name + ' is no list of entries.') }
            $texts[$name] = $text
        }
        foreach ($name in @($texts.Keys)) { Write-PackSnapshot (Join-Path $target $name) ([string[]]@($texts[$name])) }
        Write-PackSnapshot $mark ([string[]]@($Revision))
    } catch { Write-Verbose ('The published lists of apps and file types were not updated: ' + $_.Exception.Message) }
}

function Update-PackPreviewIndex([string]$Api,[string]$Folder) {
    $ref = [pscustomobject]@{ sha = (Get-PublishedBranchRevision 'artwork/pack-hover-previews-v1') }
    $path = Join-Path $Folder 'previews.tsv'
    if ($ref.sha -ceq ([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'PreviewArtworkRevision.txt'))).Trim()) { return }
    $root = 'https://raw.githubusercontent.com/BinziiBinzet/bettericon-craft-apps/' + $ref.sha + '/PackPreviews/'
    if (!([IO.File]::Exists($path) -and [IO.File]::ReadAllLines($path)[0] -ceq $ref.sha)) {
        $lines = @(Read-PublishedPreviewIndex ($root + 'catalog.tsv') $false)
        Write-PackSnapshot $path ([string[]](@($ref.sha) + $lines))
    }
    $large = Join-Path $Folder 'large-app-previews.tsv'
    if ([IO.File]::Exists($large) -and [IO.File]::ReadAllLines($large)[0] -ceq $ref.sha) { return }
    try {
        $lines = @(Read-PublishedPreviewIndex ($root + 'LargeApps/catalog.tsv') $true)
        Write-PackSnapshot $large ([string[]](@($ref.sha) + $lines))
    } catch { Write-Verbose $_.Exception.Message }
}

function Read-PublishedPreviewIndex([string]$Url,[bool]$LargeApps) {
    $lines = @((Get-PublishedPackText $Url).TrimEnd([char]10,[char]13) -split '\r?\n')
    if (!$lines.Count -or $lines.Count -gt 10000) { throw 'Invalid preview catalog.' }
    $limit = if ($LargeApps) { 256KB } else { 64KB }
    $ids = @{}
    foreach ($line in $lines) {
        $f = $line.Split([char]9)
        if ($f.Count -ne 5 -or $f[0] -notlike 'Craft-Icons-*/*' -or $ids.ContainsKey($f[0]) -or $f[1] -cnotmatch '^[A-Za-z0-9-]+\.webp$' -or
            $f[2] -cnotmatch '^[a-f0-9]{64}$' -or $f[3] -notmatch '^\d{1,6}$' -or [int]$f[3] -lt 1 -or [int]$f[3] -gt $limit) {
            throw 'Invalid preview catalog entry.'
        }
        if ($LargeApps) {
            if ($f[4] -cnotmatch '^[a-f0-9]{64}$') { throw 'Invalid compact preview checksum.' }
        } elseif (!$f[4] -or $f[4].Split(',').Length -gt 3) { throw 'Invalid preview catalog entry.' }
        $ids[$f[0]] = $true
    }
    $lines
}

function Update-BetterIconPackCatalog {
    $state = Get-PackState
    $folder = Join-Path $state 'pack-catalog'
    $lockPath = Join-Path $folder 'refresh.lock'
    Assert-RegularPath $lockPath
    [void][IO.Directory]::CreateDirectory($folder)
    try { $lock = [IO.File]::Open($lockPath,'OpenOrCreate','ReadWrite','None') }
    catch [IO.IOException] { throw 'BetterIcon is looking for them already. Try again in a moment.' }
    try { Update-PackSnapshot $state $folder }
    catch { throw (Get-FetchFailure "Couldn't look for icon packs" (Get-FailureText $_) 'choose Look now') }
    finally { $lock.Dispose() }
}

function Update-PackSnapshot([string]$State,[string]$Folder) {
    $revision = Get-PublishedPackRevision
    Update-PublishedLists $revision $Folder
    $seed = [IO.File]::ReadAllLines((Get-SeedCatalogPath))[0]
    $path = Join-Path $folder 'latest.tsv'
    # The list holds the artwork of the apps and file types this worker knows. Read with other ones, as after main's lists
    # added an app, it is made again even at the same revision: the new app's artwork is then in it.
    $readWith = Join-Path $folder 'latest-lists.txt'
    $lists = Get-KnownListsFingerprint
    $kept = if ([IO.File]::Exists($readWith)) { ([IO.File]::ReadAllText($readWith)).Trim() } else { '' }
    if ($kept -cne $lists -or !(Read-RefreshedPackSnapshot $path $State $seed $revision)) {
        $published = Get-PublishedPackSnapshot $revision $seed $State
        Write-PackSnapshot $path $published.Lines
        Write-PackSnapshot $readWith ([string[]]@($lists))
    }
    $script:DownloadCatalog = $null; $script:AvailableCatalog = $null
    # Some authors publish thumbnails after publishing the pack. Its icons can already be selected.
    try { Update-PackPreviewIndex $script:PublishedPackApi $folder } catch { Write-Verbose $_.Exception.Message }
}
