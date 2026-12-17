"""BetterIcon's own updates: which release is the newest, what is new in it, and its archive for Linux. Everything comes
from the project's release pages on GitHub. GitHub's API is not used: it allows 60 requests an hour for each network
address. What a copy asks, and what later releases must keep, is in README.md, "Updates in place"."""
import hashlib
import html
import http.client
import json
import os
import re
import shutil
import subprocess
import tarfile
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ElementTree
from pathlib import Path

PROJECT = "https://github.com/BinziiBinzet/bettericon-craft-apps"
PAGE_LIMIT, MOST_PAGES, ARCHIVE_LIMIT = 4 * 1024 * 1024, 5, 512 * 1024 * 1024
MISMATCH = "The file doesn't match the checksum published with it."
TOO_LARGE = "The file is larger than BetterIcon can be."


class Unreachable(Exception):
    """GitHub gave no answer, or none that can be used. Trying again later may help."""


class Cancelled(Exception):
    """The user gave up the update."""


def parse_version(text):
    """A version as a release's tag, a file name or VERSION writes it: v1.37.0, 1.37.0, or with a fourth part, as a tuple
    of four numbers. A missing fourth part counts as 0, so 1.37.0 and 1.37.0.0 are the same. None when it is not one."""
    match = re.fullmatch(r"v?(\d{1,5})\.(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?", text or "")
    return tuple(int(part or 0) for part in match.groups()) if match else None


def version_text(version):
    return ".".join(map(str, version if version[3] else version[:3])) if version else ""


def archive_name(version):
    return f"BetterIcon-{version_text(version)}-Linux.tar.gz"


# ---- Release notes ----
TOKEN = re.compile(r"""<!--.*?-->|<(?P<end>/?)(?P<tag>[A-Za-z][A-Za-z0-9-]*)(?:"[^"]*"|'[^']*'|[^'">])*>|(?P<text>[^<]+|<)""", re.S)


def read_notes(page):
    """The blocks of a page of HTML, the notes GitHub shows for a release: {heading, level, runs: [{text, bold, italic,
    code}]}. Tags that say nothing about text are dropped and what they hold is kept, so a link is its words. Pictures,
    scripts and styles leave nothing. heading is 1 to 6 for a heading, level how deep in lists a point is, from 1."""
    blocks, runs, words = [], [], []
    state = dict(bold=0, italic=0, code=0, lists=0, silent=0, heading=0, level=0, space=False)

    def close():
        if words:
            runs.append(dict(text="".join(words), bold=state["bold"] > 0, italic=state["italic"] > 0, code=state["code"] > 0))
            words.clear()

    def finish():
        close()
        if runs:
            blocks.append(dict(heading=state["heading"], level=0 if state["heading"] else state["level"], runs=list(runs)))
        runs.clear()
        state["space"], state["level"] = False, 0

    def restyle():
        # A space between two styles belongs to the first.
        if state["space"]:
            words.append(" ")
            state["space"] = False
        close()

    for match in TOKEN.finditer(page or ""):
        if match.group("text") is not None:
            if state["silent"]:
                continue
            # Line breaks and spaces in HTML count as one space, and as none at a block's edges.
            for letter in html.unescape(match.group("text")):
                if letter.isspace():
                    state["space"] = bool(words or runs)
                    continue
                if unicodedata.category(letter) == "Cc":
                    continue
                if state["space"]:
                    words.append(" ")
                    state["space"] = False
                words.append(letter)
            continue
        tag = (match.group("tag") or "").lower()
        if not tag:
            continue
        end = bool(match.group("end"))
        step = -1 if end else 1
        if tag in ("strong", "b", "em", "i", "code", "kbd", "tt", "samp"):
            restyle()
            key = "bold" if tag in ("strong", "b") else "italic" if tag in ("em", "i") else "code"
            state[key] = max(0, state[key] + step)
        elif tag in ("script", "style", "svg", "template"):
            state["silent"] = max(0, state["silent"] + step)
        elif tag in ("ul", "ol"):
            finish()
            state["lists"] = max(0, state["lists"] + step)
        elif tag == "li":
            finish()
            if not end:
                state["level"] = max(1, state["lists"])
        elif re.fullmatch(r"h[1-6]", tag):
            finish()
            state["heading"] = 0 if end else int(tag[1])
        elif tag == "p":
            # A point's own paragraph is still the point.
            point, started = state["level"], bool(words or runs)
            finish()
            if not end and not started:
                state["level"] = point
        elif tag in ("br", "hr", "div", "pre", "blockquote", "table", "tr", "details", "summary"):
            finish()
        elif tag in ("td", "th") and end:
            state["space"] = bool(words or runs)
    finish()
    return blocks


