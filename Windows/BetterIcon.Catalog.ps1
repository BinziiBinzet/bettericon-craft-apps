# The list BetterIcon was installed with and the one last fetched share the same format.
# Each row identifies a Git blob, its installed filename, its source, and an optional SHA-256.
$script:PackStore = $null

function Get-PackStore {
    # What this worker has read of the packs, their copies on this computer and their downloads (PackStore, which the window has
    # too). It is kept until something changes them.
    if ($null -eq $script:PackStore) {
        $null = Get-WebpArtworkType
        $script:PackStore = [BetterIcon.Windows.PackStore]::new($PSScriptRoot, (Get-PackState), (Get-PackList))
    }
    $script:PackStore
}

function Get-SeedCatalogPath {
    try { [BetterIcon.Windows.PackStore]::InstalledList($PSScriptRoot) } catch { throw (Get-FailureText $_) }
}

function Install-BetterIconDownloadedPack {
    # Brings a published pack to this computer, or what an update or a repair of it needs.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Theme)
    try { $null = (Get-PackStore).Download($Theme, $null, [Threading.CancellationToken]::None) }
    catch { throw (Get-FailureText $_) }
    finally { $script:PackStore = $null }
}

function Clear-BetterIconDownloadedPack {
    # Removes every download of a pack, which is then listed as Download again. Answers how many stayed because one of their files
    # is open.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Theme)
    try { (Get-PackStore).Clear($Theme) }
    catch { throw (Get-FailureText $_) }
    finally { $script:PackStore = $null }
}

function Get-BetterIconPackAliases {
    # Packs that came together in another one, by their IDs.
    [BetterIcon.Windows.PackStore]::Aliases()
}

function Test-UnlistedFileArtName([string]$Stem, [string]$App) {
    # Whether FileTypes art for an app opts in to file types outside the index, by the stem of its published file name
    # (KnownApps.OptsIn).
    $script:Known.OptsIn($Stem, $App)
}

function Get-FileArtOwner([string]$Stem) {
    # Whose art an image in a FileTypes folder that names no format is, or nothing (KnownApps.OwnerOfFiles). The import of a
    # personal pack has the same rule (PackLibrary.AppForFile).
    $beyond = $false
    $app = $script:Known.OwnerOfFiles($Stem, [ref]$beyond)
    if ($app) { [pscustomobject]@{ App = $app; Beyond = $beyond } }
}

function Get-SortedNames([string[]]$Names) {
    # Sorted by character code, as Go's sort.Strings sorts the helper's lists.
    $sorted = [string[]]@($Names | Where-Object { $_ })
    [Array]::Sort($sorted, [StringComparer]::Ordinal)
    return ,$sorted
}

function Get-PackList {
    # Reads the pack lists, by the apps and file types in use (PackList).
    if ($null -eq $script:PackList) { $script:PackList = [BetterIcon.Windows.PackList]::new($script:Known, $script:ProjectExtensions) }
    $script:PackList
}

function ConvertTo-PackCatalogRows($Entries) {
    # The rows of a list for files with a path, a mode, a type, a sha and a size, as a published tree names them (PackList.Rows).
    $files = foreach ($entry in $Entries) { if ($entry -is [Collections.IDictionary]) { $entry } else { @{ path = $entry.path; mode = $entry.mode; type = $entry.type; sha = $entry.sha; size = $entry.size } } }
    try { (Get-PackList).Rows([Collections.IDictionary[]]@($files)) } catch { throw (Get-FailureText $_) }
}

function Read-PackSnapshot([string[]]$Lines, [string]$State) {
    # The packs of a list by their IDs, with their paths under this state folder (IconPack).
    try { (Get-PackList).Read($Lines, $State) } catch { throw (Get-FailureText $_) }
}

function Get-PackState {
    if ($env:BETTERICON_DOWNLOAD_STATE) { return Get-FullPath $env:BETTERICON_DOWNLOAD_STATE }
    Get-BetterIconStateDirectory
}

function Write-PackSnapshot([string]$Path, [string[]]$Lines) {
    try { [BetterIcon.Windows.PackStore]::Write($Path, $Lines) } catch { throw (Get-FailureText $_) }
}

function Get-PublishedPackText([string]$Url) {
    try { [BetterIcon.Windows.GitHub]::Text($Url) } catch { throw (Get-FailureText $_) }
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

function Update-PackPreviewIndex($Branches,[string]$Folder) {
    $commit = $Branches.At([BetterIcon.Windows.GitHub]::Pictures)
    $path = Join-Path $Folder 'previews.tsv'
    if ((Get-PackStore).HasPictures($commit)) { return }
    $root = [BetterIcon.Windows.GitHub]::Raw + $commit + '/PackPreviews/'
    if (!([IO.File]::Exists($path) -and [IO.File]::ReadAllLines($path)[0] -ceq $commit)) {
        $lines = @(Read-PublishedPreviewIndex ($root + 'catalog.tsv') $false)
        Write-PackSnapshot $path ([string[]](@($commit) + $lines))
    }
    $large = Join-Path $Folder 'large-app-previews.tsv'
    if ([IO.File]::Exists($large) -and [IO.File]::ReadAllLines($large)[0] -ceq $commit) { return }
    try {
        $lines = @(Read-PublishedPreviewIndex ($root + 'LargeApps/catalog.tsv') $true)
        Write-PackSnapshot $large ([string[]](@($commit) + $lines))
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
    catch { throw [BetterIcon.Windows.GitHub]::NotLooked((Get-FailureText $_)) }
    finally { $lock.Dispose() }
}

function Update-PackSnapshot([string]$State,[string]$Folder) {
    $branches = [BetterIcon.Windows.Branches]::new({ param($url) Get-PublishedPackText $url })
    $revision = $branches.At('main')
    Update-PublishedLists $revision $Folder
    # The list holds the artwork of the apps and file types this worker knows. Read with other ones, as after main's lists
    # added an app, it is made again even at the same revision: the new app's artwork is then in it.
    if (!(Get-PackStore).HasList($revision)) {
        $tree = [BetterIcon.Windows.GitHub]::Said((Get-PublishedPackText ([BetterIcon.Windows.GitHub]::Api + '/trees/' + $revision + '?recursive=1')))
        if ($tree['truncated'] -ne $false -or !$tree['tree']) { throw 'The published pack list was incomplete.' }
        $lines = [string[]](@($revision + [char]9 + [IO.File]::ReadAllLines((Get-SeedCatalogPath))[0]) + @(ConvertTo-PackCatalogRows $tree['tree']))
        $null = Read-PackSnapshot $lines $State
        Write-PackSnapshot (Join-Path $Folder 'latest.tsv') $lines
        Write-PackSnapshot (Join-Path $Folder 'latest-lists.txt') ([string[]]@((Get-PackList).Known))
    }
    $script:PackStore = $null
    # Some authors publish thumbnails after publishing the pack. Its icons can already be selected.
    try { Update-PackPreviewIndex $branches $folder } catch { Write-Verbose $_.Exception.Message }
}
