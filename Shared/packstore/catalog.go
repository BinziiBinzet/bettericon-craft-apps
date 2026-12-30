package main

import (
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"maps"
	"os"
	"path"
	"path/filepath"
	"regexp"
	"slices"
	"sort"
	"strconv"
	"strings"
	"unicode"
	"unicode/utf16"
)

type format struct {
	Key, Application string
	Aliases          []string
}

// A Document draws one file format. AppFiles draws every file type its app opens.
type asset struct {
	Blob, File, Source, Hash, Key string
	Document, AppFiles            bool
	// Beyond: art for an app beyond ArtCraft's, from the pack's Beyond folder or, for the app's files, FileTypes/<key>-files.
	// Its Key is the app's key (customKey), whether or not the user has added the app.
	Beyond bool
}
type pack struct {
	ID, Name, Author, Revision string
	Assets                     []asset
	// Expanded: the pack is in an author's folder of expanded packs (expandedFolder).
	Expanded bool
}
type preview struct {
	File, Hash string
	Length     int
	Names      string
}

// largePreview is the square preview of an app pack's whole set. Compact is the checksum of the same pack's strip: the
// square preview is shown only while that strip is the listed one, so both sizes always show the same artwork.
type largePreview struct {
	File, Hash string
	Length     int
	Compact    string
}
type snapshot struct {
	Revision string
	Packs    map[string]pack
}
type library struct {
	resources, state string
	formats          []format
	// What the published lists added (useLists): the keys of the apps and the file types.
	addedApps    []string
	addedTypes   []format
	seed, latest snapshot
	previewRev   string
	previews     map[string]preview
	largeRev     string
	large        map[string]largePreview
}
type view struct {
	ID, Name, Author, Status       string
	PreviousIDs                    []string `json:",omitempty"`
	Icons, FileIcons, AppFileIcons map[string]string
	CanApps, CanFiles, HasPreview  bool
	// The artwork in a pack's FileTypes folder has a strip of its own for the file type list.
	HasFilePreview bool
	// A file chosen in Icons, FileIcons or AppFileIcons lists one file for each other format of its item, best first.
	Fallbacks map[string][]string `json:",omitempty"`
	// The ArtCraft apps, sorted, whose AppFileIcons art may also draw a file type outside ProjectFileTypes.json when the
	// app is that type's real default opener. Only art in a FileTypes folder whose published name is <App><sep>files.<ext>
	// opts in: the app's name as identify reads it, exactly one ASCII space, underscore, dot or hyphen, then "files", with
	// letters in any case, as in PhotoCraft-files.png, "ArtCraft Launcher_files.webp" or texturecraft.FILES.svg.
	// craftApp.files has the exact pattern. Art named for a format, such as FileTypes/PhotoCraft-PSD.png, and a Komplett
	// pack's app icons stay with the app's listed formats, although AppFileIcons lists them too. When an app's art comes
	// in several files, such as a WebP and a PNG, every one must be named so. A pack that is not downloaded yet tells what
	// its published files will give.
	UnlistedFileIconApps []string `json:",omitempty"`
	// Art for apps beyond ArtCraft's that the user has not added, by each app's key (customKey): the app's icon, and its
	// art for the files it opens. The file where the pack is on this computer, else "". The host offers to add such an
	// app when it is installed. The art of an added app is in Icons and AppFileIcons under its key, like any app's.
	BeyondIcons, BeyondFileIcons map[string]string `json:",omitempty"`
	// An expanded pack: a style's icons for ArtCraft's apps and for many others. The app lists it only while its setting
	// for icons beyond ArtCraft is on. It is always given, since the pack in use may be one after the setting is off.
	Expanded bool `json:",omitempty"`
}

// A folder at the top of the published repository holds one author's packs. Those in an expandedFolder are for people who
// customize icons beyond ArtCraft's, and the apps list them only then. A folder of their own keeps them from versions
// before 1.41, which take only a packFolder's. Their IDs are like any pack's, since the preview index refuses others.
const packFolder, expandedFolder = "Craft-Icons-", "Expanded-Icons-"

// The preview index lists the strip for a pack's file type artwork under the pack's ID and this suffix.
const fileSet = "/FileTypes"
const modernFlat = "Craft-Icons-VimiummuimiV/Modern Flat"

// Komplett draws each app as a document. Its packs theme the files those apps open.
const documentPacks = "Craft-Icons-Komplett/"

var modernFlatVariants = func() []string {
	var ids []string
	for _, effect := range []string{"Wand", "Bolt", "Spark", "Sliders"} {
		for _, sound := range []string{"Knob", "Sliders"} {
			ids = append(ids, modernFlat+" - "+effect+" - "+sound)
		}
	}
	return ids
}()

