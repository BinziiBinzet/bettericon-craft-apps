"""Read the bundled packs and interchange personal packs with Windows and Mac."""
import io
import json
import os
import re
import platform
import struct
import subprocess
import threading
import uuid
import zipfile
import zlib
from dataclasses import dataclass, field
from itertools import islice
from pathlib import Path
from xml.etree import ElementTree

from gi.repository import GdkPixbuf, GLib

import webp
from catalog import (APP_NAMES, CRAFT, CUSTOM, DEFAULT_ID, EXCLUDED, EXTRA_APPS, LEAD, VERSION, atomic, beyond_key, canonical,
                     custom_key, digest, further_formats, list_entries, load_json, log, reason, save_json, short_path,
                     spare, spelling, told_names)
from icon_themes import PNG

FORMATS = (".png", ".svg", ".ico", ".icns", ".jpg", ".jpeg", ".webp")
# The order a personal import tries one item's files in: WebP before a PNG of the same icon, then as before.
ORDER = (".webp", ".png", ".svg", ".ico", ".icns", ".jpg", ".jpeg")
LIMIT = 16 * 1024 * 1024
# Marks imported artwork for all of one app's file types until it is stored per format. A personal pack's artwork for the
# file types outside the list goes by the same mark in the editor, as "*PhotoCraft".
SHARED = "*"
# What Python has in place of the bytes of a file name that are no UTF-8. No file can be written with it.
UNWRITABLE = re.compile("[\ud800-\udfff]")
# A personal pack's image is named by the sha256 of its own bytes.
HASH = re.compile(r"[0-9a-f]{64}")
# The checksums any text names, and the starts of those that BetterIcon's file icons are named by (ProjectIcons._name).
NAMED = re.compile(r"(?<![0-9a-f])[0-9a-f]{64}(?![0-9a-f])")
NAMED_ICON = re.compile(r"bettericon-project-[a-z0-9]+-([0-9a-f]{16})(?![0-9a-f])")
# Why an item is left out, for a downloaded file that is not WebP and for a personal pack's image.
DAMAGED = "The artwork file is damaged or incomplete."
GONE = "The saved artwork is missing or damaged."
LOST = GONE + " Edit the pack to choose new artwork."
# What the pack editor calls artwork saved before packs kept the names of the files it came from, and artwork that is gone.
UNNAMED = "Saved artwork"
MISSING = "Missing or damaged"
# GdkPixbuf's loaders that tell a damaged pack file from a sound one, on a computer that has them. Its loader for .ico
# also refuses sound files, those that hold a PNG.
LOADERS = {".png": "png", ".svg": "svg"}
# Full decodes of pack files but WebP, which webp.verify keeps: by (path, size, mtime in ns), None or the cause.
_decoded = {}
# How large pictures are (side), by the same.
_sides = {}


def nothing_lost():
    """Pack.lost for a pack that has all of its artwork."""
    return {"icons": {}, "documents": {}, "app_files": {}, "unlisted": {}}


@dataclass
class Pack:
    id: str
    name: str
    author: str
    icons: dict = field(default_factory=dict)
    personal: bool = False

    # documents draws one file format. app_files draws every file type an app opens.
    documents: dict = field(default_factory=dict)
    status: str = "Local"
    can_apps: bool = True
    can_files: bool = False
    has_preview: bool = False
    app_files: dict = field(default_factory=dict)
    # The artwork in a published pack's FileTypes folder has a strip of its own.
    has_file_preview: bool = False
    # Items no file of which can be used, by list ("apps" or "files"): {display name: cause}, in display order.
    left_out: dict = field(default_factory=lambda: {"apps": {}, "files": {}})
    # The same items by the keys of the artwork above: {key: the checksum a personal pack's record names, or None}. The pack
    # has them, so what they drew stays as it is until their artwork can be used again: nothing is taken off for them, and
    # no other design takes their place.
    lost: dict = field(default_factory=nothing_lost)
    # Every file of each item of a published pack, best first: {(map, key): [paths]}.
    choices: dict = field(default_factory=dict)
    # {app: artwork} for the file types outside the list that app opens by default. A published pack names the apps
    # whose FileTypes art is published as <App>-files; a personal pack keeps such art from its import.
    unlisted: dict = field(default_factory=dict)
    # {item: the name of the file its artwork came from}, for a personal pack's editor. Its images are stored by checksum.
    names: dict = field(default_factory=dict)
    # Art for apps beyond ArtCraft's that are not added on this computer, by each app's key (catalog.custom_key): the app's
    # icon, and its art for the files it opens. {key: the image, or None for one that is not on this computer or can't be
    # used}. It stays with the pack, and is the app's art once the app is added: it is then among icons and unlisted.
    # others gives the ones that can be used now.
    beyond: dict = field(default_factory=dict)
    beyond_files: dict = field(default_factory=dict)
    # A published pack for people who customize icons beyond ArtCraft's. The lists show it only while that setting is on.
    expanded: bool = False

    @property
    def order(self):
        """Lists show the default first, then each author's packs together by name."""
        return (self.id != DEFAULT_ID, self.author.casefold(), self.name.casefold(), self.id)

    @property
    def rooted(self):
        """Whether this is a published pack that lies in its author's folder itself. It has no name of its own, so the
        helper calls it Root and lists show its author. A personal pack may be called Root like anything else."""
        return self.name == "Root" and not self.personal

    @property
    def short(self):
        """The name without the author's. A pack that has none of its own goes by the author. The folder of a published file
        type pack says so, as Skewd_filetypes does. Its list does too."""
        return self.author if self.rooted else self.name if self.personal else self.name.removesuffix("_filetypes")

    @property
    def gone(self):
        """The lost items of a personal pack as its editor and Packs.save name them: {item: checksum}, in display order."""
        items = {**self.lost["icons"], **self.lost["documents"],
                 **{SHARED + app: sha for app, sha in self.lost["unlisted"].items()}}
        order = [*self.left_out["apps"], *self.left_out["files"]]
        return {item: items[item] for item in sorted(items, key=lambda item: order.index(item_label(item)))}

    @property
    def lacking(self):
        """The items a downloaded pack leaves out as the editor of a copy names them: {item: cause}, in display order."""
        items = {item_label(item): item for item in (*self.lost["icons"], *self.lost["documents"],
                                                     *(SHARED + app for app in self.lost["app_files"]))}
        return {items[name]: cause for causes in self.left_out.values() for name, cause in causes.items() if name in items}

    def others(self, files=False):
        """{key: image} of the art for apps that are not added here, as far as it can be used now: their icons, or with files
        the art for the files they open."""
        return {key: art for key, art in (self.beyond_files if files else self.beyond).items() if art}

    def model(self):
        title = self.short
        if self.author and not self.rooted:
            title += " / " + self.author
        files = self.documents or self.app_files or self.unlisted or self.others(True)
        return dict(id=self.id, title=title, name=self.short, author=self.author, personal=self.personal, expanded=self.expanded,
                    default=self.id == DEFAULT_ID, status=self.status, canApps=self.can_apps, canFiles=self.can_files,
                    hasPreview=bool(self.has_preview or self.icons or self.others() or files),
                    # How many apps that are not added here the pack has an icon for: the page counts them. A published pack
                    # names them before it is downloaded.
                    beyond=len(self.others() if self.personal else self.beyond),
                    # The file type list shows a pack's file artwork. A pack of file artwork alone has one published strip.
                    hasFilePreview=bool(self.has_file_preview or (self.has_preview and not self.can_apps) or files))


def format_label(fmt):
    """Name one design by its extensions, as the Windows app does."""
    aliases = fmt.get("Aliases", [])
    if len(aliases) < 3:
        return ", ".join([fmt["Key"]] + aliases)
    return f"{fmt['Key']}, {aliases[0]} +{len(aliases) - 1}"


def app_name(craft):
    """An app's name as the status line writes it."""
    return APP_NAMES.get(craft, craft)


