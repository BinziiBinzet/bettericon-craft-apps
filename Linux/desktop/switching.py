"""The apps that are open already, which the Launcher's tiles switch to. An app's window is found on the X server and brought to
the front, or the app is asked by its name on the session bus to show itself. Under Wayland the X server has the windows of
programs that run in XWayland, as BetterIcon does. The windows of others are known to the desktop alone. A window that could be
another app's as well is nobody's: a tile then opens its app, as it does where no window is found."""
import ctypes as C
import os
import re
import struct
from dataclasses import dataclass

from gi.repository import Gdk, Gio, GLib

from catalog import SNAP_COMMAND, command_of, packaging, shown_entries, started

# The kinds of windows, those a taskbar has first: a window of its own and a dialog. Of a window's kinds the first that is known
# here counts.
KINDS = ("NORMAL", "DIALOG", "DESKTOP", "DOCK", "TOOLBAR", "MENU", "UTILITY", "SPLASH", "DROPDOWN_MENU", "POPUP_MENU", "TOOLTIP",
         "NOTIFICATION", "COMBO", "DND")
# Programs that run others. Without its options such a command says nothing of what is open.
HOSTS = re.compile(r"(?:python|perl|ruby|lua|node|electron|java|mono|wine|bash|dash|zsh|sh|gjs)[\d.]*(?:-(?:stable|preloader)|64)?")
# The second name of the windows of a browser made from Chromium. Its web apps have it too, after a first one of their own.
BROWSERS = re.compile(r"(?:google-chrome|chromium|brave|microsoft-edge|vivaldi|opera|yandex)(?:-.*)?")
# How BetterIcon's ID of an entry in a shared folder that was added in Settings begins, before the entry's own name.
FOLDER = re.compile(r"^bettericon-[0-9a-f]{12}-")
# Where no window name matches, the exact command takes precedence over a tray start (fit).
NOTHING = False, 0, 0
TRAY = False, 0, 1
PROGRAM = False, 0, 2
# How long an app has to answer on the session bus, in milliseconds.
ANSWER = 1000
# The desktop of a window that is on all of them.
EVERYWHERE = 0xffffffff


@dataclass(frozen=True)
class App:
    """What a menu entry or a tile starts, as far as it tells which windows are its app's."""
    id: str
    # The program and its options (command_of), or None where they tell nothing of its windows.
    command: object
    # The name its windows go by, as the entry declares it (StartupWMClass), in lower case.
    declared: str = ""
    # A developer build that ArtCraft Launcher unpacked: it has no menu entry, and only its program tells it.
    build: bool = False

    @property
    def options(self):
        return set(started(self.command)[1])


@dataclass(frozen=True)
class Window:
    """A window as far as it tells whose it is. The names are in lower case."""
    id: int
    # Both parts of WM_CLASS. The web apps of a browser have a name of their own in the first and the browser's in the second.
    name: str = ""
    group: str = ""
    # The ID of a GTK application.
    app: str = ""
    pid: int = 0
    # Whether it is a window of its own, rather than a dialog.
    main: bool = True


def menu_app(appid, info):
    """The app of a menu entry. The window of one that runs in a terminal is the terminal's."""
    return App(appid, None if info.get_boolean("Terminal") else command_of(info.get_commandline()),
               (info.get_startup_wm_class() or "").casefold())


def app_of(item):
    """The app of a tile, which is of a menu entry (catalog.Entry) or of a developer build (catalog.DevBuild)."""
    return menu_app(item.id, item.info) if hasattr(item, "info") else App(item.id, (str(item.program),), build=True)


def menu_apps(apps_dir, folders=(), builds=()):
    """The apps of all menu entries, whether BetterIcon has them or not, and of these developer builds: a window belongs to
    the one it fits best."""
    found = [menu_app(appid, info) for appid, _, info, _, _ in shown_entries(apps_dir, folders)]
    return found + [app_of(build) for build in builds]


def same(one, other):
    """Whether two apps start the same thing, as an entry and its copy on the Desktop do: a window of the one is the other's too."""
    return one.id == other.id or one.command is not None and one.command == other.command