// digits is a number of lower-case hexadecimal digits: hex40 a commit or a blob, hex64 a SHA-256.
type digits int

const hex40, hex64 digits = 40, 64

func (n digits) MatchString(s string) bool {
	return len(s) == int(n) && strings.Trim(s, "0123456789abcdef") == ""
}

var previewName = regexp.MustCompile("^[A-Za-z0-9-]+[.]webp$")
var badPart = regexp.MustCompile("[<>:\"/\\\\|?*\\x00-\\x1f]|[. ]$")
var excluded = regexp.MustCompile("(?i)(^|[\\W_])(uninstall|uninstaller|remove|setup|help|documentation)([\\W_]|$)")

// builtinApps are the apps BetterIcon gives icons to, by the names lists show: the apps of ArtCraft Launcher's catalog,
// ArtCraft Launcher itself, and FontCraft, which is no ArtCraft app but which BetterIcon also knows. They are the names in
// the resources' ArtCraftApps.json, sorted (useLists), the one list every platform's build carries. compiledApps stands
// in where the resources have no such list, and a test keeps it equal to the list.
var builtinApps = compiledApps
var compiledApps = []string{"AniCraft", "ArtCraft Launcher", "CADCraft", "Craft Anything", "DeckCraft", "DesignCraft",
	"EffectCraft", "FigCraft", "FilmCraft", "FontCraft", "GridCraft", "LightCraft", "LoopCraft", "MailCraft", "MaterialCraft",
	"NoteCraft", "PdfCraft", "PhotoCraft", "SolidCraft", "SoundCraft", "StencilCraft", "TextureCraft", "VectorCraft", "WordCraft"}

// appName is the form a further app's name must have: up to four words of ASCII letters and digits, the first starting
// with a letter, with "Craft" in it, as ArtCraft names its apps. Anything else, from another program's file, is left out.
var appName = regexp.MustCompile("^[A-Za-z][A-Za-z0-9]*(?: [A-Za-z0-9]+){0,3}$")

// moreApps is the most further apps the helper takes.
const moreApps = 64

// moreCustom is the most apps beyond ArtCraft's it takes, as many as the hosts keep (moreCustom, MORE_CUSTOM).
const moreCustom = 500

// craftApp is an app BetterIcon gives icons to. Its Key is its name without spaces, as packs, records and preferences
// name it. An artist may split a name of several words, as in ArtCraft_Launcher, so art matches the words with any
// spaces, underscores or hyphens between them.
type craftApp struct {
	Key, Name string
	// spelling is the pattern of the name's words, with any spaces, underscores or hyphens between them.
	spelling string
	// art matches the stem of a file of the app's art: the name, then nothing or a separator and more, in any case.
	art *regexp.Regexp
	// files matches the published name, without its extension, of FileTypes art that draws every file type the app
	// opens, listed or not: ^<App>[ _.-]files$, ignoring case. So exactly one ASCII space, underscore, dot or hyphen
	// comes before the label "files". A format label, as in PhotoCraft-PSD, does not match, nor does a second
	// separator, as in "PhotoCraft - files". Windows reads the catalog's source names itself and must match the same
	// names. The space is a literal ASCII space: \s would also match the Unicode spaces the helper refuses.
	files *regexp.Regexp
}

var apps []craftApp
var appsByKey map[string]craftApp

// once keeps what each name was found to be: a few hundred names stand in the thousands of rows of a pack list, and each look
// costs a pattern for every app.
func once[T any](find func(string) T) func(string) T {
	known := map[string]T{}
	return func(name string) T {
		found, ok := known[name]
		if !ok {
			found = find(name)
			known[name] = found
		}
		return found
	}
}

func init() {
	customNames = os.Getenv("BETTERICON_CUSTOM_APPS")
	useApps(os.Getenv("BETTERICON_APPS"))
}

// customApps are the apps the user added beyond ArtCraft's, each by its key with the name it was added under. The host
// names them in BETTERICON_CUSTOM_APPS, one name per line, while its setting for icons beyond ArtCraft is on. The Mac gives
// their keys: a key is the key of itself as a name too, and macOS changes no letter of it on the way.
var customApps = map[string]string{}
var customNames string
var customKeyForm = regexp.MustCompile("^[a-z][a-z0-9]{0,39}$")

// beyondFiles matches the stem of FileTypes art for all the files of an app beyond ArtCraft's: the app's name, one ASCII
// space, underscore, dot or hyphen, then "files", in any case.
var beyondFiles = regexp.MustCompile("(?i)^(.+)[ _.-]files$")

