#!/usr/bin/env python3
"""BetterIcon's Linux desktop entry point."""
import base64
import errno
import hashlib
import json
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass, replace
from functools import partial
import os
import re
import shutil
import signal
import stat
import subprocess
import sys
import time
import traceback
import uuid
import tarfile
from pathlib import Path
from threading import Event, Thread

# Keep the launcher's rendering choices out of the creative apps it opens.
_RENDER_ENV = {"GDK_BACKEND": "x11", "WEBKIT_DISABLE_DMABUF_RENDERER": "1", "LIBGL_ALWAYS_SOFTWARE": "1"}
_DESKTOP_ENV = {key: os.environ.get(key) for key in _RENDER_ENV}
os.environ.update(_RENDER_ENV)

import gi
gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
gi.require_version("GdkX11", "3.0")
from gi.repository import Gdk, GdkX11, Gio, GLib, Gtk, Pango


def start_failure(cause):
    """The message a start that fails ends with. No window is there for it to belong to. A long cause is cut, so the message
    fits on a small screen: the log has it whole."""
    cause = cause.rstrip(".") + "." if len(cause) <= 200 else cause[:199].rstrip() + "…"
    dlg = Gtk.MessageDialog(message_type=Gtk.MessageType.ERROR, buttons=Gtk.ButtonsType.CLOSE, text="BetterIcon couldn’t start",
                            title="BetterIcon for ArtCraft", window_position=Gtk.WindowPosition.CENTER)
    dlg.format_secondary_text("Open BetterIcon again. If this message comes back, install BetterIcon again. Your settings, your packs "
                              f"and the icons you applied stay as they are.\n\nWhat went wrong: {cause}")
    return dlg


crash_hook = sys.excepthook


def import_failed(kind, exc, trace):
    """A part that is missing or damaged, of the app or of the system, ends the start before there is an app to tell it."""
    crash_hook(kind, exc, trace)
    if sys.argv[1:] not in (["--quit"], ["--version"]) and Gdk.Display.get_default() is not None:
        start_failure(str(exc) or kind.__name__).run()


sys.excepthook = import_failed
gi.require_version("WebKit2", "4.1")

from catalog import (CRAFT, CUSTOM, DEFAULT_ID, DEFAULT_KEY, EXTRA_APPS, LEAD, MORE_CUSTOM, OPENING_PACK, OWN_ENTRY, PROJECT, VERSION,
                     Added, Catalog, DesktopIcons, EntryChanged, Program, added_app, added_apps, added_records, artcraft_apps, custom_key,
                     atomic, described, digest, discover, entry_name, entry_rows, followed, free_key, is_program, locked, made_entry, other_apps,
                     program_entries, program_name, programs, same_name, saved_records, settled, told_apart, use_apps, use_custom,
                     use_known_apps, with_programs, without_app, write_entry, developer_builds, developer_list, developer_packages,
                     developer_root, developer_stamp, launch_entries, load_json, log, reason, short_path,
                     with_developer_builds)
from project_icons import REVIEWED, ProjectIcons, ReviewChanged
from icon_queue import FINISHING, IconChange, IconQueue
import launcher_icons
import switching
import updates
import webp
from packs import (DAMAGED, FORMATS, GONE, LOST, MISSING, SHARED, UNNAMED, Packs, app_name, damaged_text, format_label,
                   item_label, left_out_text, row_files, side, stored_image, unused_text, writable)
from shortcuts import KEYS, backend, label
from window import STEPS, Popup

RES = Path(__file__).resolve().parent.parent
COLORS = ("clay", "copper", "mauve", "ochre", "sage", "slate", "stone", "teal", "cobalt", "crimson", "emerald", "fuchsia", "tangerine",
          "violet", "grayscale", "contrast")
# One color scheme per BetterIcon app icon, exported from the Windows app.
THEMES = json.loads((RES / "Catalog/themes.json").read_text(encoding="utf-8"))
# From here on the app itself tells what goes wrong.
sys.excepthook = crash_hook
LAUNCH = Path(os.environ.get("BETTERICON_LAUNCHER", str(Path.home() / ".local/bin/bettericon")))
PACK_CHECK_INTERVAL = 30 * 60
# How often, in seconds, BetterIcon looks whether half an hour passed without a check, so a check follows within a
# minute of that wherever the last one fell in the pack check's half-hour cycle.
BACKSTOP = 60
# A burst of icon theme signals brings applied file icons up to date once, this many milliseconds after the last.
RECONCILE_DELAY = 1500
# Package managers write many files in a burst, so the check after a change in an applications folder waits longer.
ENTRY_DELAY = 3000
# How many seconds after its start BetterIcon removes the downloads that earlier updates left behind, and how long it
# waits before it asks again while something else is under way.
SWEEP_DELAY = 30
# The changes in an applications folder that can concern BetterIcon's desktop entries or the default apps.
ENTRY_EVENTS = {Gio.FileMonitorEvent.CHANGED, Gio.FileMonitorEvent.CHANGES_DONE_HINT, Gio.FileMonitorEvent.CREATED,
                Gio.FileMonitorEvent.DELETED, Gio.FileMonitorEvent.MOVED_IN, Gio.FileMonitorEvent.MOVED_OUT,
                Gio.FileMonitorEvent.RENAMED}
ENTRY_FILES = ("mimeinfo.cache", "mimeapps.list", "defaults.list")
# How often, in milliseconds, a pack list that came by itself asks whether everything is closed, so that it can be shown.
QUIET = 250
# The guide that Help opens, beside each gear and at the right of the Settings page's foot.
HELP = PROJECT + "/blob/main/docs/HELP.md"
# BetterIcon's entry among the programs the desktop starts at login, and what turns such an entry off: the line of the specification,
# or a desktop's own.
LOGIN = Path(GLib.get_user_config_dir()) / "autostart" / OWN_ENTRY
LOGIN_OFF = re.compile(r"^(?:Hidden\s*=\s*true|X-.*Autostart-enabled\s*=\s*false)\s*$", re.IGNORECASE | re.MULTILINE)
# How often GitHub is asked about BetterIcon's own updates, and how soon again after an answer that can't be used.
UPDATE_INTERVAL, UPDATE_RETRY = 4 * 3600, 15 * 60
# How long an app that was asked to come to the front has for it, in milliseconds, before it is opened as ever.
COME_FORWARD = 600
# How long, in seconds, some work counts as under way after its end (BetterIcon.working). A click into another program while it
# kept the main thread is heard of only then, and nobody has read yet what came of it.
JUST_ENDED = 0.5
# What goes on beside the window while it looks through the apps and the packs (BetterIcon.read).
LOOKING_APPS, LOOKING_PACKS = "Looking for your apps…", "Looking for icon packs…"
# What the page asks for that changes icons, packs or the added apps, or needs all of them as they are. It comes after the icon changes
# that wait (BetterIcon.after_icons). So does an icon chosen in a pack's preview.
AFTER_ICONS = ("review", "reviewFiles", "editor", "savePack", "import", "export", "remove", "addApp", "removeApp", "beyond")
# How long, in seconds, an exit waits for icon changes that are not done.
LEAVE_WAIT = 10


class UT:
    """What the window says about BetterIcon's own updates: the Settings page, the dialog, and how an update goes."""
    TIP = "BetterIcon %s is available. Click to see what's new and to update."
    LATEST, OFFERED, SKIPPED = "You have the latest version.", "Version %s is out.", "You skipped version %s."
    NOT_READY, UNREACHED = "Version %s is out, but can't be installed yet.", "Couldn't reach GitHub."
    ON, OFF = "BetterIcon checks for its own updates.", "BetterIcon no longer checks for its own updates."
    CHECKING, NO_ANSWER = "Looking for a newer version of BetterIcon…", "GitHub didn't answer. Check your connection and try again."
    HEADING, SINCE = "BetterIcon %s is available", "You have %s. What's new since your version:"
    GONE, NEWER = "BetterIcon %s is no longer offered", "BetterIcon %s has come out meanwhile, so this now offers that one."
    NOTES_LOADING, NOTES_FAILED = "Loading what's new…", "Couldn't load what's new. Read it on GitHub, or update anyway."
    NOTES_EMPTY = "This release has no list of what's new."
    NOW = "Update now"
    NOW_TIP = "Downloads BetterIcon %s, closes BetterIcon, installs it and opens it again. Your settings, packs and icons stay as they are."
    DOWNLOAD, DOWNLOAD_TIP = "Open download page", "Opens the page with BetterIcon %s in your browser."
    NOT_REPLACEABLE = "This copy wasn't set up with install.sh, so it can't update itself."
    LATER, LATER_TIP, LATER_SKIPPED_TIP = "Later", "Closes this. Update available stays beside the version.", "Closes this. BetterIcon %s stays skipped."
    SKIP, SKIP_TIP = "Skip this update", "Hides Update available until a version after %s comes out. Settings still offers this one."
    UNSKIP, UNSKIP_TIP = "Stop skipping", "Closes this and shows Update available beside the version again."
    SKIP_DONE, SKIP_UNDONE = "Skipped BetterIcon %s. Settings still offers it.", "BetterIcon %s is offered again."
    CLOSE, CLOSE_TIP = "Close", "Closes this."
    CONNECTING, DOWNLOADING, DOWNLOADING_SOME = "Downloading BetterIcon %s…", "Downloading BetterIcon %s: %s of %s", "Downloading BetterIcon %s: %s"
    WAITING, INSTALLING = "Waiting for BetterIcon to finish with your icons…", "Installing BetterIcon %s. It closes and opens again by itself."
    SETUP_SLOW = "The installation hasn't finished yet. Keep waiting, or cancel: nothing has changed so far."
    DOWNLOAD_FAILED, TRY_AGAIN = "Couldn't download BetterIcon %s. %s", "Check your connection and try again."
    STILL_BUSY = "BetterIcon is still busy with your icons. Try again in a moment."
    INSTALL_FAILED, NOT_INSTALLED = "Couldn't install BetterIcon %s: %s You still have %s.", "the installation stopped"
    SETUP_STUCK = "The installation didn't finish, so you still have BetterIcon %s."
    UPDATED, NOT_UPDATED = "BetterIcon is now version %s.", "Couldn't install BetterIcon %s. You still have %s."


class BT:
    """What the window says about icons beyond ArtCraft's apps: the Windows app's words (BeyondTexts), with menu entries for its
    shortcuts and the applications menu for its Start menu."""
    TURNED_ON = "BetterIcon can now change the icons of other apps. Add one under Beyond ArtCraft."
    TURNED_ON_WITH = "Your added apps are back in BetterIcon. Apply your pack again to give them its icons."
    TURNED_OFF = "BetterIcon changes only ArtCraft apps again."
    OFF_TITLE, OFF_YES = "Turn off icons beyond ArtCraft?", "Turn off"
    OFF_TIP = "Give your added apps their own icons back and leave them alone."
    OFF_MANY = ("BetterIcon gives {0}, and the files they open, their own icons back. Nothing is uninstalled, and BetterIcon "
                "remembers them for when you turn this on again.")
    OFF_ONE = ("BetterIcon gives {0}, and the files it opens, their own icons back. Nothing is uninstalled, and BetterIcon "
               "remembers it for when you turn this on again.")
    # In the place of more names than three.
    OFF_COUNT = "your {0} added apps"
    TURNING_OFF = "Giving your added apps their own icons back…"
    ADD_TITLE, ADD_ACCEPT, ADD_TIP = "Add an app", "Add", "BetterIcon gives this app a tile in the Launcher and can change its icon."
    PICK = ("Choose the app to add. These are the apps in your applications menu and on your Desktop that BetterIcon does "
            "not change yet.")
    PICK_NONE = ("BetterIcon found no other app in your applications menu or on your Desktop. Choose program… adds one by "
                 "its program file. To look in one more folder, use Another apps folder in Settings.")
    SEARCH, SEARCH_TIP = "Search", "Type part of the app's name."
    ADDED = "Added {0}. Right-click its tile in the Launcher to choose an icon for it."
    NO_NAME = "BetterIcon can't add “{0}”. It needs a name with at least one letter or digit, and at most 40 of them."
    ALREADY_ADDED = "{0} is already one of your apps."
    ALREADY_HIDDEN = ALREADY_ADDED + " It is hidden from the Launcher. The eye beside Settings shows it."
    ROW_ADDED = "Already one of your apps"
    ROW_HIDDEN = ROW_ADDED + ", hidden from the Launcher"
    NO_MATCH = "No app matches “{0}”. Choose program… adds one by its program file."
    ALREADY_ARTCRAFT = "{0} is one of ArtCraft's apps, which BetterIcon already changes."
    TOO_MANY = "BetterIcon keeps up to 500 added apps. Remove one first."
    REMOVE_TITLE, REMOVE_YES = "Remove {0} from BetterIcon?", "Remove"
    REMOVE_TIP = "Give {0} its own icon back and take it off BetterIcon's lists."
    REMOVE_QUESTION = ("This does not uninstall {0}. BetterIcon only stops changing its icons: the app and the files it opens "
                       "get their own icons back, and it leaves BetterIcon's lists.")
    REMOVE_MADE = ("This does not uninstall {0}. BetterIcon only stops changing its icons and removes the menu entry it "
                   "made for {0}: the program file stays where it is, and the files it opens get their own icons back.")
    REMOVING = "Giving {0} its own icon back…"
    REMOVED = "Removed {0} from BetterIcon. The app itself is still installed."
    REMOVED_MADE = "Removed {0} from BetterIcon, and the menu entry BetterIcon made for it. The program file is still there."
    ENTRY_LEFT = " The menu entry BetterIcon made for it is still there: {0}."
    PROGRAM = "Choose program…"
    PROGRAM_TIP = ("Add an app that is not in this list by its program file, such as an AppImage. When no menu entry runs it, "
                   "BetterIcon makes one in your applications menu.")
    PROGRAM_TITLE = "Choose the program to add"
    NOT_PROGRAM = "“{0}” is not a program file that can be started, so BetterIcon can't add it."
    ENTRY_TAKEN = "BetterIcon can't make a menu entry for {0}, because {1} is there already."
    ENTRY_FAILED = "BetterIcon can't make a menu entry for {0}: {1}."
    ENTRY_UNUSABLE = "BetterIcon can't make a menu entry that starts “{0}”, so it can't add it."
    # What the file chooser says of the artwork that is chosen there: for which app, and in which pack it is saved.
    CHANGE_TITLE, EDIT_TITLE = "Change {0} icon now (saved in {1})", "Edit {0} icon in {1}"
    IN_COPY, ITEM_TITLE = "a copy of {0}", "Choose artwork for {0}"
    # What came of an icon chosen on a Launcher tile. Of several icon_queue tells.
    APPLIED = "{0} now has the icon you chose."
    IN_NEW = " It is saved in {0}, a new pack of your own."
    NO_ENTRIES = "The icon is saved in {1}, but no menu entry of {0} could be changed."
    OWN_PACK, COPY = "My icon pack", "{0} custom"
    OFFER_TITLE = "Icons for more of your apps"
    OFFER_ONE = ("{0} also has an icon for {1}, which is on this computer.\n\nAdd {1} to BetterIcon, so that it gets its "
                 "icon too? It stays added if you cancel the icon changes. You can remove it again in Settings, under Beyond ArtCraft.")
    OFFER_MANY = ("{0} also has icons for these apps on this computer.{1}\n\nAdd them to BetterIcon, so that they get their "
                  "icons too? They stay added if you cancel the icon changes. You can remove any of them again in Settings, under "
                  "Beyond ArtCraft.")
    OFFER_FILES_ONE = ("{0} also has artwork for the files of {1}, which is on this computer.\n\nAdd {1} to BetterIcon, so "
                       "that its files get their icons too? It stays added if you cancel the icon changes. You can remove it again "
                       "in Settings, under Beyond ArtCraft.")
    OFFER_FILES_MANY = ("{0} also has artwork for the files of these apps on this computer.{1}\n\nAdd them to BetterIcon, so "
                        "that their files get their icons too? They stay added if you cancel the icon changes. You can remove any "
                        "of them again in Settings, under Beyond ArtCraft.")
    OFFER_ROOM = " BetterIcon keeps up to 500 added apps, so there is room for {0} of these {1}."
    OFFER_YES_ONE, OFFER_YES_MANY, OFFER_NO = "Add it", "Add {0}", "Not now"
    OFFER_TIP, OFFER_NO_TIP = "Add the checked apps to BetterIcon.", "Go on without adding any. BetterIcon asks again after its next start."
    OFFERED = "Added {0}."
    # A pack that draws nothing here, since all of its art is for apps that are not added: what it has, and what to do or why
    # nothing can be done. Of a pair the second is for several apps.
    THIS_PACK, SAVED, IT_HAS = "This pack has", "Saved {0}. It has", "It has"
    HAS_ICONS, HAS_FILES, HAS_BOTH = (" an icon for ", " icons for "), " artwork for the files of ", " artwork for "
    NOT_HERE = ", which isn't on this computer.", ". None of these apps is on this computer."
    SWITCH_OFF = (". Turn on icons beyond ArtCraft in Settings to use it.", ". Turn on icons beyond ArtCraft in Settings to use them.")
    NOT_YET = (", which isn't one of your apps yet. Choose {0} to add it.", ", which aren't among your apps yet. Choose {0} to add them.")
    ADD_YOURSELF = (", which isn't one of your apps. Add it in Settings, under Beyond ArtCraft.",
                    ", which aren't among your apps. Add them in Settings, under Beyond ArtCraft.")
    IMPORTED_BEFORE = "“{0}” is already one of your packs, with the same artwork, so it was not added again."
    WHICH_TITLE, WHICH_YES = "Which {0} should BetterIcon change?", "Choose icon…"
    WHICH_TIP = "Pick an image for the ones you checked. Their icon changes at once."
    WHICH = ("This computer has more than one program of that name. BetterIcon changes the ones you check. It leaves the "
             "others alone and gives them their own icons back.")


class RT:
    """What the window before Apply and Restore says, and the status line after it, of apps as of file types. {0} is the one that
    changes, or how many do. Of a pair the second is for several."""
    APPLY, RESTORE, RESTORE_ONE = "Apply {0}?", "Restore the original icons?", "Restore {0} icon?"
    RESTORE_FILES = "Restore the original file icons?"
    GETS = ("{0} gets its icon. You can put the original one back at any time.",
            "{0} get its icons. You can put the original ones back at any time.")
    GETS_OWN = "{0} gets its own icon back.", "{0} get their own icons back."
    TIPS = {"Apply": "Change these icons now. BetterIcon keeps the original ones.", "Restore": "Put the original icons back now.",
            "Cancel": "Close without changing any icons."}
    HAS, HAS_OWN = ("{0} has {1} icon.", "{0} have {1} icons."), ("{0} has its own icon back.", "{0} have their own icons back.")
    HAS_ALREADY, NOTHING = "{0} has its own icon already.", "No icons changed."
    ORIGINALS, ORIGINAL_FILES = "The original icons are in use.", "The original file icons are in use."
    NO_APPS, NO_FILES = "This pack has no icon for your apps.", "Your apps open none of this pack’s file types by default."
    CHANGED = "Your apps changed while this window was open. No icons changed. Choose {0} again."
    # An open window of Files goes on with the file types it knew.
    RELOAD = "Press F5 in open Files windows."


def of(name):
    """Whose something is: PhotoCraft’s, and Squares’."""
    return name + ("’" if name.lower().endswith("s") else "’s")


def megabytes(count):
    return f"{count / 1e6:.1f} MB"


def sentence(text):
    text = (text or "").strip()
    return text if not text or text[-1] in ".!?" else text + "."


def latest_update(releases, running, known):
    """The latest release when it is newer than this copy, with its archive's checksum and what is new since this one,
    or None. Without its notes it is offered all the same: the dialog asks for them again."""
    latest = releases.latest()
    if latest <= running:
        return None
    file = updates.archive_name(latest)
    update = dict(version=latest, file=file, sha256=releases.checksum(latest, file), notes=None)
    if known and known["version"] == latest:
        update["notes"] = known["notes"]
    if update["notes"] is None and update["sha256"]:
        try:
            update["notes"] = releases.notes(running, latest)
        except Exception as exc:  # noqa: BLE001 - without its notes the release is offered all the same
            log("BetterIcon release notes:", exc)
    return update
# Why the window before an Apply leaves something alone: as the pack has lost its artwork, and what else keeps an app as it is, by what
# DesktopIcons.review calls it.
NO_ARTWORK = "the pack’s artwork can’t be used"
LEFT_ALONE = {"Skip unreadable artwork": NO_ARTWORK, "Skip externally changed entry": "changed outside BetterIcon",
              "Skip missing entry": "can’t be found right now"}
# Why a downloaded pack leaves an item out, where downloading its file again mends it.
REPAIRABLE = (DAMAGED, webp.DAMAGED)
# Words in the helper's error that mean GitHub could not be reached at all, as on the Mac: no connection, a name that
# does not resolve, a proxy, a firewall or a certificate in the way, or no answer in time.
NETWORK = re.compile(r"dial tcp|no such host|connection refused|network is unreachable|no route to host|host is down|"
                     r"timeout|deadline exceeded|tls|x509|certificate|proxyconnect|connection reset|broken pipe|\beof\b",
                     re.IGNORECASE)
# The helper's words for a pack that was withdrawn since the list was read. Another try would end the same way.
WITHDRAWN = "no longer available to download"


def plural(count, word):
    return f"{count} {word}{'' if count == 1 else 's'}"


def series(items):
    """'a', 'a and b', 'a, b and c'."""
    items = list(items)
    return ", ".join(items[:-1]) + " and " + items[-1] if len(items) > 1 else "".join(items)


def some(items, most=3):
    """series for a list that can be long: its first items and how many more there are."""
    items = list(items)
    return series(items) if len(items) <= most else ", ".join(items[:most]) + f" and {len(items) - most} more"


def found_text(apps, packs=0, updates=0):
    """'Found 2 new apps, 1 new pack and updates for 3 packs.' for what a look brought, or '' for nothing, as on Windows."""
    found = [plural(count, word) for count, word in ((apps, "new app"), (packs, "new pack")) if count]
    if updates:
        found.append(("an update for " if updates == 1 else "updates for ") + plural(updates, "pack"))
    return f"Found {series(found)}." if found else ""


def download_failure(exc):
    """(why a pack download failed in a few plain words, whether GitHub could not be reached at all), as on the Mac. The
    helper passes on the network library's own errors, which name the whole address of a file."""
    message, request = (str(exc) or type(exc).__name__).strip(), False
    # Go names the request by its method with a capital first letter: Get "https://…": …
    named = re.match(r'[A-Z][A-Za-z]* "[^"]*": ', message)
    if named:
        message, request = message[named.end():], True
    if request or NETWORK.search(message):
        return "BetterIcon couldn’t reach GitHub", True
    code = re.search(r"HTTP \d{3}", message)
    if code:
        return "GitHub answered with " + code.group(0), False
    if message.lower().startswith("artwork checksum differs"):
        return "its artwork didn’t match the published checksum", False
    text = " ".join((re.sub(r"[a-z]+://\S+", "", message).splitlines() or [""])[0].split()).rstrip(".:;,")
    if len(text) > 100:
        text = text[:99] + "…"
    text = text or "the download failed"
    # A sentence continues after a colon: "The service…" becomes "the service…", "HTTP…" stays.
    if len(text) > 1 and text[0].isupper() and text[1].islower():
        text = text[0].lower() + text[1:]
    return text, False


def network_failure(action, exc, again):
    """'Couldn’t download Ink / Zach: BetterIcon couldn’t reach GitHub. …': what failed, why in a few words and what to do
    about it, where something helps. The technical text goes to the log."""
    cause, unreachable = download_failure(exc)
    log(f"BetterIcon: {action}:", reason(exc))
    if unreachable:
        return f"{action}: {cause}. Check your internet connection, then {again} again."
    if WITHDRAWN in cause:
        return f"{action}: {cause}."
    return f"{action}: {cause}. {again[:1].upper() + again[1:]} again to retry."


def download_summary(done, total, failed, unreachable):
    """How the downloads chosen in the offer ended, in a few short sentences: the packs that failed are grouped by cause,
    with up to three names for each, as on the Mac."""
    if unreachable:
        parts = ["Couldn’t download the icon packs, because BetterIcon couldn’t reach GitHub." if done == 0 and not failed
                 else f"Downloaded {done} of {total} icon packs, then BetterIcon couldn’t reach GitHub."]
    else:
        parts = [f"Downloaded {plural(done, 'icon pack')}." if not failed else f"Downloaded {done} of {total} icon packs."]
    titles = {}
    for title, cause in failed:
        titles.setdefault(cause, []).append(title)
    causes = list(titles)
    parts += [f"Couldn’t download {some(titles[cause])}: {cause}." for cause in causes[:3]]
    rest = sum(len(titles[cause]) for cause in causes[3:])
    if rest:
        parts.append(f"{rest} more {'pack' if rest == 1 else 'packs'} couldn’t be downloaded.")
    if unreachable or any(WITHDRAWN not in cause for cause in causes):
        parts.append("Choose a pack to try it again.")
    return " ".join(parts)


def chooser_filter(title, patterns):
    """A file chooser filter for patterns such as *.png, matching suffixes in any case: PhotoCraft.WEBP and
    PhotoCraft.webp are the same kind of file. It looks at the file's address, which is plain text also where its name
    is no UTF-8."""
    filt = Gtk.FileFilter()
    filt.set_name(title)
    suffixes = {pat[1:].lower() for pat in patterns if pat.startswith("*.")}
    filt.add_custom(Gtk.FileFilterFlags.URI, lambda info, *_: bool(info.uri) and Path(info.uri).suffix.lower() in suffixes)
    return filt


def files_text(labels, pack, soon=False):
    """How many file types have a pack's icon, or with no pack their own. soon: they get it once the user says so."""
    pair = (RT.GETS if pack else RT.GETS_OWN) if soon else (RT.HAS if pack else RT.HAS_OWN)
    return pair[len(labels) > 1].format(plural(len(labels), "file type"), of(pack.short) if pack else "")


def previews_note(suffixes):
    """What the window before an Apply adds for the file types GNOME Files shows previews of."""
    return f" Files shows previews instead of these icons for {some(suffixes, 5)}." if suffixes else ""


def program_line(program, tip="", reason=""):
    """A line of a list of programs (catalog.Program): its picture and its name, and where it is when another in the list has
    the same name. That can be cut short: when the pointer rests on it tip shows, or else the whole of it. reason: why it
    can't be chosen, which stands there whole instead."""
    line = Gtk.Box(spacing=10, border_width=6)
    icon = program.info.get_icon() if program.info is not None else None
    picture = (Gtk.Image.new_from_gicon(icon, Gtk.IconSize.LARGE_TOOLBAR) if icon is not None else
               Gtk.Image.new_from_icon_name("application-x-executable", Gtk.IconSize.LARGE_TOOLBAR))
    picture.set_pixel_size(24)
    line.pack_start(picture, False, False, 0)
    words = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, valign=Gtk.Align.CENTER)
    words.pack_start(Gtk.Label(label=program.name, xalign=0, ellipsize=Pango.EllipsizeMode.END, max_width_chars=50), False, False, 0)
    if reason:
        words.pack_start(Gtk.Label(label=reason, xalign=0, wrap=True, max_width_chars=50), False, False, 0)
    elif program.where:
        where = Gtk.Label(label=program.where, xalign=0, ellipsize=Pango.EllipsizeMode.MIDDLE, max_width_chars=50,
                          tooltip_text=tip or program.where)
        where.get_style_context().add_class("dim-label")
        words.pack_start(where, False, False, 0)
    line.pack_start(words, True, True, 0)
    return line