def writable(name):
    """A name as it can be shown and saved. One that an older system wrote, or a drive mounted with another encoding, can
    hold bytes that are no UTF-8."""
    return UNWRITABLE.sub("\ufffd", name)


def left_out_text(items):
    """'Left out: PhotoCraft, .pcraft and 2 more. {cause}' for the items one list leaves out ({name: cause}, in display
    order), with the cause of the first, or ''."""
    if not items:
        return ""
    names = list(items)
    shown = ", ".join(names[:3]) + (f" and {len(names) - 3} more" if len(names) > 3 else "")
    return f"Left out: {shown}. {items[names[0]]}"


def damaged_text(damaged, folder):
    """The status line's words for the personal packs Packs.reload could not read ({file name: pack name or ''}), or ''."""
    if not damaged:
        return ""
    packs = [f"“{name}” ({file})" if name else file for file, name in damaged.items()]
    shown = ", ".join(packs[:3]) + (f" and {len(packs) - 3} more" if len(packs) > 3 else "")
    if len(packs) == 1:
        return (f"A personal icon pack can’t be read, so it is left out: {shown}. "
                f"Its file stays as it is in {short_path(folder)}.")
    return (f"{len(packs)} personal icon packs can’t be read, so they are left out: {shown}. "
            f"Their files stay as they are in {short_path(folder)}.")


def item_label(craft):
    """An imported item as a message names it: 'ArtCraft Launcher', '.pcraft', or 'PhotoCraft files' for the artwork for
    all of an app's files."""
    return app_name(craft[1:]) + " files" if craft.startswith(SHARED) else app_name(craft)


def beyond_files(stem):
    """The key of the app beyond ArtCraft's whose files a FileTypes file name without its extension is for, or None: the
    app's name, exactly one ASCII space, underscore, dot or hyphen, then "files", in any case, as the catalog helper
    tests it (beyondFiles in Shared/packstore/catalog.go), with a name that custom_key gives a key no ArtCraft app has.
    Blender-files and blender_files are Blender's, whether or not Blender is added here."""
    named = re.fullmatch(r"(.+)[ _.-]files", stem.translate({0x17F: "s", 0x212A: "k"}), re.IGNORECASE | re.ASCII)
    # The fold keeps every letter's place, so the name is cut from the stem as it was written.
    key = custom_key(stem[:named.end(1)]) if named else None
    return key if key and beyond_key(key) else None


def all_files(stem, craft):
    """Whether a FileTypes file name without its extension opts its app's art in to the file types outside the list:
    <App>, exactly one ASCII space, underscore, dot or hyphen, then "files", in any case, as the catalog helper tests it
    (craftApp.files in Shared/packstore/catalog.go). The app's name is spelled as the catalog reads it: its words with
    any spaces, underscores or hyphens between them, as in ArtCraft_Launcher. Only ASCII letters fold, plus the long s
    and the Kelvin sign, which Go's case folding also takes for s and k; no Unicode space counts."""
    spelled = spelling(craft, "[ _-]*")
    folded = stem.translate({0x17F: "s", 0x212A: "k"})
    return re.fullmatch(spelled + "[ _.-]files", folded, re.IGNORECASE | re.ASCII) is not None


def words(stem):
    """A file name without its extension and without what can stand between its words, to tell one image in several formats from
    two images."""
    return re.sub("[ _.-]", "", stem.lower())


def art_folder(path):
    """The FileTypes or Beyond folder an image of a pack is in, as it is written there, or ''. The inner one counts."""
    return next((part for part in reversed(path.parts[:-1]) if part.casefold() in ("filetypes", "beyond")), "")


def artwork_owner(path, formats):
    """Whose artwork an image of a pack is, by its path in the pack: (the item, whether it is art for all of the app's files).
    The item is an ArtCraft app, the key of another app, a file type listed in formats, or SHARED and an app for the art
    of the files that app opens; None for an image that is not used. Only the path and ArtCraft's own apps tell, never the
    apps that are added here, so a pack means the same on every computer. The other platforms and the catalog helper have
    the same rule (Shared/packstore/testdata/artwork-names.json)."""
    stem, folder = path.stem, art_folder(path).casefold()
    # An image whose name has a word such as setup or help is not the app's icon.
    own = None if EXCLUDED.search(stem) else canonical(stem)
    if folder == "filetypes":
        # An extension names one format.
        key = "." + stem.lstrip(".").lower()
        if key in formats:
            return key, False
        # PhotoCraft-files is the art for all of PhotoCraft's files. What stands before "files" is an app's whole name, so
        # "PhotoCraft with Roodini-files" is not PhotoCraft's.
        app = next((craft for craft in list(CRAFT) if craft not in CUSTOM and all_files(stem, craft)), None) or beyond_files(stem)
        if app:
            return SHARED + app, True
        # Any other name that starts with an ArtCraft app, such as PhotoCraft-PSD, is that app's icon for its listed formats.
        return SHARED + own if own else None, False
    if folder == "beyond":
        # A pack's Beyond folder holds its art for apps beyond ArtCraft's, each image named for its app, as
        # Beyond/Blender.png. The pack's own folder is for ArtCraft's apps alone.
        key = custom_key(stem)
        return key if key and beyond_key(key) else None, False
    return own, False


def unused_text(images, formats):
    """'Not used: Blender.png, Holiday.png and 2 more. Icons for other apps go in a folder named Beyond.' for the images of an
    imported pack that it has no use for ([path in the pack]), with what the first one needs, or ''."""
    rows = []
    for path in images:
        folder, key = art_folder(path), custom_key(path.stem)
        # Whose it would be. Outside FileTypes such an image gave way to another one of that app's.
        owner = artwork_owner(path, formats)[0]
        if key is None or owner and folder.casefold() == "beyond":
            hint = ""
        elif folder.casefold() == "filetypes":
            hint = "Artwork for an app’s files is named like PhotoCraft-files.png."
        elif folder:
            hint = "Icons for ArtCraft apps go in the pack’s own folder."
        elif "." + path.stem.lower() in formats or artwork_owner(Path("FileTypes", path.name), formats)[1]:
            hint = "Artwork for file types goes in a folder named FileTypes."
        elif owner or beyond_key(key) and not canonical(path.stem):
            hint = "Icons for other apps go in a folder named Beyond."
        else:
            hint = "Icons for ArtCraft apps are named like PhotoCraft.png."
        rows.append((folder != "", writable(folder + "/" + path.name if folder else path.name), hint))
    if not rows:
        return ""
    # Those beside the folders first: that is where an icon for another app is put by mistake.
    rows.sort(key=lambda row: (row[0], row[1].casefold(), row[1]))
    names = [name for _, name, _ in rows]
    shown = ", ".join(names[:2]) + f" and {len(names) - 2} more" if len(names) > 2 else " and ".join(names)
    return f"Not used: {shown}. {rows[0][2]}".rstrip()


def pack_sizes(path, readable=True):
    """{pack id: download size in bytes} from the installer's pack-sizes.tsv, which macOS/pack-sizes.py writes from the
    pack artwork for its catalog. A download fetches one twin per icon: column 2 is the size where this computer reads
    WebP, column 4, where the table has it, the size where it can't. A pack the table does not list has no known size."""
    sizes = {}
    try:
        text = Path(path).read_text(encoding="utf-8")
    except (OSError, ValueError):
        return sizes
    for line in text.splitlines():
        fields = line.split("\t")
        if not line.startswith("#") and len(fields) >= 2 and fields[1].isdigit():
            plain = not readable and len(fields) >= 4 and fields[3].isdigit()
            sizes[fields[0]] = int(fields[3] if plain else fields[1])
    return sizes