def block_text(block):
    return "".join(run["text"] for run in block["runs"])


def _plain(text):
    return "".join(letter for letter in text.lower() if letter.isalnum())


def whats_new(blocks):
    """What is new in a release: the section under that heading. Notes without one are taken up to where they go on to
    downloading and installing."""
    for start, block in enumerate(blocks):
        if block["heading"] and _plain(block_text(block)).startswith("whatsnew"):
            taken = []
            for later in blocks[start + 1:]:
                if later["heading"] and later["heading"] <= block["heading"]:
                    break
                taken.append(later)
            return taken
    taken = []
    for block in blocks:
        if block["heading"] and any(_plain(block_text(block)).startswith(word)
                                    for word in ("download", "install", "checksum", "sha256", "upgrad")):
            break
        taken.append(block)
    return taken


SYSTEMS = {"mac": r"\b(Mac|Macs|macOS)\b", "linux": r"\bLinux\b", "windows": r"\bWindows\b"}


def other_system(text, here="linux"):
    return any(name != here and re.search(pattern, text) for name, pattern in SYSTEMS.items()) and \
        not re.search(SYSTEMS[here], text)


def here_first(blocks, here="linux"):
    """The notes cover three systems. What stands under a heading for another one only, such as "macOS" or "Windows", is
    left out. Points that are only about another one come after the rest of their list."""
    ordered, later, elsewhere, skipped = [], [], False, 0
    for block in blocks:
        if block["heading"] and (not skipped or block["heading"] <= skipped):
            skipped = block["heading"] if other_system(block_text(block), here) else 0
        if skipped:
            continue
        if block["level"] == 0:
            # A list ends: what was put off follows its other points.
            ordered += later
            later, elsewhere = [], False
        elif block["level"] == 1:
            # A point takes the points beneath it along. By the words in bold it starts with, or its first sentence.
            lead = "".join(run["text"] for run in _bold_start(block["runs"])) or block_text(block).split(". ")[0]
            elsewhere = other_system(lead, here)
        (later if elsewhere else ordered).append(block)
    return ordered + later


def _bold_start(runs):
    for run in runs:
        if not run["bold"]:
            return
        yield run


# ---- The release pages ----
class _Stay(urllib.request.HTTPRedirectHandler):
    """Redirects are followed by the feed itself, one at a time, each to an address it may ask."""

    def redirect_request(self, *args, **kwargs):
        return None


