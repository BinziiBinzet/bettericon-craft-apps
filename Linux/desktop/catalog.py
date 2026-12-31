"""Installed desktop entries, artwork and per-user state for BetterIcon."""
import base64
import fcntl
import hashlib
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import time
import unicodedata
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
from dataclasses import dataclass, field, replace
from pathlib import Path

from gi.repository import Gio, GLib

# BetterIcon's WebP decoder. catalog must not import packs, which imports catalog.
import webp

VERSION = Path(__file__).with_name("VERSION").read_text().strip()
PROJECT = "https://github.com/BinziiBinzet/bettericon-craft-apps"
# The form a further app's name must have: up to four words of ASCII letters and digits, the first starting with a
# letter, with "Craft" in it, as ArtCraft names its apps. The catalog helper checks the same.
APP_NAME = re.compile(r"[A-Za-z][A-Za-z0-9]*(?: [A-Za-z0-9]+){0,3}")
EXCLUDED = re.compile(r"(?:^|[\W_])(?:uninstall|uninstaller|remove|setup|help|documentation)(?:[\W_]|$)", re.I)
MORE_APPS = 64
# How large a list of apps or of file types may be, and how many entries it may have.
LIST_LIMIT, LIST_ENTRIES = 1024 * 1024, 4096


def list_entries(path):
    """The entries of a list of apps or of file types: a JSON array of objects, in a file of its own of at most 1 MB.
    [] for a missing file, a link, a file too large and one that is no such list."""
    try:
        path = Path(path)
        if path.is_symlink() or not path.is_file() or path.stat().st_size > LIST_LIMIT:
            return []
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return []
    if not isinstance(data, list) or not data or len(data) > LIST_ENTRIES or not all(isinstance(e, dict) for e in data):
        return []
    return data


def app_entries(path):
    """The entries of a list of apps whose name has the form of an app's."""
    return [e for e in list_entries(path)
            if isinstance(e.get("Name"), str) and len(e["Name"]) <= 40 and APP_NAME.fullmatch(e["Name"])]


# The apps BetterIcon gives icons to, by the names lists show: the apps of ArtCraft Launcher's catalog, ArtCraft
# Launcher itself, and FontCraft, which is no ArtCraft app but which BetterIcon also knows. They are the names in
# Catalog/ArtCraftApps.json, sorted: the one list every platform's build carries, and the one a newer copy on main adds
# apps to. use_apps adds the further apps of ArtCraft Launcher's own catalog and of that copy. An app's key is its name
# without spaces, as packs, records and preferences name it.
OWN_APPS = app_entries(Path(__file__).resolve().parent.parent / "Catalog" / "ArtCraftApps.json")
if not OWN_APPS or len(OWN_APPS) > 256:
    raise RuntimeError("The list of ArtCraft apps (Catalog/ArtCraftApps.json) is missing or damaged.")
BUILTIN = tuple(sorted(e["Name"] for e in OWN_APPS))
# The keys of the apps, and each key's name. use_apps changes them in place, so every module that imported them sees it.
CRAFT = []
APP_NAMES = {}
# The further apps' names, for the catalog helper (BETTERICON_APPS).
EXTRA_APPS = []
# The apps the user added beyond ArtCraft's, {key: the name each was added under}, in the order they were added, while
# icons beyond ArtCraft are turned on (use_custom). Their keys follow ArtCraft's in CRAFT and their names are among
# APP_NAMES, so packs, records and the pack editor know them as they know the others. The catalog helper is told their
# names (BETTERICON_CUSTOM_APPS).
CUSTOM = {}
# The most of them. The catalog helper takes as many (moreCustom in Shared/packstore/catalog.go).
MORE_CUSTOM = 500


@dataclass(frozen=True)
class Added:
    """An app the user added beyond ArtCraft's, as the settings remember it beside its name (addedApps). Its key names its
    artwork. Which menu entries are the app's is told by their desktop ids and the commands they run (added_app), never
    by the key: Notepad and Notepad++ have the same letters. Without ids the app is open: an earlier version saved it by
    its name alone, and no entry of that name was seen since (settled). ask: the app was told by its name alone, by that
    version or once its own entries were gone (followed), so where several programs are it, the user has yet to say which are
    meant. others: what the programs of that name run that the user did not choose. They stay out also once the app's own
    entries are gone."""
    key: str
    name: str
    ids: tuple = ()
    commands: tuple = ()
    ask: bool = False
    others: tuple = ()


# How many commands, and how many desktop ids, are remembered for an added app: the latest, as updates change them.
MORE_COMMANDS = 8
# BetterIcon's own menu entry, as its installer names it.
OWN_ENTRY = "com.omegadarling.BetterIcon.desktop"
# The form of an added app's key (custom_key).
CUSTOM_KEY = re.compile(r"[a-z][a-z0-9]{0,39}")
# ArtCraft's apps by name as use_apps last set them, and the names and the records use_custom was last given: CRAFT holds
# both kinds of apps (_join).
_OWN, _ADDED, _RECORDS = [], [], []
# The added apps with what tells them, {key: Added}. It is made anew and put here at once (_join): checks on the worker
# thread read it at any time.
_APPS = {}
# The folders that shown_entries last looked in besides the applications folders (there).
_LOOKED = ()
# Each app's identifiers in the lists, by ArtCraft Launcher's ID of the app: BetterIcon's own entry first, then the
# published one (use_known_apps). Developer builds are told by them (flatpak_ids).
APP_IDS = {}
# The app whose icon leads every grid of app icons.
LEAD = "ArtCraftLauncher"
DEFAULT_ID = "ArtCraft/Default"
DEFAULT_KEY = dict(enabled=True, control=True, option=True, shift=False, command=False, key="A")
MINIMUM = {"launcher": (300, 240), "manage": (790, 570)}
# The pack a build that carried every pack opened with. A saved choice of it may never have been made by the user.
OPENING_PACK = "Craft-Icons-Zach/Cardboard"
# beyondArtCraft: whether BetterIcon also changes the icons of apps beyond ArtCraft's, off until the user turns it on.
# customApps: the names of the apps the user added for that, which stay saved while it is off. Earlier versions read them.
# addedApps: what tells each of those apps from others (Added). What can't be read of it is found again by the names.
DEFAULTS = dict(selected=OPENING_PACK, size=48, names=True, theme="System", color="sage",
                variant="auto", hotkey=DEFAULT_KEY, sizes={}, folders=[], hidden=[], beyondArtCraft=False, customApps=[],
                addedApps=[])


def digest(data):
    return hashlib.sha256(data).hexdigest()


def log(*parts):
    """Write a line to stderr, as print does. A tray started from a terminal that was closed since gets an error for
    every write; logging then stops, and nothing that logs fails because of it."""
    try:
        print(*parts, file=sys.stderr, flush=True)
    except (OSError, ValueError):
        sys.stderr = open(os.devnull, "w")


def reason(exc):
    """An error's text for a message that must read the same at every try, so the status line shows it once: the
    system's words for an OSError and the file it names, with the folder standing in for one of the temporary files
    atomic makes, whose names differ each time. Some exceptions, such as MemoryError, carry no text."""
    if isinstance(exc, OSError) and exc.strerror:
        name = exc.filename
        if not isinstance(name, (str, bytes, os.PathLike)):
            return exc.strerror
        name = os.fsdecode(name)
        if os.path.basename(name).startswith("."):
            name = os.path.dirname(name) or name
        return f"{exc.strerror}: {name}"
    return str(exc) or type(exc).__name__