// customKey is the key of an app beyond ArtCraft's, by its name: the name's ASCII letters and digits in lower case, with
// "app" in front of a digit, since a key starts with a letter (7-Zip is app7zip). Lower case, so that Blender and a
// pack's blender.png name one app. A name without any goes by its other characters (codeKey). "" for a name that can be
// no app's: an empty one, one longer than 64 UTF-16 units, with a space at either end or a control character, or with
// more than 40 letters and digits, or none and no other character past ASCII either.
// Windows has the same rule (ArtCraftApps.CustomKey, Get-CustomApplicationKey).
func customKey(name string) string {
	if name == "" || len(utf16.Encode([]rune(name))) > 64 || strings.TrimSpace(name) != name {
		return ""
	}
	var key strings.Builder
	for _, r := range name {
		switch {
		case unicode.IsControl(r):
			return ""
		case r >= 'A' && r <= 'Z':
			key.WriteRune(r + 'a' - 'A')
		case (r >= 'a' && r <= 'z') || (r >= '0' && r <= '9'):
			key.WriteRune(r)
		}
	}
	text := key.String()
	if text == "" {
		text = codeKey(name)
	} else if text[0] >= '0' && text[0] <= '9' {
		text = "app" + text
	}
	if !customKeyForm.MatchString(text) {
		return ""
	}
	return text
}

// codeKey spells a name without ASCII letters and digits by its other characters: u and four hex digits for each of its
// first eight UTF-16 units past ASCII, in lower case. A name of U+5FAE and U+4FE1 is u5faeu4fe1. The hosts compose a name
// first (NFC). Go's library can't, so a name is read as its file has it. A dotted capital I becomes the two characters
// Unicode's own lower case gives it.
func codeKey(name string) string {
	var key strings.Builder
	count := 0
	for _, unit := range utf16.Encode([]rune(strings.ToLower(strings.ReplaceAll(name, "\u0130", "i\u0307")))) {
		if unit >= 0x80 && count < 8 {
			fmt.Fprintf(&key, "u%04x", unit)
			count++
		}
	}
	return key.String()
}

// codeFile matches the file of an app that is named by codeKey: the folder, the key, and the ending with or without "-files".
var codeFile = regexp.MustCompile("^(.*/)((?:u[0-9a-f]{4}){1,8})((?:-files)?[.][a-z]+)$")

// artcraftKey reports whether a key, in lower case, is that of one of ArtCraft's apps.
func artcraftKey(key string) bool {
	for _, app := range apps {
		if strings.ToLower(app.Key) == key {
			return true
		}
	}
	return false
}

// useCustom sets the apps the user added, one name per line. A name that can be no app's, one whose key an ArtCraft app
// or an earlier name has, and any past the 500th is left out.
func useCustom(names string) {
	customNames = names
	customApps = map[string]string{}
	for _, name := range strings.Split(strings.ReplaceAll(names, "\r", ""), "\n") {
		key := customKey(name)
		if _, taken := customApps[key]; key == "" || taken || len(customApps) >= moreCustom || artcraftKey(key) {
			continue
		}
		customApps[key] = name
	}
}

// added reports whether an asset's art counts now: any art of ArtCraft's apps, and art for an app beyond them once the
// user has added that app.
func (a asset) added() bool {
	_, ok := customApps[a.Key]
	return !a.Beyond || ok
}

// useApps sets the apps: the built-in ones, then each further name in extra, one per line, as the host found them in
// ArtCraft Launcher's catalog. A name of the wrong form, one without "Craft", one with an excluded word and one that
// is already an app, ignoring case and spaces, is left out.
func useApps(extra string) {
	names := slices.Clone(builtinApps)
	seen := map[string]bool{}
	for _, name := range builtinApps {
		seen[strings.ToLower(strings.ReplaceAll(name, " ", ""))] = true
	}
	for _, name := range strings.Split(strings.ReplaceAll(extra, "\r", ""), "\n") {
		key := strings.ToLower(strings.ReplaceAll(name, " ", ""))
		if len(names) >= len(builtinApps)+moreApps || len(name) > 40 || !appName.MatchString(name) ||
			!strings.Contains(name, "Craft") || excluded.MatchString(name) || seen[key] {
			continue
		}
		seen[key] = true
		names = append(names, name)
	}
	apps, appsByKey = nil, map[string]craftApp{}
	craftName = once(findCraft)
	for _, name := range names {
		words := strings.Fields(name)
		quoted := make([]string, len(words))
		for i, word := range words {
			quoted[i] = regexp.QuoteMeta(word)
		}
		spelling := strings.Join(quoted, "[[:space:]_-]*")
		app := craftApp{Key: strings.Join(words, ""), Name: name, spelling: spelling,
			art:   regexp.MustCompile("(?i)^" + spelling + "(?:[[:space:]_.-].*)?$"),
			files: regexp.MustCompile("(?i)^" + spelling + "[ _.-]files$")}
		apps = append(apps, app)
		appsByKey[app.Key] = app
	}
	// An ArtCraft app that is new may have taken an added app's place.
	useCustom(customNames)
}