class ReleaseFeed:
    """The project's release pages, or for the checks a server on this computer that answers as GitHub does. Each method
    asks once and raises Unreachable when the answer cannot be used."""

    def __init__(self, address=None):
        self.page = (address or PROJECT).rstrip("/")
        # A fixture's own server. Such a feed never asks anything else, and the real one only HTTPS.
        self.local = address is not None
        if not self.allowed(self.page):
            raise ValueError("A test's update feed must be on this computer (http://127.0.0.1 or http://localhost).")
        self.opener = urllib.request.build_opener(_Stay)
        self.opener.addheaders = [("User-Agent", "BetterIcon")]

    @property
    def releases_page(self):
        return self.page + "/releases"

    def allowed(self, url):
        parts = urllib.parse.urlsplit(url)
        if self.local:
            return parts.scheme == "http" and parts.hostname in ("127.0.0.1", "localhost", "::1")
        return parts.scheme == "https"

    def _ask(self, url):
        """The answer to one request: (status, its Location or None, the open response or None)."""
        try:
            answer = self.opener.open(urllib.request.Request(url), timeout=30)
            return answer.status, None, answer
        except urllib.error.HTTPError as answer:
            location = answer.headers.get("Location")
            answer.close()
            if 300 <= answer.code < 400 and answer.code != 304 and location:
                return answer.code, urllib.parse.urljoin(url, location), None
            return answer.code, None, None
        except (urllib.error.URLError, OSError, ValueError, http.client.HTTPException) as exc:
            raise Unreachable(f"GitHub could not be reached: {getattr(exc, 'reason', exc)}") from exc

    def _follow(self, url):
        """The answer after at most five redirects: 200 with its open response, or 404 for a file that is not there."""
        for _ in range(6):
            status, location, answer = self._ask(url)
            if location is None:
                if status in (200, 404):
                    return status, answer
                raise Unreachable(f"GitHub answered {status}.")
            if not self.allowed(location):
                raise Unreachable("GitHub led to an address BetterIcon does not use.")
            url = location
        raise Unreachable("GitHub led from one address to another without end.")

    def _text(self, url):
        status, answer = self._follow(url)
        if status != 200:
            return status, None
        try:
            with answer:
                body = answer.read(PAGE_LIMIT + 1)
        except (OSError, http.client.HTTPException) as exc:
            raise Unreachable("The connection to GitHub broke off.") from exc
        if len(body) > PAGE_LIMIT:
            raise Unreachable("GitHub's answer is too large.")
        return status, body

    def latest(self):
        """The newest release's version, from the page its "latest" address leads to."""
        url = self.page + "/releases/latest"
        for _ in range(5):
            _, location, answer = self._ask(url)
            if answer is not None:
                answer.close()
            # Another host's redirect, such as a sign-in page of the network, says nothing about the release.
            if not location or urllib.parse.urlsplit(location).netloc != urllib.parse.urlsplit(url).netloc or not self.allowed(location):
                break
            parts = urllib.parse.urlsplit(location).path.rstrip("/").split("/")
            if len(parts) >= 2 and parts[-2] == "tag":
                # A tag that is no version, such as one for a single system, names no release.
                version = parse_version(urllib.parse.unquote(parts[-1]))
                if version:
                    return version
                break
            url = location  # The project moved or was renamed.
        raise Unreachable("GitHub did not say which release is the latest.")

    def download_address(self, version, file):
        return f"{self.page}/releases/download/v{version_text(version)}/{file}"

    def checksum(self, version, file):
        """The checksum published with a release for a file of it. None while the release has none."""
        status, body = self._text(self.download_address(version, "SHA256SUMS.txt"))
        if status != 200:
            return None
        for line in body.decode("utf-8", "replace").split("\n"):
            row = re.fullmatch(r"([0-9a-fA-F]{64})\s+\*?(\S.*)", line.strip())
            if row and row.group(2) == file:
                return row.group(1).lower()
        return None

    def notes(self, after, up_to):
        """What is new in each release after one version and up to another, newest first, as {version, blocks}."""
        notes, place = [], self.page + "/releases.atom"
        for _ in range(MOST_PAGES):
            status, body = self._text(place)
            if status != 200:
                raise Unreachable("GitHub's release notes could not be read.")
            entries = atom_entries(body)
            reached = False
            for tag, page in entries:
                version = parse_version(tag)
                if not version:
                    continue
                if version <= after:
                    reached = True
                    continue
                if version > up_to or any(note["version"] == version_text(version) for note in notes):
                    continue
                notes.append(dict(version=version_text(version), key=version,
                                  blocks=here_first(whats_new(read_notes(page)))))
            if reached or not entries:
                break
            place = self.page + "/releases.atom?" + urllib.parse.urlencode({"after": entries[-1][0]})
        notes.sort(key=lambda note: note["key"], reverse=True)
        return [dict(version=note["version"], blocks=note["blocks"]) for note in notes]

    def download(self, version, file, sha256, destination, progress, cancelled):
        """Copies a release's file to a file and checks it against the published checksum. The file is there only when it
        is the published one. progress(done, total) with total 0 while that is not known; cancelled() is asked between
        pieces."""
        part = Path(str(destination) + ".part")
        try:
            status, answer = self._follow(self.download_address(version, file))
            if status != 200:
                raise Unreachable(f"GitHub answered {status} for {file}.")
            with answer, part.open("wb") as output:
                total, done, hasher = int(answer.headers.get("Content-Length") or 0), 0, hashlib.sha256()
                if total > ARCHIVE_LIMIT:
                    raise ValueError(TOO_LARGE)
                while True:
                    if cancelled():
                        raise Cancelled()
                    try:
                        piece = answer.read(1 << 16)
                    except (OSError, http.client.HTTPException) as exc:
                        raise Unreachable("The connection to GitHub broke off.") from exc
                    if not piece:
                        break
                    done += len(piece)
                    if done > ARCHIVE_LIMIT:
                        raise ValueError(TOO_LARGE)
                    output.write(piece)
                    hasher.update(piece)
                    progress(done, total)
                output.flush()
                os.fsync(output.fileno())
            if total and done != total:
                raise Unreachable("The download ended early.")
            if hasher.hexdigest() != sha256:
                raise ValueError(MISMATCH)
            os.replace(part, destination)
        finally:
            part.unlink(missing_ok=True)