def review_list(groups):
    """The apps of a review (BetterIcon.reviewed), or its file types by their names, as a list for its window. Where an app's entries
    are shows when the pointer rests on it. A group that stays as it is has the reason over it."""
    rows, heads = Gtk.ListBox(selection_mode=Gtk.SelectionMode.NONE), {}
    for why, found in groups:
        if why and found:
            heads[len(rows.get_children())] = f"Left as they are ({why}):"
        for item in found:
            if isinstance(item, Program):
                tip, said = "\n".join(dict.fromkeys(filter(None, (item.where, *item.ids)))), (item.name, item.where, why)
                line = program_line(item, tip)
            else:
                tip, said = item, (item, why)
                line = Gtk.Label(label=item, xalign=0, ellipsize=Pango.EllipsizeMode.END, max_width_chars=50, margin=6)
            row = Gtk.ListBoxRow(activatable=False, tooltip_text=tip)
            row.add(line)
            # A screen reader reads the row alone.
            row.get_accessible().set_name(", ".join(filter(None, said)))
            rows.add(row)

    def head(row, _):
        why = heads.get(row.get_index())
        if why:
            row.set_header(Gtk.Label(label=why, xalign=0, wrap=True, max_width_chars=50, margin=6, visible=True))
    rows.set_header_func(head)
    return rows


def left_text(groups):
    """'1 app was left as it is: FilmCraft (changed outside BetterIcon).' for the apps of a review (BetterIcon.reviewed) that stay as they
    are, or ''. An app of which one menu entry changed is one that did. Its other entries are told of only where no app was left."""
    def key(app):
        return app.name.casefold(), app.command or app.file
    changed, left = set(map(key, groups[0][1])), {}
    for why, apps in groups[1:]:
        for app in apps:
            left.setdefault(key(app), (why, app))
    whole = {one: about for one, about in left.items() if one not in changed}
    count = len(whole) or sum(len(app.ids) for _, app in left.values())
    if not count:
        return ""
    names = {}
    for why, app in (whole or left).values():
        names.setdefault(why, []).append(app.name)
    one, several = ("app", "apps") if whole else ("menu entry", "menu entries")
    return ((f"1 {one} was left as it is: " if count == 1 else f"{count} {several} were left as they are: ") +
            ", ".join(f"{some(apps)} ({why})" for why, apps in names.items()) + ".")


class AddAppDialog(Gtk.Dialog):
    """The programs that can be added as apps, to choose one from: every one a menu shows that BetterIcon does not change yet,
    by name, under a field that narrows the list as a name is typed. Choose program… at the left adds an app that is not
    listed by its program file: the dialog then answers PROGRAM. apps: catalog.other_apps, with those that are added: a
    search shows them too, in gray, and says so. hidden: the keys of those that are hidden from the Launcher."""
    PROGRAM = 1

    def __init__(self, parent, apps, hidden):
        super().__init__(title=BT.ADD_TITLE, transient_for=parent, modal=True)
        # A row's place among all the rows gives its program.
        self.apps = apps
        self.set_default_size(440, 520)
        program = self.add_button(BT.PROGRAM, self.PROGRAM)
        program.set_tooltip_text(BT.PROGRAM_TIP)
        actions = program.get_parent()
        if isinstance(actions, Gtk.ButtonBox):
            actions.set_child_secondary(program, True)
        self.add_button("Cancel", Gtk.ResponseType.CANCEL)
        self.add_button(BT.ADD_ACCEPT, Gtk.ResponseType.OK).set_tooltip_text(BT.ADD_TIP)
        self.set_default_response(Gtk.ResponseType.OK)
        area = self.get_content_area()
        area.set_spacing(8)
        area.set_border_width(12)
        some = any(program.added is None for program in apps)
        intro = Gtk.Label(label=BT.PICK if some else BT.PICK_NONE, xalign=0, wrap=True, max_width_chars=50)
        self.search = Gtk.SearchEntry(placeholder_text=BT.SEARCH, activates_default=True)
        self.search.set_tooltip_text(BT.SEARCH_TIP)
        self.rows = Gtk.ListBox(selection_mode=Gtk.SelectionMode.SINGLE, activate_on_single_click=False)
        for program in apps:
            free = program.added is None
            row = Gtk.ListBoxRow(selectable=free, activatable=free, sensitive=free)
            row.add(program_line(program, reason="" if free else BT.ROW_HIDDEN if program.added in hidden else BT.ROW_ADDED))
            self.rows.add(row)
        self.rows.set_filter_func(self.fits)
        # Shown in the place of a list with no rows.
        self.nothing = Gtk.Label(wrap=True, max_width_chars=44, margin=12, visible=True)
        self.rows.set_placeholder(self.nothing)
        self.rows.connect("row-selected", lambda *_: self.ready())
        self.rows.connect("row-activated", lambda *_: self.response(Gtk.ResponseType.OK))
        self.rows.connect_after("move-cursor", self.stay)
        self.search.connect("changed", self.narrowed)
        self.search.connect("key-press-event", self.arrow)
        # GTK's search field keeps Escape for itself.
        self.search.connect("stop-search", lambda *_: self.response(Gtk.ResponseType.CANCEL))
        scroll = Gtk.ScrolledWindow(shadow_type=Gtk.ShadowType.IN)
        scroll.add(self.rows)
        area.pack_start(intro, False, False, 0)
        area.pack_start(self.search, False, False, 0)
        area.pack_start(scroll, True, True, 0)
        area.show_all()
        self.ready()
        self.search.grab_focus()

    def fits(self, row):
        """Whether a row's app has what is typed in its name. One that is added shows only in a search."""
        typed, program = self.search.get_text().strip().casefold(), self.apps[row.get_index()]
        return typed in program.name.casefold() and (program.added is None or typed != "")

    def listed(self):
        """The names the list shows now."""
        return [self.apps[row.get_index()].name for row in self.rows.get_children() if self.fits(row)]

    def choice(self):
        """The program that is selected (catalog.Program), or None."""
        row = self.rows.get_selected_row()
        return self.apps[row.get_index()] if row is not None and self.fits(row) else None

    def chosen(self):
        """The name of the program that is selected, or None."""
        return self.choice().name if self.choice() is not None else None

    def narrowed(self, *_):
        """What was typed narrows the list. The first app that is left to add is the one Return adds, as on Windows."""
        self.rows.invalidate_filter()
        shown, typed = [row for row in self.rows.get_children() if self.fits(row)], self.search.get_text().strip()
        first = next((row for row in shown if row.get_selectable()), None)
        self.nothing.set_text(BT.NO_MATCH.format(typed) if typed and not shown else "")
        if typed and first is not None:
            self.rows.select_row(first)
        elif self.rows.get_selected_row() is not None and self.chosen() is None:
            self.rows.unselect_all()
        self.ready()

    def ready(self):
        """Add works once an app is selected."""
        self.set_response_sensitive(Gtk.ResponseType.OK, self.chosen() is not None)

    def stay(self, *_):
        """The arrow keys go no further than the last app that can be chosen. GTK would step through the gray rows unseen."""
        if self.rows.get_selected_row() is not None:
            self.rows.get_selected_row().grab_focus()

    def arrow(self, _, event):
        """Down in the search field goes on in the list."""
        if event.keyval != Gdk.KEY_Down:
            return False
        row = self.rows.get_selected_row() or next((row for row in self.rows.get_children() if self.fits(row) and row.get_selectable()), None)
        if row is not None:
            self.rows.select_row(row)
            row.grab_focus()
        return True


@dataclass
class Tile:
    """What a tile of the Launcher is named, hidden and arranged by."""
    # Its name as it is shown: with the packaging while another tile has the same, as in Discord (Flatpak).
    name: str
    # The key of its name, which another tile can have too, and the one of its own, by its menu entry's desktop id.
    plain: str
    own: str
    dev: bool
    # The key the page has: its name's, or its own while another tile has that name.
    key: str
    # Where its program is, when the name alone does not tell it from another tile.
    where: str = ""
    # The name the user gave it in the Launcher, or none.
    given: str = ""

    @property
    def shown(self):
        return self.given or self.name

    @property
    def both(self):
        """The name it shows, and beside one the user gave its own."""
        return f"{self.given} ({self.name})" if self.given else self.name


@dataclass
class Found:
    """What a look through the apps and packs found, on its thread (BetterIcon.look_through)."""
    # The menu entries, and what the settings should remember of the added apps (catalog.settled). None where only packs were looked for.
    entries: object = None
    added: object = None
    # The pack list and the packs it has, by ID. None where it is the list there was.
    rows: object = None
    packs: object = None
    # Why the packs couldn't be looked for, or None.
    failure: object = None


@dataclass
class Written:
    """What a thread did to menu entries (BetterIcon.write_entries)."""
    # The entries as they are now.
    entries: dict
    # {app: (whether one of its entries has the icon now, which entries changed and which stayed as they are (BetterIcon.reviewed))}
    came: dict
    # Why it stopped, or '', and why the desktop database could not be brought up to date, or ''.
    trouble: str = ""
    problem: str = ""
    # The pack that chosen icons were saved in, by its ID, and its name where it was made for them.
    pack: object = None
    made: str = ""


def foot_size(value):
    """The size of the window's feet in percent, as its slider has them: from 70 to 160 in tens, and 100 where none was chosen."""
    return max(70, min(160, round(value / 10) * 10)) if type(value) is int else 100


def name_typed(text):
    """What was typed as a name of one line, or nothing."""
    return " ".join(re.sub(r"[\x00-\x1f\x7f-\x9f]", " ", text).split())[:60].rstrip() if isinstance(text, str) else ""