def entry_name(appid):
    """What a menu entry's file is called, which is the ID the app itself goes by."""
    return FOLDER.sub("", os.path.basename(appid)).removesuffix(".desktop")


def process(pid):
    """(the program a process runs, its words, the AppImage it came out of): empty for a window that names no process, and None
    where nobody can look at it. A program in a sandbox knows itself by a number that is none of its account's here."""
    if not pid:
        return "", [], ""
    try:
        program = os.readlink(f"/proc/{pid}/exe")
        with open(f"/proc/{pid}/cmdline", "rb") as file:
            words = [os.fsdecode(word) for word in file.read().split(b"\0")[:-1]]
        image = ""
        if "/.mount_" in program:
            with open(f"/proc/{pid}/environ", "rb") as file:
                image = next((os.fsdecode(line[9:]) for line in file.read().split(b"\0") if line.startswith(b"APPIMAGE=")), "")
    except OSError:
        return None
    # An update has replaced the program since.
    return program.removesuffix(" (deleted)"), words, image


def called(command):
    """What the program is called that a command starts, in lower case. The command of a Flatpak names the one in its sandbox."""
    program, options = started(command)
    if packaging(command) == "Flatpak":
        program = next((word for word in options if word.startswith("--command=")), "").removeprefix("--command=")
    return os.path.basename(program).casefold()


def runs(command, running):
    """Whether a process is the program that a command starts. running: what process says of it. Of one in a sandbox nothing more
    can be told than that it is in one."""
    if running is None:
        return packaging(command) == "Flatpak"
    (program, options), (file, words, image) = started(command), running
    if not program or not file:
        return False
    name = os.path.basename(program)
    if SNAP_COMMAND.match(program):
        # The command is a link to snap itself, and the program is in the snap's own folder.
        there = re.match(r"(?:/var/lib/snapd)?/snap/" + re.escape(name.split(".")[0]) + "/", file) is not None
    else:
        there = os.path.realpath(program) in {file, os.path.realpath(image or file),
                                              *(os.path.realpath(word) for word in words[:2] if os.path.isabs(word))}
    return there and (HOSTS.fullmatch(name) is None or bool(options) and set(options) <= set(words))


def tray_start(command, running):
    """A menu entry can ask to show an app that started in the tray. Only its presentation may differ."""
    program, options = started(command)
    if options not in (("--show",), ("--show-window",)) or packaging(command):
        return False
    file, words, _ = running
    if os.path.realpath(program) == file:
        flags = words[1:]
    elif HOSTS.fullmatch(os.path.basename(file)) and words[1:2] == [program]:
        # A script's interpreter comes before the script itself.
        flags = words[2:]
    else:
        return False
    return bool(flags) and all(flag in {"--tray", "--start-in-tray", "--background", "--silent", "--minimized"} for flag in flags)


def fit(app, window, running):
    """How well a window fits an app: (whether both its names and program do, how well its names do, how well its program does).
    The more, the better."""
    there, known = runs(app.command, running), bool(running and running[0])
    if app.build:
        return (True, 5, True) if there else NOTHING
    # The window of a web app is its own entry's alone. Without one it is nobody's, as the browser itself may not be open. And a
    # process that can be looked at is in no sandbox.
    web = window.name != window.group and (window.name.startswith("crx_") or BROWSERS.fullmatch(window.group))
    if (web and window.name != app.declared) or (known and packaging(app.command) == "Flatpak"):
        return NOTHING
    own, names = entry_name(app.id).casefold(), {window.name, window.group} - {""}
    # An entry can start a program in a way of its own, as a game's gives its address to Steam. The program alone then tells
    # nothing where it was started in another way.
    program, asked = called(app.command), not known or app.options <= set(running[1])
    ways = (app.declared and app.declared == window.name, app.declared and app.declared == window.group, own == window.app,
            own in names or not app.declared and asked and program in names and not HOSTS.fullmatch(program))
    named = next((4 - place for place, way in enumerate(ways) if way), 0)
    if named:
        return there, named, there
    if not there or not known:
        return NOTHING
    if asked:
        return PROGRAM
    return TRAY if not app.declared and tray_start(app.command, running) else NOTHING


