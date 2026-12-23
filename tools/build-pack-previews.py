"""Build the hover artwork from the checked-in ArtCraft icon inventory.

A published app pack gets a contact sheet of up to 25 apps in compact and large sizes. The compact
image fits the original picker frame. Artwork in a pack's FileTypes folder gets its own sample strip,
listed as <pack>/FileTypes. Komplett's legacy file packs keep their original file preview keys.
An expanded pack shows apps beyond ArtCraft's, since its style's own pack shows ArtCraft's.
Prefer EXPANDED_SAMPLE and fill any gaps with other apps from the same Beyond folder.

An icon may come in several formats. Its tile shows the first usable one in the order WebP,
PNG, SVG, ICO, as the Mac and Linux apps do for published packs. Windows prefers SVG, then ICO,
then WebP and PNG. A WebP that is animated, damaged, too large or not a WebP image gives way
to the next format, with a warning.

Published previews are reused when their artwork roster is the same. App preview filenames
include the displayed roster and layout revision. Adding another format of an icon, such as a
WebP beside its PNG, keeps the preview. Name a pack or the start of one to redraw its previews
after its existing artwork changes.

Optional PackPreviews/featured-apps.tsv rows give the author, theme, and app for the third
position. A featured app can use a master PNG before BetterIcon recognizes it in the catalog.

Requires Pillow with WebP support and, for SVG artwork, resvg-py in the local export environment.
Usage: build-pack-previews.py [pack ID or its beginning]...
"""
import csv
import hashlib
import re
import sys
from collections import defaultdict
from functools import cache
from io import BytesIO
from math import isqrt
from pathlib import Path

from PIL import Image, ImageDraw, ImageOps, features


ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "PackPreviews"
CELL = 64
GAP = 6
APP_PREVIEW_LIMIT = 25  # Five rows of five on the square sheet.
APP_SHEET_VERSION = 2
LARGE_SHEET_VERSION = 4
LARGE_APP_SIZE = (240, 240)
LARGE_APP_GAP = 3
LARGE_APP_MAX_BYTES = 256 * 1024
# The wide fallback uses the first fitting (rows, columns). Up to three icons use strip().
COMPACT_GRIDS = (
    (1, 4), (2, 3), (2, 4), (2, 5), (2, 6), (2, 7), (3, 5),
    (2, 8), (3, 6), (2, 10), (3, 7), (3, 8), (3, 9),
)
FILE_ONLY_AUTHOR = "Komplett"
# A folder of the published repository holds one author's packs. Those in an expanded folder are listed only while icons
# beyond ArtCraft are on, under IDs like any pack's.
PACK_FOLDER, EXPANDED_FOLDER = "Craft-Icons-", "Expanded-Icons-"
# What an expanded pack's sheets show, in this order, by the names its Beyond folder has in the catalog.
EXPANDED_SAMPLE = (
    "blender", "discord", "firefox", "googlechrome", "adobephotoshop", "notion", "obsstudio", "whatsapp",
    "chatgpt", "claude", "dropbox", "microsoftedge", "adobepremierepro", "zoom", "plex", "brave",
    "fileexplorer", "settings", "epicgameslauncher", "googlegemini", "outlook", "windowsterminal", "calculator", "everything",
    "bettericon",
)
# The formats of one icon, best first.
ORDER = (".webp", ".png", ".svg", ".ico")
# Why a WebP cannot be used. The apps show the same texts.
ANIMATED = "Animated WebP artwork is not supported."
DAMAGED = "The WebP file is damaged or incomplete."
NOT_WEBP = "The file is named .webp but is not a WebP image."
TOO_LARGE = "WebP artwork must be at most 4096 pixels per side."


def webp_problem(head, length):
    """Return why a .webp file cannot be used, judged by its first 30 bytes and its length, or None.

    Every BetterIcon app applies this rule before it decodes a WebP. Integers are little-endian.
    """
    if not 30 <= length <= 16 << 20 or len(head) < 30:
        return DAMAGED
    if head[:4] != b"RIFF" or head[8:12] != b"WEBP":
        return NOT_WEBP
    if int.from_bytes(head[4:8], "little") + 8 > length:
        return DAMAGED
    chunk = head[12:16]
    if chunk == b"VP8 ":
        if head[23:26] != b"\x9d\x01\x2a":
            return DAMAGED
        width = int.from_bytes(head[26:28], "little") & 0x3FFF
        height = int.from_bytes(head[28:30], "little") & 0x3FFF
    elif chunk == b"VP8L":
        if head[20] != 0x2F:
            return DAMAGED
        bits = int.from_bytes(head[21:25], "little")
        width, height = (bits & 0x3FFF) + 1, (bits >> 14 & 0x3FFF) + 1
    elif chunk == b"VP8X":
        if head[20] & 0x02:
            return ANIMATED
        width = int.from_bytes(head[24:27], "little") + 1
        height = int.from_bytes(head[27:30], "little") + 1
    else:
        return DAMAGED
    if not (1 <= width <= 4096 and 1 <= height <= 4096):
        return TOO_LARGE
    return None


