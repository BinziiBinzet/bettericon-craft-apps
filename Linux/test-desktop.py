#!/usr/bin/env python3
"""End-to-end checks inside a private X11 desktop and D-Bus session with a tray host."""
import atexit
import base64
import errno
import hashlib
import http.server
import io
import json
import os
import re
import shutil
import stat
import struct
import signal
import subprocess
import sys
import tarfile
import tempfile
import threading
import time
import unicodedata
import zipfile
from contextlib import contextmanager
from dataclasses import replace
from pathlib import Path
from html import escape as escape_html
from threading import Event, Thread
from unittest.mock import patch
from xml.etree import ElementTree as ET

# Tables that every platform's checks and the catalog helper's read.
TABLES = Path(__file__).resolve().parent.parent / "Shared/packstore/testdata"
# Runner sets HOME, all XDG state, and starts a private X server and tray host.
home, payload = Path.home(), Path(sys.argv[1]).resolve()
if not (home / ".bettericon-test-home").is_file():
    sys.exit("Use a disposable test home containing .bettericon-test-home.")
sys.path.insert(0, str(payload / "desktop"))
import bettericon as desktop
from bettericon import BetterIcon, Gdk, Gio, GLib, Gtk
from gi.repository import GdkPixbuf
from catalog import CRAFT, DEFAULT_ID, DEFAULT_KEY, Catalog, DesktopIcons, frame_at, larger, tab_size
from packs import Packs, read_image
from shortcuts import CUSTOM, OWN, GnomeShortcut, label
import updates

# BetterIcon removes the downloads that earlier updates left behind half a minute after a start. Here that timer waits
# until the check of it fires it (superseded_in_app), so no other check has the pack cache change under it.
desktop.SWEEP_DELAY = 3600
count = 0
# BETTERICON_TEST_PROBE=1 runs every check without stopping at a failure and prints FAIL for it, so the checks of a
# round can be run against the code before it to see which of them fail there.
PROBE = os.environ.get("BETTERICON_TEST_PROBE") == "1"
reported = []
# Errors in callbacks that GLib and GTK call, as a timer of the app's, and in threads. Python prints them and goes on, so no
# check hears of them: loose_errors makes each a failure.
unheard = []


def note_unheard(kind, exc, trace):
    sys.__excepthook__(kind, exc, trace)
    unheard.append(f"{kind.__name__}: {str(exc)[:200]}")


def note_thread(failed):
    # As Python does: a thread may end itself.
    if failed.exc_type is not SystemExit:
        note_unheard(failed.exc_type, failed.exc_value, failed.exc_traceback)


sys.excepthook = note_unheard
threading.excepthook = note_thread


def check(ok, title):
    global count
    reported.append(title)
    if not ok:
        if PROBE:
            print("FAIL", title, flush=True)
            return
        raise AssertionError(title)
    count += 1
    print("PASS", title, flush=True)


def missed(titles):
    """The titles no check was made for."""
    return [title for title in titles if not any(seen.startswith(title) for seen in reported)]


def loose_errors(who):
    """Each error in a callback or a thread since the last look fails a check of its own."""
    while unheard:
        check(False, f"no error in a callback or a thread ({who}: {unheard.pop(0)})")


def group(*titles):
    """The checks of one job of this round. In probe mode an error in the job fails the titles it did not reach, and the run
    goes on. An error after the last of them, as in the cleaning up, fails a check of its own: what follows may run on
    what it left behind. A title the job ends without having checked fails as well."""
    def wrap(job):
        def run(*args, **kwargs):
            result = None
            try:
                result = job(*args, **kwargs)
            except Exception as exc:  # noqa: BLE001 - probe mode reports and goes on
                if not PROBE:
                    raise
                for title in missed(titles) or [job.__name__ + " ended with an error" + (" after its last check" if titles else "")]:
                    check(False, f"{title} ({type(exc).__name__}: {str(exc)[:200]})")
            for title in missed(titles):
                check(False, f"{title} (never checked)")
            loose_errors(job.__name__)
            return result
        return run
    return wrap


def answered(titles, who, trouble):
    """A run in a child process has an answer for each of these titles and ends without an error. trouble says how it
    ended otherwise. It fails the titles without an answer, or a check of its own when all of them have one."""
    trouble, silent = trouble.strip()[-600:], missed(titles)
    for title in silent:
        check(False, f"{title} ({who} gave no answer{': ' + trouble if trouble else ''})")
    if trouble and not silent:
        check(False, f"{who} ended with an error after its last check ({trouble})")


REPORTER_TITLE = ("an error after the last check of a group, one in a callback, a check that is never made and an error after the last "
                  "answer of a child process each fail the run")


@group(REPORTER_TITLE)
def honest_reports():
    """What the checks themselves report in probe mode, in which a release is tested."""
    lines, made = [], "a check that is made"

    def note(ok, title):
        reported.append(title)
        lines.append((ok, title))

    def late():
        check(True, made)
        raise TypeError("cleaning up")

    def called():
        check(True, made)
        GLib.idle_add(lambda: [].pop())
        wait(lambda: False, .1)
    with patch.dict(globals(), PROBE=True, reported=[], unheard=[], check=note), patch.object(sys, "__excepthook__", lambda *_: None):
        for job in (late, called, lambda: None):
            reported.clear()
            group(made)(job)()
        reported[:] = [made]
        answered((made,), "a child", "")
        answered((made,), "a child", "exit code 1")
    ok = lines == [(True, made), (False, "late ended with an error after its last check (TypeError: cleaning up)"), (True, made),
                   (False, "no error in a callback or a thread (called: IndexError: pop from empty list)"), (False, made + " (never checked)"),
                   (False, "a child ended with an error after its last check (exit code 1)")]
    check(ok, REPORTER_TITLE + ("" if ok else f"; {lines}"))


def wait(condition, seconds=7):
    end = time.monotonic() + seconds
    ctx = GLib.MainContext.default()
    while time.monotonic() < end:
        for _ in range(25):
            if not ctx.pending():
                break
            ctx.iteration(False)
        if condition():
            return True
        time.sleep(.015)
    return False


def xdo(*args):
    subprocess.run(["xdotool", *map(str, args)], check=True)


def script(pop, code):
    result = []
    def complete(web, task, _):
        try:
            result.append(json.loads(web.evaluate_javascript_finish(task).to_json(0)))
        except Exception as ex:
            result.append(ex)
    pop.web.evaluate_javascript(code, -1, None, None, None, complete, None)
    if not wait(lambda: bool(result)):
        raise AssertionError("WebKit timed out on " + code)
    if isinstance(result[0], Exception):
        raise result[0]
    return result[0]


def fixture_pack(name, state="Download", **more):
    """A published pack as the catalog helper lists it. It is in both lists where more doesn't say otherwise."""
    return dict(dict(ID="Craft-Icons-Bitest/" + name, Name=name, Author="Bitest", Status=state, Expanded=False, Icons={}, FileIcons={},
                     AppFileIcons={}, BeyondIcons={}, CanApps=True, CanFiles=True, HasPreview=False), **more)


def menu_item(*labels, files=False):
    """JavaScript that opens the menu beside a pack list and chooses an item in it, and the next one in the menu that opens then."""
    return ("(() => { const pick = (label) => [...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === label).click(); "
            f"el('{'fileMenu' if files else 'packMenu'}').click(); {json.dumps(labels)}.forEach(pick); return true; }})()")


def pack_menu(files=False):
    """JavaScript for the items of the menu beside a pack list, which is closed again."""
    return ("(() => { " f"el('{'fileMenu' if files else 'packMenu'}').click(); "
            "const items = [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim()); closeMenu(); return items; })()")


def drag_at(pop, px, py, dx, dy):
    x, y, w, h = pop.bounds()
    px, py = x + int(px), y + int(py)
    xdo("mousemove", px, py, "mousedown", 1)
    try:
        check(wait(lambda: pop.drag is not None, 1), "the native resize handle receives the press")
        xdo("mousemove", px + dx, py + dy)
        check(wait(lambda: pop.bounds()[2:] != (w, h), 2), "the window resizes while the mouse button is held")
    finally:
        xdo("mouseup", 1)


def drag_given_up(pop, px, py, dx, dy):
    """Drag an edge, and press Escape while the button is held."""
    before, sizes, seen = pop.bounds(), Catalog().prefs["sizes"], []
    px, py = before[0] + int(px), before[1] + int(py)
    xdo("mousemove", px, py, "mousedown", 1)
    try:
        seen.append(wait(lambda: pop.drag is not None, 1))
        xdo("mousemove", px + dx, py + dy)
        seen.append(wait(lambda: pop.bounds() != before, 2))
        xdo("key", "Escape")
        seen.append(wait(lambda: pop.bounds() == before, 2))
        # The button is still held, and so may be the key.
        xdo("key", "Escape", "mousemove", px + 2 * dx, py + 2 * dy)
        wait(lambda: False, .3)
        seen.append(pop.win.get_visible() and pop.bounds() == before)
    finally:
        xdo("mouseup", 1)
    # A new size is saved a moment after the last change.
    wait(lambda: False, .5)
    seen.append(pop.win.get_visible() and pop.bounds() == before and Catalog().prefs["sizes"] == sizes)
    check(seen == [True] * 5, "Escape while an edge is dragged gives the window the size and the place it had. The rest of the drag counts for "
          "nothing, nothing is saved, and the window stays open" + ("" if all(seen) else f"; {seen}, {before}, {pop.bounds()}"))


NOTICE_TITLE = ("the window stays when the message a start with damaged settings opens beside it takes the focus, and has the focus "
                "again once the message is closed")


@group(NOTICE_TITLE)
def message_beside_window():
    """A start with damaged settings under a window manager that gives a new window the focus, and takes it from the one that
    had it. The page is ready only after the window shows, as on a busy computer."""
    config, real, seen = Catalog().config, BetterIcon.action, []
    config.parent.mkdir(parents=True, exist_ok=True)
    config.write_text('{"selected": ')

    def late(app, name, v):
        if name == "ready" and not app.popup.win.is_active():
            GLib.timeout_add(50, lambda: late(app, name, v) and False)
            return
        real(app, name, v)

    def job(app):
        """The window and its message, in turn: whether each shows and has the focus."""
        def look():
            messages = shown_dialogs(Gtk.MessageDialog)
            return app.popup.win.get_visible(), app.popup.win.is_active(), len(messages), any(dialog.is_active() for dialog in messages)
        try:
            wait(lambda: look()[2:] == (1, True), 25)
            # Longer than the window waits before it hides because the focus went elsewhere.
            wait(lambda: False, .8)
            seen.append(look())
            xdo("key", "Return")
            wait(lambda: look() == (True, True, 0, False), 5)
            wait(lambda: False, .8)
            seen.append(look())
            # Any other window still hides it.
            other = Gtk.Window(title="Another program", type=Gtk.WindowType.TOPLEVEL)
            other.show()
            other.present_with_time(Gdk.CURRENT_TIME)
            wait(lambda: not app.popup.win.get_visible(), 5)
            seen.append(app.popup.win.get_visible())
            other.destroy()
        except Exception as exc:  # noqa: BLE001 - the check names it
            seen.append(repr(exc))
        app.quit()
        return False
    try:
        with patch.object(BetterIcon, "action", late):
            app = BetterIcon()
            GLib.timeout_add(50, job, app)
            app.run(["bettericon", "--launcher"])
    finally:
        for path in config.parent.glob("preferences*"):
            path.unlink()
    ok = seen == [(True, False, 1, True), (True, True, 0, False), False]
    check(ok, NOTICE_TITLE + ("" if ok else f"; {seen}"))


def compositor_resize():
    app = BetterIcon()
    app.register(None)
    pop = app.popup
    app.catalog.update(sizes={"launcher": [490, 390], "manage": [850, 640]})
    try:
        pop.open()
        check(wait(lambda: pop.ready), "the packaged window opens in the private compositor")
        check(wait(lambda: pop.probe is None and pop.win.get_visible()), "the pointer probe closes once the window is placed")
        area = Gdk.Display.get_default().get_monitor(0).get_workarea()
        # In a Wayland session the X server can hold an old pointer position. The Launcher still opens at the pointer.
        pop.hide()
        target = (area.x + area.width // 3, area.y + area.height // 2)
        xdo("mousemove", *target)
        pop.open()
        check(wait(lambda: pop.probe is None and pop.win.get_visible() and pop.bounds() == pop.desired),
              "the Launcher opens again after the pointer moved")
        x, y, w, h = pop.bounds()
        check(abs(x + w // 2 - target[0]) <= 1 and abs(y + h // 2 - target[1]) <= 1,
              f"the Launcher opens centered on the pointer at {target}; observed {(x, y, w, h)}")
        # With a compositor the page draws its own rounded frame inside a transparent window.
        check(pop.rounded and pop.web.get_background_color().alpha == 0 and script(pop, """
            document.documentElement.dataset.rounded === 'true' && getComputedStyle(el('popup')).borderTopLeftRadius === '32px' &&
            getComputedStyle(document.body).backgroundColor === 'rgba(0, 0, 0, 0)'"""),
              "with a compositor the page draws a rounded frame in a transparent window")
        def alpha(px, py):
            shot = Gdk.pixbuf_get_from_window(pop.win.get_window(), 0, 0, *pop.win.get_size())
            if shot is None or not shot.get_has_alpha():
                return None
            return shot.get_pixels()[py * shot.get_rowstride() + px * shot.get_n_channels() + 3]
        check(wait(lambda: (alpha(2, 2), alpha(w - 3, 2), alpha(2, h - 3), alpha(w - 3, h - 3), alpha(w // 2, h // 2)) == (0, 0, 0, 0, 255)),
              f"the four window corners are transparent and the middle is opaque; observed {[alpha(2, 2), alpha(w - 3, h - 3), alpha(w // 2, h // 2)]}")
        capture = os.environ.get("BETTERICON_TEST_CAPTURE")
        if capture:
            Gdk.pixbuf_get_from_window(pop.win.get_window(), 0, 0, w, h).savev(capture, "png", [], [])
        join = (area.x + area.width // 2, area.y + area.height // 6)
        work = pop.limit(join)
        pop.place("launcher", join, work)
        check(wait(lambda: pop.bounds() == pop.desired), "Launcher reaches its starting frame")
        drag_at(pop, 490 - 18, 390 - 18, -34, -26)
        check(wait(lambda: tab_size(Catalog().prefs, "launcher") == (456, 364)), "Launcher saves the grip drag")
        pop.switch("manage")
        check(wait(lambda: pop.bounds() == pop.desired), "Manage Icons reaches its starting frame")
        x, y, w, h = pop.bounds()
        drag_at(pop, 4, h // 2, 30, 0)
        check(wait(lambda: tab_size(Catalog().prefs, "manage") == (820, 640)), "Manage Icons saves the edge drag")
        check(pop.bounds() == (x + 30, y, w - 30, h), "dragging the left edge holds the opposite edge in place")
        pop.switch("launcher")
        check(wait(lambda: pop.bounds()[2:] == (456, 364)), "returning to Launcher recalls its own drag")
        drag_given_up(pop, 4, 182, 30, 0)
        xdo("key", "Escape")
        check(wait(lambda: not pop.win.get_visible()), "once the button is released, Escape closes the window as ever")
        pop.open()
        check(wait(lambda: pop.probe is None and pop.win.get_visible() and pop.bounds()[2:] == (456, 364)),
              "the Launcher then opens at the size it had before that drag")
        rows = desktop.review_list([("", [f"application/x-bitest-{n:02d} (*.bitest{n:02d})" for n in range(80)])])
        seen = look_at_review(lambda: app.confirm("Apply Bitest?", rows, "Apply", "80 file types get its icons."),
                              "application/x-bitest-79 (*.bitest79)", every=True)
        check(scrolls(seen), "a review longer than the screen fits on it with the title bar that the window manager gives it, and "
              "its list takes the keys and the wheel" + ("" if scrolls(seen) else f"; {seen}"))
    finally:
        pop.hide()
        app.quit()


# ---- BetterIcon's own updates ----
class FeedServer:
    """GitHub's release pages as BetterIcon reads them, on this computer: /releases/latest leads to the latest release's
    tag, a release's files and SHA256SUMS.txt are under /releases/download/v<version>/, and /releases.atom holds the
    notes. slow makes each piece of a file wait, so a download can be caught while it runs."""

    def __init__(self):
        self.latest, self.files, self.notes, self.slow, self.broken = None, {}, {}, 0, set()
        # The paths asked for, in order.
        self.asked = []
        feed = self

        class Answer(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                feed.asked.append(self.path)
                if self.path.split("?")[0] in feed.broken:
                    self.wfile.write(b"garbage\r\n\r\n")
                    return
                if self.path == "/releases/latest":
                    if not feed.latest:
                        self.send_error(404)
                        return
                    self.send_response(302)
                    self.send_header("Location", f"/releases/tag/v{feed.latest}")
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                    return
                body = feed.atom() if self.path.startswith("/releases.atom") else feed.files.get(self.path)
                if body is None:
                    self.send_error(404)
                    return
                self.send_response(200)
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                for start in range(0, len(body), 1 << 15):
                    if feed.slow:
                        time.sleep(feed.slow)
                    try:
                        self.wfile.write(body[start:start + (1 << 15)])
                    except OSError:
                        return

            def log_message(self, *_):
                pass

        self.server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Answer)
        self.server.daemon_threads = True
        self.url = f"http://127.0.0.1:{self.server.server_address[1]}"
        Thread(target=self.server.serve_forever, daemon=True).start()

    def release(self, version, files, notes, sums=True):
        """A release: its files, {name: bytes}, and its notes as HTML. Without sums its SHA256SUMS.txt is not up yet."""
        self.notes[version] = notes
        folder = f"/releases/download/v{version}/"
        self.files.update({folder + name: data for name, data in files.items()})
        if sums:
            self.files[folder + "SHA256SUMS.txt"] = "".join(f"{hashlib.sha256(data).hexdigest()}  {name}\n"
                                                            for name, data in files.items()).encode()
        else:
            self.files.pop(folder + "SHA256SUMS.txt", None)

    def atom(self):
        entries = "".join(f'<entry><id>tag:github.com,2008:Repository/1/v{version}</id><title>{version}</title>'
                          f'<content type="html">{escape_html(notes)}</content></entry>'
                          for version, notes in sorted(self.notes.items(), key=lambda item: updates.parse_version(item[0]), reverse=True))
        return ('<?xml version="1.0" encoding="UTF-8"?><feed xmlns="http://www.w3.org/2005/Atom">' + entries + "</feed>").encode()

    def close(self):
        self.server.shutdown()
        self.server.server_close()


def release_archive(version, members=None):
    """A release's archive for Linux: by default the parts an update looks at, and a megabyte that can't be packed smaller."""
    top = f"BetterIcon-{version}-Linux/"
    members = members or {"install.sh": b"#!/bin/sh\nexit 1\n", "setup-desktop.py": b"", "app/VERSION": f"{version}\n".encode(),
                          "app/padding": os.urandom(1 << 20)}
    out = io.BytesIO()
    with tarfile.open(fileobj=out, mode="w:gz") as tar:
        for name, data in members.items():
            info = tarfile.TarInfo(top + name)
            info.size, info.mode = len(data), 0o755
            tar.addfile(info, io.BytesIO(data))
    return out.getvalue()


NOTES_PAGE = ("<p>BetterIcon is here.</p><h2>What&#39;s new</h2><ul><li><strong>On the Mac, icons fit.</strong> More.</li>"
              "<li><strong>Updates in place.</strong> Click <em>Update available</em> &amp; go.<ul><li>Nested <code>--no-start</code></li></ul></li>"
              "<li>The Windows window has a shadow.</li><li>Linux gets the eye. Also Windows.</li></ul><h3>macOS</h3><p>Only Mac things.</p>"
              "<h2>Downloads</h2><p>Files</p><script>alert(1)</script><img src=x onerror=alert(2)>")


def fixture():
    user = Path(os.environ["XDG_DATA_HOME"]) / "applications"
    system = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications"
    user.mkdir(parents=True, exist_ok=True)
    system.mkdir(parents=True, exist_ok=True)
    payload = "[Desktop Entry]\nType=Application\nName={}\nExec=/usr/bin/touch " + str(home / "launched") + "\nIcon=applications-graphics\n\n[Desktop Action Other]\nIcon=unchanged-action\n"
    photo = system / "org.artcraft.PhotoCraft.desktop"
    film = user / "FilmCraft.desktop"
    # PhotoCraft opens a file type of its own, listed in the system folder's desktop database as an installed app's is.
    photo.write_text(payload.format("PhotoCraft").replace("Icon=applications-graphics\n",
                                                          "Icon=applications-graphics\nMimeType=application/x-bitest-photo;\n", 1))
    film.write_text(payload.format("FilmCraft"))
    (user / "Unrelated.desktop").write_text(payload.format("Other app"))
    (user / "Hidden.desktop").write_text(payload.format("VectorCraft").replace("Type=Application","Type=Application\nHidden=true"))
    subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
    return photo, film


def apps_for(kind):
    """What gio mime lists for a file type, asked in a fresh process, because GIO reads the desktop databases once."""
    return subprocess.run(["gio", "mime", kind], capture_output=True, text=True).stdout


def default_app(kind):
    """The default application gio mime names for a file type, or None."""
    match = re.search(r"^Default application for .*?: (\S+)\s*$", apps_for(kind), re.M)
    return match.group(1) if match else None


def launch_tiles(cat, photo):
    """An app's menu entry and a copy of it on the Desktop share one Launcher tile; a renamed copy, or one that runs
    another command, keeps its own. Every entry stays in the catalog for Apply and Restore."""
    from catalog import launch_entries
    desktop_dir = Path(GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_DESKTOP) or home / "Desktop")
    created = not desktop_dir.exists()
    desktop_dir.mkdir(parents=True, exist_ok=True)
    data = photo.read_text()
    same, renamed, other, written = (desktop_dir / name for name in ("PhotoCraft copy.desktop", "PhotoCraft renamed.desktop",
                                                                      "PhotoCraft safe.desktop", "PhotoCraft written.desktop"))
    same.write_text(data)
    renamed.write_text(re.sub(r"(?m)^Name=.*$", "Name=PhotoCraft with OpenFill", data, count=1))
    other.write_text(re.sub(r"(?m)^Exec=(.*)$", r"Exec=\1 --safe-mode", data, count=1))
    # The same command, written as another program writes it: in quotes, by its name on PATH and with a field code.
    written.write_text(re.sub(r"(?m)^Exec=/usr/bin/touch (.*)$", r'Exec=touch "\1" %U', data, count=1))
    for path in (same, renamed, other, written):
        path.chmod(0o755)
    try:
        cat.discover()
        photos = [e for e in cat.entries.values() if e.craft == "PhotoCraft"]
        tiles = [e for e in launch_entries(list(cat.entries.values())) if e.craft == "PhotoCraft"]
        files = sorted(Path(e.file).name for e in tiles)
        order = [e.id for e in launch_entries(list(cat.entries.values()))]
        kept_order = order == [k for k in cat.entries if k in order]
        ok = (len(photos) == 5 and len(tiles) == 3 and photo.name in files and same.name not in files and
              written.name not in files and renamed.name in files and other.name in files and kept_order)
    finally:
        for path in (same, renamed, other, written):
            path.unlink(missing_ok=True)
        if created:
            desktop_dir.rmdir()
        cat.discover()
    check(ok, "an app's menu entry and a copy on the Desktop that starts the same thing, however its command is written, share "
          "one Launcher tile, the menu entry's, while a renamed copy and one with another command keep their own, in the "
          "catalog's order" +
          ("" if ok else f"; catalog {[Path(e.file).name for e in photos]}, tiles {files}, order kept {kept_order}"))


def desktop_database(cat, backend, pack, photo, formats):
    """BetterIcon's rebuilds of the user's desktop database: set off only by desktop entries BetterIcon wrote, keeping the
    default app of every file type a themed app shares, run also when the file icon work fails, and a missing tool
    named in the status."""
    from project_icons import ProjectIcons
    user, system = backend.apps, photo.parent
    database = user / "mimeinfo.cache"
    # Another tool's entry in the user's folder, newer than the database. BetterIcon has written nothing.
    other = user / "zz-bitest-other.desktop"
    os.utime(database, (time.time() - 60,) * 2)
    other.write_text("[Desktop Entry]\nType=Application\nName=Other viewer\nExec=/usr/bin/true\n"
                     "MimeType=application/x-bitest-other;\n")
    before = database.read_bytes()
    result = ProjectIcons(cat.data, formats).reconcile()
    untouched = not result.desktop and database.read_bytes() == before
    listed = other.name in apps_for("application/x-bitest-other")
    other.unlink()
    check(untouched and not listed, "the file icon check leaves the user's desktop database alone for desktop entries "
          "BetterIcon never wrote, so their apps take no file type" +
          ("" if untouched and not listed else f"; rebuilt {result.desktop}, listed {listed}"))
    # A themed app that shares a file type with another app, which the system cache lists first.
    craft = next(c for c in ("WordCraft", "SoundCraft", "SolidCraft", "DeckCraft") if c in pack.icons)
    viewer, themed = system / "aaa.bitest.Viewer.desktop", system / f"zz.bitest.{craft}.desktop"
    viewer.write_text("[Desktop Entry]\nType=Application\nName=Example Viewer\nExec=/usr/bin/true\n"
                      "MimeType=application/x-bitest-doc;\n")
    themed.write_text(f"[Desktop Entry]\nType=Application\nName={craft}\nExec=/usr/bin/true\nIcon=applications-graphics\n"
                      "MimeType=application/x-bitest-doc;application/x-bitest-own;\n")
    subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
    try:
        cat.discover()
        first = default_app("application/x-bitest-doc")
        backend.apply(backend.review(cat.entries, pack.icons, only=craft))
        copied = (user / themed.name).is_file()
        kept, own = default_app("application/x-bitest-doc"), default_app("application/x-bitest-own")
        listed = themed.name in apps_for("application/x-bitest-doc")
        cat.discover()
        backend.apply(backend.review(cat.entries, {}, True, craft))
        after = default_app("application/x-bitest-doc")
        left = [p.name for p in (user / "mimeapps.list", cat.data / "desktop-defaults.json") if p.exists()]
    finally:
        viewer.unlink()
        themed.unlink()
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        cat.discover()
    ok = (first == kept == after == viewer.name and own == themed.name and listed and copied and
          not (user / themed.name).exists() and not left)
    check(ok, "applying app icons keeps the default app of a file type the themed app shares with another app, the app "
          "keeps its own type, and restoring the icons takes the kept default back" +
          ("" if ok else f"; defaults {first}, {kept}, {after}, own {own}, listed {listed}, left {left}"))
    # A stale database while the file icon work fails, then with update-desktop-database missing.
    backend.apply(backend.review(cat.entries, pack.icons, only="PhotoCraft"))
    database.write_text("[MIME Cache]\n")
    os.utime(database, (time.time() - 86400,) * 2)
    with patch.object(ProjectIcons, "_reconcile", side_effect=OSError(errno.EACCES, os.strerror(errno.EACCES))):
        try:
            ProjectIcons(cat.data, formats).reconcile()
        except OSError:
            pass
    rebuilt = photo.name in database.read_text()
    database.write_text("[MIME Cache]\n")
    os.utime(database, (time.time() - 86400,) * 2)
    real_which = shutil.which
    with patch("catalog.shutil.which", lambda name, *rest, **options:
               None if name == "update-desktop-database" else real_which(name, *rest, **options)):
        note = getattr(ProjectIcons(cat.data, formats).reconcile(), "desktop_note", "")
    ProjectIcons(cat.data, formats).reconcile()
    cat.discover()
    backend.apply(backend.review(cat.entries, {}, True, "PhotoCraft"))
    ok = (rebuilt and "desktop-file-utils" in note and photo.name not in database.read_text() and
          json.loads(backend.file.read_text()) == {})
    check(ok, "the file icon check brings a stale desktop database up to date for BetterIcon's copies even when the "
          "file icon work fails, and names a missing update-desktop-database" +
          ("" if ok else f"; rebuilt {rebuilt}, note {note!r}"))


# The name, command line and file GIO uses for a desktop id, asked in a fresh process, because GIO reads the desktop
# entries once per process.
APP_INFO = r'''
import json, sys, gi
gi.require_version("Gio", "2.0")
from gi.repository import Gio
info = Gio.DesktopAppInfo.new(sys.argv[1])
print(json.dumps(None if info is None else [info.get_name(), info.get_commandline(), info.get_filename()]))
'''


def app_info(desktop_id):
    proc = subprocess.run([sys.executable, "-I", "-c", APP_INFO, desktop_id], capture_output=True, text=True,
                          env=lookup_env(), timeout=120)
    return json.loads(proc.stdout) if proc.returncode == 0 and proc.stdout.strip() else None


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def entry_updates(cat, backend, photo, formats):
    """BetterIcon's desktop entries after app updates, as the checks the app runs see them: a package upgrade that
    changes a system entry, Restore and Apply after an update, a Launcher AppImage entry rewritten, a user's own edits,
    an app removed, and the default apps BetterIcon keeps, which follow the system's own choice."""
    import catalog
    from catalog import desktop_icon, entry_icon
    from project_icons import ProjectIcons
    user, system = backend.apps, photo.parent
    folder = home / "entry-art"
    folder.mkdir(exist_ok=True)
    icons = {}
    for i, craft in enumerate(("WordCraft", "SoundCraft", "DeckCraft", "VectorCraft", "GridCraft")):
        icons[craft] = folder / f"{craft}.png"
        icons[craft].write_bytes(png_square(64, 0x205080ff + (i << 16)))
    made = []

    def entry(name, display, kinds="", where=None):
        path = (where or system) / name
        path.write_text(f"[Desktop Entry]\nType=Application\nName={display}\nExec=/usr/bin/true %F\nTryExec=/usr/bin/true\n"
                        "Icon=applications-graphics\n" + (f"MimeType={kinds}\n" if kinds else ""))
        made.append(path)
        return path

    def system_db():
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)

    def check_now():
        """A check as the app runs it: the file icon reconcile, which brings BetterIcon's desktop entries along."""
        return ProjectIcons(cat.data, formats).reconcile().entries

    def records():
        return json.loads(backend.file.read_text()) if backend.file.is_file() else {}

    def kept():
        return json.loads(backend.kept.read_text()).get("defaults", {}) if backend.kept.is_file() else {}

    def apply(craft):
        cat.discover()
        return backend.apply(backend.review(cat.entries, icons, only=craft))

    def restore(craft):
        return backend.apply(backend.review(cat.entries, {}, True, craft))

    def drop(*paths):
        for path in paths:
            path.unlink(missing_ok=True)
        system_db()
        cat.discover()

    listed = user / "mimeapps.list"
    # An account an earlier version left with a user desktop database older than BetterIcon's copy, which hides the
    # app's file types there. The system lists the themed app first for a type it shares with another app.
    writer = entry("aaa.bitest.wordcraft.desktop", "WordCraft", "application/x-bitest-docx;application/x-bitest-own;")
    chat = entry("zzz.bitest.chat.desktop", "Chat", "application/x-bitest-docx;")
    system_db()
    apply("WordCraft")
    copy, database, aside = user / writer.name, user / "mimeinfo.cache", home / "copy-aside.desktop"
    shutil.move(copy, aside)
    subprocess.run(["update-desktop-database", "-q", str(user)], check=True)
    shutil.move(aside, copy)
    os.utime(database, (time.time() - 3600,) * 2)
    earlier = default_app("application/x-bitest-docx")
    synced = check_now()
    first = default_app("application/x-bitest-docx")
    ok = earlier == chat.name and first == writer.name and synced.rebuilt and not kept() and not listed.exists()
    check(ok, "on an account whose desktop database an earlier version left older than BetterIcon's copy, the first check "
          "keeps no default, so a file type the themed app shares keeps the system's own choice" +
          ("" if ok else f"; defaults {earlier} then {first}, kept {kept()}"))
    restore("WordCraft")
    drop(writer, chat)
    # A kill between keeping a default and recording it, whichever of the two writes comes second.
    peer = entry("aaa.bitest.Peer.desktop", "Example Peer", "application/x-bitest-kill;")
    deck_system = entry("zz.bitest.deckcraft.desktop", "DeckCraft", "application/x-bitest-kill;")
    system_db()
    cat.discover()
    real_atomic, seen = catalog.atomic, []

    def second(path, data, mode=0o600):
        if path.name in ("desktop-defaults.json", "mimeapps.list"):
            seen.append(path.name)
            if len(seen) == 2:
                raise Killed()
        return real_atomic(path, data, mode)
    with patch("catalog.atomic", second):
        try:
            backend.apply(backend.review(cat.entries, icons, only="DeckCraft"))
        except Killed:
            pass
    restore("DeckCraft")
    left = listed.is_file() and "x-bitest-kill" in listed.read_text()
    ok = len(seen) == 2 and not left and not backend.kept.exists() and not (user / deck_system.name).exists()
    check(ok, "a kill between keeping a default and recording it leaves nothing BetterIcon cannot take back" +
          ("" if ok else f"; writes {seen}, left {left}, record {backend.kept.exists()}"))
    drop(peer, deck_system)
    # A package upgrade changes WordCraft's system entry: its command, the program it tries, its file types and name.
    word = entry("ai.bitest.wordcraft.desktop", "WordCraft", "application/x-bitest-word;")
    system_db()
    apply("WordCraft")
    copy = user / word.name
    icon = entry_icon(copy.read_bytes()) if copy.is_file() else None
    word.write_text(word.read_text().replace("Name=WordCraft\n", "Name=WordCraft Next\n")
                    .replace("Exec=/usr/bin/true %F", "Exec=/usr/bin/env true --next %F")
                    .replace("TryExec=/usr/bin/true", "TryExec=/usr/bin/env")
                    .replace("MimeType=application/x-bitest-word;", "MimeType=application/x-bitest-word;application/x-bitest-word2;"))
    system_db()
    hidden = word.name not in apps_for("application/x-bitest-word2")
    synced = check_now()
    record, info = records().get(str(copy), {}), app_info(word.name)
    ok = (backend.asset(icon) and hidden and copy.read_bytes() == desktop_icon(word.read_bytes(), icon) and
          record.get("applied") == sha(copy) and record.get("source") == str(word) and record.get("sourceHash") == sha(word)
          and synced.updated == ["WordCraft Next"] and word.name in apps_for("application/x-bitest-word2") and
          info is not None and info[0] == "WordCraft Next" and "--next" in info[1] and info[2] == str(copy))
    check(ok, "a package upgrade that changes Exec, TryExec, MimeType and Name in a system entry brings BetterIcon's copy "
          "up to date at the next check, with BetterIcon's icon, and the app opens its new file type" +
          ("" if ok else f"; updated {synced.updated}, hidden {hidden}, GIO {info}"))
    # Restore takes back the copy the re-sync wrote, which its record knows as BetterIcon's.
    resynced = copy.is_file() and copy.read_bytes() == desktop_icon(word.read_bytes(), icon)
    plan = backend.review(cat.entries, {}, True, "WordCraft")
    offered = [how for _, how, _ in plan] == ["Restore"]
    backend.apply(plan)
    info = app_info(word.name)
    ok = (resynced and offered and not copy.exists() and str(copy) not in records() and info is not None and
          info[2] == str(word) and info[0] == "WordCraft Next" and word.name in apps_for("application/x-bitest-word2"))
    check(ok, "Restore after a re-sync removes BetterIcon's copy, and the desktop uses the app's updated entry" +
          ("" if ok else f"; re-synced {resynced}, offered {offered}, GIO {info}"))
    # A Launcher-installed AppImage: the Launcher writes the entry in the user's folder, and rewrites it at each update.
    images = home / "Applications"
    images.mkdir(exist_ok=True)

    def appimage(version):
        path = images / f"deckcraft-{version}-linux-x86_64.AppImage"
        path.write_text("#!/bin/sh\nexit 0\n")
        path.chmod(0o755)
        return path

    def launcher(image):
        return (f"[Desktop Entry]\nType=Application\nName=DeckCraft\nExec={image} %F\nIcon=ai.storyteller.deckcraft\n"
                "Terminal=false\nCategories=Office;\nX-ArtCraft-Launcher=true\n").encode()

    def update(previous, version):
        """The Launcher's update: a new AppImage, the old one removed, the entry written again with the app's icon."""
        image = appimage(version)
        previous.unlink(missing_ok=True)
        deck.write_bytes(launcher(image))
        return image, deck.read_bytes()

    deck = user / "ai.storyteller.deckcraft.desktop"
    image = appimage("0.1.0")
    deck.write_bytes(launcher(image))
    apply("DeckCraft")
    icon = entry_icon(deck.read_bytes())
    image, rewritten = update(image, "0.2.0")
    synced = check_now()
    again = deck.read_bytes() == desktop_icon(rewritten, icon) and synced.updated == ["DeckCraft"]
    rebased = base64.b64decode(records().get(str(deck), {}).get("original") or b"") == rewritten
    restore("DeckCraft")
    exact = deck.read_bytes() == rewritten and str(deck) not in records()
    apply("DeckCraft")
    deck.unlink()
    check_now()
    dropped = str(deck) not in records()
    deck.write_bytes(rewritten)
    ok = backend.asset(icon) and again and rebased and exact and dropped
    check(ok, "a Launcher AppImage entry an app update rewrote gets BetterIcon's icon back at the next check, Restore then "
          "gives back the updated entry exactly, and an entry deleted with its app loses its record" +
          ("" if ok else f"; again {again}, rebased {rebased}, exact {exact}, dropped {dropped}"))
    # Apply and Restore right after an update, before any check: a system entry and the Launcher's entry.
    apply("WordCraft")
    word.write_text(word.read_text().replace("--next", "--latest"))
    system_db()
    cat.discover()
    plan = backend.review(cat.entries, icons, only="WordCraft")
    took_in = ([how for _, how, _ in plan] == ["Apply"] and backend.apply(plan) == 1 and
               copy.read_bytes() == desktop_icon(word.read_bytes(), entry_icon(copy.read_bytes())) and
               b"--latest" in copy.read_bytes())
    restore("WordCraft")
    apply("DeckCraft")
    image, rewritten = update(image, "0.3.0")
    plan = backend.review(cat.entries, {}, True, "DeckCraft")
    offered = [how for _, how, _ in plan] == ["Restore"]
    backend.apply(plan)
    restored_now = deck.read_bytes() == rewritten and str(deck) not in records()
    apply("DeckCraft")
    image, rewritten = update(image, "0.4.0")
    cat.discover()
    plan = backend.review(cat.entries, icons, only="DeckCraft")
    applied_now = ([how for _, how, _ in plan] == ["Apply"] and backend.apply(plan) == 1 and
                   deck.read_bytes() == desktop_icon(rewritten, icon) and
                   base64.b64decode(records().get(str(deck), {}).get("original") or b"") == rewritten)
    restore("DeckCraft")
    ok = took_in and offered and restored_now and applied_now and deck.read_bytes() == rewritten
    check(ok, "Apply icons and Restore work for entries an update changed before any check ran: Apply takes in the "
          "updated system entry, and Restore and Apply accept the entry the Launcher rewrote" +
          ("" if ok else f"; took in {took_in}, offered {offered}, restored {restored_now}, applied {applied_now}"))
    # The user's own edits and updates at once: an edited copy and an entry edited in place with BetterIcon's icon kept
    # stay as they are, while the untouched copy and the entry the Launcher rewrote are brought up to date.
    sound = entry("zz.bitest.soundcraft.desktop", "SoundCraft", "application/x-bitest-sound;")
    system_db()
    grid, grid_image = user / "ai.storyteller.gridcraft.desktop", images / "gridcraft-0.1.0-linux-x86_64.AppImage"
    grid_image.write_text("#!/bin/sh\nexit 0\n")
    grid_image.chmod(0o755)
    grid.write_bytes(launcher(grid_image).replace(b"DeckCraft", b"GridCraft").replace(b"deckcraft", b"gridcraft"))
    for craft in ("WordCraft", "SoundCraft", "DeckCraft", "GridCraft"):
        apply(craft)
    sound_copy, edited = user / sound.name, copy.read_bytes().replace(b"Name=WordCraft Next", b"Name=My WordCraft")
    copy.write_bytes(edited)
    deck_edit = deck.read_bytes() + b"Keywords=slides;\n"
    deck.write_bytes(deck_edit)
    grid_icon, sound_icon = entry_icon(grid.read_bytes()), entry_icon(sound_copy.read_bytes())
    for path in (word, sound):
        path.write_text(re.sub(r"^Exec=/usr/bin/", "Exec=/usr/bin/env ", path.read_text(), flags=re.M))
    system_db()
    grid_new = launcher(grid_image).replace(b"DeckCraft", b"GridCraft").replace(b"deckcraft", b"gridcraft") + b"Comment=New\n"
    grid.write_bytes(grid_new)
    synced = check_now()
    cat.discover()
    marked = [how for _, how, _ in backend.review(cat.entries, icons, only="WordCraft")]
    ok = (copy.read_bytes() == edited and deck.read_bytes() == deck_edit and str(copy) in records() and
          str(deck) in records() and sound_copy.read_bytes() == desktop_icon(sound.read_bytes(), sound_icon) and
          grid.read_bytes() == desktop_icon(grid_new, grid_icon) and sorted(synced.updated) == ["GridCraft", "SoundCraft"]
          and marked == ["Skip externally changed entry"])
    check(ok, "the checks tell a user's own edit from an update: BetterIcon's copy the user edited and an entry edited in "
          "place that kept BetterIcon's icon stay as they are, also after a package upgrade, while the untouched ones "
          "are brought up to date" + ("" if ok else f"; updated {synced.updated}, review {marked}"))
    restore("SoundCraft")
    restore("GridCraft")
    for path in (copy, deck):
        path.unlink()
    check_now()
    drop(word, sound, grid, grid_image)
    for path in images.iterdir():
        path.unlink()
    # An app removed while BetterIcon's copy of its entry is applied and keeps a default for a type it shares.
    peer = entry("aaa.bitest.Peer2.desktop", "Example Peer", "application/x-bitest-shared;")
    sound = entry("zz.bitest.soundcraft2.desktop", "SoundCraft", "application/x-bitest-shared;application/x-bitest-sound;")
    system_db()
    apply("SoundCraft")
    copy = user / sound.name
    pinned = kept() == {"application/x-bitest-shared": peer.name} and default_app("application/x-bitest-shared") == peer.name
    drive, away = home.parent / "removable-apps", home.parent / "removable-apps-away"
    drive.mkdir()
    entry("GridCraft.desktop", "GridCraft", where=drive)
    cat.update(folders=[str(drive)])
    apply("GridCraft")
    grid_copy = next((Path(k) for k, r in records().items() if r.get("craft") == "GridCraft"), user / "none")
    drive.rename(away)
    drop(sound)
    synced = check_now()
    removed = (not copy.exists() and str(copy) not in records() and synced.removed == ["SoundCraft"] and not kept() and
               not listed.exists() and default_app("application/x-bitest-shared") == peer.name)
    stayed = grid_copy.is_file() and str(grid_copy) in records()
    away.rename(drive)
    (drive / "GridCraft.desktop").unlink()
    later = check_now()
    gone = not grid_copy.exists() and str(grid_copy) not in records() and later.removed == ["GridCraft"]
    cat.update(folders=[])
    shutil.rmtree(drive)
    ok = pinned and removed and stayed and gone
    check(ok, "when an app is removed, the next check removes BetterIcon's copy of its entry, its record and the default "
          "it kept, while a copy from an added folder that is not there right now stays" +
          ("" if ok else f"; pinned {pinned}, removed {removed} {synced.removed}, stayed {stayed}, gone {gone}"))
    drop(peer)
    # Kept defaults follow a re-sync, and the user's own choice in ~/.config/mimeapps.list counts on both sides.
    viewer = entry("aaa.bitest.Viewer3.desktop", "Example Viewer", "application/x-bitest-later;")
    vector = entry("zz.bitest.vectorcraft.desktop", "VectorCraft", "application/x-bitest-vec;")
    system_db()
    apply("VectorCraft")
    copy, original, shared = user / vector.name, vector.read_text(), "application/x-bitest-later"
    none_yet = not kept()
    vector.write_text(original.replace("MimeType=application/x-bitest-vec;",
                                       "MimeType=application/x-bitest-vec;application/x-bitest-later;"))
    system_db()
    check_now()
    followed = (kept() == {shared: viewer.name} and default_app(shared) == viewer.name and
                vector.name in apps_for(shared))
    Gio.DesktopAppInfo.new_from_filename(str(copy)).set_as_default_for_type(shared)
    check_now()
    chosen = default_app(shared) == vector.name and not kept()
    Gio.AppInfo.reset_type_associations(shared)
    check_now()
    again = kept() == {shared: viewer.name}
    vector.write_text(original)
    system_db()
    check_now()
    released = not kept() and not listed.exists() and default_app(shared) == viewer.name
    restore("VectorCraft")
    drop(viewer, vector)
    ok = none_yet and followed and chosen and again and released
    check(ok, "kept defaults follow a re-sync: a file type an update makes the themed app share keeps the system's "
          "default, the user's own choice wins over it, and it goes once the app stops declaring the type" +
          ("" if ok else f"; followed {followed}, chosen {chosen}, again {again}, released {released}"))
    for path in made:
        path.unlink(missing_ok=True)
    system_db()
    cat.discover()
    shutil.rmtree(folder)
    images.rmdir()
    if records() or listed.exists() or backend.kept.exists():
        raise AssertionError(f"the desktop entry checks left {records()}, {listed.exists()}, {backend.kept.exists()}")


def new_apps(cat, backend, photo, formats):
    """The applied icon pack for ArtCraft apps installed after Apply icons, as the checks the app runs give it: the first
    look only notes the apps that are there, a newly installed app gets the pack's icon with a record Restore takes
    back, apps the pack has no image for, entries restored on their own and the original icons are left alone, and an
    entry an update rewrote whose record does not name BetterIcon's image gets the pack's image of its app."""
    from catalog import desktop_icon, entry_icon
    from project_icons import ProjectIcons
    user, system = backend.apps, photo.parent
    folder = home / "new-app-art"
    folder.mkdir(exist_ok=True)
    art = {}
    for i, craft in enumerate(("DeckCraft", "GridCraft", "TextureCraft", "FigCraft")):
        art[craft] = folder / f"{craft}.png"
        art[craft].write_bytes(png_square(64, 0x30a050ff + (i << 8)))
    # The preferences the app keeps: the applied pack, the entries restored on their own, the added folders.
    prefs, applied, made = home / "new-app-preferences.json", "Fixture/New apps", []

    def settings(pack=applied, restored=()):
        prefs.write_text(json.dumps(dict(appliedPack=pack, restored=list(restored), folders=[])))

    def entry(name, display):
        path = system / name
        path.write_text(f"[Desktop Entry]\nType=Application\nName={display}\nExec=/usr/bin/true %F\n"
                        "Icon=applications-graphics\n")
        made.append(path)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        return path

    def check_now():
        """A check as the app runs it, with what the app knows about the applied pack."""
        return ProjectIcons(cat.data, formats).reconcile(fresh=dict(config=prefs, pack=applied, icons=dict(art))).entries

    def records():
        return json.loads(backend.file.read_text()) if backend.file.is_file() else {}

    def known():
        return json.loads(backend.known.read_text()).get("known") if backend.known.is_file() else None

    def asset(craft):
        return backend.assets / (sha(art[craft]) + ".png")

    backend.known.unlink(missing_ok=True)
    settings()
    deck = entry("zz.bitest.newdeck.desktop", "DeckCraft")
    first = check_now()
    noted = known()
    grid = entry("zz.bitest.newgrid.desktop", "GridCraft")
    synced = check_now()
    copy = user / grid.name
    record = records().get(str(copy), {})
    themed = (copy.is_file() and copy.read_bytes() == desktop_icon(grid.read_bytes(), asset("GridCraft")) and
              asset("GridCraft").is_file() and record.get("original") is None and record.get("source") == str(grid) and
              record.get("icon") == str(asset("GridCraft")) and synced.themed == ["GridCraft"] and
              not (user / deck.name).exists())
    cat.discover()
    plan = backend.review(cat.entries, {}, True, "GridCraft")
    offered = [how for _, how, _ in plan] == ["Restore"]
    backend.apply(plan)
    ok = (not first.themed and noted is not None and deck.name in noted and grid.name not in noted and themed and
          offered and not copy.exists() and str(copy) not in records())
    check(ok, "a newly installed ArtCraft app gets the applied icon pack at the next check, with a record Restore takes "
          "back, while the first look only notes the apps that are there" +
          ("" if ok else f"; first {first.themed}, noted {noted}, themed {synced.themed} {themed}, offered {offered}"))
    # GridCraft was restored on its own, then removed and installed again, while FigCraft, which the pack draws, and
    # SoundCraft, which it does not, are installed. Then the original icons, and a pack applied after the check began.
    settings(restored=[grid.name])
    grid.unlink()
    subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
    check_now()
    dropped = grid.name not in (known() or [grid.name])
    entry(grid.name, "GridCraft")
    fig = entry("zz.bitest.newfig.desktop", "FigCraft")
    sound = entry("zz.bitest.newsound.desktop", "SoundCraft")
    mixed = check_now()
    left = not (user / grid.name).exists() and not (user / sound.name).exists() and (user / fig.name).is_file()
    settings(DEFAULT_ID)
    texture = entry("zz.bitest.newtexture.desktop", "TextureCraft")
    originals = check_now()
    settings("Fixture/Another pack")
    other = check_now()
    alone = not (user / texture.name).exists()
    texture.unlink()
    subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
    settings()
    backend.apply(backend.review(cat.entries, {}, True, "FigCraft"))
    ok = (dropped and mixed.themed == ["FigCraft"] and left and not originals.themed and not other.themed and alone and
          not records())
    check(ok, "a newly installed app is left alone when the applied pack has no image for it, when the user restored its "
          "entry on its own, while the original icons are applied, and when another pack was applied after the check "
          "began" + ("" if ok else f"; dropped {dropped}, themed {mixed.themed} {originals.themed} {other.themed}, "
                                   f"left {left} {alone}"))
    # The Launcher rewrote an AppImage app's entry at an update, and an earlier version recorded the entry without
    # naming BetterIcon's image.
    launcher = user / "ai.storyteller.deckcraft.desktop"

    def launcher_entry(version):
        return (f"[Desktop Entry]\nType=Application\nName=DeckCraft\nExec=/usr/bin/true --version {version} %F\n"
                "Icon=ai.storyteller.deckcraft\nX-ArtCraft-Launcher=true\n").encode()

    def unnamed():
        saved = records()
        saved.get(str(launcher), {}).pop("icon", None)
        backend.file.write_text(json.dumps(saved))

    def mine():
        cat.discover()
        return {key: e for key, e in cat.entries.items() if e.file == launcher}
    launcher.write_bytes(launcher_entry(1))
    backend.apply(backend.review(mine(), {"DeckCraft": art["DeckCraft"]}))
    unnamed()
    launcher.write_bytes(launcher_entry(2))
    back = check_now()
    put_back = (launcher.read_bytes() == desktop_icon(launcher_entry(2), asset("DeckCraft")) and back.updated == ["DeckCraft"]
                and base64.b64decode(records().get(str(launcher), {}).get("original") or b"") == launcher_entry(2) and
                records().get(str(launcher), {}).get("icon") == str(asset("DeckCraft")))
    unnamed()
    settings(DEFAULT_ID)
    launcher.write_bytes(launcher_entry(3))
    gone = check_now()
    # The original icons are what the user chose, so no note asks to apply icons again.
    forgotten = (not gone.unthemed and not gone.updated and str(launcher) not in records() and
                 launcher.read_bytes() == launcher_entry(3))
    settings()
    plan = backend.review(mine(), {"DeckCraft": art["DeckCraft"]})
    again = [how for _, how, _ in plan] == ["Apply"] and backend.apply(plan) == 1
    backend.apply(backend.review(cat.entries, {}, True, "DeckCraft"))
    restored = launcher.read_bytes() == launcher_entry(3) and not records()
    launcher.unlink()
    ok = put_back and forgotten and again and restored
    check(ok, "an entry an update rewrote, whose record from an earlier version does not name BetterIcon's image, gets "
          "the applied pack's image of its app back, and while no pack is applied it loses its record, so Apply and "
          "Restore work for it again" + ("" if ok else f"; put back {put_back} {back.updated}, forgotten {forgotten} "
                                                      f"{gone.unthemed}, again {again}, restored {restored}"))
    for path in made:
        path.unlink(missing_ok=True)
    subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
    cat.discover()
    backend.known.unlink(missing_ok=True)
    prefs.unlink()
    shutil.rmtree(folder)
    if records() or (user / "mimeapps.list").exists() or backend.kept.exists():
        raise AssertionError(f"the new app checks left {records()}")


class Rules:
    """A private applied pack and preferences for the checks of entry_rules, handed to each check as the app hands
    them, and what those checks share."""

    def __init__(self, cat, backend, photo, formats):
        self.cat, self.backend, self.formats = cat, backend, formats
        self.user, self.system = backend.apps, photo.parent
        self.folder = home / "rule-art"
        self.folder.mkdir(exist_ok=True)
        self.art = {}
        for i, craft in enumerate(("GridCraft", "DeckCraft", "FigCraft", "WordCraft", "LightCraft")):
            self.art[craft] = self.folder / f"{craft}.png"
            self.art[craft].write_bytes(png_square(64, 0x7050a0ff + (i << 8)))
        self.prefs, self.applied, self.made = home / "rule-preferences.json", "Fixture/Rules", []
        backend.known.unlink(missing_ok=True)
        self.settings()

    def settings(self, pack=None, folders=()):
        self.prefs.write_text(json.dumps(dict(appliedPack=pack or self.applied, restored=[],
                                              folders=[str(f) for f in folders])))

    def check_now(self):
        """A check as the app runs it, with what the app knows about the applied pack."""
        from project_icons import ProjectIcons
        return ProjectIcons(self.cat.data, self.formats).reconcile(
            fresh=dict(config=self.prefs, pack=self.applied, icons=dict(self.art))).entries

    def records(self):
        return json.loads(self.backend.file.read_text()) if self.backend.file.is_file() else {}

    def asset(self, craft):
        return self.backend.assets / (sha(self.art[craft]) + ".png")

    def apply(self, craft):
        self.cat.discover()
        return self.backend.apply(self.backend.review(self.cat.entries, self.art, only=craft))

    def plan(self, only=None):
        self.cat.discover()
        return self.backend.review(self.cat.entries, {}, True, only)

    @staticmethod
    def own(name, display):
        return (f"[Desktop Entry]\nType=Application\nName={display}\nExec=/usr/bin/true %F\nIcon={name}-original\n").encode()

    def system_db(self):
        subprocess.run(["update-desktop-database", "-q", str(self.system)], check=True)

    def folders(self, *paths):
        self.cat.update(folders=[str(p) for p in paths])
        self.settings(folders=paths)

    @staticmethod
    def launcher(version, icon="ai.storyteller.deckcraft"):
        return (f"[Desktop Entry]\nType=Application\nName=DeckCraft\nExec=/usr/bin/true --version {version} %F\n"
                f"Icon={icon}\nX-ArtCraft-Launcher=true\n").encode()

    def tools(self):
        return (self.check_now, self.records, self.apply, self.plan, self.asset, self.own, self.folders, self.settings,
                self.launcher, self.system_db)

    def close(self):
        for path in self.made:
            path.unlink(missing_ok=True)
        self.system_db()
        self.cat.update(folders=[])
        self.cat.discover()
        self.backend.known.unlink(missing_ok=True)
        self.prefs.unlink(missing_ok=True)
        shutil.rmtree(self.folder)
        if self.records() or (self.user / "mimeapps.list").exists() or self.backend.kept.exists():
            raise AssertionError(f"the entry rule checks left {self.records()}")


def entry_rules(cat, backend, photo, formats):
    """What the checks do with entries BetterIcon edits in place and with folders besides the applications folders: an
    entry away for a while keeps its backup, a folder's first look only notes its entries, the original icons applied
    leave an updated entry as it is, an entry BetterIcon cannot write holds up nothing else, and an icon of the user's
    own stays."""
    rules = Rules(cat, backend, photo, formats)
    for job in (away_entries, added_folder, original_updates, unwritable_entry, own_icon):
        job(rules)
    rules.close()


def away_entries(r):
    """An entry themed in place in a folder added in the tray menu, on a drive that is away for a while: at a check, at
    Restore, and while a Restore that stopped part way is still due; then the folder stays while the drive is away; and
    a launcher on the Desktop that goes to the Trash during a check."""
    from catalog import desktop_icon
    check_now, records, apply, plan, asset, own, folders, settings, launcher, system_db = r.tools()
    backend = r.backend
    share = home / "NAS" / "apps"
    share.mkdir(parents=True)
    grid, original = share / "GridCraft.desktop", own("gridcraft", "GridCraft")
    grid.write_bytes(original)
    folders(share)
    check_now()
    apply("GridCraft")
    themed = grid.read_bytes() == desktop_icon(original, asset("GridCraft"))
    (home / "NAS").rename(home / "NAS-away")
    check_now()
    kept_check = str(grid) in records()
    away = plan()
    skipped = [(p, how) for p, how, _ in away] == [(grid, "Skip missing entry")]
    backend.apply(away)
    kept_restore = str(grid) in records()
    (home / "NAS-away").rename(home / "NAS")
    check_now()
    back = plan()
    offered = [how for _, how, _ in back] == ["Restore"]
    backend.apply(back)
    put_back = grid.read_bytes() == original and str(grid) not in records()
    apply("GridCraft")
    held = records()
    if str(grid) in held:
        held[str(grid)]["restoring"] = True
    backend.file.write_text(json.dumps(held))
    (home / "NAS").rename(home / "NAS-away")
    check_now()
    kept_restoring = str(grid) in records()
    (home / "NAS-away").rename(home / "NAS")
    check_now()
    finished = grid.read_bytes() == original and str(grid) not in records()
    apply("GridCraft")
    contents = home / "NAS-contents"
    contents.mkdir()
    shutil.move(str(grid), str(contents / grid.name))
    check_now()
    kept_mount = str(grid) in records()
    shutil.move(str(contents / grid.name), str(grid))
    contents.rmdir()
    backend.apply(plan("GridCraft"))
    mounted_back = grid.read_bytes() == original and not records()
    # A launcher on the Desktop themed in place goes to the Trash during a check, and comes back.
    desktop_dir = Path(GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_DESKTOP) or home / "Desktop")
    created = not desktop_dir.exists()
    desktop_dir.mkdir(parents=True, exist_ok=True)
    deck_launcher, deck_original = desktop_dir / "DeckCraft.desktop", own("deckcraft", "DeckCraft")
    deck_launcher.write_bytes(deck_original)
    deck_launcher.chmod(0o755)
    # The added folder is no longer listed, so its entry, whose record Restore took, is not looked at again.
    folders()
    check_now()
    apply("DeckCraft")
    trash = Path(os.environ["XDG_DATA_HOME"]) / "Trash/files"
    trash.mkdir(parents=True, exist_ok=True)
    shutil.move(str(deck_launcher), str(trash / deck_launcher.name))
    check_now()
    kept_trash = str(deck_launcher) in records()
    shutil.move(str(trash / deck_launcher.name), str(deck_launcher))
    check_now()
    backend.apply(plan("DeckCraft"))
    untrashed = deck_launcher.read_bytes() == deck_original and not records()
    deck_launcher.unlink()
    if created:
        desktop_dir.rmdir()
    shutil.rmtree(trash.parent)
    folders()
    shutil.rmtree(home / "NAS")
    ok = (themed and kept_check and skipped and kept_restore and offered and put_back and kept_restoring and finished and
          kept_mount and mounted_back and kept_trash and untrashed)
    check(ok, "an entry edited in place on the desktop or in an added folder that is away for a while, in the Trash or "
          "on a drive that is not mounted, keeps its backup through checks and Restore, and Restore puts the original "
          "back once it is there again" +
          ("" if ok else f"; check {kept_check}, review {[(p.name, how) for p, how, _ in away]}, Restore "
                         f"{kept_restore}, back {offered} {put_back}, restoring {kept_restoring} {finished}, mount point "
                         f"{kept_mount} {mounted_back}, Trash {kept_trash} {untrashed}"))


def added_folder(r):
    """A folder added in the tray menu, under the home and outside it, after Apply: its entries are noted at the next
    check, and only an entry that appears there later gets the applied pack."""
    from catalog import desktop_icon
    check_now, records, apply, plan, asset, own, folders, settings, launcher, system_db = r.tools()
    backend, user = r.backend, r.user
    backend.known.unlink(missing_ok=True)
    check_now()
    mine, outside = home / "Apps", home.parent / "opt-rules"
    mine.mkdir()
    outside.mkdir()
    tracked, tracked_bytes = mine / "gridcraft.desktop", own("gridcraft", "GridCraft")
    tracked.write_bytes(tracked_bytes)
    (outside / "lightcraft.desktop").write_bytes(own("lightcraft", "LightCraft"))
    folders(mine, outside)
    before = sorted(p.name for p in user.glob("*.desktop"))
    first = check_now()
    noted = (tracked.read_bytes() == tracked_bytes and not first.themed and not first.placed and not records() and
             sorted(p.name for p in user.glob("*.desktop")) == before)
    fig, fig_bytes = mine / "figcraft.desktop", own("figcraft", "FigCraft")
    fig.write_bytes(fig_bytes)
    later = check_now()
    note = desktop.BetterIcon.entries_note(later)
    placed = (fig.read_bytes() == desktop_icon(fig_bytes, asset("FigCraft")) and later.placed == ["FigCraft"] and
              not later.themed and tracked.read_bytes() == tracked_bytes and
              note == "FigCraft has a new menu entry. BetterIcon gave it your pack’s icon.")
    backend.apply(plan("FigCraft"))
    taken_back = fig.read_bytes() == fig_bytes and not records()
    folders()
    shutil.rmtree(mine)
    shutil.rmtree(outside)
    ok = noted and placed and taken_back
    check(ok, "the entries a folder holds when it is added in the tray menu are only noted at the next check, and an app "
          "entry that appears there later gets the applied pack, which the status line names as a new desktop entry" +
          ("" if ok else f"; first {first.themed} {first.placed}, records {sorted(records())}, later {later.placed} "
                         f"{later.themed}, note {note!r}, restored {taken_back}"))


def original_updates(r):
    """A Launcher entry themed in place gets a keyword that keeps BetterIcon's icon, Restore app defaults skips it, and
    then the user puts the app's icon back by hand, or the Launcher updates the app, while the original icons apply."""
    check_now, records, apply, plan, asset, own, folders, settings, launcher, system_db = r.tools()
    backend, deck = r.backend, r.user / "ai.storyteller.deckcraft.desktop"
    outcomes = []
    for fix in ("hand", "update"):
        settings()
        deck.write_bytes(launcher(1))
        apply("DeckCraft")
        deck.write_bytes(deck.read_bytes() + b"Keywords=slides;\n")
        review = plan()
        skipped = [how for _, how, _ in review] == ["Skip externally changed entry"]
        backend.apply(review)
        settings(DEFAULT_ID)
        wanted = (re.sub(rb"(?m)^Icon=.*$", b"Icon=ai.storyteller.deckcraft", deck.read_bytes()) if fix == "hand"
                  else launcher(2))
        deck.write_bytes(wanted)
        synced = check_now()
        outcomes.append(skipped and deck.read_bytes() == wanted and str(deck) not in records() and not synced.updated
                        and not synced.unthemed or (fix, skipped, synced.updated, synced.unthemed))
        deck.unlink()
    settings()
    check_now()
    ok = outcomes == [True, True] and not records()
    check(ok, "while the original icons are applied, an entry edited in place that Restore skipped stays as an update "
          "or its user writes it and loses its record, with no note to apply icons again" +
          ("" if ok else f"; {outcomes}"))


def unwritable_entry(r):
    """An entry edited in place, in a folder that sorts before the user's applications folder, that an update rewrote
    and BetterIcon cannot write, while a package upgrade changes WordCraft's entry and DeckCraft is installed."""
    from catalog import desktop_icon
    check_now, records, apply, plan, asset, own, folders, settings, launcher, system_db = r.tools()
    backend, user, system, made = r.backend, r.user, r.system, r.made
    plus = home / "+rules"
    plus.mkdir()
    light, light_bytes = plus / "LightCraft.desktop", own("lightcraft", "LightCraft")
    light.write_bytes(light_bytes)
    word = system / "ai.bitest.ruleword.desktop"
    word.write_bytes(own("wordcraft", "WordCraft"))
    made.append(word)
    system_db()
    folders(plus)
    check_now()
    apply("LightCraft")
    apply("WordCraft")
    copy = user / word.name
    update = light_bytes.replace(b"Exec=/usr/bin/true %F", b"Exec=/usr/bin/env true %F")
    light.write_bytes(update)
    plus.chmod(0o555)
    try:
        word.write_bytes(word.read_bytes().replace(b"Exec=/usr/bin/true %F", b"Exec=/usr/bin/env true --next %F"))
        newcomer = system / "ai.bitest.ruledeck.desktop"
        newcomer.write_bytes(own("deckcraft", "DeckCraft"))
        made.append(newcomer)
        system_db()
        synced = check_now()
        again = check_now()
    finally:
        plus.chmod(0o755)
    followed = copy.is_file() and b"--next" in copy.read_bytes() and synced.updated == ["WordCraft"]
    adopted = (user / newcomer.name).is_file() and synced.themed == ["DeckCraft"]
    named = ("LightCraft" in synced.note and "It tries again at its next check." in synced.note and
             again.note == synced.note and light.read_bytes() == update and str(light) in records())
    healed = check_now()
    retried = light.read_bytes() == desktop_icon(update, asset("LightCraft")) and healed.updated == ["LightCraft"]
    for craft in ("LightCraft", "WordCraft", "DeckCraft"):
        backend.apply(plan(craft))
    folders()
    shutil.rmtree(plus)
    ok = followed and adopted and named and retried and not healed.note
    check(ok, "an entry edited in place that BetterIcon cannot write holds up nothing else: BetterIcon's copy still "
          "follows an update, a newly installed app still gets the applied pack, and the status line names the entry "
          "until a later check can write it" +
          ("" if ok else f"; updated {synced.updated}, themed {synced.themed}, note {synced.note!r}, then "
                         f"{again.note!r}, later {healed.updated} {healed.note!r}"))


def own_icon(r):
    """An icon of the user's own on the Launcher's entry, saved as menu editors save it, then the Launcher's update."""
    from catalog import desktop_icon
    check_now, records, apply, plan, asset, own, folders, settings, launcher, system_db = r.tools()
    cat, backend, art, deck = r.cat, r.backend, r.art, r.user / "ai.storyteller.deckcraft.desktop"
    settings()
    deck.write_bytes(launcher(1))
    apply("DeckCraft")
    picture = home / "my-deckcraft.png"
    picture.write_bytes(png_square(32, 0x102030ff))
    keys = GLib.KeyFile()
    keys.load_from_file(str(deck), GLib.KeyFileFlags.KEEP_COMMENTS | GLib.KeyFileFlags.KEEP_TRANSLATIONS)
    keys.set_string("Desktop Entry", "Icon", str(picture))
    keys.save_to_file(str(deck))
    edited = deck.read_bytes()
    synced = check_now()
    kept = deck.read_bytes() == edited and not synced.updated and str(deck) in records()
    cat.discover()
    marked = [how for _, how, _ in backend.review(cat.entries, art, only="DeckCraft")] == ["Skip externally changed entry"]
    deck.write_bytes(launcher(2))
    updated = check_now()
    themed_again = deck.read_bytes() == desktop_icon(launcher(2), asset("DeckCraft")) and updated.updated == ["DeckCraft"]
    backend.apply(plan("DeckCraft"))
    exact = deck.read_bytes() == launcher(2) and not records()
    deck.unlink()
    picture.unlink()
    ok = kept and marked and themed_again and exact
    check(ok, "an icon of the user's own on an entry edited in place stays as a menu editor saved it, and the review "
          "marks the entry, while the Launcher's next update gets BetterIcon's icon back" +
          ("" if ok else f"; kept {kept} {synced.updated}, marked {marked}, again {themed_again} {updated.updated}, "
                         f"restored {exact}"))


def arrived_types(cat, photo, art):
    """The file types an app installed after Apply file icons brings get the applied file type pack's icons at the next
    check, while a type an app that was already installed brings waits for the next Apply."""
    from project_icons import NS, ProjectIcons, opener
    system = photo.parent
    mime = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "mime"
    (mime / "packages").mkdir(parents=True, exist_ok=True)
    formats = {".bitestown": dict(Key=".bitestown", Application="FilmCraft", Native=True, Aliases=[]),
               ".bitestnew": dict(Key=".bitestnew", Application="LightCraft", Aliases=[]),
               ".bitestold": dict(Key=".bitestold", Application="PhotoCraft", Aliases=[])}
    fake, documents, apps = ProjectIcons(cat.data, formats), {key: art for key in formats}, ["FilmCraft", "PhotoCraft"]
    (mime / "packages/bettericon-test-arrived.xml").write_text(
        f'<?xml version="1.0" encoding="utf-8"?>\n<mime-info xmlns="{NS}">'
        '<mime-type type="application/x-bitest-new"><glob pattern="*.bitestnew"/></mime-type>'
        '<mime-type type="application/x-bitest-old"><glob pattern="*.bitestold"/></mime-type></mime-info>\n')
    subprocess.run(["update-mime-database", str(mime)], check=True)
    registered = wait(lambda: Gio.content_type_guess("example.bitestnew", None)[0] == "application/x-bitest-new" and
                      Gio.content_type_guess("example.bitestold", None)[0] == "application/x-bitest-old", 15)
    light, new, old = system / "zz.bitest.lightcraft.desktop", home / "example.bitestnew", home / "example.bitestold"
    for path in (new, old):
        path.write_bytes(SAMPLE)
    fresh = dict(documents=documents, apps={}, installed=apps)
    try:
        fake.apply(documents, installed=apps)
        before = sorted(json.loads(fake.record.read_text()).get("types", {}))
        # LightCraft is installed and opens its own type; PhotoCraft, there at Apply, becomes another type's default app.
        light.write_text("[Desktop Entry]\nType=Application\nName=LightCraft\nExec=/usr/bin/true %F\n"
                         "MimeType=application/x-bitest-new;\n")
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        Gio.DesktopAppInfo.new_from_filename(str(photo)).set_as_default_for_type("application/x-bitest-old")
        opened = wait(lambda: opener("application/x-bitest-new") == "LightCraft" and
                      opener("application/x-bitest-old") == "PhotoCraft", 15)
        result = fake.reconcile(fresh=fresh)
        record = json.loads(fake.record.read_text())
        icons = (gio_info(new), gio_info(old))
        again = fake.reconcile(fresh=fresh)
    finally:
        fake.restore()
        Gio.AppInfo.reset_type_associations("application/x-bitest-old")
        light.unlink(missing_ok=True)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        shutil.rmtree(mime)
        for path in (new, old):
            path.unlink()
    ok = (registered and opened and before == ["application/x-artcraft-bitestown"] and
          getattr(result, "added", None) == [".bitestnew"] and "application/x-bitest-new" in record.get("types", {}) and
          "application/x-bitest-old" not in record.get("types", {}) and ".bitestnew" in record.get("keys", []) and
          "bettericon-project-bitestnew-" in icons[0] and "bettericon-project-bitestold-" not in icons[1] and
          not again.changed and not getattr(again, "added", None))
    check(ok, "the file type an app installed after Apply file icons brings gets the applied file type pack's icon at "
          "the next check, while a type an app that was already installed brings waits for the next Apply" +
          ("" if ok else f"; registered {registered}, opened {opened}, before {before}, added "
                         f"{getattr(result, 'added', None)}, types {sorted(record.get('types', {}))}"))


class Killed(BaseException):
    """What a logout or a power loss does to a run: it stops there, and nothing after it runs."""


SCALABLE = "Size=16\nType=Scalable\nMinSize=16\nMaxSize=256\nContext=MimeTypes"
CLEAN = dict(version=2, hash="", keys=[], types={}, art={}, files={}, created=[])
CHANGED = "The file icons were changed outside BetterIcon, so they stay as they are."
NO_MIME = "The desktop needs shared-mime-info to apply file icons."
NEWER = "These file icons were applied by a newer version of BetterIcon. Update BetterIcon to change them."
# Not text, so GIO's content sniffing never turns a sample into text/plain.
SAMPLE = b"\x00BI\x00"


def svg_square(size):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}"><rect width="100%" height="100%" '
            'fill="#3a7bb0"/></svg>\n').encode()


def png_square(size, rgba=0xc0603aff):
    square = GdkPixbuf.Pixbuf.new(GdkPixbuf.Colorspace.RGB, True, 8, size, size)
    square.fill(rgba)
    return bytes(square.save_to_bufferv("png", [], [])[1])


def test_theme(name, inherits, folders, icons):
    """An icon theme in the session's first, writable system data folder, with solid icons in each folder."""
    root = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "icons" / name
    index = f"[Icon Theme]\nName={name}\nInherits={inherits}\nDirectories={','.join(folders)}\n"
    for folder, keys in folders.items():
        index += f"\n[{folder}]\n{keys}\n"
        (root / folder).mkdir(parents=True, exist_ok=True)
        size = int(keys.split("Size=")[1].split()[0])
        for icon in icons:
            if "Type=Scalable" in keys:
                (root / folder / (icon + ".svg")).write_text(f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" '
                                                             f'height="{size}"><rect width="100%" height="100%" fill="#3a7bb0"/></svg>\n')
            else:
                square = GdkPixbuf.Pixbuf.new(GdkPixbuf.Colorspace.RGB, True, 8, size, size)
                square.fill(0x3a7bb0ff)
                square.savev(str(root / folder / (icon + ".png")), "png", [], [])
    (root / "index.theme").write_text(index)
    return root


def icon_fixture():
    """Private themes laid out like Yaru and Yaru-nvidia-dark, one with fixed sizes only, and a PNG thumbnailer."""
    test_theme("BetterIconTest-Base", "hicolor", {"16x16/mimetypes": "Size=16\nType=Fixed\nContext=MimeTypes",
                                                  "scalable/mimetypes": SCALABLE},
               ["application-x-generic", "x-office-document", "image-x-generic", "image-png", "application-pdf",
                "image-x-generic-symbolic"])
    test_theme("BetterIconTest-Dark", "BetterIconTest-Base,hicolor", {"16x16/panel": "Size=16\nType=Fixed\nContext=Status"},
               ["network-wireless"])
    test_theme("BetterIconTest-Fixed", "hicolor", {"16x16/mimetypes": "Size=16\nType=Fixed\nContext=MimeTypes",
                                                   "48x48/mimetypes": "Size=48\nType=Fixed\nContext=MimeTypes"},
               ["application-x-generic", "image-x-generic"])
    thumbnailers = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "thumbnailers"
    thumbnailers.mkdir(parents=True, exist_ok=True)
    (thumbnailers / "bettericon-test.thumbnailer").write_text("[Thumbnailer Entry]\nExec=/bin/false %i %o\nMimeType=image/png;\n")


# The call GNOME Files makes for a file's icon (nautilus-icon-info.c L398-404), and GTK 3's, from a fresh process,
# because GIO caches MIME data inside a process. Each request is theme:size:scale; each answer is file and pixel size.
LOOKUP = r'''
import sys, gi
gtk, path, *requests = sys.argv[1:]
gi.require_version("Gtk", gtk + ".0")
from gi.repository import Gio, Gtk
icon = Gio.File.new_for_path(path).query_info("standard::icon", Gio.FileQueryInfoFlags.NONE, None).get_icon()
themes = {}
for request in requests:
    name, size, scale = request.rsplit(":", 2)
    size, scale = int(size), int(scale)
    if name not in themes:
        themes[name] = Gtk.IconTheme.new()
        if gtk == "3":
            themes[name].set_custom_theme(name)
        else:
            themes[name].set_theme_name(name)
    if gtk == "3":
        info = themes[name].lookup_by_gicon_for_scale(icon, size, scale, 0)
        try:
            width = info.load_icon().get_width() if info else 0
        except Exception:
            width = -1
        print((info.get_filename() if info else "-") + "\t" + str(width))
    else:
        found = themes[name].lookup_by_gicon(icon, size, scale, Gtk.TextDirection.NONE, 0).get_file()
        print(((found.get_path() or found.get_uri()) if found else "-") + "\t" + str(size * scale))
'''
# A GTK 4 program that keeps running, to see when it notices new icon files. It reads "lookup SIZE PATH" and "sleep S".
LIVE = r'''
import sys, time, gi
gi.require_version("Gtk", "4.0")
from gi.repository import Gio, Gtk
theme = Gtk.IconTheme.new()
theme.set_theme_name(sys.argv[1])
for line in sys.stdin:
    command, value, *path = line.rstrip("\n").split(" ", 2)
    if command == "sleep":
        time.sleep(float(value))
        continue
    icon = Gio.File.new_for_path(path[0]).query_info("standard::icon", Gio.FileQueryInfoFlags.NONE, None).get_icon()
    found = theme.lookup_by_gicon(icon, int(value), 1, Gtk.TextDirection.NONE, 0).get_file()
    print(found.get_path() if found else "-", flush=True)
'''
# Two Applies of the same .pcraft design in a session whose XDG_DATA_DIRS also lists the user's own data folder, as a
# profile line can. GLib reads XDG_DATA_DIRS once per process, so this runs in a fresh one.
SHARED_HOME = r'''
import json, sys
from pathlib import Path
sys.path.insert(0, sys.argv[1])
from project_icons import ProjectIcons
project = ProjectIcons(Path(sys.argv[2]), json.loads(sys.argv[3]))
globbed = []
for _ in range(2):
    project.apply({".pcraft": Path(sys.argv[4])})
    globbed.append('pattern="*.pcraft"' in project.package.read_text())
print(json.dumps(dict(globbed=globbed, registered=project.registered(".pcraft"))))
'''


def lookup_env():
    return {k: v for k, v in os.environ.items() if k not in ("DISPLAY", "WAYLAND_DISPLAY")}


def lookups(path, gtk, requests):
    """[(file, pixel size)] GTK 3 or GTK 4 draws for a file's icon, one row per theme:size:scale request."""
    proc = subprocess.run([sys.executable, "-I", "-c", LOOKUP, str(gtk), str(path), *requests],
                          capture_output=True, text=True, env=lookup_env(), timeout=300)
    if proc.returncode:
        raise AssertionError(f"GTK {gtk} icon lookup failed: {proc.stderr.strip()[-800:]}")
    return [tuple(line.split("\t")) for line in proc.stdout.splitlines()]


def drawn(path, theme, gtk, size=48, scale=1):
    """The file and pixel size GTK draws for a file's icon under a theme, asked as GNOME Files asks."""
    return lookups(path, gtk, [f"{theme}:{size}:{scale}"])[0]


def shown(path, theme):
    """Whether GTK 3 and GTK 4 both draw one of BetterIcon's icons for the file under the theme."""
    return all(Path(drawn(path, theme, gtk)[0]).name.startswith("bettericon-project-") for gtk in (3, 4))


class Live:
    def __init__(self, theme):
        self.proc = subprocess.Popen([sys.executable, "-I", "-c", LIVE, theme], stdin=subprocess.PIPE,
                                     stdout=subprocess.PIPE, text=True, env=lookup_env())

    def lookup(self, path, size=48):
        self.proc.stdin.write(f"lookup {size} {path}\n")
        self.proc.stdin.flush()
        return self.proc.stdout.readline().strip()

    def close(self):
        self.proc.stdin.close()
        self.proc.wait(30)


def ours(rows, key="pcraft"):
    """Whether every lookup drew a file BetterIcon placed for the format in the user's icons folder."""
    icons = f"{os.environ['XDG_DATA_HOME']}/icons/"
    return bool(rows) and all(f.startswith(icons) and Path(f).name.startswith(f"bettericon-project-{key}-") for f, _ in rows)


def checked(ok, title, rows):
    """check() that names what GTK drew when it fails."""
    check(ok, title if ok else title + "; observed " + ", ".join(dict.fromkeys(f"{f} ({w})" for f, w in rows)))


def gio_info(path):
    return subprocess.check_output(["gio", "info", "-a", "standard::icon,standard::content-type", str(path)], text=True)


def applied_drawn(target):
    """GIO naming BetterIcon's icon is not GTK drawing it: Adwaita and Yaru draw fallback names before hicolor."""
    themes = ("Adwaita", "BetterIconTest-Dark")
    rows = lookups(target, 4, [f"{t}:{s}:{k}" for t in themes for s, k in ((16, 1), (32, 1), (64, 1), (96, 1), (256, 1), (16, 2), (48, 2))])
    checked(ours(rows), "GTK 4 draws the applied .pcraft icon under Adwaita and a Yaru-like theme, from 16 to 256 px and at scale 2", rows)
    rows = lookups(target, 3, [f"{t}:{s}:1" for t in themes for s in (16, 48, 96)])
    checked(ours(rows) and [w for _, w in rows] == ["16", "48", "96"] * 2,
            "GTK 3 draws it under both themes at exactly the requested 16, 48 and 96 px", rows)
    from icon_themes import IconThemes
    installed = IconThemes().installed()
    for gtk in (3, 4):
        rows = lookups(target, gtk, [f"{t}:48:1" for t in installed])
        misses = [t for t, row in zip(installed, rows) if not ours([row])]
        check(len(installed) > 3 and len(rows) == len(installed) and not misses,
              f"GTK {gtk} draws the applied icon under every one of the {len(installed)} installed icon themes" +
              (f"; not under {misses}" if misses else ""))
    fixed = Path(os.environ["XDG_DATA_HOME"]) / "icons/BetterIconTest-Fixed"
    folders = sorted(p.parent.relative_to(fixed).as_posix() for p in fixed.rglob("bettericon-project-pcraft-*")) if fixed.is_dir() else []
    rows = lookups(target, 4, ["BetterIconTest-Fixed:48:1"]) + lookups(target, 3, ["BetterIconTest-Fixed:16:1", "BetterIconTest-Fixed:48:1"])
    checked(folders == ["16x16/mimetypes", "48x48/mimetypes"] and ours(rows) and [w for _, w in rows[1:]] == ["16", "48"],
            "a theme with only fixed-size MIME folders gets the icon in each, drawn by GTK 3 at exactly their sizes", rows)


def common_drawn(project, picture, ready):
    """The PDF-under-Yaru case: the theme draws the type's own name, image-png, and still loses to the pack icon."""
    rows = lookups(picture, 4, ["BetterIconTest-Dark:48:1"]) + lookups(picture, 3, ["BetterIconTest-Dark:48:1"])
    previews = project.previewed(ready)
    checked(ours(rows, "png") and ".png" in previews and ".pcraft" not in previews,
            "GTK draws a common format's pack icon even where the theme draws its type's own icon, and the review names it as previewed", rows)


def restored(project, path, title="restore removes every icon file, folder and stored image BetterIcon made, and GTK draws the themes' icons again"):
    """Nothing BetterIcon wrote is left, and GTK draws the themes' own icons for the file again."""
    icons = Path(os.environ["XDG_DATA_HOME"]) / "icons"
    left = sorted(str(p) for p in icons.rglob("bettericon-project-*")) if icons.is_dir() else []
    requests = [f"{t}:48:1" for t in ("Adwaita", "BetterIconTest-Dark")]
    rows = lookups(path, 4, requests) + lookups(path, 3, requests)
    checked(not left and not (icons / "BetterIconTest-Base").exists() and not project.store.exists() and
            json.loads(project.record.read_text()) == CLEAN and not any("bettericon-project-" in f for f, _ in rows),
            title, rows + [(f, "left") for f in left[:4]])


def seed_upgrade(project, documents):
    """The state 1.28.0 leaves (a record of only {hash, keys}, its 128-px PNG and an orphan PNG in
    hicolor/128x128/mimetypes, and a hicolor icon cache), over the icon files a current Apply placed, one of which
    was then deleted. 1.28.0 placed no such files, so these stand for files the next start must keep or put back.
    Returns the deleted file, its bytes and the record's labels."""
    project.apply(documents)
    record = json.loads(project.record.read_text())
    victim = project.base / min(f for f in record["files"] if f.startswith("BetterIconTest-Base/"))
    content = victim.read_bytes()
    victim.unlink()
    shutil.rmtree(project.store)
    loader = GdkPixbuf.PixbufLoader.new_with_type("png")
    loader.set_size(128, 128)
    loader.write(read_image(next(iter(documents.values()))))
    loader.close()
    small = bytes(loader.get_pixbuf().save_to_bufferv("png", [], [])[1])
    project.legacy.mkdir(parents=True, exist_ok=True)
    for name in (victim.stem, "bettericon-project-png-0123456789abcdef"):
        (project.legacy / (name + ".png")).write_bytes(small)
    subprocess.run(["gtk-update-icon-cache", "-f", "-t", "-q", str(project.hicolor)], check=True)
    project.record.write_text(json.dumps({"hash": record["hash"], "keys": record["keys"]}))
    return victim, content, record["keys"]


class Tee:
    """Passes what the app writes to stderr through, and keeps it to read the app's log lines."""

    def __init__(self, stream):
        self.stream, self.parts = stream, []

    def write(self, text):
        self.parts.append(text)
        return self.stream.write(text)

    def flush(self):
        self.stream.flush()

    def text(self):
        return "".join(self.parts)


def file_icons(project, packs, pack, cat, sample):
    """What ProjectIcons keeps up to date and takes away again: replaced designs, files changed or registrations
    edited outside BetterIcon, themes installed later, removed packs, 1.28.0's icons, a type an app registers later
    and a read-only theme folder."""
    from project_icons import NS, ProjectIcons
    icons = Path(os.environ["XDG_DATA_HOME"]) / "icons"

    def placed():
        return {p.relative_to(icons).as_posix() for p in icons.rglob("bettericon-project-*")} if icons.is_dir() else set()

    def record():
        return json.loads(project.record.read_text())

    def named(art, key="pcraft"):
        return f"bettericon-project-{key}-" + hashlib.sha256(read_image(art)).hexdigest()[:16]

    a, b = pack.icons["FilmCraft"], pack.icons["PhotoCraft"]
    project.apply({".pcraft": a})
    project.apply({".pcraft": b})
    check(not list(icons.rglob(named(a) + ".*")) and not (project.store / (named(a) + ".png")).exists() and
          placed() and set(record()["files"]) == placed(),
          "a second Apply removes every file of the design it replaced and records exactly the files it placed")
    changed = icons / min(f for f in record()["files"] if f.startswith("BetterIconTest-Base/"))
    changed.write_bytes(changed.read_bytes() + b" ")
    result = project.restore()
    left = placed()
    changed.unlink()
    project.restore()
    check(result.preserved == 1 and left == {changed.relative_to(icons).as_posix()} and record() == CLEAN and not placed(),
          "Restore keeps and reports an icon file changed outside BetterIcon, and removes every other one")
    project.apply({".pcraft": b})
    late = test_theme("BetterIconTest-Late", "hicolor", {"scalable/mimetypes": SCALABLE}, ["application-x-generic"])
    live = Live("BetterIconTest-Late")
    try:
        before = live.lookup(sample)
        project.reconcile()
        # A running GTK program reads a theme root again at its first lookup more than 5 whole seconds later.
        time.sleep(6.5)
        after = live.lookup(sample)
    finally:
        live.close()
    project.restore()
    shutil.rmtree(late)
    checked(before.startswith(f"{late}/") and ours([(after, "")]),
            "a theme installed after Apply gets the icon at the next reconcile, and a running GTK 4 program shows it",
            [(before, "before"), (after, "after")])
    project.apply({".pcraft": b})
    original = project.package.read_bytes()
    files = {f: (icons / f).read_bytes() for f in record()["files"]}
    edited = original.replace(b"</mime-info>", b"<!-- edited --></mime-info>")
    project.package.write_bytes(edited)
    try:
        project.apply({})
        message = None
    except ValueError as exc:
        message = str(exc)
    project.reconcile()
    check(message == CHANGED and
          project.package.read_bytes() == edited and all((icons / f).read_bytes() == data for f, data in files.items()),
          "a registration edited outside BetterIcon stops Restore with the existing message, and reconciling leaves it and every icon file alone")
    project.package.write_bytes(original)
    project.restore()
    art = GdkPixbuf.Pixbuf.new(GdkPixbuf.Colorspace.RGB, True, 8, 300, 200)
    art.fill(0xc0603aff)
    # save() replaces packs.all, so the key is looked up afterwards.
    key = packs.save("Removed file pack", "Fixture", {".pcraft": bytes(art.save_to_bufferv("png", [], [])[1])})
    removed = packs.all[key]
    image = removed.documents[".pcraft"]
    icon = named(image)
    project.apply(removed.documents)
    stored = GdkPixbuf.Pixbuf.new_from_file(str(project.store / (icon + ".png")))
    pixels, middle = stored.get_pixels(), 128 * stored.get_rowstride() + 128 * 4
    fitted = (stored.get_width(), stored.get_height()) == (256, 256) and pixels[3] == 0 and tuple(pixels[middle:middle + 4]) == (0xc0, 0x60, 0x3a, 0xff)
    packs.remove(removed)
    image.unlink()
    late = test_theme("BetterIconTest-Late2", "hicolor", {"scalable/mimetypes": SCALABLE}, ["application-x-generic"])
    result = project.reconcile()
    files = list((icons / "BetterIconTest-Late2").rglob(icon + ".svg"))
    project.restore()
    shutil.rmtree(late)
    check(fitted and files and not result.missing,
          "applied file icons outlive their pack: a theme installed later gets them from BetterIcon's own copy, fitted unstretched into 256 px")
    # The state 1.28.0 left: a package with hashed names and globs, its 128-px PNGs including an orphan, a cache, {hash, keys}.
    hicolor, legacy, icon = icons / "hicolor", icons / "hicolor/128x128/mimetypes", named(b)
    tree = ET.Element(ET.QName(NS, "mime-info"))
    node = ET.SubElement(tree, ET.QName(NS, "mime-type"), type="application/x-artcraft-pcraft")
    ET.SubElement(node, ET.QName(NS, "glob"), pattern="*.pcraft")
    ET.SubElement(node, ET.QName(NS, "icon"), name=icon)
    package = ET.tostring(tree, encoding="utf-8", xml_declaration=True)
    loader = GdkPixbuf.PixbufLoader.new_with_type("png")
    loader.set_size(128, 128)
    loader.write(read_image(b))
    loader.close()
    small = bytes(loader.get_pixbuf().save_to_bufferv("png", [], [])[1])

    def state():
        paths = [project.record, project.package, *sorted(icons.rglob("*"))]
        return {str(p): (p.stat().st_mtime_ns, p.read_bytes() if p.is_file() else None) for p in paths if p.exists()}

    for sources, origin in (([b], "the pack's image"), ([], "1.28.0's own 128-px PNG")):
        project.package.write_bytes(package)
        legacy.mkdir(parents=True, exist_ok=True)
        for name in (icon, "bettericon-project-png-0123456789abcdef"):
            (legacy / (name + ".png")).write_bytes(small)
        subprocess.run(["gtk-update-icon-cache", "-f", "-t", "-q", str(hicolor)], check=True)
        project.record.write_text(json.dumps({"hash": hashlib.sha256(package).hexdigest(), "keys": [".pcraft"]}))
        subprocess.run(["update-mime-database", str(project.mime)], check=True)
        before = lookups(sample, 4, ["BetterIconTest-Dark:48:1"])
        project.reconcile(art=sources)
        after = lookups(sample, 4, ["BetterIconTest-Dark:48:1"])
        cache, upgraded, info, snapshot = hicolor / "icon-theme.cache", record(), gio_info(sample), state()
        project.reconcile(art=sources)
        # The registration keeps its types and icon names; its globs now carry BetterIcon's low weight.
        checked(not ours(before) and upgraded.get("version") == 2 and upgraded.get("keys") == [".pcraft"] and
                package_names(project.package.read_bytes()) == package_names(package) and
                b'weight="10"' in project.package.read_bytes() and icon in info and not list(hicolor.rglob("*.png")) and
                cache.is_file() and cache.stat().st_mtime >= hicolor.stat().st_mtime and ours(after) and state() == snapshot,
                f"1.28.0's file icons are brought forward from {origin}, keeping their names and the icon cache, and reconciling again changes nothing",
                before + after)
        project.restore()
    shutil.rmtree(hicolor)
    # The same upgrade, stopped before it refreshed any theme root. The user's hicolor folder already had scalable and
    # 128x128 folders, as on Sparky, so its icon cache stays trusted while it lists only the PNG the upgrade removed.
    for folder, data in (("scalable/apps", svg_square(16)), ("128x128/apps", small)):
        (hicolor / folder).mkdir(parents=True)
        (hicolor / folder / ("bettericon-test-app" + (".svg" if folder.startswith("scalable") else ".png"))).write_bytes(data)
    project.package.write_bytes(package)
    legacy.mkdir(parents=True)
    (legacy / (icon + ".png")).write_bytes(small)
    subprocess.run(["gtk-update-icon-cache", "-f", "-t", "-q", str(hicolor)], check=True)
    project.record.write_text(json.dumps({"hash": hashlib.sha256(package).hexdigest(), "keys": [".pcraft"]}))
    subprocess.run(["update-mime-database", str(project.mime)], check=True)
    with patch("project_icons.refresh", side_effect=Killed):
        try:
            project.reconcile(art=[b])
        except Killed:
            pass
    stopped = "pending" in record() and not (legacy / (icon + ".png")).exists()
    project.reconcile(art=[b])
    drawn_now = str(hicolor / "scalable/mimetypes" / (icon + ".svg"))
    rows = lookups(sample, 4, ["hicolor:48:1"]) + lookups(sample, 3, ["hicolor:48:1"])
    checked(stopped and all(f == drawn_now for f, _ in rows) and Path(drawn_now).is_file(),
            "an upgrade that stopped before it refreshed the theme roots is finished by the next check, which refreshes "
            "them, so GTK draws the new icon file and not the PNG that was removed", rows)
    project.restore()
    shutil.rmtree(hicolor)
    # An app that registers its own type for a suffix BetterIcon already gave a type to, as VectorCraft did on Sparky.
    vector = home / "example.bitestvector"
    vector.write_text("vector drawing")
    fake = ProjectIcons(cat.data, {".bitestvector": dict(Key=".bitestvector", Application="VectorCraft", Native=True,
                                                        Aliases=[".bitestdraw"])})
    fake.apply({".bitestvector": b})
    first = fake.package.read_text()
    mime = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "mime"
    (mime / "packages").mkdir(parents=True, exist_ok=True)
    (mime / "packages/bettericon-test-vector.xml").write_text(
        f'<?xml version="1.0" encoding="utf-8"?>\n<mime-info xmlns="{NS}"><mime-type type="application/x-bitestvector">'
        '<comment>Test vector drawing</comment><glob pattern="*.bitestvector"/></mime-type></mime-info>\n')
    subprocess.run(["update-mime-database", str(mime)], check=True)
    result = fake.reconcile()
    info = gio_info(vector)
    names = info.split("standard::icon:")[1].splitlines()[0].split(",") if "standard::icon:" in info else [""]
    check('pattern="*.bitestvector"' in first and "standard::content-type: application/x-bitestvector" in info and
          names[0].strip().startswith("bettericon-project-bitestvector-") and "*.bitestvector" not in fake.package.read_text() and
          result.reload, "a suffix an app registers after Apply goes back to the app's own type and keeps the pack's icon")
    fake.restore()
    shutil.rmtree(mime)
    vector.unlink()
    blocked, link = home / "read-only theme", icons / "BetterIconTest-Base"
    blocked.mkdir(mode=0o555)
    icons.mkdir(parents=True, exist_ok=True)
    link.symlink_to(blocked)
    try:
        result = project.apply({".pcraft": b})
        check(not any(blocked.iterdir()) and result.failed == ["BetterIconTest-Base"] and link.is_symlink(),
              "a theme folder linked to a read-only folder is left alone and reported, and Apply still succeeds")
    finally:
        project.restore()
        link.unlink()
        blocked.chmod(0o755)
        blocked.rmdir()
    stale_cache(project, b, sample, icons)
    # A profile can list the user's own data folder among the system ones. Its globs2 holds BetterIcon's own globs,
    # which must not decide the type, or every second Apply leaves .pcraft files without one.
    env = dict(lookup_env(), XDG_DATA_DIRS=os.environ["XDG_DATA_HOME"] + ":" + os.environ["XDG_DATA_DIRS"])
    proc = subprocess.run([sys.executable, "-I", "-c", SHARED_HOME, str(payload / "desktop"), str(cat.data),
                           json.dumps(project.formats), str(b)], capture_output=True, text=True, env=env, timeout=300)
    outcome = json.loads(proc.stdout.splitlines()[-1]) if proc.returncode == 0 and proc.stdout.strip() else {}
    project.restore()
    check(outcome == dict(globbed=[True, True], registered=None),
          "with the user's own data folder among the system ones, every Apply keeps the .pcraft glob" +
          ("" if outcome else "; " + proc.stderr.strip()[-400:]))
    # A registration replaced by a link to an edited copy, or one BetterIcon may not read, was changed outside it too.
    project.apply({".pcraft": b})
    original = project.package.read_bytes()
    files = {f: (icons / f).read_bytes() for f in record()["files"]}
    copy = home / "edited registration.xml"
    copy.write_bytes(original.replace(b"</mime-info>", b"<!-- edited --></mime-info>"))
    outcomes = []
    for linked in (True, False):
        project.package.unlink()
        if linked:
            project.package.symlink_to(copy)
        else:
            shutil.copyfile(copy, project.package)
            project.package.chmod(0)
        try:
            project.apply({})
            message = None
        except ValueError as exc:
            message = str(exc)
        project.reconcile()
        left = project.package.is_symlink() if linked else stat.S_IMODE(project.package.lstat().st_mode) == 0
        if not linked:
            project.package.chmod(0o644)
        outcomes.append(message == CHANGED and left and project.package.read_bytes() == copy.read_bytes() and
                        all((icons / f).read_bytes() == data for f, data in files.items()))
    project.package.unlink()
    project.package.write_bytes(original)
    copy.unlink()
    project.restore()
    check(outcomes == [True, True], "a registration replaced by a link to an edited copy, or one BetterIcon may not "
          "read, stops Restore with the existing message, and reconciling leaves it and every icon file alone")
    hardened(project, a, b, icons, placed, record, named, sample)
    recovered(project, a, b, icons, placed, record, named)
    late_types(project, cat, b)
    theme_cases(project, b, sample, icons, placed, record)
    interrupted(project, pack, a, b, icons, placed, record, named)
    check(record() == CLEAN and not placed(), "the file icon checks leave nothing behind")


def stale_cache(project, art, sample, icons):
    """A theme whose icon-theme.cache GTK still trusts lists a competing icon that was deleted since. GTK reads that
    theme's folders from the cache alone and would draw the missing file, so the icon must go into that theme."""
    fixed = {"16x16/mimetypes": "Size=16\nType=Fixed\nContext=MimeTypes",
             "48x48/mimetypes": "Size=48\nType=Fixed\nContext=MimeTypes"}
    top = test_theme("BetterIconTest-StaleTop", "BetterIconTest-StaleR,hicolor", fixed, ["application-x-generic"])
    rival = test_theme("BetterIconTest-StaleR", "hicolor", {"scalable/mimetypes": SCALABLE}, ["application-x-generic"])
    subprocess.run(["gtk-update-icon-cache", "-f", "-q", str(top)], check=True)
    built = top.stat().st_mtime_ns
    for folder in fixed:
        (top / folder / "application-x-generic.png").unlink()
    # Deleting a file in a subfolder leaves the root's mtime, and with it GTK's trust in the cache, as it was.
    trusted = (top.stat().st_mtime_ns == built and
               int((top / "icon-theme.cache").stat().st_mtime) >= int(top.stat().st_mtime))
    project.apply({".pcraft": art})
    mine = icons / "BetterIconTest-StaleTop"
    folders = sorted(p.parent.relative_to(mine).as_posix() for p in mine.rglob("bettericon-project-pcraft-*")) if mine.is_dir() else []
    requests = ["BetterIconTest-StaleTop:16:1", "BetterIconTest-StaleTop:48:1"]
    rows = lookups(sample, 4, requests) + lookups(sample, 3, requests)
    project.restore()
    shutil.rmtree(top)
    shutil.rmtree(rival)
    checked(trusted and folders == sorted(fixed) and ours(rows) and [w for _, w in rows[2:]] == ["16", "48"],
            "a theme whose trusted icon cache still lists a deleted competing icon gets the icon in its own folders, "
            "and GTK 3 and GTK 4 draw it there", rows)


def legacy_png(art):
    """The 128-px PNG 1.28.0 wrote for a design."""
    loader = GdkPixbuf.PixbufLoader.new_with_type("png")
    loader.set_size(128, 128)
    loader.write(read_image(art))
    loader.close()
    return bytes(loader.get_pixbuf().save_to_bufferv("png", [], [])[1])


def old_package(icon):
    """1.28.0's registration of .pcraft files with an icon name."""
    from project_icons import NS
    tree = ET.Element(ET.QName(NS, "mime-info"))
    node = ET.SubElement(tree, ET.QName(NS, "mime-type"), type="application/x-artcraft-pcraft")
    ET.SubElement(node, ET.QName(NS, "glob"), pattern="*.pcraft")
    ET.SubElement(node, ET.QName(NS, "icon"), name=icon)
    return ET.tostring(tree, encoding="utf-8", xml_declaration=True)


def package_names(data):
    """[(type, icon name)] that a registration gives."""
    from project_icons import NS
    return sorted((node.get("type"), node.find(f"{{{NS}}}icon").get("name")) for node in ET.fromstring(data))


def folders_under(icons):
    return {p for p in icons.rglob("*") if p.is_dir() and not p.is_symlink()} if icons.is_dir() else set()


def remove_new_folders(icons, before):
    """Removes the empty folders under icons that were not there before, deepest first. A record that was lost or
    rewritten no longer lists the folders BetterIcon made, so Restore leaves them."""
    for path in sorted(folders_under(icons) - before, key=lambda p: -len(p.parts)):
        if not any(path.iterdir()):
            path.rmdir()


def hardened(project, a, b, icons, placed, record, named, sample):
    """Runs that meet a theme root BetterIcon may not refresh, an icon file or a folder it may not delete, a missing or
    failing MIME tool, a theme folder moved behind a symlink, or temp files a kill left: each is reported or finished,
    and none stops the runs after it."""
    real_run, real_utime, real_which = subprocess.run, os.utime, shutil.which
    hicolor = icons / "hicolor"

    def mime_fails(args, *rest, **options):
        if "update-mime-database" in str(args[0]):
            raise subprocess.CalledProcessError(1, args)
        return real_run(args, *rest, **options)

    def no_mime(name, *rest, **options):
        return None if name == "update-mime-database" else real_which(name, *rest, **options)

    def not_owned(path, *rest, **options):
        # os.utime with explicit times needs the folder's owner, as for a theme root another user made with sudo.
        if Path(path) == hicolor:
            raise PermissionError(errno.EPERM, os.strerror(errno.EPERM), str(path))
        return real_utime(path, *rest, **options)

    def cleanup():
        if record() != CLEAN or placed():
            project.restore()

    # A run that stopped after its intent listed hicolor among the roots to refresh, and that root cannot be refreshed.
    project.apply({".pcraft": a})
    with patch.object(subprocess, "run", mime_fails):
        try:
            project.apply({".pcraft": b})
        except subprocess.CalledProcessError:
            pass
    stopped = "pending" in record() and "hicolor" in record().get("refresh", [])
    outcomes = []
    with patch("icon_themes.os.utime", not_owned):
        for step in (project.reconcile, project.restore):
            try:
                step()
                outcomes.append("pending" not in record())
            except OSError as exc:
                outcomes.append(repr(exc))
    ok = stopped and outcomes == [True, True] and record() == CLEAN and not placed()
    cleanup()
    check(ok, "a theme root BetterIcon may not refresh, left in the list of a run that stopped, no longer makes every "
          "later check and Restore fail" + ("" if ok else f"; stopped {stopped}, {outcomes}"))
    # A folder holding one of BetterIcon's icon files that the user made read-only.
    project.apply({".pcraft": b})
    folder = hicolor / "scalable/mimetypes"
    folder.chmod(0o555)
    try:
        try:
            result = project.restore()
            kept = list(record()["files"])
            restored = (result.stuck == 1 and not project.package.exists() and len(kept) == 1 and
                        (icons / kept[0]).is_file())
        except OSError as exc:
            restored = repr(exc)
        try:
            idle = not project.reconcile().changed
        except OSError as exc:
            idle = repr(exc)
    finally:
        folder.chmod(0o755)
    project.reconcile()
    ok = restored is True and idle is True and record() == CLEAN and not placed()
    cleanup()
    check(ok, "an icon file BetterIcon may not delete no longer stops Restore or later checks: it is reported, stays "
          "recorded and goes once it can" + ("" if ok else f"; Restore {restored}, then {idle}"))
    # Restore without update-mime-database, and with one that fails.
    outcomes = []
    for patcher, error in ((patch("project_icons.shutil.which", no_mime), ValueError),
                           (patch.object(subprocess, "run", mime_fails), subprocess.CalledProcessError)):
        project.apply({".pcraft": b})
        with patcher:
            try:
                project.restore()
                raised = None
            except Exception as exc:  # noqa: BLE001 - which one is part of the check
                raised = exc
        removed = not placed() and not project.package.exists() and "pending" in record()
        named_still = "bettericon-project-pcraft-" in gio_info(sample)
        project.reconcile()
        outcomes.append(isinstance(raised, error) and removed and named_still and record() == CLEAN and
                        "bettericon-project-pcraft-" not in gio_info(sample) or f"{raised!r}, removed {removed}")
        cleanup()
    check(outcomes == [True, True], "Restore removes every icon file when update-mime-database is missing or fails, "
          "reports it, and the next check updates the MIME database" + ("" if outcomes == [True, True] else f"; {outcomes}"))
    # A folder BetterIcon created that it may no longer remove.
    project.apply({".pcraft": b})
    root = icons / "BetterIconTest-Base"
    root.chmod(0o555)
    try:
        project.reconcile()
        before = project.record.read_bytes()
        changed = [project.reconcile().changed for _ in range(2)]
        same = project.record.read_bytes() == before
    finally:
        root.chmod(0o755)
    project.restore()
    ok = changed == [False, False] and same and record() == CLEAN and not placed()
    check(ok, "a check while a folder BetterIcon created cannot be removed writes nothing"
          + ("" if ok else f"; changed {changed}, record kept {same}"))
    # A theme folder the user moved elsewhere and linked back: with BetterIcon's file in it, then without.
    away = home / "dotfiles/BetterIconTest-Base"
    away.parent.mkdir(exist_ok=True)
    seen = []
    for remove_file in (False, True):
        project.apply({".pcraft": b})
        shutil.move(str(root), str(away))
        root.symlink_to(away)
        if remove_file:
            for path in away.rglob("bettericon-project-*"):
                path.unlink()
        result = project.restore()
        seen.append((result.preserved, sorted(p.relative_to(away).as_posix() for p in away.rglob("*"))))
        root.unlink()
        shutil.rmtree(away)
        cleanup()
    shutil.rmtree(away.parent)
    ok = (seen[0][0] == 1 and any(p.endswith(".svg") for p in seen[0][1]) and seen[1][0] == 0 and
          "scalable/mimetypes" in seen[1][1] and record() == CLEAN and not placed())
    check(ok, "Restore leaves the icon file in a theme folder moved behind a symlink and reports it, and never removes a "
          "folder through that symlink" + ("" if ok else f"; {seen}"))
    # The temp files a kill leaves inside the writes of the registration and of the record.
    project.apply({".pcraft": b})
    temps = []
    for path in (project.package, project.record):
        descriptor, name = tempfile.mkstemp(prefix="." + path.name + ".", dir=path.parent)
        os.close(descriptor)
        temps.append(Path(name))
    project.reconcile()
    after = [t.name for t in temps if t.exists()]
    project.restore()
    for path in temps:
        path.unlink(missing_ok=True)
    ok = not after and record() == CLEAN and not placed()
    check(ok, "temp files a kill left of the registration and of the record are removed by the next check"
          + ("" if ok else f"; left {after}"))


def recovered(project, a, b, icons, placed, record, named):
    """Records that no longer describe BetterIcon's files: deleted with BetterIcon's data folder, rewritten by 1.28.0,
    edited to lead out of the icons folder, damaged, or written by a newer version."""
    from packs import format_label
    from project_icons import ProjectIcons
    # BetterIcon's data folder deleted while file icons are applied.
    before = folders_under(icons)
    lost_data = home / "lost data"
    lost = ProjectIcons(lost_data, project.formats)
    lost.apply({".pcraft": b})
    files = placed()
    shutil.rmtree(lost_data)
    try:
        offered = lost.restorable()
        lost.reconcile()
        adopted = set(json.loads(lost.record.read_text()).get("files", {}))
        lost.restore()
        outcome = not placed() and not lost.package.exists() and json.loads(lost.record.read_text()) == CLEAN
    except (ValueError, AttributeError) as exc:
        offered, adopted, outcome = None, None, repr(exc)
    shutil.rmtree(lost_data, ignore_errors=True)
    remove_new_folders(icons, before)
    ok = offered == [format_label(project.formats[".pcraft"])] and adopted == files and outcome is True
    check(ok, "after BetterIcon's data folder was deleted, Restore is offered and removes the registration and every "
          "icon file BetterIcon placed" + ("" if ok else f"; offered {offered}, adopted {adopted}, {outcome}"))
    # BetterIcon 1.28.0 applied a design over this version's files and rewrote the record as {hash, keys}.
    project.apply({".pcraft": a})
    first = placed()
    data = old_package(named(b))
    project.package.write_bytes(data)
    legacy = icons / "hicolor/128x128/mimetypes"
    legacy.mkdir(parents=True, exist_ok=True)
    (legacy / (named(b) + ".png")).write_bytes(legacy_png(b))
    project.record.write_text(json.dumps({"hash": hashlib.sha256(data).hexdigest(), "keys": [".pcraft"]}))
    subprocess.run(["update-mime-database", str(project.mime)], check=True)
    project.reconcile(art=[b])
    orphans = sorted(first & placed())
    project.restore()
    left = sorted(placed())
    clean = record() == CLEAN
    remove_new_folders(icons, before)
    ok = not orphans and not left and clean
    check(ok, "a record BetterIcon 1.28.0 rewrote after this version placed icon files leaves none of them behind: the "
          "next check takes them back, and Restore removes them" + ("" if ok else f"; orphans {orphans}, left {left}"))
    # Entries that lead out of the icons folder, a record cut short, and one a newer version wrote.
    outside_dir, outside_file = home / "bi-outside", Path(os.environ["XDG_DATA_HOME"]) / "bi-outside.txt"
    outside_dir.mkdir()
    outside_file.write_text("not BetterIcon's")
    project.apply({".pcraft": b})
    edited = record()
    edited["created"].append("../../../bi-outside")
    edited["files"]["../bi-outside.txt"] = hashlib.sha256(outside_file.read_bytes()).hexdigest()
    project.record.write_text(json.dumps(edited))
    project.restore()
    outside = outside_dir.is_dir() and outside_file.is_file()
    project.apply({".pcraft": b})
    text = project.record.read_text()
    project.record.write_text(text[:len(text) // 2])
    try:
        project.reconcile()
        project.applied()
        project.restore()
        damaged = record() == CLEAN and not placed()
    except ValueError as exc:
        damaged = repr(exc)
    # It was set aside. While it lies there no artwork of a personal pack is deleted, also not in the checks to come.
    project.record.with_name("project-file-icons.damaged.json").unlink(missing_ok=True)
    remove_new_folders(icons, before)
    project.apply({".pcraft": b})
    current = record()
    project.record.write_text(json.dumps(dict(current, version=3, future=True)))
    written = project.record.read_bytes()
    project.reconcile()
    untouched = project.record.read_bytes() == written
    try:
        project.restore()
        refused = None
    except ValueError as exc:
        refused = str(exc)
    project.record.write_text(json.dumps(current))
    project.restore()
    if outside_dir.is_dir():
        outside_dir.rmdir()
    outside_file.unlink(missing_ok=True)
    ok = outside and damaged is True and untouched and refused == NEWER and record() == CLEAN and not placed()
    check(ok, "the file icon record is checked: entries that lead out of the icons folder are dropped, a damaged record "
          "no longer stops every check, and one a newer version wrote is left alone" +
          ("" if ok else f"; outside kept {outside}, damaged {damaged}, untouched {untouched}, refused {refused!r}"))


def late_types(project, cat, art):
    """A suffix only BetterIcon gave a type goes to the type an app registers for it at once, before any check runs,
    while a suffix that a common type claims keeps BetterIcon's type."""
    from project_icons import NS, ProjectIcons
    fake = ProjectIcons(cat.data, {key: dict(Key=key, Application="DeckCraft", Native=True, Aliases=[])
                                   for key in (".bitestlate", ".bitestzip")})
    mime = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "mime"
    (mime / "packages").mkdir(parents=True, exist_ok=True)

    def register(name, kind, suffix):
        (mime / "packages" / name).write_text(f'<?xml version="1.0" encoding="utf-8"?>\n<mime-info xmlns="{NS}">'
                                              f'<mime-type type="{kind}"><glob pattern="*{suffix}"/></mime-type></mime-info>\n')
        subprocess.run(["update-mime-database", str(mime)], check=True)

    def kind_of(path):
        found = re.search(r"standard::content-type: (\S+)", gio_info(path))
        return found.group(1) if found else None
    late, zipped = home / "example.bitestlate", home / "example.bitestzip"
    for path in (late, zipped):
        path.write_bytes(SAMPLE)
    try:
        register("bettericon-test-zip.xml", "application/zip", ".bitestzip")
        fake.apply({".bitestlate": art, ".bitestzip": art})
        first = (kind_of(late), kind_of(zipped))
        register("bettericon-test-late.xml", "application/x-bitestlate-app", ".bitestlate")
        second = kind_of(late)
    finally:
        fake.restore()
        shutil.rmtree(mime)
        late.unlink()
        zipped.unlink()
    ok = (first == ("application/x-artcraft-bitestlate", "application/x-artcraft-bitestzip") and
          second == "application/x-bitestlate-app" and project.applied() == [])
    check(ok, "a type an app registers later for a suffix only BetterIcon gave a type wins at once, before any check, "
          "while BetterIcon's type still beats a common type that claims a suffix" + ("" if ok else f"; {first}, {second}"))


# Plans file icons in a fresh process with 2 GiB of address space, as a check would, and prints how long it took.
HOSTILE = r'''
import json, resource, sys, time
soft, hard = resource.getrlimit(resource.RLIMIT_AS)
resource.setrlimit(resource.RLIMIT_AS, (2 << 30 if hard == resource.RLIM_INFINITY else min(2 << 30, hard), hard))
sys.path.insert(0, sys.argv[1])
from icon_themes import IconThemes
start = time.monotonic()
finder = IconThemes()
covered = sorted(set(finder.installed()) | set(sys.argv[3:]))
files, kept, refused = finder.plan(covered, {"application/x-bitest-hostile": sys.argv[2]})
print(json.dumps(dict(seconds=round(time.monotonic() - start, 2), files=sorted(files))))
'''


def crafted_cache(count):
    """An icon-theme.cache in GTK's format 1.0 whose icons all share one image list of count entries."""
    folder = b"scalable/mimetypes\0"
    listing, name_at = 12, 20
    table = (name_at + len(folder) + 3) & ~3
    nodes = table + 4 + 4 * count
    names = nodes + 12 * count
    blob = b"".join(f"n{i}".encode() + b"\0" for i in range(count))
    images = (names + len(blob) + 3) & ~3
    out = bytearray(images + 4 + 8 * count)
    struct.pack_into(">HHII", out, 0, 1, 0, table, listing)
    struct.pack_into(">II", out, listing, 1, name_at)
    out[name_at:name_at + len(folder)] = folder
    struct.pack_into(">I", out, table, count)
    at = names
    for i in range(count):
        struct.pack_into(">I", out, table + 4 + 4 * i, nodes + 12 * i)
        struct.pack_into(">III", out, nodes + 12 * i, 0xFFFFFFFF, at, images)
        at += len(f"n{i}") + 1
    out[names:names + len(blob)] = blob
    struct.pack_into(">I", out, images, count)
    return bytes(out)


# The 18 file types of the user's replay, which planning asks every installed theme about.
PLAN_TYPES = {kind: f"bettericon-project-{key}-0123456789abcdef" for kind, key in (
    ("application/pdf", "pdf"), ("application/x-artcraft-deckcraft", "deckcraft"),
    ("application/x-artcraft-designcraft", "designcraft"), ("application/x-artcraft-ecproj", "ecproj"),
    ("application/x-artcraft-fcproj", "fcproj"), ("application/x-artcraft-figcraft", "figcraft"),
    ("application/x-artcraft-mcraft", "mcraft"), ("application/x-artcraft-tcraft", "tcraft"),
    ("application/x-krita", "png"), ("application/x-photocraft", "pcraft"), ("application/x-soundcraft-session", "scraft"),
    ("application/x-vectorcraft", "vectorcraft"), ("application/x-vectorcraft-template", "vectorcraft"),
    ("image/openraster", "png"), ("image/qoi", "png"), ("image/vnd.adobe.photoshop", "psd"), ("image/x-paintnet", "png"),
    ("image/x-psb", "psd"))}
# Plans those types in a fresh process, as a check would, and prints the faster of two runs.
HOSTILE_PLAN = r'''
import json, sys, time
sys.path.insert(0, sys.argv[1])
from icon_themes import IconThemes
wants, best = json.loads(sys.argv[2]), None
for _ in range(2):
    start = time.monotonic()
    finder = IconThemes()
    files, kept, refused = finder.plan(sorted(set(finder.installed()) | {"Adwaita"}), wants)
    best = min(best or 1e9, time.monotonic() - start)
print(json.dumps(dict(seconds=round(best, 3), files=sorted(files))))
'''


def limit_cache(shape, size, listed=True):
    """An icon-theme.cache in GTK's format 1.0 of about size bytes that lists every name planning asks about for
    PLAN_TYPES (and its .symbolic form) in 16x16/mimetypes, or none of them unless listed. shared: they share one image
    list that fills the cache. chain: one hash bucket whose chain of other names fills the cache, with the names asked
    at its end. folders: the folder list has 65536 entries, the most an image list can name, and the shared list fills
    the rest. onename: one hash bucket whose chain of 12-byte icons that all point to one name fills the cache.
    overlap: the 65536 folder entries point into one long name at successive offsets, and the shared list fills the
    rest."""
    from icon_themes import _hash, competitors
    universe = sorted({name for kind in PLAN_TYPES for name in competitors(kind)}) if listed else []
    names = [n.encode() for n in universe] + [(n + ".symbolic").encode() for n in universe]
    entries = 65536 if shape in ("folders", "overlap") else 1
    # Header, then the folder list at offset 12, every entry naming the one folder.
    out = bytearray(12)
    struct.pack_into(">I", out, 8, 12)
    if shape == "overlap":
        # 4096 bytes of 'a' before the folder's name: entry i names the last 4096 - i % 4097 of them and the folder.
        start = 16 + 4 * entries
        out += struct.pack(">I", entries) + b"".join(struct.pack(">I", start + i % 4097) for i in range(entries))
        out += b"a" * 4096 + b"16x16/mimetypes\0"
    else:
        out += struct.pack(">I", entries) + struct.pack(">I", 16 + 4 * entries) * entries + b"16x16/mimetypes\0"
    out += b"\0" * (-len(out) % 4)
    single = shape in ("chain", "onename")
    buckets = 1 if single else 251
    # Each other icon of the chain takes 24 bytes: its padded name 'n0000000' and its node.
    others = (size - len(out) - 64 * len(names) - 4096) // 24 if shape == "chain" else 0
    count = 1 if single else (size - len(out) - 4 * buckets - 64 * len(names) - 64) // 8
    images = len(out)
    out += struct.pack(">I", count) + struct.pack(">HHI", 0, 2, 0) * count
    table = len(out)
    out += struct.pack(">I", buckets) + b"\xff" * (4 * buckets)
    tails = {}

    def hang(bucket, at):
        node = len(out)
        out.extend(struct.pack(">III", 0xFFFFFFFF, at, images))
        # The first icon of a bucket hangs from the hash table, each later one from the icon before it.
        struct.pack_into(">I", out, tails.get(bucket, table + 4 + 4 * bucket), node)
        tails[bucket] = node
    if shape == "onename":
        shared = len(out)
        out += b"n\0\0\0"
        for _ in range((size - len(out) - 64 * len(names) - 4096) // 12):
            hang(0, shared)
    for name in [f"n{i:07d}".encode() for i in range(others)] + names:
        bucket, at = _hash(name) % buckets, len(out)
        out += name + b"\0"
        out += b"\0" * (-len(out) % 4)
        hang(bucket, at)
    struct.pack_into(">HHI", out, 0, 1, 0, table)
    return bytes(out)


def theme_cases(project, art, sample, icons, placed, record):
    """Installed themes nobody uses with a crafted, FIFO or oversized icon cache or a FIFO for an index, a theme whose
    small MIME folders are Scalable, and a theme folder the user may not enter."""
    from icon_themes import IconThemes
    system = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "icons"
    icon = "bettericon-project-bitest-0123456789abcdef"
    hostile, fifo_index = system / "BetterIconTest-Hostile", system / "BetterIconTest-FifoIndex"
    (hostile / "scalable/mimetypes").mkdir(parents=True)
    (hostile / "index.theme").write_text("[Icon Theme]\nName=BetterIconTest-Hostile\nInherits=hicolor\n"
                                         "Directories=scalable/mimetypes\n\n[scalable/mimetypes]\nSize=128\nMinSize=8\n"
                                         "MaxSize=512\nType=Scalable\nContext=MimeTypes\n")
    fifo_index.mkdir()
    os.mkfifo(fifo_index / "index.theme")
    cache, runs = hostile / "icon-theme.cache", {}
    try:
        for kind in ("crafted", "fifo", "oversized"):
            cache.unlink(missing_ok=True)
            if kind == "crafted":
                cache.write_bytes(crafted_cache(20000))
            elif kind == "fifo":
                os.mkfifo(cache)
            else:
                with open(cache, "wb") as stream:
                    stream.truncate(3 << 30)
            now = time.time()
            os.utime(cache, (now, now))
            os.utime(hostile, (now - 10, now - 10))
            try:
                proc = subprocess.run([sys.executable, "-I", "-c", HOSTILE, str(payload / "desktop"), icon, "Adwaita",
                                       fifo_index.name], capture_output=True, text=True, env=lookup_env(), timeout=60)
                runs[kind] = (json.loads(proc.stdout.splitlines()[-1]) if proc.returncode == 0 and proc.stdout.strip()
                              else {"error": proc.stderr.strip()[-300:]})
            except subprocess.TimeoutExpired:
                runs[kind] = {"error": "still running after 60 s"}
    finally:
        cache.unlink(missing_ok=True)
        shutil.rmtree(hostile)
        (fifo_index / "index.theme").unlink()
        fifo_index.rmdir()
    copy = f"hicolor/scalable/mimetypes/{icon}.svg"
    ok = (all("error" not in run and run["seconds"] < 20 and copy in run["files"] and
              any(f.startswith("Adwaita/") for f in run["files"]) for run in runs.values()) and
          f"{hostile.name}/scalable/mimetypes/{icon}.svg" in runs["oversized"].get("files", []))
    check(ok, "an installed theme nobody uses with a crafted, FIFO or oversized icon cache, or a FIFO for an index, no "
          "longer stalls or breaks planning, and the file icons are still placed" +
          ("" if ok else "; " + "; ".join(f"{k}: {v.get('error') or v.get('seconds')}" for k, v in runs.items())))
    # A theme whose small MIME folders are Scalable with narrow ranges, and no theme before it that covers 16-256 px.
    narrow = test_theme("BetterIconTest-Narrow", "hicolor", {
        "16/mimetypes": "Size=16\nType=Scalable\nMinSize=16\nMaxSize=16\nContext=MimeTypes",
        "22/mimetypes": "Size=22\nType=Scalable\nMinSize=22\nMaxSize=22\nContext=MimeTypes",
        "32/mimetypes": "Size=32\nType=Scalable\nMinSize=32\nMaxSize=32\nContext=MimeTypes",
        "64/mimetypes": "Size=64\nType=Scalable\nMinSize=64\nMaxSize=256\nContext=MimeTypes"}, ["application-x-generic"])
    mine = icons / narrow.name
    try:
        project.apply({".pcraft": art})
        folders = sorted(p.parent.relative_to(mine).as_posix() for p in mine.rglob("bettericon-project-pcraft-*")) if mine.is_dir() else []
        rows = lookups(sample, 3, [f"{narrow.name}:{size}:1" for size in (16, 22, 32)])
        project.restore()
    finally:
        shutil.rmtree(narrow)
    checked(folders == ["16/mimetypes", "22/mimetypes", "32/mimetypes", "64/mimetypes"] and ours(rows) and
            [w for _, w in rows] == ["16", "22", "32"] and record() == CLEAN and not placed(),
            "a theme whose small MIME folders are Scalable with narrow ranges gets the icon in each of them, and GTK 3 "
            "draws it at their sizes", rows + [(f, "placed") for f in folders])
    # A theme folder the user may not enter among the installed ones.
    names = [f"BetterIconTest-E{i:02}" for i in range(12)]
    made = [test_theme(name, "hicolor", {"scalable/mimetypes": SCALABLE}, ["application-x-generic"]) for name in names]
    locked = system / "BetterIconTest-Locked"
    locked.mkdir()
    (locked / "index.theme").write_text("[Icon Theme]\nName=BetterIconTest-Locked\nDirectories=scalable\n")
    locked.chmod(0)
    try:
        listed = set(IconThemes().installed())
    finally:
        locked.chmod(0o755)
        shutil.rmtree(locked)
        for root in made:
            shutil.rmtree(root)
    missing = [name for name in names if name not in listed]
    check(not missing, "a theme folder the user may not enter leaves every other installed theme covered"
          + ("" if not missing else f"; not listed {missing}"))
    cache_limits()


def cache_limits():
    """Crafted caches as large as BetterIcon reads (4 MiB), in an installed theme nobody uses whose only folder is a
    fixed-size one, and a larger cache that lists none of the names: counted as listing every name, it gives the theme
    copies of its own, which a cache read as listing nothing would not."""
    system = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "icons"
    limit, limited = 4 << 20, system / "BetterIconTest-Limit"
    (limited / "16x16/mimetypes").mkdir(parents=True)
    (limited / "index.theme").write_text("[Icon Theme]\nName=BetterIconTest-Limit\nInherits=hicolor\n"
                                         "Directories=16x16/mimetypes\n\n[16x16/mimetypes]\nSize=16\nType=Fixed\n"
                                         "Context=MimeTypes\n")
    cache, runs = limited / "icon-theme.cache", {}
    try:
        for shape, size, names_listed in (("shared", limit - (64 << 10), True), ("chain", limit - (64 << 10), True),
                                          ("folders", limit - (64 << 10), True), ("chain", limit + (64 << 10), False),
                                          ("onename", limit - (64 << 10), True), ("overlap", limit - (64 << 10), True)):
            data = limit_cache(shape, size, names_listed)
            cache.write_bytes(data)
            now = time.time()
            os.utime(cache, (now, now))
            os.utime(limited, (now - 10, now - 10))
            label = shape if names_listed else "larger"
            try:
                proc = subprocess.run([sys.executable, "-I", "-c", HOSTILE_PLAN, str(payload / "desktop"),
                                       json.dumps(PLAN_TYPES)], capture_output=True, text=True, env=lookup_env(), timeout=150)
                runs[label] = (json.loads(proc.stdout.splitlines()[-1]) if proc.returncode == 0 and proc.stdout.strip()
                               else {"error": proc.stderr.strip()[-300:]})
            except subprocess.TimeoutExpired:
                runs[label] = {"error": "still running after 150 s"}
            runs[label]["bytes"] = len(data)
    finally:
        shutil.rmtree(limited)
    first = {k: v for k, v in runs.items() if k in ("shared", "chain", "folders", "larger")}
    ok = (all("error" not in run and run["seconds"] < 0.5 and
              any(f.startswith(limited.name + "/16x16/mimetypes/") for f in run["files"]) for run in first.values()) and
          max(runs[s]["bytes"] for s in ("shared", "chain", "folders")) <= limit < runs["larger"]["bytes"])
    check(ok, "an installed theme nobody uses with a crafted icon cache as large as BetterIcon reads plans in under half "
          "a second, whether its icons share one image list, fill one hash chain or come with the most folders a cache "
          "can name, and a larger cache counts as listing every name" +
          ("" if ok else "; " + "; ".join(f"{k}: {v.get('error') or v.get('seconds')} s, {v['bytes']} bytes"
                                          for k, v in first.items())))
    more = {k: v for k, v in runs.items() if k in ("onename", "overlap")}
    ok = all("error" not in run and run["seconds"] < 0.5 and run["bytes"] <= limit and
             any(f.startswith("hicolor/scalable/mimetypes/") for f in run["files"]) for run in more.values())
    check(ok, "the same holds for a cache as large whose icons all point to one name, or whose folder entries point into "
          "one long name" + ("" if ok else "; " + "; ".join(f"{k}: {v.get('error') or v.get('seconds')} s, "
                                                            f"{v['bytes']} bytes" for k, v in more.items())))


def interrupted(project, pack, a, b, icons, placed, record, named):
    """Runs that stop part way, as at a logout or a power loss or on a full disk, leave nothing the next run cannot
    finish or Restore cannot remove."""
    import project_icons
    real_atomic, real_svg, real_run = project_icons.atomic, project_icons.svg, subprocess.run
    c = next(path for _, path in sorted(pack.icons.items()) if path not in (a, b))

    def mime_fails(args, *rest, **options):
        if "update-mime-database" in str(args[0]):
            raise subprocess.CalledProcessError(1, args)
        return real_run(args, *rest, **options)

    def full_store(path, data, mode=0o600):
        if project.store in path.parents:
            raise OSError(errno.ENOSPC, os.strerror(errno.ENOSPC), str(path))
        return real_atomic(path, data, mode)

    def apply_failing(design, failure, error):
        with failure:
            try:
                project.apply({".pcraft": design})
            except error:
                pass

    # Two runs that fail in a row: an Apply whose MIME database update failed after it wrote the registration, then
    # one that found no disk space for its first image. The registration on disk stays BetterIcon's either way.
    project.apply({".pcraft": a})
    apply_failing(b, patch.object(subprocess, "run", mime_fails), subprocess.CalledProcessError)
    apply_failing(c, patch("project_icons.atomic", full_store), OSError)
    stopped = "pending" in record()
    project.reconcile(art=[c])
    finished = bool(placed()) and all(Path(f).stem == named(c) for f in placed()) and "pending" not in record()
    try:
        project.restore()
        restored = record() == CLEAN and not placed()
    except ValueError:
        restored = False
    check(stopped and finished and restored, "after two runs that failed in a row the registration is still "
          "BetterIcon's: the next check finishes the second run, and Restore works")
    # Restore right after an Apply that failed part way, as in the app, where no check runs in between.
    project.apply({".pcraft": a})
    apply_failing(b, patch.object(subprocess, "run", mime_fails), subprocess.CalledProcessError)
    stopped = "pending" in record() and bool(list(icons.rglob(named(b) + ".svg")))
    result = project.restore()
    check(stopped and record() == CLEAN and not placed() and not result.preserved,
          "Restore right after an Apply that failed part way removes the icon files that Apply wrote")

    # A run that rewrites its files in place, as a later version whose icon files differ does, stopped after it
    # recorded what it would write. The next run finishes it and does not take those files for someone else's.
    def later(png):
        return real_svg(png).replace(b"</svg>", b"<!-- a later version --></svg>")

    def cut(path, data, mode=0o600):
        if path.suffix == ".svg":
            raise Killed()
        return real_atomic(path, data, mode)

    project.apply({".pcraft": b})
    with patch("project_icons.svg", later), patch("project_icons.atomic", cut):
        try:
            project.reconcile()
        except Killed:
            pass
    stopped = "pending" in record()
    with patch("project_icons.svg", later):
        result = project.reconcile()
    check(stopped and not result.preserved and placed() and set(record()["files"]) == placed() and
          all(b"a later version" in (icons / f).read_bytes() for f in placed()),
          "a rewrite of icon files that stopped part way is finished by the next run, which knows them as its own")
    project.restore()

    # A kill inside catalog.atomic, between creating its temp file and renaming it: its finally block never runs.
    def cut_inside(path, data, mode=0o600):
        if path.suffix == ".svg":
            descriptor, _ = tempfile.mkstemp(prefix="." + path.name + ".", dir=path.parent)
            os.close(descriptor)
            raise Killed()
        return real_atomic(path, data, mode)

    with patch("project_icons.atomic", cut_inside):
        try:
            project.apply({".pcraft": b})
        except Killed:
            pass
    temps = list(icons.rglob(".bettericon-project-*"))
    project.restore()
    check(temps and not list(icons.rglob(".bettericon-project-*")) and record() == CLEAN and not placed(),
          "Restore after a run that ended inside a file write removes the temp file it left and the folders it made")
    # An account with no MIME packages of its own yet, whose first Apply stopped before it wrote the registration.
    # update-mime-database refuses a MIME folder without packages/.
    shutil.rmtree(project.mime)
    with patch("project_icons.atomic", cut):
        try:
            project.apply({".pcraft": b})
        except Killed:
            pass
    try:
        project.restore()
        error = None
    except subprocess.CalledProcessError as exc:
        error = exc
    check(error is None and record() == CLEAN and not placed() and (project.mime / "packages").is_dir(),
          "a first Apply that stopped before it wrote the registration, on an account with no MIME packages yet, "
          "can be restored" + (f"; {error}" if error else ""))


class Closed:
    """stderr of a tray started from a terminal that was closed since: every write fails."""

    def write(self, text):
        raise OSError(errno.EIO, os.strerror(errno.EIO))

    def flush(self):
        raise OSError(errno.EIO, os.strerror(errno.EIO))


def status_notes(app, settle):
    """The status line after checks that change nothing, and with logging to a terminal that was closed."""
    from concurrent.futures import Future
    from packs import Pack
    from project_icons import Result

    def done(result):
        future = Future()
        future.set_result(result)
        return future

    def reset():
        app.status, app.files_status, app.files_note, app.files_kept = "", None, None, {}
        app.files_check_due = False
        app.render()
    # An Apply that names a theme BetterIcon may not write and a theme that keeps its own icons, then a status the
    # user set off, then checks that change nothing and do not look at what GTK draws again.
    gone = Result(failed=["BetterIconTest-Gone"])
    with patch.object(app, "check_files", return_value={"Adwaita": [".pcraft"]}), \
            patch.object(app, "files_current", return_value=True):
        app.finish_files(Result(failed=["BetterIconTest-Gone"]), app.file_pack, [".pcraft"])
        app.status = "Icon pack saved."
        statuses = []
        for _ in range(2):
            app.finish_reconcile(done(gone))
            statuses.append(app.status)
    reset()
    check(statuses == ["Icon pack saved."] * 2, "a check that changes nothing leaves a newer status in place while the file icon problem it "
          "would name is unchanged" + ("" if statuses == ["Icon pack saved."] * 2 else f"; {statuses}"))

    def came_to(result, pack, count, kept=None):
        with patch.object(app, "check_files", return_value=kept or {}), patch.object(app, "files_current", return_value=True):
            app.finish_files(result, pack, [f".{number}" for number in range(count)])
        return app.status
    standard, damaged = Pack("Craft-Icons-Bitest/Standard", "Standard", "Bitest"), "The artwork file is damaged or incomplete."
    everything = Result(reload=True, types={"one": dict(key=".pcraft"), "two": dict(key=".scraft")}, overridden=["one", "two"], nosvg=True,
                        preserved=1, stuck=2, failed=["BetterIconTest-Gone"])
    statuses = [came_to(Result(reload=True), standard, 40), came_to(Result(), replace(standard, name="Root"), 1),
                came_to(Result(reload=True), None, 40), came_to(Result(preserved=2, stuck=1), None, 1),
                came_to(everything, replace(standard, left_out={"apps": {}, "files": {".psd": damaged}}), 2, {"Adwaita": [".pcraft"], "Yaru": []})]
    reset()
    press = " Press F5 in open Files windows."
    wanted = ["40 file types have Standard’s icons." + press, "1 file type has Bitest’s icon.", "40 file types have their own icons back." + press,
              "1 file type has its own icon back. 2 icon files changed outside BetterIcon stay. BetterIcon may not delete 1 icon file. It tries "
              "again at its next check.",
              f"2 file types have Standard’s icons. Left out: .psd. {damaged} The Adwaita icon theme keeps its own icons for .pcraft. "
              "Another app keeps its own icons for .pcraft, .scraft. This computer can’t draw SVG icons, so your icon theme may keep its own. "
              "1 icon file changed outside BetterIcon stays. BetterIcon may not delete 2 icon files. It tries again at its next check. File icons "
              "could not be added to the BetterIconTest-Gone icon theme." + press]
    check(statuses == wanted, "what file icons came to is told like what app icons came to: how many file types have the pack's icons or their "
          "own back, then what stays as it is and why, and at the end how to see them" + ("" if statuses == wanted else f"; {statuses}"))
    # Every write to stderr fails.
    calls, real = [], app.projects.reconcile

    def counted(*args):
        calls.append(args)
        return real(*args)
    with patch.object(sys, "stderr", Closed()), patch.object(app.projects, "reconcile", counted):
        app.reconcile_files("a test")
        submitted = wait(lambda: bool(calls), 15)
        settle()
        app.catalog_operation("Restoring file icons…", lambda: Result(), lambda result: app.finish_files(result, None, [".pcraft"]))
        finished = wait(lambda: not app.catalog_busy, 30)
        restored = app.status
        try:
            app.note_files("A file icon test note.")
        except OSError:
            pass
        noted = app.status
    reset()
    ok = submitted and finished and restored == "1 file type has its own icon back." and noted == "A file icon test note."
    check(ok, "with logging to a terminal that was closed, file icon checks still run, and Apply, Restore and the "
          "checks' notes still set the status" + ("" if ok else f"; submitted {submitted}, {restored!r}, {noted!r}"))
    # A check that fails with an error that carries no text, such as MemoryError.
    failed = Future()
    failed.set_exception(MemoryError())
    app.finish_reconcile(failed)
    noted = app.status
    reset()
    check(noted == "File icons could not be updated. MemoryError",
          "a check that fails with an error that carries no text names the error in the status line" +
          ("" if noted == "File icons could not be updated. MemoryError" else f"; {noted!r}"))
    # A problem one check names, then a check with news about app entries that finds the same problem, then one that
    # changes nothing, then one that finds the problem solved.
    from catalog import NO_DATABASE, Synced
    news = "WordCraft was updated. BetterIcon put its icon back."
    reset()
    with patch.object(app, "files_current", return_value=True), patch.object(app, "check_files", return_value={}):
        statuses = []
        for result in (Result(desktop_note=NO_DATABASE), Result(desktop_note=NO_DATABASE, entries=Synced(updated=["WordCraft"])),
                       Result(desktop_note=NO_DATABASE), Result()):
            app.finish_reconcile(done(result))
            statuses.append(app.status)
    reset()
    wanted = [NO_DATABASE, news + " " + NO_DATABASE, news + " " + NO_DATABASE, news]
    check(statuses == wanted, "a check with news about app entries keeps naming a problem an earlier check found, until "
          "a later check finds it solved" + ("" if statuses == wanted else f"; {statuses}"))
    several = ["PhotoCraft", "FilmCraft", "GridCraft", "DeckCraft"]
    told = [app.entries_note(Synced(**{part: names})) for part in ("updated", "unthemed", "themed", "placed", "removed")
            for names in (["PhotoCraft", "PhotoCraft"], several)]
    wanted = ["PhotoCraft was updated. BetterIcon put its icon back.",
              "PhotoCraft, FilmCraft, GridCraft and 1 more were updated. BetterIcon put their icons back.",
              "PhotoCraft was updated and has its own icon now. Choose Apply icons to give it your pack’s icon.",
              "PhotoCraft, FilmCraft, GridCraft and 1 more were updated and have their own icons now. Choose Apply icons to give them your pack’s icons.",
              "PhotoCraft is new. BetterIcon gave it your pack’s icon.",
              "PhotoCraft, FilmCraft, GridCraft and 1 more are new. BetterIcon gave them your pack’s icons.",
              "PhotoCraft has a new menu entry. BetterIcon gave it your pack’s icon.",
              "PhotoCraft, FilmCraft, GridCraft and 1 more have new menu entries. BetterIcon gave them your pack’s icons.", "", ""]
    check(told == wanted, "what a check did is told of the apps, each once and three of them by name, and not of BetterIcon's own files. An app that "
          "was removed is no news" + ("" if told == wanted else f"; {told}"))
    # The file icon part of a check fails, writing a temporary file whose name differs at each try, while its desktop
    # part gives a newly installed app the applied pack.
    from project_icons import ProjectIcons
    folder = home / "mime-packages"
    failures = [PermissionError(errno.EACCES, os.strerror(errno.EACCES), str(folder / f".bettericon.xml.{tag}"))
                for tag in ("k2j4x9", "p0q8w1")]
    statuses, found = [], []
    real_discover = app.catalog.discover

    def discover():
        found.append(True)
        return real_discover()
    with patch.object(app.catalog, "discover", discover):
        for failure in failures:
            try:
                failed = Result(error=failure, entries=Synced(themed=["GridCraft"]))
            except TypeError:
                failed = Result(entries=Synced(themed=["GridCraft"]))
            app.finish_reconcile(done(failed))
            statuses.append(app.status)
    with patch.object(ProjectIcons, "_reconcile", side_effect=failures[0]):
        try:
            result = app.worker.submit(app.projects.reconcile).result(120)
        except PermissionError as exc:
            result = exc
    reset()
    expected = ("GridCraft is new. BetterIcon gave it your pack’s icon. File icons could not be updated. "
                f"{os.strerror(errno.EACCES)}: {folder}")
    ok = (statuses == [expected, expected] and found and getattr(result, "error", None) is failures[0] and
          getattr(result, "entries", None) is not None)
    check(ok, "when the file icon part of a check fails, the status line still says what the check did to app entries, "
          "the Launcher shows them, and the failure reads the same at every try" +
          ("" if ok else f"; {statuses}, discovered {bool(found)}, result {result!r}"))


def entry_watch(app, settle):
    """The applications folders are watched while BetterIcon runs: a package upgrade among a burst of other changes, as
    a package manager makes them, sets off one check, which brings BetterIcon's copy of the updated app's entry up to
    date and says so in the status line."""
    from catalog import desktop_icon, entry_icon
    system = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications"
    art = home / "watch-art.png"
    art.write_bytes(png_square(64, 0x8040c0ff))
    grid = system / "ai.bitest.gridcraft.desktop"
    grid.write_text("[Desktop Entry]\nType=Application\nName=GridCraft\nExec=/usr/bin/true %F\nIcon=applications-graphics\n"
                    "MimeType=application/x-bitest-grid;\n")
    burst = [system / f"zz-bitest-burst-{i:02}.desktop" for i in range(30)]
    copy = app.icons.apps / grid.name
    subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
    settle()
    app.catalog.discover()
    app.icons.apply(app.icons.review(app.catalog.entries, {"GridCraft": art}, only="GridCraft"))
    icon = entry_icon(copy.read_bytes()) if copy.is_file() else None
    # BetterIcon's own writes set off no check of their own. GTK notices icon theme changes made earlier now, rather
    # than during the burst.
    Gtk.IconTheme.get_default().rescan_if_needed()
    wait(lambda: False, 4)
    settle()
    # The reasons of every check that starts: the folder watch gives its own.
    starts, real = [], app.start_reconcile

    def started():
        starts.append(list(app.reconcile_reasons))
        return real()
    try:
        with patch.object(app, "start_reconcile", started):
            grid.write_text(grid.read_text().replace("Name=GridCraft\n", "Name=GridCraft Pro\n"))
            for path in burst:
                path.write_text("[Desktop Entry]\nType=Application\nName=Burst\nExec=/usr/bin/true\nNoDisplay=true\n")
            subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
            want = desktop_icon(grid.read_bytes(), icon) if icon else None
            brought = wait(lambda: copy.read_bytes() == want and app.status.startswith("GridCraft Pro"), 30)
            # The check's own writes set off no further check either.
            wait(lambda: False, 4)
            settle()
        status, shown = app.status, script(app.popup, "model.status")
    finally:
        app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "GridCraft"))
        for path in [grid, *burst]:
            path.unlink(missing_ok=True)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        wait(lambda: False, 4)
        settle()
        art.unlink()
        app.catalog.discover()
        app.status = ""
        app.render()
    watched = [reasons for reasons in starts if any("applications folder" in reason for reason in reasons)]
    check(len(watched) == 1, "a burst of changes in an applications folder, as a package manager makes them, sets off "
          "one check" + ("" if len(watched) == 1 else f"; checks started for {starts}"))
    expected = "GridCraft Pro was updated. BetterIcon put its icon back."
    check(brought and status == expected and shown == status, "that check brings BetterIcon's copy of the updated app's "
          "entry up to date, and the status line says that the app was updated and has its icon back" +
          ("" if brought and status == expected and shown == status else f"; {status!r}, {shown!r}"))


def new_app_watch(app, settle):
    """An ArtCraft app installed while BetterIcon runs gets the applied pack at the check its desktop entry sets off, and
    the status line names it. After half an hour without a check, the periodic pack check starts one."""
    from catalog import desktop_icon
    system = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications"
    key = app.packs.save("New app pack", "Fixture", {"DeckCraft": png_square(64, 0x40a0c0ff)})
    image = app.packs.all[key].icons["DeckCraft"]
    deck = system / "ai.bitest.deckcraft.desktop"
    copy = app.icons.apps / deck.name
    previous = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "appliedArt")}
    # As Apply icons leaves it: the pack applied, and the apps installed then noted.
    app.catalog.update(appliedPack=key, appliedArt=None)
    app.catalog.discover()
    app.icons.remember(app.catalog.entries)
    settle()
    try:
        deck.write_text("[Desktop Entry]\nType=Application\nName=DeckCraft\nExec=/usr/bin/true %F\nIcon=applications-graphics\n")
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        want = desktop_icon(deck.read_bytes(), app.icons.assets / (sha(image) + image.suffix.lower()))
        themed = wait(lambda: copy.is_file() and copy.read_bytes() == want and "is new." in app.status, 30)
        settle()
        status, shown = app.status, script(app.popup, "model.status")
        launcher = script(app.popup, "model.apps.filter(a => a.craft === 'DeckCraft').map(a => a.image)")
    finally:
        app.catalog.update(**previous)
        app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "DeckCraft"))
        deck.unlink(missing_ok=True)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        wait(lambda: False, 4)
        settle()
        app.packs.remove(app.packs.all[key])
        app.catalog.discover()
        app.status = ""
        app.render()
    expected = "DeckCraft is new. BetterIcon gave it your pack’s icon."
    ok = themed and status == expected and shown == status and launcher == [app.art(image)]
    check(ok, "an ArtCraft app installed while BetterIcon runs gets the applied pack at the check its desktop entry sets "
          "off, the Launcher shows it, and the status line names it" + ("" if ok else f"; {status!r}, {shown!r}"))
    reasons, real = [], app.reconcile_files

    def noted(reason, *rest):
        reasons.append(reason)
        return real(reason, *rest)
    with patch.object(app, "reconcile_files", noted):
        app.check_pack_updates()
        soon = list(reasons)
        app.last_check -= desktop.PACK_CHECK_INTERVAL
        app.check_pack_updates()
    settle()
    ok = "the periodic check" not in soon and "the periodic check" in reasons
    check(ok, "after half an hour without a check, the periodic pack check starts one, and not sooner" +
          ("" if ok else f"; reasons {reasons}"))


def new_app_shown(app, settle):
    """With the original icons in use a check has nothing to give a new app. The Launcher shows it all the same, and an app that is
    gone leaves it."""
    system = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications"
    deck = system / "ai.bitest.deckcraft.desktop"
    previous = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "appliedArt")}
    app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None)
    app.catalog.discover()
    app.icons.remember(app.catalog.entries)
    app.render()
    settle()

    def shown():
        return script(app.popup, "model.apps.filter((one) => one.craft === 'DeckCraft').length")
    status, copies = app.status, sorted(app.icons.apps.glob("*.desktop"))
    try:
        seen = [shown()]
        deck.write_text("[Desktop Entry]\nType=Application\nName=DeckCraft\nExec=/usr/bin/true %F\nIcon=applications-graphics\n")
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        came = wait(lambda: shown() == 1, 30)
        settle()
        seen += [shown(), app.status == status, sorted(app.icons.apps.glob("*.desktop")) == copies]
        deck.unlink()
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        went = wait(lambda: shown() == 0, 30)
        settle()
        looked = []

        def failing(*_):
            looked.append(True)
            raise OSError(errno.ESTALE, os.strerror(errno.ESTALE), "/mnt/bitest")
        with patch.object(desktop, "discover", failing):
            app.reconcile_files("a test", 0)
            failed = wait(lambda: bool(looked), 10)
            settle()
        failed = failed and app.status == status and shown() == 0
    finally:
        deck.unlink(missing_ok=True)
        app.catalog.update(**previous)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        wait(lambda: False, 4)
        settle()
        app.catalog.discover()
        app.render()
    ok = seen == [0, 1, True, True] and came and went and failed
    check(ok, "with the original icons in use an app that is installed is in the Launcher by itself, one that is removed leaves it, and nothing "
          "is written or said, also where the apps can't be looked for" + ("" if ok else f"; {seen}, {came}, {went}, {failed}, {app.status!r}"))


def backstop_check(app, settle):
    """The periodic check follows half an hour after the last check began, within a minute, also when that check fell
    between two pack checks, which come every half hour."""
    settle()
    reasons, real = [], app.reconcile_files

    def noted(reason, *rest):
        reasons.append(reason)
        return real(reason, *rest)
    with patch.object(app, "reconcile_files", noted):
        app.last_check = time.monotonic() - (desktop.PACK_CHECK_INTERVAL - 30)
        app.backstop()
        early = list(reasons)
        app.last_check = time.monotonic() - desktop.PACK_CHECK_INTERVAL - 1
        app.backstop()
    settle()
    source = GLib.MainContext.default().find_source_by_id(app.backstop_timer) if app.backstop_timer else None
    ok = ("the periodic check" not in early and reasons.count("the periodic check") == 1 and desktop.BACKSTOP <= 60 and
          source is not None and not source.is_destroyed())
    check(ok, "a periodic check follows within a minute of half an hour after the last check began, wherever that "
          "check fell between two pack checks, and not before half an hour" +
          ("" if ok else f"; early {early}, reasons {reasons}, every {desktop.BACKSTOP} s"))


def review_race(app, settle):
    """Apply icons and Restore app defaults while checks come due, through the app's own review and dialog: a package
    upgrade and an app install land while the review is open, Apply stops part way, and an app removed after a full
    Restore is installed again."""
    import catalog
    from catalog import entry_icon
    system = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications"
    user = app.icons.apps
    names = {"SoundCraft": "ai.bitest.racesound.desktop", "WordCraft": "ai.bitest.raceword.desktop",
             "TextureCraft": "ai.bitest.racetexture.desktop", "GridCraft": "ai.bitest.racegrid.desktop"}
    packs = {tag: app.packs.save(f"Race pack {tag}", "Fixture", {craft: png_square(64, color + (i << 8))
                                                                for i, craft in enumerate(names)})
             for tag, color in (("P", 0x2060a0ff), ("Q", 0xa06020ff))}
    images = {tag: {craft: app.icons.assets / (sha(path) + path.suffix.lower())
                    for craft, path in app.packs.all[key].icons.items()} for tag, key in packs.items()}
    previous = {key: app.catalog.prefs.get(key) for key in ("selected", "appliedPack", "appliedArt")}
    previous["restored"] = list(app.catalog.prefs.get("restored") or [])
    runs, real = [], app.projects.reconcile

    def counted(*args):
        runs.append(time.monotonic())
        return real(*args)

    def system_db():
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)

    def install(craft):
        path = system / names[craft]
        path.write_text(f"[Desktop Entry]\nType=Application\nName={craft}\nExec=/usr/bin/true %F\n"
                        "Icon=applications-graphics\n")
        system_db()
        return path

    def pack_of(craft):
        """Which pack's image BetterIcon's copy of the app's entry shows, or None without a copy."""
        copy = user / names[craft]
        if not copy.is_file():
            return None
        icon = Path(entry_icon(copy.read_bytes()) or "")
        return next((tag for tag, shown in images.items() if icon == shown.get(craft)), "other")

    def answer(during, hold=7):
        """Answer the next confirmation with OK hold seconds after it opened, having run during() then."""
        state = {}

        def poll():
            dialogs = [w for w in Gtk.Window.list_toplevels() if isinstance(w, Gtk.MessageDialog) and w.get_visible()]
            if not dialogs:
                return True
            if "opened" not in state:
                state["opened"], state["runs"] = time.monotonic(), len(runs)
                during()
            if time.monotonic() - state["opened"] < hold:
                return True
            state["during"] = len(runs) - state["runs"]
            dialogs[0].response(Gtk.ResponseType.OK)
            return False
        GLib.timeout_add(100, poll)
        return state

    def review(restore, confirm=None):
        """The review as the page sets it off, with an error on the status line as Popup.message shows it."""
        try:
            if confirm is None:
                app.action("review", {"restore": restore})
            else:
                with patch.object(app, "confirm", confirm):
                    app.action("review", {"restore": restore})
        except Exception as exc:  # noqa: BLE001 - the code before this round let them through
            app.error(exc)
            return repr(exc)
        return None
    yes = lambda *_: True  # noqa: E731
    first, second, third, fourth = {}, {}, {}, {}
    try:
        with patch.object(app.projects, "reconcile", counted):
            install("SoundCraft")
            word = install("WordCraft")
            settle()
            app.catalog.update(selected=packs["P"])
            review(False, yes)
            settle()
            applied = pack_of("SoundCraft") == pack_of("WordCraft") == "P"
            # Apply pack Q while WordCraft's package upgrade lands with the review open.
            app.catalog.update(selected=packs["Q"])
            upgraded = word.read_text().replace("Exec=/usr/bin/true %F", "Exec=/usr/bin/env true --upgraded %F")
            state = answer(lambda: (word.write_text(upgraded), system_db()))
            raised = review(False)
            closed, prefs = len(runs), Catalog().prefs
            first = dict(applied=applied, raised=raised, during=state.get("during"), status=app.status,
                         sound=pack_of("SoundCraft"), word=pack_of("WordCraft"),
                         took_in=b"--upgraded" in (user / names["WordCraft"]).read_bytes(),
                         pack=prefs.get("appliedPack") == packs["Q"])
            settle()
            first["after"] = len(runs) > closed
            # From both entries on pack Q, Apply pack P stops at WordCraft's entry, which cannot be written.
            review(False, yes)
            settle()
            app.catalog.update(selected=packs["P"])
            real_atomic = catalog.atomic

            def refuse(path, data, mode=0o600):
                if Path(path).name == names["WordCraft"]:
                    raise PermissionError(errno.EACCES, os.strerror(errno.EACCES), str(path))
                return real_atomic(path, data, mode)
            with patch("catalog.atomic", refuse):
                raised = review(False, yes)
            prefs = Catalog().prefs
            second = dict(raised=raised, status=app.status, sound=pack_of("SoundCraft"), word=pack_of("WordCraft"),
                          pack=prefs.get("appliedPack") == packs["P"],
                          art=sorted((prefs.get("appliedArt") or {}).values()) ==
                          sorted(str(path) for path in app.packs.all[packs["P"]].icons.values()))
            settle()
            review(False, yes)
            settle()
            # Restore app defaults while GridCraft is installed with the review open.
            install("TextureCraft")
            settle()
            review(False, yes)
            settle()
            three = all(pack_of(craft) == "P" for craft in ("SoundCraft", "WordCraft", "TextureCraft"))
            state = answer(lambda: install("GridCraft"))
            raised = review(True)
            prefs = Catalog().prefs
            third = dict(three=three, raised=raised, during=state.get("during"), grid=pack_of("GridCraft"),
                         records=sorted(json.loads(app.icons.file.read_text())), pack=prefs.get("appliedPack"),
                         restored=prefs.get("restored"))
            settle()
            third["later"] = pack_of("GridCraft")
            # TextureCraft is removed, pack P is applied again, and TextureCraft is installed again.
            (system / names["TextureCraft"]).unlink()
            system_db()
            settle()
            review(False, yes)
            settle()
            install("TextureCraft")
            themed = wait(lambda: pack_of("TextureCraft") == "P", 30)
            settle()
            fourth = dict(themed=themed, status=app.status)
    finally:
        try:
            with patch.object(app, "confirm", yes):
                app.review(True, None)
        except Exception as exc:  # noqa: BLE001 - what is left is reported below
            print("The review checks' last Restore raised", repr(exc), flush=True)
        for name in names.values():
            (system / name).unlink(missing_ok=True)
        system_db()
        settle()
        app.catalog.update(**previous)
        for key in packs.values():
            app.packs.remove(app.packs.all[key])
        app.catalog.discover()
        app.status = ""
        app.render()
    ok = (first.get("applied") and first.get("raised") is None and first.get("during") == 0 and
          first.get("status") == "2 apps have Race pack Q’s icons." and first.get("sound") == first.get("word") == "Q" and
          first.get("took_in") and first.get("pack") and first.get("after"))
    check(ok, "a check that comes due while the Apply icons review is open waits until the review closes: Apply writes "
          "every reviewed entry, takes in an update made meanwhile, and the Launcher shows the applied pack" +
          ("" if ok else f"; {first}"))
    ok = (second.get("raised") is None and str(second.get("status")).startswith(os.strerror(errno.EACCES)) and
          second.get("sound") == "P" and second.get("word") == "Q" and second.get("pack") and second.get("art"))
    check(ok, "when Apply stops part way, the preferences follow the entries it wrote, so the Launcher shows the pack it "
          "applied, and the status line names the error" + ("" if ok else f"; {second}"))
    ok = (third.get("three") and third.get("raised") is None and third.get("during") == 0 and third.get("grid") is None
          and third.get("records") == [] and third.get("pack") == DEFAULT_ID and third.get("restored") == [] and
          third.get("later") is None)
    check(ok, "an ArtCraft app installed while the Restore review is open keeps its own icon after Restore, and a full "
          "Restore counts no entry as restored on its own" + ("" if ok else f"; {third}"))
    ok = fourth.get("themed") and str(fourth.get("status")).startswith("TextureCraft is new. BetterIcon gave it your pack’s icon.")
    check(ok, "after a full Restore, an app removed and installed again after the next Apply icons gets the applied "
          "pack" + ("" if ok else f"; {fourth}"))
    left = json.loads(app.icons.file.read_text()) if app.icons.file.is_file() else {}
    if left:
        raise AssertionError(f"the review checks left {left}")


def late_folder(app, settle):
    """An applications folder that appears while BetterIcon runs, as the first Flatpak app installed for the user makes
    one, sets off a check, which gives the ArtCraft app whose entry came with it the applied pack."""
    from catalog import desktop_icon
    late = Path(os.environ["XDG_DATA_DIRS"].split(":")[1]) / "applications"
    if late.exists():
        raise AssertionError(f"{late} is there before the check")
    key = app.packs.save("Late folder pack", "Fixture", {"LightCraft": png_square(64, 0x50b0a0ff)})
    image = app.packs.all[key].icons["LightCraft"]
    previous = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "appliedArt")}
    app.catalog.update(appliedPack=key, appliedArt=None)
    app.catalog.discover()
    app.icons.remember(app.catalog.entries)
    settle()
    light = late / "ai.bitest.lightcraft.desktop"
    copy = app.icons.apps / light.name
    themed, status = False, None
    try:
        late.mkdir()
        light.write_text("[Desktop Entry]\nType=Application\nName=LightCraft\nExec=/usr/bin/true %F\n"
                         "Icon=applications-graphics\n")
        subprocess.run(["update-desktop-database", "-q", str(late)], check=True)
        want = desktop_icon(light.read_bytes(), app.icons.assets / (sha(image) + image.suffix.lower()))
        themed = wait(lambda: copy.is_file() and copy.read_bytes() == want and "is new." in app.status, 30)
        settle()
        status = app.status
    finally:
        app.catalog.update(**previous)
        app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "LightCraft"))
        shutil.rmtree(late, ignore_errors=True)
        wait(lambda: False, 5)
        settle()
        app.packs.remove(app.packs.all[key])
        app.catalog.discover()
        app.status = ""
        app.render()
    ok = themed and status == "LightCraft is new. BetterIcon gave it your pack’s icon." and not copy.exists()
    check(ok, "an applications folder that appears while BetterIcon runs sets off a check, which gives the ArtCraft app "
          "whose entry came with it the applied pack" + ("" if ok else f"; themed {themed}, {status!r}"))


def launcher_route(app, settle):
    """The ArtCraft Launcher installs an app as an AppImage while a pack is applied: its entry appears in the user's
    applications folder and is themed there in place."""
    from catalog import desktop_icon
    key = app.packs.save("Launcher route pack", "Fixture", {"FigCraft": png_square(64, 0x60c040ff)})
    image = app.packs.all[key].icons["FigCraft"]
    previous = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "appliedArt")}
    app.catalog.update(appliedPack=key, appliedArt=None)
    app.catalog.discover()
    app.icons.remember(app.catalog.entries)
    images = home / "Applications"
    images.mkdir(exist_ok=True)
    appimage = images / "figcraft-0.3.0-linux-x86_64.AppImage"
    appimage.write_text("#!/bin/sh\nexit 0\n")
    appimage.chmod(0o755)
    fig = app.icons.apps / "ai.storyteller.figcraft.desktop"
    written = (f"[Desktop Entry]\nType=Application\nName=FigCraft\nExec={appimage} %F\nIcon=ai.storyteller.figcraft\n"
               "Terminal=false\nCategories=Graphics;\nX-ArtCraft-Launcher=true\n").encode()
    want = desktop_icon(written, app.icons.assets / (sha(image) + image.suffix.lower()))
    settle()
    runs, real = [], app.projects.reconcile

    def counted(*args):
        runs.append(args)
        return real(*args)
    themed, status, checks, exact = False, None, None, False
    try:
        with patch.object(app.projects, "reconcile", counted):
            fig.write_bytes(written)
            themed = wait(lambda: fig.is_file() and fig.read_bytes() == want and "is new." in app.status, 30)
            # BetterIcon's own write in place sets off no check of its own.
            wait(lambda: False, 5)
            settle()
        status, checks = app.status, len(runs)
        app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "FigCraft"))
        exact = fig.read_bytes() == written
    finally:
        app.catalog.update(**previous)
        fig.unlink(missing_ok=True)
        appimage.unlink(missing_ok=True)
        if not any(images.iterdir()):
            images.rmdir()
        wait(lambda: False, 4)
        settle()
        app.packs.remove(app.packs.all[key])
        app.catalog.discover()
        app.status = ""
        app.render()
    ok = themed and status == "FigCraft is new. BetterIcon gave it your pack’s icon." and checks == 1 and exact
    check(ok, "an app the ArtCraft Launcher installs as an AppImage gets the applied pack in place at the check its entry "
          "sets off, BetterIcon's own write sets off no other check, and Restore gives back the Launcher's entry exactly" +
          ("" if ok else f"; themed {themed}, {status!r}, checks {checks}, exact {exact}"))


def developer_builds_check(app, settle):
    """Developer builds in the Launcher. The folder that stands in for ArtCraft Launcher's is made here, in the private
    home, with small programs that write down how they were started."""
    import catalog as catalog_module
    from catalog import (DevBuild, developer_builds, developer_packages, developer_root, developer_stamp, launch_entries,
                         with_developer_builds)
    pop = app.popup
    root = developer_root()
    check(root == Path(os.environ["XDG_DATA_HOME"]) / "artcraft-launcher/pre-release/v1" and root.is_relative_to(home) and
          not root.exists() and developer_builds(root) == [] and developer_stamp(root) == "" and not app.dev_builds,
          "without ArtCraft Launcher's list there are no developer builds, and the folder looked in is the private home's")
    photo_v, fig_v = "0.23.1-nightly.20261129.46221376645.1.ge0b1d8ff5fe9", "0.19.0-nightly.20261130.1.1.gd73600f01fb1"
    probe = ('#!/bin/sh\n{ pwd; printf \'%s\\n\' "${WEBKIT_DISABLE_DMABUF_RENDERER-unset}"; for a in "$@"; do printf \'%s\\n\' "$a"; done; } '
             '> "$(dirname "$0")/started.$$.tmp"\nmv "$(dirname "$0")/started.$$.tmp" "$(dirname "$0")/started.$$"\n')

    def program(base, key, name=None, mode=0o755):
        path = base / "apps" / key / (name or key)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(probe)
        path.chmod(mode)
        return path

    def record(version, kind, path):
        return dict(version=version, kind=kind, path=str(path), installed_at=1796046094, files=[str(path)], needs_root=False)

    def listed(records):
        root.mkdir(parents=True, exist_ok=True)
        (root / "installed.json").write_text(json.dumps(dict(apps=records)))
    photo, fig = program(root, "photocraft"), program(root, "figcraft", "figcraft-nightly.AppImage")
    stencil = program(root, "spindlecraft")
    badge = root / "apps/photocraft/photocraft-nightly.png"
    badge.write_bytes(png_square(64, 0x203860ff))
    for key in ("wordcraft", "pdfcraft", "mailcraft", "anicraft", "cadcraft", "materialcraft"):
        program(root, key)
    program(root, "lightcraft", mode=0o644)
    (root / "apps/deckcraft").mkdir(parents=True)
    (root / "apps/deckcraft/deckcraft").symlink_to(photo)
    elsewhere = program(home / "dev-elsewhere", "pdfcraft")
    # What stands in for /usr/bin, where a system package puts its program, and for the flatpak command.
    system = home / "dev-system-bin"
    system.mkdir()

    def tool(name, mode=0o755):
        path = system / name
        path.write_text(probe)
        path.chmod(mode)
        return path

    def receipt_of(folder):
        """What the one program started in a folder wrote down, taken away again."""
        if not wait(lambda: len(list(folder.glob("started.[0-9]*"))) == 1 and not list(folder.glob("*.tmp")), 15):
            return None
        found = next(folder.glob("started.[0-9]*"))
        lines = found.read_text().splitlines()
        found.unlink()
        return lines
    grid, flatpak = tool("gridcraft-nightly"), tool("flatpak")
    other = home / "dev-other-root"
    # Another path to the launcher's folder, through a link.
    alias = home / "dev-alias"
    alias.symlink_to(root, target_is_directory=True)
    linked_list = home / "dev-linked-list"
    good = {"photocraft": record(photo_v, "TarGz", photo), "figcraft": record(fig_v, "AppImage", fig),
            "spindlecraft": record("0.1.0-nightly", "TarGz", stencil)}
    refused = {"wordcraft": record("0.19.1", "TarGz", root / "apps/wordcraft/wordcraft"),
               "gridcraft": dict(record(photo_v, "Deb", grid), files=[], needs_root=True),
               "vectorcraft": dict(record(photo_v, "Flatpak", "ai.storyteller.vectorcraft.nightly"), files=[]),
               "pdfcraft": record(photo_v, "TarGz", elsewhere),
               "mailcraft": record(photo_v, "TarGz", str(root / "apps") + "/../apps/mailcraft/mailcraft"),
               "anicraft": record("0.3.0-nightly\n", "TarGz", root / "apps/anicraft/anicraft"),
               "soundcraft": record(photo_v, "TarGz", root / "apps/soundcraft/soundcraft"),
               "lightcraft": record(photo_v, "TarGz", root / "apps/lightcraft/lightcraft"),
               "deckcraft": record(photo_v, "TarGz", root / "apps/deckcraft/deckcraft"),
               "cadcraft": record(photo_v, "TarGz", alias / "apps/cadcraft/cadcraft"),
               "materialcraft": dict(record(photo_v, "TarGz", root / "apps/materialcraft/materialcraft"), needs_root=True),
               "texturecraft": dict(version=7, kind=["TarGz"], path=None),
               "../photocraft": record(photo_v, "TarGz", photo), "PhotoCraft": record(photo_v, "TarGz", photo),
               "photocraft\n": record(photo_v, "TarGz", photo), "effectcraft": "0.26.0-nightly"}
    nightly = app.icons.apps / "ai.storyteller.vectorcraft.nightly.desktop"
    previous = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "appliedArt", "devTag", "devBuilds", "restored")}
    key = None
    stand_in = patch.object(catalog_module, "SYSTEM_PROGRAMS", system)
    path_before = os.environ["PATH"]
    try:
        listed({**good, **refused})
        found = developer_builds(root)
        profile = "--launch-profile nightly-v1 --profile-root {} --".split()
        check([b.id for b in found] == ["dev:figcraft", "dev:photocraft", "dev:spindlecraft"] and
              all(isinstance(b, DevBuild) and b.dev for b in found) and
              [b.program for b in found] == [fig, photo, stencil] and [b.version for b in found] == [fig_v, photo_v, "0.1.0-nightly"],
              "the developer builds are the nightly versions ArtCraft Launcher unpacked, each the program in its own folder" +
              f"; found {[(b.id, str(b.program)) for b in found]}")
        check(len(found) == 3, "a stable version, a package with its own menu entry, a program outside its own folder or "
              "recorded by a roundabout path or through a link, a link, a missing program, one that cannot be run, a copy "
              "marked as installed for the whole computer, a record of the wrong shape, an unsafe id and a version that "
              "ends in a line break are not developer builds")
        check([(b.name, b.craft) for b in found] == [("FigCraft Nightly", "FigCraft"), ("PhotoCraft Nightly", "PhotoCraft"),
                                                    ("spindlecraft Nightly", "")] and
              found[1].badge == badge and found[0].badge is None,
              "a developer build is named after its app, or after its id when BetterIcon has no artwork for the app, and "
              "takes the picture beside its program")
        check(found[1].arguments == [part.format(root / "profiles/photocraft") for part in profile] and
              found[0].arguments == [part.format(root / "profiles/figcraft") for part in profile] and
              [b.started for b in found] == [str(fig), str(photo), str(stencil)],
              "a developer build is started by the name the launcher recorded, with the launcher's own profile for it")
        # The home folder reached through a link: the launcher records where the program really is.
        linked = {b.id: b for b in developer_builds(alias)}
        photo_linked = linked.get("dev:photocraft")
        check({"dev:figcraft", "dev:photocraft", "dev:spindlecraft"} <= set(linked) and
              photo_linked.program == alias / "apps/photocraft/photocraft" and photo_linked.started == str(photo) and
              photo_linked.arguments == [part.format(root / "profiles/photocraft") for part in profile],
              "when the launcher's folder is reached through a link the same builds are found, each started by where the "
              f"launcher recorded it, with the profile beside that; found {sorted(linked)}")
        from types import SimpleNamespace as Tile
        order = [tile.name for tile in with_developer_builds(
            [Tile(name="ArtCraft Launcher", craft="ArtCraftLauncher"), Tile(name="AniCraft", craft="AniCraft"),
             Tile(name="CADCraft", craft="CADCraft")],
            [Tile(name="CADCraft Nightly", craft="CADCraft"), Tile(name="ArtCraft Launcher Nightly", craft="ArtCraftLauncher"),
             Tile(name="AniCraft Nightly", craft="AniCraft")])]
        check(order == ["ArtCraft Launcher", "ArtCraft Launcher Nightly", "AniCraft", "AniCraft Nightly", "CADCraft",
                        "CADCraft Nightly"],
              f"a developer build of ArtCraft Launcher stays with it at the head, and the others fall by name; order {order}")
        # The builds the launcher installed as packages: it starts those by their program, or with flatpak.
        there = Path(os.path.realpath(root))
        grid_entry, vector_entry = "ai.storyteller.gridcraft.nightly.desktop", "ai.storyteller.vectorcraft.nightly.desktop"
        packages = developer_packages(root, programs=system, find=lambda name: str(flatpak))
        grid_pkg, vector_pkg = packages.get(grid_entry), packages.get(vector_entry)
        check(sorted(packages) == [grid_entry, vector_entry] and
              grid_pkg.command == [str(grid)] + [part.format(there / "profiles/gridcraft") for part in profile] and
              grid_pkg.cwd == system and not grid_pkg.sandboxed and
              vector_pkg.command == [str(flatpak), "run", "--user", f"--filesystem={there / 'profiles/vectorcraft'}",
                                     "ai.storyteller.vectorcraft.nightly"] +
              [part.format(there / "profiles/vectorcraft") for part in profile] and
              vector_pkg.cwd is None and vector_pkg.sandboxed and vector_pkg.profile == there / "profiles/vectorcraft",
              "a developer build that is a system package or a Flatpak is one by its menu entry's name, started as ArtCraft "
              f"Launcher starts it: its program, or flatpak, with the launcher's profile for it; found {sorted(packages)}")
        tool("wordcraft-nightly")
        tool("anicraft-nightly", 0o644)
        tool("soundcraft-nightly")
        other.mkdir()
        (other / "installed.json").write_text(json.dumps(dict(apps={
            "craft-anything": dict(record(photo_v, "Flatpak", "ai.storyteller.craft_anything.nightly"), files=[]),
            "wordcraft": dict(record(photo_v, "Deb", system / "wordcraft-nightly"), files=[]),
            "pdfcraft": dict(record(photo_v, "Deb", "/usr/bin/pdfcraft-nightly"), files=[], needs_root=True),
            "mailcraft": dict(record(photo_v, "Rpm", system / "mailcraft-nightly"), files=[], needs_root=True),
            "anicraft": dict(record(photo_v, "ArchPkg", system / "anicraft-nightly"), files=[], needs_root=True),
            "soundcraft": dict(record("0.19.1", "Deb", system / "soundcraft-nightly"), files=[], needs_root=True),
            "lightcraft": dict(record(photo_v, "Flatpak", "ai.storyteller.photocraft.nightly"), files=[]),
            "deckcraft": dict(record(photo_v, "Flatpak", "ai.storyteller.deckcraft.nightly"), files=[], needs_root=True),
            "figcraft": record(fig_v, "AppImage", other / "apps/figcraft/figcraft-nightly.AppImage")})))
        others = developer_packages(other, programs=system, find=lambda name: str(flatpak))
        anything = others.get("ai.storyteller.craft_anything.nightly.desktop")
        check(list(others) == ["ai.storyteller.craft_anything.nightly.desktop"] and anything.id == "craft-anything" and
              anything.profile == Path(os.path.realpath(other)) / "profiles/craft-anything" and
              developer_packages(other, programs=system, find=lambda name: None) == {} and
              developer_packages(home / "dev-none", programs=system) == {},
              "a Flatpak's ID spells the app's hyphen as an underscore; a package the launcher did not record as its own, "
              "another program, a missing one, one that cannot be run, a stable version, another app's Flatpak, an unpacked "
              f"build, and a Flatpak without the flatpak command are not such packages; found {sorted(others)}")
        linked_list.mkdir()
        (linked_list / "installed.json").symlink_to(root / "installed.json")
        with patch.object(catalog_module, "DEV_LIST_LIMIT", 64):
            oversize = developer_builds(root)
        check(developer_builds(linked_list) == [] and developer_packages(linked_list, programs=system) == {} and
              oversize == [] and len(developer_builds(root)) == 3,
              "a list that is a link to another file, or larger than a list of developer builds can be, means none")
        stamp = developer_stamp(root)
        (root / "installed.json").write_text('{"apps":{"photocraft":')
        damaged = developer_builds(root)
        (root / "installed.json").write_text("[1,2,3]")
        check(damaged == [] and developer_builds(root) == [] and stamp and developer_stamp(root) != stamp,
              "a damaged list, or one that is not the launcher's, means no developer builds, and a changed list has another stamp")
        listed({**good, **refused})
        # From here the app looks in the stand-ins for /usr/bin and for the flatpak command.
        stand_in.start()
        os.environ["PATH"] = str(system) + os.pathsep + path_before
        # A nightly package of the system's brings its own menu entry.
        nightly.write_text("[Desktop Entry]\nType=Application\nName=VectorCraft Nightly\nExec=/usr/bin/touch " +
                           str(home / "launched-nightly") + "\nIcon=applications-graphics\n")
        key = app.packs.save("Developer build pack", "Fixture", {"PhotoCraft": png_square(64, 0xc04060ff)})
        app.catalog.update(appliedPack=key, appliedArt=None, devTag=None, devBuilds=None, restored=[])
        settle()
        pop.hide()
        pop.open()
        check(wait(lambda: pop.win.get_visible() and script(pop, "typeof model !== 'undefined' && !!model") and
                   len(app.dev_builds) == 3, 30) and nightly.name in app.catalog.entries,
              "opening the window reads the developer builds ArtCraft Launcher has now, and looks again for the menu "
              "entries of the ones that are packages")
        app.refresh()
        entries = launch_entries(list(app.catalog.entries.values()))
        merged = [e.name for e in with_developer_builds(entries, app.dev_builds)]
        tiles = script(pop, "JSON.stringify(model.apps.map(a => [a.name, Boolean(a.dev), a.id, a.image, a.hint]))")
        tiles = json.loads(tiles) if isinstance(tiles, str) else tiles
        names = [t[0] for t in tiles]
        flagged = [t[0] for t in tiles if t[1]]
        check(names == merged and names == sorted(names, key=lambda n: (not n.startswith("ArtCraft Launcher"), n.casefold())) and
              flagged == ["FigCraft Nightly", "PhotoCraft Nightly", "spindlecraft Nightly", "VectorCraft Nightly"] and
              app.catalog.entries[nightly.name].dev and app.catalog.entries[nightly.name].craft == "VectorCraft",
              "the Launcher shows the developer builds among the installed apps by name, and a nightly package's own menu "
              f"entry is one of them; tiles {names}, marked {flagged}")
        by_name = {t[0]: t for t in tiles}
        check(by_name["PhotoCraft Nightly"][3] == by_name["PhotoCraft"][3] and
              by_name["PhotoCraft Nightly"][4] == "PhotoCraft Nightly\nDeveloper build " + photo_v and
              by_name["FigCraft Nightly"][3] != by_name["PhotoCraft"][3],
              "a developer build shows the applied pack's artwork for its app, and its tile names its nightly version")
        check(script(pop, """(() => {
            const tiles = [...el('apps').children];
            const dev = tiles.filter(t => t.classList.contains('dev'));
            const inside = dev.every(t => { const p = t.querySelector('.devTag').getBoundingClientRect(),
                i = t.querySelector('img').getBoundingClientRect();
                return p.width > 0 && p.left >= i.left && p.top >= i.top + i.height / 2 - 1 && p.right <= i.right && p.bottom <= i.bottom &&
                    p.right > i.left + i.width / 2 && getComputedStyle(t.querySelector('.devTag')).borderTopLeftRadius !== '0px'; });
            return dev.length === 4 && inside && !document.body.classList.contains('noDevTag') &&
                tiles.filter(t => !t.classList.contains('dev')).every(t => !t.querySelector('.devTag')) &&
                dev.every(t => t.querySelector('.devTag').textContent === 'dev'); })()"""),
              "only a developer build's tile has the pill, in its icon's lower right corner, and it is on until turned off")
        capture = os.environ.get("BETTERICON_TEST_CAPTURE")
        if capture:
            w, h = pop.win.get_size()
            wait(lambda: False, .5)
            Gdk.pixbuf_get_from_window(pop.win.get_window(), 0, 0, w, h).savev(str(Path(capture).with_name("developer-builds.png")), "png", [], [])
        script(pop, """(() => { const t = [...el('apps').children].find(t => t.getAttribute('aria-label') === 'PhotoCraft Nightly');
            t.dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true, clientX: 5, clientY: 5})); return true; })()""")
        offers = script(pop, "!el('menu').hidden && selected.apps === 'dev:photocraft' && "
                             "[...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())")
        check(offers == ["Hide from Launcher"],
              f"a developer build's menu offers to hide it, and nothing else: it has no entry to change; {offers}")
        script(pop, "el('menu').hidden = true; true")
        app.menu(app.tray, 3, Gtk.get_current_event_time())
        labels = [i.get_label() for i in app.tray_menu.get_children() if not isinstance(i, Gtk.SeparatorMenuItem)]
        app.tray_menu.popdown()
        offered = script(pop, """!el('devBuildsRow').hidden && el('devBuilds').checked && el('devTag').checked &&
            !el('devTag').disabled && el('devBuilds').getAttribute('role') === 'switch' && el('devTag').getAttribute('role') === 'switch' &&
            el('devBuildsHint').textContent.length > 0 && el('devTagHint').textContent.length > 0""")
        check(offered and not any("developer" in text for text in labels),
              "with a developer build installed the Settings page offers the dev tag switch, on, and the tray menu has no "
              f"developer build item: {labels}")
        script(pop, "el('devTag').click(); true")
        check(wait(lambda: script(pop, "document.body.classList.contains('noDevTag') && !el('devTag').checked && "
                                       "[...document.querySelectorAll('.devTag')].every(p => getComputedStyle(p).display === 'none')")) and
              Catalog().prefs.get("devTag") is False and app.status == "Developer builds show no dev tag.",
              "turning the dev tag off on the Settings page hides the pill and is saved")
        script(pop, "el('devTag').click(); true")
        check(wait(lambda: script(pop, "!document.body.classList.contains('noDevTag') && el('devTag').checked")) and
              Catalog().prefs.get("devTag") is True and app.status == "Developer builds show the dev tag.",
              "the switch shows the choice, and turning it on again brings the pill back")
        # Developer builds can leave the Launcher altogether.
        check(script(pop, """el('devBuilds').checked && !el('devTag').disabled &&
                  Boolean(el('devBuildsRow').compareDocumentPosition(el('devTagRow')) & Node.DOCUMENT_POSITION_FOLLOWING)"""),
              "the Settings page also offers to show developer builds in the Launcher, on, above the dev tag")
        script(pop, "el('devBuilds').click(); true")
        hidden_names = None

        def all_hidden():
            nonlocal hidden_names
            hidden_names = script(pop, "model.apps.map(a => a.name).join('|')")
            return script(pop, "model.apps.every(a => !a.dev)")
        check(wait(all_hidden) and hidden_names == "|".join(name for name in names if name not in flagged) and
              Catalog().prefs.get("devBuilds") is False and app.status == "Developer builds are hidden from the Launcher." and
              len(app.dev_builds) == 3,
              "turning it off takes every developer build out of the Launcher, the unpacked ones and the nightly package's "
              f"menu entry, and is saved; left {hidden_names}")
        unshown = script(pop, "!el('devBuilds').checked && el('devTag').disabled && !el('devBuildsRow').hidden")
        script(pop, "el('devBuilds').click(); true")
        check(unshown and wait(lambda: script(pop, "model.apps.map(a => a.name).join('|')") == "|".join(names)) and
              Catalog().prefs.get("devBuilds") is True and app.status == "Developer builds are shown in the Launcher.",
              "while they are hidden the switch shows that and the dev tag cannot be chosen, and turning it on again brings "
              "the developer builds back where they were")
        before = sorted(str(p) for p in root.rglob("*"))
        script(pop, "send('launch', {id: 'dev:photocraft'}); true")
        check(wait(lambda: len(list(photo.parent.glob("started.[0-9]*"))) == 1 and
                   not list(photo.parent.glob("*.tmp")) and not pop.win.get_visible(), 15),
              "opening a developer build starts its program and hides the window")
        receipt = next(photo.parent.glob("started.[0-9]*"))
        lines = receipt.read_text().splitlines()
        check(lines == [str(photo.parent), desktop._DESKTOP_ENV["WEBKIT_DISABLE_DMABUF_RENDERER"] or "unset", "--launch-profile",
                        "nightly-v1", "--profile-root", str(root / "profiles/photocraft"), "--"],
              "the program starts in its own folder with the launcher's profile for it, and without the launcher's own "
              f"rendering settings; got {lines}")
        receipt.unlink()
        check(sorted(str(p) for p in root.rglob("*")) == before and not (home / "launched-nightly").exists(),
              "BetterIcon writes nothing in the launcher's folder: the app makes its own profile")
        # A Flatpak has a menu entry, and the launcher starts it its own way: so does its tile.
        vector_profile = there / "profiles/vectorcraft"
        pop.open()
        wait(lambda: pop.win.get_visible())
        check(set(app.dev_packages) == {grid_entry, vector_entry} and not vector_profile.exists(),
              "the app knows the developer builds that are packages by their menu entries")
        script(pop, f"send('launch', {{id: {json.dumps(nightly.name)}}}); true")
        lines = receipt_of(system)
        check(lines is not None and lines[2:] == ["run", "--user", f"--filesystem={vector_profile}",
                                                  "ai.storyteller.vectorcraft.nightly", "--launch-profile", "nightly-v1",
                                                  "--profile-root", str(vector_profile), "--"] and
              wait(lambda: not pop.win.get_visible()) and not (home / "launched-nightly").exists(),
              "opening a developer build that is a Flatpak starts it with flatpak and the launcher's profile for it, not "
              f"by its menu entry; got {lines}")
        check(vector_profile.is_dir() and stat.S_IMODE(vector_profile.stat().st_mode) == 0o700 and
              stat.S_IMODE(vector_profile.parent.stat().st_mode) == 0o700 and
              sorted(str(p) for p in root.rglob("*")) == sorted(before + [str(root / "profiles"), str(root / "profiles/vectorcraft")]),
              "for a Flatpak BetterIcon makes the profile's folder as the launcher does, for the account alone, and "
              "nothing else")
        # A system package is started by its program, from the program's folder, and makes its own profile.
        app.launch_dev_package(app.dev_packages[grid_entry], "GridCraft Nightly")
        lines = receipt_of(system)
        check(lines == [str(system), desktop._DESKTOP_ENV["WEBKIT_DISABLE_DMABUF_RENDERER"] or "unset", "--launch-profile",
                        "nightly-v1", "--profile-root", str(there / "profiles/gridcraft"), "--"] and
              not (there / "profiles/gridcraft").exists(),
              f"a developer build that is a system package starts by its program with the launcher's profile for it; got {lines}")
        shutil.rmtree(vector_profile.parent)
        # The applied pack is taken off: a developer build shows the picture it carries.
        app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None)
        app.render()
        own = script(pop, "model.apps.find(a => a.id === 'dev:photocraft').image")
        check(pop.assets.get(own.rsplit("/", 1)[-1]) == badge, "with the original icons a developer build shows its own picture")
        # The pack is applied again, and every entry of the stable app is given its own icon back.
        stable = [e.id for e in app.catalog.entries.values() if e.craft == "PhotoCraft" and not e.dev]
        app.catalog.update(appliedPack=key, appliedArt=None, restored=stable)
        app.render()
        kept = script(pop, "model.apps.find(a => a.id === 'dev:photocraft').image")
        app.catalog.update(restored=[])
        app.render()
        themed = script(pop, "model.apps.find(a => a.id === 'dev:photocraft').image")
        check(bool(stable) and pop.assets.get(kept.rsplit("/", 1)[-1]) == badge and
              pop.assets.get(themed.rsplit("/", 1)[-1]) != badge,
              "while the stable app is back at its own icon a developer build shows its own picture too, and the pack's "
              "artwork again afterwards")
        app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None)
        app.render()
        # A build whose program is gone since the list was read, and one that stops at once with an error.
        told = []
        teller = patch.object(app, "tell", lambda title, details: told.append((title, details)))
        teller.start()
        try:
            fig.unlink()
            pop.open()
            wait(lambda: pop.win.get_visible())
            script(pop, "askLauncher('launch', {id: 'dev:figcraft'}); true")
            check(wait(lambda: script(pop, "el('filter').textContent.startsWith(\"Couldn't open FigCraft Nightly: \")")) and not told and
                  pop.win.get_visible() and wait(lambda: script(pop, "model.apps.every(a => a.id !== 'dev:figcraft')")) and
                  [b.id for b in app.dev_builds] == ["dev:photocraft", "dev:spindlecraft"],
                  "a developer build whose program is gone is told of once, at the Launcher's foot. It leaves the Launcher, and the window "
                  f"stays open; told {told}, status {app.status!r}")
            status = app.status
            failing = tool("failing-nightly")
            failing.write_text("#!/bin/sh\nexit 3\n")
            app.start_program([str(failing)], system, "Failing Nightly")
            check(wait(lambda: len(told) == 1, 15) and told[0][0] == "Failing Nightly did not stay open" and app.status == status,
                  f"a developer build that stops at once with an error is reported once, as ArtCraft Launcher reports it; told {told}")
            app.start_program([str(grid)], system, "GridCraft Nightly")
            quiet = receipt_of(system) is not None
            wait(lambda: False, 1.5)
            check(quiet and len(told) == 1,
                  "one that stops without an error is not: it may have handed over to a copy that is already open")
        finally:
            teller.stop()
        # ArtCraft Launcher removes one while BetterIcon runs, then the last ones.
        listed({name: good[name] for name in ("photocraft", "spindlecraft")})
        pop.open()
        check(wait(lambda: pop.win.get_visible() and
                   script(pop, "model.apps.filter(a => a.dev).map(a => a.name).join()") == "PhotoCraft Nightly,spindlecraft Nightly,VectorCraft Nightly", 15),
              "opening the window shows the developer builds the launcher has now")
        # The launcher's list no longer has the Flatpak: its menu entry is all that is left to start it by.
        script(pop, f"send('launch', {{id: {json.dumps(nightly.name)}}}); true")
        check(not app.dev_packages and wait(lambda: (home / "launched-nightly").exists() and not pop.win.get_visible(), 15) and
              not list(system.glob("started.*")),
              "a nightly package the launcher's list does not have is started by its menu entry")
        listed({})
        nightly.unlink()
        app.catalog.discover()
        app.menu(app.tray, 3, Gtk.get_current_event_time())
        app.tray_menu.popdown()
        check(not app.dev_builds and
              wait(lambda: script(pop, "model.apps.every(a => !a.dev) && !model.settings.devBuilds && el('devBuildsRow').hidden")) and
              Catalog().prefs.get("devTag") is True,
              "opening the tray menu does too: with no developer build left the Settings page no longer offers the two "
              "developer build switches, and the saved choice stays")
    finally:
        pop.hide()
        nightly.unlink(missing_ok=True)
        alias.unlink(missing_ok=True)
        try:
            stand_in.stop()
        except RuntimeError:
            pass
        os.environ["PATH"] = path_before
        shutil.rmtree(root.parents[1], ignore_errors=True)
        shutil.rmtree(home / "dev-elsewhere", ignore_errors=True)
        shutil.rmtree(system, ignore_errors=True)
        shutil.rmtree(other, ignore_errors=True)
        shutil.rmtree(linked_list, ignore_errors=True)
        (home / "launched-nightly").unlink(missing_ok=True)
        app.catalog.update(**previous)
        if key and key in app.packs.all:
            app.packs.remove(app.packs.all[key])
        app.catalog.discover()
        app.read_dev_builds()
        app.status = ""
        app.render()
        settle()


def arrival_status(app, settle):
    """The file type a newly installed app brings, through the app: Apply file icons records the pack, the folder
    watch's check gives the type the pack's icon, and the status line names it and asks for F5 in open Files
    windows."""
    from packs import format_label
    system = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications"
    key = app.packs.save("Arrival file pack", "Fixture", {".pcraft": png_square(64, 0x3060c0ff),
                                                          ".pdf": png_square(64, 0xc03060ff)})
    previous = {name: app.catalog.prefs.get(name) for name in ("fileSelected", "fileApplied")}
    pdf, sample = system / "ai.bitest.pdfcraft.desktop", home / "arrival.pdf"
    sample.write_bytes(b"%PDF-1.4\n%arrival\n")
    label = format_label(app.packs.formats[".pdf"])
    expected = f"{label} files got your pack’s icon. Press F5 in open Files windows."
    recorded = added = False
    before = after = []
    status = icon = None
    try:
        app.catalog.update(fileSelected=key)
        with patch.object(app, "confirm", lambda *_: True):
            app.review_files(False)
        wait(lambda: not app.catalog_busy, 120)
        settle()
        before, recorded = list(app.projects.applied()), Catalog().prefs.get("fileApplied") == key
        pdf.write_text("[Desktop Entry]\nType=Application\nName=PdfCraft\nExec=/usr/bin/true %F\n"
                       "Icon=applications-graphics\nMimeType=application/pdf;\n")
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        added = wait(lambda: app.status.startswith(expected), 45)
        settle()
        status, after, icon = app.status, list(app.projects.applied()), gio_info(sample)
    finally:
        with patch.object(app, "confirm", lambda *_: True):
            app.review_files(True)
        wait(lambda: not app.catalog_busy, 120)
        pdf.unlink(missing_ok=True)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        sample.unlink()
        settle()
        app.catalog.update(**previous)
        app.packs.remove(app.packs.all[key])
        app.catalog.discover()
        app.status = ""
        app.render()
    ok = recorded and label not in before and added and label in after and "bettericon-project-pdf-" in str(icon)
    check(ok, "the file type an app installed after Apply file icons brings gets the applied pack's icon at the check "
          "the app's entry sets off, and the status line names it and asks for F5 in open Files windows" +
          ("" if ok else f"; recorded {recorded}, before {before}, after {after}, status {status!r}"))


# The WebP spec's fixtures (D:/tmp/bi-128-fleet/webp-spec.md, Appendix A). All are synthetic.
WEBP = {name: base64.b64decode(text) for name, text in dict(
    A1="UklGRoYAAABXRUJQVlA4WAoAAAAQAAAAHwAAHwAAQUxQSBQAAAABUNq2AZP/nw4sHCwiJoAZGv+td1ZQOCBMAAAA0AMAnQEqIAAgAADAEiWgAgAv"
       "wH4AfsB/gDK+UsIF+KQ22wf7OtcAAP7+ex//8gr//H8n//jjOf//azf//7eqPCwi1MICOKos6fgAAA==",
    A2="UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEA8wPMM9KPMf8BDTEPqXdpsCEf2fAHq95QA=",
    A3="UklGRogAAABXRUJQVlA4WAoAAAACAAAADwAADwAAQU5JTQYAAAAAAAAAAABBTk1GKgAAAAAAAAAAAA8AAA8AAGQAAAJWUDhMEQAAAC8PwAMAB1Ce"
       "chel/4GI6H8AAEFOTUYqAAAAAAAAAAAADwAADwAAZAAAAFZQOEwRAAAALw/AAwAHUK2ilLv/gYjofwAA",
    A4="UklGRiwAAABXRUJQVlA4TB8AAAAvD8ADECDStpl/00eF5/M//wKCwnTPm4DCiH/GTPwDAA==",
    A7="UklGRlIAAABXRUJQVlA4WAoAAAASAAAAAAAAAAAAQU5JTQYAAAD/////AABBTk1GJgAAAAAAAAAAAAAAAAAAAGQAAABWUDhMDQAAAC8AAAAQBxAR"
       "EYiI/gcA",
    A8="UklGRiwAAABXRUJQVlA4TB8AAAAvD8ADECDStpl/00eF5w==",
    A10="iVBORw0KGgoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
    A11="UklGRhgAAABXRUJQVlA4TAwAAAAvh9MAAChAAfrf/wA=",
    A12="UklGRioAAABXRUJQVlA4TB0AAAAvH8AHEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
    A13="UklGRhgAAABXRUJQVlA4TAwAAAAvH8AHAChAAfrf/wA=",
    A14="UklGRhgAAABXRUJQVlA4TAwAAAAvH8AHEOh/AQpQwAA=",
    A15="UklGRnwAAABXRUJQVlA4WAoAAAASAAAAHwAAHwAAQU5JTQYAAAAAAAAAAABBTk1GJAAAAAAAAAAAAB8AAB8AAGQAAABWUDhMDAAAAC8fwAcAKEAB"
        "+t//AEFOTUYkAAAAAAAAAAAAHwAAHwAAZAAAAFZQOEwMAAAALx/ABwAoQP8L0P8A",
    A16="iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAAf8/9hAAAAHUlEQVR42mNkYPj/n4ECwMRAIRg1YNSAUQMGiwEAVm8CHr3k3X0AAAAASUVORK5C"
        "YII=").items()}
C1 = "Animated WebP artwork is not supported."
C2 = "The WebP file is damaged or incomplete."
C3 = "The file is named .webp but is not a WebP image."
C4 = "WebP artwork must be at most 4096 pixels per side."
C5 = "This computer can't read WebP artwork. Install libwebp or a GdkPixbuf WebP loader."


SUPERSEDED_APP_TITLES = (
    "after a pack's update is downloaded and its list is in use, the app has the earlier download removed, on the worker",
    "when the artwork recorded at Apply is gone with an earlier download, a newly installed app gets the applied pack's "
    "own artwork",
    "the app's start sets a timer for the removal of downloads that earlier updates left behind and asks for nothing "
    "until it fires; then the app asks once, on the worker, and the timer is gone",
    "while packs download the app asks for no such removal, and when it does, the helper removes a leftover download on "
    "the worker and the pack stays as it is",
    "while a dialog is open or a review is under way the app does not ask for the removal of a pack's earlier download, "
    "and asks once it is over, on the worker")


@group(*SUPERSEDED_APP_TITLES)
def superseded_in_app(app, settle):
    """What the app does about the download an update supersedes: it has the helper remove it only once the update's
    list is in use, and where the artwork recorded at Apply was in it, the pack's own artwork stands in."""
    import threading
    rows = list(app.packs.rows)
    chosen = next((row for row in rows if row["Status"] == "Downloaded" and row["CanApps"] and row["Icons"] and
                   all(Path(path).is_file() for path in row["Icons"].values())), None)
    seen = []
    if chosen is not None:
        key = chosen["ID"]
        previous = app.catalog.prefs.get("selected")

        def prune(keys):
            seen.append((list(keys), threading.current_thread() is threading.main_thread(), app.packs.all[key].status))
            return {}
        # The pack has an update. The download gives the list as it is now, with the pack downloaded.
        app.packs.use_catalog([dict(row, Status="Update available") if row["ID"] == key else row for row in rows])
        try:
            # create: the code before this round has no prune, and the check then fails instead of stopping the run.
            with patch.object(app.packs, "acquire", lambda wanted: rows), patch.object(app.packs, "prune", prune, create=True):
                wait(lambda: not app.catalog_busy, 30)
                app.select_pack(key, "apps")
                wait(lambda: bool(seen) and not app.catalog_busy, 20)
                settle()
        finally:
            app.packs.use_catalog(rows)
            app.catalog.update(selected=previous)
            app.status = ""
            app.render()
    ok = chosen is not None and seen == [([chosen["ID"]], False, "Downloaded")]
    check(ok, SUPERSEDED_APP_TITLES[0] + ("" if ok else f"; {chosen and chosen['ID']}: {seen}"))
    # As after an update of the applied pack: the artwork recorded at Apply was in the download that is gone.
    key = app.packs.save("Updated pack", "Fixture", {"DeckCraft": png_square(64, 0x40a0c0ff)})
    image = app.packs.all[key].icons["DeckCraft"]
    previous = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "appliedArt")}
    gone = app.packs.cache / "downloads" / ("0" * 64) / "Craft-Icons-Fixture/Updated pack/DeckCraft.png"
    app.catalog.update(appliedPack=key, appliedArt={"DeckCraft": str(gone)})
    try:
        icons = app.fresh()["icons"]
    finally:
        app.catalog.update(**previous)
        app.packs.remove(app.packs.all[key])
    ok = not gone.exists() and icons.get("DeckCraft") == image
    check(ok, SUPERSEDED_APP_TITLES[1] + ("" if ok else f"; {icons}"))
    # The timer the start set has waited through this whole run (SWEEP_DELAY above). Fired now, it asks once.
    real = app.packs.sweep
    asked = []

    def sweep():
        asked.append(threading.current_thread() is threading.main_thread())
        return real()
    wait(lambda: not app.catalog_busy and not app.downloading, 30)
    settle()
    timer = GLib.MainContext.default().find_source_by_id(app.sweep_timer) if app.sweep_timer else None
    waiting = timer is not None and not app.swept
    with patch.object(app.packs, "sweep", sweep):
        if timer is not None:
            timer.set_ready_time(0)
        started = wait(lambda: app.swept, 30)
        settle()
    ok = waiting and started and app.sweep_timer is None and asked == [False]
    check(ok, SUPERSEDED_APP_TITLES[2] + ("" if ok else f"; waiting {waiting}, swept {app.swept}, asked {asked}"))
    # A leftover as an update under an earlier version left it: the pack's folder under another signature, older than
    # the pack's receipt. It is made and removed here, so no other check sees the cache change.
    leftover = app.packs.cache / "downloads" / ("f" * 64)
    asked = []
    if chosen is not None:
        current = next(iter(chosen["Icons"].values()))
        signature = Path(current).relative_to(app.packs.cache / "downloads").parts[0]
        folder = Path(current).parent.relative_to(app.packs.cache / "downloads" / signature)
        shutil.copytree(Path(current).parent, leftover / folder)
        os.utime(leftover, (time.time() - 3600,) * 2)
        with patch.object(app.packs, "sweep", sweep):
            # As while the offer's packs download: the timer is told to come back.
            app.swept, app.downloading = False, True
            waits = app.sweep_packs() == GLib.SOURCE_CONTINUE
            app.downloading = False
            wait(lambda: False, 1)
            held = leftover.is_dir() and not asked and not app.swept
            removed = app.sweep_packs() == GLib.SOURCE_REMOVE and wait(lambda: app.swept, 30)
            settle()
            once = app.sweep_packs() == GLib.SOURCE_REMOVE
            wait(lambda: False, 1)
        row = next((row for row in app.packs.run("list") if row["ID"] == chosen["ID"]), {})
        ok = (waits and held and removed and once and asked == [False] and not leftover.exists() and
              row.get("Status") == "Downloaded" and all(Path(path).is_file() for path in chosen["Icons"].values()))
    else:
        ok = False
    check(ok, SUPERSEDED_APP_TITLES[3] + ("" if ok else f"; {asked}, leftover there {leftover.exists()}"))
    shutil.rmtree(leftover, ignore_errors=True)
    # An update of a pack ends while an Apply review is open. What the user confirms there names the files of the
    # earlier download, so its removal waits: here under a real confirm dialog, then with a review under way.
    waited, during = [], []

    def prune_later(keys):
        waited.append((list(keys), threading.current_thread() is threading.main_thread()))
        return {}

    def ask():
        app.prune_packs(["Craft-Icons-Fixture/Under a dialog"])
        return False

    def close():
        # By now the app has tried again once and found the dialog still open.
        during.append(list(waited))
        for dialog in Gtk.Window.list_toplevels():
            if isinstance(dialog, Gtk.MessageDialog) and dialog.get_visible():
                dialog.response(Gtk.ResponseType.CANCEL)
                return False
        return len(during) < 5
    again = desktop.RECONCILE_DELAY / 1000
    with patch.object(app.packs, "prune", prune_later, create=True):
        GLib.timeout_add(100, ask)
        GLib.timeout_add(int(100 + desktop.RECONCILE_DELAY + 700), close)
        answered = app.confirm("Apply Bitest?", desktop.review_list([("", [".bitest"])]), "Apply", "A check of the removal of earlier downloads.")
        after_dialog = wait(lambda: len(waited) == 1, 10)
        app.reviewing = True
        try:
            app.prune_packs(["Craft-Icons-Fixture/Under a review"])
            wait(lambda: False, again + .7)
            held = len(waited) == 1
        finally:
            app.reviewing = False
        after_review = wait(lambda: len(waited) == 2, 10)
        # No further try is pending when the patch ends.
        wait(lambda: False, again + .5)
    ok = (answered is False and during == [[]] and after_dialog and held and after_review and
          waited == [(["Craft-Icons-Fixture/Under a dialog"], False), (["Craft-Icons-Fixture/Under a review"], False)])
    check(ok, SUPERSEDED_APP_TITLES[4] + ("" if ok else f"; under the dialog {during}, asked {waited}"))
    # Remove pack on a downloaded published pack: the applied pack's copy can't be cleared, and Clear local copy deletes
    # the download and keeps the pack listed, to download again.
    if chosen is None:
        check(False, "Remove pack clears a downloaded pack's local copy and keeps it listed; the applied pack's copy stays")
        return
    key, asked = chosen["ID"], []
    previous = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "selected", "fileSelected", "hidden")}
    files = [Path(path) for path in chosen["Icons"].values()]

    def remove(label):
        """Remove pack, answered in its own dialog. Returns whether the pack's files and its place in the list stayed."""
        seen = answer_question(label)
        app.remove_pack(app.packs.all[key])
        asked.append((list(seen.get("buttons", {})), all(seen.get("buttons", {"none": ""}).values()), seen.get("default"), seen.get("title")))
        return all(path.is_file() for path in files), key not in app.catalog.prefs["hidden"]
    title = f"Remove {app.packs.all[key].short}?"
    one, both = (["Cancel", "Remove from list"], True, "Remove from list", title), (
        ["Cancel", "Clear local copy", "Remove from list"], True, "Clear local copy", title)
    try:
        app.catalog.update(appliedPack=key)
        applied_kept = (remove("Cancel") == (True, True) and remove("Remove from list") == (True, False) and asked == [one, one] and
                        app.status == "Pack removed from the list. Its files stay while it is in use.")
        app.catalog.update(appliedPack=previous["appliedPack"] if previous["appliedPack"] != key else DEFAULT_ID, selected=key,
                           hidden=previous["hidden"])
        cancelled = remove("Cancel") == (True, True) and app.catalog.prefs.get("selected") == key
        gone = remove("Clear local copy")
        row = next((row for row in app.packs.run("list") if row["ID"] == key), {})
        cleared = (gone == (False, True) and row.get("Status") == "Download" and
                   not any(path.exists() for path in files) and app.packs.all[key].status == "Download" and
                   app.catalog.prefs.get("selected") == DEFAULT_ID and "Cleared the local copy" in app.status)
        app.packs.use_rows(app.packs.acquire(key), [key])
        again = app.packs.all[key].status == "Downloaded"
        hidden = (remove("Remove from list") == (False, False) and not any(path.exists() for path in files) and
                  app.status == "Pack removed from the list, and its local copy deleted.")
        app.packs.use_rows(app.packs.acquire(key), [key])
    finally:
        app.catalog.update(**previous)
        app.render()
    ok = applied_kept and cancelled and cleared and again and hidden and asked[2:] == [both] * 3
    check(ok, "Remove pack clears a downloaded pack's local copy and keeps it listed; the applied pack's copy stays" +
          ("" if ok else f"; asked {asked}, applied kept {applied_kept}, cancelled {cancelled}, cleared {cleared}, downloads again {again}, "
                         f"taken off the list {hidden}"))


def rgba(image, x, y):
    """A pixel of a GdkPixbuf as (r, g, b, a), or (0, 0, 0, 0) outside it."""
    if image is None or not (0 <= x < image.get_width() and 0 <= y < image.get_height()):
        return (0, 0, 0, 0)
    n, at = image.get_n_channels(), y * image.get_rowstride() + x * image.get_n_channels()
    pixels = image.get_pixels()
    return tuple(pixels[at:at + 4]) if n == 4 else tuple(pixels[at:at + 3]) + (255,)


def png_pixbuf(data):
    loader = GdkPixbuf.PixbufLoader.new_with_type("png")
    loader.write(data)
    loader.close()
    return loader.get_pixbuf()


def reddish(pixel):
    return pixel[3] == 255 and pixel[0] > 180 and pixel[1] < 110 and pixel[2] < 110


def bluish(pixel):
    return pixel[3] == 255 and pixel[2] > 180 and pixel[0] < 90 and pixel[1] < 120


def contrast(first, second):
    """The WCAG contrast ratio of two '#rrggbb' colors."""
    def light(color):
        parts = [int(color[i:i + 2], 16) / 255 for i in (1, 3, 5)]
        return sum(weight * (v / 12.92 if v <= 0.03928 else ((v + 0.055) / 1.055) ** 2.4)
                   for weight, v in zip((0.2126, 0.7152, 0.0722), parts))
    low, high = sorted((light(first), light(second)))
    return (high + 0.05) / (low + 0.05)


# A scroll bar's thumb in a color scheme: at rest, under the pointer and while it is dragged.
THUMB_STATES = ("scrollThumb", "scrollThumbHot", "scrollThumbPressed")


def faint_thumbs(themes, shades=lambda colors: [colors[state] for state in THUMB_STATES]):
    """Where a scroll bar's thumb would be hard to see: [scheme, state, what it lies on, contrast] for each thumb color
    that comes within 1.5:1 of the track or of a background a bar lies on."""
    return [[f"{style} {mode}", state, back, round(contrast(shade, colors[back]), 2)]
            for style, modes in themes.items() for mode, colors in modes.items()
            for state, shade in zip(THUMB_STATES, shades(colors))
            for back in ("scrollTrack", "surface", "background") if contrast(shade, colors[back]) < 1.5]


def webkit_shades(colors):
    """The thumb as WebKitGTK 2.52.3 and later shade one that is colored through scrollbar-color: under the pointer its
    largest channel is a third of full scale lighter, and while dragged a third darker (Color::lightened, darkened)."""
    thumb = [int(colors["scrollThumb"][i:i + 2], 16) / 255 for i in (1, 3, 5)]
    top = max(thumb)
    def scaled(peak):
        return "#" + "".join(f"{round(255 * value * peak / top):02x}" for value in thumb)
    return [colors["scrollThumb"], scaled(min(1, top + 0.33)) if top else "#545454", scaled(max(0, top - 0.33)) if top else "#000000"]


def refusal(job):
    """The text of the ValueError job raises, or None."""
    try:
        job()
    except ValueError as exc:
        return str(exc)
    return None


def git_blob(data):
    return hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()


def zipped(path, members):
    """A ZIP of {name: bytes}."""
    with zipfile.ZipFile(path, "w") as archive:
        for name, data in members.items():
            archive.writestr(name, data)
    return path


@group("libwebp decodes lossless WebP exactly", "lossy WebP keeps its alpha",
       "animated WebP is refused, including a one-frame animation", "damaged and truncated WebP are refused",
       "a PNG named .webp is refused", "an oversized WebP is refused before decoding",
       "PNG input is still returned unchanged")
def webp_decoding():
    """The shared byte rule and libwebp, as BetterIcon decodes pack artwork."""
    import webp
    from packs import image_bytes
    a4 = webp.pixbuf(WEBP["A4"])
    check(webp.decoder() == "libwebp" and (a4.get_width(), a4.get_height()) == (16, 16) and
          rgba(a4, 0, 0) == (255, 0, 0, 255) and rgba(a4, 15, 0)[3] == 0 and rgba(a4, 0, 15) == (0, 255, 0, 128) and
          rgba(a4, 15, 15) == (0, 0, 255, 255), "libwebp decodes lossless WebP exactly")
    a1 = png_pixbuf(image_bytes(WEBP["A1"], ".webp"))
    check((a1.get_width(), a1.get_height()) == (32, 32) and rgba(a1, 0, 0)[3] == 0 and rgba(a1, 31, 31)[3] == 0 and
          reddish(rgba(a1, 16, 16)), "lossy WebP keeps its alpha")
    check([refusal(lambda name=name: image_bytes(WEBP[name], ".webp")) for name in ("A3", "A7")] == [C1, C1],
          "animated WebP is refused, including a one-frame animation")
    check([refusal(lambda name=name: image_bytes(WEBP[name], ".webp")) for name in ("A12", "A8")] == [C2, C2],
          "damaged and truncated WebP are refused")
    check(refusal(lambda: image_bytes(WEBP["A10"], ".webp")) == C3, "a PNG named .webp is refused")

    class Untouchable:
        """A libwebp that must not be called."""
        def __getattr__(self, name):
            raise AssertionError("decoded " + name)
    with patch("webp._libwebp", lambda: Untouchable()):
        oversized = refusal(lambda: webp.pixbuf(WEBP["A11"]))
    check(oversized == C4 and webp.problem(WEBP["A11"][:30], len(WEBP["A11"])) == C4,
          "an oversized WebP is refused before decoding")
    check(image_bytes(WEBP["A16"], ".png") is WEBP["A16"], "PNG input is still returned unchanged")


# Run in a fresh process with GdkPixbuf's loaders.cache pointing at a copy without the WebP loader.
NO_LOADER = r'''
import json, sys
sys.path.insert(0, sys.argv[1])
import gi
gi.require_version("GdkPixbuf", "2.0")
from gi.repository import GdkPixbuf
import webp, base64
from packs import image_bytes
data = base64.b64decode(sys.argv[2])
loader = GdkPixbuf.PixbufLoader.new_with_type("png")
loader.write(image_bytes(data, ".webp"))
loader.close()
image = loader.get_pixbuf()
pixels, n, stride = image.get_pixels(), image.get_n_channels(), image.get_rowstride()
at = 16 * stride + 16 * n
print(json.dumps(dict(formats=sorted(f.get_name() for f in GdkPixbuf.Pixbuf.get_formats()), decoder=webp.decoder(),
                      size=[image.get_width(), image.get_height()], corner=list(pixels[0:n]),
                      middle=list(pixels[at:at + n]))))
'''


@group("WebP works without a GdkPixbuf WebP loader", "Without libwebp, the GdkPixbuf loader decodes WebP",
       "Without any decoder, WebP is refused with its reason")
def webp_decoders():
    """WebP without GdkPixbuf's WebP loader, with it alone, and with neither."""
    import webp
    from packs import image_bytes
    version = (GdkPixbuf.PIXBUF_MAJOR, GdkPixbuf.PIXBUF_MINOR)
    if version >= (2, 43):
        print(f"SKIP WebP works without a GdkPixbuf WebP loader (gdk-pixbuf {version} decodes through glycin)", flush=True)
    else:
        source = os.environ.get("GDK_PIXBUF_MODULE_FILE") or next(iter(sorted(
            Path("/usr/lib").glob("*/gdk-pixbuf-2.0/2.10.0/loaders.cache"))), None)
        blocks = Path(source).read_text().split("\n\n")
        kept = [block for block in blocks if "webp" not in (block.strip().splitlines() or [""])[0].lower()]
        cache = home / "loaders-without-webp.cache"
        cache.write_text("\n\n".join(kept))
        proc = subprocess.run([sys.executable, "-I", "-c", NO_LOADER, str(payload / "desktop"),
                               base64.b64encode(WEBP["A1"]).decode()], capture_output=True, text=True, timeout=120,
                              env=dict(lookup_env(), GDK_PIXBUF_MODULE_FILE=str(cache)))
        found = json.loads(proc.stdout) if proc.returncode == 0 and proc.stdout.strip() else {}
        cache.unlink()
        ok = (len(kept) < len(blocks) and found.get("formats") and "webp" not in found["formats"] and
              found.get("decoder") == "libwebp" and found.get("size") == [32, 32] and found["corner"][3] == 0 and
              reddish(tuple(found["middle"])))
        check(ok, "WebP works without a GdkPixbuf WebP loader" + ("" if ok else f"; {found or proc.stderr[-300:]}"))
    os.environ["BETTERICON_WEBP_DECODER"] = "gdkpixbuf"
    try:
        a4, a1 = webp.pixbuf(WEBP["A4"]), png_pixbuf(image_bytes(WEBP["A1"], ".webp"))
        way = webp.decoder()
    finally:
        del os.environ["BETTERICON_WEBP_DECODER"]
    check(way == "gdkpixbuf" and rgba(a4, 0, 0) == (255, 0, 0, 255) and rgba(a4, 15, 15) == (0, 0, 255, 255) and
          rgba(a1, 0, 0)[3] == 0 and reddish(rgba(a1, 16, 16)), "Without libwebp, the GdkPixbuf loader decodes WebP")
    art = home / "no-decoder.webp"
    art.write_bytes(WEBP["A2"])
    os.environ["BETTERICON_WEBP_DECODER"] = "none"
    try:
        found = (refusal(lambda: image_bytes(WEBP["A2"], ".webp")), webp.verdict(art), webp.available())
        animated = refusal(lambda: image_bytes(WEBP["A7"], ".webp"))
    finally:
        del os.environ["BETTERICON_WEBP_DECODER"]
    art.unlink()
    check(found == (C5, C5, False) and animated == C1 and webp.available(),
          "Without any decoder, WebP is refused with its reason")


@group("a ZIP with WebP and PNG stores the WebP", "a damaged WebP beside a PNG gives way to the PNG",
       "FileTypes WebP names map to formats and fan out", "two WebP files for one app are refused",
       "upper-case .WEBP imports", "export writes PNG only")
def webp_imports(packs):
    """Personal imports of WebP artwork: WebP first, kept as PNG, a damaged one giving way, and exports of PNG only."""
    folder = home / "webp-imports"
    folder.mkdir()
    made = []
    try:
        key = packs.import_from(zipped(folder / "WebP and PNG.zip", {"FilmCraft.webp": WEBP["A2"],
                                                                     "FilmCraft.png": WEBP["A16"]}))
        made.append(key)
        stored = png_pixbuf(packs.all[key].icons["FilmCraft"].read_bytes())
        check((stored.get_width(), stored.get_height()) == (32, 32) and reddish(rgba(stored, 16, 16)),
              "a ZIP with WebP and PNG stores the WebP")
        # The damaged WebP gives way, while an intact one beside a PNG in the same ZIP is kept.
        key = packs.import_from(zipped(folder / "Damaged.zip", {"PhotoCraft.webp": WEBP["A12"],
                                                                "PhotoCraft.png": WEBP["A16"],
                                                                "GridCraft.webp": WEBP["A2"], "GridCraft.png": WEBP["A16"]}))
        made.append(key)
        intact = png_pixbuf(packs.all[key].icons["GridCraft"].read_bytes())
        check(packs.all[key].icons["PhotoCraft"].read_bytes() == WEBP["A16"] and reddish(rgba(intact, 16, 16)),
              "a damaged WebP beside a PNG gives way to the PNG")
        # Personal imports skip hidden files such as FileTypes/.PSD.webp, so the format is named without the dot.
        key = packs.import_from(zipped(folder / "File types.zip", {
            "FileTypes/pcraft.webp": WEBP["A2"], "FileTypes/pcraft.png": WEBP["A16"], "FileTypes/PSD.WebP": WEBP["A14"],
            "FileTypes/PhotoCraft-PSD.webp": WEBP["A13"], "FileTypes/webp.png": WEBP["A16"]}))
        made.append(key)
        docs = packs.all[key].documents
        art = {k: png_pixbuf(path.read_bytes()) for k, path in docs.items()}
        photo = {k for k, f in packs.formats.items() if f["Application"] == "PhotoCraft" and not f.get("Fallback")}
        ok = (set(docs) == photo | {".webp"} and docs[".webp"].read_bytes() == WEBP["A16"]
              and reddish(rgba(art[".pcraft"], 16, 16)) and
              rgba(art[".psd"], 16, 16) == (0, 255, 0, 128) and bluish(rgba(art[".png"], 16, 16)))
        check(ok, "FileTypes WebP names map to formats and fan out" + ("" if ok else f"; {sorted(docs)}"))
        try:
            packs.import_from(zipped(folder / "Two.zip", {"PhotoCraft.webp": WEBP["A2"],
                                                          "PhotoCraft Dark.webp": WEBP["A13"]}))
            two = None
        except ValueError as exc:
            two = str(exc)
        check(two == "Multiple .webp icons for PhotoCraft.", "two WebP files for one app are refused")
        upper = folder / "Upper"
        upper.mkdir()
        (upper / "GridCraft.WEBP").write_bytes(WEBP["A2"])
        key = packs.import_from(upper)
        made.append(key)
        grid = png_pixbuf(packs.all[key].icons["GridCraft"].read_bytes())
        # The file chooser for one image shows the upper-case name too.
        make = getattr(desktop, "chooser_filter", None)
        chooser = make("Choose icon artwork", ["*" + ext for ext in desktop.FORMATS]) if make else None

        def offered(name):
            if chooser is None:
                return None
            info = Gtk.FileFilterInfo()
            info.contains, info.uri = Gtk.FileFilterFlags.URI, (upper / name).as_uri()
            return chooser.filter(info)
        shown = [offered(name) for name in ("GridCraft.WEBP", "GridCraft.webp", "GridCraft.txt")]
        check(grid.get_width() == 32 and reddish(rgba(grid, 16, 16)) and shown == [True, True, False],
              "upper-case .WEBP imports")
        exported = folder / "Exported.zip"
        packs.export(packs.all[made[0]], exported)
        with zipfile.ZipFile(exported) as archive:
            names = archive.namelist()
            film = png_pixbuf(archive.read("FilmCraft.png")) if "FilmCraft.png" in names else None
        check(names == ["bettericon-pack.json", "FilmCraft.png"] and film is not None and reddish(rgba(film, 16, 16)),
              "export writes PNG only")
    finally:
        for key in made:
            if key in packs.all:
                packs.remove(packs.all[key])
        shutil.rmtree(folder)


@group("Applied WebP icons are PNG assets named by the WebP's checksum", "Icon= never names a .webp",
       "a second review is empty", "a damaged WebP with a PNG twin applies the PNG",
       "a WebP-only item that cannot be used is left out and the others apply",
       "newly installed apps get PNG assets from a WebP pack", "file type icons from WebP are named by the WebP's checksum",
       "reconcile recovers WebP art by checksum", "the local strip draws WebP")
def webp_published(cat, backend, photo, film, formats):
    """A published pack with WebP artwork, as the helper lists it, through every place that uses its files."""
    import packs as module
    from catalog import entry_icon
    from project_icons import ProjectIcons
    # Looked up so each check also gives its own answer on the code before this round, in probe mode.
    left_out_text = getattr(module, "left_out_text", lambda items: "")
    user, system = backend.apps, photo.parent
    folder = home / "webp-download"
    (folder / "FileTypes").mkdir(parents=True)
    sample = home / "webp-sample.pcraft"
    sample.write_bytes(SAMPLE)
    files = dict(PhotoCraft=("PhotoCraft.webp", WEBP["A2"]), FilmCraft=("FilmCraft.webp", WEBP["A12"]),
                 GridCraft=("GridCraft.webp", WEBP["A8"]), DeckCraft=("DeckCraft.webp", WEBP["A13"]))
    paths = {craft: folder / name for craft, (name, _) in files.items()}
    for craft, (name, data) in files.items():
        paths[craft].write_bytes(data)
    twin = folder / "FilmCraft.png"
    twin.write_bytes(WEBP["A16"])
    pcraft = folder / "FileTypes/pcraft.webp"
    pcraft.write_bytes(WEBP["A13"])
    row = dict(ID="Craft-Icons-Bitest/WebP", Name="WebP", Author="Bitest", Status="Downloaded",
               Icons={craft: str(path) for craft, path in paths.items()}, FileIcons={".pcraft": str(pcraft)},
               AppFileIcons={}, CanApps=True, CanFiles=True, HasPreview=False, HasFilePreview=False,
               Fallbacks={str(paths["FilmCraft"]): [str(twin)]})
    listing = Packs(payload, cat.data)
    listing.use_catalog([row])
    before = listing.all[row["ID"]]
    getattr(listing, "verify", lambda rows: None)([row])
    listing.use_catalog([row])
    pack = listing.all[row["ID"]]
    left = getattr(pack, "left_out", {}).get("apps", {})
    prefs, made = home / "webp-preferences.json", []
    project = ProjectIcons(cat.data, formats)
    try:
        cat.discover()
        changed = backend.apply(backend.review(cat.entries, pack.icons))
        copy = user / photo.name
        icons = {name: entry_icon(path.read_bytes()) for name, path in (("PhotoCraft", copy), ("FilmCraft", film))}
        photo_asset = backend.assets / (sha(paths["PhotoCraft"]) + ".png")
        drawn = png_pixbuf(photo_asset.read_bytes()) if photo_asset.is_file() else None
        check(changed == 2 and icons["PhotoCraft"] == str(photo_asset) and drawn is not None and
              drawn.get_width() == 32 and reddish(rgba(drawn, 16, 16)),
              "Applied WebP icons are PNG assets named by the WebP's checksum")
        check(all(icon and icon.endswith(".png") and Path(icon).parent == backend.assets for icon in icons.values()) and
              not list(backend.assets.glob("*.webp")), "Icon= never names a .webp")
        cat.discover()
        check(not [item for item in backend.review(cat.entries, pack.icons) if item[1] == "Apply"],
              "a second review is empty")
        film_asset = backend.assets / (hashlib.sha256(WEBP["A16"]).hexdigest() + ".png")
        check(before.icons["FilmCraft"] == paths["FilmCraft"] and pack.icons["FilmCraft"] == twin and
              icons["FilmCraft"] == str(film_asset) and film_asset.read_bytes() == WEBP["A16"],
              "a damaged WebP with a PNG twin applies the PNG")
        note = left_out_text(left)
        check("GridCraft" not in pack.icons and left == {"GridCraft": C2} and
              note == "Left out: GridCraft. " + C2 and changed == 2 and set(pack.icons) == {"PhotoCraft", "FilmCraft", "DeckCraft"},
              "a WebP-only item that cannot be used is left out and the others apply")
        # A check gives the applied WebP pack's art to an app installed after Apply, as a PNG named the same way.
        prefs.write_text(json.dumps(dict(appliedPack=row["ID"], restored=[], folders=[])))
        fresh = dict(config=prefs, pack=row["ID"], icons={k: str(v) for k, v in pack.icons.items()})
        backend.known.unlink(missing_ok=True)
        project.reconcile(fresh=fresh)
        deck = system / "zz.bitest.webpdeck.desktop"
        deck.write_text("[Desktop Entry]\nType=Application\nName=DeckCraft\nExec=/usr/bin/true %F\nIcon=applications-graphics\n")
        made.append(deck)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        synced = project.reconcile(fresh=fresh).entries
        deck_asset = backend.assets / (sha(paths["DeckCraft"]) + ".png")
        deck_icon = entry_icon((user / deck.name).read_bytes()) if (user / deck.name).is_file() else None
        check(synced.themed == ["DeckCraft"] and deck_icon == str(deck_asset) and deck_asset.is_file() and
              bluish(rgba(png_pixbuf(deck_asset.read_bytes()), 16, 16)),
              "newly installed apps get PNG assets from a WebP pack")
        cat.discover()
        backend.apply(backend.review(cat.entries, {}, True))
        # File type icons from the pack's WebP design.
        project.apply({".pcraft": pcraft})
        record = json.loads(project.record.read_text())
        name = "bettericon-project-pcraft-" + sha(pcraft)[:16]
        row_pcraft = next(iter(record["types"].values()), {})
        check(row_pcraft.get("icon") == name and name in gio_info(sample),
              "file type icons from WebP are named by the WebP's checksum")
        placed = project.base / min(f for f in record["files"] if f.startswith("hicolor/"))
        shutil.rmtree(project.store)
        placed.unlink()
        recovered = project.reconcile(art=[pcraft])
        stored = project.store / (name + ".png")
        image = png_pixbuf(stored.read_bytes()) if stored.is_file() else None
        check(not recovered.missing and placed.is_file() and image is not None and
              bluish(rgba(image, image.get_width() // 2, image.get_height() // 2)),
              "reconcile recovers WebP art by checksum")
        project.restore()
        # GdkPixbuf's own file loaders refuse WebP here, as on a system without a WebP loader.
        real_scale = GdkPixbuf.Pixbuf.new_from_file_at_scale

        def refusing(path, *rest):
            if str(path).lower().endswith(".webp"):
                raise GLib.Error(f"Couldn’t recognize the image file format for file “{path}”")
            return real_scale(path, *rest)
        with patch.object(GdkPixbuf.Pixbuf, "new_from_file_at_scale", staticmethod(refusing)):
            strip = png_pixbuf(Path(listing.preview(pack)).read_bytes())
        # DeckCraft, FilmCraft and PhotoCraft, in that order: blue WebP, blue PNG twin, red WebP.
        check(strip.get_width() == 3 * 70 - 6 and bluish(rgba(strip, 32, 32)) and reddish(rgba(strip, 2 * 70 + 32, 32)),
              "the local strip draws WebP")
    finally:
        for path in made:
            path.unlink(missing_ok=True)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        cat.discover()
        backend.apply(backend.review(cat.entries, {}, True))
        backend.known.unlink(missing_ok=True)
        prefs.unlink(missing_ok=True)
        project.restore()
        shutil.rmtree(folder)
        sample.unlink()


def helper_fixture(root, published, downloaded):
    """Resources and a pack cache for the real catalog helper, which then lists these packs without the network:
    published [(catalog name, published path, bytes)], the packs in downloaded as a download leaves them. Returns the
    resources folder and the data folder."""
    resources, data = root / "resources", root / "data"
    (resources / "Catalog").mkdir(parents=True)
    for name in ("ProjectFileTypes.json", "previews.tsv"):
        shutil.copyfile(payload / "Catalog" / name, resources / "Catalog" / name)
    for helper in payload.glob("packstore-*"):
        (resources / helper.name).symlink_to(helper)
    revision, packs = "1" * 40, {}
    for file, source, body in published:
        line = f"{git_blob(body)}\t{file}\t{source}\t{hashlib.sha256(body).hexdigest()}"
        packs.setdefault("/".join(source.split("/")[:2]), []).append((file, git_blob(body), line, body))
    (resources / "Catalog/packs.tsv").write_text(
        "\n".join([revision] + [line for rows in packs.values() for _, _, line, _ in rows]) + "\n")
    cache = data / "pack-cache"
    for pid in downloaded:
        rows = packs[pid]
        signature = hashlib.sha256("\n".join(sorted(f"{f}\t{b}" for f, b, _, _ in rows)).encode()).hexdigest()
        (cache / "acquired").mkdir(parents=True, exist_ok=True)
        (cache / "acquired" / hashlib.sha256(pid.encode()).hexdigest()).write_text(
            "\n".join([revision] + [line for _, _, line, _ in rows]) + "\n")
        for file, _, _, body in rows:
            target = cache / "downloads" / signature / file
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(body)
    return resources, data


SUPERSEDED_TITLES = (
    "an interrupted update leaves the earlier download in use",
    "an update takes the files that did not change from the earlier download and fetches only the others",
    "the earlier download stays while the pack is being downloaded, and once the new list is in use its removal leaves "
    "one download of the pack",
    "a WebP of an update that fails its full decode gives way to the PNG the earlier download has, without a fetch",
    "asked for every pack at once, the removal waits while any pack is being downloaded, and then takes what an earlier "
    "update left behind")


@group(*SUPERSEDED_TITLES)
def superseded_downloads():
    """Updates through the real catalog helper and a local pack source, which holds only the files an update changes:
    what an update fetches, and when the download it supersedes is removed."""
    import threading
    import webp
    folder = home / "superseded"
    base = "Craft-Icons-Bisup"
    keep, broken = f"{base}/Keep", f"{base}/Broken"
    photo, changed, film, word = (png_square(64, color) for color in (0x3060c0ff, 0xc06030ff, 0x30c060ff, 0xc0c030ff))

    def rows(*files):
        return [(f"{base}/{file}", f"{base}/{file}", body) for file, body in files]
    first = rows(("Keep/PhotoCraft.png", photo), ("Keep/FilmCraft.png", film), ("Broken/PhotoCraft.png", photo))
    resources, data = helper_fixture(folder / "helper", first, [keep, broken])
    cache, source = data / "pack-cache", folder / "pack source"
    # The pack list after a refresh: Keep has one changed and one new icon, Broken a WebP twin that is damaged.
    update = rows(("Keep/PhotoCraft.png", changed), ("Keep/FilmCraft.png", film), ("Keep/WordCraft.png", word),
                  ("Broken/PhotoCraft.png", photo), ("Broken/PhotoCraft.webp", WEBP["A12"]))
    (cache / ("catalog-" + "1" * 40)).write_text("\n".join(["2" * 40] + [
        f"{git_blob(body)}\t{file}\t{published}\t{hashlib.sha256(body).hexdigest()}" for file, published, body in update]) + "\n")

    def offer(file, body):
        (source / base / file).parent.mkdir(parents=True, exist_ok=True)
        (source / base / file).write_bytes(body)

    def copies(name):
        """The signature folders that hold a download of the pack."""
        return sorted({p.relative_to(cache / "downloads").parts[0] for p in (cache / "downloads").rglob("*")
                       if p.is_file() and f"/{base}/{name}/" in p.as_posix()})
    os.environ["BETTERICON_PACK_SOURCE"] = str(source)
    try:
        packs = Packs(resources, data)
        before = packs.all[keep].status
        # The source has the changed icon and lacks the new one, as when the connection drops midway.
        offer("Keep/PhotoCraft.png", changed)
        try:
            packs.acquire(keep)
            failed = False
        except ValueError:
            failed = True
        again = Packs(resources, data).all[keep]
        ok = (failed and before == "Update available" and again.status == "Update available" and
              again.icons["PhotoCraft"].read_bytes() == photo and again.icons["FilmCraft"].read_bytes() == film and
              len(copies("Keep")) == 1 and not list((cache / "downloads").glob(".loading-*")))
        check(ok, SUPERSEDED_TITLES[0] + ("" if ok else f"; failed {failed}, {before}, {again.status}, {copies('Keep')}"))
        # Now the new icon is there too. The icon that did not change is in no source.
        offer("Keep/WordCraft.png", word)
        listed = packs.acquire(keep)
        packs.verify(listed)
        after = copies("Keep")
        packs.use_rows(listed, [keep])
        now = packs.all[keep]
        ok = (now.status == "Downloaded" and now.icons["PhotoCraft"].read_bytes() == changed and
              now.icons["FilmCraft"].read_bytes() == film and now.icons["WordCraft"].read_bytes() == word)
        check(ok, SUPERSEDED_TITLES[1] + ("" if ok else f"; {now.status}, {sorted(now.icons)}"))
        # While a download of the pack runs, the earlier download stays: that download may be taking files from it.
        running = packs._acquiring[keep] = threading.Event()
        packs.prune([keep])
        held = copies("Keep")
        del packs._acquiring[keep]
        running.set()
        refused = packs.prune([keep])
        one = copies("Keep")
        ok = (len(after) == 2 and held == after and not refused and len(one) == 1 and
              one[0] in now.icons["PhotoCraft"].as_posix() and now.icons["PhotoCraft"].read_bytes() == changed and
              Packs(resources, data).all[keep].status == "Downloaded" and len(copies("Broken")) == 1)
        check(ok, SUPERSEDED_TITLES[2] + ("" if ok else f"; {after}, {held}, {refused}, {one}, {copies('Broken')}"))
        # Where this computer reads WebP the update fetches the WebP twin, whose full decode fails, and the PNG twin
        # then comes from the earlier download. Where it can't, the PNG is all the update needs. No PNG is in the source.
        reads = webp.available()
        offer("Broken/PhotoCraft.webp", WEBP["A12"])
        listed = packs.acquire(broken)
        packs.verify(listed)
        packs.use_rows(listed, [broken])
        refused = packs.prune([broken])
        icon = packs.all[broken].icons.get("PhotoCraft")
        files = sorted(p.name for p in (cache / "downloads").rglob("*") if p.is_file() and f"/{base}/Broken/" in p.as_posix())
        ok = (icon is not None and icon.suffix == ".png" and icon.read_bytes() == photo and not refused and
              len(copies("Broken")) == 1 and files == (["PhotoCraft.png", "PhotoCraft.webp"] if reads else ["PhotoCraft.png"]))
        check(ok, SUPERSEDED_TITLES[3] + ("" if ok else f"; reads WebP {reads}: {icon}, {files}, {copies('Broken')}, {refused}"))
        # Keep is updated once more, as a version that removed nothing left it: the earlier download beside the new one.
        third = png_square(64, 0x8040c0ff)
        again = rows(("Keep/PhotoCraft.png", third), ("Keep/FilmCraft.png", film), ("Keep/WordCraft.png", word),
                     ("Broken/PhotoCraft.png", photo), ("Broken/PhotoCraft.webp", WEBP["A12"]))
        (cache / ("catalog-" + "1" * 40)).write_text("\n".join(["3" * 40] + [
            f"{git_blob(body)}\t{file}\t{published}\t{hashlib.sha256(body).hexdigest()}" for file, published, body in again]) + "\n")
        offer("Keep/PhotoCraft.png", third)
        listed = packs.acquire(keep)
        packs.verify(listed)
        packs.use_rows(listed, [keep])
        left = copies("Keep")
        # While any pack is being downloaded, the removal for every pack does nothing and says so.
        running = packs._acquiring[broken] = threading.Event()
        waited = packs.sweep()
        held = copies("Keep")
        del packs._acquiring[broken]
        running.set()
        done = packs.sweep()
        now = packs.all[keep]
        ok = (len(left) == 2 and waited is False and held == left and done is True and len(copies("Keep")) == 1 and
              len(copies("Broken")) == 1 and not packs._acquiring and now.status == "Downloaded" and
              now.icons["PhotoCraft"].read_bytes() == third and Packs(resources, data).all[keep].status == "Downloaded")
        check(ok, SUPERSEDED_TITLES[4] + ("" if ok else f"; {left}, {waited}, {held}, {done}, {copies('Keep')}, {copies('Broken')}"))
    finally:
        del os.environ["BETTERICON_PACK_SOURCE"]
        shutil.rmtree(folder, ignore_errors=True)


UNLISTED = "application/x-bitest-unlisted"
UNLISTED_MAGIC = "application/x-bitest-magic"
UNLISTED_LABEL = UNLISTED + " (*.bitestu, *.bitestv)"


class Unlisted:
    """File types outside the list for the catch-all checks: a test MIME package with a type of two globs, one with a
    magic rule only, one that also covers a listed suffix, one of another app's, and an ArtCraft fixture app
    (TextureCraft) that declares them with generic and inode types and a type nothing defines, beside another app."""

    def __init__(self, photo):
        from project_icons import NS
        self.system = photo.parent
        self.mime = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "mime"
        self.existed = self.mime.exists()
        (self.mime / "packages").mkdir(parents=True, exist_ok=True)
        self.package = self.mime / "packages/bettericon-test-unlisted.xml"
        self.package.write_text(
            f'<?xml version="1.0" encoding="utf-8"?>\n<mime-info xmlns="{NS}">'
            f'<mime-type type="{UNLISTED}"><comment>Unlisted test</comment><glob pattern="*.bitestu"/>'
            '<glob pattern="*.bitestv"/></mime-type>'
            f'<mime-type type="{UNLISTED_MAGIC}"><comment>Magic test</comment><magic priority="90">'
            '<match type="string" value="BITESTMAGIC" offset="0"/></magic></mime-type>'
            '<mime-type type="application/x-bitest-listedtoo"><comment>Covers a listed suffix</comment>'
            '<glob pattern="*.bitestl"/><glob pattern="*.obj" weight="5"/></mime-type>'
            '<mime-type type="application/x-bitest-other"><comment>Another app</comment><glob pattern="*.bitesto"/>'
            '</mime-type></mime-info>\n')
        subprocess.run(["update-mime-database", str(self.mime)], check=True)
        self.obj = Gio.content_type_guess("example.obj", None)[0]
        self.texture = self.system / "zz.bitest.texturecraft.desktop"
        self.viewer = self.system / "zz.bitest.viewer.desktop"
        self.declared = [UNLISTED, UNLISTED_MAGIC, "application/x-bitest-listedtoo", "application/x-bitest-nothing",
                         "application/octet-stream", "text/plain", "inode/directory", self.obj]
        self.texture.write_text("[Desktop Entry]\nType=Application\nName=TextureCraft\nExec=/usr/bin/true %F\n"
                                "MimeType=" + ";".join(self.declared) + ";\n")
        self.viewer.write_text("[Desktop Entry]\nType=Application\nName=Bitest Viewer\nExec=/usr/bin/true %F\n"
                               f"MimeType={UNLISTED};application/x-bitest-other;\n")
        subprocess.run(["update-desktop-database", "-q", str(self.system)], check=True)
        wait(lambda: Gio.content_type_guess("example.bitestu", None)[0] == UNLISTED, 15)
        self.defaults(self.texture, self.declared)
        self.defaults(self.viewer, ["application/x-bitest-other"])
        from project_icons import opener
        # GIO reads new desktop entries a moment after they appear.
        wait(lambda: opener(UNLISTED) == "TextureCraft" and opener(UNLISTED_MAGIC) == "TextureCraft", 15)
        self.samples = {}
        for name, data in (("example.bitestu", SAMPLE), ("example.bitestv", SAMPLE), ("magic-sample", b"BITESTMAGIC\0"),
                           ("example.bitestl", SAMPLE), ("example.bitesto", SAMPLE)):
            self.samples[name] = home / name
            self.samples[name].write_bytes(data)

    @staticmethod
    def defaults(entry, kinds):
        app = Gio.DesktopAppInfo.new_from_filename(str(entry))
        for kind in kinds:
            app.set_as_default_for_type(kind)

    def close(self):
        for kind in (*self.declared, "application/x-bitest-other"):
            Gio.AppInfo.reset_type_associations(kind)
        for path in (self.texture, self.viewer, self.package, *self.samples.values()):
            path.unlink(missing_ok=True)
        subprocess.run(["update-desktop-database", "-q", str(self.system)], check=True)
        if self.existed:
            subprocess.run(["update-mime-database", str(self.mime)], check=True)
        else:
            shutil.rmtree(self.mime)


UNLISTED_TITLES = (
    'the opt-in name test is the catalog helper\'s: <App>, one ASCII space, underscore, dot or hyphen, then "files"',
    "explicit FileTypes/<App>-files art themes a file type outside the list whose default app is that ArtCraft app, "
    "with no glob of BetterIcon's, and the record lists the type with all its globs",
    "a declared type with no glob and no magic is skipped, while one with a magic rule only is themed",
    "a file type that also covers a listed suffix stays with the listed rule, and generic and inode types never take "
    "the art",
    "the helper's UnlistedFileIconApps reaches the file icons: a downloaded fixture pack with explicit art themes the "
    "type, its damaged WebP giving way to the PNG twin",
    "a format-labelled pack, a mixed pack, a pack without that app's art, a pack not downloaded yet and another "
    "default app each leave a file type outside the list alone",
    "Restore removes the icon of a file type outside the list",
    "when the default app of a file type outside the list moves to another app, the next check removes its icon and "
    "keeps the others",
    "a common format whose default app moves loses the pack's icon at the next check too, while a row an earlier "
    "version recorded stays until the next Apply",
    "a file type outside the list that an ArtCraft app installed after Apply opens by default gets the pack's icon at "
    "the next check, as listed formats do",
    "personal-pack import keeps FileTypes/<App>-files art as its own item beside the expansion, and edit, export and "
    "reimport keep the opt-in",
    "format-labelled and mixed personal imports and a pack stored by an earlier build do not opt in")


def unlisted_types(cat, photo, packs, pack, sample):
    """The catch-all for file types outside the list (Linux/README.md), with fixture packs and private MIME types. Each
    part answers for its own checks in probe mode, so a part that the code before a change lacks keeps no other part
    from running there: the common format's rule, for one, needs nothing of the catch-all."""
    from project_icons import ProjectIcons
    folder = home / "unlisted"
    folder.mkdir()
    art, other_art = folder / "TextureCraft art.png", folder / "Other art.png"
    art.write_bytes(png_square(64, 0x40a060ff))
    other_art.write_bytes(png_square(64, 0xa04060ff))
    types = Unlisted(photo)
    project = ProjectIcons(cat.data, packs.formats)
    made, keys = [], {}
    try:
        unlisted_rules(project, types, art, other_art, folder, packs, made, keys)
        common_opener(project, photo, art)
        unlisted_later(project, types, art, other_art, folder, packs, pack, made, keys)
    finally:
        project.restore()
        for key in made:
            if key in packs.all:
                packs.remove(packs.all[key])
        types.close()
        shutil.rmtree(folder)


@group(*UNLISTED_TITLES[:8])
def unlisted_rules(project, types, art, other_art, folder, packs, made, keys):
    """The rule of the catch-all, Restore, and a default that moves: the first part of unlisted_types."""
    from packs import all_files
    from project_icons import NS, opener
    names = [("TextureCraft-files", "TextureCraft", True), ("TextureCraft files", "TextureCraft", True),
             ("texturecraft_FILES", "TextureCraft", True), ("TextureCraft.files", "TextureCraft", True),
             ("ArtCraft Launcher-files", "ArtCraftLauncher", True), ("ArtCraft_Launcher_files", "ArtCraftLauncher", True),
             ("Craft Anything.files", "CraftAnything", True), ("Dec\u212aCraft-files", "DeckCraft", True),
             ("TextureCraft - files", "TextureCraft", False), ("TextureCraft-OBJ", "TextureCraft", False),
             ("TextureCraft\u00a0files", "TextureCraft", False), ("TextureCraft\u2003files", "TextureCraft", False),
             ("TextureCraft-f\u0130les", "TextureCraft", False), ("TextureCraft-files-2", "TextureCraft", False)]
    misses = [stem for stem, craft, want in names if all_files(stem, craft) != want]
    check(not misses, 'the opt-in name test is the catalog helper\'s: <App>, one ASCII space, underscore, dot or hyphen, '
          'then "files"' + (f"; wrong for {misses}" if misses else ""))
    ready, _ = project.targets({}, {}, unlisted={"TextureCraft": art})
    rows = {kind: row for kind, row in ready.items() if row.get("unlisted")}
    project.apply({}, {}, unlisted={"TextureCraft": art})
    record = json.loads(project.record.read_text())
    row = record["types"].get(UNLISTED, {})
    package = ET.fromstring(project.package.read_bytes())
    node = next((n for n in package.iter(f"{{{NS}}}mime-type") if n.get("type") == UNLISTED), None)
    icon = row.get("icon", "-")
    drawn = lookups(types.samples["example.bitestu"], 4, ["Adwaita:48:1"])
    ok = (set(rows) == {UNLISTED, UNLISTED_MAGIC} and rows[UNLISTED]["label"] == UNLISTED_LABEL and
          icon.startswith("bettericon-project-texturecraftfiles-") and row.get("opener") == "TextureCraft" and
          row.get("unlisted") and row.get("patterns") == ["*.bitestu", "*.bitestv"] and row.get("globs") == [] and
          UNLISTED_LABEL in record["keys"] and node is not None and not node.findall(f"{{{NS}}}glob") and
          all(icon in gio_info(types.samples[name]) for name in ("example.bitestu", "example.bitestv")) and
          ours(drawn, "texturecraftfiles"))
    check(ok, "explicit FileTypes/<App>-files art themes a file type outside the list whose default app is that "
          "ArtCraft app, with no glob of BetterIcon's, and the record lists the type with all its globs" +
          ("" if ok else f"; rows {sorted(rows)}, record row {row}, keys {record['keys']}, drawn {drawn}"))
    magic = record["types"].get(UNLISTED_MAGIC, {})
    check("application/x-bitest-nothing" not in ready and magic.get("patterns") == [] and
          f"{UNLISTED_MAGIC} (by content)" in record["keys"] and magic.get("icon", "-") in gio_info(types.samples["magic-sample"]),
          "a declared type with no glob and no magic is skipped, while one with a magic rule only is themed")
    # With TextureCraft's art for its listed formats too, the type a listed suffix has goes by the listed rule.
    both, _ = project.targets({}, {"TextureCraft": art}, unlisted={"TextureCraft": art})
    never = ("application/x-bitest-listedtoo", "application/octet-stream", "text/plain", "inode/directory")
    ok = (not any(kind in ready for kind in never) and not any(both.get(kind, {}).get("unlisted") for kind in never)
          and opener("application/octet-stream") == "TextureCraft" and opener("inode/directory") == "TextureCraft"
          and both.get(types.obj, {}).get("key") == ".obj" and not both.get(types.obj, {}).get("unlisted") and
          "bettericon-project-texturecraftfiles-" not in gio_info(types.samples["example.bitestl"]))
    check(ok, "a file type that also covers a listed suffix stays with the listed rule, and generic and inode types "
          "never take the art" + ("" if ok else f"; {sorted(ready)} / {sorted(both)}"))
    # A MIME type with its own extension can use exact artwork even when it shared the OBJ design in older packs.
    kinds = {"example.obj": "model/test-obj", "example.glb": "model/test-glb"}
    original_guess = Gio.content_type_guess
    with patch.object(Gio, "content_type_guess", side_effect=lambda name, data:
                      (kinds[name], False) if name in kinds else original_guess(name, data)), \
            patch("project_icons.opener", side_effect=lambda kind: "TextureCraft" if kind in kinds.values() else None):
        legacy, _ = project.targets({".obj": art})
        exact_art = art.with_name("glb.png")
        exact, _ = project.targets({".obj": art, ".glb": exact_art})
    check(legacy["model/test-glb"]["source"] == art and exact["model/test-glb"]["source"] == exact_art
          and exact["model/test-obj"]["source"] == art, "GLB takes exact art for its own MIME type and falls back to OBJ for an older pack")
    # The real catalog helper over fixture packs: explicit art with a damaged WebP twin, format-labelled art, a mix,
    # another app's explicit art, and explicit art not downloaded yet.
    base = "Craft-Icons-Bitest"
    published = [(f"{base}/Explicit/FileTypes/TextureCraft-files.webp", f"{base}/Explicit/FileTypes/TextureCraft-files.webp", WEBP["A12"]),
                 (f"{base}/Explicit/FileTypes/TextureCraft-files.png", f"{base}/Explicit/FileTypes/TextureCraft_files.png", art.read_bytes()),
                 (f"{base}/Labelled/FileTypes/TextureCraft-files.png", f"{base}/Labelled/FileTypes/TextureCraft-OBJ.png", art.read_bytes()),
                 (f"{base}/Mixed/FileTypes/TextureCraft-files.webp", f"{base}/Mixed/FileTypes/TextureCraft-files.webp", WEBP["A13"]),
                 (f"{base}/Mixed/FileTypes/TextureCraft-files.png", f"{base}/Mixed/FileTypes/TextureCraft-OBJ.png", art.read_bytes()),
                 (f"{base}/Other/FileTypes/PhotoCraft-files.png", f"{base}/Other/FileTypes/PhotoCraft-files.png", other_art.read_bytes()),
                 (f"{base}/Waiting/FileTypes/TextureCraft-files.png", f"{base}/Waiting/FileTypes/TextureCraft-files.png", art.read_bytes())]
    resources, data = helper_fixture(folder / "helper", published,
                                     [f"{base}/{name}" for name in ("Explicit", "Labelled", "Mixed", "Other")])
    listing = Packs(resources, data)
    header = listing.all[f"{base}/Explicit"].unlisted.get("TextureCraft")
    listing.verify(listing.rows)
    listing.use_catalog(listing.rows)
    fixtures = {name: listing.all[f"{base}/{name}"] for name in ("Explicit", "Labelled", "Mixed", "Other", "Waiting")}
    listed = {row["ID"].rsplit("/", 1)[1]: row.get("UnlistedFileIconApps") for row in listing.rows}
    explicit = fixtures["Explicit"]
    target, _ = project.targets(explicit.documents, explicit.app_files, unlisted=explicit.unlisted)
    ok = (listed["Explicit"] == ["TextureCraft"] and header is not None and header.suffix == ".webp" and
          explicit.unlisted.get("TextureCraft", Path()).suffix == ".png" and
          target.get(UNLISTED, {}).get("source") == explicit.unlisted.get("TextureCraft"))
    check(ok, "the helper's UnlistedFileIconApps reaches the file icons: a downloaded fixture pack with explicit art "
          "themes the type, its damaged WebP giving way to the PNG twin" + ("" if ok else f"; listed {listed}, "
                                                                             f"header {header}, unlisted {explicit.unlisted}"))
    # One twin per icon, through the real helper and a local pack source: where this computer reads WebP, the WebP
    # alone, and the PNG twin too when the WebP fails its full decode; where it can't, the PNG alone.
    source, twin_base = folder / "pack source", "Craft-Icons-Bitwin"
    twin_published = []
    for name, body in (("Light", WEBP["A2"]), ("Broken", WEBP["A12"]), ("Plain", WEBP["A2"])):
        for ext, content in ((".webp", body), (".png", art.read_bytes())):
            published_path = f"{twin_base}/{name}/PhotoCraft{ext}"
            twin_published.append((published_path, published_path, content))
            (source / published_path).parent.mkdir(parents=True, exist_ok=True)
            (source / published_path).write_bytes(content)
    resources, twin_data = helper_fixture(folder / "twins", twin_published, [])

    def fetched(name):
        return sorted(p.name for p in (twin_data / "pack-cache/downloads").rglob("*")
                      if p.is_file() and f"/{twin_base}/{name}/" in p.as_posix())
    import webp
    reads = webp.available()
    os.environ["BETTERICON_PACK_SOURCE"] = str(source)
    try:
        twin_packs = Packs(resources, twin_data)
        twin_packs.acquire(f"{twin_base}/Light")
        rows = twin_packs.acquire(f"{twin_base}/Broken")
        twin_packs.verify(rows)
        twin_packs.use_catalog(rows)
        broken_icon = twin_packs.all[f"{twin_base}/Broken"].icons.get("PhotoCraft")
        os.environ["BETTERICON_WEBP_DECODER"] = "none"
        try:
            twin_packs.acquire(f"{twin_base}/Plain")
        finally:
            del os.environ["BETTERICON_WEBP_DECODER"]
    finally:
        del os.environ["BETTERICON_PACK_SOURCE"]
    light, broken, plain = fetched("Light"), fetched("Broken"), fetched("Plain")
    ok = (light == (["PhotoCraft.webp"] if reads else ["PhotoCraft.png"]) and plain == ["PhotoCraft.png"] and
          broken == (["PhotoCraft.png", "PhotoCraft.webp"] if reads else ["PhotoCraft.png"]) and
          broken_icon is not None and broken_icon.suffix == ".png")
    check(ok, "a download fetches one twin per icon: the WebP where this computer reads WebP, its PNG twin too when "
          "the WebP fails its full decode, and the PNG alone where it can't read WebP" +
          ("" if ok else f"; reads WebP {reads}: {light} / {broken} / {broken_icon} / {plain}"))
    from packs import pack_sizes
    sizes = folder / "twin-sizes.tsv"
    sizes.write_text("#catalog\tx\nCraft-Icons-Bitwin/Light\t100\t1\t250\nCraft-Icons-Bitwin/Old\t300\t1\n")
    check(pack_sizes(sizes, True) == {"Craft-Icons-Bitwin/Light": 100, "Craft-Icons-Bitwin/Old": 300} and
          pack_sizes(sizes, False) == {"Craft-Icons-Bitwin/Light": 250, "Craft-Icons-Bitwin/Old": 300},
          "pack sizes are those of a download with WebP twins where this computer reads WebP, and without them where it "
          "can't")
    # Personal imports for the same rule: format-labelled art and a mix of explicit and labelled twins.
    labelled_key = packs.import_from(zipped(folder / "Labelled.zip", {"FileTypes/TextureCraft-OBJ.png": art.read_bytes()}))
    mixed_key = packs.import_from(zipped(folder / "Mixed.zip", {"FileTypes/TextureCraft-files.webp": WEBP["A13"],
                                                                "FileTypes/TextureCraft-OBJ.png": art.read_bytes()}))
    made += [labelled_key, mixed_key]
    keys.update(labelled=labelled_key, mixed=mixed_key)
    alone = []
    for name, chosen in (*((n, fixtures[n]) for n in ("Labelled", "Mixed", "Other", "Waiting")),
                         ("personal labelled", packs.all[labelled_key]), ("personal mixed", packs.all[mixed_key])):
        found, _ = project.targets(chosen.documents, chosen.app_files, unlisted=chosen.unlisted)
        if any(row.get("unlisted") for row in found.values()) or "TextureCraft" in chosen.unlisted:
            alone.append(name)
    # Another app as the default: of a type TextureCraft declares, and of one only a list of defaults gives it.
    types.defaults(types.viewer, [UNLISTED])
    other_type, _ = project.targets({}, {}, unlisted={"TextureCraft": art})
    types.defaults(types.texture, [UNLISTED, "application/x-bitest-other"])
    claimed, _ = project.targets({}, {}, unlisted={"TextureCraft": art})
    types.defaults(types.viewer, ["application/x-bitest-other"])
    ok = (not alone and listed["Labelled"] is None and listed["Mixed"] is None and listed["Waiting"] == ["TextureCraft"]
          and not fixtures["Waiting"].app_files and UNLISTED not in other_type and
          "application/x-bitest-other" not in other_type and "application/x-bitest-other" in claimed and
          UNLISTED in claimed)
    check(ok, "a format-labelled pack, a mixed pack, a pack without that app's art, a pack not downloaded yet and "
          "another default app each leave a file type outside the list alone" + ("" if ok else f"; themed by {alone}, "
                                                                                  f"listed {listed}"))
    project.restore()
    check(json.loads(project.record.read_text()) == CLEAN and not project.package.exists() and
          "bettericon-project-texturecraftfiles-" not in gio_info(types.samples["example.bitestu"]),
          "Restore removes the icon of a file type outside the list")
    # The default moves to another app; the next check takes that type's icon away and keeps the other.
    project.apply({}, {}, unlisted={"TextureCraft": art})
    types.defaults(types.viewer, [UNLISTED])
    moved = project.reconcile()
    record = json.loads(project.record.read_text())
    ok = (opener(UNLISTED) is None and UNLISTED not in record["types"] and UNLISTED_MAGIC in record["types"] and
          record["keys"] == [f"{UNLISTED_MAGIC} (by content)"] and moved.changed and
          "bettericon-project-texturecraftfiles-" not in gio_info(types.samples["example.bitestu"]) and
          record["types"][UNLISTED_MAGIC]["icon"] in gio_info(types.samples["magic-sample"]))
    check(ok, "when the default app of a file type outside the list moves to another app, the next check removes its "
          "icon and keeps the others" + ("" if ok else f"; record {record['keys']}"))
    project.restore()
    types.defaults(types.texture, [UNLISTED])


@group(UNLISTED_TITLES[8])
def common_opener(project, photo, art):
    """A common format whose default app moves: the second part of unlisted_types, which needs nothing of the
    catch-all, so it gives its own answer on the code before the catch-all too."""
    # The same rule for a common format, PNG while PhotoCraft opens it; a row of an earlier version names no app.
    Gio.DesktopAppInfo.new_from_filename(str(photo)).set_as_default_for_type("image/png")
    picture = home / "unlisted-common.png"
    picture.write_bytes(png_square(8))
    try:
        project.apply({".png": art, ".pcraft": art})
        applied = json.loads(project.record.read_text())["types"].get("image/png", {}).get("opener")
        Gio.AppInfo.reset_type_associations("image/png")
        project.reconcile()
        record = json.loads(project.record.read_text())
        gone = "image/png" not in record["types"] and record["keys"] == [".pcraft"]
        Gio.DesktopAppInfo.new_from_filename(str(photo)).set_as_default_for_type("image/png")
        project.apply({".png": art, ".pcraft": art})
        earlier = json.loads(project.record.read_text())
        for found in earlier["types"].values():
            found.pop("opener", None)
        project.record.write_text(json.dumps(earlier))
        Gio.AppInfo.reset_type_associations("image/png")
        project.reconcile()
        stayed = "image/png" in json.loads(project.record.read_text())["types"]
    finally:
        Gio.AppInfo.reset_type_associations("image/png")
        project.restore()
        picture.unlink()
    check(applied == "PhotoCraft" and gone and stayed,
          "a common format whose default app moves loses the pack's icon at the next check too, while a row an "
          "earlier version recorded stays until the next Apply")


@group(*UNLISTED_TITLES[9:])
def unlisted_later(project, types, art, other_art, folder, packs, pack, made, keys):
    """An app installed after Apply, and personal packs: the third part of unlisted_types."""
    from project_icons import opener
    # An app installed after Apply: TextureCraft's entry goes away, file icons are applied, and it comes back.
    hidden = types.texture.read_text()
    types.texture.unlink()
    subprocess.run(["update-desktop-database", "-q", str(types.system)], check=True)
    project.apply({".pcraft": other_art}, installed=["FilmCraft", "PhotoCraft"])
    types.texture.write_text(hidden)
    subprocess.run(["update-desktop-database", "-q", str(types.system)], check=True)
    types.defaults(types.texture, [UNLISTED, UNLISTED_MAGIC])
    wait(lambda: opener(UNLISTED) == opener(UNLISTED_MAGIC) == "TextureCraft", 15)
    fresh = dict(documents={".pcraft": other_art}, apps={}, unlisted={"TextureCraft": art},
                 installed=["FilmCraft", "PhotoCraft", "TextureCraft"])
    arrived = project.reconcile(fresh=fresh)
    record = json.loads(project.record.read_text())
    ok = (UNLISTED_LABEL in (arrived.added or []) and UNLISTED in record["types"] and
          record["types"][UNLISTED].get("opener") == "TextureCraft" and UNLISTED_LABEL in record["keys"] and
          "bettericon-project-texturecraftfiles-" in gio_info(types.samples["example.bitestu"]))
    project.restore()
    check(ok, "a file type outside the list that an ArtCraft app installed after Apply opens by default gets the "
          "pack's icon at the next check, as listed formats do" + ("" if ok else f"; added {arrived.added}"))
    # Personal packs keep the opt-in through import, edit, export and reimport.
    key = packs.import_from(zipped(folder / "Explicit.zip", {"FileTypes/TextureCraft-files.png": art.read_bytes(),
                                                             "FileTypes/TextureCraft_files.webp": WEBP["A13"]}))
    made.append(key)
    imported = packs.all[key]
    texture_formats = {k for k, f in packs.formats.items() if f["Application"] == "TextureCraft" and not f.get("Fallback")}
    stored = imported.unlisted.get("TextureCraft")
    edited = packs.save("Explicit edited", "Fixture", {**imported.documents, "PhotoCraft": pack.icons["PhotoCraft"]},
                        editing=key)
    kept = packs.all[edited].unlisted.get("TextureCraft")
    exported = folder / "Explicit export.zip"
    packs.export(packs.all[edited], exported)
    with zipfile.ZipFile(exported) as archive:
        entries = archive.namelist()
    again = packs.import_from(exported)
    made.append(again)
    target, _ = project.targets(packs.all[again].documents, packs.all[again].app_files,
                                unlisted=packs.all[again].unlisted)
    ok = (stored is not None and set(imported.documents) == texture_formats and
          bluish(rgba(png_pixbuf(stored.read_bytes()), 16, 16)) and kept == stored and
          "FileTypes/TextureCraft-files.png" in entries and packs.all[again].unlisted.get("TextureCraft") is not None and
          target.get(UNLISTED, {}).get("unlisted"))
    check(ok, "personal-pack import keeps FileTypes/<App>-files art as its own item beside the expansion, and edit, "
          "export and reimport keep the opt-in" + ("" if ok else f"; stored {stored}, kept {kept}, entries {entries}"))
    # A pack an earlier build stored: its JSON has no such item.
    earlier = packs.store / "bitest-earlier.json"
    image = packs.store / "images" / (sha(art) + ".png")
    shutil.copyfile(art, image)
    earlier.write_text(json.dumps(dict(Name="Earlier", Author="Fixture", icons={k: sha(art) for k in texture_formats})))
    packs.reload()
    old = packs.all["Personal/bitest-earlier"]
    found, _ = project.targets(old.documents, old.app_files, unlisted=old.unlisted)
    earlier.unlink()
    packs.reload()
    ok = (not packs.all[keys["labelled"]].unlisted and not packs.all[keys["mixed"]].unlisted and not old.unlisted and
          old.can_files and not any(row.get("unlisted") for row in found.values()))
    check(ok, "format-labelled and mixed personal imports and a pack stored by an earlier build do not opt in")


UNLISTED_BOTH = "application/x-bitest-both"
MORE_TITLES = (
    "after BetterIcon's record is lost, its check takes a file type outside the list back with its default-app rule: "
    "Restore names the type with its globs before and after that check, and the next default change takes its icon "
    "away",
    "a file type outside the list that a magic rule also gives is named with its globs and 'or by content' in the "
    "review and the record",
    "a common format and a file type outside the list whose ArtCraft app's entry goes away for a while, or whose "
    "default flips away and back, get the pack's icon back at a later check, and the status line says when icons go "
    "and come back")


@group(*MORE_TITLES)
def unlisted_more(cat, photo, packs):
    """A record lost while file types outside the list are themed, a type that both globs and a magic rule give, and
    types whose ArtCraft app is not their default for a while, as during a reinstall."""
    from packs import format_label
    from project_icons import NS, ProjectIcons, opener
    folder = home / "unlisted-more"
    folder.mkdir()
    art = folder / "TextureCraft art.png"
    art.write_bytes(png_square(64, 0x40a060ff))
    types = Unlisted(photo)
    project = ProjectIcons(cat.data, packs.formats)
    lost_data = home / "lost unlisted"
    lost = ProjectIcons(lost_data, packs.formats)
    both = types.mime / "packages/bettericon-test-both.xml"
    declared = types.texture.read_text()
    content, picture = home / "both-by-content", home / "unlisted-more.png"
    try:
        # BetterIcon's data folder is deleted while file types outside the list are themed.
        lost.apply({}, {}, unlisted={"TextureCraft": art})
        shutil.rmtree(lost_data)
        offered = lost.restorable()
        lost.reconcile()
        rebuilt = json.loads(lost.record.read_text())
        row = rebuilt.get("types", {}).get(UNLISTED, {})
        kept = lost.restorable()
        types.defaults(types.viewer, [UNLISTED])
        lost.reconcile()
        after = json.loads(lost.record.read_text())
        gone = (UNLISTED not in after.get("types", {}) and
                "bettericon-project-texturecraftfiles-" not in gio_info(types.samples["example.bitestu"]))
        types.defaults(types.texture, [UNLISTED])
        lost.restore()
        cleared = json.loads(lost.record.read_text()) == CLEAN
        labels = sorted([UNLISTED_LABEL, f"{UNLISTED_MAGIC} (by content)"])
        ok = (offered == labels and row.get("opener") == "TextureCraft" and row.get("unlisted") is True and
              row.get("label") == UNLISTED_LABEL and row.get("patterns") == ["*.bitestu", "*.bitestv"] and
              rebuilt.get("keys") == labels and kept == labels and gone and cleared)
        check(ok, MORE_TITLES[0] + ("" if ok else f"; offered {offered}, row {row}, keys {rebuilt.get('keys')}, "
                                                  f"kept {kept}, gone {gone}, cleared {cleared}"))
        # A type that a glob and a magic rule both give: its files with any other name get the icon too.
        both.write_text(f'<?xml version="1.0" encoding="utf-8"?>\n<mime-info xmlns="{NS}">'
                        f'<mime-type type="{UNLISTED_BOTH}"><comment>Both test</comment><glob pattern="*.bitestb"/>'
                        '<magic priority="90"><match type="string" value="BITESTBOTH" offset="0"/></magic>'
                        '</mime-type></mime-info>\n')
        subprocess.run(["update-mime-database", str(types.mime)], check=True)
        types.texture.write_text(declared.replace("MimeType=", f"MimeType={UNLISTED_BOTH};", 1))
        subprocess.run(["update-desktop-database", "-q", str(types.system)], check=True)
        wait(lambda: Gio.content_type_guess("example.bitestb", None)[0] == UNLISTED_BOTH, 15)
        types.defaults(types.texture, [UNLISTED_BOTH])
        wait(lambda: opener(UNLISTED_BOTH) == "TextureCraft", 15)
        content.write_bytes(b"BITESTBOTH\0")
        label = f"{UNLISTED_BOTH} (*.bitestb, or by content)"
        ready, _ = project.targets({}, {}, unlisted={"TextureCraft": art})
        project.apply({}, {}, unlisted={"TextureCraft": art})
        record = json.loads(project.record.read_text())
        row = record["types"].get(UNLISTED_BOTH, {})
        sniffed = gio_info(content)
        project.restore()
        Gio.AppInfo.reset_type_associations(UNLISTED_BOTH)
        types.texture.write_text(declared)
        both.unlink()
        subprocess.run(["update-desktop-database", "-q", str(types.system)], check=True)
        subprocess.run(["update-mime-database", str(types.mime)], check=True)
        ok = (ready.get(UNLISTED_BOTH, {}).get("label") == label and row.get("label") == label and
              row.get("magic") is True and label in record["keys"] and row.get("icon", "-") in sniffed)
        check(ok, MORE_TITLES[1] + ("" if ok else f"; review {ready.get(UNLISTED_BOTH, {}).get('label')!r}, row {row}"))
        # PNG while PhotoCraft opens it, and the types outside the list, while TextureCraft's entry is away for a while
        # and PNG's default is no ArtCraft app; then both come back.
        Gio.DesktopAppInfo.new_from_filename(str(photo)).set_as_default_for_type("image/png")
        types.defaults(types.texture, [UNLISTED, UNLISTED_MAGIC])
        wait(lambda: opener("image/png") == "PhotoCraft" and opener(UNLISTED) == opener(UNLISTED_MAGIC) == "TextureCraft",
             15)
        picture.write_bytes(png_square(8))
        project.apply({".png": art, ".pcraft": art}, {}, unlisted={"TextureCraft": art})
        moving = ("image/png", UNLISTED, UNLISTED_MAGIC)
        applied = json.loads(project.record.read_text())["types"]
        labels = sorted([format_label(packs.formats[".png"]), UNLISTED_LABEL, f"{UNLISTED_MAGIC} (by content)"])
        types.texture.unlink()
        subprocess.run(["update-desktop-database", "-q", str(types.system)], check=True)
        Gio.AppInfo.reset_type_associations("image/png")
        wait(lambda: opener(UNLISTED) is None and opener(UNLISTED_MAGIC) is None and opener("image/png") is None, 15)
        away = project.reconcile()
        waiting = json.loads(project.record.read_text())
        # Restore also takes back the types waiting for their app, so it lists them.
        offered = project.restorable()
        icons = [gio_info(types.samples["example.bitestu"]), gio_info(picture)]
        types.texture.write_text(declared)
        subprocess.run(["update-desktop-database", "-q", str(types.system)], check=True)
        types.defaults(types.texture, [UNLISTED, UNLISTED_MAGIC])
        Gio.DesktopAppInfo.new_from_filename(str(photo)).set_as_default_for_type("image/png")
        wait(lambda: opener(UNLISTED) == opener(UNLISTED_MAGIC) == "TextureCraft" and opener("image/png") == "PhotoCraft",
             15)
        returned = project.reconcile()
        again = json.loads(project.record.read_text())
        icons += [gio_info(types.samples["example.bitestu"]), gio_info(picture)]
        try:
            notes = [desktop.BetterIcon.entries_note(None, (), True, getattr(away, "lost", []), ()),
                     desktop.BetterIcon.entries_note(None, (), True, (), getattr(returned, "back", []))]
        except TypeError:
            notes = []
        project.restore()
        cleared = json.loads(project.record.read_text()) == CLEAN
        Gio.AppInfo.reset_type_associations("image/png")
        shown = f"{labels[0]}, {labels[1]} and {labels[2]}"
        want = [f"{shown} files have their own icons back, because their apps no longer open them. Press F5 in open Files windows.",
                f"{shown} files have your pack’s icons again, because their apps open them again. Press F5 in open Files windows."]
        ok = (all(kind in applied for kind in moving) and getattr(away, "lost", None) == labels and
              not any(kind in waiting["types"] for kind in moving) and
              all(kind in waiting.get("suspended", {}) for kind in moving) and offered == sorted({*labels, ".pcraft"}) and
              "bettericon-project-texturecraftfiles-" not in icons[0] and "bettericon-project-png-" not in icons[1] and
              getattr(returned, "back", None) == labels and all(kind in again["types"] for kind in moving) and
              not again.get("suspended") and "bettericon-project-texturecraftfiles-" in icons[2] and
              "bettericon-project-png-" in icons[3] and notes == want and cleared)
        check(ok, MORE_TITLES[2] + ("" if ok else f"; lost {getattr(away, 'lost', None)}, back "
                                                  f"{getattr(returned, 'back', None)}, waiting {sorted(waiting['types'])}, "
                                                  f"offered {offered}, again {sorted(again['types'])}, notes {notes}"))
    finally:
        project.restore()
        Gio.AppInfo.reset_type_associations(UNLISTED_BOTH)
        Gio.AppInfo.reset_type_associations("image/png")
        both.unlink(missing_ok=True)
        content.unlink(missing_ok=True)
        picture.unlink(missing_ok=True)
        types.close()
        shutil.rmtree(lost_data, ignore_errors=True)
        shutil.rmtree(folder)


BEYOND_TITLES = (
    "an added app's key is the ASCII letters and digits of its name in lower case, with app before a leading digit, or for a "
    "name without any its other characters by their numbers, and a name that can be no app's has none, as in the table that "
    "every platform checks",
    "an added app is found by its menu entry's whole name before ArtCraft's own rule, only while it is added, and none "
    "takes an ArtCraft app's name or is past the 64th",
    "the catalog helper is told the added apps' names, one per line, beside ArtCraft's further apps, and whether the lists "
    "show expanded packs",
    "the apps that can be added are the menu's other apps by name, each program once, without BetterIcon itself, ArtCraft's "
    "own apps and uninstallers",
    "a personal pack keeps art for an added app under its key, and for an app that is not added, through an edit and in "
    "the record earlier versions read",
    "an exported ZIP carries such art in Beyond and as <key>-files, and an import reads both by the app's key or name, "
    "from a ZIP and from a folder, while the pack's own folder is for ArtCraft's apps",
    "art for an app that is no longer added stays in the pack, its record and its ZIP, and is the app's again once it is "
    "added")


@group(*BEYOND_TITLES)
def beyond_rules(cat, photo):
    """Apps beyond ArtCraft's without the window: their keys, how their menu entries are found, what the catalog helper
    is told, which apps can be added, and what personal packs keep for them."""
    import catalog as module
    import packs as packs_module
    key = module.custom_key
    user, folder = Path(os.environ["XDG_DATA_HOME"]) / "applications", home / "beyond"
    folder.mkdir()
    entries = {name: user / f"bitest-beyond-{number}.desktop" for number, name in enumerate(
        ("PhotoCraft with Roodini", "Blender", "blender", "Uninstall Blender", "微信"))}

    def found():
        seen = Catalog()
        seen.discover()
        return sorted((e.name, e.craft) for e in seen.entries.values() if e.file in entries.values())
    try:
        long = "a" * 40
        keys = [key(name) for name in ("PhotoCraft with Roodini", "7-Zip File Manager", "Notepad++", "BLENDER", long,
                                       "a" + "é" * 63, "a" + "\U0001f600" * 31 + "é", "1" * 37)]
        # Each character alone gives its letter: the last sigma of a word is the same letter as the others. A name can be
        # composed in two ways.
        others = [key(name) for name in ("微信", "音楽", "微 信!", "Яндекс", "ЯНДЕКС", "ΧΑΡΤΗΣ", "한글", unicodedata.normalize("NFD", "한글"),
                                         "é", "E\u0301", "あ" * 9, "\U0001f98a", "微信2")]
        none = [key(name) for name in ("", " Blender", "Blender ", "\u00a0Blender", "Tab\tbed", "a\u0085b", " 微信", "++", long + "a",
                                       "a" + "é" * 64, "a" + "\U0001f600" * 32, "é" * 65, "1" * 38, None, 5)]
        table = json.loads((TABLES / "app-keys.json").read_text(encoding="utf-8"))["keys"]
        wrong = [(row, key(row["name"])) for row in table if key(row["name"]) != row["key"]]
        ok = (not wrong and len(table) >= 26 and
              keys == ["photocraftwithroodini", "app7zipfilemanager", "notepad", "blender", long, "a", "a", "app" + "1" * 37] and
              others == ["u5faeu4fe1", "u97f3u697d", "u5faeu4fe1", *["u044fu043du0434u0435u043au0441"] * 2,
                         "u03c7u03b1u03c1u03c4u03b7u03c3", *["ud55cuae00"] * 2, "u00e9", "e", "u3042" * 8, "ud83eudd8a", "app2"] and
              not any(none))
        check(ok, BEYOND_TITLES[0] + ("" if ok else f"; {keys}, {others}, {none}, {wrong}"))

        for name, file in entries.items():
            file.write_text("[Desktop Entry]\nType=Application\nName=" + name + "\nExec=/usr/bin/true\nIcon=applications-graphics\n",
                            encoding="utf-8")
        before, own = found(), list(module.CRAFT)
        changed = module.use_custom(["PhotoCraft with Roodini", "Blender", "PhotoCraft", "Photo Craft", "blender", " Odd", "微信", 5])
        same = module.use_custom(["PhotoCraft with Roodini", "Blender", "微信"])
        added, custom = found(), dict(module.CUSTOM)

        def whose(name):
            return module.owner("elsewhere.desktop", name, "/usr/bin/true")
        names = (module.CRAFT[:len(own)] == own, module.CRAFT[len(own):], module.APP_NAMES.get("blender"),
                 module.canonical("PhotoCraft with Roodini"), whose("PhotoCraft with Roodini"),
                 whose("photocraft-with-roodini!"), whose("Blender 4"), module.canonical("Blender"),
                 whose("PhotoCraft Beta"))
        module.use_apps()
        kept = dict(module.CUSTOM) == custom and module.CRAFT[len(own):] == list(custom)
        module.use_custom([f"More {chr(97 + number // 26)}{chr(97 + number % 26)}" for number in range(70)])
        most = len(module.CUSTOM)
        module.use_custom(())
        after = (found(), list(module.CRAFT) == own, dict(module.CUSTOM))
        roodini = ("PhotoCraft with Roodini", "photocraftwithroodini")
        ok = (before == [("PhotoCraft with Roodini", "PhotoCraft")] and changed and not same and
              custom == {"photocraftwithroodini": "PhotoCraft with Roodini", "blender": "Blender", "u5faeu4fe1": "微信"} and
              added == [("Blender", "blender"), roodini, ("blender", "blender"), ("微信", "u5faeu4fe1")] and
              names == (True, ["photocraftwithroodini", "blender", "u5faeu4fe1"], "Blender", "PhotoCraft", "photocraftwithroodini",
                        "PhotoCraft", None, None, "PhotoCraft") and
              kept and most == 64 and after == (before, True, {}))
        check(ok, BEYOND_TITLES[1] + ("" if ok else f"; {before}, {changed}, {same}, {custom}, {added}, {names}, {kept}, {most}, {after}"))

        told, real_run = {}, packs_module.subprocess.run

        def run(command, **kwargs):
            told.update(kwargs.get("env") or {})
            return real_run(command, **kwargs)
        module.use_custom(["PhotoCraft with Roodini", "Blender"])
        with patch.object(packs_module.subprocess, "run", run):
            packs_module.Packs(payload, cat.data)
        named = told.get("BETTERICON_CUSTOM_APPS")
        module.use_custom(())
        with patch.object(packs_module.subprocess, "run", run):
            listing = packs_module.Packs(payload, cat.data)
            unlisted = told.get("BETTERICON_EXPANDED")
            listing.expanded = True
            listing.run("list")
        ok = (named == "PhotoCraft with Roodini\nBlender" and told.get("BETTERICON_CUSTOM_APPS") == "" and
              told.get("BETTERICON_APPS") == "\n".join(module.EXTRA_APPS) and
              (unlisted, told.get("BETTERICON_EXPANDED")) == ("0", "1"))
        check(ok, BEYOND_TITLES[2] + ("" if ok else f"; {named!r}, {told.get('BETTERICON_CUSTOM_APPS')!r}"))

        own_entry = user / module.OWN_ENTRY
        itself = Gio.DesktopAppInfo.new_from_filename(str(own_entry)).get_display_name() if own_entry.is_file() else None
        module.use_custom(["Blender"])
        apps = [one.name for one in module.other_apps(cat.apps_dir, [])]
        module.use_custom(())
        every = [one.name for one in module.other_apps(cat.apps_dir, [])]
        ok = ({"Other app", "PhotoCraft with Roodini", "微信"} <= set(apps) and itself is not None and
              not {"Blender", "blender", "Uninstall Blender", "PhotoCraft", "FilmCraft", itself} & set(apps) and
              apps == sorted(apps, key=lambda name: (name.casefold(), name)) and
              [name for name in every if name.casefold() == "blender"] == ["Blender"] and set(every) - set(apps) == {"Blender"})
        check(ok, BEYOND_TITLES[3] + ("" if ok else f"; added {apps}, none added {every}, itself {itself!r}"))

        module.use_custom(["Blender"])
        packs = Packs(payload, folder / "data")
        a, b, c, d, e = (png_square(64, color) for color in (0x3060c0ff, 0xc06030ff, 0x60c030ff, 0x3030c0ff, 0xc030c0ff))
        made = packs.save("Beyond", "Fixture", {"PhotoCraft": a, "blender": b, "gimp": c}, unlisted={"blender": d, "gimp": e})

        def held(pack_key):
            pack = packs.all[pack_key]
            return [sorted(pack.icons), sorted(pack.unlisted), sorted(pack.beyond), sorted(pack.beyond_files)]
        first = held(made)
        packs.save("Beyond", "Fixture", {**packs.all[made].icons, "FilmCraft": a}, editing=made)
        record = json.loads(packs.record(packs.all[made]).read_text(encoding="utf-8"))
        refused = refusal(lambda: packs.save("No", "Fixture", {"Not An App": a}))
        shas = [*record["icons"].values(), *record.get("unlistedFiles", {}).values()]
        whole = [["FilmCraft", "PhotoCraft", "blender"], ["blender"], ["gimp"], ["gimp"]]
        ok = (first == [["PhotoCraft", "blender"], ["blender"], ["gimp"], ["gimp"]] and held(made) == whole and
              set(record) == {"Name", "Author", "icons", "unlistedFiles"} and
              sorted(record["icons"]) == ["FilmCraft", "PhotoCraft", "blender", "gimp"] and
              sorted(record["unlistedFiles"]) == ["blender", "gimp"] and all(re.fullmatch("[0-9a-f]{64}", sha) for sha in shas) and
              refused == "Unknown ArtCraft app." and packs.all[made].can_apps and packs.all[made].can_files)
        check(ok, BEYOND_TITLES[4] + ("" if ok else f"; {first}, {held(made)}, {sorted(record)}, {refused!r}"))

        out = folder / "Beyond.zip"
        packs.export(packs.all[made], out)
        members = sorted(zipfile.ZipFile(out).namelist())
        again = packs.import_from(out)
        back = packs.all[again]
        same_art = (back.icons["blender"].read_bytes() == b and back.beyond["gimp"].read_bytes() == c and
                    back.unlisted["blender"].read_bytes() == d and back.beyond_files["gimp"].read_bytes() == e)
        hand = packs.import_from(zipped(folder / "Hand.zip", {
            "Beyond/Blender.png": b, "Beyond/7-Zip File Manager.png": c, "FileTypes/Blender_files.png": d,
            "FileTypes/GIMP files.png": e, "Blender.png": a, "Beyond/PhotoCraft.png": a, "Beyond/微信.png": a, "FilmCraft.png": a}))
        unpacked = folder / "Unpacked"
        (unpacked / "Beyond").mkdir(parents=True)
        (unpacked / "FileTypes").mkdir()
        for name, data in {"Beyond/blender.png": b, "FileTypes/gimp-files.png": e, "PhotoCraft.png": a}.items():
            (unpacked / name).write_bytes(data)
        by_folder = packs.import_from(unpacked)
        ok = (members == ["Beyond/blender.png", "Beyond/gimp.png", "FileTypes/blender-files.png", "FileTypes/gimp-files.png",
                          "FilmCraft.png", "PhotoCraft.png", "bettericon-pack.json"] and held(again) == whole and same_art and
              held(hand) == [["FilmCraft", "blender"], ["blender"], ["app7zipfilemanager", "u5faeu4fe1"], ["gimp"]] and
              packs.all[hand].icons["blender"].read_bytes() == b and
              held(by_folder) == [["PhotoCraft", "blender"], [], [], ["gimp"]])
        check(ok, BEYOND_TITLES[5] + ("" if ok else f"; {members}, {held(again)}, {same_art}, {held(hand)}, {held(by_folder)}"))

        module.use_custom(())
        packs.reload()
        off = held(made)
        again_out = folder / "Off.zip"
        packs.export(packs.all[made], again_out)
        packs.save("Beyond", "Fixture", dict(packs.all[made].icons), editing=made)
        stayed = json.loads(packs.record(packs.all[made]).read_text(encoding="utf-8"))
        module.use_custom(["Blender"])
        packs.reload()
        ok = (off == [["FilmCraft", "PhotoCraft"], [], ["blender", "gimp"], ["blender", "gimp"]] and
              sorted(zipfile.ZipFile(again_out).namelist()) == members and
              sorted(stayed["icons"]) == ["FilmCraft", "PhotoCraft", "blender", "gimp"] and
              sorted(stayed.get("unlistedFiles", {})) == ["blender", "gimp"] and held(made) == whole)
        check(ok, BEYOND_TITLES[6] + ("" if ok else f"; {off}, {sorted(stayed['icons'])}, {held(made)}"))
    finally:
        module.use_custom(())
        for file in entries.values():
            file.unlink(missing_ok=True)
        shutil.rmtree(folder, ignore_errors=True)


IDENTITY_TITLES = (
    "a further app whose name has the letters of an added one gets a key of its own, of 40 characters at most, and the "
    "catalog helper is told only the apps whose art a pack names by their letters",
    "an added app is told by its entry's id, by its name and what it runs, and by its name alone once none of its entries is "
    "there: another program with its letters is nobody's, and neither is one of its name that the user did not choose",
    "an app an earlier version saved by its name is remembered by what runs under exactly that name: one program silently, "
    "several with the question which are meant, and with none it stays open until one is there",
    "where the menu entry of such an app is spelled otherwise since, it is the one program with its letters that is no other app's, "
    "and it stays open where several have them",
    "damaged records of the added apps cost nothing but themselves, and what earlier versions read of the settings keeps "
    "its form",
    "Apply and Restore for one of two apps with the same letters leave the other's entry byte for byte as it is, also after a "
    "start, and a check gives a newly installed program with those letters nothing, but the app itself from another package its "
    "icon",
    "an entry an earlier version gave the icon of an added app with the same letters gets its own icon back at the next check, "
    "which says so, and once: Restore for the app finds it until then",
    "an entry whose own icon can't be put back is named, and the next check that can puts it back; one that an update "
    "rewrote meanwhile keeps what the update gave it",
    "packagings go into the names of programs that share one, and the place tells those that are packaged alike",
    "a program file is told by the menu entry that runs it, also where every command is a link to the same program, as with snaps",
    "art for an app with a key of its own stays in the user's pack, its record and its ZIP",
    "an added app whose entry has another id since an update is known by that one from then on, and a further program of its name that "
    "comes later is nobody's. The one it had, when that comes back, and several that come in its place at once are the app, with the "
    "question which are meant",
    "a program of an added app's name that was seen beside it stays nobody's, and gets no icon, once the app's own is gone, as with a "
    "drive that is away",
    "an update that rewrites an app's menu entry and its copy on the Desktop leaves both with the icon after one check, also while the "
    "applied pack has none for the app")


@group(*IDENTITY_TITLES)
def added_identity(cat, photo):
    """Which menu entries an added app is, without the window: programs whose names have the same letters, of one name and
    in several packagings, names saved by earlier versions, and what those themed by mistake."""
    import catalog as module
    import packs as packs_module
    from catalog import Added, command_of, entry_icon
    from dataclasses import replace
    from project_icons import ProjectIcons
    user, system, folder = Path(os.environ["XDG_DATA_HOME"]) / "applications", photo.parent, home / "identity"
    mine, shared = folder / "mine", home.parent / "opt-identity"
    for new in (mine, shared):
        new.mkdir(parents=True)
    made, icons = [], DesktopIcons(folder / "data", user)
    arts = {name: folder / f"{name}.png" for name in ("plus", "plain")}
    for number, file in enumerate(arts.values()):
        file.write_bytes(png_square(64, 0x405060ff + number * 0x20301000))

    def entry(where, name, display, line):
        path = where / name
        path.write_text(f"[Desktop Entry]\nType=Application\nName={display}\nExec={line}\nIcon=applications-graphics\n", encoding="utf-8")
        made.append(path)
        return path

    def seen(*folders):
        """{file name: the app it is} of the fixtures' entries."""
        now = module.discover(user, [str(one) for one in folders])
        return {one.file.name: one.craft for one in now.values() if one.file in made}

    def ids(app):
        return sorted(app.ids), sorted(app.commands), app.ask
    plus_line, plain_line = "/usr/bin/true --plus", "/usr/bin/true --plain"
    plus_runs, plain_runs = ("/usr/bin/true", "--plus"), ("/usr/bin/true", "--plain")
    try:
        long, taken = "a" * 40, {"notepad"}
        keys = [module.free_key("notepad", ()), module.free_key("notepad", taken), module.free_key("notepad", taken | {"notepadalso2"}),
                module.free_key(long, {long})]
        fits = [module.key_fits(*pair) for pair in (("notepad", "Notepad++"), ("notepadalso2", "Notepad"), (keys[3], long),
                                                    ("notepadalso1", "Notepad"), ("notepadalso2", "Notebook"), ("other", "Notepad"))]
        module.use_custom(["Notepad++", "Notepad", unicodedata.normalize("NFD", "한글"), "NOTEPAD"])
        custom, told, real_run = dict(module.CUSTOM), {}, packs_module.subprocess.run

        def run(command, **more):
            told.update(more.get("env") or {})
            return real_run(command, **more)
        with patch.object(packs_module.subprocess, "run", run):
            packs_module.Packs(payload, folder / "told")
        ok = (keys == ["notepad", "notepadalso2", "notepadalso3", "a" * 35 + "also2"] and fits == [True] * 3 + [False] * 3 and
              custom == {"notepad": "Notepad++", "notepadalso2": "Notepad", "ud55cuae00": unicodedata.normalize("NFD", "한글")} and
              told.get("BETTERICON_CUSTOM_APPS") == "Notepad++\n한글")
        check(ok, IDENTITY_TITLES[0] + ("" if ok else f"; {keys}, {fits}, {custom}, {told.get('BETTERICON_CUSTOM_APPS')!r}"))

        plus = entry(system, "bitest.plus.desktop", "Notepad++", plus_line)
        plain = entry(system, "bitest.plain.desktop", "Notepad", plain_line)
        copy = entry(mine, "Copy.desktop", "NOTEPAD++", '"/usr/bin/true" --plus %F')
        third = entry(shared, "third.desktop", "Notepad++", "/usr/bin/true --third")
        shared_id = module.shared_id(shared) + third.name
        app = Added("notepad", "Notepad++", (plus.name,), (plus_runs,))
        module.use_custom(["Notepad++"], [app])
        first = seen(mine, shared)
        files = ProjectIcons(folder / "data", {})._artcraft()
        plus.unlink()
        gone = seen(mine, shared)
        module.use_custom(["Notepad++"], [replace(app, others=(("/usr/bin/true", "--third"),))])
        refused = seen(mine, shared)
        # An entry whose program is gone is one no menu shows any more. One in a folder outside the home folder counts.
        entry(system, plus.name, "Notepad++", "/nonexistent/notepad")
        module.use_custom(["Notepad++"], [app])
        dead = seen(mine, shared)
        module.use_custom(["Notepad++"], [replace(app, ids=(shared_id,), commands=())])
        elsewhere = [module.there(shared_id), seen(mine, shared)]
        # Its name in another language.
        entry(system, plus.name, "Bloc-notes", plus_line)
        module.use_custom(["Notepad++"], [app])
        renamed = seen(mine, shared)
        both = {plus.name: "notepad", copy.name: "notepad"}
        ok = (first == both and files.get(plus.name) == ("notepad", []) and plain.name not in files and
              gone == dead == {copy.name: "notepad", third.name: "notepad"} and refused == {copy.name: "notepad"} and
              elsewhere == [True, {third.name: "notepad"}] and renamed == both)
        check(ok, IDENTITY_TITLES[1] + ("" if ok else f"; {first}, {files}, gone {gone}, refused {refused}, dead {dead}, "
                                                      f"elsewhere {elsewhere}, renamed {renamed}"))

        # What 1.39 to 1.41 saved: names alone.
        entry(system, plus.name, "Notepad++", plus_line)
        module.use_custom(["Notepad++", "Absent"])
        one = module.settled(user, [str(mine)])
        module.use_custom(["Notepad++", "Absent"], one or ())
        again = module.settled(user, [str(mine)])
        module.use_custom(["Notepad++", "Absent"])
        several = module.settled(user, [str(mine), str(shared)])
        entry(system, "bitest.absent.desktop", "Absent", "/usr/bin/true --absent")
        module.use_custom(["Notepad++", "Absent"], one or ())
        later = module.settled(user, [str(mine)])
        entry(system, plus.name, "Notepad++", "/usr/bin/true --moved")
        module.use_custom(["Notepad++"], one or ())
        moved = module.settled(user, [str(mine)])
        third_runs = ("/usr/bin/true", "--third")
        ok = (one is not None and [ids(app) for app in one] == [([plus.name], [plus_runs], False), ([], [], False)] and again is None and
              several is not None and ids(several[0]) == (sorted([plus.name, shared_id]), [plus_runs, third_runs], True) and
              later is not None and [ids(app)[0] for app in later] == [[plus.name], ["bitest.absent.desktop"]] and
              moved is not None and moved[0].commands == (("/usr/bin/true", "--moved"), plus_runs))
        check(ok, IDENTITY_TITLES[2] + ("" if ok else f"; one {one}, again {again}, several {several}, later {later}, moved {moved}"))
        entry(system, plus.name, "Notepad++", plus_line)

        runs = ("/usr/bin/true", "--logi")
        logi = entry(system, "bitest.logi.desktop", "Logi Options", "/usr/bin/true --logi")
        module.use_custom(["Logi Options+"])
        spelled = module.settled(user, [str(mine)])
        extra = entry(mine, "Logi.desktop", "LOGI Options!", "/usr/bin/true --logi %U")
        twice = module.settled(user, [str(mine)])
        other = entry(system, "bitest.logi2.desktop", "Logi-Options", "/usr/bin/true --logi2")
        unsure = module.settled(user, [str(mine)])
        other.unlink()
        module.use_custom(["Logi Options+", "Logi Options"], [Added("logioptionsalso2", "Logi Options", (logi.name,), (runs,))])
        anothers = module.settled(user, [str(mine)])
        module.use_custom(["Logi Options+"], spelled or ())
        known = [seen(mine).get(logi.name), module.settled(user, [])]
        for gone_now in (logi, extra):
            gone_now.unlink()
        ok = (spelled is not None and [ids(app) for app in spelled] == [([logi.name], [runs], False)] and spelled[0].name == "Logi Options+" and
              twice is not None and logi.name in twice[0].ids and (twice[0].commands, twice[0].ask) == ((runs,), False) and
              unsure is None and anothers is None and known == ["logioptions", None])
        check(ok, IDENTITY_TITLES[3] + ("" if ok else f"; {spelled}, twice {twice}, unsure {unsure}, another's {anothers}, known {known}"))

        saved = Catalog()
        saved.config = folder / "preferences.json"
        records = [replace(app, others=(third_runs,)), Added("notepadalso2", "Notepad", (plain.name,), (plain_runs,), True)]
        saved.update(beyondArtCraft=True, customApps=["Notepad++", "Notepad"], addedApps=module.saved_records(records))
        held = module.read_preferences(saved.config)
        broken = [5, {}, dict(key="Notepad", name="Notepad++", ids=[], commands=[]), dict(key="notepad", name="Notepad++", ids=[5], commands=[]),
                  dict(key="notepad", name="Notepad++", ids=[], commands=[[]]), dict(key="notepad", name=5, ids=[], commands=[]),
                  dict(key="notepad", name="Notepad++", ids=[], commands=[], others="x")]
        saved.update(addedApps=broken + held["addedApps"][1:])
        part = module.added_records(module.read_preferences(saved.config)["addedApps"])
        module.use_custom(held["customApps"], part)
        names = dict(module.CUSTOM)
        # Byte strings that are no UTF-8 can't be saved.
        odd = module.saved_records([replace(app, ids=("bad\udcff.desktop", plus.name), commands=(("/opt/\udcff",), plus_runs))])
        ok = (module.added_records(held["addedApps"]) == records and held["customApps"] == ["Notepad++", "Notepad"] and
              all(isinstance(name, str) for name in held["customApps"]) and part == records[1:] and
              [module.added_records(value) for value in (None, 5, "x", {}, broken)] == [[]] * 5 and
              names == {"notepad": "Notepad++", "notepadalso2": "Notepad"} and
              odd == [dict(key="notepad", name="Notepad++", ids=[plus.name], commands=[list(plus_runs)])])
        check(ok, IDENTITY_TITLES[4] + ("" if ok else f"; {held}, {part}, {names}, {odd}"))

        def plan(art, restore=False, only=None):
            return icons.review(module.discover(user, []), art, restore, only)
        own, other = user / "bitest.own-plus.desktop", user / "bitest.own-plain.desktop"
        for path in (plus, plain):
            path.unlink()
        entry(user, own.name, "Notepad++", plus_line)
        entry(user, other.name, "Notepad", plain_line)
        bytes_of = {path: path.read_bytes() for path in (own, other)}
        module.use_custom(["Notepad++"], [Added("notepad", "Notepad++", (own.name,), (plus_runs,))])
        icons.apply(plan({"notepad": arts["plus"]}))
        alone = own.read_bytes() != bytes_of[own] and other.read_bytes() == bytes_of[other]
        pair = [Added("notepad", "Notepad++", (own.name,), (plus_runs,)), Added("notepadalso2", "Notepad", (other.name,), (plain_runs,))]
        saved.update(customApps=[one.name for one in pair], addedApps=module.saved_records(pair), appliedPack="Fixture/Pack")
        # As the next start reads them.
        held = module.read_preferences(saved.config)
        module.use_custom(held["customApps"], module.added_records(held["addedApps"]))
        icons.apply(plan({"notepadalso2": arts["plain"]}))
        themed = [entry_icon(path.read_bytes()) for path in (own, other)]
        icons.apply(plan({}, True, "notepad"))
        one_back = own.read_bytes() == bytes_of[own] and entry_icon(other.read_bytes()) == themed[1]
        icons.apply(plan({}, True, "notepadalso2"))
        # A program that is installed while Notepad++ is added and its icon applied.
        module.use_custom(["Notepad++"], pair[:1])
        other.unlink()
        fresh = dict(config=saved.config, pack="Fixture/Pack", icons={"notepad": str(arts["plus"])})
        icons.sync(fresh)
        entry(user, other.name, "Notepad", plain_line)
        synced = icons.sync(fresh)
        quiet = other.read_bytes() == bytes_of[other] and not synced.themed and not icons._records()
        # The app is uninstalled and comes back as a Flatpak.
        flatpak, moved = folder / "flatpak", user / "org.bitest.NotepadPlus.desktop"
        flatpak.symlink_to("/usr/bin/true")
        own.unlink()
        entry(user, moved.name, "Notepad++", f"{flatpak} run org.bitest.NotepadPlus")
        again = icons.sync(fresh)
        followed = again.themed == ["Notepad++"] and Path(entry_icon(moved.read_bytes())).read_bytes() == arts["plus"].read_bytes()
        icons.apply(plan({}, True, "notepad"))
        moved.unlink()
        own.write_bytes(bytes_of[own])
        icons.sync(fresh)
        icons.apply(plan({}, True, "notepad"))
        ok = (alone and [Path(icon).read_bytes() == art.read_bytes() for icon, art in zip(themed, arts.values())] == [True, True] and
              one_back and other.read_bytes() == bytes_of[other] and quiet and followed and own.read_bytes() == bytes_of[own])
        check(ok, IDENTITY_TITLES[5] + ("" if ok else f"; {alone}, {themed}, {one_back}, {synced}, {quiet}, {again}"))

        def mistaken():
            """Notepad with Notepad++'s icon, as an earlier version left it, and the settings settled since."""
            module.use_custom(["Notepad"])
            icons.apply(plan({"notepad": arts["plus"]}))
            module.use_custom(["Notepad++"], pair[:1])
        mistaken()
        wrong = Path(entry_icon(other.read_bytes())).read_bytes() == arts["plus"].read_bytes()
        found = [str(path) for path, how, _ in plan({}, True, "notepad") if how == "Restore"]
        first, second = icons.sync(fresh), icons.sync(fresh)
        note = desktop.BetterIcon.entries_note(first)
        # A copy of a system entry goes, and the system's own shows again.
        other.unlink()
        entry(system, plain.name, "Notepad", plain_line)
        mistaken()
        copied = (user / plain.name).is_file()
        third_check = icons.sync(fresh)
        # One of its name that the user did not choose.
        entry(user, other.name, "Notepad++", f"{flatpak} run org.bitest.Notepad")
        module.use_custom(["Notepad++"])
        icons.apply([item for item in plan({"notepad": arts["plus"]}) if item[0] == other])
        module.use_custom(["Notepad++"], pair[:1])
        unchosen = icons.sync(fresh)
        several = desktop.BetterIcon.entries_note(module.Synced(returned=[
            ("Notepad", "Notepad++"), ("Notepad.", "Notepad++"), ("Notepad", "Notepad++"), ("Notepad++ (snap)", "")]))
        ok = (wrong and found == [str(other)] and first.returned == [("Notepad", "Notepad++")] and first.changed and
              several == ("Notepad and Notepad. have their own icons back: BetterIcon had taken them for Notepad++. "
                          "Notepad++ (snap) has its own icon back.") and
              note == "Notepad has its own icon back: BetterIcon had taken it for Notepad++." and not second.changed and
              copied and not (user / plain.name).exists() and third_check.returned == [("Notepad", "Notepad++")] and
              unchosen.returned == [("Notepad++ (Flatpak)", "")] and
              desktop.BetterIcon.entries_note(unchosen) == "Notepad++ (Flatpak) has its own icon back." and
              entry_icon(other.read_bytes()) == "applications-graphics" and not icons._records())
        check(ok, IDENTITY_TITLES[6] + ("" if ok else f"; {wrong}, {found}, {first}, {note!r}, {second}, {copied}, {third_check}, {unchosen}"))

        entry(user, other.name, "Notepad", plain_line)
        plain.unlink()
        mistaken()
        real_atomic = module.atomic

        def full(path, *rest):
            if Path(path) == other:
                raise OSError(28, "No space left on device")
            return real_atomic(path, *rest)
        with patch.object(module, "atomic", full):
            failed = icons.sync(fresh)
        still = entry_icon(other.read_bytes()) != "applications-graphics" and str(other) in icons._records()
        icons.sync(fresh)
        finished = other.read_bytes() == bytes_of[other] and not icons._records()
        mistaken()
        entry(user, other.name, "Notepad", plain_line + " --2")
        rewritten = other.read_bytes()
        kept = icons.sync(fresh)
        ok = ([name for name, _ in failed.failed] == ["Notepad"] and "Notepad" in failed.note and still and finished and
              other.read_bytes() == rewritten and not kept.returned and not kept.updated and not icons._records())
        check(ok, IDENTITY_TITLES[7] + ("" if ok else f"; {failed}, {still}, {finished}, {kept}"))

        def told_as(*lines):
            return module.told_apart([(command_of(line), folder / f"{number}.desktop") for number, line in enumerate(lines)])
        app_image = home / "Apps/Krita-5.AppImage"
        apart = [told_as("/usr/bin/true", "/x/flatpak run --command=a --file-forwarding org.x.App @@u %U @@", "env A=b /snap/bin/app %U"),
                 told_as("/usr/bin/true", "/opt/x/true"), told_as("/usr/bin/true", "/usr/bin/true --safe-mode"),
                 told_as("/x/flatpak run org.x.App", "/x/flatpak run --branch=beta org.x.App.Beta"),
                 told_as(str(app_image), str(app_image.with_name("Krita-6.appimage"))), told_as("/usr/bin/true", "'")]
        where = [module.described(command_of(line), folder / "x.desktop") for line in ("/x/flatpak run org.x.App @@ %F @@", "/snap/bin/app %U", str(app_image), "'")]
        same = [command_of(line) for line in ("/x/flatpak run --file-forwarding org.x.App @@u %U @@", "/x/flatpak run org.x.App")]
        # As Settings and the question of Remove name them.
        module.use_custom(["Krita"] * 3, [Added(key, "Krita", (key + ".desktop",), (command,)) for key, command in (
            ("krita", (str(app_image),)), ("kritaalso2", (str(home / "Games/Krita.AppImage"),)), ("kritaalso3", ("/x/flatpak", "run", "org.kde.krita")))])
        named = [module.APP_NAMES[key] for key in module.CUSTOM]
        ok = (named == ["Krita (AppImage, ~/Apps)", "Krita (AppImage, ~/Games)", "Krita (Flatpak)"] and
              apart == [[("", ""), ("Flatpak", ""), ("snap", "")], [("", "/usr/bin"), ("", "/opt/x")],
                        [("", "/usr/bin/true"), ("", "/usr/bin/true --safe-mode")], [("Flatpak", "org.x.App"), ("Flatpak", "org.x.App.Beta")],
                        [("AppImage", "~/Apps/Krita-5.AppImage"), ("AppImage", "~/Apps/Krita-6.appimage")],
                        [("", "/usr/bin"), ("", "~/identity/1.desktop")]] and
              where == ["Flatpak, org.x.App", "snap, /snap/bin/app", "AppImage, ~/Apps/Krita-5.AppImage", "~/identity/x.desktop"] and
              same[0] == same[1] == ("/x/flatpak", "run", "org.x.App"))
        check(ok, IDENTITY_TITLES[8] + ("" if ok else f"; {named}, {apart}, {where}, {same}"))

        # Snaps' commands: links to one program, which starts the snap of the name it is called by.
        links = folder / "bin"
        links.mkdir()
        for name in ("one", "two"):
            (links / name).symlink_to("/usr/bin/true")
            entry(user, f"bitest.{name}.desktop", f"Bitest {name}", f"{links / name} %U")
        module.use_custom(())

        def run_by(name):
            return [one.name for one in module.program_entries(user, links / name) if one.name.startswith("Bitest")]
        with patch.object(module, "SNAP_COMMAND", re.compile(re.escape(str(links)) + "/")):
            snaps = [run_by("one"), run_by("two")]
        plainly = run_by("one")
        ok = snaps == [["Bitest one"], ["Bitest two"]] and plainly == ["Bitest one", "Bitest two"]
        check(ok, IDENTITY_TITLES[9] + ("" if ok else f"; {snaps}, {plainly}"))

        module.use_custom([one.name for one in pair], pair)
        packs = Packs(payload, folder / "packs")
        pack = packs.save("Identity", "Fixture", {"notepad": arts["plus"], "notepadalso2": arts["plain"]})
        out = folder / "Identity.zip"
        packs.export(packs.all[pack], out)
        members, again = sorted(zipfile.ZipFile(out).namelist()), packs.import_from(out)
        back = packs.all[again]
        ok = (all({key: path.read_bytes() for key, path in one.icons.items()} ==
                  {"notepad": arts["plus"].read_bytes(), "notepadalso2": arts["plain"].read_bytes()} for one in (packs.all[pack], back)) and
              members == ["Beyond/notepad.png", "Beyond/notepadalso2.png", "bettericon-pack.json"] and
              module.beyond_key("notepadalso2"))
        check(ok, IDENTITY_TITLES[10] + ("" if ok else f"; {members}, {sorted(back.icons)}"))

        def settle():
            """What the app does after every check. Returns the app as it is remembered then, and whether that was new."""
            apps = module.settled(user, [str(mine)])
            if apps is not None:
                module.use_custom([one.name for one in apps], apps)
            return *ids(module.added_apps()["bitestfox"]), apps is not None

        def fox(number):
            return entry(user, f"bitest.fox-{number}.desktop", "Bitest Fox", f"/usr/bin/true --{number}")
        runs = {number: ("/usr/bin/true", f"--{number}") for number in range(1, 7)}
        foxes = {1: fox(1)}
        module.use_custom(["Bitest Fox"], [Added("bitestfox", "Bitest Fox", (foxes[1].name,), (runs[1],))])
        steps = [settle()]
        foxes[1].unlink()
        foxes[2] = fox(2)
        steps += [seen(), settle()]
        foxes[3] = fox(3)
        steps += [seen(), [one.ids for one in module.other_apps(user) if one.name == "Bitest Fox"], settle()]
        fox(1)
        steps += [seen(), settle()]
        for number in (1, 2, 3):
            foxes[number].unlink()
        foxes.update({number: fox(number) for number in (4, 5)})
        steps.append(settle())
        name = {number: file.name for number, file in foxes.items()}
        both = [name[1], name[2]], [runs[1], runs[2]], True
        want = [([name[1]], [runs[1]], False, False), {name[2]: "bitestfox"}, (*both, True),
                {name[2]: "bitestfox"}, [[name[3]]], (*both, True), {name[1]: "bitestfox", name[2]: "bitestfox"}, (*both, False),
                ([name[number] for number in (1, 2, 4, 5)], [runs[number] for number in (1, 2, 4, 5)], True, True)]
        check(steps == want, IDENTITY_TITLES[11] + ("" if steps == want else f"; {steps}"))

        # The app's program is on a drive. Another program of its name is installed beside it.
        for number in (4, 5):
            foxes[number].unlink()
        drive = folder / "drive"
        drive.symlink_to("/usr/bin/true")
        own_fox = entry(user, "bitest.fox-drive.desktop", "Bitest Fox", str(drive))
        module.use_custom(["Bitest Fox"], [Added("bitestfox", "Bitest Fox", (own_fox.name,), ((str(folder.resolve() / "drive"),),))])
        hunting = dict(fresh, icons={"bitestfox": str(arts["plus"])})
        icons.apply(plan({"bitestfox": arts["plus"]}))
        icons.sync(hunting)
        beside = fox(6)
        plain_fox = beside.read_bytes()
        steps = [icons.sync(hunting).themed, settle()[3], settle()[3]]
        drive.unlink()
        away = icons.sync(hunting)
        steps += [away.themed, away.removed, seen(), settle()[3], beside.read_bytes() == plain_fox]
        drive.symlink_to("/usr/bin/true")
        steps += [seen(), icons.sync(hunting).returned]
        want = [[], True, False, [], [], {}, False, True, {own_fox.name: "bitestfox"}, []]
        check(steps == want, IDENTITY_TITLES[12] + ("" if steps == want else f"; {steps}"))
        icons.apply(plan({}, True, "bitestfox"))
        beside.unlink()

        saved.update(folders=[str(mine)])
        steps = []
        for applied in ({"bitestfox": str(arts["plus"])}, {"notepad": str(arts["plain"])}):
            pair_of = [entry(where, "bitest.fox-tools.desktop", "Bitest Fox", "/usr/bin/true --tools-1") for where in (user, mine)]
            module.use_custom(["Bitest Fox"], [Added("bitestfox", "Bitest Fox", (pair_of[0].name,), (("/usr/bin/true", "--tools-1"),))])
            icons.apply(icons.review(module.discover(user, [str(mine)]), {"bitestfox": arts["plus"]}))
            for path in pair_of:
                entry(path.parent, path.name, "Bitest Fox", "/usr/bin/true --tools-2")
            synced = icons.sync(dict(fresh, icons=applied))
            shows = [Path(entry_icon(path.read_bytes())).is_file() for path in pair_of]
            steps.append([shows, synced.updated, synced.returned, sorted(icons._records()) == sorted(map(str, pair_of))])
            icons.apply(icons.review(module.discover(user, [str(mine)]), {}, True))
        want = [[[True, True], ["Bitest Fox"] * 2, [], True]] * 2
        check(steps == want, IDENTITY_TITLES[13] + ("" if steps == want else f"; {steps}"))
    finally:
        module.use_custom(())
        for path in made:
            path.unlink(missing_ok=True)
            (user / path.name).unlink(missing_ok=True)
        shutil.rmtree(folder, ignore_errors=True)
        shutil.rmtree(shared, ignore_errors=True)


BLEND, RUNS, PROGRAM = "application/x-bitest-blend", "application/x-bitest-run", "application/x-bitest-program"
BLEND_LABEL = BLEND + " (*.bitestb, *.bitestc)"
BEYOND_TYPE_TITLES = (
    "the catalog helper gives an added app's art among a pack's own, and names it apart for an app that is not added",
    "an added app's <key>-files art draws the file types that app opens by default, with all their globs, and never a "
    "type the system runs nor a listed format the app opens",
    "a check gives an added app's file types nothing by itself, and takes their icon away while the app is not added",
    "an app that leaves BetterIcon gives its file types their own icons back for good, and the other file types keep "
    "theirs",
    "the file types that another program opens are not an added app's, although its name has the same letters")


@group(*BEYOND_TYPE_TITLES)
def beyond_types(cat, photo, packs):
    """The file types of an app the user added, with private MIME types, a fixture app that opens them and a fixture
    pack that the real catalog helper lists."""
    import catalog as module
    from project_icons import NS, ProjectIcons, opener, runs
    folder, system = home / "beyond-types", photo.parent
    folder.mkdir()
    mime = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "mime"
    existed = mime.exists()
    (mime / "packages").mkdir(parents=True, exist_ok=True)
    package, entry = mime / "packages/bettericon-test-beyond.xml", system / "zz.bitest.blender.desktop"
    art, files_art, photo_art = (png_square(64, color) for color in (0x208040ff, 0x804020ff, 0x204080ff))
    listed = folder / "pcraft.png"
    listed.write_bytes(photo_art)
    project = ProjectIcons(cat.data, packs.formats)
    png = Gio.content_type_guess("example.png", None)[0]
    declared = [BLEND, RUNS, PROGRAM, png]

    def recorded():
        return json.loads(project.record.read_text())
    try:
        package.write_text(
            f'<?xml version="1.0" encoding="utf-8"?>\n<mime-info xmlns="{NS}">'
            f'<mime-type type="{BLEND}"><comment>Blend test</comment><glob pattern="*.bitestb"/><glob pattern="*.bitestc"/>'
            f'</mime-type><mime-type type="{RUNS}"><comment>Run test</comment><glob pattern="*.bitestr"/>'
            f'<glob pattern="*.run"/></mime-type><mime-type type="{PROGRAM}"><comment>Program test</comment>'
            '<sub-class-of type="application/x-executable"/><glob pattern="*.bitestp"/></mime-type></mime-info>\n')
        subprocess.run(["update-mime-database", str(mime)], check=True)
        entry.write_text("[Desktop Entry]\nType=Application\nName=Blender\nExec=/usr/bin/true %F\nMimeType=" +
                         ";".join(declared) + ";\n")
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        wait(lambda: Gio.content_type_guess("example.bitestb", None)[0] == BLEND and
             Gio.content_type_is_a(PROGRAM, "application/x-executable"), 15)
        Unlisted.defaults(entry, declared)
        base = "Craft-Icons-Bitest"
        published = [(f"{base}/More/PhotoCraft.png", f"{base}/More/PhotoCraft.png", photo_art),
                     (f"{base}/More/Beyond/blender.png", f"{base}/More/Beyond/Blender.png", art),
                     (f"{base}/More/FileTypes/blender-files.png", f"{base}/More/FileTypes/Blender-files.png", files_art)]
        resources, data = helper_fixture(folder / "helper", published, [f"{base}/More"])
        apart = Packs(resources, data).all[f"{base}/More"]
        module.use_custom(["Blender"])
        # GIO reads new desktop entries a moment after they appear.
        wait(lambda: opener(BLEND) == "blender" and opener(png) == "blender", 15)
        pack = Packs(resources, data).all[f"{base}/More"]
        ok = ([sorted(apart.icons), sorted(apart.unlisted), sorted(apart.app_files)] == [["PhotoCraft"], [], []] and
              {name: path and path.read_bytes() for name, path in apart.beyond.items()} == {"blender": art} and
              {name: path and path.read_bytes() for name, path in apart.beyond_files.items()} == {"blender": files_art} and
              [sorted(pack.icons), sorted(pack.unlisted), sorted(pack.app_files), pack.beyond, pack.beyond_files] ==
              [["PhotoCraft", "blender"], ["blender"], ["blender"], {}, {}] and
              pack.icons["blender"].read_bytes() == art and pack.unlisted["blender"].read_bytes() == files_art)
        check(ok, BEYOND_TYPE_TITLES[0] + ("" if ok else f"; not added {sorted(apart.icons)}, {apart.beyond}, {apart.beyond_files}; "
                                                         f"added {sorted(pack.icons)}, {sorted(pack.unlisted)}, {pack.beyond}"))

        ready, _ = project.targets(pack.documents, pack.app_files, unlisted=pack.unlisted)
        row, opened = ready.get(BLEND, {}), [opener(kind) for kind in declared]
        project.apply(pack.documents, pack.app_files, unlisted=pack.unlisted)
        stored = recorded()["types"].get(BLEND, {})
        ok = (sorted(ready) == [BLEND] and row.get("label") == BLEND_LABEL and row.get("app") == "blender" and
              opened == ["blender"] * 4 and runs(RUNS, ["*.bitestr", "*.run"]) and runs(PROGRAM, ["*.bitestp"]) and
              not runs(BLEND, ["*.bitestb", "*.bitestc"]) and sorted(recorded()["types"]) == [BLEND] and
              stored.get("icon", "").startswith("bettericon-project-blenderfiles-") and stored.get("opener") == "blender" and
              stored.get("unlisted") and stored.get("patterns") == ["*.bitestb", "*.bitestc"])
        check(ok, BEYOND_TYPE_TITLES[1] + ("" if ok else f"; ready {sorted(ready)}, row {row}, opened {opened}, record {stored}"))

        module.use_custom(["Blender!"])
        others = [opener(BLEND), project._artcraft().get(entry.name), sorted(project.targets({}, {}, unlisted=pack.unlisted)[0])]
        module.use_custom(["Blender"])
        ok = others == [None, None, []] and opener(BLEND) == "blender"
        check(ok, BEYOND_TYPE_TITLES[4] + ("" if ok else f"; {others}"))

        project.restore()
        module.use_custom(())
        project.apply({".pcraft": listed}, {}, installed=["PhotoCraft"])
        module.use_custom(["Blender"])
        fresh = dict(documents={".pcraft": listed}, apps={}, unlisted={"blender": pack.unlisted["blender"]},
                     installed=["PhotoCraft", "blender"])
        arrived = project.reconcile(fresh=fresh)
        quiet = (arrived.added, BLEND in recorded()["types"])
        project.apply({".pcraft": listed}, {}, installed=["PhotoCraft", "blender"], unlisted={"blender": pack.unlisted["blender"]})
        applied = sorted(recorded()["types"])
        module.use_custom(())
        away = project.reconcile()
        waiting = (away.lost, BLEND in recorded()["types"], BLEND in recorded().get("suspended", {}))
        module.use_custom(["Blender"])
        again = project.reconcile()
        ok = (quiet == ([], False) and BLEND in applied and len(applied) == 2 and waiting == ([BLEND_LABEL], False, True) and
              again.back == [BLEND_LABEL] and BLEND in recorded()["types"])
        check(ok, BEYOND_TYPE_TITLES[2] + ("" if ok else f"; {quiet}, {applied}, {waiting}, {again.back}"))

        project.leave(["blender"])
        left = recorded()
        later = project.reconcile(fresh=fresh)
        ok = (BLEND not in left["types"] and BLEND not in left.get("suspended", {}) and len(left["types"]) == 1 and
              BLEND_LABEL not in left["keys"] and not later.added and recorded()["types"] == left["types"] and
              "suspended" not in recorded())
        check(ok, BEYOND_TYPE_TITLES[3] + ("" if ok else f"; {sorted(left['types'])}, {left.get('suspended')}, {left['keys']}, {later.added}"))
    finally:
        module.use_custom(())
        project.restore()
        for kind in declared:
            Gio.AppInfo.reset_type_associations(kind)
        entry.unlink(missing_ok=True)
        package.unlink(missing_ok=True)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        if existed:
            subprocess.run(["update-mime-database", str(mime)], check=True)
        else:
            shutil.rmtree(mime)
        shutil.rmtree(folder, ignore_errors=True)


IMPORT_TITLES = (
    "a WebP over 16 MB in an imported pack is named as too large, also beside a PNG twin over 16 MB",
    "a failed import names the item and the cause as the README quotes them, and a chosen animated file asks for a "
    "still image")


@group(*IMPORT_TITLES)
def import_texts(packs):
    """The texts of a failed import (spec T3): the item and the cause, a size cause for a valid WebP over 16 MB, and
    for one chosen file the cause alone, asking for a still image after an animated one."""
    folder = home / "import-texts"
    folder.mkdir()

    def refused(name, members):
        path = folder / name
        with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as archive:
            for member, data in members.items():
                archive.writestr(member, data)
        return refusal(lambda: packs.import_from(path))
    try:
        # A valid WebP with 17 MB of padding after its image, which the byte rule allows: libwebp reads it as 32 × 32.
        padding = b"\0" * (17 * 1024 * 1024)
        big = [refused("Big.zip", {"PhotoCraft.webp": WEBP["A2"] + padding}),
               refused("Big twins.zip", {"PhotoCraft.webp": WEBP["A2"] + padding,
                                         "PhotoCraft.png": WEBP["A16"] + padding})]
        check(big == ["PhotoCraft: An icon exceeds 16 MB."] * 2, IMPORT_TITLES[0] + ("" if big == [
            "PhotoCraft: An icon exceeds 16 MB."] * 2 else f"; {big}"))
        animated = folder / "Animated.webp"
        animated.write_bytes(WEBP["A3"])
        texts = [refused("Animated.zip", {"PhotoCraft.webp": WEBP["A3"]}),
                 refused("Files.zip", {"FileTypes/PhotoCraft-files.webp": WEBP["A12"]}),
                 refused("Format.zip", {"FileTypes/pcraft.webp": WEBP["A8"]}),
                 refusal(lambda: packs.save("Animated", "Fixture", {"PhotoCraft": animated}))]
        want = ["PhotoCraft: " + C1 + " Choose a still image.", "PhotoCraft files: " + C2, ".pcraft: " + C2,
                C1 + " Choose a still image."]
        check(texts == want, IMPORT_TITLES[1] + ("" if texts == want else f"; {texts}"))
    finally:
        shutil.rmtree(folder)


WEBP_APPLY_TITLES = (
    "choosing a WebP app pack converts nothing and writes no PNG copy, and the status line names up to three left-out "
    "apps with the first one's cause",
    "Apply icons converts the WebP icons of a pack that came without being chosen in the list on the worker, once "
    "each, before its review, and a cancelled review leaves no PNG copy behind")


@group(*WEBP_APPLY_TITLES)
def webp_apply(app, js, answer_review, reviewed):
    """WebP app packs through the app: a pack chosen in the list, and one that came as the offer's downloads and the
    download at start bring a chosen pack, without select_pack. Every conversion is counted with its thread."""
    import threading
    import webp
    folder = home / "webp-apply"
    folder.mkdir()

    def row(name, art):
        where = folder / name
        where.mkdir()
        icons = {}
        for craft, data in art.items():
            (where / f"{craft}.webp").write_bytes(data)
            icons[craft] = str(where / f"{craft}.webp")
        return dict(ID=f"Craft-Icons-Bitest/{name}", Name=name, Author="Bitest", Status="Downloaded", Icons=icons,
                    FileIcons={}, AppFileIcons={}, CanApps=True, CanFiles=False, HasPreview=False, HasFilePreview=False)
    left = dict(AniCraft=WEBP["A12"], CADCraft=WEBP["A8"], DeckCraft=WEBP["A3"], GridCraft=WEBP["A10"],
                LightCraft=WEBP["A11"])
    # The arrived pack's images were never applied in this run (webp_published applied A2 and A13), so Apply must make
    # their PNG copies; the chosen pack's PhotoCraft image was not either.
    chosen = row("WebP chosen", {"PhotoCraft": WEBP["A14"], "FilmCraft": WEBP["A13"], **left})
    arrived = row("WebP arrived", {"PhotoCraft": WEBP["A1"], "FilmCraft": WEBP["A4"]})
    # The PNG copies Apply writes, named by each WebP file's checksum.
    made = {craft: app.icons.assets / (sha(Path(arrived["Icons"][craft])) + ".png") for craft in ("PhotoCraft", "FilmCraft")}
    previous = {name: app.catalog.prefs.get(name) for name in ("selected", "appliedPack", "appliedArt", "restored")}
    rows, real, converted = list(app.packs.rows), webp.png, []

    def counted(data):
        converted.append(threading.current_thread() is threading.main_thread())
        return real(data)

    def copies():
        return set(app.icons.assets.glob("*")) if app.icons.assets.is_dir() else set()
    before = copies()
    picked = first = second = None
    status = applied = None
    icons = {}
    try:
        app.packs.use_catalog(rows + [chosen, arrived])
        app.render()
        with patch("webp.png", counted):
            app.select_pack(chosen["ID"], "apps")
            wait(lambda: not app.catalog_busy, 60)
            picked, status = (list(converted), copies() - before), app.status
            converted.clear()
            # As the offer and the download at start leave a chosen pack: on the computer, never picked in the list.
            app.catalog.update(selected=arrived["ID"])
            app.render()
            asked = len(reviewed)
            answer_review(Gtk.ResponseType.CANCEL)
            js("el('apply').click();true")
            wait(lambda: len(reviewed) == asked + 1 and not app.popup.native and not app.catalog_busy, 60)
            first = (list(converted), copies() - before)
            converted.clear()
            answer_review(Gtk.ResponseType.OK)
            js("el('apply').click();true")
            wait(lambda: len(reviewed) == asked + 2 and not app.popup.native and not app.catalog_busy, 60)
            second, applied = (list(converted), copies() - before), app.status
        app.catalog.discover()
        icons = {entry.craft: entry.info.get_string("Icon") for entry in app.catalog.entries.values()}
    finally:
        with patch.object(app, "confirm", lambda *_: True):
            app.review(True, None)
        app.packs.use_catalog(rows)
        app.catalog.update(**previous)
        app.catalog.discover()
        shutil.rmtree(folder)
        app.status = ""
        app.render()
    # GitHub has no such pack, so its files can't be downloaded again either.
    want = ("Left out: AniCraft, CADCraft, DeckCraft and 2 more. " + C2 +
            " BetterIcon couldn’t download it again: this pack is no longer available to download.")
    ok = picked == ([], set()) and status == want
    check(ok, WEBP_APPLY_TITLES[0] + ("" if ok else f"; conversions and new copies {picked}, status {status!r}"))
    ok = (first == ([False, False], set()) and second == ([False, False], set(made.values())) and
          all(icons.get(craft) == str(path) for craft, path in made.items()) and applied == "2 apps have WebP arrived’s icons.")
    check(ok, WEBP_APPLY_TITLES[1] + ("" if ok else f"; cancelled {first}, applied {second}, icons {icons}, "
                                                    f"status {applied!r} (True: on the main thread)"))


LIVE_TITLES = (
    "a file type another program makes TextureCraft's while the Apply file icons review is open is not themed: Apply "
    "writes nothing and shows the review again, now listing that type with its globs",
    "a default app another program changes in the user's list of default applications sets off a check, which takes "
    "the pack's icon from a file type outside the list within seconds and gives it back once TextureCraft is its "
    "default again, and the status line says so",
    "where such a type changes each time the question is open, no icon changes and the status line says what to choose again")


@group(*LIVE_TITLES)
def unlisted_live(app, settle, js):
    """The catch-all through the running app while other programs change default apps: during the Apply review, and
    afterwards, through the user's list of default applications, as Files, GNOME Settings and xdg-mime write it."""
    from project_icons import opener
    photo = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications/org.artcraft.PhotoCraft.desktop"
    other = "application/x-bitest-other"
    previous = app.catalog.prefs.get("fileSelected")
    folder = home / "unlisted-live"
    folder.mkdir()
    types = Unlisted(photo)
    key, seen, state = None, [], {"step": "first"}
    race = live = turned = None
    asked = []

    def kinds():
        record = json.loads(app.projects.record.read_text()) if app.projects.record.is_file() else {}
        return sorted(record.get("types", {}))

    def themed():
        return UNLISTED in kinds()

    def turns(*_):
        """The answer to the question, after another program made the type the viewer's, or TextureCraft's once more."""
        asked.append(True)
        back = len(asked) % 2 == 0
        subprocess.run(["gio", "mime", other, (types.texture if back else types.viewer).name], check=True, capture_output=True)
        return wait(lambda: (opener(other) == "TextureCraft") is back, 10)
    try:
        key = app.packs.import_from(zipped(folder / "Explicit.zip", {
            "FileTypes/TextureCraft-files.png": png_square(64, 0x40a060ff)}))
        app.catalog.update(fileSelected=key)
        app.render()
        settle()

        def poll():
            dialogs = [w for w in Gtk.Window.list_toplevels() if isinstance(w, Gtk.MessageDialog) and w.get_visible()]
            if state["step"] == "first" and dialogs:
                seen.append([row[1] for row in review_rows(dialogs[0])])
                # Another program, as Files' Set as default does through GLib, makes TextureCraft this type's default.
                subprocess.run(["gio", "mime", other, types.texture.name], check=True, capture_output=True)
                state["step"] = "waiting"
            elif state["step"] == "waiting" and dialogs and opener(other) == "TextureCraft":
                state["step"] = "second"
                dialogs[0].response(Gtk.ResponseType.OK)
            elif state["step"] == "second" and dialogs:
                seen.append([row[1] for row in review_rows(dialogs[0])])
                state["step"] = "done"
                dialogs[0].response(Gtk.ResponseType.CANCEL)
            return state["step"] not in ("done", "stopped")
        GLib.timeout_add(100, poll)
        js("el('applyFiles').click();true")
        wait(lambda: state["step"] == "done" and not app.popup.native and not app.catalog_busy, 40)
        if state["step"] != "done":
            state["step"] = "stopped"
        race = (list(seen), kinds())
        with patch.object(app, "confirm", turns):
            app.review_files(False)
            wait(lambda: len(asked) == 3 and not app.catalog_busy, 60)
        turned = len(asked), app.status, kinds()
        # Applied without a race; then another program moves the type's default away and back.
        Gio.AppInfo.reset_type_associations(other)
        types.defaults(types.viewer, [other])
        with patch.object(app, "confirm", lambda *_: True):
            app.review_files(False)
        wait(lambda: not app.catalog_busy, 60)
        settle()
        applied = themed()
        app.last_check, app.status = time.monotonic(), ""
        subprocess.run(["gio", "mime", UNLISTED, types.viewer.name], check=True, capture_output=True)
        went = wait(lambda: not themed() and "files have their own icon back, because their app no longer opens them." in app.status, 20)
        lost = (app.status, gio_info(types.samples["example.bitestu"]))
        subprocess.run(["gio", "mime", UNLISTED, types.texture.name], check=True, capture_output=True)
        came = wait(lambda: themed() and "files have your pack’s icon again, because their app opens them again." in app.status, 20)
        back = (app.status, gio_info(types.samples["example.bitestu"]))
        live = (applied, went, came, lost, back)
    finally:
        state["step"] = "stopped" if state["step"] != "done" else "done"
        with patch.object(app, "confirm", lambda *_: True):
            app.review_files(True)
        wait(lambda: not app.catalog_busy, 60)
        app.catalog.update(fileSelected=previous)
        if key in app.packs.all:
            app.packs.remove(app.packs.all[key])
        types.close()
        shutil.rmtree(folder)
        settle()
        app.status = ""
        app.render()
    ok = (race is not None and len(race[0]) == 2 and other not in " ".join(race[0][0]) and f"{other} (*.bitesto)" in race[0][1]
          and UNLISTED_LABEL in race[0][1] and race[1] == [])
    check(ok, LIVE_TITLES[0] + ("" if ok else f"; reviews {race and race[0]}, themed afterwards {race and race[1]}"))
    ok = (live is not None and live[0] and live[1] and live[2] and UNLISTED_LABEL in live[3][0] and
          "bettericon-project-texturecraftfiles-" not in live[3][1] and UNLISTED_LABEL in live[4][0] and
          "bettericon-project-texturecraftfiles-" in live[4][1])
    check(ok, LIVE_TITLES[1] + ("" if ok else f"; {live}"))
    ok = turned == (3, "Your file types changed while this window was open. No icons changed. Choose Apply file icons again.", [])
    check(ok, LIVE_TITLES[2] + ("" if ok else f"; {turned}"))


SUMMARY_TITLE = ("a file type pack with art only for the other file types of an app without listed formats offers Apply "
                 "file icons and names those files, and a mixed pack's line counts them too, as on the Mac")


@group(SUMMARY_TITLE)
def unlisted_summary(app, settle, js):
    """Manage Icons' line for a file type pack whose art also draws file types outside the list: LightCraft, which has
    no listed format, opens a fixture RAW type by default. The review is answered by a responder of its own, which
    stops when the check gives up, so a review that never opens leaves nothing to answer a later dialog."""
    from project_icons import NS, opener
    base = Path(os.environ["XDG_DATA_DIRS"].split(":")[0])
    system, mime = base / "applications", base / "mime"
    existed = mime.exists()
    package, light, raw = mime / "packages/bettericon-test-raw.xml", system / "zz.bitest.lightraw.desktop", "image/x-bitest-raw"
    previous = app.catalog.prefs.get("fileSelected")
    folder = home / "unlisted-summary"
    folder.mkdir()
    made, seen, mixed, text = [], None, None, None
    try:
        (mime / "packages").mkdir(parents=True, exist_ok=True)
        package.write_text(f'<?xml version="1.0" encoding="utf-8"?>\n<mime-info xmlns="{NS}"><mime-type type="{raw}">'
                           '<comment>Raw test</comment><glob pattern="*.bitestraw"/></mime-type></mime-info>\n')
        subprocess.run(["update-mime-database", str(mime)], check=True)
        light.write_text(f"[Desktop Entry]\nType=Application\nName=LightCraft\nExec=/usr/bin/true %F\nMimeType={raw};\n")
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        wait(lambda: Gio.content_type_guess("example.bitestraw", None)[0] == raw, 15)
        Gio.DesktopAppInfo.new_from_filename(str(light)).set_as_default_for_type(raw)
        wait(lambda: opener(raw) == "LightCraft", 15)
        made.append(app.packs.import_from(zipped(folder / "Light.zip", {
            "FileTypes/LightCraft-files.png": png_square(64, 0x8050c0ff)})))
        app.catalog.update(fileSelected=made[-1])
        app.render()
        seen = js("[model.fileSummary === undefined ? null : model.fileSummary, el('applyFiles').disabled, "
                  "el('fileDetail').textContent]")
        state = {"text": None, "stop": False}

        def respond():
            if state["stop"]:
                return False
            for dialog in Gtk.Window.list_toplevels():
                if isinstance(dialog, Gtk.MessageDialog) and dialog.get_visible():
                    state["text"] = [dialog.get_property("text"), dialog.get_property("secondary-text"), [row[1] for row in review_rows(dialog)]]
                    dialog.response(Gtk.ResponseType.CANCEL)
                    return False
            return True
        GLib.timeout_add(40, respond)
        js("el('applyFiles').click();true")
        wait(lambda: state["text"] is not None and not app.popup.native, 20)
        state["stop"] = True
        text = state["text"]
        made.append(app.packs.import_from(zipped(folder / "Texture.zip", {
            "FileTypes/TextureCraft-files.png": png_square(64, 0x40a060ff)})))
        app.catalog.update(fileSelected=made[-1])
        app.render()
        mixed = js("[model.fileSummary === undefined ? null : model.fileSummary, el('fileDetail').textContent]")
    finally:
        app.catalog.update(fileSelected=previous)
        for key in made:
            if key in app.packs.all:
                app.packs.remove(app.packs.all[key])
        Gio.AppInfo.reset_type_associations(raw)
        light.unlink(missing_ok=True)
        package.unlink(missing_ok=True)
        subprocess.run(["update-desktop-database", "-q", str(system)], check=True)
        if existed:
            subprocess.run(["update-mime-database", str(mime)], check=True)
        else:
            shutil.rmtree(mime, ignore_errors=True)
        shutil.rmtree(folder)
        settle()
        app.render()
    count = sum(fmt["Application"] == "TextureCraft" and not fmt.get("Fallback") for fmt in app.packs.formats.values())
    line = f"{count} file {'type' if count == 1 else 'types'}, plus other TextureCraft files"
    ok = (seen == ["Other LightCraft files", False, "Icons for other LightCraft files"] and
          text == ["Apply Light?", "1 file type gets its icon. You can put the original one back at any time.", [f"{raw} (*.bitestraw)"]] and
          mixed == [line, "Icons for " + line])
    check(ok, SUMMARY_TITLE + ("" if ok else f"; {seen}, {mixed}, review {text!r}"))


OFFER_TITLES = (
    "the package carries the download size of every pack in its catalog, written for that catalog",
    "a new installation offers once in its window to download the standard app icon packs and all file type icon packs, "
    "each with its count and size",
    "unchecking a choice changes the download size, and Not now ends the offer for good without downloading anything",
    "after Not now the offer does not come back at the next start",
    "the chosen packs download one after another through the helper's acquire while the window stays usable, with "
    "their progress under the tabs and on the status line",
    "a pack that fails is named with its cause and the others still download, and Close takes the outcome away",
    "when GitHub cannot be reached the downloads stop at once with one sentence that says so",
    "downloads a quit interrupted go on at the next start",
    "an upgraded installation that saved preferences is never offered the downloads",
    "an upgrade from a version that never saved a preference is not offered the downloads either",
    "while the offer's packs download, a refresh and a choice start at once, and a pack chosen while the offer fetches "
    "it downloads only once",
    "an error saving the preferences while the offer's packs download stops none of them, and the outcome says so",
    "quitting while the offer's packs download ends BetterIcon at once, without waiting for the pack being downloaded")
NO_HOST ='Get "https://raw.githubusercontent.com/x/y": dial tcp: lookup raw.githubusercontent.com: no such host'
# What the status line says when a fixture refuses a refresh with "Offline refresh fixture."
OFFLINE_REFRESH = "Couldn’t look for icon packs: offline refresh fixture. Choose Look now again to retry."


def megabytes(group):
    """The size the page shows for a group of packs (popup.js megabytes)."""
    mb = group["bytes"] / 1e6
    size = (f"{mb:.1f}" if mb < 10 else str(int(mb + 0.5))) + " MB"
    return size if group["known"] else ("at least " + size if group["bytes"] else "size unknown")


def child_checks(arguments, env, seconds):
    """Run a part of this suite in a child process with a D-Bus session of its own, and count the checks it prints as it made
    them. Returns how it ended when that was not as it should, or ''."""
    try:
        child = subprocess.run(["dbus-run-session", "--", sys.executable, str(Path(__file__).resolve()), str(payload), *arguments],
                               env=env, capture_output=True, text=True, timeout=seconds)
        output, trouble = child.stdout, f"exit code {child.returncode}: {child.stderr.strip()}" if child.returncode else ""
    except subprocess.TimeoutExpired as exc:
        output, trouble = (exc.stdout or b"").decode(errors="replace"), f"It did not end within {seconds} seconds."
    for line in output.splitlines():
        if line.startswith(("PASS ", "FAIL ")):
            check(line.startswith("PASS "), line[5:])
        elif line.strip():
            print(line, flush=True)
    return trouble


def offer_session(scenario):
    """One start of the packaged app in a fresh private home, run in a child process with its own D-Bus session: the
    offer a new installation makes, its downloads through a stand-in for the helper's acquire, and the upgrade cases.
    No network is used. Prints PASS lines for the parent."""
    calls, fetched, failures, pace = [], set(), {}, [0.0]
    native_run = Packs.run

    def listed(packs):
        """The helper's list, with the packs the stand-in fetched shown as downloaded."""
        return [dict(row, Status="Downloaded") if row["ID"] in fetched else row for row in native_run(packs, "list")]

    def fixture_run(packs, action, *args):
        if action == "check-updates":
            return dict(revision="a" * 40, baseline="b" * 64, count=0)
        if action == "refresh":
            raise ValueError("Offline refresh fixture.")
        if action == "acquire":
            calls.append(args[0])
            time.sleep(pace[0])
            if args[0] in failures or "*" in failures:
                raise ValueError(failures.get(args[0], failures.get("*")))
            fetched.add(args[0])
            return listed(packs)
        if action == "list":
            return listed(packs)
        return native_run(packs, action, *args)

    if scenario == "download":
        failures.update({"Craft-Icons-Komplett/Getoent": "Artwork service returned HTTP 404",
                         "Craft-Icons-Mike22/CraftApps AIO November - Light":
                             "Artwork checksum differs: Craft-Icons-Mike22/CraftApps AIO November - Light/AniCraft.png"})
        pace[0] = 0.3
    elif scenario == "unreachable":
        # Every pack fails the same way when GitHub cannot be reached.
        failures["*"] = NO_HOST
    with patch.object(Packs, "run", fixture_run):
        app = BetterIcon()
        app.register(None)
        pop = app.popup
        try:
            def js(code):
                return script(pop, code)

            def prefs():
                return Catalog().prefs
            if scenario == "resume":
                # The packs a quit left: they download at this start, before the window is opened.
                check(wait(lambda: app.download_summary is not None, 60) and
                      calls == ["Craft-Icons-Zach/Ink", "Craft-Icons-Zach/Pop"] and
                      app.download_summary == "Downloaded 2 icon packs." and prefs().get("pendingPacks") == [],
                      "downloads a quit interrupted go on at the next start" +
                      ("" if app.download_summary else f"; calls {calls}"))
                return
            pop.open("manage")
            if not wait(lambda: pop.ready, 30):
                raise AssertionError("the window did not load")
            if scenario in ("new", "download", "unreachable", "busy", "unsaved", "quit"):
                shown = wait(lambda: js("!el('offer').hidden && !working && Boolean(model.downloadOffer)"), 20)
            else:
                shown = not wait(lambda: js("!el('offer').hidden"), 3)
            if scenario == "new":
                groups = [app.offered_packs(True, False), app.offered_packs(False, True), app.offered_packs(True, True)]

                def group(packs):
                    sizes = [app.packs.sizes[p.id] for p in packs if p.id in app.packs.sizes]
                    return dict(count=len(packs), bytes=sum(sizes), known=len(sizes) == len(packs))
                apps, files, both = map(group, groups)
                want = [f"Standard app icon packs · {apps['count']} packs · {megabytes(apps)}",
                        f"All file type icon packs · {files['count']} packs · {megabytes(files)}",
                        "Download " + megabytes(both), True]
                seen = js("[el('offerAppsText').textContent, el('offerFilesText').textContent, "
                          "el('offerDownload').textContent, el('offerApps').checked && el('offerFiles').checked]")
                check(shown and seen == want and apps["count"] == 101 and files["count"] == 19 and apps["known"] and
                      files["known"] and prefs().get("offerPacks") is True,
                      "a new installation offers once in its window to download the standard app icon packs and all file type "
                      "icon packs, each with its count and size" + ("" if seen == want else f"; {seen} for {want}"))
                js("el('offerFiles').click(); true")
                narrowed = js("el('offerDownload').textContent") == "Download " + megabytes(apps)
                js("el('offerLater').click(); true")
                gone = wait(lambda: js("el('offer').hidden && model.downloadOffer === undefined"), 10)
                status = js("el('status').textContent")
                check(narrowed and gone and status == "Each icon pack downloads when you choose it in Manage Icons." and
                      prefs().get("offerPacks") is False and not calls,
                      "unchecking a choice changes the download size, and Not now ends the offer for good without "
                      "downloading anything")
            elif scenario == "again":
                check(shown and js("model.downloadOffer === undefined") and prefs().get("offerPacks") is False,
                      "after Not now the offer does not come back at the next start")
            elif scenario == "download":
                js("el('offerApps').click(); el('offerDownload').click(); true")
                busy = wait(lambda: js("!el('offerProgress').hidden && el('offerAsk').hidden && "
                                       "el('offerProgressText').textContent.startsWith('Downloading icon pack') && "
                                       "el('status').textContent.includes('Downloading icon pack') && !working") and
                            not app.catalog_busy, 20)
                js("el('launcherTab').click(); true")
                usable = wait(lambda: js("page === 'launcher' && !el('offerProgress').hidden && !working"), 10)
                js("el('manageTab').click(); true")
                check(shown and busy and usable and prefs().get("offerPacks") is False and len(calls) < 20,
                      "the chosen packs download one after another through the helper's acquire while the window "
                      "stays usable, with their progress under the tabs and on the status line")
                ended = wait(lambda: js("!el('offerClose').hidden"), 60)
                summary = js("el('offerProgressText').textContent")
                want = ("Downloaded 17 of 19 icon packs. Couldn’t download Getoent / Komplett: GitHub answered with HTTP "
                        "404. Couldn’t download CraftApps AIO November - Light / Mike22: its artwork didn’t match the "
                        "published checksum. Choose a pack to try it again.")
                files = [p.id for p in sorted((p for p in app.packs.all.values() if not p.personal and
                                               p.id != DEFAULT_ID and p.can_files), key=lambda p: p.order)]
                downloaded = js("model.packs.filter(p => p.status === 'Downloaded').length")
                statusline = js("el('status').textContent")
                js("el('offerClose').click(); true")
                closed = wait(lambda: js("el('offer').hidden && el('status').textContent === ''"), 10)
                check(ended and summary == want and calls == files and downloaded == 17 and want in statusline and
                      closed and prefs().get("pendingPacks") == [],
                      "a pack that fails is named with its cause and the others still download, and Close takes the "
                      "outcome away" + ("" if summary == want else f"; {summary!r}"))
            elif scenario == "unreachable":
                js("el('offerDownload').click(); true")
                ended = wait(lambda: js("!el('offerClose').hidden"), 60)
                summary = js("el('offerProgressText').textContent")
                check(ended and len(calls) == 1 and summary == "Couldn’t download the icon packs, because BetterIcon "
                      "couldn’t reach GitHub. Choose a pack to try it again.",
                      "when GitHub cannot be reached the downloads stop at once with one sentence that says so" +
                      ("" if len(calls) == 1 else f"; {len(calls)} downloads tried"))
            elif scenario == "upgraded":
                check(shown and js("model.downloadOffer === undefined") and "offerPacks" not in prefs(),
                      "an upgraded installation that saved preferences is never offered the downloads")
            elif scenario == "marker":
                check(shown and js("model.downloadOffer === undefined") and "offerPacks" not in prefs() and
                      Catalog().config.is_file(),
                      "an upgrade from a version that never saved a preference is not offered the downloads either")
            elif scenario == "busy":
                # Each pack takes 4 s. Look now, which the stand-in refuses at once, and a choice of the pack being
                # fetched come while the first one downloads.
                pace[0] = 4.0
                js("el('offerApps').click(); el('offerDownload').click(); true")
                fetching = wait(lambda: len(calls) == 1, 15)
                key = calls[0] if calls else None
                began = time.monotonic()
                app.look_again()
                refreshed = wait(lambda: not app.catalog_busy, 15)
                took = time.monotonic() - began
                during = app.downloading and len(calls) == 1 and app.status == OFFLINE_REFRESH
                app.select_pack(key, "files")
                chosen = wait(lambda: not app.catalog_busy and prefs().get("fileSelected") == key, 20)
                once = calls.count(key) == 1
                pace[0] = 0.0
                ok = shown and fetching and refreshed and took < 2 and during and chosen and once
                check(ok, OFFER_TITLES[10] + ("" if ok else f"; the look took {took:.1f} s, during {during}, "
                                                            f"chosen {chosen}, calls {calls}"))
            elif scenario == "unsaved":
                # Every save of the packs left to download fails, as on a full disk.
                pace[0] = 0.2
                real_update = app.catalog.update

                def failing(**changes):
                    if "pendingPacks" in changes and "offerPacks" not in changes:
                        raise OSError(errno.ENOSPC, os.strerror(errno.ENOSPC), str(app.catalog.config))
                    return real_update(**changes)
                app.catalog.update = failing
                try:
                    js("el('offerApps').click(); el('offerDownload').click(); true")
                    ended = wait(lambda: app.download_summary is not None and not app.downloading, 40)
                finally:
                    app.catalog.update = real_update
                files = [p.id for p in sorted((p for p in app.packs.all.values() if not p.personal and
                                               p.id != DEFAULT_ID and p.can_files), key=lambda p: p.order)]
                want = (f"Downloaded {len(files)} icon packs. BetterIcon couldn’t save its preferences: "
                        f"{os.strerror(errno.ENOSPC)}: {app.catalog.config}.")
                summary = app.download_summary
                closable = wait(lambda: js("!el('offerClose').hidden"), 10)
                ok = shown and ended and calls == files and summary == want and closable
                check(ok, OFFER_TITLES[11] + ("" if ok else f"; {summary!r}, calls {calls}"))
            elif scenario == "quit":
                # The pack being downloaded takes 20 s. BetterIcon quits 0 s into it; the line comes at the very end.
                pace[0] = 20.0
                js("el('offerApps').click(); el('offerDownload').click(); true")
                started = wait(lambda: len(calls) == 1, 15)
                quit_at = time.monotonic()

                def ended():
                    took = time.monotonic() - quit_at
                    ok = shown and started and took < 5
                    print(("PASS " if ok else "FAIL ") + OFFER_TITLES[12] +
                          ("" if ok else f"; BetterIcon ended {took:.1f} s after the quit"), flush=True)
                atexit.register(ended)
        finally:
            pop.hide()
            app.quit()


@group(*OFFER_TITLES)
def offer_checks(packs):
    """The offer a new installation makes, in fresh private homes, each start in a child process."""
    sizes = payload / "Catalog/pack-sizes.tsv"
    catalog = hashlib.sha256((payload / "Catalog/packs.tsv").read_bytes().replace(b"\r\n", b"\n")).hexdigest()
    published = [p for key, p in packs.builtin.items() if key != DEFAULT_ID]
    check(sizes.is_file() and f"#catalog\t{catalog}" in sizes.read_text().splitlines() and
          all(packs.sizes.get(p.id, 0) > 0 for p in published) and len(published) == 130, OFFER_TITLES[0])
    root = home.parent / "offer-homes"

    def start(scenario, name, prepare=None):
        base = root / name
        folders = dict(HOME=base / "home", XDG_DATA_HOME=base / "home/.local/share", XDG_CONFIG_HOME=base / "settings",
                       XDG_CACHE_HOME=base / "home/.cache", XDG_STATE_HOME=base / "state", XDG_RUNTIME_DIR=base / "run")
        if not base.exists():
            for path in folders.values():
                path.mkdir(parents=True, exist_ok=True)
            folders["XDG_RUNTIME_DIR"].chmod(0o700)
            (base / "home/.bettericon-test-home").touch()
            if prepare:
                prepare(folders)
        env = {k: v for k, v in os.environ.items() if k not in ("DBUS_SESSION_BUS_ADDRESS",)}
        env.update({k: str(v) for k, v in folders.items()})
        return child_checks(["--offer", scenario], env, 600)

    def saved(prefs):
        def prepare(folders):
            path = folders["XDG_CONFIG_HOME"] / "bettericon/preferences.json"
            path.parent.mkdir(parents=True)
            path.write_text(json.dumps(prefs))
        return prepare

    def resumed(folders):
        saved(dict(offerPacks=False, pendingPacks=["Craft-Icons-Zach/Ink", "Craft-Icons-Zach/Pop"],
                   appliedPack=DEFAULT_ID))(folders)
        (folders["XDG_DATA_HOME"] / "bettericon").mkdir(parents=True)

    def marker(folders):
        (folders["XDG_DATA_HOME"] / "bettericon-desktop").mkdir(parents=True)
        (folders["XDG_DATA_HOME"] / "bettericon-desktop/upgraded").touch()
    plan = [("new", "new", None, OFFER_TITLES[1:3]), ("again", "new", None, OFFER_TITLES[3:4]),
            ("download", "download", None, OFFER_TITLES[4:6]), ("unreachable", "unreachable", None, OFFER_TITLES[6:7]),
            ("resume", "resume", resumed, OFFER_TITLES[7:8]),
            ("upgraded", "upgraded", saved(dict(selected="Craft-Icons-Zach/Ink")), OFFER_TITLES[8:9]),
            ("marker", "marker", marker, OFFER_TITLES[9:10]), ("busy", "busy", None, OFFER_TITLES[10:11]),
            ("unsaved", "unsaved", None, OFFER_TITLES[11:12]), ("quit", "quit", None, OFFER_TITLES[12:13])]
    try:
        for scenario, name, prepare, titles in plan:
            # Each start answers for its own checks.
            answered(titles, f"the offer start '{scenario}'", start(scenario, name, prepare))
    finally:
        shutil.rmtree(root, ignore_errors=True)


ONCE_TITLE = "no module and no class of the app defines a name twice, so no method silently takes another's place"


@group(ONCE_TITLE)
def defined_once():
    """Of two methods of one name Python keeps the last without a word, which is how the file chooser was lost."""
    import ast
    twice = []
    for path in sorted((payload / "desktop").glob("*.py")):
        module = ast.parse(path.read_text(encoding="utf-8"))
        for holder in [module, *(node for node in ast.walk(module) if isinstance(node, ast.ClassDef))]:
            # A property's setter bears the property's name: @name.setter.
            names = [item.name for item in holder.body if isinstance(item, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef))
                     and not any(isinstance(mark, ast.Attribute) for mark in item.decorator_list)]
            twice += [f"{path.name}: {getattr(holder, 'name', 'module')}.{name}" for name in sorted(set(names)) if names.count(name) > 1]
    check(not twice, ONCE_TITLE + ("" if not twice else f"; {twice}"))


CONTROLS_TITLES = ("no text of the app names a control that is gone from the window",
                   "no sentence of the app has a word that is on no screen: preview, plan, installer, scope or catalog",
                   "no sentence of the app or its page speaks of a hotkey, a library, a backup, a registration, a desktop entry or an app entry, "
                   "or of the original icon where an app has its own, and a theme is one of the desktop's icon themes")


@group(*CONTROLS_TITLES)
def no_gone_controls():
    """The refresh arrows and both rows named Refresh, the buttons under the pack lists, the row for built-in packs, the items of a
    tile's menu about open windows, and the line that stood on the status line at rest. Then words for parts of the program. What
    only the log says is no matter."""
    import ast
    gone = re.compile(r"\bRefresh\b|refresh (?:arrow|button)|Remove (?:app|file) pack|Restore built-in packs|Another applications folder|"
                      r"Switch to it when|Open another window|reviewed before they are applied")
    # A path has a / after its folder.
    inside = re.compile(r"\b(?:preview|plan|installer|scope|catalog)\b(?!/)", re.I)
    # In a menu entry's file the part that counts has the name Desktop Entry. The menu of BetterIcon's own icon begins with Match app theme.
    other = re.compile(r"\b(?:[Hh]otkeys?|[Ll]ibrar(?:y|ies)|[Bb]ackups?|[Rr]egistration|(?:desktop|app) entr(?:y|ies)|(?:its|their) original icons?)\b|"
                       r"(?<![Ii]con )(?<!Match app )\b[Tt]hemes?\b")
    found, words, old = [], [], []
    for path in sorted((payload / "desktop").glob("*.py")):
        module = ast.parse(path.read_text(encoding="utf-8"))
        about = {id(node.body[0].value) for node in ast.walk(module) if isinstance(node, (ast.Module, ast.ClassDef, ast.FunctionDef)) and
                 node.body and isinstance(node.body[0], ast.Expr)}
        logged = {id(part) for node in ast.walk(module) if isinstance(node, ast.Call) and getattr(node.func, "id", "") == "log"
                  for part in ast.walk(node)}
        texts = [node for node in ast.walk(module) if isinstance(node, ast.Constant) and isinstance(node.value, str) and id(node) not in about]
        found += [f"{path.name}: {node.value}" for node in texts if gone.search(node.value)]
        words += [f"{path.name}: {node.value}" for node in texts if " " in node.value and id(node) not in logged and inside.search(node.value)]
        old += [f"{path.name}: {node.value}" for node in texts if " " in node.value and id(node) not in logged and other.search(node.value)]
    # What the page says stands between its tags, in a few attributes, and in the double quotes of its scripts.
    page = (payload / "Web/index.html").read_text(encoding="utf-8")
    shown = re.findall(r">([^<>]+)<", page) + re.findall(r'\b(?:title|aria-label|placeholder|alt)="([^"]*)"', page)
    for script_file in ("popup.js", "pack-picker.js"):
        code = re.sub(r"(?m)^\s*//.*$", "", (payload / "Web" / script_file).read_text(encoding="utf-8"))
        shown += [text for text in re.findall(r'"((?:[^"\\\n]|\\.)*)"', code) if " " in text]
    old += [f"page: {text.strip()}" for text in shown if other.search(text)]
    for title, wrong in zip(CONTROLS_TITLES, (found, words, old)):
        check(not wrong, title + ("" if not wrong else f"; {wrong}"))


OWNER_TITLES = (
    "a window belongs to the menu entry it fits best: a browser's web app by the name its windows go by, the browser by its own, and "
    "others by their desktop ID, the ID of a GTK application or their program's name",
    "where the windows of several entries have one name, the process tells which is open: its program, its snap, its AppImage or its "
    "sandbox. Without a process the window is nobody's",
    "a window that fits no entry is nobody's, whether its program can be looked at or not",
    "the window of a developer build is the build's, and the one of its app is not",
    "a process tells its program and its words, one of somebody else's tells nothing, and a window without one says so",
    "the window of a program that takes an address from another entry, as Steam takes a game's, is that program's while it was "
    "started without one. Started with an entry's options, or in a way that nobody can tell, it is nobody's",
    "the window of a browser's web app without an entry is nobody's, and so is one of the browser in a profile of its own",
    "the window of a program that runs in a terminal is never its entry's, and a window with the name of one app and the program "
    "of another is nobody's",
    "of two versions of a program each has the windows of its own, and entries that start the same thing have the same windows")


@group(*OWNER_TITLES)
def window_owners():
    """Which app a window belongs to, for the tiles that switch to theirs."""
    from switching import App, Window, menu_apps, owner, process, same
    python, web = os.path.realpath("/usr/bin/python3"), "crx_hpfldicfbfomlpcikngkocigghgafkph"
    # A folder that is on no computer, so that no program there is a link to another.
    there = "/opt/bitest/"
    brave, blender, discord, photo, steam = (there + name for name in ("brave", "blender", "Discord", "photocraft", "steam"))
    apps = [App(*row) for row in (
        ("brave-browser.desktop", (there + "brave-browser-stable",), "brave-browser"),
        ("brave-hpfl-Default.desktop", (there + "brave-browser", "--profile-directory=Default", "--app-id=hpfl"), web),
        ("blender.desktop", (blender,)),
        ("blender-safe.desktop", (blender, "--factory-startup")),
        ("blender-4.2.desktop", (there + "blender-4.2/blender",)),
        ("discord.desktop", (discord,), "discord"),
        ("com.discordapp.Discord.desktop", ("/usr/bin/flatpak", "run", "--command=discord", "com.discordapp.Discord"), "discord"),
        # Neither of these two says what its windows are called.
        ("painter.desktop", (there + "painter",)),
        ("org.bitest.Painter.desktop", ("/usr/bin/flatpak", "run", "--branch=stable", "--command=/app/bin/painter", "org.bitest.Painter")),
        ("org.gnome.Calculator.desktop", (there + "gnome-calculator",)),
        ("bettericon-0123456789ab-org.gnome.Maps.desktop", (there + "maps/start",)),
        ("/home/somebody/Desktop/org.gnome.Clocks.desktop", (there + "clocks/start",)),
        ("firefox_firefox.desktop", ("env", "BAMF_DESKTOP_FILE_HINT=x", "/snap/bin/firefox")),
        ("bettericon-added-tinytool.desktop", (str(home / "Tiny Tool.AppImage"),)),
        ("notes.desktop", ("/usr/bin/python3", there + "notes/main.py")),
        ("python3.desktop", ("/usr/bin/python3",)),
        ("steam.desktop", (steam,)),
        ("Portal.desktop", (steam, "steam://rungameid/400")),
        ("Half-Life.desktop", ("env", "A=b", steam, "steam://rungameid/70")),
        # As menu_app gives an entry that runs in a terminal.
        ("htop.desktop", None),
        ("xterm.desktop", (there + "xterm",)),
        ("org.artcraft.PhotoCraft.desktop", (photo,), "ai.storyteller.photocraft"))]
    apps.append(App("dev:photocraft", (str(home / "nightly/photocraft"),), build=True))

    def of(name, group, running=("", [], ""), app=""):
        one = owner(Window(1, name, group, app), running, apps)
        return one and one.id.removesuffix(".desktop")
    seen = [of("brave-browser", "brave-browser", (brave, [brave], "")), of(web, "brave-browser", (brave, [brave, "--app-id=hpfl"], "")),
            of("blender", "blender", (blender, ["blender"], "")), of("org.gnome.calculator", "org.gnome.calculator"),
            of("gnome-calculator", "gnome-calculator", app="org.gnome.calculator"), of("navigator", "firefox"),
            of("org.gnome.maps", "org.gnome.maps"), of("start", "start", app="org.gnome.clocks")]
    want = ["brave-browser", "brave-hpfl-Default", "blender", "org.gnome.Calculator", "org.gnome.Calculator", "firefox_firefox",
            "bettericon-0123456789ab-org.gnome.Maps", "/home/somebody/Desktop/org.gnome.Clocks"]
    check(seen == want, OWNER_TITLES[0] + ("" if seen == want else f"; {seen}"))
    mounted = "/tmp/.mount_TinyToAbCdEf/usr/bin/tiny"
    seen = [of("discord", "discord", (discord, [discord, "--no-sandbox"], "")), of("discord", "discord", None), of("discord", "discord"),
            of("web content", "web content", ("/snap/firefox/4848/usr/lib/firefox/firefox", ["firefox"], "")),
            of("electron", "electron", (mounted, [mounted], str(home / "Tiny Tool.AppImage"))),
            of("main.py", "main.py", (python, ["/usr/bin/python3", there + "notes/main.py"], "")),
            of("painter", "painter", (there + "painter", ["painter"], "")), of("painter", "painter", None)]
    want = ["discord", "com.discordapp.Discord", None, "firefox_firefox", "bettericon-added-tinytool", "notes", "painter", "org.bitest.Painter"]
    check(seen == want, OWNER_TITLES[1] + ("" if seen == want else f"; {seen}"))
    seen = [of("gpartedbin", "gpartedbin", None), of("other.py", "other.py", (python, ["python3", there + "other.py"], "")), of("", ""),
            of("mousepad", "mousepad", (there + "mousepad", ["mousepad"], "")), of("electron", "electron", (mounted, [mounted], there + "Other.AppImage"))]
    check(seen == [None] * 5, OWNER_TITLES[2] + ("" if seen == [None] * 5 else f"; {seen}"))
    seen = [of("ai.storyteller.photocraft", "ai.storyteller.photocraft", (path, [path], "")) for path in (str(home / "nightly/photocraft"), photo)]
    want = ["dev:photocraft", "org.artcraft.PhotoCraft"]
    check(seen == want, OWNER_TITLES[3] + ("" if seen == want else f"; {seen}"))
    mine = process(os.getpid())
    ok = (mine is not None and mine[0] == os.path.realpath(sys.executable) and mine[1][1:] == sys.argv and mine[2] == "" and process(1) is None and
          process(0) == ("", [], ""))
    check(ok, OWNER_TITLES[4] + ("" if ok else f"; {mine}, {process(1)}, {process(0)}"))
    # Steam's client has windows of a program of its own.
    client = str(home / ".local/share/Steam/ubuntu12_64/steamwebhelper")
    seen = [of("steamwebhelper", "steam", (client, [client, "-nocrashdialog"], "")), of("steam", "steam", (steam, [steam], "")),
            of("steam_app_400", "steam_app_400", (there + "wine64", ["portal.exe"], "")),
            of("steam", "steam", (steam, [steam, "steam://rungameid/70"], "")), of("steamwebhelper", "steam", None), of("steam", "steam"),
            of("blender", "blender", (blender, ["blender", "--factory-startup"], ""))]
    want = ["steam", "steam", None, None, None, None, None]
    check(seen == want, OWNER_TITLES[5] + ("" if seen == want else f"; {seen}"))
    seen = [of("crx_other", "brave-browser", (brave, [brave], "")), of("example.org__app", "brave-browser", (brave, [brave], "")),
            of("brave-browser (/home/somebody/other)", "brave-browser", (brave, [brave, "--user-data-dir=/home/somebody/other"], ""))]
    check(seen == [None] * 3, OWNER_TITLES[6] + ("" if seen == [None] * 3 else f"; {seen}"))
    terminal = there + "xterm"
    seen = [of("xterm", "xterm", (terminal, [terminal, "-e", "htop"], "")), of("htop", "xterm", (terminal, [terminal, "-e", "htop"], "")),
            of("discord", "discord", (terminal, [terminal, "-class", "Discord"], ""))]
    with tempfile.TemporaryDirectory() as folder:
        for name in ("true", "false"):
            Path(folder, f"bitest-terminal-{name}.desktop").write_text(
                f"[Desktop Entry]\nType=Application\nName=Bitest\nExec=/usr/bin/true --run %U\nTerminal={name}\nStartupWMClass=Bitest\n")
        read = {app.id: app for app in menu_apps(Path(folder))}
    entries = [read[f"bitest-terminal-{name}.desktop"] for name in ("true", "false")]
    want = ["xterm", "xterm", None]
    ok = seen == want and [(app.command, app.declared) for app in entries] == [(None, "bitest"), (("/usr/bin/true", "--run"), "bitest")]
    check(ok, OWNER_TITLES[7] + ("" if ok else f"; {seen}, {entries}"))
    seen = [of("blender", "blender", (path, ["blender"], "")) for path in (there + "blender-4.2/blender", blender)]
    entry, copy = App("org.gnome.Notes.desktop", (there + "notes",)), App("/home/somebody/Desktop/Notes.desktop", (there + "notes",))
    window, running = Window(1, "notes", "notes"), (there + "notes", ["notes"], "")
    alike = [owner(window, running, order) for order in ([entry, copy], [copy, entry])]
    ok = seen == ["blender-4.2", "blender"] and all(one is not None and same(one, other) for one in alike for other in (entry, copy))
    check(ok, OWNER_TITLES[8] + ("" if ok else f"; {seen}, {alike}"))


def stored_files(packs):
    """Every file of the personal packs with its bytes."""
    return {path.relative_to(packs.store).as_posix(): path.read_bytes() for path in sorted(packs.store.rglob("*")) if path.is_file()}


RECORD_TITLES = (
    "each personal pack's record is read on its own: one that is cut short, is no object, lacks a text name or author or "
    "names no image by its checksum leaves out its own pack alone, and its file stays as it is",
    "the status line names a personal pack that can't be read by its name, where that much can be read, with its file and "
    "folder",
    "a personal pack's image that is gone or damaged leaves out its own item, which the pack names, and the others still "
    "work, in the preview and an export too",
    "choosing the same artwork again mends a damaged image")


@group(*RECORD_TITLES)
def saved_packs():
    """Personal packs whose records or images are damaged, in a data folder of their own."""
    import packs as module
    data = home / "saved packs"
    photo, film = png_square(64, 0x3060c0ff), png_square(64, 0xc06030ff)
    packs = Packs(payload, data)
    good = packs.save("Good pack", "Fixture", {"PhotoCraft": photo, ".pcraft": film})
    victim = packs.save("Bad “pack”", "Fixture", {"PhotoCraft": photo})
    record = packs.store / (victim.split("/")[1] + ".json")
    text = record.read_text(encoding="utf-8")
    whole = json.loads(text)
    damage = {"cut short": text[:len(text) // 2], "empty": "", "an empty object": "{}", "an array": "[]", "a number": "5",
              "no text": b"\xff\xfe\x00{", "a number as author": json.dumps(dict(whole, Author=5)),
              "no name": json.dumps({k: v for k, v in whole.items() if k != "Name"}),
              "icons as a list": json.dumps(dict(whole, icons=["PhotoCraft"])),
              "an image by its path": json.dumps(dict(whole, icons={"PhotoCraft": "../../secret"})),
              "an image by a number": json.dumps(dict(whole, icons={"PhotoCraft": 5})), "nested without end": "[" * 100000}
    wrong, named = [], {}
    try:
        for name, body in damage.items():
            body = body if isinstance(body, bytes) else body.encode()
            record.write_bytes(body)
            for way, read in (("read again", lambda: packs.reload() or packs), ("a start", lambda: Packs(payload, data))):
                try:
                    seen = read()
                except Exception as exc:  # noqa: BLE001 - the code before this round let every kind through
                    wrong.append(f"{name}, {way}: {exc!r}")
                    continue
                kept = seen.all.get(good)
                if not (kept and kept.icons["PhotoCraft"].read_bytes() == photo and kept.documents[".pcraft"].read_bytes() == film
                        and victim not in seen.all and list(seen.damaged) == [record.name] and record.read_bytes() == body):
                    wrong.append(f"{name}, {way}: {sorted(key for key in seen.all if key.startswith('Personal/'))}")
                else:
                    named[name] = seen.damaged[record.name]
        record.write_text(text, encoding="utf-8")
        record.chmod(0)
        try:
            packs.reload()
            unreadable = victim not in packs.all and good in packs.all or os.geteuid() == 0
        except OSError as exc:
            unreadable = repr(exc)
        record.chmod(0o600)
        packs.reload()
        back = victim in packs.all and not getattr(packs, "damaged", None)
        ok = not wrong and unreadable is True and back
        check(ok, RECORD_TITLES[0] + ("" if ok else f"; {wrong}, without permission {unreadable}, repaired {back}"))
        tell = getattr(module, "damaged_text", lambda *_: None)
        folder = str(packs.store).replace(str(home), "~", 1)
        texts = [tell({record.name: named.get("cut short", "")}, packs.store), tell({"a.json": "", "b.json": "B"}, packs.store),
                 tell({}, packs.store)]
        want = [f"A personal icon pack can’t be read, so it is left out: “Bad “pack”” ({record.name}). Its file stays as it "
                f"is in {folder}.",
                "2 personal icon packs can’t be read, so they are left out: a.json, “B” (b.json). Their files stay as they "
                f"are in {folder}.", ""]
        check(texts == want and named.get("an empty object") == "", RECORD_TITLES[1] + ("" if texts == want else f"; {texts}"))
        # One image gone, then one cut short: a look at the list finds the first at once, the second is found by a full read.
        pack = packs.all[good]
        image, seen = pack.documents[".pcraft"], []
        lost = getattr(module, "LOST", None)
        for body in (None, film[:len(film) // 2]):
            if body is None:
                image.unlink()
                packs.reload()
            else:
                # Nothing read it in full so far, so the list still has it.
                image.write_bytes(body)
                packs.reload()
                assert ".pcraft" in packs.all[good].documents
            output = home / "left out.zip"
            written = packs.export(packs.all[good], output)
            packs.reload()
            now = packs.all[good]
            assert (written.icons, written.left_out) == (now.icons, now.left_out)
            with zipfile.ZipFile(output) as archive:
                members, meta = archive.namelist(), json.loads(archive.read("bettericon-pack.json"))
            output.unlink()
            strips = [packs.preview(now), packs.preview(now, True)]
            seen.append((sorted(now.icons), sorted(now.documents), now.can_apps, now.can_files, now.left_out["files"], now.left_out["apps"],
                         members, "ClearedFileTypes" in meta, bool(strips[0]) and Path(strips[0]).is_file(), strips[1]))
        ok = lost is not None and seen == [(["PhotoCraft"], [], True, True, {".pcraft": lost}, {}, ["bettericon-pack.json", "PhotoCraft.png"],
                                            False, True, None)] * 2
        check(ok, RECORD_TITLES[2] + ("" if ok else f"; {seen}"))
        packs.save("Good pack", "Fixture", {"PhotoCraft": photo, ".pcraft": film}, editing=good)
        now = packs.all[good]
        ok = image.read_bytes() == film and now.documents.get(".pcraft") == image and now.left_out["files"] == {}
        check(ok, RECORD_TITLES[3] + ("" if ok else f"; {now.left_out}"))
    finally:
        shutil.rmtree(data, ignore_errors=True)


REFUSAL_TITLES = (
    "an SVG that can't be parsed gives way to the next file of its item, as does one the ZIP holds damaged, and when none "
    "is left the refusal names the item",
    "a ZIP whose description is no object, has a number for a name or an author or is no JSON, a ZIP with a password and "
    "a file that is no ZIP are refused in plain words",
    "nothing of a refused pack is kept, nor of one whose saving stops part way, for whatever cause",
    "a pack with a blank name takes the file's name, and one without artwork for an ArtCraft app says so")


@group(*REFUSAL_TITLES)
def import_refusals():
    """Imports of files somebody else made."""
    import packs as module
    folder = home / "refusals"
    folder.mkdir()
    packs = Packs(payload, folder / "data")
    image, other = png_square(64, 0x40c080ff), png_square(64, 0xc04080ff)
    broken, described = b"<svg xmlns='http://www.w3.org/2000/svg'><rect", dict(Format="BetterIcon.IconPack", Version=1, Name="A name")

    def made(name, members, meta=None):
        members = dict(members)
        if meta is not None:
            members["bettericon-pack.json"] = meta if isinstance(meta, (bytes, str)) else json.dumps(meta)
        return zipped(folder / name, members)

    def damaged(path, data):
        """The ZIP with one bit of a member's stored bytes turned, so its checksum fails."""
        raw = bytearray(path.read_bytes())
        raw[raw.index(data) + len(data) // 2] ^= 1
        path.write_bytes(raw)
        return path

    def answer(path):
        try:
            return packs.import_from(path)
        except ValueError as exc:
            return str(exc)
        except Exception as exc:  # noqa: BLE001 - the code before this round let every kind through
            return f"raised {exc!r}"
    try:
        packs.save("Before", "Fixture", {"GridCraft": png_square(64, 0x808040ff)})
        before = stored_files(packs)
        kept = []
        for path in (made("Fallback.zip", {"FilmCraft.svg": broken, "FilmCraft.png": image}),
                     made("Encoding.zip", {"FilmCraft.svg": b"<?xml version='1.0' encoding='nonsense'?><svg/>", "FilmCraft.png": image}),
                     damaged(made("Member.zip", {"FilmCraft.png": other, "FilmCraft.jpg": image}), other)):
            key = answer(path)
            kept.append(packs.all[key].icons["FilmCraft"].read_bytes() if key in packs.all else key)
            if key in packs.all:
                packs.remove(packs.all[key])
        texts = [answer(made("Alone.zip", {"CraftAnything.svg": broken, "PhotoCraft.png": image})),
                 answer(made("Type.zip", {"FileTypes/pcraft.svg": broken})),
                 answer(damaged(made("Member alone.zip", {"PhotoCraft.png": other}), other))]
        want = ["Craft Anything: The SVG file is damaged or incomplete.", ".pcraft: The SVG file is damaged or incomplete.",
                "PhotoCraft: The file can’t be read. It is damaged or protected with a password."]
        ok = kept == [image, image, module.image_bytes(image, ".jpg")] and texts == want
        check(ok, REFUSAL_TITLES[0] + ("" if ok else f"; kept {[len(blob) for blob in kept]}, {texts}"))
        bad = "The pack’s description, bettericon-pack.json, is damaged. Get a new copy of the pack."
        locked = made("Locked.zip", {"PhotoCraft.png": image}, described)
        raw = bytearray(locked.read_bytes())
        for mark, at in ((b"PK\x03\x04", 6), (b"PK\x01\x02", 8)):
            start = raw.find(mark)
            while start >= 0:
                raw[start + at] |= 1
                start = raw.find(mark, start + 4)
        locked.write_bytes(raw)
        plain = folder / "No ZIP.zip"
        plain.write_text("not a ZIP")
        texts = {name: answer(made(name + ".zip", {"PhotoCraft.png": image}, meta)) for name, meta in {
            "array": ["BetterIcon.IconPack"], "number": 5, "author": dict(described, Author=5), "name": dict(described, Name=["A"]),
            "no JSON": "{", "no text": b"\xff\xfe{", "nested": "[" * 60000, "version": dict(described, Version=9)}.items()}
        texts.update(locked=answer(locked), plain=answer(plain))
        want = {**dict.fromkeys(("array", "number", "author", "name", "no JSON", "no text", "nested"), bad),
                "version": "Unsupported BetterIcon pack format.",
                "locked": "bettericon-pack.json: The file can’t be read. It is damaged or protected with a password.",
                "plain": "The file is no ZIP archive, or it is damaged."}
        check(texts == want, REFUSAL_TITLES[1] + ("" if texts == want else f"; {texts}"))
        # A good icon beside a bad one, and a save whose second image can't be written. The images of the packs that were
        # imported and removed above go first, as in the app.
        getattr(packs, "clean", lambda used: 0)([])
        partly = answer(made("Partly.zip", {"PhotoCraft.png": image, "FilmCraft.svg": broken}, described))
        real, calls = module.atomic, []

        def full(path, data, mode=0o600):
            calls.append(path)
            if len(calls) == 2:
                raise OSError(errno.ENOSPC, os.strerror(errno.ENOSPC), str(path))
            return real(path, data, mode)
        with patch.object(module, "atomic", full):
            try:
                packs.import_from(made("Two.zip", {"PhotoCraft.png": image, "FilmCraft.png": other}, described))
                stopped = False
            except OSError:
                stopped = len(calls) == 2
        with patch.object(module, "save_json", side_effect=ValueError("can't be written")):
            stopped = stopped and refusal(lambda: packs.import_from(made("Last.zip", {"PhotoCraft.png": image}, described))) == "can't be written"
        ok = partly.startswith("FilmCraft: ") and stopped and stored_files(packs) == before
        check(ok, REFUSAL_TITLES[2] + ("" if ok else f"; {partly}, stopped {stopped}, left "
                                                     f"{sorted(set(stored_files(packs)) - set(before))}"))
        blank = answer(made("By its file.zip", {"PhotoCraft.png": image}, dict(described, Name=" ", Author=None)))
        nothing = answer(made("Nothing.zip", {"readme.txt": b"none", "Holiday.png": image}, described))
        named = packs.all[blank].name if blank in packs.all else blank
        ok = named == "By its file" and nothing == ("No artwork in it is named for an ArtCraft app or a file type, as PhotoCraft.png is. "
                                                    "Not used: Holiday.png. Icons for other apps go in a folder named Beyond.")
        check(ok, REFUSAL_TITLES[3] + ("" if ok else f"; {named!r}, {nothing!r}"))
    finally:
        shutil.rmtree(folder, ignore_errors=True)


KEPT_TITLES = (
    "a ZIP remembers the file types cleared in a pack that carries their app's artwork for all of its files: an import "
    "leaves them without artwork, also after a second round trip",
    "nothing is added to the description of a pack without cleared file types, and an import ignores types it doesn't "
    "know and a value that is no list of texts",
    "a personal pack keeps the names of the files its artwork came from, through an import, an edit and a copy, beside "
    "the record earlier versions read")


@group(*KEPT_TITLES)
def kept_in_packs():
    """What a personal pack and its ZIP keep beside the artwork."""
    folder = home / "kept"
    folder.mkdir()
    packs = Packs(payload, folder / "data")
    shared, own = png_square(64, 0x4060c0ff), png_square(64, 0xc0a040ff)

    def description(path):
        with zipfile.ZipFile(path) as archive:
            return json.loads(archive.read("bettericon-pack.json"))

    def listed(key):
        return sorted(packs.all[key].documents)
    try:
        photo = sorted(k for k, f in packs.formats.items() if f["Application"] == "PhotoCraft" and not f.get("Fallback"))
        source = zipped(folder / "Source.zip", {"FileTypes/PhotoCraft-files.png": shared, "FileTypes/psd.png": own})
        first = packs.import_from(source)
        filled = listed(first) == photo
        pack = packs.all[first]
        packs.save("Cleared", "Fixture", {k: v for k, v in pack.documents.items() if k != ".pcraft"}, editing=first)
        rounds = []
        for number in (1, 2):
            output = folder / f"Round {number}.zip"
            packs.export(packs.all[first], output)
            meta = description(output)
            first = packs.import_from(output)
            rounds.append((meta.get("ClearedFileTypes"), meta["Version"], listed(first), sorted(packs.all[first].unlisted)))
        ok = filled and rounds == [([".pcraft"], 1, [k for k in photo if k != ".pcraft"], ["PhotoCraft"])] * 2
        check(ok, KEPT_TITLES[0] + ("" if ok else f"; filled {filled}, {rounds}"))
        whole = packs.import_from(source)
        output = folder / "Whole.zip"
        packs.export(packs.all[whole], output)
        plain = description(output)
        seen = {}
        for name, value in {"unknown": [".nosuch", ".pcraft"], "text": ".pcraft", "mixed": [".pcraft", 5], "object": {".pcraft": True},
                            "own": [".psd"]}.items():
            meta = dict(Format="BetterIcon.IconPack", Version=1, Name=name, Author="", ClearedFileTypes=value)
            seen[name] = listed(packs.import_from(zipped(folder / "Value.zip", {
                "FileTypes/PhotoCraft-files.png": shared, "FileTypes/psd.png": own, "bettericon-pack.json": json.dumps(meta)})))
        want = {"unknown": [k for k in photo if k != ".pcraft"], "text": photo, "mixed": photo, "object": photo, "own": photo}
        ok = sorted(plain) == ["Author", "Format", "Name", "Version"] and seen == want
        check(ok, KEPT_TITLES[1] + ("" if ok else f"; {plain}, {seen}"))
        # The names of an import, of files chosen for an edit, and of a copy of the pack. Then a pack without any.
        art = folder / "My drawing.png"
        art.write_bytes(own)
        key = packs.import_from(zipped(folder / "Names.zip", {"PhotoCraft.webp": WEBP["A2"], "FilmCraft dark.png": own,
                                                              "FileTypes/PhotoCraft-files.png": shared}))
        names = [dict(packs.all[key].names)]
        pack = packs.all[key]
        packs.save("Names", "Fixture", {**pack.icons, "GridCraft": art}, editing=key)
        names.append(dict(packs.all[key].names))
        copy = packs.save("Copy", "Fixture", dict(packs.all[key].icons), names=packs.all[key].names)
        names.append(dict(Packs(payload, folder / "data").all[copy].names))
        record = json.loads(packs.record(packs.all[copy]).read_text(encoding="utf-8"))
        edited = {"PhotoCraft": "PhotoCraft.webp", "FilmCraft": "FilmCraft dark.png", "GridCraft": "My drawing.png"}
        others = {"*PhotoCraft": "PhotoCraft-files.png"}
        want = [{"PhotoCraft": "PhotoCraft.webp", "FilmCraft": "FilmCraft dark.png", **dict.fromkeys(photo, "PhotoCraft-files.png"), **others},
                {**edited, **others}, edited]
        earlier = {key: record[key] for key in ("Name", "Author", "icons")}
        ok = (names == want and set(record) == {"Name", "Author", "icons", "names"} and
              earlier == dict(Name="Copy", Author="Fixture", icons={craft: path.stem for craft, path in packs.all[copy].icons.items()}))
        record.pop("names")
        packs.record(packs.all[copy]).write_text(json.dumps(record))
        packs.reload()
        ok = ok and packs.all[copy].names == {} and packs.all[copy].name == "Copy"
        check(ok, KEPT_TITLES[2] + ("" if ok else f"; {names}, {sorted(record)}"))
    finally:
        shutil.rmtree(folder, ignore_errors=True)


GONE_TITLE = ("artwork that is gone stays an item of its pack while something else is edited, as does artwork for an app or a file "
              "type that no list names now, and the item is whole again once its image is back")


@group(GONE_TITLE)
def gone_artwork():
    """Items of a personal pack whose images are gone, and some that only a later or another list names."""
    folder = home / "gone"
    folder.mkdir()
    packs = Packs(payload, folder / "data")
    photo, film, files, other = (png_square(64, color) for color in (0x3060c0ff, 0xc06030ff, 0x60c030ff, 0x3030c0ff))

    def sha(data):
        return hashlib.sha256(data).hexdigest()
    try:
        key = packs.save("Gone", "Fixture", {"PhotoCraft": photo, "FilmCraft": film}, unlisted={"TextureCraft": files})
        record = packs.record(packs.all[key])
        meta = json.loads(record.read_text())
        strange = {"UnheardCraft": sha(other), ".unheard": sha(other)}
        record.write_text(json.dumps(dict(meta, icons={**meta["icons"], **strange})))
        packs.reload()
        image = packs.all[key].icons["FilmCraft"]
        for path in (image, packs.all[key].unlisted["TextureCraft"]):
            path.unlink()
        packs.reload()
        seen = [packs.all[key].gone]
        packs.save("Renamed", "Fixture", {"PhotoCraft": other}, editing=key)
        meta = json.loads(record.read_text())
        seen += [packs.all[key].gone, meta["icons"], meta["unlistedFiles"], list(packs.all[key].left_out["apps"])]
        image.write_bytes(film)
        packs.reload()
        seen += [packs.all[key].gone, packs.all[key].icons.get("FilmCraft") == image]
        # What is taken out on purpose goes: an item that was cleared, and one that is gone and was cleared.
        packs.save("Cleared", "Fixture", {"PhotoCraft": other}, editing=key, lost={})
        meta = json.loads(record.read_text())
        seen += [meta["icons"], "unlistedFiles" in meta]
        texture = {"*TextureCraft": sha(files)}
        want = [{"FilmCraft": sha(film), **texture}] * 2 + [{"PhotoCraft": sha(other), "FilmCraft": sha(film), **strange},
                {"TextureCraft": sha(files)}, ["FilmCraft"], texture, True, {"PhotoCraft": sha(other), **strange}, False]
        check(seen == want, GONE_TITLE + ("" if seen == want else f"; {seen}"))
    finally:
        shutil.rmtree(folder, ignore_errors=True)


WHOLE_TITLE = ("an image that lacks only what follows its picture, such as a PNG's end mark, is whole in a downloaded pack and in a "
               "personal one, and an image that lacks rows is damaged")


@group(WHOLE_TITLE)
def whole_images():
    """PNG files cut short by more and more bytes, as a pack's download and as a personal pack's image."""
    import packs as module
    folder = home / "cut"
    folder.mkdir()
    packs = Packs(payload, folder / "data")
    # Noise, so the picture takes most of the file.
    noise = GdkPixbuf.Pixbuf.new_from_bytes(GLib.Bytes.new(os.urandom(64 * 64 * 4)), GdkPixbuf.Colorspace.RGB, True, 8, 64, 64, 256)
    whole = bytes(noise.save_to_bufferv("png", [], [])[1])
    try:
        key = packs.save("Cut", "Fixture", {"PhotoCraft": whole, "FilmCraft": png_square(64, 0x3060c0ff)})
        stored, download = packs.all[key].icons["PhotoCraft"], folder / "Download.png"
        seen = {}
        # Nothing, the end mark's checksum, the mark, the data's checksum, its own checksum, then rows.
        for less in (0, 4, 12, 16, 20, 60, len(whole) // 2, len(whole) - 40):
            for path in (stored, download):
                path.write_bytes(whole[:len(whole) - less])
            seen[less] = ("PhotoCraft" in packs.checked(packs.all[key]).icons, module.verify_file(download) is None)
        ok = list(seen.values()) == [(True, True)] * 5 + [(False, False)] * 3
        check(ok, WHOLE_TITLE + ("" if ok else f"; {seen}"))
    finally:
        shutil.rmtree(folder, ignore_errors=True)


NAME_TITLE = ("artwork and a folder whose names are no UTF-8 are listed by the file chooser, saved and imported, under names that can "
              "be shown")


def old_names(folder, image):
    """A folder with artwork as a system that names files in Latin-1 made them. Returns the artwork's path."""
    old = folder / os.fsdecode("Entwürfe".encode("latin-1"))
    old.mkdir()
    drawing = old / os.fsdecode("PhotoCraft Entwürfe.png".encode("latin-1"))
    drawing.write_bytes(image)
    return drawing


@group(NAME_TITLE)
def odd_names():
    folder = home / "odd names"
    folder.mkdir()
    packs = Packs(payload, folder / "data")
    try:
        drawing = old_names(folder, png_square(64, 0x3060c0ff))
        seen = [refusal(job) for job in (lambda: packs.save("Chosen", "Fixture", {"PhotoCraft": drawing}),
                                         lambda: packs.import_from(drawing.parent))]
        named = {pack.name: pack.names for pack in packs.all.values() if pack.name in ("Chosen", "Entw\ufffdrfe")}
        info = Gtk.FileFilterInfo()
        info.contains, info.uri = Gtk.FileFilterFlags.URI, drawing.as_uri()
        listed = [desktop.chooser_filter("Artwork", patterns).filter(info) for patterns in (["*.png"], ["*.zip"])]
        ok = (seen == [None, None] and listed == [True, False] and
              named == dict.fromkeys(("Chosen", "Entw\ufffdrfe"), {"PhotoCraft": "PhotoCraft Entw\ufffdrfe.png"}))
        check(ok, NAME_TITLE + ("" if ok else f"; {seen}, listed {listed}, {named}"))
    finally:
        shutil.rmtree(folder, ignore_errors=True)


DESIGN_TITLES = (
    "file types whose artwork a pack has lost keep their icon at an Apply: none is taken off, and neither the design of their "
    "group nor their app's for all its files takes its place",
    "such a type that had no icon gets none of these designs either, at an Apply or at a check for newly installed apps")


@group(*DESIGN_TITLES)
def lost_designs():
    """Apply file icons and the checks while some artwork of the pack is gone, over made-up formats: one with a group design
    of its own, one drawn by its app's artwork for all its files, and two that have what they need."""
    from project_icons import NS, ProjectIcons
    folder, sample = home / "lost designs", home / "example.bitestown"
    folder.mkdir()
    sample.write_bytes(SAMPLE)
    mime = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "mime"
    existed, package = mime.exists(), mime / "packages/bettericon-test-lost.xml"
    package.parent.mkdir(parents=True, exist_ok=True)
    # The app of the grouped format gives it a type of its own, so it can have another icon than its group.
    package.write_text(f'<?xml version="1.0" encoding="utf-8"?>\n<mime-info xmlns="{NS}"><mime-type type="application/x-bitestkind">'
                       '<glob pattern="*.bitestkind"/></mime-type></mime-info>\n')
    subprocess.run(["update-mime-database", str(mime)], check=True)
    formats = {key: dict(Key=key, Application=app, Native=True, Aliases=[]) for key, app in
               {".bitestgroup": "DeckCraft", ".bitestkind": "DeckCraft", ".bitestown": "PhotoCraft", ".bitestmore": "SoundCraft"}.items()}
    formats[".bitestkind"]["Fallback"] = ".bitestgroup"
    kinds = {key: "application/x-bitestkind" if key == ".bitestkind" else "application/x-artcraft-" + key[1:] for key in formats}
    art = {}
    for name, color in dict(group=0x101060ff, kind=0x106010ff, photo=0x601010ff, sound=0x606010ff, new=0x106060ff).items():
        art[name] = folder / (name + ".png")
        art[name].write_bytes(png_square(64, color))
    tails = {hashlib.sha256(path.read_bytes()).hexdigest()[:16]: name for name, path in art.items()}
    project = ProjectIcons(folder / "data", formats)
    lost = {"documents": {".bitestkind": None}, "app_files": {"PhotoCraft": None}, "unlisted": {}}
    left = {"documents": {".bitestgroup": art["new"]}, "apps": {"SoundCraft": art["sound"]}}

    def drawn():
        """The artwork each format's icon was made from, or None for a format without one."""
        types = json.loads(project.record.read_text()).get("types", {})
        return [tails.get(types[kinds[key]]["icon"][-16:]) if kinds[key] in types else None for key in formats]
    try:
        project.apply({".bitestgroup": art["group"], ".bitestkind": art["kind"]}, {"PhotoCraft": art["photo"], "SoundCraft": art["sound"]})
        seen = [drawn(), gio_info(sample)]
        listed = sorted({row["label"] for row in project.targets(**left, lost=lost)[0].values()})
        project.apply(**left, reviewed=listed, lost=lost)
        seen += [drawn(), gio_info(sample)]
        again = project.reconcile()
        ok = (listed == [".bitestgroup", ".bitestmore"] and seen[0] == ["group", "kind", "photo", "sound"] and "bettericon-project-bitestown-" in seen[1] and
              seen[2] == ["new", "kind", "photo", "sound"] and seen[3] == seen[1] and not again.changed and not again.missing and
              project.applied() == sorted(formats))
        check(ok, DESIGN_TITLES[0] + ("" if ok else f"; listed {listed}, {seen}, {project.applied()}"))
        project.restore()
        project.apply(**left, installed=["SoundCraft"], lost=lost)
        seen = [drawn()]
        # DeckCraft was installed since. The check gives its types what the pack has for them, and what it has lost is nothing.
        for gone in (lost, {}):
            seen += [project.reconcile(fresh=dict(left, unlisted={}, lost=gone, installed=["DeckCraft", "SoundCraft"])).added, drawn()]
        bare = ["new", None, None, "sound"]
        want = [bare, [], bare, [".bitestkind"], ["new", "new", None, "sound"]]
        check(seen == want, DESIGN_TITLES[1] + ("" if seen == want else f"; {seen}"))
    finally:
        project.restore()
        package.unlink()
        if existed:
            subprocess.run(["update-mime-database", str(mime)], check=True)
        else:
            shutil.rmtree(mime)
        sample.unlink()
        shutil.rmtree(folder, ignore_errors=True)


SHOWN_TITLES = (
    "a personal pack called Root is listed by that name, with and without an author, and a published one by its author",
    "messages and lists name an app as people do: ArtCraft Launcher and Craft Anything")


@group(*SHOWN_TITLES)
def shown_names():
    """How lists and messages name packs and apps."""
    from packs import Pack
    folder = home / "names"
    folder.mkdir()
    packs = Packs(payload, folder / "data")
    shared, own = png_square(64, 0x4060c0ff), png_square(64, 0xc0a040ff)
    try:
        roots = [packs.save("Root", author, {"PhotoCraft": own}) for author in ("", "Zach")]
        titles = [packs.all[key].model()["title"] for key in roots]
        titles.append(Pack("Craft-Icons-circleb/Root", "Root", "circleb").model()["title"])
        ok = titles == ["Root (personal)", "Root / Zach (personal)", "circleb"]
        check(ok, SHOWN_TITLES[0] + ("" if ok else f"; {titles}"))
        key = packs.import_from(zipped(folder / "Apps.zip", {"FileTypes/ArtCraft Launcher-files.png": shared,
                                                             "FileTypes/craft_anything-files.png": own}))
        tiles = [(tile["name"], tile["hint"].splitlines()[0]) for tile in packs.file_tiles(packs.all[key])]
        twice = refusal(lambda: packs.import_from(zipped(folder / "Twice.zip", {
            "Craft Anything.png": own, "CraftAnything.png": shared})))
        want = [("ArtCraft Launcher", "ArtCraft Launcher files"), ("Craft Anything", "Craft Anything files")]
        ok = tiles == want and twice == "Multiple .png icons for Craft Anything."
        check(ok, SHOWN_TITLES[1] + ("" if ok else f"; {tiles}, {twice!r}"))
    finally:
        shutil.rmtree(folder, ignore_errors=True)


ARTWORK_NAME_TITLES = (
    "whose artwork an image of a pack is goes by its path alone: each one in the table that every platform checks has the owner it "
    "has there, with no app added and with the apps whose names come closest to it",
    "a pack keeps its owners, its images and the file types they draw through an export and an import, whichever apps are added on "
    "either side, also a file type that was cleared",
    "the images of an import that are nobody's are named, up to two and how many more, with where the first one belongs, and a pack "
    "with nothing else is refused with the same words",
    "of two images for one item the one with the item's own name is used, whatever their formats, and the import names the other. One name "
    "in two formats is one image",
    "an image for all of an app's files that draws none is named as well: the app has no file type in the list, or each has an image of "
    "its own")


@group(*ARTWORK_NAME_TITLES)
def artwork_names():
    """The rule for the names of a pack's images, through real imports and exports."""
    import catalog as module
    from packs import artwork_owner, unused_text
    folder = home / "artwork names"
    folder.mkdir()
    packs = Packs(payload, folder / "data")
    table = json.loads((TABLES / "artwork-names.json").read_text(encoding="utf-8"))
    art = png_square(64, 0x3060c0ff)

    def held(key):
        """{item: image} of a pack as the table names owners: a file type, an app's icon by the app, and the art for all of an
        app's files by * and the app."""
        packs.reload()
        pack = packs.all[key]
        found = {**pack.icons, **pack.others(), **pack.documents, **{"*" + app: file for app, file in {**pack.unlisted, **pack.others(True)}.items()}}
        return {item: file.read_bytes() for item, file in found.items()}

    def taken(source):
        """What an import of a pack with this one image holds, or None when it is refused."""
        try:
            return held(packs.import_from(source))
        except ValueError:
            return None

    def wanted(row):
        """The same by the table: an ArtCraft app's art for its files is also that of each of its listed formats."""
        if row["owner"] is None:
            return None
        app = row["owner"].removeprefix("*")
        listed = [key for key, fmt in packs.formats.items() if fmt["Application"] == app and not fmt.get("Fallback")]
        if row["owner"] == app:
            return {app: art}
        return dict.fromkeys(([row["owner"]] if row["all"] else []) + listed, art)
    try:
        wrong, trips = [], []
        for added in ((), table["added"]):
            module.use_custom(added)
            for number, row in enumerate(table["names"]):
                source = folder / f"One {len(added)} {number}"
                (source / row["path"]).parent.mkdir(parents=True)
                (source / row["path"]).write_bytes(art)
                found = taken(source)
                if found != wanted(row):
                    wrong.append((row["path"], len(added), found and sorted(found)))
        # A folder in a folder: the inner of the two says what is in it.
        module.use_custom(())
        inner = [artwork_owner(Path(name), packs.formats) for name in ("My pack/FileTypes/Beyond/Blender.png", "Beyond/filetypes/Blender-files.png",
                                                                       "BEYOND/More/Blender.png", "FileTypes/More/pcraft.png", "More/PhotoCraft.png")]
        ok = (not wrong and len(table["names"]) >= 31 and sum(row["owner"] is None for row in table["names"]) >= 4 and
              inner == [("blender", False), ("*blender", True), ("blender", False), (".pcraft", False), ("PhotoCraft", False)])
        check(ok, ARTWORK_NAME_TITLES[0] + ("" if ok else f"; {wrong}, {inner}"))

        # Each owner of the table once, with an image of its own, and PNG taken from what PhotoCraft's art draws.
        paths = {"PhotoCraft.png": "PhotoCraft", "Beyond/Blender.png": "blender", "Beyond/PhotoCraft with Roodini.png": "photocraftwithroodini",
                 "Beyond/7-Zip.png": "app7zip", "Beyond/微信.png": "u5faeu4fe1", "FileTypes/psd.png": ".psd", "FileTypes/Blender-files.png": "*blender",
                 "FileTypes/Blender Files-files.png": "*blenderfiles", "FileTypes/PhotoCraft-files.png": "*PhotoCraft",
                 "FileTypes/PhotoCraft Files-files.png": "*photocraftfiles", "FileTypes/PhotoCraft with Roodini-files.png": "*photocraftwithroodini",
                 "FileTypes/微信-files.png": "*u5faeu4fe1"}
        images = {path: png_square(64, 0x102030ff + number * 0x0c110700) for number, path in enumerate(paths)}
        whole = {item: images[path] for path, item in paths.items()}
        whole.update({key: images["FileTypes/PhotoCraft-files.png"] for key, fmt in packs.formats.items()
                      if fmt["Application"] == "PhotoCraft" and not fmt.get("Fallback") and key not in (".psd", ".png")})
        source = zipped(folder / "Whole.zip", {**images, "bettericon-pack.json": json.dumps(dict(
            Format="BetterIcon.IconPack", Version=1, Name="Whole", Author="Fixture", ClearedFileTypes=[".png"]))})
        computers = ((), ["Blender"], ["Blender Files"], ["PhotoCraft Files", "PhotoCraft with Roodini"], table["added"])
        for sender in computers:
            module.use_custom(sender)
            first = packs.import_from(source)
            there = held(first)
            packs.export(packs.all[first], folder / "Sent.zip")
            members = sorted(zipfile.ZipFile(folder / "Sent.zip").namelist())
            for receiver in computers:
                module.use_custom(receiver)
                again = held(packs.import_from(folder / "Sent.zip"))
                if not there == again == whole:
                    trips.append((sender, receiver, sorted(set(there.items()) ^ set(whole.items())), sorted(set(again.items()) ^ set(whole.items()))))
        want = sorted(["bettericon-pack.json", "PhotoCraft.png", "Beyond/blender.png", "Beyond/photocraftwithroodini.png", "Beyond/app7zip.png",
                       "Beyond/u5faeu4fe1.png", *(f"FileTypes/{key[1:]}.png" for key in whole if key.startswith(".")),
                       *(f"FileTypes/{item[1:]}-files.png" for item in whole if item.startswith("*"))])
        ok = not trips and members == want and ".png" not in whole
        check(ok, ARTWORK_NAME_TITLES[1] + ("" if ok else f"; {[(a, b, [i for i, _ in c], [i for i, _ in d]) for a, b, c, d in trips]}, {members}"))

        module.use_custom(())
        notes = []
        for members in ({"PhotoCraft.png": art, "Blender.png": art, "readme.txt": b"none", "__MACOSX/Krita.png": art, ".hidden/Krita.png": art},
                        {"A pack/Krita.png": art, "A pack/Blender.PNG": art, "A pack/Beyond/Blender.png": art},
                        {"Holiday.png": art, "FileTypes/Blender.png": art, "Beyond/FilmCraft.webp": b"", "Beyond/!!!.png": art, "PhotoCraft.png": art},
                        {"FileTypes/Blender.png": art, "PhotoCraft.png": art}, {"Beyond/FilmCraft.png": art, "PhotoCraft.png": art},
                        {"Beyond/!!!.png": art, "PhotoCraft.png": art}, {"psd.png": art, "PhotoCraft.png": art},
                        {"Blender-files.png": art, "PhotoCraft.png": art}, {"Photo Craft.png": art, "PhotoCraft.png": art},
                        {"PhotoCraft Help.png": art, "FilmCraft.png": art},
                        {"PhotoCraft.png": art, "PhotoCraft.svg": b"<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'/>"}):
            unused = []
            packs.import_from(zipped(folder / "Notes.zip", members), unused=unused)
            notes.append(unused_text(unused, packs.formats))
        refused = refusal(lambda: packs.import_from(zipped(folder / "None.zip", {"Blender.png": art})))
        beyond, types = " Icons for other apps go in a folder named Beyond.", " Artwork for file types goes in a folder named FileTypes."
        want = ["Not used: Blender.png." + beyond, "Not used: Blender.PNG and Krita.png." + beyond,
                "Not used: Holiday.png, Beyond/!!!.png and 2 more." + beyond,
                "Not used: FileTypes/Blender.png. Artwork for an app’s files is named like PhotoCraft-files.png.",
                "Not used: Beyond/FilmCraft.png. Icons for ArtCraft apps go in the pack’s own folder.", "Not used: Beyond/!!!.png.",
                "Not used: psd.png." + types, "Not used: Blender-files.png." + types,
                "Not used: Photo Craft.png. Icons for ArtCraft apps are named like PhotoCraft.png.",
                "Not used: PhotoCraft Help.png. Icons for ArtCraft apps are named like PhotoCraft.png.", ""]
        ok = notes == want and refused == ("No artwork in it is named for an ArtCraft app or a file type, as PhotoCraft.png is. "
                                           "Not used: Blender.png." + beyond)
        check(ok, ARTWORK_NAME_TITLES[2] + ("" if ok else f"; {notes}, {refused!r}"))

        def imported(members, cleared=()):
            """The names of the images a pack was made of and what is said of the others, or why it was refused."""
            unused, about = [], dict(Format="BetterIcon.IconPack", Version=1, Name="Pairs", ClearedFileTypes=list(cleared))
            try:
                key = packs.import_from(zipped(folder / "Pairs.zip", {**members, "bettericon-pack.json": json.dumps(about)}), unused=unused)
            except ValueError as exc:
                return str(exc)
            packs.reload()
            return " ".join(sorted(set(packs.all[key].names.values()))) + ". " + unused_text(unused, packs.formats)
        # The formats go PNG first here, and SVG first on Windows, where BetterIcon has the same rule.
        vector = b"<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'/>"
        seen = [imported(members) for members in (
            {"PhotoCraft.png": art, "PhotoCraft with Roodini.svg": vector}, {"PhotoCraft.svg": vector, "PhotoCraft with Roodini.png": art},
            {"PhotoCraft.png": art, "PhotoCraft with Roodini.svg": vector, "PhotoCraft with Ink.svg": vector},
            {"PhotoCraft Dark.png": art, "PhotoCraft Light.svg": vector}, {"PhotoCraft.png": art, "PhotoCraft-files.svg": vector},
            {"Beyond/Notepad.svg": vector, "Beyond/Notepad++.png": art}, {"FileTypes/PhotoCraft-files.svg": vector, "FileTypes/PhotoCraft-PSD.png": art},
            {"ArtCraft Launcher.png": art, "ArtCraftLauncher.svg": vector}, {"Beyond/7-Zip.png": art, "Beyond/7-zip.svg": vector},
            {"FileTypes/krita-files.png": art, "FileTypes/Krita_files.svg": vector},
            # No other image stands in for an item's own that is damaged. Two of its own in one format leave the choice to the formats.
            {"PhotoCraft.svg": vector[:20], "PhotoCraft with Roodini.png": art},
            {"128/PhotoCraft.svg": vector, "256/PhotoCraft.svg": vector, "source/PhotoCraft-source.png": art},
            {"a/PhotoCraft.png": art, "b/PhotoCraft.png": art, "PhotoCraft.svg": vector})]
        files_hint = " Artwork for an app’s files is named like PhotoCraft-files.png."
        want = ["PhotoCraft.png. Not used: PhotoCraft with Roodini.svg." + beyond, "PhotoCraft.svg. Not used: PhotoCraft with Roodini.png." + beyond,
                "PhotoCraft.png. Not used: PhotoCraft with Ink.svg and PhotoCraft with Roodini.svg." + beyond,
                "PhotoCraft Dark.png. Not used: PhotoCraft Light.svg." + beyond, "PhotoCraft.png. Not used: PhotoCraft-files.svg." + types,
                "Notepad.svg. Not used: Beyond/Notepad++.png.", "PhotoCraft-files.svg. Not used: FileTypes/PhotoCraft-PSD.png." + files_hint,
                "ArtCraft Launcher.png. ", "7-Zip.png. ", "krita-files.png. ", "PhotoCraft: The SVG file is damaged or incomplete.",
                "PhotoCraft-source.png. ", "Multiple .png icons for PhotoCraft."]
        check(seen == want, ARTWORK_NAME_TITLES[3] + ("" if seen == want else f"; {seen}"))
        seen = [imported({"FileTypes/LightCraft.png": art, "FileTypes/CADCraft.png": art, "FileTypes/dxf.png": art, "FileTypes/PhotoCraft.png": art,
                          "FileTypes/WordCraft-files.png": art}), imported({"PhotoCraft.png": art, "FileTypes/FilmCraft.png": art}, [".fcproj"]),
                imported({"FileTypes/LightCraft.png": art})]
        want = ["PhotoCraft.png WordCraft-files.png dxf.png. Not used: FileTypes/CADCraft.png and FileTypes/LightCraft.png." + files_hint,
                "PhotoCraft.png. Not used: FileTypes/FilmCraft.png." + files_hint, "No artwork in it is named for an ArtCraft app or a file type, as "
                "PhotoCraft.png is. Not used: FileTypes/LightCraft.png." + files_hint]
        check(seen == want, ARTWORK_NAME_TITLES[4] + ("" if seen == want else f"; {seen}"))
    finally:
        module.use_custom(())
        shutil.rmtree(folder, ignore_errors=True)


OTHERS_TITLES = (
    "a pack can be chosen for apps when it has an icon for any app and for files when it has art for any files, whether or not those "
    "apps are added here, and its count of other apps is of those it has an icon for",
    "a pack with art only for the files of apps that are not added has a count line of its own, and such art shows in the lists' "
    "previews where a pack has nothing else",
    "a pack whose only art is for apps that are not added can be edited and keeps that art, and a new pack still needs an icon",
    "an image for an app that is not added that is gone or cut short leaves out that app's art alone, which an export tells, and the "
    "pack can still be chosen",
    "a pack that was imported before is known by its name, its author and its artwork, and one that differs in any of them is "
    "another pack")


@group(*OTHERS_TITLES)
def packs_for_others():
    """Personal packs with art for apps that are not added, without the window."""
    import catalog as module
    folder = home / "for others"
    folder.mkdir()
    packs = Packs(payload, folder / "data")
    a, b, c = (png_square(64, color) for color in (0x3060c0ff, 0xc06030ff, 0x60c030ff))

    def look(key):
        model = packs.all[key].model()
        return [model[name] for name in ("canApps", "canFiles", "beyond", "hasPreview", "hasFilePreview")]

    def colors(strip):
        """The colors a preview strip shows, one for each picture."""
        if strip is None:
            return []
        shown = GdkPixbuf.Pixbuf.new_from_file(strip)
        return [rgba(shown, 32 + 70 * place, 32) for place in range((shown.get_width() + 6) // 70)]
    try:
        kinds = {"icon": {"Beyond/Krita.png": a}, "files": {"FileTypes/Krita-files.png": b}, "both": {"Beyond/Krita.png": a, "FileTypes/Blender-files.png": b},
                 "mixed": {"Beyond/Krita.png": a, "FileTypes/pcraft.png": c}, "with ArtCraft's": {"PhotoCraft.png": c, "Beyond/Krita.png": a, "Beyond/Blender.png": b},
                 "ArtCraft's": {"PhotoCraft.png": c}, "ArtCraft's files": {"FileTypes/pcraft.png": c}}
        made = {name: packs.import_from(zipped(folder / f"{name}.zip", members)) for name, members in kinds.items()}
        seen = {name: look(key) for name, key in made.items()}
        module.use_custom(["Krita"])
        packs.reload()
        with_krita = {name: look(key) for name, key in made.items()}
        module.use_custom(())
        packs.reload()
        want = {"icon": [True, False, 1, True, False], "files": [False, True, 0, True, True], "both": [True, True, 1, True, True],
                "mixed": [True, True, 1, True, True], "with ArtCraft's": [True, False, 2, True, False],
                "ArtCraft's": [True, False, 0, True, False], "ArtCraft's files": [False, True, 0, True, True]}
        added = {**want, **{name: [*want[name][:2], count, *want[name][3:]] for name, count in {"icon": 0, "both": 0, "mixed": 0, "with ArtCraft's": 1}.items()}}
        ok = seen == want and with_krita == added
        check(ok, OTHERS_TITLES[0] + ("" if ok else f"; {seen}, with Krita added {with_krita}"))

        two = packs.import_from(zipped(folder / "Two.zip", {"FileTypes/Krita-files.png": b, "FileTypes/Blender-files.png": a}))
        lines = [packs.file_summary(packs.all[key]) for key in (made["files"], two, made["mixed"], made["ArtCraft's"], made["icon"])]
        blue, orange, green = (tuple(bytes.fromhex(color)) for color in ("3060c0ff", "c06030ff", "60c030ff"))
        strips = [[colors(packs.preview(packs.all[made[name]], files)) for files in (False, True)] for name in ("icon", "files", "both", "mixed", "with ArtCraft's")]
        ok = (lines == ["Files of 1 other app", "Files of 2 other apps", None, None, None] and
              strips == [[[blue], []], [[orange], [orange]], [[blue], [orange]], [[blue], [green]], [[green], []]])
        check(ok, OTHERS_TITLES[1] + ("" if ok else f"; {lines}, {strips}"))

        key = made["both"]
        packs.save("Renamed", "Fixture", {}, editing=key, unlisted={}, names={}, lost={})
        kept = packs.all[key]
        renamed = [kept.name, kept.others()["krita"].read_bytes() == a, kept.others(True)["blender"].read_bytes() == b, look(key)]
        nothing = [refusal(lambda: packs.save("Nothing", "", {}, unlisted={})), refusal(lambda: packs.save("Nothing", "", {}, editing=made["ArtCraft's"], unlisted={}))]
        ok = renamed == ["Renamed", True, True, want["both"]] and nothing == ["Choose at least one icon for the pack."] * 2
        check(ok, OTHERS_TITLES[2] + ("" if ok else f"; {renamed}, {nothing}"))

        lost, output = [], folder / "Lost.zip"
        for body in (None, a[:len(a) // 2]):
            image = packs.images / (hashlib.sha256(a).hexdigest() + ".png")
            if body is None:
                image.unlink()
            else:
                # Nothing read it in full so far, so only a look at all of it tells.
                image.write_bytes(body)
            packs.reload()
            written = packs.export(packs.all[key], output)
            lost.append([written.beyond, list(written.others(True)), written.left_out, sorted(zipfile.ZipFile(output).namelist()), written.can_apps,
                         written.model()["beyond"]])
        packs.import_from(folder / "icon.zip")
        packs.reload()
        ok = (lost == [[{"krita": None}, ["blender"], {"apps": {}, "files": {}}, ["FileTypes/blender-files.png", "bettericon-pack.json"], True, 0]] * 2 and
              packs.all[key].others()["krita"].read_bytes() == a)
        check(ok, OTHERS_TITLES[3] + ("" if ok else f"; {lost}"))

        meta = dict(Format="BetterIcon.IconPack", Version=1, Name="Same", Author="Fixture")

        def described(name, members, **changes):
            return packs.import_from(zipped(folder / f"{name}.zip", {**members, "bettericon-pack.json": json.dumps(dict(meta, **changes))}))
        members = {"PhotoCraft.png": c, "Beyond/Krita.png": a, "FileTypes/Krita-files.png": b}
        first = described("Same", members)
        apart = [described("Other", members, Name="Other"), described("Author", members, Author="Somebody"), described("Art", {**members, "Beyond/Krita.png": b}),
                 described("Files", {**members, "FileTypes/Krita-files.png": a}), described("Fewer", {"PhotoCraft.png": c, "Beyond/Krita.png": a})]
        # The same artwork under other file names.
        again = described("Again", {"PhotoCraft dark.png": c, "Beyond/krita.png": a, "FileTypes/KRITA files.png": b})
        twins = [[twin.id for twin in packs.twins(packs.all[key])] for key in (first, again, *apart)]
        ok = twins == [[again], [first], [], [], [], [], []]
        check(ok, OTHERS_TITLES[4] + ("" if ok else f"; {twins}"))
    finally:
        module.use_custom(())
        shutil.rmtree(folder, ignore_errors=True)


UNUSED_TITLES = (
    "artwork goes once nothing refers to it, after its pack is edited or removed, while an image another pack shares stays",
    "artwork stays while the last Apply recorded it, a desktop entry or the backup of one names it, an applied file icon "
    "was made from it or the editor holds it, and a file BetterIcon didn't name so is left alone",
    "nothing is deleted while a pack's record, the backups of the desktop entries or the record of the file icons can't "
    "be read, or while a copy of one lies beside it that can't, whatever it is called, and what a whole copy names stays",
    "artwork nothing names stays where BetterIcon didn't take it out of use itself, as that of a pack that was lost under an "
    "earlier version, also when such a version has changed the packs since",
    "a save that fails does not make BetterIcon forget which artwork it took out of use",
    "a pack can be edited whatever the size of an image BetterIcon stored for it, and its file types take that image too")


@group(*UNUSED_TITLES)
def unused_artwork(formats):
    """What the removal of unused artwork deletes and what it leaves, in a data folder of its own."""
    from project_icons import ProjectIcons
    folder = home / "unused"
    data, apps, desktop_dir = folder / "data", folder / "applications", folder / "added"
    for path in (apps, desktop_dir):
        path.mkdir(parents=True)
    packs, backend, project = Packs(payload, data), DesktopIcons(data, apps), ProjectIcons(data, formats)
    art = {name: png_square(64, color) for name, color in dict(
        shared=0x101010ff, old=0x202020ff, new=0x303030ff, gone=0x404040ff, applied=0x505050ff, entry=0x606060ff, backup=0x707070ff,
        record=0x808080ff, icon=0x909090ff, editor=0xa0a0a0ff, added=0xb0b0b0ff).items()}

    def image(name):
        return packs.images / (hashlib.sha256(art[name]).hexdigest() + ".png")

    def there():
        return sorted(name for name in art if image(name).is_file())

    def clean(*more):
        try:
            return packs.clean([*more, *backend.named([str(desktop_dir)]), project.named()])
        except (OSError, ValueError) as exc:
            return type(exc).__name__

    def stock():
        """Every image there, and taken out of use by the removal of a pack that had them all."""
        key = packs.save("All", "Fixture", dict(zip(CRAFT, art.values())))
        packs.remove(packs.all[key])
    try:
        keep = packs.save("Keep", "Fixture", {"PhotoCraft": art["shared"]})
        key = packs.save("Edited", "Fixture", {"PhotoCraft": art["shared"], "FilmCraft": art["old"]})
        packs.save("Edited", "Fixture", {"PhotoCraft": art["shared"], "FilmCraft": art["new"]}, editing=key)
        # An item of an app no list names now still belongs to its pack.
        record = json.loads(packs.record(packs.all[keep]).read_text())
        record["icons"]["UnheardCraft"] = hashlib.sha256(art["gone"]).hexdigest()
        packs.record(packs.all[keep]).write_text(json.dumps(record))
        image("gone").write_bytes(art["gone"])
        packs.reload()
        steps = [there(), clean(), there()]
        packs.remove(packs.all[key])
        steps += [there(), clean(), there()]
        packs.remove(packs.all[keep])
        steps += [clean(), there()]
        want = [["gone", "new", "old", "shared"], 1, ["gone", "new", "shared"], ["gone", "new", "shared"], 1, ["gone", "shared"], 2, []]
        check(steps == want, UNUSED_TITLES[0] + ("" if steps == want else f"; {steps}"))
        # Everything else that can name an image, each with one of its own, and files of other names beside them.
        stock()
        strangers = [packs.images / name for name in ("notes.txt", "0" * 64 + ".jpg", "0" * 63 + ".png", "A" * 64 + ".png")]
        for path in strangers:
            path.write_text("mine")
        link = packs.images / ("1" * 64 + ".png")
        link.symlink_to(strangers[0])
        entry = "[Desktop Entry]\nType=Application\nName={}\nExec=/usr/bin/true\nIcon={}\n"
        (apps / "own.desktop").write_text(entry.format("PhotoCraft", image("entry")))
        (apps / "nowhere.desktop").symlink_to(folder / "nothing")
        (desktop_dir / "added.desktop").write_text(entry.format("FilmCraft", image("added")))
        original = entry.format("GridCraft", image("backup")).encode()
        records = {str(apps / "away.desktop"): dict(craft="GridCraft", original=base64.b64encode(original).decode(),
                                                    originalIcon=str(image("record")), applied="0" * 64)}
        backend.file.write_text(json.dumps(records))
        name = "bettericon-project-pcraft-" + image("icon").stem[:16]
        project.record.write_text(json.dumps(dict(CLEAN, keys=[".pcraft"], types={"application/x-artcraft-pcraft": dict(
            icon=name, key=".pcraft", globs=[], suffixes=[".pcraft"])})))
        used = [json.dumps(dict(appliedArt={"PhotoCraft": str(image("applied"))})), str(image("editor"))]
        went, left = clean(*used), there()
        ok = (went == 4 and left == ["added", "applied", "backup", "editor", "entry", "icon", "record"] and
              all(path.is_file() for path in strangers) and link.is_symlink())
        check(ok, UNUSED_TITLES[1] + ("" if ok else f"; {went} went, left {left}"))
        # One thing after another that can't be read, with nothing in use but for that.
        for path in (backend.file, project.record, *apps.iterdir(), *desktop_dir.iterdir()):
            path.unlink()
        cut, whole = '{"Name": "cut', json.dumps(dict(Name="Mine", Author="", icons={"PhotoCraft": image("gone").stem}))
        (packs.store / "aside").mkdir()
        seen = {}
        for path, text in ((packs.store / "broken.json", cut), (packs.store / "Mine.json.bak", cut), (packs.store / "aside/Mine", cut),
                           (backend.file, "{"), (backend.file, "[]"), (backend.file.with_name("desktop-backups.json.old"), "{}"),
                           (project.record, "{"), (project.record, json.dumps(dict(CLEAN, version=3))),
                           (project.record.with_name("project-file-icons.damaged.json"), "{")):
            path.write_text(text)
            stock()
            seen[f"{path.name} {text[:9]}"] = isinstance(clean(), str), there() == sorted(art)
            path.unlink()
        copy = packs.store / "Mine, before I changed it"
        copy.write_text(whole)
        stock()
        seen["a whole copy"] = clean(), there()
        copy.unlink()
        for folder_name in (packs.store, apps):
            stock()
            folder_name.chmod(0o300)
            seen[f"{folder_name.name}, which can't be listed"] = isinstance(clean(), str) or os.geteuid() == 0, there() == sorted(art)
            folder_name.chmod(0o700)
        stock()
        seen["nothing"] = clean(), there()
        want = {**dict.fromkeys(seen, (True, True)), "a whole copy": (len(art) - 1, ["gone"]), "nothing": (len(art), [])}
        check(seen == want, UNUSED_TITLES[2] + ("" if seen == want else f"; {seen}"))
        # A record that comes and goes beside BetterIcon, as when an earlier version ran with a pack that was lost then. What
        # BetterIcon noted before counts no more, and what it takes out of use from then on does.
        stock()
        lost = packs.store / "lost.json"
        lost.write_text(whole)
        lost.rename(folder / "lost.json")
        seen = [clean(), there() == sorted(art)]
        key = packs.save("Own", "Fixture", {"PhotoCraft": art["new"]})
        packs.remove(packs.all[key])
        seen += [clean(), there() == sorted(set(art) - {"new"}), Packs(payload, data).clean([]), there() == sorted(set(art) - {"new"})]
        ok = seen == [0, True, 1, True, 0, True]
        check(ok, UNUSED_TITLES[3] + ("" if ok else f"; {seen}, left {there()}"))
        import packs as module
        key = packs.save("Full disk", "Fixture", {"PhotoCraft": art["old"]})
        packs.save("Full disk", "Fixture", {"PhotoCraft": art["new"]}, editing=key)
        real = module.save_json

        def full(path, obj):
            if path.parent == packs.store:
                real(path.with_name("half.json"), obj)
                path.with_name("half.json").unlink()
                raise OSError(28, "No space left on device")
            real(path, obj)
        try:
            with patch.object(module, "save_json", full):
                packs.save("Full disk", "Fixture", {"PhotoCraft": art["gone"]}, editing=key)
            failed = False
        except OSError:
            failed = True
        seen = [failed, image("old").is_file(), clean(), image("old").is_file(), image("new").is_file()]
        ok = seen == [True, True, 1, False, True]
        check(ok, UNUSED_TITLES[4] + ("" if ok else f"; {seen}"))
        # A limit of a few bytes stands in for an image of more than 16 MB.
        with patch.object(module, "LIMIT", 40):
            try:
                packs.save("Another name", "Fixture", dict(packs.all[key].icons), editing=key)
                seen = [packs.all[key].name, packs.all[key].icons["PhotoCraft"].read_bytes() == art["new"],
                        module.stored_image(packs.all[key].icons["PhotoCraft"]) == art["new"]]
            except ValueError as exc:
                seen = [str(exc)]
            chosen = folder / "chosen.png"
            chosen.write_bytes(art["new"])
            try:
                packs.save("Another name", "Fixture", {"PhotoCraft": chosen}, editing=key)
                seen.append("taken")
            except ValueError as exc:
                seen.append(str(exc))
        ok = seen == ["Another name", True, True, "Choose a regular artwork file up to 16 MB."]
        check(ok, UNUSED_TITLES[5] + ("" if ok else f"; {seen}"))
    finally:
        shutil.rmtree(folder, ignore_errors=True)


REPAIR_TITLE = ("damaged files of a downloaded pack, a WebP, a PNG and an SVG, leave out their items, and downloading the "
                "pack again fetches those files alone")


@group(REPAIR_TITLE)
def repaired_download():
    """A downloaded pack's damaged artwork through the real catalog helper and a local pack source."""
    folder = home / "repair"
    key = "Craft-Icons-Bisup/Repair"
    files = {"PhotoCraft.webp": WEBP["A2"], "FilmCraft.png": png_square(64, 0x3060c0ff), "GridCraft.svg": svg_square(64),
             "WordCraft.png": png_square(64, 0xc06030ff)}
    # A sound .ico that GdkPixbuf refuses, because it holds a PNG, is no reason to download anything again.
    inside = png_square(48, 0xc06030ff)
    icon = struct.pack("<HHHBBBBHHII", 0, 1, 1, 48, 48, 0, 0, 1, 32, len(inside), 22) + inside
    resources, data = helper_fixture(folder / "helper", [(f"{key}/{name}", f"{key}/{name}", body)
                                                         for name, body in {**files, "WordCraft.ico": icon}.items()], [key])
    source = folder / "source"
    os.environ["BETTERICON_PACK_SOURCE"] = str(source)
    try:
        packs = Packs(resources, data)
        icons = dict(packs.all[key].icons)
        row = next(row for row in packs.rows if row["ID"] == key)
        packs.verify([row])
        intact = (len(icons) == 4 and any(path.endswith("WordCraft.ico") for path in row["Fallbacks"][str(icons["WordCraft"])]) and
                  not packs.incomplete(row) and packs.build(row).left_out["apps"] == {})
        # The source lacks the file that stays whole: asking for it would fail the download.
        for craft, name in (("PhotoCraft", "PhotoCraft.webp"), ("FilmCraft", "FilmCraft.png"), ("GridCraft", "GridCraft.svg")):
            icons[craft].write_bytes(files[name][:len(files[name]) * 3 // 4])
            (source / key / name).parent.mkdir(parents=True, exist_ok=True)
            (source / key / name).write_bytes(files[name])
        whole = icons["WordCraft"].stat()
        packs.verify([row])
        seen, status = packs.build(row), row["Status"]
        rows = packs.acquire(key)
        packs.verify(rows)
        packs.use_rows(rows, [key])
        now = packs.all[key]
        ok = (intact and status == "Downloaded" and packs.incomplete(row) is False and sorted(seen.icons) == ["WordCraft"] and
              sorted(seen.left_out["apps"]) == sorted(seen.lost["icons"]) == ["FilmCraft", "GridCraft", "PhotoCraft"] and
              now.left_out["apps"] == now.lost["icons"] == {} and
              all(now.icons[name.split(".")[0]].read_bytes() == body for name, body in files.items()) and
              icons["WordCraft"].stat().st_mtime_ns == whole.st_mtime_ns and icons["WordCraft"].stat().st_ino == whole.st_ino)
        check(ok, REPAIR_TITLE + ("" if ok else f"; intact {intact}, {status}, then {sorted(seen.icons)}, {seen.left_out}, repaired "
                                                f"{sorted(now.icons)}, {now.left_out}"))
    finally:
        del os.environ["BETTERICON_PACK_SOURCE"]
        shutil.rmtree(folder, ignore_errors=True)


BACKUP_TITLES = (
    "while the backups of the desktop entries can't be read, neither Apply nor Restore changes an entry, the message names "
    "the file, and the file stays as it is",
    "files BetterIcon can make again are set aside when they can't be read: the record of the file icons, whose Restore "
    "still works, and the list of the apps known")


@group(*BACKUP_TITLES)
def unreadable_records(cat, formats, photo):
    """Records of applied icons that can't be read."""
    from project_icons import ProjectIcons
    folder = home / "unreadable"
    data = folder / "data"
    data.mkdir(parents=True)
    image = folder / "PhotoCraft.png"
    image.write_bytes(png_square(64, 0x20c0a0ff))
    backend = DesktopIcons(data)
    copy = backend.apps / photo.name
    name = str(backend.file).replace(str(home), "~", 1)
    told = (f"BetterIcon can’t read {name}, where it keeps the original icons of your apps. Until that file is repaired or a "
            "copy of it is put back, every app icon stays as it is.")
    project = ProjectIcons(data, formats)
    icons = home / ".local/share/icons"
    before = set(icons.rglob("*"))
    try:
        cat.discover()
        backend.apply(backend.review(cat.entries, {"PhotoCraft": image}))
        cat.discover()
        whole, themed = backend.file.read_bytes(), copy.read_bytes()
        seen = []
        for body in (whole[:len(whole) // 2], b"[]", b'{"x": 5}', b"\xff\xfe"):
            backend.file.write_bytes(body)
            prefs = folder / "preferences.json"
            prefs.write_text(json.dumps(dict(appliedPack="Personal/x")))
            fresh = dict(config=prefs, pack="Personal/x", icons={"PhotoCraft": str(image)})
            seen.append((refusal(lambda: backend.review(cat.entries, {"FilmCraft": image})) == told,
                         refusal(lambda: backend.review(cat.entries, {}, True)) == told,
                         backend.sync(fresh).note == told, backend.known_records() == {},
                         backend.file.read_bytes() == body and copy.read_bytes() == themed))
        backend.file.write_bytes(whole)
        backend.apply(backend.review(cat.entries, {}, True))
        ok = all(all(row) for row in seen) and not copy.exists()
        check(ok, BACKUP_TITLES[0] + ("" if ok else f"; {seen}, restored afterwards {not copy.exists()}"))
        project.apply({".pcraft": image})
        half = project.record.read_bytes()[:200]
        project.record.write_bytes(half)
        backend.known.write_text("[1, 2")
        result = project.reconcile()
        again = project.reconcile()
        cat.discover()
        backend.remember(cat.entries)
        restored = project.restore()
        spared = data / "project-file-icons.damaged.json"
        apart = data / "desktop-apps.damaged.json"
        left = [path for path in set(icons.rglob("*")) - before if not path.is_dir()]
        ok = (result.error is None and result.spared == spared and spared.read_bytes() == half and again.spared is None and
              apart.read_text() == "[1, 2" and json.loads(backend.known.read_text())["known"] == sorted(cat.entries) and
              restored.spared is None and json.loads(project.record.read_text()) == CLEAN and not project.package.exists() and
              not left and not any(project.store.glob("*")))
        check(ok, BACKUP_TITLES[1] + ("" if ok else f"; {result.error!r}, {result.spared}, {sorted(p.name for p in data.iterdir())}"))
    finally:
        for path in (project.package, copy):
            path.unlink(missing_ok=True)
        # Only the record said which folders in the icon themes BetterIcon made, so those stay, empty.
        for path in sorted(set(icons.rglob("*")) - before, reverse=True):
            path.rmdir() if path.is_dir() else path.unlink()
        if project.mime.is_dir():
            subprocess.run(["update-mime-database", str(project.mime)], check=True)
        subprocess.run(["update-desktop-database", "-q", str(backend.apps)], check=True)
        shutil.rmtree(folder, ignore_errors=True)
        cat.discover()


PAGE_TITLES = (
    "a small Launcher shows both answers of the download offer whole",
    "the Launcher's foot shows the letters that were typed in the shortcut's place, and how to clear them where there is room",
    "Return on the offer's Not now answers the offer and opens no app, and the keys then go on in the Launcher",
    "Return opens the app a typed filter has made ready",
    "Return held down on the offer's Not now answers the offer once and opens no app",
    "Space and Return on the offer's larger buttons press them and leave the typed letters and the apps alone",
    "the keyboard's menu on an app offers what a right-click offers, also for a developer build, and Escape gives the keys back to the Launcher",
    "the keyboard's menu in a pack's preview does not offer to hide the app",
    "a system's own request for a menu opens that of the app the keys act on, and a right-click beside the apps opens none",
    "Space on the Launcher's apps with nothing typed is no letter: every app stays, and the foot keeps the shortcut",
    "what is typed on another control of the Launcher filters the apps and takes the keys there",
    "assistive technology is told of another app as its name is typed, and of none when the Launcher is only drawn again",
    "the app Return opens keeps a mark of its own, and is told to assistive technology, while the pointer is over another one",
    "Escape gives up a drag: the window stays and the order is not changed",
    "a drag goes on when the Launcher is drawn again under it, and the app lands where it is let go",
    "an app that is clicked while the Launcher is drawn again opens",
    "while a filter is typed, Return goes to the app that is left when the one that was ready is gone",
    "a size that is typed while the page is drawn again stays as it is typed",
    "Return in an empty Pack name keeps the editor open with a message and the chosen artwork, and the keys stay in the field",
    "Return in Pack name saves the pack once and closes the editor",
    "Return in Author saves an edited pack once",
    "Escape and Cancel leave the editor without saving",
    "Return in the shortcut's window saves, and Cancel does not",
    "a pack with an icon for one of the apps says so in the singular, and its tooltip has the pack's own count",
    "a pack's long name is shortened and whether it is on this computer stays whole",
    "in an open pack list the keys and the pointer share one choice, and the one that moved last decides what Return takes",
    "a pointer that rests on the open pack list does not take the choice back from the keys",
    "the wheel gives the choice to the pack it brings under the pointer, also after a key",
    "a pack list that a key opens under a resting pointer keeps the pack in use as its choice",
    "one row of the pack list is filled, the one Return takes, and Page Down moves it by a screen",
    "a letter typed in an open pack list goes to the next pack that begins with it, and round to the first again. Letters typed quickly are "
    "the beginning of one name, and a later one begins anew",
    "after a pack was chosen by key the keys stay on the pack list's button",
    "the button that puts the original file icons back says so when the pointer rests on it",
    "a size chosen with the slider or with the wheel while the page is drawn again is saved as it was chosen",
    "every button that is pressed while the page is drawn again still does its work",
    "an app that is hidden while another one is dragged is gone once the drag is given up",
    "Page Up moves the choice by a screen, and a pointer that stirs right after a key does not take it",
    "Shift+Tab closes an open pack list and goes on, and the keys then work on the page",
    "the keys go back to the menu's button that led to the editor once the pack is saved",
    "after a pack was chosen while the Launcher opened, Right and Return open an app, also where a dialog was left before",
    "a pack that is removed from the menu by key leaves the keys on the menu's button. Where the button that was pressed is gone they "
    "go on beside it: at the pack list once the icons are restored and, after Reset, at Back",
    "assistive technology is told once of a button that stays, however often the page is drawn",
    "with a system's large text the smallest Launcher still shows both answers of the offer and the app Return opens",
    "what is typed finds any part of an app's name: names that begin with it come first, then those with a word that does, then the "
    "others, and Return opens the first",
    "an arrow key pressed on a button of the Launcher's foot goes into the apps, and Return then opens the app that is lit",
    "Escape while the icon size is dragged brings back the size from before, the rest of the drag counts for nothing, and nothing is "
    "saved, as with the wheel",
    "after the size was dragged, and after the arrow keys, Escape goes back to the size from before the change, and the next Escape "
    "leaves the page",
    "Escape in a second drag of the size goes back to where that drag began and saves nothing, the next one to the size from before "
    "both, and the one after that leaves the page",
    "Escape in the size box takes back what was typed and keeps the keys there, and the next Escape leaves the page",
    "Remove… on an added app keeps the keys and a press while the page is drawn again, and once its app is gone the next one has them",
    "the pack editor's list is one stop for Tab, its buttons say whose they are, and Clear is off where there is nothing to clear",
    "what is typed in the editor's field leaves the rows that fit, Return goes to the first of them and saves nothing, and the arrow "
    "keys go through the rows",
    "Assigned only leaves the rows with artwork, Clear gives the keys back to Choose…, and Escape empties the field before it closes "
    "the editor",
    "Tab leaves an open menu and goes on from its button, also with Shift, and the item in use is in view and marked as it opens",
    "a picture that can't be read is asked for twice and leaves the one its tile has, and the log names its file and the cause once",
    "a tile without a picture asks for it a second time and shows it, without a new state of the app",
    "a tile whose artwork could not be read at the second try either has a frame of the picture's size, until the file can be read",
    "the loading bars, the part of them that moves or is filled and the size slider have round ends as they are drawn, in a light and "
    "a dark color scheme",
    "Apply icons and Save pack have a ring in the color of their words while they have the keys, in all 20 color schemes",
    "Tab from the menu's button into a pack's preview puts a ring around it while no app there is chosen, and around the app once one is",
    "what an action on the Launcher came to stands in its foot until something is typed, and otherwise for nine seconds with the window "
    "in front",
    "so does an icon chosen on a tile, and other news stays in Manage Icons",
    "an action that ends with the same words as the one before is told again, and so is Restore on one app after the other",
    "what is done to an app that was found by typing is told in the place of the letters, until the next one is typed",
    "an action that fails, as with damaged backups, a damaged pack or a full disk, says why in the Launcher's foot",
    "while packs download the foot tells what an action came to without their progress and for nine seconds, a pack that arrives while a "
    "file is chosen or an icon is saved is told as no result, and the status line goes on with the progress",
    "an open pack list tells a pack's new state in its row, with the choice and the place it is scrolled to kept",
)


def window_part(pop, left, top, width, height):
    """The pixels of a part of the window as they are on the screen: rows of (r, g, b)."""
    shot = Gdk.pixbuf_get_from_window(pop.win.get_window(), 0, 0, *pop.win.get_size())
    pixels, line, step = shot.get_pixels(), shot.get_rowstride(), shot.get_n_channels()
    return [[tuple(pixels[at:at + 3]) for at in range(y * line + left * step, y * line + (left + width) * step, step)]
            for y in range(top, top + height)]


def nearest(pixel, colors):
    """The one of some colors ('#rrggbb') that a pixel comes closest to."""
    return min(colors, key=lambda color: sum((a - b) ** 2 for a, b in zip(pixel, bytes.fromhex(color[1:]))))


def round_ends(rows, inside, outside):
    """Whether what is drawn in one of the colors inside, in rows of pixels as high as it is, ends round at the left and at the
    right: its corners have a color outside, and the middle of its ends does not."""
    def drawn(x, row):
        return nearest(row[x], [*inside, *outside]) in inside
    middle = [x for x in range(len(rows[0])) if drawn(x, rows[len(rows) // 2])]
    # A bar's height from its ends it is as high as the rows.
    return bool(middle) and not any(drawn(x, row) for x in (middle[0], middle[-1]) for row in (rows[0], rows[-1])) and all(
        drawn(x, row) for x in (middle[0] + len(rows), middle[-1] - len(rows)) for row in rows)


def page_session():
    """One start of the packaged app in a fresh private home: what real keys and a real pointer do on its page. No network
    is used. Prints PASS lines for the parent."""
    photo, film = fixture()
    launched, actions = home / "launched", []
    # What the page asked for in full, and the addresses of the pictures it asked for.
    asked_for, pictures, native_art = [], [], desktop.Popup.art
    native_run, native_action = Packs.run, BetterIcon.action

    def fixture_run(packs, action, *args):
        if action == "check-updates":
            return dict(revision="a" * 40, baseline="b" * 64, count=0)
        if action in ("acquire", "refresh"):
            raise ValueError(NO_HOST)
        return native_run(packs, action, *args)

    # While this holds something, what the page asks for is only noted.
    notes_only = []

    def noted(self, name, v):
        actions.append(name)
        asked_for.append((name, dict(v)))
        return None if notes_only else native_action(self, name, v)

    def served(self, request):
        pictures.append(request.get_uri())
        return native_art(self, request)

    art = home / "PhotoCraft art.png"
    art.write_bytes(png_square(64))
    titles = iter(PAGE_TITLES)
    with patch.object(Packs, "run", fixture_run), patch.object(BetterIcon, "action", noted), patch.object(desktop.Popup, "art", served):
        app = BetterIcon()
        app.register(None)
        pop = app.popup
        errors = "(window.pageErrors || []).join(' | ')"

        def js(code):
            return script(pop, code)

        def key(*names):
            for name in names:
                xdo("key", name)

        def told(ok, *seen):
            problems = js(errors) if pop.ready else "not loaded"
            title = next(titles)
            check(bool(ok) and not problems, title + ("" if ok and not problems else f"; {[*seen, problems]}"))

        def open_at(tab, launcher=(900, 600), width=None, manage=(790, 570)):
            if pop.win is not None and pop.win.get_visible():
                pop.hide()
                wait(lambda: not pop.win.get_visible())
            app.catalog.update(sizes={"launcher": list(launcher), "manage": list(manage)})
            size = launcher if tab == "launcher" else manage
            pop.open(tab)
            return wait(lambda: pop.ready and pop.win.get_visible() and pop.bounds()[2:] == size and
                        js("document.body.dataset.page") == tab and js("innerWidth") == (width or size[0]), 30)

        def point(selector, dx=.5, dy=.5):
            """Move the pointer onto an element, and return where that is on the screen."""
            at = js(f"(() => {{ const r = {selector}.getBoundingClientRect(); return [r.left + r.width * {dx}, r.top + r.height * {dy}]; }})()")
            _, x, y = pop.web.get_window().get_origin()
            spot = x + int(at[0]), y + int(at[1])
            xdo("mousemove", *spot)
            return spot

        def typed(letters):
            xdo("type", "--delay", 40, letters)
            return wait(lambda: js("prefix") == letters)

        def labels():
            return js("el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())")

        def personal():
            return {p.name: p for p in app.packs.all.values() if p.personal}

        def offered():
            app.catalog.update(offerPacks=True)
            app.render()
            return wait(lambda: js("!el('offer').hidden && !el('offerAsk').hidden"))
        tiles, slow = "[...el('apps').children]", None
        try:
            # ---- The offer, the filter and Return.
            opened = open_at("launcher", (300, 260)) and wait(lambda: js("!el('offer').hidden"), 20)
            js("window.pageErrors = []; addEventListener('error', (e) => pageErrors.push(e.message)); true")
            whole = js("""['offerChoose', 'offerSlimLater'].map((id) => { const b = el(id), r = b.getBoundingClientRect();
                return [b.textContent, r.width > 20 && b.scrollWidth <= b.clientWidth && r.left >= 0 && r.right <= innerWidth]; })""")
            told(opened and whole == [["Get icon packs…", True], ["Not now", True]], opened, whole)
            js("el('apps').focus(); true")
            ready = typed("ph")
            foot = js("""(() => { const f = el('filter').getBoundingClientRect(), g = el('launcherSettings').getBoundingClientRect(), a = el('apps').getBoundingClientRect();
                const name = el('apps').querySelector('[aria-selected=true]').lastElementChild.getBoundingClientRect();
                return [el('filter').innerText.trim(), el('launcherShortcut').hidden, Math.abs(f.left - a.left) < 1 && f.right <= g.left && f.bottom <= innerHeight && f.height > 10,
                    el('filter').getAttribute('role'), name.bottom <= a.bottom + 1]; })()""")
            roomy = js("el('filter').textContent")
            told(ready and foot == ["Apps matching ‘ph’", True, True, "status", True] and roomy == "Apps matching ‘ph’ · Escape shows all", ready, foot, roomy)
            chosen = js("model.apps.find((app) => app.id === selected.apps)?.name")
            key("shift+Tab")
            on_later = wait(lambda: js("document.activeElement.id") == "offerSlimLater")
            before = len(actions)
            key("Return")
            answered = wait(lambda: js("el('offer').hidden") and Catalog().prefs.get("offerPacks") is False)
            wait(lambda: False, .4)
            told(chosen == "PhotoCraft" and on_later and answered and actions[before:] == ["skipPacks"] and not launched.exists() and
                 pop.win.get_visible() and js("[prefix, document.activeElement.id]") == ["ph", "apps"],
                 chosen, on_later, answered, actions[before:], launched.exists(), js("[prefix, document.activeElement.id]"))
            key("Return")
            told(wait(lambda: launched.exists() and not pop.win.get_visible()), actions[-3:])
            launched.unlink(missing_ok=True)
            open_at("launcher", (300, 260))
            offered()
            js("el('apps').focus(); true")
            typed("ph")
            js("el('offerSlimLater').focus(); true")
            before = len(actions)
            xdo("keydown", "Return")
            wait(lambda: False, 1.6)
            xdo("keyup", "Return")
            wait(lambda: False, .4)
            told(actions[before:] == ["skipPacks"] and not launched.exists() and pop.win.get_visible(), actions[before:], launched.exists())

            steps = []
            open_at("launcher")
            for button, pressed, action in (("offerLater", "space", "skipPacks"), ("offerLater", "Return", "skipPacks"),
                                            ("offerDownload", "Return", "downloadPacks"), ("offerClose", "space", "closeDownloads")):
                if button != "offerClose":
                    offered()
                js("el('apps').focus(); true")
                if js("prefix") != "ph":
                    typed("ph")
                seen = wait(lambda: js(f"el('{button}').getClientRects().length > 0"), 20)
                js(f"el('{button}').focus(); true")
                before = len(actions)
                key(pressed)
                done = wait(lambda: action in actions[before:])
                wait(lambda: False, .3)
                steps.append([button, seen and done, actions[before:], js("prefix"), js("el('offer').contains(document.activeElement)"), launched.exists()])
                if button == "offerDownload":
                    wait(lambda: js("!el('offerClose').hidden"), 30)
            told([row[1:] for row in steps] == [[True, ["skipPacks"], "ph", False, False]] * 2 + [[True, ["downloadPacks"], "ph", False, False],
                                                                                               [True, ["closeDownloads"], "ph", False, False]], steps)

            # ---- The keyboard's menu.
            js("el('apps').focus(); true")
            key("Escape")
            wait(lambda: js("prefix") == "")
            js("""model.apps.push({...model.apps[0], id: 'nightly', key: 'dev:PhotoCraft Nightly', name: 'PhotoCraft Nightly', craft: 'PhotoCraft', dev: true}); grids(); true""")
            typed("photocraft")
            key("shift+F10")
            by_key = wait(labels) and labels()
            held = js("el('menu').contains(document.activeElement)")
            key("Escape")
            back = wait(lambda: js("el('menu').hidden && document.activeElement === el('apps')"))
            point(tiles + ".find((tile) => tile.dataset.name === 'PhotoCraft').firstChild")
            xdo("click", 3)
            by_pointer = wait(labels) and labels()
            js("closeMenu(); true")
            key("End", "Right")
            js("el('apps').focus(); true")
            key("Right")
            wait(lambda: js("selected.apps") == "nightly")
            key("shift+F10")
            nightly = wait(labels) and labels()
            js("closeMenu(); true")
            told(by_key == ["Change icon now…", "Restore ArtCraft default…", "Hide from Launcher"] and held and back and by_pointer == by_key and
                 nightly == ["Hide from Launcher"], by_key, held, back, by_pointer, nightly)
            app.render()
            js("el('manageTab').click(); true")
            wait(lambda: js("document.body.dataset.page") == "manage")
            js("el('preview').focus(); true")
            key("Right", "shift+F10")
            in_preview = wait(labels) and labels()
            js("closeMenu(); true")
            told(in_preview == ["Edit icon in pack…", "Restore ArtCraft default…"], in_preview)
            open_at("launcher")
            js("el('apps').focus(); true")
            key("Right")
            wait(lambda: js("selected.apps") != "")
            js("pressedLast = -1000; el('apps').dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true})); true")
            asked = labels()
            js("closeMenu(); true")
            point("el('apps')", .9, .9)
            xdo("click", 3)
            wait(lambda: False, .3)
            told(asked == by_key and labels() == [], asked, labels())

            # ---- What is typed.
            js("el('apps').focus(); selected.apps = ''; grids(); true")
            key("space")
            wait(lambda: False, .3)
            spaced = js("[prefix, el('apps').children.length === model.apps.length, el('filter').textContent, el('launcherShortcut').hidden]")
            told(spaced == ["", True, "", False], spaced)
            js("el('launcherShortcut').focus(); true")
            xdo("type", "--delay", 40, "ph")
            went = wait(lambda: js("[prefix, document.activeElement.id]") == ["ph", "apps"])
            key("Escape")
            back = wait(lambda: js("[prefix, document.activeElement.id, el('launcherShortcut').hidden]") == ["", "apps", False])
            told(went and back, js("[prefix, document.activeElement.id]"))
            js("""(() => { const real = model; update({...real, apps: ['PdfCraft', 'PhotoCraft'].map((name, n) => ({...real.apps[0], id: 'test' + n, key: name, name}))}); return true; })()""")
            active = "(() => { const id = el('apps').getAttribute('aria-activedescendant'); return [id, document.getElementById(id)?.dataset.name]; })()"
            typed("p")
            first = js(active)
            typed_on = xdo("type", "h") or wait(lambda: js("prefix") == "ph")
            second = js(active)
            js("""(() => { window.told = 0; const seen = new MutationObserver((all) => told += all.length); seen.observe(el('apps'), {attributes: true, attributeFilter: ['aria-activedescendant']});
                grids(); grids(); return true; })()""")
            wait(lambda: False, .1)
            told(typed_on and first[1] == "PdfCraft" and second[1] == "PhotoCraft" and first[0] != second[0] and js(active) == second and js("told") == 0,
                 first, second, js(active), js("told"))
            key("Escape")
            app.render()
            wait(lambda: js("model.apps.length === 2 && model.apps.every((app) => !app.id.startsWith('test'))"))

            # ---- The app the keys act on, beside the pointer.
            open_at("launcher")
            js("el('apps').focus(); true")
            key("Right")
            wait(lambda: js("selected.apps") != "")
            first = js("selected.apps")
            point(tiles + "[1].firstChild")
            lit = wait(lambda: js(tiles + "[1].classList.contains('hovered')"))
            ring = js(f"""(() => {{ const [one, two] = {tiles}.map((tile) => getComputedStyle(tile.firstChild));
                const active = document.getElementById(el('apps').getAttribute('aria-activedescendant'));
                return [one.outlineStyle, parseFloat(one.outlineWidth) >= 1.5, two.outlineStyle, two.filter !== 'none', active?.dataset.key, document.querySelectorAll('[id]').length === new Set([...document.querySelectorAll('[id]')].map((n) => n.id)).size]; }})()""")
            told(first and lit and ring == ["solid", True, "none", True, first, True], first, lit, ring)

            # ---- Drags that come to nothing.
            names = js(tiles + ".map((tile) => tile.dataset.name)")
            open_at("launcher")
            js("el('apps').focus(); true")
            before = len(actions)
            spot = point(tiles + "[0].firstChild")
            xdo("mousedown", 1)
            xdo("mousemove", spot[0] + 12, spot[1])
            xdo("mousemove", spot[0] + 260, spot[1] + 4)
            carried = wait(lambda: js("Boolean(draggedApp)"))
            key("Escape")
            dropped = wait(lambda: js("!draggedApp && dropMark.hidden"))
            xdo("mouseup", 1)
            wait(lambda: False, .5)
            told(carried and dropped and pop.win.get_visible() and actions[before:] == [] and js(tiles + ".map((tile) => tile.dataset.name)") == names,
                 carried, dropped, pop.win.get_visible(), actions[before:])
            spot = point(tiles + "[0].firstChild")
            xdo("mousedown", 1)
            xdo("mousemove", spot[0] + 12, spot[1])
            xdo("mousemove", spot[0] + 260, spot[1] + 4)
            carried = wait(lambda: js("Boolean(draggedApp)"))
            app.render()
            wait(lambda: js("tilesWait"))
            going = js("Boolean(draggedApp) && draggedApp.isConnected")
            xdo("mousemove", spot[0] + 240, spot[1] + 8)
            xdo("mouseup", 1)
            landed = wait(lambda: js(tiles + ".map((tile) => tile.dataset.name)") == names[1:2] + names[:1] + names[2:] and js("!tilesWait"))
            told(carried and going and landed and actions[before:].count("orderApps") == 1 and js("dropMark.hidden"),
                 carried, going, landed, actions[before:], js(tiles + ".map((tile) => tile.dataset.name)"))
            app.action("resetOrder", {})
            wait(lambda: js(tiles + ".map((tile) => tile.dataset.name)") == names)
            launched.unlink(missing_ok=True)
            # A click right after a drop is the drop's.
            wait(lambda: js("Date.now() - dragEnded > 350"))
            before = len(actions)
            point(tiles + ".find((tile) => tile.dataset.name === 'PhotoCraft').firstChild")
            xdo("mousedown", 1)
            wait(lambda: js("Boolean(pressedAt)"))
            app.render()
            waits = wait(lambda: js("tilesWait"))
            xdo("mouseup", 1)
            told(waits and wait(lambda: launched.exists()) and actions[before:] == ["launch"], waits, launched.exists(), actions[before:])
            launched.unlink(missing_ok=True)
            open_at("launcher")
            left = js("""(() => { const real = model, apps = [{...real.apps[0], id: 'one', name: 'PhotoCraft'}, {...real.apps[0], id: 'two', name: 'PhotoCraft Two'}];
                update({...real, apps}); prefix = 'photo'; selected.apps = 'one'; grids(); const was = selected.apps;
                update({...real, apps: apps.slice(1)}); const now = [was, selected.apps, el('apps').querySelector('[aria-selected=true]')?.dataset.key];
                prefix = ''; selected.apps = ''; update(real); return now; })()""")
            told(left == ["one", "two", "two"], left)

            # ---- A size that is typed.
            open_at("manage")
            js("el('exact').focus(); true")
            xdo("type", "9")
            wait(lambda: js("el('exact').value") == "9")
            app.render()
            wait(lambda: False, .3)
            xdo("type", "6")
            wait(lambda: False, .2)
            written = js("el('exact').value")
            key("Return")
            told(written == "96" and wait(lambda: app.catalog.prefs["size"] == 96 and js("el('exact').value") == "96"),
                 written, app.catalog.prefs["size"], js("el('exact').value"))
            app.action("size", {"value": 48})
            wait(lambda: js("el('exact').value") == "48")

            # ---- Return in the pack editor. Work that takes a moment lets WebKit take the focus away.
            real_save = Packs.save

            def slow_save(*args, **kwargs):
                time.sleep(.5)
                return real_save(*args, **kwargs)
            slow = patch.object(Packs, "save", slow_save)
            slow.start()
            js(menu_item("New pack…"))
            opened = wait(lambda: js("el('editor').open && document.activeElement === el('packName')"))
            app.files["PhotoCraft"] = art
            pop.js("assignment", "PhotoCraft", art.name)
            chosen = "el('file-PhotoCraft').textContent"
            wait(lambda: js(chosen) == art.name)
            before = len(actions)
            key("ctrl+a", "BackSpace", "Return")
            refused = wait(lambda: js("el('editorError').textContent.length") > 0, 20)
            wait(lambda: not app.catalog_busy and js("!working"))
            wait(lambda: False, .3)
            told(opened and refused and js(f"[el('editor').open, {chosen}, document.activeElement.id]") == [True, art.name, "packName"] and personal() == {} and
                 actions[before:] == ["savePack"], opened, refused, js("[el('editorError').textContent, document.activeElement.id]"), actions[before:], list(personal()))
            before = len(actions)
            xdo("type", "--delay", 30, "Saved by Return")
            key("Return")
            closed = wait(lambda: js("!el('editor').open") and not app.catalog_busy and not pop.modal, 20)
            pack = personal().get("Saved by Return")
            told(closed and list(personal()) == ["Saved by Return"] and list(pack.icons) == ["PhotoCraft"] and
                 actions[before:].count("savePack") == 1, closed, list(personal()), actions[before:])
            app.catalog.update(selected=pack.id)
            app.render()
            wait(lambda: js("model.pack.id") == pack.id)

            def edit():
                js("send('editor', {mode: 'edit', group: 'apps'}); true")
                return wait(lambda: js("el('editor').open") and pop.modal)
            before = len(actions)
            edit()
            js("el('author').focus(); true")
            xdo("type", "--delay", 30, "Somebody")
            key("Return")
            closed = wait(lambda: js("!el('editor').open") and not app.catalog_busy and not pop.modal, 20)
            told(closed and [(p.name, p.author, list(p.icons)) for p in personal().values()] == [("Saved by Return", "Somebody", ["PhotoCraft"])] and
                 actions[before:].count("savePack") == 1, closed, actions[before:])
            record = next(app.packs.store.glob("*.json"))
            kept, before = record.read_bytes(), len(actions)
            edit()
            xdo("type", "--delay", 30, "Not this")
            wait(lambda: js("el('packName').value") == "Not this")
            key("Escape")
            escaped = wait(lambda: js("!el('editor').open") and not pop.modal)
            edit()
            xdo("type", "--delay", 30, "Nor this")
            wait(lambda: js("el('packName').value") == "Nor this")
            js("el('editor').querySelector('button[value=cancel]').focus(); true")
            key("Return")
            cancelled = wait(lambda: js("!el('editor').open") and not pop.modal)
            told(escaped and cancelled and record.read_bytes() == kept and "savePack" not in actions[before:], escaped, cancelled, actions[before:])

            # ---- The shortcut's window.
            app.action("changeHotkey", {})
            wait(lambda: js("el('hotkey').open"))
            before = len(actions)
            js("el('key').value = 'J'; el('keyEnabled').focus(); true")
            key("Return")
            saved = wait(lambda: js("!el('hotkey').open") and not pop.modal)
            first = app.catalog.prefs["hotkey"]["key"], actions[before:].count("saveKey")
            app.action("changeHotkey", {})
            wait(lambda: js("el('hotkey').open"))
            js("el('key').value = 'K'; el('hotkey').querySelector('button[value=cancel]').focus(); true")
            key("Return")
            left = wait(lambda: js("!el('hotkey').open") and not pop.modal)
            told(saved and left and first == ("J", 1) and app.catalog.prefs["hotkey"]["key"] == "J", saved, left, first, app.catalog.prefs["hotkey"])

            # ---- Words in Manage Icons.
            count = js("[el('detail').textContent, el('detail').title]")
            told(count == ["An icon for 1 of your 2 apps", "The pack has 1 icon for ArtCraft's apps."], count)
            named = js("""(() => { const real = model, id = real.pack.id, title = 'A very long name for an icon pack that nobody would choose / Somebody (personal)';
                setPackButtons({...real, packs: real.packs.map((p) => p.id === id ? {...p, title, status: 'Update available'} : p)});
                const b = el('packs'), [name, status] = b.children, box = b.getBoundingClientRect(), s = status.getBoundingClientRect();
                const seen = [b.textContent, name.scrollWidth > name.clientWidth, status.scrollWidth <= status.clientWidth && s.width > 40 && s.right < box.right - 8];
                setPackButtons(real); return seen; })()""")
            told(named == ["A very long name for an icon pack that nobody would choose / Somebody (personal)  ·  Update available", True, True], named)

            # ---- One choice in an open pack list.
            rows, choice = "[...el('packOptions').children]", "el('packOptions').getAttribute('aria-activedescendant')"
            js("el('packs').focus(); true")
            key("Down")
            wait(lambda: js("!el('packOptions').hidden"))
            key("Home", "Down", "Down")
            by_key = wait(lambda: js(rows + "[2].classList.contains('choice')")) and js(f"{choice} === {rows}[2].id")
            wait(lambda: False, .35)
            point(rows + "[4]")
            by_pointer = wait(lambda: js(f"{choice} === {rows}[4].id")) and js(f"{rows}.filter((row) => row.classList.contains('choice')).length === 1 && {rows}[4].classList.contains('choice')")
            wanted, before = js(rows + "[4].dataset.id"), len(actions)
            sent = []
            with patch.object(app, "select_pack", lambda key, group: sent.append((key, group))):
                key("Return")
                wait(lambda: bool(sent))
            told(by_key and by_pointer and sent == [(wanted, "apps")], by_key, by_pointer, sent, wanted)
            js("el('packs').focus(); true")
            key("Down")
            wait(lambda: js("!el('packOptions').hidden"))
            point("el('packOptions')", .5, .5)
            wait(lambda: False, .3)
            key("End", "Up")
            wait(lambda: False, .8)
            last = js(f"{rows}.at(-2).dataset.id")
            sent = []
            with patch.object(app, "select_pack", lambda key, group: sent.append((key, group))):
                key("Return")
                wait(lambda: bool(sent))
            told(sent == [(last, "apps")], sent, last)

            def chosen_by_return():
                sent = []
                with patch.object(app, "select_pack", lambda key, group: sent.append((key, group))):
                    key("Return")
                    wait(lambda: bool(sent))
                return [row[0] for row in sent]
            js("el('packs').focus(); true")
            key("Down")
            wait(lambda: js("!el('packOptions').hidden"))
            key("Home")
            point("el('packOptions')", .5, .4)
            wait(lambda: False, .2)
            key("Down")
            wait(lambda: False, .2)
            xdo("click", "--repeat", 4, "--delay", 60, 5)
            wait(lambda: False, .6)
            lit = js("""(() => { const box = el('packOptions').getBoundingClientRect(), row = document.elementFromPoint(box.left + box.width * .5, box.top + box.height * .4).closest('[role=option]');
                return [row.dataset.id, row.classList.contains('choice'), el('packOptions').scrollTop > 20]; })()""")
            taken = chosen_by_return()
            told(lit and lit[1:] == [True, True] and taken == [lit[0]], lit, taken)
            # The pointer rests where the list is about to open.
            js("closePackPicker(); true")
            point("el('packs')", .5, 2.6)
            wait(lambda: False, .3)
            js("el('packs').focus(); true")
            key("Down")
            wait(lambda: js("!el('packOptions').hidden"))
            wait(lambda: False, .6)
            kept = js("[model.pack.id, el('packOptions').querySelector('.choice').dataset.id]")
            taken = chosen_by_return()
            told(kept and kept[0] == kept[1] and taken == kept[:1], kept, taken)
            js("el('packs').focus(); true")
            key("Down")
            wait(lambda: js("!el('packOptions').hidden"))
            key("Home")
            wait(lambda: False, .2)
            key("Next")
            wait(lambda: False, .3)
            paged = js(f"""(() => {{ const all = {rows}, at = all.findIndex((row) => row.classList.contains('choice')), list = el('packOptions').getBoundingClientRect(), box = all[at].getBoundingClientRect();
                const clear = getComputedStyle(el('detail')).backgroundColor;
                return [at > 2, box.top >= list.top - 1 && box.bottom <= list.bottom + 1, all.filter((row) => getComputedStyle(row).backgroundColor !== clear).length, {choice} === all[at].id]; }})()""")
            told(paged == [True, True, 1, True], paged)
            names, lit = js(rows + ".map((row) => row.firstChild.data.toLowerCase())"), f"{rows}.findIndex((row) => row.classList.contains('choice'))"
            letter = next(name[0] for name in names[1:] if name[0].isalpha() and sum(other[0] == name[0] for other in names[1:]) > 1)
            # The beginning of one name alone, behind another one with its first letter.
            two = next(name[:2] for at, name in enumerate(names) if name[:2].isalpha() and sum(other.startswith(name[:2]) for other in names) == 1 and
                       any(other[0] == name[0] for other in names[1:at]))
            there, steps = [at for at, name in enumerate(names) if at and name[0] == letter], []
            key("Home")
            for _ in there:
                xdo("key", letter)
                wait(lambda: False, .15)
                steps.append(js(lit))
            for text in (two, letter):
                # Longer than letters wait for each other.
                wait(lambda: False, 1.2)
                xdo("key", "Home", "type", "--delay", 20, text)
                wait(lambda: False, .2)
                steps.append(js(lit))
            told(steps == [*there, next(at for at, name in enumerate(names) if name.startswith(two)), there[0]] and js("!el('packOptions').hidden"),
                 steps, there, letter, two, names)
            key("Home")
            wait(lambda: False, .2)
            key("Return")
            done = wait(lambda: app.catalog.prefs["selected"] == DEFAULT_ID and not app.catalog_busy and js("!working && model.pack.default"), 20)
            wait(lambda: False, .3)
            there = js("document.activeElement.id")
            key("Down")
            told(done and there == "packs" and wait(lambda: js("!el('packOptions').hidden")), done, there)
            key("Escape")
            told(js("model.filePack.default && el('applyFiles').textContent.startsWith('Restore') && el('applyFiles').title.startsWith(\"Put your files' original icons back\")"),
                 js("[el('applyFiles').textContent, el('applyFiles').title]"))

            # ---- The page is drawn again while something is chosen or pressed, as when a pack arrives.
            def redraw():
                drawn = js("viewGeneration")
                app.render()
                return wait(lambda: js("viewGeneration") > drawn)
            app.action("size", {"value": 48})
            open_at("manage")
            wait(lambda: js("el('exact').value") == "48")
            spot = point("el('slider')", js("24 / (model.maxSize - 24)"))
            xdo("mousedown", 1)
            for step in (5, 20, 60):
                xdo("mousemove", spot[0] + step, spot[1])
            dragged = wait(lambda: js("model.prefs.size") > 60) and js("model.prefs.size")
            redraw()
            kept = js("model.prefs.size")
            xdo("mouseup", 1)
            slid = wait(lambda: app.catalog.prefs["size"] == dragged and js("el('exact').value") == str(dragged), 8)
            seen = app.catalog.prefs["size"]
            app.action("size", {"value": 48})
            wait(lambda: js("el('exact').value") == "48")
            point("el('preview')")
            xdo("keydown", "ctrl", "click", "--repeat", 3, "--delay", 90, 4, "keyup", "ctrl")
            turned = wait(lambda: js("model.prefs.size") > 48, 5) and js("model.prefs.size")
            redraw()
            wait(lambda: False, .6)
            rolled = turned and app.catalog.prefs["size"] >= turned and js("model.prefs.size") == app.catalog.prefs["size"]
            told(dragged and kept == dragged and slid and rolled, dragged, kept, seen, turned, app.catalog.prefs["size"])
            app.action("size", {"value": 48})

            def pressed(selector, effect):
                """Press a control, have the page drawn again, let go: whether its work was done."""
                point(selector)
                xdo("mousedown", 1)
                wait(lambda: False, .05)
                redraw()
                before = len(actions)
                xdo("mouseup", 1)
                done = wait(lambda: effect in actions[before:] if not effect.startswith("!") else js(effect), 3)
                js("closePackPicker(); closeMenu(); true")
                return done
            drawn = app.packs.save("For files", "", {".pcraft": png_square(64)})
            app.catalog.update(selected=pack.id, fileSelected=drawn, offerPacks=True)
            app.render()
            wait(lambda: js("model.pack.id") == pack.id and js("!el('offerAsk').hidden && !el('applyFiles').hidden"))
            notes_only.append(True)
            worked = {"apply": pressed("el('apply')", "review"), "applyFiles": pressed("el('applyFiles')", "reviewFiles"),
                      "packs": pressed("el('packs').firstChild", "!el('packOptions').hidden"),
                      "filePacks": pressed("el('filePacks').firstChild", "!el('packOptions').hidden"),
                      "packMenu": pressed("el('packMenu')", "!el('menu').hidden"), "fileMenu": pressed("el('fileMenu')", "!el('menu').hidden"),
                      "offerDownload": pressed("el('offerDownload')", "downloadPacks"), "appearance": pressed("el('appearance')", "appearance")}
            box = js("el('offerFiles').checked")
            worked["offerFiles"] = pressed("el('offerFilesText')", ("!" if box else "!!") + "el('offerFiles').checked") and js("el('offerFiles').checked") != box
            js("showSettings('manage'); el('lookAgain').scrollIntoView({block: 'center'}); true")
            worked["lookAgain"] = pressed("el('lookAgain')", "lookAgain")
            notes_only.clear()
            open_at("launcher")
            notes_only.append(True)
            worked["launcherShortcut"] = pressed("el('launcherShortcut')", "changeHotkey")
            notes_only.clear()
            told(all(worked.values()), worked)
            app.packs.remove(app.packs.all[drawn])
            app.catalog.update(fileSelected=DEFAULT_ID, offerPacks=False)
            app.render()
            wait(lambda: js("el('offer').hidden") and "FilmCraft" in js(tiles + ".map((tile) => tile.dataset.name)"))

            # ---- A drag that is given up while an app went.
            open_at("launcher")
            photo_tile = tiles + ".find((tile) => tile.dataset.name === 'PhotoCraft')"
            spot = point(photo_tile + ".firstChild")
            xdo("mousedown", 1)
            xdo("mousemove", spot[0] + 12, spot[1])
            wait(lambda: js("Boolean(draggedApp)"))
            app.catalog.update(hiddenApps=["FilmCraft"])
            app.render()
            waits = wait(lambda: js("tilesWait")) and "FilmCraft" in js(tiles + ".map((tile) => tile.dataset.name)")
            key("Escape")
            xdo("mouseup", 1)
            gone = wait(lambda: "FilmCraft" not in js(tiles + ".map((tile) => tile.dataset.name)"), 5)
            told(waits and gone and pop.win.get_visible(), waits, gone, js(tiles + ".map((tile) => tile.dataset.name)"))
            app.catalog.update(hiddenApps=[])
            app.render()

            # ---- The open pack list: Page Up, a pointer that stirs, and Shift+Tab.
            open_at("manage")
            at = f"{rows}.findIndex((row) => row.classList.contains('choice'))"
            js("el('packs').focus(); true")
            key("Down")
            wait(lambda: js("!el('packOptions').hidden"))
            key("End")
            wait(lambda: False, .2)
            bottom = js(at)
            key("Prior")
            wait(lambda: False, .3)
            up = js(f"[{bottom} - {at} > 2, {rows}[{at}].getBoundingClientRect().top >= el('packOptions').getBoundingClientRect().top - 1]")
            point("el('packOptions')", .5, .5)
            wait(lambda: False, .4)
            # xdotool sends both within a few milliseconds of each other.
            xdo("key", "Home", "mousemove_relative", 1, 0)
            wait(lambda: False, .5)
            stirred = js(at)
            told(up == [True, True] and stirred == 0, bottom, up, stirred)
            key("shift+Tab")
            closed = wait(lambda: js("el('packOptions').hidden"), 5)
            somewhere = js("document.activeElement.id")
            js("el('packs').focus(); true")
            key("Down")
            again = wait(lambda: js("!el('packOptions').hidden"), 5)
            key("Escape")
            told(closed and somewhere not in ("", "packOptions") and again and wait(lambda: js("el('packOptions').hidden"), 5), closed, somewhere, again)

            # ---- Where the keys go on.
            def by_menu_keys(item, *names):
                """Open the menu beside the app pack list with Return, go to an item with these keys and take it with Return. Returns
                whether they led there."""
                js("el('packMenu').focus(); true")
                key("Return")
                wait(lambda: js("!el('menu').hidden"))
                key(*names)
                there = wait(lambda: js("document.activeElement.textContent") == item, 3)
                key("Return")
                return there
            taken = by_menu_keys("New pack…", "End", "Up")
            wait(lambda: js("el('editor').open && document.activeElement === el('packName')"))
            app.files["PhotoCraft"] = art
            pop.js("assignment", "PhotoCraft", art.name)
            xdo("type", "--delay", 30, "Second")
            wait(lambda: js("el('packName').value") == "Second")
            key("Return")
            wait(lambda: js("!el('editor').open") and not app.catalog_busy and not pop.modal and js("!working"), 20)
            wait(lambda: False, .4)
            told(taken and "Second" in personal() and js("document.activeElement.id") == "packMenu", taken, list(personal()),
                 js("document.activeElement.id"))

            # The shortcut's window was opened and left before, with the mouse.
            open_at("launcher")
            point("el('launcherShortcut')")
            xdo("click", 1)
            opened = wait(lambda: js("el('hotkey').open"))
            key("Escape")
            wait(lambda: js("!el('hotkey').open") and not pop.modal)
            open_at("manage")
            real_check = Packs.checked

            def slow_check(*args):
                time.sleep(1.5)
                return real_check(*args)
            with patch.object(Packs, "checked", slow_check):
                js("el('packs').focus(); true")
                key("Down")
                wait(lambda: js("!el('packOptions').hidden"))
                js(f"chooseRow({rows}.find((row) => row.dataset.id === {json.dumps(personal()['Second'].id)})); true")
                key("Return")
                wait(lambda: js("working"))
                pop.open("launcher")
                wait(lambda: js("document.body.dataset.page") == "launcher")
                wait(lambda: not app.catalog_busy and js("!working"), 20)
                wait(lambda: False, .4)
            chosen = app.catalog.prefs["selected"] == personal()["Second"].id
            before = len(actions)
            key("Right")
            lights = wait(lambda: js("selected.apps") != "", 5)
            key("Return")
            opens = wait(lambda: "launch" in actions[before:], 5)
            told(opened and chosen and lights and opens and "changeHotkey" not in actions[before:], opened, chosen, lights, actions[before:])
            wait(lambda: not pop.win.get_visible(), 5)

            open_at("manage")
            answer_question("Remove pack")
            taken = by_menu_keys("Remove pack…", "End", "Up", "Up")
            wait(lambda: js("model.pack.default && !working") and not pop.native, 20)
            wait(lambda: False, .4)
            removed = taken, "Second" in personal(), js("document.activeElement.id")
            steps = []
            for chosen, answer in ((pack.id, "Apply"), (DEFAULT_ID, "Restore")):
                app.catalog.update(selected=chosen)
                redraw()
                question = answer_question(answer)
                js("el('apply').focus(); true")
                key("Return")
                wait(lambda: bool(question) and not pop.native and js("!working"), 20)
                wait(lambda: False, .4)
                steps.append(js("[el('apply').hidden, document.activeElement.id]"))
            app.catalog.update(appOrder=["PhotoCraft", "FilmCraft"])
            app.render()
            js("showSettings('manage'); true")
            wait(lambda: js("!el('orderRow').hidden"))
            js("el('resetOrder').focus(); true")
            key("Return")
            wait(lambda: js("el('orderRow').hidden"))
            wait(lambda: False, .2)
            stays = js("document.activeElement.getAttribute('aria-label') || document.activeElement.id")
            told(removed == (True, False, "packMenu") and steps == [[False, "apply"], [True, "packs"]] and stays == "settingsBack",
                 removed, steps, stays)
            js("""el('lookAgain').focus(); window.told = 0; window.kept = el('lookAgain');
                addEventListener('focusin', () => { told += 1; }); true""")
            for _ in range(3):
                redraw()
            told(js("[told, el('lookAgain') === kept, document.activeElement === kept]") == [0, True, True],
                 js("[told, el('lookAgain') === kept, document.activeElement === kept]"))

            # ---- Large text, as GNOME's accessibility setting gives it.
            settings = Gtk.Settings.get_default()
            dpi = settings.get_property("gtk-xft-dpi")
            open_at("launcher", (300, 260))
            offered()
            settings.set_property("gtk-xft-dpi", 120 * 1024)
            try:
                wait(lambda: js("innerWidth") == 240, 20)
                both = js("['offerChoose', 'offerSlimLater'].map((id) => { const b = el(id); return [b.innerText.trim(), b.scrollWidth <= b.clientWidth + 1 && b.getBoundingClientRect().right <= innerWidth]; })")
                app.action("skipPacks", {})
                wait(lambda: js("el('offer').hidden"))
                open_at("launcher", (330, 290), 264)
                js("el('apps').focus(); true")
                typed("ph")
                fits = js("""(() => { const tile = el('apps').querySelector('[aria-selected=true]').lastElementChild.getBoundingClientRect(), list = el('apps').getBoundingClientRect(), foot = el('filter').getBoundingClientRect();
                    return [el('filter').innerText.trim(), tile.bottom <= list.bottom + 1, foot.bottom <= innerHeight, innerWidth]; })()""")
            finally:
                settings.set_property("gtk-xft-dpi", dpi)
            told(both == [["Get packs…", True], ["Not now", True]] and fits == ["Apps matching ‘ph’", True, True, 264], both, fits)
            app.action("skipPacks", {})

            # ---- Any part of a name.
            open_at("launcher")
            js("el('apps').focus(); true")
            shown = tiles + ".map((tile) => tile.lastElementChild.textContent)"
            names = ["AniCraft", "PhotoCraft", "Adobe Creative Cloud", "Crafty", "Discord", "PhotoCraft with Roodini"]
            js(f"""(() => {{ const apps = {json.dumps(names)}.map((name, n) => ({{...model.apps[0], id: 'name' + n, key: name, name, hidden: false}}));
                update({{...model, apps}}); return true; }})()""")
            found = {}
            for letters in ("c", "craft ", "hoto", "adobe cloud", "cord"):
                typed(letters)
                found[letters] = [js(shown), js("model.apps.find((one) => one.id === selected.apps)?.name || ''")]
                key("Escape")
                wait(lambda: js("prefix") == "")
            # Names that begin with it, those with a word that does, also after a capital, and those with it inside a word.
            begins, words, inside = ["Crafty"], ["AniCraft", "PhotoCraft", "PhotoCraft with Roodini"], ["Discord"]
            want = {"c": [[*begins, *words[:2], "Adobe Creative Cloud", words[2], *inside], "Crafty"], "craft ": [begins + words, "Crafty"],
                    "hoto": [words[1:], "PhotoCraft"], "adobe cloud": [["Adobe Creative Cloud"], "Adobe Creative Cloud"], "cord": [inside, "Discord"]}
            app.render()
            wait(lambda: js("model.apps.length") == 2)
            launched.unlink(missing_ok=True)
            typed("ilmcr")
            one = js(shown)
            key("Return")
            opened = wait(lambda: launched.exists() and not pop.win.get_visible())
            film_id = next(name for name, entry in app.catalog.entries.items() if entry.craft == "FilmCraft")
            told(found == want and one == ["FilmCraft"] and opened and asked_for[-1] == ("launch", {"id": film_id}),
                 found, one, opened, asked_for[-1])
            launched.unlink(missing_ok=True)

            open_at("launcher")
            js("el('launcherSettings').focus(); true")
            before = len(actions)
            key("Right")
            lit = wait(lambda: js("[document.activeElement.id, selected.apps !== '']") == ["apps", True])
            key("Return")
            told(lit and wait(lambda: launched.exists() and not pop.win.get_visible()) and actions[before:] == ["launch"],
                 lit, actions[before:])
            launched.unlink(missing_ok=True)

            # ---- Escape and the icon size.
            def size():
                return js("[model.prefs.size, +el('slider').value, el('exact').value, document.body.dataset.page]")

            def at_size(number):
                """Whether this size is shown in Manage Icons, and saved."""
                return wait(lambda: size() == [number, number, str(number), "manage"] and app.catalog.prefs["size"] == number)

            def grab():
                """Hold the slider and drag it. Returns the size that is shown then, and where it was taken."""
                spot = point("el('slider')", js("(model.prefs.size - 24) / (model.maxSize - 24)"))
                xdo("mousedown", 1)
                for step in (5, 20, 60):
                    xdo("mousemove", spot[0] + step, spot[1])
                moved = wait(lambda: js("model.prefs.size") > 60)
                wait(lambda: False, .2)
                return moved and js("model.prefs.size"), spot
            app.action("size", {"value": 48})
            open_at("manage")
            at_size(48)
            before = len(actions)
            dragged, spot = grab()
            key("Escape")
            as_before = [48, 48, "48", "manage"]
            back = wait(lambda: size() == as_before)
            xdo("mousemove", spot[0] + 90, spot[1])
            wait(lambda: False, .3)
            rest = size()
            xdo("mouseup", 1)
            wait(lambda: False, .5)
            given_up = size(), actions[before:], app.catalog.prefs["size"]
            point("el('preview')")
            xdo("keydown", "ctrl", "click", "--repeat", 2, "--delay", 90, 4, "keyup", "ctrl", "key", "Escape")
            wait(lambda: False, .6)
            wheel = size(), actions[before:], app.catalog.prefs["size"]
            told(dragged and back and rest == as_before and given_up == wheel == (as_before, [], 48), dragged, back, rest, given_up, wheel)

            dragged, _ = grab()
            xdo("mouseup", 1)
            kept = at_size(dragged)
            wait(lambda: False, .2)
            key("Escape")
            steps = [dragged, kept, at_size(48)]
            key("Escape")
            steps.append(wait(lambda: js("document.body.dataset.page") == "launcher"))
            open_at("manage")
            js("el('names').focus(); true")
            key("Tab")
            steps.append(wait(lambda: js("document.activeElement.id") == "slider"))
            key("Right", "Right", "Right")
            steps.append(at_size(51))
            key("Escape")
            steps += [at_size(48), js("document.activeElement.id") == "slider"]
            key("Escape")
            steps.append(wait(lambda: js("document.body.dataset.page") == "launcher"))
            told(all(steps), steps)

            open_at("manage")
            first, _ = grab()
            xdo("mouseup", 1)
            steps = [at_size(first)]
            wait(lambda: False, .2)
            before = len(actions)
            second, _ = grab()
            key("Escape")
            steps.append(wait(lambda: size() == [first, first, str(first), "manage"]))
            xdo("mouseup", 1)
            wait(lambda: False, .5)
            steps += [actions[before:] == [], at_size(first)]
            key("Escape")
            steps.append(at_size(48))
            key("Escape")
            steps.append(wait(lambda: js("document.body.dataset.page") == "launcher"))
            told(second > first and all(steps), first, second, steps, actions[before:])

            open_at("manage")
            js("el('exact').focus(); true")
            xdo("type", "99")
            wait(lambda: js("el('exact').value") == "99")
            before = len(actions)
            key("Escape")
            back = wait(lambda: js("el('exact').value") == "48")
            wait(lambda: False, .3)
            kept = size(), js("document.activeElement.id"), actions[before:]
            key("Escape")
            told(back and kept == (as_before, "exact", []) and wait(lambda: js("document.body.dataset.page") == "launcher") and
                 app.catalog.prefs["size"] == 48, back, kept, js("document.body.dataset.page"))

            # ---- The rows of the added apps.
            user = Path(os.environ["XDG_DATA_HOME"]) / "applications"
            for name in ("Blender", "GIMP", "Krita"):
                (user / f"bitest-row-{name}.desktop").write_text(
                    f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true --{name}\nIcon=applications-graphics\n")
            app.catalog.update(beyondArtCraft=True, customApps=["Blender", "GIMP", "Krita"], addedApps=[])
            app.use_added()
            open_at("manage")
            app.render()
            js("showSettings('manage'); el('showAdded').click(); true")
            wait(lambda: js("el('addedApps').children.length") == 3)
            js("el('addApp').focus(); true")
            key("Tab", "Tab")
            # What has the keys, as assistive technology says it.
            focused = "(document.activeElement.getAttribute('aria-label') || document.activeElement.id)"
            there = wait(lambda: js(focused) == "Remove GIMP from BetterIcon")
            js("window.kept = document.activeElement; window.moves = 0; addEventListener('focusin', () => { moves += 1; }); true")
            for _ in range(3):
                redraw()
            stays = js("[document.activeElement === kept, kept.isConnected, moves]")
            notes_only.append(True)
            js("document.activeElement.scrollIntoView({block: 'center'}); true")
            held = pressed("[...el('addedApps').children][2].querySelector('button')", "removeApp") and asked_for[-1]
            notes_only.clear()
            js("kept.focus(); true")
            question = answer_question("Remove")
            key("Return")
            wait(lambda: bool(question) and not pop.native and not app.catalog_busy and
                 js("!working && el('addedApps').children.length === 2"), 30)
            wait(lambda: False, .3)
            passed = [js(focused)]
            for left in (["Blender"], []):
                app.catalog.update(customApps=left, addedApps=[])
                app.use_added()
                redraw()
                passed.append(js(focused))
            told(there and stays == [True, True, 0] and held == ("removeApp", {"key": "krita"}) and
                 passed == ["Remove Krita from BetterIcon", "Remove Blender from BetterIcon", "addApp"], there, stays, held, passed)
            app.catalog.update(beyondArtCraft=False)
            app.use_added()
            for file in user.glob("bitest-row-*.desktop"):
                file.unlink()

            # ---- The pack editor's list.
            open_at("manage")
            app.render()
            js(menu_item("New pack…"))
            wait(lambda: js("el('editor').open && document.activeElement === el('packName')"))
            stops, place = [], "[...document.querySelectorAll('#editor *')].indexOf(document.activeElement)"
            for _ in range(6):
                was = js(place)
                key("Tab")
                wait(lambda: js(place) != was, 3)
                stops.append(js(f"{focused} || document.activeElement.textContent"))
            said = js("""(() => { const rows = [...el('assignments').children], buttons = rows.flatMap((row) => [...row.querySelectorAll('button')]);
                const names = buttons.map((b) => b.getAttribute('aria-label')), tells = (id) => document.getElementById(id).textContent;
                return [rows.length, new Set(names).size,
                    names.every((name, n) => name === (n % 2 ? 'Clear' : 'Choose') + ' artwork for ' + rows[n >> 1].firstChild.textContent),
                    buttons.filter((b, n) => n % 2 && !b.disabled).length, tells(el('editor').getAttribute('aria-labelledby')),
                    buttons.every((b, n) => n % 2 || tells(b.getAttribute('aria-describedby')) === 'Not assigned')]; })()""")
            first = js("el('assignments').firstChild.firstChild.textContent")
            find = "Find an app or file type"
            told(stops == ["author", find, "assignedOnly", f"Choose artwork for {first}", "Cancel", "savePack"] and
                 said == [128, 256, True, 0, "Create icon pack", True], stops, said)
            rows_left = "[...el('assignments').children].filter((row) => !row.hidden).map((row) => row.dataset.craft)"
            before = len(actions)
            js("el('findItem').focus(); true")
            xdo("type", "--delay", 40, "psb")
            narrowed = wait(lambda: js(rows_left) == [".psb"])
            key("Return")
            went = wait(lambda: js(focused) == "Choose artwork for .psb (PhotoCraft)")
            js("el('findItem').focus(); true")
            key("ctrl+a", "BackSpace")
            wait(lambda: len(js(rows_left)) == 128)
            key("Down")
            moves = [wait(lambda: js(focused) == f"Choose artwork for {first}")]
            last = js("[el('assignments').lastChild, el('assignments').lastChild.previousSibling].map((row) => row.firstChild.textContent)")
            for name, there in (("End", last[0]), ("Up", last[1]), ("Home", first)):
                key(name)
                moves.append(wait(lambda: js(focused) == f"Choose artwork for {there}"))
            in_view = js("""(() => { const list = el('assignments').getBoundingClientRect(), one = document.activeElement.getBoundingClientRect();
                return one.top >= list.top - 1 && one.bottom <= list.bottom + 1; })()""")
            told(narrowed and went and all(moves) and in_view and "savePack" not in actions[before:] and js("el('editor').open"),
                 narrowed, went, moves, in_view, actions[before:])
            app.files["PhotoCraft"] = art
            pop.js("assignment", "PhotoCraft", art.name)
            wait(lambda: js("el('file-PhotoCraft').textContent") == art.name)
            point("el('assignedOnly')")
            xdo("click", 1)
            assigned = wait(lambda: js(rows_left) == ["PhotoCraft"])
            key("Tab", "Right")
            on_clear = wait(lambda: js(focused) == "Clear artwork for PhotoCraft")
            key("Return")
            cleared = [wait(lambda: js(focused) == "Choose artwork for PhotoCraft"), "PhotoCraft" in app.files,
                       *js("[el('file-PhotoCraft').textContent, rowButtons(el('file-PhotoCraft').parentElement)[1].disabled]")]
            js("el('findItem').focus(); true")
            xdo("type", "--delay", 40, "deck")
            wait(lambda: js("el('findItem').value") == "deck")
            key("Escape")
            emptied = [wait(lambda: js("el('findItem').value") == ""), js("el('editor').open"), js(focused)]
            key("Escape")
            closed = wait(lambda: js("!el('editor').open") and not pop.modal)
            told(assigned and on_clear and cleared == [True, False, "Not assigned", True] and emptied == [True, True, find] and closed,
                 assigned, on_clear, cleared, emptied, closed)
            js("el('editor').open && el('editor').close(); true")

            # ---- Menus.
            def scheme(color, variant):
                app.action("brand", {"color": color, "variant": variant})
                return wait(lambda: js("[model.prefs.color, model.prefs.variant]") == [color, variant])

            def theme(*names):
                """These colors of the scheme that is shown."""
                return js(f"""(() => {{ const css = getComputedStyle(document.documentElement);
                    return {json.dumps(names)}.map((name) => css.getPropertyValue('--' + name).trim()); }})()""")
            open_at("manage")
            scheme("contrast", "light")
            seen = []
            for leave, there in (("Tab", "manageHelp"), ("shift+Tab", "appearance")):
                js("el('brand').focus(); true")
                key("Return")
                wait(lambda: js("!el('menu').hidden"))
                seen.append(js("""(() => { const menu = el('menu'), item = document.activeElement;
                    const list = menu.getBoundingClientRect(), one = item.getBoundingClientRect();
                    return [item.textContent, item.getAttribute('role'), item.getAttribute('aria-checked'), menu.scrollHeight > menu.clientHeight + 100,
                        one.top >= list.top && one.bottom <= list.bottom, menu.querySelectorAll('[aria-checked=true]').length]; })()"""))
                key(leave)
                seen.append(wait(lambda: js("[el('menu').hidden, document.activeElement.id]") == [True, there]))
                js("closeMenu(); true")
            told(seen == [["High contrast Light", "menuitemradio", "true", True, True, 1], True] * 2, seen)
            scheme("sage", "light")

            # ---- Pictures that can't be read.
            pictured = app.packs.save("Pictures", "", {"PhotoCraft": png_square(64, 0x2060c0ff)})
            image = app.packs.all[pictured].icons["PhotoCraft"]
            app.catalog.update(selected=pictured, size=48)
            open_at("manage")
            app.render()
            tile = "el('preview').firstChild"
            # How wide the tile's picture is and the size it was asked for, and whether the tile has the empty frame.
            picture = (f"[{tile}.firstChild.complete && {tile}.firstChild.naturalWidth, +{tile}.firstChild.src.split('size=')[1], "
                       f"{tile}.classList.contains('noArt')]")
            wait(lambda: js("model.pack.id") == pictured and js(picture) == [64, 48, False])

            def asked_at(number):
                return sum(app.art(image).rsplit("/", 1)[1] in uri and uri.endswith(f"?size={number}") for uri in pictures)
            log = Tee(sys.stderr)
            with patch.object(sys, "stderr", log):
                image.chmod(0)
                app.action("size", {"value": 56})
                wait(lambda: asked_at(56) == 2, 8)
                wait(lambda: False, 1.4)
                stays = js(picture), asked_at(56)
            lines = [line for line in log.text().splitlines() if "can't be read" in line]
            image.chmod(0o600)
            app.action("size", {"value": 64})
            replaced = wait(lambda: js(picture) == [64, 64, False], 8)
            told(stays == ([64, 48, False], 2) and replaced and len(lines) == 1 and
                 all(part in lines[0] for part in (app.art(image).rsplit("/", 1)[1], str(image), os.strerror(errno.EACCES))), stays, replaced, lines)
            image.chmod(0)
            js("el('preview').replaceChildren(); true")
            app.action("size", {"value": 72})
            first_try = wait(lambda: asked_at(72) == 1, 5)
            wait(lambda: False, .3)
            image.chmod(0o600)
            wait(lambda: js(picture) == [64, 72, False], 3)
            told(first_try and js(picture) == [64, 72, False] and asked_at(72) == 2, first_try, js(picture), asked_at(72))
            image.chmod(0)
            js("el('preview').replaceChildren(); true")
            app.action("size", {"value": 80})
            framed = wait(lambda: js(picture) == [0, 80, True], 8)
            wait(lambda: False, .3)
            look = js(f"""(() => {{ const frame = getComputedStyle({tile}, '::before'), box = {tile}.getBoundingClientRect();
                return [frame.width, frame.height, frame.borderTopStyle, getComputedStyle({tile}.firstChild).visibility,
                    Math.round(box.left + box.width / 2 - 40), Math.round(box.top + 7)]; }})()""")
            muted, surface = theme("muted", "surface")
            edge = sum(nearest(pixel, [muted, surface]) == muted for pixel in window_part(pop, *look[4:], 80, 1)[0])
            image.chmod(0o600)
            app.action("size", {"value": 48})
            again = wait(lambda: js(picture) == [64, 48, False], 8)
            told(framed and look[:4] == ["80px", "80px", "dashed", "hidden"] and 20 < edge < 70 and again, framed, look, edge, again)

            # ---- Round ends, as they are drawn.
            def bar(selector, under="control-face"):
                """Whether a bar ends round, and whether the part of it in the accent does."""
                wait(lambda: False, .25)
                left, top, width, height = js(f"""(() => {{ const box = {selector}.getBoundingClientRect();
                    return [box.left, box.top, box.width, box.height].map(Math.round); }})()""")
                rows, (accent, track) = window_part(pop, left - 6, top, width + 12, height), theme("accent", under)
                beside = "#%02x%02x%02x" % rows[height // 2][1]
                return [round_ends(rows, [accent, track], [beside]), round_ends(rows, [accent], [track, beside])]
            # The part that moves is held where all of it can be seen.
            still = "((one) => { one.style.animation = 'none'; one.style.backgroundPosition = '40% 0'; return true; })"
            ends = {}
            for color, variant in (("clay", "light"), ("contrast", "dark")):
                scheme(color, variant)
                open_at("launcher")
                js(f"update({{...model, downloads: {{line: 'Downloading 3 of 60', done: false}}}}); {still}(el('offerBar'))")
                ends[color, "offer"] = bar("el('offerBar')")
                js(f"busy('Working…'); {still}(el('busy').querySelector('progress'))")
                wait(lambda: js("!el('busy').hidden"))
                ends[color, "busy"] = bar("el('busy').querySelector('progress')")
                js("""busy(''); betterIcon.updateDialog({heading: 'An update', since: '', notes: null, notesState: '', later: 'Later',
                    step: {text: 'Downloading', done: 500, stoppable: true}}); true""")
                wait(lambda: js("el('update').open"))
                ends[color, "update"] = bar("el('updateBar')")
                js("betterIcon.updateDialog(null); true")
                wait(lambda: js("!el('update').open") and not pop.modal)
                open_at("manage")
                js("size(Math.round((24 + model.maxSize) / 2)); true")
                # The filled part of the slider ends under its thumb.
                ends[color, "slider"] = bar("el('slider')", "border")[:1]
                js("size(48); true")
            told(len(ends) == 8 and all(map(all, ends.values())), ends)

            # ---- The ring on what is filled with the accent.
            app.catalog.update(selected=pictured)
            open_at("manage")
            app.render()
            wait(lambda: js("model.pack.id") == pictured)

            def ring(name):
                """How far from a button's left edge a line in the color of its words is, and how wide: [] where there is none."""
                left, middle = js(f"(() => {{ const box = el('{name}').getBoundingClientRect(); return [box.left, box.top + box.height / 2].map(Math.round); }})()")
                colors = theme("accent", "accent-ink")
                line = [x for x, pixel in enumerate(window_part(pop, left, middle, 8, 1)[0]) if nearest(pixel, colors) == colors[1]]
                return [line[0], len(line)] if line else []
            point("el('detail')")
            js("el('exact').focus(); true")
            key("Tab")
            wait(lambda: js("document.activeElement.id") == "apply")
            wrong, schemes = [], [(color, variant) for color in desktop.COLORS for variant in ("light", "dark")]
            for color, variant in schemes:
                scheme(color, variant)
                if not wait(lambda: ring("apply") == [2, 2], 3):
                    wrong.append((color, variant, ring("apply")))
            key("shift+Tab")
            wait(lambda: js("document.activeElement.id") == "exact")
            without = wait(lambda: ring("apply") == [], 3)
            scheme("sage", "light")
            js(menu_item("New pack…"))
            wait(lambda: js("el('editor').open"))
            js("el('savePack').previousElementSibling.focus(); true")
            key("Tab")
            saves = wait(lambda: js("document.activeElement.id") == "savePack" and ring("savePack") == [2, 2], 4)
            key("Escape")
            wait(lambda: js("!el('editor').open") and not pop.modal)
            told(not wrong and len(schemes) == 20 and without and saves, wrong, without, saves)
            js("selected.preview = ''; grids(); el('fileMenu').focus(); true")
            outlines = """[el('preview'), el('preview').firstChild].map((one) => getComputedStyle(one)).map((look) =>
                look.outlineStyle === 'solid' && parseFloat(look.outlineWidth) >= 1.5)"""
            key("Tab")
            empty = wait(lambda: js("document.activeElement.id") == "preview") and js(outlines)
            key("Right")
            chosen = wait(lambda: js("selected.preview") != "") and js(outlines)
            app.render()
            told(empty == [True, False] and chosen == [False, True], empty, chosen)

            # ---- What an action on the Launcher came to.
            foot, shortcut = "[el('filter').textContent, el('launcherShortcut').hidden]", ["", False]

            def by_menu(name, item):
                """Right-click a tile and click an item of its menu, both with the pointer."""
                point(tiles + f".find((tile) => tile.dataset.name === '{name}').firstChild")
                xdo("click", 3)
                wait(labels)
                point(f"[...el('menu').children].find((one) => one.textContent === '{item}')")
                xdo("click", 1)
                wait(lambda: js("el('menu').hidden"))
            open_at("launcher")
            before = js(foot)
            by_menu("FilmCraft", "Hide from Launcher")
            hidden = wait(lambda: js(foot) == ["FilmCraft is hidden from the Launcher. The eye beside Settings still shows it.", True])
            fits = js("""(() => { const line = el('filter').getBoundingClientRect(), eye = el('launcherEye').getBoundingClientRect();
                return line.right <= eye.left && line.bottom <= innerHeight && line.height > 10 && el('filter').title === el('filter').textContent; })()""")
            typed("p")
            filtering = js("el('filter').textContent").startswith("Apps matching ‘p’")
            key("Escape")
            back = wait(lambda: js(foot) == shortcut)
            point("el('launcherEye')")
            xdo("click", 1)
            wait(lambda: js("el('launcherEye').getAttribute('aria-pressed')") == "true")
            by_menu("FilmCraft", "Show in Launcher")
            again = wait(lambda: js(foot) == ["FilmCraft is back in the Launcher.", True])
            began = time.monotonic()
            gone = wait(lambda: js(foot) == shortcut, 13)
            took, in_front = time.monotonic() - began, js("document.hasFocus()")
            told(before == shortcut and hidden and fits and filtering and back and again and gone and 7 <= took <= 11 and in_front,
                 before, hidden, fits, filtering, back, again, gone, round(took, 1), in_front)

            def pick_icon(name):
                """Change icon now… on a tile, with a file for it. Returns what the chooser was, and what the foot says then."""
                seen = use_chooser(art)
                by_menu(name, "Change icon now…")
                wait(lambda: seen["done"] and not pop.native and not app.catalog_busy, 30)
                wait(lambda: js(foot)[0] == app.status, 5)
                return [seen["title"], seen["late"], *js(foot)]

            def cleared():
                key("p", "Escape")
                return wait(lambda: js(foot) == shortcut)
            chosen = pick_icon("PhotoCraft")
            back = cleared()
            app.status = "News of something else."
            app.render()
            wait(lambda: js("model.status") == app.status)
            told(chosen == ["Change PhotoCraft’s icon now (saved in My icon pack)", False,
                            "PhotoCraft now has the icon you chose. It is saved in My icon pack, a new pack of your own.", True] and
                 back and js(foot) == shortcut, chosen, back, js(foot))

            has = "{} now has the icon you chose.".format
            again = [pick_icon("PhotoCraft")[1:], cleared(), pick_icon("PhotoCraft")[1:], pick_icon("FilmCraft")[1:]]
            for name in ("PhotoCraft", "FilmCraft"):
                question = answer_question("Restore")
                by_menu(name, "Restore ArtCraft default…")
                wait(lambda: bool(question) and not pop.native, 15)
                again += [wait(lambda: js(foot) == [f"{name} has its own icon back.", True]), app.status]
            told(again == [[False, has("PhotoCraft"), True], True, [False, has("PhotoCraft"), True], [False, has("FilmCraft"), True],
                           True, "PhotoCraft has its own icon back.", True, "FilmCraft has its own icon back."], again)

            letters = "Apps matching ‘photo’ · Escape shows all"
            cleared()
            typed("photo")
            found = [js(foot), pick_icon("PhotoCraft")[1:], js("prefix")]
            xdo("type", "c")
            found.append(wait(lambda: js(foot) == [letters.replace("photo", "photoc"), True]))
            by_menu("PhotoCraft", "Hide from Launcher")
            found.append(wait(lambda: js(foot) == ["PhotoCraft is hidden from the Launcher. The eye beside Settings still shows it.", True]))
            app.show_app("PhotoCraft")
            told(found == [[letters, True], [False, has("PhotoCraft"), True], "photo", True, True], found, js(foot))

            cleared()
            backups = app.icons.file.read_bytes()
            app.icons.file.write_text("{")
            by_menu("PhotoCraft", "Restore ArtCraft default…")
            failed = [wait(lambda: js(foot)[0].startswith("BetterIcon can’t read ~/.local/share/bettericon/desktop-backups.json, "), 5), js(foot)[0] == app.status]
            app.icons.file.write_bytes(backups)
            record, choosers = app.packs.record(app.packs.all[app.catalog.prefs["appliedPack"]]), []

            def unasked():
                """Closes a file chooser that comes all the same: everything would wait for it."""
                for dialog in shown_dialogs(Gtk.FileChooserDialog):
                    choosers.append(dialog.get_title())
                    dialog.response(Gtk.ResponseType.CANCEL)
                return len(failed) < 3
            whole = record.read_bytes()
            record.write_text("{")
            GLib.timeout_add(200, unasked)
            by_menu("PhotoCraft", "Change icon now…")
            failed.append(wait(lambda: js(foot)[0].startswith("My icon pack (personal) can’t be read. Its file is ~/"), 5) and not choosers)
            record.write_bytes(whole)

            def full(**_):
                raise OSError(errno.ENOSPC, os.strerror(errno.ENOSPC))
            with patch.object(app.catalog, "update", full):
                by_menu("FilmCraft", "Hide from Launcher")
                failed.append(wait(lambda: js(foot) == [os.strerror(errno.ENOSPC), True], 5))
            told(failed == [True] * 4, failed, choosers, js(foot), app.status)

            # A pack every second, none of which can be had.
            cleared()
            going, usual_save = [True], Packs.save

            def acquired(packs, name):
                time.sleep(1)
                raise ValueError("Artwork service returned HTTP 404" if going else NO_HOST)

            def save_late(*args, **more):
                time.sleep(2.5)
                return usual_save(*args, **more)
            feet, lines = {}, {}

            def watch():
                """Notes what the foot and the status line show, also while a dialog of GTK's is open, until the downloads are to end."""
                if not going:
                    return False
                when = "choosing" if pop.native else "saving" if app.catalog_busy else "free"
                for shows, seen in ((js(foot)[0], feet), (js("el('status').textContent"), lines)):
                    if shows not in seen.setdefault(when, []):
                        seen[when].append(shows)
                return True
            with patch.object(Packs, "acquire", acquired), patch.object(Packs, "save", save_late):
                app.run_downloads([one.id for one in app.packs.all.values() if one.status == "Download"][:40])
                wait(lambda: js("Boolean(model.downloads)"))
                GLib.timeout_add(200, watch)
                by_menu("FilmCraft", "Hide from Launcher")
                hidden = "FilmCraft is hidden from the Launcher. The eye beside Settings still shows it."
                shown = wait(lambda: js(foot) == [hidden, True])
                began = time.monotonic()
                gone = wait(lambda: js(foot) == shortcut, 13)
                took = time.monotonic() - began
                # The file chooser is open for some packs before a file is chosen.
                seen = []
                GLib.timeout_add(4000, lambda: seen.append(use_chooser(art)) and False)
                by_menu("PhotoCraft", "Change icon now…")
                wait(lambda: bool(seen) and seen[0]["done"] and not pop.native and not app.catalog_busy, 30)
                after = wait(lambda: js(foot) == [has("PhotoCraft"), True])
                wait(lambda: False, .5)
                going.clear()
                ended = wait(lambda: not app.downloading, 10)
            # Closing the outcome is no news.
            written = app.status_count
            app.action("closeDownloads", {})
            quiet = app.status_count == written
            app.show_app("FilmCraft")
            told(shown and gone and 7 <= took <= 11 and after and ended and quiet and
                 feet == {"free": ["", hidden, has("PhotoCraft")], "choosing": [""], "saving": [""]} and
                 all(len(lines.get(when, [])) >= least for when, least in (("free", 8), ("choosing", 2), ("saving", 2))) and
                 all("Downloading icon pack" in line for all_of in lines.values() for line in all_of),
                 shown, gone, round(took, 1), seen, after, ended, quiet, feet, {when: len(all_of) for when, all_of in lines.items()}, lines.get("saving"))

            # ---- An open pack list follows the app.
            open_at("manage")
            js("el('packs').focus(); true")
            key("Down")
            wait(lambda: js("!el('packOptions').hidden"))
            row = """(() => { const list = el('packOptions'), row = list.querySelector('.choice');
                return [row.dataset.id, row.lastElementChild.textContent, Math.round(list.scrollTop), document.activeElement === list]; })()"""
            key("End")
            wait(lambda: js(row)[2] > 0)
            last = js(row)[0]
            key("Up")
            wait(lambda: js(row)[0] != last)
            before = js(row)
            chosen = app.packs.all[before[0]]
            state = "Update available" if chosen.status == "Downloaded" else "Downloaded"
            app.packs.use_pack(replace(chosen, status=state))
            redraw()
            after = js(row)
            app.packs.use_pack(chosen)
            key("Escape")
            told(before[1] == chosen.status and before[2] > 0 and before[3] and after == [before[0], state, *before[2:]], before, after)
        finally:
            if slow is not None:
                slow.stop()
            xdo("mouseup", 1)
            pop.hide()
            app.quit()


@group(*PAGE_TITLES)
def page_checks():
    """What keys and the pointer do on the page, in a fresh private home and a child process."""
    base = home.parent / "page-home"
    folders = dict(HOME=base / "home", XDG_DATA_HOME=base / "home/.local/share", XDG_CONFIG_HOME=base / "settings",
                   XDG_CACHE_HOME=base / "home/.cache", XDG_STATE_HOME=base / "state", XDG_RUNTIME_DIR=base / "run")
    for path in [*folders.values(), base / "system/applications"]:
        path.mkdir(parents=True, exist_ok=True)
    folders["XDG_RUNTIME_DIR"].chmod(0o700)
    (base / "home/.bettericon-test-home").touch()
    env = {k: v for k, v in os.environ.items() if k != "DBUS_SESSION_BUS_ADDRESS"}
    env.update({k: str(v) for k, v in folders.items()})
    # Its own menu entries, and the machine's themes and schemas.
    env["XDG_DATA_DIRS"] = ":".join([str(base / "system")] + os.environ["XDG_DATA_DIRS"].split(":")[1:])
    try:
        answered(PAGE_TITLES, "the page's session", child_checks(["--page"], env, 600))
    finally:
        shutil.rmtree(base, ignore_errors=True)


def core():
    honest_reports()
    defined_once()
    no_gone_controls()
    window_owners()
    photo, film = fixture()
    icon_fixture()
    cat = Catalog()
    cat.discover()
    check({e.craft for e in cat.entries.values()} == {"FilmCraft","PhotoCraft"}, "discover user and shared ArtCraft desktop entries")
    # A new installation has applied nothing. A pack that is only chosen there must not reach the Launcher.
    with tempfile.TemporaryDirectory() as folder:
        new = Catalog()
        new.config = Path(folder) / "preferences.json"
        new.prefs = dict(new.prefs, selected="Craft-Icons-Zach/Cardboard")
        check(new.applied_at_start() == DEFAULT_ID, "a new installation starts with the original icons as the applied pack")
        new.update(selected="Craft-Icons-Zach/Ink")
        check(new.applied_at_start() == "Craft-Icons-Zach/Ink", "an upgraded installation keeps showing the pack it had chosen")
    # ArtCraft Launcher leads the grid. The other apps follow by name.
    extra = [photo.parent / (name.replace(" ", "") + "-order.desktop") for name in ("AniCraft", "ArtCraft Launcher")]
    for file, name in zip(extra, ("AniCraft", "ArtCraft Launcher")):
        file.write_text("[Desktop Entry]\nType=Application\nName=" + name + "\nExec=/usr/bin/true\nIcon=applications-graphics\n")
    ordered = Catalog()
    ordered.discover()
    check([e.craft for e in ordered.entries.values()] == ["ArtCraftLauncher", "AniCraft", "FilmCraft", "PhotoCraft"],
          "ArtCraft Launcher leads the app grid and the other apps follow by name")
    for file in extra:
        file.unlink()
    # StencilCraft and FontCraft are apps, and so is a further app that ArtCraft Launcher's catalog names.
    import catalog as catalog_module
    import packs as packs_module
    launcher = catalog_module.artcraft_catalog()
    check(launcher == Path(os.environ["XDG_CACHE_HOME"]) / "artcraft-launcher/launcher-catalog.json" and
          catalog_module.artcraft_apps() == [] and not catalog_module.EXTRA_APPS and
          {"StencilCraft", "FontCraft"} <= set(catalog_module.CRAFT) and catalog_module.canonical("fontcraft Beta") == "FontCraft",
          "StencilCraft and FontCraft are apps without ArtCraft Launcher, whose catalog is looked for in the private home's cache")
    toml = ("[launcher]\nid = \"artcraft-launcher\"\nname = \"ArtCraft Launcher\"\n"
            "[[apps]]\nid = \"photocraft\"\nname = \"PhotoCraft\"\n[apps.releases.stable]\nname = \"Not an app\"\n"
            "[[apps]]\nid = \"paperinkcraft\"\nname = \"Paper Ink Craft\" # a further app\n[apps.details]\nname = \"Details\"\n"
            "[[apps]]\nid = \"notes\"\nname = \"Notes\"\n[[apps]]\nid = \"escaped\"\nname = \"Odd\\\\Craft\"\n")
    launcher.parent.mkdir(parents=True, exist_ok=True)
    launcher.write_text(json.dumps({"catalog": toml, "signature": "-"}))
    names = catalog_module.artcraft_apps()
    catalog_module.use_apps(names)
    entries = {name: photo.parent / (name.replace(" ", "") + "-any.desktop") for name in ("StencilCraft", "FontCraft", "Paper Ink Craft")}
    for name, file in entries.items():
        file.write_text("[Desktop Entry]\nType=Application\nName=" + name + "\nExec=/usr/bin/true\nIcon=applications-graphics\n")
    found = Catalog()
    found.discover()
    crafts = sorted(e.craft for e in found.entries.values())
    told = {}
    real_run = packs_module.subprocess.run

    def run(command, **kwargs):
        told.update(kwargs.get("env") or {})
        return real_run(command, **kwargs)
    with patch.object(packs_module.subprocess, "run", run):
        packs_module.Packs(payload, cat.data)
    check(names == ["PhotoCraft", "Paper Ink Craft", "Notes"] and catalog_module.EXTRA_APPS == ["Paper Ink Craft"] and
          catalog_module.APP_NAMES.get("PaperInkCraft") == "Paper Ink Craft" and
          catalog_module.canonical("paper_ink-craft Dark") == "PaperInkCraft" and
          crafts == ["FilmCraft", "FontCraft", "PaperInkCraft", "PhotoCraft", "StencilCraft"] and
          told.get("BETTERICON_APPS") == "Paper Ink Craft",
          "a further app in ArtCraft Launcher's catalog is an app found by its menu entry, and the catalog helper is told of "
          f"it; names {names}, apps {crafts}")
    launcher.unlink()
    os.mkfifo(launcher)
    piped = catalog_module.artcraft_apps()
    launcher.unlink()
    target = launcher.with_name("elsewhere.json")
    target.write_text(json.dumps({"catalog": toml}))
    launcher.symlink_to(target)
    linked = catalog_module.artcraft_apps()
    launcher.unlink()
    target.unlink()
    for file in entries.values():
        file.unlink()
    catalog_module.use_apps()
    check(piped == [] and linked == [] and not catalog_module.EXTRA_APPS and "PaperInkCraft" not in catalog_module.CRAFT,
          "a catalog that is a pipe or a link to another file gives no apps, and BetterIcon does not wait on it")
    # BetterIcon's own apps are the names of Catalog/ArtCraftApps.json. Main's lists of apps and file types, as the catalog
    # helper keeps them, add what BetterIcon lacks and change nothing it has.
    listed = sorted(entry["Name"] for entry in json.loads((payload / "Catalog/ArtCraftApps.json").read_text()))
    folder = catalog_module.published_folder(cat.data)
    folder.mkdir(parents=True, exist_ok=True)
    (folder / "ArtCraftApps.json").write_text(json.dumps([
        {"Name": "PhotoCraft"}, {"Name": "WidgetCraft", "Id": "widgetcraft", "FlatpakId": "com.example.widgetcraft"},
        {"Name": "Setup Craft"}, {"Name": 5}, {"Id": "nameless"}]))
    (folder / "ProjectFileTypes.json").write_text(json.dumps([
        {"Key": ".pcraft", "Application": "WidgetCraft"},
        {"Key": ".widget", "Application": "WidgetCraft", "Native": True, "ProgIds": ["Widgetcraft.Document"]},
        {"Key": ".desktop", "Application": "WidgetCraft"}, {"Key": ".command", "Application": "WidgetCraft"},
        {"Key": ".exe", "Application": "WidgetCraft"}, {"Key": ".class", "Application": "WidgetCraft", "ProgIds": ["txtfile"]},
        {"Key": ".stranger", "Application": "OtherCraft"}, {"Key": ".nofall", "Application": "WidgetCraft", "Fallback": ".nowhere"},
        {"Key": ".alias", "Application": "WidgetCraft", "Aliases": [".pcraft"]}, {"Key": "WIDE", "Application": "WidgetCraft"},
        {"Key": ".widgetx", "Application": "WidgetCraft", "Fallback": ".widget", "Aliases": [".wdx"]}]))
    changed, again = catalog_module.use_known_apps(cat.data), catalog_module.use_known_apps(cat.data)
    lists = packs_module.Packs(payload, cat.data)
    further = [key for key in lists.formats if key not in lists.own_formats]
    nightly = (catalog_module.nightly_entry("com.example.widgetcraft.nightly.desktop") and
               catalog_module.nightly_entry("ai.storyteller.photocraft.nightly.desktop") and
               not catalog_module.nightly_entry("com.example.other.nightly.desktop"))
    record = {"version": "1.0.0-nightly.1", "kind": "Flatpak", "path": "com.example.widgetcraft.nightly", "needs_root": False}
    packages = catalog_module.developer_packages(cat.data / "dev-lists", records={"widgetcraft": record}, find=lambda name: "/usr/bin/flatpak")
    check(list(catalog_module.BUILTIN) == listed and len(listed) >= 24 and changed and not again and
          catalog_module.EXTRA_APPS == ["WidgetCraft"] and "WidgetCraft" in catalog_module.CRAFT and
          catalog_module.APP_IDS["widgetcraft"]["FlatpakId"] == "com.example.widgetcraft" and
          further == [".widget", ".widgetx"] and lists.formats[".pcraft"]["Application"] == "PhotoCraft" and
          lists.formats[".widget"]["Native"] and nightly and list(packages) == ["com.example.widgetcraft.nightly.desktop"] and
          "com.example.widgetcraft.nightly" in packages["com.example.widgetcraft.nightly.desktop"].command,
          "BetterIcon's apps are those of its list, and main's lists add an app with its Flatpak ID and the file types for it "
          f"that no system runs; further apps {catalog_module.EXTRA_APPS}, file types {further}, developer builds {list(packages)}")
    shutil.rmtree(folder)
    lists_gone = catalog_module.use_known_apps(cat.data) and lists.use_published_formats()
    check(lists_gone and not catalog_module.EXTRA_APPS and "WidgetCraft" not in catalog_module.CRAFT and
          list(lists.formats) == list(lists.own_formats) and not catalog_module.nightly_entry("com.example.widgetcraft.nightly.desktop"),
          "without main's lists, BetterIcon has its own apps and file types again")
    packs = Packs(payload, cat.data)
    expanded = [p for p in packs.builtin.values() if p.expanded]
    check(len(packs.builtin) == 131 and not (payload / "Packs").exists() and
          len(expanded) == 13 and all(p.can_apps and not p.can_files and len(p.beyond) == 90 for p in expanded) and
          all(p.status == "Download" and not p.icons and not p.app_files for key, p in packs.builtin.items() if key != DEFAULT_ID),
          "the installer lists 130 packs, 13 of them expanded ones with icons for 90 other apps, and carries none of their "
          "artwork")
    komplett = [p for key, p in packs.builtin.items() if key.startswith("Craft-Icons-Komplett/")]
    mike = [p for key, p in packs.builtin.items() if key.startswith("Craft-Icons-Mike22/")]
    check(len(komplett) == 5 and all(not p.can_apps and p.can_files and not p.icons for p in komplett) and
          len(mike) == 3 and all(p.can_apps and p.can_files for p in mike) and
          sum(p.can_files for p in packs.builtin.values()) == 20 and sum(p.can_apps and not p.expanded for p in packs.builtin.values()) == 102,
          "Komplett's five packs and Mike22's three file type sets are file type packs")
    both = "Craft-Icons-Mike22/CraftApps AIO November - Dark"
    # Cardboard's PNG files serve as PNG art in the checks below, so it is fetched as a computer that can't read WebP
    # fetches it. The other two come as this computer fetches them: an icon's WebP twin where it reads WebP.
    packs.use_catalog(packs.run("acquire", "Craft-Icons-Zach/Cardboard", readable=False))
    for wanted in ("Craft-Icons-Komplett/Dunkel", both):
        packs.use_catalog(packs.run("acquire", wanted))
    pack = packs.all["Craft-Icons-Zach/Cardboard"]
    dunkel = packs.all["Craft-Icons-Komplett/Dunkel"]
    import webp
    fetched = {p.suffix for p in (cat.data / "pack-cache/downloads").rglob("*") if p.is_file() and "/Craft-Icons-Komplett/Dunkel/" in p.as_posix()}
    check({p.suffix for p in pack.icons.values()} == {".png"} and fetched == ({".webp"} if webp.available() else {".png"}) and
          {p.suffix for p in dunkel.app_files.values()} == fetched,
          "a published pack downloads one file per icon: its WebP twins where this computer reads WebP, its PNG files where it can't")
    dunkel_art, dunkel_tiles = packs.file_art(dunkel), packs.file_tiles(dunkel)
    check(not pack.can_files and not packs.file_art(pack) and len(dunkel.app_files) == 14 and len(dunkel_art) == 27 and
          dunkel_art[".psd"] == dunkel.app_files["PhotoCraft"] and ".anicraft" not in dunkel_art and len(dunkel_tiles) == 14 and
          any(t["name"] == "PhotoCraft" and ".png" in t["hint"].splitlines() and ".jpg" in t["hint"].splitlines() for t in dunkel_tiles),
          "an app's file artwork covers every file type that app opens, and an app icon pack has none")
    mixed = packs.all[both]
    check(mixed.status == "Downloaded" and len(mixed.icons) == 15 and len(mixed.app_files) == 14 and len(packs.file_art(mixed)) == 28,
          "a downloaded Mike22 pack carries both app icons and file type artwork")
    check(pack.author == "OmegaDarling", "preserve artwork credits and identifiers")
    webp_decoding()
    webp_decoders()
    backend = DesktopIcons(cat.data)
    prior = [x.read_bytes() for x in (photo,film)]
    plan = backend.review(cat.entries, pack.icons)
    check(len(plan) == 2 and [x.read_bytes() for x in (photo,film)] == prior, "review causes no file writes")
    check(backend.apply(plan) == 2, "apply the two reviewed entries")
    override = film.parent / photo.name
    check(photo.read_bytes() == prior[0] and override.is_file(), "system launcher receives only a per-user override")
    check("Icon=unchanged-action" in film.read_text() and "Exec=/usr/bin/touch" in film.read_text(), "desktop actions and launch commands survive theming")
    # The copy hides the system entry, and GIO takes file types from each folder's desktop database alone.
    check(photo.name in apps_for("application/x-bitest-photo"),
          "a per-user copy of a system desktop entry keeps the app's file types, because the user's desktop database is rebuilt")
    database = film.parent / "mimeinfo.cache"
    database.write_text("[MIME Cache]\n")
    os.utime(database, (time.time() - 86400,) * 2)
    from project_icons import ProjectIcons
    result = ProjectIcons(cat.data, packs.formats).reconcile()
    check(result.desktop and photo.name in apps_for("application/x-bitest-photo") and photo.name in database.read_text(),
          "the file icon check rebuilds a user desktop database older than the desktop entries in it, as earlier versions left it")
    cat.discover()
    changed = film.read_bytes()
    film.write_bytes(changed + b"# independent change\n")
    plan = backend.review(cat.entries, {}, True)
    check(any(item[2] is None and item[0] == film for item in plan), "skip independently edited desktop entries")
    film.write_bytes(changed)
    check(backend.apply(backend.review(cat.entries, {}, True)) == 2, "restore both original entries")
    check(not override.exists() and [x.read_bytes() for x in (photo,film)] == prior, "restore exact user bytes and remove per-user override")
    check(photo.name in apps_for("application/x-bitest-photo") and photo.name not in database.read_text(),
          "after its copy is restored, the system entry gives the app its file types, and the user's desktop database no longer lists the copy")
    desktop_database(cat, backend, pack, photo, packs.formats)
    launch_tiles(cat, photo)
    entry_updates(cat, backend, photo, packs.formats)
    new_apps(cat, backend, photo, packs.formats)
    entry_rules(cat, backend, photo, packs.formats)
    webp_published(cat, backend, photo, film, packs.formats)
    shared_extra = home.parent / "extra-apps"
    shared_extra.mkdir()
    extra_entry = shared_extra / "VectorCraft.desktop"
    extra_entry.write_bytes(prior[1].replace(b"FilmCraft", b"VectorCraft"))
    cat.update(folders=[str(shared_extra)])
    cat.discover()
    extra = next(e for e in cat.entries.values() if e.craft == "VectorCraft")
    check(extra.target.parent == cat.apps_dir and backend.apply(backend.review(cat.entries,pack.icons,only="VectorCraft")) == 1,
          "an additional shared folder also receives a per-user override")
    cat.discover()
    check(sum(e.craft == "VectorCraft" for e in cat.entries.values()) == 1 and backend.apply(backend.review(cat.entries,{},True,"VectorCraft")) == 1,
          "shared folder overrides are deduplicated and reversible")
    cat.update(folders=[])
    key = packs.save("My pack", "Fixture", {"PhotoCraft":pack.icons["PhotoCraft"]})
    from project_icons import ProjectIcons
    shared_zip = home / "Shared file art.zip"
    with zipfile.ZipFile(shared_zip, "w") as z:
        z.write(pack.icons["PhotoCraft"], "FileTypes/PhotoCraft-PSD.png")
        z.write(pack.icons["FilmCraft"], "FileTypes/pcraft.png")
    shared_key = packs.import_from(shared_zip)
    shared = packs.all[shared_key]
    check(not shared.can_apps and shared.can_files and set(shared.documents) == {".pcraft", ".psd", ".png"} and
          shared.documents[".pcraft"].read_bytes() == pack.icons["FilmCraft"].read_bytes() and
          shared.documents[".psd"].read_bytes() == pack.icons["PhotoCraft"].read_bytes(),
          "imported app-named file artwork is stored for each of the app's formats without replacing a format's own")
    with zipfile.ZipFile(shared_zip, "a") as z:
        z.write(pack.icons["FilmCraft"], "FileTypes/PhotoCraft-PNG.png")
    try:
        packs.import_from(shared_zip)
        raise AssertionError("ambiguous file artwork accepted")
    except ValueError:
        check(True, "two images for one app's files are refused")
    packs.remove(shared)
    webp_imports(packs)
    import_texts(packs)
    saved_packs()
    import_refusals()
    kept_in_packs()
    gone_artwork()
    whole_images()
    odd_names()
    lost_designs()
    shown_names()
    artwork_names()
    packs_for_others()
    unused_artwork(packs.formats)
    repaired_download()
    unreadable_records(cat, packs.formats, photo)
    doc_key = packs.save("File pack", "Fixture", {".pcraft": pack.icons["FilmCraft"]})
    docs = packs.all[doc_key]
    check(Path(packs.preview(docs)).is_file(), "personal file pack has a local hover preview")
    doczip = home / "File pack.zip"
    packs.export(docs, doczip)
    imported_key = packs.import_from(doczip)
    imported = packs.all[imported_key]
    check(not imported.can_apps and imported.can_files and set(imported.documents) == {".pcraft"},
          "project-only FileTypes ZIP round trips separately from app icons")
    project = ProjectIcons(cat.data, packs.formats)
    target = home / "example.pcraft"
    target.write_text("project data")
    project.apply(imported.documents)
    def file_info(file=target):
        return subprocess.check_output(["gio", "info", "-a", "standard::icon,standard::content-type", str(file)],
                                       text=True)
    check("bettericon-project-pcraft-" in file_info(), "GIO resolves the project MIME icon")
    applied_drawn(target)
    project.apply({})
    check("bettericon-project-pcraft-" not in file_info() and target.read_text() == "project data",
          "restore removes the MIME icon and preserves the document")
    restored(project, target)
    # A common format changes only while an ArtCraft app is its default application.
    picture = home / "example.png"
    picture.write_bytes(pack.icons["PhotoCraft"].read_bytes())
    common = {".png": pack.icons["FilmCraft"], ".pcraft": pack.icons["FilmCraft"]}
    ready, skipped = project.targets(common)
    check("image/png" not in ready and skipped == [".png"] and project.review(common) == [".pcraft"],
          "a common file type another app opens is left alone")
    Gio.DesktopAppInfo.new_from_filename(str(photo)).set_as_default_for_type("image/png")
    ready, skipped = project.targets(common)
    check("image/png" in ready and "image/jpeg" not in ready and not skipped and
          project.review(common) == [".pcraft", ".png"],
          "a common file type is included once an ArtCraft app is its default application")
    project.apply(common)
    check("bettericon-project-png-" in file_info(picture) and project.applied() == [".pcraft", ".png"],
          "GIO resolves the icon of a common file type an ArtCraft app opens")
    common_drawn(project, picture, ready)
    many = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".tga", ".svg"]
    check(desktop.previews_note(project.previewed(ready)).startswith(" Files shows previews instead of these icons for .png") and
          desktop.previews_note(many[:1]) == " Files shows previews instead of these icons for .png." and
          desktop.previews_note(many[:3]) == " Files shows previews instead of these icons for .png, .jpg and .jpeg." and
          desktop.previews_note(many) ==
          " Files shows previews instead of these icons for .png, .jpg, .jpeg, .gif, .bmp and 6 more." and
          desktop.previews_note([]) == "",
          "the Apply review names up to five file types Files previews, then how many more")
    project.apply({})
    check("bettericon-project-png-" not in file_info(picture) and project.applied() == [],
          "restore returns the common file type to its original icon")
    restored(project, picture)
    ready, _ = project.targets({}, {"PhotoCraft": pack.icons["PhotoCraft"]})
    check(ready.get("image/png", {}).get("source") == pack.icons["PhotoCraft"] and
          all(row["source"] == pack.icons["PhotoCraft"] for row in ready.values()) and len(ready) >= 2,
          "one design for all of an app's files covers its own format and the common types it opens")
    Gio.AppInfo.reset_type_associations("image/png")
    file_icons(project, packs, pack, cat, target)
    arrived_types(cat, photo, pack.icons["FilmCraft"])
    unlisted_types(cat, photo, packs, pack, target)
    unlisted_more(cat, photo, packs)
    beyond_rules(cat, photo)
    added_identity(cat, photo)
    beyond_types(cat, photo, packs)
    superseded_downloads()
    output = home / "round trip.zip"
    packs.export(packs.all[key], output)
    new = packs.import_from(output)
    check(packs.all[new].name == "My pack" and packs.all[new].author == "Fixture" and packs.all[new].icons["PhotoCraft"].read_bytes() == pack.icons["PhotoCraft"].read_bytes(), "Windows-compatible pack ZIP round trip")
    bad = home / "unsafe.zip"
    with zipfile.ZipFile(bad, "w") as z:
        z.writestr("../PhotoCraft.png", b"invalid")
    try:
        packs.import_from(bad)
        raise AssertionError("unexpected ZIP import")
    except ValueError:
        check(True, "reject out-of-directory ZIP entries")
    packs.remove(packs.all[new])
    check(new not in packs.all and key in packs.all, "remove only the selected personal pack")
    check(larger(cat.prefs) == "launcher", "equal saved areas select Launcher")
    sizes = {"launcher":[301,241], "manage":[836,606]}
    cat.update(sizes=sizes)
    for bounds in [(-1600, 32, 1600, 900), (15, 28, 640, 455)]:
        for anchor in [(bounds[0],bounds[1]),(bounds[0]+bounds[2],bounds[1]+bounds[3])]:
            a = frame_at(cat.prefs,"launcher",anchor,bounds)
            b = frame_at(cat.prefs,"manage",(a[0]+a[2]//2,a[1]),bounds)
            check((a[0]+a[2]//2,a[1]) == (b[0]+b[2]//2,b[1]), "both tabs fit around the same divider at a work-area edge")
    gn = GnomeShortcut(home / ".local/bin/bettericon")
    other = "/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/test-other/"
    gn.settings.set_strv("custom-keybindings", [other])
    gx = Gio.Settings.new_with_path(CUSTOM,other)
    gx.set_string("binding","<Control><Alt>b")
    gn.use(DEFAULT_KEY)
    check(other in gn.settings.get_strv("custom-keybindings") and OWN in gn.settings.get_strv("custom-keybindings"), "GNOME registration preserves existing bindings")
    try:
        gn.use({**DEFAULT_KEY, "key":"B"})
        raise AssertionError("shortcut conflict accepted")
    except ValueError as exc:
        check(gn.own.get_string("binding") == "<Control><Alt>a" and str(exc) == "That shortcut is already in use. Choose another combination.",
              f"a shortcut GNOME has for something else is refused in plain words, and the previous GNOME binding stays; {exc}")
    gn.close()
    check(gn.settings.get_strv("custom-keybindings") == [other], "exit releases only BetterIcon's GNOME binding")
    gn.settings.set_strv("custom-keybindings",[])
    offer_checks(packs)
    page_checks()
    start_checks()
    small_dialogs()
    open_windows()
    update_in_place()


SETTINGS_TITLES = (
    "the tray menu holds Open BetterIcon, Manage Icons, Settings with what the gear says of it, and Exit, each with a tip",
    "the tray's Settings item opens the Settings page in place of the tabs, at the size of Manage Icons",
    "Back returns to the Launcher at its size when the page was opened while the window was closed",
    "the Launcher's gear opens the Settings page, and Escape returns to the Launcher",
    "the gear in Manage Icons opens the page without resizing, and Back returns to Manage Icons",
    "Manage Icons has the version at the left and the appearance button, BetterIcon's icon, Help and the gear at the right, evenly spaced",
    "the Launcher writes its shortcut out at the lower left and has the Settings gear at the lower right",
    "the Settings page tells the shortcut, and Change opens the shortcut editor",
    "Look now looks for apps and then for packs, says in one sentence what it found and when it found nothing, and the row says how many "
    "of both there are",
    "where GitHub can't be reached Look now says so, after what it found of apps, and keeps the packs",
    "the row for another apps folder opens GTK's folder chooser: Cancel changes nothing, a folder chosen the next time is "
    "added and looked in, the status line says what was found there, and the page stays",
    "the row for the packs the user took off the lists is there only while there are any, counts them, and Show again brings them back",
    "the page waits while an operation runs, and is closed when the window opens again",
    "choosing Settings in the tray again keeps the tab that Back returns to",
    "the smallest Launcher keeps the gear inside, beside a line of the shortcut's text",
    "Settings has the row for opening at login, which shows what the desktop will do as the window or the tray's menu opens: also after the "
    "entry was turned off or deleted in the desktop's own settings. A copy that was only unpacked has no such row",
    "its switch deletes that entry and puts it back as the installer keeps it, and the status line says so, or why it can't",
    "with the shortcut turned off the Launcher's foot and Settings say Off",
)


@group()
def launcher_choices(app, js):
    """Hiding apps from the Launcher, arranging them by dragging, the Settings rows for both, and the one size of the two
    Settings gears. The window is closed when this starts, and closed again when it ends."""
    pop = app.popup
    sizes = dict(app.catalog.prefs["sizes"])
    manage, launcher = tuple(sizes["manage"]), tuple(sizes["launcher"])
    before = {key: app.catalog.prefs.get(key) for key in ("hiddenApps", "appOrder")}
    names = "[...el('apps').children].map((tile) => tile.dataset.name)"

    def shown(tab, size):
        return wait(lambda: pop.win.get_visible() and pop.bounds()[2:] == size and js("document.body.dataset.page") == tab)

    def menu_of(grid, index):
        """The labels of the menu a right-click on a tile opens."""
        js(f"""(() => {{ const tile = el('{grid}').children[{index}], box = tile.getBoundingClientRect();
            el('menu').hidden = true;
            tile.dispatchEvent(new MouseEvent('contextmenu', {{bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8}}));
            return true; }})()""")
        return js("el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())")

    def drag(source, x, y, let_go=True):
        """Press the tile at an index, carry it to a point of the first tile's box (0..1 each way), and let go."""
        return js(f"""(() => {{ const tiles = el('apps').children, tile = tiles[{source}], from = tile.getBoundingClientRect(),
            to = tiles[0].getBoundingClientRect(), at = {{clientX: to.left + to.width * {x}, clientY: to.top + to.height * {y}}};
            const event = (type, where) => new PointerEvent(type, {{bubbles: true, cancelable: true, pointerId: 7, button: 0, ...where}});
            tile.dispatchEvent(event('pointerdown', {{clientX: from.left + from.width / 2, clientY: from.top + from.height / 2}}));
            el('apps').dispatchEvent(event('pointermove', at));
            el('apps').dispatchEvent(event('pointermove', at));
            const marked = !el('dropMark').hidden, pressed = tile.classList.contains('pressed');
            if ({'true' if let_go else 'false'}) window.dispatchEvent(event('pointerup', at));
            return [marked, pressed, !el('dropMark').hidden]; }})()""")

    try:
        app.catalog.update(hiddenApps=[], appOrder=[])
        app.render()
        pop.open()
        opened = shown("launcher", launcher)
        usual = js(names)
        if not opened or len(usual) < 2:
            check(False, f"The Launcher's checks of hiding and arranging need two apps: opened {opened}, apps {usual}")
            return
        last = usual[-1]
        labels = menu_of("apps", len(usual) - 1)
        js("[...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === 'Hide from Launcher').click(); true")
        hidden = wait(lambda: js(names) == usual[:-1])
        check(labels[-1:] == ["Hide from Launcher"] and hidden and app.catalog.prefs.get("hiddenApps") == [last] and
              app.status == f"{app.app_title(last)} is hidden from the Launcher. The eye beside Settings still shows it.",
              f"Hide from Launcher in an app's right-click menu takes it off the Launcher and is saved: {labels}, {js(names)}, {app.status}")
        js("el('manageTab').click(); true")
        at_manage = shown("manage", manage)
        preview = menu_of("preview", 0)
        js("el('menu').hidden = true; el('launcherTab').click(); true")
        check(at_manage and preview and "Hide from Launcher" not in preview and shown("launcher", launcher),
              f"The menu of an icon in a pack's preview does not offer to hide the app: {preview}")

        js("el('launcherSettings').click(); true")
        on_page = shown("settings", manage)
        absent = js("""[!el('launcherSettingsGroup').hidden,
            ['hiddenRow', 'hiddenApps', 'showAllApps', 'hiddenHint'].map((id) => document.getElementById(id) === null)]""")
        check(on_page and absent == [True, [True, True, True, True]],
              f"The Settings page has no row or list of hidden apps: the Launcher's eye shows them: {absent}")
        app.show_app(last)
        back = wait(lambda: app.catalog.prefs.get("hiddenApps") == [] and js(names) == usual)
        check(back and js("document.body.dataset.page") == "settings" and app.status == f"{app.app_title(last)} is back in the Launcher.",
              f"Showing the app puts it back at its usual place, with the Settings page still open: {js(names)}, {app.status}")
        usual_order = js("el('orderRow').hidden")
        js("el('settingsBack').click(); true")
        shown("launcher", launcher)

        # A drag: the last app let go on the left half of the first goes in front of it.
        moved = [last] + usual[:-1]
        carried = drag(len(usual) - 1, .25, .5)
        dropped = wait(lambda: app.catalog.prefs.get("appOrder") == moved and js(names) == moved)
        check(carried == [True, True, False] and dropped and app.status == "The Launcher keeps your order. Settings resets it.",
              f"An app dragged in front of the first is first in the Launcher, with a mark where it would go while it is carried: {carried}, {js(names)}, {app.status}")
        app.render()
        kept = wait(lambda: js(names) == moved)
        app.catalog.update(appOrder=[usual[1]])
        app.render()
        check(kept and wait(lambda: js(names) == [usual[1]] + [name for name in usual if name != usual[1]]),
              f"The order holds when the apps are read again, and an app it does not name follows those it names: {js(names)}")
        app.catalog.update(appOrder=moved)
        app.render()
        wait(lambda: js(names) == moved)
        js("prefix = el('apps').children[0].dataset.name.slice(0, 1); true")
        drag(len(usual) - 1, .25, .5)
        js("prefix = ''; true")
        wait(lambda: False, .3)
        check(app.catalog.prefs.get("appOrder") == moved and js(names) == moved and js("el('dropMark').hidden"),
              f"While a typed filter narrows the Launcher its apps cannot be arranged: {js(names)}")
        js("el('launcherSettings').click(); true")
        shown("settings", manage)
        yours = js("[el('orderRow').hidden, el('orderHint').textContent]")
        js("el('resetOrder').click(); true")
        reset = wait(lambda: app.catalog.prefs.get("appOrder") == [] and js(names) == usual)
        check(usual_order and yours == [False, "You arranged the apps yourself."] and reset and
              js("el('orderRow').hidden") and app.status == "The Launcher's apps are back in their usual order.",
              f"Reset on the Settings page puts the apps back in their usual order, and is there only while they are in the user's: {usual_order}, {yours}, {js(names)}")
        js("el('settingsBack').click(); true")
        shown("launcher", launcher)

        # Both gears: one size, and equally far from the window's lower right corner.
        corner = "((id) => { const box = el(id).getBoundingClientRect(); return [Math.round(box.width), Math.round(box.height), Math.round(innerWidth - box.right), Math.round(innerHeight - box.bottom)]; })"
        at_launcher = js(corner + "('launcherSettings')")
        js("el('manageTab').click(); true")
        shown("manage", manage)
        at_manage = js(corner + "('manageSettings')")
        check(at_launcher == at_manage and at_launcher[0] == at_launcher[1] >= 36,
              f"The Launcher's Settings gear is as large as the one in Manage Icons and as far from the window's corner: {at_launcher}, {at_manage}")
    finally:
        app.catalog.update(hiddenApps=before["hiddenApps"] or [], appOrder=before["appOrder"] or [])
        app.status = ""
        app.render()
        pop.hide()
        wait(lambda: not pop.win.get_visible())


EYE_TITLES = (
    "with no hidden app the eye beside the gear is closed and can't be pressed",
    "a hidden app leaves the Launcher, and the eye can show it",
    "the open eye shows the hidden app faintly at its place, and changes nothing saved",
    "a hidden app opens like any other while the eye shows it, by a click and when the page asks for it",
    "a hidden app's menu offers Show in Launcher, and an app hidden while the eye is open stays at its place, faint",
    "Show in Launcher puts the app back for good, and the eye stays open for the others",
    "while the eye is open the apps can't be arranged",
    "an app moved among those shown leaves the hidden one its place",
    "the eye is closed each time the window opens",
    "typed letters find a hidden app only while the eye is open, and Return opens it",
    "with every app hidden the Launcher says how the eye shows them",
    "once every hidden app is shown again the eye is closed, with nothing to show",
    "an order saved without the hidden apps gives each its place after the app that usually comes before it",
    "Show in Launcher keeps the place that such an order gives the app",
    "with B hidden in A B C D, moving D in front of A gives D B A C",
)


@group(*EYE_TITLES)
def launcher_eye(app, js):
    """The Launcher's eye beside its gear: the hidden apps faintly at their places while it is open, Show in Launcher,
    and that a hidden app opens like any other. With a third app for the orders. The window is closed when this starts, and
    closed again when it ends."""
    pop = app.popup
    grid = Path(os.environ["XDG_DATA_HOME"]) / "applications/GridCraft.desktop"
    launched = home / "launched"
    before = {key: app.catalog.prefs.get(key) for key in ("hiddenApps", "appOrder")}
    names = "[...el('apps').children].map((tile) => tile.dataset.name)"
    faint = "[...el('apps').children].filter((tile) => tile.classList.contains('faint')).map((tile) => tile.dataset.name)"
    eye = "[String(el('launcherEye').disabled), el('launcherEye').getAttribute('aria-pressed'), el('launcherEye').title]"
    contexts = []
    real_context = app.launch_context

    def tiles(wanted, seconds=7):
        return wait(lambda: js(names) == wanted, seconds)

    def key(name):
        js(f"document.dispatchEvent(new KeyboardEvent('keydown', {{key: {json.dumps(name)}, bubbles: true}})); true")

    def menu_of(name):
        js(f"""(() => {{ const tile = [...el('apps').children].find((one) => one.dataset.name === {json.dumps(name)}), box = tile.getBoundingClientRect();
            el('menu').hidden = true;
            tile.dispatchEvent(new MouseEvent('contextmenu', {{bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8}}));
            return true; }})()""")
        return js("el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())")

    def choose(label):
        js(f"[...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === {json.dumps(label)}).click(); true")

    def drag(source, target):
        js(f"""(() => {{ const tiles = [...el('apps').children], tile = tiles.find((one) => one.dataset.name === {json.dumps(source)}),
            to = tiles.find((one) => one.dataset.name === {json.dumps(target)}), a = tile.getBoundingClientRect(), b = to.getBoundingClientRect(),
            at = {{clientX: b.left + b.width * .25, clientY: b.top + b.height * .5}};
            const event = (type, where) => new PointerEvent(type, {{bubbles: true, cancelable: true, pointerId: 7, button: 0, ...where}});
            tile.dispatchEvent(event('pointerdown', {{clientX: a.left + a.width / 2, clientY: a.top + a.height / 2}}));
            el('apps').dispatchEvent(event('pointermove', at));
            el('apps').dispatchEvent(event('pointermove', at));
            window.dispatchEvent(event('pointerup', at));
            return true; }})()""")

    check(BetterIcon.place_shown(["A", "B", "C", "D"], ["D", "A", "C"]) == ["D", "B", "A", "C"],
          "with B hidden in A B C D, moving D in front of A gives D B A C")
    try:
        grid.write_text("[Desktop Entry]\nType=Application\nName=GridCraft\nExec=/usr/bin/touch " + str(launched) + "\nIcon=applications-graphics\n")
        app.catalog.update(hiddenApps=[], appOrder=[])
        app.catalog.discover()
        app.render()
        app.launch_context = lambda: (contexts.append(True), real_context())[1]
        pop.open("launcher")
        opened = wait(lambda: pop.win.get_visible() and js("document.body.dataset.page") == "launcher")
        usual = js(names)
        if not opened or sorted(usual) != ["FilmCraft", "GridCraft", "PhotoCraft"]:
            check(False, f"The eye's checks need the three apps in the Launcher: opened {opened}, apps {usual}")
            return
        a, b, c = usual
        check(js(eye) == ["true", "false", "No hidden apps"], f"with no hidden app the eye beside the gear is closed and can't be pressed: {js(eye)}")

        js(f"send('hideApp', {{key: {json.dumps(c)}}}); true")
        gone = tiles([a, b])
        flags = js("model.apps.map((tile) => tile.key + ':' + tile.hidden)")
        check(gone and flags == [f"{a}:false", f"{b}:false", f"{c}:true"] and js(eye) == ["false", "false", "Show hidden apps"],
              f"a hidden app leaves the Launcher, and the eye can show it: {flags}, {js(eye)}")
        saved = (app.catalog.prefs.get("hiddenApps"), app.catalog.prefs.get("appOrder"))
        js("el('launcherEye').click(); true")
        shown = tiles(usual)
        described = js(f"[...el('apps').children].find((tile) => tile.dataset.name === {json.dumps(c)}).getAttribute('aria-label')")
        check(shown and js(faint) == [c] and js(eye) == ["false", "true", "Hide hidden apps again"] and described == f"{c}, hidden" and
              (app.catalog.prefs.get("hiddenApps"), app.catalog.prefs.get("appOrder")) == saved,
              f"the open eye shows the hidden app faintly at its place, and changes nothing saved: {js(faint)}, {js(eye)}, {described}")

        def reopened():
            """The window closes with the app that opens. It is opened again, and so is the eye, which every opening
            closes."""
            pop.open("launcher")
            again = wait(lambda: pop.win.get_visible() and js("document.body.dataset.page") == "launcher")
            js("el('launcherEye').click(); true")
            return again and tiles(usual)
        hidden_id = js(f"model.apps.find((tile) => tile.key === {json.dumps(c)}).id")
        tip = js(f"[...el('apps').children].find((tile) => tile.dataset.name === {json.dumps(c)}).title")
        launched.unlink(missing_ok=True)
        js(f"[...el('apps').children].find((tile) => tile.dataset.name === {json.dumps(c)}).click(); true")
        clicked = wait(lambda: launched.exists() and not pop.win.get_visible())
        back = reopened()
        launched.unlink(missing_ok=True)
        js(f"send('launch', {{id: {json.dumps(hidden_id)}}}); true")
        asked = wait(lambda: launched.exists() and not pop.win.get_visible())
        back = reopened() and back
        check(tip.endswith("Click to open. Hidden from the Launcher: right-click and choose Show in Launcher.") and clicked and
              asked and back and len(contexts) == 2 and js(faint) == [c],
              "a hidden app opens like any other while the eye shows it, by a click and when the page asks for it: "
              f"{tip!r}, {clicked}, {asked}, {back}, {contexts}")

        hidden_menu = menu_of(c)
        js("el('menu').hidden = true; true")
        shown_menu = menu_of(b)
        choose("Hide from Launcher")
        both = wait(lambda: app.catalog.prefs.get("hiddenApps") == [c, b])
        check(hidden_menu[-1:] == ["Show in Launcher"] and "Hide from Launcher" not in hidden_menu and shown_menu[-1:] == ["Hide from Launcher"] and
              both and wait(lambda: js(faint) == [b, c]) and js(names) == usual,
              f"a hidden app's menu offers Show in Launcher, and an app hidden while the eye is open stays at its place, faint: {hidden_menu}, {shown_menu}, {js(faint)}")
        menu_of(c)
        choose("Show in Launcher")
        back = wait(lambda: app.catalog.prefs.get("hiddenApps") == [b])
        check(back and wait(lambda: js(faint) == [b]) and js(eye)[1] == "true" and app.status == f"{app.app_title(c)} is back in the Launcher.",
              f"Show in Launcher puts the app back for good, and the eye stays open for the others: {js(faint)}, {js(eye)}, {app.status}")

        drag(c, a)
        wait(lambda: False, .4)
        check(not app.catalog.prefs.get("appOrder") and js(names) == usual, f"while the eye is open the apps can't be arranged: {js(names)}")
        js("el('launcherEye').click(); true")
        tiles([a, c])
        drag(c, a)
        ordered = wait(lambda: app.catalog.prefs.get("appOrder") == [c, b, a])
        closed = js(names)
        js("el('launcherEye').click(); true")
        check(ordered and closed == [c, a] and tiles([c, b, a]),
              f"an app moved among those shown leaves the hidden one its place: {app.catalog.prefs.get('appOrder')}, {closed}, {js(names)}")
        js("reset('launcher'); true")
        check(js(eye)[1] == "false" and tiles([c, a]), f"the eye is closed each time the window opens: {js(eye)}")

        js("el('launcherEye').click(); true")
        letter = b[0].lower()
        key(letter)
        found = tiles([b])
        launched.unlink(missing_ok=True)
        key("Enter")
        opens = wait(lambda: launched.exists() and not pop.win.get_visible())
        # The window closed with the app. Opened again, it has no filter, and the eye is closed.
        pop.open("launcher")
        wait(lambda: pop.win.get_visible() and js("document.body.dataset.page") == "launcher" and js(names) == [c, a])
        key(letter)
        missing = tiles([])
        nothing = js("el('empty').textContent")
        key("Escape")
        check(found and opens and missing and nothing == f"No apps match ‘{letter}’. Backspace edits the filter. Escape clears it.",
              f"typed letters find a hidden app only while the eye is open, and Return opens it: {found}, {opens}, {nothing}")

        js(f"send('hideApp', {{key: {json.dumps(c)}}}); send('hideApp', {{key: {json.dumps(a)}}}); true")
        empty = tiles([])
        told = js("el('empty').hidden ? '' : el('empty').textContent")
        check(empty and told == "All apps are hidden. Click the eye beside Settings to see them." and js(eye)[0] == "false",
              f"with every app hidden the Launcher says how the eye shows them: {told}, {js(eye)}")
        js(f"send('showApp', {{key: {json.dumps(c)}}}); send('showApp', {{key: {json.dumps(b)}}}); send('showApp', {{key: {json.dumps(a)}}}); true")
        check(tiles([c, b, a]) and js(eye) == ["true", "false", "No hidden apps"],
              f"once every hidden app is shown again the eye is closed, with nothing to show: {js(names)}, {js(eye)}")

        # An order that 1.36 or earlier saved names only the apps that were shown.
        app.catalog.update(hiddenApps=[b], appOrder=[c, a])
        app.render()
        js("el('launcherEye').click(); true")
        check(tiles([c, a, b]), f"an order saved without the hidden apps gives each its place after the app that usually comes before it: {js(names)}")
        menu_of(b)
        choose("Show in Launcher")
        check(wait(lambda: app.catalog.prefs.get("hiddenApps") == [] and app.catalog.prefs.get("appOrder") == [c, a, b]) and tiles([c, a, b]),
              f"Show in Launcher keeps the place that such an order gives the app: {app.catalog.prefs.get('appOrder')}, {js(names)}")
    finally:
        app.launch_context = real_context
        grid.unlink(missing_ok=True)
        launched.unlink(missing_ok=True)
        app.catalog.update(hiddenApps=before["hiddenApps"] or [], appOrder=before["appOrder"] or [])
        app.catalog.discover()
        app.status = ""
        app.render()
        pop.hide()
        wait(lambda: not pop.win.get_visible())


SWITCH_TITLES = (
    "every tile switches to its app from the start. One switch on the Settings page turns that off and on, is saved and says so, and "
    "the tiles' menus have nothing about it",
    "anything but a no that is saved for that switch counts as on",
    "with its app not open, a tile opens its app once, also while the switch is off",
    "an app that has its desktop ID for a name on the session bus is asked to show itself, with the ID that lets it take the front, "
    "and is not started again. Shift with a click starts it all the same, and so does every click while the switch is off",
    "one that has the name and knows no such question, or gives no answer, is started",
    "an entry that can't be started is told of once, at the Launcher's foot and in no message, as a developer build is, and the window "
    "stays, without a tile whose program is gone",
    "one that answers and shows nothing, as GNOME's Terminal does, is started a moment later, and the desktop is told that nothing comes "
    "of what it was asked, as it is where no answer comes")
# A program that has a name on the session bus. It notes each time it is asked to show itself, by what it is given, and with "shows"
# opens a window then. With "nothing" it only answers, with "silent" it never does, and with "other" it knows nothing of the
# question.
NAMED_APP = r'''
import sys
import gi
gi.require_version("Gtk", "3.0")
from gi.repository import Gio, GLib, Gtk
name, out, kind = sys.argv[1:]
node = Gio.DBusNodeInfo.new_for_xml("<node><interface name='org.freedesktop.Application'><method name='Activate'>"
                                    "<arg type='a{sv}' direction='in'/></method></interface></node>")


def called(bus, sender, path, interface, method, args, call):
    given = args.unpack()[0]
    with open(out, "a") as file:
        file.write(" ".join(key for key, value in sorted(given.items()) if value) + "\n")
    if kind == "shows":
        window = Gtk.Window(title="Named", default_width=200, default_height=120)
        window.set_startup_id(given.get("desktop-startup-id", ""))
        window.show()
    if kind != "silent":
        call.return_value(None)


bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
if kind != "other":
    bus.register_object("/" + name.replace(".", "/"), node.interfaces[0], called, None, None)
Gio.bus_own_name_on_connection(bus, name, Gio.BusNameOwnerFlags.NONE, lambda *_: print("there", flush=True), None)
GLib.MainLoop().run()
'''


@group(*SWITCH_TITLES)
def switching_in_app(app, js):
    """Tiles switch to their app while it is open, as far as that needs no other windows (open_windows has those). With
    fixture entries of its own. The window is closed when this starts, and closed again when it ends."""
    pop, user, folder = app.popup, Path(os.environ["XDG_DATA_HOME"]) / "applications", home / "switching"
    folder.mkdir()
    launched, asked, script_file = folder / "launched", folder / "asked", folder / "named.py"
    script_file.write_text(NAMED_APP)
    grid, adrift = user / "org.bitest.GridCraft.desktop", user / "bitest-adrift.desktop"
    before, status = {key: app.catalog.prefs.get(key) for key in ("hiddenApps", "appOrder")}, app.status
    contexts, real_context, named = [], app.launch_context, []
    # What the desktop is shown as starting while an app is asked, and what it is told that nothing came of.
    begun, given_up = [], []
    native_begin, native_failed = Gio.AppLaunchContext.get_startup_notify_id, Gio.AppLaunchContext.launch_failed

    def begin(context, *args):
        begun.append(native_begin(context, *args))
        return begun[-1]

    def failed(context, token):
        given_up.append(token)
        return native_failed(context, token)

    def tool(name):
        """A program that writes down each of its starts."""
        path = folder / name
        path.write_text(f'#!/bin/sh\necho "$0 $@" >> "{launched}"\n')
        path.chmod(0o755)
        return path

    def entry(file, name, line, more=""):
        file.write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec={line}\nIcon=applications-graphics\n{more}")

    def opened():
        pop.hide()
        wait(lambda: not pop.win.get_visible())
        pop.open("launcher")
        wait(lambda: pop.win.is_active() and pop.bounds() == pop.desired and js("document.body.dataset.page") == "launcher")
        # A window manager can put it elsewhere first.
        wait(lambda: False, .3)

    def spot(key):
        """Move the pointer onto a tile, from outside the window: a tooltip of the place it was at could lie over the tile."""
        xdo("mousemove", 1, 1)
        at = js(f"""(() => {{ const tile = [...el('apps').children].find((one) => one.dataset.name === {json.dumps(key)});
            tile.scrollIntoView({{block: 'nearest'}});
            const box = tile.firstChild.getBoundingClientRect();
            return [box.left + box.width / 2, box.top + box.height / 2]; }})()""")
        wait(lambda: False, .1)
        _, x, y = pop.web.get_window().get_origin()
        xdo("mousemove", x + int(at[0]), y + int(at[1]))

    def held(key):
        """What a tile's menu holds, by a right-click on it."""
        labels = "el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())"
        spot(key)
        xdo("click", 3)
        items = wait(lambda: js(labels)) and js(labels)
        js("closeMenu(); true")
        return items

    def switch(on):
        """Click the switch on the Settings page, opened from the Launcher. Returns what is saved then and what the page shows."""
        js("el('launcherSettings').click(); true")
        wait(lambda: js("document.body.dataset.page") == "settings")
        js("el('switching').click(); true")
        wait(lambda: js("model.settings.switching") is on)
        seen = [Catalog().prefs.get("switchToOpen"), js("[el('switchingRow').hidden, el('switching').checked, el('settingsStatus').textContent]")]
        js("el('settingsBack').click(); true")
        wait(lambda: js("document.body.dataset.page") == "launcher")
        return seen

    def starts():
        return launched.read_text().split("\n")[:-1] if launched.is_file() else []

    def click(key, shift=False):
        """Click a tile and wait for the window to close. Returns how often its app was started and asked by that."""
        already, questions = len(starts()), len(asked.read_text().splitlines()) if asked.is_file() else 0
        spot(key)
        xdo(*(["keydown", "shift", "click", 1, "keyup", "shift"] if shift else ["click", 1]))
        closed = wait(lambda: not pop.win.get_visible(), 10)
        wait(lambda: len(starts()) > already, 1)
        wait(lambda: False, .3)
        return [closed, len(starts()) - already, asked.read_text().splitlines()[questions:] if asked.is_file() else []]

    def answering(kind):
        """The program that has GridCraft's name on the bus from now on, in the place of the one before."""
        while named:
            named.pop().kill()
        named.append(subprocess.Popen([sys.executable, str(script_file), "org.bitest.GridCraft", str(asked), kind], stdout=subprocess.PIPE, text=True))
        return named[0].stdout.readline() == "there\n"
    try:
        entry(grid, "GridCraft", f"{tool('grid')} --one")
        app.catalog.update(hiddenApps=[], appOrder=[])
        app.refresh()
        app.launch_context = lambda: (contexts.append(True), real_context())[1]
        opened()
        first = ["switchToOpen" in app.catalog.prefs, js("model.settings.switching"), js("model.apps.some((one) => 'switch' in one)"), held("GridCraft")]
        steps = [switch(False), switch(True)]
        ok = (first == [False, True, False, ["Change icon now…", "Restore ArtCraft default…", "Hide from Launcher"]] and
              steps == [[False, [False, False, "The Launcher opens an app each time, also while it is open."]],
                        [True, [False, True, "The Launcher switches to apps that are already open."]]])
        check(ok, SWITCH_TITLES[0] + ("" if ok else f"; {first}, {steps}"))
        seen = []
        for saved in ("no", None, 0, False):
            app.catalog.update(switchToOpen=saved)
            app.render()
            seen.append(js("model.settings.switching"))
        check(seen == [True, True, True, False], SWITCH_TITLES[1] + ("" if seen == [True, True, True, False] else f"; {seen}"))

        without = click("GridCraft")
        app.set_switching(True)
        opened()
        plain = click("GridCraft")
        ok = plain == without == [True, 1, []] and starts() == [f"{folder / 'grid'} --one"] * 2 and len(contexts) == 2
        check(ok, SWITCH_TITLES[2] + ("" if ok else f"; {plain}, {without}, {starts()}, {len(contexts)}"))

        there = answering("shows")
        opened()
        with patch.object(Gio.AppLaunchContext, "get_startup_notify_id", begin), patch.object(Gio.AppLaunchContext, "launch_failed", failed):
            shown = click("GridCraft")
            sequences = [[len(begun), list(given_up)]]
            opened()
            more = click("GridCraft", True)
            app.set_switching(False)
            opened()
            off = click("GridCraft")
            app.set_switching(True)
            ok = there and shown == [True, 0, ["activation-token desktop-startup-id"]] and more == off == [True, 1, []]
            check(ok, SWITCH_TITLES[3] + ("" if ok else f"; {there}, {shown}, {more}, {off}"))

            seen = []
            for kind in ("other", "silent", "nothing"):
                begun.clear()
                seen.append(answering(kind))
                opened()
                seen.append(click("GridCraft")[:2])
                sequences.append([len(begun), given_up == begun])
                given_up.clear()
        ok = seen[:4] == [True, [True, 1]] * 2
        check(ok, SWITCH_TITLES[4] + ("" if ok else f"; {seen}"))
        ok = seen[4:] == [True, [True, 1]] and sequences == [[1, []], *[[1, True]] * 3]
        check(ok, SWITCH_TITLES[6] + ("" if ok else f"; {seen}, {sequences}, {begun}"))
        while named:
            named.pop().kill()

        entry(adrift, "FontCraft", tool("adrift"), f"Path={folder / 'no such folder'}\n")
        app.refresh()
        seen = []
        for key, name in (("FontCraft", "FontCraft"), ("GridCraft", "GridCraft")):
            if key == "GridCraft":
                (folder / "grid").unlink()
            opened()
            spot(key)
            xdo("click", 1)
            foot = "el('filter').textContent"
            told = wait(lambda: js(foot).startswith(f"Couldn't open {name}: "), 10) and js(foot)
            # A window that is to close does so at once, and a message is there by then.
            wait(lambda: False, .5)
            seen.append([told == app.status, len(shown_dialogs(Gtk.Dialog)), pop.win.get_visible(), key in js("model.apps.map((one) => one.key)"),
                         app.status])
        ok = ([one[:4] for one in seen] == [[True, 0, True, True], [True, 0, True, False]] and
              str(folder / "no such folder") in seen[0][4] and str(folder / "grid") in seen[1][4] and len(starts()) == 7)
        check(ok, SWITCH_TITLES[5] + ("" if ok else f"; {seen}, {starts()}"))
    finally:
        while named:
            named.pop().kill()
        app.launch_context = real_context
        for file in (grid, adrift):
            file.unlink(missing_ok=True)
        app.catalog.update(hiddenApps=before["hiddenApps"] or [], appOrder=before["appOrder"] or [], switchToOpen=True)
        app.refresh()
        app.status = status
        app.render()
        pop.hide()
        wait(lambda: not pop.win.get_visible())
        shutil.rmtree(folder)


BEYOND_APP_TITLES = (
    "the Settings page has the switch for icons beyond ArtCraft, off at first, with its section hidden",
    "turned on, the section's Add app lists the menu's other apps: Cancel adds none, and what is typed narrows the list "
    "to the app that Add then takes",
    "an added app has a row in Settings, folded until Show, and a tile in the Launcher that shows its own icon, and a name that is an "
    "ArtCraft app's, is added already or can be no app's is refused with the reason",
    "an added app's tile offers Change icon now, Restore original icon, Hide from Launcher and Remove from BetterIcon, and a "
    "pack's preview Edit icon in pack and Restore original icon",
    "an icon chosen on a Launcher tile goes onto that app at once, with no review: with the original icons applied it "
    "starts a pack of the user's own, which the status line names and the Launcher then shows as applied",
    "Restore original icon on an added app's tile shows its review and gives the app its own icon back, and an icon "
    "chosen for it afterwards goes onto it again",
    "the next icon chosen on a tile is saved in that pack, and one chosen while a published pack is applied in a "
    "personal copy of it, each onto its app alone",
    "Apply icons first offers the installed apps the pack has art for: Not now is remembered until BetterIcon quits, and "
    "Add it adds the app, whose entry the review then lists",
    "a copy of a pack keeps its art for an app that is not added, and Apply file icons offers the installed apps its "
    "pack has art for too, before its own review. An app added there stays when that review is cancelled, and the status line says so",
    "Remove on an added app asks and says that nothing is uninstalled: Cancel changes nothing, and Remove gives the app "
    "its own icon back, takes its file types along and takes it off BetterIcon's lists",
    "turning the switch off with apps added asks first, gives each its own icon back and keeps the names, and turning it "
    "on again brings the apps back with nothing changed",
    "after the applied pack is edited, an icon chosen on another tile joins it and keeps the edit, and only that app "
    "counts as applied: the edited app keeps the artwork it was given",
    "a right-click on the Launcher's empty space, or its menu key with no tile chosen, offers Add app… while apps beyond "
    "ArtCraft are on, and nothing while they are off",
    "Choose program… adds an app by its program file: with no menu entry that runs it, BetterIcon writes one in the "
    "user's applications folder, named after the file and starting that file whatever its path holds, and the app has a tile",
    "Choose program… on a program that a menu entry already runs adds that entry's app, as if it had been chosen in the "
    "list, and writes no entry",
    "Choose program… refuses a file that is not a program, and one whose path a menu entry can't start, with the "
    "reason, and adds and writes nothing",
    "Remove on an app added by its program file says that the menu entry BetterIcon made goes too, and deletes it once "
    "it has its own icon back; an entry BetterIcon did not write stays",
    "expanded packs are in the lists only while the switch is on, a chosen one is chosen again when it is back on, and the "
    "offer to download every pack leaves them out",
    "the question before the switch goes off names up to three apps, and says how many there are of more")


@group(*BEYOND_APP_TITLES)
def beyond_in_app(app, js, settle):
    """Icons beyond ArtCraft in the window: the switch, adding and removing an app, an icon chosen on a Launcher tile, and
    what Apply icons offers. With fixture apps of its own. The window is closed when this starts, and closed again when
    it ends."""
    import catalog as module
    pop, texts = app.popup, desktop.BT
    user, folder = Path(os.environ["XDG_DATA_HOME"]) / "applications", home / "beyond-app"
    folder.mkdir()
    sizes = dict(app.catalog.prefs["sizes"])
    manage, launcher = tuple(sizes["manage"]), tuple(sizes["launcher"])
    before = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "appliedArt", "restored", "selected", "fileSelected")}
    own_lists = {name: app.catalog.prefs.get(name) or [] for name in ("hiddenApps", "appOrder")}
    packs_before, status = set(app.packs.all), app.status
    fixtures = {name: user / f"bitest-app-{number}.desktop" for number, name in enumerate(
        ("Blender", "GIMP", "GridCraft", "Uninstall Blender"))}
    arts = {name: folder / f"{name}.png" for name in ("first", "second", "third", "fourth", "offered")}
    for number, file in enumerate(arts.values()):
        file.write_bytes(png_square(64, 0x204060ff + number * 0x20301000))
    plain, own_icon = {}, app.art(app.generic_icon("applications-graphics"))

    def shown(tab, size):
        return wait(lambda: pop.win.get_visible() and pop.bounds()[2:] == size and js("document.body.dataset.page") == tab)

    def icon_of(name):
        """The image an entry's Icon names now, or the name itself where that is no file."""
        value = module.entry_icon(fixtures[name].read_bytes())
        return Path(value).read_bytes() if value and Path(value).is_file() else value

    def tile(name, field="image"):
        return js(f"(model.apps.find((one) => one.name === {json.dumps(name)}) || {{}}).{field} || null")

    def menu_of(grid, name):
        """The labels of the menu a right-click on an app's tile opens."""
        js(f"""(() => {{ const at = [...el('{grid}').children].find((one) => one.getAttribute('aria-label') === {json.dumps(name)}),
            box = at.getBoundingClientRect();
            closeMenu();
            at.dispatchEvent(new MouseEvent('contextmenu', {{bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8}}));
            return true; }})()""")
        return js("el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim())")

    def empty_menus():
        """The menus of the Launcher's empty space: by a right-click there, and by the menu key with no tile chosen."""
        return js("""(() => {
            const g = el('apps'), r = g.getBoundingClientRect(), seen = [];
            const look = () => {
              seen.push(el('menu').hidden ? [] : [...el('menu').querySelectorAll('button')].map((item) => item.textContent.trim() + (item.title ? '' : ' (no tip)')));
              closeMenu();
            };
            closeMenu();
            document.dispatchEvent(new PointerEvent('pointerdown'));
            g.dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true, clientX: r.right - 4, clientY: r.bottom - 4}));
            look();
            const before = selected.apps;
            pressedLast = -1000; selected.apps = '';
            g.dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true}));
            look();
            selected.apps = before;
            return seen; })()""")

    def pick_icon(name, art):
        """Change icon now… on an app's Launcher tile, with the file the chooser then gets."""
        seen = use_chooser(art)
        menu_of("apps", name)
        js("[...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === 'Change icon now…').click(); true")
        return wait(lambda: seen["done"] and not pop.native and not app.catalog_busy, 40) and not seen["late"]

    def use_list(typed=None):
        """Use the list of the apps to add as a person does: look at it and press Cancel, or type and press Add. Returns
        what was seen; done is set once the list has closed, late when none came or it got stuck."""
        seen, began, state = dict(title=None, listed=None, narrowed=None, chosen=None, ready=[], done=False, late=False), time.monotonic(), []

        def step():
            found = shown_dialogs(desktop.AddAppDialog)
            if time.monotonic() - began > 15:
                seen.update(late=True, done=True)
                for dialog in found:
                    dialog.response(Gtk.ResponseType.CANCEL)
                return False
            if not found:
                seen["done"] = seen["title"] is not None
                return not seen["done"]
            dialog = found[0]
            add = dialog.get_widget_for_response(Gtk.ResponseType.OK)
            if seen["title"] is None:
                seen.update(title=dialog.get_title(), listed=dialog.listed())
                seen["ready"].append(add.get_sensitive())
                if typed is not None:
                    dialog.search.set_text(typed)
            elif not state:
                state.append(True)
                seen.update(narrowed=dialog.listed(), chosen=dialog.chosen())
                seen["ready"].append(add.get_sensitive())
                press(dialog, Gtk.ResponseType.CANCEL if typed is None else Gtk.ResponseType.OK)
            return True
        GLib.timeout_add(40, step)
        return seen
    try:
        for name, file in fixtures.items():
            file.write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true\nIcon=applications-graphics\n")
            plain[name] = file.read_bytes()
        app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None, restored=[], hiddenApps=[], appOrder=[])
        app.refresh()
        settle()
        pop.open("launcher")
        opened = shown("launcher", launcher)
        js("el('launcherSettings').click(); true")
        on_page = shown("settings", manage)
        first = [js("model.settings.beyond"), js("[el('beyondRow').hidden, el('beyondSettings').hidden, el('beyond').checked, el('beyondHint').textContent]"),
                 js("el('beyondTitle').textContent"), js("document.querySelector('label[for=beyond] .option-name').textContent")]
        about = "Apps you add, and the expanded icon packs."
        ok = opened and on_page and first == [dict(on=False, apps=[], none="None yet."), [False, True, False, about],
                                              "Beyond ArtCraft", "Customize icons beyond ArtCraft?"]
        check(ok, BEYOND_APP_TITLES[0] + ("" if ok else f"; {opened}, {on_page}, {first}"))
        off_empty = empty_menus()

        js("el('beyond').click(); true")
        turned = wait(lambda: app.catalog.prefs.get("beyondArtCraft") is True and js("!el('beyondSettings').hidden && el('beyond').checked"))
        on_empty = empty_menus()
        ok = turned and off_empty == [[], []] and on_empty == [["Add app…"], ["Add app…"]]
        check(ok, BEYOND_APP_TITLES[12] + ("" if ok else f"; {off_empty}, {on_empty}"))

        # An expanded pack, as the helper gives one. It is on this computer, and the one chosen when the switch goes off.
        def expanded_row(style, state):
            return fixture_pack(f"{style} Expanded", state, Expanded=True, Icons={"PhotoCraft": str(arts["first"])} if state == "Downloaded" else {},
                             BeyondIcons={"krita": ""}, CanFiles=False)
        known, chosen_before, ink = list(app.packs.rows), app.catalog.prefs["selected"], "Craft-Icons-Bitest/Ink Expanded"
        native_run, larger = app.packs.run, [expanded_row("Ink", "Downloaded"), expanded_row("Pop", "Download")]

        def with_larger(action, *args):
            answer = native_run(action, *args)
            return answer + larger if isinstance(answer, list) else answer
        # The switch has the list looked at again.
        app.packs.run = with_larger
        app.packs.use_catalog(known + larger)
        app.catalog.update(selected=ink)
        app.render()

        def lists():
            return js("[model.settings.beyond.on, model.packs.filter((pack) => pack.id.startsWith('Craft-Icons-Bitest/')).length, "
                      "model.pack.id, model.settings.packs]")
        shown_on, offered = lists(), [pack.id for pack in app.offered_packs() if pack.expanded]
        marks = [app.packs.expanded]
        js("el('beyond').click(); true")
        wait(lambda: app.catalog.prefs.get("beyondArtCraft") is False and js("!el('beyond').checked"))
        shown_off = lists()
        marks.append(app.packs.expanded)
        js("el('beyond').click(); true")
        wait(lambda: app.catalog.prefs.get("beyondArtCraft") is True and js("el('beyond').checked"))
        shown_again = lists()
        marks.append(app.packs.expanded)
        app.packs.run = native_run
        app.packs.use_catalog(known)
        app.catalog.update(selected=chosen_before)
        app.render()
        ok = (shown_on[:3] == shown_again[:3] == [True, 2, ink] and shown_off[:3] == [False, 0, DEFAULT_ID] and
              shown_on[3] == shown_off[3] + 2 + sum(row.get("Expanded") is True for row in known) and offered == [] and
              marks == [True, False, True])
        check(ok, BEYOND_APP_TITLES[17] + ("" if ok else f"; {shown_on}, {shown_off}, {shown_again}, {offered}, {marks}"))
        section = [app.status, js("el('addedAppsCount').textContent"), js("el('showAdded').hidden && el('addedApps').hidden"),
                   js("el('addedApps').children.length"), js("el('beyondHint').textContent")]
        cancelled = use_list()
        js("el('addApp').click(); true")
        none = wait(lambda: cancelled["done"] and not pop.native, 20) and app.catalog.prefs.get("customApps") == []
        picked = use_list("blen")
        js("el('addApp').click(); true")
        added = wait(lambda: picked["done"] and not pop.native and app.catalog.prefs.get("customApps") == ["Blender"], 20)
        listed = cancelled["listed"] or []
        ok = (turned and section == [texts.TURNED_ON, "None yet.", True, 0, about] and
              none and added and cancelled["title"] == picked["title"] == texts.ADD_TITLE and not cancelled["late"] and
              not picked["late"] and {"Blender", "GIMP", "Other app"} <= set(listed) and
              not {"Uninstall Blender", "GridCraft", "PhotoCraft", "FilmCraft"} & set(listed) and
              not any("BetterIcon" in name for name in listed) and listed == sorted(listed, key=lambda name: (name.casefold(), name)) and
              picked["narrowed"] == ["Blender"] and picked["chosen"] == "Blender" and cancelled["ready"] == [False, False] and
              picked["ready"] == [False, True] and app.status == texts.ADDED.format("Blender"))
        check(ok, BEYOND_APP_TITLES[1] + ("" if ok else f"; {turned}, {section}, {none}, {added}, {cancelled}, {picked}, {app.status!r}"))

        # The rows are folded until they are asked for.
        unfold = "[el('addedAppsCount').textContent, el('showAdded').textContent, el('showAdded').getAttribute('aria-expanded'), el('addedApps').hidden]"
        folded = js(unfold)
        js("el('showAdded').click(); true")
        unfolded = js(unfold)
        rows = js("[...el('addedApps').children].map((row) => [row.dataset.key, row.querySelector('.option-name').textContent, row.querySelector('button').textContent])")
        js("el('showAdded').click(); true")
        folds = folded == js(unfold) == ["1 app.", "Show", "false", True] and unfolded == ["1 app.", "Hide", "true", False]
        # Added already is the program. Another one whose name has the same letters can be added.
        itself = next((one for one in module.program_entries(user, "/usr/bin/true") if one.name == "Blender"), None)
        refused = [app.add_problem("PhotoCraft"), app.add_problem("Photo Craft"), app.add_problem("Blender", itself),
                   app.add_problem("blender!"), app.add_problem("微信"), app.add_problem("++"), app.add_problem("")]
        with patch.object(app.catalog, "prefs", {**app.catalog.prefs, "customApps": [f"More {number}" for number in range(64)]}):
            full = app.add_problem("GIMP")
        want = [texts.ALREADY_ARTCRAFT.format("PhotoCraft")] * 2 + [texts.ALREADY_ADDED.format("Blender"), None, None,
                                                                    texts.NO_NAME.format("++"), texts.NO_NAME.format("")]
        ok = (js("model.settings.beyond.apps") == [dict(key="blender", name="Blender")] and rows == [["blender", "Blender", "Remove…"]] and
              folds and tile("Blender", "added") is True and tile("Blender") == own_icon and tile("Blender", "craft") == "blender" and
              not js("model.apps.some((one) => one.added && one.name !== 'Blender')") and icon_of("Blender") == "applications-graphics" and
              refused == want and full == texts.TOO_MANY)
        check(ok, BEYOND_APP_TITLES[2] + ("" if ok else f"; {rows}, {folded}, {unfolded}, {tile('Blender', 'added')}, {tile('Blender') == own_icon}, "
                                                         f"{refused}, {full!r}"))

        js("el('settingsBack').click(); true")
        at_launcher = shown("launcher", launcher)
        on_tile, other = menu_of("apps", "Blender"), menu_of("apps", "GridCraft")
        js("closeMenu(); true")
        previewed = app.packs.save("Beyond preview", "Fixture", {"GridCraft": arts["second"], "blender": arts["third"]})
        app.catalog.update(selected=previewed)
        app.render()
        js("el('manageTab').click(); true")
        at_manage = shown("manage", manage)
        in_preview = menu_of("preview", "Blender")
        marked = js("model.preview.map((one) => [one.craft, Boolean(one.added)])")
        js("closeMenu(); el('launcherTab').click(); true")
        ok = (at_launcher and at_manage and shown("launcher", launcher) and
              on_tile == ["Change icon now…", "Restore original icon…", "Hide from Launcher", "Remove from BetterIcon…"] and
              other == ["Change icon now…", "Restore ArtCraft default…", "Hide from Launcher"] and
              in_preview == ["Edit icon in pack…", "Restore original icon…"] and marked == [["GridCraft", False], ["blender", True]])
        check(ok, BEYOND_APP_TITLES[3] + ("" if ok else f"; {on_tile}, {other}, {in_preview}, {marked}"))

        asked, beside = [], tile("GridCraft")
        with patch.object(BetterIcon, "confirm", lambda *args, **kwargs: asked.append(args[1:]) or False), \
                patch.object(BetterIcon, "ask", lambda *args, **kwargs: asked.append(args[1:]) or -1):
            done = pick_icon("Blender", arts["first"])
        own = app.catalog.prefs.get("appliedPack")
        pack = app.packs.all.get(own)
        ok = (done and not asked and pack is not None and pack.personal and pack.name.startswith(texts.OWN_PACK) and pack.author == "" and
              sorted(pack.icons) == ["blender"] and pack.icons["blender"].read_bytes() == arts["first"].read_bytes() and
              app.catalog.prefs["selected"] == own and icon_of("Blender") == arts["first"].read_bytes() and
              app.status == texts.APPLIED.format("Blender") + texts.IN_NEW.format(pack.name) and
              tile("Blender") == app.art(pack.icons["blender"]) and
              tile("GridCraft") == beside and app.catalog.prefs.get("appliedArt") == {"blender": str(pack.icons["blender"])} and
              all(fixtures[name].read_bytes() == plain[name] for name in ("GIMP", "GridCraft")))
        check(ok, BEYOND_APP_TITLES[4] + ("" if ok else f"; {done}, {asked}, {own}, {pack and sorted(pack.icons)}, {app.status!r}, "
                                                         f"{app.catalog.prefs.get('appliedArt')}"))

        restoring = answers("Restore")
        menu_of("apps", "Blender")
        js("[...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === 'Restore original icon…').click(); true")
        restored = wait(lambda: len(restoring) == 1 and not pop.native and fixtures["Blender"].read_bytes() == plain["Blender"], 20)
        entry_id = next((name for name, entry in app.catalog.entries.items() if entry.craft == "blender"), None)
        asked = restoring[0] if restoring else {}
        own_again = [asked.get("title"), asked.get("text"), asked.get("apps"), app.status,
                     entry_id in (app.catalog.prefs.get("restored") or []), tile("Blender") == own_icon]
        chosen = pick_icon("Blender", arts["first"])
        ok = (restored and own_again == ["Restore Blender’s icon?", "Blender gets its own icon back.", ["Blender"],
                                         "Blender has its own icon back.", True, True] and chosen and
              icon_of("Blender") == arts["first"].read_bytes() and entry_id not in (app.catalog.prefs.get("restored") or []) and
              app.catalog.prefs.get("appliedPack") == own and tile("Blender") == app.art(app.packs.all[own].icons["blender"]))
        check(ok, BEYOND_APP_TITLES[5] + ("" if ok else f"; {restored}, {own_again}, {chosen}, {app.status!r}"))

        again = pick_icon("GridCraft", arts["second"])
        pack = app.packs.all.get(own)
        in_it = (again and app.catalog.prefs.get("appliedPack") == own and pack is not None and
                 sorted(pack.icons) == ["GridCraft", "blender"] and icon_of("GridCraft") == arts["second"].read_bytes() and
                 icon_of("Blender") == arts["first"].read_bytes() and app.status == texts.APPLIED.format("GridCraft"))
        # An edit of the applied pack that is not applied: the next icon chosen on a tile joins the pack and keeps it, and
        # only that app counts as applied.
        recorded = dict(app.catalog.prefs.get("appliedArt") or {})
        app.packs.save(pack.name, pack.author, {**pack.icons, "blender": arts["third"]}, own)
        app.render()
        edited = pick_icon("GridCraft", arts["fourth"])
        now = app.packs.all.get(own)
        after = app.catalog.prefs.get("appliedArt") or {}
        ok = (edited and app.catalog.prefs.get("appliedPack") == own and now is not None and
              now.icons["blender"].read_bytes() == arts["third"].read_bytes() and "blender" in recorded and
              after.get("blender") == recorded["blender"] and Path(after["blender"]).read_bytes() == arts["first"].read_bytes() and
              after.get("GridCraft") == str(now.icons["GridCraft"]) and icon_of("GridCraft") == arts["fourth"].read_bytes() and
              icon_of("Blender") == arts["first"].read_bytes() and tile("Blender") == app.art(Path(recorded["blender"])))
        check(ok, BEYOND_APP_TITLES[11] + ("" if ok else f"; {edited}, {recorded}, {after}, {app.status!r}"))

        published = next((one for one in sorted(app.packs.all.values(), key=lambda one: one.order)
                          if not one.personal and one.id != DEFAULT_ID and one.status != "Download" and one.icons), None)
        copied, copy = False, None
        if published is not None:
            app.catalog.update(appliedPack=published.id)
            app.render()
            count = len(app.packs.all)
            third = pick_icon("GridCraft", arts["third"])
            copy = app.packs.all.get(app.catalog.prefs.get("appliedPack"))
            title = published.author if published.rooted else published.name
            copied = (third and copy is not None and copy.personal and copy.id != own and copy.name.startswith(title[:40]) and
                      copy.name.endswith("custom") and copy.author == published.author and
                      set(published.icons) | {"GridCraft"} <= set(copy.icons) and
                      copy.icons["GridCraft"].read_bytes() == arts["third"].read_bytes() and
                      icon_of("GridCraft") == arts["third"].read_bytes() and icon_of("Blender") == arts["first"].read_bytes() and
                      len(app.packs.all) == count + 1 and app.catalog.prefs["selected"] == copy.id and
                      app.status == texts.APPLIED.format("GridCraft") + texts.IN_NEW.format(copy.name))
        ok = in_it and copied
        check(ok, BEYOND_APP_TITLES[6] + ("" if ok else f"; in the pack {in_it}, {pack and sorted(pack.icons)}; published "
                                                         f"{published and published.id}, copy {copy and copy.name!r}, {copied}, {app.status!r}"))

        offer = app.packs.save("Offer pack", "Fixture", {"GridCraft": arts["fourth"], "gimp": arts["offered"]})
        app.catalog.update(selected=offer)
        app.render()
        js("el('manageTab').click(); true")
        shown("manage", manage)
        js("send('editor', {mode: 'customize'}); true")
        wait(lambda: js("el('editor').open"))
        js("el('packName').value = 'Offer copy'; el('author').value = 'Fixture'; el('savePack').click(); true")
        wait(lambda: not app.catalog_busy and not pop.modal and any(one.name == "Offer copy" for one in app.packs.all.values()), 20)
        copy = next((one for one in app.packs.all.values() if one.name == "Offer copy"), None)
        carried = (copy is not None and sorted(copy.icons) == ["GridCraft"] and
                   {name: art.read_bytes() for name, art in copy.beyond.items()} == {"gimp": arts["offered"].read_bytes()})
        app.catalog.update(selected=offer)
        app.render()
        declined = answers(texts.OFFER_NO, "Cancel")
        js("el('apply').click(); true")
        wait(lambda: len(declined) == 2 and not pop.native, 20)
        review = "Apply Offer pack?"
        once = (len(declined) == 2 and declined[0]["title"] == texts.OFFER_TITLE and
                declined[0]["text"] == texts.OFFER_ONE.format("Offer pack", "GIMP") and declined[0]["buttons"] == ["Add it", "Not now"] and
                declined[0]["default"] == "Add it" and declined[1]["title"] == review and "gimp" in app.declined and
                app.catalog.prefs["customApps"] == ["Blender"])
        quiet = answers("Cancel")
        js("el('apply').click(); true")
        wait(lambda: len(quiet) == 1 and not pop.native, 20)
        wait(lambda: False, .6)
        remembered = [one["title"] for one in quiet] == [review]
        app.declined.clear()
        accepted = answers(texts.OFFER_YES_ONE, "Apply")
        js("el('apply').click(); true")
        applied = wait(lambda: len(accepted) == 2 and not pop.native and app.catalog.prefs.get("appliedPack") == offer, 30)
        ok = (once and remembered and applied and accepted[0]["title"] == texts.OFFER_TITLE and accepted[1]["title"] == review and
              app.catalog.prefs["customApps"] == ["Blender", "GIMP"] and accepted[1]["apps"] == ["GIMP", "GridCraft"] and
              app.status == "2 apps have Offer pack’s icons." and
              icon_of("GIMP") == arts["offered"].read_bytes() and icon_of("GridCraft") == arts["fourth"].read_bytes() and
              tile("GIMP", "added") is True)
        check(ok, BEYOND_APP_TITLES[7] + ("" if ok else f"; {once}, {declined}, {remembered}, {quiet}, {applied}, {accepted}, "
                                                         f"{app.catalog.prefs['customApps']}"))

        file_offer = app.packs.save("File offer", "Fixture", {".pcraft": arts["first"]}, unlisted={"otherapp": arts["second"]})
        app.catalog.update(fileSelected=file_offer)
        app.render()
        for_files = answers(texts.OFFER_NO, "Cancel")
        js("el('applyFiles').click(); true")
        wait(lambda: len(for_files) == 2 and not pop.native, 20)
        ok = (carried and len(for_files) == 2 and for_files[0]["title"] == texts.OFFER_TITLE and
              for_files[0]["text"] == texts.OFFER_FILES_ONE.format("File offer", "Other app") and
              for_files[1]["title"] == "Apply File offer?" and "otherapp" in app.declined and
              app.catalog.prefs["customApps"] == ["Blender", "GIMP"])
        app.declined.clear()
        two, taken = app.catalog.prefs["addedApps"], answers(texts.OFFER_YES_ONE, "Cancel")
        js("el('applyFiles').click(); true")
        wait(lambda: len(taken) == 2 and not pop.native, 20)
        ok = (ok and [one["title"] for one in taken] == [texts.OFFER_TITLE, "Apply File offer?"] and
              app.catalog.prefs["customApps"] == ["Blender", "GIMP", "Other app"] and app.status == "Added Other app. No icons changed.")
        check(ok, BEYOND_APP_TITLES[8] + ("" if ok else f"; copy {copy and (sorted(copy.icons), sorted(copy.beyond))}, {for_files}, {taken}, "
                                                         f"{app.status!r}"))
        app.catalog.update(customApps=["Blender", "GIMP"], addedApps=two)
        app.use_added()
        app.render()

        js("el('manageSettings').click(); true")
        shown("settings", manage)
        remove = "[...el('addedApps').children].find((row) => row.dataset.key === 'blender').querySelector('button').click(); true"
        stay = answers("Cancel")
        js(remove)
        wait(lambda: len(stay) == 1 and not pop.native, 20)
        same = app.catalog.prefs["customApps"] == ["Blender", "GIMP"] and icon_of("Blender") == arts["first"].read_bytes()
        left, real_leave = [], app.projects.leave
        with patch.object(app.projects, "leave", lambda keys, themes=(): (left.append(list(keys)), real_leave(keys, themes))[1]):
            gone = answers(texts.REMOVE_YES)
            js(remove)
            removed = wait(lambda: len(gone) == 1 and not pop.native and not app.catalog_busy and
                           app.catalog.prefs["customApps"] == ["GIMP"], 40)
        asked = gone[0] if gone else {}
        ok = (same and removed and asked.get("title") == texts.REMOVE_TITLE.format("Blender") and
              asked.get("text") == texts.REMOVE_QUESTION.format("Blender") and "does not uninstall Blender" in asked.get("text", "") and
              asked.get("buttons") == ["Cancel", "Remove"] and asked.get("default") == "Remove" and
              fixtures["Blender"].read_bytes() == plain["Blender"] and app.status == texts.REMOVED.format("Blender") and
              js("model.settings.beyond.apps") == [dict(key="gimp", name="GIMP")] and tile("Blender", "name") is None and
              "blender" not in module.CUSTOM and "blender" not in (app.catalog.prefs.get("appliedArt") or {}) and
              icon_of("GIMP") == arts["offered"].read_bytes() and left == [["blender"]])
        check(ok, BEYOND_APP_TITLES[9] + ("" if ok else f"; {same}, {removed}, {asked}, {app.status!r}, {app.catalog.prefs['customApps']}, {left}"))

        said = []
        for names in ("Ardour", "Blender", "GIMP"), ("Ardour", "Blender", "GIMP", "Krita"):
            with patch.object(desktop, "CUSTOM", {name: name for name in names}), \
                    patch.object(BetterIcon, "ask", lambda _, title, details, *more: said.append(details) or -1):
                app.set_beyond(False)
        app.render()
        want = [f"BetterIcon gives {who}, and the files they open, their own icons back. Nothing is uninstalled, and BetterIcon remembers them for "
                "when you turn this on again." for who in ("Ardour, Blender and GIMP", "your 4 added apps")]
        check(said == want and app.beyond_on(), BEYOND_APP_TITLES[18] + ("" if said == want else f"; {said}"))
        stay = answers("Cancel")
        js("el('beyond').click(); true")
        wait(lambda: len(stay) == 1 and not pop.native, 20)
        still = wait(lambda: js("el('beyond').checked")) and app.catalog.prefs.get("beyondArtCraft") is True
        left = []
        with patch.object(app.projects, "leave", lambda keys, themes=(): (left.append(list(keys)), real_leave(keys, themes))[1]):
            off = answers(texts.OFF_YES)
            js("el('beyond').click(); true")
            turned_off = wait(lambda: len(off) == 1 and not pop.native and not app.catalog_busy and
                              app.catalog.prefs.get("beyondArtCraft") is False, 40)
        after_off = [app.status, app.catalog.prefs["customApps"], fixtures["GIMP"].read_bytes() == plain["GIMP"],
                     js("model.apps.some((one) => Boolean(one.added))"), js("[el('beyondSettings').hidden, el('beyond').checked]"),
                     dict(module.CUSTOM)]
        js("el('beyond').click(); true")
        back = wait(lambda: app.catalog.prefs.get("beyondArtCraft") is True and tile("GIMP", "added") is True)
        told = app.status
        # The check that the entry's return set off gives the app nothing: its entry was here all along.
        settle()
        asked = off[0] if off else {}
        ok = (still and turned_off and asked.get("title") == texts.OFF_TITLE and asked.get("text") == texts.OFF_ONE.format("GIMP") and
              "Nothing is uninstalled" in asked.get("text", "") and asked.get("buttons") == ["Cancel", "Turn off"] and
              asked.get("default") == "Turn off" and after_off == [texts.TURNED_OFF, ["GIMP"], True, False, [True, False], {}] and
              back and told == texts.TURNED_ON_WITH and fixtures["GIMP"].read_bytes() == plain["GIMP"] and tile("GIMP") == own_icon and
              js("model.settings.beyond.apps") == [dict(key="gimp", name="GIMP")] and left == [["gimp"]])
        check(ok, BEYOND_APP_TITLES[10] + ("" if ok else f"; {still}, {turned_off}, {asked}, {after_off}, {back}, {told!r}, "
                                                          f"{fixtures['GIMP'].read_bytes() == plain['GIMP']}, {left}"))

        # Apps added by their program files. The program's folder has the characters an Exec= line must quote.
        odd = folder / 'odd "dir" $x `z` \\w'
        odd.mkdir()
        tool = odd / "Tiny Tool.AppImage"
        tool.write_text("#!/bin/sh\nexit 0\n")
        tool.chmod(0o755)
        made = user / "bettericon-added-tinytool.desktop"

        def written():
            return sorted(path.name for path in user.glob("bettericon-added-*.desktop"))

        def choose_program(path):
            """Add app…, then Choose program… in its list, then path in the file chooser. Returns what the button showed
            and what the chooser saw."""
            seen, began = dict(pressed=False, label=None, tip=None), time.monotonic()

            def step():
                found = shown_dialogs(desktop.AddAppDialog)
                if time.monotonic() - began > 15:
                    return False
                if not found:
                    return not seen["pressed"]
                if not seen["pressed"]:
                    button = found[0].get_widget_for_response(desktop.AddAppDialog.PROGRAM)
                    seen.update(pressed=True, label=button.get_label(), tip=button.get_tooltip_text())
                    press(found[0], desktop.AddAppDialog.PROGRAM)
                return False
            GLib.timeout_add(40, step)
            chooser = use_chooser(path)
            js("el('addApp').click(); true")
            return seen, chooser

        tried, chooser = choose_program(tool)
        by_file = wait(lambda: chooser["done"] and not pop.native and not app.catalog_busy and
                       "Tiny Tool" in app.catalog.prefs["customApps"], 30)
        text = made.read_text() if made.is_file() else ""
        info = module.Gio.DesktopAppInfo.new_from_filename(str(made)) if made.is_file() else None
        ok = (by_file and tried["label"] == texts.PROGRAM and tried["tip"] == texts.PROGRAM_TIP and
              chooser["title"] == texts.PROGRAM_TITLE and chooser["kind"] == "open" and not chooser["late"] and
              app.catalog.prefs["customApps"] == ["GIMP", "Tiny Tool"] and app.status == texts.ADDED.format("Tiny Tool") and
              written() == [made.name] and info is not None and info.get_display_name() == "Tiny Tool" and
              module.entry_program(info) == os.path.realpath(tool) and "X-BetterIcon-Added=true" in text and
              "Icon=application-x-executable" in text and module.made_entry(user, "tinytool") == made and
              tile("Tiny Tool", "added") is True and tile("Tiny Tool", "craft") == "tinytool" and
              dict(key="tinytool", name="Tiny Tool") in (js("model.settings.beyond.apps") or []))
        check(ok, BEYOND_APP_TITLES[13] + ("" if ok else f"; {by_file}, {tried}, {chooser}, {app.catalog.prefs['customApps']}, "
                                                          f"{app.status!r}, {written()}, {text!r}, "
                                                          f"{info and module.entry_program(info)}"))

        # Blender's entry is the fixture's: it runs /usr/bin/true and nothing else, as GIMP's, GridCraft's and the
        # uninstaller's do. Blender is the one of them that can be added.
        tried, chooser = choose_program(Path("/usr/bin/true"))
        by_entry = wait(lambda: chooser["done"] and not pop.native and not app.catalog_busy and
                        "Blender" in app.catalog.prefs["customApps"], 30)
        ok = (by_entry and not chooser["late"] and app.catalog.prefs["customApps"] == ["GIMP", "Tiny Tool", "Blender"] and
              app.status == texts.ADDED.format("Blender") and written() == [made.name] and tile("Blender", "added") is True and
              fixtures["Blender"].read_bytes() == plain["Blender"])
        check(ok, BEYOND_APP_TITLES[14] + ("" if ok else f"; {by_entry}, {chooser}, {app.catalog.prefs['customApps']}, "
                                                          f"{app.status!r}, {written()}"))

        tried, chooser = choose_program(arts["first"])
        refused = wait(lambda: chooser["done"] and not pop.native and app.status == texts.NOT_PROGRAM.format("first.png"), 30)
        # A menu can't start a program whose path holds %: Gio takes it for a field code.
        (folder / "pct %y").mkdir()
        unusable = folder / "pct %y" / "Pct Tool"
        unusable.write_text("#!/bin/sh\nexit 0\n")
        unusable.chmod(0o755)
        tried, second = choose_program(unusable)
        refused_too = wait(lambda: second["done"] and not pop.native and app.status == texts.ENTRY_UNUSABLE.format("Pct Tool"), 30)
        ok = (refused and refused_too and not chooser["late"] and not second["late"] and
              app.catalog.prefs["customApps"] == ["GIMP", "Tiny Tool", "Blender"] and written() == [made.name])
        check(ok, BEYOND_APP_TITLES[15] + ("" if ok else f"; {refused}, {refused_too}, {chooser}, {second}, {app.status!r}, {written()}"))

        # Its icon chosen on its tile first: the entry BetterIcon made keeps its mark when its icon changes.
        js("el('settingsBack').click(); true")
        shown("launcher", launcher)
        picked = pick_icon("Tiny Tool", arts["third"])
        changed = (picked and module.made_entry(user, "tinytool") == made and
                   module.entry_icon(made.read_bytes()) not in (None, "application-x-executable"))

        def remove_on_tile(name):
            gone = answers(texts.REMOVE_YES)
            menu_of("apps", name)
            js("[...el('menu').querySelectorAll('button')].find((item) => item.textContent.trim() === 'Remove from BetterIcon…').click(); true")
            wait(lambda: len(gone) == 1 and not pop.native and not app.catalog_busy and name not in app.catalog.prefs["customApps"], 40)
            return (gone[0] if gone else {}), app.status

        tool_asked, tool_told = remove_on_tile("Tiny Tool")
        blender_asked, blender_told = remove_on_tile("Blender")
        ok = (changed and tool_asked.get("text") == texts.REMOVE_MADE.format("Tiny Tool") and
              tool_told == texts.REMOVED_MADE.format("Tiny Tool") and not made.exists() and tool.is_file() and
              blender_asked.get("text") == texts.REMOVE_QUESTION.format("Blender") and blender_told == texts.REMOVED.format("Blender") and
              fixtures["Blender"].read_bytes() == plain["Blender"] and app.catalog.prefs["customApps"] == ["GIMP"] and
              written() == [] and tile("Tiny Tool", "name") is None)
        check(ok, BEYOND_APP_TITLES[16] + ("" if ok else f"; {picked}, {changed}, {tool_asked}, {tool_told!r}, {blender_asked}, "
                                                          f"{blender_told!r}, {written()}, {app.catalog.prefs['customApps']}"))
    finally:
        for dialog in shown_dialogs(Gtk.Dialog):
            dialog.response(Gtk.ResponseType.CANCEL)
        wait(lambda: not pop.native and not app.catalog_busy, 40)
        # Each fixture entry as it was, while its app is still one of BetterIcon's.
        app.catalog.discover()
        for craft in ("GridCraft", "blender", "gimp"):
            try:
                app.icons.apply(app.icons.review(app.catalog.entries, {}, True, craft))
            except (OSError, ValueError):
                pass
        for file in [*fixtures.values(), *user.glob("bettericon-added-*.desktop")]:
            file.unlink(missing_ok=True)
        app.catalog.update(beyondArtCraft=False, customApps=[], addedApps=[], **before, **own_lists)
        app.declined.clear()
        app.use_added()
        for made in set(app.packs.all) - packs_before:
            if app.packs.all[made].personal:
                app.packs.remove(app.packs.all[made])
        app.status = status
        app.refresh()
        pop.hide()
        wait(lambda: not pop.win.get_visible())
        settle()
        shutil.rmtree(folder, ignore_errors=True)


SAME_NAME_TITLES = (
    "the list to add from has a row for each program of a name, which says where each is, and adds exactly the one that is picked",
    "programs that share a name have a tile each, told apart by their packaging in the name or by their place, also in Settings",
    "Hide from Launcher on one of several tiles of a name hides that one and names it on the status line, and a name an earlier "
    "version saved hides them all, until one is shown again",
    "an order an earlier version saved by names holds for tiles that share one, which are then arranged apart, and a tile "
    "whose twin was uninstalled keeps its place and stays hidden",
    "of two added apps with the same letters, an icon chosen on a tile goes onto that app alone, and Remove on one leaves "
    "the other with its icon, its tile and its row in Settings",
    "before an icon is chosen for an app that an earlier version took for several programs of one name, BetterIcon asks which "
    "are meant: all are checked, none can't be chosen, and Cancel changes nothing",
    "the icon goes onto the programs that stay checked, the others get their own icons back and leave BetterIcon, and the "
    "question does not come again",
    "after an update from an earlier version the status line names the entry that had an added app's icon by mistake",
    "Choose program… for an added app whose program file was moved gives that app its program back, with its icon",
    "Remove on an app, and Choose program… for a further one, leave the menu entry that BetterIcon made for another program of "
    "that name as it is",
    "Apply icons offers the programs of one name as one app and asks later which are meant, and offers none where programs "
    "of different names have the letters a pack names its art by",
    "a program of an added app's name that is installed beside it, while BetterIcon runs, gets no icon and is in the list to add from, "
    "also after the app was uninstalled",
    "added then, it takes that app's place, with its row in Settings, and has the icon that packs have for it a moment later. Once the "
    "app's first program is back BetterIcon asks which are meant. An app that an update has just given another entry keeps its place")


@group(*SAME_NAME_TITLES)
def same_names_in_app(app, js, settle):
    """Programs that share a name or its letters, in the window: the list to add from, the Launcher's tiles and the question
    which are meant. With fixture entries of its own. The window is closed when this starts, and closed again when it
    ends."""
    import catalog as module
    pop, texts = app.popup, desktop.BT
    user, folder = Path(os.environ["XDG_DATA_HOME"]) / "applications", home / "same-names"
    folder.mkdir()
    before = {name: app.catalog.prefs.get(name) for name in ("appliedPack", "appliedArt", "restored", "selected", "fileSelected")}
    own_lists = {name: app.catalog.prefs.get(name) or [] for name in ("hiddenApps", "appOrder")}
    sizes = dict(app.catalog.prefs["sizes"])
    manage, launcher = tuple(sizes["manage"]), tuple(sizes["launcher"])
    packs_before, status = set(app.packs.all), app.status
    for name in ("flatpak", "bitest"):
        (folder / name).symlink_to("/usr/bin/true")
    lines = dict(deb=("Bitest Twin", "/usr/bin/true --deb"), flat=("Bitest Twin", f"{folder}/flatpak run --command=x org.bitest.Twin"),
                 plus=("Bitest Note++", "/usr/bin/true --plus"), plain=("Bitest Note", "/usr/bin/true --plain"),
                 one=("GridCraft", "/usr/bin/true --grid"), two=("GridCraft", f"{folder}/bitest --grid"),
                 tool=("Bitest Tool", "/usr/bin/true --tool"), late=("Bitest Late", "/usr/bin/true --late"),
                 beside=("Bitest Late", "/usr/bin/true --beside"), moved=("Bitest Late", "/usr/bin/true --moved"))
    files = {key: user / f"bitest-same-{key}.desktop" for key in lines}
    own_keys = {key: "id:" + path.name for key, path in files.items()}
    arts = {name: folder / f"{name}.png" for name in ("first", "second", "third")}
    for number, file in enumerate(arts.values()):
        file.write_bytes(png_square(64, 0x603020ff + number * 0x10302000))
    plain = {}

    def shown(tab, size):
        return wait(lambda: pop.win.get_visible() and pop.bounds()[2:] == size and js("document.body.dataset.page") == tab)

    def icon_of(key):
        """The image an entry's Icon names now, or the name itself where that is no file."""
        value = module.entry_icon(files[key].read_bytes())
        return Path(value).read_bytes() if value and Path(value).is_file() else value

    def tiles(name="Bitest Twin"):
        """[name, key, place, whether hidden, the first line of the tooltip] of the tiles whose names start so."""
        return js(f"model.apps.filter((one) => one.name.startsWith({json.dumps(name)})).map((one) => [one.name, one.key, "
                  "one.where || '', one.hidden, one.hint.split('\\n')[0]])")

    def words(widget):
        """The texts a widget shows."""
        if isinstance(widget, Gtk.Label):
            return [widget.get_text()]
        return [text for child in widget.get_children() for text in words(child)] if isinstance(widget, Gtk.Container) else []

    def boxes(widget):
        if isinstance(widget, Gtk.CheckButton):
            return [widget]
        return [box for child in widget.get_children() for box in boxes(child)] if isinstance(widget, Gtk.Container) else []

    def pick_row(*wanted):
        """Add app…, then the row that shows these texts, then Add. Returns the rows of the fixtures as the list shows them."""
        seen, began = dict(rows=None, done=False), time.monotonic()

        def step():
            found = shown_dialogs(desktop.AddAppDialog)
            if time.monotonic() - began > 15:
                seen["done"] = True
                for dialog in found:
                    dialog.response(Gtk.ResponseType.CANCEL)
                return False
            if not found:
                seen["done"] = seen["rows"] is not None
            elif seen["rows"] is None:
                rows = found[0].rows.get_children()
                texts_of = [words(row) for row in rows]
                seen["rows"] = [row for row in texts_of if row[0].startswith("Bitest")]
                if list(wanted) in texts_of:
                    found[0].rows.select_row(rows[texts_of.index(list(wanted))])
                press(found[0], Gtk.ResponseType.OK if list(wanted) in texts_of else Gtk.ResponseType.CANCEL)
            return not seen["done"]
        GLib.timeout_add(40, step)
        js("el('addApp').click(); true")
        wait(lambda: seen["done"] and not pop.native and not app.catalog_busy, 20)
        return seen["rows"]

    def press_menu(name, item):
        """Right-click a tile of the Launcher and choose an item of its menu."""
        return js(f"""(() => {{ const at = [...el('apps').children].find((one) => one.getAttribute('aria-label') === {json.dumps(name)});
            if (!at) return false;
            const box = at.getBoundingClientRect();
            closeMenu();
            at.dispatchEvent(new MouseEvent('contextmenu', {{bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8}}));
            const chosen = [...el('menu').querySelectorAll('button')].find((one) => one.textContent.trim() === {json.dumps(item)});
            if (chosen) chosen.click();
            return Boolean(chosen); }})()""")

    def pick_icon(name, art):
        seen = use_chooser(art)
        pressed = press_menu(name, "Change icon now…")
        return pressed and wait(lambda: seen["done"] and not pop.native and not app.catalog_busy, 40) and not seen["late"]

    def which(button, *leave):
        """Answer the question which programs are meant: only the ones whose place doesn't start with one of leave stay
        checked, then the button is pressed. Returns what was seen. A file chooser that comes without the question, or
        after Cancel, is closed and noted: nothing else would close it."""
        seen, state = dict(done=False, chooser=False), dict(until=time.monotonic() + 15)

        def step():
            found, choosers = shown_dialogs(Gtk.MessageDialog), shown_dialogs(Gtk.FileChooserDialog)
            if choosers:
                seen.update(chooser=True, done=True)
                press(choosers[0], Gtk.ResponseType.CANCEL)
                return False
            if not found or seen["done"]:
                return time.monotonic() < state["until"]
            dialog = found[0]
            go, found = dialog.get_widget_for_response(Gtk.ResponseType.OK), boxes(dialog.get_message_area())
            default = dialog.get_default_widget()
            seen.update(title=dialog.get_property("text"), text=dialog.get_property("secondary-text"), rows=[words(box) for box in found],
                        spoken=[box.get_accessible().get_name() for box in found],
                        checked=[box.get_active() for box in found], ready=[go.get_sensitive()], default=default and default.get_label(),
                        buttons=sorted(one.get_label() for one in dialog.get_action_area().get_children()))
            for box in found:
                box.set_active(False)
            seen["ready"].append(go.get_sensitive())
            for box in found:
                box.set_active(not any(words(box)[1].startswith(one) for one in leave))
            seen["ready"].append(go.get_sensitive())
            press(dialog, Gtk.ResponseType.OK if button == texts.WHICH_YES else Gtk.ResponseType.CANCEL)
            seen["done"], state["until"] = True, time.monotonic() + 1
            return button != texts.WHICH_YES
        GLib.timeout_add(40, step)
        return seen

    def removed(key):
        """Remove… on an app's row in Settings, accepted."""
        asked = answer_question(texts.REMOVE_YES)
        js(f"[...el('addedApps').children].find((row) => row.dataset.key === {json.dumps(key)}).querySelector('button').click(); true")
        wait(lambda: bool(asked) and not pop.native and not app.catalog_busy and key not in module.CUSTOM, 40)
        settle()
        return app.status

    def answers_of(label):
        """What the next question says, answered by the button with this label, with the app's name in its title."""
        seen, began = {}, time.monotonic()

        def step():
            found = shown_dialogs(Gtk.MessageDialog)
            if not found:
                return time.monotonic() - began < 15
            title = found[0].get_property("text")
            named = re.fullmatch(re.escape(texts.REMOVE_TITLE).replace(re.escape("{0}"), "(.+)"), title)
            seen.update(text=found[0].get_property("secondary-text"), name=named and named[1])
            button = next(one for one in found[0].get_action_area().get_children() if one.get_label() == label)
            GLib.idle_add(lambda: button.clicked() and False)
            return False
        GLib.timeout_add(40, step)
        return seen

    def records():
        return {one["key"]: one for one in app.catalog.prefs["addedApps"]}
    try:
        for key, (name, line) in lines.items():
            plain[key] = f"[Desktop Entry]\nType=Application\nName={name}\nExec={line}\nIcon=applications-graphics\n".encode()
            if key not in ("tool", "late", "beside", "moved"):
                files[key].write_bytes(plain[key])
        app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None, restored=[], hiddenApps=[], appOrder=[], beyondArtCraft=True,
                           customApps=[], addedApps=[])
        app.use_added()
        app.refresh()
        settle()
        pop.open("launcher")
        shown("launcher", launcher)
        js("el('launcherSettings').click(); true")
        shown("settings", manage)
        deb_row, flat_row = ["Bitest Twin", "/usr/bin/true --deb"], ["Bitest Twin", "Flatpak, org.bitest.Twin"]
        first = pick_row(*flat_row)
        after_first = [list(app.catalog.prefs["customApps"]), records().get("bitesttwin", {}).get("ids"), tiles(), app.status]
        second = pick_row(*deb_row)
        third = pick_row()
        ok = (first == [["Bitest Note"], ["Bitest Note++"], deb_row, flat_row] and
              after_first == [["Bitest Twin"], [files["flat"].name], [["Bitest Twin", "Bitest Twin", "", False, str(files["flat"])]],
                              texts.ADDED.format("Bitest Twin")] and
              second == [["Bitest Note"], ["Bitest Note++"], deb_row] and third == [["Bitest Note"], ["Bitest Note++"]] and
              app.catalog.prefs["customApps"] == ["Bitest Twin", "Bitest Twin"] and
              records()["bitesttwinalso2"]["ids"] == [files["deb"].name] and app.status == texts.ADDED.format("Bitest Twin"))
        check(ok, SAME_NAME_TITLES[0] + ("" if ok else f"; {first}, {after_first}, {second}, {third}, {app.catalog.prefs['customApps']}, "
                                                       f"{records()}, {app.status!r}"))

        twins = [["Bitest Twin", own_keys["deb"], "", False, "/usr/bin/true --deb"],
                 ["Bitest Twin (Flatpak)", own_keys["flat"], "", False, "Flatpak, org.bitest.Twin"]]
        grids = [["GridCraft", own_keys["one"], "/usr/bin", False, "/usr/bin/true --grid"],
                 ["GridCraft", own_keys["two"], "~/same-names", False, "~/same-names/bitest --grid"]]
        rows = js("[...el('addedApps').children].map((row) => [row.dataset.key, row.querySelector('.option-name').textContent])")
        spoken = js("[...el('apps').children].map((one) => one.getAttribute('aria-label')).filter((one) => one.startsWith('GridCraft'))")
        ok = (sorted(tiles()) == twins and sorted(tiles("GridCraft")) == grids and
              rows == [["bitesttwin", "Bitest Twin (Flatpak)"], ["bitesttwinalso2", "Bitest Twin"]] and
              sorted(spoken) == ["GridCraft, /usr/bin", "GridCraft, ~/same-names"])
        check(ok, SAME_NAME_TITLES[1] + ("" if ok else f"; {tiles()}, {tiles('GridCraft')}, {rows}, {spoken}"))

        js("el('settingsBack').click(); true")
        shown("launcher", launcher)

        def hidden():
            return sorted(one[1] for one in tiles() if one[3])
        press_menu("Bitest Twin (Flatpak)", "Hide from Launcher")
        wait(lambda: app.catalog.prefs["hiddenApps"] != [])
        one_hidden = [app.catalog.prefs["hiddenApps"], hidden(), app.status]
        app.catalog.update(hiddenApps=["bitest twin", "Gone app"])
        app.render()
        all_hidden = hidden()
        js(f"send('showApp', {{key: {json.dumps(own_keys['deb'])}}}); true")
        wait(lambda: len(hidden()) == 1)
        one_back = [app.catalog.prefs["hiddenApps"], hidden(), app.status]
        app.show_app(own_keys["flat"])
        ok = (one_hidden == [[own_keys["flat"]], [own_keys["flat"]],
                             "Bitest Twin (Flatpak) is hidden from the Launcher. The eye beside Settings still shows it."] and
              all_hidden == sorted([own_keys["deb"], own_keys["flat"]]) and
              one_back == [[own_keys["flat"], "Gone app"], [own_keys["flat"]], "Bitest Twin is back in the Launcher."] and
              app.catalog.prefs["hiddenApps"] == ["Gone app"] and hidden() == [] and
              app.status == "Bitest Twin (Flatpak) is back in the Launcher.")
        check(ok, SAME_NAME_TITLES[2] + ("" if ok else f"; {one_hidden}, {all_hidden}, {one_back}, {app.catalog.prefs['hiddenApps']}, {app.status!r}"))

        app.catalog.update(hiddenApps=[], appOrder=["Bitest Twin", "Gone app", "FilmCraft"])
        app.render()
        by_name = js("model.apps.map((one) => one.key)")[:3]
        js("send('orderApps', {keys: [%s, ...[...el('apps').children].map((one) => one.dataset.name).filter((one) => one !== %s)]}); true" % (
            (json.dumps(own_keys["flat"]),) * 2))
        wait(lambda: app.catalog.prefs["appOrder"][:1] == [own_keys["flat"]])
        apart = app.catalog.prefs["appOrder"][:2]
        app.hide_app(own_keys["flat"])
        files["deb"].unlink()
        app.refresh()
        alone = [tiles(), js("model.apps[0].key"), app.app_title("Bitest Twin")]
        files["deb"].write_bytes(plain["deb"])
        app.refresh()
        again = [hidden(), js("model.apps.map((one) => one.key)")[:2]]
        ok = (by_name == [own_keys["deb"], own_keys["flat"], "FilmCraft"] and apart == [own_keys["flat"], own_keys["deb"]] and
              alone == [[["Bitest Twin", "Bitest Twin", "", True, str(files["flat"])]], "Bitest Twin", "Bitest Twin"] and
              again == [[own_keys["flat"]], [own_keys["flat"], own_keys["deb"]]])
        check(ok, SAME_NAME_TITLES[3] + ("" if ok else f"; {by_name}, {apart}, {alone}, {again}"))
        app.catalog.update(hiddenApps=[], appOrder=[])
        app.render()

        js("el('launcherSettings').click(); true")
        shown("settings", manage)
        pick_row("Bitest Note++")
        pick_row("Bitest Note")
        keys = [key for key, name in module.CUSTOM.items() if name.startswith("Bitest Note")]
        js("el('settingsBack').click(); true")
        shown("launcher", launcher)
        chosen = pick_icon("Bitest Note", arts["first"])
        one_icon = [icon_of("plain") == arts["first"].read_bytes(), files["plus"].read_bytes() == plain["plus"], app.status]
        in_new = texts.IN_NEW.format(app.pack.name)
        chosen = pick_icon("Bitest Note++", arts["second"]) and chosen
        both_icons = [icon_of("plain") == arts["first"].read_bytes(), icon_of("plus") == arts["second"].read_bytes()]
        js("el('launcherSettings').click(); true")
        shown("settings", manage)
        told = removed("bitestnote")
        left = [files["plus"].read_bytes() == plain["plus"], icon_of("plain") == arts["first"].read_bytes(), tiles("Bitest Note"),
                [row for row in js("model.settings.beyond.apps") if row["key"].startswith("bitestnote")], app.catalog.prefs["customApps"]]
        ok = (keys == ["bitestnote", "bitestnotealso2"] and chosen and one_icon == [True, True, texts.APPLIED.format("Bitest Note") + in_new] and
              both_icons == [True, True] and told == texts.REMOVED.format("Bitest Note++") and
              left == [True, True, [["Bitest Note", "Bitest Note", "", False, str(files["plain"])]],
                       [dict(key="bitestnotealso2", name="Bitest Note")], ["Bitest Twin", "Bitest Twin", "Bitest Note"]])
        check(ok, SAME_NAME_TITLES[4] + ("" if ok else f"; {keys}, {chosen}, {one_icon}, {both_icons}, {told!r}, {left}"))
        removed("bitestnotealso2")

        # As 1.39 to 1.41 left it: a name, and the icon chosen for it on every program of that name.
        app.catalog.update(customApps=["Bitest Twin"], addedApps=[], appliedPack=DEFAULT_ID, appliedArt=None)
        app.use_added()
        settled = records().get("bitesttwin", {})
        app.icons.apply(app.icons.review(app.catalog.entries, {"bitesttwin": arts["first"]}))
        taken = [icon_of(key) == arts["first"].read_bytes() for key in ("deb", "flat")]
        app.render()
        js("el('settingsBack').click(); true")
        shown("launcher", launcher)
        asked, packs_then = which("Cancel"), set(app.packs.all)
        press_menu("Bitest Twin", "Change icon now…")
        wait(lambda: asked["done"] and not pop.native, 20)
        wait(lambda: False, 1.2)
        ok = (settled.get("ask") is True and sorted(settled.get("ids", [])) == sorted([files["deb"].name, files["flat"].name]) and
              taken == [True, True] and asked.get("title") == texts.WHICH_TITLE.format("Bitest Twin") and asked.get("text") == texts.WHICH and
              asked.get("rows") == [deb_row, flat_row] and asked.get("spoken") == [", ".join(deb_row), ", ".join(flat_row)] and
              asked.get("checked") == [True, True] and asked.get("ready") == [True, False, True] and
              asked.get("buttons") == ["Cancel", texts.WHICH_YES] and asked.get("default") == texts.WHICH_YES and
              not asked["chooser"] and set(app.packs.all) == packs_then and records()["bitesttwin"] == settled)
        check(ok, SAME_NAME_TITLES[5] + ("" if ok else f"; {settled}, {taken}, {asked}, {records()}"))

        asked = which(texts.WHICH_YES, "Flatpak")
        chosen = pick_icon("Bitest Twin", arts["second"])
        at_once = app.status
        settle()
        answered = records()["bitesttwin"]
        again = pick_icon("Bitest Twin", arts["third"])
        ok = (asked.get("title") and chosen and at_once == texts.APPLIED.format("Bitest Twin") + texts.IN_NEW.format(app.pack.name) and
              files["flat"].read_bytes() == plain["flat"] and
              answered == dict(key="bitesttwin", name="Bitest Twin", ids=[files["deb"].name], commands=[["/usr/bin/true", "--deb"]],
                               others=[[f"{folder.resolve()}/flatpak", "run", "--command=x", "org.bitest.Twin"]]) and
              again and icon_of("deb") == arts["third"].read_bytes() and
              tiles() == [["Bitest Twin", "Bitest Twin", "", False, str(files["deb"])]])
        check(ok, SAME_NAME_TITLES[6] + ("" if ok else f"; {asked}, {chosen}, {at_once!r}, {answered}, {again}, {tiles()}"))

        # Notes had the icon of Note++, whose letters it has.
        app.catalog.update(customApps=["Bitest Note"], addedApps=[])
        app.use_added()
        app.icons.apply(app.icons.review(app.catalog.entries, {"bitestnote": arts["first"]}))
        wrong = icon_of("plain") == arts["first"].read_bytes()
        app.catalog.update(customApps=["Bitest Note++"], addedApps=[])
        app.use_added()
        app.reconcile_files("the checks")
        settle()
        ok = (wrong and files["plain"].read_bytes() == plain["plain"] and tiles("Bitest Note") == [
            ["Bitest Note++", "Bitest Note++", "", False, str(files["plus"])]] and
            app.status == "Bitest Note has its own icon back: BetterIcon had taken it for Bitest Note++.")
        check(ok, SAME_NAME_TITLES[7] + ("" if ok else f"; {wrong}, {tiles('Bitest Note')}, {app.status!r}"))

        old, new = folder / "old/Bitest Tool.AppImage", folder / "new/Bitest Tool.AppImage"
        for path in (old, new):
            path.parent.mkdir()
        old.write_text("#!/bin/sh\nexit 0\n")
        old.chmod(0o755)
        added, made = app.add_program(old), user / "bettericon-added-bitesttool.desktop"
        app.icons.apply(app.icons.review(app.catalog.entries, {"bitesttool": arts["second"]}))
        app.catalog.update(appliedPack=app.packs.save("Bitest tools", "Fixture", {"bitesttool": arts["second"]}))
        themed = Path(module.entry_icon(made.read_bytes())).read_bytes() == arts["second"].read_bytes()
        old.rename(new)
        back = app.add_program(new)
        told = app.status
        settle()
        info = module.Gio.DesktopAppInfo.new_from_filename(str(made))
        ok = (added is None and themed and back is None and told == texts.ADDED.format("Bitest Tool") and
              app.catalog.prefs["customApps"] == ["Bitest Note++", "Bitest Tool"] and info is not None and
              module.entry_program(info) == str(new.resolve()) and
              sorted(path.name for path in user.glob("bettericon-added-*.desktop")) == [made.name] and
              Path(module.entry_icon(made.read_bytes())).read_bytes() == arts["second"].read_bytes())
        check(ok, SAME_NAME_TITLES[8] + ("" if ok else f"; {added!r}, {themed}, {back!r}, {told!r}, {app.catalog.prefs['customApps']}, "
                                                       f"{made.is_file() and made.read_text()!r}"))

        # As after the settings were lost: BetterIcon's entry is there, and its app is not added. Another program of that name
        # is added first, and then the entry's.
        app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "bitesttool"))
        files["tool"].write_bytes(plain["tool"])
        entry_bytes = made.read_bytes()
        app.catalog.update(customApps=[], addedApps=[], appliedPack=DEFAULT_ID, appliedArt=None)
        app.use_added()
        tools = {one.name + " " + one.command[-1]: one for one in module.other_apps(user, []) if one.name == "Bitest Tool"}
        app.add_app(tools["Bitest Tool --tool"])
        app.add_app(next(one for key, one in tools.items() if not key.endswith("--tool")))
        two_tools = {key: one["ids"] for key, one in records().items()}
        js("el('launcherSettings').click(); true")
        shown("settings", manage)
        asked = answers_of(texts.REMOVE_YES)
        js("[...el('addedApps').children].find((row) => row.dataset.key === 'bitesttool').querySelector('button').click(); true")
        wait(lambda: bool(asked) and not pop.native and not app.catalog_busy and "bitesttool" not in module.CUSTOM, 40)
        after = [asked.get("text") == texts.REMOVE_QUESTION.format(asked.get("name")), made.read_bytes() == entry_bytes, app.status]
        further = folder / "further/Bitest Tool.AppImage"
        further.parent.mkdir()
        shutil.copy(new, further)
        taken = app.add_program(further)
        ok = (two_tools == {"bitesttool": [files["tool"].name], "bitesttoolalso2": [made.name]} and
              after == [True, True, texts.REMOVED.format(asked.get("name"))] and
              taken == texts.ENTRY_TAKEN.format("Bitest Tool", module.short_path(made)) and made.read_bytes() == entry_bytes and
              app.catalog.prefs["customApps"] == ["Bitest Tool"])
        check(ok, SAME_NAME_TITLES[9] + ("" if ok else f"; {two_tools}, {asked}, {after}, {taken!r}, {app.catalog.prefs['customApps']}"))

        app.catalog.update(customApps=[], addedApps=[])
        app.use_added()
        app.declined.clear()
        offers = app.packs.save("Bitest offers", "Fixture", {"bitesttwin": arts["first"], "bitestnote": arts["second"]})
        questions = []
        with patch.object(BetterIcon, "ask", lambda self, *args: questions.append(args) or 0):
            added = app.offer_added(app.packs.all[offers])
            nothing = app.offer_added(app.packs.all[offers])
        ok = (added and not nothing and [args[1] for args in questions] == [texts.OFFER_ONE.format("Bitest offers", "Bitest Twin")] and
              app.catalog.prefs["customApps"] == ["Bitest Twin"] and records()["bitesttwin"].get("ask") is True and
              sorted(records()["bitesttwin"]["ids"]) == sorted([files["deb"].name, files["flat"].name]))
        check(ok, SAME_NAME_TITLES[10] + ("" if ok else f"; {added}, {nothing}, {questions}, {app.catalog.prefs['customApps']}, {records()}"))

        def offered():
            return [one for one in module.other_apps(user, []) if one.name == "Bitest Late"]
        app.catalog.update(customApps=[], addedApps=[])
        files["late"].write_bytes(plain["late"])
        app.use_added()
        added = app.add_app(offered()[0])
        icons = {"bitestlate": arts["first"]}
        app.icons.apply(app.icons.review(app.catalog.entries, icons))
        key = app.packs.save("Bitest late", "Fixture", icons)
        app.catalog.update(selected=key, appliedPack=key, appliedArt={"bitestlate": str(app.packs.all[key].icons["bitestlate"])})
        settle()
        steps = [icon_of("late") == arts["first"].read_bytes()]
        for change in (lambda: files["beside"].write_bytes(plain["beside"]), files["late"].unlink):
            change()
            # The second check comes after what the first one found out was saved.
            for _ in range(2):
                app.reconcile_files("the checks")
                settle()
            steps.append([files["beside"].read_bytes() == plain["beside"], [one.ids for one in offered()], records()["bitestlate"]["ids"]])
        ok = steps == [True, *[[True, [[files["beside"].name]], [files["late"].name]]] * 2]
        check(ok, SAME_NAME_TITLES[11] + ("" if ok else f"; {added!r}, {steps}, {records()}"))

        # The place it takes counts already, so there is room for it where there is none for a further app.
        with patch.object(desktop, "MORE_CUSTOM", 1):
            steps = [app.add_app(offered()[0])]
        steps += [app.status, js("model.settings.beyond.apps"), tiles("Bitest Late"), records()["bitestlate"]["ids"]]
        settle()
        steps += [icon_of("beside") == arts["first"].read_bytes(), app.status]
        files["late"].write_bytes(plain["late"])
        app.refresh()
        asked = which("Cancel")
        steps += [app.ask_which("bitestlate"), asked.get("title"), asked.get("rows")]
        # No check has seen the new entry yet.
        app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "bitestlate"))
        app.catalog.update(addedApps=[dict(key="bitestlate", name="Bitest Late", ids=[files["late"].name], commands=[["/usr/bin/true", "--late"]],
                                           others=[["/usr/bin/true", "--beside"]])])
        app.use_added()
        files["late"].unlink()
        files["moved"].write_bytes(plain["moved"])
        app.add_app(offered()[0])
        steps.append({key: one["ids"] for key, one in records().items()})
        # A program that is another app already takes no place.
        files["moved"].unlink()
        steps.append(app.add_app(next(one for one in module._offered(user, []) if one.added == "bitestlatealso2")))
        want = [None, texts.ADDED.format("Bitest Late"), [dict(key="bitestlate", name="Bitest Late")],
                [["Bitest Late", "Bitest Late", "", False, str(files["beside"])]], [files["beside"].name, files["late"].name],
                True, "Bitest Late is new. BetterIcon gave it your pack’s icon.",
                False, texts.WHICH_TITLE.format("Bitest Late"), [["Bitest Late", "/usr/bin/true --beside"], ["Bitest Late", "/usr/bin/true --late"]],
                {"bitestlate": [files["moved"].name, files["late"].name], "bitestlatealso2": [files["beside"].name]},
                texts.ALREADY_ADDED.format("Bitest Late (/usr/bin/true --beside)")]
        check(steps == want, SAME_NAME_TITLES[12] + ("" if steps == want else f"; {steps}"))
    finally:
        for dialog in shown_dialogs(Gtk.Dialog):
            dialog.response(Gtk.ResponseType.CANCEL)
        wait(lambda: not pop.native and not app.catalog_busy, 40)
        app.catalog.discover()
        for craft in ("GridCraft", *module.CUSTOM):
            try:
                app.icons.apply(app.icons.review(app.catalog.entries, {}, True, craft))
            except (OSError, ValueError):
                pass
        for file in [*files.values(), *user.glob("bettericon-added-*.desktop")]:
            file.unlink(missing_ok=True)
        app.catalog.update(beyondArtCraft=False, customApps=[], addedApps=[], **before, **own_lists)
        app.declined.clear()
        app.use_added()
        for made in set(app.packs.all) - packs_before:
            if app.packs.all[made].personal:
                app.packs.remove(app.packs.all[made])
        app.status = status
        app.refresh()
        pop.hide()
        wait(lambda: not pop.win.get_visible())
        settle()
        shutil.rmtree(folder, ignore_errors=True)


OTHERS_APP_TITLES = (
    "an import of a pack whose only art is for an app that is not added leaves the chosen app pack and file type pack as they are, "
    "also at the next start, and the status line says what the pack has and what to do or why there is nothing to do",
    "chosen, such a pack says the same in its empty preview's place and counts the app, and Apply icons is there while it can "
    "offer to add it: Not now leads to Settings, and once the app is added the pack draws it, whatever becomes of the review, and the "
    "status line says that it was added when that is cancelled",
    "with icons beyond ArtCraft off, with 64 apps added, with no such app on this computer and where programs of several names have "
    "the letters, the pack says so and Apply icons is off, and the pack stays chosen when its app is removed",
    "a pack with art only for the files of such an app can be chosen for files, Apply file icons offers to add the app, and says "
    "why it changes nothing after Not now",
    "where an app that was just added leaves nothing to review, as it opens no file type here or has a link for its menu entry, the "
    "status line says that it was added and that nothing changes",
    "a pack that is imported a second time stays the only one, is chosen again when it has something for the apps here, and the "
    "status line says so",
    "an import names the images it did not use behind its own words",
    "an export names lost art of an app that is not added, by the app's name on this computer")


@group(*OTHERS_APP_TITLES)
def others_in_app(app, js, settle):
    """Packs with art for apps that are not added, in the window. With fixture entries of its own. The window is closed when
    this starts, and closed again when it ends."""
    pop, texts = app.popup, desktop.BT
    user, folder = Path(os.environ["XDG_DATA_HOME"]) / "applications", home / "others-app"
    folder.mkdir()
    before = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected", "appliedPack", "appliedArt", "restored")}
    packs_before, status = set(app.packs.all), app.status
    fixtures = {name: user / f"bitest-others-{number}.desktop"
                for number, name in enumerate(("Bitest Krita", "Bitest Pad", "Bitest Pad++", "Bitest Draw"))}
    a, b, c = (png_square(64, color) for color in (0x3060c0ff, 0xc06030ff, 0x60c030ff))

    def run(source):
        """Import a ZIP by the page's menu and GTK's file chooser. Returns the status and the packs that are new."""
        there, seen = set(app.packs.all), use_chooser(source)
        js(menu_item("Import…", "From ZIP…"))
        wait(lambda: seen["done"] and not pop.native and not app.catalog_busy and js("!working"), 30)
        return js("el('status').textContent"), [app.packs.all[key] for key in set(app.packs.all) - there]

    def choice():
        """The chosen packs: in the window, as saved, and as the next start takes them."""
        app.migrate_pack_selections()
        saved = Catalog().prefs
        return [js("[model.pack.id, model.filePack.id]"), [saved["selected"], saved["fileSelected"]]]

    def choose(key, group):
        app.render()
        js(pick(key, group))
        wait(lambda: app.catalog_busy, 2)
        wait(lambda: not app.catalog_busy and js("!working"), 30)

    def shown():
        """What Manage Icons shows of the chosen app pack: its note, whether the grid and Apply icons are there, its tiles
        and its count line."""
        return js("[el('previewNote').hidden ? '' : el('previewNote').textContent, !el('preview').hidden, !el('apply').disabled, "
                  "[...el('preview').children].map((tile) => tile.lastElementChild.textContent), el('detail').textContent]")

    def turn(on, added=()):
        """The switch and the added apps, as Settings saves them."""
        app.catalog.update(beyondArtCraft=on, customApps=list(added), addedApps=[])
        app.use_added()
        app.render()
    try:
        for name, file in fixtures.items():
            file.write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true --{file.stem}\nIcon=applications-graphics\n")
        plain = fixtures["Bitest Krita"].read_bytes()
        kept = [app.packs.save("Kept apps", "", {"PhotoCraft": a}), app.packs.save("Kept files", "", {".pcraft": b})]
        app.catalog.update(selected=kept[0], fileSelected=kept[1], appliedPack=DEFAULT_ID, appliedArt=None)
        turn(False)
        pop.open("manage")
        wait(lambda: pop.win.get_visible() and js("document.body.dataset.page") == "manage" and js("model.pack.id") == kept[0], 15)
        solo = zipped(folder / "Solo.zip", {"Beyond/Bitest Krita.png": a})
        absent = zipped(folder / "Absent.zip", {"Beyond/Bitest Nowhere.png": a, "FileTypes/Bitest Nowhere-files.png": b, "Beyond/Bitest Away.png": c})
        both = zipped(folder / "Both.zip", {"Beyond/Bitest Krita.png": b, "FileTypes/Bitest Draw-files.png": c})
        seen, made = [], {}
        for on in (False, True):
            turn(on)
            for name, source in (("solo", solo), ("absent", absent), ("both", both)):
                told, new = run(source)
                listed = js(f"model.packs.filter((pack) => pack.id === {json.dumps(new[0].id)}).map((pack) => [pack.canApps, pack.canFiles])")
                seen.append([told, choice() == [kept, kept], listed])
                for pack in new:
                    if on:
                        made[name] = pack.id
                    else:
                        app.packs.remove(pack)
        nowhere = "Saved Absent. It has artwork for bitestaway and bitestnowhere. None of these apps is on this computer."
        krita = "It has an icon for Bitest Krita, which isn't one of your apps yet. Choose the pack and Apply icons to add it."
        # Of the pack with both, Apply icons adds the app it has an icon for.
        want = [["Saved Solo. It has an icon for Bitest Krita. Turn on icons beyond ArtCraft in Settings to use it.", True, [[True, False]]],
                [nowhere, True, [[True, True]]],
                ["Saved Both. It has artwork for Bitest Draw and Bitest Krita. Turn on icons beyond ArtCraft in Settings to use them.",
                 True, [[True, True]]],
                ["Saved Solo. " + krita, True, [[True, False]]], [nowhere, True, [[True, True]]], ["Saved Both. " + krita, True, [[True, True]]]]
        check(seen == want, OTHERS_APP_TITLES[0] + ("" if seen == want else f"; {seen}"))

        choose(made["solo"], "apps")
        steps = [shown()]
        declined = answers(texts.OFFER_NO)
        js("el('apply').click(); true")
        wait(lambda: len(declined) == 1 and not pop.native and not app.reviewing, 20)
        steps += [shown(), app.status]
        app.declined.clear()
        app.render()
        added = answers(texts.OFFER_YES_ONE, "Cancel")
        js("el('apply').click(); true")
        wait(lambda: len(added) == 2 and not pop.native and not app.reviewing, 20)
        steps += [shown(), app.catalog.prefs["customApps"], fixtures["Bitest Krita"].read_bytes() == plain, app.status]
        mine = js("model.settings.apps")
        note = "This pack has an icon for Bitest Krita, which isn't one of your apps"
        lead = note + ". Add it in Settings, under Beyond ArtCraft."
        # The note stands in the preview's place, and the line under the list has nothing to count then.
        ok = (steps == [[note + " yet. Choose Apply icons to add it.", False, True, [], ""], [lead, False, False, [], ""], lead,
                        ["", True, True, ["Bitest Krita"], f"An icon for 1 of your {mine} apps"], ["Bitest Krita"], True,
                        "Added Bitest Krita. No icons changed."] and
              [one["text"] for one in declined] == [texts.OFFER_ONE.format("Solo", "Bitest Krita")] and
              [one["title"] for one in added] == [texts.OFFER_TITLE, "Apply Solo?"] and added[1]["apps"] == ["Bitest Krita"])
        check(ok, OTHERS_APP_TITLES[1] + ("" if ok else f"; {steps}, {declined}, {added}"))

        turn(True)
        back = [shown()[:3], choice()[1][0] == made["solo"]]
        turn(False)
        states = [shown()[:3]]
        turn(True, [f"More {number}" for number in range(64)])
        states.append(shown()[:3])
        turn(True)
        choose(made["absent"], "apps")
        states.append(shown()[:3])
        letters = app.packs.save("Letters", "", {"bitestpad": a, "bitestkrita": b})
        app.declined.add("bitestkrita")
        choose(letters, "apps")
        states.append(shown()[:3])
        app.declined.clear()
        app.render()
        states.append(shown()[:3])
        holds = "This pack has an icon for Bitest Krita"
        ok = (back == [[holds + ", which isn't one of your apps yet. Choose Apply icons to add it.", False, True], True] and
              states == [[holds + ". Turn on icons beyond ArtCraft in Settings to use it.", False, False],
                         [holds + ". BetterIcon keeps up to 64 added apps. Remove one first.", False, False],
                         ["This pack has icons for bitestaway and bitestnowhere. None of these apps is on this computer.", False, False],
                         ["This pack has icons for Bitest Krita and Bitest Pad or Bitest Pad++, which aren't among your apps. Add them in "
                          "Settings, under Beyond ArtCraft.", False, False],
                         [holds + ", which isn't one of your apps yet. Choose Apply icons to add it.", False, True]])
        check(ok, OTHERS_APP_TITLES[2] + ("" if ok else f"; {back}, {states}"))

        told, new = run(zipped(folder / "Files.zip", {"FileTypes/Bitest Krita-files.png": b}))
        unmoved = choice()[1] == [letters, kept[1]]
        choose(new[0].id, "files")
        offered = js("[el('fileDetail').textContent, !el('applyFiles').disabled, el('filePreview').hidden]")
        asked = answers(texts.OFFER_NO)
        js("el('applyFiles').click(); true")
        wait(lambda: len(asked) == 1 and not pop.native, 20)
        has = "artwork for the files of Bitest Krita, which isn't one of your apps"
        ok = (told == f"Saved Files. It has {has} yet. Choose the pack and Apply file icons to add it." and unmoved and
              offered == ["Icons for files of 1 other app", True, True] and
              [one["text"] for one in asked] == [texts.OFFER_FILES_ONE.format("Files", "Bitest Krita")] and
              app.status == f"This pack has {has}. Add it in Settings, under Beyond ArtCraft." and js("el('status').textContent") == app.status and
              app.catalog.prefs["fileSelected"] == new[0].id)
        check(ok, OTHERS_APP_TITLES[3] + ("" if ok else f"; {told!r}, {unmoved}, {offered}, {asked}, {app.status!r}"))

        entry, linked, seen = fixtures["Bitest Krita"], folder / "linked.desktop", []
        app.catalog.update(selected=made["solo"])
        for button in ("applyFiles", "apply"):
            turn(True)
            app.declined.clear()
            app.render()
            asked, reviews = answers(texts.OFFER_YES_ONE), []
            with patch.object(BetterIcon, "confirm", lambda *args, **more: reviews.append(args[1]) or False):
                js(f"el('{button}').click(); true")
                wait(lambda: len(asked) == 1 and not pop.native and not app.reviewing, 20)
            seen.append([[one["title"] for one in asked], reviews, app.catalog.prefs["customApps"], js("el('status').textContent")])
            if button == "applyFiles":
                entry.rename(linked)
                entry.symlink_to(linked)
        entry.unlink()
        linked.rename(entry)
        want = [[[texts.OFFER_TITLE], [], ["Bitest Krita"], "Added Bitest Krita. " + rest] for rest in (
            "No icons changed. Your apps open none of this pack’s file types by default.", "No icons changed.")]
        check(seen == want, OTHERS_APP_TITLES[4] + ("" if seen == want else f"; {seen}"))
        turn(True)
        app.declined.clear()

        ordinary = zipped(folder / "Ordinary.zip", {"PhotoCraft.png": c, "Beyond/Bitest Krita.png": a})
        rounds = [run(ordinary)]
        app.catalog.update(selected=kept[0], fileSelected=kept[1])
        rounds.append(run(ordinary))
        chosen = app.catalog.prefs["selected"], app.catalog.prefs["fileSelected"]
        app.catalog.update(selected=kept[0])
        rounds.append(run(solo))
        same = "“{}” is already one of your packs, with the same artwork, so it was not added again."
        want = ["Icon pack imported.", same.format("Ordinary"), same.format("Solo") + " " + krita]
        ok = ([told for told, _ in rounds] == want and [len(new) for _, new in rounds] == [1, 0, 0] and
              chosen == (rounds[0][1][0].id, kept[1]) and choice() == [kept, kept] and made["solo"] in app.packs.all)
        check(ok, OTHERS_APP_TITLES[5] + ("" if ok else f"; {[(told, len(new)) for told, new in rounds]}, {chosen}, {choice()}"))

        told = [run(zipped(folder / f"{name}.zip", {**members, "Blender.png": a, "Holiday.png": b, "Krita.png": c}))[0]
                for name, members in (("Known", {"FilmCraft.png": a}), ("Unknown", {"Beyond/Bitest Krita.png": c}))]
        unused = " Not used: Blender.png, Holiday.png and 1 more. Icons for other apps go in a folder named Beyond."
        want = ["Icon pack imported." + unused, "Saved Unknown. " + krita + unused]
        check(told == want, OTHERS_APP_TITLES[6] + ("" if told == want else f"; {told}"))

        said = []
        for members in ({"bitestkrita": c, "bitestaway": a}, {"bitestkrita": c, "PhotoCraft": b}):
            key = app.packs.save("Lost", "", members, unlisted={"bitestkrita": png_square(64, 0x111213ff)})
            pack = app.packs.all[key]
            for image in (pack.others()["bitestkrita"], pack.others(True)["bitestkrita"], *pack.icons.values()):
                image.unlink()
            app.packs.reload()
            app.catalog.update(selected=key)
            app.render()
            target = folder / "Lost.zip"
            target.unlink(missing_ok=True)
            seen = use_chooser(target)
            js("send('export', {group: 'apps'}); true")
            wait(lambda: seen["done"] and not pop.native, 20)
            said.append([app.status, sorted(zipfile.ZipFile(target).namelist())])
            app.packs.remove(app.packs.all[key])
        gone = " The saved artwork is missing or damaged."
        want = [["Exported Lost.zip. Left out: Bitest Krita, Bitest Krita files." + gone, ["Beyond/bitestaway.png", "bettericon-pack.json"]],
                ["Exported Lost.zip. Left out: PhotoCraft, Bitest Krita, Bitest Krita files." + gone, ["bettericon-pack.json"]]]
        check(said == want, OTHERS_APP_TITLES[7] + ("" if said == want else f"; {said}"))
    finally:
        for dialog in shown_dialogs(Gtk.Dialog):
            dialog.response(Gtk.ResponseType.CANCEL)
        wait(lambda: not pop.native and not app.catalog_busy, 40)
        for file in fixtures.values():
            file.unlink(missing_ok=True)
        app.catalog.update(beyondArtCraft=False, customApps=[], addedApps=[], **before)
        app.declined.clear()
        app.use_added()
        for key in set(app.packs.all) - packs_before:
            if app.packs.all[key].personal:
                app.packs.remove(app.packs.all[key])
        app.status = status
        app.refresh()
        pop.hide()
        wait(lambda: not pop.win.get_visible())
        settle()
        shutil.rmtree(folder, ignore_errors=True)


OFFERS_TITLES = (
    "Apply icons lists the apps a pack has icons for that are not added, each by the name it has here with a check box that is checked, "
    "and its button counts the checked ones: with none checked there is nothing to add",
    "the apps that stay checked are added, also when the review after it is cancelled, which the list says beforehand and the status line "
    "afterwards, and the pack draws them. The unchecked ones are not offered again",
    "Not now adds none of them and is remembered for all, and Apply file icons lists the apps whose files the pack has art for, in "
    "words of its own",
    "with room for fewer apps than the pack has icons for, the list says for how many, has as many checked, and lets another be "
    "checked once one is unchecked")


@group(*OFFERS_TITLES)
def offers_in_app(app, js, settle):
    """What Apply offers when a pack has art for several apps that are not added: the list with its check boxes. With fixture
    entries of its own. The window is closed when this starts, and closed again when it ends."""
    pop, texts, user = app.popup, desktop.BT, Path(os.environ["XDG_DATA_HOME"]) / "applications"
    before = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected", "appliedPack", "appliedArt", "restored")}
    packs_before, status = set(app.packs.all), app.status
    names = [f"Bitest Offer {number}" for number in range(1, 8)]
    keys = [f"bitestoffer{number}" for number in range(1, 8)]
    fixtures = {name: user / f"bitest-offer-{number}.desktop" for number, name in enumerate(names)}
    seen, asking = [], []

    def boxes(widget):
        if isinstance(widget, Gtk.CheckButton):
            return [widget]
        return [box for child in widget.get_children() for box in boxes(child)] if isinstance(widget, Gtk.Container) else []

    def look(dialog):
        """What a question shows: its words, its rows with whether each is checked and can be, and its buttons."""
        buttons = {response: dialog.get_widget_for_response(response) for response in (Gtk.ResponseType.CANCEL, Gtk.ResponseType.OK)}
        default = dialog.get_default_widget()
        return dict(title=dialog.get_property("text"), text=dialog.get_property("secondary-text"),
                    rows=[(box.get_accessible().get_name(), box.get_active(), box.get_sensitive()) for box in boxes(dialog.get_message_area())],
                    buttons=[button.get_label() for button in buttons.values()], ready=buttons[Gtk.ResponseType.OK].get_sensitive(),
                    default=default.get_label() if default else None)

    def answer(*steps):
        """Give the questions that come to these functions, one each, in their turn, until the next call. Each presses the answer
        it returns. A further question, which would stop the run, is cancelled."""
        left, last = list(steps), [None]
        seen.clear()
        asking[:] = [left]

        def step():
            found = [dialog for dialog in shown_dialogs(Gtk.MessageDialog) if dialog is not last[0]]
            if found and asking[0] is left:
                last[0] = found[0]
                seen.append([look(found[0])])
                press(found[0], left.pop(0)(found[0]) if left else Gtk.ResponseType.CANCEL)
            return asking[0] is left
        GLib.timeout_add(40, step)

    def cancel(dialog):
        return Gtk.ResponseType.CANCEL

    def turn(*places):
        """Press these check boxes, note what the list shows after each, and accept."""
        def step(dialog):
            for place in places:
                boxes(dialog.get_message_area())[place].clicked()
                seen[-1].append(look(dialog))
            return Gtk.ResponseType.OK
        return step

    def apply(button="apply"):
        js(f"el('{button}').click(); true")
        wait(lambda: app.reviewing or pop.native, 5)
        wait(lambda: not pop.native and not app.reviewing and not app.catalog_busy, 20)
        wait(lambda: False, .3)

    def chosen(key, apps=(), files=False):
        """Choose a pack, with only these apps added."""
        app.catalog.update(beyondArtCraft=True, customApps=list(apps), addedApps=[], **{"fileSelected" if files else "selected": key})
        app.use_added()
        app.declined.clear()
        app.render()
        return wait(lambda: js(f"model.{'filePack' if files else 'pack'}.id") == key and js("!working"))
    review = "Apply Many apps?"
    try:
        for name, file in fixtures.items():
            file.write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true --{file.stem}\nIcon=applications-graphics\n")
        art = png_square(64, 0x3060c0ff)
        many = app.packs.save("Many apps", "Somebody", {"PhotoCraft": art, **dict.fromkeys(keys, art)}, unlisted=dict.fromkeys(keys[:2], art))
        app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None)
        chosen(many)
        pop.open("manage")
        wait(lambda: pop.win.get_visible() and js("document.body.dataset.page") == "manage", 15)

        def none_left(dialog):
            for box in boxes(dialog.get_message_area()):
                box.clicked()
            seen[-1].append(look(dialog))
            boxes(dialog.get_message_area())[2].clicked()
            seen[-1].append(look(dialog))
            return Gtk.ResponseType.CANCEL
        answer(none_left, cancel)
        apply()
        whole, nothing, single = seen[0]
        text = texts.OFFER_MANY.format("Many apps", "")
        ok = (whole == dict(title=texts.OFFER_TITLE, text=text, rows=[(name, True, True) for name in names], buttons=["Not now", "Add 7 apps"],
                            ready=True, default="Add 7 apps") and
              nothing == dict(whole, rows=[(name, False, True) for name in names], buttons=["Not now", "Add 0 apps"], ready=False, default="Add 0 apps") and
              single == dict(whole, rows=[(name, name == names[2], True) for name in names], buttons=["Not now", "Add 1 app"], default="Add 1 app") and
              "They stay added if you cancel the icon changes." in text)
        check(ok, OFFERS_TITLES[0] + ("" if ok else f"; {seen}"))

        chosen(many)
        answer(turn(1, 3), cancel)
        apply()
        kept = [name for name in names if name not in (names[1], names[3])]
        drawn = js("model.preview.map((one) => one.name)")
        first = [[one[0]["title"] for one in seen], seen[0][-1]["buttons"][1], app.catalog.prefs["customApps"], sorted(app.declined), drawn,
                 all(b"/applied/" not in file.read_bytes() for file in fixtures.values()), app.status]
        app.status = ""
        answer(cancel)
        apply()
        # A review that is cancelled with nothing added says nothing.
        ok = (first == [[texts.OFFER_TITLE, review], "Add 5 apps", kept, [keys[1], keys[3]], ["PhotoCraft", *kept], True,
                        "Added 5 apps. No icons changed."] and [one[0]["title"] for one in seen] == [review] and app.status == "")
        check(ok, OFFERS_TITLES[1] + ("" if ok else f"; {first}, {seen}"))

        chosen(many)
        answer(cancel, cancel)
        apply()
        apps = [[one[0]["title"] for one in seen], app.catalog.prefs["customApps"], sorted(app.declined)]
        chosen(many, files=True)
        answer(turn(1), cancel)
        apply("applyFiles")
        ok = (apps == [[texts.OFFER_TITLE, review], [], keys] and seen[0][0]["text"] == texts.OFFER_FILES_MANY.format("Many apps", "") and
              [row[0] for row in seen[0][0]["rows"]] == names[:2] and seen[0][0]["buttons"] == ["Not now", "Add 2 apps"] and
              seen[0][1]["buttons"] == ["Not now", "Add 1 app"] and app.catalog.prefs["customApps"] == names[:1])
        check(ok, OFFERS_TITLES[2] + ("" if ok else f"; {apps}, {seen}, {app.catalog.prefs['customApps']}"))

        chosen(many, [f"More {number}" for number in range(61)])
        answer(turn(0, 6), cancel)
        apply()
        full = app.offered(app.others_here(app.pack.others()))
        limited, without, other = (*seen[0], None, None)[:3]
        ok = (other is not None and
              limited["text"] == texts.OFFER_MANY.format("Many apps", " BetterIcon keeps up to 64 added apps, so there is room for 3 of these 7.") and
              limited["rows"] == [(name, place < 3, place < 3) for place, name in enumerate(names)] and limited["buttons"][1] == "Add 3 apps" and
              without["rows"] == [(name, place in (1, 2), True) for place, name in enumerate(names)] and without["buttons"][1] == "Add 2 apps" and
              other["rows"] == [(name, place in (1, 2, 6), place in (1, 2, 6)) for place, name in enumerate(names)] and
              app.catalog.prefs["customApps"][61:] == [names[1], names[2], names[6]] and full == [])
        check(ok, OFFERS_TITLES[3] + ("" if ok else f"; {seen}, {app.catalog.prefs['customApps'][61:]}, {full}"))
    finally:
        asking[:] = [None]
        for dialog in shown_dialogs(Gtk.Dialog):
            dialog.response(Gtk.ResponseType.CANCEL)
        wait(lambda: not pop.native and not app.catalog_busy, 40)
        for file in fixtures.values():
            file.unlink(missing_ok=True)
        app.catalog.update(beyondArtCraft=False, customApps=[], addedApps=[], **before)
        app.declined.clear()
        app.use_added()
        for key in set(app.packs.all) - packs_before:
            if app.packs.all[key].personal:
                app.packs.remove(app.packs.all[key])
        app.status = status
        app.refresh()
        pop.hide()
        wait(lambda: not pop.win.get_visible())
        settle()


REVIEWED_TITLES = (
    "the window before Apply names the apps that get the pack's icons and counts them: an app with a menu entry and a copy of it once, two "
    "programs of one name by what each starts, and every path shows when the pointer rests on an app. Return applies, and both buttons say "
    "what they do",
    "the apps that stay as they are stand behind them, under the reason, which a screen reader says too. Where of an app's menu entry and "
    "its copy one changes and one stays, the paths tell them apart. Once the icons are applied the status line says how many apps have "
    "the pack's, and which were left as they are and why",
    "the window before Restore does the same, for one app, which it names, and for all, with an entry that is away among those that stay. "
    "The status line then says which apps have their own icons back, and which were left",
    "where nothing would change no question comes. The status line says that the apps have the pack's icons, and the pack is in use then, or "
    "that no icons changed: with the apps that stay as they are and why, or that the pack has no icon for them, or that the one app has its "
    "own icon already",
    "an entry that is left over from an app that is gone has its own icon back with the others, and nobody counts or names it. Where nothing "
    "else is to be put back no question comes, and the original icons are in use then",
    "where another app comes each time while the question is open, no icon changes and the status line says what to choose again by the name "
    "it has in the window, before Apply and before Restore of one app",
    "where an entry changes while the icons are written it stays as it is, and the question comes again for what is left",
    "the window counts all the apps the pack covers, also those that have its icon already, as the line under the list does",
    "a developer build is one of these apps only where it gets the icon")


@group(*REVIEWED_TITLES)
def review_names(app, js, settle):
    """What the reviews of app icons say of the apps, in the window. With fixture entries of its own. The window is closed when this
    starts, and closed again when it ends."""
    import catalog as module
    from catalog import entry_icon, short_path
    pop, user, shelf, drive = app.popup, Path(os.environ["XDG_DATA_HOME"]) / "applications", home / "shelf", home / "drive"
    before = {name: app.catalog.prefs.get(name) for name in ("selected", "appliedPack", "appliedArt", "restored", "folders")}
    packs_before, status, away = set(app.packs.all), app.status, home / "drive away"
    art = {craft: png_square(64, 0x305070ff + number * 0x10200800)
           for number, craft in enumerate(("GridCraft", "SoundCraft", "WordCraft", "DeckCraft", "CADCraft"))}
    files, buttons = {}, []

    def asked(button, start):
        """Set off a review and answer it. Returns its title, its text, its apps, and the status line afterwards."""
        seen = answer_question(button)
        js(start)
        wait(lambda: bool(seen) and not pop.native and not app.reviewing and not app.catalog_busy, 20)
        settle()
        buttons.append([seen.get("buttons"), seen.get("default")])
        return [seen.get(part) for part in ("title", "text", "rows")] + [app.status]

    def row(name, *keys, why="", where=""):
        paths = [short_path(files[key]) for key in keys]
        return (why and f"Left as they are ({why}):", name, where, "\n".join(dict.fromkeys(filter(None, (where, *paths)))),
                ", ".join(filter(None, (name, where, why))))
    try:
        for key, folder, name, option in (("grid", user, "GridCraft", "grid"), ("copy", shelf, "GridCraft", "grid"), ("one", user, "SoundCraft", "one"),
                                          ("two", shelf, "SoundCraft", "two"), ("word", drive, "WordCraft", "word"), ("deck", user, "DeckCraft", "deck"),
                                          ("beside", shelf, "DeckCraft", "deck"), ("cad", user, "CADCraft", "cad")):
            folder.mkdir(exist_ok=True)
            files[key] = folder / f"bitest-names-{key}.desktop"
            files[key].write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true --{option}\nIcon=applications-graphics\n")
        plain = {key: file.read_bytes() for key, file in files.items()}
        named, single, applied_already = (app.packs.save(name, "Fixture", {craft: art[craft] for craft in crafts})
                                          for name, crafts in (("Shelf", art), ("Deck", ["DeckCraft"]), ("Grids", ["GridCraft"])))
        elsewhere = app.packs.save("Elsewhere", "Fixture", {"FigCraft": png_square(64, 0x20a040ff)})
        app.catalog.update(selected=named, appliedPack=DEFAULT_ID, appliedArt=None, restored=[], folders=[str(shelf), str(drive)])
        app.refresh()
        settle()
        # The user gives DeckCraft's menu entry an icon by hand after BetterIcon did, and the pack loses CADCraft's.
        app.icons.apply([item for item in app.icons.review(app.catalog.entries, {"DeckCraft": app.packs.all[named].icons["DeckCraft"]})
                         if item[0] == files["deck"]])
        themed = files["deck"].read_bytes()
        files["deck"].write_bytes(themed.replace(entry_icon(themed).encode(), b"accessories-text-editor"))
        app.packs.all[named].icons["CADCraft"].unlink()
        app.packs.reload()
        app.refresh()
        settle()
        pop.open("manage")
        wait(lambda: pop.win.get_visible() and js("document.body.dataset.page") == "manage" and js("model.pack.id") == named, 15)
        changed, lost, missing = "changed outside BetterIcon", "the pack’s artwork can’t be used", "can’t be found right now"
        applied = asked("Apply", "el('apply').click(); true")
        rows, deck, beside = applied[2] or [], short_path(files["deck"]), short_path(files["beside"])
        sounds = [row("SoundCraft", key, where="/usr/bin/true --" + key) for key in ("one", "two")]
        ok = applied[:2] == ["Apply Shelf?", "5 of your apps get its icons. You can put the original ones back at any time."] and rows[1:5] == [
            row("GridCraft", "grid", "copy"), *sounds, row("WordCraft", "word")] and buttons == [[
            {"Cancel": "Close without changing any icons.", "Apply": "Change these icons now. BetterIcon keeps the original ones."}, "Apply"]]
        check(ok, REVIEWED_TITLES[0] + ("" if ok else f"; {applied}, {buttons}"))
        ok = (rows[:1] + rows[5:] == [row("DeckCraft", "beside", where=beside), row("DeckCraft", "deck", why=changed, where=deck),
                                      row("CADCraft", "cad", why=lost)] and
              applied[3] == f"5 apps have Shelf’s icons. 1 app was left as it is: CADCraft ({lost})." and
              js("model.status") == applied[3] and [file.read_bytes() != plain[key] for key, file in files.items()] == [True] * 7 + [False])
        check(ok, REVIEWED_TITLES[1] + ("" if ok else f"; {applied}"))

        alone = asked("Restore", "send('review', {restore: true, only: 'GridCraft'}); true")
        # GridCraft alone lacks the icon now. Cancel leaves the line as it was.
        whole = asked("Cancel", "el('apply').click(); true")
        ok = whole == [*applied[:3], alone[3]] and files["grid"].read_bytes() == plain["grid"]
        check(ok, REVIEWED_TITLES[7] + ("" if ok else f"; {whole}"))
        drive.rename(away)
        app.refresh()
        settle()
        every = asked("Restore", menu_item("Restore app defaults…"))
        ok = (alone == ["Restore GridCraft’s icon?", "GridCraft gets its own icon back.", [row("GridCraft", "grid", "copy")],
                        "GridCraft has its own icon back."] and
              every == ["Restore the original icons?", "3 apps get their own icons back.",
                        [row("DeckCraft", "beside", where=beside), *sounds, row("DeckCraft", "deck", why=changed, where=deck),
                         row("WordCraft", "word", why=missing)],
                        f"3 apps have their own icons back. 1 app was left as it is: WordCraft ({missing})."] and
              buttons[1] == buttons[3] == [{"Cancel": "Close without changing any icons.", "Restore": "Put the original icons back now."}, "Restore"] and
              all(files[key].read_bytes() == plain[key] for key in ("grid", "copy", "one", "two", "beside")) and
              app.catalog.prefs["appliedPack"] == DEFAULT_ID)
        check(ok, REVIEWED_TITLES[2] + ("" if ok else f"; {alone}, {every}, {buttons}"))

        questions, quiet, in_use = [], [], []
        files.pop("beside").unlink()
        app.refresh()
        app.icons.apply(app.icons.review(app.catalog.entries, {"GridCraft": app.packs.all[applied_already].icons["GridCraft"]}))
        with patch.object(BetterIcon, "confirm", lambda *args, **more: questions.append(args[1:]) or False):
            # Where nothing can be put back the page doesn't offer to restore. The app says why all the same.
            apply, restore = "el('apply').click(); true", "send('review', {restore: true}); true"
            for key, start in ((applied_already, apply), (single, apply), (elsewhere, apply), (named, restore),
                               (named, "send('review', {restore: true, only: 'GridCraft'}); true")):
                app.catalog.update(selected=key)
                app.status = ""
                app.render()
                js(start)
                wait(lambda: app.status != "" and not app.reviewing, 10)
                quiet.append(app.status)
                in_use.append(app.catalog.prefs["appliedPack"])
                if key == applied_already:
                    app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "GridCraft"))
        # DeckCraft is as its user wants it, and WordCraft is away, from here on.
        left = f"2 apps were left as they are: DeckCraft ({changed}), WordCraft ({missing})."
        ok = (not questions and quiet == [
            "GridCraft has Grids’ icon.", f"No icons changed. 1 app was left as it is: DeckCraft ({changed}).",
            "No icons changed. This pack has no icon for your apps.", "The original icons are in use. " + left, "GridCraft has its own icon already."] and
              in_use == [*[applied_already] * 3, *[DEFAULT_ID] * 2])
        check(ok, REVIEWED_TITLES[3] + ("" if ok else f"; {questions}, {quiet}, {in_use}"))

        picture = app.packs.all[applied_already].icons["GridCraft"]

        def leftover(*crafts):
            """SoundCraft and these apps have BetterIcon's icon, and then SoundCraft's programs are gone. Its entries stay."""
            for key in ("one", "two"):
                tool = home / f"bitest-names-{key}"
                tool.write_text("#!/bin/sh\n")
                tool.chmod(0o755)
                files[key].write_bytes(plain[key].replace(b"Exec=/usr/bin/true", b"Exec=" + os.fsencode(tool)))
            app.refresh()
            app.icons.apply(app.icons.review(app.catalog.entries, dict.fromkeys(("SoundCraft", *crafts), picture)))
            for key in ("one", "two"):
                (home / f"bitest-names-{key}").unlink()
            app.catalog.update(appliedPack=applied_already)
            app.refresh()
            settle()
            return have(), [entry.craft for entry in app.catalog.entries.values()].count("SoundCraft")

        def have():
            return [b"/applied/" in files[key].read_bytes() for key in ("grid", "one", "two")]
        begun = leftover("GridCraft")
        every = asked("Restore", "send('review', {restore: true}); true")
        then = have()
        begun_again = leftover()
        with patch.object(BetterIcon, "confirm", lambda *args, **more: questions.append(args[1:]) or False):
            js("send('review', {restore: true}); true")
            wait(lambda: app.catalog.prefs["appliedPack"] == DEFAULT_ID and not app.reviewing, 10)
        ok = (begun == ([True] * 3, 0) and then == [False] * 3 and begun_again == ([False, True, True], 0) and not questions and
              every == ["Restore the original icons?", "GridCraft gets its own icon back.",
                        [row("GridCraft", "grid", "copy"), row("DeckCraft", "deck", why=changed), row("WordCraft", "word", why=missing)],
                        "GridCraft has its own icon back. " + left] and
              have() == [False] * 3 and app.status == "The original icons are in use. " + left)
        check(ok, REVIEWED_TITLES[4] + ("" if ok else f"; {begun}, {every}, {then}, {begun_again}, {questions}, {app.status}"))
        for key in ("one", "two"):
            files[key].write_bytes(plain[key])

        # GridCraft comes in one more copy each time.
        picked = []

        def another(_, title, *args, **more):
            picked.append(title)
            files[f"more {len(picked)}"] = file = shelf / f"bitest-names-more-{len(picked)}.desktop"
            file.write_bytes(plain["grid"])
            if title.startswith("Restore"):
                # As that of an app that is installed while a pack is in use.
                app.icons.apply(app.icons.review(app.catalog.entries | module.discover(user, [str(shelf)]), {"GridCraft": picture}))
            return True

        def both():
            return [b"/applied/" in files[key].read_bytes() for key in ("grid", "copy")]
        app.catalog.update(selected=applied_already)
        app.refresh()
        with patch.object(BetterIcon, "confirm", another):
            app.action("review", dict(restore=False))
            quiet = [app.status, both()]
            app.icons.apply(app.icons.review(app.catalog.entries, {"GridCraft": picture}))
            app.action("review", dict(restore=True, only="GridCraft"))
            quiet += [app.status, both()]
        told = "Your apps changed while this window was open. No icons changed. Choose {} again."
        ok = (picked == ["Apply Grids?"] * 3 + ["Restore GridCraft’s icon?"] * 3 and
              quiet == [told.format("Apply icons"), [False] * 2, told.format("Restore ArtCraft default"), [True] * 2])
        check(ok, REVIEWED_TITLES[5] + ("" if ok else f"; {picked}, {quiet}"))
        app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "GridCraft"))
        for key in [key for key in files if key.startswith("more ")]:
            files.pop(key).unlink()
        app.refresh()

        # The second of these entries is written again, as by an update, while BetterIcon writes the first.
        real, updated, counted = module.atomic, plain["copy"] + b"Comment=As of the update\n", []

        def meanwhile(path, *args):
            real(path, *args)
            if path == files["grid"] and len(counted) == 1:
                files["copy"].write_bytes(updated)
        with patch.object(module, "atomic", meanwhile), patch.object(BetterIcon, "confirm", lambda _, title, rows, *more: counted.append(
                [row.get_accessible().get_name() for row in rows.get_children()]) or True):
            app.action("review", dict(restore=False))
        ok = (counted == [["GridCraft"]] * 2 and both() == [True] * 2 and b"Comment=As of the update" in files["copy"].read_bytes() and
              app.status == "GridCraft has Grids’ icon.")
        check(ok, REVIEWED_TITLES[6] + ("" if ok else f"; {counted}, {both()}, {app.status}"))

        # A package of a developer build has a menu entry of its own.
        files["nightly"], counted = user / "ai.storyteller.gridcraft.nightly.desktop", []
        files["nightly"].write_text("[Desktop Entry]\nType=Application\nName=GridCraft Nightly\nExec=/usr/bin/true --nightly\nIcon=applications-graphics\n")
        with patch.object(BetterIcon, "confirm", lambda _, title, rows, verb, text: counted.append(
                [text, [row.get_accessible().get_name() for row in rows.get_children()]]) and False):
            app.action("review", dict(restore=False))
            app.icons.apply(app.icons.review(app.catalog.entries, {}, True, "GridCraft"))
            app.icons.apply([item for item in app.icons.review(app.catalog.entries, {"GridCraft": picture}) if item[0] == files["nightly"]])
            app.action("review", dict(restore=False))
        ok = counted == [["2 of your apps get its icons. You can put the original ones back at any time.", ["GridCraft", "GridCraft Nightly"]],
                         ["GridCraft gets its icon. You can put the original one back at any time.", ["GridCraft"]]]
        check(ok, REVIEWED_TITLES[8] + ("" if ok else f"; {counted}"))
    finally:
        for dialog in shown_dialogs(Gtk.Dialog):
            dialog.response(Gtk.ResponseType.CANCEL)
        wait(lambda: not pop.native and not app.catalog_busy, 20)
        if away.is_dir():
            away.rename(drive)
        if "deck" in files and b"accessories-text-editor" in files["deck"].read_bytes():
            files["deck"].write_bytes(themed)
        app.catalog.discover()
        for craft in art:
            app.icons.apply(app.icons.review(app.catalog.entries, {}, True, craft))
        for file in files.values():
            file.unlink(missing_ok=True)
        for folder in (shelf, drive):
            shutil.rmtree(folder, ignore_errors=True)
        app.catalog.update(**before)
        for key in set(app.packs.all) - packs_before:
            app.packs.remove(app.packs.all[key])
        app.status = status
        app.refresh()
        pop.hide()
        wait(lambda: not pop.win.get_visible())
        settle()


STAYS_TITLES = (
    "a user who goes on in another program while app icons or file icons are changed finds the window still there, with the line that says "
    "what came of it, and that program keeps the keys",
    "once the window was in front again it closes when it is left, as it does at once where nothing is under way",
    "on the Launcher such a line waits at the foot while the other program is in front, and leaves nine seconds after the window is back")
# Another program, whose window lies in the corner where BetterIcon's does not reach. It says where it can be clicked.
OTHER_PROGRAM = r'''
import gi
gi.require_version("Gtk", "3.0")
from gi.repository import GLib, Gtk
window = Gtk.Window(title="Another program", default_width=160, default_height=90)
window.move(10, 860)
window.show()


def placed():
    x, y = window.get_position()
    print(x + 80, y + 45, flush=True)


GLib.timeout_add(400, placed)
Gtk.main()
'''


@group(*STAYS_TITLES)
def window_stays(app, js, settle):
    """The window of BetterIcon that is left for the one of another program. The window is closed when this starts, and closed again when
    it ends."""
    pop, status = app.popup, app.status
    before = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected", "appliedPack", "appliedArt", "restored", "fileApplied")}
    key = app.packs.save("Stays", "Fixture", {"PhotoCraft": png_square(64, 0x3050b0ff), ".pcraft": png_square(64, 0xb05030ff)})
    write_icons, write_files, gate = app.icons.apply, app.projects.apply, Event()
    other = subprocess.Popen([sys.executable, "-c", OTHER_PROGRAM], stdout=subprocess.PIPE, text=True)
    place = [int(number) for number in other.stdout.readline().split()]

    def away():
        """A click into the other program. Returns whether it has the keys then."""
        xdo("mousemove", *place, "click", 1)
        return wait(lambda: not pop.win.is_active(), 3)

    def front(tab="manage"):
        xdo("mousemove", 1000, 420)
        if pop.win.get_visible():
            pop.win.present()
        else:
            pop.open(tab)
        return wait(lambda: pop.probe is None and pop.win.is_active() and js("page") == tab, 10)

    def left():
        """Whether the window closes when it is left."""
        return front() and away() and wait(lambda: not pop.win.get_visible(), 3)

    def told():
        """What there is of the window a while after the work: whether it shows, whether it has the keys, and its line."""
        wait(lambda: False, .8)
        return pop.win.get_visible(), pop.win.is_active(), js("el('status').textContent")

    def slow_icons(*args):
        done = write_icons(*args)
        # Nobody clicks before the window manager is done with the question, which would then hand the keys back. This is the main
        # thread, which hears of the click only after it.
        time.sleep(.3)
        xdo("mousemove", *place, "click", 1)
        time.sleep(.5)
        return done

    def slow_files(*args, **more):
        gate.wait(20)
        return write_files(*args, **more)
    try:
        app.catalog.update(selected=key, fileSelected=key, appliedPack=DEFAULT_ID, appliedArt=None, restored=[])
        app.refresh()
        settle()
        seen, closes = [], [left()]
        front()
        with patch.object(app.icons, "apply", slow_icons):
            answer_question("Apply")
            js("el('apply').click(); true")
            wait(lambda: app.status == "PhotoCraft has Stays’ icon." and not app.reviewing, 20)
        seen.append(told())
        closes.append(left())
        front()
        with patch.object(app.projects, "apply", slow_files):
            answer_question("Apply")
            js("el('applyFiles').click(); true")
            wait(lambda: app.catalog_busy, 10)
            wait(lambda: False, .3)
            went = away()
            wait(lambda: False, .5)
            during = pop.win.get_visible()
            gate.set()
            wait(lambda: not app.catalog_busy, 30)
        seen += [(went, during), told()]
        closes.append(left())
        ok = (seen == [(True, False, "PhotoCraft has Stays’ icon."), (True, True), (True, False, app.status)] and
              app.status.startswith("1 file type has Stays’ icon."))
        check(ok, STAYS_TITLES[0] + ("" if ok else f"; {seen}, {app.status}"))
        check(closes == [True] * 3, STAYS_TITLES[1] + ("" if closes == [True] * 3 else f"; {closes}"))
        # The nine seconds are one here.
        js("window.usual = setTimeout; setTimeout = (then, after, ...more) => usual(then, after === resultStays ? 1000 : after, ...more); true")
        foot, line = "el('filter').textContent", "PhotoCraft has its own icon back."
        front("launcher")
        with patch.object(app.icons, "apply", slow_icons):
            answer_question("Restore")
            js("askLauncher('review', {restore: true, only: 'PhotoCraft'}); true")
            wait(lambda: app.status == line and not app.reviewing, 20)
        wait(lambda: False, 2.5)
        seen = [pop.win.get_visible(), pop.win.is_active(), js(foot), front("launcher")]
        began = time.monotonic()
        seen.append(js(foot))
        gone = wait(lambda: js(foot) == "", 5)
        took = time.monotonic() - began
        ok = seen == [True, False, line, True, line] and gone and .5 <= took <= 3
        check(ok, STAYS_TITLES[2] + ("" if ok else f"; {seen}, {gone} after {took:.1f} s"))
    finally:
        gate.set()
        other.kill()
        wait(lambda: not app.catalog_busy, 30)
        js("window.usual && (setTimeout = usual); true")
        with patch.object(app, "confirm", lambda *_: True):
            app.review(True, None)
            app.review_files(True)
        wait(lambda: not app.catalog_busy, 60)
        app.catalog.update(**before)
        app.packs.remove(app.packs.all[key])
        app.status = status
        app.refresh()
        pop.hide()
        wait(lambda: not pop.win.get_visible())
        settle()


UPDATE_TITLES = (
    "release versions are read from tags, file names and VERSION",
    "the notes are what is new, Linux's points first and another system's part left out",
    "GitHub's release feed is read by tag and notes, and one with a document type is not read",
    "an archive that isn't the release's package, or holds a file outside its folder, is not unpacked",
    "after damaged settings the checks stay off until they are turned on",
    "a release whose notes can't be read is offered without them, and the check ends",
    "a newer release puts Update available beside the version, and the Settings page offers it",
    "Update available opens what is new since this version, as text, with Update now, Later and Skip this update",
    "Later closes it, and Update available stays",
    "an answer of GitHub's that comes just as the dialog is closed, by the user or by the app, doesn't open it again",
    "Skip this update hides Update available, is saved, and Settings still offers the version",
    "the version that was skipped opens from Settings with Stop skipping, which offers it again",
    "Update now downloads the release's archive and runs its installer with the desktop's own settings, and an installer that does not install says why",
    "a download that doesn't match the published checksum is not used",
    "a download that gets no answer asks to check the connection",
    "Cancel stops the download, and the choices are back with nothing to say",
    "a release that came out meanwhile takes the dialog's place, and it says so",
    "a release no longer offered says so, with Close alone, and Update available goes",
    "the switch turns the checks off and on, and a release whose files are not all up is not offered",
    "Check now, beside the switch, asks GitHub at once and says on the status line what it found, and What's new… takes its place for a version to offer",
    "while Check now asks it says Checking… and the status line says so, a second press asks nothing more, and with the checks off it can't be pressed",
    "Help stands beside the gear in the Launcher and in Manage Icons and at the right of the Settings page's foot, as large as the gears, and opens the guide",
    "a copy that BetterIcon's installer didn't set up opens the release's page instead",
    "the start after an update says how it went",
)


@group(*UPDATE_TITLES)
def app_updates(app, js):
    """BetterIcon's own updates, from a server on this computer that answers as GitHub does: the note beside the version,
    the Settings rows, the dialog, and an update up to the installer, which is the checks' own here. The real update is
    update_in_place's. The window is closed when this starts, and closed again when it ends."""
    pop = app.popup
    running = desktop.VERSION
    check(updates.parse_version("v1.37.0") == (1, 37, 0, 0) and updates.parse_version("1.37.0.2") > updates.parse_version("1.37.0") and
          updates.parse_version("1.37.0") == updates.parse_version("v1.37.0.0") and updates.parse_version("v1.37") is None and
          updates.parse_version("linux-1.0.0") is None and updates.version_text((1, 37, 0, 0)) == "1.37.0",
          "release versions are read from tags, file names and VERSION")
    linux = updates.here_first(updates.whats_new(updates.read_notes(NOTES_PAGE)))
    texts = [updates.block_text(block) for block in linux]
    check(texts == ["Updates in place. Click Update available & go.", "Nested --no-start", "Linux gets the eye. Also Windows.",
                    "On the Mac, icons fit. More.", "The Windows window has a shadow."] and linux[1]["level"] == 2 and
          linux[0]["runs"][0] == dict(text="Updates in place.", bold=True, italic=False, code=False),
          f"the notes are what is new, Linux's points first and another system's part left out: {texts}")
    feed_text = (b'<?xml version="1.0" encoding="UTF-8"?><feed xmlns="http://www.w3.org/2005/Atom"><entry><id>tag:github.com,2008:Repository/1/v1.37.0</id>'
                 b'<content type="html">&lt;h2&gt;What\'s new&lt;/h2&gt;</content></entry><entry><id>tag:github.com,2008:Repository/1/v1.36.2</id>'
                 b'<content type="html">x</content></entry></feed>')
    try:
        updates.atom_entries(b'<?xml version="1.0"?><!DOCTYPE x [<!ENTITY a "b">]><feed xmlns="http://www.w3.org/2005/Atom"/>')
        refused = False
    except updates.Unreachable:
        refused = True
    check(updates.atom_entries(feed_text) == [("v1.37.0", "<h2>What's new</h2>"), ("v1.36.2", "x")] and refused,
          "GitHub's release feed is read by tag and notes, and one with a document type is not read")
    scratch = Path(tempfile.mkdtemp(dir=home))
    try:
        unpacked = []
        for label, members in (("escape", {"../x": b""}), ("other", {"install.sh": b""}),
                               ("version", {"install.sh": b"", "setup-desktop.py": b"", "app/VERSION": b"1.0.0\n"})):
            data = release_archive("9.1.0", members)
            if label == "other":
                data = release_archive("9.0.0", {"install.sh": b"", "setup-desktop.py": b"", "app/VERSION": b"9.0.0\n"})
            (scratch / label).write_bytes(data)
            try:
                updates.unpack(scratch / label, (9, 1, 0, 0), scratch / (label + "-out"))
                unpacked.append(label)
            except ValueError:
                pass
        (scratch / "good").write_bytes(release_archive("9.1.0"))
        good = updates.unpack(scratch / "good", (9, 1, 0, 0), scratch / "good-out")
        check(not unpacked and (good / "app/VERSION").read_text() == "9.1.0\n" and not (scratch / "x").exists(),
              f"an archive that isn't the release's package, or holds a file outside its folder, is not unpacked: {unpacked}")
        (scratch / "bettericon").mkdir()
        (scratch / "bettericon/preferences.json").write_text("{damaged")
        with patch.object(desktop.GLib, "get_user_config_dir", lambda: str(scratch)):
            lost = Catalog()
        check(lost.prefs.get("checkForUpdates") is False and lost.damaged is not None,
              "after damaged settings the checks stay off until they are turned on")
    finally:
        shutil.rmtree(scratch, ignore_errors=True)

    saved = {key: app.catalog.prefs.get(key) for key in ("checkForUpdates", "skippedUpdate")}
    replaces, setup, open_page = app.replaces, updates.start_setup, app.open_page
    feed, ran, pages = FeedServer(), [], []
    archive = release_archive("9.1.0")
    name = updates.archive_name((9, 1, 0, 0))

    def installer(package, log, launcher, env=None):
        """What a refusal of the installer leaves: its reason in the log, and its end."""
        ran.append(((package / "app/VERSION").read_text().strip(), env))
        Path(log).write_text("Verifying\nBetterIcon setup: Close the active BetterIcon dialog and try again.\n")
        return subprocess.Popen(["true"])

    def dialog():
        return js("""({ open: el('update').open, heading: el('updateHeading').textContent, since: el('updateSince').textContent,
            notes: [...el('updateNotes').querySelectorAll('h2, h3, p, li')].map((n) => n.textContent),
            markup: el('updateNotes').querySelectorAll('script, img').length,
            now: el('updateNow').hidden ? '' : el('updateNow').textContent, later: el('updateLater').textContent,
            skip: el('updateSkip').hidden ? '' : el('updateSkip').textContent, message: el('updateMessage').hidden ? '' : el('updateMessage').textContent,
            working: !el('updateWork').hidden, step: el('updateStep').textContent, focus: document.activeElement.id })""")

    def open_note():
        js("el('updateNote').click(); true")
        return wait(lambda: js("el('update').open"), 10)

    def later():
        js("el('updateLater').click(); true")
        return wait(lambda: not js("el('update').open") and not app.update_open, 10)

    try:
        feed.release(running, {}, "<h2>What's new</h2><ul><li>Old</li></ul>")
        feed.release("9.1.0", {name: archive}, NOTES_PAGE)
        feed.latest = "9.1.0"
        updates.start_setup = installer
        app.open_page = lambda address: pages.append(address)
        app.releases, app.replaces, app.app_update, app.update_reached = updates.ReleaseFeed(feed.url), True, None, None
        app.catalog.update(checkForUpdates=None, skippedUpdate=None)
        feed.broken.add("/releases.atom")
        try:
            without = desktop.latest_update(updates.ReleaseFeed(feed.url), updates.parse_version(running), None)
        except Exception as exc:  # noqa: BLE001 - the check names it
            without = repr(exc)
        feed.broken.clear()
        check(isinstance(without, dict) and without["sha256"] == hashlib.sha256(archive).hexdigest() and without["notes"] is None,
              f"a release whose notes can't be read is offered without them, and the check ends: {without if not isinstance(without, dict) else without['notes']}")
        app.check_for_app_update()
        pop.open("manage")
        offered = wait(lambda: pop.win.get_visible() and js("document.body.dataset.page === 'manage' && !el('updateNote').hidden"), 20)
        note = js("[el('updateNote').title, el('updateNote').textContent, el('version').textContent]")
        rows = js("model.settings.updates")
        check(offered and note == ["BetterIcon 9.1.0 is available. Click to see what's new and to update.", "Update available",
                                   f"Better Icon for ArtCraft version {running}"] and
              rows == dict(on=True, line="Version 9.1.0 is out.", version="BetterIcon 9.1.0", checking=False, checkable=True),
              f"a newer release puts Update available beside the version, and the Settings page offers it: {note}, {rows}")

        shown = open_note() and wait(lambda: js("el('updateNotes').querySelector('li') !== null"), 15)
        first = dialog()
        check(shown and first["heading"] == "BetterIcon 9.1.0 is available" and first["since"] == f"You have {running}. What's new since your version:" and
              first["notes"][:1] == ["Updates in place. Click Update available & go."] and "Only Mac things." not in first["notes"] and
              first["markup"] == 0 and (first["now"], first["later"], first["skip"], first["focus"]) == ("Update now", "Later", "Skip this update", "updateNow"),
              f"Update available opens what is new since this version, as text, with Update now, Later and Skip this update: {first}")
        check(later() and js("!el('updateNote').hidden"), "Later closes it, and Update available stays")

        # The dialog asks GitHub again as it opens.
        answers, seen = [], []
        with patch.object(app, "find_app_update", answers.append):
            for close in (lambda: pop.web.evaluate_javascript("el('updateLater').click()", -1, None, None, None, None, None), app.skip_update):
                opened = open_note()
                close()
                answers.pop()(True)
                wait(lambda: False, .6)
                seen.append([opened, js("el('update').open"), app.update_open, pop.modal])
        app.catalog.update(skippedUpdate=None)
        app.render()
        check(seen == [[True, False, False, False]] * 2,
              f"an answer of GitHub's that comes just as the dialog is closed, by the user or by the app, doesn't open it again: {seen}")

        open_note()
        js("el('updateSkip').click(); true")
        skipped = wait(lambda: not js("el('update').open") and js("el('updateNote').hidden"), 10)
        rows = js("model.settings.updates")
        check(skipped and app.catalog.prefs.get("skippedUpdate") == "9.1.0" and app.status == "Skipped BetterIcon 9.1.0. Settings still offers it." and
              rows["line"] == "You skipped version 9.1.0." and rows["version"] == "BetterIcon 9.1.0",
              f"Skip this update hides Update available, is saved, and Settings still offers the version: {app.status}, {rows}")
        js("el('whatsNew').click(); true")
        wait(lambda: js("el('update').open"), 10)
        again = dialog()
        js("el('updateSkip').click(); true")
        check((again["skip"], again["later"]) == ("Stop skipping", "Close") and
              wait(lambda: not js("el('update').open") and js("!el('updateNote').hidden"), 10) and app.catalog.prefs.get("skippedUpdate") is None,
              f"the version that was skipped opens from Settings with Stop skipping, which offers it again: {again['skip']}, {again['later']}")

        open_note()
        js("el('updateNow').click(); true")
        failed = wait(lambda: js("!el('updateMessage').hidden && el('updateWork').hidden"), 30)
        said = dialog()
        left = [path.name for path in (app.catalog.data / "updates").iterdir() if path.is_dir()]
        check(failed and said["message"] == f"Couldn't install BetterIcon 9.1.0: Close the active BetterIcon dialog and try again. You still have {running}." and
              said["focus"] == "updateNow" and [version for version, _ in ran] == ["9.1.0"] and not left and
              not (app.catalog.data / "app-update.json").exists() and
              all(ran[0][1].get(var) == value for var, value in desktop._DESKTOP_ENV.items()),
              f"Update now downloads the release's archive and runs its installer with the desktop's own settings, and an installer that does not install says why: {said['message']}, {left}")

        feed.files[f"/releases/download/v9.1.0/{name}"] = release_archive("9.1.0")
        js("el('updateNow').click(); true")
        wait(lambda: js("el('updateMessage').textContent.startsWith('Couldn\\'t download')"), 30)
        check(dialog()["message"] == "Couldn't download BetterIcon 9.1.0. The file doesn't match the checksum published with it." and len(ran) == 1,
              f"a download that doesn't match the published checksum is not used: {dialog()['message']}")
        feed.files.pop(f"/releases/download/v9.1.0/{name}")
        js("el('updateNow').click(); true")
        wait(lambda: js("el('updateMessage').textContent.startsWith('Couldn\\'t download BetterIcon 9.1.0. Check')"), 30)
        check(dialog()["message"] == "Couldn't download BetterIcon 9.1.0. Check your connection and try again.",
              f"a download that gets no answer asks to check the connection: {dialog()['message']}")
        feed.files[f"/releases/download/v9.1.0/{name}"] = archive
        feed.slow = .2
        js("el('updateNow').click(); true")
        working = wait(lambda: js("!el('updateWork').hidden && !el('updateCancel').hidden && el('updateStep').textContent.startsWith('Downloading BetterIcon 9.1.0: ')"), 20)
        step = dialog()["step"]
        js("el('updateCancel').click(); true")
        stopped = wait(lambda: js("el('updateWork').hidden && el('updateMessage').hidden"), 5)
        feed.slow = 0
        check(working and stopped and len(ran) == 1, f"Cancel stops the download, and the choices are back with nothing to say: {step}")

        feed.release("9.2.0", {updates.archive_name((9, 2, 0, 0)): release_archive("9.2.0")}, "<h2>What's new</h2><ul><li>Later still</li></ul>")
        feed.latest = "9.2.0"
        later()
        open_note()
        newer = wait(lambda: js("el('updateHeading').textContent") == "BetterIcon 9.2.0 is available", 15)
        check(newer and dialog()["message"] == "BetterIcon 9.2.0 has come out meanwhile, so this now offers that one.",
              f"a release that came out meanwhile takes the dialog's place, and it says so: {dialog()['message']}")
        feed.latest = running
        later()
        open_note()
        gone = wait(lambda: js("el('updateHeading').textContent") == "BetterIcon 9.2.0 is no longer offered", 15)
        said = dialog()
        check(gone and (said["now"], said["skip"], said["later"]) == ("", "", "Close") and later() and js("el('updateNote').hidden"),
              f"a release no longer offered says so, with Close alone, and Update available goes: {said}")

        feed.release("9.3.0", {updates.archive_name((9, 3, 0, 0)): release_archive("9.3.0")}, "<h2>What's new</h2>", sums=False)
        feed.latest = "9.3.0"
        js("el('manageSettings').click(); true")
        wait(lambda: js("document.body.dataset.page") == "settings")
        js("el('checkUpdates').click(); true")
        off = wait(lambda: app.catalog.prefs.get("checkForUpdates") is False and js("!el('checkUpdates').checked && el('updatesHint').textContent") == "")
        off_status = app.status
        js("el('checkUpdates').click(); true")
        not_ready = wait(lambda: js("el('updatesHint').textContent") == "Version 9.3.0 is out, but can't be installed yet.", 15)
        check(off and off_status == "BetterIcon no longer checks for its own updates." and not_ready and app.catalog.prefs.get("checkForUpdates") is True and
              js("el('updateNote').hidden && el('settingsUpdateNote').hidden"),
              f"the switch turns the checks off and on, and a release whose files are not all up is not offered: {off_status}, {js('el(\'updatesHint\').textContent')}")

        # Check now, beside the switch: GitHub is asked at once, and the status line says what it found.
        row = "[el('checkNow').hidden, el('checkNow').disabled, el('checkNow').textContent, el('whatsNew').hidden, el('updatesHint').textContent]"
        in_row = js("el('checkNow').closest('.option') === el('updatesRow') && el('whatsNew').closest('.option') === el('updatesRow')")
        first = js(row)
        feed.latest = running
        js("el('checkNow').click(); true")
        latest_said = wait(lambda: app.status == "You have the latest version." and js(row) == [False, False, "Check now", True, app.status], 15)
        feed.broken.add("/releases/latest")
        js("el('checkNow').click(); true")
        silent_said = wait(lambda: app.status == "GitHub didn't answer. Check your connection and try again." and
                           js(row) == [False, False, "Check now", True, "Couldn't reach GitHub."], 15)
        feed.broken.discard("/releases/latest")
        feed.latest = "9.1.0"
        js("el('checkNow').click(); true")
        found_said = wait(lambda: app.status == "Version 9.1.0 is out." and js("!el('settingsUpdateNote').hidden") and
                          js(row) == [True, False, "Check now", False, app.status], 15)
        check(in_row and first == [False, False, "Check now", True, "Version 9.3.0 is out, but can't be installed yet."] and
              latest_said and silent_said and found_said,
              "Check now, beside the switch, asks GitHub at once and says on the status line what it found, and What's new… takes its place "
              f"for a version to offer: {in_row}, {first}, {latest_said}, {silent_said}, {js(row)}, {app.status}")
        feed.broken.add("/releases/latest")
        app.check_for_app_update()
        unheard = wait(lambda: app.update_reached is False, 15)
        check(unheard and js(row) == [True, False, "Check now", False, "Version 9.1.0 is out."],
              f"a version that is on offer stays named when a later check gets no answer: {js(row)}")
        feed.broken.discard("/releases/latest")
        # While it asks it says so, and another press asks nothing more. With the checks off it can't be pressed.
        feed.slow, feed.asked[:] = 1.5, []
        js("el('checkNow').click(); true")
        now_waits = wait(lambda: js("el('checkNow').textContent === 'Checking…' && !el('checkNow').disabled") and
                         app.status == "Looking for a newer version of BetterIcon…", 5)
        js("el('checkNow').click(); true")
        now_done = wait(lambda: js("el('checkNow').textContent") == "Check now", 20)
        feed.slow = 0
        questions = feed.asked.count("/releases/latest")
        js("el('checkUpdates').click(); true")
        off_now = wait(lambda: js(row) == [False, True, "Check now", True, ""], 10)
        js("el('checkUpdates').click(); true")
        wait(lambda: js("!el('settingsUpdateNote').hidden"), 15)
        check(now_waits and now_done and questions == 1 and off_now,
              f"while Check now asks it says Checking… and the status line says so, a second press asks nothing more, and with the checks off it can't be pressed: {questions}")
        # Help beside each gear and at the right of the Settings page's foot: as large as the gears, and it opens the guide.
        help_placed = js("""el('launcherSettings').previousElementSibling.id === 'launcherHelp' && el('manageSettings').previousElementSibling.id === 'manageHelp'
            && el('settingsHelp').parentElement.lastElementChild === el('settingsHelp') && el('settingsHelp').parentElement.tagName === 'FOOTER'
            && ['launcherHelp', 'manageHelp', 'settingsHelp'].every((id) => getComputedStyle(el(id)).width === getComputedStyle(el('manageSettings')).width
              && getComputedStyle(el(id).querySelector('svg')).width === getComputedStyle(el('manageSettings').querySelector('svg')).width && el(id).getAttribute('aria-label') === 'Help')""")
        before_help = len(pages)
        js("el('launcherHelp').click(); el('manageHelp').click(); el('settingsHelp').click(); true")
        helped = wait(lambda: pages[before_help:].count(desktop.HELP) == 3, 5)
        del pages[before_help:]
        check(help_placed and helped and desktop.HELP.endswith("/blob/main/docs/HELP.md"),
              f"Help stands beside the gear in the Launcher and in Manage Icons and at the right of the Settings page's foot, as large as the gears, and opens the guide: {help_placed}, {helped}")
        js("el('settingsBack').click(); true")
        wait(lambda: js("document.body.dataset.page") == "manage")

        app.replaces = False
        feed.latest = "9.1.0"
        app.check_for_app_update()
        wait(lambda: js("!el('updateNote').hidden"), 15)
        open_note()
        elsewhere = dialog()
        js("el('updateNow').click(); true")
        closed = wait(lambda: not js("el('update').open"), 10)
        check((elsewhere["now"], elsewhere["message"]) == ("Open download page", "This copy wasn't set up with install.sh, so it can't update itself.") and
              closed and pages == [feed.url + "/releases/tag/v9.1.0"],
              f"a copy that BetterIcon's installer didn't set up opens the release's page instead: {elsewhere}, {pages}")

        app.releases, app.app_update, app.update_reached = None, None, None
        app.render()
        results = []
        for to in (running, "9.1.0"):
            updates.leave_handover(app.catalog.data, "1.0.0", to)
            app.handover = updates.take_handover(app.catalog.data)
            app.tell_update_result()
            results.append(app.status)
        check(results == [f"BetterIcon is now version {running}.", f"Couldn't install BetterIcon 9.1.0. You still have {running}."] and
              not (app.catalog.data / "app-update.json").exists() and not (app.catalog.data / "updates").exists(),
              f"the start after an update says how it went: {results}")
    finally:
        feed.close()
        updates.start_setup = setup
        app.open_page = open_page
        app.releases, app.replaces, app.app_update, app.update_reached, app.update_problem = None, replaces, None, None, None
        if js("el('update').open"):
            later()
        app.catalog.update(**saved)
        app.status = ""
        app.render()
        pop.hide()
        wait(lambda: not pop.win.get_visible())


SIZE_TITLES = (
    "the icon size goes up to the longer side of the largest picture there is, and to 256 where all are smaller. A drawing in a pack counts "
    "as the largest artwork there can be, and an app's own icon that is a drawing doesn't count",
    "a size that is larger than that stays saved, and is shown again with a pack that has artwork for it")


@group(*SIZE_TITLES)
def size_range(app, js):
    """Where the slider for the icon size ends, with packs of artwork of several sizes."""
    from packs import side
    folder, before = home / "sizes", {name: app.catalog.prefs.get(name) for name in ("selected", "appliedPack", "appliedArt", "size")}
    folder.mkdir()
    files = {}
    for name, data in (("small.png", png_square(64)), ("large.png", png_square(700)), ("small.webp", WEBP["A1"]), ("drawing.svg", svg_square(64)),
                       ("broken.png", b"no image"), ("broken.webp", b"no image")):
        files[name] = folder / name
        files[name].write_bytes(data)
    sides = {name: side(path) for name, path in files.items()} | {"none": side(folder / "none.png")}
    made, seen, rows, published = [], [], list(app.packs.rows), app.catalog.data / "pack-cache/bitest sizes"
    try:
        app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None, size=1500)
        # A pack of one's own keeps its images as PNG. Published ones have drawings and WebP images as well.
        made += [app.packs.save(name, "", {"PhotoCraft": files[name].read_bytes()}) for name in ("small.png", "large.png")]
        published.mkdir(parents=True)
        fetched = [fixture_pack(name, "Downloaded", Icons={"PhotoCraft": str(shutil.copy(files[name], published))}) for name in ("drawing.svg", "small.webp")]
        app.packs.use_catalog(rows + fetched)
        for key in [*made, *(row["ID"] for row in fetched)]:
            app.catalog.update(selected=key)
            app.render()
            seen.append([*js("[model.maxSize, +el('slider').max, +el('exact').value]"), app.catalog.prefs["size"], js("model.pack.id") == key])
    finally:
        for key in made:
            app.packs.remove(app.packs.all[key])
        app.catalog.update(**before)
        app.packs.use_catalog(rows)
        app.render()
        shutil.rmtree(folder)
        shutil.rmtree(published, ignore_errors=True)
    ends = [one[0] for one in seen]
    ok = (sides == {"small.png": 64, "large.png": 700, "small.webp": 32, "drawing.svg": 4096, "broken.png": 0, "broken.webp": 0, "none": 0} and
          ends[0] == ends[3] >= 256 and ends[1:3] == [max(ends[0], 700), 4096] and all(one[1] == one[0] for one in seen))
    check(ok, SIZE_TITLES[0] + ("" if ok else f"; {sides}, {seen}"))
    ok = all(one[2:] == [min(1500, one[0]), 1500, True] for one in seen)
    check(ok, SIZE_TITLES[1] + ("" if ok else f"; {seen}"))


@group(*SETTINGS_TITLES)
def settings_page(app, js):
    """The Settings page holds what the tray menu held beyond opening and leaving. It takes the tabs' place at the size
    of Manage Icons, from the tray menu or the gear at the lower right of either tab, and Back or Escape returns to the
    tab it was opened from. The window is closed when this starts, and closed again when it ends."""
    pop = app.popup
    sizes = dict(app.catalog.prefs["sizes"])
    manage, launcher = tuple(sizes["manage"]), tuple(sizes["launcher"])
    escape = "document.dispatchEvent(new KeyboardEvent('keydown', {key: 'Escape', bubbles: true, cancelable: true})); true"

    def page():
        return js("document.body.dataset.page")

    def shown(tab, size):
        return wait(lambda: pop.win.get_visible() and pop.bounds()[2:] == size and page() == tab)

    app.menu(app.tray, 3, Gtk.get_current_event_time())
    items = app.tray_menu.get_children()
    entries = [item for item in items if not isinstance(item, Gtk.SeparatorMenuItem)]
    labels = [item.get_label() for item in entries]
    settings_item = next((item for item in entries if item.get_label() == "Settings…"), None)
    tips = [item.get_tooltip_text() for item in entries]
    gears = js("['launcherSettings', 'manageSettings'].map((id) => el(id).title)")
    check(labels == ["Open BetterIcon", "Manage Icons…", "Settings…", "Exit BetterIcon"] and all(tips) and gears == [tips[2]] * 2 and
          isinstance(items[-2], Gtk.SeparatorMenuItem), f"{SETTINGS_TITLES[0]}: {labels}, {tips}, {gears}")
    app.tray_menu.popdown()
    settings_item.activate()
    opened = shown("settings", manage) and js("""getComputedStyle(document.querySelector('nav')).display === 'none' &&
        !el('settings').hidden && el('manage').hidden && el('launcher').hidden && el('settingsTitle').textContent === 'Settings' &&
        document.activeElement === el('settingsBack') && !el('loginRow').hidden && !el('shortcutRow').hidden && !el('switchingRow').hidden &&
        !el('appsRow').hidden && !el('folderRow').hidden && !el('beyondRow').hidden &&
        el('settingsVersion').textContent === el('version').textContent""")
    check(opened, f"{SETTINGS_TITLES[1]}: {pop.bounds()}, {page()}")
    js("el('settingsBack').click(); true")
    check(shown("launcher", launcher) and
          js("el('settings').hidden && !el('launcher').hidden && getComputedStyle(document.querySelector('nav')).display !== 'none'"),
          f"{SETTINGS_TITLES[2]}: {pop.bounds()}, {page()}")
    js("el('launcherSettings').click(); true")
    by_gear = shown("settings", manage)
    js(escape)
    check(by_gear and shown("launcher", launcher), f"{SETTINGS_TITLES[3]}: {pop.bounds()}, {page()}")
    js("el('manageTab').click(); true")
    at_manage = shown("manage", manage)
    js("el('manageSettings').click(); true")
    over = wait(lambda: page() == "settings") and pop.bounds()[2:] == manage
    js("el('settingsBack').click(); true")
    check(at_manage and over and shown("manage", manage) and js("document.activeElement === el('packs')"),
          f"{SETTINGS_TITLES[4]}: {pop.bounds()}, {page()}")
    check(js("""(() => {
        const r = (id) => el(id).getBoundingClientRect(), foot = el('version').parentElement.getBoundingClientRect();
        const v = r('version'), a = r('appearance'), b = r('brand'), h = r('manageHelp'), g = r('manageSettings');
        return v.left - foot.left < 30 && v.right < a.left && a.right <= b.left && b.right <= h.left && h.right <= g.left &&
            Math.abs((b.left - a.left) - (h.left - b.left)) < 1 && Math.abs((h.left - b.left) - (g.left - h.left)) < 1 &&
            a.width === b.width && b.width === h.width && h.width === g.width &&
            foot.right - g.right < 30 && el('manageSettings').querySelector('svg') !== null &&
            el('manageSettings').getAttribute('aria-label') === 'Settings' && el('manageSettings').title.startsWith('Settings: ') &&
            el('manageSettings').textContent.trim() === '';
    })()"""), SETTINGS_TITLES[5])
    js("el('launcherTab').click(); true")
    at_launcher = shown("launcher", launcher)
    # Under GTK the grid reaches into the scroll bar's strip, 12 pixels past the foot.
    foot = js("""(() => {
        const r = (id) => el(id).getBoundingClientRect(), box = (b) => [b.left, b.top, b.right, b.bottom].map(Math.round);
        return {shortcut: box(r('launcherShortcut')), gear: box(r('launcherSettings')), grid: box(r('apps')),
                foot: box(el('launcherShortcut').parentElement.getBoundingClientRect()), inner: [innerWidth, innerHeight],
                text: el('launcherShortcut').textContent, shortcut_is: model.shortcut};
    })()""")
    check(at_launcher and js("""(() => {
        const r = (id) => el(id).getBoundingClientRect(), s = r('launcherShortcut'), g = r('launcherSettings'), grid = r('apps');
        const foot = el('launcherShortcut').parentElement.getBoundingClientRect();
        return el('launcherShortcut').textContent === 'Launcher shortcut · ' + model.shortcut && Math.abs(s.left - grid.left) < 1 &&
            s.top >= grid.bottom && Math.abs(foot.right - g.right - 6) < 1 && grid.right - foot.right <= 12 && g.left > s.right &&
            g.top >= grid.bottom &&
            g.bottom <= innerHeight && Math.abs(g.top + g.bottom - s.top - s.bottom) <= 2 && el('launcherSettings').querySelector('svg') !== null &&
            el('launcherSettings').getAttribute('aria-label') === 'Settings' && el('launcherSettings').textContent.trim() === '';
    })()"""), f"{SETTINGS_TITLES[6]}: {foot}")
    js("el('launcherSettings').click(); true")
    told = shown("settings", manage) and js("""el('shortcutName').textContent === 'Launcher shortcut' &&
        el('shortcutHint').textContent === model.shortcut && el('shortcutChange').textContent === 'Change…'""")
    js("el('shortcutChange').click(); true")
    editing = wait(lambda: pop.modal and js("el('hotkey').open"))
    js("el('hotkey').close(); true")
    check(told and editing and wait(lambda: not pop.modal) and page() == "settings", SETTINGS_TITLES[7])
    hotkey = app.catalog.prefs["hotkey"]
    app.catalog.update(hotkey={**hotkey, "enabled": False})
    app.render()
    seen = js("[el('launcherShortcut').textContent, el('shortcutHint').textContent]")
    app.catalog.update(hotkey=hotkey)
    app.render()
    check(seen == ["Launcher shortcut · Off", "Off"], SETTINGS_TITLES[17] + ("" if seen == ["Launcher shortcut · Off", "Off"] else f"; {seen}"))

    # ---- Opening at login. The entry is written here as a desktop's own settings leave it.
    entry, kept = app.login_entry, desktop.LOGIN.read_bytes()
    login = "[el('loginRow').hidden, el('openAtLogin').checked, el('loginRow').title, el('loginNotice').hidden]"
    seen, steps, folder = [], [], desktop.LOGIN.parent

    def flip():
        before = app.status_count
        js("el('openAtLogin').click(); true")
        wait(lambda: app.status_count > before and js("model.statusCount") == app.status_count, 5)
        steps.append([js("el('openAtLogin').checked"), desktop.LOGIN.is_file() and desktop.LOGIN.read_bytes() == entry.read_bytes() and
                      desktop.LOGIN.stat().st_mode & 0o777 == 0o644, js("el('settingsStatus').textContent")])
    try:
        for line in ("", "Hidden=true\n", "X-GNOME-Autostart-enabled=true\n", "X-GNOME-Autostart-enabled=false\n", "Hidden = false\n", None):
            if line is None:
                desktop.LOGIN.unlink()
            else:
                desktop.LOGIN.write_text(entry.read_text() + line)
            if len(seen) % 2:
                app.menu(app.tray, 3, Gtk.get_current_event_time())
                app.tray_menu.popdown()
            else:
                app.before_show()
            seen.append(js(login))
        app.login_entry = home / "not installed/login.desktop"
        app.before_show()
        seen.append(js("el('loginRow').hidden"))
        app.login_entry = entry
        app.before_show()
        want = [*([False, on, "Start BetterIcon in the tray when you log in.", True] for on in (True, False, True, False, True, False)), True]
        check(seen == want and kept == entry.read_bytes(), SETTINGS_TITLES[15] + ("" if seen == want else f"; {seen}"))
        for mode in (0o755, 0o555) * 2:
            folder.chmod(mode)
            flip()
        failed = "Couldn’t change Open at login: Permission denied"
        ok = ([step[:2] for step in steps] == [[True, True]] * 2 + [[False, False]] * 2 and steps[0][2] == "BetterIcon opens at login." and
              steps[2][2] == "BetterIcon no longer opens at login." and steps[1][2].startswith(failed) and steps[3][2].startswith(failed))
        check(ok, SETTINGS_TITLES[16] + ("" if ok else f"; {steps}"))
    finally:
        folder.chmod(0o755)
        app.login_entry = entry
        desktop.LOGIN.write_bytes(kept)
        app.status = ""
        app.render()

    def look():
        """Click Look now. Returns what the window says while it works and what the status line says then."""
        told, forward = [], pop.js
        pop.js = lambda method, *args: (told.extend(args if method == "busy" else ()), forward(method, *args))[1]
        try:
            js("el('lookAgain').click(); true")
            wait(lambda: told[-1:] == [""] and js("!working") and js("el('settingsStatus').textContent") == app.status, 40)
        finally:
            pop.js = forward
        return [*filter(None, told), app.status]

    extra = home / "more-applications"
    extra.mkdir(exist_ok=True)
    folders, known = list(app.catalog.prefs["folders"]), list(app.packs.rows)
    found = [Path(os.environ["XDG_DATA_HOME"]) / f"applications/bitest-look-{name}.desktop" for name in ("Deck", "Font")]

    def install(file, name):
        file.write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true --{name}\nIcon=applications-graphics\n")
    # What GitHub has, or why it can't say.
    offered, asked, native_run = [], [], app.packs.run

    def answer(action, *args):
        if action != "refresh":
            return native_run(action, *args)
        asked.append({entry.craft for entry in app.catalog.entries.values()})
        if isinstance(offered[-1], Exception):
            raise offered[-1]
        return offered[-1]
    looking = "Looking for icon packs…"
    app.packs.run = answer
    try:
        app.refresh()
        offered.append(known)
        nothing = look()
        # Two apps and a pack that nobody had, and one with an update: the apps are there before the packs are asked for.
        for file, name in zip(found, ("DeckCraft", "FontCraft")):
            install(file, name)
        one = next(row for row in known if row["Status"] == "Download" and row["CanApps"] and not row.get("Expanded"))
        offered.append([fixture_pack("New")] + [dict(row, Status="Update available") if row is one else row for row in known])
        both = look()
        counted = js("[model.settings.apps, model.settings.packs, el('appsHint').textContent]")
        listed = [len(js("model.apps.filter((one) => !one.dev)")), js("model.packs.length") - 1]
        fresh = sorted(app.catalog.prefs["freshPacks"]) == sorted([one["ID"], "Craft-Icons-Bitest/New"])
        nothing_more = look()
        ok = (nothing == nothing_more == [looking, "No new apps or packs."] and both == [looking, "Found 2 new apps, 1 new pack and an update for 1 pack."] and
              {"DeckCraft", "FontCraft"} <= asked[1] and not {"DeckCraft", "FontCraft"} & asked[0] and fresh and
              counted == [*listed, f"{listed[0]} apps and {listed[1]} packs. BetterIcon also looks by itself."] and page() == "settings")
        check(ok, SETTINGS_TITLES[8] + ("" if ok else f"; {nothing}, {both}, {nothing_more}, {counted}, {listed}, {fresh}, {asked}"))
        found[1].unlink()
        app.refresh()
        install(found[1], "FontCraft")
        offered.append(ValueError(NO_HOST))
        away = "Couldn’t look for icon packs: BetterIcon couldn’t reach GitHub. Check your internet connection, then choose Look now again."
        with_app, without = look(), look()
        ok = (with_app == [looking, "Found 1 new app. " + away] and without == [looking, away] and
              js("model.packs.some((one) => one.id === 'Craft-Icons-Bitest/New')"))
        check(ok, SETTINGS_TITLES[9] + ("" if ok else f"; {with_app}, {without}"))
    finally:
        app.packs.run = native_run
        for file in found:
            file.unlink(missing_ok=True)
        app.packs.use_catalog(known)
        app.catalog.update(freshPacks=[])
        app.refresh()
    install(extra / "bitest-look-Deck.desktop", "DeckCraft")
    status = app.status
    cancelled = use_chooser()
    js("el('addFolder').click(); true")
    kept = wait(lambda: cancelled["done"] and not pop.native, 15) and app.catalog.prefs["folders"] == folders and app.status == status
    picked = use_chooser(extra)
    js("el('addFolder').click(); true")
    added = wait(lambda: picked["done"] and not pop.native and str(extra) in app.catalog.prefs["folders"], 15)
    named = js("""!el('folderRow').hidden && el('folderName').textContent === 'Another apps folder' &&
        el('addFolder').textContent === 'Add…' && el('folderHint').textContent === 'Also look for apps in a folder you choose.'""")
    said = [app.status, js("el('settingsStatus').textContent")]
    app.catalog.update(folders=folders)
    (extra / "bitest-look-Deck.desktop").unlink()
    app.refresh()
    again = use_chooser(extra)
    js("el('addFolder').click(); true")
    wait(lambda: again["done"] and not pop.native and app.status != said[0], 15)
    said.append(app.status)
    ok = (kept and added and named and cancelled["title"] == picked["title"] == "Choose an applications folder" and
          picked["kind"] == "select-folder" and not cancelled["late"] and not picked["late"] and
          said == ["Found 1 new app.", "Found 1 new app.", "No new apps in that folder."] and page() == "settings" and pop.win.get_visible())
    check(ok, SETTINGS_TITLES[10] + ("" if ok else f"; cancelled {cancelled}, kept {kept}, chosen {picked}, added {added}, {named}, {said}"))
    app.catalog.update(folders=folders)
    app.refresh()
    extra.rmdir()
    hidden = list(app.catalog.prefs["hidden"])
    kept = (app.catalog.prefs["selected"], app.catalog.prefs.get("fileSelected"), app.catalog.prefs.get("appliedPack"))
    spare = [pack.id for pack in sorted(app.packs.all.values(), key=lambda pack: pack.order)
             if not pack.personal and pack.id != DEFAULT_ID and not pack.expanded and pack.id not in kept]
    row = "[el('removedRow').hidden, el('removedHint').textContent, model.settings.removedPacks, model.settings.packs]"
    seen = []
    # A pack that is no longer there and an expanded one, whose switch is off, are not among those that can come back.
    unseen = ["Craft-Icons-Bitest/Gone", next(pack.id for pack in app.packs.all.values() if pack.expanded)]
    for removed in ([], unseen, spare[:1] + unseen, spare[:2]):
        app.catalog.update(hidden=removed)
        app.render()
        seen.append(js(row))
        if not seen[-1][0]:
            js("el('showRemoved').click(); true")
            wait(lambda: app.catalog.prefs["hidden"] == [] and js("el('removedRow').hidden"))
            seen.append([js("el('settingsStatus').textContent"), js("model.settings.packs")])
    all_of = seen[0][3]
    ok = ([one[:3] for one in seen[:2]] == [[True, one[1], 0] for one in seen[:2]] and seen[1][3] == all_of and
          seen[2:] == [[False, "1 pack you took off the lists.", 1, all_of - 1], ["1 pack is back on the lists.", all_of],
                       [False, "2 packs you took off the lists.", 2, all_of - 2], ["2 packs are back on the lists.", all_of]] and page() == "settings")
    check(ok, SETTINGS_TITLES[11] + ("" if ok else f"; {seen}"))
    app.catalog.update(hidden=hidden)
    app.render()
    waits = js("(() => { busy('Working…'); const inert = el('settings').inert; busy(''); return inert && !el('settings').inert; })()")
    pop.hide()
    closed = wait(lambda: not pop.win.get_visible())
    pop.open()
    check(waits and closed and shown("launcher", launcher) and js("el('settings').hidden"), SETTINGS_TITLES[12])
    js("el('launcherSettings').click(); true")
    first = shown("settings", manage)
    pop.open_settings()
    wait(lambda: False, .2)
    js("el('settingsBack').click(); true")
    check(first and shown("launcher", launcher), f"{SETTINGS_TITLES[13]}: {pop.bounds()}, {page()}")
    pop.hide()
    app.catalog.update(sizes={"launcher": [300, 240], "manage": list(manage)})
    pop.open()
    small = shown("launcher", (300, 240))
    fits = js("""(() => {
        showShortcut('Ctrl+Alt+Shift+A (unavailable)');
        const r = (id) => el(id).getBoundingClientRect(), s = r('launcherShortcut'), g = r('launcherSettings'), grid = r('apps');
        const foot = el('launcherShortcut').parentElement.getBoundingClientRect(), range = document.createRange();
        range.selectNodeContents(el('launcherShortcut'));
        const lines = [...range.getClientRects()].filter((line) => line.width > 0);
        const beside = lines.filter((line) => line.bottom > g.top + 1 && line.top < g.bottom - 1);
        const ok = Math.abs(foot.right - g.right - 6) < 1 && g.bottom <= innerHeight && g.top >= grid.bottom - 1 && s.left >= 0 &&
            s.right <= innerWidth && s.bottom <= innerHeight && grid.bottom <= s.top + 1 && beside.length > 0 &&
            beside.every((line) => line.right + 4 <= g.left);
        showShortcut(model.shortcut);
        return ok;
    })()""")
    check(small and fits, f"{SETTINGS_TITLES[14]}: {pop.bounds()}")
    pop.hide()
    wait(lambda: not pop.win.get_visible())
    app.catalog.update(sizes=sizes)


FRESH_TITLES = (
    "a new pack and one with an update come into the open window by themselves, without the busy bar and without a word: the chosen packs "
    "stay, nothing is downloaded, and both lists have a dot",
    "the open list says New beside a pack that has come, and opening it takes its dot away for good, while a list with another new pack "
    "keeps its dot until it is opened",
    "a new list waits while a menu, a pack list, a dialog, the editor, a message, work or downloads are under way, and comes once that is over",
    "packs the user took off the lists and expanded ones without their switch don't count as new, also once they are in the lists, and "
    "neither do those of the first list there is",
    "a pack that has a new ID stays chosen and applied on both sides and is not new again",
    "an app that ArtCraft's published list adds has its tile by itself, with the list that came with it",
    "a pack list that somebody else had read again meanwhile, as after a download, marks what is new in it too",
    "a further update of a pack is new once the one before it was downloaded")


@group(*FRESH_TITLES)
def fresh_lists(app, js):
    """Pack lists that keep themselves up to date. Manage Icons is open. The helper's answers about GitHub are the checks' own."""
    import catalog as module
    pop, native_run = app.popup, app.packs.run
    # What was published since, and what has another state than the helper says.
    news, states, asked, sent = [], {}, [], []
    prefs = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected", "appliedPack", "fileApplied", "hidden")}
    status, forward = app.status, pop.js

    def run(action, *args):
        asked.append(action)
        if action == "check-updates":
            return dict(revision="e" * 40, baseline="f" * 64, count=len(news) + len(states))
        rows = native_run("list" if action == "refresh" else action, *args)
        return [*news, *(dict(row, Status=states.get(row["ID"], row["Status"])) for row in rows)]

    def look(seconds=10):
        """One regular check. Returns whether what it found has been taken in."""
        app.look_for_packs()
        return wait(lambda: not app.pack_check_active, 10) and wait(lambda: app.new_list is None, seconds)

    def fresh():
        return Catalog().prefs.get("freshPacks")

    def dots():
        return js("['packs', 'filePacks'].map((id) => el(id).classList.contains('fresh'))")

    def row(pack):
        """What stands at the end of a pack's row in the open list."""
        return js(f"[...el('packOptions').children].find((one) => one.dataset.id === {json.dumps(pack)})?.lastElementChild.textContent.trim() || null")
    both, files, updated = "Craft-Icons-Bitest/Both", "Craft-Icons-Bitest/Files", next(
        pack.id for pack in app.packs.all.values() if pack.status == "Downloaded" and pack.can_apps and not pack.can_files)
    gate, widget = Event(), Path(os.environ["XDG_DATA_HOME"]) / "applications/bitest-widget.desktop"
    listed = module.published_folder(app.catalog.data) / "ArtCraftApps.json"
    lists = listed.read_bytes() if listed.is_file() else None
    app.packs.run = run
    try:
        app.catalog.update(freshPacks=[])
        look()
        news += [fixture_pack("Both"), fixture_pack("Files", CanApps=False)]
        states[updated] = "Update available"
        app.status = "Something the user did."
        app.render()
        before, prior = js("[model.pack.id, model.filePack.id, document.activeElement.id]"), len(asked)
        pop.js = lambda method, *args: (sent.append(method), forward(method, *args))[1]
        taken = look()
        pop.js = forward
        after = js("[model.pack.id, model.filePack.id, document.activeElement.id]")
        ok = (taken and before == after and app.status == "Something the user did." and "busy" not in sent and sent.count("update") == 1 and
              asked[prior:] == ["check-updates", "refresh"] and sorted(fresh()) == sorted([both, files, updated]) and dots() == [True, True] and
              js("model.packs.filter((one) => one.fresh).length") == 3)
        check(ok, FRESH_TITLES[0] + ("" if ok else f"; {taken}, {before}, {after}, {app.status!r}, {sent}, {asked[prior:]}, {fresh()}, {dots()}"))

        js("el('packs').click(); true")
        wait(lambda: fresh() == [files] and dots() == [False, True])
        wait(lambda: False, .3)
        first = [row(both), row(updated), dots(), fresh(), app.catalog.prefs["freshPacks"]]
        js("closePackPicker(); el('packs').click(); true")
        again = [row(both), row(updated)]
        js("closePackPicker(); el('filePacks').click(); true")
        wait(lambda: fresh() == [])
        other = [row(both), row(files), dots()]
        js("closePackPicker(); true")
        ok = (first == ["New", "Update available", [False, True], [files], [files]] and again == ["Download", "Update available"] and
              other == ["Download", "New", [False, False]] and look() and fresh() == [])
        check(ok, FRESH_TITLES[1] + ("" if ok else f"; {first}, {again}, {other}, {fresh()}"))

        def flag(holder, name):
            return lambda: setattr(holder, name, True), lambda: setattr(holder, name, False)
        # What is open, and what ends it.
        states.clear()
        held = {
            "menu": (lambda: js("el('packMenu').click(); true"), lambda: js("closeMenu(); true")),
            "list": (lambda: js("el('filePacks').click(); true"), lambda: js("closePackPicker(); true")),
            "shortcut": (lambda: app.action("changeHotkey", {}), lambda: js("el('hotkey').close(); true")),
            "editor": (lambda: js(menu_item("New pack…")), lambda: js("el('editor').close(); true")),
            "message": flag(pop, "native"), "review": flag(app, "reviewing"), "downloads": flag(app, "downloading"),
            "work": (lambda: (gate.clear(), app.catalog_operation("A check…", gate.wait, lambda _: None)), gate.set),
            # The window closes as the tray's menu opens.
            "tray": (lambda: app.menu(app.tray, 3, Gtk.get_current_event_time()), lambda: app.tray_menu.popdown())}
        seen = {}
        for name, (begin, end) in held.items():
            news[:] = [fixture_pack("Held " + name)]
            begin()
            wait(lambda: False, .2)
            app.look_for_packs()
            came = wait(lambda: app.new_list is not None, 10)
            wait(lambda: False, .7)
            waits = app.new_list is not None and "Craft-Icons-Bitest/Held " + name not in app.packs.all
            end()
            seen[name] = [came, waits, wait(lambda: app.new_list is None and js(f"model.packs.some((one) => one.id === 'Craft-Icons-Bitest/Held {name}')"), 4)]
        ok = all(one == [True] * 3 for one in seen.values())
        check(ok, FRESH_TITLES[2] + ("" if ok else f"; {seen}"))
        pop.open("manage")
        wait(lambda: pop.win.get_visible() and js("page") == "manage")

        app.catalog.update(freshPacks=[], hidden=["Craft-Icons-Bitest/Removed"])
        news[:] = [fixture_pack("Removed"), fixture_pack("Large Expanded", Expanded=True, CanFiles=False)]
        taken = look()
        quiet = taken and {"Craft-Icons-Bitest/Removed", "Craft-Icons-Bitest/Large Expanded"} <= set(app.packs.all) and fresh() == []
        app.catalog.update(hidden=[])
        with patch.object(app, "shows", lambda pack: True):
            app.packs.use_catalog(native_run("list"))
            later = app.take_list(app.packs.run("list"))
        # As at the first start ever, for which nothing is saved of any list.
        app.catalog.update(knownPacks=None)
        app.packs.use_catalog([*native_run("list"), fixture_pack("Third")])
        first = app.note_packs()
        ok = quiet and later == first == (0, 0) and fresh() == [] and "Craft-Icons-Bitest/Third" in Catalog().prefs["knownPacks"]
        check(ok, FRESH_TITLES[3] + ("" if ok else f"; {taken}, {fresh()}, {later}, {first}"))

        news[:] = [fixture_pack("Both", "Downloaded")]
        look()
        app.catalog.update(freshPacks=[], selected=both, fileSelected=both, appliedPack=both, fileApplied=both)
        news[:] = [fixture_pack("Renamed", "Downloaded", PreviousIDs=[both])]
        taken, renamed = look(), "Craft-Icons-Bitest/Renamed"
        seen = [Catalog().prefs[name] for name in ("selected", "fileSelected", "appliedPack", "fileApplied", "freshPacks")]
        ok = taken and seen == [renamed] * 4 + [[]] and js("[model.pack.id, model.filePack.id]") == [renamed] * 2
        check(ok, FRESH_TITLES[4] + ("" if ok else f"; {taken}, {seen}"))
        app.catalog.update(**prefs)

        news.clear()
        widget.write_text("[Desktop Entry]\nType=Application\nName=WidgetCraft\nExec=/usr/bin/true\nIcon=applications-graphics\n")
        app.refresh()
        none = js("model.apps.some((one) => one.craft === 'WidgetCraft')")
        listed.parent.mkdir(parents=True, exist_ok=True)
        listed.write_text(json.dumps([*json.loads(lists or b"[]"), {"Name": "WidgetCraft"}]))
        taken = look()
        shown = js("model.apps.some((one) => one.craft === 'WidgetCraft')")
        check(taken and not none and shown, FRESH_TITLES[5] + ("" if taken and not none and shown else f"; {taken}, {none}, {shown}"))

        news[:] = [fixture_pack("Beside")]
        app.relist()
        app.render()
        ok = fresh() == ["Craft-Icons-Bitest/Beside"] and dots() == [True, True]
        check(ok, FRESH_TITLES[6] + ("" if ok else f"; {fresh()}, {dots()}"))

        name, seen = "Craft-Icons-Bitest/Again", []
        app.catalog.update(freshPacks=[])
        for state in ("Downloaded", "Update available"):
            news[:] = [fixture_pack("Again", state)]
            look()
        seen.append(fresh())
        app.packs_seen("apps")
        look()
        seen.append(fresh())
        # The click on it in the list downloads the update.
        with patch.object(app.packs, "acquire", lambda key: [fixture_pack("Again", "Downloaded"), *native_run("list")]), \
                patch.object(app.packs, "verify", lambda rows: None):
            app.select_pack(name, "files")
            wait(lambda: not app.catalog_busy, 20)
        seen += [app.packs.all[name].status, fresh()]
        look()
        seen.append(fresh())
        ok = seen == [[name], [], "Downloaded", [], [name]]
        check(ok, FRESH_TITLES[7] + ("" if ok else f"; {seen}"))
        app.catalog.update(fileSelected=prefs["fileSelected"])
    finally:
        pop.js, pop.native, app.reviewing, app.downloading = forward, False, False, False
        gate.set()
        wait(lambda: not app.catalog_busy, 10)
        app.packs.run = native_run
        widget.unlink(missing_ok=True)
        if lists is None:
            listed.unlink(missing_ok=True)
        else:
            listed.write_bytes(lists)
        app.catalog.update(**{**prefs, "hidden": prefs["hidden"] or [], "freshPacks": []})
        app.packs.use_catalog(app.packs.run("list"))
        app.status = status
        app.refresh()


@group("the web UI loads WebP")
def web_webp(app, js):
    """A WebP file served to the page through BetterIcon's artwork scheme."""
    art = home / "web-ui.webp"
    art.write_bytes(WEBP["A2"])
    url = app.art(art)
    js("(() => { window.webpProbe = new Image(); window.webpProbe.src = " + json.dumps(url) + "; return true; })()")
    loaded = wait(lambda: js("window.webpProbe.complete && window.webpProbe.naturalWidth > 0"), 15)
    width = js("window.webpProbe.naturalWidth")
    art.unlink()
    check(loaded and width == 32, "the web UI loads WebP")


def big_webp(path, side=2048):
    """A large lossy WebP of noise, made with libwebp's encoder, whose conversion takes a while."""
    import ctypes
    lib = ctypes.CDLL("libwebp.so.7")
    lib.WebPEncodeRGBA.argtypes = [ctypes.c_char_p, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_float,
                                   ctypes.POINTER(ctypes.POINTER(ctypes.c_ubyte))]
    lib.WebPEncodeRGBA.restype = ctypes.c_size_t
    lib.WebPFree.argtypes = [ctypes.c_void_p]
    output = ctypes.POINTER(ctypes.c_ubyte)()
    size = lib.WebPEncodeRGBA(os.urandom(side * side * 4), side, side, side * 4, 50.0, ctypes.byref(output))
    try:
        path.write_bytes(ctypes.string_at(output, size))
    finally:
        lib.WebPFree(output)
    return path


@group("saving and importing a WebP pack keeps the main loop running")
def webp_main_loop(app):
    """Saving a pack from the editor and importing a ZIP convert WebP on the worker, so the window keeps drawing."""
    folder = home / "webp-main-loop"
    folder.mkdir()
    big = big_webp(folder / "PhotoCraft.webp")
    archive = zipped(folder / "Big WebP.zip", {"PhotoCraft.webp": big.read_bytes()})
    previous = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected")}
    before = set(app.packs.all)
    ticks, results = [], []

    def tick():
        ticks.append(time.monotonic())
        return True

    def timed(start):
        wait(lambda: not app.catalog_busy, 60)
        ticks[:] = [time.monotonic()]
        source = GLib.timeout_add(10, tick)
        began = time.monotonic()
        start()
        busy = app.catalog_busy
        done = wait(lambda: not app.catalog_busy, 120)
        GLib.source_remove(source)
        ticks.append(time.monotonic())
        results.append((busy, done, time.monotonic() - began, max(b - a for a, b in zip(ticks, ticks[1:]))))
    try:
        app.files, app.unlisted, app.editing, app.editing_group = {"PhotoCraft": big}, {}, None, "apps"
        timed(lambda: app.action("savePack", dict(name="Big WebP", author="Fixture")))
        # file_routes goes through the chooser itself. Only the import is timed here.
        with patch.object(app, "choose_file", lambda *args, **kwargs: archive):
            timed(lambda: app.action("import", {"zip": True}))
        made = [app.packs.all[key] for key in set(app.packs.all) - before]
        stored = [png_pixbuf(pack.icons["PhotoCraft"].read_bytes()).get_width() for pack in made]
    finally:
        for key in set(app.packs.all) - before:
            app.packs.remove(app.packs.all[key])
        app.catalog.update(**previous)
        app.render()
        shutil.rmtree(folder)
    ok = (len(results) == 2 and all(busy and done and gap < 0.25 and took > 2 * gap for busy, done, took, gap in results)
          and stored == [2048, 2048])
    check(ok, "saving and importing a WebP pack keeps the main loop running" +
          ("" if ok else f"; {[(b, d, round(t, 3), round(g, 3)) for b, d, t, g in results]}, stored {stored}"))


@group("the window before Apply lists each file type outside the list with all its globs, after the others, and counts them all",
       "editing a personal pack in the editor keeps its art for the file types outside the list")
def unlisted_review(app, settle, js, answer_review, reviewed, texts, lists):
    """The catch-all through the app: the review of a personal pack whose import opted in, and its editor."""
    photo = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications/org.artcraft.PhotoCraft.desktop"
    previous = app.catalog.prefs.get("fileSelected")
    folder = home / "unlisted-review"
    folder.mkdir()
    types = Unlisted(photo)
    key, text, rows, kept = None, "", [], False
    try:
        key = app.packs.import_from(zipped(folder / "Explicit.zip", {
            "FileTypes/TextureCraft-files.png": png_square(64, 0x40a060ff)}))
        app.catalog.update(fileSelected=key)
        app.render()
        asked = len(reviewed)
        answer_review(Gtk.ResponseType.CANCEL)
        js("el('applyFiles').click();true")
        if wait(lambda: len(reviewed) == asked + 1 and not app.popup.native, 30):
            text, rows = texts[-1], [row[1] for row in lists[-1]]
        app.editor("edit", app.packs.all[key], "files")
        app.action("savePack", dict(name="Explicit edited", author="Fixture"))
        wait(lambda: not app.catalog_busy and not app.popup.modal, 60)
        edited = app.packs.all.get(key)
        kept = bool(edited and edited.name == "Explicit edited" and edited.unlisted.get("TextureCraft"))
    finally:
        app.catalog.update(fileSelected=previous)
        if key in app.packs.all:
            app.packs.remove(app.packs.all[key])
        types.close()
        shutil.rmtree(folder)
        settle()
        app.render()
    ok = (rows[-2:] == sorted([UNLISTED_LABEL, f"{UNLISTED_MAGIC} (by content)"]) and
          text == f"{len(rows)} file types get its icons. You can put the original ones back at any time.")
    check(ok, "the window before Apply lists each file type outside the list with all its globs, after the others, and counts them all" +
          ("" if ok else f"; {text!r}, {rows}"))
    check(kept, "editing a personal pack in the editor keeps its art for the file types outside the list")


SCROLL_TITLES = (
    "in all 20 color schemes a scroll bar's thumb stays at least 1.5:1 from its track and from the backgrounds a bar "
    "lies on, at rest, under the pointer and while dragged, and stands out more with each, where WebKitGTK's own "
    "shading of the thumb would not",
    "on Linux the page draws its own scroll bars and leaves scrollbar-color alone: a pack list's bar takes 12 px "
    "beside the rows, with the thumb in Clay Light's color on the list's own background",
    "under the pointer the thumb takes the scheme's second color and the bar shows its track",
    "while it is held the thumb takes the scheme's third color, and dragging it scrolls the list",
    "let go and left, the thumb is back in its resting color and the pack list is still open",
    "with the page's own scroll bars every control of Manage Icons is where WebKitGTK's overlay bars had it: only "
    "the previews and the settings make room for a bar, and no pack name or menu row wraps",
    "after a change of scheme a drawn scroll bar takes the new scheme's colors, at rest and under the pointer",
    "under the pointer the track's color stays inside the pack list's rounded corners")
LAUNCHER_SCROLL_TITLE = ("the smallest Launcher scrolls more apps than it shows with every tile where WebKitGTK's "
                         "overlay bar had it, and draws its own scroll bar beside them")
# The page with its own scroll bars, as the Linux app marks it, or with WebKitGTK's overlay bars, as without the mark.
OWN_BARS = ("delete document.documentElement.dataset.gtk;true", "document.documentElement.dataset.gtk = 'true';true")


def beyond_corners(right, top, bottom, radius, border):
    """The pixels inside a rounded box's border at its two right corners that lie wholly outside the curve its
    contents follow: what a square corner of a scroll bar would cover."""
    inner, x = radius - border, right - radius
    found = []
    for y, rows in ((top + radius, range(top + border, top + radius)),
                    (bottom - radius, range(bottom - radius, bottom - border))):
        for px in range(x, right - border):
            for py in rows:
                dy = y - py - 1 if py < y else py - y
                if ((px - x) ** 2 + dy ** 2) ** 0.5 > inner + 0.25:
                    found.append((px, py))
    return found


def drawn_thumb(pop, x, top, bottom, shade):
    """A scroll bar's thumb in the window's column x, while it is drawn in that color: (the color beside it, its first
    row, its rows), or None."""
    shot = Gdk.pixbuf_get_from_window(pop.win.get_window(), 0, 0, *pop.win.get_size())
    column = ["#%02x%02x%02x" % rgba(shot, x, row)[:3] for row in range(top, bottom)]
    rows = [row for row, color in enumerate(column) if color == shade]
    if len(rows) < 20 or rows[-1] - rows[0] != len(rows) - 1:
        return None
    return max(set(column) - {shade}, key=column.count, default=None), top + rows[0], len(rows)


@group(*SCROLL_TITLES)
def scroll_bars(pop, js, choose_icon):
    """The Linux window's own scroll bars, on Manage Icons in Clay Light. WebKitGTK shades a thumb that is colored
    through scrollbar-color by itself, which in these schemes hides it under the pointer or while it is dragged. So
    the page draws the bars, with the three thumb colors of the Windows app."""
    themes = json.loads((payload / "Catalog/themes.json").read_text(encoding="utf8"))
    colored = {f"{style} {mode}": colors for style, modes in themes.items() for mode, colors in modes.items()
               if style != "contrast"}
    faint = faint_thumbs(themes)
    # The same test turns WebKitGTK's own shading down in each colored scheme: its color for the pointer, or the one
    # for dragging, lands on the track.
    ok = (len(themes) == 10 and len(colored) == 18 and len(themes["contrast"]) == 2 and not faint and
          all(a < b < c for a, b, c in ([contrast(colors[state], colors["scrollTrack"]) for state in THUMB_STATES]
                                         for colors in colored.values())) and
          {entry[0] for entry in faint_thumbs(themes, webkit_shades) if entry[2] == "scrollTrack"} == set(colored))
    check(ok, SCROLL_TITLES[0] + ("" if ok else f"; too faint: {faint[:6]}"))
    clay = themes["clay"]["light"]
    js("el('packs').click();true")
    bar = js("""(() => {
        const list = el('packOptions'), box = list.getBoundingClientRect(), root = getComputedStyle(document.documentElement);
        const hex = color => '#' + color.match(/\\d+/g).slice(0, 3).map(v => Number(v).toString(16).padStart(2, '0')).join('');
        return {x: Math.round(box.right) - 7, top: Math.round(box.top) + 2, bottom: Math.round(box.bottom) - 2,
            gtk: document.documentElement.dataset.gtk, color: root.scrollbarColor || 'auto',
            beside: list.offsetWidth - list.clientWidth - 2, wide: getComputedStyle(list, '::-webkit-scrollbar').width,
            thumb: hex(getComputedStyle(list, '::-webkit-scrollbar-thumb').backgroundColor),
            shades: ['scroll-thumb', 'scroll-thumb-hot', 'scroll-thumb-pressed', 'scroll-track']
                .map(name => root.getPropertyValue('--' + name).trim()),
            edge: [box.right, box.top, box.bottom, parseFloat(getComputedStyle(list).borderTopRightRadius),
                parseFloat(getComputedStyle(list).borderRightWidth)].map(Math.round)};
    })()""")
    def thumb(shade):
        return drawn_thumb(pop, bar["x"], bar["top"], bar["bottom"], shade)
    def corners():
        shot = Gdk.pixbuf_get_from_window(pop.win.get_window(), 0, 0, *pop.win.get_size())
        return [rgba(shot, *pixel)[:3] for pixel in beyond_corners(*bar["edge"])]
    _, x, y = pop.web.get_window().get_origin()
    # A place in the window where the pointer changes nothing: the empty middle of the foot, between the version at its
    # left and the three buttons at its right.
    aside = (x + pop.win.get_size()[0] // 2, y + pop.win.get_size()[1] - 40)
    xdo("mousemove", *aside)
    rest = wait(lambda: thumb(clay["scrollThumb"])) and thumb(clay["scrollThumb"])
    ok = ((bar["gtk"], bar["color"], bar["wide"], bar["beside"]) == ("true", "auto", "12px", 12) and
          bar["shades"] == [clay[state] for state in THUMB_STATES] + [clay["scrollTrack"]] and
          bar["thumb"] == clay["scrollThumb"] and rest and rest[0] == clay["surface"])
    check(ok, SCROLL_TITLES[1] + ("" if ok else f"; {bar}, {rest}"))
    start = js("el('packOptions').scrollTop")
    xdo("mousemove", x + bar["x"], y + rest[1] + rest[2] // 2)
    hot = wait(lambda: thumb(clay["scrollThumbHot"])) and thumb(clay["scrollThumbHot"])
    check(hot and hot[0] == clay["scrollTrack"], SCROLL_TITLES[2])
    lit = corners()
    xdo("mousedown", 1)
    try:
        held = wait(lambda: thumb(clay["scrollThumbPressed"])) and thumb(clay["scrollThumbPressed"])
        xdo("mousemove", x + bar["x"], y + rest[1] + rest[2] // 2 + 25)
        check(held and wait(lambda: (thumb(clay["scrollThumbPressed"]) or held)[1] > held[1] and
                            js("el('packOptions').scrollTop") > start), SCROLL_TITLES[3])
    finally:
        xdo("mouseup", 1)
    xdo("mousemove", *aside)
    check(wait(lambda: thumb(clay["scrollThumb"])) and js("!el('packOptions').hidden && el('packHover').hidden"),
          SCROLL_TITLES[4])
    # WebKit paints a bar over its scroller's rounded corners. The track's color, which the bar shows under the
    # pointer, must leave the pixels there as they are without it.
    dim = corners()
    ok = bool(lit) and all(abs(a - b) <= 2 for one, other in zip(lit, dim) for a, b in zip(one, other))
    check(ok, SCROLL_TITLES[7] + ("" if ok else f"; {lit}, without the pointer {dim}"))
    js("closePackPicker();true")

    # Such a bar takes 12 px beside what it scrolls, where WebKitGTK's own lay over it. The page keeps that strip free
    # at all times and takes it from the space on the right, so nothing moves when a bar appears.
    def looks(own):
        js(OWN_BARS[own])
        page = js("""[...document.querySelectorAll('#popup *')].filter(e => !e.closest('[hidden]')).map(e => {
            const box = e.getBoundingClientRect();
            return [e.id || (typeof e.className === 'string' && e.className) || e.tagName, box.left, box.top, box.width, box.height];
        })""")
        rows = []
        for button in ("packs", "filePacks"):
            js(f"closePackPicker();el('{button}').click();true")
            rows.append(js("[...el('packOptions').children].map(row => row.offsetHeight)"))
        js("closePackPicker();el('brand').click();true")
        rows.append(js("[...el('menu').children].map(row => [row.offsetWidth, row.offsetHeight])"))
        js("closeMenu();true")
        return page, rows
    try:
        own, overlay = looks(True), looks(False)
    finally:
        again = looks(True)
    room = {"preview": 12, "filePreview": 12, "settings": -12}
    moved = [(mine, theirs) for mine, theirs in zip(own[0], overlay[0]) if mine != theirs]
    ok = (own == again and len(own[0]) == len(overlay[0]) > 60 and own[1] == overlay[1] and len(own[1][2]) == 21 and
          sorted(mine[0] for mine, _ in moved) == sorted(room) and
          all(mine[:3] + mine[4:] == theirs[:3] + theirs[4:] and mine[3] == theirs[3] + room[mine[0]]
              for mine, theirs in moved))
    check(ok, SCROLL_TITLES[5] + ("" if ok else f"; {moved[:6]}, rows alike {own[1] == overlay[1]}"))

    night = themes["clay"]["dark"]
    choose_icon("Clay Dark")
    wait(lambda: js("model.prefs.color==='clay' && model.prefs.variant==='dark' && model.dark===true"))
    js("el('packs').click();true")
    rest = hot = wait(lambda: thumb(night["scrollThumb"])) and thumb(night["scrollThumb"])
    if rest:
        xdo("mousemove", x + bar["x"], y + rest[1] + rest[2] // 2)
        hot = wait(lambda: thumb(night["scrollThumbHot"])) and thumb(night["scrollThumbHot"])
        xdo("mousemove", *aside)
    js("closePackPicker();true")
    check(rest and rest[0] == night["surface"] and hot and hot[0] == night["scrollTrack"], SCROLL_TITLES[6])


@group(LAUNCHER_SCROLL_TITLE)
def launcher_scroll_bar(pop, js):
    """The Launcher's grid, with twelve apps in place of the fixture's so that it scrolls."""
    js("""(() => {
        window.shownModel = model;
        betterIcon.update({...model, apps: Array.from({length: 12}, (_, i) =>
            ({...model.apps[i % model.apps.length], id: 'more' + i, name: 'App ' + (i + 1)}))});
        return true;
    })()""")
    try:
        def tiles(own):
            js(OWN_BARS[own])
            return js("""(() => {
                const grid = el('apps'), frame = grid.getBoundingClientRect();
                return [grid.scrollHeight > grid.clientHeight, grid.clientWidth, Math.round(frame.right) - 6, Math.round(frame.top),
                    Math.round(frame.bottom), getComputedStyle(document.documentElement).getPropertyValue('--scroll-thumb').trim(),
                    ...[...grid.children].map(tile => { const box = tile.getBoundingClientRect(); return [box.left, box.top, box.width, box.height]; })];
            })()""")
        own = tiles(True)
        drawn = wait(lambda: drawn_thumb(pop, own[2], own[3], own[4], own[5]))
        overlay = tiles(False)
    finally:
        js(OWN_BARS[True])
        js("betterIcon.update(shownModel);delete window.shownModel;true")
    # With its own bar the grid is 12 px wider, into the space on its right, and holds what it held.
    check(own[0] and drawn and len(own) == 18 and own[2] == overlay[2] + 12 and own[:2] + own[3:] == overlay[:2] + overlay[3:],
          LAUNCHER_SCROLL_TITLE)


def shown_dialogs(kind):
    """The visible dialogs of a class."""
    return [w for w in Gtk.Window.list_toplevels() if isinstance(w, kind) and w.get_visible()]


def press(dialog, response):
    """Press a dialog's own button. It runs from a source of its own, because a dialog can open another one before the
    click returns."""
    GLib.idle_add(lambda: dialog.get_widget_for_response(response).clicked() and False)


def use_chooser(path=None, replace=()):
    """Use the next file chooser of GTK's as a person does: go to path and press its button, or Cancel without a path.
    replace holds the answers to GTK's question whether to replace a file that is there; after a No the chooser is
    cancelled. Returns what was seen; done is set once the chooser has closed, late when none came or it got stuck."""
    seen = dict(title=None, kind=None, files=None, name=None, asked=[], done=False, late=False)
    state, answers, began = dict(question=None, pressed=False, refused=False), list(replace), time.monotonic()

    def step():
        choosers, questions = shown_dialogs(Gtk.FileChooserDialog), shown_dialogs(Gtk.MessageDialog)
        if time.monotonic() - began > 10:
            seen.update(late=True, done=True)
            for dialog in questions + choosers:
                dialog.response(Gtk.ResponseType.CANCEL)
            return False
        if not choosers:
            seen["done"] = seen["title"] is not None
            return not seen["done"]
        chooser = choosers[0]
        if seen["title"] is None:
            saving, listed = chooser.get_action() == Gtk.FileChooserAction.SAVE, chooser.get_filter()
            seen.update(title=chooser.get_title(), kind=chooser.get_action().value_nick, files=listed and listed.get_name(),
                        name=chooser.get_current_name() if saving else None)
            if path is None:
                press(chooser, Gtk.ResponseType.CANCEL)
            elif saving:
                chooser.set_current_folder(str(path.parent))
                chooser.set_current_name(path.name)
            else:
                chooser.set_filename(str(path))
        elif questions:
            if state["question"] is not questions[0]:
                state["question"] = questions[0]
                seen["asked"].append(questions[0].get_property("text"))
                state["refused"] = not (answers and answers.pop(0))
                press(questions[0], Gtk.ResponseType.CANCEL if state["refused"] else Gtk.ResponseType.ACCEPT)
        elif state["refused"]:
            state["refused"] = False
            press(chooser, Gtk.ResponseType.CANCEL)
        elif path is not None and not state["pressed"] and chooser.get_filename() == str(path):
            state["pressed"] = True
            press(chooser, Gtk.ResponseType.OK)
        return True
    GLib.timeout_add(40, step)
    return seen


def row_lines(row):
    """The labels of a row of a review: an app's name and what tells it from others, or a file type."""
    line = row.get_child()
    return [line] if isinstance(line, Gtk.Label) else line.get_children()[1].get_children()


# Each question the checks of the running app answered: its title, its buttons with their tooltips, and the one Return presses.
ASKED = []


def answer_question(label):
    """Press a button of the next question by its label. Returns what the question showed, once it came: its text, its
    buttons with their tooltips and the one Return presses."""
    seen, began = {}, time.monotonic()

    def step():
        found = shown_dialogs(Gtk.MessageDialog)
        if not found:
            return time.monotonic() - began < 15
        dialog = found[0]
        buttons = {button.get_label(): button for button in dialog.get_action_area().get_children()}
        seen.update(text=dialog.get_property("secondary-text"), default=dialog.get_default_widget().get_label(), rows=review_rows(dialog),
                    title=dialog.get_property("text"), buttons={name: button.get_tooltip_text() for name, button in buttons.items()})
        ASKED.append((seen["title"], seen["buttons"], seen["default"]))
        GLib.idle_add(lambda: buttons.get(label, buttons["Cancel"]).clicked() and False)
        return False
    GLib.timeout_add(40, step)
    return seen


def review_rows(dialog):
    """The apps or file types of a review as its list shows them: [(the reason over them, the name, the line under it, the tooltip, which is
    the same wherever the pointer rests on the row, what a screen reader says)]. [] for another question."""
    area = next((part for part in dialog.get_message_area().get_children() if isinstance(part, Gtk.ScrolledWindow)), None)
    rows = area.get_child().get_child() if area is not None and isinstance(area.get_child(), Gtk.Viewport) else None
    found, why = [], ""
    for row in rows.get_children() if isinstance(rows, Gtk.ListBox) else ():
        why = row.get_header().get_text() if row.get_header() is not None else why
        lines = row_lines(row)
        name, *under = [line.get_text() for line in lines]
        tips = {part.get_tooltip_text() for part in (row, *lines)} - {None}
        found.append((why, name, "".join(under), " and ".join(sorted(tips)), row.get_accessible().get_name()))
    return found


def answers(*labels):
    """Answer the questions that come, each by the button with the next of labels. Returns what each showed, as it comes: its
    title, its text, the apps of a review, its buttons and the one Return presses."""
    seen, wanted, began, last = [], list(labels), time.monotonic(), [None]

    def step():
        found = shown_dialogs(Gtk.MessageDialog)
        if not wanted or time.monotonic() - began > 30:
            return False
        if found and found[0] is not last[0]:
            dialog = last[0] = found[0]
            buttons = {button.get_label(): button for button in dialog.get_action_area().get_children()}
            default = dialog.get_default_widget()
            seen.append(dict(title=dialog.get_property("text"), text=dialog.get_property("secondary-text"),
                             apps=[row[1] for row in review_rows(dialog)], buttons=sorted(buttons),
                             default=default.get_label() if default else None))
            ASKED.append((seen[-1]["title"], {name: button.get_tooltip_text() for name, button in buttons.items()}, seen[-1]["default"]))
            button = buttons.get(wanted.pop(0)) or dialog.get_widget_for_response(Gtk.ResponseType.CANCEL)
            GLib.idle_add(lambda: button.clicked() and False)
        return True
    GLib.timeout_add(40, step)
    return seen


ROUTE_TITLES = (
    "Import from ZIP and Import from folder each open GTK's file chooser: Cancel changes nothing, and what is chosen the "
    "next time is imported and selected",
    "a ZIP and a folder that can't be imported are refused on the status line with the cause, and the packs and their files "
    "stay as they were",
    "Choose in the pack editor opens the file chooser, which names the app and lists icon artwork: Cancel leaves the row as it is, and "
    "artwork chosen the next time stands in the row and in the saved pack",
    "an error of the file chooser or of the artwork chosen shows in the pack editor, not on the status line behind it, "
    "until other artwork is chosen",
    "a pack opened for editing again shows the names of the files its artwork came from, and Saved artwork for one that "
    "was saved without them, and its rows name the apps as people do",
    "Edit icon in pack on an app's tile in a pack's preview opens the file chooser, which names the app and the pack, or the copy of "
    "a downloaded one, and the artwork then stands in the editor of the chosen pack, which is not changed before it is saved",
    "Export ZIP saves an app pack and a file type pack where the file chooser says, and GTK asks before a file is "
    "replaced: Cancel keeps the file and Replace writes it",
    "artwork whose file name is no UTF-8 is chosen in the pack editor and saved, and its folder is imported, and the window "
    "shows a name for both")


@group(*ROUTE_TITLES)
def file_routes(app, js):
    """Each way to a file or a folder from the window, through GTK's real dialogs. Manage Icons is open."""
    pop, folder = app.popup, home / "routes"
    folder.mkdir()
    previous = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected")}
    before, status = set(app.packs.all), app.status
    drawing, another, broken = (folder / name for name in ("My drawing.png", "Another.png", "Broken.png"))
    drawing.write_bytes(png_square(64, 0x2060c0ff))
    another.write_bytes(png_square(64, 0xc06020ff))
    broken.write_bytes(b"no image")

    def route(start, path=None, replace=()):
        """Set a route off in the page and use the chooser it opens."""
        seen = use_chooser(path, replace)
        js(start)
        return seen if wait(lambda: seen["done"] and not pop.native and not app.catalog_busy, 30) else dict(seen, late=True)

    def item(label):
        return f"[...el('menu').querySelectorAll('button')].find(b => b.textContent.trim() === '{label}').click(); true"

    def context(place):
        return ("(() => { const at = " + place + ", box = at.getBoundingClientRect(); at.dispatchEvent(new MouseEvent("
                "'contextmenu', {bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8})); })();")

    def row(craft):
        return js(f"el('file-{craft}').textContent")

    def choose(craft):
        return f"[...el('assignments').children].find(r => r.contains(el('file-{craft}'))).children[2].click(); true"

    def close_editor():
        js("el('editor').close(); true")
        return wait(lambda: not pop.modal and js("!el('editor').open"))
    try:
        meta = json.dumps(dict(Format="BetterIcon.IconPack", Version=1, Name="Shared pack", Author="Somebody"))
        shared = zipped(folder / "Shared.zip", {"PhotoCraft.png": drawing.read_bytes(), "FileTypes/pcraft.png": another.read_bytes(),
                                                "bettericon-pack.json": meta})
        unpacked = folder / "Unpacked pack"
        (unpacked / "FileTypes").mkdir(parents=True)
        (unpacked / "PhotoCraft.png").write_bytes(drawing.read_bytes())
        (unpacked / "FileTypes/pcraft.png").write_bytes(another.read_bytes())
        seen = []
        for label, source in (("From ZIP…", shared), ("From folder…", unpacked)):
            packs = set(app.packs.all)
            app.status = ""
            cancelled = route(menu_item("Import…", label))
            same = set(app.packs.all) == packs and app.status == "" and js("!working && !el('editor').open")
            picked = route(menu_item("Import…", label), source)
            key = app.catalog.prefs["selected"]
            seen.append((cancelled["title"], cancelled["kind"], cancelled["late"] or picked["late"], same, len(set(app.packs.all) - packs),
                         app.packs.all[key].name, js("model.pack.title"), js("model.status")))
        want = [("Import icon pack", "open", False, True, 1, "Shared pack", "Shared pack / Somebody (personal)", "Icon pack imported."),
                ("Import icon folder", "select-folder", False, True, 1, "Unpacked pack", "Unpacked pack (personal)", "Icon pack imported.")]
        check(seen == want, ROUTE_TITLES[0] + ("" if seen == want else f"; {seen}"))
        imported = app.catalog.prefs["selected"]
        number = zipped(folder / "Number.zip", {"PhotoCraft.png": drawing.read_bytes(),
                                                "bettericon-pack.json": json.dumps(dict(json.loads(meta), Author=5))})
        (folder / "Bad folder").mkdir()
        (folder / "Bad folder/PhotoCraft.png").write_bytes(drawing.read_bytes())
        (folder / "Bad folder/CraftAnything.svg").write_bytes(b"<svg")
        files, seen = stored_files(app.packs), []
        for label, source in (("From ZIP…", number), ("From folder…", folder / "Bad folder")):
            late = route(menu_item("Import…", label), source)["late"]
            seen.append((late, js("el('status').textContent"), js("!working"), app.catalog.prefs["selected"] == imported,
                         stored_files(app.packs) == files))
        want = [(False, text, True, True, True) for text in (
            "The pack’s description, bettericon-pack.json, is damaged. Get a new copy of the pack.",
            "Craft Anything: The SVG file is damaged or incomplete.")]
        check(seen == want, ROUTE_TITLES[1] + ("" if seen == want else f"; {seen}"))

        app.status = ""
        app.render()
        js(menu_item("New pack…"))
        wait(lambda: js("el('editor').open"))
        first = route(choose("PhotoCraft"))
        kept = row("PhotoCraft")
        second = route(choose("PhotoCraft"), drawing)
        chosen = row("PhotoCraft")
        # The chooser itself fails, then the artwork can't be read.

        def failing(*_):
            raise OSError(errno.EIO, os.strerror(errno.EIO), str(folder))
        with patch.object(desktop, "chooser_filter", failing):
            js(choose("FilmCraft"))
            wait(lambda: js("el('editorError').textContent") != "", 5)
        errors = [js("el('editorError').textContent")]
        third = route(choose("FilmCraft"), broken)
        errors.append(js("el('editorError').textContent"))
        js("el('packName').value = 'Route pack'; el('author').value = 'Fixture'; el('savePack').click(); true")
        wait(lambda: not app.catalog_busy and js("el('editorError').textContent") != "", 15)
        errors += [js("el('editorError').textContent"), js("el('editor').open"), js("el('status').textContent")]
        fourth = route(choose("FilmCraft"), another)
        errors.append(js("el('editorError').textContent"))
        js("el('savePack').click(); true")
        saved = wait(lambda: not app.catalog_busy and js("!el('editor').open && model.pack.title === 'Route pack / Fixture (personal)'"), 15)
        pack = app.packs.all[app.catalog.prefs["selected"]]
        ok = (not first["late"] and not second["late"] and first["title"] == "Choose artwork for PhotoCraft" and first["kind"] == "open" and
              first["files"] == "Icon artwork" and
              kept == "Not assigned" and chosen == drawing.name and saved and js("model.status") == "Icon pack saved." and
              pack.icons["PhotoCraft"].read_bytes() == drawing.read_bytes())
        check(ok, ROUTE_TITLES[2] + ("" if ok else f"; {first}, {second}, {kept!r}, {chosen!r}, saved {saved}, {js('model.status')!r}"))
        want = [f"{os.strerror(errno.EIO)}: {folder}", "", "The image could not be opened.", True, "", ""]
        ok = errors == want and not third["late"] and not fourth["late"] and pack.icons["FilmCraft"].read_bytes() == another.read_bytes()
        check(ok, ROUTE_TITLES[3] + ("" if ok else f"; {errors}"))

        def edited():
            js(context("el('packs')") + item("Edit pack…"))
            wait(lambda: js("el('editor').open"))
            return [row(craft) for craft in ("PhotoCraft", "FilmCraft", "GridCraft")]
        names = edited()
        labels = js("[...el('assignments').children].map(r => r.firstChild.textContent)")
        close_editor()
        record = app.packs.store / (pack.id.split("/")[1] + ".json")
        stored = json.loads(record.read_text())
        stored.pop("names", None)
        record.write_text(json.dumps(stored))
        app.packs.reload()
        app.render()
        unnamed = edited()
        close_editor()
        ok = (names == [drawing.name, another.name, "Not assigned"] and unnamed == ["Saved artwork", "Saved artwork", "Not assigned"] and
              {"ArtCraft Launcher", "Craft Anything", "PhotoCraft", ".psb (PhotoCraft)"} <= set(labels) and
              not {"ArtCraftLauncher", "CraftAnything"} & set(labels))
        check(ok, ROUTE_TITLES[4] + ("" if ok else f"; {names}, {unnamed}, {labels[:4]}"))

        seen = []
        whole = record.read_bytes()
        size = pop.bounds()[2:]
        for grid, tab in (("preview", "manage"),):
            js(f"el('{tab}Tab').click(); true")
            wait(lambda: js("page") == tab)
            tile = context(f"[...el('{grid}').children].find(t => t.dataset.craft === 'PhotoCraft')") + item("Edit icon in pack…")
            cancelled = route(tile)
            closed = js("!el('editor').open") and not pop.modal
            picked = route(tile, another)
            opened = wait(lambda: js("el('editor').open"))
            seen.append((cancelled["title"], cancelled["late"] or picked["late"], closed, opened, js("el('editorTitle').textContent"),
                         js("el('packName').value"), row("PhotoCraft"), row("FilmCraft"), close_editor(), record.read_bytes() == whole))
        js("el('manageTab').click(); true")
        wait(lambda: js("page") == "manage" and pop.bounds()[2:] == size)
        want = [("Edit PhotoCraft’s icon in Route pack", False, True, True, "Edit icon pack", "Route pack", another.name, "Saved artwork", True, True)]
        chosen, published = app.catalog.prefs["selected"], next(one for one in app.packs.all.values() if one.status == "Downloaded" and
                                                                "PhotoCraft" in one.icons and not one.rooted)
        app.catalog.update(selected=published.id)
        app.render()
        seen.append(route(context("[...el('preview').children].find(t => t.dataset.craft === 'PhotoCraft')") + item("Edit icon in pack…"))["title"])
        want.append(f"Edit PhotoCraft’s icon in a copy of {published.name}")
        app.catalog.update(selected=chosen)
        app.render()
        check(seen == want, ROUTE_TITLES[5] + ("" if seen == want else f"; {seen}"))

        seen = []
        app.catalog.update(selected=imported, fileSelected=imported)
        app.render()
        for picker in ("packs", "filePacks"):
            target = folder / f"Exported from {picker}.zip"
            start = context(f"el('{picker}')") + item("Export ZIP…")
            cancelled = route(start)
            new = route(start, target)
            members = sorted(zipfile.ZipFile(target).namelist()) if target.is_file() else None
            told = js("model.status")
            target.write_text("mine")
            refused = route(start, target, [False])
            held = target.read_text(errors="replace") == "mine"
            replaced = route(start, target, [True])
            again = zipfile.is_zipfile(target) and sorted(zipfile.ZipFile(target).namelist()) == members
            seen.append((cancelled["title"], cancelled["kind"], cancelled["name"], any(s["late"] for s in (cancelled, new, refused, replaced)),
                         members, told, new["asked"], [target.name in text for text in refused["asked"]], held,
                         len(replaced["asked"]), again))
        want = [("Export icon pack", "save", "Unpacked pack.zip", False, ["FileTypes/pcraft.png", "PhotoCraft.png", "bettericon-pack.json"],
                 f"Exported Exported from {picker}.zip.", [], [True], True, 1, True) for picker in ("packs", "filePacks")]
        check(seen == want, ROUTE_TITLES[6] + ("" if seen == want else f"; {seen}"))

        old = old_names(folder, drawing.read_bytes())
        js(menu_item("New pack…"))
        wait(lambda: js("el('editor').open"))
        seen = [route(choose("PhotoCraft"), old)["late"], row("PhotoCraft")]
        js("el('packName').value = 'Old names'; el('savePack').click(); true")
        seen.append(wait(lambda: not app.catalog_busy and js("!el('editor').open && model.pack.title === 'Old names (personal)'"), 10) or
                    js("el('editorError').textContent"))
        if pop.modal:
            close_editor()
        seen += [route(menu_item("Import…", "From folder…", files=True), old.parent)["late"], js("el('status').textContent"), js("model.pack.title")]
        want = [False, "PhotoCraft Entw\ufffdrfe.png", True, False, "Icon pack imported.", "Entw\ufffdrfe (personal)"]
        check(seen == want, ROUTE_TITLES[7] + ("" if seen == want else f"; {seen}"))
    finally:
        if pop.modal:
            close_editor()
        app.catalog.update(**previous)
        for key in set(app.packs.all) - before:
            app.packs.remove(app.packs.all[key])
        app.status = status
        app.render()
        shutil.rmtree(folder)


REVIEW_TITLES = (
    "a review longer than the screen lies inside the work area with its title, its explanation and both buttons in view",
    "its list has the keyboard: the arrow and page keys, Home and End and the wheel go from the first entry to the last",
    "Escape in that list cancels the review, and every entry and record stays as it was",
    "the Restore review and both reviews of file icons do the same, with what they say in view",
    "Return in that list does what the window asks: every entry it lists is given the pack's icon, and then its own back")


def review_parts(dialog):
    """(whether a review lies inside the work area of its monitor, whether its title, its text and both buttons are in it
    as a whole, its scrolling list or None)."""
    window = dialog.get_window()
    work, frame = Gdk.Display.get_default().get_monitor_at_window(window).get_workarea(), window.get_frame_extents()
    title, text, *rest = dialog.get_message_area().get_children()
    buttons = [dialog.get_widget_for_response(response) for response in (Gtk.ResponseType.CANCEL, Gtk.ResponseType.OK)]
    width, height = dialog.get_size()

    def whole(widget):
        place, size = widget.translate_coordinates(dialog, 0, 0), widget.get_allocation()
        return widget.get_mapped() and min(place) >= 0 and place[0] + size.width <= width and place[1] + size.height <= height
    return (work.x <= frame.x and work.y <= frame.y and frame.x + frame.width <= work.x + work.width and
            frame.y + frame.height <= work.y + work.height), all(map(whole, (title, text, *buttons))), rest[0] if rest else None


def look_at_review(start, last, close="Escape", every=False):
    """Open a long review with start, go to both ends of its list with real keys, with every also by the arrow and page
    keys and the real wheel, and end it with a key. Returns what was seen. last is what the end of the list must hold."""
    seen = dict(opened=False)

    def key(name, times=1):
        # GTK glides to where a key leads, so each press waits for the one before.
        for _ in range(times):
            xdo("key", name)
            wait(lambda: False, .25)

    def look(dialog):
        seen["inside"], seen["whole"], area = review_parts(dialog)
        seen.update(text=dialog.get_property("secondary-text"), default=dialog.get_default_widget().get_label())
        if area is None:
            dialog.response(Gtk.ResponseType.CANCEL)
            return
        view, reach = area.get_child(), area.get_vadjustment()
        rows = view.get_child().get_children()
        names = [row_lines(row)[0] for row in rows]
        cut = [name.get_text() for name in names if name.get_mapped() and name.get_layout().is_ellipsized()]

        def shows(row):
            _, y = row.translate_coordinates(view.get_child(), 0, 0)
            return reach.get_value() <= y and y + row.get_allocated_height() <= reach.get_value() + reach.get_page_size()
        top, bottom = rows[0], rows[-1]
        ways = {"focus": dialog.get_focus() is top, "first": shows(top) and not shows(bottom), "last": names[-1].get_text() == last,
                "whole names": not cut or cut[:3]}
        # The pointer goes to the list's middle, in the pixels of the screen: without a window manager, as on the small
        # screens, the window under it has the keys.
        scale, (x, y), place, size = dialog.get_scale_factor(), dialog.get_position(), area.translate_coordinates(dialog, 0, 0), area.get_allocation()
        xdo("mousemove", (x + place[0] + size.width // 2) * scale, (y + place[1] + size.height // 2) * scale)
        key("End")
        ways["End"] = shows(bottom)
        key("Home")
        ways["Home"] = shows(top)
        if every:
            pages = int(reach.get_upper() / reach.get_page_increment()) + 1
            key("Down")
            ways["Down"] = dialog.get_focus() is rows[1]
            key("Next", pages)
            ways["Page Down"] = shows(bottom)
            key("Prior", pages)
            ways["Page Up"] = shows(top)
            xdo("click", "--repeat", 120, "--delay", 3, 5)
            ways["wheel down"] = wait(lambda: shows(bottom), 3)
            xdo("click", "--repeat", 120, "--delay", 3, 4)
            ways["wheel up"] = wait(lambda: shows(top), 3)
        seen["ways"] = ways
        key(close)

    began = time.monotonic()

    def poll():
        found = shown_dialogs(Gtk.MessageDialog)
        if not found:
            return time.monotonic() - began < 15
        seen["opened"], dialog = True, found[0]
        # The dialog itself goes once this returns: it runs inside the dialog's loop.
        dialog.connect("response", lambda _, response: seen.setdefault("response", int(response)))
        try:
            wait(lambda: False, .4)
            look(dialog)
        except Exception as exc:  # noqa: BLE001 - a dialog left open would stop the run
            seen["error"] = repr(exc)
        if not wait(lambda: "response" in seen, 3):
            seen["stuck"] = True
            dialog.response(Gtk.ResponseType.CANCEL)
        return False
    GLib.timeout_add(100, poll)
    start()
    return seen


def scrolls(seen):
    """Whether look_at_review found everything in order."""
    return (seen["opened"] and seen.get("inside") and seen.get("whole") and seen.get("default") in ("Apply", "Restore") and "stuck" not in seen and
            "error" not in seen and set(seen.get("ways", {"none": False}).values()) == {True})


def many_entries(folder, count):
    """Desktop entries of copies of PhotoCraft, each with a name of its own. Returns the last one's name."""
    folder.mkdir()
    for number in range(count):
        (folder / f"org.artcraft.PhotoCraft-{number:03d}-with-a-long-file-name.desktop").write_text(
            f"[Desktop Entry]\nType=Application\nName=PhotoCraft {number:03d}\nExec=/usr/bin/true\nIcon=applications-graphics\n")
    return f"PhotoCraft {count - 1:03d}"


def file_reviews(app):
    """Both reviews of file icons over more file types than a screen holds, cancelled. The types are made up, so nothing
    would be written for them."""
    rows = {f"application/x-bitest-{n:03d}": dict(label=f".bitest{n:03d}, .bitestmore{n:03d}", app="TextureCraft",
                                                  suffixes=[f".bitest{n:03d}", f".bitestmore{n:03d}"]) for n in range(300)}
    labels = sorted(row["label"] for row in rows.values())
    with patch.object(app.projects, "targets", lambda *_, **__: (rows, [".gltf, .glb", ".pdf"])), \
            patch.object(app.projects, "previewed", lambda ready: [".png", ".jpg"] if ready else []), \
            patch.object(app.projects, "restorable", lambda: labels):
        return [look_at_review(lambda: app.review_files(False), ".pdf"), look_at_review(lambda: app.review_files(True), labels[-1])]


FILE_REVIEW_TEXTS = ["300 file types get its icons. You can put the original ones back at any time. Files shows previews instead of these icons "
                     "for .png and .jpg.", "300 file types get their own icons back."]


@group(*REVIEW_TITLES)
def long_reviews(app, js, settle):
    """The reviews of more changes than the screen holds, opened by the window's own buttons. Manage Icons is open."""
    pop, folder, count = app.popup, home / "a folder with quite a long name, for a long review", 40
    previous = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected", "folders", "appliedPack", "appliedArt", "restored")}
    status, key = app.status, app.packs.save("Long review", "Fixture", {"PhotoCraft": png_square(64, 0x2080c0ff),
                                                                        ".pcraft": png_square(64, 0xc08020ff)})
    last = many_entries(folder, count)

    def entries():
        return {path.name: path.read_bytes() for path in sorted(folder.iterdir())}, app.icons.file.read_bytes() if app.icons.file.is_file() else None

    def apply():
        js("el('apply').click(); true")

    def restore():
        js(menu_item("Restore app defaults…"))
    try:
        app.catalog.update(selected=key, fileSelected=key, folders=[str(folder)])
        app.refresh()
        settle()
        before = entries()
        first = look_at_review(apply, last, every=True)
        escaped = wait(lambda: not pop.native, 10) and entries() == before
        listed = first.get("text")
        # PhotoCraft itself is among them.
        ok = bool(first["opened"] and first.get("inside") and first.get("whole") and first.get("default") == "Apply" and
                  listed == f"{count + 1} of your apps get its icons. You can put the original ones back at any time.")
        check(ok, REVIEW_TITLES[0] + ("" if ok else f"; {first}"))
        ok = scrolls(first)
        check(ok, REVIEW_TITLES[1] + ("" if ok else f"; {first}"))
        ok = escaped and app.catalog.prefs.get("appliedPack") == previous["appliedPack"]
        check(ok, REVIEW_TITLES[2] + ("" if ok else f"; {escaped}, {app.catalog.prefs.get('appliedPack')}"))
        accepted = look_at_review(apply, last, "Return")
        wait(lambda: not pop.native and not app.catalog_busy, 20)
        settle()
        applied, themed = entries(), app.status
        third = look_at_review(restore, last)
        kept = wait(lambda: not pop.native, 10) and entries() == applied
        record = app.projects.record.read_bytes() if app.projects.record.is_file() else None
        files = file_reviews(app)
        untouched = (app.projects.record.read_bytes() if app.projects.record.is_file() else None) == record
        ok = scrolls(third) and kept and all(map(scrolls, files)) and [seen["text"] for seen in files] == FILE_REVIEW_TEXTS and untouched
        check(ok, REVIEW_TITLES[3] + ("" if ok else f"; {third}, kept {kept}, {files}, untouched {untouched}"))
        restored = look_at_review(restore, last, "Return")
        wait(lambda: not pop.native and not app.catalog_busy, 20)
        settle()
        themed_all = sum(b"/applied/" in data for data in applied[0].values()) == count
        ok = (scrolls(accepted) and scrolls(restored) and themed_all and themed == f"{count + 1} apps have Long review’s icons." and
              app.status == f"{count + 1} apps have their own icons back." and
              entries()[0] == before[0] and json.loads(app.icons.file.read_text()) == {})
        check(ok, REVIEW_TITLES[4] + ("" if ok else f"; {accepted}, {restored}, {themed!r}, {app.status!r}, all themed {themed_all}"))
    finally:
        if app.icons.file.is_file() and json.loads(app.icons.file.read_text()):
            with patch.object(app, "confirm", lambda *_: True):
                app.review(True, None)
        app.catalog.update(**previous)
        app.packs.remove(app.packs.all[key])
        shutil.rmtree(folder)
        app.catalog.discover()
        settle()
        app.status = status
        app.render()


# A refused connection for the catalog helper, which takes its proxy from the environment.
NO_NETWORK = dict(HTTPS_PROXY="http://127.0.0.1:1", HTTP_PROXY="http://127.0.0.1:1", NO_PROXY="", no_proxy="")


@contextmanager
def without_network():
    kept = dict(os.environ)
    os.environ.update(NO_NETWORK)
    try:
        yield
    finally:
        os.environ.clear()
        os.environ.update(kept)


def pick(pack, group):
    """What clicks a pack in its list, also the one that is chosen already."""
    return (f"el('{'filePacks' if group == 'files' else 'packs'}').click(); [...el('packOptions').children].find("
            f"row => row.dataset.id === {json.dumps(pack)}).click(); true")


PLAIN_TITLES = (
    "without a connection, choosing an app pack or a file type pack that isn't on the computer says in plain words what "
    "failed and what to do, keeps the choice and ends the wait, and only the log has the technical text",
    "so does Look now in Settings",
    "a download or a look that fails for another cause is told in the same way, and nobody is told to choose a pack again that "
    "was withdrawn")


@group(*PLAIN_TITLES)
def plain_failures(app, js):
    """Downloads and looks for packs that fail, chosen in the window. Manage Icons is open."""
    previous, status = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected")}, app.status
    absent = {group: next(pack for pack in sorted(app.packs.all.values(), key=lambda pack: pack.order)
                          if pack.status == "Download" and (pack.can_files if group == "files" else pack.can_apps)) for group in ("apps", "files")}
    log = Tee(sys.stderr)

    def told(start):
        app.status = ""
        app.render()
        js(start)
        wait(lambda: app.catalog_busy, 2)
        ended = wait(lambda: not app.catalog_busy and js("!working"), 60)
        return ended, js("el('status').textContent"), js("el('settingsStatus').textContent") == js("el('status').textContent"), \
            {name: app.catalog.prefs.get(name) for name in previous} == previous

    network = "BetterIcon couldn’t reach GitHub. Check your internet connection, then "

    def helper(action, *args):
        """The catalog helper itself, in the place of the checks' answers."""
        return Packs.run(app.packs, action, *args)
    try:
        with patch.object(sys, "stderr", log), without_network(), patch.object(app.packs, "run", helper):
            chosen = [told(pick(absent[group].id, group)) for group in ("apps", "files")]
            js("window.betterIcon.settings('manage'); true")
            looked = told("el('lookAgain').click(); true")
            js("el('settingsBack').click(); true")
        technical = log.text()
        want = [(True, f"Couldn’t download {absent[group].model()['title']}: {network}choose the pack again.", True, True) for group in ("apps", "files")]
        ok = chosen == want and "raw.githubusercontent.com" in technical and "127.0.0.1:1" in technical
        check(ok, PLAIN_TITLES[0] + ("" if ok else f"; {chosen}"))
        want = (True, f"Couldn’t look for icon packs: {network}choose Look now again.", True, True)
        check(looked == want, PLAIN_TITLES[1] + ("" if looked == want else f"; {looked}"))

        def failing(message):
            def fail(*_, **__):
                raise ValueError(message)
            return fail
        with patch.object(app.packs, "acquire", failing("Artwork service returned HTTP 404")):
            other = [told(pick(absent["apps"].id, "apps"))]
        with patch.object(app.packs, "run", failing("The published pack list was incomplete")):
            other.append(told("el('lookAgain').click(); true"))
        with patch.object(app.packs, "acquire", failing("This pack is no longer available to download")):
            other.append(told(pick(absent["apps"].id, "apps")))
        want = [(True, f"Couldn’t download {absent['apps'].model()['title']}: GitHub answered with HTTP 404. Choose the pack again to retry.", True, True),
                (True, "Couldn’t look for icon packs: the published pack list was incomplete. Choose Look now again to retry.", True, True),
                (True, f"Couldn’t download {absent['apps'].model()['title']}: this pack is no longer available to download.", True, True)]
        # So does the outcome of the offer's downloads.
        other.append(desktop.download_summary(1, 2, [("Ink", "this pack is no longer available to download")], False))
        want.append("Downloaded 1 of 2 icon packs. Couldn’t download Ink: this pack is no longer available to download.")
        check(other == want, PLAIN_TITLES[2] + ("" if other == want else f"; {other}"))
    finally:
        app.catalog.update(**previous)
        app.status = status
        app.render()


MEND_TITLES = (
    "after an app pack, a file type pack or the original icons of either were chosen the status line is empty, whatever it said before",
    "without a connection, choosing a downloaded pack whose artwork was damaged selects it, names what is left out and "
    "says that choosing it again while online repairs it",
    "chosen again while online it fetches the damaged files alone, leaves nothing out, and the window draws them",
    "a personal pack with a missing image names the item and says that editing the pack fixes it, and the others show in "
    "the window",
    "the pack editor names the item whose artwork is gone, and new artwork chosen there mends the pack")


@group(*MEND_TITLES)
def mended_packs(app, js):
    """Damaged artwork of packs chosen in the window. Manage Icons is open."""
    key, folder = "Craft-Icons-Komplett/Standard", home / "mended"
    previous, status = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected")}, app.status

    def choose(pack, group):
        app.status = "What was told before."
        app.render()
        js(pick(pack, group))
        wait(lambda: app.catalog_busy, 2)
        wait(lambda: not app.catalog_busy and js("!working"), 60)
        return js("el('status').textContent")

    def drawn(grid):
        return wait(lambda: js(f"[...el('{grid}').querySelectorAll('img')].every(i => i.complete && i.naturalWidth > 0)"), 15)
    made = None
    try:
        made = app.packs.save("Missing image", "Fixture", {"PhotoCraft": png_square(64, 0x30a0c0ff), "ArtCraftLauncher": png_square(64, 0xa030c0ff)})
        seen = [(choose(pack, group), app.catalog.prefs["fileSelected" if group == "files" else "selected"] == pack)
                for pack, group in ((made, "apps"), (DEFAULT_ID, "apps"), (key, "files"), (DEFAULT_ID, "files"))]
        check(seen == [("", True)] * 4, MEND_TITLES[0] + ("" if seen == [("", True)] * 4 else f"; {seen}"))
        downloads = app.packs.cache / "downloads"
        files = {app_key: Path(path) for app_key, path in app.packs.all[key].app_files.items()}
        chosen = choose(key, "files")
        # What was published under which name, from the download's receipt.
        rows = [line.split("\t") for line in (app.packs.cache / "acquired" / hashlib.sha256(key.encode()).hexdigest()).read_text().splitlines()[1:]]
        source = {file: path for _, file, path, _ in rows}
        whole, states = {}, {name: path.stat().st_mtime_ns for name, path in files.items()}
        for name in sorted(files)[:2]:
            path = files[name]
            whole[name] = path.read_bytes()
            place = folder / source["/".join(path.relative_to(downloads).parts[1:])]
            place.parent.mkdir(parents=True, exist_ok=True)
            place.write_bytes(whole[name])
            # Its header is whole, so only a look at all of it tells.
            path.write_bytes(whole[name][:len(whole[name]) // 2])
        with without_network():
            offline = choose(key, "files")
        left = (sorted(app.packs.all[key].app_files), app.catalog.prefs["fileSelected"] == key, js("model.filePreview.length"), drawn("filePreview"),
                sorted(app.packs.all[key].lost["app_files"]))
        others = sorted(set(files) - set(whole))
        ok = (chosen == "" and left == (others, True, len(others), True, sorted(whole)) and
              offline == f"Left out: {', '.join(name + ' files' for name in whole)}. " + C2 +
              " Choose the pack again while you are online to repair it.")
        check(ok, MEND_TITLES[1] + ("" if ok else f"; {chosen!r}, {offline!r}, {left}"))
        os.environ["BETTERICON_PACK_SOURCE"] = str(folder)
        try:
            online = choose(key, "files")
        finally:
            del os.environ["BETTERICON_PACK_SOURCE"]
        now = {name: Path(path) for name, path in app.packs.all[key].app_files.items()}
        ok = (online == "" and now == files and all(files[name].read_bytes() == data for name, data in whole.items()) and
              all(files[name].stat().st_mtime_ns == states[name] for name in others) and js("model.filePreview.length") == len(files) and
              drawn("filePreview"))
        check(ok, MEND_TITLES[2] + ("" if ok else f"; {online!r}, {sorted(now)}"))
        app.packs.all[made].icons["ArtCraftLauncher"].unlink()
        missing = choose(made, "apps")
        strip = app.packs.preview(app.packs.all[made])
        shown = js("model.preview.map(p => p.name)"), drawn("preview"), js("!el('apply').disabled"), bool(strip) and Path(strip).is_file()
        ok = (missing == "Left out: ArtCraft Launcher. The saved artwork is missing or damaged. Edit the pack to choose new artwork." and
              shown == (["PhotoCraft"], True, True, True))
        check(ok, MEND_TITLES[3] + ("" if ok else f"; {missing!r}, {shown}"))
        drawing = folder / "New launcher.png"
        drawing.write_bytes(png_square(64, 0x30c0a0ff))
        app.editor("edit")
        wait(lambda: js("el('editor').open"))
        told = js("[el('editorError').textContent, el('file-ArtCraftLauncher').textContent, el('file-PhotoCraft').textContent]")
        seen = use_chooser(drawing)
        js("[...el('assignments').children].find(r => r.contains(el('file-ArtCraftLauncher'))).children[2].click(); true")
        wait(lambda: seen["done"] and not app.popup.native, 15)
        told += js("[el('editorError').textContent, el('file-ArtCraftLauncher').textContent]")
        js("el('savePack').click(); true")
        wait(lambda: not app.catalog_busy and js("!el('editor').open"), 15)
        pack = app.packs.all[made]
        ok = (told == ["Left out: ArtCraft Launcher. The saved artwork is missing or damaged. Choose new artwork.", "Missing or damaged",
                       "Saved artwork", "", "New launcher.png"] and pack.left_out["apps"] == {} and sorted(pack.icons) == ["ArtCraftLauncher", "PhotoCraft"] and
              pack.icons["ArtCraftLauncher"].read_bytes() == drawing.read_bytes() and js("model.status") == "Icon pack saved.")
        check(ok, MEND_TITLES[4] + ("" if ok else f"; {told}, {pack.left_out}, {js('model.status')!r}"))
    finally:
        if app.popup.modal:
            js("el('editor').close(); true")
            wait(lambda: not app.popup.modal)
        app.catalog.update(**previous)
        if made in app.packs.all:
            app.packs.remove(app.packs.all[made])
        app.status = status
        app.render()
        shutil.rmtree(folder, ignore_errors=True)


LOST_TITLES = (
    "Apply file icons leaves the file types whose artwork the pack has lost as they are, and its review names them",
    "the pack editor has a row for every item whose artwork is gone, an app's artwork for its other files among them, and goes on "
    "naming those without any when other artwork is chosen, in the editor or with Edit icon in pack on a tile",
    "saving another change keeps what is gone in the pack and says so, Clear takes an item out, and an image that comes back is "
    "used again",
    "artwork chosen for an app's other files mends them in the pack")


@group(*LOST_TITLES)
def lost_items(app, js, settle):
    """A personal pack that has lost images, in the window. Manage Icons is open, and no file icons are applied."""
    pop, folder, sample = app.popup, home / "lost items", home / "lost.pcraft"
    folder.mkdir()
    sample.write_bytes(SAMPLE)
    previous, status = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected", "fileApplied")}, app.status
    art = {item: png_square(64, color) for item, color in {"PhotoCraft": 0x102030ff, "FilmCraft": 0x203010ff, "GridCraft": 0x301020ff,
                                                           ".pcraft": 0x405060ff, ".scraft": 0x506040ff, "TextureCraft": 0x604050ff}.items()}
    chosen, another = folder / "Chosen.png", folder / "Another.png"
    chosen.write_bytes(png_square(64, 0x708090ff))
    another.write_bytes(png_square(64, 0x809070ff))
    gone = "The saved artwork is missing or damaged."

    def sha(data):
        return hashlib.sha256(data).hexdigest()

    def choose(group):
        js(pick(key, group))
        wait(lambda: app.catalog_busy, 2)
        wait(lambda: not app.catalog_busy and js("!working"), 30)
        return js("el('status').textContent")

    def apply_files():
        """Apply file icons from the window, accepted. Returns what its review said and the types applied then."""
        question = answer_question("Apply")
        js("el('applyFiles').click(); true")
        wait(lambda: bool(question) and not pop.native and not app.catalog_busy, 60)
        settle()
        types = json.loads(app.projects.record.read_text())["types"]
        return [row[:2] for row in question.get("rows", [])], {row["key"]: row["icon"] for row in types.values()}, gio_info(sample)

    def rows():
        return js("Object.fromEntries([...el('assignments').children].map(r => [r.firstChild.textContent, r.children[1].textContent]))")

    def press_row(label, button):
        js(f"[...el('assignments').children].find(r => r.firstChild.textContent === {json.dumps(label)}).children[{button}].click(); true")

    def assign(label, path):
        seen = use_chooser(path)
        press_row(label, 2)
        wait(lambda: seen["done"] and not pop.native, 15)
        return js("el('editorError').textContent")

    def save():
        js("el('savePack').click(); true")
        wait(lambda: not app.catalog_busy and js("!el('editor').open") and not pop.modal, 20)
        return js("model.status"), json.loads(app.packs.record(app.packs.all[key]).read_text())
    key = app.packs.save("Lost items", "Fixture", {item: data for item, data in art.items() if item != "TextureCraft"},
                         unlisted={"TextureCraft": art["TextureCraft"]})
    try:
        app.catalog.update(selected=key, fileSelected=key)
        app.render()
        before = apply_files()
        for item in ("FilmCraft", "GridCraft", ".pcraft", "TextureCraft"):
            (app.packs.images / (sha(art[item]) + ".png")).unlink()
        told = choose("files")
        after = apply_files()
        ok = (set(before[1]) == {".pcraft", ".scraft"} and "bettericon-project-pcraft-" in before[2] and after[1:] == before[1:] and
              after[0] == [("", ".scraft"), *[("Left as they are (the pack’s artwork can’t be used):", name) for name in (".pcraft", "TextureCraft files")]] and
              told == f"Left out: .pcraft, TextureCraft files. {gone} Edit the pack to choose new artwork.")
        check(ok, LOST_TITLES[0] + ("" if ok else f"; {told!r}, {before}, {after}"))
        js("send('editor', {mode: 'edit', group: 'files'}); true")
        wait(lambda: js("el('editor').open"))
        listed, lines = rows(), [js("el('editorError').textContent")]
        lines.append(assign("FilmCraft", chosen))
        listed = [listed[label] for label in ("PhotoCraft", "FilmCraft", "GridCraft", ".pcraft (PhotoCraft)", "Other TextureCraft files",
                                              "DeckCraft")] + [rows()["FilmCraft"]]
        saved = [save()]
        wait(lambda: not pop.modal)
        seen = use_chooser(another)
        js("""(() => { const at = [...el('preview').children].find(t => t.dataset.craft === 'PhotoCraft'), box = at.getBoundingClientRect();
            at.dispatchEvent(new MouseEvent('contextmenu', {bubbles: true, cancelable: true, clientX: box.left + 8, clientY: box.top + 8}));
            [...el('menu').querySelectorAll('button')].find(b => b.textContent.trim() === 'Edit icon in pack…').click(); })(); true""")
        wait(lambda: seen["done"] and not pop.native and js("el('editor').open"), 15)
        lines.append(js("el('editorError').textContent"))
        want = [f"Left out: {names}. {gone} Choose new artwork." for names in (
            "FilmCraft, GridCraft, .pcraft and 1 more", "GridCraft, .pcraft, TextureCraft files", "GridCraft, .pcraft, TextureCraft files")]
        ok = (lines == want and listed == ["Saved artwork", *["Missing or damaged"] * 4, "Not assigned", chosen.name] and
              rows()["PhotoCraft"] == another.name)
        check(ok, LOST_TITLES[1] + ("" if ok else f"; {lines}, {listed}"))
        press_row(".pcraft (PhotoCraft)", 3)
        wait(lambda: ".pcraft" not in js("el('editorError').textContent"), 3)
        lines = [js("el('editorError').textContent"), rows()[".pcraft (PhotoCraft)"], assign("Other TextureCraft files", another),
                 rows()["Other TextureCraft files"]]
        saved.append(save())
        # As from a copy of the data folder.
        (app.packs.images / (sha(art["GridCraft"]) + ".png")).write_bytes(art["GridCraft"])
        told = choose("apps")
        pack = app.packs.all[key]
        icons = [record["icons"] for _, record in saved]
        kept = {"PhotoCraft": sha(art["PhotoCraft"]), "FilmCraft": sha(chosen.read_bytes()), "GridCraft": sha(art["GridCraft"]),
                ".pcraft": sha(art[".pcraft"]), ".scraft": sha(art[".scraft"])}
        left = f"{{}} {gone} Edit the pack to choose new artwork."
        ok = (saved[0][0] == left.format("Icon pack saved. Left out: GridCraft, .pcraft, TextureCraft files.") and
              saved[1][0] == left.format("Icon pack saved. Left out: GridCraft.") and icons[0] == kept and
              icons[1] == {**{item: name for item, name in kept.items() if item != ".pcraft"}, "PhotoCraft": sha(another.read_bytes())} and
              lines[:2] == [f"Left out: GridCraft, TextureCraft files. {gone} Choose new artwork.", "Not assigned"] and
              told == "" and pack.icons["GridCraft"].read_bytes() == art["GridCraft"])
        check(ok, LOST_TITLES[2] + ("" if ok else f"; {saved}, {lines}, {told!r}"))
        ok = (lines[2:] == [f"Left out: GridCraft. {gone} Choose new artwork.", another.name] and
              [record["unlistedFiles"] for _, record in saved] == [{"TextureCraft": sha(data)} for data in (art["TextureCraft"], another.read_bytes())] and
              saved[1][1]["names"] == {"PhotoCraft": another.name, "FilmCraft": chosen.name, "*TextureCraft": another.name} and
              pack.unlisted["TextureCraft"].read_bytes() == another.read_bytes() and
              app.packs.file_summary(pack) == "1 file type, plus other TextureCraft files")
        check(ok, LOST_TITLES[3] + ("" if ok else f"; {lines}, {saved[1][1]}, {app.packs.file_summary(pack)}"))
    finally:
        if pop.modal:
            js("el('editor').close(); true")
            wait(lambda: not pop.modal)
        app.worker.submit(app.projects.restore).result(60)
        app.catalog.update(**previous)
        app.packs.remove(app.packs.all[key])
        settle()
        app.status = status
        app.render()
        sample.unlink()
        shutil.rmtree(folder)


UNUSED_APP_TITLES = (
    "Remove pack deletes a personal pack's artwork with it, but for what the last Apply recorded",
    "saving an edited pack deletes the artwork it replaced, and a pack open in the editor keeps its own",
    "the removal some time after a start takes artwork of a removed pack that was still in use then, leaves artwork BetterIcon "
    "didn't take out of use itself, and takes nothing while settings were set aside beside the ones in use")


@group(*UNUSED_APP_TITLES)
def unused_in_app(app, js, settle):
    """The removal of unused artwork as the app sets it off. The window is closed when this starts, and when it ends."""
    pop, images = app.popup, app.packs.store / "images"
    previous, status = {name: app.catalog.prefs.get(name) for name in ("selected", "fileSelected", "appliedPack", "appliedArt")}, app.status
    art = {name: png_square(64, color) for name, color in dict(photo=0x111122ff, film=0x221111ff, new=0x112211ff, stray=0x222211ff).items()}
    place = {name: images / (hashlib.sha256(data).hexdigest() + ".png") for name, data in art.items()}
    drawing = home / "Replacement.png"
    drawing.write_bytes(art["new"])
    aside = app.catalog.config.with_name("preferences.damaged.json")

    def there():
        settle()
        return sorted(name for name, path in place.items() if path.is_file())

    def sweep():
        app.swept = False
        app.sweep_packs()
        wait(lambda: app.swept, 30)
        return there()
    made = []
    try:
        pop.open("manage")
        wait(lambda: pop.win.get_visible() and js("page") == "manage")
        made.append(app.packs.save("Unused", "Fixture", {"PhotoCraft": art["photo"], "FilmCraft": art["film"]}))
        app.catalog.update(selected=made[0], appliedPack=made[0], appliedArt={"FilmCraft": str(place["film"])})
        app.render()
        before = there()
        question = answer_question("Remove pack")
        js(menu_item("Remove pack…"))
        wait(lambda: made[0] not in app.packs.all and not pop.native, 10)
        after = there()
        app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None)
        ok = before == ["film", "photo"] and after == ["film"] and question.get("default") == "Remove pack"
        check(ok, UNUSED_APP_TITLES[0] + ("" if ok else f"; {before}, then {after}, {question}"))
        made.append(app.packs.save("Edited", "Fixture", {"PhotoCraft": art["photo"], "GridCraft": art["film"]}))
        twin = app.packs.save("Twin", "Fixture", {"PhotoCraft": art["photo"], "GridCraft": art["film"]})
        app.catalog.update(selected=made[1])
        app.render()
        app.editor("edit", app.packs.all[made[1]])
        wait(lambda: js("el('editor').open"))
        # As though another pack's removal came in while the editor holds artwork that no record names any more.
        record = app.packs.store / (made[1].split("/")[1] + ".json")
        text = record.read_text()
        record.write_text(json.dumps(dict(json.loads(text), icons={"GridCraft": hashlib.sha256(art["film"]).hexdigest()})))
        app.packs.remove(app.packs.all[twin])
        app.clean_artwork()
        held = there()
        record.write_text(text)
        app.files["PhotoCraft"] = drawing
        js("el('savePack').click(); true")
        wait(lambda: not app.catalog_busy and js("!el('editor').open") and not pop.modal, 15)
        edited = there()
        ok = held == ["film", "photo"] and edited == ["film", "new"]
        check(ok, UNUSED_APP_TITLES[1] + ("" if ok else f"; in the editor {held}, after saving {edited}"))
        # An earlier version's leftover, or the artwork of a pack that was lost: nobody can tell.
        place["stray"].write_bytes(art["stray"])
        app.catalog.update(appliedPack=made[1], appliedArt={"PhotoCraft": str(place["new"]), "GridCraft": str(place["film"])})
        app.packs.remove(app.packs.all[made[1]])
        steps = [sweep()]
        app.catalog.update(appliedPack=DEFAULT_ID, appliedArt=None)
        for file in (aside, aside.with_name("preferences.json.bak")):
            file.write_text('{"appliedArt": {"PhotoCraft"')
            steps.append(sweep())
            file.unlink()
        steps.append(sweep())
        ok = steps == [["film", "new", "stray"]] * 3 + [["stray"]]
        check(ok, UNUSED_APP_TITLES[2] + ("" if ok else f"; {steps}"))
    finally:
        for file in (aside, aside.with_name("preferences.json.bak")):
            file.unlink(missing_ok=True)
        if pop.modal:
            js("el('editor').close(); true")
            wait(lambda: not pop.modal)
        app.catalog.update(**previous)
        for key in made:
            if key in app.packs.all:
                app.packs.remove(app.packs.all[key])
        for path in (*place.values(), drawing):
            path.unlink(missing_ok=True)
        app.status = status
        app.render()
        pop.hide()
        wait(lambda: not pop.win.get_visible())


START_TITLES = (
    "personal packs whose records are damaged cost only themselves: the window opens with the other pack, the status line "
    "names them, also beside what the checks after a start tell, and --quit ends BetterIcon at once",
    "with damaged settings BetterIcon starts with new ones, keeps the damaged file beside them under another name, and tells "
    "which file it is in a message and on the status line",
    "with the new settings the applied icons and their backups stay as they are, a newly installed app is given no pack, "
    "and Restore puts the original icons back",
    "the next start says nothing of it any more",
    "the message also comes when BetterIcon starts in the tray, as at login, and while it is open the window opens and "
    "--quit ends BetterIcon",
    "while the backups of the desktop entries are damaged BetterIcon starts, names the file on the status line, refuses "
    "Apply and Restore and leaves the file as it is",
    "a start that fails ends with a message that says what to do and what went wrong, and closing it ends BetterIcon with "
    "an error code",
    "--quit ends a start that failed at once, from a second process as the installer sends it",
    "a damaged part of the installed app ends the start with the message as well, and Escape closes it",
    "every review also fits on a screen of 1280 by 800 pixels and on one of 1366 by 768 at twice the scale, and its list "
    "scrolls to the end",
    "with settings that can be neither read nor renamed BetterIcon starts, and the artwork only they name outlives that whole "
    "run, also once they can be read again",
    "a start names what the chosen packs have lost since, on the status line and in the review of app icons, which leaves it as "
    "it is",
    "a copy of a downloaded pack that leaves something out names it in the editor until other artwork is chosen",
    "the first start after an update from 1.41 gives an entry with an added app's icon that only has the app's letters its own "
    "icon back, tells so on the status line and remembers the app's own entry, and the next start says nothing of it",
    "an app added in 1.41 that two programs have, one of which was updated while BetterIcon was closed, keeps its icon on both entries, and "
    "both are remembered, with the question which are meant",
    "a new version of BetterIcon can have a pack list of its own that is older than the last one: the packs and updates that were seen "
    "are not new again once they come back, and what has come with the version is new from its first start",
    "what was not opened yet stays new in the new version")


def next_message(answer):
    """Run answer(dialog) on the next message. Returns its title and text, once it came."""
    seen, began = {}, time.monotonic()

    def step():
        found = shown_dialogs(Gtk.MessageDialog)
        if not found:
            return time.monotonic() - began < 25
        seen.update(title=found[0].get_property("text"), text=found[0].get_property("secondary-text"))
        answer(found[0])
        return False
    GLib.timeout_add(40, step)
    return seen


DIALOG_SCREENS = {"1366x768 1": "on a screen of 1366 by 768 pixels", "1366x768 2": "on a screen of 1366 by 768 pixels at twice the scale",
                  "683x384 1": "under GNOME's window manager on a screen of 1366 by 768 at twice the scale, with a bar along its top"}
DIALOG_PARTS = (
    "every question and message lies inside the work area with its title and its buttons whole. A text that is too long for the screen "
    "scrolls by the keys and the wheel, and the keys answer each",
    "the list of the apps a pack has icons for lies inside the work area with its title and its buttons whole, and the keys uncheck one "
    "app and add the others",
    "the list of the apps to add lies inside the work area with its buttons whole. Return adds the one that is typed, and so does a click "
    "on Add, and Escape in the search field adds none",
    "the file chooser lies inside the work area with its buttons whole, to open a file, to choose a folder and to save a file, also when "
    "the last one was much larger, and so does GTK's question whether to replace one. The keys do all of it, and so do clicks on the buttons")


def dialog_titles(screen):
    return tuple(f"{DIALOG_SCREENS[screen]}, {part}" for part in DIALOG_PARTS)


def put_numbers(server, window, name, kind, *numbers):
    """Give a window a property that is made of numbers, as its own program would."""
    from ctypes import c_char_p, c_uint8, c_uint32, c_void_p
    change = server.lib.xcb_change_property
    change.restype, change.argtypes = c_uint32, [c_void_p, c_uint8, c_uint32, c_uint32, c_uint32, c_uint8, c_uint32, c_char_p]
    change(server.conn, 0, window, server.atom(name), server.atom(kind), 32, len(numbers), struct.pack(f"={len(numbers)}I", *numbers))
    # The server has it once it answers.
    server.read(window, name)


def top_bar(height):
    """A bar along the top of the screen that keeps its place free, as GNOME's does."""
    from switching import Server
    area = Gdk.Display.get_default().get_monitor(0)
    wide, scale = area.get_geometry().width, area.get_scale_factor()
    bar = Gtk.Window(title="Top bar", type_hint=Gdk.WindowTypeHint.DOCK, accept_focus=False)
    bar.set_size_request(wide, height)
    bar.move(0, 0)
    bar.realize()
    with Server() as server:
        put_numbers(server, bar.get_window().get_xid(), "_NET_WM_STRUT_PARTIAL", "CARDINAL", 0, 0, height * scale, 0, 0, 0, 0, 0, 0,
                    wide * scale - 1, 0, 0)
    bar.show()
    wait(lambda: area.get_workarea().y == height)
    return bar


def look_at_dialog(dialog):
    """(whether what one sees of a dialog lies inside the work area of its monitor, the names of what does not lie there as a
    whole: its buttons and, of a message, its title)."""
    window, bar = dialog.get_window(), dialog.get_titlebar()
    work, frame = Gdk.Display.get_default().get_monitor_at_window(window).get_workarea(), window.get_frame_extents()

    def within(x, y, width, height):
        return work.x <= x and work.y <= y and x + width <= work.x + work.width and y + height <= work.y + work.height
    place = (frame.x, frame.y, frame.width, frame.height)
    if bar is not None:
        # The dialog draws its own title bar, and a shadow that is a part of its window and may lie outside.
        place = (*dialog.get_position(), dialog.get_size()[0], dialog.get_size()[1] + bar.get_allocated_height())
    _, left, top = window.get_origin()

    def whole(part):
        at, size = part.translate_coordinates(dialog, 0, 0), part.get_allocation()
        return (part.get_mapped() and within(left + at[0], top + at[1], size.width, size.height) and
                size.width >= part.get_preferred_width()[0] and size.height >= part.get_preferred_height_for_width(size.width)[0])
    parts = {button.get_label(): button for response in (*Gtk.ResponseType.__enum_values__, 0, 1)
             if (button := dialog.get_widget_for_response(response)) is not None}
    if isinstance(dialog, Gtk.MessageDialog):
        parts["title"] = dialog.get_message_area().get_children()[0]
    return within(*place), [name for name, part in parts.items() if not whole(part)], len(parts)


def by_keys(start, *steps):
    """Call start, which opens a dialog, and give each dialog that is then in front to the next of these steps, which use it by
    real keys. Returns what start does, and what each step found: whether its dialog lay inside the work area and what of it was
    not whole, and more only where it was not given the keys or they got no further."""
    seen, left, used, began = [], list(steps), [None], time.monotonic()

    def front():
        found = shown_dialogs(Gtk.MessageDialog) or shown_dialogs(Gtk.Dialog)
        return found[-1] if found else None

    def turn():
        dialog = front()
        if dialog is None or dialog is used[-1]:
            return time.monotonic() - began < 40
        used.append(dialog)
        number, step, ended = len(used), left.pop(0), []
        if left:
            # The next dialog can come while this one is used, inside a loop of its own.
            GLib.timeout_add(60, turn)
        dialog.connect("response", lambda *_: ended.append(True))

        def over():
            """Whether the step got to where another dialog, or none, is in front. This one itself is there until its own loop
            goes on, and can be in front again after another."""
            return bool(ended) or front() is not dialog or len(used) > number
        wait(lambda: False, .4)
        inside, cut, parts = look_at_dialog(dialog)
        place = [inside and parts > 1, cut]
        seen.append(place)
        if Gdk.Screen.get_default().get_window_manager_name() == "unknown":
            # Nobody gives a new window the keys here.
            xdo("windowfocus", dialog.get_window().get_xid())
        if not wait(lambda: dialog.is_active(), 2):
            place.append("without the keys")
        try:
            step(dialog, over)
        except Exception as exc:  # noqa: BLE001 - a dialog left open would stop the run
            place.append(repr(exc))
        if not wait(over, 5):
            place.append("stuck")
            dialog.response(Gtk.ResponseType.CANCEL)
        return False
    GLib.timeout_add(60, turn)
    return start(), seen


def press_keys(*names, note=lambda dialog: None):
    """A step of by_keys: these keys, or text after an =, one after the other, with a look before each."""
    def step(dialog, over):
        for name in names:
            note(dialog)
            if name.startswith("="):
                xdo("type", "--delay", 8, name[1:])
            else:
                xdo("key", name)
            wait(lambda: False, .25)
    return step


def point_at(part, *then):
    """Move the pointer to the middle of a part of a dialog, and do then what more xdotool is to do."""
    dialog = part.get_toplevel()
    (_, x, y), at, size, scale = dialog.get_window().get_origin(), part.translate_coordinates(dialog, 0, 0), part.get_allocation(), dialog.get_scale_factor()
    xdo("mousemove", (x + at[0] + size.width // 2) * scale, (y + at[1] + size.height // 2) * scale, *then)


def click_on(response, *names):
    """A step of by_keys: these keys, as press_keys has them, and a click on a button with the pointer."""
    def step(dialog, over):
        press_keys(*names)(dialog, over)
        point_at(dialog.get_widget_for_response(response), "click", 1)
    return step


def choose_path(path, *names, accept=press_keys("Return")):
    """A step of by_keys for GTK's file chooser: these keys, the path, and Return or a click. Where GTK offers to complete what
    is typed, the first one only takes the offer away."""
    def step(dialog, over):
        press_keys(*names, f"={path}")(dialog, over)
        accept(dialog, over)
        if not wait(over, 1):
            accept(dialog, over)
    return step


WINDOW_MANAGERS = {"openbox": "under a window manager for X11", "mutter": "in a Wayland session under GNOME's window manager"}
WINDOW_PARTS = (
    "a tile opens its app while no window of it is open. Else it brings the window to the front, also a minimized one, and "
    "starts nothing, and BetterIcon's window goes",
    "a browser and its web app, which are one program, are open each on its own, and the tile of each brings its own window",
    "of several windows the one that was used last comes, and an app's main window before its palette. Shift with a click opens another "
    "one, and so does every click while the switch is off",
    "a developer build and its app are told apart by their programs, as their windows have the same names",
    "a window that could be another's is left alone and the app opens: a program that was started in the way of another entry, and one "
    "whose window no taskbar has. A web app without a menu entry isn't taken for its browser",
    "of an app that is there as a package and as a Flatpak, whose windows have one name, each tile brings its own window, and opens its own "
    "while only the other one is open",
    "an app comes to the front with the file chooser it has open, which is a program of the desktop's, and with the question that one asks, "
    "and isn't started again",
    "where the window manager doesn't bring the window to the front, the app is opened a moment later",
    "Manage Icons opened over the open Launcher, and the Launcher over Manage Icons, go from size to size as they were saved, with no other "
    "between them that could be taken for one the user chose")
DESKTOP_PART = "an app whose window is on another desktop is brought to the front there, and nothing starts"
WAYLAND_PART = ("an app that runs on Wayland itself, so that the X server doesn't have its window, is asked by its name on the session bus "
                "and brings the window to the front")
# A program with a window of its own. It has the names that belong to the first of its options that it is started with, notes each
# start in a file, and numbers its windows. No taskbar has the one called Tray, and the ones called Chooser are dialogs.
WINDOW_PROGRAM = r'''
import sys
name, group, title = next(names for option, names in KINDS if option in ("", *sys.argv))
with open(LOG, "a+") as file:
    file.write(title + "\n")
    file.seek(0)
    title += " " + str(file.read().split("\n").count(title))
import gi
gi.require_version("Gdk", "3.0")
gi.require_version("Gtk", "3.0")
from gi.repository import Gdk, GLib, Gtk
GLib.set_prgname(name)
Gdk.set_program_class(group)
window = Gtk.Window(title=title, default_width=260, default_height=160, skip_taskbar_hint=title.startswith("Tray "))
if title.startswith("Chooser "):
    window.set_type_hint(Gdk.WindowTypeHint.DIALOG)
    window.set_modal(True)
window.show()
if name == "font-tool":
    Gtk.Window(title="Palette", transient_for=window, type_hint=Gdk.WindowTypeHint.UTILITY, default_width=90, default_height=60).show()
Gtk.main()
'''
# A program of GTK's that runs on Wayland. It keeps one window, notes each start, and in another file whether the window is in front.
WAYLAND_PROGRAM = r'''
import sys
with open(LOG, "a") as file:
    file.write("Notes\n")
import gi
gi.require_version("Gdk", "3.0")
gi.require_version("Gtk", "3.0")
from gi.repository import Gdk, Gtk


def noted(window, event):
    with open(FRONT, "w") as file:
        file.write("yes" if event.new_window_state & Gdk.WindowState.FOCUSED else "no")


def activated(app):
    if not app.get_windows():
        window = Gtk.ApplicationWindow(application=app, title="Notes", default_width=260, default_height=160)
        window.connect("window-state-event", noted)
    app.get_windows()[0].present()


app = Gtk.Application(application_id="org.bitest.StencilCraft")
app.connect("activate", activated)
app.run(sys.argv)
'''


def window_titles(manager):
    return tuple(f"{WINDOW_MANAGERS[manager]}, {part}" for part in (*WINDOW_PARTS, WAYLAND_PART if manager == "mutter" else DESKTOP_PART))


def start_session(scenario):
    """One start of the app in a fresh private home with a D-Bus session of its own, in a child process: through its main
    loop and command line, and as the installed program where a start fails. Prints PASS and FAIL lines for the parent."""
    entry = payload / "desktop/bettericon.py"
    cat = Catalog()
    image = home / "PhotoCraft.png"
    image.write_bytes(png_square(64, 0x2090c0ff))

    def program(path, *args):
        return subprocess.Popen([sys.executable, str(path), *args], stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)

    def ended(process, seconds=8):
        """The exit code of a program, or None when it had to be stopped."""
        if wait(lambda: process.poll() is not None, seconds):
            return process.returncode
        process.kill()
        process.wait()
        return None

    def run(job, *args):
        """Start the app as its entry point does and run job(app, js) on its main loop, then quit it. Without a job
        something else ends it, and it is given up after a while. Returns (what job returned, its exit code)."""
        app, result = BetterIcon(), []

        def step():
            try:
                result.append(job(app, lambda code: script(app.popup, code)) if job else "nothing ended it")
            except Exception as exc:  # noqa: BLE001 - the check names it
                result.append(repr(exc))
            for dialog in shown_dialogs(Gtk.MessageDialog):
                dialog.response(Gtk.ResponseType.CANCEL)
            app.quit()
            return False
        GLib.timeout_add(50 if job else 12000, step)
        code = app.run(["bettericon", *args])
        return (result or [None])[0], code

    def window(app):
        return wait(lambda: app.popup is not None and app.popup.ready and app.popup.win.get_visible(), 20)

    if scenario == "packs":
        store = Packs(payload, cat.data)
        keys = {name: store.save(name, "Fixture", {"PhotoCraft": png_square(64)}) for name in ("Good", "Cut", "Empty")}
        records = {name: store.store / (key.split("/")[1] + ".json") for name, key in keys.items()}
        records["Cut"].write_text(records["Cut"].read_text()[:90])
        records["Empty"].write_text("{}")
        cat.update(selected=keys["Good"], appliedPack=DEFAULT_ID)
        before = {name: path.read_bytes() for name, path in records.items()}

        def job(app, js):
            if not window(app):
                return "no window"
            seen = js("[model.status, model.pack.title, model.packs.filter(p => p.personal).length]")
            app.note_files("Some file icons are missing.")
            seen.append(js("model.status") == seen[0] + " Some file icons are missing.")
            app.note_files("", True)
            seen.append(js("model.status") == seen[0])
            return seen, ended(program(entry, "--quit"))
        seen, code = run(job, "--manage")
        status = seen[0][0] if isinstance(seen, tuple) else ""
        ok = (isinstance(seen, tuple) and seen[0][1:] == ["Good / Fixture (personal)", 1, True, True] and seen[1] == 0 and code == 0 and
              status.startswith("2 personal icon packs can’t be read, so they are left out: ") and "“Cut” (" in status and
              all(records[name].name in status for name in ("Cut", "Empty")) and
              {name: path.read_bytes() for name, path in records.items()} == before)
        check(ok, START_TITLES[0] + ("" if ok else f"; {seen}, exit code {code}"))
    elif scenario == "settings":
        cat.discover()
        backend = DesktopIcons(cat.data)
        backend.apply(backend.review(cat.entries, {"PhotoCraft": image}))
        key = Packs(payload, cat.data).save("Applied", "Fixture", {"PhotoCraft": image, "FilmCraft": image})
        cat.update(selected=key, appliedPack=key, appliedArt={"PhotoCraft": str(image)}, size=77)
        damaged = cat.config.read_bytes()[:60]
        cat.config.write_bytes(damaged)
        copies = {path: path.read_bytes() for path in (*backend.apps.glob("*.desktop"), backend.file)}
        aside = cat.config.with_name("preferences.damaged.json")
        told = next_message(lambda dialog: dialog.response(Gtk.ResponseType.OK))

        def job(app, js):
            if not window(app):
                return "no window"
            status = js("model.status")
            wait(lambda: bool(told) and not app.popup.native, 10)
            film = backend.apps / "FilmCraft.desktop"
            film.write_text("[Desktop Entry]\nType=Application\nName=FilmCraft\nExec=/usr/bin/true\nIcon=applications-graphics\n")
            new = film.read_bytes()
            wait(lambda: False, desktop.ENTRY_DELAY / 1000 + 1)
            for _ in range(2):
                wait(lambda: not app.reconcile_timer, 10)
                app.worker.submit(lambda: None).result(60)
                wait(lambda: False, .3)
            prefs = Catalog().prefs
            kept = {path: path.read_bytes() for path in copies} == copies and film.read_bytes() == new
            question = answer_question("Restore")
            js("el('apply').click(); true")
            wait(lambda: bool(question) and not app.popup.native, 10)
            left = json.loads(backend.file.read_text())
            film.unlink()
            return status, prefs, kept, question.get("buttons"), left, [path.exists() for path in copies if path != backend.file]
        seen, code = run(job, "--manage")
        file = str(aside).replace(str(home), "~", 1)
        note = f"BetterIcon couldn’t read its settings, so it started with new ones. The damaged file is kept as {file}."
        ok = (isinstance(seen, tuple) and seen[0] == note and seen[1].get("size") == 48 and aside.read_bytes() == damaged and
              told.get("title") == "BetterIcon started with new settings" and f"The damaged file is kept as {file}." in told.get("text", ""))
        check(ok, START_TITLES[1] + ("" if ok else f"; {seen}, {told}"))
        ok = (isinstance(seen, tuple) and seen[1].get("appliedPack") == DEFAULT_ID and seen[2] and len(copies) == 2 and
              "Restore" in (seen[3] or {}) and seen[4] == {} and seen[5] == [False])
        check(ok, START_TITLES[2] + ("" if ok else f"; {seen}"))
        again = next_message(lambda dialog: dialog.response(Gtk.ResponseType.OK))
        seen, code = run(lambda app, js: (window(app), wait(lambda: bool(again), 2), js("model.status"), app.catalog.lost()), "--manage")
        ok = seen == (True, False, "", True)
        check(ok, START_TITLES[3] + ("" if ok else f"; {seen}, {again}"))
    elif scenario == "locked":
        # The artwork recorded at the last Apply belongs to no pack any more: the pack was edited since.
        store = Packs(payload, cat.data)
        key = store.save("Applied", "Fixture", {"PhotoCraft": image})
        applied = store.all[key].icons["PhotoCraft"]
        cat.update(selected=key, appliedPack=key, appliedArt={"PhotoCraft": str(applied)})
        store.save("Applied", "Fixture", {"PhotoCraft": png_square(64, 0xc09020ff)}, editing=key)
        saved = cat.config.read_bytes()

        def job(app, js):
            def sweep():
                app.swept = False
                app.sweep_packs()
                wait(lambda: app.swept, 30)
                app.worker.submit(lambda: None).result(60)
                return applied.is_file()
            if not window(app):
                return "no window"
            seen = [js("model.status"), app.catalog.prefs["selected"] == key, sweep()]
            cat.config.parent.chmod(0o755)
            cat.config.chmod(0o600)
            return seen + [sweep()]
        cat.config.chmod(0)
        cat.config.parent.chmod(0o555)
        try:
            seen, code = run(job, "--manage")
        finally:
            cat.config.parent.chmod(0o755)
            cat.config.chmod(0o600)
        whole = cat.config.read_bytes() == saved
        # The next start reads them, and the artwork goes once nothing names it.
        cat.update(appliedPack=DEFAULT_ID, appliedArt=None)
        later, _ = run(job, "--manage")
        ok = (isinstance(seen, list) and "BetterIcon couldn’t read its settings, so it started with new ones." in seen[0] and
              seen[1:] == [False, True, True] and code == 0 and whole and isinstance(later, list) and later[1:] == [True, False, False])
        check(ok, START_TITLES[10] + ("" if ok else f"; {seen}, exit code {code}, settings as they were {whole}, then {later}"))
    elif scenario == "lost":
        from packs import DAMAGED, Pack, nothing_lost
        store = Packs(payload, cat.data)
        key = store.save("Chosen", "Fixture", {"PhotoCraft": image, "FilmCraft": png_square(64, 0xc09020ff), ".pcraft": png_square(64, 0x60a030ff)})
        cat.update(selected=key, fileSelected=key, appliedPack=DEFAULT_ID)
        for path in (store.all[key].icons["PhotoCraft"], store.all[key].documents[".pcraft"]):
            path.unlink()
        entries = DesktopIcons(cat.data).apps
        entries.mkdir(parents=True, exist_ok=True)
        for name in ("PhotoCraft", "FilmCraft"):
            (entries / f"{name}.desktop").write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true\nIcon=applications-graphics\n")
        photo = (entries / "PhotoCraft.desktop").read_bytes()
        fetched = Pack("Fixture/Fetched", "Fetched", "Fixture", {"FilmCraft": image}, status="Downloaded",
                       left_out={"apps": {"PhotoCraft": DAMAGED}, "files": {}}, lost={**nothing_lost(), "icons": {"PhotoCraft": None}})

        def job(app, js):
            if not window(app):
                return "no window", "no window"
            named = wait(lambda: "Left out" in app.status and js("model.status") == app.status, 20)
            status = app.status
            app.note_files("Some file icons are missing.")
            beside = js("model.status") == status + " Some file icons are missing."
            question = answer_question("Apply")
            js("el('apply').click(); true")
            wait(lambda: bool(question) and not app.popup.native and " has " in app.status, 15)
            # The shared system folder has a PhotoCraft too.
            apps = list(dict.fromkeys(row[:2] for row in question.get("rows", [])))
            start = [named, status, beside, apps, app.status, (entries / "PhotoCraft.desktop").read_bytes() == photo]
            with patch.object(BetterIcon, "pack", fetched), patch.object(BetterIcon, "file_pack", fetched):
                copy = [app.chosen_left_out()]
                app.editor("customize", fetched)
                wait(lambda: js("el('editor').open"))
                copy.append(js("el('editorError').textContent"))
                app.assign("PhotoCraft", image)
                copy.append(js("el('editorError').textContent"))
                js("doneDialog('editor'); true")
                wait(lambda: not app.popup.modal)
            return start, copy
        seen, code = run(job, "--manage")
        start, copy = seen if isinstance(seen, tuple) else (seen, seen)
        gone = "The saved artwork is missing or damaged. Edit the pack to choose new artwork."
        ok = start == [True, f"Chosen / Fixture (personal): Left out: PhotoCraft, .pcraft. {gone}", True,
                       [("", "FilmCraft"), ("Left as they are (the pack’s artwork can’t be used):", "PhotoCraft")],
                       "FilmCraft has Chosen’s icon. 2 apps were left as they are: PhotoCraft and PhotoCraft (the pack’s artwork can’t be used).",
                       True] and code == 0
        check(ok, START_TITLES[11] + ("" if ok else f"; {start}, exit code {code}"))
        ok = copy == ["Fetched / Fixture: Left out: PhotoCraft. The artwork file is damaged or incomplete. Choose the pack again to repair it.",
                      "Left out: PhotoCraft. The artwork file is damaged or incomplete. Choose new artwork.", ""]
        check(ok, START_TITLES[12] + ("" if ok else f"; {copy}"))
    elif scenario == "added":
        # 1.41 saved the name of an added app alone, and gave its icon to every entry with the letters of that name.
        import catalog as module
        backend = DesktopIcons(cat.data)
        files = {name: backend.apps / f"bitest-{number}.desktop" for number, name in enumerate(("Bitest Note++", "Bitest Note"))}
        backend.apps.mkdir(parents=True, exist_ok=True)
        plain = {}
        for name, path in files.items():
            path.write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true --{path.stem}\nIcon=applications-graphics\n")
            plain[name] = path.read_bytes()
            module.use_custom([name])
            cat.discover()
            backend.apply(backend.review(cat.entries, {"bitestnote": image}))
        themed = {name: path.read_bytes() for name, path in files.items()}
        module.use_custom(())
        key = Packs(payload, cat.data).save("Notes", "Fixture", {"bitestnote": image})
        cat.update(selected=key, appliedPack=key, appliedArt={"bitestnote": str(image)}, beyondArtCraft=True, customApps=["Bitest Note++"])
        cat.config.write_text(json.dumps({name: value for name, value in json.loads(cat.config.read_text()).items() if name != "addedApps"}))
        told = "Bitest Note has its own icon back: BetterIcon had taken it for Bitest Note++."

        def job(app, js):
            if not window(app):
                return "no window"
            # The first check finds out which entry is the app's, and the next one gives the other its own icon back.
            for _ in range(2):
                wait(lambda: not app.reconcile_timer, 10)
                app.worker.submit(lambda: None).result(60)
                wait(lambda: told in js("model.status"), 1.5)
            return told in js("model.status"), js("model.apps.filter((one) => one.added).map((one) => one.name)")
        seen = [run(job, "--manage"), run(job, "--manage")]
        saved = json.loads(cat.config.read_text())
        ok = (all(themed[name] != plain[name] for name in files) and seen == [((True, ["Bitest Note++"]), 0), ((False, ["Bitest Note++"]), 0)] and
              files["Bitest Note"].read_bytes() == plain["Bitest Note"] and files["Bitest Note++"].read_bytes() == themed["Bitest Note++"] and
              saved["customApps"] == ["Bitest Note++"] and saved.get("addedApps") == [
                  dict(key="bitestnote", name="Bitest Note++", ids=["bitest-0.desktop"], commands=[["/usr/bin/true", "--bitest-0"]])])
        check(ok, START_TITLES[13] + ("" if ok else f"; {seen}, {saved.get('customApps')}, {saved.get('addedApps')}"))
    elif scenario == "stale":
        # BetterIcon's copy of a system entry goes on starting the program it was made with until a check has brought it up to date, and
        # hides the system entry meanwhile.
        import catalog as module
        backend, system = DesktopIcons(cat.data), Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications/bitest-stale.desktop"
        backend.apps.mkdir(parents=True, exist_ok=True)
        old, new, copy, own = home / "stale-1.0", home / "stale-2.0", backend.apps / system.name, backend.apps / "bitest-stale-own.desktop"

        def entry(path, line):
            path.write_text(f"[Desktop Entry]\nType=Application\nName=Bitest Stale\nExec={line}\nIcon=applications-graphics\n")
        for path in (old, new):
            path.write_text("#!/bin/sh\n")
            path.chmod(0o755)
        try:
            entry(system, old)
            entry(own, "/usr/bin/true --own")
            module.use_custom(["Bitest Stale"])
            cat.discover()
            backend.apply(backend.review(cat.entries, {"biteststale": image}))
            both = copy.is_file() and all(b"/applied/" in path.read_bytes() for path in (copy, own))
            module.use_custom(())
            key = Packs(payload, cat.data).save("Stale", "Fixture", {"biteststale": image})
            cat.update(selected=key, appliedPack=key, appliedArt={"biteststale": str(image)}, beyondArtCraft=True, customApps=["Bitest Stale"])
            cat.config.write_text(json.dumps({name: value for name, value in json.loads(cat.config.read_text()).items() if name != "addedApps"}))
            entry(system, new)
            old.unlink()

            def job(app, js):
                if not window(app):
                    return "no window"
                for _ in range(3):
                    app.reconcile_files("the checks")
                    wait(lambda: not app.reconcile_timer, 10)
                    app.worker.submit(lambda: None).result(60)
                    wait(lambda: False, .3)
                return [b"/applied/" in path.read_bytes() for path in (copy, own)], str(new).encode() in copy.read_bytes()
            seen, code = run(job, "--manage")
            saved = json.loads(cat.config.read_text()).get("addedApps") or [{}]
        finally:
            system.unlink(missing_ok=True)
        ok = (both and seen == ([True, True], True) and code == 0 and len(saved) == 1 and saved[0].get("ask") is True and
              sorted(saved[0]["ids"]) == [own.name, system.name] and sorted(saved[0]["commands"]) == sorted([[str(new)], ["/usr/bin/true", "--own"]]))
        check(ok, START_TITLES[14] + ("" if ok else f"; {both}, {seen}, exit code {code}, {saved}"))
    elif scenario == "lists":
        # What the list has as BetterIcon starts, and after its first look at what is published.
        native_run, own, then, looks = Packs.run, [], [], Event()

        def answer(packs, action, *args, **more):
            if action == "check-updates":
                looks.wait(20)
                return dict(revision="e" * 40, baseline="f" * 64, count=1)
            if action == "refresh":
                own[:] = then
            rows = native_run(packs, "list" if action == "refresh" else action, *args, **more)
            return [*rows, *own] if isinstance(rows, list) else rows

        def job(opens):
            def of(app, js):
                def look():
                    fresh = sorted(key.split("/")[1] for key in Catalog().prefs.get("freshPacks", []))
                    return fresh, js("['packs', 'filePacks'].map((id) => el(id).classList.contains('fresh'))")
                if not window(app):
                    return "no window"
                seen = [look()]
                looks.set()
                wait(lambda: app.pack_check is not None and not app.pack_check_active and app.new_list is None, 20)
                wait(lambda: False, .3)
                seen.append(look())
                for picker in ("packs", "filePacks") if opens else ():
                    js(f"el('{picker}').click(); closePackPicker(); true")
                wait(lambda: False, .3)
                return [*seen, look()]
            return of

        def version(before, after, opens=False):
            """One start of a version whose own list has these packs besides the usual ones, while these are published."""
            own[:], then[:] = before, after
            looks.clear()
            return run(job(opens), "--manage")[0]
        apps = dict(CanFiles=False)
        old, night, came, waits = (fixture_pack(name, **apps) for name in ("Old", "Night", "Came", "Waits"))
        here, due = (fixture_pack("Mine", state, **apps) for state in ("Downloaded", "Update available"))
        with patch.object(Packs, "run", answer):
            first = version([old, here], [old, due, night], True)
            later = version([old, here, came], [old, due, night, came], True)
            again = version([old, here, came], [old, due, night, came, waits])
            last = version([old, here, came], [old, due, night, came, waits])
        none, dot = ([], [False, False]), [True, False]
        ok = first == [none, (["Mine", "Night"], dot), none] and later == [(["Came"], dot), (["Came"], dot), none]
        check(ok, START_TITLES[15] + ("" if ok else f"; {first}, {later}"))
        ok = again == [none, *[(["Waits"], dot)] * 2] and last[0] == (["Waits"], [False, False]) and last[1:] == [(["Waits"], dot)] * 2
        check(ok, START_TITLES[16] + ("" if ok else f"; {again}, {last}"))
    elif scenario == "message":
        def job(app, js):
            quits, quit = [], app.quit
            app.quit = lambda: quits.append(True) or quit()
            wait(lambda: bool(shown_dialogs(Gtk.MessageDialog)), 20)
            titles = [dialog.get_property("text") for dialog in shown_dialogs(Gtk.MessageDialog)]
            opened = ended(program(entry, "--manage")) == 0 and window(app) and js("page") == "manage"
            beside = len(shown_dialogs(Gtk.MessageDialog))
            return titles, opened, beside, ended(program(entry, "--quit")), bool(quits)
        seen = []
        for way in ("--tray", "--manage"):
            cat.config.parent.mkdir(parents=True, exist_ok=True)
            cat.config.write_text("[]")
            seen.append(run(job, way))
        kept = sorted(path.name for path in cat.config.parent.glob("*.damaged*"))
        ok = (seen == [((["BetterIcon started with new settings"], True, 1, 0, True), 0)] * 2 and
              kept == ["preferences.damaged-2.json", "preferences.damaged.json"])
        check(ok, START_TITLES[4] + ("" if ok else f"; {seen}, {kept}"))
    elif scenario == "backups":
        cat.discover()
        backend = DesktopIcons(cat.data)
        backend.apply(backend.review(cat.entries, {"PhotoCraft": image}))
        key = Packs(payload, cat.data).save("Chosen", "Fixture", {"PhotoCraft": png_square(64)})
        cat.update(selected=key, appliedPack=DEFAULT_ID)
        backend.file.write_bytes(backend.file.read_bytes()[:100])
        copies = {path: path.read_bytes() for path in (*backend.apps.glob("*.desktop"), backend.file)}

        def job(app, js):
            if not window(app):
                return "no window"
            named = wait(lambda: "desktop-backups.json" in app.status and js("model.status") == app.status, 20)
            texts = []
            for start in ("el('apply').click(); true", menu_item("Restore app defaults…")):
                app.status = ""
                app.render()
                js(start)
                wait(lambda: not app.catalog_busy and app.status != "", 10)
                texts.append(app.status)
            return named, texts, shown_dialogs(Gtk.MessageDialog)
        seen, code = run(job, "--manage")
        told = ("BetterIcon can’t read ~/.local/share/bettericon/desktop-backups.json, where it keeps the original icons of your apps. Until "
                "that file is repaired or a copy of it is put back, every app icon stays as it is.")
        ok = seen == (True, [told, told], []) and {path: path.read_bytes() for path in copies} == copies and code == 0
        check(ok, START_TITLES[5] + ("" if ok else f"; {seen}, exit code {code}"))
    elif scenario == "failure":
        # The installed app without its catalog helper, and with one of its lists cut short.
        def incomplete(name, without):
            folder = home / name
            folder.mkdir()
            shutil.copytree(payload / "desktop", folder / "desktop")
            for item in payload.iterdir():
                if item.name != "desktop" and not item.name.startswith(without):
                    (folder / item.name).symlink_to(item)
            return folder
        def message_of(process):
            """A program's message, (its window, its width and height), or None when none came."""
            def shown():
                return subprocess.run(["xdotool", "search", "--onlyvisible", "--pid", str(process.pid)], capture_output=True, text=True).stdout.split()
            if not wait(lambda: bool(shown()), 15):
                return None
            # It takes clicks and keys once GTK has drawn it.
            wait(lambda: False, .6)
            place = subprocess.run(["xdotool", "getwindowgeometry", "--shell", shown()[0]], capture_output=True, text=True).stdout
            return [int(re.search(rf"^{name}=(\d+)$", place, re.M)[1]) for name in ("WINDOW", "WIDTH", "HEIGHT")]
        broken = incomplete("without helper", "packstore-")
        told = next_message(lambda dialog: dialog.response(Gtk.ResponseType.CLOSE))
        with patch.object(desktop, "RES", broken):
            seen, _ = run(None, "--manage")
        first = program(broken / "desktop/bettericon.py", "--manage")
        place = message_of(first)
        if place:
            xdo("mousemove", "--window", place[0], place[1] // 2, place[2] - 20, "click", 1)
        code = ended(first)
        want = ("Open BetterIcon again. If this message comes back, install BetterIcon again. Your settings, your packs and the icons you "
                "applied stay as they are.\n\nWhat went wrong: No such file or directory: ")
        ok = (told.get("title") == "BetterIcon couldn’t start" and told["text"].startswith(want) and "packstore-" in told["text"] and
              seen is None and place is not None and code == 1)
        check(ok, START_TITLES[6] + ("" if ok else f"; {told}, {seen}, its message {place}, exit code {code}"))
        first = program(broken / "desktop/bettericon.py", "--tray")
        place = message_of(first)
        answer, code = ended(program(broken / "desktop/bettericon.py", "--quit"), 5), ended(first, 5)
        ok = place is not None and answer == 0 and code == 1
        check(ok, START_TITLES[7] + ("" if ok else f"; message at {place}, --quit gave {answer}, the first process {code}"))
        cut = incomplete("cut list", "Catalog")
        shutil.copytree(payload / "Catalog", cut / "Catalog")
        (cut / "Catalog/themes.json").write_text("{")
        first = program(cut / "desktop/bettericon.py", "--tray")
        place = message_of(first)
        if place:
            xdo("mousemove", "--window", place[0], 40, 40, "key", "Escape")
        code = ended(first)
        silent = ended(program(cut / "desktop/bettericon.py", "--quit"), 5)
        ok = place is not None and code == 1 and silent == 1 and "JSONDecodeError" in first.stderr.read()
        check(ok, START_TITLES[8] + ("" if ok else f"; message at {place}, exit code {code}, --quit {silent}"))
    elif scenario == "small":
        folder = home / "a folder with quite a long name, for a long review"
        last = many_entries(folder, 20)
        key = Packs(payload, cat.data).save("Long review", "Fixture", {"PhotoCraft": png_square(64), ".pcraft": png_square(64)})
        cat.update(selected=key, fileSelected=key, appliedPack=DEFAULT_ID, folders=[str(folder)])
        area = Gdk.Display.get_default().get_monitor(0)
        size = (area.get_geometry().width, area.get_geometry().height, area.get_scale_factor())

        def job(app, js):
            if not window(app):
                return "no window"
            return [look_at_review(lambda: js("el('apply').click(); true"), last, every=True), *file_reviews(app)]
        seen, code = run(job, "--manage")
        ok = isinstance(seen, list) and all(map(scrolls, seen))
        # The parent puts the answers for both screens together.
        print(("FITS " if ok else "FAIL " + START_TITLES[9] + "; ") + json.dumps(size) + ("" if ok else f", {seen}"), flush=True)
    elif scenario == "dialogs":
        from packs import Pack
        area = Gdk.Display.get_default().get_monitor(0)
        place, scale = area.get_geometry(), area.get_scale_factor()
        titles = dialog_titles(f"{place.width * scale}x{place.height * scale} {scale}")
        if os.environ.get("XDG_CURRENT_DESKTOP") == "GNOME":
            # GNOME has a file chooser and messages draw their own title bar.
            Gtk.Settings.get_default().set_property("gtk-dialogs-use-header", True)
            bar = top_bar(30)
        folder = home / "files"
        (folder / "a folder").mkdir(parents=True)
        for name in ("Shared pack.zip", "Taken.zip"):
            (folder / name).write_bytes(b"mine")
        names, long = [f"Bitest App {number}" for number in range(1, 14)], "A program with quite a long name that somebody gave it once 123"
        entries = DesktopIcons(cat.data).apps
        entries.mkdir(parents=True, exist_ok=True)
        for number, name in enumerate(names):
            (entries / f"bitest-dialog-{number}.desktop").write_text(
                f"[Desktop Entry]\nType=Application\nName={name}\nExec=/usr/bin/true --{number}\nIcon=applications-graphics\n")
        key = Packs(payload, cat.data).save("Many apps", "Somebody", {f"bitestapp{number}": image for number in range(1, 13)})
        cat.update(selected=key, appliedPack=DEFAULT_ID, beyondArtCraft=True)
        fetched = Pack("Fixture/Long", "A pack with a name of as many characters as a name can have, 64", "An author with a long name as well",
                       {"PhotoCraft": image}, status="Downloaded", can_files=True)

        def job(app, js):
            if not window(app):
                return "no window"
            pop, seen = app.popup, []

            def reach(dialog, wheel=None):
                """Where a text that scrolls is, from 0 to 1, or None for one that is shown whole. wheel: turned over it first, a long way
                down (5) or up (4)."""
                view = next((child for child in dialog.get_message_area().get_children() if isinstance(child, Gtk.ScrolledWindow)), None)
                if view is None:
                    return None
                if wheel:
                    point_at(view, "click", "--repeat", 80, "--delay", 3, wheel)
                    wait(lambda: False, .3)
                at = view.get_vadjustment()
                return at.get_value() / max(1, at.get_upper() - at.get_page_size())

            def read(dialog, over):
                """To the end of a text and back, a page down, and the same by the wheel. Return closes the message."""
                press_keys("End", "Home", "Next", note=lambda dialog: moved.append(reach(dialog)))(dialog, over)
                moved.extend([reach(dialog), reach(dialog, 5), reach(dialog, 4)])
                press_keys("Return")(dialog, over)
            forgotten, moved = [], []

            def forget(key):
                forgotten.append(key)
                raise ValueError("Left as it is.")
            with patch.object(app.packs, "forget", forget), patch.object(app.projects, "applied", lambda: [".pcraft"]):
                asked = by_keys(lambda: app.remove_pack(fetched), press_keys("Return"))[1]
            with patch.object(desktop, "CUSTOM", {f"long{number}": long for number in range(8)}), \
                    patch.object(desktop, "app_name", lambda key: long):
                off = by_keys(lambda: app.set_beyond(False), press_keys("Escape"))[1]
            trouble = "Failed to execute child process “/home/somebody/Applications/Some-Program-1.2.3-x86_64.AppImage” (No such file or directory). " * 9
            told = by_keys(lambda: app.tell(f"Couldn't open {long}", trouble), read)[1]
            app.notices = [("BetterIcon started with new settings", "It couldn’t read its settings file. " + trouble[:300])]
            noticed = by_keys(lambda: app.show_notices() or wait(lambda: not shown_dialogs(Gtk.MessageDialog), 12), press_keys("Escape"))

            def failed():
                dialog = desktop.start_failure(trouble)
                # Its text does not scroll, so a long cause is cut.
                cut = dialog.get_property("secondary-text").endswith("…")
                try:
                    return dialog.run() in (Gtk.ResponseType.CLOSE, Gtk.ResponseType.DELETE_EVENT) and cut
                finally:
                    dialog.destroy()
            # A start that fails has no window.
            pop.hide()
            wait(lambda: not pop.win.get_visible())
            failure = by_keys(failed, press_keys("Escape"))
            pop.open("manage")
            wait(lambda: pop.probe is None and pop.win.is_active() and pop.bounds() == pop.desired and js("document.body.dataset.page") == "manage", 10)
            messages = [*asked, *off, *told, *noticed[1], *failure[1]]
            small = place.height < 700
            seen.append([messages == [[True, []]] * 5 and forgotten == [fetched.id] and app.beyond_on() and noticed[0] and failure[0] and
                         (moved[:3] == [0, 1, 0] and 0 < moved[3] < 1 and moved[4:] == [1, 0] if small else moved == [None] * 6),
                         messages, forgotten, app.beyond_on(), noticed[0], failure[0], moved])

            labels = []
            listed = by_keys(lambda: js("el('apply').click(); true"), press_keys("space", "Return", note=lambda dialog: labels.append(
                dialog.get_widget_for_response(Gtk.ResponseType.OK).get_label())), press_keys("Escape"))[1]
            wait(lambda: not pop.native and not app.reviewing, 10)
            added = list(app.catalog.prefs["customApps"])
            seen.append([listed == [[True, []]] * 2 and labels == ["Add 12 apps", "Add 11 apps"] and sorted(added) == sorted(names[1:12]),
                         listed, labels, added])

            escaped = by_keys(app.add_from_list, press_keys("=app 13", "Escape"))[1]
            before = list(app.catalog.prefs["customApps"])
            typed = by_keys(app.add_from_list, press_keys("=app 13", "Return"))[1]
            clicked = by_keys(app.add_from_list, click_on(Gtk.ResponseType.OK, "=app 1"))[1]
            after = list(app.catalog.prefs["customApps"])
            seen.append([escaped == typed == clicked == [[True, []]] and before == added and after == [*added, names[12], names[0]],
                         escaped, typed, clicked, before, after])

            kind, zips, choose = Gtk.FileChooserAction, ["*.zip"], click_on(Gtk.ResponseType.OK)
            opened = by_keys(lambda: app.choose_file("Import icon pack", kind.OPEN, zips),
                             choose_path(folder / "Shared pack.zip", "ctrl+l", accept=choose))
            # The size of the last chooser, which GTK keeps for all programs.
            Gio.Settings.new("org.gtk.Settings.FileChooser").set_value("window-size", GLib.Variant("(ii)", (1600, 1200)))
            # Among the recent folders GTK takes no typed one.
            into = by_keys(lambda: app.choose_file("Import icon folder", kind.SELECT_FOLDER), choose_path(folder / "a folder", "alt+Home", "ctrl+l"))
            taken = choose_path(folder / "Taken.zip", "ctrl+a")
            saved = by_keys(lambda: app.choose_file("Export icon pack", kind.SAVE, zips, "Many apps.zip"), taken, press_keys("Escape"),
                            choose_path(folder / "New.zip", "ctrl+a"))
            replaced = by_keys(lambda: app.choose_file("Export icon pack", kind.SAVE, zips, "Many apps.zip"), taken, press_keys("Tab", "Tab", "Return"))
            given_up = [by_keys(lambda: app.choose_file("Import icon pack", kind.OPEN, zips), how)
                        for how in (press_keys("Escape"), click_on(Gtk.ResponseType.CANCEL))]
            files = [opened, into, saved, replaced, *given_up]
            seen.append([[one for one, _ in files] == [folder / "Shared pack.zip", folder / "a folder", folder / "New.zip", folder / "Taken.zip", None, None] and
                         [one for _, found in files for one in found] == [[True, []]] * 9, files])
            return seen
        seen, code = run(job, "--manage")
        for title, (ok, *details) in zip(titles, seen if isinstance(seen, list) else [[False, seen]] * len(titles)):
            check(ok, title + ("" if ok else f"; {details}"))
    elif scenario == "windows":
        from catalog import developer_root
        from switching import Server
        gnome = os.environ.get("XDG_CURRENT_DESKTOP") == "GNOME"
        titles, started, front, programs = window_titles("mutter" if gnome else "openbox"), home / "started", home / "front", home / "programs"
        entries, build = DesktopIcons(cat.data).apps, developer_root() / "apps/figcraft/figcraft"

        def tool(path, body, **names):
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(f"#!{sys.executable}\n" + "".join(f"{name} = {value!r}\n" for name, value in names.items()) + body)
            path.chmod(0o755)
            return path

        def entry(appid, name, line, declared=""):
            entries.mkdir(parents=True, exist_ok=True)
            (entries / (appid + ".desktop")).write_text(f"[Desktop Entry]\nType=Application\nName={name}\nExec={line}\nIcon=applications-graphics\n" +
                                                        (f"StartupWMClass={declared}\n" if declared else ""))
        browser = tool(programs / "brave", WINDOW_PROGRAM, LOG=str(started), KINDS=[
            ("--app-id=mail", ("crx_mail", "Brave-browser", "Mail")), ("--app-id=other", ("crx_other", "Brave-browser", "Other")),
            ("", ("brave-browser", "Brave-browser", "Browser"))])
        entry("brave-browser", "GridCraft", f"{browser} %U", "Brave-browser")
        entry("brave-mail-Default", "WordCraft", f"{browser} --profile-directory=Default --app-id=mail", "crx_mail")
        deck = tool(programs / "deck-tool", WINDOW_PROGRAM, LOG=str(started), KINDS=[
            ("--safe", ("deck-tool", "deck-tool", "Safe")), ("", ("deck-tool", "deck-tool", "Deck"))])
        entry("deck-tool", "DeckCraft", deck)
        entry("deck-tool-safe", "CADCraft", f"{deck} --safe")
        tray = tool(programs / "tray-tool", WINDOW_PROGRAM, LOG=str(started), KINDS=[("", ("tray-tool", "tray-tool", "Tray"))])
        entry("tray-tool", "SoundCraft", tray)
        for path, title in ((programs / "figcraft", "Released"), (build, "Nightly")):
            tool(path, WINDOW_PROGRAM, LOG=str(started), KINDS=[("", ("ai.storyteller.figcraft", "ai.storyteller.figcraft", title))])
        entry("ai.storyteller.figcraft", "FigCraft", programs / "figcraft", "ai.storyteller.figcraft")
        (developer_root() / "installed.json").write_text(json.dumps(dict(apps=dict(figcraft=dict(
            version="0.19.0-nightly.20261130.1.1.gd73600f01fb1", kind="TarGz", path=str(build), installed_at=1796046094, files=[str(build)],
            needs_root=False)))))
        entry("font-tool", "FontCraft", tool(programs / "font-tool", WINDOW_PROGRAM, LOG=str(started), KINDS=[("", ("font-tool", "font-tool", "Fonts"))]))
        vector, flatpak = (tool(programs / name, WINDOW_PROGRAM, LOG=str(started), KINDS=[("", ("vector-tool", "Vector-tool", title))])
                           for name, title in (("vector-tool", "Package"), ("flatpak", "Sandboxed")))
        entry("vector-tool", "VectorCraft", f"{vector} %U")
        entry("org.bitest.VectorCraft", "VectorCraft",
              f"{flatpak} run --branch=stable --command=vector-tool --file-forwarding org.bitest.VectorCraft @@u %U @@")
        chooser = tool(programs / "chooser", WINDOW_PROGRAM, LOG=str(started),
                       KINDS=[("", ("xdg-desktop-portal-gtk", "Xdg-desktop-portal-gtk", "Chooser"))])
        entry("org.bitest.StencilCraft", "StencilCraft",
              f"env GDK_BACKEND=wayland {tool(programs / 'stencil', WAYLAND_PROGRAM, LOG=str(started), FRONT=str(front))}")
        sizes = {"launcher": [700, 420], "manage": [860, 620]}
        cat.update(sizes=sizes)

        def job(app, js):
            if not window(app):
                return "no window"
            pop = app.popup

            def in_front():
                with Server() as server:
                    now = server.numbers(server.root, "_NET_ACTIVE_WINDOW")
                    return server.read(now[0], "_NET_WM_NAME").decode() if now and now[0] else ""

            def starts():
                return started.read_text().split("\n")[:-1] if started.is_file() else []

            def click(name, title, shift=False, there=in_front):
                """Click a tile of the Launcher. Returns the programs that start by it, and the window that is in front then: title is
                the one to wait for."""
                before = len(starts())
                pop.open("launcher")
                if not wait(lambda: pop.probe is None and pop.win.get_visible() and pop.win.is_active() and pop.bounds() == pop.desired and
                            js("document.body.dataset.page") == "launcher", 10):
                    return "the Launcher did not open"
                # A tooltip of the place where the pointer is could lie over the tile.
                xdo("mousemove", 1, 1)
                at = js(f"""(() => {{ const tile = [...el('apps').children].find((one) => one.getAttribute('aria-label') === {json.dumps(name)});
                    tile.scrollIntoView({{block: 'nearest'}});
                    const box = tile.firstChild.getBoundingClientRect();
                    return [box.left + box.width / 2, box.top + box.height / 2]; }})()""")
                wait(lambda: False, .1)
                _, x, y = pop.web.get_window().get_origin()
                xdo("mousemove", x + int(at[0]), y + int(at[1]))
                xdo(*(["keydown", "shift", "click", 1, "keyup", "shift"] if shift else ["click", 1]))
                gone = wait(lambda: not pop.win.get_visible(), 10)
                wait(lambda: there() == title, 10)
                # A start nobody asked for notes itself as soon as a wanted one.
                wait(lambda: False, .7)
                return [*starts()[before:], there() if gone else "BetterIcon stayed"]

            def minimize(title):
                xdo("search", "--name", f"^{title}$", "windowminimize")
                return wait(lambda: in_front() != title, 5)

            def shown(title):
                """The title while a window has it, in front or not."""
                with Server() as server:
                    return title if any(server.read(one, "_NET_WM_NAME").decode() == title for one in server.numbers(server.root, "_NET_CLIENT_LIST")) else ""

            def opened(title, *command):
                """Start a program beside BetterIcon. Returns whether its window came."""
                subprocess.Popen(list(map(str, command)))
                return wait(lambda: shown(title), 10)

            def put(title, name, kind, number):
                """Give the window of a program a property. number: that, or the title of the window that it is the ID of."""
                with Server() as server:
                    there = {server.read(one, "_NET_WM_NAME").decode(): one for one in server.numbers(server.root, "_NET_CLIENT_LIST")}
                    put_numbers(server, there[title], name, kind, there.get(number, number))
            seen = []

            def told(want, *got):
                seen.append([list(got) == want, got])
            told([["Browser", "Browser 1"], ["Released", "Released 1"], ["Browser 1"], True, ["Released 1"], True, ["Browser 1"]],
                 click("GridCraft", "Browser 1"), click("FigCraft", "Released 1"), click("GridCraft", "Browser 1"),
                 minimize("Browser 1"), click("FigCraft", "Released 1"), minimize("Released 1"), click("GridCraft", "Browser 1"))
            told([["Mail", "Mail 1"], ["Browser 1"], ["Mail 1"]],
                 click("WordCraft", "Mail 1"), click("GridCraft", "Browser 1"), click("WordCraft", "Mail 1"))
            several = [click("WordCraft", "Mail 2", True), click("GridCraft", "Browser 1"), click("WordCraft", "Mail 2")]
            xdo("search", "--name", "^Mail 1$", "windowactivate")
            several += [wait(lambda: in_front() == "Mail 1", 5), click("GridCraft", "Browser 1"), click("WordCraft", "Mail 1"),
                        click("FontCraft", "Fonts 1"), click("GridCraft", "Browser 1"), click("FontCraft", "Fonts 1")]
            app.set_switching(False)
            several.append(click("FontCraft", "Fonts 2"))
            app.set_switching(True)
            told([["Mail", "Mail 2"], ["Browser 1"], ["Mail 2"], True, ["Browser 1"], ["Mail 1"], ["Fonts", "Fonts 1"], ["Browser 1"], ["Fonts 1"],
                  ["Fonts", "Fonts 2"]], *several)
            told([["Nightly", "Nightly 1"], ["Released 1"], ["Nightly 1"]],
                 click("FigCraft Nightly", "Nightly 1"), click("FigCraft", "Released 1"), click("FigCraft Nightly", "Nightly 1"))
            told([True, ["Browser 1"], True, ["Deck", "Deck 1"], ["Browser 1"], ["Deck 1"], ["Safe", "Safe 2"], True, ["Tray", "Tray 2"]],
                 opened("Other 1", browser, "--app-id=other"), click("GridCraft", "Browser 1"),
                 opened("Safe 1", deck, "--safe"), click("DeckCraft", "Deck 1"), click("GridCraft", "Browser 1"), click("DeckCraft", "Deck 1"),
                 click("CADCraft", "Safe 2"), opened("Tray 1", tray), click("SoundCraft", "Tray 2", there=lambda: shown("Tray 2")))
            both = [click("VectorCraft (Flatpak)", "Sandboxed 1")]
            # From inside a sandbox a program has another number.
            put("Sandboxed 1", "_NET_WM_PID", "CARDINAL", 2)
            told([["Sandboxed", "Sandboxed 1"], ["Browser 1"], ["Package", "Package 1"], ["Sandboxed 1"], ["Package 1"]],
                 *both, click("GridCraft", "Browser 1"), click("VectorCraft", "Package 1"), click("VectorCraft (Flatpak)", "Sandboxed 1"),
                 click("VectorCraft", "Package 1"))
            choosers, came = [], []
            for title, below in (("Chooser 1", "Fonts 2"), ("Chooser 2", "Chooser 1")):
                choosers.append(subprocess.Popen([str(chooser)]))
                came.append(wait(lambda: shown(title), 10))
                put(title, "WM_TRANSIENT_FOR", "WINDOW", below)
            told([True, True, ["Browser 1"], ["Chooser 2"]], *came, click("GridCraft", "Browser 1"), click("FontCraft", "Chooser 2"))
            for process in choosers:
                process.kill()
            with patch.object(Server, "activate", lambda *_: None):
                told([["Browser", "Browser 2"]], click("GridCraft", "Browser 2"))

            passed = []

            def size_of(tab):
                """Open a tab as GNOME's shortcut does, by a further start of the program."""
                ended(program(payload / "desktop/bettericon.py", "--" + tab))
                wait(lambda: pop.probe is None and pop.tab == tab and pop.win.is_active() and pop.bounds() == pop.desired)
                # A new size is saved a moment after the last change.
                wait(lambda: False, .5)
                return list(pop.bounds()[2:])
            size_of("launcher")
            pop.win.connect("configure-event", lambda _, event: passed.append([event.width, event.height]))
            order = ["manage", "launcher", "manage"]
            told([[sizes[tab] for tab in order], [], sizes], [size_of(tab) for tab in order], [one for one in passed if one not in sizes.values()],
                 Catalog().prefs["sizes"])
            pop.hide()
            if gnome:
                def there():
                    return front.read_text() if front.is_file() else ""
                told([["Notes", "yes"], ["Browser 2"], "no", ["yes"]], click("StencilCraft", "yes", there=there), click("GridCraft", "Browser 2"),
                     there(), click("StencilCraft", "yes", there=there))
            else:
                def desk():
                    with Server() as server:
                        return server.numbers(server.root, "_NET_CURRENT_DESKTOP")
                xdo("search", "--name", "^Fonts 2$", "set_desktop_for_window", 1)
                told([["Browser 2"], (0,), ["Fonts 2"], (1,), ["Browser 2"], (0,)],
                     click("GridCraft", "Browser 2"), desk(), click("FontCraft", "Fonts 2"), desk(), click("GridCraft", "Browser 2"), desk())
            return seen
        seen, code = run(job, "--launcher")
        for title, (ok, details) in zip(titles, seen if isinstance(seen, list) else [[False, seen]] * len(titles)):
            check(ok, title + ("" if ok else f"; {details}"))


# Runs a command under openbox, whose themes lie beside it where it was only unpacked.
WITH_OPENBOX = ('XDG_DATA_DIRS="$(dirname "$(dirname "$(command -v openbox)")")/share:$XDG_DATA_DIRS" openbox --config-file "$0" > /dev/null 2>&1 & '
                'sleep 1; "$@"; code=$?; kill %1; exit $code')


def private_start(base, scenario, size=None, scale="1", manager=None):
    """One start of start_session in a private home below base: (what it printed, how it ended when that was no good end).
    size: a screen of its own for it, without a tray, and without a window manager unless one is named."""
    folders = dict(HOME=base / "home", XDG_DATA_HOME=base / "home/.local/share", XDG_CONFIG_HOME=base / "home/.config",
                   XDG_CACHE_HOME=base / "home/.cache", XDG_STATE_HOME=base / "state", XDG_RUNTIME_DIR=base / "run")
    for path in folders.values():
        path.mkdir(parents=True, exist_ok=True)
    folders["XDG_RUNTIME_DIR"].chmod(0o700)
    (base / "home/.bettericon-test-home").touch()
    env = {k: v for k, v in os.environ.items() if k != "DBUS_SESSION_BUS_ADDRESS"}
    # None of these starts needs GitHub, which answers only so many update checks an hour.
    env.update({k: str(v) for k, v in folders.items()}, **NO_NETWORK)
    command = [sys.executable, str(Path(__file__).resolve()), str(payload), "--start", scenario]
    if size:
        env["GDK_SCALE"] = scale
    if manager == "mutter":
        for name in ("DISPLAY", "XAUTHORITY", "WAYLAND_DISPLAY"):
            env.pop(name, None)
        plugin = [f"--mutter-plugin={env['MUTTER_PLUGIN']}"] if env.get("MUTTER_PLUGIN") else []
        # The desktop's services, which the bus starts, look for the display in its environment.
        command = ["mutter", "--wayland", "--headless", "--virtual-monitor", size, *plugin, "--", "bash", "-c",
                   'dbus-update-activation-environment DISPLAY WAYLAND_DISPLAY XAUTHORITY; exec "$@"', "start", *command]
    elif size:
        if manager == "openbox":
            command = ["bash", "-c", WITH_OPENBOX, str(home.parent / "wm.xml"), *command]
        command = ["xvfb-run", "-a", "-s", f"-screen 0 {size}x24 -nolisten tcp", *command]
    try:
        child = subprocess.run(["dbus-run-session", "--", *command], env=env, capture_output=True, text=True, timeout=180)
        # xvfb-run passes on what the start prints to either stream as its output.
        return child.stdout, f"exit code {child.returncode}: {child.stderr}{child.stdout}" if child.returncode else ""
    except subprocess.TimeoutExpired as exc:
        return (exc.stdout or b"").decode(errors="replace"), "It did not end."


def told_by_start(output, titles, who, trouble):
    """Take over the checks of a start in a child process."""
    for line in output.splitlines():
        if line.startswith(("PASS ", "FAIL ")):
            check(line.startswith("PASS "), line[5:])
    answered(titles, who, trouble)


@group(*START_TITLES)
def start_checks():
    """Starts with damaged saved data or that of an earlier version, starts that fail and a small screen, each in a private
    home and a child process."""
    root = home.parent / "start-homes"
    plan = [("packs", START_TITLES[:1]), ("settings", START_TITLES[1:4]), ("message", START_TITLES[4:5]), ("backups", START_TITLES[5:6]),
            ("failure", START_TITLES[6:9]), ("locked", START_TITLES[10:11]), ("lost", START_TITLES[11:13]), ("added", START_TITLES[13:14]),
            ("stale", START_TITLES[14:15]), ("lists", START_TITLES[15:]), ("small", (), "1280x800", "1"),
            ("small", START_TITLES[9:10], "1366x768", "2")]
    fits = []
    try:
        for scenario, titles, *screen in plan:
            output, trouble = private_start(root / "-".join([scenario, *screen]), scenario, *screen)
            fits += [json.loads(line[5:]) for line in output.splitlines() if line.startswith("FITS ")]
            if fits == [[1280, 800, 1], [683, 384, 2]]:
                output += "PASS " + START_TITLES[9]
            for line in output.splitlines():
                # A failure on both screens is one failure.
                if line.startswith(("PASS ", "FAIL ")) and not (screen and START_TITLES[9] in "\n".join(reported)):
                    check(line.startswith("PASS "), line[5:])
            if screen and missed(titles):
                print(f"The long reviews fit on {fits}.", flush=True)
            answered(titles, f"the start '{' '.join([scenario, *screen])}'", trouble)
    finally:
        shutil.rmtree(root, ignore_errors=True)


@group(*dialog_titles("1366x768 1"), *dialog_titles("1366x768 2"))
def small_dialogs():
    """Every dialog of GTK's that BetterIcon opens, on a small screen: without a window manager, some of which make a window
    smaller themselves, and in the frame that one gives it."""
    root = home.parent / "dialog-homes"
    try:
        for scale, manager in (("1", None), ("2", "openbox")):
            output, trouble = private_start(root / scale, "dialogs", "1366x768", scale, manager)
            told_by_start(output, dialog_titles(f"1366x768 {scale}"), f"the start with dialogs at the scale {scale}", trouble)
    finally:
        shutil.rmtree(root, ignore_errors=True)


@group(*window_titles("openbox"))
def open_windows():
    """Tiles that switch to the windows of other programs, under a window manager."""
    root = home.parent / "window-homes"
    try:
        output, trouble = private_start(root / "openbox", "windows", "1366x768", manager="openbox")
        told_by_start(output, window_titles("openbox"), "the start with the windows of other programs", trouble)
    finally:
        shutil.rmtree(root, ignore_errors=True)


@group(*dialog_titles("683x384 1"), *window_titles("mutter"))
def gnome_starts():
    """The same under GNOME's window manager. In a Wayland session at twice the scale a program for X11, as BetterIcon is, is
    given a screen of half the size."""
    root = home.parent / "gnome-homes"
    try:
        for scenario, size, titles in (("dialogs", "683x384", dialog_titles("683x384 1")), ("windows", "1366x768", window_titles("mutter"))):
            output, trouble = private_start(root / scenario, scenario, size, manager="mutter")
            told_by_start(output, titles, f"the start '{scenario}' under GNOME's window manager", trouble)
    finally:
        shutil.rmtree(root, ignore_errors=True)


IN_PLACE_TITLES = (
    "this copy, set up by BetterIcon's installer, offers the newer release beside its version",
    "a start with no update under way removes the downloads an earlier one left",
    "Update now downloads the release, and its installer asks this copy to quit while the dialog is open",
    "the installer puts the new version in place of the old one, which it removes",
    "the new version opens by itself with the desktop's own settings, and takes what the old one left",
)


def newer_package(package, version, folder):
    """The package as a later release would have it: the same files with another version, checked again and archived."""
    name = f"BetterIcon-{version}-Linux"
    staging = folder / name
    shutil.copytree(package, staging)
    for file in (staging / "app/VERSION", staging / "app/desktop/VERSION"):
        file.write_text(version + "\n")
    listed = [row.split("  ", 1)[1] for row in (package / "SHA256SUMS").read_text().splitlines() if row]
    (staging / "SHA256SUMS").write_text("".join(hashlib.sha256((staging / item).read_bytes()).hexdigest() + "  " + item + "\n" for item in listed))
    archive = folder / (name + ".tar.gz")
    with tarfile.open(archive, "w:gz", compresslevel=1) as tar:
        tar.add(staging, arcname=name)
    return archive


def update_in_place():
    """BetterIcon updates itself as a person's copy does. The package this suite installed is set up in a private home,
    with a D-Bus session of its own that outlives the copy. The copy finds a newer release on a server on this computer,
    and its dialog's Update now downloads it; the release's installer asks the copy to quit, installs, and opens the new
    version, which says so at its start."""
    package = Path(os.environ["BETTERICON_TEST_PACKAGE"])
    base = home.parent / "update-home"
    folders = dict(HOME=base / "home", XDG_DATA_HOME=base / "home/.local/share", XDG_CONFIG_HOME=base / "home/.config",
                   XDG_CACHE_HOME=base / "home/.cache", XDG_STATE_HOME=base / "state", XDG_RUNTIME_DIR=base / "run")
    for path in folders.values():
        path.mkdir(parents=True, exist_ok=True)
    folders["XDG_RUNTIME_DIR"].chmod(0o700)
    (base / "home/.bettericon-test-home").touch()
    # A start that finds no preferences offers to download the packs, which this check has no use for.
    (folders["XDG_CONFIG_HOME"] / "bettericon").mkdir(parents=True, exist_ok=True)
    (folders["XDG_CONFIG_HOME"] / "bettericon/preferences.json").write_text('{"offerPacks": false}')
    feed, daemon, version = FeedServer(), None, "9.1.0"
    env = {k: v for k, v in os.environ.items() if k not in ("DBUS_SESSION_BUS_ADDRESS", "BETTERICON_LAUNCHER")}
    env.update({k: str(v) for k, v in folders.items()}, HTTPS_PROXY="http://127.0.0.1:1", HTTP_PROXY="http://127.0.0.1:1",
               NO_PROXY="127.0.0.1,localhost", no_proxy="127.0.0.1,localhost", BETTERICON_UPDATE_FEED=feed.url)
    root, data = folders["XDG_DATA_HOME"] / "bettericon-desktop", folders["XDG_DATA_HOME"] / "bettericon"
    command = folders["HOME"] / ".local/bin/bettericon"
    trouble = []

    def owner():
        asked = subprocess.run(["gdbus", "call", "--session", "--dest", "org.freedesktop.DBus", "--object-path", "/org/freedesktop/DBus",
                                "--method", "org.freedesktop.DBus.GetConnectionUnixProcessID", "com.omegadarling.BetterIcon"],
                               env=env, capture_output=True, text=True, timeout=10)
        found = re.search(r"uint32 (\d+)", asked.stdout)
        return int(found.group(1)) if found else None

    try:
        daemon = subprocess.Popen(["dbus-daemon", "--session", "--nofork", "--print-address=1"], env=env, stdout=subprocess.PIPE, text=True)
        env["DBUS_SESSION_BUS_ADDRESS"] = daemon.stdout.readline().strip()
        installed = subprocess.run([str(package / "install.sh"), "--no-start"], env=env, capture_output=True, text=True, timeout=300)
        if installed.returncode:
            trouble.append(f"the installation failed: {installed.stderr[-400:]}")
            raise StopIteration
        archive = newer_package(package, version, base / "newer")
        (data / "updates/stale").mkdir(parents=True, exist_ok=True)
        feed.release(desktop.VERSION, {}, "<h2>What's new</h2><ul><li>Earlier</li></ul>")
        feed.release(version, {archive.name: archive.read_bytes()}, "<h2>What's new</h2><ul><li><strong>Linux updates itself.</strong> From its window.</li></ul>")
        feed.latest = version
        try:
            child = subprocess.run([str(root / "venv/bin/python"), str(Path(__file__).resolve()), str(root / "current"), "--update-in-place"],
                                   env=env, capture_output=True, text=True, timeout=400)
            output, ended = child.stdout, f"exit code {child.returncode}: {child.stderr[-800:]}" if child.returncode else ""
        except subprocess.TimeoutExpired as exc:
            output, ended = (exc.stdout or b"").decode(errors="replace"), "It did not end."
        for line in output.splitlines():
            if line.startswith(("PASS ", "FAIL ")):
                check(line.startswith("PASS "), line[5:])
        answered(IN_PLACE_TITLES[:3], "the copy", ended)
        placed = wait(lambda: (root / "current").resolve().name.startswith(version + "-"), 180)
        # The installer removes the old version right after it makes the new one current.
        wait(lambda: len(list((root / "versions").iterdir())) == 1, 30)
        versions = sorted(path.name for path in (root / "versions").iterdir())
        said = subprocess.run([str(command), "--version"], env=env, capture_output=True, text=True, timeout=30).stdout.strip()
        check(placed and len(versions) == 1 and versions[0].startswith(version + "-") and said == version,
              f"the installer puts the new version in place of the old one, which it removes: {versions}, {said}")
        pid = None
        told = wait(lambda: not (data / "app-update.json").exists() and not (data / "updates").exists() and bool(owner()), 120)
        pid = owner()
        try:
            args = Path(f"/proc/{pid}/cmdline").read_bytes().split(b"\0") if pid else []
            initial = dict(item.split(b"=", 1) for item in Path(f"/proc/{pid}/environ").read_bytes().split(b"\0") if b"=" in item) if pid else {}
        except OSError:
            args, initial = [], {}
        program = next((os.path.realpath(os.fsdecode(part)) for part in args if part.endswith(b"/desktop/bettericon.py")), "")
        own = all(initial.get(var.encode()) == (env[var].encode() if var in env else None) for var in desktop._RENDER_ENV)
        check(told and f"/versions/{version}-" in program and b"--manage" in args and own,
              f"the new version opens by itself with the desktop's own settings, and takes what the old one left: {told}, {program}, {args[-2:]}, {own}")
    except StopIteration:
        pass
    finally:
        if daemon:
            try:
                subprocess.run([str(command), "--quit"], env=env, capture_output=True, timeout=30)
            except (OSError, subprocess.TimeoutExpired):
                pass
            if not wait(lambda: owner() is None, 10) and owner():
                os.kill(owner(), signal.SIGTERM)
            daemon.terminate()
            daemon.wait(10)
        feed.close()
        shutil.rmtree(base, ignore_errors=True)
    for title in IN_PLACE_TITLES:
        if trouble and not any(seen.startswith(title) for seen in reported):
            check(False, f"{title} ({trouble[0]})")


def update_session():
    """update_in_place's copy: the app installed in the private home, run here as its entry point does. It updates
    itself through its window, and this ends when its installer has asked it to quit."""
    app, said, asked = BetterIcon(), [], []
    quit_now = app.quit
    app.quit = lambda: (asked.append(True), quit_now())[1]

    def job():
        pop, js = app.popup, lambda code: script(app.popup, code)
        try:
            pop.open("manage")
            shown = wait(lambda: pop.ready and pop.win.get_visible(), 30)
            offered = wait(lambda: js("!el('updateNote').hidden"), 60)
            said.append((IN_PLACE_TITLES[0], shown and offered and app.replaces, f"{shown}, {offered}, {app.replaces}"))
            stale = app.catalog.data / "updates/stale"
            said.append((IN_PLACE_TITLES[1], not stale.exists(), str(stale)))
            js("el('updateNote').click(); true")
            opened = wait(lambda: js("el('update').open && !el('updateNow').hidden && el('updateNow').textContent === 'Update now'"), 20)
            js("el('updateNow').click(); true")
            installing = wait(lambda: js("el('updateStep').textContent").startswith("Installing BetterIcon 9.1.0"), 200)
            quitting = wait(lambda: bool(asked), 200)
            said.append((IN_PLACE_TITLES[2], opened and installing and quitting and js("el('update').open"),
                         f"{opened}, {installing}, {quitting}, {js('el(\'updateStep\').textContent + el(\'updateMessage\').textContent')}"))
        except Exception as exc:  # noqa: BLE001 - the parent names it
            said.append((IN_PLACE_TITLES[2], False, repr(exc)))
        quit_now()
        return False
    GLib.timeout_add(50, job)
    app.run(["bettericon", "--tray"])
    for title, ok, details in said:
        print(("PASS " if ok else "FAIL ") + title + ("" if ok else f": {details}"), flush=True)
    for error in unheard:
        print(f"FAIL no error in a callback or a thread (the copy that updates itself: {error})", flush=True)
    # The installer waits a few seconds for this copy to be gone.
    os._exit(0)


def gui():
    flat = "Craft-Icons-VimiummuimiV/Modern Flat"
    cat = Catalog()
    packs = Packs(payload, cat.data)
    personal = [p for p in packs.all.values() if p.personal]
    personal_app = next(p.id for p in personal if p.can_apps)
    personal_file = next(p.id for p in personal if p.documents)
    cat.update(selected=flat + " - Spark - Knob", fileSelected=personal_file)
    # The next start must bring 1.28.0's file icons forward and put back an icon file that went missing.
    from project_icons import ProjectIcons
    upgrade = ProjectIcons(cat.data, packs.formats)
    missing, missing_content, upgraded_keys = seed_upgrade(upgrade, packs.all[personal_file].documents)
    cache = cat.data / "pack-cache"
    def cache_snapshot():
        return {p.relative_to(cache): hashlib.sha256(p.read_bytes()).hexdigest()
                for p in cache.rglob("*") if p.is_file()}

    prior_cache = cache_snapshot()
    native_run = Packs.run
    probe_calls = []
    probe_result = dict(revision="a" * 40, baseline="b" * 64, count=1)
    held_probe = None
    refresh_offline = False
    # What came to the published packs, which a refresh brings. A refresh asks GitHub itself only while ask_github says so.
    published_since, came, ask_github = [fixture_pack("Fresh")], [], False

    def pack_fixture(packs, action, *args):
        if action == "refresh" and not ask_github:
            if refresh_offline:
                raise ValueError("Offline refresh fixture.")
            came[:], action = published_since, "list"
        if action != "check-updates":
            rows = native_run(packs, action, *args)
            return [*came, *rows] if isinstance(rows, list) else rows
        outcome = probe_result
        probe_calls.append(args)
        if held_probe is not None and not held_probe.wait(45):
            raise ValueError("Timed out waiting to release the fixture update check.")
        if isinstance(outcome, Exception):
            raise outcome
        return outcome

    app = BetterIcon()
    with patch.object(Packs, "run", pack_fixture):
        app.register(None)
        check(wait(lambda: app.pack_check == probe_result) and probe_calls == [()],
              "tray startup checks for pack changes")
        # The saved choice is an earlier name of Modern Flat, which is not on the computer. It is fetched again.
        check(wait(lambda: not app.catalog_busy and app.pack.id == flat, 90),
              "startup downloads the chosen app pack again when it is not on the computer")
        fetched = set(cache_snapshot()) - set(prior_cache)
        check({p.parts[0] for p in fetched} <= {"acquired", "downloads"} and
              sum(p.parts[0] == "acquired" for p in fetched) == 1,
              f"nothing but the chosen pack was downloaded at startup; new files {sorted(str(p) for p in fetched)[:6]}")
        arrived = wait(lambda: "Craft-Icons-Bitest/Fresh" in app.packs.all, 10)
        check(arrived and Catalog().prefs["freshPacks"] == ["Craft-Icons-Bitest/Fresh"] and app.pack.id == flat,
              "a pack that has come is in the list a moment after the start, and is saved as new"
              f"; {arrived}, {Catalog().prefs.get('freshPacks')}")
    app.packs.run = lambda action, *args: pack_fixture(app.packs, action, *args)

    # The startup check waits behind the download on the one worker, so it is timed from the download's end.
    def upgraded():
        record = json.loads(upgrade.record.read_text())
        return (record.get("version") == 2 and "pending" not in record and missing.is_file() and
                not list(upgrade.legacy.glob("*.png")))
    check(wait(upgraded, 10) and json.loads(upgrade.record.read_text())["keys"] == upgraded_keys and
          missing.read_bytes() == missing_content,
          "startup brings 1.28.0's file icons forward and puts back an icon file that went missing")
    # 1.28.0 recorded no folders, so the ones the seed's Apply made are not BetterIcon's to remove. Both run on the
    # app's worker, so no file icon check runs in between.
    app.worker.submit(lambda: (app.projects.restore(), shutil.rmtree(upgrade.base))).result(60)
    prefs = Catalog().prefs
    check(prefs["selected"] == flat and prefs["fileSelected"] == personal_file,
          "startup migrates the saved app selection and preserves the personal file pack")
    pop = app.popup
    def panel_icon_visible():
        if not app.tray.is_embedded():
            return False
        ok, _, rect, _ = app.tray.get_geometry()
        return ok and rect.width > 1 and rect.height > 1
    check(Gdk.Screen.get_default().get_window_manager_name() == "Openbox", "these checks run under a window manager, as BetterIcon does")
    check(wait(panel_icon_visible), "the X11 panel allocates a visible tray icon")
    check(pop.web is None and not pop.win.get_realized(), "tray startup leaves the popup and its renderer inactive")
    context_env = dict(field.split("=", 1) for field in app.launch_context().get_environment())
    check(all(context_env.get(key) == value for key, value in desktop._DESKTOP_ENV.items()),
          "external launches inherit the desktop's original rendering settings")
    check(not app.key_error, "the real global shortcut registers")
    def js(code):
        return script(pop, code)
    def ready(tab,size):
        ok = wait(lambda: pop.win.get_visible() and pop.bounds()[2:] == size and js("page") == tab and
                  js("el('manageTab').getBoundingClientRect().left === Math.floor(innerWidth/2)"))
        check(ok, f"{tab} reached {size}; observed {pop.bounds()}, {js('page')}")
    def join():
        off = js("[el('manageTab').getBoundingClientRect().left,el('manageTab').getBoundingClientRect().top]")
        _, x, y = pop.web.get_window().get_origin()
        return (x + off[0],y + off[1])
    def click():
        ok,_,r,_ = app.tray.get_geometry()
        assert ok
        xdo("mousemove",r.x+r.width//2,r.y+r.height//2,"click",1)
    def switch(tab,size):
        js(f"el('{tab}Tab').click();true")
        ready(tab,size)
    def drag_grip(dx, dy):
        grip = js("(()=>{const r=el('resizeGrip').getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()")
        drag_at(pop, *grip, dx, dy)
    click()
    loaded = wait(lambda: pop.ready)
    title = "first panel click loads the packaged WebKit interface"
    if not loaded:
        # A failure names what the window and the page were doing, and whether more time would have been enough.
        _, _, spot, _ = app.tray.get_geometry()
        page = "not made" if pop.web is None else f"loaded to {pop.web.get_estimated_load_progress():.2f}"
        title += (f"; observed after 7 s: window shown {pop.win.get_visible()}, page {page}, tray icon at "
                  f"{(spot.x, spot.y, spot.width, spot.height)}, ready after 30 s more {wait(lambda: pop.ready, 30)}")
    check(loaded, title)
    from gi.repository import WebKit2
    check(pop.web.get_settings().get_hardware_acceleration_policy() == WebKit2.HardwareAccelerationPolicy.NEVER,
          "the popup uses software rendering")
    check(not pop.rounded and pop.probe is None and
          js("!document.documentElement.dataset.rounded && getComputedStyle(document.body).backgroundColor !== 'rgba(0, 0, 0, 0)'"),
          "without a compositor the window keeps its opaque square corners")
    ready("manage",(836,606))
    check(js("model.packs.filter(p=>p.id.startsWith('" + flat + "')).length===1") and
          js("model.packs.some(p=>p.id==='" + flat + "' && p.canApps && !p.canFiles)") and
          js("model.filePack.id") == personal_file, "one Modern Flat choice, listed for apps only")
    check(js("""(() => {
        const komplett = model.packs.filter(p => p.id.startsWith('Craft-Icons-Komplett/'));
        return komplett.length === 5 && komplett.every(p => !p.canApps && p.canFiles) &&
            model.packs.filter(p => p.canFiles && !p.default && !p.personal && !p.id.startsWith('Craft-Icons-Bitest/')).length === 19 &&
            model.packs.find(p => p.default).canFiles;
    })()"""), "the file type list holds the nineteen file type packs and the original file icons")
    own_items = ["Edit pack…", "Customize…", "Export ZIP…", "Remove pack…", "New pack…", "Import…"]
    seen = js("""[el('filePreview').hidden, el('filePreview').children.length, el('fileDetail').textContent, el('applyFiles').textContent,
        el('applyFiles').hidden, el('applyFiles').classList.contains('primary'), model.canRestore.files, model.applied.files]"""), js(pack_menu(files=True))
    ok = seen == ([False, 1, "An icon for 1 file type", "Apply file icons…", False, True, False, DEFAULT_ID], own_items)
    check(ok, "a personal file type pack previews its artwork beside the app pack, and its menu has what can be done with it" + ("" if ok else f"; {seen}"))
    base = app.packs.cache / "acquired"
    prior = set(base.glob("*"))
    app.catalog.update(selected=personal_app, fileSelected=flat + " - Bolt - Sliders")
    marks = """['packs', 'filePacks'].map((id) => [el(id).classList.contains('fresh'), document.getElementById(el(id).getAttribute('aria-describedby'))?.textContent])"""
    seen = js(marks)
    check(seen == [[True, "New or updated packs are in the list."]] * 2,
          "the first open shows a dot on both lists for the pack that came, which assistive technology is told too" + f"; {seen}")
    # A Mac's notice of a slow search for apps gets its button's words and tooltip as it shows.
    js("betterIcon.search({slow: [{id: 'test', name: 'Desktop'}]}); betterIcon.search(null); true")
    untipped = js("""[...document.querySelectorAll('button, input, select')]
        .filter(c => !c.closest('#packOptions') && !(c.title || c.closest('[title]')))
        .map(c => c.id || c.textContent.trim()).join(' | ')""")
    check(untipped == "", "every button, box and field in the window has a tooltip that says what it does" +
          ("" if untipped == "" else f"; none on {untipped}"))
    check(js("""(() => {
        const a = el('packs').getBoundingClientRect(), f = el('filePacks').getBoundingClientRect();
        const shown = [...document.querySelectorAll('#manage .actions button')].filter(b => !b.hidden);
        const beside = (list, button) => list.nextElementSibling === button && Math.abs(button.getBoundingClientRect().top - list.getBoundingClientRect().top) <= 1 &&
            Math.abs(button.getBoundingClientRect().height - list.getBoundingClientRect().height) <= 1 && button.getAttribute('aria-haspopup') === 'menu';
        return beside(el('packs'), el('packMenu')) && beside(el('filePacks'), el('fileMenu')) &&
            f.left > a.right && Math.abs(a.top - f.top) <= 1 && Math.abs(a.height - f.height) <= 1 &&
            document.querySelector('label[for=packs]').textContent === 'App icon pack' &&
            document.querySelector('label[for=filePacks]').textContent === 'File type icon pack' &&
            document.querySelector('label[for=slider]').textContent === 'Launcher icon size' &&
            shown.length === 2 && shown.every(b => b.scrollWidth <= b.clientWidth && b.getBoundingClientRect().height < 40);
    })()"""), "the two pickers share a row, each with the button of its menu at its end, and no button caption is cut off")
    # Control and the wheel change the icon size anywhere in Manage Icons, as over the Launcher.
    wheel_size = js("model.prefs.size")
    wheel_taken = js("""(() => {
        const turn = (deltaY, ctrlKey) => !el('manage').dispatchEvent(new WheelEvent('wheel', { deltaY, ctrlKey, bubbles: true, cancelable: true }));
        const before = model.prefs.size, taken = turn(-120, true), larger = model.prefs.size === before + 8;
        return taken && larger && !turn(-120, false) && model.prefs.size === before + 8;
    })()""")
    check(wheel_taken and wait(lambda: Catalog().prefs["size"] == wheel_size + 8 and js("!working && model.prefs.size") == wheel_size + 8),
          "Control and the wheel enlarge the icons from anywhere in Manage Icons and save the size, and the wheel alone leaves it")
    js("el('manage').dispatchEvent(new WheelEvent('wheel', { deltaY: 120, ctrlKey: true, bubbles: true, cancelable: true })); true")
    check(wait(lambda: Catalog().prefs["size"] == wheel_size and js("!working && model.prefs.size") == wheel_size),
          "the wheel turned the other way puts the icon size back")

    def run_scheduled_check():
        probe_count = len(probe_calls)
        GLib.MainContext.default().find_source_by_id(app.pack_check_timer).set_ready_time(0)
        check(wait(lambda: len(probe_calls) == probe_count + 1), "the periodic source starts a pack update check")

    js("el('packs').focus(); window.beforePackCheck = model; true")
    prior_prefs = Catalog().prefs
    prior_cache = cache_snapshot()
    probe_result = dict(revision="c" * 40, baseline="b" * 64, count=0)
    run_scheduled_check()
    ended = wait(lambda: not app.pack_check_active and app.new_list is None)
    wait(lambda: False, .3)
    check(ended and probe_calls[-1] == ("a" * 40, "b" * 64, "1") and cache_snapshot() == prior_cache and
          Catalog().prefs == prior_prefs and js("window.beforePackCheck === model && document.activeElement === el('packs')"),
          "a periodic check reuses its comparison, and where nothing is new it leaves the page and its focus alone")
    probe_result = ValueError("Offline update-check fixture.")
    run_scheduled_check()
    check(wait(lambda: not app.pack_check_active) and js("window.beforePackCheck === model && !working") and js(marks) == seen and
          app.pack_check == dict(revision="c" * 40, baseline="b" * 64, count=0),
          "an offline background check leaves the lists as they are, with their dots, and keeps what it compares with")
    refresh_offline = True
    app.look_again()
    check(wait(lambda: js("model.status") == OFFLINE_REFRESH and js("!working")) and js(marks) == seen,
          "an unsuccessful look for packs leaves the lists as they are, with their dots")
    refresh_offline = False

    # Once for real, with a click on Look now while a background check is still under way: the list as GitHub has it now.
    held_probe, ask_github = Event(), True
    probe_result = dict(revision="d" * 40, baseline="b" * 64, count=0)
    run_scheduled_check()
    initial_bounds = pop.bounds()
    js("window.betterIcon.settings('manage'); true")
    center = js("(() => { const rect = el('lookAgain').getBoundingClientRect(); return [rect.left + rect.width / 2, rect.top + rect.height / 2]; })()")
    _, x, y = pop.web.get_window().get_origin()
    xdo("mousemove", x + int(center[0]), y + int(center[1]), "click", 1)
    try:
        waited = wait(lambda: js("working"), 5)
        check(wait(lambda: js("!working") and re.fullmatch(r"(Found .+|No new apps or packs)\.", app.status or "") is not None, 40) and waited and
              set(base.glob("*")) == prior and js("document.body.dataset.page === 'settings' && el('settingsStatus').textContent === model.status") and
              pop.win.get_visible() and pop.bounds() == initial_bounds,
              f"Look now reads the published list alone and tells on the page what it found, and the window stays as it is: {app.status}")
    finally:
        held_probe.set()
    looked, held_probe, ask_github = [row["ID"] for row in app.packs.rows], None, False
    check(wait(lambda: not app.pack_check_active and app.new_list is None) and [row["ID"] for row in app.packs.rows] == looked,
          "a background check that began before Look now takes nothing back that it brought")
    # The pointer is not to rest where the pack lists open.
    xdo("mousemove", 1, 1)
    js("el('settingsBack').click(); true")
    ready("manage", (836,606))
    prefs = Catalog().prefs
    check(prefs["fileSelected"] == DEFAULT_ID and prefs["selected"] == personal_app,
          "an app icon pack saved as the file choice gives way to the original file icons, keeping the personal app pack")
    check(js("model.pack.id") == personal_app and Catalog().prefs["appliedPack"] == flat and
          js("model.preview.length === 1 && model.apps.every(a => !model.preview.some(p => p.image === a.image))"),
          "the Launcher keeps the pack it had and does not show one that was only selected")
    check(js("""el('filePacks').textContent === 'Original file icons  ·  In use' && el('filePreview').hidden &&
        el('fileDetail').textContent === 'Original file icons from your installed apps.' && el('applyFiles').hidden &&
        model.canRestore.files === false && model.applied.files === 'ArtCraft/Default'""") and
          js(pack_menu(files=True)) == ["New pack…", "Import…"],
          "with the original file icons chosen and in use there is nothing to apply or to restore, and the menu only brings another pack")
    published_since.clear()
    came.clear()
    fresh_lists(app, js)
    js("el('filePacks').click();true")
    check(js("""(() => {
        const rows = [...el('packOptions').children], ids = rows.map(r => r.dataset.id);
        return rows[0].dataset.id === 'ArtCraft/Default' && rows[0].firstChild.textContent === 'Original file icons' &&
            ids.includes('Craft-Icons-Komplett/Standard') && !ids.includes('Craft-Icons-Zach/Cardboard') &&
            !ids.includes('""" + flat + """') && el('packOptions').getAttribute('aria-label') === 'File type icon packs';
    })()"""), "the file type list offers the original file icons and file type packs, without app icon packs")
    def hover_strip(pack, width=204):
        """Roll over one row of the open pack list and return the address of the preview it shows: a strip 204 wide, or
        an app pack's square one 240 wide."""
        js("""(()=>{clearPackHover();const row=[...el('packOptions').children].find(r=>r.dataset.id==='""" + pack + """');
              row.scrollIntoView({block:'nearest'});const r=row.getBoundingClientRect();row.dispatchEvent(
              new MouseEvent('pointerover',{bubbles:true,clientX:r.left+12,clientY:r.top+r.height/2}));return true})()""")
        if not wait(lambda: js("!el('packHover').hidden && el('hoverPreview').naturalWidth===" + str(width)), 35):
            raise AssertionError("no hover preview for " + pack)
        return js("el('hoverPreview').src")
    both = "Craft-Icons-Mike22/CraftApps AIO November - Dark"
    file_strip = hover_strip(both)
    js("clearPackHover();true")
    js("""(()=>{const row=[...el('packOptions').children].find(r=>r.dataset.id==='Craft-Icons-Komplett/Standard');
              row.scrollIntoView({block:'nearest'});const r=row.getBoundingClientRect();row.dispatchEvent(
              new MouseEvent('pointerover',{bubbles:true,clientX:r.left+12,clientY:r.top+r.height/2}));return true})()""")
    check(wait(lambda: js("!el('packHover').hidden && el('hoverPreview').naturalWidth===204"), 35) and
          set(base.glob("*")) == prior, "hover renders one verified WebP without acquiring a pack")
    js("hoverRow.click();true")
    check(wait(lambda: js("model.filePack.id==='Craft-Icons-Komplett/Standard' && !working"), 90) and
          js("model.pack.id!==model.filePack.id"), "click selects the file type pack independently")
    check(len(set(base.glob("*")) - prior) == 1, "only the clicked pack was downloaded")
    check(wait(lambda: js("[...el('filePreview').querySelectorAll('img')].every(i=>i.complete&&i.naturalWidth>0)")) and js("""(() => {
        const tiles = [...el('filePreview').children], a = el('preview').getBoundingClientRect(), b = el('filePreview').getBoundingClientRect();
        return tiles.length === 14 && tiles.some(t => t.textContent === 'PhotoCraft' && t.title.includes('.psd') && t.title.includes('.psb')) &&
            model.fileCount === 27 && el('fileDetail').textContent === 'Icons for 27 file types' &&
            b.left >= a.right && Math.abs(a.top - b.top) <= 1 && Math.abs(a.width - b.width) <= 1 &&
            el('applyFiles').classList.contains('primary') && !el('applyFiles').hidden;
    })()""") and js(pack_menu(files=True)) == ["Customize…", "Remove pack…", "New pack…", "Import…"],
          "Komplett's document artwork previews as file type icons for the apps it draws")
    js("el('packs').click();true")
    check(js("""(() => {
        const ids = [...el('packOptions').children].map(r => r.dataset.id);
        return ids[0] === 'ArtCraft/Default' && el('packOptions').firstElementChild.firstChild.textContent === 'ArtCraft default' &&
            ids.includes('Craft-Icons-Zach/Cardboard') && !ids.some(id => id.startsWith('Craft-Icons-Komplett/'));
    })()"""), "the app icon list leaves out packs that only draw file types")
    app_strip = hover_strip(both, 240)
    file_art, app_art = (Path(app.packs.preview(app.packs.all[both], files)) for files in (True, False))
    check(file_strip != app_strip and file_strip == app.art(file_art) and file_art.name.endswith("-FileTypes.webp") and
          app_strip == app.art(app_art), "a pack with app icons and file artwork previews each in its own list")
    # In the app list a published pack shows its whole set in a square, as on Windows. The box takes the square's size,
    # stays inside the window and leaves the hovered row in view.
    check(app_art.parent.name == "LargeApps" and js("""(() => {
        const card = el('packHover'), image = el('hoverPreview').getBoundingClientRect(), credit = el('hoverCredit').getBoundingClientRect(),
          box = card.getBoundingClientRect(), row = hoverRow.getBoundingClientRect();
        return el('hoverPreview').naturalHeight === 240 && card.classList.contains('square') && image.width === 240 && image.height === 240 &&
          Math.round(box.width) === 250 && el('hoverCredit').textContent === 'Created by Mike22' && credit.top >= image.bottom && credit.bottom <= box.bottom &&
            box.left >= 0 && box.top >= 0 && box.right <= innerWidth && box.bottom <= innerHeight &&
            (box.left >= row.right || box.right <= row.left || box.top >= row.bottom || box.bottom <= row.top);
    })()"""), "an app pack's square preview is shown whole, 240 by 240, with who made the pack under it, inside the window and clear of its row")
    # A strip that follows a square preview gets the strip's box back.
    js("packPreview(hoverRow.dataset.id, hoverToken, '" + file_strip + "');true")
    check(wait(lambda: js("!el('packHover').hidden && el('hoverPreview').naturalWidth===204"), 35) and js("""(() => {
        const card = el('packHover'), image = el('hoverPreview').getBoundingClientRect(), box = card.getBoundingClientRect();
        return !card.classList.contains('square') && image.width === 204 && image.height === 64 && Math.round(box.width) === 214 &&
          el('hoverCredit').textContent === 'Created by Mike22' &&
            box.right <= innerWidth && box.bottom <= innerHeight;
    })()"""), "a strip shown after a square preview has the strip's box again")
    js("closePackPicker();true")
    # The app takes its colors from the chosen app icon, and each scheme stays readable.
    scheme = """(() => {
        const css = getComputedStyle(document.documentElement), value = name => css.getPropertyValue('--' + name).trim();
        const light = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
            .map(v => v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4)
            .reduce((sum, v, i) => sum + v * [0.2126, 0.7152, 0.0722][i], 0);
        const ratio = (a, b) => (Math.max(light(a), light(b)) + 0.05) / (Math.min(light(a), light(b)) + 0.05);
        const hex = color => '#' + color.match(/\\d+/g).slice(0, 3).map(v => Number(v).toString(16).padStart(2, '0')).join('');
        return [value('surface'), hex(getComputedStyle(document.body).backgroundColor),
            hex(getComputedStyle(el('apply')).backgroundColor) === value('accent'),
            ratio(value('ink'), value('surface')) >= 7 && ratio(value('muted'), value('surface')) >= 4.5 &&
            ratio(value('accent-ink'), value('accent')) >= 4.5 && ratio(value('muted'), value('inactive')) >= 4.5,
            document.documentElement.dataset.dark];
    })()"""
    def choose_icon(title):
        js("el('brand').click();true")
        js("[...el('menu').children].find(b => b.textContent === '" + title + "').click();true")
    js("el('brand').click();true")
    check(js("""el('menu').children.length === 21 && el('menu').querySelectorAll('img').length === 21 &&
        [...el('menu').children].slice(-4).map(b => b.textContent).join('|') ===
            'Grayscale Dark|Grayscale Light|High contrast Dark|High contrast Light'"""),
          "the app icon menu lists all 20 variants plus match, including Grayscale and High contrast")
    js("closeMenu();true")
    choose_icon("High contrast Dark")
    check(wait(lambda: js("model.prefs.color==='contrast' && model.prefs.variant==='dark' && model.prefs.theme==='Dark' && model.dark===true")) and
          js(scheme) == ["#000000", "#000000", True, True, "true"], "High contrast Dark draws the app in white on black")
    choose_icon("Clay Light")
    check(wait(lambda: js("model.prefs.color==='clay' && model.prefs.theme==='Light' && model.dark===false")) and
          js(scheme) == ["#ebe1d8", "#ebe1d8", True, True, "false"],
          "choosing Clay Light gives the app that icon's light color scheme with readable text")
    # The loading bars, which the system would draw in its own colors, take the scheme's too, as on Windows: the button
    # gray with an accent chunk a quarter of the bar wide that moves across. Where the system asks for less motion the
    # whole bar takes the accent and fades instead. The bar, the chunk and the part of a bar that is filled have round
    # ends. The chunk is the bar's own background, a picture for each end and one between them, which shows only while the
    # page keeps WebKit's own inner bar transparent; a page loaded from a file can't read its style sheet back, so the
    # rules of the inner parts are looked for in the file.
    chrome = js("""(() => {
        const css = getComputedStyle(document.documentElement), value = name => css.getPropertyValue('--' + name).trim();
        const hex = color => '#' + color.match(/\\d+/g).slice(0, 3).map(v => Number(v).toString(16).padStart(2, '0')).join('');
        const stops = image => (image.match(/rgba?\\([^)]*\\)/g) || []).filter(c => !/^rgba\\(.*, 0\\)$/.test(c)).map(hex);
        const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
        const bars = [el('busy').querySelector('progress'), el('offerBar')].map(bar => getComputedStyle(bar));
        return [value('control-face'), value('scroll-thumb'), value('scroll-track'),
            bars.map(look => [hex(look.backgroundColor), look.animationName, parseFloat(look.borderTopLeftRadius) >= parseFloat(look.height) / 2]),
            bars.map(look => [look.backgroundImage.match(/(radial|linear)-gradient/g), [...new Set(stops(look.backgroundImage))],
                [...new Set(look.backgroundSize.split(', '))], [...new Set(look.backgroundRepeat.split(', '))]]),
            value('accent'), still];
    })()""")
    move, chunk = ("loading-still", "100% 100%") if chrome[6] else ("loading", "25% 100%")
    pictures = [["radial-gradient", "radial-gradient", "linear-gradient"], [chrome[5]], [chunk], ["no-repeat"]]
    sheet = (payload / "Web/popup.css").read_text(encoding="utf8")
    ok = (chrome[:5] == ["#dbd1c9", "#a49e97", "#f6f2ed", [["#dbd1c9", move, True]] * 2, [pictures] * 2] and
          re.fullmatch(r"#[0-9a-f]{6}", chrome[5]) and chrome[5] != "#dbd1c9" and
          re.search(r"progress::-webkit-progress-bar \{\s*background: transparent;\s*\}", sheet) and
          re.search(r"progress::-webkit-progress-value \{\s*background: var\(--accent\);\s*border-radius: 999px;\s*\}", sheet))
    check(ok, "the loading bars take Clay Light's colors too, the button gray with an accent chunk that moves, or fades "
          "where the system asks for less motion, each with round ends" + ("" if ok else f"; {chrome}"))
    scroll_bars(pop, js, choose_icon)
    choose_icon("Sage Light")
    wait(lambda: js("model.prefs.color==='sage' && model.prefs.variant==='light'"))
    choose_icon("Match app theme")
    js("el('appearance').click();true")
    check(wait(lambda: js("model.prefs.color==='sage' && model.prefs.variant==='auto' && model.prefs.theme==='System'")) and
          Catalog().prefs["theme"] == "System", "Match app theme and the theme button return to the system appearance")
    js(menu_item("New pack…", files=True))
    check(wait(lambda: js("el('editor').open && el('assignments').children.length===128")) and js("""
        [...el('assignments').children].some(r => r.firstChild.textContent === '.psb (PhotoCraft)') &&
            [...el('assignments').children].filter(r => r.firstChild.textContent.includes('(')).length === 104"""),
          "the pack editor lists 24 apps and 104 file formats with their apps")
    js("el('editor').close();true")
    check(wait(lambda: not pop.modal and js("!el('editor').open")), "closing the editor returns to Manage Icons")
    js("el('packs').click();el('packOptions').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));true")
    check(js("el('packOptions').hidden"), "Escape dismisses the pack list")
    drag_grip(-18, -16)
    check(wait(lambda: tab_size(Catalog().prefs,"manage") == (818,590)), "the visible grip shrinks Manage Icons")
    drag_at(pop, 814, 295, 18, 0)
    check(wait(lambda: tab_size(Catalog().prefs,"manage") == (836,590)), "the right edge changes only the width")
    drag_at(pop, 418, 586, 0, 16)
    check(wait(lambda: tab_size(Catalog().prefs,"manage") == (836,606)), "the bottom edge changes only the height")
    drag_given_up(pop, 4, 303, 26, 0)
    tray_box = app.tray.get_geometry()[2]
    check(pop.bounds()[1] >= tray_box.y + tray_box.height, "tray popup leaves the panel click target exposed")
    (home / "tray-center").write_text(f"{tray_box.x+tray_box.width//2} {tray_box.y+tray_box.height//2}\n")
    check(js("el('version').href") == desktop.PROJECT and desktop.VERSION in js("el('version').textContent"), "clickable version links to the BetterIcon project")
    check(wait(lambda: js("[...el('preview').querySelectorAll('img')].every(i=>i.complete&&i.naturalWidth>0)")), "the packaged preview images render")
    web_webp(app, js)
    webp_main_loop(app)
    capture = os.environ.get("BETTERICON_TEST_CAPTURE")
    if capture:
        area = pop.win.get_allocation()
        shot = Gdk.pixbuf_get_from_window(pop.win.get_window(),0,0,area.width,area.height)
        shot.savev(capture,"png",[],[])
    reviewed, texts, lists = [], [], []
    def answer_review(response):
        def respond():
            for dialog in Gtk.Window.list_toplevels():
                if isinstance(dialog, Gtk.MessageDialog) and dialog.get_visible():
                    reviewed.append(response)
                    texts.append(dialog.get_property("secondary-text") or "")
                    lists.append(review_rows(dialog))
                    dialog.response(response)
                    return False
            return True
        GLib.timeout_add(40, respond)
    answer_review(Gtk.ResponseType.CANCEL)
    js("el('apply').click();true")
    check(wait(lambda: bool(reviewed) and not pop.native) and json.loads(app.icons.file.read_text()) == {},
          "canceling the graphical apply review preserves restored entries")
    # Only Apply changes the Launcher. It then shows the applied pack's artwork.
    shown = "model.apps.find(a => a.craft === 'PhotoCraft').image"
    chosen = "model.preview.find(p => p.craft === 'PhotoCraft').image"
    check(js(shown) != js(chosen), "before Apply the Launcher shows another icon than the selected pack's")
    answer_review(Gtk.ResponseType.OK)
    js("el('apply').click();true")
    check(wait(lambda: len(reviewed) == 2 and not pop.native and len(json.loads(app.icons.file.read_text())) == 1),
          "accepting the graphical review applies the selected pack")
    entry = next(e for e in app.catalog.entries.values() if e.craft == "PhotoCraft")
    applied_icon = Path(entry.info.get_string("Icon"))
    check(wait(lambda: js(shown) == js(chosen)) and Catalog().prefs["appliedPack"] == personal_app and
          applied_icon.read_bytes() == app.pack.icons["PhotoCraft"].read_bytes(),
          "the Launcher adopts a pack once it was applied")

    def in_use(group="apps"):
        """What the page is told and shows of one side: the pack in use, whether there is something to put back, what stands beside the
        chosen pack on its closed list, and its button: its words, or None while it is hidden, and whether it has the accent color."""
        button, picker = ("applyFiles", "filePacks") if group == "files" else ("apply", "packs")
        return js(f"""[model.applied.{group}, model.canRestore.{group}, el('{picker}').lastElementChild.textContent.split('·').pop().trim(),
            el('{button}').hidden ? null : el('{button}').textContent, el('{button}').classList.contains('primary')]""")
    seen = [in_use()]
    # The original icons chosen: the button puts them back. Settings that were lost since don't say what is in use.
    app.catalog.update(selected=DEFAULT_ID)
    app.render()
    seen.append(in_use())
    app.catalog.update(selected=personal_app, appliedPack=DEFAULT_ID)
    app.render()
    seen.append(in_use())
    app.catalog.update(appliedPack=personal_app)
    app.render()
    want = [[personal_app, True, "In use", "Apply icons…", False], [personal_app, True, "", "Restore ArtCraft defaults…", False],
            [None, True, "", "Apply icons…", True]]
    check(seen == want, "the applied pack is in use in its list and its button is plain, the original icons can be put back while they are chosen, "
          "and nothing is in use where nobody knows" + ("" if seen == want else f"; {seen}"))
    answer_review(Gtk.ResponseType.OK)
    js(menu_item("Restore app defaults…"))
    check(wait(lambda: len(reviewed) == 3 and not pop.native and json.loads(app.icons.file.read_text()) == {}) and
          wait(lambda: js(shown) != js(chosen)) and Catalog().prefs["appliedPack"] == DEFAULT_ID and
          js(shown) == app.art(app.system_icon(next(e for e in app.catalog.entries.values() if e.craft == "PhotoCraft"))),
          "restoring every default returns the Launcher to the original icons")
    seen = [in_use(), "Restore app defaults…" in js(pack_menu())]
    want = [[DEFAULT_ID, False, "", "Apply icons…", True], False]
    check(seen == want, "with the original icons back there is nothing to restore, and the chosen pack is to be applied again" +
          ("" if seen == want else f"; {seen}"))
    # Its one app gets its own icon back on its tile. New apps would still get the pack's.
    answer_review(Gtk.ResponseType.OK)
    js("el('apply').click(); true")
    wait(lambda: len(reviewed) == 4 and not pop.native and app.status == f"PhotoCraft has {desktop.of(app.pack.name)} icon.")
    answer_review(Gtk.ResponseType.OK)
    can = "[model.canRestore.crafts, ...['PhotoCraft', 'FilmCraft'].map(canRestoreApp)]"
    crafts = [js(can)]
    js("send('review', {restore: true, only: 'PhotoCraft'}); true")
    wait(lambda: len(reviewed) == 5 and not pop.native and app.status == "PhotoCraft has its own icon back.")
    crafts.append(js(can))
    ok = crafts == [[["PhotoCraft"], True, False], [[], False, False]]
    check(ok, "the page is told which apps have an icon of BetterIcon's, so that the item that puts one app's own icon back can be chosen "
          "for them alone" + ("" if ok else f"; {crafts}"))
    seen = [in_use(), "Restore app defaults…" in js(pack_menu())]
    app.catalog.update(selected=DEFAULT_ID)
    app.render()
    seen.append(in_use())
    js("el('apply').click(); true")
    wait(lambda: js("model.status") == "The original icons are in use.")
    seen += [in_use(), app.status, len(reviewed), Catalog().prefs["appliedPack"], Catalog().prefs["restored"]]
    want = [[personal_app, True, "In use", "Apply icons…", False], True, [personal_app, True, "", "Restore ArtCraft defaults…", False],
            [DEFAULT_ID, False, "In use", None, False], "The original icons are in use.", 5, DEFAULT_ID, []]
    check(seen == want, "a pack that is in use with nothing left to put back can be ended all the same: the button and the menu offer the original "
          "icons, no question comes, and the status line says that they are in use" + ("" if seen == want else f"; {seen}"))
    app.catalog.update(selected=personal_app)
    app.render()
    webp_apply(app, js, answer_review, reviewed)
    # The file type pack applies through its own review, and its restore puts the file types back.
    sample = home / "sample.pcraft"
    sample.write_text("project data")
    def sample_icon():
        return subprocess.check_output(["gio", "info", "-a", "standard::icon", str(sample)], text=True)
    # While PhotoCraft opens PNG files, the pack changes their icon, and Files shows previews for them instead.
    photo = Path(os.environ["XDG_DATA_DIRS"].split(":")[0]) / "applications/org.artcraft.PhotoCraft.desktop"
    Gio.DesktopAppInfo.new_from_filename(str(photo)).set_as_default_for_type("image/png")
    try:
        asked = len(reviewed)
        answer_review(Gtk.ResponseType.CANCEL)
        js("el('applyFiles').click();true")
        answered = wait(lambda: len(reviewed) == asked + 1 and not pop.native)
    finally:
        Gio.AppInfo.reset_type_associations("image/png")
    names = [row[1] for row in lists[-1] if not row[0]]
    check(answered and texts[-1] == f"{len(names)} file types get its icons. You can put the original ones back at any time. Files shows previews "
          "instead of these icons for .png." and {".pcraft", ".png"} <= set(names),
          "the window before Apply file icons counts the file types, names them and says that they can have their own icons back. While PhotoCraft "
          f"opens PNG files it says that Files shows previews of them instead; {texts[-1]!r}, {names}")
    asked = len(reviewed)
    answer_review(Gtk.ResponseType.OK)
    js("el('applyFiles').click();true")

    def themed():
        """What the status line says once the pack's icons are on, by BetterIcon's own record."""
        return f"{len(app.projects.applied())} file types have Standard’s icons."
    # Apply runs on the worker, behind any file icon check that is under way.
    check(wait(lambda: len(reviewed) == asked + 1 and not pop.native and js("model.status").startswith(themed()), 60) and
          len(app.projects.applied()) > 1 and ".pcraft" in app.projects.applied() and "bettericon-project-pcraft-" in sample_icon(),
          "accepting the file review applies the file type pack to the file types its apps own")
    looked, native_restorable = [], app.projects.restorable
    app.render()
    with patch.object(app.projects, "restorable", lambda: looked.append(True) or native_restorable()):
        for _ in range(4):
            app.render()
        same = len(looked)
        os.utime(app.projects.record)
        for _ in range(2):
            app.render()
    seen = [in_use("files"), "Restore file icons…" in js(pack_menu(files=True)), same, len(looked)]
    want = [["Craft-Icons-Komplett/Standard", True, "In use", "Apply file icons…", False], True, 0, 1]
    check(seen == want, "the file type pack is in use and can be taken back, which is looked up again only once BetterIcon's record is another" +
          ("" if seen == want else f"; {seen}"))
    status = js("model.status")
    rows = lookups(sample, 4, ["Adwaita:48:1"]) + lookups(sample, 3, ["Adwaita:48:1"])
    checked(status == themed() + " Press F5 in open Files windows." and ".pcraft" in [row[1] for row in lists[-1]] and ours(rows),
            "the Apply status says how many file types have the pack's icons and asks for F5 in open Files windows, the review lists .pcraft, "
            "and GTK 3 and GTK 4 draw its icon",
            rows + [(status, "status"), (str(lists[-1]), "review")])
    # The same pack once more: every file type has its icon. The second time one of the icon files is gone.
    record, asked, again = json.loads(app.projects.record.read_text()), len(reviewed), []
    files = {path: path.read_bytes() for path in (app.projects.base / rel for rel in record["files"])}
    lost = next(path for path in files if path.name.startswith("bettericon-project-pcraft-"))
    for _ in range(2):
        app.status = ""
        app.catalog.update(fileApplied=None)
        app.render()
        js("el('applyFiles').click();true")
        wait(lambda: app.status != "" and not app.catalog_busy and js("!working"), 60)
        again.append([app.status.startswith(themed()), len(reviewed) - asked, app.catalog.prefs["fileApplied"], {path: path.read_bytes() for path in files} == files,
                      json.loads(app.projects.record.read_text())["types"] == record["types"]])
        if len(again) == 1:
            lost.unlink()
    ok = again == [[True, 0, "Craft-Icons-Komplett/Standard", True, True]] * 2
    check(ok, "Apply file icons asks nothing where every file type has the pack's icon already. It makes an icon file that is gone again, the "
          "status line says how many file types have the pack's icons, and the pack is in use" + ("" if ok else f"; {again}, {app.status!r}"))
    icons, log = app.projects.base, Tee(sys.stderr)

    def settle():
        """Wait until no file icon check is due, running or finishing."""
        for _ in range(3):
            wait(lambda: not app.reconcile_timer, 10)
            app.worker.submit(lambda: None).result(60)
            wait(lambda: False, .3)

    def roots():
        return {p.name: p.stat().st_mtime_ns for p in icons.iterdir()}, app.projects.record.read_bytes()
    # GTK signals 'changed' when it sees the theme folders BetterIcon wrote. The check that starts writes nothing,
    # so GTK sees no further change and the checks stop there.
    default = Gtk.IconTheme.get_default()
    with patch.object(sys, "stderr", log):
        default.rescan_if_needed()
        settle()
        # GTK now holds the theme folders as they are.
        default.has_icon("image-missing")
        before, checks = roots(), log.text().count("checking file icons")
        default.emit("changed")
        settle()
        again = default.rescan_if_needed()
    check(not again and roots() == before and log.text().count("checking file icons") == checks + 1,
          "the file icon check BetterIcon's own writes set off writes nothing, so GTK sees no more changes and no more checks start")
    from project_icons import Result
    record = json.loads(app.projects.record.read_text())
    applied = Result(types=record["types"], files={str(icons / f) for f in record["files"]})
    started = time.monotonic()
    kept = app.check_files(applied)
    took = time.monotonic() - started
    stray = Result(types={"application/x-bitest-kept": dict(icon="bettericon-project-bitestkept-0123456789abcdef", key=".bitestkept",
                                                            globs=[], suffixes=[".bitestkept"])})
    check(kept == {"Adwaita": []} and app.check_files(stray) == {"Adwaita": [".bitestkept"]},
          f"the GTK 3 self-check finds BetterIcon's file for each of the {len(record['types'])} applied file types and names one the theme keeps")
    print(f"The self-check of {len(record['types'])} file types took {took * 1000:.0f} ms.", flush=True)
    # Each icon theme setting, through the app's own watcher, brings the file icons to a theme installed after Apply.
    gtk_settings, gnome_settings = Gtk.Settings.get_default(), Gio.Settings.new("org.gnome.desktop.interface")
    switches = []
    for theme, signal, read, write, title in (
            ("BetterIconTest-Switch", "notify::gtk-icon-theme-name", lambda: gtk_settings.get_property("gtk-icon-theme-name"),
             lambda name: gtk_settings.set_property("gtk-icon-theme-name", name),
             "switching GTK's icon theme setting to a theme installed after Apply gives it the file icons, and GTK 3 and GTK 4 draw them"),
            ("BetterIconTest-Switch2", "changed::icon-theme", lambda: gnome_settings.get_string("icon-theme"),
             lambda name: gnome_settings.set_string("icon-theme", name), "switching GNOME's icon theme setting does the same")):
        switches.append(test_theme(theme, "hicolor", {"scalable/mimetypes": SCALABLE}, ["application-x-generic"]))
        folder, previous = icons / theme, read()
        try:
            with patch.object(sys, "stderr", log):
                write(theme)
                # The app logs the signals that started each check.
                moved = wait(lambda: folder.is_dir() and any(folder.rglob("bettericon-project-pcraft-*.svg")) and
                             signal in log.text(), 15)
        finally:
            write(previous)
        # Setting the theme back is a trigger too. Its check starts before the next switch.
        wait(lambda: not app.reconcile_timer, 10)
        rows = lookups(sample, 4, [f"{theme}:48:1"]) + lookups(sample, 3, [f"{theme}:48:1"])
        checked(moved and ours(rows), title, rows)
    for theme in switches:
        shutil.rmtree(theme)
    # A theme folder BetterIcon cannot write, named in the status line until a later check places the icons there.
    blocked_theme = test_theme("BetterIconTest-Blocked", "hicolor", {"scalable/mimetypes": SCALABLE}, ["application-x-generic"])
    locked, link = home / "read-only theme folder", icons / "BetterIconTest-Blocked"
    locked.mkdir(mode=0o555)
    note = "File icons could not be added to the BetterIconTest-Blocked icon theme."

    def placed_there():
        return link.is_dir() and not link.is_symlink() and any(link.rglob("bettericon-project-pcraft-*.svg"))
    try:
        settle()
        link.symlink_to(locked)
        app.reconcile_files("a test")
        named = wait(lambda: app.status == note and js("model.status") == note, 30)
        link.unlink()
        app.reconcile_files("a test")
        cleared = wait(lambda: app.status == "" and js("model.status") == "" and placed_there(), 30)
        # The same theme blocked again for an Apply, whose status then names it.
        settle()
        shutil.rmtree(link)
        link.symlink_to(locked)
        js("el('applyFiles').click();true")
        applied = wait(lambda: not app.catalog_busy and app.status.endswith(" " + note) and js("model.status") == app.status, 60)
        status = app.status
        link.unlink()
        app.reconcile_files("a test")
        solved = wait(lambda: js("model.status") == status[:-len(" " + note)] and placed_there(), 30)
    finally:
        if link.is_symlink():
            link.unlink()
        shutil.rmtree(blocked_theme)
        locked.chmod(0o755)
        locked.rmdir()
    check(named and cleared, "a check names an icon theme whose folder BetterIcon cannot write, and a later check that "
          "places the file icons there takes the note back")
    check(applied and solved and status.startswith(themed()),
          "an Apply status that names such a theme loses that sentence once a later check places the file icons there")
    status_notes(app, settle)
    asked = len(reviewed)
    answer_review(Gtk.ResponseType.CANCEL)
    js(menu_item("Remove pack…", files=True))
    check(wait(lambda: len(reviewed) == asked + 1 and not pop.native) and
          texts[-1].startswith("Standard is in use. BetterIcon keeps its files to give new apps and file types its icons") and
          js("model.filePack.id") == "Craft-Icons-Komplett/Standard",
          "while a pack's file icons are applied, the question before it is removed says that it is in use and that its files stay")
    # A pack of both kinds, removed from the app list, leaves the file type list too.
    both_kinds = app.packs.save("Both kinds", "Fixture", {"PhotoCraft": png_square(64), ".pcraft": png_square(64, 0x3a7bb0ff)})
    app.catalog.update(selected=both_kinds)
    app.render()
    try:
        asked = len(reviewed)
        answer_review(Gtk.ResponseType.CANCEL)
        js(menu_item("Remove pack…"))
        answered = wait(lambda: len(reviewed) == asked + 1 and not pop.native)
    finally:
        app.catalog.update(selected=personal_app)
        app.packs.remove(app.packs.all[both_kinds])
        app.render()
    check(answered and texts[-1] == ("Applied icons keep their artwork. Its images are deleted from this computer once nothing uses them. "
                                     "Export the pack first if you want to keep it. It leaves both the app and the file type list."),
          "the question before a personal pack is removed says that applied icons keep theirs, that its images are deleted, and of one of both kinds "
          f"that it leaves both lists; {texts[-1]!r}")
    asked = len(reviewed)
    app.catalog.update(fileSelected=DEFAULT_ID)
    app.render()
    seen, count = [in_use("files")], len(app.projects.restorable())
    answer_review(Gtk.ResponseType.OK)
    js("el('applyFiles').click();true")
    wait(lambda: len(reviewed) == asked + 1 and not pop.native and js("model.status").startswith(f"{count} "), 60)
    check(js("model.status") == f"{count} file types have their own icons back. Press F5 in open Files windows." and count > 1 and
          app.projects.applied() == [] and "bettericon-project-pcraft-" not in sample_icon(),
          "Restore original file icons returns the file types to their original icons, and the status says how many")
    wait(lambda: js("!working"))
    seen.append(in_use("files"))
    want = [["Craft-Icons-Komplett/Standard", True, "", "Restore original file icons…", False], [DEFAULT_ID, False, "In use", None, False]]
    check(seen == want, "with the original file icons chosen the button puts them back, and it is gone once they are" + ("" if seen == want else f"; {seen}"))
    app.catalog.update(fileSelected="Craft-Icons-Komplett/Standard")
    app.render()
    restored(app.projects, sample, "Restore file icons removes every icon file, folder and stored image BetterIcon made, "
             "including those for themes installed after Apply, and GTK draws the themes' icons again")
    # The menu beside each list removes the pack chosen in it. The downloaded pack asks Clear local copy (0) or Remove from list (1).
    asked = len(reviewed)
    answer_review(1)
    js(menu_item("Remove pack…", files=True))
    check(wait(lambda: len(reviewed) == asked + 1 and not pop.native and
               js("model.filePack.default && !model.packs.some(p => p.id === 'Craft-Icons-Komplett/Standard')")) and
          js("model.pack.id") == personal_app and texts[-1].startswith("Clear local copy deletes its downloaded files.") and
          "takes the pack off the list until you choose Show again in Settings." in texts[-1] and js("model.settings.removedPacks") == 1,
          "Remove pack takes the chosen file type pack off the lists and keeps the app pack")
    js("send('unhide');true")
    check(wait(lambda: js("model.packs.some(p => p.id === 'Craft-Icons-Komplett/Standard')")) and
          app.packs.all["Craft-Icons-Komplett/Standard"].status == "Download" and js("model.settings.removedPacks") == 0,
          "Show again brings the removed file type pack back, to download again")
    # The checks below use its artwork.
    app.packs.use_rows(app.packs.acquire("Craft-Icons-Komplett/Standard"), ["Craft-Icons-Komplett/Standard"])
    app.render()
    unlisted_review(app, settle, js, answer_review, reviewed, texts, lists)
    unlisted_live(app, settle, js)
    unlisted_summary(app, settle, js)
    file_routes(app, js)
    long_reviews(app, js, settle)
    plain_failures(app, js)
    mended_packs(app, js)
    lost_items(app, js, settle)
    asked = len(reviewed)
    app.status = "What was told before."
    answer_review(0)
    js(menu_item("Remove pack…"))
    check(wait(lambda: len(reviewed) == asked + 1 and not pop.native and js("model.pack.default && el('apply').hidden")) and
          personal_app not in app.packs.all and js(pack_menu()) == ["New pack…", "Import…"] and js("model.status") == "Pack removed.",
          "Remove pack removes the chosen personal app pack, says so on the status line and returns to the ArtCraft default")
    a = join()
    for tab,size in [("launcher",(301,241)),("manage",(836,606))]*2:
        switch(tab,size)
        check(a == join(), "rendered divider remains at the same screen coordinates")
    xdo("key","ctrl+alt+a")
    ready("launcher",(301,241))
    check(js("el('launcherShortcut').textContent.includes('Ctrl+Alt+A')"), "compact Launcher shows the active shortcut")
    launcher_scroll_bar(pop, js)
    js("el('launcherShortcut').click();true")
    check(wait(lambda: js("el('hotkey').open")), "shortcut footer opens the editor")
    check(js("el('modifiers').innerText.includes('Alt') && el('modifiers').innerText.includes('Super')"), "editor uses Linux modifier names")
    js("el('key').value='B';el('saveKey').click();true")
    check(wait(lambda: js("!el('hotkey').open && el('launcherShortcut').textContent.includes('Ctrl+Alt+B')")), "save a new global shortcut from the UI")
    from shortcuts import XShortcut
    taken = XShortcut(lambda: None)
    try:
        taken.use({**DEFAULT_KEY, "key": "K"})
        js("el('launcherShortcut').click();true")
        wait(lambda: js("el('hotkey').open"))
        js("el('key').value='K';el('saveKey').click();true")
        wait(lambda: js("el('keyError').textContent !== ''"), 5)
        told = js("[el('keyError').textContent, el('hotkey').open]")
    finally:
        taken.close()
        js("el('hotkey').close();true")
        wait(lambda: not pop.modal)
    check(told == ["That shortcut is already in use. Choose another combination.", True] and app.catalog.prefs["hotkey"]["key"] == "B",
          f"a shortcut that another program has is refused in the window with what to do, and the one before stays; {told}")
    drag_grip(24, 17)
    check(wait(lambda: tab_size(Catalog().prefs,"launcher") == (325,258)), "the visible grip grows Launcher")
    # Resize through the window manager and then verify both dimensions after a second launch.
    xdo("windowsize", pop.win.get_window().get_xid(), 326, 258)
    check(wait(lambda: tab_size(Catalog().prefs,"launcher") == (326,258)), "resize persists just the active tab's new dimensions")
    check(tab_size(Catalog().prefs,"manage") == (836,606), "inactive tab retains its own saved dimensions")
    pop.hide()
    xdo("key","ctrl+alt+b")
    ready("launcher",(326,258))
    center = js("(() => {const r=el('apps').firstElementChild.getBoundingClientRect(); return [r.x+r.width/2,r.y+r.height/2]})()")
    _, x, y = pop.web.get_window().get_origin()
    xdo("mousemove", x + int(center[0]), y + int(center[1]))
    check(wait(lambda: js("getComputedStyle(el('apps').firstElementChild.firstChild).filter !== 'none' && selected.apps === ''")),
          "hover lightens the launcher's image without selecting or opening it")
    xdo("key", "Right")
    check(wait(lambda: js("!el('apps').classList.contains('pointer') && getComputedStyle(el('apps').querySelector('[aria-selected=true] img')).filter !== 'none'")),
          "keyboard navigation takes over the artwork highlight")
    xdo("mousedown", 1)
    try:
        check(wait(lambda: js("""(() => { const look = getComputedStyle(el('apps').firstElementChild.firstChild);
            return look.transform === 'matrix(0.92, 0, 0, 0.92, 0, 0)' && look.filter === 'brightness(0.82)'; })()""")) and
              not (home / "launched").exists(),
              "a held mouse button draws the Launcher artwork slightly smaller and darker")
    finally:
        xdo("mouseup", 1)
    check(wait(lambda: (home / "launched").exists() and not pop.win.get_visible()), "releasing the click launches a fixture app through its actual desktop entry")
    click()
    ready("manage",(836,606))
    click()
    check(wait(lambda: not pop.win.get_visible()), "second tray click hides the window")
    app.catalog.update(sizes={"launcher":[1120,510],"manage":[790,570]})
    click()
    ready("launcher",(1120,510))
    pop.hide()
    _, _, rect, _ = app.tray.get_geometry()
    xdo("mousemove",rect.x+rect.width//2,rect.y+rect.height//2,"click",3)
    check(wait(lambda: app.tray_menu is not None and app.tray_menu.get_visible()), "right-clicking the actual tray opens its native menu")
    check(any(i.get_label() == "Exit BetterIcon" for i in app.tray_menu.get_children()), "tray menu exposes Exit BetterIcon")
    app.tray_menu.popdown()
    # The model sent to the page lists packs by author, then name, and leads a pack's icons with ArtCraft Launcher.
    cardboard, chosen, sent, forward = "Craft-Icons-Zach/Cardboard", app.catalog.prefs["selected"], [], pop.js
    pop.js = lambda method, *args: (sent.append((method, args)), forward(method, *args))[1]
    try:
        app.catalog.update(selected=cardboard)
        app.render()
    finally:
        pop.js = forward
        app.catalog.update(selected=chosen)
    model = next(args[0] for method, args in reversed(sent) if method == "update")
    ids = [p["id"] for p in model["packs"]]
    def together(prefix):
        places = [i for i, key in enumerate(ids) if key.startswith(prefix)]
        return bool(places) and places == list(range(places[0], places[0] + len(places)))
    check(model["pack"]["id"] == cardboard and [p["craft"] for p in model["preview"][:3]] == ["ArtCraftLauncher", "AniCraft", "CADCraft"],
          "ArtCraft Launcher leads a pack's icons when the pack draws it")
    check(ids[0] == DEFAULT_ID and together("Craft-Icons-Zach/") and together("Craft-Icons-Mike22/") and
          ids.index("Craft-Icons-Mains/Stained Glass") < ids.index("Craft-Icons-Mike22/CraftApps AIO November - Dark") <
          ids.index(cardboard) < ids.index("Craft-Icons-Zach/Ink"), "packs are listed by author, then by name")
    settings_page(app, js)
    size_range(app, js)
    launcher_choices(app, js)
    launcher_eye(app, js)
    switching_in_app(app, js)
    beyond_in_app(app, js, settle)
    same_names_in_app(app, js, settle)
    others_in_app(app, js, settle)
    offers_in_app(app, js, settle)
    review_names(app, js, settle)
    window_stays(app, js, settle)
    app_updates(app, js)
    entry_watch(app, settle)
    new_app_watch(app, settle)
    new_app_shown(app, settle)
    backstop_check(app, settle)
    review_race(app, settle)
    late_folder(app, settle)
    launcher_route(app, settle)
    arrival_status(app, settle)
    developer_builds_check(app, settle)
    superseded_in_app(app, settle)
    unused_in_app(app, js, settle)
    wrong = [one for one in ASKED if len(one[1]) < 2 or not all(one[1].values()) or one[2] in (None, "Cancel", "Not now")]
    kinds = {title.split()[0] for title, _, _ in ASKED}
    check(not wrong and {"Apply", "Restore", "Remove", "Turn", "Icons"} <= kinds,
          "Return does what a question asks, in each that came here: before an Apply, a Restore, removing a pack or an app, turning icons beyond "
          f"ArtCraft off, and for more apps. Every button says what it does as the pointer rests on it; {len(ASKED)} questions" +
          ("" if not wrong else f"; {wrong}, {sorted(kinds)}"))
    app.render()
    app.catalog.update(sizes={"launcher":[326,258],"manage":[836,606]})
    print("Registered binding",label(app.catalog.prefs["hotkey"]),flush=True)
    app.quit()


if __name__ == "__main__":
    if sys.argv[2:] == ["--resize-only"]:
        message_beside_window()
        compositor_resize()
        gnome_starts()
    elif sys.argv[2:3] == ["--offer"]:
        # One start for offer_checks, in the private home the parent made. The parent counts its checks.
        offer_session(sys.argv[3])
        loose_errors(f"the offer start '{sys.argv[3]}'")
        sys.exit(0)
    elif sys.argv[2:] == ["--update-in-place"]:
        update_session()
    elif sys.argv[2:3] == ["--start"]:
        # The same for start_checks.
        start_session(sys.argv[3])
        loose_errors(f"the start '{sys.argv[3]}'")
        sys.exit(0)
    elif sys.argv[2:3] == ["--page"]:
        # The same for page_checks.
        page_session()
        loose_errors("the page's session")
        sys.exit(0)
    else:
        core()
        gui()
    loose_errors("the run")
    if PROBE:
        print(f"Probe run: {count} checks passed, {len(reported) - count} failed.", flush=True)
    print(f"{count} Linux checks passed.",flush=True)
