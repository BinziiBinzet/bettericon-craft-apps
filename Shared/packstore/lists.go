package main

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io/fs"
	"net/http/httptrace"
	"os"
	"path/filepath"
	"regexp"
	"slices"
	"sort"
	"strings"
	"sync"
	"time"
)

// listing is Git's own listing of the repository's branches, as "git ls-remote" asks for it. head reads a branch's commit
// from it first: one small request that is none to GitHub's API, which answers 60 an hour for a network address, so that
// BetterIcon's checks on a few computers behind one address cannot use those up between them.
const listing = "https://github.com/BinziiBinzet/bettericon-craft-apps.git/info/refs?service=git-upload-pack"

// listed is the listing as last read. One serves every branch asked about within a minute.
var listed struct {
	text string
	read time.Time
}

// listedHead is a branch's commit by the listing, or "" when the listing cannot be had or does not name the branch. An error
// is a wait that nobody answered. GitHub's API would not answer then either.
func listedHead(branch string) (string, error) {
	if listed.text == "" || time.Since(listed.read) > time.Minute {
		listed.text = ""
		b, err := fetch(listing, 4<<20)
		if os.IsTimeout(err) {
			return "", err
		}
		if err == nil {
			listed.text, listed.read = string(b), time.Now()
		}
	}
	// A line of the listing: four digits of its length, the commit, a space and the branch's full name. The first line
	// after the listing's header starts with its flush, 0000.
	line := regexp.MustCompile(`(?m)^(?:0000)?[0-9a-f]{4}([0-9a-f]{40}) refs/heads/` + regexp.QuoteMeta(branch) + "\r?$")
	if m := line.FindStringSubmatch(listed.text); m != nil {
		return m[1], nil
	}
	return "", nil
}

// fetchWorkers is how many files of a download are asked for at once. GitHub takes some 65 ms to find a file that nobody asked
// for lately, so a pack of many small files waits more for answers than for bytes.
const fetchWorkers = 16

// pauses are how long a file waits before it is asked for again, each time its answer broke off or GitHub was busy.
var pauses = []time.Duration{300 * time.Millisecond, 2 * time.Second}

// fetchFile fetches one file of a download, and asks for it again when it may still come. One that stalled has waited long
// enough to be asked for only once more. Where GitHub cannot be reached, or refuses a file, as when it was asked for too
// many (429), the user is told at once.
func fetchFile(ctx context.Context, revision, source string) ([]byte, error) {
	for tries := 0; ; tries++ {
		b, passing, err := fetchArtwork(ctx, revision, source)
		if !passing || tries >= len(pauses) {
			return b, err
		}
		select {
		case <-ctx.Done():
			return nil, err
		case <-time.After(pauses[tries]):
		}
		if errors.Is(err, os.ErrDeadlineExceeded) {
			tries++
		}
	}
}

// fetchAll fetches published artwork into the stage folder, several files at once. Each file passes the check a fetched
// file must pass. The first failure is the answer, and ends whatever is under way.
func fetchAll(revision string, assets []asset, stage string) error {
	if len(assets) == 0 {
		return nil
	}
	jobs, failures, open := make(chan asset), make(chan error, len(assets)), make(chan struct{})
	connected := sync.OnceFunc(func() { close(open) })
	ctx, stop := context.WithCancel(httptrace.WithClientTrace(context.Background(), &httptrace.ClientTrace{GotConn: func(httptrace.GotConnInfo) { connected() }}))
	defer stop()
	var workers sync.WaitGroup
	for i := 0; i < min(fetchWorkers, len(assets)); i++ {
		workers.Add(1)
		go func() {
			defer workers.Done()
			for a := range jobs {
				b, err := fetchFile(ctx, revision, a.Source)
				if err == nil && !sameBlob(b, a) {
					err = fmt.Errorf("Artwork checksum differs: %s", a.File)
				}
				if err == nil {
					err = atomic(filepath.Join(stage, a.File), b)
				}
				if err != nil {
					failures <- err
					stop()
				}
				connected()
			}
		}()
	}
	for i, a := range assets {
		// The first file opens the connection. The others are asked for once it stands, instead of opening one each.
		if i == 1 {
			<-open
		}
		if len(failures) > 0 {
			break
		}
		jobs <- a
	}
	close(jobs)
	workers.Wait()
	close(failures)
	return <-failures
}