def artwork(candidates, key, pack):
    """Open the first usable file of a tile. A WebP that cannot be used gives way to the next format."""
    ordered = sorted(candidates, key=lambda candidate: ORDER.index(candidate[0].suffix.lower()))
    cause = None
    for number, (path, digest) in enumerate(ordered):
        data = path.read_bytes()
        if hashlib.sha256(data).hexdigest() != digest:
            raise ValueError(f"Artwork differs from the inventory: {path}")
        suffix = path.suffix.lower()
        if suffix == ".webp":
            cause = webp_problem(data[:30], len(data))
            if cause is None:
                try:
                    image = Image.open(BytesIO(data))
                    image.load()
                    return image
                except (OSError, ValueError):
                    cause = DAMAGED
            if number + 1 < len(ordered):
                source, fallback = path.relative_to(ROOT).as_posix(), ordered[number + 1][0].relative_to(ROOT).as_posix()
                print(f"warning: {source}: {cause} Using {fallback}.", file=sys.stderr)
            continue
        if suffix == ".svg":
            from resvg_py import svg_to_bytes

            data = svg_to_bytes(svg_string=data.decode("utf-8-sig"))
        return Image.open(BytesIO(data))
    raise ValueError(f"No usable artwork for {key} in {pack}: {cause}")


def preview_name(label):
    name = re.sub(r"[^A-Za-z0-9-]", "", label)
    if name != label:
        name += "-" + hashlib.sha256(label.encode()).hexdigest()[:10]
    return name + ".webp"


def save_preview(image, label, directory, byte_limit=65536):
    name = preview_name(label)
    # The shipped Windows decoder can drop alpha from lossy WebP previews.
    encoded = BytesIO()
    image.save(encoded, format="WEBP", lossless=True, method=6)
    data = encoded.getvalue()
    if len(data) > byte_limit:
        raise ValueError(f"Preview exceeds its byte limit: {name}")
    (directory / name).write_bytes(data)
    return name, hashlib.sha256(data).hexdigest(), str(len(data))


def load_artwork(art, pack):
    @cache
    def load(key):
        with artwork(art[key], key, pack) as source:
            return source.convert("RGBA")
    return load


