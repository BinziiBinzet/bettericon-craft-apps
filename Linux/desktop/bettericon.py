#!/usr/bin/env python3
"""BetterIcon's Linux desktop entry point."""
import errno
import hashlib
import json
from concurrent.futures import ThreadPoolExecutor
from functools import partial
import os
import re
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
from gi.repository import Gdk, GdkX11, Gio, GLib, Gtk


def start_failure(cause):
    """The message a start that fails ends with. No window is there for it to belong to."""
    dlg = Gtk.MessageDialog(message_type=Gtk.MessageType.ERROR, buttons=Gtk.ButtonsType.CLOSE, text="BetterIcon couldn’t start",
                            title="BetterIcon for ArtCraft", window_position=Gtk.WindowPosition.CENTER)
    dlg.format_secondary_text("Open BetterIcon again. If this message comes back, install BetterIcon again. Your settings, your packs "
                              f"and the icons you applied stay as they are.\n\nWhat went wrong: {cause.rstrip('.')}.")
    return dlg


crash_hook = sys.excepthook


def import_failed(kind, exc, trace):
    """A part that is missing or damaged, of the app or of the system, ends the start before there is an app to tell it."""
    crash_hook(kind, exc, trace)
    if sys.argv[1:] not in (["--quit"], ["--version"]) and Gdk.Display.get_default() is not None:
        start_failure(str(exc) or kind.__name__).run()


sys.excepthook = import_failed
gi.require_version("WebKit2", "4.1")

from catalog import (CRAFT, CUSTOM, DEFAULT_ID, DEFAULT_KEY, EXTRA_APPS, LEAD, MORE_CUSTOM, OPENING_PACK, PROJECT, VERSION,
                     Catalog, DesktopIcons, artcraft_apps, custom_key, is_program, locked, made_entry, other_apps, program_entries,
                     program_name, use_apps, use_custom, use_known_apps, write_entry,
                     developer_builds, developer_list, developer_packages, developer_root, developer_stamp,
                     launch_entries, load_json, log, reason, short_path, with_developer_builds)
from project_icons import ProjectIcons, ReviewChanged
import updates
import webp
from packs import (DAMAGED, FORMATS, GONE, LOST, MISSING, SHARED, UNNAMED, Packs, app_name, damaged_text, format_label,
                   item_label, left_out_text, row_files)
from shortcuts import KEYS, backend, label
from window import Popup

RES = Path(__file__).resolve().parent.parent
COLORS = ("clay", "copper", "mauve", "ochre", "sage", "slate", "stone", "teal", "grayscale", "contrast")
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
# The status line when there is nothing to report.
IDLE = "Changes are reviewed before they are applied."
# The guide that Help opens, beside each gear and at the right of the Settings page's foot.
HELP = PROJECT + "/blob/main/docs/HELP.md"
# How often GitHub is asked about BetterIcon's own updates, and how soon again after an answer that can't be used.
UPDATE_INTERVAL, UPDATE_RETRY = 4 * 3600, 15 * 60


class UT:
    """What the window says about BetterIcon's own updates: the Settings page, the dialog, and how an update goes."""
    TIP = "BetterIcon %s is available. Click to see what's new and to update."
    HINT = "Look for a newer version when BetterIcon starts and every few hours. Nothing is installed until you choose it."
    LATEST, OFFERED, SKIPPED = " You have the latest version.", " BetterIcon %s is available.", " You skipped BetterIcon %s."
    NOT_READY, UNREACHED = " BetterIcon %s is out, but can't be installed yet.", " The last check got no answer."
    ON, OFF = "BetterIcon checks for its own updates.", "BetterIcon no longer checks for its own updates."
    CHECK_NOW_HINT, CHECK_NOW_OFF = "Ask GitHub now instead of waiting for the next check.", "Turn on Check for BetterIcon updates to use this."
    CHECKING, NO_ANSWER = "Looking for a newer version of BetterIcon…", "GitHub didn't answer. Check your connection and try again."
    VERSION_HINT = "You have %s. See what's new, and update when you like."
    VERSION_SKIPPED = "You skipped this one. See what's new, and update when you like."
    HEADING, SINCE = "BetterIcon %s is available", "You have %s. What's new since your version:"
    GONE, NEWER = "BetterIcon %s is no longer offered", "BetterIcon %s has come out meanwhile, so this now offers that one."
    NOTES_LOADING, NOTES_FAILED = "Loading what's new…", "Couldn't load what's new. Read it on GitHub, or update anyway."
    NOTES_EMPTY = "This release has no list of what's new."
    NOW = "Update now"
    NOW_TIP = "Downloads BetterIcon %s, closes BetterIcon, installs it and opens it again. Your settings, packs and icons stay as they are."
    DOWNLOAD, DOWNLOAD_TIP = "Open download page", "Opens the page with BetterIcon %s in your browser."
    NOT_REPLACEABLE = "This copy wasn't set up by BetterIcon's installer, so it can't update itself."
    LATER, LATER_TIP, LATER_SKIPPED_TIP = "Later", "Closes this. Update available stays beside the version.", "Closes this. BetterIcon %s stays skipped."
    SKIP, SKIP_TIP = "Skip this update", "Hides Update available until a version after %s comes out. Settings still offers this one."
    UNSKIP, UNSKIP_TIP = "Stop skipping", "Closes this and shows Update available beside the version again."
    SKIP_DONE, SKIP_UNDONE = "Skipped BetterIcon %s. Settings still offers it.", "BetterIcon %s is offered again."
    CLOSE, CLOSE_TIP = "Close", "Closes this."
    CONNECTING, DOWNLOADING, DOWNLOADING_SOME = "Downloading BetterIcon %s…", "Downloading BetterIcon %s: %s of %s", "Downloading BetterIcon %s: %s"
    WAITING, INSTALLING = "Waiting for BetterIcon to finish with your icons…", "Installing BetterIcon %s. It closes and opens again by itself."
    SETUP_SLOW = "The installer hasn't finished yet. Keep waiting, or cancel: nothing has changed so far."
    DOWNLOAD_FAILED, TRY_AGAIN = "Couldn't download BetterIcon %s. %s", "Check your connection and try again."
    STILL_BUSY = "BetterIcon is still busy with your icons. Try again in a moment."
    INSTALL_FAILED, NOT_INSTALLED = "Couldn't install BetterIcon %s: %s You still have %s.", "its installer stopped"
    SETUP_STUCK = "The installer didn't finish, so you still have BetterIcon %s."
    UPDATED, NOT_UPDATED = "BetterIcon is now version %s.", "Couldn't install BetterIcon %s. You still have %s."


class BT:
    """What the window says about icons beyond ArtCraft's apps: the Windows app's words (BeyondTexts), with desktop entries
    for its shortcuts and the applications menu for its Start menu."""
    APPS_NONE = ("Add any app from your applications menu or Desktop, or any program file. It gets a tile in the "
                 "Launcher, and packs can have an icon for it and one for the files it opens.")
    SETTING_OFF = ("BetterIcon changes only ArtCraft apps. Turn this on to add other apps and to list the expanded icon "
                   "packs, which have icons for many of them.")
    TURNED_ON = "BetterIcon can now change the icons of other apps. Add one under Beyond ArtCraft."
    TURNED_ON_WITH = "Your added apps are back in BetterIcon. Apply your pack again to give them its icons."
    TURNED_OFF = "BetterIcon changes only ArtCraft apps again."
    OFF_TITLE, OFF_YES = "Turn off icons beyond ArtCraft?", "Turn off"
    OFF_MANY = ("BetterIcon gives {0}, and the files they open, the icons they came with and leaves them alone. Nothing is "
                "uninstalled, and BetterIcon remembers these apps for when you turn this on again.")
    OFF_ONE = ("BetterIcon gives {0}, and the files it opens, the icons they came with and leaves it alone. Nothing is "
               "uninstalled, and BetterIcon remembers this app for when you turn this on again.")
    TURNING_OFF = "Giving your added apps their own icons back…"
    ADD_TITLE, ADD_ACCEPT, ADD_TIP = "Add an app", "Add", "BetterIcon gives this app a tile in the Launcher and can change its icon."
    PICK = ("Choose the app to add. These are the apps in your applications menu and on your Desktop that BetterIcon does "
            "not change yet.")
    PICK_NONE = ("BetterIcon found no other app in your applications menu or on your Desktop. Choose program… adds one by "
                 "its program file. To look in one more folder, use Another applications folder in Settings.")
    SEARCH, SEARCH_TIP = "Search", "Type part of the app's name."
    ADDED = "Added {0}. Right-click its tile in the Launcher to choose an icon for it."
    NO_NAME = ("BetterIcon can't add “{0}”. It tells added apps apart by the letters A to Z and the digits in their names, "
               "and needs between 1 and 40 of them.")
    ALREADY_ADDED = "{0} is already one of your apps."
    ALREADY_ARTCRAFT = "{0} is one of ArtCraft's apps, which BetterIcon already changes."
    TOO_MANY = "BetterIcon keeps up to 64 added apps. Remove one first."
    REMOVE_TITLE, REMOVE_YES = "Remove {0} from BetterIcon?", "Remove"
    REMOVE_QUESTION = ("This does not uninstall {0}. BetterIcon only stops changing its icons: its desktop entries and the "
                       "files it opens get their own icons back, and it leaves BetterIcon's lists.")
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
    SAVING = "Saving icon for {0}…"
    APPLIED_ONE, APPLIED_MANY = "{0} now has the icon you chose.", "{0} now has the icon you chose, on {1} desktop entries."
    LEFT_ONE, LEFT_MANY = " 1 desktop entry was left as it is.", " {0} desktop entries were left as they are."
    NO_ENTRIES = "The icon is saved in {1}, but no desktop entry of {0} could be changed."
    OWN_PACK, COPY = "My icon pack", "{0} custom"
    OFFER_TITLE = "Icons for more of your apps"
    OFFER_ONE = ("{0} also has an icon for {1}, which is on this computer.\n\nAdd {1} to BetterIcon, so that it gets its "
                 "icon too? You can remove it again in Settings, under Beyond ArtCraft.")
    OFFER_MANY = ("{0} also has icons for other apps on this computer: {1}.\n\nAdd them to BetterIcon, so that they get "
                  "their icons too? You can remove any of them again in Settings, under Beyond ArtCraft.")
    OFFER_YES_ONE, OFFER_YES_MANY, OFFER_NO = "Add it", "Add them", "Not now"
    FOUND = "{0} found: {1} of ArtCraft's and {2} you added."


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
LEFT_AS_THEY_ARE = "Left as they are, because the pack’s artwork for them can’t be used: "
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