func checksum(b []byte) string { v := sha256.Sum256(b); return hex.EncodeToString(v[:]) }

// craftName is the key of the app a file's stem names, or "". When the names of two apps match, as a name of one word
// would within a longer one, the longer name wins.
var craftName func(stem string) string

func findCraft(stem string) string {
	if excluded.MatchString(stem) {
		return ""
	}
	best := ""
	for _, app := range apps {
		if len(app.Key) > len(best) && app.art.MatchString(stem) {
			best = app.Key
		}
	}
	return best
}

// filesName is the key of the ArtCraft app whose art for all of its files a FileTypes stem names, such as
// PhotoCraft-files, or "".
func filesName(stem string) string {
	for _, app := range apps {
		if app.files.MatchString(stem) {
			return app.Key
		}
	}
	return ""
}

// goodPart reports whether a folder or file of a published path has a name the helper takes.
var goodPart = once(func(part string) bool {
	return part != "" && part != "." && part != ".." && len([]rune(part)) <= 120 && !badPart.MatchString(part)
})

func (l *library) identify(source string) (pack, asset, bool) {
	parts := strings.Split(source, "/")
	if len(parts) < 2 || len(parts) > 4 {
		return pack{}, asset{}, false
	}
	author, known := strings.CutPrefix(parts[0], packFolder)
	expanded := false
	if !known {
		author, expanded = strings.CutPrefix(parts[0], expandedFolder)
	}
	if (!known && !expanded) || author == "" {
		return pack{}, asset{}, false
	}
	for _, part := range parts {
		if !goodPart(part) {
			return pack{}, asset{}, false
		}
	}
	filename := parts[len(parts)-1]
	suffix := path.Ext(filename)
	ext := strings.ToLower(suffix)
	if ext != ".png" && ext != ".svg" && ext != ".ico" && ext != ".webp" {
		return pack{}, asset{}, false
	}
	stem := strings.TrimSuffix(filename, suffix)
	doc := parts[len(parts)-2] == "FileTypes"
	depth := len(parts)
	key := ""
	appFiles := false
	// A pack's Beyond folder holds its art for apps beyond ArtCraft's, each image named for its app: Beyond/Blender.png.
	// The key is that of the app's name whether or not the user has added the app, so what a published path is never
	// changes with the apps that are added. The pack's own folder is for ArtCraft's apps alone. An image named for one of
	// them in the Beyond folder is used for nothing (list), but the catalog stays readable when ArtCraft adds an app.
	beyond := parts[len(parts)-2] == "Beyond"
	if beyond {
		depth--
		key = customKey(stem)
	} else if doc {
		depth--
		k := "." + strings.ToLower(strings.TrimLeft(stem, "."))
		for _, f := range l.formats {
			if f.Key == k {
				key = k
				break
			}
		}
		// In FileTypes, an extension names one format. Art for all of an app's files has the app's whole name, then
		// "files", as in PhotoCraft-files.png and Blender-files.png. What stands before "files" says whose it is, so
		// "PhotoCraft with Roodini-files" is not PhotoCraft's.
		if key == "" {
			appFiles = true
			if named := beyondFiles.FindStringSubmatch(stem); named != nil {
				key = filesName(stem)
				if k := customKey(named[1]); key == "" && k != "" && !artcraftKey(k) {
					key, beyond = k, true
				}
			}
		}
		// Any other name that starts with an ArtCraft app, such as PhotoCraft-PSD, is that app's icon for every listed
		// file type it opens.
		if key == "" {
			key = craftName(stem)
		}
	} else {
		key = craftName(stem)
	}
	// An expanded pack has a name of its own: art right in its author's folder would be the author's Root pack.
	if key == "" || depth < 2 || depth > 3 || (expanded && depth != 3) {
		return pack{}, asset{}, false
	}
	name := "Root"
	if depth == 3 {
		name = parts[1]
	}
	group := packFolder + author
	if author == "OmegaDarling" {
		group = packFolder + "Zach"
	}
	file := strings.TrimPrefix(key, ".")
	if appFiles {
		file += "-files"
	}
	canonical := path.Join(path.Dir(source), file+ext)
	return pack{ID: group + "/" + name, Name: name, Author: author, Expanded: expanded}, asset{Source: source, Key: key, File: canonical, Document: doc, AppFiles: appFiles, Beyond: beyond}, true
}

