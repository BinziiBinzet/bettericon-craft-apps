"""The two-tab WebKit window and its screen-space divider."""
import json
import os
import threading
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from gi.repository import Gdk, GdkPixbuf, GdkX11, Gio, GLib, Gtk, WebKit2

import webp
from catalog import MINIMUM, PROJECT, frame_at, larger, log, reason, tab_size
from packs import scaled

# The app runs as an X11 client. In a Wayland session that is XWayland.
WAYLAND = os.environ.get("XDG_SESSION_TYPE") == "wayland" or bool(os.environ.get("WAYLAND_DISPLAY"))
TRANSPARENT = Gtk.CssProvider()
TRANSPARENT.load_from_data(b"window { background-color: rgba(0, 0, 0, 0); }")
# What a dialog leaves free of the work area's width and height, which holds the frame and the title bar a window manager
# gives it, and the least height and the inner margin of a list that scrolls in one, in pixels.
SPARE, LEAST, INSET = (24, 72), 72, 8
# How much wider than at first GTK's file chooser can be at its least, once it shows folders with long names, and the width
# its list of places gets where there is no room for that.
NAMES, PLACES = 200, 160
# The sizes of the pictures the page asks for, in pixels: the next larger one for the size its tiles have. For the first four it
# gets a copy of that size (Copies), and above them the file itself.
STEPS = (64, 96, 128, 256, 512, 1024, 4096)


class Copies:
    """Small copies of the pictures on the page's tiles. Artwork has a thousand pixels a side and more, and the page would read
    and shrink all of them each time it draws a tile. A copy is made when it is first asked for, apart from the main thread, and
    kept on the disk (place). All of them together take up to LIMIT bytes (tidy)."""
    LIMIT = 64 * 1024 * 1024

    def __init__(self, folder):
        self.folder, self.pool = folder, ThreadPoolExecutor(webp.THREADS)

    def place(self, path, side):
        """Where the copy of a file for tiles of up to side pixels is: in a folder for that size, at the file's path, and named by the
        file's time and size, so it counts only while the file is the same. The time alone doesn't tell: all files from Flatpak
        have the same one."""
        now = os.stat(path)
        # Without .. in it, which an app's own icon can have in its path, the copy stays inside the folder.
        return self.folder / side / os.path.normpath(path).lstrip("/") / f"{now.st_mtime_ns}-{now.st_size}.png"

    def find(self, path, side, then):
        """Call then(file) with what to draw a tile of up to side pixels from, at once where the copy is there. One is empty where the
        computer lost its power before the disk had it."""
        try:
            copy = self.place(path, side)
            if copy.stat().st_size:
                then(copy)
                return
        except OSError:
            pass
        def answer(made):
            if not made.cancelled():
                GLib.idle_add(then, made.result())
        self.pool.submit(self.make, Path(path), side).add_done_callback(answer)

    def make(self, path, side):
        """Make a copy and return it, or else the file itself: of a picture that is small already, of one that has no size of its
        own, as an SVG, and of one that can't be read, which is told as the page asks for it."""
        try:
            copy, side = self.place(path, side), int(side)
            if path.suffix.lower() == ".png":
                # An app's own icon can have any size.
                found, *size = GdkPixbuf.Pixbuf.get_file_info(str(path))
                if found is None or not side < max(size) <= STEPS[-1]:
                    return path
            elif path.suffix.lower() != ".webp":
                return path
            image = scaled(path)
            size = image.get_width(), image.get_height()
            if max(size) <= side:
                return path
            image = image.scale_simple(*(max(1, round(n * side / max(size))) for n in size), GdkPixbuf.InterpType.HYPER)
            copy.parent.mkdir(parents=True, exist_ok=True)
            fresh = copy.with_name(f".{threading.get_ident()}")
            fresh.write_bytes(image.save_to_bufferv("png", ["compression"], ["3"])[1])
            os.replace(fresh, copy)
            return copy
        except (OSError, ValueError, GLib.Error):
            return path

    def tidy(self):
        """Take away the copies of files that are gone or others by now, as after an update or the removal of a pack, and those
        made longest ago while all of them together take more than LIMIT."""
        kept, room = [], self.LIMIT
        for folder, _, names in os.walk(self.folder, topdown=False):
            for copy in (Path(folder, name) for name in names):
                try:
                    side, *path, _ = copy.relative_to(self.folder).parts
                    if copy == self.place(Path("/", *path), side):
                        kept.append((copy.stat().st_ctime_ns, copy.stat().st_size, copy))
                        continue
                except (OSError, ValueError):
                    pass
                copy.unlink(missing_ok=True)
            try:
                os.rmdir(folder)
            except OSError:
                # There are copies in it.
                pass
        for _, size, copy in sorted(kept, reverse=True):
            room -= size
            if room < 0:
                copy.unlink(missing_ok=True)