// The lists of apps and file types: BetterIcon's own, in its resources, and main's at the last refresh or update check,
// which the helper keeps in its state folder (published). BetterIcon adds what its own lists lack, so an app or a file
// type ArtCraft brings out needs an entry on main and no new BetterIcon. They are the files the Windows app keeps and
// reads (Update-PublishedLists, PublishedLists), and both take the same entries.
var listNames = []string{"ArtCraftApps.json", "ProjectFileTypes.json"}

// moreFormats is the most further file types the helper takes.
const moreFormats = 256

// appEntry is an entry of a list of apps: its name, and the identifiers ArtCraft Launcher's catalog gives the app.
type appEntry struct {
	Name, Id, MacBundleId, FlatpakId, DebPackage, RpmPackage string
}

// publishedFormat is an entry of a list of file types, with the fields the helper checks before it takes one.
type publishedFormat struct {
	Key, Application string
	Fallback         *string
	ProgIds, Aliases []string
	Shared           map[string]string
}

var fileType = regexp.MustCompile(`^\.[a-z0-9][a-z0-9_+-]{0,23}$`)
var className = regexp.MustCompile(`^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$`)

// blockedTypes are file types a system runs, installs or follows when one is opened. A published list never adds one: a
// pack's art on such a file would make it look like a document. Every app has the same list.
var blockedTypes = map[string]bool{}

func init() {
	for _, key := range strings.Fields(blockedList) {
		blockedTypes[key] = true
	}
}

const blockedList = ".exe .com .scr .pif .cpl .msi .msp .msc .bat .cmd .ps1 .psm1 .psd1 .vbs .vbe .js .jse .wsf .wsh .hta .reg " +
	".inf .lnk .url .appref-ms .application .gadget .jar .dll .sys .ocx .drv .efi .appx .appxbundle .msix .msixbundle " +
	".app .command .tool .pkg .mpkg .dmg .workflow .scpt .scptd .applescript .terminal .kext .plugin .prefpane .webloc .inetloc " +
	".fileloc .sh .bash .zsh .csh .ksh .fish .desktop .run .appimage .flatpakref .flatpakrepo .snap .deb .rpm .service .py .pyw .pl .rb"

// readEntries reads a list: a JSON array of objects, from a file of its own of at most 1 MB. Each entry is left as it is,
// so one entry of the wrong shape does not cost the others.
func readEntries(file string) ([]json.RawMessage, error) {
	info, err := os.Lstat(file)
	if err != nil {
		return nil, err
	}
	if !info.Mode().IsRegular() || info.Size() > 1<<20 {
		return nil, errors.New("Not a list")
	}
	b, err := os.ReadFile(file)
	if err != nil {
		return nil, err
	}
	return entries(b)
}

func entries(b []byte) ([]json.RawMessage, error) {
	var list []json.RawMessage
	if json.Unmarshal(b, &list) != nil || len(list) == 0 || len(list) > 4096 {
		return nil, errors.New("Not a list")
	}
	for _, e := range list {
		if t := strings.TrimSpace(string(e)); !strings.HasPrefix(t, "{") {
			return nil, errors.New("Not a list of entries")
		}
	}
	return list, nil
}

// updatePublishedLists keeps main's lists at this revision in the state folder: fetched once per revision, by the raw
// files, which is no request to GitHub's API. A list that cannot be had or is no list of entries changes nothing, and
// neither does any other failure: the pack list does not wait on these.
func (l *library) updatePublishedLists(revision string) {
	dir := filepath.Join(l.state, "published")
	mark := filepath.Join(dir, "revision.txt")
	if b, err := os.ReadFile(mark); (err == nil && strings.TrimSpace(string(b)) == revision) || !hex40.MatchString(revision) {
		return
	}
	texts := map[string][]byte{}
	for _, name := range listNames {
		b, err := fetch(rawURL(revision, "Windows/"+name), 1<<20)
		if err != nil {
			return
		}
		if _, err = entries(b); err != nil {
			return
		}
		texts[name] = b
	}
	for _, name := range listNames {
		if atomic(filepath.Join(dir, name), texts[name]) != nil {
			return
		}
	}
	_ = atomic(mark, []byte(revision+"\n"))
}

// appNames are the names of a list's entries, in its order, that have the form of an app's name.
func appNames(list []json.RawMessage) []string {
	var names []string
	for _, e := range list {
		var a appEntry
		if json.Unmarshal(e, &a) == nil && len(a.Name) <= 40 && appName.MatchString(a.Name) {
			names = append(names, a.Name)
		}
	}
	return names
}