class BetterIcon(Gtk.Application):
    def __init__(self):
        super().__init__(application_id="com.omegadarling.BetterIcon", flags=Gio.ApplicationFlags.HANDLES_COMMAND_LINE)
        # The status line is empty until something has happened.
        self.status_count = 0
        self.status = ""
        self.key_error = ""
        self.shortcut = self.popup = None
        self.editing, self.files = None, {}
        self.editing_group = "apps"
        # What the editor calls artwork that is stored by its checksum: {item: the name of the file it came from}.
        self.names = {}
        # The items of the pack in the editor whose saved artwork is gone, with its checksums. They stay in the pack until
        # other artwork is chosen for them or their row is cleared.
        self.lost = {}
        self.lacking = {}
        # Where the page shows an error while the pack editor or the shortcut's dialog covers the status line.
        self.error_field = None
        # Why the start failed, or None, and whether it is done.
        self.start_error = None
        self.started = False
        # The message that is open, which only has to be read, and those a start has yet to show: [(title, details)].
        self.message = None
        self.notices = []
        # The damaged personal packs the status line has named, and its last words on saved data that can't be read.
        self.told, self.unread = set(), ""
        self.tray_menu = None
        # Whether some work is under way that the window waits for, and whether it only downloads a pack: the Launcher's tiles then
        # go on opening their apps.
        self.catalog_busy = self.light = False
        self.worker = ThreadPoolExecutor(max_workers=1)
        # The icons chosen on the Launcher that are not on their apps yet, and the thread that puts them there. The worker can be busy
        # with a download, which would hold them up.
        self.queue, self.changer = IconQueue(), ThreadPoolExecutor(max_workers=1)
        # What comes after them (after_icons), or None. The command lines that asked BetterIcon to quit, while it still finishes them
        # (leave), or None.
        self.after = self.leaving = None
        # What goes on beside the window besides them: the words of each look for apps and packs (read), '' for one that nobody asked
        # for. And whether one of them is Look now.
        self.looks, self.looking = [], False
        # The timer of give_launcher_icons, or 0.
        self.giving_icons = 0
        self.pack_check_timer = None
        # Whether the regular look for new packs is under way, until the lists have what it found.
        self.pack_check_active = False
        # Several at once, so a strip that has to come from GitHub never holds up one that is on this computer.
        self.hover_worker = ThreadPoolExecutor(max_workers=4)
        self.hover_job = None
        # The BetterIcon icon last given to the tray and the window: each is read from its file only when it changes.
        self.brand_shown = None
        # The developer builds ArtCraft Launcher unpacked, the ones it installed as packages by their menu entry's
        # name, and its list's stamp when they were read.
        self.dev_builds = []
        self.dev_packages = {}
        self.dev_stamp = None
        # The entry that opens BetterIcon at login, as the installer keeps it, and what the page shows of that.
        self.login_entry, self.login_shown = updates.installation() / "login.desktop", None
        # GNOME's own interface settings, when that schema is installed. Files follows its icon theme.
        self.interface = None
        self.reconcile_timer = 0
        self.reconcile_reasons = []
        # When the last check started, so the periodic one runs only after half an hour without any.
        self.last_check = time.monotonic()
        # When the last work ended that the window waits for (working).
        self.work_ended = 0
        self.backstop_timer = None
        # Gio.FileMonitors on the applications folders, so BetterIcon's desktop entries follow app updates, and the
        # folders they watch.
        self.entry_monitors = []
        self.watched = set()
        # The config folders whose lists of default applications are watched, so a default app chosen in Files, GNOME
        # Settings or with xdg-mime sets off a check.
        self.config_folders = set()
        # Set while Apply icons or Restore reviews and writes desktop entries. Checks wait until it is done.
        self.reviewing = False
        # The last file icon message a background check showed, so the same one does not replace the status again.
        self.files_note = None
        # (status, status once solved) while the status line names a file icon problem, so a later check that finds
        # the problem gone can take it back. Other statuses are never replaced.
        self.files_status = None
        # What the last GTK 3 self-check found, so a check that does not look again words the same problem the same way.
        self.files_kept = {}
        # Set when a check of what GTK draws was skipped because the files changed again before it could run.
        self.files_check_due = False
        # The downloads a new installation's offer started: whether they run, their progress, and how they ended,
        # which stays until the user closes it.
        self.downloading = False
        self.download_progress = None
        self.download_summary = None
        # The timer for the removal of downloads that earlier updates left behind, and whether this start has done it.
        self.sweep_timer = None
        # The Launcher's tiles as the last render had them, the hidden ones too, and their keys in the user's order and
        # in the usual one.
        self.tiles, self.tile_keys, self.usual_keys = [], [], []
        # BetterIcon's own updates: where the releases are read (None where nobody is asked), the last answer, and the
        # dialog with the update it runs. While the installer replaces this copy it may ask it to quit.
        self.releases, self.replaces, self.handover = None, False, None
        self.update_timer = self.update_asking = 0
        self.update_checking, self.next_update_check = False, 0
        # Check now was pressed: the check that ends next says on the status line what it found.
        self.checking_now = False
        self.update_reached = self.app_update = self.shown_update = None
        self.update_open, self.update_closing, self.notes_failed = False, False, False
        self.update_step = self.update_message = self.update_gone = self.update_problem = None
        self.update_focus = 0
        self.update_cancel = self.setup = self.update_folder = None
        self.setup_slow = False
        self.swept = False
        # The apps beyond ArtCraft's that the user said Not now to when a pack's art for them was offered, by key, until
        # BetterIcon quits.
        self.declined = set()

    def do_startup(self):
        Gtk.Application.do_startup(self)
        self.hold()
        GLib.set_application_name("BetterIcon for ArtCraft")
        try:
            self.start()
            self.started = True
        except Exception as exc:  # noqa: BLE001 - told in do_command_line, which every start comes to
            log("BetterIcon could not start:", traceback.format_exc())
            self.start_error = reason(exc)
            if hasattr(self, "tray"):
                self.tray.set_visible(False)

    def start(self):
        self.catalog = Catalog()
        # Copies of chosen images that an exit left before their turn.
        shutil.rmtree(self.chosen_icons, ignore_errors=True)
        # Before anything reads the apps: the further apps of ArtCraft Launcher's catalog and of main's list, which the
        # helper is told too. Then the apps the user added, while icons beyond ArtCraft are on.
        use_known_apps(self.catalog.data)
        use_custom(self.added_names() if self.beyond_on() else (), self.added_records())
        # Asked before this start saves anything: no earlier BetterIcon left preferences, data or an installation.
        new = self.catalog.new_installation()
        self.packs = Packs(RES, self.catalog.data)
        changes = {} if self.catalog.prefs.get("appliedPack") else dict(appliedPack=self.catalog.applied_at_start())
        if new:
            # A new installation offers once, in its window, to download every pack. An upgraded one never does.
            changes["offerPacks"] = True
        if changes:
            self.keep(**changes)
        self.migrate_pack_selections()
        # What has come with a new version of BetterIcon.
        self.note_packs()
        self.icons = DesktopIcons(self.catalog.data)
        self.projects = ProjectIcons(self.catalog.data, self.packs.formats)
        self.popup = Popup(self, self.catalog, RES, self.action, self.error)
        self.popup.before_show = self.before_show
        self.tray = Gtk.StatusIcon()
        self.tray.set_title("BetterIcon for ArtCraft")
        self.tray.set_tooltip_text("BetterIcon for ArtCraft")
        self.tray.connect("activate", self.tray_click)
        self.tray.connect("popup-menu", self.menu)
        self.tray.set_visible(True)
        # The added apps are settled by the first check (finish_reconcile). An update since the last run can have left a copy of
        # BetterIcon's behind, and that hides its program from the menu until a check has brought it up to date.
        self.catalog.discover()
        self.read_dev_builds()
        try:
            self.shortcut = backend(LAUNCH, lambda: self.popup.open("launcher"))
            self.shortcut.use(self.catalog.prefs["hotkey"])
        except (ValueError, GLib.Error) as exc:
            self.key_error = str(exc)
        self.appearance = Gtk.Settings.get_default()
        self.appearance.connect("notify::gtk-theme-name", lambda *_: self.render())
        self.appearance.connect("notify::gtk-application-prefer-dark-theme", lambda *_: self.render())
        # Applied file icons follow the icon theme. This X11 app gets GTK's setting through XSETTINGS, Files on
        # Wayland follows GNOME's own setting, and GTK signals 'changed' when theme folders change.
        self.appearance.connect("notify::gtk-icon-theme-name",
                                lambda *_: self.reconcile_files("notify::gtk-icon-theme-name"))
        source = Gio.SettingsSchemaSource.get_default()
        # Gio.Settings.new aborts the process when the schema is not installed, so it is looked up first.
        schema = source.lookup("org.gnome.desktop.interface", True) if source else None
        if schema is not None and schema.has_key("icon-theme"):
            self.interface = Gio.Settings.new_full(schema, None, None)
            self.interface.connect("changed::icon-theme", lambda *_: self.reconcile_files("changed::icon-theme"))
        Gtk.IconTheme.get_default().connect("changed", lambda *_: self.reconcile_files("GtkIconTheme::changed"))
        self.render()
        self.pack_check_timer = GLib.timeout_add_seconds(PACK_CHECK_INTERVAL, self.check_pack_updates)
        self.backstop_timer = GLib.timeout_add_seconds(BACKSTOP, self.backstop)
        self.check_pack_updates()
        self.restore_chosen_packs()
        self.verify_chosen_packs()
        # Downloads chosen in the offer that a quit interrupted go on, after the chosen packs.
        self.resume_downloads()
        self.watch_entries()
        # Also brings file icons applied by 1.28.0 forward, puts back icon files that went missing, and brings
        # BetterIcon's desktop entries up to date with app updates made while it was not running.
        self.reconcile_files("startup")
        # Later, in the background: downloads that an update under an earlier version left behind are removed.
        self.sweep_timer = GLib.timeout_add_seconds(SWEEP_DELAY, self.sweep_packs)
        # BETTERICON_UPDATE_FEED="none" turns the checks off. In a test home it can name a server of the checks' own.
        feed = os.environ.get("BETTERICON_UPDATE_FEED")
        test_home = (Path.home() / ".bettericon-test-home").is_file()
        try:
            self.releases = None if feed == "none" else updates.ReleaseFeed(feed if feed and test_home else None)
        except ValueError as exc:
            log("BetterIcon updates:", exc)
        self.replaces = updates.replaceable(RES, LAUNCH)
        self.handover = updates.take_handover(self.catalog.data)
        # 5. What an update cut short left goes at the next start.
        if self.handover is None:
            updates.clear(self.catalog.data / "updates")
        self.start_update_checks()

    def do_command_line(self, command):
        args = list(command.get_arguments())[1:]
        if args == ["--quit"]:
            # Also after a start that failed. An open editor, review or file chooser is finished first, and so are icon changes; a
            # message isn't waited for.
            if self.popup is None or self.update_closing or not self.popup.modal and (self.message is not None or not self.popup.native):
                if self.message is not None:
                    self.message.response(Gtk.ResponseType.CLOSE)
                self.leave(command)
            return 0
        if self.start_error is not None:
            if self.message is None:
                self.message = start_failure(self.start_error)
                self.message.connect("response", lambda *_: self.quit())
            self.message.present()
            return 1
        if args == ["--tray"]:
            # The window, which tells them once its page is there, may not open before the next start.
            GLib.idle_add(self.show_notices)
            return 0
        if args in ([], ["--launcher"], ["--manage"]):
            self.popup.open("manage" if args == ["--manage"] else "launcher")
            return 0
        return 2

    def do_shutdown(self):
        if self.pack_check_timer is not None:
            GLib.source_remove(self.pack_check_timer)
            self.pack_check_timer = None
        if self.backstop_timer is not None:
            GLib.source_remove(self.backstop_timer)
            self.backstop_timer = None
        if self.reconcile_timer:
            GLib.source_remove(self.reconcile_timer)
            self.reconcile_timer = 0
        if self.sweep_timer is not None:
            GLib.source_remove(self.sweep_timer)
            self.sweep_timer = None
        for monitor in self.entry_monitors:
            monitor.cancel()
        self.entry_monitors = []
        if self.popup:
            try:
                self.popup.flush_resize()
            except OSError as exc:
                log("BetterIcon: the window's size could not be saved:", reason(exc))
        if self.shortcut:
            self.shortcut.close()
        if hasattr(self, "tray"):
            self.tray.set_visible(False)
        # What one of these threads has begun it finishes before the program ends.
        self.worker.shutdown(wait=False, cancel_futures=True)
        self.changer.shutdown(wait=False, cancel_futures=True)
        self.hover_worker.shutdown(wait=False, cancel_futures=True)
        if self.popup:
            self.popup.copies.pool.shutdown(wait=False, cancel_futures=True)
        Gtk.Application.do_shutdown(self)

    @property
    def pack(self):
        p = self.catalog.prefs
        pack = self.packs.all.get(p["selected"])
        return pack if pack and pack.status != "Download" and pack.can_apps and self.shows(pack) else self.packs.all[DEFAULT_ID]

    @property
    def file_pack(self):
        pack = self.packs.all.get(self.catalog.prefs.get("fileSelected"))
        return pack if pack and pack.status != "Download" and pack.can_files and self.shows(pack) else self.packs.all[DEFAULT_ID]

    def shows(self, pack):
        """Whether a pack can be in the lists: an expanded one only while icons beyond ArtCraft are on. With them off it
        is as one the user took off the lists. It stays the saved choice, and one that is applied stays applied."""
        return self.beyond_on() or not pack.expanded

    def keep(self, **changes):
        """Save preferences that the user did not change just now, as while BetterIcon starts. Where they can't be saved, as on
        a full disk, they still count until it quits."""
        try:
            self.catalog.update(**changes)
        except OSError as exc:
            self.catalog.prefs = {**self.catalog.prefs, **changes}
            self.status = f"BetterIcon can’t save its settings: {reason(exc)}."
            log("BetterIcon:", self.status)

    def note_unreadable(self):
        """Name saved data that can't be read on the status line, once: the personal packs left out, and preferences that
        were lost. Of those a message tells too (show_notices)."""
        notes, lost = [], self.catalog.damaged
        self.catalog.damaged = None
        if lost is not None:
            kept = f" The damaged file is kept as {short_path(lost)}."
            if self.started:
                notes.append("BetterIcon’s settings file was damaged, so your settings were saved again." + kept)
            else:
                notes.append("BetterIcon couldn’t read its settings, so it started with new ones." + kept)
                self.notices.append(("BetterIcon started with new settings", "It couldn’t read its settings file." + kept +
                                     "\n\nYour own packs and the icons you applied stay as they are, and you can still "
                                     "restore the original icons."))
        notes.append(damaged_text({file: name for file, name in self.packs.damaged.items() if file not in self.told},
                                  self.packs.store))
        self.told = set(self.packs.damaged)
        self.keep_in_view(" ".join(filter(None, notes)))

    def keep_in_view(self, note):
        """Put a note about saved data that nobody may have seen yet on the status line. The checks after a start leave it
        there (after_unread)."""
        if not note:
            return
        log("BetterIcon:", note)
        if self.unread and self.unread in self.status:
            self.status = self.status.replace(self.unread, f"{self.unread} {note}", 1)
            self.unread += " " + note
        else:
            self.unread = note
            self.status = f"{self.status} {note}".strip()

    def after_unread(self, text):
        """text for the status line from work nobody asked for, such as the checks after a start. While the line still
        names saved data that can't be read, which nobody may have seen yet, that stays in front."""
        return f"{self.unread} {text}".strip() if self.unread and self.unread in self.status else text

    def show_notices(self):
        """Show what a start has to tell. Nothing waits for these messages: the window opens, and BetterIcon quits, beside
        them."""
        notices, self.notices = self.notices, []
        for title, details in notices:
            dlg = Gtk.MessageDialog(transient_for=self.popup.win, message_type=Gtk.MessageType.WARNING,
                                    buttons=Gtk.ButtonsType.OK, text=title)
            dlg.format_secondary_text(details)
            dlg.set_default_response(Gtk.ResponseType.OK)
            if not self.popup.win.get_visible():
                # After a start in the tray there is no window to center it on.
                dlg.set_position(Gtk.WindowPosition.CENTER)
            self.popup.fit(dlg)
            dlg.connect("response", lambda dialog, _: dialog.destroy())
            dlg.present()
        return False

    def error(self, message, field=None):
        """Show an error in field, by default on the status line, or in the dialog that covers it."""
        text = reason(message) if isinstance(message, BaseException) else str(message)
        field = field or self.error_field
        if not field:
            self.status = text
        if self.popup:
            self.popup.js("showError", field or "status", text)
        log("BetterIcon:", text)

    def follow(self, then, *args):
        """What follows some work beside the window. Its errors are told as those of the page's orders are (Popup.message)."""
        try:
            then(*args)
        except Exception as exc:  # noqa: BLE001 - whatever it is
            self.error(exc)

    def icon_theme_names(self):
        """The icon theme in GTK's settings (XSETTINGS for this X11 app), and GNOME's, which Files follows, or ''."""
        gtk = Gtk.Settings.get_default().get_property("gtk-icon-theme-name") or ""
        return gtk, self.interface.get_string("icon-theme") if self.interface else ""

    def display_theme(self):
        """The icon theme messages name: GNOME's own setting on GNOME, otherwise GTK's."""
        gtk, gnome = self.icon_theme_names()
        if gnome and "gnome" in os.environ.get("XDG_CURRENT_DESKTOP", "").lower().split(":"):
            return gnome
        return gtk or "hicolor"

    def current_themes(self):
        """The icon themes in use, the one messages name first. Installed themes are covered whatever their names."""
        return list(dict.fromkeys(name for name in (self.display_theme(), *self.icon_theme_names()) if name))

    def reconcile_files(self, reason, delay=RECONCILE_DELAY):
        """Bring applied file icons up to date with the installed icon themes, and BetterIcon's desktop entries with
        app updates, once, a moment after the last of a burst of triggers. A reconcile that finds nothing to do writes
        nothing, so the 'changed' signal GTK emits after BetterIcon's own writes ends there, as do the changes its own
        writes make in the applications folders."""
        if reason not in self.reconcile_reasons:
            self.reconcile_reasons.append(reason)
        if self.reconcile_timer:
            GLib.source_remove(self.reconcile_timer)
        self.reconcile_timer = GLib.timeout_add(delay, self.start_reconcile)

    def watch_entries(self):
        """Watch the applications folder of the user's data folder and of each system data folder. A package manager
        installing, updating or removing an app, or the ArtCraft Launcher rewriting an app's entry, then sets off a
        check, which keeps BetterIcon's desktop entries in step and gives a new app the applied pack. The MIME folder
        of each system data folder is watched too, because a newly installed app's file types get there after its
        desktop entry. So are the user's config folder and the system ones, where Files, GNOME Settings and xdg-mime
        write the lists of default applications: a file type whose ArtCraft app is no longer its default loses the
        pack's icon at the check that sets off, and gets it back once that app is its default again. BetterIcon writes
        no list there. A folder that does not exist yet is watched for."""
        user, system = GLib.get_user_data_dir(), list(GLib.get_system_data_dirs())
        folders = [os.path.join(f, "applications") for f in (user, *system)]
        # BetterIcon updates the user's own MIME folder itself.
        folders += [os.path.join(f, "mime") for f in system if os.path.normpath(f) != os.path.normpath(user)]
        self.config_folders = {os.path.normpath(f) for f in (GLib.get_user_config_dir(), *GLib.get_system_config_dirs())
                               if f}
        folders += sorted(self.config_folders)
        for folder in dict.fromkeys(map(os.path.normpath, folders)):
            try:
                monitor = Gio.File.new_for_path(folder).monitor_directory(Gio.FileMonitorFlags.NONE, None)
            except GLib.Error as exc:
                log("BetterIcon: cannot watch", folder, "for app updates:", exc)
                continue
            monitor.connect("changed", self.entries_changed)
            self.entry_monitors.append(monitor)
            self.watched.add(folder)

    def entries_changed(self, monitor, file, other, event):
        """A change in an applications folder or in a MIME folder. Desktop entries count, in a system folder also the
        desktop database and the lists of default apps, and in a MIME folder the list of file name patterns, which
        update-mime-database writes. A watched folder that appears counts too, as the first Flatpak app installed
        for the user makes one: GLib reports the folder alone, not the files that came with it. BetterIcon's own writes
        in the user's folder set off nothing: its entries while they hold what it wrote, and the desktop database and
        default list it keeps there."""
        if event not in ENTRY_EVENTS:
            return
        for changed in (file, other):
            path = changed.get_path() if changed is not None else None
            if not path:
                continue
            if os.path.normpath(path) in self.watched:
                if event in (Gio.FileMonitorEvent.CREATED, Gio.FileMonitorEvent.MOVED_IN):
                    self.reconcile_files("a watched folder that appeared", ENTRY_DELAY)
                    return
                continue
            name, folder = os.path.basename(path), os.path.dirname(path)
            if os.path.normpath(folder) in self.config_folders:
                # Only the lists of default applications count in a config folder.
                if name == "mimeapps.list" or name.endswith("-mimeapps.list"):
                    self.reconcile_files("a change in the default apps", ENTRY_DELAY)
                    return
                continue
            if os.path.basename(folder) == "mime":
                if name == "globs2":
                    self.reconcile_files("a change in a MIME folder", ENTRY_DELAY)
                    return
                continue
            user = folder == str(self.icons.apps)
            if name.endswith(".desktop") and not (user and self.icons.written(path)) or not user and (
                    name in ENTRY_FILES or name.endswith("-mimeapps.list")):
                self.reconcile_files("a change in an applications folder", ENTRY_DELAY)
                return

    @staticmethod
    def entries_note(synced, added=(), reload=False, lost=(), back=()):
        """What a check did for apps that were updated or are new, for the file types of new ones, and for those whose app stopped
        (lost) or started again (back) opening them by default, for the status line, or ''. reload: the MIME data changed."""
        notes = []

        def note(names, one, several):
            names = list(dict.fromkeys(names))
            if names:
                notes.append((one if len(names) == 1 else several).format(some(names)))
        if synced is not None:
            note(synced.updated, "{0} was updated. BetterIcon put its icon back.", "{0} were updated. BetterIcon put their icons back.")
            note(synced.unthemed, "{0} was updated and has its own icon now. Choose Apply icons to give it your pack’s icon.",
                 "{0} were updated and have their own icons now. Choose Apply icons to give them your pack’s icons.")
            note(synced.themed, "{0} is new. BetterIcon gave it your pack’s icon.", "{0} are new. BetterIcon gave them your pack’s icons.")
            # Launchers put on the Desktop, and entries that appear in a folder added in Settings.
            note(synced.placed, "{0} has a new menu entry. BetterIcon gave it your pack’s icon.",
                 "{0} have new menu entries. BetterIcon gave them your pack’s icons.")
        # Entries an earlier version took for an added app with the same letters, and those the user said are not the app.
        taken = {}
        for name, app in synced.returned if synced is not None else ():
            taken.setdefault(app, {})[name] = None
        for app, names in taken.items():
            many = len(names) > 1
            notes.append(f"{series(names)} {'have their own icons' if many else 'has its own icon'} back" +
                         (f": BetterIcon had taken {'them' if many else 'it'} for {app}." if app else "."))
        note(added, "{0} files got your pack’s icon.", "{0} files got your pack’s icons.")
        note(lost, "{0} files have their own icon back, because their app no longer opens them.",
             "{0} files have their own icons back, because their apps no longer open them.")
        note(back, "{0} files have your pack’s icon again, because their app opens them again.",
             "{0} files have your pack’s icons again, because their apps open them again.")
        if reload and (added or lost or back):
            notes.append(RT.RELOAD)
        return " ".join(notes)

    def installed_apps(self):
        """The ArtCraft apps that have desktop entries now."""
        return sorted({entry.craft for entry in self.catalog.entries.values()})

    def fresh(self):
        """What a check needs to give newly installed apps the applied packs, collected on the main thread, where the
        packs and the preferences live: the preferences file, the applied app icon pack and its images by app as the
        Launcher shows them (the artwork recorded at Apply, else the pack's own; none with the original icons or
        while the pack is not on this computer), the designs of the applied file type pack, and the ArtCraft apps
        installed now."""
        p = self.catalog.prefs
        icons = {}
        if p.get("appliedPack") not in (None, DEFAULT_ID):
            applied = self.packs.all.get(p.get("appliedPack"))
            icons = dict(applied.icons) if applied and applied.status != "Download" else {}
            # The artwork recorded at Apply, while its file is there. An update of the pack removes the download it was
            # in, and the pack's own artwork then stands in, as in the Launcher.
            icons.update({craft: Path(saved) for craft, saved in (p.get("appliedArt") or {}).items()
                          if saved and Path(saved).is_file()})
            icons = {craft: Path(path) for craft, path in icons.items() if Path(path).is_file()}
        # Before the first file Apply of this version the pack that was applied is not recorded; the chosen one stands
        # in, and the check uses it only while every applied file icon is one of its images.
        files = self.packs.all.get(p.get("fileApplied") or p.get("fileSelected"))
        usable = files is not None and files.id != DEFAULT_ID and files.status != "Download" and files.can_files
        return dict(config=self.catalog.config, pack=p.get("appliedPack"), icons=icons,
                    documents=dict(files.documents) if usable else {}, apps=dict(files.app_files) if usable else {},
                    unlisted=dict(files.unlisted) if usable else {}, lost=files.lost if usable else {},
                    installed=self.installed_apps())

    def start_reconcile(self):
        self.reconcile_timer = 0
        if self.reviewing or self.queue or self.popup.native:
            # A review or another dialog is open, or icon changes wait. The check waits until that is over, so it cannot change an
            # entry between the review and its Apply or Restore, and an app installed meanwhile gets what the user chose.
            self.reconcile_timer = GLib.timeout_add(RECONCILE_DELAY, self.start_reconcile)
            return False
        self.last_check = time.monotonic()
        reasons, self.reconcile_reasons = self.reconcile_reasons, []
        gtk, gnome = self.icon_theme_names()
        themes = self.current_themes()
        # packs.all is replaced on the main thread, so the pack images that can bring 1.28.0's icons forward are
        # collected here. Reconciling needs no Gtk and runs on the worker, in turn with downloads and Apply.
        art = list(dict.fromkeys(path for pack in self.packs.all.values()
                                 for path in (*pack.documents.values(), *pack.app_files.values(),
                                              *pack.unlisted.values())))
        fresh, folders, known = self.fresh(), list(self.catalog.prefs["folders"]), (self.catalog.entries, added_apps())

        def check():
            with locked(self.icons.file):
                launcher_icons.take_back(self.icons)
            result = self.projects.reconcile(themes, art, fresh)
            try:
                # The Launcher follows the apps that were installed and removed, also those a check gives no icon.
                result.apps, result.settled = discover(self.catalog.apps_dir, folders), settled(self.catalog.apps_dir, folders)
            except OSError as exc:
                log("BetterIcon: the installed apps could not be looked for:", reason(exc))
            return result
        try:
            job = self.worker.submit(check)
        except RuntimeError:
            # The app is quitting.
            return False
        job.add_done_callback(lambda future: GLib.idle_add(self.finish_reconcile, future, known))
        log(f"BetterIcon: checking file icons after {', '.join(reasons)}; icon theme {gtk or 'unset'} in GTK settings, "
            f"{gnome or 'none'} in GNOME settings.")
        return False

    def finish_reconcile(self, future, known=None):
        """known: the entries and the added apps there were as the check began. What it read of them is used while they are the same."""
        if future.cancelled():
            return False
        if self.queue:
            # Icons were chosen meanwhile. What their changes go by stays as it is until they are done.
            GLib.timeout_add(QUIET, self.finish_reconcile, future, known)
            return False
        if self.popup.web is None and self.handover is None:
            # The first check is the last of the start's own work. The page is made now, before anybody opens the window: made at
            # the first opening, it keeps the Launcher waiting for a third of a second. Not after an update: how that went is
            # told as soon as the page is there, and somebody has to see it.
            self.popup.create_web_view()
        try:
            result = future.result()
        except Exception as exc:
            self.note_files(f"File icons could not be updated. {reason(exc)}")
            return False
        synced = getattr(result, "entries", None)
        news = self.entries_note(synced, getattr(result, "added", []), result.reload, getattr(result, "lost", []),
                                 getattr(result, "back", []))
        if result.desktop and not news:
            log(f"BetterIcon: the desktop database in {self.projects.apps} was older than BetterIcon's desktop entries "
                "in it. It was rebuilt, so their apps open their file types again.")
        entries, apps = known or (None, None)
        remembers = getattr(result, "settled", None) if apps is added_apps() else None
        moved = synced is not None and (remembers is not None or synced.changed or self.apps_differ(result.apps))
        if moved:
            # The Launcher shows the entries as they are now.
            if entries is self.catalog.entries and result.apps is not None:
                self.catalog.entries = result.apps
            else:
                self.catalog.discover()
            if self.settle_added(remembers):
                self.read(how="list")
        kept, looked = self.files_kept, False
        error = getattr(result, "error", None)
        if error is not None:
            # The file icon part stopped. What the check did to the desktop entries still counts, and is shown with it.
            note = " ".join(part for part in (f"File icons could not be updated. {reason(error)}",
                                              getattr(result, "desktop_note", "")) if part)
        else:
            due = result.changed or self.files_check_due
            # While the status line names a file icon problem, every check looks again, so the note goes once it is
            # solved.
            if due or self.files_problem():
                if self.files_current(result):
                    self.files_check_due = False
                    kept, looked = self.check_files(result), True
                    self.files_kept = kept
                    drawn = len([kind for kind in result.types if kind not in result.missing])
                    for theme, suffixes in kept.items() if due else ():
                        log(f"BetterIcon: file icons checked. With the {theme} icon theme, GTK 3 draws " +
                            (f"the theme's own icons for {', '.join(suffixes)}." if suffixes else
                             f"BetterIcon's icons for {plural(drawn, 'file type')}."))
                else:
                    # An Apply, Restore or check that ran since changed the files again. The next check looks at those.
                    self.files_check_due = True
            note = self.background_note(result, kept)
        self.note_files(note, looked)
        if news:
            # Nothing modal: the status line says what the check brought up to date, followed by a problem the checks
            # still find, whether this check named it first or an earlier one did. A later check that finds the
            # problem solved takes that part back.
            shown = self.after_unread(news)
            if note:
                self.status = shown + " " + note
                self.files_status = (self.status, shown)
            else:
                self.status, self.files_status = shown, None
            log("BetterIcon:", news)
            if self.popup.ready:
                self.render()
        elif moved and self.popup.ready:
            self.render()
        return False

    def apps_differ(self, found):
        """Whether the apps a check found (discover) are others than those the Launcher shows."""
        def told(entries):
            return {key: (one.name, one.craft, one.command, one.info.get_string("Icon")) for key, one in entries.items()}
        return found is not None and told(found) != told(self.catalog.entries)

    def files_current(self, result):
        """Whether the files on disk are still the ones result describes: no operation runs or ran since."""
        try:
            record = load_json(self.projects.record, {})
        except (OSError, ValueError):
            return False
        return (isinstance(record, dict) and "pending" not in record and
                {str(self.projects.base / rel) for rel in record.get("files", {})} == result.files)

    def background_note(self, result, kept=None):
        """What a background check tells the user: themes that could not take the icons, themes that keep their own,
        and designs whose images are gone."""
        notes = [self.failed_note(result.failed)] if result.failed else []
        notes += [f"The {theme} icon theme keeps its own icons for {', '.join(suffixes)}."
                  for theme, suffixes in (kept or {}).items() if suffixes]
        if result.missing:
            notes.append("Some file icons BetterIcon applied are missing. Apply file icons again or restore them.")
        if getattr(result, "desktop_note", ""):
            notes.append(result.desktop_note)
        if result.spared:
            notes.append(self.spared_note(result.spared))
        return " ".join(notes)

    @staticmethod
    def spared_note(path):
        return ("The record of your applied file icons couldn’t be read, so BetterIcon made a new one. The damaged file is "
                f"kept as {short_path(path)}.")

    @staticmethod
    def failed_note(themes):
        return f"File icons could not be added to the {series(themes)} icon theme{'' if len(themes) == 1 else 's'}."

    def note_files(self, message, looked=False):
        """Log a background file icon message and show it in the status line, quietly and once: the same message
        again, as after each check that changes nothing, leaves the status alone. When a check that also looked at
        what GTK draws finds nothing wrong, a problem the status line still names is taken back."""
        if message and message != self.files_note:
            solved, self.status = self.after_unread(""), self.after_unread(message)
            self.files_status = (self.status, solved)
            log("BetterIcon:", message)
            if self.popup.ready:
                self.render()
        elif not message and looked and self.files_problem():
            self.status, self.files_status = self.files_status[1], None
            log("BetterIcon: the file icon problem the status line named is solved.")
            if self.popup.ready:
                self.render()
        self.files_note = message

    def files_problem(self):
        """Whether the status line still shows a file icon problem that an Apply or a check found."""
        return self.files_status is not None and self.status == self.files_status[0]

    def check_files(self, result):
        """GTK 3's own answer for every applied file type under each icon theme in use, as file dialogs ask:
        {theme: [suffixes whose icon is not a file BetterIcon placed]}. Gtk needs the main thread."""
        kinds = [kind for kind in sorted(result.types) if kind not in result.missing]
        files = {Path(file) for file in result.files}
        order = self.suffix_order()
        kept = {}
        for theme in self.current_themes() if kinds else ():
            look = Gtk.IconTheme.new()
            look.set_custom_theme(theme)
            found = []
            for kind in kinds:
                row = result.types[kind]
                icon = Gio.ThemedIcon.new_from_names([row["icon"], kind.replace("/", "-"),
                                                     Gio.content_type_get_generic_icon_name(kind) or "application-x-generic"])
                for size in (16, 48):
                    info = look.lookup_by_gicon(icon, size, 0)
                    name = info.get_filename() if info else None
                    if not name or Path(name) not in files:
                        # A file type outside the list that no glob names, only a content rule, is named by its type.
                        named = row["suffixes"] or [kind if row.get("unlisted") else row["key"]]
                        found += [s for s in named if s not in found]
                        break
            kept[theme] = sorted(found, key=lambda suffix: order.get(suffix, len(order)))
        return kept

    def suffix_order(self):
        order = {}
        for key, fmt in self.packs.formats.items():
            for suffix in [key] + fmt.get("Aliases", []):
                order.setdefault(suffix, len(order))
        return order

    def file_labels(self, kinds, types):
        formats = self.packs.formats

        def named(row):
            if row.get("unlisted") and isinstance(row.get("label"), str):
                return row["label"]
            return format_label(formats[row["key"]]) if row["key"] in formats else row["key"]
        return sorted({named(types[k]) for k in kinds if k in types})

    def read_dev_builds(self):
        root = developer_root()
        self.dev_stamp = developer_stamp(root)
        records = developer_list(root)
        self.dev_builds = developer_builds(root, records)
        self.dev_packages = developer_packages(root, records)

    def show_current_dev_builds(self):
        """The Launcher follows the developer builds there are now: ArtCraft Launcher installs and removes them at any time."""
        if developer_stamp(developer_root()) == self.dev_stamp:
            return
        # A build the launcher installed as a package is known by its menu entry, so the entries are looked for again.
        self.catalog.discover()
        self.read_dev_builds()
        if self.popup.ready:
            self.render()

    def before_show(self):
        """What may have changed outside BetterIcon since the page was drawn: the developer builds, and whether it opens at login."""
        if self.leaving is not None:
            # Opened again before the icon changes were done.
            self.left(stays=True)
        self.show_current_dev_builds()
        if self.popup.ready and self.login_shown != self.opens_at_login():
            self.render()

    # ---- Opening at login: BetterIcon's entry among the programs the desktop starts then, which the installer makes with a first
    # installation. The desktop's own settings can turn it off or delete it as well, so the switch shows what holds. ----
    def opens_at_login(self):
        """Whether the desktop starts BetterIcon at login, or None for a copy the installer did not set up."""
        if not self.login_entry.is_file():
            return None
        try:
            return LOGIN_OFF.search(LOGIN.read_text(encoding="utf-8", errors="replace")) is None
        except OSError:
            return False

    def set_login(self, on):
        try:
            if on:
                atomic(LOGIN, self.login_entry.read_bytes(), 0o644)
            else:
                LOGIN.unlink(missing_ok=True)
            self.status = "BetterIcon opens at login." if on else "BetterIcon no longer opens at login."
        except OSError as exc:
            self.status = f"Couldn’t change Open at login: {reason(exc)}."
        self.render()

    def has_dev_builds(self):
        return bool(self.dev_builds) or any(entry.dev for entry in self.catalog.entries.values())

    def dev_tag_shown(self):
        """The pill is on until it was turned off."""
        return self.catalog.prefs.get("devTag") is not False

    def dev_builds_shown(self):
        """Developer builds are in the Launcher until they are hidden."""
        return self.catalog.prefs.get("devBuilds") is not False

    def toggle_dev_builds(self):
        shown = not self.dev_builds_shown()
        self.catalog.update(devBuilds=shown)
        self.status = ("Developer builds are shown in the Launcher." if shown
                       else "Developer builds are hidden from the Launcher.")
        self.render()

    # ---- Hiding and arranging the Launcher's apps. An app is known by its name in the Launcher, as on Windows: a
    # developer build apart from its stable app. While several tiles have one name, as an app does that is installed as a
    # package and as a Flatpak, each has a key of its own instead. Both kinds of keys count wherever they are saved. ----
    @staticmethod
    def app_key(name, dev=False):
        return ("dev:" if dev else "") + (name or "").strip()

    def name_tiles(self, entries):
        """The Tile of each of these entries and developer builds, in their order."""
        groups, tiles = {}, {}
        given = {key.casefold(): name for key, name in self.given_names().items()}
        for entry in entries:
            groups.setdefault(self.app_key(entry.name, entry.dev).casefold(), []).append(entry)
        for alike in groups.values():
            # A developer build that ArtCraft Launcher unpacked has its program and no menu entry.
            marks = told_apart([(entry.command, entry.file) if hasattr(entry, "info") else
                                ((str(entry.program),), entry.program) for entry in alike])
            several = len(alike) > 1
            for entry, (kind, place) in zip(alike, marks):
                plain, own = self.app_key(entry.name, entry.dev), "id:" + writable(entry.id)
                tiles[entry.id] = Tile(f"{entry.name} ({kind})" if several and kind else entry.name, plain, own, entry.dev,
                                       own if several else plain, place, given.get(own.casefold()) or given.get(plain.casefold(), ""))
        return [tiles[entry.id] for entry in entries]

    def tile(self, key):
        """The Launcher's tile that has this key, or None."""
        return next((tile for tile in self.tiles if tile.key.casefold() == key.casefold()), None)

    def app_title(self, key):
        """The name of the tile with this key, as the status line writes it."""
        tile = self.tile(key)
        if tile is not None and tile.given:
            return tile.given
        name = tile.name if tile is not None else "The app" if key.startswith("id:") else key.removeprefix("dev:")
        return name + (" (developer build)" if (tile.dev if tile is not None else key.startswith("dev:")) else "")

    def saved_names(self, pref):
        """The names or IDs saved under a preference: none for anything else that is there."""
        saved = self.catalog.prefs.get(pref)
        return [key for key in saved if isinstance(key, str)] if isinstance(saved, list) else []

    @staticmethod
    def names_tile(keys, tile):
        """Whether saved keys name a tile: by its name, which stands for every tile that has it, or by its own key."""
        return any(key.casefold() in (tile.plain.casefold(), tile.own.casefold()) for key in keys)

    def without_tile(self, keys, tile):
        """Saved keys without a tile's. A name that other tiles have too gives way to their own keys, so they stay named."""
        kept = []
        for key in keys:
            if key.casefold() == tile.plain.casefold():
                kept += [other.own for other in self.tiles
                         if other is not tile and other.plain.casefold() == tile.plain.casefold()]
            elif key.casefold() != tile.own.casefold():
                kept.append(key)
        return list(dict.fromkeys(kept))

    def current_keys(self, keys):
        """Saved keys as the tiles have them now, for the order. A tile that shares its name since, or no longer does, was
        saved by its other key. A name stands for each tile that has it and is not named by its own key. The key of an
        app that is not here at the moment stays as it is."""
        own, named, found = {tile.own.casefold(): tile for tile in self.tiles}, {key.casefold() for key in keys}, []
        for key in keys:
            alike = [tile for tile in self.tiles if tile.plain.casefold() == key.casefold()]
            if key.casefold() in own:
                found.append(own[key.casefold()].key)
            elif alike:
                found += [tile.key for tile in alike if tile.own.casefold() not in named]
            else:
                found.append(key)
        return list(dict.fromkeys(found))

    def added_tiles(self):
        """{key: its tiles in the Launcher} of the added apps."""
        crafts, found = {"id:" + writable(entry.id): entry.craft for entry in self.catalog.entries.values()}, {}
        for tile in self.tiles:
            if crafts.get(tile.own) in CUSTOM:
                found.setdefault(crafts[tile.own], []).append(tile)
        return found

    def hidden_added(self):
        """The keys of the added apps that are hidden from the Launcher."""
        off = self.saved_names("hiddenApps")
        return {key for key, tiles in self.added_tiles().items() if all(self.names_tile(off, tile) for tile in tiles)}

    def hide_app(self, key):
        if not key:
            return
        hidden = self.saved_names("hiddenApps")
        changes = {}
        # Where there is an order of the user's own, it names every app: this one keeps the place it has now.
        if self.saved_names("appOrder"):
            changes["appOrder"] = self.place_shown(self.saved_order(self.usual_keys) + self.tile_keys, [])
        if key.casefold() not in {name.casefold() for name in hidden}:
            changes["hiddenApps"] = hidden + [key]
        if changes:
            self.catalog.update(**changes)
        self.status = f"{self.app_title(key)} is hidden from the Launcher. The eye beside Settings still shows it."
        self.render()

    def show_app(self, key):
        """One hidden app back in the Launcher."""
        if not key:
            return
        hidden, tile = self.saved_names("hiddenApps"), self.tile(key)
        if tile is None:
            kept = [name for name in hidden if name.casefold() != key.casefold()]
        else:
            kept = self.without_tile(hidden, tile)
        if kept == hidden:
            return
        changes = dict(hiddenApps=kept)
        # An order that 1.36 or earlier saved leaves the hidden apps out. They come back at the places the eye shows.
        if self.saved_names("appOrder"):
            changes["appOrder"] = self.place_shown(self.saved_order(self.usual_keys) + self.tile_keys, [])
        self.catalog.update(**changes)
        self.status = f"{self.app_title(key)} is back in the Launcher."
        self.render()

    # ---- The names the user gives the Launcher's tiles, by the same keys. Menu entries keep their own. ----
    def given_names(self):
        saved = self.catalog.prefs.get("launcherNames")
        return {key: name_typed(name) for key, name in saved.items() if name_typed(name)} if isinstance(saved, dict) else {}

    def open_rename(self, key):
        """The page's dialog for the name of one tile."""
        tile = self.tile(key or "")
        if tile is not None:
            self.popup.modal, self.error_field = True, "renameError"
            self.popup.js("rename", dict(key=tile.key, own=tile.name, name=tile.shown))

    def name_app(self, key, typed):
        """Nothing, and the app's own name, take back the one the user gave."""
        tile, name = self.tile(key or ""), name_typed(typed)
        if tile is not None and name == name_typed(tile.name):
            name = ""
        if tile is not None and name != tile.given:
            # Each tile's name goes under the key the tile has now. One saved for a name can be that of two apps by now, and only
            # one of them is renamed here.
            keys = {old.casefold() for other in self.tiles for old in (other.plain, other.own)}
            names = {old: kept for old, kept in self.given_names().items() if old.casefold() not in keys}
            names.update({other.key: other.given for other in self.tiles if other.given and other is not tile})
            if name:
                names[tile.key] = name
            before = self.app_title(tile.key)
            self.catalog.update(launcherNames=names)
            tile.given = name
            self.status = (f"{before} is now called {name} in the Launcher." if name else
                           f"{before} is called {self.app_title(tile.key)} again.")
            self.render()
        self.popup.js("doneDialog", "rename")

    def switches(self):
        """Whether a tile brings its app to the front while the app is open, instead of opening it once more. On from the
        start."""
        return self.catalog.prefs.get("switchToOpen") is not False

    def set_switching(self, on):
        if on == self.switches():
            return
        self.catalog.update(switchToOpen=on)
        self.status = ("The Launcher switches to apps that are already open." if on else
                       "The Launcher opens an app each time, also while it is open.")
        self.render()

    def switch_to(self, item):
        """Bring the app of a menu entry or a developer build to the front when it is open: its window or, where the X server
        has none, the app itself, which some let others ask for by its name on the session bus. BetterIcon's window goes then.
        Returns whether something was asked for. Where nothing is, and where nothing comes of it, the tile opens the app as
        ever."""
        if not self.switches():
            return False
        window = None

        def everyone():
            return switching.menu_apps(self.catalog.apps_dir, self.catalog.prefs["folders"], self.dev_builds)
        try:
            window = switching.show_window(item, everyone, GdkX11.x11_get_server_time(self.popup.win.get_window()))
        except (OSError, ValueError, AttributeError) as exc:
            log("BetterIcon: the open windows could not be looked at:", reason(exc))
        if window is not None:
            self.popup.hide()
            self.open_unless(item, lambda: switching.in_front(window))
            return True
        # An entry that says it is opened by that name is asked so by its launch.
        if not hasattr(item, "info") or item.info.get_boolean("DBusActivatable"):
            return False

        begun = []

        def startup():
            context = self.launch_context()
            begun[:] = context, context.get_startup_notify_id(item.info, [])
            # The app shows it to the desktop, which has to have it by then.
            Gdk.Display.get_default().sync()
            return begun[1]

        def nothing_came():
            """The desktop stops showing that something starts."""
            if begun and begun[1]:
                begun[0].launch_failed(begun[1])
        if not switching.call(item.id, startup):
            nothing_came()
            return False

        def came():
            """BetterIcon's window goes once the app's has the keys: were it gone first, the desktop would look for the next
            window itself, and could keep that one. An app can answer and show nothing, as GNOME's Terminal does: BetterIcon
            still has them then."""
            if self.popup.win.get_visible() and self.popup.win.is_active():
                return False
            self.popup.hide()
            return True
        self.open_unless(item, came, nothing_came)
        return True

    def open_unless(self, item, came, nothing_came=lambda: None):
        """An app was asked to come to the front. Not every window manager does what it is asked, and not every app: one that
        did not come (came) in a moment is opened as ever."""
        end = time.monotonic() + COME_FORWARD / 1000

        def look():
            if came():
                return GLib.SOURCE_REMOVE
            if time.monotonic() < end:
                return GLib.SOURCE_CONTINUE
            nothing_came()
            self.action("launch", dict(id=item.id, again=True))
            return GLib.SOURCE_REMOVE
        GLib.timeout_add(50, look)

    def order_apps(self, keys):
        """The page sends the apps it shows, in their new order. The hidden ones keep their places among them."""
        shown = [key for key in keys if isinstance(key, str) and key] if isinstance(keys, list) else []
        keys = self.place_shown(self.saved_order(self.usual_keys) + self.tile_keys, shown) if shown else []
        if not keys or keys == self.saved_names("appOrder"):
            return
        self.catalog.update(appOrder=keys)
        self.status = "The Launcher keeps your order. Settings resets it."
        self.render()

    def reset_order(self):
        if not self.saved_names("appOrder"):
            return
        self.catalog.update(appOrder=[])
        self.status = "The Launcher's apps are back in their usual order."
        self.render()

    def toggle_dev_tag(self):
        shown = not self.dev_tag_shown()
        self.catalog.update(devTag=shown)
        self.status = "Developer builds show the dev tag." if shown else "Developer builds show no dev tag."
        self.render()

    def launch_dev_build(self, build):
        """Start a developer build the way ArtCraft Launcher does: its program, from its own folder, with the launcher's
        profile for it. The program is named as the launcher names it, which is how the launcher tells that a build is
        running before it updates or removes one."""
        program = Path(build.started or build.program)
        self.start_program([str(program), *build.arguments], program.parent, build.name)

    def launch_dev_package(self, package, name):
        """Start a developer build that is a package the way ArtCraft Launcher does, with the launcher's profile for it."""
        if package.sandboxed:
            # A Flatpak reaches only the folders it is given, and only ones that are there. The launcher makes the
            # profile's folder, for the account alone, before it starts one. The other builds make their own. A link
            # where a folder belongs is never followed.
            for folder in (package.profile.parent, package.profile):
                try:
                    found = os.lstat(folder)
                except FileNotFoundError:
                    os.mkdir(folder, 0o700)
                    continue
                if not stat.S_ISDIR(found.st_mode):
                    raise NotADirectoryError(errno.ENOTDIR, "ArtCraft Launcher's settings folder is not a folder", str(folder))
        self.start_program(package.command, package.cwd, name)

    def start_program(self, command, folder, name):
        """Start a program apart from BetterIcon. The launcher's rendering choices stay out of it, as for every app the
        Launcher opens. As ArtCraft Launcher does, its first second is watched: a build that stops at once with an error
        did not open, while one that stops without one may have handed over to a copy that is already open."""
        env = dict(os.environ)
        for key, original in _DESKTOP_ENV.items():
            if original is None:
                env.pop(key, None)
            else:
                env[key] = original
        child = subprocess.Popen(command, cwd=str(folder) if folder else None, env=env, stdin=subprocess.DEVNULL,
                                 stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)

        def watch():
            try:
                code = child.wait(1)
            except subprocess.TimeoutExpired:
                # It is running. Waiting for its end keeps a finished program from lingering in the process list.
                child.wait()
                return
            if code:
                GLib.idle_add(self.dev_start_failed, name)
        Thread(target=watch, daemon=True).start()

    def dev_start_failed(self, name):
        self.tell(f"{name} did not stay open", "It closed as soon as it started. Open it from ArtCraft Launcher to see why.")
        return False

    def tell(self, title, details):
        """A message for what the status line is not enough for: what goes wrong once the window is closed, as when a developer
        build stops at once, and why an app could not be added."""
        dlg = Gtk.MessageDialog(transient_for=self.popup.win, modal=True, message_type=Gtk.MessageType.WARNING,
                                buttons=Gtk.ButtonsType.OK, text=title)
        dlg.format_secondary_text(details)
        dlg.set_default_response(Gtk.ResponseType.OK)
        self.popup.fit(dlg)
        self.popup.native, self.message = True, dlg
        try:
            dlg.run()
        finally:
            dlg.destroy()
            self.popup.native, self.message = False, None

    def launch_context(self):
        context = Gdk.Display.get_default().get_app_launch_context()
        for key, original in _DESKTOP_ENV.items():
            if original is None:
                context.unsetenv(key)
            else:
                context.setenv(key, original)
        return context

    def art(self, path):
        # The page keeps what an address showed, so a file that was repaired or replaced gets another (Copies.place).
        try:
            now = os.stat(path)
            changed = now.st_mtime_ns, now.st_size
        except OSError:
            changed = 0
        key = hashlib.sha256(os.fsencode(path) + b"\0" + str(changed).encode()).hexdigest()
        self.popup.assets[key] = path
        return "bettericon-art://image/" + key

    def system_icon(self, entry, records=None):
        """The icon an entry had before BetterIcon changed it. Without records, the icon it shows now."""
        name = (records or {}).get(str(entry.target), {}).get("originalIcon") or entry.info.get_string("Icon")
        if name and Path(name).is_absolute() and Path(name).is_file():
            return Path(name)
        return self.generic_icon(name)

    def generic_icon(self, name=None):
        """The icon theme's picture for an icon name, or for a program when it has none."""
        theme = Gtk.IconTheme.get_default()
        for candidate in [name, "application-x-executable"]:
            if candidate:
                icon = theme.lookup_icon(candidate, 128, 0)
                if icon and icon.get_filename():
                    return Path(icon.get_filename())
        return RES / "Brand/betterIcon_icon_sage_dark.png"

    # ---- The Launcher's eye: every tile in the user's order, the hidden ones marked ----
    @staticmethod
    def place_shown(whole, shown):
        """The whole order, after the apps that are shown changed places among themselves. An app that is hidden, or not
        installed at the moment, keeps its own place: with B hidden in A B C D, moving D in front of A gives D B A C."""
        upcoming, places, done, ordered = [], set(), set(), []
        for key in shown:
            if key.casefold() not in places:
                places.add(key.casefold())
                upcoming.append(key)
        for key in whole:
            if not key or key.casefold() in done:
                continue
            done.add(key.casefold())
            ordered.append(upcoming.pop(0) if key.casefold() in places and upcoming else key)
        return ordered

    def saved_order(self, usual):
        """The saved order, by the keys the tiles have now. One that 1.36 or earlier saved leaves out the apps that were
        hidden at the time: each takes its place after the app that usually comes before it, or the eye would show them all
        at the end. It is saved along with the next choice."""
        order = self.current_keys([key for key in self.saved_names("appOrder") if key])
        if not order:
            return order
        off, named, before = self.saved_names("hiddenApps"), {key.casefold() for key in order}, None
        hidden = {tile.key.casefold() for tile in self.tiles if self.names_tile(off, tile)}
        for key in usual:
            if key.casefold() in hidden and key.casefold() not in named:
                named.add(key.casefold())
                at = next((index + 1 for index, name in enumerate(order) if name.casefold() == before), 0)
                order.insert(at, key)
            if key.casefold() in named:
                before = key.casefold()
        return order

    # ---- BetterIcon's own updates ----
    @property
    def running_version(self):
        return updates.parse_version(VERSION) or (0, 0, 0, 0)

    def checks_updates(self):
        return self.catalog.prefs.get("checkForUpdates") is not False

    def update_ready(self):
        return bool(self.app_update and self.app_update["sha256"] and self.checks_updates())

    def update_skipped(self):
        saved = self.catalog.prefs.get("skippedUpdate")
        skipped = updates.parse_version(saved) if isinstance(saved, str) else None
        return bool(self.app_update and skipped and self.app_update["version"] <= skipped)

    def update_found(self):
        """How things stand after the last check, in one short sentence: the Settings page has it beside the switch, and the
        status line after Check now. Empty while the checks are off or none has ended. A version that is on offer stays so
        when a later check gets no answer."""
        v = updates.version_text(self.app_update["version"]) if self.app_update else ""
        return "" if not self.checks_updates() or self.update_reached is None else UT.UNREACHED if not (self.update_reached or self.update_ready()) else \
            UT.LATEST if not self.app_update else \
            (UT.NOT_READY if not self.app_update["sha256"] else UT.SKIPPED if self.update_skipped() else UT.OFFERED) % v

    def update_settings(self):
        """The updates' row on the Settings page. Its button is What's new… while there is a version to offer, and else Check
        now, which works while the checks are on and says so while a question is under way."""
        row = dict(on=self.checks_updates(), line=self.update_found(), checking=self.update_checking,
                   checkable=self.releases is not None)
        if self.update_ready():
            row["version"] = "BetterIcon " + updates.version_text(self.app_update["version"])
        return row

    def start_update_checks(self):
        if self.releases is None or self.update_timer:
            return
        self.update_timer = GLib.timeout_add_seconds(60, self.update_tick)
        self.check_for_app_update()

    def update_tick(self):
        if time.monotonic() >= self.next_update_check:
            self.check_for_app_update()
        return GLib.SOURCE_CONTINUE

    def check_for_app_update(self):
        """Asks GitHub at the start and every four hours, and a quarter of an hour after an answer that could not be used."""
        if self.releases is None or not self.checks_updates() or self.update_open or self.update_checking:
            return
        self.next_update_check = time.monotonic() + UPDATE_INTERVAL
        self.update_checking = True

        def done(reached):
            self.update_checking = False
            # What Check now asked for is told once, by the check that ends next.
            told, self.checking_now = self.checking_now, False
            if reached is None:
                if told:
                    self.render()
                return
            if not reached or (self.app_update and not self.app_update["sha256"]):
                self.next_update_check = time.monotonic() + UPDATE_RETRY
            if told:
                self.status = self.update_found() if reached else UT.NO_ANSWER
            self.render()
            # An update that just failed is offered again at once, with the reason.
            if self.update_problem and self.update_ready() and self.popup.ready and self.popup.win.get_visible():
                self.open_update()
        self.find_app_update(done)

    def find_app_update(self, done):
        """Puts the latest release in app_update when it is newer than this copy, and None when it is not, on the worker
        thread. done(reached) on the main thread: False without an answer, when what the last one said still stands, and
        None when it was stopped or asked again meanwhile."""
        self.update_asking += 1
        asking, known, releases, running = self.update_asking, self.app_update, self.releases, self.running_version

        def finish(found, error):
            if asking != self.update_asking:
                done(None)
                return False
            if error is None:
                self.app_update, self.update_reached = found, True
                self.notes_failed = bool(found and found["sha256"] and found["notes"] is None)
                done(True)
            else:
                log("BetterIcon update check:", error)
                self.update_reached = False
                done(False)
            return False

        def work():
            try:
                found = latest_update(releases, running, known)
            except Exception as exc:  # noqa: BLE001 - every end of a check is told, or none follows
                GLib.idle_add(finish, None, exc)
            else:
                GLib.idle_add(finish, found, None)
        Thread(target=work, name="BetterIcon update check", daemon=True).start()

    def check_now(self):
        """Check now, on the Settings page: GitHub is asked at once, and the status line says what it found. While a
        check is under way that one answers."""
        if self.releases is None or not self.checks_updates() or self.update_open:
            return
        self.checking_now = True
        self.status = UT.CHECKING
        self.check_for_app_update()
        self.render()

    def toggle_update_checks(self, on):
        if on == self.checks_updates():
            return
        self.update_asking += 1
        self.update_checking = False
        self.update_reached = self.app_update = None
        try:
            self.catalog.update(checkForUpdates=on)
            self.status = UT.ON if on else UT.OFF
        except OSError as exc:
            self.status = f"Couldn't save the change: {reason(exc)}."
        self.render()
        if on:
            self.check_for_app_update()

    def update_action(self, name, v):
        if name == "openUpdate":
            self.open_update()
        elif name == "updateNow":
            self.update_now()
        elif name == "updateSkip":
            self.skip_update()
        elif name == "updateCancel":
            if self.update_cancel is not None:
                self.update_cancel.set()
                if self.setup is not None and self.setup_slow:
                    self.give_up_setup()
        elif name == "updatePage" and self.releases is not None:
            self.open_page(self.releases.releases_page)
        elif name == "checkUpdates" and not self.catalog_busy and not self.popup.modal:
            self.toggle_update_checks(bool(v.get("value", True)))
        elif name == "checkNow" and not self.catalog_busy and not self.popup.modal:
            self.check_now()

    def open_page(self, address):
        try:
            Gio.AppInfo.launch_default_for_uri(address, self.launch_context())
        except GLib.Error as exc:
            self.status = exc.message
            self.render()

    def open_update(self):
        pop = self.popup
        if self.catalog_busy or pop.modal or pop.native or not self.update_ready() or self.update_open:
            return
        self.update_open, pop.modal = True, True
        self.update_step, self.update_gone = None, None
        self.update_message = dict(text=self.update_problem, failure=True) if self.update_problem else \
            None if self.replaces else dict(text=UT.NOT_REPLACEABLE, failure=False)
        self.update_problem = None
        self.shown_update = self.app_update
        if not pop.win.get_visible():
            pop.open("manage")
        self.show_update()
        # The offer may rest on an answer that is hours old, so GitHub is asked again as the dialog opens.
        self.refresh_offer(lambda same: None)

    def show_update(self):
        """The dialog as it stands now."""
        update = self.shown_update
        if not self.update_open or not update:
            return
        v, skipped = updates.version_text(update["version"]), self.update_skipped()
        state = dict(heading=(UT.GONE % self.update_gone) if self.update_gone else UT.HEADING % v,
                     since=UT.SINCE % VERSION, notes=update["notes"] or [],
                     notesState=(UT.NOTES_FAILED if self.notes_failed else UT.NOTES_LOADING) if update["notes"] is None else UT.NOTES_EMPTY,
                     later=UT.CLOSE if self.update_gone or skipped else UT.LATER,
                     laterTip=UT.CLOSE_TIP if self.update_gone else (UT.LATER_SKIPPED_TIP % v if skipped else UT.LATER_TIP),
                     focus=self.update_focus)
        if not self.update_gone:
            state.update(now=UT.NOW if self.replaces else UT.DOWNLOAD, nowTip=(UT.NOW_TIP if self.replaces else UT.DOWNLOAD_TIP) % v,
                         skip=UT.UNSKIP if skipped else UT.SKIP, skipTip=UT.UNSKIP_TIP if skipped else UT.SKIP_TIP % v)
        if self.update_message:
            state["message"] = self.update_message
        if self.update_step:
            state["step"] = self.update_step
        self.popup.js("updateDialog", state)

    def close_update(self):
        # Closed from here on: an answer of GitHub's that comes before the page says so would open it again.
        self.update_open = False
        self.popup.js("updateDialog", None)

    def update_closed(self):
        """The page closed the dialog: Later, Close or Escape. An update under way can't be closed so; it stops all the
        same."""
        # Said back to the page, as an answer that crossed with this has opened it there again.
        self.close_update()
        if self.update_cancel is not None and not self.update_closing:
            self.update_cancel.set()
        self.update_step = self.update_message = self.shown_update = None
        self.render()

    def refresh_offer(self, then):
        """then(True) when the dialog still offers the release it opened with, and False when it now offers another, or
        none."""
        before = self.app_update

        def done(reached):
            if reached is None or not self.update_open:
                then(False)
                return
            if reached and not self.update_ready():
                self.update_gone = updates.version_text((before or self.shown_update)["version"])
                self.update_focus += 1
                self.show_update()
                self.render()
                then(False)
                return
            if self.app_update and before and self.app_update["version"] != before["version"]:
                self.update_message = dict(text=UT.NEWER % updates.version_text(self.app_update["version"]), failure=False)
                self.update_focus += 1
            self.shown_update = self.app_update
            self.show_update()
            self.render()
            then(bool(self.app_update and before and self.app_update["version"] == before["version"]))
        self.find_app_update(done)

    def skip_update(self):
        if not self.update_open or self.update_cancel is not None or not self.app_update or self.update_gone:
            return
        undo, v = self.update_skipped(), updates.version_text(self.app_update["version"])
        try:
            self.catalog.update(skippedUpdate=None if undo else v)
            self.status = (UT.SKIP_UNDONE if undo else UT.SKIP_DONE) % v
        except OSError as exc:
            self.status = f"Couldn't save the change: {reason(exc)}."
        self.close_update()

    def step(self, text, done, stoppable):
        self.update_step = dict(text=text, done=done, stoppable=stoppable)
        self.show_update()

    def update_now(self):
        if not self.update_open or self.update_cancel is not None or not self.app_update or self.update_gone:
            return
        v = updates.version_text(self.app_update["version"])
        if not self.replaces:
            self.open_page(f"{self.releases.releases_page}/tag/v{v}")
            self.close_update()
            return
        self.update_cancel = Event()
        self.step(UT.CONNECTING % v, -1, True)

        def refreshed(same):
            if not same or self.update_cancel is None or self.update_cancel.is_set():
                self.update_ended(None)
                return
            self.download_update(dict(self.app_update))
        self.refresh_offer(refreshed)

    def download_update(self, update):
        v, cancel = updates.version_text(update["version"]), self.update_cancel
        folder = self.catalog.data / "updates" / uuid.uuid4().hex
        archive, shown = folder / update["file"], [0.0]

        def progress(done, total):
            if time.monotonic() - shown[0] < 0.1 and done != total:
                return
            shown[0] = time.monotonic()
            text = UT.DOWNLOADING % (v, megabytes(done), megabytes(total)) if total else UT.DOWNLOADING_SOME % (v, megabytes(done))
            GLib.idle_add(self.download_step, text, int(done * 1000 / total) if total else -1, cancel)

        def work():
            try:
                folder.mkdir(parents=True, exist_ok=True)
                self.releases.download(update["version"], update["file"], update["sha256"], archive, progress, cancel.is_set)
                package = updates.unpack(archive, update["version"], folder)
            except updates.Cancelled:
                GLib.idle_add(self.update_ended, None, folder)
            except updates.Unreachable as exc:
                log("BetterIcon update:", exc)
                GLib.idle_add(self.update_ended, UT.DOWNLOAD_FAILED % (v, UT.TRY_AGAIN), folder)
            except (OSError, ValueError, tarfile.TarError) as exc:
                GLib.idle_add(self.update_ended, UT.DOWNLOAD_FAILED % (v, sentence(reason(exc) if isinstance(exc, OSError) else str(exc))), folder)
            except Exception as exc:  # noqa: BLE001 - every end of a download is told, or the dialog waits for ever
                log("BetterIcon update:", repr(exc))
                GLib.idle_add(self.update_ended, UT.DOWNLOAD_FAILED % (v, UT.TRY_AGAIN), folder)
            else:
                GLib.idle_add(self.wait_for_quiet, update, package, folder)
        Thread(target=work, name="BetterIcon update", daemon=True).start()

    def download_step(self, text, done, cancel):
        if cancel is self.update_cancel and self.update_step and self.update_step["stoppable"] and not cancel.is_set():
            self.step(text, done, True)
        return False

    def wait_for_quiet(self, update, package, folder):
        """BetterIcon quits for the update. What it still does with icons and packs ends first: two minutes at most."""
        cancel, started = self.update_cancel, time.monotonic()
        if cancel is None:
            return False
        self.step(UT.WAITING, -1, True)

        def wait():
            if cancel.is_set():
                self.update_ended(None, folder)
                return False
            if self.catalog_busy or self.reviewing or self.queue or self.download_progress is not None:
                if time.monotonic() - started > 120:
                    self.update_ended(UT.STILL_BUSY, folder)
                    return False
                return True
            self.run_setup(update, package, folder)
            return False
        GLib.timeout_add(100, wait)
        return False

    def run_setup(self, update, package, folder):
        v = updates.version_text(update["version"])
        self.update_folder = folder
        self.step(UT.INSTALLING % v, -1, False)
        record = self.catalog.data / "updates/setup.log"
        try:
            record.unlink(missing_ok=True)
            updates.leave_handover(self.catalog.data, VERSION, v)
            self.update_closing = True
            env = {key: value for key, value in os.environ.items() if key not in _DESKTOP_ENV}
            env.update({key: value for key, value in _DESKTOP_ENV.items() if value is not None})
            if not env.get("DBUS_SESSION_BUS_ADDRESS"):
                try:
                    env["DBUS_SESSION_BUS_ADDRESS"] = Gio.dbus_address_get_for_bus_sync(Gio.BusType.SESSION, None)
                except GLib.Error:
                    pass
            self.setup, self.setup_slow = updates.start_setup(package, record, LAUNCH, env), False
        except OSError as exc:
            self.update_closing = False
            (self.catalog.data / "app-update.json").unlink(missing_ok=True)
            self.update_ended(UT.INSTALL_FAILED % (v, sentence(reason(exc)), VERSION), folder)
            return
        started = time.monotonic()

        def watch():
            # The installer asks this BetterIcon to quit. When it ends while this one still runs, it did not install.
            if self.setup is None:
                return False
            if self.setup.poll() is None:
                if not self.setup_slow and time.monotonic() - started > 90:
                    self.setup_slow = True
                    self.step(UT.SETUP_SLOW, -1, True)
                return True
            self.setup = None
            if updates.installed(record, v):
                # The installer did not reach this copy, yet the new version is in place: it opens once this one quits.
                self.reopen_for_update()
                return False
            self.update_closing = False
            (self.catalog.data / "app-update.json").unlink(missing_ok=True)
            said = updates.setup_refusal(record)
            self.update_ended(UT.INSTALL_FAILED % (v, sentence(said or UT.NOT_INSTALLED), VERSION), folder)
            return False
        GLib.timeout_add(250, watch)

    def give_up_setup(self):
        """The installer has not asked this BetterIcon to quit, so it has changed nothing: it can be ended."""
        setup, self.setup = self.setup, None
        self.update_closing = False
        (self.catalog.data / "app-update.json").unlink(missing_ok=True)
        try:
            os.killpg(setup.pid, signal.SIGTERM)
        except OSError:
            pass
        self.update_ended(UT.SETUP_STUCK % VERSION, self.update_folder)

    def reopen_for_update(self):
        """This copy quits, and the version the installer put in place opens once it has gone."""
        env = {key: value for key, value in os.environ.items() if key not in _DESKTOP_ENV}
        env.update({key: value for key, value in _DESKTOP_ENV.items() if value is not None})
        try:
            subprocess.Popen(["/bin/sh", "-c", 'while kill -0 "$1" 2>/dev/null; do sleep 0.2; done; exec "$2" --manage', "sh", str(os.getpid()), str(LAUNCH)],
                             cwd=Path.home(), env=env, start_new_session=True, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        except OSError as exc:
            log("BetterIcon update: the new version could not be opened:", reason(exc))
        self.update_closing = True
        self.quit()

    def update_ended(self, failure, folder=None):
        """The update ended without one: what went wrong, or None after Cancel, and the choices again."""
        if self.update_closing:
            return False
        if folder:
            updates.clear(folder)
        self.update_cancel = self.update_step = None
        if self.update_open:
            self.update_message = dict(text=failure, failure=True) if failure else None
            self.update_focus += 1
            self.show_update()
        return False

    def tell_update_result(self):
        """At the start after an update: whether this is the new version. Told once the page is there."""
        left, self.handover = self.handover, None
        if not left:
            return
        to = updates.parse_version(left.get("to"))
        updated = bool(to) and self.running_version >= to
        result = UT.UPDATED % VERSION if updated else UT.NOT_UPDATED % (left["to"], VERSION)
        said = None if updated else updates.setup_refusal(self.catalog.data / "updates/setup.log")
        if said:
            result += " " + sentence(said)
        updates.clear(self.catalog.data / "updates")
        self.status = result
        if not updated:
            self.update_problem = result
        self.render()
        if self.update_problem and self.update_ready() and self.popup.win.get_visible():
            self.open_update()

    def render(self):
        self.note_unreadable()
        p, pack = self.catalog.prefs, self.pack
        theme = Gtk.Settings.get_default()
        dark = p["theme"] == "Dark" or (p["theme"] == "System" and
               (theme.get_property("gtk-application-prefer-dark-theme") or "dark" in theme.get_property("gtk-theme-name").lower()))
        variant = ("dark" if dark else "light") if p["variant"] == "auto" else p["variant"]
        color = p["color"] if p["color"] in COLORS else "sage"
        brand = f"betterIcon_icon_{color}_{variant}.png"
        # The window's icon is a 1254-pixel image: decoding it on every render cost each pack change, slider release
        # and zoom step most of its time.
        if self.brand_shown != brand:
            self.tray.set_from_file(str(RES / "Brand/32px" / brand))
            self.popup.win.set_icon_from_file(str(RES / "Brand" / brand))
            self.brand_shown = brand
        brands = {f"{c}_{v}": self.art(RES / "Brand/32px" / f"betterIcon_icon_{c}_{v}.png") for c in COLORS for v in ("dark", "light")}
        records = self.icons.known_records()
        apps, originals, pictures = [], {}, []

        def picture(path):
            # The address of an app's picture.
            pictures.append(Path(path))
            return self.art(path)
        # The Launcher shows the pack that was last applied, never the one being browsed.
        # The artwork recorded at Apply stays in use after the pack is edited, updated or removed.
        applied = self.packs.all.get(p.get("appliedPack"))
        applied_icons = applied.icons if applied and applied.status != "Download" else {}
        recorded = p.get("appliedArt") or {}

        def artwork(craft):
            """The applied pack's artwork for an app, or None, also where the app hasn't got it (put_icons)."""
            saved = recorded.get(craft)
            return Path(saved) if saved and Path(saved).is_file() else applied_icons.get(craft) if saved != "" else None

        def waiting(entry):
            """The icon change on its way to an entry, which its tile shows already, or None."""
            change = self.queue.shown(entry.craft)
            return change if change is not None and self.icons.follows(entry, records) else None
        own, shown = {}, {}
        for entry in self.catalog.entries.values():
            own[entry.id] = self.system_icon(entry, records)
            originals.setdefault(entry.craft, own[entry.id])
        # Copies of one entry, such as a menu entry and the same entry on the Desktop, share one tile. The developer
        # builds ArtCraft Launcher unpacked have no entry: each gets a tile where its name falls.
        # Hidden on the Settings page, developer builds leave the Launcher: the unpacked ones, and the menu entries of the
        # ones that are packages.
        with_dev = self.dev_builds_shown()
        listed = [entry for entry in launch_entries(list(self.catalog.entries.values())) if with_dev or not entry.dev]
        listed = with_developer_builds(listed, self.dev_builds if with_dev else [])
        self.tiles = self.name_tiles(listed)
        # The usual order goes by the names the tiles show.
        if any(tile.given for tile in self.tiles):
            by_name = sorted(zip(listed, self.tiles), key=lambda pair: (pair[0].craft != LEAD, (pair[1].given or pair[0].name).casefold()))
            listed, self.tiles = [entry for entry, _ in by_name], [tile for _, tile in by_name]
        for entry, tile in zip(listed, self.tiles):
            told = {**({"own": tile.name} if tile.given else {}), **({"where": tile.where} if tile.where and not tile.given else {})}
            if not hasattr(entry, "info"):
                # A developer build looks like its app: the applied pack's artwork for it, or its own picture with the
                # original icons, and while every entry of the stable app was given its own icon back.
                art = None
                stable = [e for e in self.catalog.entries.values() if e.craft == entry.craft and not e.dev]
                kept = bool(stable) and all(e.id in (p.get("restored") or []) for e in stable)
                change = next(filter(None, map(waiting, stable)), None)
                if change is not None:
                    art = change.picture
                elif p.get("appliedPack") != DEFAULT_ID and entry.craft and not kept:
                    art = artwork(entry.craft)
                apps.append(dict(id=entry.id, name=tile.shown, craft=entry.craft, dev=True, key=tile.key,
                                 hint=f"{tile.both if tile.given else entry.name}\nDeveloper build {entry.version}",
                                 image=picture(art or entry.badge or self.generic_icon()), **told))
                continue
            original = own[entry.id]
            art = None
            # An app the user added shows the applied pack's artwork once BetterIcon has changed its entry: adding it
            # changes nothing, and until an Apply or an icon chosen for it the tile shows the icon the app has.
            given = entry.craft not in CUSTOM or str(entry.target) in records
            change = waiting(entry)
            if change is not None:
                art = change.picture
            elif p.get("appliedPack") != DEFAULT_ID and entry.id not in (p.get("restored") or []) and given:
                # When the pack's artwork is not on this computer, the entry's own icon is the one that was applied.
                art = artwork(entry.craft) or self.system_icon(entry)
                shown.setdefault(entry.craft, art)
            if change is None and not self.icons.follows(entry, records):
                # It can be ArtCraft Launcher that changed the entry just now (launcher_icons.take_back). It keeps its picture of the app.
                art = self.system_icon(entry)
            # What a tile starts tells it from another of its name. The files of both can be BetterIcon's copies.
            hint = [str(entry.file)] if tile.key == tile.plain else [described(entry.command, entry.file), str(entry.file)]
            if tile.given:
                hint.insert(0, tile.both)
            apps.append(dict(id=entry.id, name=tile.shown, craft=entry.craft, hint="\n".join(dict.fromkeys(hint)),
                             dev=entry.dev, key=tile.key, image=picture(art or original),
                             # An added app's tile restores its own icon, and can leave BetterIcon again.
                             **({"added": True} if entry.craft in CUSTOM else {}), **told))
        self.give_launcher_icons(shown, artwork if p.get("appliedPack") != DEFAULT_ID else lambda craft: None)
        # Every tile takes the user's order, the hidden ones too: the page shows them, faintly, while the Launcher's eye
        # is open. An app the order does not name, such as one installed since, follows those it names, in its usual
        # place among such.
        found = sum(1 for tile in apps if not tile.get("dev"))
        hidden_apps, app_order = self.saved_names("hiddenApps"), self.saved_names("appOrder")
        gone = {tile.key for tile in self.tiles if self.names_tile(hidden_apps, tile)}
        self.usual_keys = [tile["key"] for tile in apps]
        order = self.saved_order(self.usual_keys)
        place = {}
        for index, key in enumerate(order):
            place.setdefault(key.casefold(), index)
        apps = sorted(apps, key=lambda tile: place.get(tile["key"].casefold(), len(order)))
        for tile in apps:
            tile["hidden"] = tile["key"] in gone
        self.tile_keys = [tile["key"] for tile in apps]
        # ArtCraft Launcher leads the pack's icons when the pack draws it.
        drawn = sorted((originals if pack.id == DEFAULT_ID else pack.icons).items(), key=lambda item: (item[0] != LEAD, item[0]))
        preview = [dict(id=k, name=app_name(k), craft=k, image=picture(v), **({"added": True} if k in CUSTOM else {}))
                   for k, v in drawn]
        # The icon size ends at the largest of them. An app's own icon that is a drawing says nothing of a size.
        largest = max([256, *(side(path) for path in pictures if path.suffix != ".svg" or self.catalog.data in path.parents)])
        choices = sorted((x for x in self.packs.all.values() if x.id not in p["hidden"] and self.shows(x)), key=lambda x: x.order)
        # What BetterIcon has changed and can put back, by its own records. The original icons can be chosen while a pack is in use as
        # well: each app can have its own icon back by itself, and new ones still get the pack's.
        changed = dict(apps=self.icons.changed(records), files=self.projects.changed())
        applied = self.packs_in_use(changed)
        # crafts: the apps with an icon of BetterIcon's, or with one on its way.
        crafts = {entry.craft for entry in self.catalog.entries.values() if str(entry.target) in records}
        for change in filter(None, map(self.queue.shown, list(CRAFT))):
            (crafts.discard if change.own else crafts.add)(change.craft)
        can_restore = dict({group: there or applied[group] != DEFAULT_ID for group, there in changed.items()}, crafts=sorted(crafts))
        file_pack, fresh = self.file_pack, self.saved_names("freshPacks")
        self.login_shown = self.opens_at_login()
        tiles = [dict(name=t["name"], hint=t["hint"], image=self.art(t["path"])) for t in self.packs.file_tiles(file_pack)]
        state = dict(filePack=file_pack.model(), fileCount=len(self.packs.file_art(file_pack)), filePreview=tiles,
                     theme=THEMES[color]["dark" if dark else "light"],
                     prefs=dict(p, footerSize=foot_size(p.get("footerSize"))), pack=pack.model(),
                     packs=[dict(x.model(), fresh=x.id in fresh) for x in choices], apps=apps, applied=applied, canRestore=can_restore,
                     preview=preview, brands=brands, brand=self.art(RES / "Brand" / brand), dark=dark, maxSize=largest, iconSteps=STEPS,
                     version=VERSION, projectURL=PROJECT,
                     # The line tells what came of something. What goes on beside the window is work: it holds nothing.
                     status=self.shown_status(), statusLine=self.status, statusCount=self.status_count,
                     work=self.work_words(), looking=self.looking,
                     shortcut=label(p["hotkey"]) + (" (unavailable)" if self.key_error else ""),
                     # Update available beside the version, while a newer release is offered.
                     appUpdate=dict(offered=self.update_ready() and not self.update_skipped(),
                                    tip=UT.TIP % (updates.version_text(self.app_update["version"]) if self.app_update else "")),
                     loginItem=None if self.login_shown is None else dict(on=self.login_shown, place="tray"),
                     # What the Settings page shows: how many apps and packs there are, how many packs the user took off the
                     # lists, the two developer build switches while a developer build is installed, and the row for another
                     # applications folder.
                     settings=dict(apps=found, ordered=bool(app_order), updates=self.update_settings(), switching=self.switches(),
                                   packs=sum(1 for choice in choices if choice.id != DEFAULT_ID), removedPacks=self.removed_packs(),
                                   devBuilds=dict(shown=with_dev, tag=self.dev_tag_shown()) if self.has_dev_builds() else None,
                                   folder=dict(name="Another apps folder", hint="Also look for apps in a folder you choose."),
                                   # Icons beyond ArtCraft: the switch, and while it is on the apps the user added.
                                   beyond=dict(on=self.beyond_on(), none="None yet.",
                                               apps=[dict(key=key, name=app_name(key)) for key in CUSTOM])))
        # The line of a file type pack that draws no listed file type: the page then offers Apply file icons for it too.
        summary = self.packs.file_summary(file_pack)
        if summary:
            state["fileSummary"] = summary
        # A pack can have icons for nothing but apps that are not added. What it has stands in the empty preview's place
        # then, and Apply icons is there while it can offer to add some of them.
        if pack.id != DEFAULT_ID and not pack.icons and pack.beyond:
            here = self.others_here(pack.others())
            note = self.others_text(pack, False, here) or left_out_text(self.others_lost(pack, False) if pack.personal else {})
            state.update(previewNote=note, applyOffers=bool(self.offered(here)))
        # The offer a new installation makes once, under the tabs, and then how the downloads it started go, until the
        # user closes the outcome. The page shows both as on the Mac.
        offer = self.download_offer()
        if offer:
            state["downloadOffer"] = offer
        line = self.download_progress or self.download_summary
        if line:
            state["downloads"] = dict(line=line, done=self.download_progress is None)
        self.popup.js("update", state)

    def give_launcher_icons(self, shown, artwork):
        """ArtCraft Launcher gets the icons of its apps a moment after the last change here (launcher_icons): what their tiles show, by app.
        One that isn't on this computer has the applied pack's there, as it gets it here once it is installed. What a tile shows before its
        menu entry has it, the Launcher gets with the others once the last icon change is done."""
        def due():
            self.giving_icons = 0
            here = {entry.craft for entry in self.catalog.entries.values() if not entry.dev}
            restored = " ".join(self.catalog.prefs.get("restored") or []).lower()
            wanted = {}
            for craft in CRAFT:
                app = launcher_icons.app_id(app_name(craft))
                art = None if craft in CUSTOM else shown.get(craft) or (artwork(craft) if craft not in here and app not in restored else None)
                if art:
                    wanted[app] = art
            try:
                self.worker.submit(launcher_icons.give, self.icons, wanted)
            except RuntimeError:
                # The app is quitting.
                pass
            return False
        if self.giving_icons:
            GLib.source_remove(self.giving_icons)
        self.giving_icons = 0 if self.queue else GLib.timeout_add(2000, due)

    @property
    def status(self):
        """The latest news on the status line, without the downloads (shown_status)."""
        return self._status

    @status.setter
    def status(self, text):
        # The page tells by the count when what was begun on the Launcher has come to something: the same words can be news twice.
        self._status, self.status_count = text, self.status_count + 1

    def shown_status(self):
        """The status line as shown: the latest news, then the progress or the outcome of the offer's downloads."""
        return " ".join(part for part in (self.status, self.download_progress or self.download_summary or "") if part)

    def packs_in_use(self, changed):
        """The pack that was last applied to the apps and to the files, by its ID: the default's while the original icons are in
        use, and None where nobody knows, as after the settings were lost. changed: whether BetterIcon has changed icons there."""
        p = self.catalog.prefs
        apps, files = p.get("appliedPack") or DEFAULT_ID, p.get("fileApplied") if changed["files"] else DEFAULT_ID
        return dict(apps=None if apps == DEFAULT_ID and changed["apps"] else apps, files=files)

    def removed_packs(self):
        """How many published packs the user took off the lists that Show again brings back."""
        return sum(1 for key in self.catalog.prefs["hidden"] if key in self.packs.all and self.shows(self.packs.all[key]))

    def offered_packs(self, apps=True, files=True):
        """The published packs, shown in the lists, that are not on this computer yet: those with app icons, those with
        file type artwork, or both. An expanded pack is downloaded when it is chosen: it repeats its style's own pack, at
        several times the size."""
        hidden = self.catalog.prefs.get("hidden") or []
        return [pack for pack in sorted(self.packs.all.values(), key=lambda pack: pack.order)
                if not pack.personal and not pack.expanded and pack.id != DEFAULT_ID and pack.id not in hidden
                and pack.status in ("Download", "Update available") and ((apps and pack.can_apps) or (files and pack.can_files))]

    def download_offer(self):
        """The offer a new installation makes once in the window: all app icon packs and all file type icon packs not on
        this computer yet, each group with its count and download size, or None. With nothing to download it is spent."""
        if self.catalog.prefs.get("offerPacks") is not True or self.downloading or self.download_summary is not None:
            return None
        missing = self.offered_packs()
        if not missing:
            self.catalog.update(offerPacks=False)
            return None

        def group(packs):
            sizes = [self.packs.sizes[pack.id] for pack in packs if pack.id in self.packs.sizes]
            return dict(count=len(packs), bytes=sum(sizes), known=len(sizes) == len(packs))
        return dict(apps=group([p for p in missing if p.can_apps]), files=group([p for p in missing if p.can_files]),
                    both=group(missing))

    def download_packs(self, apps, files):
        """Download the packs chosen in the offer one after another, while the window stays usable. The chosen packs are
        saved until each is done, so a quit midway leaves the rest for the next start."""
        if self.catalog.prefs.get("offerPacks") is not True or self.downloading:
            return
        wanted = [pack.id for pack in self.offered_packs(bool(apps), bool(files))]
        self.catalog.update(offerPacks=False, pendingPacks=wanted)
        if not wanted:
            self.render()
            return
        self.run_downloads(wanted)

    def resume_downloads(self):
        """Downloads chosen in the offer that a quit interrupted go on at the next start, after the chosen packs an
        upgrade downloads again, as on the Mac."""
        pending = self.catalog.prefs.get("pendingPacks")
        if self.downloading or not isinstance(pending, list) or not pending:
            return False
        if self.catalog_busy:
            GLib.timeout_add_seconds(1, self.resume_downloads)
            return False
        still = [key for key in pending if isinstance(key, str) and key in self.packs.all
                 and self.packs.all[key].status in ("Download", "Update available")]
        if not still:
            self.catalog.update(pendingPacks=[])
            return False
        self.run_downloads(still)
        return False

    def show_downloads(self):
        """Show the downloads' progress: the status line beside the latest news, and the place of the offer."""
        if self.popup.ready:
            self.render()

    def run_downloads(self, keys):
        """Download these packs through the helper's acquire, one at a time on a thread of their own, as on the Mac, so
        looking for packs, choosing one, importing, saving and Apply start at once while a pack downloads. A pack
        the user chose meanwhile is not fetched again (see Packs.acquire). A pack that fails is skipped and downloads
        when it is chosen later. When GitHub cannot be reached at all, the downloads end at once with one plain
        sentence. The thread does not hold up a quit: the packs not downloaded yet stay saved for the next start."""
        self.downloading, self.download_summary = True, None
        total = len(keys)
        titles = {key: self.packs.all[key].model()["title"] if key in self.packs.all else key for key in keys}
        self.download_progress = f"Downloading {plural(total, 'icon pack')}…"
        self.show_downloads()
        tally = dict(done=0, failed=[], unreachable=False, at=0, unsaved=None)

        def finished(key):
            # A full disk or a folder BetterIcon may not write stops nothing: the downloads go on, and the outcome
            # says the preferences could not be saved.
            try:
                pending = [k for k in self.catalog.prefs.get("pendingPacks") or [] if k != key]
                self.catalog.update(pendingPacks=pending)
            except OSError as exc:
                log("BetterIcon: the packs left to download could not be saved:", reason(exc))
                tally["unsaved"] = tally["unsaved"] or reason(exc)

        def start():
            while not tally["unreachable"] and tally["at"] < total:
                key = keys[tally["at"]]
                pack = self.packs.all.get(key)
                if pack is None or pack.status != "Downloaded":
                    break
                # Downloaded meanwhile, as when the user chose it: there is nothing to fetch again.
                tally["done"] += 1
                finished(key)
                tally["at"] += 1
            if tally["unreachable"] or tally["at"] >= total:
                end()
                return False
            key = keys[tally["at"]]
            self.download_progress = f"Downloading icon pack {tally['at'] + 1} of {total}: {titles[key]}…"
            self.show_downloads()

            def work():
                try:
                    rows = self.packs.acquire(key)
                    self.packs.verify([row for row in rows if row["ID"] == key])
                    outcome = (rows, None)
                except Exception as exc:  # noqa: BLE001 - every failure is named in the outcome
                    outcome = (None, exc)
                GLib.idle_add(landed, key, outcome)
            Thread(target=work, name="BetterIcon pack downloads", daemon=True).start()
            return False

        def landed(key, outcome):
            rows, exc = outcome
            try:
                if exc is not None:
                    cause, unreachable = download_failure(exc)
                    log(f"BetterIcon: {titles[key]} could not be downloaded:", reason(exc))
                    if unreachable:
                        tally["unreachable"] = True
                    else:
                        tally["failed"].append((titles[key], cause))
                        finished(key)
                else:
                    tally["done"] += 1
                    self.use_downloads(rows, [key])
                    finished(key)
            finally:
                tally["at"] += 1
                start()
            return False

        def end():
            self.downloading, self.download_progress = False, None
            self.download_summary = download_summary(tally["done"], total, tally["failed"], tally["unreachable"])
            try:
                # Also after GitHub could not be reached: each pack still downloads when it is chosen.
                self.catalog.update(pendingPacks=[])
            except OSError as exc:
                log("BetterIcon: the packs left to download could not be saved:", reason(exc))
                tally["unsaved"] = tally["unsaved"] or reason(exc)
            if tally["unsaved"]:
                self.download_summary += f" BetterIcon couldn’t save its preferences: {tally['unsaved']}."
            log("BetterIcon:", self.download_summary)
            self.show_downloads()
        start()

    def tray_click(self, icon):
        ok, _, rect, orientation = icon.get_geometry()
        self.popup.open("tray", rect if ok else None, orientation)

    def menu(self, icon, button, timestamp):
        self.before_show()
        menu = self.tray_menu = Gtk.Menu()
        # What the menu held beyond these is on the Settings page, which the window shows.
        choices = [("Open BetterIcon", lambda: self.popup.open()), ("Manage Icons…", lambda: self.popup.open("manage")),
                   ("Settings…", self.popup.open_settings), None, ("Exit BetterIcon", self.safe_quit)]
        # What each item does, shown when the pointer rests on it.
        tips = {
            "Open BetterIcon": "Open the BetterIcon window.",
            "Manage Icons…": "Open the Manage Icons tab.",
            "Settings…": "Settings: the Launcher shortcut, updates, looking for new apps and packs, and more.",
            "Exit BetterIcon": "Close BetterIcon. Applied icons stay, but they are not put back after app updates until "
                               "BetterIcon runs again.",
        }
        for choice in choices:
            if choice is None:
                menu.append(Gtk.SeparatorMenuItem())
                continue
            title, callback = choice
            item = Gtk.MenuItem.new_with_label(title)
            item.set_tooltip_text(tips.get(title))
            item.connect("activate", lambda _, action=callback: action())
            menu.append(item)
        menu.show_all()
        menu.popup(None, None, Gtk.StatusIcon.position_menu, icon, button, timestamp)

    def check_pack_updates(self):
        # GTK looks at theme folders again only when it looks an icon up. This makes an icon theme package update
        # reach the 'changed' signal, and with it the file icon check, every 30 minutes.
        Gtk.IconTheme.get_default().rescan_if_needed()
        self.backstop()
        self.look_for_packs()
        return GLib.SOURCE_CONTINUE

    def look_for_packs(self):
        """Ask GitHub, beside the window, for the pack list as it is now. New and updated packs are shown by themselves as soon as
        nothing is open, without a word, and so are further apps and file types of main's lists, which come with it. The chosen packs
        stay chosen, and nothing is downloaded."""
        if self.pack_check_active:
            return
        self.pack_check_active = True

        def done(apps, packs, updated, failure):
            self.pack_check_active = False
            if failure is not None:
                log("BetterIcon pack update check:", failure)
        self.read(done, "refresh")

    def when_quiet(self, then, downloading=False):
        """Call then once the user is in the middle of nothing: no work is under way, no icon change waits, and no dialog, menu, pack
        list or editor is open, neither one of GTK's nor one of the page's own. downloading: also while the offer's packs still come."""
        pop = self.popup

        def busy():
            return (self.catalog_busy or self.reviewing or bool(self.queue) or self.downloading and not downloading or
                    pop.modal or pop.native or self.tray_menu is not None and self.tray_menu.get_visible())

        def look():
            if pop.ready and pop.win.get_visible() and not busy():
                pop.at_rest(answered)
            else:
                answered(True)
            return GLib.SOURCE_REMOVE

        def answered(rests):
            if rests and not busy():
                then()
            else:
                GLib.timeout_add(QUIET, look)
        look()

    # ---- What goes on beside the window. A thread looks through the apps and the packs, another puts chosen icons on their apps, and the
    # window goes on meanwhile. The apps and file types (catalog.py), the packs, the entries and prefs belong to the main thread, which takes
    # in what the others have done. It puts new packs, entries and prefs in the place of the old, so whoever has these keeps them as they were.
    # The tables of apps and file types it changes in place, though never while icons are on their way, and what was looked for by a table
    # that is another now is looked for again. ----
    def work_words(self):
        """What goes on beside the window, or ''. An icon change is named before a look for apps and packs."""
        return self.queue.words() or next(filter(None, reversed(self.looks)), "")

    def look_through(self, folders, how, known, new):
        """What read looks for, on its thread. known: the pack list the window has."""
        found = Found()
        if how != "refresh":
            found.entries = discover(self.catalog.apps_dir, folders)
            if new:
                try:
                    with locked(self.icons.file):
                        self.icons.acknowledge([key for key, entry in found.entries.items() if entry.craft in new])
                except OSError as exc:
                    log("BetterIcon: the entries of the added apps could not be noted:", reason(exc))
            found.added = settled(self.catalog.apps_dir, folders)
        if how:
            try:
                rows = self.packs.run(how)
            except (OSError, ValueError) as exc:
                if how == "list":
                    log("BetterIcon pack list:", exc)
                else:
                    found.failure = exc
            else:
                # For other apps the packs have other art, also where the list is the same.
                if how == "list" or rows != known:
                    found.rows, found.packs = rows, {row["ID"]: self.packs.build(row) for row in rows}
        return found

    def read(self, then=None, how="", words="", new=(), at_once=False):
        """Look for the installed apps, or with "refresh" for what GitHub has of packs, or with "list" for the apps and the packs as the
        helper lists them for these. A thread does it while the window goes on, and words say so where the user asked for it. The window
        takes in what was found once nothing is open, and it is looked for again where something of it has changed by then. then(apps,
        packs, updated, failure) follows: how many tiles came that were not there as often, how many packs came or got an update, and why
        the packs could not be looked for. new: the apps the user has just added. Their entries were here all along: they are noted as
        seen, so no check takes them for newly installed and gives them the applied pack by itself. at_once: an operation goes on with it,
        and the window waits."""
        self.looks.append(words)
        if at_once:
            self.window_waits(words)
        elif words:
            self.render()
        trouble = None

        def begin(how):
            # Each of them is another object once it has changed.
            known, folders = (self.catalog.entries, self.packs.rows, added_apps()), list(self.catalog.prefs["folders"])

            def work():
                try:
                    found = self.look_through(folders, how, known[1], new)
                except Exception as exc:  # noqa: BLE001 - whatever it is, a look has an end
                    log("BetterIcon:", traceback.format_exc())
                    found = Found(failure=exc)
                GLib.idle_add(arrived, found)

            def arrived(found):
                if at_once:
                    take(found)
                else:
                    self.when_quiet(partial(take, found), bool(words))
                return False

            def take(found):
                nonlocal trouble
                trouble = trouble or found.failure
                entries, rows, apps = known
                old = (found.entries is not None and entries is not self.catalog.entries or
                       found.rows is not None and rows is not self.packs.rows or apps is not added_apps())
                # ArtCraft may have added an app or a file type. The helper lists the packs' art for it once it is told.
                lists = self.use_lists()
                renamed = not (old or lists) and self.settle_added(found.added)
                if old or lists or renamed:
                    begin("list" if how or lists or renamed else "")
                else:
                    self.take_in(found, then, words, at_once, trouble)
            # A request can still be waiting for GitHub when BetterIcon quits.
            Thread(target=work, name="BetterIcon look", daemon=True).start()
        begin(how)

    def take_in(self, found, then, words, at_once, trouble):
        """The end of read, on the main thread: the window has what was found."""
        def names():
            return Counter(tile.plain.casefold() for tile in self.tiles)
        before, packs, updated = names(), 0, 0
        try:
            if found.entries is not None:
                self.catalog.entries = found.entries
                self.read_dev_builds()
            if found.rows is not None:
                packs, updated = self.take_list(found.rows, found.packs)
            if found.entries is not None or found.rows is not None:
                # The tiles tell how many apps have come.
                self.render()
        except Exception as exc:  # noqa: BLE001 - whatever it is, a look has an end
            log("BetterIcon:", traceback.format_exc())
            trouble = trouble or exc
        if at_once:
            self.looks.remove(words)
            self.window_goes_on()
        if then:
            self.follow(then, sum((names() - before).values()), packs, updated, trouble)
        if not at_once:
            # Last, so the words of a look that follows this one take their place.
            self.looks.remove(words)
            if words:
                self.render()

    def listed(self, key):
        """Whether a pack is in the lists: neither those the user took off them are, nor the expanded ones while icons beyond
        ArtCraft are off."""
        return key in self.packs.all and key not in self.catalog.prefs["hidden"] and self.shows(self.packs.all[key])

    def take_list(self, rows, built=None):
        """Use another pack list, with the packs a thread has made of it (built). The chosen packs stay chosen, under the IDs they have
        now. Returns what note_packs does."""
        self.packs.use_catalog(rows, built)
        self.migrate_pack_selections()
        return self.note_packs()

    def use_downloads(self, rows, keys):
        """Take these packs, which were downloaded just now, from the list that the helper gave then. Only these: others may have
        come meanwhile."""
        self.packs.use_rows(rows, keys)
        self.note_packs(keys)
        self.prune_packs(keys)

    def note_packs(self, downloaded=()):
        """A pack that has come to the lists, or got an update, counts as new until the user opens a list that has it (packs_seen).
        Of the first list there is nothing does. All published packs that were ever there are saved, {ID: whether it has an
        update}, as a new version of BetterIcon brings a list of its own, which can be older than the last one. An update stays
        noted until its pack is downloaded. Returns how many packs are new, and how many got an update."""
        saved = self.catalog.prefs.get("knownPacks")
        saved = saved if isinstance(saved, dict) else {}
        known = {self.packs.previous_ids.get(key, key): bool(due) and key not in downloaded for key, due in saved.items()}
        now = {pack.id: pack.status == "Update available" for pack in self.packs.all.values()
               if not pack.personal and pack.id != DEFAULT_ID}
        new = [key for key in now if known and key not in known and self.listed(key)]
        updated = [key for key, due in now.items() if due and known.get(key) is False and self.listed(key)]
        noted = {**known, **{key: due or known.get(key, False) for key, due in now.items()}}
        changes = dict(knownPacks=noted) if noted != saved else {}
        if new or updated:
            changes["freshPacks"] = list(dict.fromkeys(self.saved_names("freshPacks") + new + updated))
        if changes:
            self.keep(**changes)
        return len(new), len(updated)

    def packs_seen(self, group):
        """The user opened a pack list: what is new in it has been seen."""
        def lists(pack):
            return pack.can_files if group == "files" else pack.can_apps
        fresh = self.saved_names("freshPacks")
        left = [key for key in fresh if not self.listed(key) or not lists(self.packs.all[key])]
        if left != fresh:
            self.keep(freshPacks=left)
            self.render()

    def backstop(self):
        """After half an hour without a check, one runs anyway, for changes no folder watch reports, such as an entry in
        a subfolder of an applications folder, on the Desktop or in a folder added in Settings. Its timer looks
        every minute, so the check follows half an hour after the last one began, whenever in the pack check's cycle
        that was, and not sooner."""
        if not self.reconcile_timer and time.monotonic() - self.last_check >= PACK_CHECK_INTERVAL:
            self.reconcile_files("the periodic check")
        return GLib.SOURCE_CONTINUE

    def look_again(self):
        """Look now, on the Settings page: the installed apps, then what GitHub has of packs, beside the window, and in one sentence on
        the status line what came of both."""
        if self.looking:
            return
        self.looking, told = True, self.status_count

        def apps_here(apps, *_):
            self.read(partial(packs_here, apps), "refresh", LOOKING_PACKS)

        def packs_here(apps, more, packs, updated, failure):
            self.looking, wrong = False, ""
            # As at a start, also where the list is the same.
            self.migrate_pack_selections()
            if failure is None:
                # GitHub can be reached, so try again for a chosen pack that is not here yet.
                GLib.idle_add(self.restore_chosen_packs)
            else:
                wrong = network_failure("Couldn’t look for icon packs", failure, "choose Look now")
            found = " ".join(filter(None, (found_text(apps + more, packs, updated), wrong))) or "No new apps or packs."
            # What something else came to meanwhile, as an icon that was chosen, stays in front of it.
            self.status = found if self.status_count == told else f"{self.status} {found}".strip()
        self.read(apps_here, words=LOOKING_APPS)

    def restore_chosen_packs(self):
        """Download the chosen packs again when they are not on the computer.

        A build that carried every pack kept them inside the app. After an upgrade the choices are
        still saved, so they are fetched once and the app opens as it was left. A failure is not
        shown as an error: the choices stay saved, and the next start or Look now tries again.
        """
        prefs, wanted = self.catalog.prefs, []
        for key, files in ((prefs.get("selected"), False), (prefs.get("fileSelected"), True)):
            pack = self.packs.all.get(key)
            if (pack and pack.status == "Download" and key not in wanted and self.shows(pack)
                    and (pack.can_files if files else pack.can_apps and key != OPENING_PACK)):
                wanted.append(key)
        if not wanted or self.catalog_busy:
            return False
        self.window_waits("Downloading " + self.packs.all[wanted[0]].model()["title"] + "…", True)

        def work():
            rows, failed = None, False
            for key in wanted:
                try:
                    rows = self.packs.acquire(key)
                except (OSError, ValueError):
                    failed = True
            # Their WebP files are decoded in full here, so the list taken on the main thread knows which can be used.
            self.packs.verify([row for row in rows or () if row["ID"] in wanted])
            return rows, failed

        def complete(future):
            try:
                rows, failed = future.result()
                if rows is not None:
                    self.use_downloads(rows, wanted)
                if failed:
                    self.status = self.after_unread("Couldn’t download your chosen icon pack. "
                                                    "BetterIcon will try again the next time it starts.")
            except Exception as exc:
                log("BetterIcon chosen pack download:", exc)
            finally:
                self.window_goes_on()
            return False
        self.worker.submit(work).add_done_callback(lambda future: GLib.idle_add(complete, future))
        return False

    def prune_packs(self, keys):
        """After the list a download returned is in use (use_rows): have the earlier downloads of those packs removed.
        It is queued on the worker once no review or other dialog is open and no icon change waits, in turn with Apply and
        the other work that reads pack files, so work that started with the earlier list has finished by then. A failure
        changes nothing for the user; it is logged."""
        if self.reviewing or self.queue or self.popup.native:
            # A review or another dialog is open, and what the user confirms there names the files of the earlier
            # download, or they are being copied into a pack with an icon that was chosen. Asked again once that is over:
            # an Apply is then done (app icons) or already on the worker ahead of this (file icons).
            GLib.timeout_add(RECONCILE_DELAY, self.prune_packs, list(keys))
            return False

        def work():
            for key, cause in self.packs.prune(keys).items():
                log(f"BetterIcon: an earlier download of {key} could not be removed:", cause)
            self.popup.copies.tidy()
        try:
            self.worker.submit(work)
        except RuntimeError:
            # BetterIcon is quitting. The earlier download goes at the pack's next update or the next start.
            pass
        return False

    def sweep_packs(self):
        """Once per start, some time after it: have the helper remove the downloads that updates left behind before
        BetterIcon removed them itself (Packs.sweep). It runs on the worker, in turn with Apply and the other work that
        reads pack files, and never while a pack downloads, a review is open or other pack work is under way: the timer
        then asks again. A failure is logged and changes nothing for the user. The Launcher may show artwork recorded
        at an Apply that was in such a download; it is then drawn again with the applied pack's own artwork."""
        if self.swept:
            self.sweep_timer = None
            return GLib.SOURCE_REMOVE
        if self.catalog_busy or self.downloading or self.reviewing or self.queue or self.popup.native:
            return GLib.SOURCE_CONTINUE
        self.sweep_timer = None
        recorded = [Path(saved) for saved in (self.catalog.prefs.get("appliedArt") or {}).values() if saved]
        recorded = [path for path in recorded if path.is_file()]

        def complete(future):
            try:
                done = future.result()
            except Exception as exc:  # noqa: BLE001 - the removal is a courtesy: nothing depends on it
                log("BetterIcon: downloads left by earlier updates could not be removed:", reason(exc))
                done = True
            if done:
                self.swept = True
                if self.popup.ready and any(not path.is_file() for path in recorded):
                    self.render()
                self.clean_artwork()
            elif self.sweep_timer is None:
                # A pack was being downloaded after all. Ask again later.
                self.sweep_timer = GLib.timeout_add_seconds(SWEEP_DELAY, self.sweep_packs)
            return False
        try:
            self.worker.submit(self.packs.sweep).add_done_callback(lambda future: GLib.idle_add(complete, future))
        except RuntimeError:
            # BetterIcon is quitting. The next start asks again.
            pass
        return GLib.SOURCE_REMOVE

    def clean_artwork(self):
        """Have the artwork deleted that BetterIcon took out of use itself and that nothing uses any more, after a personal
        pack was removed or edited and once some time after a start. Besides the packs, the artwork recorded at the last
        Apply, the applied icons and their records, and the pack in the editor can refer to an image. When any of that
        can't be read, nothing is deleted. It runs on the worker, in turn with file icon work, and Packs.clean keeps
        saves apart from it. A failure is logged and changes nothing for the user."""
        def used():
            return [*self.icons.named(self.catalog.prefs.get("folders") or []), self.projects.named(), json.dumps(self.catalog.prefs),
                    *map(str, list(self.files.values()))]

        def work():
            try:
                if self.catalog.lost():
                    raise ValueError("what the settings that couldn't be read name is not known")
                gone = self.packs.clean(used)
            except Exception as exc:  # noqa: BLE001 - the removal is a courtesy: nothing depends on it
                log("BetterIcon: artwork no pack uses any more is kept:", reason(exc))
            else:
                if gone:
                    log(f"BetterIcon: deleted {plural(gone, 'image')} no pack uses any more.")
            self.popup.copies.tidy()
        try:
            self.worker.submit(work)
        except RuntimeError:
            # BetterIcon is quitting. The next start asks again.
            pass

    def verify_chosen_packs(self):
        """Read the files of the chosen and applied packs that are on this computer in full, on the worker, as a selection
        does, then make these packs again on the main thread, so an item whose file is damaged behind a valid header gives
        way to its next one, or is left out, before anything is applied."""
        p = self.catalog.prefs
        keys = {p.get(name) for name in ("selected", "fileSelected", "appliedPack", "fileApplied")}
        rows = [row for row in self.packs.rows if row["ID"] in keys and row["Status"] != "Download"]
        personal = [pack for key, pack in self.packs.all.items() if pack.personal and key in keys]
        if not personal and not any(True for row in rows for _ in row_files(row)):
            return

        def look():
            self.packs.verify(rows)
            for pack in personal:
                try:
                    self.packs.checked(pack)
                except ValueError:
                    # Its record was damaged or removed since. The list taken next leaves the pack out.
                    continue

        def done(future):
            if not future.cancelled() and future.exception() is None:
                for row in self.packs.rows:
                    if row["ID"] in keys:
                        self.packs.use_pack(self.packs.build(row))
                if personal:
                    self.packs.reload()
                self.keep_in_view(self.chosen_left_out())
                if self.popup.ready:
                    self.render()
            return False
        try:
            self.worker.submit(look).add_done_callback(lambda f: GLib.idle_add(done, f))
        except RuntimeError:
            pass

    def chosen_left_out(self):
        """What the chosen packs have lost, found at a start, with what repairs it. Choosing a pack in a list tells the same."""
        chosen = {}
        for pack, group in ((self.pack, "apps"), (self.file_pack, "files")):
            items = {name: cause for name, cause in pack.left_out[group].items() if cause in (LOST, *REPAIRABLE)}
            if items:
                chosen.setdefault(pack.id, (pack, {}))[1].update(items)
        return " ".join(f"{pack.model()['title']}: {left_out_text(items)}" + ("" if pack.personal else " Choose the pack again to repair it.")
                        for pack, items in chosen.values())

    def migrate_pack_selections(self):
        changes = {}
        for key in ("selected", "fileSelected", "appliedPack", "fileApplied"):
            current = self.packs.previous_ids.get(self.catalog.prefs.get(key))
            if current:
                changes[key] = current
        # An app icon pack saved as the file choice by an earlier version gives way to the original file icons.
        chosen = self.packs.all.get(changes.get("fileSelected", self.catalog.prefs.get("fileSelected")))
        if chosen and not chosen.can_files:
            changes["fileSelected"] = DEFAULT_ID
        if changes:
            self.keep(**changes)

    def working(self):
        """Whether something is under way that the status line tells the end of, or has just ended."""
        return self.catalog_busy or time.monotonic() - self.work_ended < JUST_ENDED

    def window_waits(self, message, light=False):
        """The window waits for some work, and says which. light: the work changes no icons, no pack and no setting before it is
        done, so the Launcher stays alive meanwhile (action)."""
        self.catalog_busy, self.light = True, light
        self.popup.js("busy", message, light)

    def window_goes_on(self):
        self.catalog_busy, self.work_ended = False, time.monotonic()
        self.popup.js("busy", "")
        self.render()

    def catalog_operation(self, message, work, done, field=None, light=False):
        """Run work on the worker while the window waits with message, then done(result) on the main thread, which can return what
        follows once the window goes on. An error shows in field, the status line by default."""
        if self.catalog_busy:
            return
        self.window_waits(message, light)
        def complete(future):
            further = None
            try:
                further = done(future.result())
            except Exception as exc:
                self.error(exc, field)
            finally:
                self.window_goes_on()
            if further:
                self.follow(further)
            return False
        self.worker.submit(work).add_done_callback(lambda future: GLib.idle_add(complete, future))

    def after_icons(self, then):
        """Whatever else changes icons, packs or the added apps comes after the icon changes that wait, and asks here before it has read
        anything of them. While there are any the window waits, and then() follows once they are done. Returns whether that is so."""
        if not self.queue:
            return False
        self.after = then
        self.window_waits(FINISHING)
        return True

    def select_pack(self, key, group):
        pack = self.packs.all.get(key)
        if not pack or not (pack.can_files if group == "files" else pack.can_apps):
            return
        download, title = pack.status in ("Download", "Update available"), pack.model()["title"]
        before = self.status_count
        def work():
            # The offer's downloads run beside this. A pack one of them brought since the click is not fetched again,
            # and one being fetched now is waited for (Packs.acquire).
            current = next((row for row in self.packs.rows if row["ID"] == key), None)
            fetch = download and not (current is not None and current.get("Status") == "Downloaded")
            try:
                rows = self.packs.acquire(key) if fetch else None
            except (OSError, ValueError) as exc:
                raise ValueError(network_failure(f"Couldn’t download {title}", exc, "choose the pack")) from exc
            if rows is not None:
                GLib.idle_add(self.popup.js, "busy", "Loading " + title + "…", True)
            row = next((row for row in (rows if rows is not None else self.packs.rows) if row["ID"] == key), None)
            rebuilt, remedy = None, ""
            if row is not None:
                # Each file is decoded in full here, off the main thread, so the choice of each item's file, made
                # again below and in done, gives way to the next file where one fails. Nothing is converted or
                # written yet: Apply icons makes the PNG copies of the icons it applies, on the worker.
                self.packs.verify([row])
                if rows is None and self.packs.incomplete(row):
                    # Downloaded artwork was damaged since: the damaged files are fetched again and the others stay.
                    GLib.idle_add(self.popup.js, "busy", "Repairing " + title + "…", True)
                    try:
                        rows = self.packs.acquire(key)
                    except (OSError, ValueError) as exc:
                        cause, unreachable = download_failure(exc)
                        log(f"BetterIcon: the damaged artwork of {title} could not be downloaded again:", reason(exc))
                        remedy = ("Choose the pack again while you are online to repair it." if unreachable else
                                  f"BetterIcon couldn’t download it again: {cause}.")
                    else:
                        row = next((row for row in rows if row["ID"] == key), row)
                        self.packs.verify([row])
                chosen = rebuilt = self.packs.build(row)
            elif pack.personal:
                chosen = rebuilt = self.packs.checked(pack)
            else:
                chosen = pack
            files = self.packs.file_art(chosen) if group == "files" else chosen.icons
            for file in files.values():
                if not Path(file).is_file():
                    raise ValueError("Pack artwork could not be loaded.")
            return rows, rebuilt, remedy
        def done(result):
            rows, rebuilt, remedy = result
            if rows is not None:
                self.use_downloads(rows, [key])
            elif pack.personal:
                # An icon chosen on the Launcher can have been saved in it meanwhile.
                self.packs.reload()
            elif rebuilt is not None:
                # verify judged only this pack's files, so only this pack is built again, as the worker built it.
                self.packs.use_pack(rebuilt)
            chosen = self.packs.all.get(key, pack)
            self.catalog.update(**{"fileSelected" if group == "files" else "selected": key})
            # The items none of whose files can be used, with the cause of the first and what repairs it.
            note = left_out_text(chosen.left_out.get(group, {}))
            # What the line said before the click goes. What came meanwhile, as of an app that couldn’t be opened, stays.
            said = "" if self.status_count == before else self.status
            self.status = " ".join(filter(None, (said, note, note and remedy)))
        self.catalog_operation(("Downloading " if download else "Loading ") + title + "…", work, done, light=True)

    def load_preview(self, key, display, file_list=False):
        if key not in self.packs.all or not self.packs.all[key].model()["hasFilePreview" if file_list else "hasPreview"]:
            return
        if self.hover_job:
            self.hover_job.cancel()
        def ready(future):
            if not future.cancelled():
                try:
                    path = future.result()
                    if path:
                        display(Path(path))
                except (OSError, ValueError, GLib.Error):
                    pass
            return False
        self.hover_job = self.hover_worker.submit(self.packs.preview, self.packs.all[key], file_list)
        self.hover_job.add_done_callback(lambda f: GLib.idle_add(ready, f))

    def select_personal(self, key, group="apps"):
        """A saved pack becomes the choice in the list it was made from, when it has artwork for that list."""
        pack = self.packs.all[key]
        if pack.can_files if group == "files" else not pack.can_apps:
            self.catalog.update(fileSelected=key)
        else:
            self.catalog.update(selected=key)

    def take_import(self, key):
        """An imported pack becomes the choice in the app list when it has icons for apps that are BetterIcon's here, and else
        in the file type list when it has artwork for their files. One that has neither, only art for apps that are not
        added, leaves both choices as they are, and the status says what it has and what to do. A pack that is here already,
        with the same name, author and artwork, stays the only one, and is chosen in the same way. Returns the status."""
        pack, before = self.packs.all[key], ""
        twins = self.packs.twins(pack)
        if twins:
            self.packs.remove(pack)
            chosen = self.catalog.prefs.get("selected"), self.catalog.prefs.get("fileSelected")
            pack = self.packs.all[next((twin for twin in twins if twin.id in chosen), twins[0]).id]
            before = BT.IMPORTED_BEFORE.format(pack.name)
        if pack.icons:
            self.catalog.update(selected=pack.id)
        elif pack.documents or pack.unlisted:
            self.catalog.update(fileSelected=pack.id)
        else:
            return " ".join(filter(None, (before, self.others_text(pack, None, subject=BT.IT_HAS if before else
                                                                   BT.SAVED.format(pack.name), most=3))))
        return before or "Icon pack imported."

    def review_files(self, restore, attempt=0, added=None):
        """Apply file icons, or Restore them with restore, through the window that says what changes. Apply writes only the
        file types it listed: when another program changes a default app, or an update changes a type's globs, while the
        window is open, Apply writes nothing and it is shown again, with what would change now, up to three times. With
        icons beyond ArtCraft on, Apply first offers the apps on this computer whose files the pack has art for and that
        are not added yet. added: what the status line says of those once the window is cancelled, or where there is none."""
        if not restore and added is None:
            self.offer_added(self.file_pack, True, lambda added: self.review_files(False, 0, added))
            return
        pack = self.file_pack
        restore = restore or pack.id == DEFAULT_ID
        ready, skipped = {}, []
        if restore:
            # Also offered while a registration of BetterIcon's own is there but its record is gone.
            changes = self.projects.restorable()
        else:
            ready, skipped = self.projects.targets(pack.documents, pack.app_files, unlisted=pack.unlisted, lost=pack.lost)
            # The types outside the list, which have longer names, come last.
            changes = [label for _, label in sorted({(bool(row.get("unlisted")), row["label"]) for row in ready.values()})]
        if not changes:
            # A pack that draws nothing here says why, when that is for want of an app.
            wanting = "" if restore or pack.documents or pack.app_files or pack.unlisted else self.others_text(pack, True, most=3)
            left = left_out_text(pack.left_out["files"])
            self.status = RT.ORIGINAL_FILES if restore else " ".join(filter(None, (
                added and BT.OFFERED.format(added), wanting or RT.NOTHING, left or (not wanting and RT.NO_FILES))))
            self.render()
            return
        # Where all of them have the pack's icons already there is nothing to ask. Apply then only mends what is missing.
        held = not restore and self.projects.holds(ready)
        if not held:
            # previewed() reads GSettings, so it runs here on the main thread.
            text = files_text(changes, None if restore else pack, True) + previews_note(self.projects.previewed(ready))
            rows = review_list([("", changes), ("your apps don’t open them", skipped), (NO_ARTWORK, [] if restore else list(pack.left_out["files"]))])
            if not self.confirm(RT.RESTORE_FILES if restore else RT.APPLY.format(pack.short), rows, "Restore" if restore else "Apply", text):
                self.cancelled(added)
                return
        # Planning, image work, the MIME database and the icon caches take a second or more, so they run on the worker.
        themes = self.current_themes()
        if restore:
            work = partial(self.projects.restore, themes)
        else:
            # The apps installed now are recorded, so a later check can tell the file types an app installed since
            # brings.
            self.catalog.discover()
            apply = partial(self.projects.apply, dict(pack.documents), dict(pack.app_files), themes, self.installed_apps(),
                            dict(pack.unlisted), reviewed=list(changes), lost=pack.lost)

            def work():
                try:
                    return apply()
                except ReviewChanged:
                    return None

        def done(result):
            if result is None:
                # The file types changed while the review was open. Nothing was written; the new review shows them.
                if attempt < 2:
                    GLib.idle_add(self.review_files, restore, attempt + 1, added)
                else:
                    self.status = REVIEWED
                return
            # Which pack the file icons came from, so a later check can give such file types that pack's icons.
            self.catalog.update(fileApplied=None if restore else pack.id)
            self.finish_files(result, None if restore else pack, changes, added if held else "")
        self.catalog_operation("Restoring file icons…" if restore else "Applying file icons…", work, done)

    def finish_files(self, result, pack, changes, added=""):
        """The status after Apply, or after Restore where pack is None, with what GTK 3 draws now under the icon themes in use. added: the
        apps that were added just before, where nothing was asked."""
        # (sentence, whether a later check can find it solved)
        parts, kept = [((BT.OFFERED.format(added) + " " if added else "") + files_text(changes, pack), False)], {}
        if pack is not None:
            if pack.left_out["files"]:
                parts.append((" " + left_out_text(pack.left_out["files"]), False))
            # When a check on the worker changed the files again after Apply, the next check looks at them.
            current = self.files_current(result)
            self.files_check_due = not current
            kept = self.check_files(result) if current else {}
            parts += [(f" The {theme} icon theme keeps its own icons for {', '.join(suffixes)}.", True)
                      for theme, suffixes in kept.items() if suffixes]
            if result.overridden:
                parts.append((f" Another app keeps its own icons for {', '.join(self.file_labels(result.overridden, result.types))}.",
                              False))
            if result.nosvg:
                parts.append((" This computer can’t draw SVG icons, so your icon theme may keep its own.", False))
        if result.preserved:
            parts.append((f" {plural(result.preserved, 'icon file')} changed outside BetterIcon stay"
                          f"{'s' if result.preserved == 1 else ''}.", False))
        if result.stuck:
            parts.append((f" BetterIcon may not delete {plural(result.stuck, 'icon file')}. It tries again at its next check.", False))
        if result.failed:
            parts.append((" " + self.failed_note(result.failed), True))
        if result.spared:
            parts.append((" " + self.spared_note(result.spared), False))
        if result.reload:
            parts.append((" " + RT.RELOAD, False))
        text = "".join(sentence for sentence, _ in parts)
        # A later check that finds the themes written and drawn takes those sentences back.
        solved = "".join(sentence for sentence, problem in parts if not problem)
        self.files_status = (text, solved) if solved != text else None
        # The next background check finds the same problems, and then leaves this status in place.
        self.files_kept = kept
        self.files_note = self.background_note(result, kept)
        self.status = text
        log("BetterIcon:", text)

    def safe_quit(self):
        if self.popup.modal or self.popup.native:
            self.popup.win.present()
        else:
            self.leave()

    def leave(self, command=None):
        """Quit. Icon changes that wait are finished first, for ten seconds at most, while the window and the tray's icon are gone already.
        Whoever opens BetterIcon meanwhile keeps it (before_show). command: the command line that asked for this. It ends when BetterIcon
        does, as the installer goes on then."""
        if not self.queue:
            self.quit()
        elif self.leaving is not None:
            self.leaving.append(command)
        else:
            asked = self.leaving = [command]
            self.popup.hide()
            self.tray.set_visible(False)

            def late():
                if self.leaving is asked:
                    # What the thread has begun it finishes all the same, and saves what goes with it.
                    self.left()
                return GLib.SOURCE_REMOVE
            GLib.timeout_add(LEAVE_WAIT * 1000, late)

    def left(self, stays=False):
        """The end of leave. A command line that asked for it ends once nobody has it any more, and the timer there has the list as well."""
        self.leaving.clear()
        self.leaving = None
        if stays:
            self.tray.set_visible(True)
        else:
            self.quit()

    def use_lists(self):
        """The apps and file types beyond BetterIcon's own: those of ArtCraft Launcher's catalog, and those main's lists
        add as the helper last kept them, at a look for packs. True when either changed."""
        apps = use_known_apps(self.catalog.data)
        return self.packs.use_published_formats() or apps

    def choose_file(self, title, kind, patterns=(), name=None, files=None):
        """The file or folder picked in GTK's file chooser, or None for Cancel. name is what a file to save is called at
        first; GTK asks before one that is there is replaced. files: what the chooser calls the files of these patterns, where
        that is not the title."""
        dialog = Gtk.FileChooserDialog(title=title, transient_for=self.popup.win, action=kind)
        self.popup.native = True
        try:
            confirm = "Save" if kind == Gtk.FileChooserAction.SAVE else "Choose"
            dialog.add_buttons("Cancel", Gtk.ResponseType.CANCEL, confirm, Gtk.ResponseType.OK)
            if name:
                dialog.set_current_name(name)
                dialog.set_do_overwrite_confirmation(True)
            if patterns:
                dialog.add_filter(chooser_filter(files or title, patterns))
            self.popup.hold(dialog)
            picked = dialog.get_filename() if dialog.run() == Gtk.ResponseType.OK else None
            return Path(picked) if picked else None
        finally:
            dialog.destroy()
            self.popup.native = False
            self.popup.win.present()

    def remove_pack(self, target):
        """Remove pack… in the menu of a pack list. A published pack downloaded to this computer asks whether to clear only
        its local copy, so it stays listed and downloads again when chosen, or also to take it off the list. The copy of
        a pack that is in use stays: BetterIcon gives new apps the pack, and new default apps' file types the pack's file
        icons, from its files. A personal pack, and a published one with nothing downloaded, has one choice."""
        p, title, both = self.catalog.prefs, target.short, target.can_apps and target.can_files
        leaves = " It leaves both the app and the file type list." if both else ""

        def asked(details, *answers):
            return self.ask(f"Remove {title}?", details, answers, ("Cancel", "Keep the pack as it is."))
        if target.personal or target.status not in ("Downloaded", "Update available"):
            details = ("Applied icons keep their artwork. Its images are deleted from this computer once nothing uses them. Export the pack "
                       "first if you want to keep it." if target.personal else "Take this pack off the list. Show again in Settings brings it back.")
            if asked(details + leaves, ("Remove pack", "Take the pack off the list. Icons you applied stay.")) == 0:
                self.hide_pack(target, "Pack removed.")
            return
        if target.id in (p.get("appliedPack"), p.get("fileApplied")):
            if asked(f"{title} is in use. BetterIcon keeps its files to give new apps and file types its icons, so its local copy can't "
                     "be cleared. Apply another pack or restore the original icons first. You can still take it off the list; its files "
                     "stay." + leaves,
                     ("Remove from list", "Take the pack off the list and keep its files. Show again in Settings brings it back.")) == 0:
                self.hide_pack(target, "Pack removed from the list. Its files stay while it is in use.")
            return
        choice = asked(
            "Clear local copy deletes its downloaded files. The pack stays in the list and downloads again when you choose it. Remove "
            "from list deletes them too and takes the pack off the list until you choose Show again in Settings. Icons you applied "
            "stay as they are." + (" The pack is in both the app and the file type list." if both else ""),
            ("Clear local copy", "Delete the pack's downloaded files from this computer. It stays in the list and downloads again when "
                                 "you choose it."),
            ("Remove from list", "Delete the pack's downloaded files and take it off the list. Show again in Settings brings it back."))
        if choice < 0:
            return
        # A list that shows the pack moves to the original icons first: its preview reads the files that go.
        changes = {}
        if p.get("selected") == target.id:
            changes["selected"] = DEFAULT_ID
        if p.get("fileSelected") == target.id:
            changes["fileSelected"] = DEFAULT_ID
        if changes:
            self.catalog.update(**changes)
        try:
            self.packs.use_rows(self.packs.forget(target.id), [target.id])
        except (OSError, ValueError) as exc:
            self.render()
            self.error(f"Could not clear the local copy of {title}: {exc}")
            return
        self.worker.submit(self.popup.copies.tidy)
        if choice == 1:
            self.hide_pack(target, "Pack removed from the list, and its local copy deleted.")
        else:
            self.status = f"Cleared the local copy of {title}. It downloads again when you choose it."
            self.render()

    def hide_pack(self, target, told):
        p = self.catalog.prefs
        changes = {}
        if target.personal:
            self.packs.remove(target)
        else:
            changes["hidden"] = p["hidden"] + [target.id]
        if p.get("selected") == target.id:
            changes["selected"] = DEFAULT_ID
        if p.get("fileSelected") == target.id:
            changes["fileSelected"] = DEFAULT_ID
        self.catalog.update(**changes)
        self.status = told
        self.render()
        if target.personal:
            self.clean_artwork()

    def ask(self, title, details, answers, no=("Cancel", "Close without changing anything.")):
        """A question with its answers, each (the words of its button, its tooltip), and no, which is what Escape gives. Return
        presses the first answer, as on Windows and the Mac. Returns the place of the one that was chosen, or -1 for no."""
        dlg = Gtk.MessageDialog(transient_for=self.popup.win, modal=True, message_type=Gtk.MessageType.QUESTION, text=title)
        dlg.format_secondary_text(details)
        dlg.add_button(no[0], Gtk.ResponseType.CANCEL).set_tooltip_text(no[1])
        for place, (answer, tip) in enumerate(answers):
            dlg.add_button(answer, place).set_tooltip_text(tip)
        dlg.set_default_response(0)
        self.popup.fit(dlg)
        return max(-1, self.wait_for(dlg))

    def confirm(self, title, rows, verb, text):
        """The window before an Apply or a Restore: what changes, in a sentence and as a list (review_list). verb is the button that
        does it, which Return presses."""
        dlg = Gtk.MessageDialog(transient_for=self.popup.win, modal=True, message_type=Gtk.MessageType.QUESTION, text=title)
        dlg.format_secondary_text(text)
        for answer, response in (("Cancel", Gtk.ResponseType.CANCEL), (verb, Gtk.ResponseType.OK)):
            dlg.add_button(answer, response).set_tooltip_text(RT.TIPS[answer])
        dlg.set_default_response(Gtk.ResponseType.OK)
        self.add_rows(dlg, rows)
        return self.wait_for(dlg) == Gtk.ResponseType.OK

    def wait_for(self, dlg):
        """Show a question and return its answer. BetterIcon's window stays meanwhile, and has the keys again then."""
        self.popup.native = True
        try:
            return dlg.run()
        finally:
            dlg.destroy()
            self.popup.native = False
            self.popup.win.present()
            # Asked for now: app icons are written on this thread, and after that the window would take the keys from a program
            # that the user clicked into meanwhile.
            Gdk.Display.get_default().flush()

    def add_rows(self, dlg, rows):
        """Put the rows of a list under a question's text, in an area that scrolls, and keep the whole on the screen."""
        area = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER, propagate_natural_width=True, propagate_natural_height=True,
                                  max_content_height=240, overlay_scrolling=False)
        area.add(rows)
        dlg.get_message_area().pack_start(area, True, True, 0)
        area.show_all()
        self.popup.fit_rows(dlg, rows, area)

    def folder(self):
        """Another folder of desktop entries to look for ArtCraft apps in, asked for on the Settings page."""
        directory = self.choose_file("Choose an applications folder", Gtk.FileChooserAction.SELECT_FOLDER)
        if directory and str(directory) not in self.catalog.prefs["folders"]:
            self.catalog.update(folders=self.catalog.prefs["folders"] + [str(directory)])

            def looked(apps, *_):
                self.status = found_text(apps) or "No new apps in that folder."
            self.read(looked, words=LOOKING_APPS)

    def choose_image(self, title):
        return self.choose_file(title, Gtk.FileChooserAction.OPEN, ["*" + ext for ext in FORMATS], files="Icon artwork")

    def editor(self, mode, pack=None, group="apps"):
        pack = pack or self.pack
        if pack.personal and mode != "new":
            pack = self.packs.checked(pack)
        if mode == "edit" and not pack.personal:
            return
        self.editing = pack.id if mode == "edit" else None
        self.editing_group = group
        self.files = {} if mode == "new" else self.pack_items(pack, mode != "edit")
        self.names = {} if mode == "new" else dict(pack.names)
        self.lost = pack.gone if mode != "new" and pack.personal else {}
        # {item: why a downloaded pack has no artwork for it}, for the copy that is made of it.
        self.lacking = pack.lacking if mode != "new" and not pack.personal else {}
        self.popup.modal, self.error_field = True, "editorError"
        formats = self.packs.formats
        others = set() if mode == "new" else {SHARED + app for app in {**pack.unlisted, **pack.lost["unlisted"]}}
        # An app the user added has one item for all the files it opens, in every pack.
        others = sorted(others | {SHARED + app for app in CUSTOM})
        # A published pack without a name of its own goes by its author, and so does a copy of it at first.
        name = "" if mode == "new" else pack.short
        files = {k: self.packs.file_name(v) or self.names.get(k) or UNNAMED for k, v in self.files.items()}
        if mode == "edit":
            files.update(dict.fromkeys(self.lost, MISSING))
        self.popup.js("editor", dict(edit=mode == "edit", name=name, author="" if mode == "new" else pack.author,
                      apps=list(CRAFT) + list(formats) + others, files=files,
                      labels={**{k: app_name(k) for k in CRAFT},
                              **{k: f"{format_label(f)} ({app_name(f['Application'])})" for k, f in formats.items()},
                              **{k: item_label(k) if k[1:] in CUSTOM else f"Other {item_label(k)}" for k in others}},
                      hints={**{k: ", ".join([k] + f.get("Aliases", [])) for k, f in formats.items()},
                             **{k: f"The file types {app_name(k[1:])} opens by default" if k[1:] in CUSTOM else
                                f"File types outside BetterIcon’s list that {app_name(k[1:])} opens by default"
                                for k in others}}))
        self.name_lost()

    def pack_items(self, pack, copy):
        """A pack's artwork by item, as the editor holds it and a save takes it: each app's icon, one image per listed file
        type, so each can be replaced on its own, and SHARED with an app for that app's art for the file types outside
        the list, an item of its own. A copy of the pack also takes its art for the apps beyond ArtCraft's that are not
        added here, which the editor has no rows for; a personal pack's own record keeps that art by itself."""
        items = {**pack.icons, **self.packs.file_art(pack), **{SHARED + app: art for app, art in pack.unlisted.items()}}
        if copy:
            items.update(pack.others())
            items.update({SHARED + key: art for key, art in pack.others(True).items()})
        return items

    # ---- Icons beyond ArtCraft: the apps the user added. The setting is off until it is turned on in Settings. While
    # it is off BetterIcon changes nothing outside ArtCraft's apps, and only remembers the names. ----
    def beyond_on(self):
        return self.catalog.prefs.get("beyondArtCraft") is True

    def added_names(self):
        """The names of the apps the user added, as they are saved. They count only while icons beyond ArtCraft are on."""
        saved = self.catalog.prefs.get("customApps")
        return [name for name in saved if isinstance(name, str)] if isinstance(saved, list) else []

    def added_records(self):
        """What is remembered of those apps beside their names: which programs they are (catalog.Added)."""
        return added_records(self.catalog.prefs.get("addedApps"))

    def settle_added(self, apps):
        """Save what the menu entries tell now of the added apps that the settings don't have yet: apps, as catalog.settled found them for
        those there are now, or None. No entry changes its app by it. Returns whether an app has another name in the lists since."""
        if apps is None:
            return False
        before = added_apps()
        self.keep(addedApps=saved_records(apps))
        renamed = use_custom(self.added_names(), apps)
        if any(app.ids and not before[app.key].ids for app in apps):
            # Which entries an earlier version took for such an app by mistake can be told only now: the next check gives them their
            # own icons back.
            self.reconcile_files("the added apps of an earlier version")
        return renamed

    def use_added(self, then=None, at_once=False):
        """Take the added apps from the settings: all of them while icons beyond ArtCraft are on, and else none. The apps are looked for
        again, and the packs listed again, since the helper gives an added app's art among each pack's own (read): then() follows, with
        at_once while the window waits."""
        before = set(CUSTOM)
        changed = use_custom(self.added_names() if self.beyond_on() else (), self.added_records())
        # An app that has left is gone at once. An entry can be another app's then, and has its tile again as that.
        here = set(CRAFT)
        self.catalog.entries = {key: entry for key, entry in self.catalog.entries.items() if entry.craft in here}
        self.read(then and (lambda *_: then()), "list" if changed else "", LOOKING_APPS, set(CUSTOM) - before, at_once)

    def pick(self, title, details, found, yes, tip, no=("Cancel", "Close without changing anything."), most=None):
        """A question about some programs (catalog.Program), each with a check box. They are checked at first, but for those
        past the number that can be checked at once, most, where there is one. yes gives the words of its button for so many
        checked ones, of which it takes one at least, and tip its tooltip. Returns the places of the checked ones when it is
        pressed, by Return too, or None for no, which is what Escape gives."""
        dlg = Gtk.MessageDialog(transient_for=self.popup.win, modal=True, message_type=Gtk.MessageType.QUESTION, text=title)
        dlg.format_secondary_text(details)
        dlg.add_button(no[0], Gtk.ResponseType.CANCEL).set_tooltip_text(no[1])
        go = dlg.add_button("", Gtk.ResponseType.OK)
        go.set_tooltip_text(tip)
        dlg.set_default_response(Gtk.ResponseType.OK)
        rows, boxes = Gtk.Box(orientation=Gtk.Orientation.VERTICAL), []

        def checked():
            return [place for place, box in enumerate(boxes) if box.get_active()]

        def count(*_):
            number = len(checked())
            go.set_label(yes(number))
            go.set_sensitive(number > 0)
            for box in boxes:
                box.set_sensitive(box.get_active() or most is None or number < most)
        for place, program in enumerate(found):
            box = Gtk.CheckButton(active=most is None or place < most)
            box.add(program_line(program))
            # A screen reader would say the name alone, which another one can have too.
            box.get_accessible().set_name(", ".join(filter(None, (program.name, program.where))))
            box.connect("toggled", count)
            rows.pack_start(box, False, False, 0)
            boxes.append(box)
        count()
        self.add_rows(dlg, rows)
        return checked() if self.wait_for(dlg) == Gtk.ResponseType.OK else None

    def set_beyond(self, on):
        """The switch for icons beyond ArtCraft on the Settings page. Turned on, the apps added earlier are BetterIcon's
        again, with nothing changed until the user applies a pack. Turning it off with apps added asks first: each
        gets its own icons back, and BetterIcon keeps their names for the next time."""
        on = bool(on)
        if on == self.beyond_on():
            self.render()
            return
        names = [app_name(key) for key in CUSTOM]

        told = BT.TURNED_OFF if not on else BT.TURNED_ON_WITH if self.added_names() else BT.TURNED_ON

        def switch(then=None):
            self.catalog.update(beyondArtCraft=on)
            self.use_added(then)
            return told

        def switched():
            self.status = told
        if on or not names:
            switch(switched)
        elif self.ask(BT.OFF_TITLE, (BT.OFF_ONE if len(names) == 1 else BT.OFF_MANY).format(
                series(names) if len(names) <= 3 else BT.OFF_COUNT.format(len(names))), [(BT.OFF_YES, BT.OFF_TIP)]) == 0:
            self.leave_added(list(CUSTOM), BT.TURNING_OFF, switch)
        else:
            # The page's switch goes back to where it was.
            self.render()

    def add_problem(self, name, program=None):
        """Why no app can be added under a name, or None when one can. program: what a menu offers under it (catalog.Program).
        Another app can have the name or its letters already: which is which is told by the programs."""
        key = custom_key(name)
        if key is None:
            return BT.NO_NAME.format(name)
        own = next((craft for craft in list(CRAFT) if craft not in CUSTOM and craft.lower() == key), None)
        if own is not None:
            return BT.ALREADY_ARTCRAFT.format(app_name(own))
        if program is not None and program.added in CUSTOM:
            return (BT.ALREADY_HIDDEN if program.added in self.hidden_added() else BT.ALREADY_ADDED).format(app_name(program.added))
        return BT.TOO_MANY if len(self.added_names()) >= MORE_CUSTOM else None

    def new_key(self, name, further=()):
        """The key an app added now under this name has. further: keys that were given just before."""
        return free_key(custom_key(name), {key.lower() for key in list(CRAFT)} | set(further))

    def save_added(self, chosen):
        """Save further apps, each given by the programs it is, all of one name, and return their keys. Raises OSError when
        the settings can't be saved. Of several programs, as in an offer, the user can say later which are meant
        (ask_which)."""
        names, apps, new = self.added_names(), list(added_apps().values()), []
        for found in chosen:
            app = with_programs(Added(self.new_key(found[0].name, new), found[0].name), found, len(found) > 1)
            names, apps, new = names + [app.name], apps + [app], new + [app.key]
        self.catalog.update(customApps=names, addedApps=saved_records(apps))
        return new

    def save_programs(self, changed):
        """Save an added app that is other programs from now on. Raises OSError when the settings can't be saved."""
        self.catalog.update(addedApps=saved_records(changed if app.key == changed.key else app for app in added_apps().values()))

    def gone_app(self, name):
        """The key of the added app of exactly this name that has no program here any more, or None. An update can have changed
        its entries since the last check, so they are looked at first."""
        if not any(same_name(app.name, name) for app in added_apps().values()):
            return None
        if self.settle_added(settled(self.catalog.apps_dir, self.catalog.prefs["folders"])):
            self.read(how="list")
        return added_app(None, name, None)

    def add_app(self, program, key=None):
        """Add an app: a program that a menu offers (catalog.Program), that one alone. Its entries and files stay as they are
        until the user applies a pack or chooses an icon for it. An added app of that name whose program is gone, as after a
        move from a package to a Flatpak, is this one from now on, in the place of a further one, and has its icon again after
        a check, as one that is newly installed. key: that app, where the program got its menu entry just now (add_program).
        Returns why it could not be added, which the status line says, or None."""
        problem = None
        if key is None:
            key = self.gone_app(program.name) if program.added is None else None
            problem = self.add_problem(program.name, program) if key is None else None
        if problem is None:
            try:
                if key is None:
                    key, = self.save_added([[program]])
                else:
                    self.save_programs(followed(added_apps()[key], [program]))
                    self.reconcile_files("an added app that has a program again")
            except OSError as exc:
                problem = f"BetterIcon can’t save its settings: {reason(exc)}."
        if problem is not None:
            self.status = problem
            self.render()
            return problem

        def here():
            self.status = BT.ADDED.format(app_name(key))
            self.show_added([key])
        self.use_added(here)
        return None

    def show_added(self, keys):
        """Whoever adds an app wants to see it, also when one of its name was hidden before. The status line keeps what it
        says."""
        told, hidden, tiles = self.status, self.hidden_added(), self.added_tiles()
        for key in hidden.intersection(keys):
            for tile in tiles[key]:
                self.show_app(tile.key)
        if self.status != told:
            self.status = told
            self.render()

    def add_from_list(self):
        """Add app… on the Settings page: the app chosen among those that can be added becomes one of BetterIcon's."""
        if not self.beyond_on():
            return
        dialog = AddAppDialog(self.popup.win, other_apps(self.catalog.apps_dir, self.catalog.prefs["folders"], added=True),
                              self.hidden_added())
        self.popup.native = True
        try:
            self.popup.hold(dialog)
            answer = dialog.run()
            choice = dialog.choice() if answer == Gtk.ResponseType.OK else None
        finally:
            dialog.destroy()
            self.popup.native = False
            self.popup.win.present()
        problem = None
        if answer == AddAppDialog.PROGRAM:
            program = self.choose_file(BT.PROGRAM_TITLE, Gtk.FileChooserAction.OPEN)
            if program:
                problem = self.add_program(program)
        elif choice:
            problem = self.add_app(choice)
        if problem is not None:
            # The line at the window's foot is easily missed, and then it looks as if nothing had happened.
            self.tell(BT.ADD_TITLE, problem)

    def add_program(self, program):
        """Choose program… in the list of apps to add: an app added by its program file, such as an AppImage. When a menu
        entry runs that program and nothing else, its app is added as if it had been chosen in the list. Else BetterIcon
        writes a menu entry for it in the user's applications folder, named after the file, and adds that; Remove takes
        the entry away again. An added app of that name whose program is gone, as after its file was moved, is this one
        from then on. Returns why it could not be added, which the status line says, or None."""
        problem, written = None, None
        if not is_program(program):
            problem = BT.NOT_PROGRAM.format(Path(program).name)
        else:
            found = program_entries(self.catalog.apps_dir, program, self.catalog.prefs["folders"])
            if found:
                free = [one for one in found if self.add_problem(one.name, one) is None]
                return self.add_app(free[0] if free else found[0])
            name = program_name(program)
            again = self.gone_app(name)
            problem = self.add_problem(name) if again is None else None
            if problem is None:
                key = again or self.new_key(name)
                new = made_entry(self.catalog.apps_dir, key) is None
                try:
                    written = write_entry(self.catalog.apps_dir, name, program, key)
                except FileExistsError as exc:
                    problem = BT.ENTRY_TAKEN.format(name, short_path(Path(exc.args[0])))
                except ValueError:
                    problem = BT.ENTRY_UNUSABLE.format(Path(program).name)
                except OSError as exc:
                    problem = BT.ENTRY_FAILED.format(name, reason(exc))
                if problem is None:
                    problem = self.add_app(written, again)
                    if problem is not None and new:
                        written.file.unlink(missing_ok=True)
                    return problem
        self.status = problem
        self.render()
        return problem

    def remove_added(self, key):
        """Remove… on an added app's row of the Settings page, and Remove from BetterIcon… on its tile. The question says
        that nothing is uninstalled. The app's entries and the files it opens get their own icons back, and the app
        leaves BetterIcon's lists. An app added by its program file also loses the menu entry BetterIcon made for it,
        once that entry has its own icon back; an entry BetterIcon did not write stays."""
        name = app_name(key) if isinstance(key, str) and key in CUSTOM else None
        made = made_entry(self.catalog.apps_dir, key) if name is not None else None
        if made is not None and added_apps()[key].ids and made.name not in added_apps()[key].ids:
            # Another program of that name has it.
            made = None
        if name is None or self.ask(BT.REMOVE_TITLE.format(name), (BT.REMOVE_MADE if made else BT.REMOVE_QUESTION).format(name),
                                    [(BT.REMOVE_YES, BT.REMOVE_TIP.format(name))]) != 0:
            return

        def gone():
            names, apps = without_app(key)
            self.catalog.update(customApps=names, addedApps=saved_records(apps))
            told = BT.REMOVED.format(name)
            if made is not None and made_entry(self.catalog.apps_dir, key) == made:
                try:
                    made.unlink()
                    told = BT.REMOVED_MADE.format(name)
                except FileNotFoundError:
                    told = BT.REMOVED_MADE.format(name)
                except OSError as exc:
                    told += BT.ENTRY_LEFT.format(reason(exc))
            self.use_added()
            return told
        self.leave_added([key], BT.REMOVING.format(name), gone)

    def leave_added(self, keys, message, then):
        """Give each of these added apps its own icons back, on its desktop entries and on the files it opens, without
        the review a Restore shows: the user has just said so. The entries are not kept at their own icon as a restored
        ArtCraft app's are, since the apps leave BetterIcon, and the artwork recorded for them goes. One that somebody
        else changed since stays as it is. then() runs once the entries are back: it makes the apps leave, and gives what
        the status line says. The file types follow. When an entry can't be given back, that line says why and nothing
        else changes."""
        themes, folders = self.current_themes(), list(self.catalog.prefs["folders"])

        def settle(p, _, entries):
            ids, changes = {key for key, entry in entries.items() if entry.craft in keys}, {}
            if ids & set(p.get("restored") or []):
                changes["restored"] = sorted(set(p["restored"]) - ids)
            if any(key in (p.get("appliedArt") or {}) for key in keys):
                changes["appliedArt"] = {craft: art for craft, art in p["appliedArt"].items() if craft not in keys}
            return changes

        def back(done):
            self.take_written(done)
            if done.trouble:
                raise ValueError(done.trouble)
            told = then()

            def left(_):
                self.status = told
            return lambda: self.catalog_operation(message, lambda: self.projects.leave(keys, themes), left)
        self.catalog_operation(message, lambda: self.write_entries(keys, None, folders, settle), back)

    def others_here(self, keys):
        """The apps on this computer that are not added and have the letters a pack names artwork by, in the order of their
        names: {key: [the programs with these letters]}."""
        here = {}
        for one in other_apps(self.catalog.apps_dir, self.catalog.prefs["folders"]) if keys else ():
            if custom_key(one.name) in keys:
                here.setdefault(custom_key(one.name), []).append(one)
        return here

    def offered(self, here):
        """The apps among those of others_here that Apply can offer to add now, each as its programs: none while icons beyond
        ArtCraft are off or there is no room for one more, and none the user said Not now to. Programs of one name are one
        app. Where programs of several names have the letters nobody can tell whose the art is, and Add app… has them all."""
        if not self.beyond_on() or len(self.added_names()) >= MORE_CUSTOM:
            return []
        return [found for key, found in here.items() if key not in self.declined and
                len({one.name.casefold() for one in found}) == 1]

    def others_text(self, pack, files, here=None, subject=BT.THIS_PACK, most=12):
        """For a pack that draws nothing here, as all of its art is for apps that are not added: "This pack has an icon for
        Blender, which isn't one of your apps yet. Choose Apply icons to add it.", or why there is nothing to do; '' for
        one without such art. files: whether its art for files counts, its icons, or with None both, as after an import.
        here: what others_here finds for it. It names the apps something can be done for, as they are called here, and else
        what the pack calls them: most of them at most."""
        icons, art = {} if files else pack.others(), {} if files is False else pack.others(True)
        if not icons and not art:
            return ""
        here = self.others_here({**icons, **art}) if here is None else here
        offered = {custom_key(found[0].name): found for found in self.offered(here)}
        # Apply icons offers the apps the pack has an icon for. The others wait for Apply file icons.
        offered = {key: found for key, found in offered.items() if key in icons} or offered
        # A program is named as a menu has it. Where the letters are those of several, any of them can be meant.
        names = {key: " or ".join(dict.fromkeys(one.name for one in found)) for key, found in (offered or here).items()} or {
            key: key for key in sorted({**icons, **art})}
        many, drawn = len(names) > 1, [key for key in names if key in icons]
        if not here:
            rest = BT.NOT_HERE[many]
        elif not self.beyond_on():
            rest = BT.SWITCH_OFF[many]
        elif len(self.added_names()) >= MORE_CUSTOM:
            rest = ". " + BT.TOO_MANY
        elif offered:
            rest = BT.NOT_YET[many].format(("the pack and " if files is None else "") + ("Apply icons" if drawn else "Apply file icons"))
        else:
            rest = BT.ADD_YOURSELF[many]
        has = BT.HAS_FILES if not drawn else BT.HAS_BOTH if any(key in art for key in names) else BT.HAS_ICONS[many]
        return subject + has + some(names.values(), most) + rest

    def others_lost(self, pack, files=None):
        """{name: cause} of the art for apps that are not added whose image is gone or damaged, as Pack.left_out has the others:
        of the icons, of the art for files, or with None of both. The app is named as it is called here, where it is here."""
        icons, art = ({key for key, image in kept.items() if image is None} for kept in (pack.beyond, pack.beyond_files))
        icons, art = set() if files else icons, set() if files is False else art
        here = self.others_here(icons | art)
        names = {key: here[key][0].name if key in here else key for key in sorted(icons | art)}
        return dict.fromkeys([*(names[key] for key in sorted(icons)), *(names[key] + " files" for key in sorted(art))], GONE)

    def offer_added(self, pack, files, then):
        """With icons beyond ArtCraft on: the apps on this computer that a pack has an icon for, or with files art for the
        files they open, and that are not added yet are offered before the pack is applied. Several are a list to choose
        from. Those the user does not take are not offered again until BetterIcon quits. When any are added, the apps and the
        packs are read again while the window waits, and the pack has their art. then(their name or number, for the status
        line) follows, or then('') where none was added."""
        found = self.offered(self.others_here(pack.others(files))) if self.beyond_on() else []
        if not found:
            then("")
            return
        room, no = MORE_CUSTOM - len(self.added_names()), (BT.OFFER_NO, BT.OFFER_NO_TIP)
        if len(found) == 1:
            text = (BT.OFFER_FILES_ONE if files else BT.OFFER_ONE).format(pack.short, found[0][0].name)
            taken = [0] if self.ask(BT.OFFER_TITLE, text, [(BT.OFFER_YES_ONE, BT.ADD_TIP)], no) == 0 else []
        else:
            text = (BT.OFFER_FILES_MANY if files else BT.OFFER_MANY).format(
                pack.short, BT.OFFER_ROOM.format(room, len(found)) if room < len(found) else "")
            # Which program of a name is meant is asked later (ask_which).
            taken = self.pick(BT.OFFER_TITLE, text, [replace(group[0], where="") for group in found],
                              lambda number: BT.OFFER_YES_MANY.format(plural(number, "app")), BT.OFFER_TIP, no, room) or []
        self.declined.update(custom_key(group[0].name) for place, group in enumerate(found) if place not in taken)
        if not taken:
            then("")
            return
        new = self.save_added([found[place] for place in taken])

        def here():
            self.show_added(new)
            then(found[taken[0]][0].name if len(taken) == 1 else plural(len(taken), "app"))
        self.use_added(here, True)

    def cancelled(self, added):
        """A review was cancelled. The apps that the offer before it added (offer_added) are here all the same."""
        if added:
            self.status = f"{BT.OFFERED.format(added)} {RT.NOTHING}"
            self.render()

    def ask_which(self, key, then):
        """Before an icon is chosen on the tile of an added app that was taken for several programs of one name: which of
        them BetterIcon should change. The others leave the app, and a check gives them their own icons back. Asked until it
        is answered. then() follows once the icon is to be chosen, and not after Cancel."""
        app, found = added_apps().get(key), []
        if app is not None and app.ask:
            self.catalog.discover()
            found = programs(entry_rows([entry for entry in self.catalog.entries.values() if entry.craft == key]))
        if len(found) < 2:
            then()
            return
        meant = self.pick(BT.WHICH_TITLE.format(app.name), BT.WHICH, found, lambda _: BT.WHICH_YES, BT.WHICH_TIP)
        if meant is None:
            return
        self.save_programs(with_programs(added_apps()[key], [found[place] for place in meant]))
        if len(meant) < len(found):
            self.reconcile_files("an answer about an added app")
        self.use_added(then, True)

    # ---- An icon chosen on a Launcher tile, and an app's own one asked back there. The tile shows it at once, and the menu entries get it
    # in its turn (icon_queue), on a thread of their own: the window goes on, whatever holds the lock of the records meanwhile. A step of
    # the queue begins and ends on the main thread, and gives its thread all that it needs of the window's. ----
    @property
    def chosen_icons(self):
        """Where BetterIcon's copies of chosen images are. A tile can still ask for its picture as the last change ends, so they stay until
        the next icon is chosen, or the next start."""
        return self.catalog.data / "chosen-icons"

    def tile_pack(self):
        """Where an icon chosen on a Launcher tile is saved, by the pack that is applied, which is the one the Launcher shows:
        (that pack or None, the name of the one that gets the icon). A pack of the user's own gets it itself, a published pack
        a personal copy, and with the original icons applied the icon starts a pack of the user's own. Icons that are chosen one
        after the other go into the same one."""
        basis = self.packs.all.get(self.queue.pack or self.catalog.prefs.get("appliedPack"))
        if basis is None or basis.id == DEFAULT_ID or basis.status == "Download":
            return None, self.packs.free_name(BT.OWN_PACK)
        return basis, basis.name if basis.personal else self.packs.free_name(BT.COPY.format(basis.short)[:64])

    def pick_icon(self, craft):
        """Change icon now… on a Launcher tile: the image for it. A pack that can't be read is told of before anybody looks for one."""
        basis, title = self.tile_pack()
        if basis is not None and basis.personal:
            self.packs.checked(basis, full=False)
        path = self.choose_image(BT.CHANGE_TITLE.format(of(app_name(craft)), title))
        if path:
            self.change_icon(craft, path)

    def change_icon(self, craft, path=None):
        """An image chosen for an app on its tile, or without one the app's own icon back."""
        change = IconChange(craft, app_name(craft), path is None, file=writable(path.name) if path else "")
        if not self.queue:
            shutil.rmtree(self.chosen_icons, ignore_errors=True)

        def take():
            # The chosen file can change or go before its turn, so the change has a copy of it: a PNG, as the pack will have it.
            try:
                data = stored_image(path)
                picture, trouble = self.chosen_icons / (digest(data) + ".png"), ""
                picture.parent.mkdir(parents=True, exist_ok=True)
                fresh = picture.with_name("." + uuid.uuid4().hex)
                fresh.write_bytes(data)
                os.replace(fresh, picture)
            except Exception as exc:  # noqa: BLE001 - told in its turn
                picture, trouble = None, webp.chooser_cause(reason(exc))
            GLib.idle_add(taken, picture, trouble)

        def taken(picture, trouble):
            change.picture, change.trouble = picture, trouble
            self.queue.place(change)
            self.go_on()
            return False
        self.queue.add(change)
        if path is not None:
            Thread(target=take, name="BetterIcon chosen icon", daemon=True).start()
        self.go_on()

    def go_on(self):
        """Something in the queue is another: the tiles and the words follow, and the next step begins once there is one. After the last
        one it is told what came of them."""
        step = self.queue.step()
        if step:
            crafts, folders = [one.craft for one in step], list(self.catalog.prefs["folders"])
            if step[0].own:
                work = partial(self.write_entries, crafts, None, folders, self.now_own)
            else:
                work = partial(self.put_icons, {one.craft: (one.picture, one.file) for one in step}, *self.tile_pack(), folders)
            try:
                self.changer.submit(work).add_done_callback(lambda future: GLib.idle_add(self.step_over, future))
            except RuntimeError:
                # The app is quitting. What it hasn't begun stays as it was.
                return
        if self.queue or not self.queue.over:
            self.render()
        else:
            self.icons_done()

    def step_over(self, future):
        """A step has ended: the window takes in what its thread did, and the next one begins."""
        if future.cancelled():
            return False
        queue = self.queue
        try:
            done = future.result()
            if done.pack:
                self.packs.reload()
                queue.pack, queue.made = done.pack, done.made or queue.made
            self.take_written(done)
            queue.problem = done.problem or queue.problem
            for change in queue.now:
                self.tell_change(change, *done.came[change.craft])
            trouble = done.trouble
        except Exception as exc:  # noqa: BLE001 - told with what came of the others
            trouble = reason(exc)
        if trouble:
            log("BetterIcon: an icon could not be changed:", trouble)
        queue.ended(trouble)
        self.go_on()
        return False

    def tell_change(self, change, has, groups):
        """What came of one change, by itself: has says whether an entry of the app has the icon now, groups which changed (reviewed). One
        that comes again after trouble with others can have been made at the first time, and nothing is left to do."""
        apps = groups[0][1]
        if change.own and change.changed and not apps:
            return
        change.changed, change.groups = bool(apps) if change.own else has, groups
        if change.own:
            stays = any(left for _, left in groups[1:])
            change.said = (RT.HAS_OWN[len(apps) > 1].format(apps[0].name if len(apps) == 1 else f"{len(apps)} apps") if apps else
                           "" if stays else RT.HAS_ALREADY.format(change.name))
        elif has:
            change.said = BT.APPLIED.format(change.name) + (BT.IN_NEW.format(self.queue.made) if self.queue.made else "")
        else:
            change.said = BT.NO_ENTRIES.format(change.name, self.packs.all[self.queue.pack].short)

    def icons_done(self):
        """The last change is done. What came of all of them is told in one line, and what waited for them goes on."""
        queue, groups = self.queue, {"": []}
        for change in queue.over:
            for why, apps in change.groups:
                groups.setdefault(why, []).extend(apps)
        said, wrong = queue.said(), queue.wrong()
        self.status = line = " ".join(filter(None, (said or not wrong and RT.NOTHING, left_text(list(groups.items())), queue.problem, wrong)))
        saved, then, self.after = queue.pack, self.after, None
        queue.clear()
        if not then:
            self.render()
        if saved:
            self.clean_artwork()

        def go():
            if then:
                self.window_goes_on()
            # Nobody sees the line while the window is closed, and what waited has a line of its own.
            if wrong and (then or not self.popup.win.get_visible()):
                self.tell("BetterIcon", line)
            if then:
                self.follow(then)
            return False
        if self.leaving is not None:
            self.left()
        else:
            GLib.idle_add(go)

    def take_written(self, done):
        """The window takes in what write_entries did and saved."""
        self.catalog.update()
        self.catalog.entries = done.entries

    @staticmethod
    def now_own(p, given, _):
        """What the preferences say of entries that have their own icon back: no check gives them another by itself."""
        return dict(restored=sorted(set(p.get("restored") or []) | set(given))) if given else {}

    def put_icons(self, chosen, basis, title, folders):
        """On the thread of the queue: images chosen on tiles, {app: (the file, the name of the one it came from)}, into the pack that
        tile_pack named, in one save, and onto the menu entries of those apps, in one go. Once an entry has its icon the pack is the
        applied one, which the Launcher shows, with the icon recorded for the app; what the other tiles showed, they keep showing. The pack
        that is looked at in Manage Icons stays, but where that was the one in use it is the one that has the icons now."""
        # Raises while the records can't be read. No menu entry changes then, so no pack does either.
        self.icons.review({}, {})
        editing, items, names, lost, author = None, {}, {}, {}, ""
        if basis is not None:
            if basis.personal:
                basis = self.packs.checked(basis)
                editing, lost = basis.id, basis.gone
            items, names, author = self.pack_items(basis, not editing), dict(basis.names), basis.author
        for craft, (picture, file) in chosen.items():
            items[craft], names[craft] = picture.read_bytes(), file
            lost.pop(craft, None)
        files = {item: art for item, art in items.items() if not item.startswith(SHARED)}
        unlisted = {item[1:]: art for item, art in items.items() if item.startswith(SHARED)}
        key = self.packs.save(title, author, files, editing, unlisted, False, names, lost)
        # A pack's images are named as the copies are, by their checksum.
        images = {craft: self.packs.images / picture.name for craft, (picture, _) in chosen.items()}

        def settle(p, given, _):
            used, art = p.get("appliedPack") or DEFAULT_ID, p.get("appliedArt") or {}
            if not given and key != used:
                return {}
            # An app whose entries didn't get its icon has the one it had, whatever the pack has for it now: '' is its own.
            art = {**{craft: str(basis.icons.get(craft, "")) if basis is not None else "" for craft in chosen}, **art,
                   **{craft: str(images[craft]) for craft in given.values()}}
            return dict(restored=sorted(set(p.get("restored") or []) - set(given)), appliedPack=key, appliedArt=art,
                        selected=key if p["selected"] == used else p["selected"])
        done = self.write_entries(list(chosen), images, folders, settle)
        done.pack, done.made = key, "" if editing else title
        return done

    def write_entries(self, crafts, images, folders, settle):
        """On a thread: these images, {app: file}, onto the menu entries of these apps, or with None their own icons back there. There is no
        review, since choosing it was the decision, and the other apps' entries stay as they are. The entries are looked through under the
        lock of the records, as a check that held it can have changed one. settle(the preferences, {ID: app} of the entries that have the
        icon now, all entries) gives what the preferences say then. That is saved under the lock too, also where the run stops part way, so a
        check that waits for the lock reads the preferences that go with the entries."""
        entries, seen, given, trouble = {}, [], {}, ""

        def look():
            launcher_icons.take_back(self.icons)
            entries.update(discover(self.catalog.apps_dir, folders))
            seen.extend(self.icons.review(entries, images or {}, images is None, set(crafts)))
            return seen

        def written(done):
            paths, listed = {str(path) for path in done}, {str(item[0]) for item in seen}
            # An entry of the app that the look leaves out shows the chosen icon already.
            given.update({key: entry.craft for key, entry in entries.items() if entry.craft in crafts and (
                str(entry.target) in paths or images is not None and str(entry.target) not in listed and not entry.target.is_symlink())})
            self.catalog.save(lambda p: settle(p, given, entries))
        try:
            self.icons.apply([], look, True, written)
        except Exception as exc:  # noqa: BLE001 - told by whoever asked for it
            trouble = reason(exc)
        apps, records = {str(entry.target): entry.craft for entry in entries.values()}, self.icons.known_records()

        def came(craft):
            mine = [item for item in seen if (apps.get(str(item[0])) or records.get(str(item[0]), {}).get("craft")) == craft]
            return craft in given.values(), self.reviewed(mine, entries=entries)
        return Written(discover(self.catalog.apps_dir, folders), {craft: came(craft) for craft in crafts}, trouble,
                       "" if trouble else self.icons.problem)

    def name_lost(self):
        """The editor's own line names the items whose saved artwork is gone, or that a downloaded pack leaves out, and that have
        no other yet. An error that stood there is over."""
        items = {item_label(item): cause for item, cause in {**dict.fromkeys(self.lost, GONE), **self.lacking}.items()}
        self.popup.js("showError", "editorError", left_out_text(items) + " Choose new artwork." if items else "")

    def assign(self, craft, path):
        """Artwork chosen for one item of the pack in the editor."""
        self.files[craft] = path
        self.names.pop(craft, None)
        self.lost.pop(craft, None)
        self.lacking.pop(craft, None)
        self.popup.js("assignment", craft, self.packs.file_name(path) or UNNAMED)
        self.name_lost()

    def review(self, restore, only):
        """Apply icons, or with restore their own icons again, for every app or only one. Checks wait while this runs,
        and the entries are reviewed again under the lock of BetterIcon's records before anything is written, as a
        check that was already running may have changed one since: that review is written when it names the same
        entries and actions, or whatever it names for a Restore of every entry, and otherwise it is shown to the user
        again. The preferences that go with the entries written are saved under that lock too, also when the run stops
        part way. With icons beyond ArtCraft on, Apply icons first offers the apps on this computer that the pack has
        icons for and that are not added yet."""
        if restore or only is not None or self.reviewing:
            self.review_apps(restore, only, "")
        else:
            self.offer_added(self.pack, False, lambda added: self.review_apps(restore, only, added))

    def review_apps(self, restore, only, added):
        """review, once the offer before it was answered. added: the apps that it added (offer_added)."""
        self.reviewing = True
        try:
            for _ in range(3):
                if self.review_once(restore, only, added):
                    break
            else:
                # What was chosen, by the name it has in the window.
                self.status = RT.CHANGED.format(
                    "Apply icons" if not restore else "Restore original icon" if only in CUSTOM else "Restore ArtCraft default" if only else
                    "Restore ArtCraft defaults" if self.pack.id == DEFAULT_ID else "Restore app defaults")
        finally:
            self.reviewing = False
            self.icons.forget()
        self.render()

    def reviewed(self, items, lost=(), entries=None):
        """The apps that a review is about (DesktopIcons.review), as a person knows them: [('', the ones that change), then (why
        they stay as they are, the ones that do)…], each a list of catalog.Program by name. An app's menu entry and its copy on
        the Desktop are one. Where several have one name, what each starts tells them apart (where). ids are the entries as
        paths. An entry without a tile, as one that is left over from an app that is gone, is none of the apps. lost: the menu
        entries of the apps whose artwork the pack has lost. entries: those that the review went by, where a thread made it."""
        entries, groups = {str(entry.target): entry for entry in (entries or self.catalog.entries).values()}, {"": {}}
        records = self.icons.known_records()
        for path, how, task in [*items, *((entry.target, "Skip unreadable artwork", None) for entry in lost)]:
            entry = entries.get(str(path))
            if entry is not None:
                name, command, info = entry.name, entry.command, entry.info
            elif how == "Skip missing entry":
                # Its app is away, as with a drive, and comes back with it.
                record, command, info = records.get(str(path), {}), None, None
                name = entry_name(base64.b64decode(record.get("original") or ""), record.get("craft") or path.stem)
            else:
                continue
            found = groups.setdefault("" if task is not None else LEFT_ALONE[how], {})
            found.setdefault((name.casefold(), command or path), Program(name, command, info, path, [])).ids.append(short_path(path))
        every = [program for found in groups.values() for program in found.values()]
        for program in every:
            alike = [described(other.command, other.file) for other in every if same_name(other.name, program.name)]
            if len(alike) > 1:
                # An app's menu entry and its copy start the same, and one can change while the other stays. Their paths differ.
                place = described(program.command, program.file)
                program.where = place if alike.count(place) == 1 else ", ".join(program.ids)
        return [(why, sorted(found.values(), key=lambda program: program.name.casefold())) for why, found in groups.items()]

    def review_once(self, restore, only, added=""):
        """One review and its Apply or Restore. Where nothing is to be changed there is no window. added: what the status line says
        of the apps that were added just before, once the window is cancelled, or where there is none. Returns False when the
        entries changed while the window was open, so the new review is shown."""
        self.catalog.discover()
        pack, whole = self.pack, restore and only is None
        # A pack can be in use with nothing left to put back, and Restore ends that too.
        ends = whole and self.catalog.prefs.get("appliedPack") != DEFAULT_ID
        # Every entry back to its own icon: the original icons are applied, and no entry counts as restored on its own.
        originals = dict(appliedPack=DEFAULT_ID, appliedArt=None, restored=[])

        def look():
            """The review as things are now, and the apps it is about. An Apply is also about those that have the pack's icon
            already, and about those whose artwork the pack has lost, which stay as they are. A developer build only counts where
            it changes."""
            launcher_icons.take_back(self.icons)
            items = self.icons.review(self.catalog.entries, pack.icons, restore, only)
            named = {str(path) for path, _, _ in items}
            others = [] if restore else [entry for entry in self.catalog.entries.values() if not entry.dev and str(entry.target) not in named]
            have = [(entry.target, "", ()) for entry in others if entry.craft in pack.icons and not entry.target.is_symlink()]
            return items, self.reviewed([*items, *have], [entry for entry in others if entry.craft in pack.lost["icons"]])

        def told(pair, several="{} apps"):
            """A sentence about the apps that change."""
            apps = groups[0][1]
            return pair[len(apps) > 1].format(apps[0].name if len(apps) == 1 else several.format(len(apps)), of(pack.short))
        items, groups = look()
        changes = any(task for _, _, task in items)
        if not changes and (restore or not groups[0][1]):
            stay = left_text(groups)
            if restore:
                said = RT.ORIGINALS if whole else RT.NOTHING if stay else RT.HAS_ALREADY.format(app_name(only))
            else:
                # A pack that has nothing for the apps here says why, when that is for want of an app.
                here = any(entry.craft in pack.icons for entry in self.catalog.entries.values())
                said = not pack.icons and self.others_text(pack, False, most=3) or RT.NOTHING + ("" if stay or here else " " + RT.NO_APPS)
            self.status = " ".join(filter(None, (added and BT.OFFERED.format(added), said, stay)))
            # Asking for every default returns the Launcher to the original icons as well.
            if ends or whole and self.catalog.prefs.get("restored"):
                self.catalog.update(**originals)
            return True
        # What is left over from apps that are gone has its own icon back without a question.
        if changes and groups[0][1]:
            question = RT.APPLY.format(pack.short) if not restore else RT.RESTORE if whole else RT.RESTORE_ONE.format(of(app_name(only)))
            text = told(RT.GETS_OWN) if restore else told(RT.GETS, "{} of your apps")
            if not self.confirm(question, review_list(groups), "Restore" if restore else "Apply", text):
                self.cancelled(added)
                return True

        def again():
            self.catalog.discover()
            now, groups[:] = look()
            return now

        def settle(done):
            touched = {str(path) for path in done}
            ids = {k for k, e in self.catalog.entries.items() if str(e.target) in touched}
            previous = set(self.catalog.prefs.get("restored") or [])
            if whole:
                saved = originals
            else:
                saved = dict(restored=sorted(previous | ids if restore else previous - ids))
                # The Launcher adopts a pack once an entry got its icon, or where all of them have it already.
                if not restore and (done or not changes):
                    saved.update(appliedPack=pack.id, appliedArt={craft: str(path) for craft, path in pack.icons.items()})
            self.catalog.update(**saved)
            if not restore:
                # Apps installed from now on get the applied pack at the next check; the ones here now were reviewed.
                try:
                    self.icons.remember(self.catalog.entries, self.catalog.prefs.get("folders", []), held=True)
                except OSError as exc:
                    log("BetterIcon: the apps installed now could not be noted:", reason(exc))
        try:
            changed = self.icons.apply(items, again, whole, settle)
        except EntryChanged:
            # Other apps can have their icons by now. The new review has the rest.
            return False
        except Exception as exc:  # noqa: BLE001 - shown in the status line, as Popup.message would
            # The entries written before the run stopped keep the preferences that go with them.
            self.catalog.discover()
            self.error(reason(exc))
            return True
        finally:
            self.work_ended = time.monotonic()
        if changed is None:
            return False
        self.status = " ".join(filter(None, (
            added and not changes and BT.OFFERED.format(added),
            told(RT.HAS_OWN if restore else RT.HAS) if groups[0][1] else RT.ORIGINALS if whole else RT.NOTHING,
            left_text(groups), self.icons.problem)))
        self.catalog.discover()
        return True

    def action(self, name, v):
        p, pop = self.catalog.prefs, self.popup
        target = self.packs.all.get(v.get("pack")) or (self.file_pack if v.get("group") == "files" else self.pack)
        if name == "ready":
            pop.ready = True
            self.render()
            pop.js("reset", pop.tab)
            # The tray's Settings item, chosen before the page had loaded.
            if pop.settings_from:
                pop.js("settings", pop.settings_from)
                pop.settings_from = None
            GLib.idle_add(self.show_notices)
            self.tell_update_result()
            return
        if name == "dialogClosed":
            pop.modal, self.error_field = False, None
            self.editing, self.files, self.names, self.lost, self.lacking = None, {}, {}, {}, {}
            if v.get("id") == "update":
                self.update_closed()
            return
        # The update's own dialog and its switch, which an update under way leaves working.
        if name == "openHelp":
            self.open_page(HELP)
            return
        if name in ("openUpdate", "updateNow", "updateSkip", "updateCancel", "updatePage", "checkUpdates", "checkNow"):
            self.update_action(name, v)
            return
        if name == "previewPack":
            self.load_preview(v.get("id"), lambda path: pop.js("packPreview", v.get("id"), v.get("token"), self.art(path)),
                              file_list=v.get("group") == "files")
            return
        if name == "packsSeen":
            self.packs_seen(v.get("group"))
            return
        # The Launcher goes on while a pack downloads, and so do the tabs. All else waits.
        if self.catalog_busy and not (self.light and name in ("launch", "hide", "tab", "size", "footerSize")):
            return
        # An icon chosen on a Launcher tile waits only where a question comes first (ask_which), whose answer makes other apps.
        waits = name == "chooseIcon" and (not v.get("now") or getattr(added_apps().get(v.get("craft")), "ask", False))
        # Export and Remove are about the pack that is chosen now. Another one can be when the icon changes are done.
        then = {**v, "pack": target.id} if name in ("export", "remove") else v
        if (waits or name in AFTER_ICONS) and self.after_icons(lambda: self.action(name, then)):
            return
        if name == "select":
            self.select_pack(v.get("id"), v.get("group", "apps"))
            return
        if name == "reviewFiles":
            self.review_files(v.get("restore", False))
            return
        if name == "downloadPacks":
            self.download_packs(v.get("apps", False), v.get("files", False))
            return
        if name == "skipPacks":
            if self.catalog.prefs.get("offerPacks") is True:
                self.catalog.update(offerPacks=False)
                self.status = "Each icon pack downloads when you choose it in Manage Icons."
                self.render()
            return
        if name == "closeDownloads":
            if self.download_summary is not None:
                self.download_summary = None
                self.render()
            return
        if name == "tab":
            pop.switch(v["name"])
        elif name == "hide":
            pop.hide()
        elif name == "launch":
            # Also for an app that is hidden from the Launcher: its faint tile, which the eye shows, opens it.
            build = next((item for item in self.dev_builds if item.id == v.get("id")), None)
            entry = self.catalog.entries.get(v.get("id"))
            # A developer build that is a package has a menu entry, which would start it with other settings than
            # ArtCraft Launcher does.
            package = self.dev_packages.get(entry.file.name) if entry and entry.dev and not build else None
            # again: the page asks for one more window of an app that its tile would switch to.
            if (build or entry) and not v.get("again") and self.switch_to(build or entry):
                return
            if build or package:
                name = (build or entry).name
                try:
                    if build:
                        self.launch_dev_build(build)
                    else:
                        self.launch_dev_package(package, name)
                except OSError as exc:
                    # The Launcher follows what is there now, and says at its foot why nothing opened.
                    self.status = f"Couldn't open {name}: {reason(exc)}."
                    self.read_dev_builds()
                    self.render()
                    return
                pop.hide()
            elif entry:
                try:
                    entry.info.launch([], self.launch_context())
                except GLib.Error as exc:
                    # As above. An entry whose program is gone leaves the Launcher.
                    self.status = f"Couldn't open {entry.name}: {sentence(exc.message)}"
                    self.catalog.discover()
                    self.render()
                    return
                pop.hide()
        elif name == "changeHotkey" and not pop.modal:
            pop.modal, self.error_field = True, "keyError"
            pop.js("hotkey", dict(keys=KEYS, status=self.key_error, labels={"Option":"Alt", "Command":"Super"}))
        elif name == "saveKey":
            candidate = {k: v[k] for k in DEFAULT_KEY}
            try:
                if self.shortcut is None:
                    raise ValueError(self.key_error)
                self.shortcut.use(candidate)
                try:
                    self.catalog.update(hotkey=candidate)
                except OSError:
                    self.shortcut.use(p["hotkey"])
                    raise
                self.key_error = ""
            except (ValueError, GLib.Error, OSError) as exc:
                self.error(exc, "keyError")
                return
            pop.js("doneDialog", "hotkey")
            self.render()
        elif name == "review":
            self.review(v.get("restore", False), v.get("only"))
        elif name in ("size", "footerSize", "names", "appearance", "brand"):
            if name == "size":
                self.catalog.update(size=max(24,min(4096,int(v["value"]))))
            elif name == "footerSize":
                self.catalog.update(footerSize=foot_size(int(v["value"])))
            elif name == "names":
                self.catalog.update(names=bool(v["value"]))
            elif name == "appearance":
                order = ["Dark","Light","System"]
                self.catalog.update(theme=order[(order.index(p["theme"]) + 1) % len(order)])
            elif name == "brand" and v["color"] in COLORS and v["variant"] in ("light", "dark", "auto"):
                changes = dict(color=v["color"], variant=v["variant"])
                # A named Dark or Light icon brings its own color scheme. Match app theme follows the theme button.
                if v["variant"] != "auto":
                    changes["theme"] = v["variant"].capitalize()
                self.catalog.update(**changes)
            self.render()
        elif name == "editor":
            self.editor(v["mode"], target, v.get("group", "apps"))
        elif name in ("pickAssignment", "clearAssignment") and self.packs.known(v["craft"]):
            craft = v["craft"]
            if name == "clearAssignment":
                self.files.pop(craft, None)
                if self.lost.pop(craft, None) or self.lacking.pop(craft, None):
                    self.name_lost()
            else:
                path = self.choose_image(BT.ITEM_TITLE.format(item_label(craft)))
                if path:
                    self.assign(craft, path)
        elif name == "savePack":
            # Reading, converting and storing the artwork run on the worker, so the window keeps drawing.
            files = {item: art for item, art in self.files.items() if not item.startswith(SHARED)}
            unlisted = {item[1:]: art for item, art in self.files.items() if item.startswith(SHARED)}
            editing, group, names = self.editing, self.editing_group, dict(self.names)
            # A copy has no use for what its pack has lost.
            lost = dict(self.lost) if editing else {}

            def saved(key):
                self.packs.reload()
                self.select_personal(key, group)
                pop.js("doneDialog", "editor")
                # What the pack has lost stays in it until other artwork is chosen or its row is cleared.
                left = self.packs.all[key].left_out
                self.status = " ".join(filter(None, ("Icon pack saved.", left_out_text({**left["apps"], **left["files"]}))))
                if editing:
                    self.clean_artwork()
            self.catalog_operation("Saving the icon pack…", lambda: self.packs.save(
                v["name"], v["author"], files, editing, unlisted, False, names, lost), saved, "editorError")
        elif name == "chooseIcon" and v.get("craft") in CRAFT:
            if v.get("now"):
                # On a Launcher tile: into the applied pack and onto the app at once.
                self.ask_which(v["craft"], partial(self.pick_icon, v["craft"]))
                return
            # In a pack's preview: into the chosen pack, which Apply icons puts to use.
            pack = self.pack
            path = self.choose_image(BT.EDIT_TITLE.format(of(app_name(v["craft"])), pack.name if pack.personal else BT.IN_COPY.format(pack.short)))
            if path:
                self.editor("edit" if pack.personal else "customize")
                self.assign(v["craft"], path)
        elif name == "restoreIcon" and v.get("craft") in CRAFT:
            self.change_icon(v["craft"])
        elif name == "import":
            path = (self.choose_file("Import icon pack", Gtk.FileChooserAction.OPEN, ["*.zip"]) if v["zip"] else
                    self.choose_file("Import icon folder", Gtk.FileChooserAction.SELECT_FOLDER))
            if path:
                unused = []

                def imported(key):
                    self.packs.reload()
                    self.status = " ".join(filter(None, (self.take_import(key), unused_text(unused, self.packs.formats))))
                self.catalog_operation("Importing the icon pack…", lambda: self.packs.import_from(path, reload=False, unused=unused),
                                       imported)
        elif name == "export" and target.personal:
            path = self.choose_file("Export icon pack", Gtk.FileChooserAction.SAVE, ["*.zip"], target.name.replace("/", "-") + ".zip")
            if path:
                def exported(written):
                    left, others = {**written.left_out["apps"], **written.left_out["files"]}, self.others_lost(written)
                    # The editor, which the others' cause leads to, has no rows for apps that are not added.
                    note = left_out_text(dict.fromkeys([*left, *others], GONE) if others else left)
                    self.status = f"Exported {path.name}." + (" " + note if note else "")
                self.catalog_operation("Exporting the icon pack…", lambda: self.packs.export(target, path), exported)
        elif name == "remove" and target.id != DEFAULT_ID:
            self.remove_pack(target)
        # The rows of the Settings page. It does not show the lists, so the status line tells.
        elif name == "unhide":
            back = self.removed_packs()
            self.catalog.update(hidden=[])
            self.status = "1 pack is back on the lists." if back == 1 else f"{back} packs are back on the lists."
            self.render()
        elif name == "lookAgain":
            self.look_again()
        elif name == "switching":
            self.set_switching(bool(v.get("value")))
        elif name == "openAtLogin":
            self.set_login(bool(v.get("value")))
        elif name == "addFolder" and not pop.modal:
            self.folder()
        elif name == "hideApp":
            self.hide_app(v.get("key"))
        elif name == "showApp":
            self.show_app(v.get("key"))
        elif name == "renameApp" and not pop.modal:
            self.open_rename(v.get("key"))
        elif name == "nameApp" and pop.modal:
            self.name_app(v.get("key"), v.get("name"))
        # Icons beyond ArtCraft: the switch, Add app… and an added app's Remove….
        elif name == "beyond":
            self.set_beyond(v.get("value"))
        elif name == "addApp" and not pop.modal:
            self.add_from_list()
        elif name == "removeApp" and not pop.modal:
            self.remove_added(v.get("key"))
        elif name == "orderApps":
            self.order_apps(v.get("keys"))
        elif name == "resetOrder":
            self.reset_order()
        elif name == "devBuilds":
            if bool(v.get("value")) != self.dev_builds_shown():
                self.toggle_dev_builds()
        elif name == "devTag":
            if bool(v.get("value")) != self.dev_tag_shown():
                self.toggle_dev_tag()


if __name__ == "__main__":
    GLib.set_prgname("bettericon")
    if sys.argv[1:] == ["--version"]:
        print(VERSION)
    else:
        app = BetterIcon()
        code = app.run(sys.argv)
        # GApplication gives 0 once its main loop ran, also for a start that failed.
        raise SystemExit(code if app.start_error is None else 1)