// appLevel reports whether list puts a file in AppFileIcons: an app's art in FileTypes, or an app icon of a Komplett pack.
func (a asset) appLevel(documents bool) bool { return a.AppFiles || (documents && !a.Document) }

// allFiles reports whether this file opts its app in: art for the app in FileTypes, published under the name its
// files pattern gives, such as PhotoCraft-files.png.
func (a asset) allFiles() bool {
	// Art for the files of an app beyond ArtCraft's is always named so.
	if a.Beyond {
		return a.AppFiles
	}
	name := path.Base(a.Source)
	app, ok := appsByKey[a.Key]
	return a.AppFiles && ok && app.files.MatchString(strings.TrimSuffix(name, path.Ext(name)))
}

// unlistedFileIconApps lists, sorted, the apps whose app-level file art opts in (see allFiles) in every file, whatever
// its format. Files left out of AppFileIcons, such as a second PNG of two merged folders, count too.
func unlistedFileIconApps(assets []asset, documents bool) []string {
	explicit := map[string]bool{}
	for _, a := range assets {
		if a.appLevel(documents) && a.added() {
			all, seen := explicit[a.Key]
			explicit[a.Key] = a.allFiles() && (all || !seen)
		}
	}
	var apps []string
	for app, all := range explicit {
		if all {
			apps = append(apps, app)
		}
	}
	sort.Strings(apps)
	return apps
}
func lines(b []byte) []string {
	return strings.Split(strings.TrimSpace(strings.ReplaceAll(string(b), "\r\n", "\n")), "\n")
}
func (l *library) readSnapshot(b []byte) (snapshot, error) {
	rows := lines(b)
	s := snapshot{Revision: rows[0], Packs: map[string]pack{}}
	seen := map[string]bool{}
	if !hex40.MatchString(s.Revision) || len(rows) < 2 || len(rows) > 20000 {
		return s, errors.New("Invalid icon pack catalog")
	}
	for _, row := range rows[1:] {
		fields := strings.Split(row, "\t")
		if len(fields) != 4 || !hex40.MatchString(fields[0]) || (fields[3] != "-" && !hex64.MatchString(fields[3])) {
			return s, errors.New("Invalid catalog checksums")
		}
		p, a, ok := l.identify(fields[2])
		// Windows writes the list that comes with the app. It composes a name before it spells it by its characters, and it
		// knows fewer capital letters. Its key counts then: one such name must not cost the whole list.
		if a.Beyond && a.File != fields[1] {
			listed, own := codeFile.FindStringSubmatch(fields[1]), codeFile.FindStringSubmatch(a.File)
			if listed != nil && own != nil && listed[1] == own[1] && listed[3] == own[3] {
				a.File, a.Key = fields[1], listed[2]
			}
		}
		k := strings.ToLower(fields[1])
		if !ok || a.File != fields[1] || seen[k] {
			return s, fmt.Errorf("Invalid or duplicate artwork: %s", fields[1])
		}
		seen[k] = true
		if existing, ok := s.Packs[p.ID]; ok {
			// Two folders never make one pack. The name is the pack's that every version lists.
			if p.Expanded && !existing.Expanded {
				continue
			}
			if p.Expanded == existing.Expanded {
				p = existing
			}
		}
		a.Blob = fields[0]
		a.Hash = fields[3]
		p.Revision = s.Revision
		p.Assets = append(p.Assets, a)
		s.Packs[p.ID] = p
	}
	return s, nil
}
func readPreviews(b []byte) (string, map[string]preview, error) {
	rows := lines(b)
	index := map[string]preview{}
	if len(rows) < 2 || len(rows) > 10000 || !hex40.MatchString(rows[0]) {
		return "", nil, errors.New("Invalid preview index")
	}
	for _, row := range rows[1:] {
		f := strings.Split(row, "\t")
		if len(f) != 5 || !strings.HasPrefix(f[0], "Craft-Icons-") || !previewName.MatchString(f[1]) || !hex64.MatchString(f[2]) || f[4] == "" || len(strings.Split(f[4], ",")) > 3 {
			return "", nil, errors.New("Invalid preview entry")
		}
		size, err := strconv.Atoi(f[3])
		_, exists := index[f[0]]
		if err != nil || size <= 0 || size > previewLimit || exists {
			return "", nil, errors.New("Invalid preview metadata")
		}
		index[f[0]] = preview{f[1], f[2], size, f[4]}
	}
	return rows[0], index, nil
}

// A strip is at most 64 KiB and a square preview at most 256 KiB, as on Windows.
const previewLimit, largePreviewLimit = 65536, 262144

