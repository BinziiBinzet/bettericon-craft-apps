#!/usr/bin/env bash
set -euo pipefail
if [[ "$1" != --private-session ]]; then
    package=$(realpath "$1")
    fixture=$(mktemp -d)
    mkdir -p "$fixture/home" "$fixture/run" "$fixture/settings" "$fixture/state" "$fixture/system/applications"
    chmod 700 "$fixture/run"
    # The icon theme decides which file icon GTK draws. Without this GTK 3 takes the host's /etc/gtk-3.0/settings.ini.
    mkdir -p "$fixture/settings/gtk-3.0" "$fixture/settings/gtk-4.0"
    printf '[Settings]\ngtk-icon-theme-name=Adwaita\n' | tee "$fixture/settings/gtk-3.0/settings.ini" > "$fixture/settings/gtk-4.0/settings.ini"
    touch "$fixture/home/.bettericon-test-home"
    echo "Test files and logs: $fixture"
    export HOME="$fixture/home" XDG_RUNTIME_DIR="$fixture/run" XDG_DATA_HOME="$fixture/home/.local/share"
    export XDG_CONFIG_HOME="$fixture/settings" XDG_CACHE_HOME="$fixture/home/.cache" XDG_STATE_HOME="$fixture/state"
    # The checks count ArtCraft apps, so the machine's own desktop entries stay out of the session.
    # Its themes, icons, schemas and file types are still used, through links to everything else.
    data="$fixture/system"
    for shared in /usr/local/share /usr/share; do
        mirror="$fixture/machine$(tr / - <<< "$shared")"
        mkdir -p "$mirror"
        for item in "$shared"/*; do
            if [[ -e $item && $(basename "$item") != applications ]]; then ln -s "$item" "$mirror/"; fi
        done
        data="$data:$mirror"
    done
    export XDG_DATA_DIRS="$data" GSETTINGS_BACKEND=memory
    # Nothing asks GitHub for BetterIcon's own updates, unless a check names a server of its own.
    export BETTERICON_UPDATE_FEED="${BETTERICON_UPDATE_FEED:-none}"
    export XDG_CURRENT_DESKTOP=XFCE XDG_SESSION_TYPE=x11 GDK_BACKEND=x11
    unset WAYLAND_DISPLAY DBUS_SESSION_BUS_ADDRESS AT_SPI_BUS_ADDRESS
    if [[ "${2:-}" == --mutter-resize ]]; then
        export XDG_CURRENT_DESKTOP=GNOME XDG_SESSION_TYPE=wayland XWAYLAND_NO_GLAMOR=1 LIBGL_ALWAYS_SOFTWARE=1
        unset DISPLAY XAUTHORITY
        options=(--wayland --headless --virtual-monitor 1440x1000)
        if [[ -n "${MUTTER_PLUGIN:-}" ]]; then options+=(--mutter-plugin="$MUTTER_PLUGIN"); fi
        exec dbus-run-session -- mutter "${options[@]}" -- bash "$0" --private-session "$package" "$fixture" --mutter-resize
    fi
    exec dbus-run-session -- xvfb-run -a -s '-screen 0 1440x1000x24 -nolisten tcp' bash "$0" --private-session "$package" "$fixture"
fi
package=$2
fixture=$3
# The real update in place installs this package in a home of its own.
export BETTERICON_TEST_PACKAGE="$package"
[[ -f "$HOME/.bettericon-test-home" ]]
dbus-update-activation-environment DISPLAY XAUTHORITY XDG_CURRENT_DESKTOP XDG_SESSION_TYPE XDG_RUNTIME_DIR
if [[ "${4:-}" == --mutter-resize ]]; then
    "$package/install.sh" --no-start
    root="$XDG_DATA_HOME/bettericon-desktop"
    exec "$root/venv/bin/python" "$(dirname "$0")/test-desktop.py" "$root/current" --resize-only
fi
cat > "$fixture/wm.xml" <<'XML'
<openbox_config xmlns="http://openbox.org/3.4/rc"><focus><focusNew>yes</focusNew></focus></openbox_config>
XML
# Without its themes, which lie beside it where it was only unpacked, openbox ends at once.
XDG_DATA_DIRS="$(dirname "$(dirname "$(command -v openbox)")")/share:$XDG_DATA_DIRS" openbox --config-file "$fixture/wm.xml" > "$fixture/wm.log" 2>&1 &
wm=$!
trayer --edge top --align right --widthtype request --height 26 > "$fixture/panel.log" 2>&1 &
panel=$!
trap 'kill "$panel" "$wm" 2>/dev/null || true' EXIT
"$package/install.sh" --no-start
# The installer notes an upgrade only when it replaces an earlier installation; a first installation offers the packs.
first_marker=no
if [[ -e "$XDG_DATA_HOME/bettericon-desktop/upgraded" ]]; then first_marker=yes; fi
desktop-file-validate "$XDG_DATA_HOME/applications/com.omegadarling.BetterIcon.desktop"
autostart="$XDG_CONFIG_HOME/autostart/com.omegadarling.BetterIcon.desktop"
desktop-file-validate "$autostart"
bin="$HOME/.local/bin/bettericon"
root="$XDG_DATA_HOME/bettericon-desktop"
[[ "$("$bin" --version)" == "$(cat "$(dirname "$0")/desktop/VERSION")" ]]
"$root/venv/bin/python" "$(dirname "$0")/test-desktop.py" "$root/current"
"$bin" --tray > "$fixture/restart.log" 2>&1 &
pid=$!
for i in {1..90}; do
    if gdbus call --session --dest org.freedesktop.DBus --object-path /org/freedesktop/DBus --method org.freedesktop.DBus.NameHasOwner com.omegadarling.BetterIcon | grep -q true; then break; fi
    sleep .1
done
gtk-launch com.omegadarling.BetterIcon
wid=
for i in {1..100}; do
    # XEmbed also exposes a small window with the application's title.
    for candidate in $(xdotool search --onlyvisible --name '^BetterIcon for ArtCraft$' || true); do
        size=$(xdotool getwindowgeometry --shell "$candidate") || continue
        if grep -qx 'WIDTH=326' <<< "$size" && grep -qx 'HEIGHT=258' <<< "$size"; then
            wid=$candidate
            break 2
        fi
    done
    sleep .1
done
[[ -n "$wid" ]]
echo 'PASS desktop entry focuses the running launcher at the saved size after restart'
"$bin" --manage
for i in {1..60}; do
    size=$(xdotool getwindowgeometry --shell "$wid")
    if grep -q '^WIDTH=836$' <<< "$size"; then break; fi
    sleep .1
done
grep -q '^HEIGHT=606$' <<< "$size"
echo 'PASS installed executable reopens Manage Icons at its separate saved size'
read -r tray_x tray_y < "$HOME/tray-center"
xdotool mousemove "$tray_x" "$tray_y" click 3
sleep .3
xdotool key End Return
for i in {1..50}; do
    if ! kill -0 "$pid" 2>/dev/null; then break; fi
    sleep .1
done
if kill -0 "$pid" 2>/dev/null; then
    "$bin" --quit
    echo 'The Exit BetterIcon tray item did not quit the installed application.' >&2
    exit 1
fi
wait "$pid"
echo 'PASS the Exit BetterIcon tray option closes the installed application'
mkdir -p "$root/versions/0.0.0-earlier/Packs"
touch "$root/versions/0.0.0-earlier/Packs/artwork.png"
# Opening at login is turned off in the desktop's own settings, in the entry of an earlier version.
turned_off=$'Hidden=true\nX-GNOME-Autostart-enabled=false'
{ sed 's/ --tray/ --earlier/' "$root/login.desktop"; echo "$turned_off"; } > "$autostart"
"$package/install.sh" --no-start
[[ ! -e "$root/versions/0.0.0-earlier" && "$(find "$root/versions" -mindepth 1 -maxdepth 1 | wc -l)" == 1 && -d "$(readlink -f "$root/current")/desktop" ]]
echo 'PASS installing removes the folders of earlier versions and keeps the current one'
marker_title='the installer leaves its upgrade marker only when it replaces an earlier installation, so a first installation is offered the packs and an upgrade is not'
if [[ $first_marker == no && -f "$root/upgraded" ]]; then
    echo "PASS $marker_title"
else
    echo "FAIL $marker_title; after the first installation: $first_marker, after the second: $([[ -f "$root/upgraded" ]] && echo yes || echo no)"
    [[ "${BETTERICON_TEST_PROBE:-}" == 1 ]] || exit 1
fi
# A BetterIcon that runs while the installer replaces its files. Versions up to 1.36.2 stayed without a window after a start
# that failed and never answered --quit. A stand-in for one is made the installed version: it keeps every command line, so
# whoever sent one waits, or with "answers" it answers and stays, as while a dialog is open.
verdict() {
    if [[ $1 == 0 ]]; then
        echo "PASS $2"
    else
        echo "FAIL $2; $3"
        [[ "${BETTERICON_TEST_PROBE:-}" == 1 ]] || exit 1
    fi
}
[[ "$(cat "$autostart")" == "$(cat "$root/login.desktop")"$'\n'"$turned_off" ]] && good=0 || good=1
verdict $good "an update keeps opening at login turned off, in an entry with the new version's command" "$(cat "$autostart")"
rm "$autostart"
newest=$(readlink -f "$root/current")
stand_in="$root/versions/0.0.0-stand-in"
mkdir -p "$stand_in/desktop" "$fixture/elsewhere/desktop"
cat > "$fixture/elsewhere/desktop/bettericon.py" <<'PY'
import sys
from gi.repository import Gio


class StandIn(Gio.Application):
    def __init__(self):
        super().__init__(application_id="com.omegadarling.BetterIcon", flags=Gio.ApplicationFlags.HANDLES_COMMAND_LINE)
        self.kept = []

    def do_startup(self):
        Gio.Application.do_startup(self)
        self.hold()

    def do_command_line(self, command):
        if "answers" not in sys.argv:
            self.kept.append(command)
        return 0


raise SystemExit(StandIn().run(sys.argv))
PY
cp "$fixture/elsewhere/desktop/bettericon.py" "$stand_in/desktop/bettericon.py"
# Start a program that takes BetterIcon's name on the bus, run the installer beside it, and note what became of both.
install_beside() {
    "$@" > "$fixture/stand-in.log" 2>&1 &
    other=$!
    for i in {1..90}; do
        if gdbus call --session --dest org.freedesktop.DBus --object-path /org/freedesktop/DBus --method org.freedesktop.DBus.NameHasOwner com.omegadarling.BetterIcon | grep -q true; then break; fi
        sleep .1
    done
    said=$("$package/install.sh" --no-start 2>&1) && code=0 || code=$?
    sleep .3
    if kill -0 "$other" 2>/dev/null; then
        alive=yes
        kill "$other"
    else
        alive=no
    fi
    wait "$other" 2>/dev/null || true
    now=$(readlink -f "$root/current")
    outcome="exit code $code, still running $alive, installed $(basename "$now"): $said"
}
ln -sfn "$stand_in" "$root/current"
install_beside "$bin" --tray answers
[[ $code == 1 && $alive == yes && $now == "$stand_in" && $said == *"Close the active BetterIcon dialog"* ]] && good=0 || good=1
verdict $good "the installer changes nothing while a BetterIcon that answers stays open, and asks to close its dialog" "$outcome"
install_beside "$bin" --tray
[[ $code == 0 && $alive == no && $now == "$newest" && ! -e $stand_in ]] && good=0 || good=1
verdict $good "a BetterIcon that doesn't answer, as versions up to 1.36.2 after a start that failed, is ended and replaced by the installer" "$outcome"
# While it writes icons it holds this lock and answers nothing either.
mkdir -p "$stand_in/desktop"
cp "$fixture/elsewhere/desktop/bettericon.py" "$stand_in/desktop/bettericon.py"
ln -sfn "$stand_in" "$root/current"
owned() { gdbus call --session --dest org.freedesktop.DBus --object-path /org/freedesktop/DBus --method org.freedesktop.DBus.NameHasOwner com.omegadarling.BetterIcon | grep -q true; }
export -f owned
flock "$XDG_DATA_HOME/bettericon/desktop-backups.lock" bash -c 'sleep 14; if owned; then echo yes; else echo no; fi > "$1"' _ "$fixture/waited" &
writer=$!
install_beside "$bin" --tray
wait "$writer"
[[ $code == 0 && $alive == no && $now == "$newest" && $(cat "$fixture/waited") == yes ]] && good=0 || good=1
verdict $good "the installer ends no BetterIcon that is writing icons: it waits until that is done" "$outcome, still there as the writing ended: $(cat "$fixture/waited")"
[[ ! -e $autostart ]] && good=0 || good=1
verdict $good "an update doesn't bring back an entry for opening at login that was deleted" "$(ls -l "$autostart" 2>&1)"
ln -sfn "$newest" "$root/current"
install_beside "$root/venv/bin/python" "$fixture/elsewhere/desktop/bettericon.py"
[[ $code == 1 && $alive == yes && $said == *"End process $other and try again."* ]] && good=0 || good=1
verdict $good "a program that has BetterIcon's name but isn't the installed app is never ended, and the installer names it" "$outcome"
# A session that ended, or a BetterIcon that had to be ended, left the Launcher's shortcut in GNOME's settings.
keys=org.gnome.settings-daemon.plugins.media-keys
other=/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/other/
own=/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/bettericon/
if gsettings list-schemas 2>/dev/null | grep -qx "$keys"; then
    export GSETTINGS_BACKEND=keyfile
    gsettings set $keys custom-keybindings "['$other', '$own']"
    for path in $other $own; do gsettings set $keys.custom-keybinding:$path command "$([[ $path == "$own" ]] && echo "$bin" || echo mine) --launcher"; done
fi
uninstalled=$("$package/uninstall.sh")
echo "$uninstalled"
if [[ $GSETTINGS_BACKEND == keyfile ]]; then
    outcome="$(gsettings get $keys custom-keybindings), $(gsettings get $keys.custom-keybinding:$own command), $(gsettings get $keys.custom-keybinding:$other command)"
    [[ $outcome == "['$other'], '', 'mine --launcher'" ]] && good=0 || good=1
    verdict $good "uninstalling takes the Launcher's shortcut out of GNOME's settings and leaves other shortcuts there" "$outcome"
    export GSETTINGS_BACKEND=memory
else
    echo "GNOME's shortcut settings are not on this computer, so taking the shortcut back is not checked."
fi
[[ ! -e "$bin" && ! -e "$root" && ! -e "$autostart" ]]
[[ -f "$XDG_CONFIG_HOME/bettericon/preferences.json" && -d "$XDG_DATA_HOME/bettericon/personal" ]]
echo 'PASS installed application quits, reinstalls and uninstalls while preserving preferences and personal artwork'
grep -q 'App icons left applied keep the pack.s icons but no longer follow app updates' <<< "$uninstalled"
echo 'PASS the uninstall message says that app icons left applied no longer follow app updates'
mkdir "$root"
touch "$root/installed-by-bettericon"
"$package/install.sh" --no-start
[[ ! -e "$root/upgraded" ]] && cmp -s "$autostart" "$root/login.desktop" && good=0 || good=1
verdict $good "after an installation that stopped before there was a version to run, the next one is a first installation: BetterIcon opens at login" \
    "$(ls "$root" "$(dirname "$autostart")" 2>&1)"
"$package/uninstall.sh" > /dev/null
