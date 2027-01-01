#!/usr/bin/python3
"""Install the packaged application for the current XDG desktop user."""
import argparse
import fcntl
import hashlib
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import time
import venv
from pathlib import Path

PACKAGE = Path(__file__).resolve().parent
DATA = Path(os.environ.get("XDG_DATA_HOME", Path.home() / ".local/share"))
CONFIG = Path(os.environ.get("XDG_CONFIG_HOME", Path.home() / ".config"))
ROOT = DATA / "bettericon-desktop"
BIN = Path.home() / ".local/bin/bettericon"
DESKTOP = DATA / "applications/com.omegadarling.BetterIcon.desktop"
AUTOSTART = CONFIG / "autostart/com.omegadarling.BetterIcon.desktop"
OWNER = "X-BetterIcon-Desktop=true"


def quote_exec(path):
    value = str(path)
    for c in ('\\', '"', '\x60', '$'):
        value = value.replace(c, '\\' + c)
    return '"' + value.replace('%', '%%').replace('\\', '\\\\') + '"'


def write(path, data, mode):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as out:
        tmp = Path(out.name)
        out.write(data)
        os.fchmod(out.fileno(), mode)
    try:
        os.replace(tmp, path)
    finally:
        tmp.unlink(missing_ok=True)


def link(path, target):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=path.parent) as temp:
        staged = Path(temp) / "link"
        staged.symlink_to(target)
        os.replace(staged, path)


def ask_bus(method):
    """What the session bus answers about the name BetterIcon has while it runs."""
    from gi.repository import Gio, GLib
    bus = Gio.bus_get_sync(Gio.BusType.SESSION)
    return bus.call_sync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", method,
                         GLib.Variant("(s)", ("com.omegadarling.BetterIcon",)), None, 0, 2000, None).unpack()[0]


def running():
    return ask_bus("NameHasOwner")


def writing(seconds):
    """The locks BetterIcon holds while it changes app or file icons, taken here: nothing is under way while they are held.
    Waits for a change that is, as on a slow disk, and returns None when it takes longer than that."""
    taken, until = [], time.monotonic() + seconds
    for name in ("desktop-backups.lock", "project-file-icons.lock"):
        path = DATA / "bettericon" / name
        if not path.is_file():
            continue
        file = path.open("a")
        taken.append(file)
        while True:
            try:
                fcntl.flock(file, fcntl.LOCK_EX | fcntl.LOCK_NB)
                break
            except BlockingIOError:
                if time.monotonic() > until:
                    for held in taken:
                        held.close()
                    return None
                time.sleep(0.2)
    return taken


def end():
    """End the BetterIcon that runs but doesn't answer, as versions up to 1.36.2 do after a start that failed: they have no
    window then, and --quit waits for them in vain. Only a process that runs the app installed here is ended, and not while
    it writes icons: it doesn't answer then either. Returns the number of the process, or None when it has gone by itself."""
    from gi.repository import GLib
    locks = writing(120)
    if locks is None:
        raise ValueError("BetterIcon is still changing icons. Try again when it is done.")
    try:
        return end_process(GLib)
    finally:
        for lock in locks:
            lock.close()


def end_process(GLib):
    try:
        pid = ask_bus("GetConnectionUnixProcessID")
    except GLib.Error:
        return None
    here = os.path.realpath(ROOT) + os.sep
    try:
        command = [os.fsdecode(part) for part in Path(f"/proc/{pid}/cmdline").read_bytes().split(b"\0")]
        if any(part.endswith("/desktop/bettericon.py") and os.path.realpath(part).startswith(here) for part in command):
            os.kill(pid, signal.SIGTERM)
    except OSError:
        # It has just gone, or it is another user's. Whether the name is free tells.
        pass
    return pid