// readLargePreviews reads the index of the square previews: a revision, then one row for each app pack with the
// preview's file, checksum and length and the checksum of the pack's strip.
func readLargePreviews(b []byte) (string, map[string]largePreview, error) {
	rows := lines(b)
	index := map[string]largePreview{}
	if len(rows) < 2 || len(rows) > 10000 || !hex40.MatchString(rows[0]) {
		return "", nil, errors.New("Invalid large preview index")
	}
	for _, row := range rows[1:] {
		f := strings.Split(row, "\t")
		if len(f) != 5 || !strings.HasPrefix(f[0], "Craft-Icons-") || !previewName.MatchString(f[1]) || !hex64.MatchString(f[2]) || !hex64.MatchString(f[4]) {
			return "", nil, errors.New("Invalid large preview entry")
		}
		size, err := strconv.Atoi(f[3])
		_, exists := index[f[0]]
		if err != nil || size <= 0 || size > largePreviewLimit || exists {
			return "", nil, errors.New("Invalid large preview metadata")
		}
		index[f[0]] = largePreview{f[1], f[2], size, f[4]}
	}
	return rows[0], index, nil
}
func openLibrary(resources, state string) (*library, error) {
	l, err := openPreviews(resources, state)
	if err != nil {
		return nil, err
	}
	if err = l.useLists(); err != nil {
		return nil, err
	}
	// A refreshed list takes the place of the one that came with the app, which then isn't read.
	b, err := os.ReadFile(filepath.Join(state, "catalog-"+l.seed.Revision))
	if err == nil {
		l.latest, err = l.readSnapshot(b)
	}
	if err != nil {
		if err = l.readSeed(); err != nil {
			return nil, err
		}
		l.latest = l.seed
	}
	l.latest.Packs = l.visiblePacks(l.latest.Packs)
	return l, nil
}

// readSeed reads the pack list that came with the app, once.
func (l *library) readSeed() error {
	if l.seed.Packs != nil {
		return nil
	}
	b, err := os.ReadFile(filepath.Join(l.resources, "Catalog", "packs.tsv"))
	if err == nil {
		l.seed, err = l.readSnapshot(b)
	}
	return err
}

// openPreviews opens what the picture of a pack needs: the indexes of the previews, and of the pack list its revision alone,
// which the files in the state folder are named by.
func openPreviews(resources, state string) (*library, error) {
	l := &library{resources: resources, state: state}
	folder := filepath.Join(resources, "Catalog")
	b, err := os.ReadFile(filepath.Join(folder, "packs.tsv"))
	if err != nil {
		return nil, err
	}
	if len(b) < 40 || !hex40.MatchString(string(b[:40])) {
		return nil, errors.New("Invalid icon pack catalog")
	}
	l.seed.Revision = string(b[:40])
	b, err = os.ReadFile(filepath.Join(folder, "previews.tsv"))
	if err != nil {
		return nil, err
	}
	l.previewRev, l.previews, err = readPreviews(b)
	if err != nil {
		return nil, err
	}
	if b, e := os.ReadFile(filepath.Join(state, "previews-"+l.seed.Revision)); e == nil {
		if r, p, e := readPreviews(b); e == nil {
			l.previewRev = r
			l.previews = p
		}
	}
	// The square previews are an addition: without their index, or with one that cannot be read, every pack keeps its
	// strip. A refreshed index takes the place of the one that came with the app, as for the strips.
	for _, file := range []string{filepath.Join(folder, "large-previews.tsv"), filepath.Join(state, "large-previews-"+l.seed.Revision)} {
		if b, e := os.ReadFile(file); e == nil {
			if r, p, e := readLargePreviews(b); e == nil {
				l.largeRev = r
				l.large = p
			}
		}
	}
	return l, nil
}

func (l *library) visiblePacks(packs map[string]pack) map[string]pack {
	flat, merged := packs[modernFlat]
	if !merged && l.readSeed() == nil {
		flat, merged = l.seed.Packs[modernFlat]
	}
	if !merged {
		return packs
	}
	// Keep the seed intact. Its entries name the files as they are published.
	visible := maps.Clone(packs)
	visible[modernFlat] = flat
	for _, id := range modernFlatVariants {
		delete(visible, id)
	}
	return visible
}

func (p pack) signature() string {
	keys := make([]string, 0, len(p.Assets))
	for _, a := range p.Assets {
		keys = append(keys, a.File+"\t"+a.Blob)
	}
	sort.Strings(keys)
	return checksum([]byte(strings.Join(keys, "\n")))
}