def strip(load, names):
    """Draw up to three samples side by side."""
    image = Image.new("RGBA", (len(names) * (CELL + GAP) - GAP, CELL))
    for index, key in enumerate(names):
        tile = ImageOps.contain(load(key), (CELL, CELL), Image.Resampling.LANCZOS)
        image.alpha_composite(tile, (index * (CELL + GAP) + (CELL - tile.width) // 2, (CELL - tile.height) // 2))
    return image


def app_sheet(load, names, pack, large=False):
    """Centre the grid once. A short final row starts in the same column as every other row."""
    if not large and len(names) <= 3:
        return strip(load, names)
    if len(names) > APP_PREVIEW_LIMIT:
        raise ValueError(f"Too many apps for a single preview: {pack}")

    if large:
        width, height = LARGE_APP_SIZE
        # The longer axis limits the tile size in a square. Its smallest possible
        # cell count is ceil(sqrt(n)). Use that many columns, then only the rows needed.
        columns = isqrt(len(names) - 1) + 1
        rows = (len(names) + columns - 1) // columns
        column_gap = LARGE_APP_GAP
        size = (width - (columns + 1) * column_gap) // columns
        # Divide spare height between the rows and the two outer margins.
        row_gap = (height - rows * size) // (rows + 1)
    else:
        width, height = 3 * (CELL + GAP) - GAP, CELL
        rows, columns = next((r, c) for r, c in COMPACT_GRIDS if r * c >= len(names))
        column_gap, row_gap = (2 if columns == 10 else 4), 2
        tile_width = (width - (columns - 1) * column_gap) // columns
        tile_height = (height - (rows - 1) * row_gap) // rows
        size = min(tile_width, tile_height)
    image = Image.new("RGBA", (width, height))
    left = (width - columns * size - (columns - 1) * column_gap) // 2
    top = (height - rows * size - (rows - 1) * row_gap) // 2
    for index, key in enumerate(names):
        row, column = divmod(index, columns)
        rgba = load(key)
        bounds = rgba.getbbox()
        if not bounds:
            raise ValueError(f"Empty artwork for {key} in {pack}")
        tile = ImageOps.contain(rgba.crop(bounds), (size, size), Image.Resampling.LANCZOS)
        x = left + column * (size + column_gap) + (size - tile.width) // 2
        y = top + row * (size + row_gap) + (size - tile.height) // 2
        image.alpha_composite(tile, (x, y))
    return image


def app_backing(image):
    """Keep pale artwork and black line art legible on light and dark picker surfaces."""
    colours = image.getcolors(image.width * image.height)
    visible = [(count, rgba[:3]) for count, rgba in colours if rgba[3] >= 128]
    pale = sum(count for count, rgb in visible if min(rgb) >= 190)
    dark = sum(count for count, rgb in visible if max(rgb) <= 32)
    threshold = .9 * sum(count for count, _ in visible)
    if not visible or max(pale, dark) < threshold:
        return image
    panel = Image.new("RGBA", image.size)
    colour = "#394454" if pale >= threshold else "#e2eaf2"
    ImageDraw.Draw(panel).rounded_rectangle((0, 0, image.width - 1, image.height - 1), radius=5, fill=colour)
    panel.alpha_composite(image)
    return panel


def read_index(index):
    if not index.is_file():
        return {}
    with index.open(encoding="utf-8", newline="") as stream:
        return {row[0]: tuple(row) for row in csv.reader(stream, delimiter="\t")}


def write_index(index, rows):
    with index.open("w", encoding="utf-8", newline="") as stream:
        csv.writer(stream, delimiter="\t", lineterminator="\n").writerows(rows)


def check_preview_file(directory, row):
    data = (directory / row[1]).read_bytes()
    if hashlib.sha256(data).hexdigest() != row[2] or str(len(data)) != row[3]:
        raise ValueError(f"Preview differs from the index: {row[1]}")


def main(redraw=()):
    if not features.check("webp"):
        sys.exit("Pillow lacks WebP support.")
    # Each tile lists its files as (path, SHA-256), one for each format.
    packs, files = defaultdict(lambda: defaultdict(list)), defaultdict(lambda: defaultdict(list))
    # Keep all the options until we know which preferred apps the pack includes.
    samples = defaultdict(lambda: defaultdict(list))
    featured = {}
    features_path = OUTPUT / "featured-apps.tsv"
    if features_path.is_file():
        with features_path.open(encoding="utf-8", newline="") as stream:
            for author, theme, app in csv.reader(stream, delimiter="\t"):
                if (author, theme) in featured or not re.fullmatch(r"[A-Za-z][A-Za-z0-9]*", app):
                    raise ValueError(f"Invalid featured app for {author}/{theme}: {app}")
                featured[author, theme] = app

    def add(candidates, path, digest, duplicate):
        # Canonical names make a second file in one format impossible. Keep the guard anyway.
        if any(other.suffix.lower() == path.suffix.lower() for other, _ in candidates):
            raise ValueError(duplicate)
        candidates.append((path, digest))

    with (ROOT / "Windows/PackCatalog.tsv").open(encoding="utf-8") as stream:
        next(stream)  # Artwork commit followed by the per-file inventory.
        for _, name, source, digest in csv.reader(stream, delimiter="\t"):
            canonical = Path(name)
            if not name.startswith((PACK_FOLDER, EXPANDED_FOLDER)):
                continue
            expanded = name.startswith(EXPANDED_FOLDER)
            author = canonical.parts[0].removeprefix(EXPANDED_FOLDER if expanded else PACK_FOLDER)
            folders = [part for part in canonical.parts[1:-1] if part not in ("FileTypes", "Beyond")]
            theme = folders[0] if folders else "Root"
            if "Beyond" in canonical.parts:
                # Art for apps beyond ArtCraft's, which only an expanded pack's sheets show.
                if expanded:
                    add(samples[author, theme][canonical.stem], ROOT / source, digest, f"Duplicate {canonical.stem} in {author}/{theme}")
                continue
            if "FileTypes" in canonical.parts:
                # One design for all of an app's files is named after the app.
                kind = canonical.stem.removesuffix("-files")
                add(files[author, theme][kind], ROOT / source, digest, f"Duplicate file type design {kind} in {author}/{theme}")
                continue
            app = canonical.stem.replace(" ", "")
            if app.casefold() == "cadcraft":
                app = "CADCraft"
            add(packs[author, theme][app], ROOT / source, digest, f"Duplicate {app} in {author}/{theme}")

    OUTPUT.mkdir(exist_ok=True)
    index = OUTPUT / "catalog.tsv"
    published = read_index(index)
    large_dir = OUTPUT / "LargeApps"
    large_index = large_dir / "catalog.tsv"
    published_large = read_index(large_index)

    def entry(key, load, names, label, pack, full=False):
        # The released readers use the last column to calculate the frame width.
        frame_names = ",".join(names[:3])
        if full:
            roster = hashlib.sha256(",".join(names).encode()).hexdigest()[:10]
            # Retain the published cache keys for grids that already had full, aligned rows.
            revision = 1 if len(names) in (1, 2, 3, 4, 6, 8, 10, 12, 14, 16, 18, 21, 24) else APP_SHEET_VERSION
            label = f"{label}-full-{revision}-{roster}"
        row = published.get(key)
        if (row and row[4] == frame_names and (not full or row[1] == preview_name(label))
                and not any(key.startswith(prefix) for prefix in redraw)):
            check_preview_file(OUTPUT, row)
            return row
        image = app_backing(app_sheet(load, names, pack)) if full else strip(load, names)
        return (key, *save_preview(image, label, OUTPUT), frame_names)

    def large_entry(compact, load, names, label, pack):
        key, _, compact_hash, _, _ = compact
        label = f"{label}-large-{LARGE_SHEET_VERSION}-{compact_hash[:12]}"
        row = published_large.get(key)
        if (row and row[1] == preview_name(label) and row[4] == compact_hash
                and not any(key.startswith(prefix) for prefix in redraw)):
            check_preview_file(large_dir, row)
            return row
        large_dir.mkdir(exist_ok=True)
        image = app_backing(app_sheet(load, names, pack, large=True))
        return (key, *save_preview(image, label, large_dir, LARGE_APP_MAX_BYTES), compact_hash)

    catalog = []
    large_catalog = []
    for author, theme in sorted(set(packs) | set(files)):
        label = f"{author}-{theme}".replace(" ", "-")
        group = "Zach" if author == "OmegaDarling" else author
        icons = packs.get((author, theme))
        if icons:
            apps = sorted(icons, key=lambda app: (app != "ArtCraftLauncher", app.casefold()))
            sample = samples.get((author, theme))
            if sample:
                icons = sample
                apps = [name for name in EXPANDED_SAMPLE if name in sample]
                if len(apps) < APP_PREVIEW_LIMIT:
                    apps.extend(sorted(sample.keys() - set(apps)))
            app = featured.get((author, theme))
            if app:
                if app not in icons:
                    folder = ROOT / f"Craft-Icons-{author}" / theme
                    path = folder / (app + ".png")
                    if not path.is_file():
                        path = folder / "png" / path.name
                    icons[app] = [(path, hashlib.sha256(path.read_bytes()).hexdigest())]
                apps = [name for name in apps if name != app]
                apps.insert(2, app)
            # These legacy packs contain only file art even though their icons are at the pack root.
            full = author != FILE_ONLY_AUTHOR
            # Choose the featured app before applying the limit so it stays in the third slot.
            apps = apps[:APP_PREVIEW_LIMIT] if full else apps[:3]
            pack = f"{author}/{theme}"
            load = load_artwork(icons, pack)
            compact = entry(f"Craft-Icons-{group}/{theme}", load, apps, label, pack, full=full)
            catalog.append(compact)
            if full:
                large_catalog.append(large_entry(compact, load, apps, label, pack))
        drawn = files.get((author, theme))
        if drawn:
            kinds = sorted(drawn, key=str.casefold)[:3]
            pack = f"{author}/{theme}"
            catalog.append(entry(f"Craft-Icons-{group}/{theme}/FileTypes", load_artwork(drawn, pack), kinds, label + "-FileTypes", pack))
    write_index(index, catalog)
    if large_catalog or large_index.is_file():
        write_index(large_index, large_catalog)


if __name__ == "__main__":
    main(tuple(sys.argv[1:]))