class Popup:
    def __init__(self, app, catalog, resources, action, report):
        self.catalog, self.action, self.report = catalog, action, report
        # Called before the window shows, for what the app looks at again each time it opens.
        self.before_show = None
        self.tab = "launcher"
        # The tab the Settings page goes back to, while the tray's Settings item waits for the window to open.
        self.settings_from = None
        self.ready = self.modal = self.native = False
        self.resize_timer = self.dismisser = 0
        # Whether the window had the focus since it was last shown, and whether it is yet to be seen where it was put.
        self.focused = self.placing = False
        self.desired = self.least = self.remember = None
        # What an edge is dragged from, and whether Escape has given up a drag whose button is still held.
        self.drag, self.dropped = None, False
        self.assets = {}
        self.copies = Copies(catalog.data / "pictures")
        # The cause for each picture that can't be read, by its key: the log names it once, not each time the page asks.
        self.unreadable = {}
        self.probe = None
        self.win = Gtk.ApplicationWindow(application=app, title="BetterIcon for ArtCraft")
        self.win.set_decorated(False)
        # With a compositor the window is transparent and the page draws its own rounded frame.
        screen = self.win.get_screen()
        self.rounded = screen.is_composited() and screen.get_rgba_visual() is not None
        if self.rounded:
            self.win.set_visual(screen.get_rgba_visual())
            self.win.set_app_paintable(True)
            self.win.get_style_context().add_provider(TRANSPARENT, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        self.win.set_skip_taskbar_hint(True)
        self.win.set_keep_above(True)
        self.win.connect("delete-event", lambda *_: self.hide())
        self.win.connect("configure-event", self.configured)
        self.win.connect("focus-out-event", self.focus_out)
        self.win.connect("focus-in-event", self.focus_in)
        self.win.connect("key-press-event", self.key)
        self.source = (resources / "Web" / "index.html").as_uri()
        self.web = None

    def create_web_view(self):
        settings = WebKit2.Settings()
        settings.set_hardware_acceleration_policy(WebKit2.HardwareAccelerationPolicy.NEVER)
        context = WebKit2.WebContext.new_ephemeral()
        context.register_uri_scheme("bettericon-art", self.art)
        manager = WebKit2.UserContentManager()
        manager.register_script_message_handler("betterIcon")
        manager.connect("script-message-received::betterIcon", self.message)
        # The page draws its own scroll bars in WebKitGTK (see data-gtk in popup.css).
        manager.add_script(WebKit2.UserScript.new(
            "document.documentElement.dataset.gtk = 'true';", WebKit2.UserContentInjectedFrames.TOP_FRAME,
            WebKit2.UserScriptInjectionTime.START, None, None))
        if self.rounded:
            manager.add_script(WebKit2.UserScript.new(
                "document.documentElement.dataset.rounded = 'true';", WebKit2.UserContentInjectedFrames.TOP_FRAME,
                WebKit2.UserScriptInjectionTime.START, None, None))
        self.web = WebKit2.WebView(web_context=context, user_content_manager=manager, settings=settings)
        if self.rounded:
            self.web.set_background_color(Gdk.RGBA(0, 0, 0, 0))
        self.web.connect("decide-policy", self.navigation)
        # Later, since WebKit is not done with the view yet.
        self.web.connect("web-process-terminated", lambda *_: GLib.idle_add(self.lost))
        overlay = Gtk.Overlay()
        overlay.add(self.web)
        self.add_resize_handles(overlay)
        self.win.add(overlay)
        overlay.show_all()
        self.web.load_uri(self.source)

    def lost(self):
        """The page's process has ended, as for want of memory, and with it what was open there. The next opening, which would
        show nothing, makes the page anew."""
        self.win.remove(self.win.get_child())
        self.web, self.ready = None, False
        self.action("dialogClosed", {"id": "update"})

    def add_resize_handles(self, overlay):
        start, end, fill = Gtk.Align.START, Gtk.Align.END, Gtk.Align.FILL
        direction = {start: -1, fill: 0, end: 1}
        handles = (
            ("w-resize", start, fill), ("e-resize", end, fill),
            ("n-resize", fill, start), ("s-resize", fill, end),
            ("nw-resize", start, start), ("ne-resize", end, start),
            ("sw-resize", start, end), ("se-resize", end, end),
        )
        for cursor_name, horizontal, vertical in handles:
            box = Gtk.EventBox(visible_window=False, above_child=True)
            box.set_halign(horizontal)
            box.set_valign(vertical)
            corner = horizontal != fill and vertical != fill
            thickness = 28 if corner else 8
            box.set_size_request(-1 if horizontal == fill else thickness, -1 if vertical == fill else thickness)
            cursor = Gdk.Cursor.new_from_name(box.get_display(), cursor_name)
            box.add_events(Gdk.EventMask.ENTER_NOTIFY_MASK | Gdk.EventMask.BUTTON_PRESS_MASK |
                           Gdk.EventMask.BUTTON1_MOTION_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK)
            box.connect("enter-notify-event", self.enter_handle, cursor)
            box.connect("button-press-event", self.press, direction[horizontal], direction[vertical])
            box.connect("motion-notify-event", self.dragged)
            box.connect("button-release-event", self.released)
            box.connect("grab-broken-event", self.grab_broken)
            overlay.add_overlay(box)

    def enter_handle(self, widget, event, cursor):
        event.window.set_cursor(cursor)
        return False

    def art(self, request):
        """A picture for the page, by the key that BetterIcon.art gave its file, and for a tile by its size too (STEPS)."""
        address, _, side = request.get_uri().partition("?size=")
        key = address.rsplit("/", 1)[-1]
        path = self.assets.get(key)
        if path is not None and side in map(str, STEPS[:4]):
            self.copies.find(path, side, lambda file: self.answer(request, key, file))
        else:
            self.answer(request, key, path)

    def answer(self, request, key, path):
        """Give the page a picture. One that can't be read is answered as an error, and the page asks for it once more. The page is
        not told why, so the log names the file and the cause."""
        try:
            if path is None:
                raise ValueError("Unknown artwork")
            file = Gio.File.new_for_path(str(path))
            info = file.query_info("standard::content-type,standard::size", 0, None)
            if not info.get_size():
                raise ValueError("The file is empty")
            stream, kind = file.read(None), Gio.content_type_get_mime_type(info.get_content_type())
        except (ValueError, GLib.Error) as exc:
            cause = getattr(exc, "message", None) or reason(exc)
            if self.unreadable.get(key) != cause:
                self.unreadable[key] = cause
                log(f"BetterIcon: the picture {key} ({path}) can't be read:", cause)
            request.finish_error(GLib.Error(cause, "bettericon", 1))
            return
        self.unreadable.pop(key, None)
        request.finish(stream, info.get_size(), kind)

    def navigation(self, web, decision, kind):
        if kind == WebKit2.PolicyDecisionType.NAVIGATION_ACTION:
            nav = decision.get_navigation_action()
            uri = nav.get_request().get_uri()
            if uri == self.source:
                decision.use()
            else:
                decision.ignore()
                if uri == PROJECT and nav.get_navigation_type() == WebKit2.NavigationType.LINK_CLICKED:
                    try:
                        Gio.AppInfo.launch_default_for_uri(PROJECT, self.win.get_application().launch_context())
                    except GLib.Error as exc:
                        self.report(str(exc))
            return True
        if kind == WebKit2.PolicyDecisionType.NEW_WINDOW_ACTION:
            decision.ignore()
            return True
        return False

    def js(self, method, *args):
        if self.ready:
            code = "window.betterIcon." + method + "(" + ",".join(json.dumps(x) for x in args) + ")"
            self.web.evaluate_javascript(code, -1, None, None, None, None, None)

    def at_rest(self, answer):
        """Ask the page whether none of its own menus, pack lists and dialogs is open: it answers in a moment, with answer(True)
        or answer(False)."""
        def told(web, task):
            try:
                answer(web.evaluate_javascript_finish(task).to_boolean())
            except GLib.Error:
                # The page is gone, and with it what was open there.
                answer(True)
        self.web.evaluate_javascript("!document.querySelector('#menu:not([hidden]), #packOptions:not([hidden]), dialog[open]')",
                                     -1, None, None, None, told)

    def message(self, manager, result):
        try:
            obj = json.loads(result.get_js_value().to_json(0))
            name = obj.pop("action")
            self.action(name, obj)
        except Exception as exc:
            self.report(exc)

    def hide(self):
        if not (self.modal or self.native):
            self.flush_resize()
            self.win.hide()
        return True

    def stay(self):
        if self.dismisser:
            GLib.source_remove(self.dismisser)
            self.dismisser = 0

    def focus_in(self, *_):
        self.focused = True
        self.stay()
        return False

    def focus_out(self, *_):
        self.stay()
        if not self.focused:
            return False
        working = self.win.get_application().working
        meanwhile = working()

        def dismiss():
            self.dismisser = 0
            # A message of BetterIcon's own that nothing waits for, as at a start, opens beside the window and takes the focus.
            messages = [win for win in Gtk.Window.list_toplevels() if isinstance(win, Gtk.Dialog)]
            # What comes of some work is told here: a window that is left meanwhile stays until it was in front once more.
            if not any(win.is_active() for win in (self.win, *messages)) and self.drag is None and not (meanwhile or working()):
                self.hide()
            return False
        self.dismisser = GLib.timeout_add(180, dismiss)
        return False

    def bounds(self):
        x, y = self.win.get_position()
        w, h = self.win.get_size()
        return (x, y, w, h)

    def limit(self, point):
        display = Gdk.Display.get_default()
        monitor = display.get_monitor_at_point(*point) or display.get_primary_monitor() or display.get_monitor(0)
        work = monitor.get_workarea()
        left, top = work.x, work.y
        right, bottom = left + work.width, top + work.height
        tray = self.win.get_application().tray
        if tray.is_embedded():
            ok, _, rect, orientation = tray.get_geometry()
            geom = monitor.get_geometry()
            cx, cy = rect.x + rect.width // 2, rect.y + rect.height // 2
            if ok and geom.x <= cx < geom.x + geom.width and geom.y <= cy < geom.y + geom.height:
                # XEmbed hosts may leave their strip out of the reported work area.
                if orientation == Gtk.Orientation.VERTICAL:
                    if cx < geom.x + geom.width // 2:
                        left = max(left, rect.x + rect.width + 2)
                    else:
                        right = min(right, rect.x - 2)
                elif cy < geom.y + geom.height // 2:
                    top = max(top, rect.y + rect.height + 2)
                else:
                    bottom = min(bottom, rect.y - 2)
        return left, top, max(1, right - left), max(1, bottom - top)

    def room(self):
        """The work area of the monitor the window is on, or of the pointer's while the window is closed."""
        if self.win.get_visible():
            x, y, w, h = self.bounds()
            return self.limit((x + w // 2, y + h // 2))
        return self.limit(tuple(Gdk.Display.get_default().get_default_seat().get_pointer().get_position()[1:]))

    @staticmethod
    def drawn(dialog):
        """(the height of the title bar, the width and the height of the shadow) that a dialog draws itself, as under GNOME. They
        are a part of its size there. The title bar is one that SPARE has room for, and nobody misses the shadow."""
        bar = dialog.get_titlebar()
        if bar is None:
            return 0, 0, 0
        whole, inner, top = (widget.get_preferred_size()[0] for widget in (dialog, dialog.get_content_area(), bar))
        return top.height, whole.width - max(inner.width, top.width), whole.height - inner.height - top.height

    def excess(self, dialog):
        """How much wider and how much higher a message dialog is than there is room for. Neither is above 0 where it fits."""
        size, (_, _, width, height), (bar, beside, above) = dialog.get_preferred_size()[1], self.room(), self.drawn(dialog)
        return size.width - beside - width + SPARE[0], size.height - above - bar - height + SPARE[1]

    def shorten(self, dialog):
        """Give a message dialog that is too wide shorter lines, of its title and its text."""
        wider = self.excess(dialog)[0]
        lines = [line for line in dialog.get_message_area().get_children() if isinstance(line, Gtk.Label)]
        longest = max(line.get_preferred_width()[1] for line in lines)
        for line in lines if wider > 0 else ():
            line.set_max_width_chars(max(20, line.get_max_width_chars() * (longest - wider) // longest))

    def settle(self, dialog):
        """Put a dialog that has its size in the middle of the window, and inside the work area as a whole."""
        left, top, width, height = room = self.room()
        x, y, w, h = self.bounds() if self.win.get_visible() else room
        size, (_, beside, above) = dialog.get_preferred_size()[1], self.drawn(dialog)
        wide, high = size.width - beside, size.height - above
        dialog.move(max(left, min(x + (w - wide) // 2, left + width - wide)),
                    max(top, min(y + (h - high) // 2, top + height - high)))

    def hold(self, dialog):
        """Keep a dialog that can be resized, the list of apps to add or GTK's file chooser, no larger than there is room
        for. The chooser has a least size of its own. Where that is too large, the chooser scrolls above its buttons, and
        so do the names in its list of places, which would push the files aside."""
        width, height = self.room()[2] - SPARE[0], self.room()[3] - SPARE[1]
        bar, beside, above = self.drawn(dialog)
        most = Gdk.Geometry()
        most.max_width, most.max_height = width + beside, height + bar + above
        dialog.set_geometry_hints(None, most, Gdk.WindowHints.MAX_SIZE)
        content = dialog.get_content_area()
        chooser = next((child for child in content.get_children() if isinstance(child, Gtk.FileChooserWidget)), None)
        if chooser is None:
            wide, high = dialog.get_default_size()
            dialog.set_default_size(min(wide, width), min(high, height))
            return
        least = dialog.get_preferred_size()[0]
        if least.width - beside + NAMES <= width and least.height - bar - above <= height:
            return

        def narrow(widget):
            if isinstance(widget, Gtk.PlacesSidebar):
                widget.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.AUTOMATIC)
                widget.set_size_request(PLACES, -1)
            elif isinstance(widget, Gtk.Entry):
                # The name of a file to save, which stands in the title bar where the dialog draws one.
                widget.set_width_chars(20)
            elif isinstance(widget, Gtk.Container):
                widget.forall(narrow)
        narrow(dialog)
        content.remove(chooser)
        view = Gtk.Viewport(shadow_type=Gtk.ShadowType.NONE, visible=True)
        view.add(chooser)
        area = Gtk.ScrolledWindow(overlay_scrolling=False, visible=True)
        area.add(view)
        content.pack_start(area, True, True, 0)

    def fit_rows(self, dialog, rows, area):
        """Keep a message dialog with rows, which scroll in area, inside the work area of the monitor the window is on. One
        that fits stays as it is. Otherwise its text scrolls along with rows to choose from, so the title and the buttons are
        always in view, and as many rows as there is room for. What changes in a review is a list box, and its text is short."""
        if max(self.excess(dialog)) <= 0:
            return
        self.shorten(dialog)
        if isinstance(rows, Gtk.Box):
            message = dialog.get_message_area()
            text = message.get_children()[1]
            message.remove(text)
            rows.pack_start(text, False, False, 0)
            rows.reorder_child(text, 0)
        wide = rows.get_preferred_width()[1]
        area.set_propagate_natural_width(False)
        area.set_size_request(wide, -1)
        area.set_max_content_height(LEAST)
        area.set_size_request(wide - max(0, self.excess(dialog)[0]), -1)
        area.set_max_content_height(max(LEAST, LEAST - self.excess(dialog)[1]))
        self.settle(dialog)

    def fit(self, dialog):
        """Keep a message dialog inside the work area of the monitor the window is on. One that fits stays as it is.
        Otherwise it gets shorter lines and, where it is still too large, an area of its own for its text, which scrolls by
        the wheel and the keys, so the title and the buttons are always in view."""
        if max(self.excess(dialog)) <= 0:
            return
        text = dialog.get_message_area().get_children()[-1]
        wide = text.get_preferred_width()[1] + 2 * INSET
        self.shorten(dialog)
        if max(self.excess(dialog)) <= 0:
            self.settle(dialog)
            return
        text.hide()
        view = Gtk.TextView(editable=False, cursor_visible=False, accepts_tab=False, wrap_mode=Gtk.WrapMode.WORD_CHAR,
                            left_margin=INSET, right_margin=INSET, top_margin=INSET, bottom_margin=INSET)
        view.get_accessible().set_name(dialog.get_property("text"))
        view.get_buffer().set_text(text.get_text())
        view.get_buffer().place_cursor(view.get_buffer().get_start_iter())
        area = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER, shadow_type=Gtk.ShadowType.IN, overlay_scrolling=False)
        area.add(view)

        def ends(_, event):
            """The first and the last line. GTK keeps these keys for the cursor, which a list does not show."""
            reach = area.get_vadjustment()
            if event.keyval in (Gdk.KEY_Home, Gdk.KEY_KP_Home):
                reach.set_value(reach.get_lower())
            elif event.keyval in (Gdk.KEY_End, Gdk.KEY_KP_End):
                reach.set_value(reach.get_upper())
            else:
                return False
            return True
        view.connect("key-press-event", ends)
        dialog.get_message_area().pack_start(area, True, True, 0)
        area.set_min_content_width(wide)
        area.set_min_content_height(LEAST)
        area.show_all()
        # What the dialog needs around the list tells how much is left for it.
        area.set_min_content_width(wide - max(0, self.excess(dialog)[0]))
        self.shorten(dialog)
        area.set_min_content_height(max(LEAST, LEAST - self.excess(dialog)[1]))
        self.settle(dialog)
        view.grab_focus()

    def place(self, tab, join, work):
        self.tab = tab
        bounds = frame_at(self.catalog.prefs, tab, join, work)
        x, y, w, h = bounds
        mw, mh = MINIMUM[tab]
        self.least = min(mw, w), min(mh, h)
        # A window that is to grow gets its least size once it has grown (configured). A window manager would first make it that
        # size, and word of that can come last, as if the user had wanted it.
        self.win.set_size_request(*map(min, self.least, self.win.get_size() if self.win.get_visible() else self.least))
        self.desired = bounds
        self.win.resize(w, h)
        self.win.move(x, y)

    def switch(self, tab):
        if tab not in MINIMUM or self.modal:
            return
        self.flush_resize()
        x, y, w, _ = self.bounds()
        join = (x + w // 2, y)
        self.place(tab, join, self.limit(join))
        self.js("tab", tab)

    def locate(self, found):
        """Call found(x, y) with the pointer's position.

        Under XWayland the X server learns the position only while the pointer is over one of its
        windows, so a query can return the place where the pointer last was. A transparent window
        across the monitors makes the compositor report the position. It closes at the first report.
        """
        display = Gdk.Display.get_default()
        pointer = display.get_default_seat().get_pointer()
        screen = self.win.get_screen()
        if not WAYLAND or not screen.is_composited() or screen.get_rgba_visual() is None:
            _, x, y = pointer.get_position()
            found(x, y)
            return
        boxes = [display.get_monitor(i).get_geometry() for i in range(display.get_n_monitors())]
        left, top = min(b.x for b in boxes), min(b.y for b in boxes)
        right, bottom = max(b.x + b.width for b in boxes), max(b.y + b.height for b in boxes)
        probe = self.probe = Gtk.Window(type=Gtk.WindowType.POPUP)
        probe.set_visual(screen.get_rgba_visual())
        probe.get_style_context().add_provider(TRANSPARENT, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        probe.add_events(Gdk.EventMask.POINTER_MOTION_MASK)
        # With the pointer at rest no motion event comes, but once the probe is up the X server learns where the
        # pointer is. A position that differs from the one it had is that place: the window need not wait out the
        # 150 ms. A pointer still where the X server last saw it waits as before.
        _, last_x, last_y = pointer.get_position()

        def finish(position=None):
            if self.probe is not probe:
                return
            self.probe = None
            probe.destroy()
            if position is None:
                _, x, y = pointer.get_position()
            else:
                x, y = position
            found(int(x), int(y))

        def moved(_widget, event):
            # The first crossing event can still carry the old position. A motion event is current.
            if self.probe is probe:
                GLib.source_remove(timer)
                finish((event.x_root, event.y_root))
            return True

        def expired():
            finish()
            return False

        def learned():
            if self.probe is not probe:
                return False
            _, x, y = pointer.get_position()
            if (x, y) == (last_x, last_y):
                return True
            GLib.source_remove(timer)
            finish((x, y))
            return False

        probe.connect("motion-notify-event", moved)
        timer = GLib.timeout_add(150, expired)
        # One pixel short of each edge, so the compositor does not treat it as a fullscreen window.
        probe.move(left + 1, top + 1)
        probe.resize(max(1, right - left - 2), max(1, bottom - top - 2))
        probe.show()
        GLib.timeout_add(10, learned)

    def open(self, source="launcher", tray_rect=None, orientation=None, settings=None):
        if self.modal or self.native:
            self.win.present()
            return
        if self.probe is not None:
            return
        self.settings_from = settings
        self.flush_resize()
        if source == "tray" and self.win.get_visible():
            self.hide()
            return
        if self.web is None:
            self.create_web_view()
        if tray_rect:
            self.show_at(source, orientation, tray_rect.x + tray_rect.width // 2, tray_rect.y + tray_rect.height // 2)
        else:
            self.locate(lambda x, y: self.show_at(source, orientation, x, y))

    def open_settings(self):
        """The Settings page, which the page shows in place of the tabs at the size of Manage Icons. Back returns to
        the tab the window showed, or to the Launcher when the window was closed."""
        if self.modal or self.native:
            self.win.present()
            return
        if not self.win.get_visible():
            self.open("manage", settings="launcher")
            return
        origin = self.tab
        if origin != "manage":
            self.switch("manage")
        self.win.present_with_time(Gdk.CURRENT_TIME)
        self.js("settings", origin)

    def show_at(self, source, orientation, x, y):
        # The user asks for the window now, in ways GDK takes no note of. By the time of their last click in it, a window they have
        # used since, such as the one a tile switched to, could keep the keys. This waits for the server, so it comes before the
        # window gets its place: the window manager would have one half of that before the other.
        self.win.realize()
        window = self.win.get_window()
        window.set_user_time(GdkX11.x11_get_server_time(window))
        tab = larger(self.catalog.prefs) if source == "tray" else ("manage" if source == "manage" else "launcher")
        bx, by, bw, bh = work = self.limit((x, y))
        _, h = tab_size(self.catalog.prefs, tab)
        if source == "tray" and orientation != Gtk.Orientation.VERTICAL:
            top = by if y < by + bh // 2 else by + bh - min(h, bh)
        else:
            top = y - min(h, bh) // 2
        self.place(tab, (x, top), work)
        if self.before_show:
            self.before_show()
        # The focus the window lost as it was closed a moment ago must not close it again, whenever word of that comes.
        self.stay()
        self.focused = self.win.get_visible() and self.focused
        self.placing = not self.win.get_visible()
        self.win.show()
        self.win.present_with_time(Gdk.CURRENT_TIME)
        self.web.grab_focus()
        self.js("reset", tab)
        if self.settings_from and self.ready:
            self.js("settings", self.settings_from)
            self.settings_from = None

    def press(self, widget, ev, horizontal, vertical):
        if ev.button != 1 or ev.type != Gdk.EventType.BUTTON_PRESS or self.modal or self.native:
            return False
        self.flush_resize()
        self.desired, self.dropped = None, False
        # On XWayland, a compressed motion event can wait until button release.
        ev.window.set_event_compression(False)
        self.drag = (self.bounds(), ev.x_root, ev.y_root, horizontal, vertical)
        return True

    def resize_to_pointer(self, event):
        (x, y, w, h), start_x, start_y, horizontal, vertical = self.drag
        minimum = self.win.get_size_request()
        width = max(minimum.width, w + horizontal * round(event.x_root - start_x))
        height = max(minimum.height, h + vertical * round(event.y_root - start_y))
        # Screen coordinates keep the opposite edge fixed as the input window moves.
        if horizontal < 0 or vertical < 0:
            self.win.move(x + (w - width if horizontal < 0 else 0), y + (h - height if vertical < 0 else 0))
        self.win.resize(width, height)
        return width, height

    def dragged(self, widget, event):
        if self.drag is None:
            return False
        self.resize_to_pointer(event)
        return True

    def key(self, widget, event):
        """Escape while an edge is dragged gives the window the size and the place it had. The rest of the drag counts for
        nothing, and the page, which would close with that key, does not get it, however long it is held."""
        if event.keyval != Gdk.KEY_Escape or self.drag is None:
            return event.keyval == Gdk.KEY_Escape and self.dropped
        self.desired = x, y, w, h = self.drag[0]
        self.drag, self.dropped = None, True
        self.win.resize(w, h)
        self.win.move(x, y)
        return True

    def released(self, widget, event):
        if event.button == 1:
            self.dropped = False
        if self.drag is None or event.button != 1:
            return False
        initial_size = self.drag[0][2:]
        size = self.resize_to_pointer(event)
        self.drag = None
        if size != initial_size:
            self.queue_resize(size)
        return True

    def grab_broken(self, widget, event):
        self.dropped = False
        if self.drag is not None:
            self.drag = None
            self.queue_resize(tuple(self.win.get_size()))
        return False

    def configured(self, widget, event):
        if self.drag is not None or not self.win.get_visible():
            return False
        if self.desired is not None and (event.width, event.height) == self.desired[2:]:
            # A window manager can put a window that was shown before back where it was then. Once is enough to say again.
            if self.placing and self.win.get_position() != tuple(self.desired[:2]):
                self.win.move(*self.desired[:2])
            self.win.set_size_request(*self.least)
            self.placing = False
            self.remember = None
            return False
        self.queue_resize((event.width, event.height))
        return False

    def queue_resize(self, size):
        if self.resize_timer:
            GLib.source_remove(self.resize_timer)
        self.remember = (self.tab, size)
        self.resize_timer = GLib.timeout_add(230, self.flush_resize)

    def flush_resize(self):
        if self.resize_timer:
            GLib.source_remove(self.resize_timer)
            self.resize_timer = 0
        if self.drag is not None:
            self.remember = (self.tab, tuple(self.win.get_size()))
            self.drag = None
        item, self.remember = self.remember, None
        if item and item[0] == self.tab and self.win.get_visible():
            tab, size = item
            sizes = dict(self.catalog.prefs["sizes"])
            sizes[tab] = list(size)
            self.catalog.update(sizes=sizes)
            x, y, w, _ = self.bounds()
            join = (x + w // 2, y)
            self.place(tab, join, self.limit(join))
        return False
