"""The icons ArtCraft Launcher shows for ArtCraft's apps. For an app it shows a picture of the user's choice where there is one (its
Settings, Appearance, App icons). BetterIcon puts the icons there that the apps have here. The Launcher reads them as it starts."""
import base64
import stat
from pathlib import Path

from gi.repository import GLib

from catalog import atomic, desktop_icon, digest, entry_icon, load_json, locked, log, reason, save_json
from icon_themes import fit
from packs import scaled

NAME = "ai.storyteller.artcraft-launcher"
# What a PNG of BetterIcon's has after its header, a text that names the program. A picture without it is the user's own.
MARK = base64.b64decode("AAAAE3RFWHRTb2Z0d2FyZQBCZXR0ZXJJY29uuAljsA==")
HEADER, SIDE = 33, 256


def folders():
    """Where the Launcher keeps the pictures of its apps, if it has run here: as a package or an AppImage, and as a Flatpak."""
    found = (Path(GLib.get_user_data_dir()) / NAME, Path.home() / ".var/app" / NAME / "data" / NAME)
    return [folder / "app-icon-overrides" for folder in found if (folder / "app.ron").is_file()]


def app_id(name):
    """The Launcher's ID of an app: craft-anything for Craft Anything."""
    return name.replace(" ", "-").lower()


def is_ours(picture):
    """Whether BetterIcon made a picture."""
    try:
        with picture.open("rb") as file:
            return file.read(HEADER + len(MARK))[HEADER:] == MARK
    except OSError:
        return False


def drawn(path):
    """The picture of an artwork file, as PNG bytes."""
    path = Path(path)
    png = fit(scaled(path, SIDE if path.suffix.lower() == ".svg" else None), SIDE)
    return png[:HEADER] + MARK + png[HEADER:]


def _state(path):
    """An artwork file by its place, size and time, or None for none."""
    if path is None or not Path(path).is_file():
        return None
    info = Path(path).stat()
    return f"{path}|{info.st_size}|{info.st_mtime_ns}"


def give(icons, wanted):
    """wanted: {the app's ID: artwork} for each app that shows some of BetterIcon's now. A picture that the user chose in the Launcher
    stays, and one that they took away there comes back only when the app gets another icon. icons: DesktopIcons."""
    record = icons.data / "launcher-icons.json"
    try:
        before = load_json(record, {})
        before = {key: dict(given) for key, given in before.items()}
    except (OSError, ValueError, AttributeError, TypeError):
        before = {}
    after = {}
    for pictures in folders():
        given = after[str(pictures)] = dict(before.get(str(pictures), {})) if pictures.is_dir() else {}
        for app in sorted({*given, *wanted}):
            picture = pictures / (app + ".png")
            try:
                state = _state(wanted.get(app))
                if state == given.get(app):
                    continue
                ours = is_ours(picture)
                if state is None:
                    if ours:
                        with locked(icons.file):
                            take_back(icons, app)
                        picture.unlink()
                    given.pop(app, None)
                elif ours or not picture.exists():
                    atomic(picture, drawn(wanted[app]), 0o644)
                    given[app] = state
            except (OSError, ValueError, GLib.Error) as exc:
                log(f"BetterIcon: ArtCraft Launcher's icon for {app} could not be changed:", reason(exc))
    if after != before:
        save_json(record, after)


def take_back(icons, leaving=None):
    """With "Update app shortcuts" the Launcher also names a copy of its picture in the menu entry that it wrote for an AppImage, as
    it starts. It keeps the Icon= value from before, and the digest of its own. An entry that was BetterIcon's is made that again
    before anybody judges it. leaving: an app whose picture goes. Its entry gets back what it had, whoever that was from. It changes menu
    entries, so the caller holds the lock of the records where another thread can be at them."""
    for pictures in folders():
        for written in sorted(pictures.glob("shortcut-backups/*/*.written")):
            app = written.parent.name
            entry = icons.apps / f"ai.storyteller.{app}.desktop"
            try:
                if not is_ours(pictures / (app + ".png")) or entry.is_symlink():
                    continue
                now, icon = entry.read_bytes(), written.with_suffix("").read_text(encoding="utf-8")
                if not icon or digest((entry_icon(now) or "").encode()) not in written.read_text(encoding="utf-8").split():
                    continue
                output, record = desktop_icon(now, icon), icons.known_records().get(str(entry), {})
                if app == leaving or digest(output) in (record.get("applied"), record.get("pending")):
                    atomic(entry, output, stat.S_IMODE(entry.stat().st_mode))
            except FileNotFoundError:
                continue
            except (OSError, ValueError) as exc:
                log(f"BetterIcon: the menu entry {entry} could not be looked at:", reason(exc))