// Old receipts include the original directory in their cache signature. Compare
// the files inside the pack without changing that signature or moving artwork.
func (p pack) sameArtwork(other pack) bool {
	if p.ID == other.ID {
		return p.signature() == other.signature()
	}
	if len(p.Assets) != len(other.Assets) {
		return false
	}
	type file struct {
		name     string
		document bool
	}
	blobs := make(map[file]string, len(p.Assets))
	for _, a := range p.Assets {
		blobs[file{path.Base(a.File), a.Document}] = a.Blob
	}
	for _, a := range other.Assets {
		if blobs[file{path.Base(a.File), a.Document}] != a.Blob {
			return false
		}
	}
	return true
}

func (l *library) currentID(id string) string {
	if _, merged := l.latest.Packs[modernFlat]; merged && slices.Contains(modernFlatVariants, id) {
		return modernFlat
	}
	return id
}

// previousIDs lists the packs a pack replaced. Each of them was published in the folder its ID names, with the file names
// the pack has now.
func (l *library) previousIDs(id string) []string {
	if _, merged := l.latest.Packs[modernFlat]; merged && id == modernFlat {
		return modernFlatVariants
	}
	return nil
}

// webpReadable reports whether the app running the helper reads WebP pack artwork: it sets BETTERICON_WEBP_READABLE to 1
// when it does. The helper decodes nothing itself; downloads and the downloaded state follow this answer.
func webpReadable() bool { return os.Getenv("BETTERICON_WEBP_READABLE") == "1" }

// itemKey names the icon a file draws: files whose names differ only in their extension are one icon in several formats.
func itemKey(file string) string { return strings.TrimSuffix(file, path.Ext(file)) }

func isWebP(file string) bool { return strings.EqualFold(path.Ext(file), ".webp") }

// twins lists the icons of a pack published as WebP and in another format too.
func (p pack) twins() map[string]bool {
	webp, other, both := map[string]bool{}, map[string]bool{}, map[string]bool{}
	for _, a := range p.Assets {
		if isWebP(a.File) {
			webp[itemKey(a.File)] = true
		} else {
			other[itemKey(a.File)] = true
		}
	}
	for key := range webp {
		if other[key] {
			both[key] = true
		}
	}
	return both
}

// downloadAssets lists the files a download fetches: one twin per icon. Where the app reads WebP, a PNG gives way to its
// WebP twin; where it can't, a WebP gives way to the other files of its icon. Every other file is fetched as it is.
func (p pack) downloadAssets(webp bool) []asset {
	twins := p.twins()
	var wanted []asset
	for _, a := range p.Assets {
		if twins[itemKey(a.File)] {
			ext := strings.ToLower(path.Ext(a.File))
			if (webp && ext == ".png") || (!webp && ext == ".webp") {
				continue
			}
		}
		wanted = append(wanted, a)
	}
	return wanted
}

// present reports whether a downloaded file is there: a regular file, not empty.
func present(file string) bool {
	info, err := os.Lstat(file)
	return err == nil && info.Mode().IsRegular() && info.Size() > 0
}

// filesPresent reports whether a download of the pack is complete. Of twins a download fetches one (downloadAssets), so
// such an icon needs one of its other files, or its WebP where the app reads WebP. Every other file must be there.
func (l *library) filesPresent(p pack) bool {
	root := filepath.Join(l.state, "downloads", p.signature())
	twins := p.twins()
	usable, webp := map[string]bool{}, map[string]bool{}
	for _, a := range p.Assets {
		here, key := present(filepath.Join(root, a.File)), itemKey(a.File)
		if !twins[key] {
			if !here {
				return false
			}
			continue
		}
		usable[key] = usable[key] || (here && !isWebP(a.File))
		webp[key] = webp[key] || (here && isWebP(a.File))
	}
	readable := webpReadable()
	for key, ok := range usable {
		if !ok && !(readable && webp[key]) {
			return false
		}
	}
	return true
}

func (l *library) acquired() map[string]pack {
	saved := map[string]pack{}
	entries, _ := os.ReadDir(filepath.Join(l.state, "acquired"))
	for _, entry := range entries {
		if !hex64.MatchString(entry.Name()) {
			continue
		}
		b, e := os.ReadFile(filepath.Join(l.state, "acquired", entry.Name()))
		if e != nil {
			continue
		}
		s, e := l.readSnapshot(b)
		if e != nil || len(s.Packs) != 1 {
			continue
		}
		for id, p := range s.Packs {
			if checksum([]byte(id)) == entry.Name() && l.filesPresent(p) {
				saved[id] = p
			}
		}
	}
	return saved
}

type localPack struct {
	pack
	root, status string
}