def image_bytes(data, ext):
    if ext == ".webp":
        # The shared byte rule, then a full decode. A PNG named .webp is refused like any other file that is not WebP.
        return webp.png(data)
    if not data or len(data) > LIMIT or ext not in FORMATS:
        raise ValueError("Choose an image of 16 MB or less.")
    if ext == ".svg":
        if re.search(br"<!DOCTYPE|<!ENTITY", data, re.I):
            raise ValueError("Choose a self-contained static SVG.")
        try:
            root = ElementTree.fromstring(data)
        except (ElementTree.ParseError, LookupError, ValueError) as exc:
            # A LookupError or ValueError comes from an encoding the file names that Python can't read.
            raise ValueError("The SVG file is damaged or incomplete.") from exc
        for node in root.iter():
            if node.tag.split("}")[-1] in ("script", "foreignObject", "image", "style", "animate", "set"):
                raise ValueError("Choose a self-contained static SVG.")
            for attr, value in node.attrib.items():
                if (attr.split("}")[-1] == "href" and not value.startswith("#")) or re.search(r"(?:url\s*\(\s*['\"]?\s*[^#\s'\"]|@import)", value, re.I):
                    raise ValueError("External SVG resources are unsupported.")
    loader = GdkPixbuf.PixbufLoader.new()
    invalid = []
    def bounded(loader, w, h):
        if min(w, h) < 1 or max(w, h) > 4096 or w * h > 4096 ** 2:
            invalid.append(True)
            loader.set_size(1, 1)
    loader.connect("size-prepared", bounded)
    try:
        loader.write(data)
        loader.close()
    except GLib.Error as exc:
        raise ValueError("The image could not be opened.") from exc
    pixbuf = loader.get_pixbuf()
    if invalid or pixbuf is None:
        raise ValueError("Choose artwork up to 4096 × 4096 pixels.")
    if ext == ".png" and loader.get_format().get_name() == "png":
        return data
    return bytes(pixbuf.save_to_bufferv("png", [], [])[1])


def artwork(path):
    """The bytes of an artwork file as it is."""
    if path.is_symlink() or not path.is_file() or path.stat().st_size > LIMIT:
        raise ValueError("Choose a regular artwork file up to 16 MB.")
    return path.read_bytes()


def read_image(path):
    return image_bytes(artwork(path), path.suffix.lower())


def stored_image(path):
    """A pack's artwork as PNG data, for use. An image BetterIcon stored itself counts whatever its size: the limit is for
    files that are chosen, and a large WebP grows as it is stored."""
    path = Path(path)
    if path.suffix == ".png" and HASH.fullmatch(path.stem) and path.is_file() and not path.is_symlink():
        data = path.read_bytes()
        if digest(data) == path.stem:
            return data
    return read_image(path)


def scaled(path, size=None):
    """A pack image as a GdkPixbuf, scaled to fit size by size when size is given, keeping its shape. WebP goes through
    BetterIcon's own decoder, so no GdkPixbuf WebP loader is needed. Raises ValueError, OSError or GLib.Error."""
    path = Path(path)
    if path.suffix.lower() != ".webp":
        if size:
            return GdkPixbuf.Pixbuf.new_from_file_at_scale(str(path), size, size, True)
        return GdkPixbuf.Pixbuf.new_from_file(str(path))
    image = webp.pixbuf(path.read_bytes())
    if size:
        width, height = image.get_width(), image.get_height()
        factor = min(size / width, size / height)
        image = image.scale_simple(max(1, round(width * factor)), max(1, round(height * factor)),
                                   GdkPixbuf.InterpType.HYPER)
    return image


def side(path):
    """The longer side of a picture in pixels, as its file says: a drawing is as large as artwork can be. 0 for one that can't be read."""
    path = Path(path)
    if path.suffix.lower() == ".svg":
        return webp.MAX_SIDE
    try:
        state = _state(path)
        if state not in _sides:
            with path.open("rb") as stream:
                head = stream.read(30)
            if path.suffix.lower() == ".webp":
                size = webp.header(head, state[1])[1:]
            elif head[:8] == PNG and len(head) == 30:
                # A PNG says it at its start. GdkPixbuf takes over a millisecond for a large one, and the window waits for all of them.
                size = struct.unpack(">II", head[16:24])
            else:
                size = GdkPixbuf.Pixbuf.get_file_info(str(path))[1:]
            _sides[state] = max(0, *size)
        return _sides[state]
    except OSError:
        return 0


def draws(data):
    """Whether GdkPixbuf's loader, which GTK reads icons with, draws an image whole."""
    loader = GdkPixbuf.PixbufLoader.new()
    try:
        loader.write(data)
        loader.close()
    except GLib.Error:
        return False
    return loader.get_pixbuf() is not None and (data[:8] != PNG or _rows_there(data))