def some(items, most=6):
    """series for a list that can be long: its first six items and how many more there are."""
    items = list(items)
    return series(items) if len(items) <= most else ", ".join(items[:most]) + f" and {len(items) - most} more"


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

    def names(items):
        return series(items) if len(items) <= 3 else ", ".join(items[:3]) + f" and {len(items) - 3} more"
    causes = list(titles)
    parts += [f"Couldn’t download {names(titles[cause])}: {cause}." for cause in causes[:3]]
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


def unlisted_note(ready):
    """The review's paragraphs about the file types outside the list an app opens by default, each with every glob."""
    groups = {}
    for row in ready.values():
        if row.get("unlisted"):
            groups.setdefault(row["app"], set()).add(row["label"])
    return "".join(f"\n\n{app_name(app)} opens these other file types by default. Each icon changes for every file of "
                   f"that type in your account: {'; '.join(sorted(labels))}." for app, labels in sorted(groups.items()))


def previews_note(suffixes):
    """The review's paragraph about the file types GNOME Files shows previews for: up to five, then how many more."""
    if not suffixes:
        return ""
    named = ", ".join(suffixes[:5]) + f" and {len(suffixes) - 5} more" if len(suffixes) > 5 else series(suffixes)
    return "\n\nFiles shows previews instead of these icons for " + named + "."


class AddAppDialog(Gtk.Dialog):
    """The apps that can be added, to choose one from: every app a menu shows that BetterIcon does not change yet, by
    name, under a field that narrows the list as a name is typed. Choose program… at the left adds an app that is not
    listed by its program file: the dialog then answers PROGRAM."""
    PROGRAM = 1

    def __init__(self, parent, apps):
        super().__init__(title=BT.ADD_TITLE, transient_for=parent, modal=True)
        # A row's place among all the rows gives its app.
        self.names = list(apps)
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
        intro = Gtk.Label(label=BT.PICK if apps else BT.PICK_NONE, xalign=0, wrap=True, max_width_chars=50)
        self.search = Gtk.SearchEntry(placeholder_text=BT.SEARCH, activates_default=True)
        self.search.set_tooltip_text(BT.SEARCH_TIP)
        self.rows = Gtk.ListBox(selection_mode=Gtk.SelectionMode.SINGLE, activate_on_single_click=False)
        for name, info in apps.items():
            line = Gtk.Box(spacing=10, border_width=6)
            icon = info.get_icon()
            picture = (Gtk.Image.new_from_gicon(icon, Gtk.IconSize.LARGE_TOOLBAR) if icon is not None else
                       Gtk.Image.new_from_icon_name("application-x-executable", Gtk.IconSize.LARGE_TOOLBAR))
            picture.set_pixel_size(24)
            line.pack_start(picture, False, False, 0)
            line.pack_start(Gtk.Label(label=name, xalign=0), True, True, 0)
            row = Gtk.ListBoxRow()
            row.add(line)
            self.rows.add(row)
        self.rows.set_filter_func(self.fits)
        self.rows.connect("row-selected", lambda *_: self.ready())
        self.rows.connect("row-activated", lambda *_: self.response(Gtk.ResponseType.OK))
        self.search.connect("changed", self.narrowed)
        self.search.connect("key-press-event", self.arrow)
        scroll = Gtk.ScrolledWindow(shadow_type=Gtk.ShadowType.IN)
        scroll.add(self.rows)
        area.pack_start(intro, False, False, 0)
        area.pack_start(self.search, False, False, 0)
        area.pack_start(scroll, True, True, 0)
        area.show_all()
        self.ready()
        self.search.grab_focus()

    def fits(self, row):
        """Whether a row's app has what is typed in its name."""
        return self.search.get_text().strip().casefold() in self.names[row.get_index()].casefold()

    def listed(self):
        """The names the list shows now."""
        return [self.names[row.get_index()] for row in self.rows.get_children() if self.fits(row)]

    def chosen(self):
        """The name of the app that is selected, or None."""
        row = self.rows.get_selected_row()
        return self.names[row.get_index()] if row is not None and self.fits(row) else None

    def narrowed(self, *_):
        """What was typed narrows the list. The first app that is left is the one Return adds, as on Windows."""
        self.rows.invalidate_filter()
        shown = [row for row in self.rows.get_children() if self.fits(row)]
        if self.search.get_text().strip() and shown:
            self.rows.select_row(shown[0])
        elif self.rows.get_selected_row() is not None and self.chosen() is None:
            self.rows.unselect_all()
        self.ready()

    def ready(self):
        """Add works once an app is selected."""
        self.set_response_sensitive(Gtk.ResponseType.OK, self.chosen() is not None)

    def arrow(self, _, event):
        """Down in the search field goes on in the list."""
        if event.keyval != Gdk.KEY_Down:
            return False
        row = self.rows.get_selected_row() or next((row for row in self.rows.get_children() if self.fits(row)), None)
        if row is not None:
            self.rows.select_row(row)
            row.grab_focus()
        return True