def atomic(path, data, mode=0o600):
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(prefix="." + path.name + ".", dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as out:
            out.write(data)
            out.flush()
            os.fchmod(out.fileno(), mode)
            os.fsync(out.fileno())
        os.replace(tmp, path)
    finally:
        Path(tmp).unlink(missing_ok=True)


def load_json(path, default):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        return default


def save_json(path, obj):
    atomic(path, (json.dumps(obj, indent=2, sort_keys=True, ensure_ascii=False) + "\n").encode())


def short_path(path):
    """A path as a message names it, with ~ for the home folder."""
    home, path = str(Path.home()), str(path)
    return "~" + path[len(home):] if path.startswith(home + os.sep) else path


def set_aside(path):
    """Give a file of saved data that can't be read another name beside its own, preferences.damaged.json for
    preferences.json, so that a new one is never written over it. Returns that path. Raises OSError when it can't be
    renamed; the file then stays as it is, and nothing may be saved in its place."""
    number, other = 1, path.with_name(f"{path.stem}.damaged{path.suffix}")
    while os.path.lexists(other):
        number += 1
        other = path.with_name(f"{path.stem}.damaged-{number}{path.suffix}")
    os.rename(path, other)
    return other


def asides(path):
    """The files beside one of BetterIcon's that are named for it, such as preferences.damaged.json, which BetterIcon set
    aside, and preferences.json.bak, which the user did. What they name may be needed again."""
    return [file for file in path.parent.glob(path.stem + "*") if file not in (path, path.with_suffix(".lock"))]


def spare(path):
    """Called before a file BetterIcon can make again is saved: a file there that is no JSON object is set aside rather
    than written over. Returns where it went, or None when there was nothing to keep."""
    try:
        if isinstance(load_json(path, {}), dict):
            return None
    except (OSError, ValueError, RecursionError):
        pass
    other = set_aside(path)
    log(f"BetterIcon: {path.name} can't be read. It is kept as {other}.")
    return other


class Unreadable(ValueError):
    """Saved data that can't be read and that BetterIcon can't do without. The text tells the user what it holds and
    which file it is."""


class EntryChanged(ValueError):
    """A desktop entry is no longer the one that a review of it found, so it stays as it is."""


def _names(value):
    return isinstance(value, list) and all(isinstance(item, str) for item in value)


def _name_or_none(value):
    return value is None or isinstance(value, str)


# What BetterIcon saves under the preferences it uses without another look. One of another kind means the file was
# damaged or edited by hand.
KINDS = dict(
    selected=lambda v: isinstance(v, str), fileSelected=_name_or_none, appliedPack=_name_or_none, fileApplied=_name_or_none,
    appliedArt=lambda v: v is None or isinstance(v, dict) and all(map(_name_or_none, v.values())),
    restored=lambda v: v is None or _names(v), hidden=_names, folders=_names, sizes=lambda v: isinstance(v, dict),
    size=lambda v: type(v) is int, names=lambda v: isinstance(v, bool), color=lambda v: isinstance(v, str),
    theme=lambda v: v in ("Dark", "Light", "System"), variant=lambda v: v in ("auto", "dark", "light"),
    hotkey=lambda v: isinstance(v, dict) and set(DEFAULT_KEY) <= set(v) and isinstance(v["key"], str),
    beyondArtCraft=lambda v: isinstance(v, bool), customApps=_names)


def read_preferences(path):
    """The saved preferences, {} before any were saved. Raises OSError or ValueError when the file can't be read or does
    not hold what BetterIcon saves there."""
    saved = load_json(path, {})
    if not isinstance(saved, dict):
        raise ValueError("It holds no preferences.")
    wrong = [key for key, fine in KINDS.items() if key in saved and not fine(saved[key])]
    if wrong:
        raise ValueError("It holds something else under " + ", ".join(wrong) + ".")
    return saved


@contextmanager
def locked(path):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.with_suffix(".lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        yield


def declared(data):
    """The file types a desktop entry's bytes declare, as update-desktop-database lists them: none for a Hidden one."""
    keys = GLib.KeyFile()
    try:
        keys.load_from_bytes(GLib.Bytes.new(data), GLib.KeyFileFlags.NONE)
    except GLib.Error:
        return []
    try:
        if keys.get_boolean("Desktop Entry", "Hidden"):
            return []
    except GLib.Error:
        pass
    try:
        return [t.strip() for t in keys.get_string_list("Desktop Entry", "MimeType") if t.strip()]
    except GLib.Error:
        return []


def entry_types(path):
    try:
        return declared(path.read_bytes())
    except OSError:
        return []


def stale(folder, entries, force=False):
    """Whether a folder's mimeinfo.cache must be rebuilt for entries. GLib takes the file types of the desktop entries
    in a folder from that cache alone, never from their MimeType lines, and an entry in the user's folder hides the
    system entry of the same name. So a cache older than BetterIcon's copy of an app's entry leaves the app with no
    file types: double-clicking its files opens something else or nothing. Without force it is due when one of the
    entries is newer than the cache, or when there is no cache and one of them names file types; with force it is due
    whenever there is a cache, as after entries were removed."""
    cache = folder / "mimeinfo.cache"
    if cache.is_symlink() or not folder.is_dir():
        return False
    try:
        built = cache.stat().st_mtime_ns if cache.exists() else None
    except OSError:
        return False
    if built is None:
        # A new cache is only made where one is needed.
        return any(entry_types(path) for path in entries)
    if force:
        return True
    now = time.time_ns()
    for path in entries:
        try:
            # An entry dated in the future would otherwise rebuild the cache at every check.
            if built < path.stat().st_mtime_ns <= now:
                return True
        except OSError:
            continue
    return False


# Asked in a fresh process, because GIO reads the desktop databases once per process: for each type, the default app
# and the apps that declare the type themselves, in GIO's order.
DEFAULT_APPS = r'''
import json, sys
import gi
gi.require_version("Gio", "2.0")
from gi.repository import Gio
found = {}
for kind in sys.argv[1:]:
    app = Gio.AppInfo.get_default_for_type(kind, False)
    found[kind] = [app.get_id() if app else None, [a.get_id() for a in Gio.AppInfo.get_recommended_for_type(kind)]]
print(json.dumps(found))
'''
NO_DATABASE = ("Apps whose icons BetterIcon changed may not open their files, because update-desktop-database is "
               "missing. Install desktop-file-utils.")


def same(a, b):
    try:
        return os.path.samefile(a, b)
    except OSError:
        return False


def defaults(kinds, home=None):
    """{type: [default app id or None, [ids of the apps that declare the type]]}, or None when GIO cannot be asked.
    With home, GIO is asked as if home were the user's data folder, so its applications folder stands in for the
    user's; the user's config folders still count."""
    if not kinds:
        return {}
    env = None
    if home is not None:
        # A profile can list the user's own data folder among the system ones; it must not count here.
        real = GLib.get_user_data_dir()
        env = dict(os.environ, XDG_DATA_HOME=str(home),
                   XDG_DATA_DIRS=":".join(d for d in GLib.get_system_data_dirs() if not same(d, real)))
    try:
        done = subprocess.run([sys.executable, "-I", "-c", DEFAULT_APPS, *sorted(kinds)], capture_output=True, text=True,
                              timeout=120, env=env)
        found = json.loads(done.stdout) if done.returncode == 0 else None
    except (OSError, ValueError, subprocess.SubprocessError):
        return None
    return found if isinstance(found, dict) else None


def custom_key(name):
    """The key of an app beyond ArtCraft's, by its name: the name's ASCII letters and digits in lower case, with "app" in
    front of a digit, since a key starts with a letter (7-Zip is app7zip). Lower case, so that Blender and a pack's
    blender.png name one app. A name that has none, such as 微信, gives a key by its other characters in lower case: u and
    the four hex digits of each UTF-16 unit, for the first eight (u5faeu4fe1). None for a name that can be no app's: an
    empty one, one longer than 64 UTF-16 units, one with a space at either end or a control character, one with more than
    40 letters and digits, and one with neither those nor any other character that counts. The catalog helper and the
    Windows app have the same rule (customKey, ArtCraftApps.CustomKey)."""
    if not isinstance(name, str) or not name or len(name.encode("utf-16-le", "surrogatepass")) > 128 or name.strip() != name:
        return None
    key = ""
    for letter in name:
        if unicodedata.category(letter) == "Cc":
            return None
        if "A" <= letter <= "Z":
            key += letter.lower()
        elif "a" <= letter <= "z" or "0" <= letter <= "9":
            key += letter
    if not key:
        # The name in one form, however it was composed, and each letter by itself: Python writes the last sigma of a word
        # in another way than the others. Shared/packstore/testdata/app-keys.json has examples for every platform.
        small = "".join(letter.lower() for letter in unicodedata.normalize("NFC", name))
        units = small.encode("utf-16-be", "surrogatepass").hex()
        key = "".join("u" + units[at:at + 4] for at in range(0, len(units), 4) if units[at:at + 4] >= "0080")[:40]
    if "0" <= key[:1] <= "9":
        key = "app" + key
    return key if CUSTOM_KEY.fullmatch(key) else None


def beyond_key(key):
    """Whether a key can be that of an app beyond ArtCraft's, added here or not: one of custom_key's form that no
    ArtCraft app has in lower case. A pack keeps its art for such an app under that key."""
    return (isinstance(key, str) and CUSTOM_KEY.fullmatch(key) is not None and
            key not in {name.replace(" ", "").lower() for name in _OWN})


def _numbered(letters, number):
    """The key of another added app whose name gives the same letters: they and also2, also3…, 40 characters at most."""
    tail = f"also{number}"
    return letters[:40 - len(tail)] + tail


def free_key(letters, taken):
    """The key of a newly added app: the letters of its name (custom_key) or, while another app has those, a key of its
    own. Packs have no artwork for such a key, as what they name by the letters is the other app's."""
    key, number = letters, 2
    while key in taken:
        key, number = _numbered(letters, number), number + 1
    return key


def key_fits(key, name):
    """Whether a key is one that an app of this name can have been given (free_key)."""
    letters, number = custom_key(name), re.fullmatch(r".*also([2-9]|[1-9][0-9])", key)
    return letters is not None and (key == letters or number is not None and key == _numbered(letters, int(number[1])))


def same_name(name, other):
    """Whether two names a menu shows are the same, capital letters aside."""
    return name.casefold() == other.casefold()


# What Flatpak puts into a menu entry's command around the files to open, which it then passes on to the app.
FORWARDING = ("--file-forwarding", "@@", "@@u")
# Where the commands of snaps are, each a link to the one snap program.
SNAP_COMMAND = re.compile(r"/(?:snap|var/lib/snapd/snap)/bin/")


def command_of(line):
    """What a menu entry's command line starts: (the program, each of its options), or None when that can't be told. Two
    lines that start the same thing give the same, however they are written. Field codes such as %F, which stand for the
    files to open, don't count, nor what Flatpak puts around them, and the program has its full path. A program that is a
    link keeps its own name: the command of every snap is a link to the same program."""
    try:
        ok, words = GLib.shell_parse_argv(line or "")
    except (GLib.Error, TypeError, UnicodeError):
        return None
    words = [word.replace("%%", "%") for word in words or () if not FIELD_CODE.fullmatch(word)]
    if not ok or not words:
        return None
    program = words[0] if "/" in words[0] else shutil.which(words[0]) or words[0]
    if "/" in program:
        program = os.path.join(os.path.realpath(os.path.dirname(program)), os.path.basename(program))
    flatpak = os.path.basename(program) == "flatpak"
    return program, *(word for word in words[1:] if not (flatpak and word in FORWARDING))


def started(command):
    """(the program a command starts, its options), past env and what that sets for it, as in the entries of some snaps."""
    words, at = command or ("",), 0
    if os.path.basename(words[0]) == "env":
        at = next((index for index, word in enumerate(words) if index and not word.startswith("-") and "=" not in word), 0)
    return words[at], words[at + 1:]


def packaging(command):
    """How the program a command starts is packaged, where the command tells: Flatpak, snap or AppImage, else ''."""
    program, options = started(command)
    name = os.path.basename(program)
    if name == "flatpak" and "run" in options:
        return "Flatpak"
    if SNAP_COMMAND.match(program) or name == "snap" and "run" in options:
        return "snap"
    return "AppImage" if name.lower().endswith(".appimage") else ""


def _place(command, file):
    """What a command starts, in words: a Flatpak's app, any other's program and options, or, without a command, the menu
    entry's file."""
    program, options = started(command)
    if packaging(command) == "Flatpak":
        app = next((word for word in options[options.index("run") + 1:] if not word.startswith("-")), None)
        if app:
            return app
    return " ".join([short_path(program), *options]) if program else short_path(file)


def described(command, file):
    """Where a program is and how it is packaged, for a list that shows more than one of a name."""
    return ", ".join(filter(None, (packaging(command), _place(command, file))))


def told_apart(programs):
    """[(packaging, place)] for programs of one name, each given by its command and its menu entry's file. The packaging
    goes into the name, as in Discord (Flatpak). The place tells those that have the same packaging, or none, from each
    other: the program's folder, else its path, else all that is started, else the entry's file, the first of these that
    differs for each. It is '' for one that has no other like it."""
    ways = (lambda command, file: short_path(os.path.dirname(started(command)[0]) or file),
            lambda command, file: short_path(started(command)[0] or file), _place, lambda command, file: short_path(file))
    kinds, found = [packaging(command) for command, _ in programs], []
    for kind, program in zip(kinds, programs):
        alike = [other for one, other in zip(kinds, programs) if one == kind]
        way = next((way for way in ways if len({way(*other) for other in alike}) == len(alike)), ways[-1])
        found.append((kind, way(*program) if len(alike) > 1 else ""))
    return found


def _savable(text):
    """Whether a text can be saved: a path can hold bytes that are no UTF-8."""
    try:
        text.encode()
    except UnicodeEncodeError:
        return False
    return True


def saved_records(apps):
    """Added apps as the settings hold them (addedApps)."""
    def lines(commands):
        return [list(command) for command in commands if all(map(_savable, command))]
    return [dict(key=app.key, name=app.name, ids=[appid for appid in app.ids if _savable(appid)],
                 commands=lines(app.commands), **({"ask": True} if app.ask else {}),
                 **({"others": lines(app.others)} if app.others else {})) for app in apps]


def added_records(saved):
    """The added apps in what the settings hold under addedApps. What is no record there is left out: the app of that name
    is then found again by the name (settled)."""
    def lines(commands):
        return isinstance(commands, list) and all(command and _names(command) for command in commands)
    return [Added(one["key"], one["name"], tuple(one["ids"]), tuple(map(tuple, one["commands"])), one.get("ask") is True,
                  tuple(map(tuple, one.get("others", []))))
            for one in (saved if isinstance(saved, list) else ())
            if isinstance(one, dict) and isinstance(one.get("name"), str) and isinstance(one.get("key"), str) and
            CUSTOM_KEY.fullmatch(one["key"]) and _names(one.get("ids")) and
            lines(one.get("commands")) and lines(one.get("others", []))]


def _assigned(names, records):
    """[(name, its app)] for the names of the added apps as the settings hold them, in their order. An app has the key its
    record has, and a new one the first that is free. None stands for a name that is no app's: one that has no key, one whose
    letters are an ArtCraft app's, one that repeats the name of an open app, and any past the 500th."""
    own, left, pairs = {name.replace(" ", "").lower() for name in _OWN}, list(records), []
    for name in names:
        record = next((one for one in left if one.name == name), None)
        if record is not None:
            left.remove(record)
        pairs.append((name, record))
    reserved, apps, found = {record.key for _, record in pairs if record is not None}, {}, []
    for name, app in pairs:
        letters = custom_key(name)
        if letters is None or letters in own or len(apps) >= MORE_CUSTOM:
            app = None
        elif app is not None and (app.key in own or app.key in apps):
            app = replace(app, key=free_key(letters, own | reserved | set(apps)))
        elif app is None and not any(not other.ids and same_name(other.name, name) for other in apps.values()):
            app = Added(free_key(letters, own | reserved | set(apps)), name)
        if app is not None:
            apps[app.key] = app
        found.append((name, app))
    return found


def _join():
    """Sets CRAFT and APP_NAMES from ArtCraft's apps and the added ones, and CUSTOM with these. All three change in place,
    since every module that imported them holds them, and only where something changed, since checks on the worker thread
    read them. Added apps of one name are told apart in APP_NAMES."""
    global _APPS
    own = {name.replace(" ", ""): name for name in _OWN}
    apps = {app.key: app for _, app in _assigned(_ADDED, _RECORDS) if app is not None}
    titles = {}
    for app in apps.values():
        alike = [other for other in apps.values() if same_name(other.name, app.name)]
        kind, place = told_apart([((*other.commands, None)[0], (*other.ids, "")[0]) for other in alike])[alike.index(app)]
        titles[app.key] = app.name + (f" ({', '.join(filter(None, (kind, place)))})" if len(alike) > 1 and (kind or place) else "")
    added = {key: app.name for key, app in apps.items()}
    if list(CUSTOM.items()) != list(added.items()):
        CUSTOM.clear()
        CUSTOM.update(added)
    CRAFT[:] = [*own, *added]
    if APP_NAMES != {**own, **titles}:
        APP_NAMES.clear()
        APP_NAMES.update({**own, **titles})
    # Whoever looks through the apps beside the window tells by it whether they are still the same (BetterIcon.read).
    if list(apps.items()) != list(_APPS.items()):
        _APPS = apps


def use_custom(names=(), records=()):
    """Sets the apps the user added beyond ArtCraft's, by the names they were added under and what is remembered of them
    (Added): none while icons beyond ArtCraft are off. Returns whether the apps changed, or the names they are shown by:
    the pack list has both."""
    before = list(CUSTOM.items()), dict(APP_NAMES)
    _ADDED[:] = [name for name in names if isinstance(name, str)]
    _RECORDS[:] = records
    _join()
    return (list(CUSTOM.items()), dict(APP_NAMES)) != before


def added_apps():
    """The added apps in use, {key: Added}."""
    return _APPS


def without_app(key):
    """(the names, the apps) that stay when an added app leaves: that app alone goes, also where another has its name."""
    pairs = _assigned(_ADDED, _RECORDS)
    gone = next((app for _, app in pairs if app is not None and app.key == key), None)

    def stays(name, app):
        # A name that only repeats the app's goes with it.
        return app is not gone if app is not None else gone is None or not same_name(name, gone.name)
    pairs = [pair for pair in pairs if stays(*pair)]
    return [name for name, _ in pairs], [app for _, app in pairs if app is not None]


def told_names():
    """The names of the added apps the catalog helper is told, one per line. It finds each app's key by the name, so one
    whose key is another is left out: the artwork its letters name in a pack is another app's. The helper takes a name as it
    is composed."""
    return "\n".join(name if re.search("[A-Za-z0-9]", name) else unicodedata.normalize("NFC", name)
                     for key, name in list(CUSTOM.items()) if custom_key(name) == key)


def use_apps(extra=()):
    """Sets the apps: the built-in ones, then each further name, as ArtCraft Launcher's catalog names them. A name of the
    wrong form, one without "Craft", one with an excluded word and one that is already an app, ignoring case and
    spaces, is left out, as is any name past the 64th. The apps the user added stay, behind them."""
    names = list(BUILTIN)
    seen = {name.replace(" ", "").lower() for name in names}
    for name in extra:
        if (len(names) >= len(BUILTIN) + MORE_APPS or not isinstance(name, str) or len(name) > 40 or
                not APP_NAME.fullmatch(name) or "Craft" not in name or EXCLUDED.search(name) or
                name.replace(" ", "").lower() in seen):
            continue
        seen.add(name.replace(" ", "").lower())
        names.append(name)
    _OWN[:] = names
    EXTRA_APPS[:] = names[len(BUILTIN):]
    _join()


use_apps()


def use_ids(*lists):
    """Sets APP_IDS from lists of apps, the first list's entry for an ID first."""
    APP_IDS.clear()
    for entries in lists:
        for entry in entries:
            if isinstance(entry.get("Id"), str) and DEV_ID.fullmatch(entry["Id"]):
                APP_IDS.setdefault(entry["Id"], entry)


def published_folder(data):
    """Where the catalog helper keeps main's lists of apps and file types: its state folder (Packs.cache), published.
    The helper fetches them at a refresh and at the update check; the Windows app keeps the same files."""
    return Path(data) / "pack-cache" / "published"


def use_known_apps(data):
    """Sets the apps beyond BetterIcon's own: those of ArtCraft Launcher's catalog on this computer, then those of
    main's list as the catalog helper last kept it, which is how a new ArtCraft app arrives without a new BetterIcon.
    Returns whether they changed."""
    published = app_entries(published_folder(data) / "ArtCraftApps.json")
    before = list(EXTRA_APPS)
    use_apps(artcraft_apps() + [entry["Name"] for entry in published])
    use_ids(OWN_APPS, published)
    return EXTRA_APPS != before


# What a published file type must be to be taken (further_formats): a name of the right form, and file classes of an
# ArtCraft app's own, which all carry "craft" in their name. File types a system runs, installs or follows when one is
# opened are never taken: a pack's art on such a file would make it look like a document. Every app has the same rules.
FILE_TYPE = re.compile(r"\.[a-z0-9][a-z0-9_+-]{0,23}")
CLASS_NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]{0,79}")
BLOCKED_TYPES = frozenset((
    ".exe .com .scr .pif .cpl .msi .msp .msc .bat .cmd .ps1 .psm1 .psd1 .vbs .vbe .js .jse .wsf .wsh .hta .reg .inf .lnk .url "
    ".appref-ms .application .gadget .jar .dll .sys .ocx .drv .efi .appx .appxbundle .msix .msixbundle .app .command .tool "
    ".pkg .mpkg .dmg .workflow .scpt .scptd .applescript .terminal .kext .plugin .prefpane .webloc .inetloc .fileloc .sh "
    ".bash .zsh .csh .ksh .fish .desktop .run .appimage .flatpakref .flatpakrepo .snap .deb .rpm .service .py .pyw .pl .rb"
).split())
MORE_FORMATS = 256


def further_formats(own, entries):
    """{key: format} of a published list's file types that BetterIcon takes, in its order, up to 256: a file type it
    does not list yet and that no system runs, for an app it knows, with file classes of an ArtCraft app's own and a
    fallback it already lists. An entry for a listed file type is ignored whole, so nothing of BetterIcon's own changes."""
    seen = {key.lower() for key in own} | {alias.lower() for f in own.values() for alias in (f.get("Aliases") or [])}

    def allowed(key):
        return isinstance(key, str) and FILE_TYPE.fullmatch(key) is not None and key not in BLOCKED_TYPES and key not in seen

    def owned(name):
        return isinstance(name, str) and CLASS_NAME.fullmatch(name) is not None and "craft" in name.lower()

    taken = {}
    for f in entries:
        if len(taken) >= MORE_FORMATS:
            break
        key, app, fallback = f.get("Key"), f.get("Application"), f.get("Fallback")
        ids, aliases, shared = f.get("ProgIds") or [], f.get("Aliases") or [], f.get("Shared") or {}
        # A published file type is for one of ArtCraft's apps, never for an app the user added.
        if (not allowed(key) or app not in CRAFT or app in CUSTOM or not isinstance(ids, list) or not isinstance(aliases, list) or
                not isinstance(shared, dict) or len(ids) > 16 or len(aliases) > 16 or len(shared) > 16):
            continue
        if not all(map(owned, ids)) or not all(owned(name) and owner in CRAFT and owner not in CUSTOM
                                               for name, owner in shared.items()):
            continue
        if fallback is not None and (not isinstance(fallback, str) or fallback.lower() not in seen):
            continue
        if len(set(map(str, aliases))) != len(aliases) or key in aliases or not all(map(allowed, aliases)):
            continue
        seen.add(key)
        seen.update(aliases)
        taken[key] = {"Key": key, "Application": app, "Native": f.get("Native") is True, "Fallback": fallback,
                      "Aliases": list(aliases), "ProgIds": list(ids), "Shared": dict(shared)}
    return taken


def spelling(craft, between=r"[\s_-]*"):
    """The pattern of an app's name as artists and menu entries write it: its words, with any spaces, underscores or
    hyphens between them, as in ArtCraft_Launcher."""
    return between.join(map(re.escape, APP_NAMES.get(craft, craft).split()))


def canonical(name):
    """The key of the ArtCraft app a name names, or None. When two apps' names match, as a name of one word would within
    a longer one, the longer name wins. An app the user added is never found this way: it goes by what tells it
    (added_app), and the artwork in a pack's own folder is for ArtCraft's apps alone."""
    best = None
    for craft in list(CRAFT):
        if craft in CUSTOM:
            continue
        if (best is None or len(craft) > len(best)) and re.fullmatch(spelling(craft) + r"(?:[\s_.-].*)?", name, re.I):
            best = craft
    return best


def shared_id(root):
    """What the desktop ids of the entries in an added folder outside the home folder start with, before the file's name.
    Such a folder has none of its own, and BetterIcon's copies in the applications folder need them."""
    return "bettericon-" + digest(os.fsencode(root))[:12] + "-"


def entry_info(appid):
    """What GIO reads of the menu entry of a desktop id, or None once the entry is gone, or the program it starts."""
    if os.path.isabs(appid):
        paths = [Path(appid)]
    else:
        folders = [Path(root) / "applications" for root in (GLib.get_user_data_dir(), *GLib.get_system_data_dirs())]
        paths = [folder / appid for folder in folders]
        paths += [Path(root) / appid.removeprefix(shared_id(root)) for root in _LOOKED if appid.startswith(shared_id(root))]
        if "-" in appid and not any(path.is_file() for path in paths):
            # A - in an id can stand for a subfolder.
            paths = [path for folder in folders if folder.is_dir() for path in folder.rglob("*.desktop")
                     if "-".join(path.relative_to(folder).parts) == appid]
    for path in paths:
        try:
            info = Gio.DesktopAppInfo.new_from_filename(str(path)) if path.is_file() else None
        except (TypeError, GLib.Error):
            # As in shown_entries: its program is gone.
            continue
        if info:
            return info
    return None


def there(appid):
    """Whether the menu entry of a desktop id is still there, with the program it starts."""
    return entry_info(appid) is not None


def added_app(appid, name, line, apps=None):
    """The key of the added app a menu entry belongs to, or None, by the entry's desktop id, the name a menu shows for it and
    its command line. It is the app that has the id. Else it is one of exactly that name, capital letters aside: one that
    runs the same command, as a copy on the Desktop does, also when an update has just rewritten both; one that is open
    (Added); or one none of whose entries is there any more, as after an update that gave the entry another id, unless the
    user did not choose this program."""
    apps = _APPS if apps is None else apps
    for app in apps.values():
        if appid in app.ids:
            return app.key
    alike = [app for app in apps.values() if same_name(app.name, name or "")]
    command = command_of(line) if alike else None

    def runs_now(app):
        return [command_of(info.get_commandline()) for info in map(entry_info, app.ids) if info is not None]
    for fits in (lambda app: command is not None and (command in app.commands or command in runs_now(app)), lambda app: not app.ids,
                 lambda app: command not in app.others and not any(map(there, app.ids))):
        for app in alike:
            if fits(app):
                return app.key
    return None


def owner(appid, name, line):
    """The key of the app a menu entry belongs to, or None: the added app it is of, and else the ArtCraft app its name starts
    with. So "PhotoCraft with Roodini", once it is added, is an app of its own and no longer PhotoCraft."""
    return added_app(appid, name, line) or canonical(name)


# ArtCraft Launcher keeps its signed catalog of ArtCraft's apps in its cache folder, as JSON that holds the catalog's
# TOML text. BetterIcon reads only the apps' names from it. A file larger than this is not the launcher's.
ARTCRAFT_LIMIT = 8 * 1024 * 1024


def artcraft_catalog():
    """Where ArtCraft Launcher keeps its catalog of apps."""
    return Path(GLib.get_user_cache_dir()) / "artcraft-launcher" / "launcher-catalog.json"


def catalog_app_names(text):
    """The name of each app in the catalog's TOML, in its order: the name key of each [[apps]] table, a plain string.
    Keys of the app's own tables, such as [apps.releases.stable], are not the app's."""
    names, current, inside = [], None, False
    for line in text.splitlines()[:200000]:
        line = line.strip()
        if line.startswith("["):
            if current:
                names.append(current)
            current, inside = None, line == "[[apps]]"
            continue
        match = re.fullmatch(r'name\s*=\s*"([^"\\]*)"\s*(?:#.*)?', line) if inside else None
        if match and current is None:
            current = match.group(1)
    if current:
        names.append(current)
    return names


def artcraft_apps(path=None):
    """The names of the apps in ArtCraft Launcher's catalog, or [] when there is none. It is another program's file: it
    is opened without following a link or waiting on a pipe, and read no further than its limit, and whatever goes
    wrong with it gives no names. use_apps checks each name."""
    try:
        fd = os.open(path or artcraft_catalog(), os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK | os.O_CLOEXEC)
        with os.fdopen(fd, "rb") as file:
            status = os.fstat(file.fileno())
            if not stat.S_ISREG(status.st_mode) or status.st_size > ARTCRAFT_LIMIT:
                return []
            data = file.read(ARTCRAFT_LIMIT + 1)
        if len(data) > ARTCRAFT_LIMIT:
            return []
        text = json.loads(data.decode("utf-8")).get("catalog")
        return catalog_app_names(text) if isinstance(text, str) else []
    except FileNotFoundError:
        return []
    except Exception as exc:  # noqa: BLE001 - another program's file never stops BetterIcon's own apps from showing
        log("ArtCraft Launcher's catalog:", reason(exc))
        return []


def tab_size(prefs, tab):
    low = MINIMUM[tab]
    size = prefs.get("sizes", {}).get(tab, (900, 818))
    if not isinstance(size, (list, tuple)) or len(size) != 2 or any(type(x) is not int or x <= 0 for x in size):
        size = (900, 818)
    return tuple(max(x, y) for x, y in zip(size, low))


def larger(prefs):
    w, h = tab_size(prefs, "launcher")
    mw, mh = tab_size(prefs, "manage")
    return "manage" if mw * mh > w * h else "launcher"


def frame_at(prefs, tab, divider, work):
    x, y, w, h = work
    sizes = [tab_size(prefs, t) for t in MINIMUM]
    wide, high = min(w, max(s[0] for s in sizes)), min(h, max(s[1] for s in sizes))
    cw, ch = tab_size(prefs, tab)
    cw, ch = min(cw, w), min(ch, h)
    middle = max(x + wide // 2, min(divider[0], x + w - (wide - wide // 2)))
    top = max(y, min(divider[1], y + h - high))
    return middle - cw // 2, top, cw, ch


@dataclass
class Entry:
    id: str
    name: str
    craft: str
    file: Path
    target: Path
    info: object
    # Found in an applications folder of the data folders, where installs put entries, rather than on the Desktop or in
    # a folder added in Settings.
    standard: bool = True
    # The entry of a developer build: a nightly package, which names its entry ai.storyteller.<app>.nightly.desktop.
    dev: bool = False
    # What it starts (command_of).
    command: object = None


class Catalog:
    def __init__(self):
        self.data = Path(GLib.get_user_data_dir()) / "bettericon"
        self.config = Path(GLib.get_user_config_dir()) / "bettericon" / "preferences.json"
        self.apps_dir = Path(GLib.get_user_data_dir()) / "applications"
        # Where a preferences file that couldn't be read is now, until the app has told the user.
        self.damaged = None
        # Whether it is still in its own place, because it couldn't be renamed either. What it names then stays unknown for
        # this whole run, whatever becomes of the file.
        self.unknown = False
        try:
            self.prefs = {**DEFAULTS, **self._saved()}
        except OSError:
            # It couldn't be renamed either. It stays, and so nothing is saved until it can be.
            self.prefs, self.damaged, self.unknown = dict(DEFAULTS), self.config, True
        self.prefs["sizes"] = dict(self.prefs["sizes"])
        if self.damaged is not None:
            self.prefs["checkForUpdates"] = False
        self.entries = {}

    def _saved(self):
        """What the preferences file holds. One that can't be read never stops BetterIcon: it is set aside, and what is in
        use goes on, at a start the new preferences."""
        try:
            return read_preferences(self.config)
        except (OSError, ValueError, RecursionError) as exc:
            log("BetterIcon: the preferences can't be read:", reason(exc))
            self.damaged = set_aside(self.config)
            return {}

    def lost(self):
        """Whether there are preferences besides the ones in use: those that couldn't be read at the start of this run, and
        any set aside. What they name is not known."""
        return self.unknown or bool(asides(self.config))

    def applied_at_start(self):
        """The pack the Launcher shows when no applied pack is saved.

        Earlier versions showed the chosen pack in the Launcher, so an upgraded installation keeps that look.
        A new installation has applied nothing and starts from the original icons. So does one whose preferences were
        lost: no pack counts as applied then, and BetterIcon gives none to an app by itself.
        """
        return self.prefs["selected"] if self.config.is_file() and self.damaged is None else DEFAULT_ID

    def new_installation(self, installed=None):
        """Whether no BetterIcon was ever set up in this account, asked before a start saves anything: no preferences, no
        data folder (personal packs, downloaded packs, backups and applied icons) and no earlier installation. Versions
        before 1.28.0 saved preferences only once something changed, so the installer leaves 'upgraded' in its folder
        when it replaces an earlier installation, which it removes."""
        installed = installed or Path(GLib.get_user_data_dir()) / "bettericon-desktop"
        return not any(os.path.lexists(path) for path in (self.config, self.config.parent, self.data,
                                                           installed / "upgraded"))

    def update(self, **changes):
        """What the main thread saves. Without changes it only takes in what another thread has saved (save)."""
        with locked(self.config):
            updated = {**self.prefs, **self._saved(), **changes}
            if changes:
                save_json(self.config, updated)
        self.prefs = updated

    def save(self, change):
        """What another thread saves: change(the preferences as they are saved now) gives it. prefs are the main thread's alone. Each reads
        the file and writes it under its lock, with its own changes on top, so neither loses what the other has saved."""
        with locked(self.config):
            saved = {**self.prefs, **self._saved()}
            changes = change(saved)
            if changes:
                save_json(self.config, {**saved, **changes})

    def discover(self):
        self.entries = discover(self.apps_dir, self.prefs["folders"])


def extra_folders(folders=()):
    """The folders discover looks in besides the applications folders, each once: the Desktop folder and the folders
    added in Settings."""
    desktop = GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_DESKTOP)
    extra = ([desktop] if desktop else []) + [folder for folder in folders if isinstance(folder, str)]
    return [root for root in dict.fromkeys(extra) if root]


def shown_entries(apps_dir, folders=()):
    """(desktop id, file, info, whether in an applications folder, whether the user's own) of every desktop entry that a
    menu shows: those of the user's applications folder, of the system data folders, of the Desktop folder and of the
    folders added in Settings, the first of each id."""
    global _LOOKED
    seen, _LOOKED = set(), tuple(extra_folders(folders))
    roots = [(apps_dir, True)]
    roots += [(Path(root) / "applications", True) for root in GLib.get_system_data_dirs()]
    roots += [(Path(root), False) for root in _LOOKED]
    for root, standard in roots:
        if not root.is_dir():
            continue
        personal = root == apps_dir or (not standard and root.resolve().is_relative_to(Path.home().resolve()))
        paths = root.rglob("*.desktop") if standard else root.glob("*.desktop")
        for path in sorted(paths):
            if standard:
                appid = "-".join(path.relative_to(root).parts)
            elif personal:
                appid = str(path)
            else:
                # Non-XDG shared folders need a unique desktop ID for the per-user override.
                appid = shared_id(root) + path.name
            if appid in seen:
                continue
            seen.add(appid)
            if not path.is_file():
                continue
            try:
                info = Gio.DesktopAppInfo.new_from_filename(str(path))
            except (TypeError, GLib.Error):
                # Gio rejects entries for missing executables and malformed desktop files.
                continue
            if not info or info.get_is_hidden() or not info.should_show():
                continue
            yield appid, path, info, standard, personal


def discover(apps_dir, folders=()):
    """{desktop id: Entry} of the installed apps BetterIcon changes, ArtCraft's and those the user added: the entries of
    the user's applications folder, of the system data folders, of the Desktop folder and of the folders added in
    Settings. It uses no Gtk and no state of the app, so a check on the worker thread can look for itself."""
    entries = {}
    for appid, path, info, standard, personal in shown_entries(apps_dir, folders):
        name, line = info.get_display_name(), info.get_commandline()
        craft = owner(appid, name, line) or canonical(path.stem.rsplit(".", 1)[-1])
        if not craft:
            continue
        target = path if personal else apps_dir / appid
        entries[appid] = Entry(appid, name, craft, path, target, info, standard, dev=nightly_entry(path.name),
                               command=command_of(line))
    # ArtCraft Launcher leads the grid. The other apps follow by name.
    return dict(sorted(entries.items(), key=lambda pair: (pair[1].craft != LEAD, pair[1].name.casefold())))


@dataclass
class Program:
    """A program a menu offers under a name: what an added app is. It stands for every menu entry of that name that runs the
    same command, such as an entry and its copy on the Desktop."""
    name: str
    command: object
    info: object
    file: Path
    # The desktop ids of the entries that tell the program. A copy on the Desktop is known by its name and its command: its
    # id is a path, where another launcher can be put.
    ids: list
    # The added app the entries belong to, by its key, or None.
    added: object = None
    # Where the program is, when others have the same name, and what those run.
    where: str = ""
    others: tuple = ()


def programs(rows):
    """[Program] of menu entries, by name. rows: (desktop id, name, command, info, file, whether in an applications folder,
    the added app it belongs to) of each entry."""
    found, ids = {}, {}
    for appid, name, command, info, file, standard, added in rows:
        # An entry whose command can't be told stands for itself.
        key = name.casefold(), command or appid
        one = found.setdefault(key, Program(name, command, info, file, []))
        one.added = one.added or added
        ids.setdefault(key, {})[appid] = standard
    for key, one in found.items():
        one.ids = [appid for appid, standard in ids[key].items() if standard] or list(ids[key])
        beside = [other for name, other in found.items() if name[0] == key[0] and other is not one]
        if beside:
            one.where = described(one.command, one.file)
            one.others = tuple(other.command for other in beside if other.command)
    return sorted(found.values(), key=lambda one: (one.name.casefold(), one.name, one.where))


def _shown(apps_dir, folders):
    """What programs takes, of every menu entry."""
    rows = []
    for appid, path, info, standard, _ in shown_entries(apps_dir, folders):
        name, line = info.get_display_name() or "", info.get_commandline()
        rows.append((appid, name, command_of(line), info, path, standard, added_app(appid, name, line)))
    return rows


def _offered(apps_dir, folders):
    """The programs a menu shows (programs). BetterIcon itself, uninstallers, Setup and Help are left out, as among
    ArtCraft's own, but not one that the user has added by its program file."""
    return programs([row for row in _shown(apps_dir, folders)
                     if row[1] and (row[6] is not None or not EXCLUDED.search(row[1])) and row[4].name != OWN_ENTRY])


def other_apps(apps_dir, folders=(), added=False):
    """The programs that can be added as apps, by name: those a menu shows under a name that could be an added app's and that
    are none of BetterIcon's yet. An entry named for an ArtCraft app with more words, such as "PhotoCraft with Roodini", is
    among them: added, it is an app of its own. added: after them also the apps that are, each once, by the name it has as
    an app, but none whose program is gone."""
    own, mine = {name.replace(" ", "").lower() for name in _OWN}, {}
    here = _offered(apps_dir, folders)
    for one in here if added else ():
        if one.added is not None:
            mine.setdefault(one.added, replace(one, name=_APPS[one.added].name))
    return [one for one in here if one.added is None and custom_key(one.name) is not None and custom_key(one.name) not in own] + [
        *mine.values()]


def _latest(now, before):
    """What is remembered of an added app: what is there now, and of what was before as much as there is room for."""
    return tuple(dict.fromkeys((*now, *before)))[:max(MORE_COMMANDS, len(now))]


def respelled(app, rows):
    """The programs of an app that an earlier version saved by its name alone, when its menu entry spells that name otherwise
    since, as Logi Options for Logi Options+: those with its letters, which are what that version knew it by. [] unless
    they all start one thing, and that is no other app's."""
    taken = {command for other in _APPS.values() for command in other.commands}
    found = programs([row for row in rows if row[-1] is None and row[2] not in taken and custom_key(row[1]) == custom_key(app.name)
                      and not EXCLUDED.search(row[1])])
    return found if len(found) == 1 or found and found[0].command and len({one.command for one in found}) == 1 else []


def settled(apps_dir, folders=()):
    """The added apps as the settings should remember them now, by the menu entries that are there, or None when they do
    already. While an app has its entries, it is known by the command they run since an update too, as a copy made later is,
    and the other programs of its name are remembered as ones that the user did not choose: none of them takes its place
    once it is gone. An app that an earlier version saved by its name alone, and one whose entries are others since an
    update, is given the programs that go by its name now (added_app, followed). One: it is that one. Several: it keeps them,
    and the user is asked which are meant before the next icon is chosen on its tile. None: what has its letters may be it
    (respelled), and else it stays as it is."""
    rows, apps = _shown(apps_dir, folders) if _APPS else [], []
    for key, app in _APPS.items():
        mine = [row for row in rows if row[-1] == key]
        if any(map(there, app.ids)):
            now = {command: None for appid, _, command, *_ in mine if appid in app.ids and command}
            others = {command: None for _, name, command, *_, added in rows if added != key and command and same_name(name, app.name)}
            if not set(now) <= set(app.commands) or not set(others) <= set(app.others):
                app = replace(app, commands=_latest(now, app.commands), others=_latest(others, app.others))
        elif mine:
            app = followed(app, programs(mine))
        elif not app.ids and (found := respelled(app, rows)):
            app = with_programs(app, found)
            rows = [row for row in rows if row[2] not in app.commands]
        apps.append(app)
    return apps if apps != list(_APPS.values()) else None


def entry_rows(entries):
    """What programs takes, of entries that discover found."""
    return [(entry.id, entry.name, entry.command, entry.info, entry.file, entry.standard, entry.craft) for entry in entries]


def with_programs(app, found, ask=False):
    """An added app that is these programs, and none of the others of their name."""
    commands = tuple(dict.fromkeys(one.command for one in found if one.command))
    others = dict.fromkeys((*app.others, *(command for one in found for command in one.others)))
    return replace(app, ids=tuple(appid for one in found for appid in one.ids), commands=commands, ask=ask,
                   others=tuple(command for command in others if command not in commands))


def followed(app, found):
    """An added app that is these programs now, since none of its own is there any more. What it was stays known behind them: it can
    come back, as with a drive that was away. The user is asked then which are meant, as where several take its place."""
    new = with_programs(app, found, len(found) > 1 or bool(app.ids))
    return replace(new, ids=_latest(new.ids, app.ids), commands=_latest(new.commands, app.commands))


# An app added by its program file, when no menu entry runs that program, gets a menu entry that BetterIcon writes in the
# user's applications folder, under this name and with this key in it. Removing the app removes that entry, and only an
# entry with the key: BetterIcon never deletes an entry it did not write.
ADDED_ENTRY, ADDED_MARK = "bettericon-added-{0}.desktop", "X-BetterIcon-Added"
# What a program file's name may end in besides its name, left out of the app's name.
PROGRAM_SUFFIX = re.compile(r"\.(?:appimage|sh|run|bin|py|x86_64)$", re.I)
FIELD_CODE = re.compile(r"%[fFuUdDnNickvm]")


def program_name(program):
    """The name an app added by its program file has: the file's name without an ending such as .AppImage."""
    return PROGRAM_SUFFIX.sub("", Path(program).name).strip()


def is_program(program):
    """Whether a file is a program that can be started: a file, not a desktop entry, that may be run."""
    path = Path(program)
    return path.suffix.lower() != ".desktop" and path.is_file() and os.access(path, os.X_OK)


def exec_line(program):
    """An Exec= value that runs this program file and nothing else, quoted as the Desktop Entry spec asks: in double
    quotes, with ", `, $ and \\ escaped, and % doubled."""
    text = str(program)
    for letter in '\\"`$':
        text = text.replace(letter, "\\" + letter)
    return '"' + text.replace("%", "%%") + '"'


def entry_program(info):
    """The program file a menu entry runs, as a full path, when it runs one with no arguments besides field codes such
    as %F; else None."""
    try:
        ok, argv = GLib.shell_parse_argv(info.get_commandline() or "")
    except (GLib.Error, TypeError):
        return None
    argv = [arg.replace("%%", "%") for arg in (argv or []) if not FIELD_CODE.fullmatch(arg)]
    if not ok or len(argv) != 1:
        return None
    found = argv[0] if "/" in argv[0] else shutil.which(argv[0])
    return os.path.realpath(found) if found else None


def program_entries(apps_dir, program, folders=()):
    """The programs a menu shows whose entries run this program file and nothing else, by name, those among them that are
    apps of BetterIcon's already."""
    wanted, command = os.path.realpath(program), command_of(exec_line(program))
    # The command of every snap is a link to the same program, which tells nothing.
    return [one for one in _offered(apps_dir, folders)
            if one.command == command or packaging(command) != "snap" and entry_program(one.info) == wanted]


def made_entry(apps_dir, key):
    """The menu entry BetterIcon wrote for the added app of this key, or None: the file of its name that has
    BetterIcon's key, for an app that can have that key."""
    path = Path(apps_dir) / ADDED_ENTRY.format(key)
    try:
        info = GLib.KeyFile()
        info.load_from_file(str(path), GLib.KeyFileFlags.NONE)
        mine = info.get_boolean("Desktop Entry", ADDED_MARK) and key_fits(key, info.get_string("Desktop Entry", "Name"))
    except (GLib.Error, OSError):
        return None
    return path if mine else None


def write_entry(apps_dir, name, program, key):
    """Write the menu entry of an app added by its program file, for the key the app is given, and return the program the
    menu then offers (Program). Its icon is the generic one of a program until the user chooses another. Raises
    FileExistsError when a file of its name is there that BetterIcon did not write or that is another app's, OSError when it
    can't be written, and ValueError when the menu can't use it: then nothing is left behind."""
    path = Path(apps_dir) / ADDED_ENTRY.format(key)
    if os.path.lexists(path) and (made_entry(apps_dir, key) is None or added_app(path.name, None, None) not in (None, key)):
        raise FileExistsError(path)
    group, entry = "Desktop Entry", GLib.KeyFile()
    entry.set_string(group, "Type", "Application")
    entry.set_string(group, "Name", name)
    entry.set_string(group, "Exec", exec_line(program))
    entry.set_string(group, "Icon", "application-x-executable")
    entry.set_boolean(group, "Terminal", False)
    entry.set_boolean(group, ADDED_MARK, True)
    data = entry.to_data()[0]
    atomic(path, data.encode(), 0o644)
    try:
        info = Gio.DesktopAppInfo.new_from_filename(str(path))
    except (TypeError, GLib.Error):
        info = None
    if not info or entry_program(info) != os.path.realpath(program):
        path.unlink(missing_ok=True)
        raise ValueError(path)
    return Program(name, command_of(info.get_commandline()), info, path, [path.name])


def launch_entries(entries):
    """The entries the Launcher shows: one per app and launch. Entries with the same name that start the same thing
    (command_of), such as an app's menu entry and a copy of it on the Desktop, share one tile, and the applications
    folder's entry is the tile. A differently named entry, or one that runs another command, keeps its own. Apply and
    Restore still work on every entry. The order is kept."""
    best = {}
    for index, entry in enumerate(entries):
        # An entry whose command is unknown keeps its own tile.
        key = (entry.craft, entry.name.strip().casefold(), entry.command) if entry.command else ("", "", str(entry.file))
        held = best.get(key)
        if held is None or (entry.standard and not entries[held].standard):
            best[key] = index
    kept = set(best.values())
    return [entry for index, entry in enumerate(entries) if index in kept]


# ---- Developer builds ------------------------------------------------------------------------------------------------
# ArtCraft Launcher installs developer builds (nightly versions) beside the stable apps. It keeps its list of them, and
# the copies it unpacks for itself, under one folder of its own, the root:
#   installed.json       what it installed: each app's id, its nightly version, the kind of package and the program
#   apps/<id>/<id>       the program of an unpacked archive (TarGz), or apps/<id>/<id>-nightly.AppImage (AppImage)
#   profiles/<id>        the settings the developer build keeps, apart from the stable app's
# It starts every kind with "--launch-profile nightly-v1 --profile-root <profiles/id> --": an unpacked copy by its
# program, from the program's folder; a package of the system's (Deb, Rpm, ArchPkg) by /usr/bin/<id>-nightly; a Flatpak
# with "flatpak run --user". BetterIcon starts each the same way, so it opens with the same settings from either place.
# An unpacked copy has no menu entry and gets a tile of its own (developer_builds). A package brings a menu entry named
# ai.storyteller.<app>.nightly.desktop, which discover finds like any other entry and marks as a developer build. That
# entry would start the build with other settings, so developer_packages gives the launcher's way to start it.
NIGHTLY_ENTRY = re.compile(r"ai\.storyteller\.[a-z0-9_.-]+\.nightly\.desktop", re.I)
# The form of a Flatpak ID that the lists give an app (FlatpakId), such as com.alientechsoftware.notecraft.
FLATPAK_ID = re.compile(r"[A-Za-z0-9_]+(?:\.[A-Za-z0-9_-]+){2,7}")


def flatpak_ids(key):
    """The IDs an app's developer build may carry before .nightly: ArtCraft's own, ai.storyteller.<app>, and the one the
    lists of apps give the app, which an app ArtCraft does not make carries. Flatpak allows a hyphen only in an ID's
    last part, so the launcher writes the app's as underscores."""
    ids = ["ai.storyteller." + key.replace("-", "_")]
    given = (APP_IDS.get(key) or {}).get("FlatpakId")
    if isinstance(given, str) and len(given) <= 255 and FLATPAK_ID.fullmatch(given) and given.lower() != ids[0].lower():
        ids.append(given)
    return ids


def nightly_entry(name):
    """Whether a menu entry's file is a developer build's: <ID>.nightly.desktop for an ID flatpak_ids gives."""
    if NIGHTLY_ENTRY.fullmatch(name):
        return True
    lowered = name.lower()
    return any(lowered == (entry["FlatpakId"] + ".nightly.desktop").lower() for entry in list(APP_IDS.values())
               if isinstance(entry.get("FlatpakId"), str) and FLATPAK_ID.fullmatch(entry["FlatpakId"]))
DEV_ID = re.compile(r"[a-z0-9][a-z0-9._-]{0,63}")
DEV_VERSION = re.compile(r"\d+\.\d+\.\d+-nightly(?:[.+][0-9A-Za-z.+-]*)?")
DEV_LIST_LIMIT = 8 * 1024 * 1024
# ArtCraft has some twenty apps. Records past this many are not looked at.
DEV_RECORD_LIMIT = 256
# Where a system package of a developer build puts its program.
SYSTEM_PROGRAMS = Path("/usr/bin")


@dataclass
class DevBuild:
    id: str
    name: str
    craft: str
    # The program in the app's own folder under the root.
    program: Path
    arguments: list
    version: str
    # The picture the build carries beside its program (a Path), when it has one.
    badge: object = None
    # That program as the launcher names it, which is how it is started: the launcher finds a running build by this.
    started: str = ""
    dev: bool = True


def developer_root():
    """Where ArtCraft Launcher keeps the developer builds it unpacks: its own folder in the user's data folder."""
    return Path(GLib.get_user_data_dir()) / "artcraft-launcher" / "pre-release" / "v1"


def developer_stamp(root):
    """Changes when the launcher installs, updates or removes a developer build."""
    try:
        status = os.stat(Path(root) / "installed.json")
        return f"{status.st_size}|{status.st_mtime_ns}"
    except (OSError, TypeError, ValueError):
        return ""


def developer_list(root):
    """{app id: record} of ArtCraft Launcher's list under the root. A list that is missing, damaged, too large, not a file
    of its own or not the launcher's gives {}, and so does anything that goes wrong while it is read: it is another
    program's file. It uses no Gtk and no state of the app."""
    try:
        listing = Path(os.path.abspath(root)) / "installed.json"
        # Opened without following a link and without waiting on a pipe, and read no further than the limit.
        with os.fdopen(os.open(listing, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK | os.O_CLOEXEC), "rb") as file:
            status = os.fstat(file.fileno())
            if not stat.S_ISREG(status.st_mode) or status.st_size > DEV_LIST_LIMIT:
                return {}
            data = file.read(DEV_LIST_LIMIT + 1)
        if len(data) > DEV_LIST_LIMIT:
            return {}
        apps = json.loads(data.decode("utf-8")).get("apps")
        if not isinstance(apps, dict):
            return {}
        return {key: apps[key] for key in sorted(key for key in apps if isinstance(key, str))[:DEV_RECORD_LIMIT]}
    except FileNotFoundError:
        return {}
    except Exception as exc:  # noqa: BLE001 - another program's files never stop BetterIcon's own apps from showing
        log("developer builds:", reason(exc))
        return {}


def _own(path, folder):
    """A folder or a file that is itself there, not a link to somewhere else."""
    status = os.lstat(path)
    return stat.S_ISDIR(status.st_mode) if folder else stat.S_ISREG(status.st_mode)


def _developer_build(root, key, record):
    if not DEV_ID.fullmatch(key) or not isinstance(record, dict):
        return None
    version, kind, recorded = record.get("version"), record.get("kind"), record.get("path")
    # Only a nightly the launcher unpacked into its own folder, for this account: a package of the system's has a menu
    # entry instead.
    tail = {"TarGz": key, "AppImage": key + "-nightly.AppImage"}.get(kind if isinstance(kind, str) else None)
    if (tail is None or not isinstance(version, str) or len(version) > 128 or not DEV_VERSION.fullmatch(version)
            or record.get("needs_root") is True):
        return None
    folder = root / "apps" / key
    program = folder / tail
    if not _own(folder, True) or not _own(program, False) or not os.access(program, os.X_OK):
        return None
    # The launcher's record must name that program: a plain absolute path that ends in apps/<id>/<program> and is the
    # same path, or the path of where that program really is. The launcher writes where a folder really is, so the two
    # differ when the home folder is reached through a link. Nothing the list names is looked at to tell: only this
    # account's own program is.
    place = f"/apps/{key}/{tail}"
    if (not isinstance(recorded, str) or len(recorded) > 4096 or not recorded.startswith("/") or "\0" in recorded
            or not recorded.endswith(place) or os.path.normpath(recorded) != recorded):
        return None
    if recorded != str(program) and recorded != os.path.realpath(program):
        return None
    letters = re.sub(r"[^a-z0-9]", "", key)
    craft = next((name for name in CRAFT if name.lower() == letters), "")
    badge = folder / (key + "-nightly.png")
    # The launcher names the profile beside the program it recorded, spelled the same way.
    profile = recorded[:-len(place)] + "/profiles/" + key
    return DevBuild("dev:" + key, (APP_NAMES.get(craft, craft) or key) + " Nightly", craft, program,
                    ["--launch-profile", "nightly-v1", "--profile-root", profile, "--"], version,
                    badge if badge.is_file() and not badge.is_symlink() else None, recorded)


def developer_builds(root, records=None):
    """The developer builds ArtCraft Launcher unpacked under the root, by app id, from its list (read here unless its
    records are given). Whatever goes wrong with one record leaves that one out. It uses no Gtk and no state of the app."""
    found = []
    try:
        root = Path(os.path.abspath(root))
        records = developer_list(root) if records is None else records
        for key in sorted(records):
            try:
                build = _developer_build(root, key, records[key])
            except (OSError, ValueError):
                continue
            if build:
                found.append(build)
    except Exception as exc:  # noqa: BLE001 - another program's files never stop BetterIcon's own apps from showing
        log("developer builds:", reason(exc))
    return found


@dataclass
class DevPackage:
    """A developer build ArtCraft Launcher installed as a package: one of the system's, or a Flatpak of the user's. It
    has a menu entry, which discover finds. This is how the launcher starts it."""
    id: str
    # The name of its menu entry's file.
    entry: str
    # The program and the arguments the launcher starts it with, and the folder it starts in (None for a Flatpak).
    command: list
    cwd: object
    # The launcher's folder of settings for it. A Flatpak reaches it only when it is there.
    profile: Path
    sandboxed: bool
    version: str


def developer_packages(root, records=None, programs=None, find=None):
    """{menu entry file name: DevPackage} of the developer builds in ArtCraft Launcher's list that are packages (the
    list is read here unless its records are given). The launcher starts a system package (deb, rpm, Arch) by its
    program, /usr/bin/<id>-nightly, and a Flatpak with 'flatpak run --user', each with its own profile for the build,
    under the root. The menu entry of such a package starts the build with other settings, so the Launcher starts it
    this way instead. It uses no Gtk and no state of the app."""
    found = {}
    programs = Path(programs or SYSTEM_PROGRAMS)
    find = find or GLib.find_program_in_path
    try:
        root = Path(os.path.abspath(root))
        records = developer_list(root) if records is None else records
        # The app refuses a profile reached through a link, so the profile is named by where the root really is.
        profiles = Path(os.path.realpath(root)) / "profiles"
        flatpak = looked = None
        for key in sorted(records):
            record = records[key]
            if not DEV_ID.fullmatch(key) or not isinstance(record, dict):
                continue
            version, kind, recorded = record.get("version"), record.get("kind"), record.get("path")
            if not isinstance(version, str) or len(version) > 128 or not DEV_VERSION.fullmatch(version):
                continue
            profile = profiles / key
            arguments = ["--launch-profile", "nightly-v1", "--profile-root", str(profile), "--"]
            if kind in ("Deb", "Rpm", "ArchPkg"):
                # The launcher records a system package by its one program, installed for every account.
                program = programs / (key + "-nightly")
                if recorded != str(program) or record.get("needs_root") is not True:
                    continue
                if not os.path.isfile(program) or not os.access(program, os.X_OK):
                    continue
                # Its menu entry is named for the app's ID: ArtCraft's own form, or the one the lists give the app.
                entries = [f"ai.storyteller.{key}.nightly.desktop"] + [own + ".nightly.desktop" for own in flatpak_ids(key)[1:]]
                packages = [DevPackage(key, entry, [str(program), *arguments], program.parent, profile, False, version)
                            for entry in entries]
            elif kind == "Flatpak":
                names = [own + ".nightly" for own in flatpak_ids(key)]
                if recorded not in names or record.get("needs_root") is not False:
                    continue
                name = recorded
                if not looked:
                    flatpak, looked = find("flatpak"), True
                if not flatpak:
                    continue
                # The launcher gives the Flatpak its profile folder, unless the folder's name would end the option early.
                reach = [] if ":" in str(profile) else ["--filesystem=" + str(profile)]
                packages = [DevPackage(key, name + ".desktop", [str(flatpak), "run", "--user", *reach, name, *arguments],
                                       None, profile, True, version)]
            else:
                continue
            for package in packages:
                found.setdefault(package.entry, package)
    except Exception as exc:  # noqa: BLE001 - another program's files never stop BetterIcon's own apps from showing
        log("developer builds:", reason(exc))
    return found


def with_developer_builds(entries, builds):
    """The Launcher's tiles: the entries in their order, with each developer build where its name falls among them. A
    build of ArtCraft Launcher stays with it at the head. The others fall among the apps after it."""
    merged = list(entries)
    for build in sorted(builds, key=lambda item: item.name.casefold()):
        leads, name = build.craft == LEAD, build.name.casefold()
        later = next((index for index, entry in enumerate(merged)
                      if (leads and entry.name.casefold() > name if entry.craft == LEAD
                          else leads or entry.name.casefold() > name)), len(merged))
        merged.insert(later, build)
    return merged


def desktop_icon(data, icon):
    lines = data.decode("utf-8").splitlines(keepends=True)
    active, section = False, None
    for idx, line in enumerate(lines):
        stripped = line.strip()
        if stripped.startswith("["):
            active = stripped == "[Desktop Entry]"
            if active:
                section = idx
        elif active and re.match(r"^Icon\s*=", line):
            ending = line[len(line.rstrip("\r\n")):]
            lines[idx] = "Icon=" + str(icon) + ending
            return "".join(lines).encode()
    if section is None:
        raise ValueError("Missing [Desktop Entry] section.")
    ending = "\r\n" if lines[section].endswith("\r\n") else "\n"
    if not lines[section].endswith("\n"):
        lines[section] += ending
    lines.insert(section + 1, "Icon=" + str(icon) + ending)
    return "".join(lines).encode()


def entry_icon(data):
    """The Icon value of a desktop entry's [Desktop Entry] group, found as desktop_icon finds the line, or None."""
    active = False
    for line in data.decode("utf-8", "replace").splitlines():
        stripped = line.strip()
        if stripped.startswith("["):
            active = stripped == "[Desktop Entry]"
        elif active and re.match(r"^Icon\s*=", line):
            return line.split("=", 1)[1].strip()
    return None


def entry_name(data, fallback):
    """A desktop entry's Name in the user's language, or fallback, with an app's key by the app's name."""
    fallback = APP_NAMES.get(fallback, fallback)
    keys = GLib.KeyFile()
    try:
        keys.load_from_bytes(GLib.Bytes.new(data), GLib.KeyFileFlags.NONE)
        return keys.get_locale_string("Desktop Entry", "Name", None) or fallback
    except GLib.Error:
        return fallback


def entry_keys(data, names):
    """The values of names in a desktop entry's [Desktop Entry] group as GIO reads them, None for one that is not
    there, or None when the bytes do not parse."""
    keys = GLib.KeyFile()
    try:
        keys.load_from_bytes(GLib.Bytes.new(data), GLib.KeyFileFlags.NONE)
    except GLib.Error:
        return None
    found = []
    for name in names:
        try:
            found.append(keys.get_string("Desktop Entry", name))
        except GLib.Error:
            found.append(None)
    return tuple(found)


def rewritten(record, now):
    """Whether an entry BetterIcon edits in place, whose bytes and icon are no longer BetterIcon's, was written again by
    its app's installer or the ArtCraft Launcher rather than edited by someone: it holds the entry from before Apply
    again, it shows the app's own icon again, or it starts another program, as the Launcher's entry does after an
    update, whose AppImage carries the version. An icon of the user's own, as a menu editor saves it, is none of these,
    so that edit is left alone like any other."""
    if digest(now) == record.get("originalHash"):
        return True
    own, icon = record.get("originalIcon"), entry_icon(now)
    if icon == own or own is not None and (entry_keys(now, ("Icon",)) or (None,))[0] == own:
        return True
    try:
        before = base64.b64decode(record["original"])
    except (KeyError, TypeError, ValueError):
        return False
    old, new = entry_keys(before, ("Exec", "TryExec")), entry_keys(now, ("Exec", "TryExec"))
    return old is not None and new is not None and old != new


DEFAULT_GROUP = "Default Applications"
# Data folders that hold app entries on common systems. They are only asked whether an entry is there, to tell an app
# that is gone from one outside this process's XDG_DATA_DIRS, as when BetterIcon was started from a shell.
KNOWN_DATA = ("/usr/local/share", "/usr/share", "/var/lib/snapd/desktop", "/var/lib/flatpak/exports/share",
              "~/.local/share/flatpak/exports/share")
# The desktop id Catalog.discover gives an entry of an added folder outside the data folders.
EXTRA_ID = re.compile(r"bettericon-[0-9a-f]{12}-.+\.desktop")
# The name DesktopIcons.review gives an applied image: the artwork's sha256 and its suffix.
ASSET = re.compile(r"[0-9a-f]{64}\.[A-Za-z0-9]+")


@dataclass
class Synced:
    """What a check did to BetterIcon's desktop entries, for the status line."""
    updated: list = field(default_factory=list)    # apps whose entries BetterIcon brought up to date after an update
    removed: list = field(default_factory=list)    # apps removed since, whose copies BetterIcon took away
    unthemed: list = field(default_factory=list)   # apps an update gave an entry BetterIcon cannot theme again itself
    themed: list = field(default_factory=list)     # newly installed apps that were given the applied pack's icons
    placed: list = field(default_factory=list)     # new entries on the Desktop or in added folders given those icons
    returned: list = field(default_factory=list)   # (entry, app) of entries that had the icon of an added app they are not
    failed: list = field(default_factory=list)     # (app, why) for entries BetterIcon could not change; tried again
    rebuilt: bool = False                          # the user's desktop database was rebuilt
    note: str = ""                                 # entries that could not be changed and why that database could
                                                   # not be brought up to date, or ''

    @property
    def changed(self):
        return bool(self.updated or self.removed or self.unthemed or self.themed or self.placed or self.returned)


def failed_note(failed):
    """The status line's words for the entries a check could not change: [(app, why)]."""
    if not failed:
        return ""
    names, why = list(dict.fromkeys(name for name, _ in failed)), "; ".join(dict.fromkeys(why for _, why in failed))
    joined = ", ".join(names[:-1]) + " and " + names[-1] if len(names) > 1 else names[0]
    return (f"BetterIcon could not change the menu {'entries' if len(names) > 1 else 'entry'} of {joined} ({why}). "
            "It tries again at its next check.")


class DesktopIcons:
    def __init__(self, data, apps=None):
        self.data = data
        self.file = data / "desktop-backups.json"
        # The default apps BetterIcon keeps in the user's applications/mimeapps.list, and whether it made that file.
        self.kept = data / "desktop-defaults.json"
        # What those rested on when GIO was last asked for them (_inputs). While it is the same GIO isn't asked again.
        self.asked = data / "desktop-defaults.asked"
        # The desktop ids of the ArtCraft apps installed at the last Apply icons or check, so a check can tell an app
        # installed since. Only checks and Apply write it, under the lock of the backups.
        self.known = data / "desktop-apps.json"
        # BetterIcon's images. An Icon= value naming one of them is BetterIcon's.
        self.assets = data / "applied"
        # The user's applications folder, where BetterIcon's copies of system entries go.
        self.apps = apps or Path(GLib.get_user_data_dir()) / "applications"
        # Why the user's desktop database could not be brought up to date at the last Apply or Restore, or ''.
        self.problem = ""
        # PNG copies of WebP images for the review being shown, by the WebP file's sha256. They are made on threads while the
        # user reads its question, each once, and nothing is written to the folder of applied images until Apply writes the
        # entries that name them. forget() drops them once the review is done.
        self.prepared, self.converting = {}, None

    def _records(self):
        """{entry: record}. Raises Unreadable when the file can't be read: without the original icons in it BetterIcon
        changes no entry, so it is never written over."""
        cause = None
        try:
            records = load_json(self.file, {})
            if isinstance(records, dict) and all(isinstance(record, dict) for record in records.values()):
                return records
        except (OSError, ValueError, RecursionError) as exc:
            cause = exc
        raise Unreadable(f"BetterIcon can’t read {short_path(self.file)}, where it keeps the original icons of your apps. "
                         "Until that file is repaired or a copy of it is put back, every app icon stays as it is.") from cause

    def known_records(self):
        """The records for a look that changes nothing: none while the file can't be read."""
        try:
            return self._records()
        except Unreadable:
            return {}

    def changed(self, records):
        """Whether Restore has an entry to put back, by the records (known_records): one that is there, and that nobody else has
        changed since. The first one settles it, as this is asked each time the page is drawn. While the records can't be read
        there may be one, and Restore says why it can't."""
        if not records:
            try:
                return bool(self._records())
            except Unreadable:
                return True
        for dest, record in records.items():
            path = Path(dest)
            try:
                if not path.is_symlink() and path.is_file() and (
                        record.get("restoring") or self._state(record, path.read_bytes()) != "changed"):
                    return True
            except OSError:
                continue
        return False

    def named(self, folders=()):
        """The texts of all that can name an image of an app icon: the records, the entries they were made from, and the
        desktop entries in the user's folders as they are now. Raises when one of them can't be read, or was set aside."""
        records = self._records()
        if asides(self.file):
            raise ValueError(f"what {asides(self.file)[0].name} names is not known")
        found = [json.dumps(records)] + [base64.b64decode(record["original"]).decode("utf-8", "replace")
                                         for record in records.values() if record.get("original")]
        entries = {Path(dest) for dest in records}
        for folder, pattern in [(self.apps, "**/*.desktop"), *((Path(folder), "*.desktop") for folder in extra_folders(folders))]:
            if folder.is_dir():
                # Raises for a folder that can't be listed, which the glob would pass over.
                os.listdir(folder)
                entries.update(folder.glob(pattern))
        # An entry that is gone and a link to nowhere name nothing.
        return found + [path.read_text(encoding="utf-8", errors="replace") for path in sorted(entries) if path.is_file()]

    def written(self, path):
        """Whether path is an entry of BetterIcon's that holds what BetterIcon wrote, so its own writes set off no
        check of their own."""
        try:
            record = self._records().get(str(path))
            return bool(record) and digest(Path(path).read_bytes()) in (record.get("applied"), record.get("pending"))
        except (OSError, ValueError):
            return False

    def asset(self, value):
        """Whether an Icon= value names one of BetterIcon's images: one in its folder of applied images, named by the
        sha256 of the artwork. The form also counts where the data folder has moved since, as with a new home path."""
        if not value:
            return False
        path = Path(value)
        return path.parent == self.assets or (path.parent.name == "applied" and path.parent.parent.name == "bettericon"
                                              and ASSET.fullmatch(path.name) is not None)

    def _state(self, record, now):
        """What became of an entry BetterIcon recorded, from its bytes now: 'ours' while it holds what BetterIcon wrote,
        'gone' once deleted, 'updated' for an entry BetterIcon edits in place that an update rewrote, which gives it
        bytes of its own and an icon that is not BetterIcon's, as rewritten tells, and otherwise 'changed', someone
        else's edit, which is left alone, also when it gives the app an icon of the user's own. An update never
        rewrites BetterIcon's copy of a system entry: it changes the system entry."""
        if now is None:
            return "gone"
        if digest(now) in (record.get("applied"), record.get("pending")):
            return "ours"
        if record.get("original") is not None and not self.asset(entry_icon(now)) and rewritten(record, now):
            return "updated"
        return "changed"

    def follows(self, entry, records):
        """Whether an entry has the icon that BetterIcon gives its app: not where somebody changed the entry outside BetterIcon, nor where it is
        a link. Such an entry stays as it is."""
        record = records.get(str(entry.target))
        try:
            return not entry.target.is_symlink() and (
                record is None or bool(record.get("restoring")) or
                self._state(record, entry.target.read_bytes() if entry.target.exists() else None) != "changed")
        except OSError:
            return False

    def _away(self, record, path, now):
        """Whether a missing entry may come back, so its record stays: one edited in place outside the user's
        applications folder, from the Trash or with a drive that is not mounted right now, also when its folder is the
        mount point and stays there, or any entry whose folder is not there. In the user's applications folder an
        entry goes with its app, as when the ArtCraft Launcher removes one."""
        return now is None and (record.get("original") is not None and self.apps not in path.parents or
                                not path.parent.is_dir())

    def _sources(self):
        """{desktop id: entry} of the system data folders, the first of each id in GLib's order, as discover finds
        them. The user's own folder is left out, also when a profile lists it among them."""
        found = {}
        for root in GLib.get_system_data_dirs():
            folder = Path(root) / "applications"
            if same(folder, self.apps) or not folder.is_dir():
                continue
            for path in sorted(folder.rglob("*.desktop")):
                found.setdefault("-".join(path.relative_to(folder).parts), path)
        return found

    def _source(self, dest, record, index):
        """(the entry BetterIcon's copy of a system entry follows, or None; whether its app is gone). That is the entry
        of the copy's desktop id that comes first in the system data folders, which the desktop shows once the copy
        goes, or else the one recorded, as for a folder added in Settings. The app counts as gone only when no
        data folder has an entry of that id and the recorded entry's folder is there without it. A folder that is not
        there right now, such as one on a drive that is not mounted, leaves the copy alone, as does a record of an
        earlier version that does not say which added folder the copy came from."""
        name = Path(dest).name
        if name in index:
            return index[name], False
        recorded = record.get("source")
        if isinstance(recorded, str) and recorded.startswith("/"):
            path = Path(recorded)
            if path.is_file():
                return path, False
            if not path.parent.is_dir():
                return None, False
        elif EXTRA_ID.fullmatch(name):
            return None, False
        for root in KNOWN_DATA:
            if os.path.lexists(Path(os.path.expanduser(root)) / "applications" / name):
                return None, False
        return None, True

    def review(self, entries, icons, restore=False, only=None):
        """only: the key of one app, or a set of them. None is every app."""
        if isinstance(only, str):
            only = {only} if only else None
        records = self._records()
        items = []
        targets = {str(e.target): e for e in entries.values()}
        paths = records if restore else targets
        index = None
        for dest in paths:
            entry = targets.get(dest)
            record = records.get(dest)
            # An entry that is here goes by the app it is now. One whose app the user added since it was changed is no
            # longer the ArtCraft app its record names, and it is that app again once the added one is removed.
            craft = entry.craft if entry is not None else record.get("craft")
            if only is not None and craft not in only:
                continue
            path = Path(dest)
            if path.is_symlink():
                continue
            if not restore and craft not in icons:
                continue
            now = path.read_bytes() if path.exists() else None
            signature = None if now is None else digest(now)
            state = self._state(record, now) if record else None
            if restore:
                if now is None and record.get("original") is not None:
                    # An entry edited in place that is not there has nothing to restore. Its record stays while the
                    # entry may come back, and Restore puts its original back then; in the user's applications
                    # folder the entry went with its app, and the next check forgets it.
                    if self._away(record, path, now):
                        items.append((path, "Skip missing entry", None))
                    continue
                if record.get("restoring") or state in ("ours", "gone"):
                    original = record.get("original")
                    output = base64.b64decode(original) if original is not None and now is not None else None
                elif state == "updated":
                    # The entry an update wrote already shows the app's own icon. It stays, and the record goes.
                    output = now
                else:
                    items.append((path, "Skip externally changed entry", None))
                    continue
                items.append((path, "Restore", (signature, output, record)))
                continue
            if state == "changed":
                items.append((path, "Skip externally changed entry", None))
                continue
            if record is not None:
                record = {**{key: value for key, value in record.items() if key != "restoring"}, "craft": craft}
            try:
                asset, blob = self._asset(icons[craft])
            except (OSError, ValueError):
                # A WebP whose image data is damaged behind a valid header fails only here, as does an image that went
                # missing since the pack was looked at. The others still apply.
                items.append((path, "Skip unreadable artwork", None))
                continue
            if record is None or state == "gone":
                # A deleted copy is made again from the system entry.
                base = now if now is not None else entry.file.read_bytes()
                record = dict(craft=craft, original=None if now is None else base64.b64encode(now).decode(),
                              originalHash=signature, originalIcon=entry.info.get_string("Icon"),
                              mode=stat.S_IMODE(entry.file.stat().st_mode), applied=signature)
                if now is None:
                    record.update(source=str(entry.file), sourceHash=digest(base))
            elif state == "updated":
                # The entry an update wrote becomes the one Restore puts back.
                base = now
                record = dict(record, original=base64.b64encode(now).decode(), originalHash=signature,
                              originalIcon=entry_icon(now), mode=stat.S_IMODE(path.stat().st_mode))
            elif record.get("original") is None:
                # BetterIcon's copy is made from the system entry as it is now, so an update since is taken in.
                if index is None:
                    index = self._sources()
                base, (source, _) = now, self._source(dest, record, index)
                try:
                    if source is not None:
                        base = source.read_bytes()
                        record = dict(record, source=str(source), sourceHash=digest(base), originalIcon=entry_icon(base))
                except OSError:
                    pass
            else:
                base = now
            output = desktop_icon(base, asset)
            if output == now:
                continue
            items.append((path, "Apply", (signature, output, record, asset, blob)))
        return items

    def apply(self, items, again=None, loose=False, after=None):
        """Write reviewed items and return how many entries changed. With again, the review is made again under the
        lock of the records before anything is written, as a check that was running may have changed an entry since:
        its items are written when they name the same entries with the same actions as items, or whatever they are
        with loose, as for a Restore of every entry; otherwise nothing is written and None is returned, so the new
        review can be shown. after(done) runs under that lock with the entries written, also when a later one stopped
        the run, so a check waiting for the lock reads the preferences that go with them."""
        with locked(self.file):
            if again is not None:
                current = again()
                if not loose and [item[:2] for item in current] != [item[:2] for item in items]:
                    return None
                items = current
            done = []
            try:
                self._apply_locked(items, done)
            finally:
                if after is not None:
                    after(done)
            return len(done)

    def _apply_locked(self, items, done=None):
        records = self._records()
        done = [] if done is None else done
        self.problem = ""
        try:
            self._write(records, items, done)
        finally:
            # A copy of a system entry hides the system one, so the app keeps its file types only through this cache.
            if any(self.apps in path.parents for path in done):
                _, self.problem = self._database(records, True)
        return len(done)

    def _write(self, records, items, done):
        """Write reviewed items: their images, then the records of all of them, then the entries, and at the end the records as
        things stand. So no entry changes that was not recorded before, whatever stops the run. done collects the entries
        written, also when a later one stops it."""
        work = [(path, action, *task) for path, action, task in items if task is not None]
        if not work:
            return
        images, earlier = dict(task[3:] for _, action, task in items if action == "Apply"), dict(records)

        def store(asset):
            if not asset.exists():
                if images[asset] is None:
                    # The PNG made from a WebP was there at review and is gone now.
                    raise EntryChanged(f"{asset.name} has just changed")
                atomic(asset, images[asset](), 0o644)
        webp.side_by_side(store, images)
        for path, action, _, output, record, *image in work:
            # An entry to restore is marked, so a check after a run that stopped part way finishes the Restore instead of
            # taking the entry for one an update rewrote.
            records[str(path)] = {**record, "restoring": True} if action == "Restore" else {
                **record, "pending": digest(output), "icon": str(image[0])}
        save_json(self.file, records)
        begun = len(done)
        try:
            for path, action, before, output, *_ in work:
                now = path.read_bytes() if path.is_file() else None
                if path.is_symlink() or (None if now is None else digest(now)) != before:
                    raise EntryChanged(f"{path.name} has just changed")
                # Counted from here on, as the entry may change before the run stops.
                done.append(path)
                record = records[str(path)]
                try:
                    if output is None:
                        path.unlink(missing_ok=True)
                    elif output != now:
                        atomic(path, output, record["mode"])
                except OSError:
                    # It is as it was, as one that was not reached.
                    done.pop()
                    raise
                if action == "Restore":
                    del records[str(path)]
                else:
                    record["applied"] = record.pop("pending")
        finally:
            for path, *_ in work[len(done) - begun:]:
                # It was not reached.
                del records[str(path)]
                if str(path) in earlier:
                    records[str(path)] = earlier[str(path)]
            save_json(self.file, records)

    def own(self, records):
        """BetterIcon's entries in the user's applications folder: the ones it wrote that still hold its bytes."""
        found = []
        for dest, record in records.items():
            path = Path(dest)
            if not isinstance(record, dict) or self.apps not in path.parents or path.is_symlink():
                continue
            try:
                current = digest(path.read_bytes())
            except OSError:
                continue
            if current in (record.get("applied"), record.get("pending")):
                found.append(path)
        return found

    @staticmethod
    def _kinds(paths):
        return {kind for path in paths for kind in entry_types(path)}

    def sync(self, fresh=None):
        """What every check does for BetterIcon's desktop entries: keep them in step with app updates, give newly
        installed apps the applied pack's icons, then bring the user's desktop database up to date for them (earlier
        versions left it older than BetterIcon's copies, which then hid the apps' file types) and keep the system's
        default apps. Entries BetterIcon never wrote never set it off. fresh is what the app knows about the applied
        pack, for the newly installed apps; without it none is themed. An entry that cannot be changed holds up neither
        the others nor the new apps: the status line names it, and the next check tries it again."""
        synced, done, problem = Synced(), [], ""
        try:
            with locked(self.file):
                records = self._records()
                try:
                    icons, prefs, original = self._applied(fresh)
                    self._resync(records, synced, icons, done, original)
                    self._adopt(records, prefs, synced, icons, done)
                finally:
                    # Also when a step failed: the entries written so far are in done.
                    synced.rebuilt, problem = self._database(records, any(self.apps in p.parents for p in done))
        except Unreadable as exc:
            log("BetterIcon:", self.file.name, "can't be read:", reason(exc.__cause__ or "it holds no such records"))
            problem = str(exc)
        except (OSError, ValueError, GLib.Error) as exc:
            log("BetterIcon: BetterIcon's app entries could not be checked:", reason(exc))
        synced.note = " ".join(part for part in (failed_note(synced.failed), problem) if part)
        return synced

    def _applied(self, fresh):
        """({app: image} of the applied app icon pack, the preferences, whether the original icons are applied) for
        what a check does by itself. fresh names the preferences file, the pack that was applied when the check
        started and its images as the Launcher shows them. The preferences are read again here, so an Apply or Restore
        made since counts. There are no images with the original icons applied or while the pack's images are not on
        this computer. Without fresh nothing is known about the packs."""
        if not fresh:
            return {}, {}, False
        try:
            prefs = load_json(Path(fresh["config"]), {})
        except (OSError, ValueError, KeyError, TypeError):
            return {}, {}, False
        if not isinstance(prefs, dict):
            return {}, {}, False
        pack, icons = prefs.get("appliedPack"), fresh.get("icons")
        original = pack in (None, DEFAULT_ID)
        if original or not icons or pack != fresh.get("pack"):
            return {}, prefs, original
        return {craft: Path(image) for craft, image in icons.items() if Path(image).is_file()}, prefs, original

    def remember(self, entries, folders=(), held=False):
        """Note the ArtCraft apps installed now and the folders besides the applications folders that were looked in,
        as Apply icons does, so that later checks give the applied pack only to entries that appear after it. held:
        the caller holds the lock of the records already."""
        if held:
            self._note(entries, folders)
            return
        with locked(self.file):
            self._note(entries, folders)

    def _note(self, entries, folders=()):
        present = sorted(str(Path(folder)) for folder in extra_folders(folders) if Path(folder).is_dir())
        spare(self.known)
        save_json(self.known, dict(known=sorted(entries), folders=present))

    def acknowledge(self, ids):
        """Note desktop entries as seen, where the entries of the last Apply icons or check are noted at all: those of an
        app the user has just added, which were here all along. A check then gives them nothing by itself, as it gives
        nothing to the apps that were here at the last Apply icons; only entries that appear later get the applied
        pack. The caller holds the lock of the records, which a check holds while it looks."""
        try:
            noted = load_json(self.known, None)
        except (OSError, ValueError, RecursionError):
            return
        if not isinstance(noted, dict) or not isinstance(noted.get("known"), list):
            return
        wanted = sorted({*(key for key in noted["known"] if isinstance(key, str)), *ids})
        if wanted != noted["known"]:
            save_json(self.known, dict(noted, known=wanted))

    def _adopt(self, records, prefs, synced, icons, done):
        """Give the applied pack's icons to the ArtCraft apps whose desktop entries appeared since Apply icons or the
        last check, the way Apply icons would, so Restore takes them back like the others. Nothing is themed with the
        original icons applied, while the pack's images are not on this computer, for an app the pack has no image
        for, for an entry the user restored on its own, or at the first look, which only notes the apps that are
        there. A folder besides the applications folders gets a first look of its own: one added in Settings, or
        one on a drive mounted again, holds entries that were there before, so they are noted, and only Apply icons
        changes them. An entry that cannot be changed is left as it is and tried again at the next check. done
        collects the entries written."""
        if not icons:
            return
        folders, restored = (prefs.get(key) if isinstance(prefs.get(key), list) else [] for key in ("folders", "restored"))
        entries = discover(self.apps, folders)
        try:
            noted = load_json(self.known, None)
        except (OSError, ValueError):
            noted = None
        noted = noted if isinstance(noted, dict) else {}
        known = noted.get("known") if isinstance(noted.get("known"), list) else None
        looked = {f for f in noted.get("folders") if isinstance(f, str)} if isinstance(noted.get("folders"), list) else set()
        present = sorted(str(Path(folder)) for folder in extra_folders(folders) if Path(folder).is_dir())
        failed = set()
        if known is not None:
            skip = {key for key in known + restored if isinstance(key, str)}
            for key, entry in entries.items():
                if key in skip or str(entry.target) in records:
                    continue
                if not entry.standard and str(entry.file.parent) not in looked:
                    continue
                before = len(done)
                try:
                    self._write(records, self.review({key: entry}, icons), done)
                except (OSError, ValueError) as exc:
                    log(f"BetterIcon: {entry.name} could not be given the applied icon pack:", reason(exc))
                    synced.failed.append((entry.name, reason(exc)))
                    failed.add(key)
                    continue
                if len(done) > before:
                    (synced.themed if entry.standard else synced.placed).append(entry.name)
        wanted = dict(known=sorted(set(entries) - failed), folders=present)
        if noted.get("known") != wanted["known"] or noted.get("folders") != wanted["folders"]:
            spare(self.known)
            save_json(self.known, wanted)

    def _image(self, value):
        """The image an Icon= value of BetterIcon's names, where it is now: that file, or the one of its name among
        BetterIcon's images when the data folder has moved since. None when neither is there."""
        if not self.asset(value):
            return None
        return next((path for path in (Path(value), self.assets / Path(value).name) if path.is_file()), None)

    def _asset(self, image):
        """(the path of BetterIcon's copy of a pack image, what gives the bytes to write there, or None when it is there
        already). The copy is named by the artwork's sha256 and keeps its format. A WebP becomes a PNG named by the WebP
        file's own sha256, made only when that PNG is not there yet, so Icon= never names a WebP and the name stays the same
        whatever PNG encoder made it: at the first look on a thread, and the second one waits for it (prepared). Raises
        ValueError when a WebP cannot be decoded."""
        image = Path(image)
        blob = image.read_bytes()
        if image.suffix.lower() != ".webp":
            return self.assets / (digest(blob) + image.suffix.lower()), lambda: blob
        key = digest(blob)
        asset = self.assets / (key + ".png")
        if asset.is_file():
            return asset, None
        cause = self.prepared[key].exception() if key in self.prepared else webp.verdict(image)
        if cause:
            raise ValueError(str(cause))
        if key not in self.prepared:
            # The window, which gets the question ready meanwhile, comes first.
            self.converting = self.converting or ThreadPoolExecutor(webp.THREADS, initializer=os.nice, initargs=(10,))
            self.prepared[key] = self.converting.submit(webp.convert, image, blob)
        return asset, self.prepared[key].result

    def forget(self):
        """Drop the PNG copies made for the last review, and make no more, once it is done."""
        if self.converting:
            self.converting.shutdown(wait=False, cancel_futures=True)
        self.prepared, self.converting = {}, None

    def _store(self, image):
        """The path of BetterIcon's copy of a pack image, named as review names it, made when it is not there yet."""
        asset, blob = self._asset(image)
        if not asset.is_file() and blob is not None:
            atomic(asset, blob(), 0o644)
        return asset

    def _resync(self, records, synced, icons, done, original=False):
        """Bring BetterIcon's entries in step with app updates. A copy of a system entry follows that entry when an
        update changes it, keeping BetterIcon's icon, and goes when the app was removed. An entry edited in place that
        an update rewrote gets BetterIcon's icon back, and the new entry becomes the one Restore puts back; when the
        image is not known any more, as with a record of an earlier version, the applied pack's image of that app
        stands in. While the original icons are applied (original), such an entry stays as the update or its user
        wrote it, as after Restore, and loses its record. A deleted entry loses its record, unless it may come back,
        and someone else's edit is left alone. An entry that has the icon of an added app it is not (_mistaken) gets its
        own back. An entry that cannot be changed is named in synced.failed and keeps its record, so the next check tries
        again, and the others go on. done collects the entries that changed, which makes the desktop database due."""
        index, dirty = {}, False

        def sources():
            if "index" not in index:
                index["index"] = self._sources()
            return index["index"]
        for dest in sorted(records):
            record, path = records[dest], Path(dest)
            if path.is_symlink():
                continue
            try:
                now = path.read_bytes() if os.path.lexists(path) else None
            except OSError:
                continue
            craft = record.get("craft") or path.stem
            try:
                dirty = self._resync_one(records, dest, record, path, now, craft, synced, icons, done, sources,
                                         original) or dirty
            except (OSError, ValueError, GLib.Error) as exc:
                log(f"BetterIcon: the app entry {path} could not be brought up to date:", reason(exc))
                synced.failed.append((entry_name(now or b"", craft), reason(exc)))
        if dirty:
            save_json(self.file, records)

    def _resync_one(self, records, dest, record, path, now, craft, synced, icons, done, sources, original):
        """One record of _resync. Returns whether records changed without being saved."""
        if record.get("restoring"):
            # A Restore that stopped part way is finished, also once an entry that was away is back.
            if self._away(record, path, now):
                return False
            if self._finish(path, record, now):
                done.append(path)
            del records[dest]
            return True
        state = self._state(record, now)
        # Someone else's edit, and an entry that may come back from the Trash or with a drive that is not mounted
        # right now, are left alone.
        if state == "changed" or self._away(record, path, now):
            return False
        if state == "gone":
            del records[dest]
            done.append(path)
            return True
        mistaken = self._mistaken(record, path)
        if mistaken:
            if state == "ours":
                # Marked first, as for Restore, so a run that stops part way is finished by the next one.
                records[dest] = dict(record, restoring=True)
                save_json(self.file, records)
                if self._finish(path, record, now):
                    done.append(path)
                synced.returned.append(mistaken)
            # One an update rewrote shows its own icon already.
            del records[dest]
            return True
        if state == "updated":
            if original:
                # Without the record Apply and Restore work for the new entry again.
                del records[dest]
                return True
            icon = self._image(record.get("icon"))
            if icon is None and craft in icons:
                icon = self._store(icons[craft])
            if icon is None:
                del records[dest]
                synced.unthemed.append(entry_name(now, craft))
                return True
            output = desktop_icon(now, icon)
            done.append(path)
            self._rewrite(records, path, output, dict(record, original=base64.b64encode(now).decode(),
                                                      originalHash=digest(now), originalIcon=entry_icon(now),
                                                      mode=stat.S_IMODE(path.stat().st_mode), icon=str(icon)))
            synced.updated.append(entry_name(output, craft))
            return False
        # BetterIcon's own bytes. A record of an earlier version learns the image it names, and a run that stopped
        # between writing and recording is finished.
        icon = entry_icon(now)
        update = dict(icon=icon) if self.asset(icon) else {}
        if record.get("original") is None:
            source, gone = self._source(dest, record, sources())
            if gone:
                done.append(path)
                self._remove(records, path)
                synced.removed.append(entry_name(now, craft))
                return False
            try:
                base = source.read_bytes() if source is not None and update else None
                output = desktop_icon(base, icon) if base is not None else None
            except (OSError, ValueError):
                base = output = None
            if base is not None:
                update.update(source=str(source), sourceHash=digest(base), originalIcon=entry_icon(base))
                if output != now:
                    done.append(path)
                    self._rewrite(records, path, output, dict(record, **update))
                    synced.updated.append(entry_name(output, craft))
                    return False
        if "pending" in record or any(record.get(key) != value for key, value in update.items()):
            record.update(update, applied=digest(now))
            record.pop("pending", None)
            return True
        return False

    def _mistaken(self, record, path):
        """(the entry's name, the app's or '' where that is the same) when an entry has the icon of an added app that it is
        not, else None. Earlier versions told added apps by the letters of their names alone, so Notepad had the icon
        chosen for Notepad++ as well. And of several programs of one name the user can say which are the app
        (BetterIcon.ask_which). While the app is open (Added) nobody can tell. An entry whose name has other letters is
        not looked at: it is the app under its name in another language, or a copy somebody renamed."""
        apps = added_apps()
        app = apps.get(record.get("craft"))
        if app is None or not app.ids:
            return None
        try:
            info = Gio.DesktopAppInfo.new_from_filename(str(path))
        except (TypeError, GLib.Error):
            info = None
        if not info:
            return None
        name, line = info.get_display_name() or "", info.get_commandline()
        appid = "-".join(path.relative_to(self.apps).parts) if self.apps in path.parents else str(path)
        if custom_key(name) != custom_key(app.name) or added_app(appid, name, line, apps) == app.key:
            return None
        if not same_name(name, app.name):
            return name, app.name
        kind = packaging(command_of(line))
        return name + (f" ({kind})" if kind else ""), ""

    def _rewrite(self, records, path, output, record):
        """Write an entry as Apply does: recorded as pending first, so a run that stops part way leaves bytes the next
        run knows as BetterIcon's."""
        record = dict(record, pending=digest(output))
        records[str(path)] = record
        save_json(self.file, records)
        atomic(path, output, record["mode"] if isinstance(record.get("mode"), int) else 0o644)
        record["applied"] = record.pop("pending")
        save_json(self.file, records)

    def _remove(self, records, path):
        """Take a copy away as Restore does, marked first, so a run that stops part way is finished by the next one."""
        records[str(path)] = dict(records[str(path)], restoring=True)
        save_json(self.file, records)
        path.unlink(missing_ok=True)
        del records[str(path)]
        save_json(self.file, records)

    @staticmethod
    def _finish(path, record, now):
        """Finish a Restore that stopped part way, unless the entry was deleted or changed since. Returns whether the
        entry changed."""
        if now is None or digest(now) not in (record.get("applied"), record.get("pending"), record.get("originalHash")):
            return False
        if record.get("original") is None:
            path.unlink(missing_ok=True)
            return True
        output = base64.b64decode(record["original"])
        if output == now:
            return False
        atomic(path, output, record["mode"] if isinstance(record.get("mode"), int) else 0o644)
        return True

    def _database(self, records, force=False):
        """Rebuild the user's desktop database when BetterIcon's entries need it, then keep the system's default apps.
        Returns (whether it was rebuilt, why something could not be done or '')."""
        own = self.own(records)
        rebuilt = False
        if stale(self.apps, own, force):
            tool = shutil.which("update-desktop-database")
            if not tool:
                return False, NO_DATABASE
            done = subprocess.run([tool, "-q", str(self.apps)], capture_output=True, text=True)
            if done.returncode:
                detail = (done.stderr.strip().splitlines() or [f"exit status {done.returncode}"])[-1]
                return False, ("Apps whose icons BetterIcon changed may not open their files, because "
                               f"update-desktop-database failed: {detail}")
            rebuilt = True
        return rebuilt, self._keep(records, own)

    def _keep(self, records, own):
        """Keep the system's own default app for each type BetterIcon's copies declare. GLib ranks the user's desktop
        database above the system ones, so a copy would otherwise become the default for every type it declares that no
        list names a default for, ahead of the app the system chose. GIO is asked twice in fresh processes, with the
        user's applications folder stood in for by one with BetterIcon's copies and by one without, each with a desktop
        database of its own and without the defaults BetterIcon keeps, while the user's config folders count on both
        sides. A default is kept where the copies change it, and taken back where they no longer do. This is skipped while
        nothing it depends on changed, as when the copies got other icons. Returns why it could not be done, or ''."""
        copies = [path for path in own if records.get(str(path), {}).get("original") is None]
        kinds = self._kinds(copies)
        try:
            state = load_json(self.kept, {})
        except (OSError, ValueError):
            state = None
        if not isinstance(state, dict):
            # Which defaults BetterIcon set is not known, so none is set or taken back, and the file stays.
            log(f"BetterIcon: {self.kept} can't be read. The default apps stay as they are.")
            return ""
        pinned = state.get("defaults") if isinstance(state.get("defaults"), dict) else {}
        state["defaults"] = {kind: app for kind, app in pinned.items() if isinstance(kind, str) and isinstance(app, str)}
        if not kinds:
            if state["defaults"]:
                self._pins({}, state["defaults"], state)
            return ""
        try:
            if self.asked.read_text() == self._inputs(copies, state["defaults"]):
                return ""
        except (OSError, ValueError):
            pass
        tool = shutil.which("update-desktop-database")
        if not tool:
            # Without the tool the choices cannot be worked out. A database that was due was already reported.
            return ""
        try:
            with tempfile.TemporaryDirectory(prefix="bettericon-defaults-") as folder:
                real, system = webp.side_by_side(lambda skip: self._choices(
                    Path(folder) / ("system" if skip else "copies"), skip, kinds, state["defaults"], tool), (set(), set(copies)))
        except (OSError, GLib.Error, subprocess.SubprocessError):
            return ""
        if real is None or system is None:
            return ""
        wanted = {}
        for kind in kinds:
            choice = (system.get(kind) or [None])[0]
            if choice and (real.get(kind) or [None])[0] != choice:
                wanted[kind] = choice
        # A default counts as kept only while the list says so: a run that stopped after recording one writes it now.
        held = self._held(state["defaults"])
        add = {kind: app for kind, app in wanted.items() if held.get(kind) != app}
        remove = {kind: app for kind, app in state["defaults"].items() if wanted.get(kind) != app}
        if add or remove:
            self._pins(add, remove, state)
        try:
            atomic(self.asked, self._inputs(copies, state["defaults"]).encode())
        except OSError:
            # The next check asks GIO again.
            pass
        return ""

    def _choices(self, home, skip, kinds, pinned, tool):
        """The default apps GIO gives kinds with home standing in for the user's data folder: links to the user's
        desktop entries but those in skip, its lists of defaults without the ones BetterIcon keeps, a desktop database
        of its own and the user's MIME database. None when that database could not be built."""
        apps = home / "applications"
        apps.mkdir(parents=True)
        for top, _, names in os.walk(self.apps):
            here = Path(top)
            target = apps / here.relative_to(self.apps)
            target.mkdir(parents=True, exist_ok=True)
            for name in names:
                path = here / name
                wanted = name.endswith(".desktop") or here == self.apps and (name == "defaults.list" or
                                                                               name.endswith("-mimeapps.list"))
                if wanted and path not in skip:
                    (target / name).symlink_to(path)
        listed = self.apps / "mimeapps.list"
        if listed.is_file():
            keys = GLib.KeyFile()
            keys.load_from_file(str(listed), GLib.KeyFileFlags.KEEP_COMMENTS | GLib.KeyFileFlags.KEEP_TRANSLATIONS)
            for kind, app in pinned.items():
                try:
                    if list(keys.get_string_list(DEFAULT_GROUP, kind)) == [app]:
                        keys.remove_key(DEFAULT_GROUP, kind)
                except GLib.Error:
                    continue
            (apps / "mimeapps.list").write_text(keys.to_data()[0], encoding="utf-8")
        mime = Path(GLib.get_user_data_dir()) / "mime"
        if mime.is_dir():
            (home / "mime").symlink_to(mime)
        if subprocess.run([tool, "-q", str(apps)], capture_output=True, text=True).returncode:
            return None
        return defaults(kinds, home)

    def _held(self, pinned):
        """The kept defaults of pinned that the user's applications/mimeapps.list still names as BetterIcon wrote them."""
        path = self.apps / "mimeapps.list"
        keys, held = GLib.KeyFile(), {}
        try:
            if path.is_symlink() or not path.is_file():
                return held
            keys.load_from_file(str(path), GLib.KeyFileFlags.NONE)
        except (GLib.Error, OSError):
            return held
        for kind, app in pinned.items():
            try:
                if list(keys.get_string_list(DEFAULT_GROUP, kind)) == [app]:
                    held[kind] = app
            except GLib.Error:
                continue
        return held

    def _inputs(self, copies, pinned):
        """A digest of what the default apps depend on: which entries are BetterIcon's copies and the defaults it keeps, the
        entries and lists of defaults of the user's applications folder, the desktop databases and lists of defaults of the
        system folders, and the mimeapps.list files of the config folders. An entry counts without its icon."""
        found = [VERSION, sorted(map(str, copies)), sorted(pinned.items())]

        def add(path):
            try:
                info = os.stat(path)
                found.append((str(path), info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns))
            except OSError:
                found.append((str(path),))
        for top, folders, names in os.walk(self.apps):
            folders.sort()
            for path in (Path(top, name) for name in sorted(names) if name.endswith((".desktop", ".list"))):
                try:
                    found.append((str(path), re.sub(rb"(?m)^Icon\s*=.*$", b"", path.read_bytes())))
                except OSError:
                    found.append((str(path),))
        desktops = [d.lower() for d in os.environ.get("XDG_CURRENT_DESKTOP", "").split(":") if d]
        lists = ["mimeapps.list"] + [d + "-mimeapps.list" for d in desktops]
        for root in GLib.get_system_data_dirs():
            for name in ("mimeinfo.cache", "defaults.list", *lists):
                add(Path(root) / "applications" / name)
        for root in (GLib.get_user_config_dir(), *GLib.get_system_config_dirs()):
            for name in lists:
                add(Path(root) / name)
        return digest(repr(found).encode())

    def _pins(self, add, remove, state):
        """Write {type: app} lines to the [Default Applications] group of the user's applications/mimeapps.list and take
        out those of remove that still say what BetterIcon wrote, leaving the rest of the file as it is. That list ranks
        below ~/.config/mimeapps.list, so a default the user chooses later still wins. The record of kept defaults
        names a line before it is written, so a run that stops in between leaves nothing BetterIcon cannot take back,
        as it only ever removes a line that still says what it wrote. A group or a file BetterIcon made goes again once
        it holds nothing else."""
        path = self.apps / "mimeapps.list"
        if path.is_symlink():
            return
        keys, exists = GLib.KeyFile(), path.exists()
        try:
            if exists:
                keys.load_from_file(str(path), GLib.KeyFileFlags.KEEP_COMMENTS | GLib.KeyFileFlags.KEEP_TRANSLATIONS)
            mode = stat.S_IMODE(path.stat().st_mode) if exists else 0o644
        except (GLib.Error, OSError):
            return
        try:
            present, grouped = set(keys.get_keys(DEFAULT_GROUP)[0]), True
        except GLib.Error:
            present, grouped = set(), False
        pinned, edited = state["defaults"], False
        for kind, app in remove.items():
            try:
                if kind in present and list(keys.get_string_list(DEFAULT_GROUP, kind)) == [app]:
                    keys.remove_key(DEFAULT_GROUP, kind)
                    present.discard(kind)
                    edited = True
            except GLib.Error:
                continue
        written = {kind: app for kind, app in add.items() if kind not in present}
        if written:
            if not exists:
                state["list"] = True
            if not grouped:
                state["group"] = True
            save_json(self.kept, dict(state, defaults={**pinned, **written}))
            for kind, app in sorted(written.items()):
                keys.set_string_list(DEFAULT_GROUP, kind, [app])
                present.add(kind)
            edited = True
        try:
            if not present and state.get("group") and DEFAULT_GROUP in keys.get_groups()[0]:
                keys.remove_group(DEFAULT_GROUP)
                state.pop("group", None)
                edited = True
            if state.get("list") and not keys.get_groups()[0]:
                path.unlink(missing_ok=True)
                state.pop("list", None)
            elif edited:
                atomic(path, keys.to_data()[0].encode(), mode)
        except (GLib.Error, OSError):
            return
        state["defaults"] = {**{kind: app for kind, app in pinned.items() if kind not in remove}, **written}
        if state["defaults"]:
            save_json(self.kept, state)
        else:
            self.kept.unlink(missing_ok=True)