def _rows_there(png):
    """Whether a PNG the loader accepted holds its whole picture. The loader draws what there is of one that was cut short.
    One that lacks only what follows the picture, such as its end mark or the last checksum, is still whole."""
    at, stream = 8, []
    while at + 8 <= len(png):
        size, kind = int.from_bytes(png[at:at + 4], "big"), png[at + 4:at + 8]
        if kind == b"IEND":
            return True
        if kind == b"IDAT":
            stream.append(png[at + 8:at + 8 + size])
        at += 12 + size
    # Without the end mark the rows are counted: each is a filter byte and its pixels, in one pass or in Adam7's seven.
    width, height, depth, color, _, _, interlaced = struct.unpack(">IIBBBBB", png[16:29])
    bits, total = depth * {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}[color], 0
    for left, top, right, down in (((0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2),
                                    (0, 1, 1, 2)) if interlaced else ((0, 0, 1, 1),)):
        across, rows = (width - left + right - 1) // right, (height - top + down - 1) // down
        total += rows * (1 + (across * bits + 7) // 8) if across > 0 and rows > 0 else 0
    try:
        return len(zlib.decompressobj().decompress(b"".join(stream), total)) == total
    except zlib.error:
        return False


def _state(path):
    """What tells one state of a file from a later one."""
    info = os.stat(path)
    return str(path), info.st_size, info.st_mtime_ns


def verify_file(path):
    """Decode a downloaded pack file in full, once while it stays the same: None when it can be used, or its cause."""
    path = Path(path)
    if path.suffix.lower() == ".webp":
        return webp.verify(path)
    try:
        state = _state(path)
    except OSError:
        return DAMAGED
    if state not in _decoded:
        judged = LOADERS.get(path.suffix.lower()) in {f.get_name() for f in GdkPixbuf.Pixbuf.get_formats()}
        try:
            _decoded[state] = DAMAGED if judged and not draws(path.read_bytes()) else None
        except OSError:
            return DAMAGED
    return _decoded[state]


def file_verdict(path):
    """Whether a downloaded pack file can be used as far as is known without decoding it now: None, or its cause."""
    path = Path(path)
    if path.suffix.lower() == ".webp":
        return webp.verdict(path)
    try:
        return _decoded.get(_state(path))
    except OSError:
        return DAMAGED


def row_files(row):
    """The files the helper lists for a pack: each item's own, then the ones that can stand in for it."""
    fallbacks = row.get("Fallbacks") or {}
    # A pack's art for an app that is not added is named without a file until the pack is downloaded.
    for name in ("Icons", "FileIcons", "AppFileIcons", "BeyondIcons", "BeyondFileIcons"):
        for first in (row.get(name) or {}).values():
            if first:
                yield first
                yield from fallbacks.get(first, [])


def zip_member(archive, item):
    """One file of an imported ZIP or folder. Raises ValueError with a readable cause."""
    try:
        return archive.read(item)
    except Exception as exc:  # noqa: BLE001 - zipfile passes on whatever the way the file is packed raises
        raise ValueError("The file can’t be read. It is damaged or protected with a password.") from exc


class Packs:
    def __init__(self, resources, data):
        self.store = data / "personal"
        # The images of every personal pack, each named by its checksum, so packs that share one store it once.
        self.images = self.store / "images"
        # The personal packs the last reload could not read: {file name: pack name or ''}.
        self.damaged = {}
        # Full reads of stored images, by their state: whether the image still is what its name says, or draws whole.
        self._intact = {}
        # The images BetterIcon took out of use itself (see _mark), and a lock held while the records or the images
        # change: packs are removed on the main thread, and saved and cleaned up after on the worker.
        self.unused = data / "unused-artwork.json"
        self._changing = threading.Lock()
        # For each published pack whose files all were fine when they were last read in full, what they were like then (verify).
        self.verified_file = data / "verified-packs.json"
        try:
            self.verified = dict(load_json(self.verified_file, {}))
        except (OSError, ValueError, TypeError):
            self.verified = {}
        self.resources = resources
        self.cache = data / "pack-cache"
        arch = {"x86_64": "amd64", "aarch64": "arm64"}.get(platform.machine(), platform.machine())
        self.helper = resources / ("packstore-" + arch)
        # BetterIcon's own file types, then those main's list adds (use_published_formats).
        self.own_formats = {f["Key"]: f for f in json.loads((resources / "Catalog/ProjectFileTypes.json").read_text())}
        self.formats = dict(self.own_formats)
        self.use_published_formats()
        # Each published pack's download size, for the offer a new installation makes.
        self.sizes = pack_sizes(resources / "Catalog/pack-sizes.tsv", webp.available())
        # The packs being downloaded now, each with an event set when its download ends (see acquire).
        self._acquiring, self._acquiring_lock = {}, threading.Lock()
        self.rows = []
        self.use_catalog(self.run("list"))

    def use_published_formats(self):
        """The file types: BetterIcon's own, then those main's list adds, as the catalog helper last kept it
        (further_formats). The dictionary changes in place, since ProjectIcons holds it too. Returns whether it changed."""
        formats = {**self.own_formats, **further_formats(self.own_formats, list_entries(self.cache / "published" / "ProjectFileTypes.json"))}
        if formats == self.formats:
            return False
        self.formats.clear()
        self.formats.update(formats)
        return True

    def run(self, action, *args, readable=None):
        """The helper's answer. It is told whether this computer reads WebP (or readable says): a download then fetches
        one twin per icon, the WebP where it can and the PNG where it can't, and a pack downloaded counts as such."""
        if readable is None:
            readable = webp.available()
        # The helper also gives icons to the further apps ArtCraft Launcher's catalog names, and to the apps the user
        # added beyond ArtCraft's: their art is then among each pack's own.
        env = dict(os.environ, BETTERICON_WEBP_READABLE="1" if readable else "0", BETTERICON_APPS="\n".join(EXTRA_APPS),
                   BETTERICON_CUSTOM_APPS=told_names())
        proc = subprocess.run([self.helper, self.resources, self.cache, action, *args],
                              capture_output=True, text=True, encoding="utf8", env=env)
        if proc.returncode:
            raise ValueError(proc.stderr.strip() or "Could not read the list of icon packs.")
        return json.loads(proc.stdout)

    def _webp_fails(self, rows, key):
        """Whether a downloaded WebP of this pack fails its full decode while its icon has no other file here, so that its
        PNG twin, which a download where this computer reads WebP leaves out, must be fetched."""
        rows = [row for row in rows if row.get("ID") == key or key in row.get("PreviousIDs", [])]
        self.verify(rows)
        for row in rows:
            fallbacks = row.get("Fallbacks") or {}
            for name in ("Icons", "FileIcons", "AppFileIcons"):
                for first in (row.get(name) or {}).values():
                    if Path(first).suffix.lower() == ".webp" and not fallbacks.get(first):
                        if webp.verdict(first) not in (None, webp.NO_DECODER):
                            return True
        return False

    def acquire(self, key):
        """Download one pack through the helper's acquire and return the helper's list. The offer's downloads run beside
        the user's work, so two downloads of one pack never run together: a pack chosen while another thread fetches
        it waits for that download and then only lists, and downloads it itself only when that download failed."""
        while True:
            with self._acquiring_lock:
                running = self._acquiring.get(key)
                if running is None:
                    running = self._acquiring[key] = threading.Event()
                    break
            running.wait()
            rows = self.run("list")
            if any(row.get("ID") == key and row.get("Status") == "Downloaded" for row in rows):
                return rows
        try:
            rows = self.run("acquire", key)
            # A WebP twin that fails its full decode gives way to its PNG twin, which the download left out: fetch the
            # pack's PNG twins now. The helper keeps the files it has, so only those are fetched.
            if self._webp_fails(rows, key):
                rows = self.run("acquire", key, readable=False)
            return rows
        finally:
            with self._acquiring_lock:
                self._acquiring.pop(key, None)
            running.set()

    def forget(self, key):
        """Remove pack's Clear local copy: have the helper delete every download of the pack and its receipt, so it is
        listed as Download again, and return the helper's list. A download of the pack that is running is waited for
        first, and one that starts meanwhile waits, as in prune."""
        while True:
            with self._acquiring_lock:
                running = self._acquiring.get(key)
                if running is None:
                    running = self._acquiring[key] = threading.Event()
                    break
            running.wait()
        try:
            return self.run("forget", key)
        finally:
            with self._acquiring_lock:
                self._acquiring.pop(key, None)
            running.set()

    def prune(self, keys):
        """Have the helper remove the earlier downloads of these packs, which the download now in use supersedes, and
        return {pack: cause} for the packs where that failed. An update is a new download beside the earlier one. The
        earlier one stays until the list the update returned is in use, because the windows show its files until then,
        and a WebP of the update that fails its full decode makes acquire take the PNG files from it. So this is called
        after use_rows. A pack being downloaded now is left alone, since that download may be taking files from the
        earlier one: its own list brings the next call. A download of a pack that starts meanwhile waits."""
        failed = {}
        for key in keys:
            with self._acquiring_lock:
                if key in self._acquiring:
                    continue
                running = self._acquiring[key] = threading.Event()
            try:
                self.run("prune", key)
            except (OSError, ValueError) as exc:
                failed[key] = str(exc)
            finally:
                with self._acquiring_lock:
                    self._acquiring.pop(key, None)
                running.set()
        return failed

    def sweep(self):
        """Have the helper remove, for every pack, the earlier downloads that its download in use supersedes: what an
        update left behind before BetterIcon removed such downloads itself. Asked once after a start. Returns False,
        having removed nothing, while any pack is being downloaded, so the caller asks again later. While the helper
        works, a download of any pack waits, as in prune."""
        with self._acquiring_lock:
            if self._acquiring:
                return False
            running = threading.Event()
            held = [row["ID"] for row in self.rows]
            for key in held:
                self._acquiring[key] = running
        try:
            self.run("prune")
        finally:
            with self._acquiring_lock:
                for key in held:
                    if self._acquiring.get(key) is running:
                        del self._acquiring[key]
            running.set()
        return True

    def use_rows(self, rows, keys):
        """Take these packs' rows from a list the helper gave after downloading them, and keep every other row, and the pack
        made of it, as it is. Downloads run beside each other, and a list taken during one does not show the pack that one
        fetches yet, so a list that arrives later must not take back what an earlier one showed."""
        fresh = {row["ID"]: row for row in rows if row["ID"] in keys}
        built = {key: self.build(row) for key, row in fresh.items()}
        self.previous_ids.update({old: key for key, row in fresh.items() for old in row.get("PreviousIDs", [])})
        self.rows = [fresh.pop(row["ID"], row) for row in self.rows] + list(fresh.values())
        self.builtin, self.all = {**self.builtin, **built}, {**self.all, **built}

    def use_catalog(self, rows, built=None):
        """The helper's pack list, with the file each item uses: the first of its files, best first, that can be used.
        A WebP counts as it was last judged (see webp.verdict), so a list taken again after verify on the worker
        thread gives way to a PNG twin when a WebP fails its full decode. built: the packs of these rows, {ID: Pack}, where
        a thread has made them already (build)."""
        self.rows = rows
        default = Pack(DEFAULT_ID, "ArtCraft default", "", status="Default", can_files=True)
        builtin = {DEFAULT_ID: default}
        self.previous_ids = {old: row["ID"] for row in rows for old in row.get("PreviousIDs", [])}
        for row in rows:
            builtin[row["ID"]] = built[row["ID"]] if built else self.build(row)
        self.builtin = builtin
        self.reload()

    def use_pack(self, pack):
        """One pack built again, with every other pack as it was. Both dictionaries are replaced whole, as use_catalog and
        reload replace them, so code holding the earlier ones keeps a consistent view."""
        if pack.id not in self.all:
            return
        if not pack.personal:
            self.builtin = {**self.builtin, pack.id: pack}
        self.all = {**self.all, pack.id: pack}

    def build(self, row):
        """The Pack for one row of the helper's list. It touches no state of Packs, so the worker thread can ask too."""
        fallbacks = row.get("Fallbacks") or {}
        choices, left = {}, {"apps": {}, "files": {}}

        def resolve(kind, paths, group, name):
            chosen = {}
            for key, first in paths.items():
                candidates = [first] + [c for c in fallbacks.get(first, []) if isinstance(c, str)]
                choices[(kind, key)] = [Path(c) for c in candidates]
                cause = None
                for candidate in candidates:
                    found = file_verdict(candidate)
                    if found is None:
                        chosen[key] = Path(candidate)
                        break
                    cause = cause or found
                else:
                    left[group][name(key)] = (self._order(kind, key), cause)
            return chosen

        icons = resolve("Icons", row["Icons"], "apps", app_name)
        documents = resolve("FileIcons", row["FileIcons"], "files", lambda key: key)
        app_files = resolve("AppFileIcons", row["AppFileIcons"], "files", lambda app: app_name(app) + " files")
        # The opt-in counts only with the app's art on this computer: a pack not downloaded yet lists its apps already.
        opted = row.get("UnlistedFileIconApps") or []
        unlisted = {app: app_files[app] for app in opted if app in app_files}

        def without(paths, chosen):
            return dict.fromkeys(key for key in paths if key not in chosen)
        lost = dict(icons=without(row["Icons"], icons), documents=without(row["FileIcons"], documents),
                    app_files=without(row["AppFileIcons"], app_files),
                    unlisted=without((app for app in opted if app in row["AppFileIcons"]), unlisted))

        def kept(paths):
            """The pack's art for apps that are not added here: for each app the first of its files that can be used."""
            found = {}
            for key, first in (paths or {}).items():
                candidates = [first] + [c for c in fallbacks.get(first, []) if isinstance(c, str)] if first else []
                found[key] = next((Path(c) for c in candidates if file_verdict(c) is None), None)
            return found
        return Pack(row["ID"], row["Name"], row["Author"], icons, documents=documents, status=row["Status"],
                    can_apps=row["CanApps"], can_files=row["CanFiles"], has_preview=row["HasPreview"],
                    app_files=app_files, has_file_preview=row.get("HasFilePreview", False), left_out=self._ordered(left),
                    lost=lost, choices=choices, unlisted=unlisted, beyond=kept(row.get("BeyondIcons")),
                    beyond_files=kept(row.get("BeyondFileIcons")), expanded=row.get("Expanded") is True)

    @staticmethod
    def _ordered(left):
        """The items left out of each list, {name: (place, cause)}, as {name: cause} in display order."""
        return {group: {name: cause for name, (_, cause) in sorted(items.items(), key=lambda item: item[1][0])}
                for group, items in left.items()}

    def _order(self, kind, key):
        """Where a left-out item stands in its list: ArtCraft Launcher first and the other apps by name, and in the file
        list each app's art for all its files before its formats', apps by name, as the previews show them."""
        if kind == "Icons":
            return (key != LEAD, key.casefold(), 0)
        if kind == "AppFileIcons":
            return (key.casefold(), 0, 0)
        keys = list(self.formats)
        app = self.formats.get(key, {}).get("Application", "")
        return (app.casefold(), 1, keys.index(key) if key in keys else len(keys))

    def verify(self, rows):
        """Decode every file of rows in full, once while it stays the same, on the worker thread. The next use_catalog
        then gives way to the next file of an item whose first one fails, and leaves out an item none of whose files can
        be used. The user waits for the last file. So a pack whose files are all fine is noted with their size and time, and
        while they stay so this version of BetterIcon decodes none of them again, after a restart either."""
        for row in rows or ():
            files, like = list(dict.fromkeys(row_files(row))), ""
            try:
                like = digest(repr([VERSION, webp.decoder(), *map(_state, files)]).encode())
            except OSError:
                pass
            if self.verified.get(row["ID"]) != like or self.incomplete(row):
                found = None if any(webp.side_by_side(verify_file, files)) else like
                if self.verified.get(row["ID"]) != found:
                    self.verified[row["ID"]] = found
                    try:
                        save_json(self.verified_file, self.verified)
                    except OSError:
                        # It is read again after the next start.
                        pass

    def incomplete(self, row):
        """Whether verify found a file of this download that can't be used. acquire then fetches the ones that no longer
        hold what was published and keeps the others."""
        return any(file_verdict(file) not in (None, webp.NO_DECODER) for file in row_files(row))

    def preview(self, pack, file_list=False):
        """The hover strip for a pack: its app icons, or in the file type list its file artwork."""
        # Art for apps that are not added here stands in where the pack has nothing else.
        if file_list:
            # A pack of file artwork alone has one published strip. A mixed pack has one for its FileTypes folder.
            # The file type list shows strips only, so the first asks for its strip by name.
            if pack.has_file_preview or (pack.has_preview and not pack.can_apps):
                try:
                    return self.run("preview", pack.id, "files" if pack.has_file_preview else "strip")
                except ValueError:
                    # A strip that cannot be fetched gives way to the pack's own artwork when it is here.
                    if not (pack.documents or pack.app_files):
                        raise
            files = [tile["path"] for tile in self.file_tiles(pack)] or list(pack.others(True).values())
        elif pack.has_preview:
            return self.run("preview", pack.id)
        else:
            art = pack.icons or pack.others() or pack.documents or pack.app_files or pack.others(True)
            files = [art[k] for k in sorted(art, key=lambda k: (k != LEAD, k))]
        # One that can't be read leaves its place to the next.
        files = list(islice(filter(self.usable, files), 3))
        if not files:
            return None
        identity = "\n".join(f"{f}:{f.stat().st_mtime_ns}" for f in files)
        path = self.cache / "local-previews" / (digest(identity.encode()) + ".png")
        if not path.is_file():
            strip = GdkPixbuf.Pixbuf.new(GdkPixbuf.Colorspace.RGB, True, 8, len(files) * 70 - 6, 64)
            strip.fill(0)
            for index, source in enumerate(files):
                image = scaled(source, 64)
                width, height = image.get_width(), image.get_height()
                image.copy_area(0, 0, width, height, strip, index*70 + (64-width)//2, (64-height)//2)
            atomic(path, bytes(strip.save_to_bufferv("png", [], [])[1]))
        return str(path)

    def file_art(self, pack):
        """The designs shown in the picker and copied for editing."""
        art = {key: pack.documents.get(key) or (pack.app_files.get(f["Application"]) if not f.get("Fallback") and
                                                key not in pack.lost["documents"] else None)
               for key, f in self.formats.items()}
        return {key: path for key, path in art.items() if path}

    def file_summary(self, pack):
        """What a pack that draws no listed file type has, for its line in Manage Icons, worded as on the Mac: "Other LightCraft
        files", or, when all of it is for the files of apps that are not added here, "Files of 2 other apps": Apply file icons,
        which this line turns on, offers to add them. None for any other pack: its line counts the file types."""
        if self.file_art(pack):
            return None
        apps = sorted((app_name(app) for app in pack.unlisted), key=str.casefold)
        if not apps:
            found = len(pack.others(True))
            return f"Files of {found} other app{'' if found == 1 else 's'}" if found else None
        return f"Other files of {len(apps)} apps" if len(apps) > 2 else "Other " + " and ".join(apps) + " files"

    def file_tiles(self, pack):
        """The designs in a file type pack, by app: the one for all of an app's files, then each format's own."""
        drawn, own = [f for key, f in self.formats.items() if key in pack.documents], {**pack.documents, **pack.lost["documents"]}
        tiles = []
        for app in sorted(set(pack.app_files) | set(pack.unlisted) | {f["Application"] for f in drawn}, key=str.casefold):
            if app in pack.app_files or app in pack.unlisted:
                covered = [format_label(f) for key, f in self.formats.items() if f["Application"] == app and key not in own
                           and f.get("Fallback") not in own] if app in pack.app_files else []
                other = ["Other file types " + app_name(app) + " opens by default"] if app in pack.unlisted else []
                tiles.append(dict(name=app_name(app), hint="\n".join([app_name(app) + " files"] + covered + other),
                                  path=pack.app_files.get(app) or pack.unlisted[app]))
            for f in drawn:
                if f["Application"] == app:
                    tiles.append(dict(name=f["Key"], hint=format_label(f) + "\n" + app_name(app),
                                      path=pack.documents[f["Key"]]))
        return tiles

    def reload(self):
        """The personal packs, read again. Each record stands for itself: one that can't be read costs only its own pack.
        It is noted in damaged, and its file stays as it is."""
        packs, damaged = dict(self.builtin), {}
        for path in sorted(self.store.glob("*.json")):
            try:
                pack = self.personal(path)
                packs[pack.id] = pack
            except (OSError, ValueError, RecursionError) as exc:
                if path.name not in self.damaged:
                    log(f"BetterIcon: the personal pack {path.name} can't be read:", reason(exc))
                damaged[path.name] = self._name_in(path)
        # Replaced whole, so a reader on another thread never sees a list being filled.
        self.all, self.damaged = packs, damaged

    def personal(self, path, verify=False):
        """The pack a personal record describes. Raises ValueError or OSError when the file is no such record: an object
        with a text name and author, whose icons give the apps and file types known here the checksums of their images.
        An item whose image is gone or damaged is left out, as in a downloaded pack. verify reads every image in full to
        tell, once while it stays the same. Without it, what an earlier look found counts."""
        meta = load_json(path, None)
        icons = meta.get("icons") if isinstance(meta, dict) else None
        if not isinstance(icons, dict) or not all(isinstance(meta.get(field), str) for field in ("Name", "Author")):
            raise ValueError("It is no icon pack's record.")
        every = icons
        icons = {craft: sha for craft, sha in icons.items() if craft in CRAFT or craft in self.formats}
        if not all(isinstance(sha, str) and HASH.fullmatch(sha) for sha in icons.values()):
            raise ValueError("It names artwork that is none of BetterIcon's.")
        stored, names = meta.get("unlistedFiles"), meta.get("names")
        # A pack stored by an earlier version has no such art, so it never themes file types outside the list.
        others = {app: sha for app, sha in stored.items() if app in CRAFT and isinstance(sha, str) and HASH.fullmatch(sha)} \
            if isinstance(stored, dict) else {}
        apps = {k: v for k, v in icons.items() if k in CRAFT}
        docs = {k: v for k, v in icons.items() if k in self.formats}
        left, lost = {"apps": {}, "files": {}}, nothing_lost()

        def images(kind, items, group, name, art):
            found = {}
            for key, sha in items.items():
                if self.intact(self.images / (sha + ".png"), verify):
                    found[key] = self.images / (sha + ".png")
                else:
                    left[group][name(key)], lost[art][key] = (self._order(kind, key), LOST), sha
            return found

        def kept(items):
            """The record's art for apps beyond ArtCraft's that are not added here: {key: image, or None for one that is
            gone or damaged}. The record keeps it under the app's key, as it keeps an added app's, and an export carries
            it."""
            found = {}
            for key, sha in (items.items() if isinstance(items, dict) else ()):
                if key not in CRAFT and beyond_key(key) and isinstance(sha, str) and HASH.fullmatch(sha):
                    image = self.images / (sha + ".png")
                    found[key] = image if self.intact(image, verify) else None
            return found
        beyond, beyond_docs = kept(every), kept(stored)
        # The pack can be chosen for apps when it has an icon for any app, and for files when it has art for any files,
        # whether or not those apps are added here.
        return Pack("Personal/" + path.stem, meta["Name"], meta["Author"], images("Icons", apps, "apps", app_name, "icons"), True,
                    images("FileIcons", docs, "files", str, "documents"), can_apps=bool(apps or beyond),
                    can_files=bool(docs or others or beyond_docs),
                    unlisted=images("AppFileIcons", others, "files", lambda app: app_name(app) + " files", "unlisted"),
                    left_out=self._ordered(left), lost=lost,
                    names={k: v for k, v in names.items() if isinstance(v, str)} if isinstance(names, dict) else {},
                    beyond=beyond, beyond_files=beyond_docs)

    def record(self, pack):
        """Where a personal pack is stored."""
        return self.store / (pack.id.split("/")[1] + ".json")

    def checked(self, pack, full=True):
        """A personal pack with every image read in full, so one that is damaged is left out before the pack is used. full: False
        where only its record is asked about. Raises ValueError when that can't be read any more."""
        try:
            return self.personal(self.record(pack), verify=full)
        except (OSError, ValueError, RecursionError) as exc:
            log(f"BetterIcon: the personal pack {self.record(pack).name} can't be read:", reason(exc))
            raise ValueError(f"{pack.model()['title']} can’t be read. Its file is {short_path(self.record(pack))}.") from exc

    @staticmethod
    def _name_in(path):
        """The pack's name in a record that can't be read, when that much of it still can, or ''."""
        try:
            found = re.search(r'"Name":\s*("(?:[^"\\]|\\.)*")', path.read_text(encoding="utf-8", errors="replace"))
            return json.loads(found.group(1))[:64] if found else ""
        except (OSError, ValueError):
            return ""

    def intact(self, image, full=False):
        """Whether a stored image is there and whole: as far as is known, or with full by reading it, once while it stays the
        same. It is whole when it holds what its name is the checksum of, and also when it still draws whole without."""
        try:
            state = _state(image)
            if full and state not in self._intact:
                data = image.read_bytes()
                self._intact[state] = digest(data) == image.stem or draws(data)
        except OSError:
            return False
        return state[1] > 0 and self._intact.get(state, True)

    def usable(self, file):
        """Whether a pack's file can be drawn, by a look at the whole of it, on a worker thread."""
        file = Path(file)
        return self.intact(file, True) if file.parent == self.images else verify_file(file) is None

    def file_name(self, source):
        """The name of the file an item's artwork comes from, as it can be shown and saved, or None where the artwork itself
        does not tell: bytes, and an image stored under its checksum."""
        return None if isinstance(source, bytes) or Path(source).parent == self.images else writable(Path(source).name)

    def known(self, item):
        """Whether a pack can have artwork for an item: an app, a listed file type, or SHARED and an app for that app's
        artwork for the file types outside the list."""
        return item.removeprefix(SHARED) in CRAFT or item in self.formats

    def save(self, name, author, files, editing=None, unlisted=None, reload=True, names=None, lost=None):
        """Store a personal pack and return its key. unlisted maps an app to its art for the file types outside the list,
        names an item to the name of the file its artwork came from, where file_name can't tell, and lost the items whose
        artwork is gone to its checksum (Pack.gone): they stay in the pack, so that artwork can be chosen for them later.
        While editing the three default to the pack's own. With reload false the list is left for the caller to read
        again, as on the main thread after the work ran on the worker thread. A save that fails leaves nothing behind."""
        name, author = writable(name.strip()), writable(author.strip())
        if not name or max(len(name), len(author)) > 64 or any(ord(c) < 32 for c in name + author):
            raise ValueError("Enter a pack name and use up to 64 characters per field.")
        if editing and (editing not in self.all or not self.all[editing].personal):
            raise ValueError("Choose a personal pack to edit.")
        own = self.all[editing] if editing else Pack("", "", "")
        # The editor has no rows for the art of apps that are not added here. It stays in the pack, and is enough for one.
        if not (files or unlisted or own.beyond or own.beyond_files):
            raise ValueError("Choose at least one icon for the pack.")
        unlisted = own.unlisted if unlisted is None else unlisted
        names = own.names if names is None else names
        images, image_map, unlisted_map = {}, {}, {}
        # Art for an app beyond ArtCraft's goes by the app's key, whether or not the app is added here.
        for target, sources, allowed in ((image_map, files, lambda k: k in CRAFT or k in self.formats or beyond_key(k)),
                                         (unlisted_map, unlisted, lambda k: k in CRAFT or beyond_key(k))):
            for craft, source in sources.items():
                if not allowed(craft):
                    raise ValueError("Unknown ArtCraft app.")
                try:
                    data = source if isinstance(source, bytes) else stored_image(source)
                except ValueError as exc:
                    # A file the user chose: the cause alone, and a still image asked for after an animated one.
                    raise ValueError(webp.chooser_cause(str(exc))) from exc
                target[craft] = digest(data)
                images[target[craft]] = data
        for item, sha in (own.gone if lost is None else lost).items():
            target, craft = (unlisted_map, item[1:]) if item.startswith(SHARED) else (image_map, item)
            target.setdefault(craft, sha)
        key = editing or "Personal/" + uuid.uuid4().hex
        record, fresh = self.store / (key.split("/")[1] + ".json"), []
        with self._changing:
            unused, before = self._unused(), self._record(record) if editing else {}
            # What the record holds for an app or a file type that no list names now, as while ArtCraft Launcher's catalog
            # is away, stays in it. The editor can't show it.
            for field_name, target in (("icons", image_map), ("unlistedFiles", unlisted_map)):
                if isinstance(before.get(field_name), dict):
                    target.update({item: sha for item, sha in before[field_name].items() if not self.known(item)})
            meta = dict(Name=name, Author=author, icons=image_map)
            if unlisted_map:
                meta["unlistedFiles"] = unlisted_map
            # Only the editor reads the names. Earlier versions leave them alone.
            sources = {**files, **{SHARED + app: source for app, source in unlisted.items()}}
            shown = {item: item in sources and self.file_name(sources[item]) or names.get(item)
                     for item in (*image_map, *(SHARED + app for app in unlisted_map))}
            if any(shown.values()):
                meta["names"] = {item: writable(shown[item]) for item in shown if shown[item]}
            try:
                for sha, data in images.items():
                    asset = self.images / (sha + ".png")
                    # A damaged image is written again, so choosing the same artwork mends it.
                    if not asset.is_file() or digest(asset.read_bytes()) != sha:
                        if not asset.exists():
                            fresh.append(asset)
                        atomic(asset, data)
                save_json(record, meta)
            except Exception:
                for asset in fresh:
                    asset.unlink(missing_ok=True)
                # The folder was written to, so the note needs its new date to count on.
                self._mark(unused)
                raise
            self._mark((unused | self._drawn_by(before)) - self._drawn_by(meta))
        if reload:
            self.reload()
        return key

    @staticmethod
    def _record(path):
        """What a personal pack's record holds, or {} when it can't be read."""
        try:
            found = load_json(path, {})
            return found if isinstance(found, dict) else {}
        except (OSError, ValueError, RecursionError):
            return {}

    @staticmethod
    def _drawn_by(record):
        """The checksums of the images a record's items have."""
        return {sha for name in ("icons", "unlistedFiles") if isinstance(record.get(name), dict)
                for sha in record[name].values() if isinstance(sha, str) and HASH.fullmatch(sha)}

    def free_name(self, stem):
        """A name for a new personal pack: stem, or stem with (2), (3) and so on while a personal pack has that name, in at
        most 64 characters."""
        taken = {pack.name.casefold() for pack in self.all.values() if pack.personal}
        name, number = stem[:64], 2
        while name.casefold() in taken:
            suffix = f" ({number})"
            name, number = stem[:64 - len(suffix)] + suffix, number + 1
        return name

    def remove(self, pack):
        """Delete a personal pack's record. Its artwork goes with the next clean, unless something still uses it."""
        if not pack.personal:
            raise ValueError("Select a personal pack.")
        with self._changing:
            unused, before = self._unused(), self._record(self.record(pack))
            self.record(pack).unlink()
            self._mark(unused | self._drawn_by(before))
        self.reload()

    def twins(self, pack):
        """The other personal packs with a pack's name, author and artwork, as after it was imported before."""
        def content(one):
            record = self._record(self.record(one))
            return [record.get(name) or None for name in ("Name", "Author", "icons", "unlistedFiles")]
        same = content(pack)
        return [one for one in self.all.values() if one.personal and one.id != pack.id and content(one) == same]

    def _mark(self, images):
        """Note the images BetterIcon took out of use itself, by an edit or a removal of a pack: all that clean may delete.
        Any other image nothing names can be the artwork of a pack whose record was damaged and moved away, and nobody can
        tell. The folder's time goes with the note, so once something else has changed a record, as an earlier version
        does, the note no longer counts: an image it names may have been used again since, by a pack that was then lost."""
        try:
            if images or os.path.lexists(self.unused):
                spare(self.unused)
            if images:
                save_json(self.unused, dict(images=sorted(images), folder=self.store.stat().st_mtime_ns))
            else:
                self.unused.unlink(missing_ok=True)
        except OSError as exc:
            log("BetterIcon: which artwork no pack uses any more could not be noted:", reason(exc))

    def _unused(self):
        """The images _mark noted, while that note counts."""
        try:
            found = load_json(self.unused, {})
            if found["folder"] == self.store.stat().st_mtime_ns:
                return {sha for sha in found["images"] if isinstance(sha, str) and HASH.fullmatch(sha)}
        except (OSError, ValueError, LookupError, TypeError, RecursionError):
            pass
        return set()

    def clean(self, used):
        """Delete the images BetterIcon took out of use (_mark) that nothing refers to any more, and return how many went.
        The personal packs' records are read here, and whatever else lies beside them, as a record somebody set aside;
        used() gives the text of everything else that can name an image. It is asked while no pack can be saved, as an icon
        chosen on the Launcher is beside all other work. An image also stays while an applied file icon is named by it, which
        is made from it again when its copy is lost. Raises, with nothing deleted, when a record can't be read."""
        def refuse(exc):
            # A folder that can't be listed, which a glob would pass over.
            raise exc
        with self._changing:
            unused = self._unused()
            if not unused:
                return 0
            texts = list(used())
            for path in (Path(folder) / name for folder, _, names in os.walk(self.store, onerror=refuse) for name in names):
                if path.parent == self.images or path.name.startswith(".") or not path.is_file():
                    continue
                if path.parent == self.store and path.suffix == ".json":
                    self.personal(path)
                elif self._record(path) == {}:
                    raise ValueError(f"{path.name}, beside the personal packs, can't be read.")
                texts.append(path.read_text(encoding="utf-8"))
            named, icons, kept, gone = set(), set(), set(unused), 0
            for text in texts:
                named.update(NAMED.findall(text))
                icons.update(NAMED_ICON.findall(text))
            try:
                for sha in sorted(unused - named):
                    image = self.images / (sha + ".png")
                    if sha[:16] in icons:
                        continue
                    if image.is_file() and not image.is_symlink():
                        image.unlink()
                        gone += 1
                    kept.discard(sha)
            finally:
                if kept != unused:
                    self._mark(kept)
            return gone

    @staticmethod
    def _description(archive, item):
        """An imported pack's bettericon-pack.json: (its name, its author, the file types its ClearedFileTypes list). The
        file may come from anywhere, so each field is checked before it is used."""
        try:
            data = zip_member(archive, item)
        except ValueError as exc:
            raise ValueError(f"{Path(item.filename).name}: {exc}") from exc
        try:
            found = json.loads(data)
        except (ValueError, RecursionError):
            found = None
        if not isinstance(found, dict) or not all(isinstance(found.get(field), (str, type(None))) for field in ("Name", "Author")):
            raise ValueError("The pack’s description, bettericon-pack.json, is damaged. Get a new copy of the pack.")
        if found.get("Format") != "BetterIcon.IconPack" or found.get("Version") != 1:
            raise ValueError("Unsupported BetterIcon pack format.")
        cleared = found.get("ClearedFileTypes")
        if not isinstance(cleared, list) or not all(isinstance(key, str) for key in cleared):
            cleared = []
        return (found.get("Name") or "").strip(), found.get("Author") or "", set(cleared)

    def import_from(self, source, reload=True, unused=None):
        """Store an unpacked pack or a ZIP of one as a personal pack and return its key. unused is a list that is given the
        paths of the images it has no use for: those that are nobody's by their names (artwork_owner), those that gave way to
        another image of their item, and those that draw nothing."""
        unused = [] if unused is None else unused
        try:
            opened = zipfile.ZipFile(source) if source.is_file() else _Folder(source)
        except (zipfile.BadZipFile, NotImplementedError, UnicodeDecodeError) as exc:
            raise ValueError("The file is no ZIP archive, or it is damaged.") from exc
        with opened as archive:
            items = archive.infolist()
            if len(items) > 512 or sum(x.file_size for x in items) > 160 * 1024 * 1024:
                raise ValueError("Pack exceeds the size limit.")
            candidates, whole, metadata = {}, {}, None
            for item in items:
                path = Path(item.filename)
                if path.is_absolute() or ".." in path.parts or "\\" in item.filename:
                    raise ValueError("The pack contains an invalid path.")
                if item.is_dir() or any(p.startswith(".") or p == "__MACOSX" for p in path.parts):
                    continue
                if path.name.casefold() == "bettericon-pack.json":
                    if item.file_size > 65536 or metadata:
                        raise ValueError("Invalid pack metadata.")
                    metadata = self._description(archive, item)
                    continue
                ext = path.suffix.lower()
                if ext not in FORMATS:
                    continue
                craft, every = artwork_owner(path, self.formats)
                if not craft:
                    unused.append(path)
                    continue
                candidates.setdefault(craft, {}).setdefault(ext, []).append((path, item))
                # Art named <App>-files also draws the file types outside the list that the app opens by default. Of format
                # twins, every file must be named so, as the catalog helper rules.
                whole[craft] = whole.get(craft, True) and every
            files, shared, unlisted, names, used, reading = {}, {}, {}, {}, {}, threading.Lock()

            def convert(craft):
                """The first of an item's files that converts, WebP first, as PNG, its file's name, and the words that the images of
                this item have in their names."""
                # Where a format has one file with the item's own name, only the formats with that name count: beside PhotoCraft.png,
                # "PhotoCraft with Roodini.svg" was not meant for PhotoCraft, also when PhotoCraft.png is damaged.
                found, cause = candidates[craft], None
                own = words(craft[1:] + "-files" if craft.startswith(SHARED) else craft)
                named = {ext: [words(path.stem) for path, _ in art].count(own) for ext, art in found.items()}
                for ext in sorted((ext for ext in found if named[ext] or 1 not in named.values()), key=ORDER.index):
                    if len(found[ext]) > 1:
                        raise ValueError(f"Multiple {ext} icons for {app_name(craft.lstrip(SHARED))}.")
                    path, item = found[ext][0]
                    if item.file_size > LIMIT:
                        # Named as too large in any format: a valid WebP over 16 MB is not damaged.
                        cause = cause or "An icon exceeds 16 MB."
                        continue
                    try:
                        with reading:
                            data = zip_member(archive, item)
                        return image_bytes(data, ext), path.name, (own, words(path.stem))
                    except ValueError as exc:
                        cause = cause or str(exc)
                raise ValueError(f"{item_label(craft)}: {webp.chooser_cause(cause)}")
            for craft, (data, file, taken) in zip(candidates, webp.side_by_side(convert, candidates)):
                names[craft], used[craft] = file, taken
                if craft.startswith(SHARED):
                    app = craft[1:]
                    shared[app] = data
                    if whole[craft]:
                        unlisted[app] = data
                else:
                    files[craft] = data
            name, author, cleared = metadata or ("", "", set())
            # A personal pack stores one image per format, so each can later be replaced on its own. A format that was
            # cleared in the pack the ZIP was made from stays without artwork.
            idle = {SHARED + app for app in shared if app not in unlisted}
            for key, fmt in self.formats.items():
                app = fmt["Application"]
                if not fmt.get("Fallback") and key not in files and key not in cleared and app in shared:
                    files[key], names[key] = shared[app], names[SHARED + app]
                    idle.discard(SHARED + app)
            # The art for an app's files is idle where the app has no file type in the list, or each has an image of its own.
            unused += [path for craft, found in candidates.items() for art in found.values() for path, _ in art
                       if craft in idle or words(path.stem) not in used[craft]]
            if not files and not unlisted:
                raise ValueError(" ".join(filter(None, (
                    "No artwork in it is named for an ArtCraft app or a file type, as PhotoCraft.png is.",
                    unused_text(unused, self.formats)))))
            return self.save(name or source.stem, author, files, unlisted=unlisted, reload=reload, names=names)

    def cleared(self, pack):
        """The listed file types a pack has no artwork for although it carries their app's artwork for all of its files,
        which an import would give them. One whose image is missing was not cleared."""
        return [key for key, fmt in self.formats.items() if not fmt.get("Fallback") and fmt["Application"] in pack.unlisted
                and key not in pack.documents and key not in pack.left_out["files"]]

    def export(self, pack, path):
        """Write a personal pack as a ZIP and return it as it was written, without an image that is missing or damaged. Such
        art for an app that is not added here is None in beyond and beyond_files."""
        pack = self.checked(pack)
        data = io.BytesIO()
        # The images are PNG, which hold compressed data already.
        with zipfile.ZipFile(data, "w") as archive:
            meta = dict(Format="BetterIcon.IconPack", Version=1, Name=pack.name, Author=pack.author)
            cleared = self.cleared(pack)
            if cleared:
                meta["ClearedFileTypes"] = cleared
            archive.writestr("bettericon-pack.json", json.dumps(meta))
            # An app beyond ArtCraft's has its icon in the Beyond folder, under its key, whether it is added here or
            # not: versions that know no such apps skip that folder.
            for craft, asset in sorted({**pack.icons, **pack.others()}.items()):
                archive.write(asset, ("Beyond/" if beyond_key(craft) else "") + craft + asset.suffix.lower())
            for key, asset in sorted(pack.documents.items()):
                archive.write(asset, "FileTypes/" + key.lstrip(".") + asset.suffix.lower())
            # Under the name that opts an import in again, here and in BetterIcon for Windows and the Mac.
            for app, asset in sorted({**pack.unlisted, **pack.others(True)}.items()):
                archive.write(asset, "FileTypes/" + app + "-files" + asset.suffix.lower())
        atomic(path, data.getvalue(), 0o644)
        return pack


class _Folder:
    def __init__(self, path):
        self.path = path

    def __enter__(self):
        return self

    def __exit__(self, *args):
        pass

    def infolist(self):
        rows = []
        for file in self.path.rglob("*"):
            if file.is_file() and not file.is_symlink():
                entry = zipfile.ZipInfo(file.relative_to(self.path).as_posix())
                entry.file_size = file.stat().st_size
                rows.append(entry)
                if len(rows) > 512:
                    raise ValueError("Pack exceeds the file limit.")
        return rows

    def read(self, item):
        return (self.path / item.filename).read_bytes()