class BetterIcon(Gtk.Application):
    def __init__(self):
        super().__init__(application_id="com.omegadarling.BetterIcon", flags=Gio.ApplicationFlags.HANDLES_COMMAND_LINE)
        self.status = IDLE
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
        self.catalog_busy = False
        self.worker = ThreadPoolExecutor(max_workers=1)
        self.pack_check_timer = None
        self.pack_check_active = self.pack_check_again = False
        self.pack_check = None
        self.pack_refresh_generation = 0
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
        # GNOME's own interface settings, when that schema is installed. Files follows its icon theme.
        self.interface = None
        self.reconcile_timer = 0
        self.reconcile_reasons = []
        # When the last check started, so the periodic one runs only after half an hour without any.
        self.last_check = time.monotonic()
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
        # The keys of the Launcher's tiles in the user's order, the hidden ones too, as the last render had them.
        self.tile_keys, self.usual_keys = [], []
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
        # Before anything reads the apps: the further apps of ArtCraft Launcher's catalog and of main's list, which the
        # helper is told too. Then the apps the user added, while icons beyond ArtCraft are on.
        use_known_apps(self.catalog.data)
        use_custom(self.added_names() if self.beyond_on() else ())
        # Asked before this start saves anything: no earlier BetterIcon left preferences, data or an installation.
        new = self.catalog.new_installation()
        self.packs = Packs(RES, self.catalog.data)
        self.packs.expanded = self.beyond_on()
        changes = {} if self.catalog.prefs.get("appliedPack") else dict(appliedPack=self.catalog.applied_at_start())
        if new:
            # A new installation offers once, in its window, to download every pack. An upgraded one never does.
            changes["offerPacks"] = True
        if changes:
            self.keep(**changes)
        self.migrate_pack_selections()
        self.icons = DesktopIcons(self.catalog.data)
        self.projects = ProjectIcons(self.catalog.data, self.packs.formats)
        self.popup = Popup(self, self.catalog, RES, self.action, self.error)
        # ArtCraft Launcher installs and removes developer builds at any time: its list is looked at before the window shows.
        self.popup.before_show = self.show_current_dev_builds
        self.tray = Gtk.StatusIcon()
        self.tray.set_title("BetterIcon for ArtCraft")
        self.tray.set_tooltip_text("BetterIcon for ArtCraft")
        self.tray.connect("activate", self.tray_click)
        self.tray.connect("popup-menu", self.menu)
        self.tray.set_visible(True)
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
            # Also after a start that failed. An open editor, review or file chooser is finished first; a message isn't
            # waited for.
            if self.popup is None or self.update_closing or not self.popup.modal and (self.message is not None or not self.popup.native):
                if self.message is not None:
                    self.message.response(Gtk.ResponseType.CLOSE)
                self.quit()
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
        self.worker.shutdown(wait=False, cancel_futures=True)
        self.hover_worker.shutdown(wait=False, cancel_futures=True)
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
        """Save preferences while BetterIcon starts. Where they can't be saved, as on a full disk, they still count until
        it quits."""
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
            self.status = note if self.status in ("", IDLE) else f"{self.status} {note}"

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
            if not self.popup.win.get_visible():
                # After a start in the tray there is no window to center it on.
                dlg.set_position(Gtk.WindowPosition.CENTER)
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
        """What a check did to BetterIcon's desktop entries, to the file types of newly installed apps, and to the file
        types whose ArtCraft app stopped (lost) or started again (back) opening them by default, for the status line,
        or ''. reload: the MIME data changed, so an open Files window needs F5."""
        notes = []
        if synced is not None and synced.updated:
            notes.append(f"App entries brought up to date after app updates: {series(synced.updated)}.")
        if synced is not None and synced.removed:
            notes.append(f"App entries removed with their apps: {series(synced.removed)}.")
        if synced is not None and synced.unthemed:
            many = len(synced.unthemed) > 1
            notes.append(f"An update replaced the app {'entries' if many else 'entry'} of {series(synced.unthemed)}. "
                         "Apply icons again to change " + ("them." if many else "it."))
        if synced is not None and synced.themed:
            notes.append(f"Newly installed apps given the applied icon pack: {series(synced.themed)}.")
        if synced is not None and getattr(synced, "placed", None):
            # Launchers put on the Desktop, and entries that appear in a folder added in the tray menu.
            notes.append(f"New desktop entries given the applied icon pack: {series(synced.placed)}.")
        if added:
            notes.append(f"File types of newly installed apps given the applied file icons: {', '.join(added)}." +
                         (" In an open Files window, press F5 to see them." if reload else ""))
        if lost:
            notes.append(f"File types whose ArtCraft app no longer opens them by default lost the pack’s icon: "
                         f"{'; '.join(lost)}. They get it back once that app opens them by default again.")
        if back:
            notes.append(f"File types their ArtCraft app opens by default again got the pack’s icon back: "
                         f"{'; '.join(back)}.")
        if (lost or back) and reload and not added:
            notes.append("In an open Files window, press F5 to see the change.")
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
        if self.reviewing or self.popup.native:
            # A review or another dialog is open. The check waits until it closes, so it cannot change an entry between
            # the review and its Apply or Restore, and an app installed meanwhile gets what the user chose.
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
        try:
            job = self.worker.submit(self.projects.reconcile, themes, art, self.fresh())
        except RuntimeError:
            # The app is quitting.
            return False
        job.add_done_callback(lambda future: GLib.idle_add(self.finish_reconcile, future))
        log(f"BetterIcon: checking file icons after {', '.join(reasons)}; icon theme {gtk or 'unset'} in GTK settings, "
            f"{gnome or 'none'} in GNOME settings.")
        return False

    def finish_reconcile(self, future):
        if future.cancelled():
            return False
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
        if synced is not None and synced.changed:
            # The Launcher shows the entries as they are now.
            self.catalog.discover()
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
        elif synced is not None and synced.changed and self.popup.ready:
            self.render()
        return False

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
            solved, self.status = self.after_unread("") or IDLE, self.after_unread(message)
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
        """Before the window or the tray menu opens: the Launcher follows the developer builds ArtCraft Launcher has now."""
        if developer_stamp(developer_root()) == self.dev_stamp:
            return
        # A build the launcher installed as a package is known by its menu entry, so the entries are looked for again.
        self.catalog.discover()
        self.read_dev_builds()
        if self.popup.ready:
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
    # developer build apart from its stable app. ----
    @staticmethod
    def app_key(name, dev=False):
        return ("dev:" if dev else "") + (name or "").strip()

    @staticmethod
    def app_title(key):
        return key[4:] + " (developer build)" if key.startswith("dev:") else key

    def launcher_names(self, pref):
        saved = self.catalog.prefs.get(pref)
        return [key for key in saved if isinstance(key, str)] if isinstance(saved, list) else []

    def hide_app(self, key):
        if not key:
            return
        hidden = self.launcher_names("hiddenApps")
        changes = {}
        # Where there is an order of the user's own, it names every app: this one keeps the place it has now.
        if self.launcher_names("appOrder"):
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
        hidden = self.launcher_names("hiddenApps")
        kept = [name for name in hidden if name.casefold() != key.casefold()]
        if len(kept) == len(hidden):
            return
        changes = dict(hiddenApps=kept)
        # An order that 1.36 or earlier saved leaves the hidden apps out. They come back at the places the eye shows.
        if self.launcher_names("appOrder"):
            changes["appOrder"] = self.place_shown(self.saved_order(self.usual_keys) + self.tile_keys, [])
        self.catalog.update(**changes)
        self.status = f"{self.app_title(key)} is back in the Launcher."
        self.render()

    def order_apps(self, keys):
        """The page sends the apps it shows, in their new order. The hidden ones keep their places among them."""
        shown = [key for key in keys if isinstance(key, str) and key] if isinstance(keys, list) else []
        keys = self.place_shown(self.saved_order(self.usual_keys) + self.tile_keys, shown) if shown else []
        if not keys or keys == self.launcher_names("appOrder"):
            return
        self.catalog.update(appOrder=keys)
        self.status = "The Launcher keeps your order. Settings resets it."
        self.render()

    def reset_order(self):
        if not self.launcher_names("appOrder"):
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
        self.status = f"{name} closed as soon as it started."
        self.render()
        self.tell(f"{name} did not stay open", "It closed as soon as it started. Open it from ArtCraft Launcher to see why.")
        return False

    def tell(self, title, details):
        """A message for something the Launcher tab has no line for, such as a developer build that would not open."""
        dlg = Gtk.MessageDialog(transient_for=self.popup.win, modal=True, message_type=Gtk.MessageType.WARNING,
                                buttons=Gtk.ButtonsType.OK, text=title)
        dlg.format_secondary_text(details)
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
        # The page keeps what an address showed, so a file that was repaired or replaced gets another.
        try:
            changed = os.stat(path).st_mtime_ns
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
        """The saved order. One that 1.36 or earlier saved leaves out the apps that were hidden at the time: each takes its
        place after the app that usually comes before it, or the eye would show them all at the end. It is saved along
        with the next choice."""
        order = [key for key in self.launcher_names("appOrder") if key]
        if not order:
            return order
        named, hidden, before = {key.casefold() for key in order}, {key.casefold() for key in self.launcher_names("hiddenApps")}, None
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
        """What the last check found, as the switch's line ends with it. Empty while the checks are off or none has ended."""
        v = updates.version_text(self.app_update["version"]) if self.app_update else ""
        return "" if not self.checks_updates() or self.update_reached is None else UT.UNREACHED if self.update_reached is False else \
            UT.LATEST if not self.app_update else \
            (UT.NOT_READY if not self.app_update["sha256"] else UT.SKIPPED if self.update_skipped() else UT.OFFERED) % v

    def update_settings(self):
        """What the Settings page says about updates. Check now works while the checks are on, and while a question is
        under way it says so."""
        on, v = self.checks_updates(), updates.version_text(self.app_update["version"]) if self.app_update else ""
        row = dict(on=on, hint=UT.HINT + self.update_found(), checkNowHint=UT.CHECK_NOW_HINT if on else UT.CHECK_NOW_OFF,
                   checking=self.update_checking, checkable=self.releases is not None)
        if self.update_ready():
            row["version"] = "BetterIcon " + v
            row["versionHint"] = UT.VERSION_SKIPPED if self.update_skipped() else UT.VERSION_HINT % VERSION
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
                self.status = self.update_found().strip() if reached else UT.NO_ANSWER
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
        self.popup.js("updateDialog", None)

    def update_closed(self):
        """The page closed the dialog: Later, Close or Escape. An update under way can't be closed so; it stops all the
        same."""
        self.update_open = False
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
            if self.catalog_busy or self.reviewing or self.download_progress is not None:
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
        apps, originals = [], {}
        # The Launcher shows the pack that was last applied, never the one being browsed.
        # The artwork recorded at Apply stays in use after the pack is edited, updated or removed.
        applied = self.packs.all.get(p.get("appliedPack"))
        applied_icons = applied.icons if applied and applied.status != "Download" else {}
        recorded = p.get("appliedArt") or {}
        own = {}
        for entry in self.catalog.entries.values():
            own[entry.id] = self.system_icon(entry, records)
            originals.setdefault(entry.craft, own[entry.id])
        # Copies of one entry, such as a menu entry and the same entry on the Desktop, share one tile. The developer
        # builds ArtCraft Launcher unpacked have no entry: each gets a tile where its name falls.
        # Hidden on the Settings page, developer builds leave the Launcher: the unpacked ones, and the menu entries of the
        # ones that are packages.
        with_dev = self.dev_builds_shown()
        listed = [entry for entry in launch_entries(list(self.catalog.entries.values())) if with_dev or not entry.dev]
        for entry in with_developer_builds(listed, self.dev_builds if with_dev else []):
            if not hasattr(entry, "info"):
                # A developer build looks like its app: the applied pack's artwork for it, or its own picture with the
                # original icons, and while every entry of the stable app was given its own icon back.
                art = None
                stable = [e.id for e in self.catalog.entries.values() if e.craft == entry.craft and not e.dev]
                kept = bool(stable) and all(key in (p.get("restored") or []) for key in stable)
                if p.get("appliedPack") != DEFAULT_ID and entry.craft and not kept:
                    saved = recorded.get(entry.craft)
                    art = Path(saved) if saved and Path(saved).is_file() else applied_icons.get(entry.craft)
                apps.append(dict(id=entry.id, name=entry.name, craft=entry.craft, dev=True, key=self.app_key(entry.name, True),
                                 hint=f"{entry.name}\nDeveloper build {entry.version}",
                                 image=self.art(art or entry.badge or self.generic_icon())))
                continue
            original = own[entry.id]
            art = None
            # An app the user added shows the applied pack's artwork once BetterIcon has changed its entry: adding it
            # changes nothing, and until an Apply or an icon chosen for it the tile shows the icon the app has.
            given = entry.craft not in CUSTOM or str(entry.target) in records
            if p.get("appliedPack") != DEFAULT_ID and entry.id not in (p.get("restored") or []) and given:
                saved = recorded.get(entry.craft)
                art = Path(saved) if saved and Path(saved).is_file() else applied_icons.get(entry.craft)
                # When the pack's artwork is not on this computer, the entry's own icon is the one that was applied.
                art = art or self.system_icon(entry)
            apps.append(dict(id=entry.id, name=entry.name, craft=entry.craft, hint=str(entry.file), dev=entry.dev,
                             key=self.app_key(entry.name, entry.dev), image=self.art(art or original),
                             # An added app's tile restores its own icon, and can leave BetterIcon again.
                             **({"added": True} if entry.craft in CUSTOM else {})))
        # Every tile takes the user's order, the hidden ones too: the page shows them, faintly, while the Launcher's eye
        # is open. An app the order does not name, such as one installed since, follows those it names, in its usual
        # place among such.
        found = sum(1 for tile in apps if not tile.get("dev"))
        hidden_apps, app_order = self.launcher_names("hiddenApps"), self.launcher_names("appOrder")
        gone = {key.casefold() for key in hidden_apps}
        self.usual_keys = [tile["key"] for tile in apps]
        order = self.saved_order(self.usual_keys)
        place = {}
        for index, key in enumerate(order):
            place.setdefault(key.casefold(), index)
        apps = sorted(apps, key=lambda tile: place.get(tile["key"].casefold(), len(order)))
        for tile in apps:
            tile["hidden"] = tile["key"].casefold() in gone
        self.tile_keys = [tile["key"] for tile in apps]
        # ArtCraft Launcher leads the pack's icons when the pack draws it.
        drawn = sorted((originals if pack.id == DEFAULT_ID else pack.icons).items(), key=lambda item: (item[0] != LEAD, item[0]))
        preview = [dict(id=k, name=app_name(k), craft=k, image=self.art(v), **({"added": True} if k in CUSTOM else {}))
                   for k, v in drawn]
        choices = sorted((x for x in self.packs.all.values() if x.id not in p["hidden"] and self.shows(x)), key=lambda x: x.order)
        file_pack = self.file_pack
        tiles = [dict(name=t["name"], hint=t["hint"], image=self.art(t["path"])) for t in self.packs.file_tiles(file_pack)]
        state = dict(filePack=file_pack.model(), fileCount=len(self.packs.file_art(file_pack)), filePreview=tiles,
                     theme=THEMES[color]["dark" if dark else "light"],
                     prefs=p, pack=pack.model(), packs=[x.model() for x in choices], apps=apps,
                     packUpdateCount=self.pack_check["count"] if self.pack_check else 0,
                     preview=preview, brands=brands, dark=dark, maxSize=4096, version=VERSION, projectURL=PROJECT,
                     status=self.shown_status(), shortcut=label(p["hotkey"]) + (" (unavailable)" if self.key_error else ""),
                     emptyMessage="No ArtCraft apps found. Open Settings to look again or to add an applications folder.",
                     # Update available beside the version, while a newer release is offered.
                     appUpdate=dict(offered=self.update_ready() and not self.update_skipped(),
                                    tip=UT.TIP % (updates.version_text(self.app_update["version"]) if self.app_update else "")),
                     # What the Settings page shows: how many apps and packs there are, the two developer build
                     # switches while a developer build is installed, and the row for another applications folder.
                     settings=dict(apps=found, ordered=bool(app_order), updates=self.update_settings(),
                                   packs=sum(1 for choice in choices if choice.id != DEFAULT_ID),
                                   devBuilds=dict(shown=with_dev, tag=self.dev_tag_shown()) if self.has_dev_builds() else None,
                                   folder=dict(name="Another applications folder",
                                               hint="Also look for ArtCraft apps' desktop entries in a folder you choose."),
                                   # Icons beyond ArtCraft: the switch, and while it is on the apps the user added.
                                   beyond=dict(on=self.beyond_on(), none=BT.APPS_NONE,
                                               apps=[dict(key=key, name=name) for key, name in CUSTOM.items()])))
        # The count line when the file type pack also draws file types outside the list, as on the Mac: the page then
        # names them and offers Apply file icons also for a pack of such art alone, for an app without listed formats.
        summary = self.packs.file_summary(file_pack)
        if summary:
            state["fileSummary"] = summary
        # The offer a new installation makes once, under the tabs, and then how the downloads it started go, until the
        # user closes the outcome. The page shows both as on the Mac.
        offer = self.download_offer()
        if offer:
            state["downloadOffer"] = offer
        line = self.download_progress or self.download_summary
        if line:
            state["downloads"] = dict(line=line, done=self.download_progress is None)
        self.popup.js("update", state)

    def shown_status(self):
        """The status line as shown: the latest news, then the progress or the outcome of the offer's downloads."""
        return " ".join(part for part in (self.status, self.download_progress or self.download_summary or "") if part)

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
        if not self.popup.ready:
            return
        if self.catalog_busy:
            self.popup.js("showError", "status", self.shown_status())
        else:
            self.render()

    def run_downloads(self, keys):
        """Download these packs through the helper's acquire, one at a time on a thread of their own, as on the Mac, so
        refreshing the list, choosing a pack, importing, saving and Apply start at once while a pack downloads. A pack
        the user chose meanwhile is not fetched again (see Packs.acquire). A pack that fails is skipped and downloads
        when it is chosen later. When GitHub cannot be reached at all, the downloads end at once with one plain
        sentence. The thread does not hold up a quit: the packs not downloaded yet stay saved for the next start."""
        self.downloading, self.download_summary = True, None
        total = len(keys)
        titles = {key: self.packs.all[key].model()["title"] if key in self.packs.all else key for key in keys}
        if self.status == IDLE:
            self.status = ""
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
                    # Only this pack's row: other packs may have been chosen and downloaded meanwhile.
                    self.packs.use_rows(rows, [key])
                    self.prune_packs([key])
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
        # The Settings page follows the developer builds there are now.
        self.show_current_dev_builds()
        menu = self.tray_menu = Gtk.Menu()
        # What the menu held beyond these is on the Settings page, which the window shows.
        choices = [("Open Launcher", lambda: self.popup.open()), ("Manage Icons…", lambda: self.popup.open("manage")),
                   ("Settings…", self.popup.open_settings), None, ("Exit BetterIcon", self.safe_quit)]
        # What each item does, shown when the pointer rests on it.
        tips = {
            "Open Launcher": "Open the Launcher with your installed ArtCraft apps.",
            "Manage Icons…": "Choose icon packs for your apps and files, apply them, or put the original icons back.",
            "Settings…": "The Launcher shortcut, refreshing your apps and icon packs, and more.",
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
        self.count_new_packs()
        return GLib.SOURCE_CONTINUE

    def count_new_packs(self):
        """Ask GitHub, on a thread, how many packs in the lists are new or updated."""
        if self.catalog_busy or self.pack_check_active:
            return
        self.pack_check_active, self.pack_check_again = True, False
        generation = self.pack_refresh_generation

        def complete(result, error=None):
            self.pack_check_active = False
            if self.pack_check_again and self.pack_check_timer is not None:
                # The switch for icons beyond ArtCraft was turned meanwhile, and with it which packs count.
                self.count_new_packs()
                return GLib.SOURCE_REMOVE
            if self.pack_check_timer is None or generation != self.pack_refresh_generation:
                return GLib.SOURCE_REMOVE
            if error is not None:
                log("BetterIcon pack update check:", error)
            else:
                self.pack_check = result
                self.popup.js("packUpdateCount", result["count"])
                # The check keeps main's lists of apps and file types too. A new app is then found without a refresh.
                if self.use_lists() and not self.catalog_busy:
                    self.relist()
                    self.catalog.discover()
                    self.render()
            return GLib.SOURCE_REMOVE

        def check(previous):
            try:
                result = self.packs.check_updates(previous)
            except (OSError, ValueError) as exc:
                GLib.idle_add(complete, None, str(exc))
            else:
                GLib.idle_add(complete, result)

        # A metadata request can still be waiting for GitHub when the tray app quits.
        Thread(target=check, args=(self.pack_check,), daemon=True).start()

    def backstop(self):
        """After half an hour without a check, one runs anyway, for changes no folder watch reports, such as an entry in
        a subfolder of an applications folder, on the Desktop or in a folder added in the tray menu. Its timer looks
        every minute, so the check follows half an hour after the last one began, whenever in the pack check's cycle
        that was, and not sooner."""
        if not self.reconcile_timer and time.monotonic() - self.last_check >= PACK_CHECK_INTERVAL:
            self.reconcile_files("the periodic check")
        return GLib.SOURCE_CONTINUE

    def refresh_packs(self):
        def work():
            try:
                return self.packs.run("refresh")
            except (OSError, ValueError) as exc:
                raise ValueError(network_failure("Couldn’t refresh the icon packs", exc, "refresh")) from exc
        self.catalog_operation("Refreshing available icon packs…", work,
                               lambda rows: self.finish_catalog(rows, "Available icon packs refreshed."))

    def finish_catalog(self, rows, message):
        # A refresh keeps main's lists of apps and file types: the pack list it read already has their art.
        if self.use_lists():
            self.catalog.discover()
        self.packs.use_catalog(rows)
        self.migrate_pack_selections()
        self.pack_refresh_generation += 1
        self.pack_check = None
        self.status = message
        # A refresh shows that GitHub can be reached, so try again for a chosen pack that is not here yet.
        GLib.idle_add(self.restore_chosen_packs)

    def restore_chosen_packs(self):
        """Download the chosen packs again when they are not on the computer.

        A build that carried every pack kept them inside the app. After an upgrade the choices are
        still saved, so they are fetched once and the app opens as it was left. A failure is not
        shown as an error: the choices stay saved, and the next start or pack refresh tries again.
        """
        prefs, wanted = self.catalog.prefs, []
        for key, files in ((prefs.get("selected"), False), (prefs.get("fileSelected"), True)):
            pack = self.packs.all.get(key)
            if (pack and pack.status == "Download" and key not in wanted and self.shows(pack)
                    and (pack.can_files if files else pack.can_apps and key != OPENING_PACK)):
                wanted.append(key)
        if not wanted or self.catalog_busy:
            return False
        self.catalog_busy = True
        self.popup.js("busy", "Downloading " + self.packs.all[wanted[0]].model()["title"] + "…")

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
                    # Only these packs' rows: the offer's downloads may have brought others meanwhile.
                    self.packs.use_rows(rows, wanted)
                    self.prune_packs(wanted)
                if failed:
                    self.status = self.after_unread("Couldn’t download your chosen icon pack. "
                                                    "BetterIcon will try again the next time it starts.")
            except Exception as exc:
                log("BetterIcon chosen pack download:", exc)
            finally:
                self.catalog_busy = False
                self.popup.js("busy", "")
                self.render()
            return False
        self.worker.submit(work).add_done_callback(lambda future: GLib.idle_add(complete, future))
        return False

    def prune_packs(self, keys):
        """After the list a download returned is in use (use_rows): have the earlier downloads of those packs removed.
        It is queued on the worker once no review or other dialog is open, in turn with Apply and the other work that
        reads pack files, so work that started with the earlier list has finished by then. A failure changes nothing
        for the user; it is logged."""
        if self.reviewing or self.popup.native:
            # A review or another dialog is open, and what the user confirms there names the files of the earlier
            # download. Asked again once it has closed: its Apply is then done (app icons) or already on the worker
            # ahead of this (file icons).
            GLib.timeout_add(RECONCILE_DELAY, self.prune_packs, list(keys))
            return False

        def work():
            for key, cause in self.packs.prune(keys).items():
                log(f"BetterIcon: an earlier download of {key} could not be removed:", cause)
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
        if self.catalog_busy or self.downloading or self.reviewing or self.popup.native:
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
        can't be read, nothing is deleted. It runs on the worker, in turn with saves and file icon work. A failure is
        logged and changes nothing for the user."""
        def work():
            try:
                if self.catalog.lost():
                    raise ValueError("what the settings that couldn't be read name is not known")
                applied = [*self.icons.named(self.catalog.prefs.get("folders") or []), self.projects.named()]
                # Read last: what was applied or opened since this was queued counts too.
                gone = self.packs.clean([*applied, json.dumps(self.catalog.prefs), *map(str, list(self.files.values()))])
            except Exception as exc:  # noqa: BLE001 - the removal is a courtesy: nothing depends on it
                log("BetterIcon: artwork no pack uses any more is kept:", reason(exc))
            else:
                if gone:
                    log(f"BetterIcon: deleted {plural(gone, 'image')} no pack uses any more.")
        try:
            self.worker.submit(work)
        except RuntimeError:
            # BetterIcon is quitting. The next start asks again.
            pass

    def verify_chosen_packs(self):
        """Read the files of the chosen and applied packs that are on this computer in full, on the worker, as a selection
        does, then take the list again on the main thread, so an item whose file is damaged behind a valid header gives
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
                self.packs.use_catalog(self.packs.rows)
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
        for key in ("selected", "fileSelected", "appliedPack"):
            current = self.packs.previous_ids.get(self.catalog.prefs.get(key))
            if current:
                changes[key] = current
        # An app icon pack saved as the file choice by an earlier version gives way to the original file icons.
        chosen = self.packs.all.get(changes.get("fileSelected", self.catalog.prefs.get("fileSelected")))
        if chosen and not chosen.can_files:
            changes["fileSelected"] = DEFAULT_ID
        if changes:
            self.keep(**changes)

    def catalog_operation(self, message, work, done, field=None):
        """Run work on the worker while the window shows message, then done(result) on the main thread. An error
        shows in field, the status line by default."""
        if self.catalog_busy:
            return
        self.catalog_busy = True
        self.popup.js("busy", message)
        def complete(future):
            try:
                done(future.result())
            except Exception as exc:
                self.error(exc, field)
            finally:
                self.catalog_busy = False
                self.popup.js("busy", "")
                self.render()
            return False
        self.worker.submit(work).add_done_callback(lambda future: GLib.idle_add(complete, future))

    def select_pack(self, key, group):
        pack = self.packs.all.get(key)
        if not pack or not (pack.can_files if group == "files" else pack.can_apps):
            return
        download, title = pack.status in ("Download", "Update available"), pack.model()["title"]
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
                GLib.idle_add(self.popup.js, "busy", "Loading " + title + "…")
            row = next((row for row in (rows if rows is not None else self.packs.rows) if row["ID"] == key), None)
            rebuilt, remedy = None, ""
            if row is not None:
                # Each file is decoded in full here, off the main thread, so the choice of each item's file, made
                # again below and in done, gives way to the next file where one fails. Nothing is converted or
                # written yet: Apply icons makes the PNG copies of the icons it applies, on the worker.
                self.packs.verify([row])
                if rows is None and self.packs.incomplete(row):
                    # Downloaded artwork was damaged since: the damaged files are fetched again and the others stay.
                    GLib.idle_add(self.popup.js, "busy", "Repairing " + title + "…")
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
                # Only this pack's row: the offer's downloads may have brought others meanwhile.
                self.packs.use_rows(rows, [key])
                self.prune_packs([key])
            elif rebuilt is not None:
                # verify judged only this pack's files, so only this pack is built again, as the worker built it.
                self.packs.use_pack(rebuilt)
            chosen = self.packs.all.get(key, pack)
            if group == "files":
                self.catalog.update(fileSelected=key)
                self.status = "Original file icons selected." if key == DEFAULT_ID else "File type icon pack selected."
            else:
                self.catalog.update(selected=key)
                self.status = "App icon pack selected."
            # The items none of whose files can be used, with the cause of the first and what repairs it.
            note = left_out_text(chosen.left_out.get(group, {}))
            if note:
                self.status = " ".join(filter(None, (self.status, note, remedy)))
        self.catalog_operation(("Downloading " if download else "Loading ") + title + "…", work, done)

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

    def review_files(self, restore, attempt=0):
        """Apply file icons, or Restore them with restore, through a review. Apply writes only the file types the review
        listed: when another program changes a default app, or an update changes a type's globs, while the review is
        open, Apply writes nothing and the review is shown again, with what would change now, up to three times. With
        icons beyond ArtCraft on, Apply first offers the apps on this computer that the pack has art for and that are not
        added yet."""
        if not restore and attempt == 0:
            self.offer_added(self.file_pack)
        pack = self.file_pack
        restore = restore or pack.id == DEFAULT_ID
        ready = {}
        listed = []
        if restore:
            # Also offered while a registration of BetterIcon's own is there but its record is gone.
            changes, skipped = self.projects.restorable(), []
            listed = changes
        else:
            ready, skipped = self.projects.targets(pack.documents, pack.app_files, unlisted=pack.unlisted, lost=pack.lost)
            listed = sorted({row["label"] for row in ready.values() if not row.get("unlisted")})
            changes = listed + sorted({row["label"] for row in ready.values() if row.get("unlisted")})
        if not changes:
            self.status = ("No file icons to restore." if restore else " ".join(filter(None, (
                "No file types to change. A common file type changes while an ArtCraft app opens it by default.",
                left_out_text(pack.left_out["files"])))))
            self.render()
            return
        # A file type outside the list is named with every glob that gives it: its icon changes for all of its files.
        details = (", ".join(listed) + unlisted_note(ready)).lstrip("\n")
        if skipped:
            details += "\n\nLeft alone, because another app opens them: " + ", ".join(skipped)
        if not restore and pack.left_out["files"]:
            details += "\n\n" + LEFT_AS_THEY_ARE + ", ".join(pack.left_out["files"])
        # previewed() reads GSettings, so it runs here on the main thread.
        note = previews_note(self.projects.previewed(ready)) if ready else ""
        if not self.confirm("Restore original file icons?" if restore else "Apply file icons?", details,
                            "Restore" if restore else "Apply", note, plural(len(changes), "file type")):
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
                    GLib.idle_add(self.review_files, restore, attempt + 1)
                else:
                    self.status = "The file types kept changing while you reviewed them. Review the changes again."
                return
            # Which pack the file icons came from, so a later check can give such file types that pack's icons.
            self.catalog.update(fileApplied=None if restore else pack.id)
            self.finish_files(result, restore, changes)
        self.catalog_operation("Restoring file icons…" if restore else "Applying file icons…", work, done)

    def finish_files(self, result, restore, changes):
        """The status after Apply or Restore, with what GTK 3 draws now under the icon themes in use."""
        # (sentence, whether a later check can find it solved)
        parts = [(("Original file icons restored. " if restore else "File icons applied. ") +
                  plural(len(changes), "file type") + ".", False)]
        kept = {}
        if restore:
            parts.append((" In an open Files window, press F5 to see the change.", False))
        else:
            if result.reload:
                parts.append((" In an open Files window, press F5 to see them.", False))
            # When a check on the worker changed the files again after Apply, the next check looks at them.
            current = self.files_current(result)
            self.files_check_due = not current
            kept = self.check_files(result) if current else {}
            parts += [(f" The {theme} icon theme keeps its own icons for {', '.join(suffixes)}.", True)
                      for theme, suffixes in kept.items() if suffixes]
            if result.overridden:
                parts.append((" " + ", ".join(self.file_labels(result.overridden, result.types)) +
                              " keep the icon another app registered for them.", False))
            if result.nosvg:
                parts.append((" This computer can’t draw SVG icons, so your icon theme may keep its own file icons.", False))
        if result.preserved:
            parts.append((f" {plural(result.preserved, 'icon file')} changed outside BetterIcon "
                          f"{'was' if result.preserved == 1 else 'were'} left in place.", False))
        if result.stuck:
            parts.append((f" {plural(result.stuck, 'icon file')} BetterIcon may not delete "
                          f"{'was' if result.stuck == 1 else 'were'} left in place. It tries again at its next check.",
                          False))
        if result.failed:
            parts.append((" " + self.failed_note(result.failed), True))
        if result.spared:
            parts.append((" " + self.spared_note(result.spared), False))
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
            self.quit()

    def use_lists(self):
        """The apps and file types beyond BetterIcon's own: those of ArtCraft Launcher's catalog, and those main's lists
        add as the helper last kept them, at a refresh or the update check. True when either changed."""
        apps = use_known_apps(self.catalog.data)
        return self.packs.use_published_formats() or apps

    def relist(self):
        """The helper's pack list again, now told of the apps and file types: their art is in it."""
        try:
            self.packs.use_catalog(self.packs.run("list"))
        except (OSError, ValueError) as exc:
            log("BetterIcon pack list:", exc)

    def refresh(self, tell=False):
        # ArtCraft may have added an app. The pack list reads it as soon as its art is in a pack.
        if self.use_lists():
            self.relist()
        self.catalog.discover()
        self.read_dev_builds()
        if tell:
            # Asked for on the Settings page, which shows the status line: how many apps the Launcher has now.
            tiles = [entry for entry in launch_entries(list(self.catalog.entries.values())) if not entry.dev]
            found, added = len(tiles), sum(1 for entry in tiles if entry.craft in CUSTOM)
            self.status = (BT.FOUND.format(plural(found, "app"), found - added, added) if added else
                           "1 ArtCraft app found." if found == 1 else f"{found} ArtCraft apps found.")
        self.render()

    def choose_file(self, title, kind, patterns=(), name=None):
        """The file or folder picked in GTK's file chooser, or None for Cancel. name is what a file to save is called at
        first; GTK asks before one that is there is replaced."""
        dialog = Gtk.FileChooserDialog(title=title, transient_for=self.popup.win, action=kind)
        self.popup.native = True
        try:
            confirm = "Save" if kind == Gtk.FileChooserAction.SAVE else "Choose"
            dialog.add_buttons("Cancel", Gtk.ResponseType.CANCEL, confirm, Gtk.ResponseType.OK)
            if name:
                dialog.set_current_name(name)
                dialog.set_do_overwrite_confirmation(True)
            if patterns:
                dialog.add_filter(chooser_filter(title, patterns))
            picked = dialog.get_filename() if dialog.run() == Gtk.ResponseType.OK else None
            return Path(picked) if picked else None
        finally:
            dialog.destroy()
            self.popup.native = False
            self.popup.win.present()

    def remove_pack(self, target):
        """Remove app pack and Remove file pack. A published pack downloaded to this computer asks whether to clear only
        its local copy, so it stays listed and downloads again when chosen, or also to take it off the list. The copy of
        the applied app or file type pack stays: BetterIcon gives new apps the pack, and new default apps' file types the
        pack's file icons, from its files. A personal pack, and a published one with nothing downloaded, has one choice."""
        p = self.catalog.prefs
        title = target.model()["title"]
        note = "\nIt leaves both the app and the file type list." if target.can_apps and target.can_files else ""
        # Applied file icons come from BetterIcon's own copies, so they outlive any pack with file artwork, also
        # one of both kinds removed from the app list.
        if target.can_files and self.projects.applied():
            note += "\nFile icons you applied stay until you restore the original file icons."
        local = not target.personal and target.status in ("Downloaded", "Update available")
        if target.personal:
            note = ("\nIts images are deleted from this computer once nothing uses them. Export the pack first if you want "
                    "to keep it." + note)
        if not local:
            if self.confirm("Remove this icon pack?", title + note, "Remove"):
                self.hide_pack(target)
            return
        if target.id in (p.get("appliedPack"), p.get("fileApplied")):
            details = (title + " is applied. BetterIcon keeps its files to give new apps and file types its icons, so its "
                       "local copy can't be cleared. Apply another pack or restore the original icons first. You can still "
                       "take it off the list; its files stay." + note)
            if self.ask("Remove this icon pack?", details, ["Remove from list"],
                        ["Take the pack off the list and keep its files. Restore built-in packs brings it back."]) == 0:
                self.status = "Pack removed from the list. Its files stay while it is applied."
                self.hide_pack(target)
            return
        details = (title + "\n\nClear local copy deletes its downloaded files. The pack stays in the list and downloads again "
                   "when you choose it. Remove from list deletes them too and takes the pack off the list until you choose "
                   "Restore built-in packs. Icons you applied stay as they are." + note)
        choice = self.ask("Remove this icon pack?", details, ["Clear local copy", "Remove from list"], [
            "Delete the pack's downloaded files from this computer. It stays in the list and downloads again when you "
            "choose it.",
            "Delete the pack's downloaded files and take it off the list. Restore built-in packs brings it back."])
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
        if choice == 1:
            self.status = "Pack removed from the list, and its local copy deleted."
            self.hide_pack(target)
        else:
            self.status = f"Cleared the local copy of {title}. It downloads again when you choose it."
            self.render()

    def hide_pack(self, target):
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
        self.render()
        if target.personal:
            self.clean_artwork()

    def ask(self, title, details, answers, tips):
        """A question with several answers, each a button with its tooltip, and Cancel. Returns the index of the chosen
        answer, or -1 for Cancel. Cancel is the default."""
        dlg = Gtk.MessageDialog(transient_for=self.popup.win, modal=True, message_type=Gtk.MessageType.QUESTION, text=title)
        dlg.format_secondary_text(details)
        cancel = dlg.add_button("Cancel", Gtk.ResponseType.CANCEL)
        cancel.set_tooltip_text("Keep the pack as it is.")
        for index, (answer, tip) in enumerate(zip(answers, tips)):
            dlg.add_button(answer, index).set_tooltip_text(tip)
        dlg.set_default_response(Gtk.ResponseType.CANCEL)
        self.popup.native = True
        try:
            response = dlg.run()
            return response if isinstance(response, int) and 0 <= response < len(answers) else -1
        finally:
            dlg.destroy()
            self.popup.native = False
            self.popup.win.present()

    def confirm(self, title, details, verb, note="", count=""):
        """A question with verb and Cancel, the default. details is the list of what changes and note what there is to say
        about it. A list too long for the screen scrolls in an area of its own, under count and note (Popup.fit)."""
        dlg = Gtk.MessageDialog(transient_for=self.popup.win, modal=True, message_type=Gtk.MessageType.QUESTION, text=title)
        dlg.format_secondary_text(details + note)
        dlg.add_buttons("Cancel", Gtk.ResponseType.CANCEL, verb, Gtk.ResponseType.OK)
        dlg.set_default_response(Gtk.ResponseType.CANCEL)
        self.popup.fit(dlg, details, (count + ". " if count else "") + "Scroll or use the arrow keys to see the whole list." + note)
        self.popup.native = True
        try:
            return dlg.run() == Gtk.ResponseType.OK
        finally:
            dlg.destroy()
            self.popup.native = False
            self.popup.win.present()

    def folder(self):
        """Another folder of desktop entries to look for ArtCraft apps in, asked for on the Settings page."""
        directory = self.choose_file("Choose an applications folder", Gtk.FileChooserAction.SELECT_FOLDER)
        if directory and str(directory) not in self.catalog.prefs["folders"]:
            self.catalog.update(folders=self.catalog.prefs["folders"] + [str(directory)])
            self.refresh(tell=True)

    def choose_image(self):
        return self.choose_file("Choose icon artwork", Gtk.FileChooserAction.OPEN, ["*" + ext for ext in FORMATS])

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
        name = "" if mode == "new" else pack.author if pack.rooted else pack.name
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
            items.update({key: art for key, art in pack.beyond.items() if art})
            items.update({SHARED + key: art for key, art in pack.beyond_files.items() if art})
        return items

    # ---- Icons beyond ArtCraft: the apps the user added. The setting is off until it is turned on in Settings. While
    # it is off BetterIcon changes nothing outside ArtCraft's apps, and only remembers the names. ----
    def beyond_on(self):
        return self.catalog.prefs.get("beyondArtCraft") is True

    def added_names(self):
        """The names of the apps the user added, as they are saved. They count only while icons beyond ArtCraft are on."""
        saved = self.catalog.prefs.get("customApps")
        return [name for name in saved if isinstance(name, str)] if isinstance(saved, list) else []

    def use_added(self):
        """Take the added apps from the settings: all of them while icons beyond ArtCraft are on, and else none. The
        apps are looked for again, and the packs are listed again, since the helper gives an added app's art among each
        pack's own. The entries of an app that has just become one of BetterIcon's were here all along. They are noted
        as seen under the lock of the records, which a check holds while it looks, so no check takes them for newly
        installed and gives them the applied pack by itself. Returns whether the apps changed."""
        before = set(CUSTOM)
        with locked(self.icons.file):
            changed = use_custom(self.added_names() if self.beyond_on() else ())
            self.catalog.discover()
            new = [key for key, entry in self.catalog.entries.items() if entry.craft in CUSTOM and entry.craft not in before]
            if new:
                try:
                    self.icons.acknowledge(new)
                except OSError as exc:
                    log("BetterIcon: the entries of the added apps could not be noted:", reason(exc))
        if changed:
            self.relist()
        return changed

    def question(self, title, details, yes, no="Cancel"):
        """A question with its two answers in words. no is the default, and what Escape gives. Returns whether yes was
        chosen."""
        dlg = Gtk.MessageDialog(transient_for=self.popup.win, modal=True, message_type=Gtk.MessageType.QUESTION, text=title)
        dlg.format_secondary_text(details)
        dlg.add_buttons(no, Gtk.ResponseType.CANCEL, yes, Gtk.ResponseType.OK)
        dlg.set_default_response(Gtk.ResponseType.CANCEL)
        self.popup.native = True
        try:
            return dlg.run() == Gtk.ResponseType.OK
        finally:
            dlg.destroy()
            self.popup.native = False
            self.popup.win.present()

    def set_beyond(self, on):
        """The switch for icons beyond ArtCraft on the Settings page. Turned on, the apps added earlier are BetterIcon's
        again, with nothing changed until the user applies a pack. Turning it off with apps added asks first: each
        gets its own icons back, and BetterIcon keeps their names for the next time."""
        on = bool(on)
        if on == self.beyond_on():
            self.render()
            return
        names = list(CUSTOM.values())

        def switch():
            self.catalog.update(beyondArtCraft=on)
            self.use_added()
            # Expanded packs come and go with the switch, and so do the new ones among them. A check that is under way
            # counts for the switch as it was, so another follows it.
            self.packs.expanded = on
            self.pack_refresh_generation += 1
            self.pack_check = None
            self.pack_check_again = self.pack_check_active
            self.count_new_packs()
            self.status = (BT.TURNED_ON_WITH if self.added_names() else BT.TURNED_ON) if on else BT.TURNED_OFF
        if on or not names:
            switch()
            self.render()
        elif self.question(BT.OFF_TITLE, (BT.OFF_ONE if len(names) == 1 else BT.OFF_MANY).format(some(names)), BT.OFF_YES):
            self.leave_added(list(CUSTOM), BT.TURNING_OFF, switch)
        else:
            # The page's switch goes back to where it was.
            self.render()

    def add_problem(self, name):
        """Why no app can be added under a name, or None when one can."""
        key = custom_key(name)
        if key is None:
            return BT.NO_NAME.format(name)
        if key in CUSTOM:
            return BT.ALREADY_ADDED.format(CUSTOM[key])
        own = next((craft for craft in list(CRAFT) if craft.lower() == key), None)
        if own is not None:
            return BT.ALREADY_ARTCRAFT.format(app_name(own))
        names = self.added_names()
        if any(custom_key(added) == key for added in names):
            return BT.ALREADY_ADDED.format(name)
        return BT.TOO_MANY if len(names) >= MORE_CUSTOM else None

    def add_app(self, name):
        """Add the app a menu entry names. Its entries and files stay as they are until the user applies a pack or
        chooses an icon for it. Returns why it could not be added, which the status line says, or None."""
        problem = BT.SETTING_OFF if not self.beyond_on() else self.add_problem(name)
        if problem is None:
            try:
                self.catalog.update(customApps=self.added_names() + [name])
            except OSError as exc:
                problem = f"BetterIcon can’t save its settings: {reason(exc)}."
        if problem is None:
            self.use_added()
        self.status = problem or BT.ADDED.format(name)
        self.render()
        return problem

    def add_from_list(self):
        """Add app… on the Settings page: the app chosen among those that can be added becomes one of BetterIcon's."""
        if not self.beyond_on():
            return
        dialog = AddAppDialog(self.popup.win, other_apps(self.catalog.apps_dir, self.catalog.prefs["folders"]))
        self.popup.native = True
        try:
            answer = dialog.run()
            name = dialog.chosen() if answer == Gtk.ResponseType.OK else None
        finally:
            dialog.destroy()
            self.popup.native = False
            self.popup.win.present()
        if answer == AddAppDialog.PROGRAM:
            program = self.choose_file(BT.PROGRAM_TITLE, Gtk.FileChooserAction.OPEN)
            if program:
                self.add_program(program)
        elif name:
            self.add_app(name)

    def add_program(self, program):
        """Choose program… in the list of apps to add: an app added by its program file, such as an AppImage. When a menu
        entry runs that program and nothing else, its app is added as if it had been chosen in the list. Else BetterIcon
        writes a menu entry for it in the user's applications folder, named after the file, and adds that; Remove takes
        the entry away again. Returns why it could not be added, which the status line says, or None."""
        problem, written = None, None
        if not self.beyond_on():
            problem = BT.SETTING_OFF
        elif not is_program(program):
            problem = BT.NOT_PROGRAM.format(Path(program).name)
        else:
            found = program_entries(self.catalog.apps_dir, program, self.catalog.prefs["folders"])
            if found:
                free = [name for name, _ in found if self.add_problem(name) is None]
                return self.add_app(free[0] if free else found[0][0])
            name = program_name(program)
            problem = self.add_problem(name)
            if problem is None:
                key = custom_key(name)
                new = made_entry(self.catalog.apps_dir, key) is None
                try:
                    written = write_entry(self.catalog.apps_dir, name, program)
                except FileExistsError as exc:
                    problem = BT.ENTRY_TAKEN.format(name, short_path(Path(exc.args[0])))
                except ValueError:
                    problem = BT.ENTRY_UNUSABLE.format(Path(program).name)
                except OSError as exc:
                    problem = BT.ENTRY_FAILED.format(name, reason(exc))
                if problem is None:
                    problem = self.add_app(name)
                    if problem is not None and new:
                        written.unlink(missing_ok=True)
                    return problem
        self.status = problem
        self.render()
        return problem

    def remove_added(self, key):
        """Remove… on an added app's row of the Settings page, and Remove from BetterIcon… on its tile. The question says
        that nothing is uninstalled. The app's entries and the files it opens get their own icons back, and the app
        leaves BetterIcon's lists. An app added by its program file also loses the menu entry BetterIcon made for it,
        once that entry has its own icon back; an entry BetterIcon did not write stays."""
        name = CUSTOM.get(key) if isinstance(key, str) else None
        made = made_entry(self.catalog.apps_dir, key) if name is not None else None
        if name is None or not self.question(BT.REMOVE_TITLE.format(name),
                                             (BT.REMOVE_MADE if made else BT.REMOVE_QUESTION).format(name), BT.REMOVE_YES):
            return

        def gone():
            self.catalog.update(customApps=[added for added in self.added_names() if custom_key(added) != key])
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
            self.status = told
        self.leave_added([key], BT.REMOVING.format(name), gone)

    def leave_added(self, keys, message, then):
        """Give each of these added apps its own icons back, on its desktop entries and on the files it opens, without
        the review a Restore shows: the user has just said so. then() runs once the entries are back and makes the
        apps leave; the file types follow on the worker. When an entry can't be given back, the status line says why
        and nothing else changes."""
        try:
            self.restore_added(keys)
        except Exception as exc:  # noqa: BLE001 - told on the status line, and the apps stay
            self.error(exc)
            self.render()
            return
        then()
        themes, told = self.current_themes(), self.status

        def done(_):
            self.status = told
        self.catalog_operation(message, lambda: self.projects.leave(keys, themes), done)

    def restore_added(self, keys):
        """The desktop entries of these added apps as they were before BetterIcon changed them. They are not kept at
        their own icon as a restored ArtCraft app's are, since the apps leave BetterIcon, and the artwork recorded for
        them goes. Raises when the records can't be read or an entry can't be written; an entry somebody else changed
        since stays as it is."""
        def items():
            self.catalog.discover()
            return [item for key in keys for item in self.icons.review(self.catalog.entries, {}, True, key)]
        self.reviewing = True
        try:
            self.icons.apply(items(), items, True)
        finally:
            self.reviewing = False
            self.icons.forget()
            self.catalog.discover()
        p, changes = self.catalog.prefs, {}
        ids = {key for key, entry in self.catalog.entries.items() if entry.craft in keys}
        if ids & set(p.get("restored") or []):
            changes["restored"] = sorted(set(p["restored"]) - ids)
        if any(key in (p.get("appliedArt") or {}) for key in keys):
            changes["appliedArt"] = {craft: art for craft, art in p["appliedArt"].items() if craft not in keys}
        if changes:
            self.catalog.update(**changes)

    def offer_added(self, pack):
        """With icons beyond ArtCraft on: the apps on this computer that a pack has art for and that are not added yet
        are offered before the pack is applied. Not now is remembered for those apps until BetterIcon quits. Returns
        whether they were added: the apps and the packs were then read again, and the pack has their art."""
        if not self.beyond_on() or pack.id == DEFAULT_ID:
            return False
        wanted = (set(pack.beyond) | set(pack.beyond_files)) - self.declined
        room = MORE_CUSTOM - len(self.added_names())
        if not wanted or room <= 0:
            return False
        found = [name for name in other_apps(self.catalog.apps_dir, self.catalog.prefs["folders"])
                 if custom_key(name) in wanted and self.add_problem(name) is None][:room]
        if not found:
            return False
        one, title = len(found) == 1, pack.author if pack.rooted else pack.name
        if not self.question(BT.OFFER_TITLE, (BT.OFFER_ONE if one else BT.OFFER_MANY).format(title, some(found)),
                             BT.OFFER_YES_ONE if one else BT.OFFER_YES_MANY, BT.OFFER_NO):
            self.declined.update(custom_key(name) for name in found)
            return False
        self.catalog.update(customApps=self.added_names() + found)
        self.use_added()
        return True

    def choose_now(self, craft, path):
        """An icon chosen on a Launcher tile. It is saved in the pack that is applied, which is the one the Launcher
        shows, and goes onto that one app at once (apply_to_app). A published pack gets a personal copy with the icon
        in it, and with the original icons applied the icon starts a pack of the user's own. The pack with the icon
        is then the chosen app pack in Manage Icons too."""
        basis = self.packs.all.get(self.catalog.prefs.get("appliedPack"))
        if basis is not None and (basis.id == DEFAULT_ID or basis.status == "Download"):
            basis = None
        if basis is not None and basis.personal:
            basis = self.packs.checked(basis)
        editing = basis.id if basis is not None and basis.personal else None
        items, names, lost = {}, {}, {}
        if basis is None:
            title, author = self.packs.free_name(BT.OWN_PACK), ""
        else:
            items, names = self.pack_items(basis, not editing), dict(basis.names)
            lost = basis.gone if editing else {}
            title, author = basis.name, basis.author
            if not editing:
                title = self.packs.free_name(BT.COPY.format(basis.author if basis.rooted else basis.name)[:64])
        items[craft] = path
        names.pop(craft, None)
        lost.pop(craft, None)
        files = {item: art for item, art in items.items() if not item.startswith(SHARED)}
        unlisted = {item[1:]: art for item, art in items.items() if item.startswith(SHARED)}

        def saved(key):
            self.packs.reload()
            self.catalog.update(selected=key)
            if editing:
                self.clean_artwork()
            self.apply_to_app(self.packs.all[key], craft)
        self.catalog_operation(BT.SAVING.format(app_name(craft)), lambda: self.packs.save(
            title, author, files, editing, unlisted, False, names, lost), saved)

    def apply_to_app(self, pack, craft):
        """A pack's icon for one app onto that app's desktop entries, at once and with no review: choosing the icon was
        the decision. The other apps' entries stay as they are. Once an entry has the icon, the pack is the applied
        one, which the Launcher shows, with the icon recorded for the app; what the other tiles showed, they keep
        showing."""
        name, image, seen, counts = app_name(craft), pack.icons.get(craft), [], [0, 0]

        def items():
            self.catalog.discover()
            seen[:] = self.icons.review(self.catalog.entries, {craft: image}, False, craft) if image else []
            return seen

        def settle(done):
            written, listed = {str(path) for path in done}, {str(item[0]) for item in seen}
            # An entry of the app that the review leaves out shows this icon already.
            given = {key for key, entry in self.catalog.entries.items() if entry.craft == craft and
                     (str(entry.target) in written or str(entry.target) not in listed and not entry.target.is_symlink())}
            counts[:] = [len(given), sum(1 for item in seen if item[2] is None)]
            if not given:
                return
            p = self.catalog.prefs
            self.catalog.update(restored=sorted(set(p.get("restored") or []) - given), appliedPack=pack.id,
                                appliedArt={**(p.get("appliedArt") or {}), craft: str(image)})
        self.reviewing = True
        try:
            if image:
                self.icons.apply(items(), items, True, settle)
        except Exception as exc:  # noqa: BLE001 - shown in the status line
            self.catalog.discover()
            self.error(reason(exc))
            return
        finally:
            self.reviewing = False
            self.icons.forget()
        self.catalog.discover()
        got, left = counts
        if not got:
            self.status = BT.NO_ENTRIES.format(name, pack.author if pack.rooted else pack.name)
        else:
            self.status = ((BT.APPLIED_ONE.format(name) if got == 1 else BT.APPLIED_MANY.format(name, got)) +
                           ("" if not left else BT.LEFT_ONE if left == 1 else BT.LEFT_MANY.format(left)) +
                           (" " + self.icons.problem if self.icons.problem else ""))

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
        """Apply icons, or Restore app defaults with restore, for every app or only one. Checks wait while this runs,
        and the entries are reviewed again under the lock of BetterIcon's records before anything is written, as a
        check that was already running may have changed one since: that review is written when it names the same
        entries and actions, or whatever it names for a Restore of every entry, and otherwise it is shown to the user
        again. The preferences that go with the entries written are saved under that lock too, also when the run stops
        part way. The installed apps' WebP icons are converted to PNG on the worker first, however the pack came to
        this computer (chosen in the list, downloaded by the offer or again at start), so the review and Apply on the
        main thread convert none; the copies are written only for the entries Apply writes. With icons beyond ArtCraft
        on, Apply icons first offers the apps on this computer that the pack has art for and that are not added yet."""
        if not restore and only is None and not self.reviewing:
            self.offer_added(self.pack)
        installed = set(self.installed_apps())
        webps = {} if restore else {craft: path for craft, path in self.pack.icons.items()
                                    if (only is None or craft == only) and craft in installed
                                    and Path(path).suffix.lower() == ".webp"}
        if webps and not self.reviewing:
            def prepared(_):
                self.popup.js("busy", "")
                self.review_now(restore, only)
            self.catalog_operation("Preparing icons…", lambda: self.icons.prepare(webps), prepared)
            return
        self.review_now(restore, only)

    def review_now(self, restore, only):
        self.reviewing = True
        try:
            for _ in range(3):
                if self.review_once(restore, only):
                    break
            else:
                self.status = "The app entries kept changing while you reviewed them. Review the changes again."
        finally:
            self.reviewing = False
            self.icons.forget()
        self.render()

    def review_once(self, restore, only):
        """One review and its Apply or Restore. Returns False when the entries changed while the review was open, so
        the new review is shown."""
        self.catalog.discover()
        pack = self.pack
        items = self.icons.review(self.catalog.entries, pack.icons, restore, only)
        verb = "Restore" if restore else "Apply"
        whole = restore and only is None
        # Every entry back to its own icon: the original icons are applied, and no entry counts as restored on its own.
        originals = dict(appliedPack=DEFAULT_ID, appliedArt=None, restored=[])
        # The apps here whose artwork the pack has lost keep the icon they have.
        there = {app_name(e.craft): pack.left_out["apps"][app_name(e.craft)] for e in self.catalog.entries.values()
                 if e.craft in pack.lost["icons"] and only in (None, e.craft)} if not restore else {}
        left = {name: cause for name, cause in pack.left_out["apps"].items() if name in there}
        if not items:
            self.status = " ".join(filter(None, ("No desktop entries need to change.", left_out_text(left))))
            # Asking for every default returns the Launcher to the original icons as well.
            if whole and (self.catalog.prefs.get("appliedPack") != DEFAULT_ID or self.catalog.prefs.get("restored")):
                self.catalog.update(**originals)
            return True
        note = "\n\n" + LEFT_AS_THEY_ARE + ", ".join(left) if left else ""
        if not self.confirm(verb + " icons for the current user?", "\n".join(f"{how}  ·  {path}" for path,how,_ in items), verb,
                            note, f"{len(items)} desktop entries"):
            return True

        def again():
            self.catalog.discover()
            return self.icons.review(self.catalog.entries, pack.icons, restore, only)

        def settle(done):
            touched = {str(path) for path in done}
            ids = {k for k, e in self.catalog.entries.items() if str(e.target) in touched}
            previous = set(self.catalog.prefs.get("restored") or [])
            if whole:
                changes = dict(originals)
            else:
                changes = dict(restored=sorted(previous | ids if restore else previous - ids))
                # The Launcher adopts a pack once it was applied to at least one entry.
                if not restore and done:
                    changes.update(appliedPack=pack.id, appliedArt={craft: str(path) for craft, path in pack.icons.items()})
            self.catalog.update(**changes)
            if not restore:
                # Apps installed from now on get the applied pack at the next check; the ones here now were reviewed.
                try:
                    self.icons.remember(self.catalog.entries, self.catalog.prefs.get("folders", []), held=True)
                except OSError as exc:
                    log("BetterIcon: the apps installed now could not be noted:", reason(exc))
        try:
            changed = self.icons.apply(items, again, whole, settle)
        except Exception as exc:  # noqa: BLE001 - shown in the status line, as Popup.message would
            # The entries written before the run stopped keep the preferences that go with them.
            self.catalog.discover()
            self.error(reason(exc))
            return True
        if changed is None:
            return False
        self.status = f"{changed} desktop entries changed." + (" " + self.icons.problem if self.icons.problem else "")
        self.catalog.discover()
        return True

    def action(self, name, v):
        p, pop = self.catalog.prefs, self.popup
        target = self.file_pack if v.get("group") == "files" else self.pack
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
        if self.catalog_busy:
            return
        if name == "refreshPacks":
            self.refresh_packs()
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
                self.status = self.status or IDLE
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
            if build or package:
                name = (build or entry).name
                try:
                    if build:
                        self.launch_dev_build(build)
                    else:
                        self.launch_dev_package(package, name)
                except OSError as exc:
                    # The Launcher follows what is there now, and says why nothing opened: its tab has no status line.
                    self.status = f"Couldn't open {name}: {reason(exc)}."
                    self.read_dev_builds()
                    self.render()
                    self.tell(f"Couldn't open {name}", reason(exc))
                    return
                pop.hide()
            elif entry:
                entry.info.launch([], self.launch_context())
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
        elif name in ("size","names","appearance","brand"):
            if name == "size":
                self.catalog.update(size=max(24,min(4096,int(v["value"]))))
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
                path = self.choose_image()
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
            path = self.choose_image()
            if path and v.get("now"):
                # On a Launcher tile: into the applied pack and onto the app at once.
                self.choose_now(v["craft"], path)
            elif path:
                # In a pack's preview: into the chosen pack, which Apply icons puts to use.
                pack = self.pack
                self.editor("edit" if pack.personal else "customize")
                self.assign(v["craft"], path)
        elif name == "import":
            path = (self.choose_file("Import icon pack", Gtk.FileChooserAction.OPEN, ["*.zip"]) if v["zip"] else
                    self.choose_file("Import icon folder", Gtk.FileChooserAction.SELECT_FOLDER))
            if path:
                def imported(key):
                    self.packs.reload()
                    self.select_personal(key)
                    self.status = "Icon pack imported."
                self.catalog_operation("Importing the icon pack…", lambda: self.packs.import_from(path, reload=False),
                                       imported)
        elif name == "export" and target.personal:
            path = self.choose_file("Export icon pack", Gtk.FileChooserAction.SAVE, ["*.zip"], target.name.replace("/", "-") + ".zip")
            if path:
                written = self.packs.export(target, path)
                note = left_out_text({**written.left_out["apps"], **written.left_out["files"]})
                self.status = f"Exported {path.name}." + (" " + note if note else "")
                self.render()
        elif name == "remove" and target.id != DEFAULT_ID:
            self.remove_pack(target)
        elif name == "unhide":
            # Also asked for on the Settings page, which does not show the lists: the status line tells.
            back = len(p.get("hidden") or [])
            self.catalog.update(hidden=[])
            self.status = ("Every built-in pack is already on the lists." if not back else
                           "1 built-in pack is back on the lists." if back == 1 else f"{back} built-in packs are back on the lists.")
            self.render()
        # The rows of the Settings page that the tray menu held before it.
        elif name == "refreshApps":
            self.refresh(tell=True)
        elif name == "addFolder" and not pop.modal:
            self.folder()
        elif name == "hideApp":
            self.hide_app(v.get("key"))
        elif name == "showApp":
            self.show_app(v.get("key"))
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