def stop():
    """Quit the BetterIcon that runs, so its files can be replaced or removed."""
    if not (BIN.is_file() and os.environ.get("DBUS_SESSION_BUS_ADDRESS") and running()):
        return
    try:
        # It finishes its icon changes first, for ten seconds at most.
        asked = subprocess.run([BIN, "--quit"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=12)
        answered = asked.returncode == 0
    except subprocess.TimeoutExpired:
        answered = False
    pid = None if answered else end()
    for _ in range(30):
        if not running():
            return
        time.sleep(0.15)
    if answered:
        raise ValueError("Close the active BetterIcon dialog and try again.")
    raise ValueError("BetterIcon is running, but it doesn’t answer and can’t be ended from here. "
                     f"End {f'process {pid}' if pid else 'it'} and try again.")


def give_back_shortcut():
    """Take the Launcher's shortcut out of GNOME's settings. BetterIcon does so when it quits, but one that had to be ended, or
    whose session ended, has left it there, for a command that is about to go. A shortcut of another command stays."""
    python, code = ROOT / "venv/bin/python", ROOT / "current/desktop"
    ask = ("import sys; sys.path.insert(0, sys.argv[1])\n"
           "from shortcuts import SCHEMA, GnomeShortcut, Gio\n"
           "if Gio.SettingsSchemaSource.get_default().lookup(SCHEMA, True): GnomeShortcut(sys.argv[2]).close()\n")
    if python.is_file():
        subprocess.run([python, "-c", ask, code, BIN], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=20)


def webp_warning(python):
    """Warn, without stopping the installation, when this computer cannot decode WebP pack artwork: no libwebp that
    ctypes can load and no GdkPixbuf WebP loader. Packs with PNG artwork work either way."""
    probe = ("import ctypes, ctypes.util, gi\n"
             "gi.require_version('GdkPixbuf', '2.0')\n"
             "from gi.repository import GdkPixbuf\n"
             "def lib():\n"
             "    for name in ('libwebp.so.7', 'libwebp.so.6', ctypes.util.find_library('webp')):\n"
             "        try:\n"
             "            if name and ctypes.CDLL(name).WebPDecodeRGBAInto:\n"
             "                return True\n"
             "        except (OSError, AttributeError):\n"
             "            pass\n"
             "    return False\n"
             "raise SystemExit(0 if lib() or any(f.get_name() == 'webp' for f in GdkPixbuf.Pixbuf.get_formats()) else 3)\n")
    done = subprocess.run([python, "-c", probe], capture_output=True)
    if done.returncode:
        print("Warning: this computer can't read WebP artwork, so icons a pack has only as WebP are left out. "
              "Install libwebp or a GdkPixbuf WebP loader.", file=sys.stderr)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--no-start", action="store_true")
    parser.add_argument("--uninstall", action="store_true")
    options = parser.parse_args()
    for file in (DESKTOP, AUTOSTART):
        if file.is_symlink() or (file.exists() and OWNER not in file.read_text().splitlines()):
            raise ValueError(f"{file} belongs to another application.")
    if os.path.lexists(BIN) and (not BIN.is_symlink() or Path(os.readlink(BIN)) != ROOT / "launcher"):
        raise ValueError(f"{BIN} belongs to another application.")
    if ROOT.exists() and not (ROOT / "installed-by-bettericon").is_file():
        raise ValueError(f"Unrecognized installation directory {ROOT}.")
    if options.uninstall:
        if not ROOT.is_dir():
            return
        stop()
        give_back_shortcut()
        for file in (DESKTOP, AUTOSTART, BIN):
            file.unlink(missing_ok=True)
        shutil.rmtree(ROOT)
        print("BetterIcon was uninstalled. Your packs, your settings and the icons you applied are preserved. To put the original "
              "icons back, install BetterIcon again and restore them. App icons left applied keep the pack's icons but no longer "
              "follow app updates, so a package update can leave an app's menu entry out of date.")
        return
    payload = PACKAGE / "app"
    inventory = (PACKAGE / "SHA256SUMS").read_text().splitlines()
    for row in inventory:
        signature, name = row.split("  ", 1)
        path = PACKAGE / name
        with path.open("rb") as stream:
            actual = hashlib.file_digest(stream, "sha256").hexdigest()
        if actual != signature:
            raise ValueError(f"Package verification failed for {name}.")
    import gi
    for ns, version in (("Gtk","3.0"), ("GdkX11","3.0"), ("WebKit2","4.1")):
        gi.require_version(ns, version)
    # An installation this one replaces makes it an upgrade, which BetterIcon reads at its first start: a new
    # installation offers to download the icon packs, an upgrade never does. Earlier versions' folders go below.
    # One that stopped before there was a version to run is none.
    upgrade = (ROOT / "current").is_symlink()
    ROOT.mkdir(parents=True, exist_ok=True)
    (ROOT / "installed-by-bettericon").touch()
    if upgrade:
        (ROOT / "upgraded").touch()
    env = ROOT / "venv"
    if not (env / "bin/python").is_file():
        venv.EnvBuilder(with_pip=False, system_site_packages=True).create(env)
    subprocess.run([env / "bin/python", "-c", "import gi; gi.require_version('WebKit2','4.1'); from gi.repository import WebKit2"], check=True)
    versions = ROOT / "versions"
    versions.mkdir(exist_ok=True)
    version = (payload / "VERSION").read_text().strip()
    content = hashlib.sha256(("\n".join(inventory)).encode()).hexdigest()[:12]
    dest = versions / (version + "-" + content)
    if not dest.exists():
        with tempfile.TemporaryDirectory(dir=versions) as temp:
            staged = Path(temp) / "app"
            shutil.copytree(payload, staged)
            staged.rename(dest)
    stop()
    link(ROOT / "current", dest)
    # Earlier versions could carry every pack and are large. Nothing reads them once this one is current:
    # settings, personal packs, downloaded packs and applied icons live outside the versions folder.
    for earlier in versions.iterdir():
        if earlier != dest and earlier.is_dir() and not earlier.is_symlink():
            shutil.rmtree(earlier, ignore_errors=True)
    write(ROOT / "launcher", (payload / "desktop/launcher").read_bytes(), 0o755)
    link(BIN, ROOT / "launcher")
    icon = ROOT / "current/Brand/betterIcon_icon_sage_dark.png"
    header = "[Desktop Entry]\nType=Application\nName=BetterIcon for ArtCraft\n" + OWNER + "\n"
    entry = header + "Exec=" + quote_exec(BIN) + " --launcher\nIcon=" + str(icon) + "\nTerminal=false\nCategories=Utility;\nStartupWMClass=bettericon\n"
    write(DESKTOP, entry.encode(), 0o644)
    # Open at login in Settings copies this entry to where the desktop looks for the programs it starts then, or deletes it there. A
    # first installation turns it on, and an upgrade leaves the choice alone, also one made in the desktop's own settings.
    login = header + "Exec=" + quote_exec(BIN) + " --tray\nIcon=" + str(icon) + "\nTerminal=false\n"
    write(ROOT / "login.desktop", login.encode(), 0o644)
    if not upgrade or AUTOSTART.is_file():
        chosen = re.findall(r"(?m)^(?:Hidden|X-.*Autostart-enabled)\s*=.*$", AUTOSTART.read_text(errors="replace")) if AUTOSTART.is_file() else []
        write(AUTOSTART, (login + "".join(line + "\n" for line in chosen)).encode(), 0o644)
    shutil.copy2(PACKAGE / "setup-desktop.py", ROOT / "uninstall.py")
    webp_warning(env / "bin/python")
    if not options.no_start:
        subprocess.Popen([BIN, "--tray"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)
    print(f"Installed BetterIcon {version} for {Path.home().name}. Open BetterIcon for ArtCraft from Applications.")


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, ImportError, subprocess.SubprocessError) as exc:
        sys.exit("BetterIcon setup: " + str(exc))