def atom_entries(feed):
    """Each entry of GitHub's release feed: its tag, from its id (tag:github.com,2008:Repository/1458994419/v1.36.2), and
    its notes as HTML. A feed with a document type is not read."""
    if b"<!DOCTYPE" in feed or b"<!ENTITY" in feed:
        raise Unreachable("GitHub's release notes could not be read.")
    atom = "{http://www.w3.org/2005/Atom}"
    try:
        root = ElementTree.fromstring(feed)
    except ElementTree.ParseError as exc:
        raise Unreachable("GitHub's release notes could not be read.") from exc
    if root.tag != atom + "feed":
        raise Unreachable("GitHub's release notes could not be read.")
    entries = []
    for entry in root.findall(atom + "entry"):
        ident = (entry.findtext(atom + "id") or "").strip()
        if ident:
            entries.append((ident.rsplit("/", 1)[-1], entry.findtext(atom + "content") or ""))
    return entries


def file_checksum(path):
    with open(path, "rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


# ---- The update in place ----
def installation():
    """The folder BetterIcon's installer keeps its versions in."""
    return Path(os.environ.get("XDG_DATA_HOME") or Path.home() / ".local/share") / "bettericon-desktop"


def replaceable(resources, launcher):
    """Whether this copy was set up by BetterIcon's installer, which an update runs again: the code runs from one of its
    versions, and its command is there to open the new one."""
    root = installation()
    try:
        return (root / "installed-by-bettericon").is_file() and Path(launcher).exists() and \
            Path(resources).resolve().is_relative_to((root / "versions").resolve())
    except OSError:
        return False


def unpack(archive, version, folder):
    """The archive's package, checked: every member under its one folder, files and folders only, and the version it
    says. Returns the package's folder."""
    top = f"BetterIcon-{version_text(version)}-Linux"
    with tarfile.open(archive, "r:gz") as tar:
        members = tar.getmembers()
        for member in members:
            name = member.name
            if not (member.isfile() or member.isdir()) or name.startswith("/") or ".." in name.split("/") or \
                    not (name == top or name.startswith(top + "/")):
                raise ValueError(f"The archive isn't BetterIcon {version_text(version)} for Linux.")
        try:
            tar.extractall(folder, members=members, filter="data")
        except TypeError:
            tar.extractall(folder, members=members)
    package = Path(folder) / top
    try:
        said = (package / "app/VERSION").read_text().strip()
    except OSError:
        said = ""
    if parse_version(said) != version or not (package / "install.sh").is_file() or not (package / "setup-desktop.py").is_file():
        raise ValueError(f"The archive isn't BetterIcon {version_text(version)} for Linux.")
    return package


def start_setup(package, log, launcher, env=None):
    """Runs the new version's installer as a person does, but without starting the tray: it asks this BetterIcon to quit,
    installs, and the command opens the new version's window. When it can't install, the command opens this one again.
    What it sends is read by the installer of whatever version comes next: see "Updates in place" in README.md."""
    return subprocess.Popen(
        ["/bin/sh", "-c", 'sh "$1" --no-start > "$2" 2>&1; exec "$3" --manage', "sh", str(package / "install.sh"), str(log), str(launcher)],
        cwd=Path.home(), env=env, start_new_session=True, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def setup_refusal(log):
    """Why the installer did not install, in its own words: its last line that starts with "BetterIcon setup: "."""
    try:
        lines = Path(log).read_text(encoding="utf-8", errors="replace").splitlines()
    except OSError:
        return None
    said = [line.split("BetterIcon setup: ", 1)[1].strip() for line in lines if "BetterIcon setup: " in line]
    return said[-1] if said and said[-1] else None


def installed(log, version):
    """Whether the installer's output says it installed that version."""
    try:
        text = Path(log).read_text(encoding="utf-8", errors="replace")
    except OSError:
        return False
    return any(line.startswith(f"Installed BetterIcon {version} ") for line in text.splitlines())


def leave_handover(state, came_from, going_to):
    """What the running version leaves for the next start while the installer replaces it: app-update.json."""
    state.mkdir(parents=True, exist_ok=True)
    (state / "app-update.json").write_text(json.dumps({"from": came_from, "to": going_to}))


def take_handover(state):
    path = state / "app-update.json"
    try:
        if path.stat().st_size > 4096:
            return None
        found = json.loads(path.read_text())
        return found if isinstance(found, dict) and isinstance(found.get("to"), str) else None
    except (OSError, ValueError):
        return None
    finally:
        path.unlink(missing_ok=True)


def clear(folder):
    shutil.rmtree(folder, ignore_errors=True)