func (l *library) localArtwork(target pack, previous []string, saved map[string]pack) localPack {
	var fallback localPack
	for _, id := range append([]string{target.ID}, previous...) {
		var copies []localPack
		if p, ok := saved[id]; ok {
			copies = append(copies, localPack{p, filepath.Join(l.state, "downloads", p.signature()), "Downloaded"})
		}
		for _, copy := range copies {
			if target.sameArtwork(copy.pack) {
				return copy
			}
			if fallback.root == "" {
				fallback = copy
				fallback.status = "Update available"
			}
		}
	}
	return fallback
}

func (l *library) list() []view {
	saved := l.acquired()
	available := map[string]pack{}
	for id, p := range saved {
		available[id] = p
	}
	for id, p := range l.latest.Packs {
		available[id] = p
	}
	result := make([]view, 0, len(available))
	for id, p := range available {
		if l.currentID(id) != id {
			continue
		}
		v := view{ID: id, Name: p.Name, Author: p.Author, Expanded: p.Expanded, Status: "Download", Icons: map[string]string{}, FileIcons: map[string]string{}, AppFileIcons: map[string]string{}}
		v.PreviousIDs = l.previousIDs(id)
		_, v.HasPreview = l.previews[id]
		_, v.HasFilePreview = l.previews[id+fileSet]
		// A pack is listed for apps when it has app icons and for files when it has file artwork, whether or not the user
		// has added the apps they are for.
		documents := strings.HasPrefix(id, documentPacks)
		for _, a := range p.Assets {
			// For an ArtCraft app the Beyond folder is no place.
			if a.Beyond && artcraftKey(a.Key) {
				continue
			}
			if a.Document || documents {
				v.CanFiles = true
			} else {
				v.CanApps = true
			}
			// Art for an app the user has not added draws nothing yet: the pack only names the app.
			if !a.added() {
				if v.BeyondIcons == nil {
					v.BeyondIcons, v.BeyondFileIcons = map[string]string{}, map[string]string{}
				}
				if a.AppFiles {
					v.BeyondFileIcons[a.Key] = ""
				} else {
					v.BeyondIcons[a.Key] = ""
				}
			}
		}
		local := l.localArtwork(p, v.PreviousIDs, saved)
		if local.root != "" {
			v.Status = local.status
			// Prefer WebP, then PNG, then SVG, then ICO when an artist supplies several formats.
			rank := map[string]int{".webp": 0, ".png": 1, ".svg": 2, ".ico": 3}
			assets := slices.Clone(local.Assets)
			// Of two files in one format, the one listed last wins, as before.
			slices.Reverse(assets)
			slices.SortStableFunc(assets, func(a, b asset) int { return rank[path.Ext(a.File)] - rank[path.Ext(b.File)] })
			for _, a := range assets {
				if _, ok := rank[path.Ext(a.File)]; !ok {
					continue
				}
				files := v.Icons
				if a.appLevel(documents) {
					files = v.AppFileIcons
				} else if a.Document {
					files = v.FileIcons
				}
				// The first file of an item goes into its map. One file of each other format follows it, best first. A
				// download fetches one of an icon's twins, so only files on this computer are listed.
				file := filepath.Join(local.root, filepath.FromSlash(a.File))
				if !present(file) {
					continue
				}
				// Art for an app that is not added: the first of its files, best format first, stands for it.
				if !a.added() {
					beyond := v.BeyondIcons
					if a.AppFiles {
						beyond = v.BeyondFileIcons
					}
					if held, named := beyond[a.Key]; named && held == "" {
						beyond[a.Key] = file
					}
					continue
				}
				chosen, taken := files[a.Key]
				if !taken {
					files[a.Key] = file
					continue
				}
				// A second file in a format the key already has is left out, as before. Two packs merged
				// under one name, or a Komplett app icon beside its app's file art, can share a key.
				sameFormat := func(other string) bool { return filepath.Ext(other) == filepath.Ext(file) }
				if sameFormat(chosen) || slices.ContainsFunc(v.Fallbacks[chosen], sameFormat) {
					continue
				}
				if v.Fallbacks == nil {
					v.Fallbacks = map[string][]string{}
				}
				v.Fallbacks[chosen] = append(v.Fallbacks[chosen], file)
			}
		}
		// The opt-in is a file's published name, which a download's signature leaves out. So the catalog answers, unless
		// the download is older: AppFileIcons then lists the downloaded files, under the names they were published with.
		named := p.Assets
		if v.Status == "Update available" {
			named = local.Assets
		}
		v.UnlistedFileIconApps = unlistedFileIconApps(named, documents)
		result = append(result, v)
	}
	sort.Slice(result, func(i, j int) bool { return result[i].ID < result[j].ID })
	return result
}