def owner(window, running, apps):
    """The app a window is of, which is the one it fits best. None where it fits none, and where it could be another's as well."""
    fits = [(fit(app, window, running), app) for app in apps]
    best = max((how for how, _ in fits), default=NOTHING)
    if best == NOTHING:
        return None
    alike = [app for how, app in fits if how == best]
    one = alike[0]
    if not all(same(one, app) for app in alike):
        # Several entries start one program, each in a way of its own. The window is the plain one's while the process was started
        # in no special way. Else nobody can tell: a program that was started in one can have opened a usual window since.
        left = [app for app in alike if running and running[0] and app.options <= set(running[1])]
        one = left[0] if left else None
        if one is None or not all(same(one, app) for app in left) or not all(one.options <= app.options for app in alike):
            return None
    # The names of one app and the program of another, as of a terminal that was given the name of what runs in it.
    if best[1] and not best[0] and any(how in (PROGRAM, TRAY) and not same(one, app) for how, app in fits):
        return None
    return one


class Server:
    """A connection to the X server of its own, as for the shortcut: a window that closes while it is looked at is an error
    there, which would end BetterIcon on GTK's."""
    def __init__(self):
        self.lib = C.CDLL("libxcb.so.1")
        ptr, u8, u16, u32 = C.c_void_p, C.c_uint8, C.c_uint16, C.c_uint32
        specs = {
            "connect": (ptr, [C.c_char_p, C.POINTER(C.c_int)]), "connection_has_error": (C.c_int, [ptr]), "disconnect": (None, [ptr]),
            "intern_atom": (u32, [ptr, u8, u16, C.c_char_p]), "intern_atom_reply": (ptr, [ptr, u32, ptr]),
            "get_property": (u32, [ptr, u8, u32, u32, u32, u32, u32]), "get_property_reply": (ptr, [ptr, u32, ptr]),
            "send_event": (u32, [ptr, u8, u32, u32, C.c_char_p]),
        }
        for name, (result, args) in specs.items():
            fn = getattr(self.lib, "xcb_" + name)
            fn.restype, fn.argtypes = result, args
        self.free = C.CDLL(None).free
        self.free.argtypes = [ptr]
        self.atoms = {}
        self.root = Gdk.get_default_root_window().get_xid()
        self.conn = self.lib.xcb_connect(None, None)

    def __enter__(self):
        if self.lib.xcb_connection_has_error(self.conn):
            self.__exit__()
            raise ValueError("Could not connect to the X11 desktop.")
        return self

    def __exit__(self, *_):
        self.lib.xcb_disconnect(self.conn)

    def atom(self, name):
        if name not in self.atoms:
            reply = self.lib.xcb_intern_atom_reply(self.conn, self.lib.xcb_intern_atom(self.conn, 0, len(name), name.encode()), None)
            self.atoms[name] = struct.unpack_from("=I", C.string_at(reply, 12), 8)[0] if reply else 0
            self.free(reply)
        return self.atoms[name]

    def read(self, window, name):
        """What a window has under a name: b"" for nothing, and for a window that is gone."""
        asked = self.lib.xcb_get_property(self.conn, 0, window, self.atom(name), 0, 0, 1 << 16)
        reply = self.lib.xcb_get_property_reply(self.conn, asked, None)
        if not reply:
            return b""
        head = C.string_at(reply, 32)
        found = C.string_at(reply + 32, struct.unpack_from("=I", head, 16)[0] * head[1] // 8)
        self.free(reply)
        return found

    def numbers(self, window, name):
        found = self.read(window, name)
        return struct.unpack(f"={len(found) // 4}I", found)

    def windows(self):
        """The windows that a taskbar has, the topmost first. A desktop without a window manager names none."""
        for window in reversed(self.numbers(self.root, "_NET_CLIENT_LIST_STACKING") or self.numbers(self.root, "_NET_CLIENT_LIST")):
            kind = next((kind for one in self.numbers(window, "_NET_WM_WINDOW_TYPE") for kind in KINDS
                         if one == self.atom("_NET_WM_WINDOW_TYPE_" + kind)), "NORMAL")
            if kind not in KINDS[:2] or self.atom("_NET_WM_STATE_SKIP_TASKBAR") in self.numbers(window, "_NET_WM_STATE"):
                continue
            name, group, *_ = (self.read(window, "WM_CLASS").decode("utf-8", "replace").casefold() + "\0\0").split("\0")
            yield Window(window, name, group, self.read(window, "_GTK_APPLICATION_ID").decode("utf-8", "replace").casefold(),
                         (*self.numbers(window, "_NET_WM_PID"), 0)[0], kind == "NORMAL")

    def ask(self, window, name, *data):
        """Ask the window manager for something, as a taskbar does."""
        self.lib.xcb_send_event(self.conn, 0, self.root, 0x180000, struct.pack(
            "=BBHII5I", 33, 32, 0, window, self.atom(name), *data, 0, 0, 0))

    def activate(self, window, time):
        """Have a window in front, with the keys. With the time an app would give, some window managers refuse it. Openbox leaves a
        window that is on another desktop where it is, so that desktop is asked for first."""
        there, here = self.numbers(window, "_NET_WM_DESKTOP"), self.numbers(self.root, "_NET_CURRENT_DESKTOP")
        if there and here and there[0] not in (here[0], EVERYWHERE):
            self.ask(self.root, "_NET_CURRENT_DESKTOP", there[0], time)
        self.ask(window, "_NET_ACTIVE_WINDOW", 2, time)
        # An answer comes once the server has passed the request on. BetterIcon's window goes after that.
        self.read(self.root, "_NET_ACTIVE_WINDOW")


def show_window(item, everyone, time):
    """Ask for the topmost window of a tile's app to come to the front, a window of its own before any dialog, and return it
    (Window), or None where there is none. everyone() gives all the apps there are (menu_apps). It is called only where a window
    could be this app's: looking for them takes longer than all the rest. time: the X server's present time."""
    app, apps, dialog = app_of(item), None, None
    with Server() as server:
        for window in server.windows():
            running = process(window.pid)
            if window.pid == os.getpid() or fit(app, window, running) == NOTHING:
                continue
            apps = apps or everyone()
            one = owner(window, running, apps)
            if one is None or not same(one, app):
                continue
            if window.main:
                break
            dialog = dialog or window
        else:
            window = dialog
        if window is not None:
            server.activate(window.id, time)
        return window


def in_front(window):
    """Whether a window that was asked for is in front, or another one of its program's, or one that belongs over it: the file
    chooser that an app has open can be a program of the desktop's, and so can a question that this one asks."""
    with Server() as server:
        now, seen = (*server.numbers(server.root, "_NET_ACTIVE_WINDOW"), 0)[0], []
        while now and now not in seen:
            if now == window.id or window.pid and window.pid in server.numbers(now, "_NET_WM_PID"):
                return True
            seen.append(now)
            now = (*server.numbers(now, "WM_TRANSIENT_FOR"), 0)[0]
    return False


def call(appid, startup):
    """Ask an app that has its desktop ID for a name on the session bus to show itself, as the Desktop Entry Specification has
    it, and return whether it is there and did. startup() gives the startup ID that lets it take the front."""
    name = entry_name(appid)
    if not Gio.dbus_is_name(name):
        return False
    try:
        bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        if not bus.call_sync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner",
                             GLib.Variant("(s)", (name,)), None, Gio.DBusCallFlags.NONE, ANSWER, None).unpack()[0]:
            return False
        token = startup()
        data = {key: GLib.Variant("s", token) for key in ("desktop-startup-id", "activation-token")} if token else {}
        bus.call_sync(name, "/" + name.replace(".", "/").replace("-", "_"), "org.freedesktop.Application", "Activate",
                      GLib.Variant("(a{sv})", (data,)), None, Gio.DBusCallFlags.NO_AUTO_START, ANSWER, None)
    except GLib.Error:
        # It has the name for something else, or gives no answer.
        return False
    return True