// useLists sets the apps and the file types: BetterIcon's own, from its resources, then the further apps the host names
// (BETTERICON_APPS) and what the published lists add.
func (l *library) useLists() error {
	folder := filepath.Join(l.resources, "Catalog")
	builtin := compiledApps
	if list, err := readEntries(filepath.Join(folder, "ArtCraftApps.json")); err == nil {
		if builtin = appNames(list); len(builtin) == 0 || len(builtin) > 256 {
			return errors.New("The list of ArtCraft apps is damaged")
		}
		sort.Strings(builtin)
	} else if !errors.Is(err, fs.ErrNotExist) {
		return errors.New("The list of ArtCraft apps is damaged")
	}
	builtinApps = builtin
	extra := os.Getenv("BETTERICON_APPS")
	var published []string
	if list, err := readEntries(filepath.Join(l.state, "published", "ArtCraftApps.json")); err == nil {
		published = appNames(list)
		extra += "\n" + strings.Join(published, "\n")
	}
	useApps(extra)
	l.addedApps = nil
	for _, name := range published {
		key := strings.ReplaceAll(name, " ", "")
		if _, ok := appsByKey[key]; ok && !slices.Contains(builtinApps, name) {
			l.addedApps = append(l.addedApps, key)
		}
	}
	b, err := os.ReadFile(filepath.Join(folder, "ProjectFileTypes.json"))
	if err != nil {
		return err
	}
	l.formats = nil
	if err = json.Unmarshal(b, &l.formats); err != nil {
		return err
	}
	l.addedTypes = l.publishedFormats()
	for _, f := range l.addedTypes {
		l.formats = append(l.formats, f)
	}
	return nil
}

// publishedFormats are the file types of the published list that the helper takes, in its order: a file type of the
// right form that BetterIcon does not list yet and that no system runs, for an app it knows, with file classes that
// are an ArtCraft app's own and a fallback it already lists. An entry for a listed file type is ignored whole.
func (l *library) publishedFormats() []format {
	list, err := readEntries(filepath.Join(l.state, "published", "ProjectFileTypes.json"))
	if err != nil {
		return nil
	}
	seen := map[string]bool{}
	for _, f := range l.formats {
		seen[strings.ToLower(f.Key)] = true
		for _, alias := range f.Aliases {
			seen[strings.ToLower(alias)] = true
		}
	}
	allowed := func(key string) bool { return fileType.MatchString(key) && !blockedTypes[key] && !seen[key] }
	class := func(name string) bool {
		return className.MatchString(name) && strings.Contains(strings.ToLower(name), "craft")
	}
	var taken []format
	for _, e := range list {
		if len(taken) >= moreFormats {
			break
		}
		var f publishedFormat
		if json.Unmarshal(e, &f) != nil || !allowed(f.Key) || len(f.ProgIds) > 16 || len(f.Aliases) > 16 || len(f.Shared) > 16 {
			continue
		}
		if _, ok := appsByKey[f.Application]; !ok {
			continue
		}
		fine := f.Fallback == nil || seen[strings.ToLower(*f.Fallback)]
		for _, id := range f.ProgIds {
			fine = fine && class(id)
		}
		for id, app := range f.Shared {
			_, known := appsByKey[app]
			fine = fine && class(id) && known
		}
		aliases := map[string]bool{}
		for _, alias := range f.Aliases {
			fine = fine && allowed(alias) && !aliases[alias] && alias != f.Key
			aliases[alias] = true
		}
		if !fine {
			continue
		}
		seen[f.Key] = true
		for alias := range aliases {
			seen[alias] = true
		}
		taken = append(taken, format{Key: f.Key, Application: f.Application, Aliases: f.Aliases})
	}
	return taken
}

// listsFingerprint names what the published lists added: a refresh reads the file list again when it changed, even at
// the same revision, since a new app's artwork is left out of a list read without it. Empty when they add nothing.
func (l *library) listsFingerprint() string {
	if len(l.addedApps) == 0 && len(l.addedTypes) == 0 {
		return ""
	}
	keys := append([]string{}, l.addedApps...)
	for _, f := range l.addedTypes {
		keys = append(keys, f.Key)
	}
	return checksum([]byte(strings.Join(keys, "\n")))
}
