"use strict";
const el = (id) => document.getElementById(id);
const send = (action, data = {}) => window.webkit.messageHandlers.betterIcon.postMessage({ action, ...data });
// Each BetterIcon app icon, in menu order. The app takes its colors from the chosen one.
const styles = [
  ["clay", "Clay"], ["copper", "Copper"], ["mauve", "Mauve"], ["ochre", "Ochre"], ["sage", "Sage"],
  ["slate", "Slate"], ["stone", "Stone"], ["teal", "Teal"], ["grayscale", "Grayscale"], ["contrast", "High contrast"],
];
const appearanceOrder = ["Dark", "Light", "System"];
const selected = { apps: "", preview: "" };
let model,
  page = "launcher",
  prefix = "",
  editorFiles = {},
  working = false,
  viewGeneration = 0,
  // While the Settings page is open: the tab Back returns to. The app knows the page as Manage Icons, whose size the
  // window has.
  settingsFrom = null,
  // Asked for from the Launcher: shown once the app has changed to Manage Icons.
  settingsWanted = null;
const text = (id, value) => {
  el(id).textContent = value;
};
const activeDialog = () => document.querySelector("dialog[open]");
function make(tag, content) {
  const node = document.createElement(tag);
  if (content !== undefined) node.textContent = content;
  return node;
}
function tab(name, focus = true) {
  closePackPicker();
  // A request the app did not answer at once is forgotten: a later change of tabs is not a request for the page.
  const wanted = name === "manage" && settingsWanted && Date.now() - settingsWanted.at < 3000 ? settingsWanted.from : null;
  settingsWanted = settingsFrom = null;
  page = name;
  document.body.dataset.page = name;
  el("settings").hidden = true;
  for (const id of ["launcher", "manage"]) {
    el(id).hidden = id !== name;
    el(id + "Tab").setAttribute("aria-selected", String(id === name));
  }
  closeMenu();
  if (wanted) showSettings(wanted);
  else if (focus) (name === "launcher" ? el("apps") : el("packs")).focus();
  if (name === "launcher") placeFooter();
}
// The Settings page takes the tabs' place. It is shown over Manage Icons, so the window has that tab's size.
function showSettings(from) {
  settingsFrom = from === "manage" ? "manage" : "launcher";
  document.body.dataset.page = "settings";
  el("manage").hidden = true;
  el("settings").hidden = false;
  el("settings").querySelector(".scroll").scrollTop = 0;
  closeMenu();
  closePackPicker();
  el("settingsBack").focus();
}
// From either tab's gear. From the Launcher the app first changes to Manage Icons, and tab() then shows the page.
function openSettings() {
  if (settingsFrom || working || activeDialog()) return;
  if (page === "manage") showSettings("manage");
  else {
    settingsWanted = { from: page, at: Date.now() };
    send("tab", { name: "manage" });
  }
}
// Back, and Escape: to the tab the page was opened from.
function closeSettings() {
  if (!settingsFrom) return;
  if (settingsFrom === "launcher") send("tab", { name: "launcher" });
  else tab("manage");
}
// The Launcher's foot places itself: the shortcut wraps beside the gear, which is as large as in Manage Icons.
function placeFooter() {}
function requestTab(name) {
  if (name !== page) send("tab", { name });
}
function reset(pageName) {
  if (activeDialog()) return;
  settingsWanted = null;
  // Opening the window rebuilds the grids only when a filter or a selection has to go.
  const changed = prefix !== "" || selected.apps !== "" || selected.preview !== "";
  prefix = "";
  selected.apps = "";
  selected.preview = "";
  tab(pageName || "launcher");
  if (model && changed) grids();
  else {
    highlightHoveredApp(null);
    pressApp(null);
  }
}
function iconURL(base, size) {
  return base + "?size=" + Math.min(4096, Math.round(size * window.devicePixelRatio));
}
// The picture of a tile. A grid is built again whenever the app sends its state, as after a new icon size, and a new
// picture shows nothing until its artwork has loaded. So a tile whose artwork is the same file takes the picture it
// showed before (kept, by artwork). The artwork at the new size loads apart from the page and takes that picture's
// place once it is ready to paint.
function picture(kept, base) {
  const url = iconURL(base, model.prefs.size),
    old = (kept.get(base) || []).shift(),
    img = old && old.complete && old.naturalWidth ? old : make("img");
  img.alt = "";
  img.draggable = false;
  img.dataset.base = base;
  if (img !== old) img.src = url;
  else if (img.getAttribute("src") === url) delete img.dataset.next;
  else if (img.dataset.next !== url) {
    img.dataset.next = url;
    const next = make("img"),
      show = () => {
        // A later size, or a grid without this tile, leaves the kept picture to them.
        if (img.dataset.next === url && img.isConnected) img.replaceWith(next);
      };
    next.alt = "";
    next.draggable = false;
    next.dataset.base = base;
    next.src = url;
    // Artwork that fails to load is shown as it is, as a tile's first picture is.
    (next.decode ? next.decode() : new Promise((done, failed) => ((next.onload = done), (next.onerror = failed)))).then(show, show);
  }
  return img;
}
// The pictures a grid shows now, by artwork, in the order of their tiles. Two tiles can show the same artwork.
function pictures(area) {
  const kept = new Map();
  for (const img of area.querySelectorAll("img")) {
    if (!img.dataset.base) continue;
    if (!kept.has(img.dataset.base)) kept.set(img.dataset.base, []);
    kept.get(img.dataset.base).push(img);
  }
  return kept;
}
function packActions(group = "apps") {
  const files = group === "files",
    p = files ? model.filePack : model.pack;
  const items = [
    ["Customize…", () => send("editor", { mode: "customize", group }), !p.default],
    ["Edit pack…", () => send("editor", { mode: "edit", group }), p.personal],
    ["Export ZIP…", () => send("export", { group }), p.personal],
    [files ? "Remove file pack" : "Remove app pack", () => send("remove", { group }), !p.default],
  ];
  if (!files) items.push(["Restore built-in packs", () => send("unhide"), true]);
  return items;
}
function closeMenu() {
  el("menu").hidden = true;
}
// What each menu item does, shown when the pointer rests on it.
const menuTips = {
  "Customize…": "Make your own copy of this pack, then change any of its icons.",
  "Edit pack…": "Change the name, author or artwork of this pack you made.",
  "Export ZIP…": "Save this pack you made as a ZIP file to share or keep.",
  "Remove app pack": "Remove this pack. For a downloaded pack you choose: clear only its local copy, or also take it off the list.",
  "Remove file pack": "Remove this pack. For a downloaded pack you choose: clear only its local copy, or also take it off the list.",
  "Restore built-in packs": "Bring back the published packs you removed.",
  "Choose icon…": "Pick an image of your own for this app.",
  "Restore ArtCraft default": "Put this app's original icon back. You see the change before it happens.",
  "From ZIP…": "Add a pack from a ZIP file.",
  "From folder…": "Add a pack from a folder of artwork.",
  "Match app theme": "Use the dark or light BetterIcon icon to match the window's appearance.",
};
function menu(items, x, y, above = false, right = false) {
  if (working) return;
  const node = el("menu");
  node.replaceChildren();
  node.hidden = false;
  for (const [label, action, enabled = true, icon, checked] of items) {
    const b = make("button");
    b.type = "button";
    b.setAttribute("role", "menuitem");
    if (icon) {
      const img = make("img");
      img.src = icon;
      img.alt = "";
      b.append(img);
    }
    b.append(document.createTextNode(label));
    b.title = menuTips[label] || (icon ? "Use this as BetterIcon's own icon." : "");
    b.disabled = !enabled;
    if (checked) b.className = "chosen";
    b.onclick = () => {
      closeMenu();
      action();
    };
    node.append(b);
  }
  node.style.maxHeight = (above ? Math.max(95, y - 12) : innerHeight - 24) + "px";
  const w = node.offsetWidth,
    h = node.offsetHeight;
  node.style.left = Math.max(9, Math.min(right ? x - w : x, innerWidth - w - 9)) + "px";
  node.style.top = Math.max(8, Math.min(above ? y - h : y, innerHeight - h - 9)) + "px";
  (node.querySelector("button.chosen") || node.querySelector("button:enabled"))?.focus({
    preventScroll: true,
  });
}
function atButton(id, items, above = false) {
  const r = el(id).getBoundingClientRect();
  menu(items, above ? r.right : r.left, above ? r.top - 3 : r.bottom + 2, above, above);
}
function colorMenu() {
  const p = model.prefs,
    resolved = model.dark ? "dark" : "light";
  const items = [
    [
      "Match app theme",
      () => send("brand", { color: p.color, variant: "auto" }),
      true,
      model.brands[p.color + "_" + resolved],
      p.variant === "auto",
    ],
  ];
  for (const [color, name] of styles)
    for (const variant of ["dark", "light"]) {
      items.push([
        name + (variant === "dark" ? " Dark" : " Light"),
        () => send("brand", { color, variant }),
        true,
        model.brands[color + "_" + variant],
        p.color === color && p.variant === variant,
      ]);
    }
  atButton("brand", items, true);
}
// A developer build has no icon of its own to choose or restore: its tile follows its app's, and can only be hidden.
// Hiding is the Launcher's: a pack's preview shows artwork, not the apps to launch.
function tileMenu(item, x, y, launcher) {
  const items = item.dev
    ? []
    : [
        ["Choose icon…", () => send("chooseIcon", { craft: item.craft })],
        ["Restore ArtCraft default", () => send("review", { restore: true, only: item.craft })],
      ];
  if (launcher) items.push(["Hide from Launcher", () => send("hideApp", { key: item.key })]);
  if (items.length) menu(items, x, y);
}
let hoveredApp = null;
function highlightHoveredApp(tile) {
  if (hoveredApp === tile) return;
  hoveredApp?.classList.remove("hovered");
  hoveredApp = tile;
  tile?.classList.add("hovered");
  el("apps").classList.toggle("pointer", Boolean(tile));
}
// A subtle sign that a click landed: the artwork is drawn smaller and darker while the button is held.
let pressedApp = null;
function pressApp(tile) {
  if (pressedApp === tile) return;
  pressedApp?.classList.remove("pressed");
  pressedApp = tile;
  tile?.classList.add("pressed");
}
// Arranging: an app dragged with the main button goes where the bar shows when it is let go. The tiles change places
// with the pictures they have, and the app is told the new order. Off while a typed filter narrows the apps: the
// order is of all of them.
let pressedAt = null,
  draggedApp = null,
  dropBefore = null,
  dragEnded = 0;
const dropMark = make("div");
dropMark.id = "dropMark";
dropMark.hidden = true;
document.body.append(dropMark);
// The tile a point is in front of: the first whose middle is right of it on its row, or the first of a later row.
// Null for the end.
function dropPlace(x, y) {
  for (const tile of el("apps").children) {
    const box = tile.getBoundingClientRect();
    if (y < box.top || (y < box.bottom && x < box.left + box.width / 2)) return tile;
  }
  return null;
}
function showDropMark(before) {
  const tile = before || el("apps").lastElementChild,
    box = tile.getBoundingClientRect(),
    icon = tile.querySelector("img").getBoundingClientRect();
  dropMark.style.left = Math.max(0, before ? box.left - 2 : box.right - 1) + "px";
  dropMark.style.top = icon.top + "px";
  dropMark.style.height = icon.height + "px";
  dropMark.hidden = false;
}
function stopDrag() {
  pressedAt = null;
  if (!draggedApp) return null;
  const tile = draggedApp;
  draggedApp = dropBefore = null;
  dropMark.hidden = true;
  dragEnded = Date.now();
  return tile;
}
el("apps").onpointerdown = e => {
  const tile = working || e.button !== 0 || e.ctrlKey ? null : e.target.closest(".tile");
  pressApp(tile);
  pressedAt = tile ? { tile, x: e.clientX, y: e.clientY } : null;
};
el("apps").onpointermove = e => {
  if (!draggedApp && pressedAt && !working && prefix === "" && el("apps").children.length > 1 && Math.hypot(e.clientX - pressedAt.x, e.clientY - pressedAt.y) > 6) {
    draggedApp = pressedAt.tile;
    highlightHoveredApp(null);
    pressApp(draggedApp);
    // Later moves come here also from outside the grid. A made-up pointer, as a check sends, cannot be held.
    try {
      el("apps").setPointerCapture(e.pointerId);
    } catch {}
  }
  if (draggedApp) {
    dropBefore = dropPlace(e.clientX, e.clientY);
    showDropMark(dropBefore);
    return;
  }
  const tile = working ? null : e.target.closest(".tile");
  if (pressedApp && tile !== pressedApp) pressApp(null);
  highlightHoveredApp(tile);
};
el("apps").onpointerleave = () => {
  if (draggedApp) return;
  pressApp(null);
  highlightHoveredApp(null);
};
window.addEventListener("pointerup", () => {
  const before = dropBefore,
    tile = stopDrag();
  if (!tile || working || before === tile || tile.nextElementSibling === before) return;
  el("apps").insertBefore(tile, before);
  send("orderApps", { keys: [...el("apps").children].map((other) => other.dataset.name) });
});
for (const released of ["pointerup", "pointercancel", "blur"])
  window.addEventListener(released, () => {
    stopDrag();
    pressApp(null);
  });
function grid(id, items) {
  const area = el(id),
    previous = area.scrollTop,
    kept = pictures(area);
  if (id === "apps") {
    highlightHoveredApp(null);
    pressApp(null);
  }
  const nodes = items.map((item) => {
    const b = make("button");
    b.className = "tile";
    b.type = "button";
    b.tabIndex = -1;
    b.dataset.key = item.id;
    b.dataset.craft = item.craft;
    // What the app is hidden and ordered by.
    if (item.key) b.dataset.name = item.key;
    b.title = (item.hint || item.name) + "\n" + (item.dev
      ? "Click to open. A developer build shows the applied pack's icon for its app. Right-click to hide it, or drag it to another place."
      : id === "apps"
        ? "Click to open. Right-click to choose its icon, restore its default or hide it. Drag it to another place."
        : "Right-click to choose this app's icon or restore its default.");
    b.setAttribute("role", "option");
    b.setAttribute("aria-label", item.name);
    b.setAttribute("aria-selected", String(item.id === selected[id]));
    const img = picture(kept, item.image);
    b.append(img, make("span", item.name));
    // A developer build carries a small pill over the lower right corner of its icon (body.noDevTag hides it).
    if (item.dev) {
      const pill = make("i", "dev");
      pill.className = "devTag";
      pill.setAttribute("aria-hidden", "true");
      b.classList.add("dev");
      b.append(pill);
    }
    const select = () => {
      if (working) return;
      selected[id] = item.id;
      for (const sibling of area.children) sibling.setAttribute("aria-selected", String(sibling === b));
      area.focus({ preventScroll: true });
    };
    b.onclick = id === "apps" ? e => {
      // Letting go of a dragged app is not a click on the app under the pointer.
      if (working || e.button !== 0 || e.ctrlKey || Date.now() - dragEnded < 300) return;
      select();
      if (e.detail <= 1) send("launch", { id: item.id });
    } : select;
    b.oncontextmenu = (e) => {
      e.preventDefault();
      select();
      tileMenu(item, e.clientX, e.clientY, id === "apps");
    };
    return b;
  });
  area.replaceChildren(...nodes);
  area.scrollTop = previous;
}
function filtered() {
  return model.apps.filter((app) => app.name.toLowerCase().startsWith(prefix.toLowerCase()));
}
// The file type pack's artwork, beside the app pack's. It is a preview only.
function fileTiles() {
  const area = el("filePreview"),
    kept = pictures(area);
  const tiles = (model.filePreview || []).map((file) => {
    const tile = make("div");
    tile.className = "tile";
    tile.setAttribute("role", "listitem");
    tile.title = file.hint || file.name;
    const img = picture(kept, file.image);
    tile.append(img, make("span", file.name));
    return tile;
  });
  area.replaceChildren(...tiles);
  area.hidden = !tiles.length;
}
// The colors of the chosen BetterIcon app icon.
function applyTheme(theme) {
  const css = document.documentElement.style;
  for (const [name, value] of Object.entries(theme || {}))
    css.setProperty("--" + name.replace(/[A-Z]/g, (letter) => "-" + letter.toLowerCase()), value);
}
function grids() {
  const visible = filtered();
  grid("apps", visible);
  grid("preview", model.preview);
  el("empty").hidden = visible.length !== 0;
  text(
    "empty",
    prefix
      ? "No apps match ‘" + prefix + "’. Backspace edits the filter. Escape clears it."
      : model.emptyMessage || "No ArtCraft apps found. Open Settings to look again or to add another apps folder.",
  );
}
function size(value) {
  const number = Math.max(24, Math.min(model.maxSize, Math.round(Number(value) || model.prefs.size)));
  model.prefs.size = number;
  el("slider").value = number;
  el("exact").value = number;
  const css = document.documentElement.style,
    show = model.prefs.names;
  el("slider").style.setProperty("--fraction", (100 * (number - 24)) / Math.max(1, model.maxSize - 24) + "%");
  css.setProperty("--size", number + "px");
  // The developer build pill: about a quarter of a 48-pixel icon's height. It grows with the square root of the icon's
  // size, so it stays small on a large icon and readable on a small one, as on Windows.
  const pill = Math.max(11, Math.round(1.9 * Math.sqrt(number)));
  css.setProperty("--dev-height", pill + "px");
  css.setProperty("--dev-ring", Math.max(1, Math.round(pill * 0.09)) + "px");
  css.setProperty("--cell", (show ? Math.max(112, number + 24) : number + 24) + "px");
  css.setProperty("--row", number + 16 + (show ? 34 : 0) + "px");
}
const glyphs = {
  Dark: '<path d="M19 22A10 10 0 0 1 16 2a10.3 10.3 0 1 0 3 20Z"/>',
  Light:
    '<circle cx="12" cy="12" r="4"/><path d="M12 1v4m0 14v4M1 12h4m14 0h4M4 4l3 3m10 10 3 3M4 20l3-3M17 7l3-3"/>',
  System: '<rect x="2" y="4" width="20" height="14" rx="2"/><path d="M8 22h8m-4-4v4"/>',
};
function update(next) {
  const gen = ++viewGeneration;
  model = next;
  const p = model.prefs,
    pack = model.pack,
    files = model.filePack,
    kind = (chosen) => (chosen.personal ? "Personal pack" : "Built-in pack");
  document.documentElement.dataset.dark = String(model.dark);
  applyTheme(model.theme);
  document.body.classList.toggle("iconOnly", !p.names);
  // The pill on developer builds is on until it is turned off in the app's menu.
  document.body.classList.toggle("noDevTag", p.devTag === false);
  setPackButtons(model);
  packUpdateCount(model.packUpdateCount);
  fileTiles();
  // With the original file icons chosen, the one action is to put them back.
  text("applyFiles", files.default ? "Restore original file icons…" : "Apply file icons…");
  el("applyFiles").classList.toggle("primary", !files.default);
  // On the Mac and Linux a pack can also draw file types outside BetterIcon's list. Its count line then comes as fileSummary.
  el("applyFiles").disabled = !files.default && !model.fileCount && !model.fileSummary;
  el("restoreFiles").hidden = files.default;
  el("removeFiles").disabled = files.default;
  // On the Mac a pack's file icons can cover whole folders, which BetterIcon then keeps up to date.
  const folders = model.fileFolders || [];
  text(
    "fileDetail",
    (files.default
      ? "Original file icons from your installed apps."
      : (model.fileSummary || model.fileCount + (model.fileCount === 1 ? " file type" : " file types")) + " / " + kind(files)) +
      (folders.length ? " · " + folders.length + (folders.length === 1 ? " folder" : " folders") + " kept up to date" : ""),
  );
  el("fileDetail").title = folders.join("\n");
  el("apply").disabled = !pack.default && !model.preview.length;
  text(
    "detail",
    pack.default ? "Original icons for your installed apps." : model.preview.length + " icons / " + kind(pack),
  );
  el("remove").disabled = pack.default;
  el("restore").hidden = pack.default;
  el("names").checked = p.names;
  el("slider").max = model.maxSize;
  size(p.size);
  text("apply", pack.default ? "Restore ArtCraft defaults…" : "Apply icons…");
  el("apply").title = pack.default
    ? "Put every app's original icon back. You see the list before anything changes."
    : "Give your apps the chosen pack's icons. You see the list before anything changes.";
  text("version", "Better Icon for ArtCraft version " + model.version);
  el("version").href = model.projectURL;
  showShortcut(model.shortcut);
  const variant = p.variant === "auto" ? (model.dark ? "dark" : "light") : p.variant;
  el("brand").firstElementChild.src = model.brands[p.color + "_" + variant];
  el("brand").title = "Choose BetterIcon's own icon and colors.";
  el("appearance").innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true">' + glyphs[p.theme] + "</svg>";
  const nextTheme = appearanceOrder[(appearanceOrder.indexOf(p.theme) + 1) % 3];
  el("appearance").title = p.theme + " appearance. Click to switch to " + nextTheme + ".";
  text("settingsVersion", el("version").textContent);
  el("settingsVersion").href = model.projectURL;
  loginItem(model.loginItem);
  settings(model.settings || {});
  offer(model.downloadOffer, model.downloads);
  grids();
  if (gen === viewGeneration && model.status) text("status", model.status);
}
// Mac only: whether macOS opens BetterIcon at login. The box shows what macOS says. While macOS waits for the user to
// allow it, a note under the tabs says where, in both tabs.
// What the Settings page shows of the app's state: how many apps and packs it knows, and the rows that apply. The two
// developer build switches are there while a developer build is installed, and the row for another apps folder where
// the app offers one.
const counted = (n, one, many) => (n === 1 ? "1 " + one : n + " " + many);
function settings(s) {
  const builds = s.devBuilds,
    hidden = s.hidden || [];
  el("devBuildsRow").hidden = el("devTagRow").hidden = !builds;
  text(
    "hiddenHint",
    hidden.length
      ? counted(hidden.length, "app is hidden from the Launcher.", "apps are hidden from the Launcher.")
      : "No app is hidden. Right-click an app in the Launcher to hide it.",
  );
  el("showAllApps").disabled = !hidden.length;
  el("hiddenApps").hidden = !hidden.length;
  el("hiddenApps").replaceChildren(
    ...hidden.map((app) => {
      const row = make("div"),
        show = make("button", "Show");
      row.className = "hidden-app";
      row.setAttribute("role", "listitem");
      show.type = "button";
      show.title = "Put " + app.name + " back in the Launcher.";
      show.setAttribute("aria-label", "Show " + app.name);
      show.onclick = () => send("showApp", { key: app.key });
      row.append(make("span", app.name), show);
      return row;
    }),
  );
  text("orderHint", s.ordered ? "The Launcher shows the apps in the order you gave them." : "Drag an app in the Launcher to put the apps in your own order.");
  el("resetOrder").disabled = !s.ordered;
  if (builds) {
    el("devBuilds").checked = builds.shown;
    el("devTag").checked = builds.tag;
    el("devTag").disabled = !builds.shown;
  }
  text("appsHint", counted(s.apps || 0, "app found.", "apps found.") + " Refresh after you install or remove an ArtCraft app.");
  el("folderRow").hidden = !s.folder;
  if (s.folder) {
    text("folderName", s.folder.name);
    text("folderHint", s.folder.hint);
    el("folderRow").title = s.folder.hint;
    el("addFolder").setAttribute("aria-label", s.folder.name);
  }
  packsHint();
}
// How many packs the lists hold, and how many new or updated ones the last check found.
function packsHint() {
  const waiting = model.packUpdateCount || 0;
  text(
    "packsHint",
    counted((model.settings || {}).packs || 0, "pack in the list.", "packs in the list.") +
      (waiting
        ? " " + counted(waiting, "new or updated pack is waiting.", "new or updated packs are waiting.")
        : " Check for new packs and for updates to the ones you have."),
  );
}
function loginItem(login) {
  el("loginRow").hidden = !login;
  el("loginNotice").hidden = !login || !login.waiting;
  document.body.classList.toggle("hasLoginNote", Boolean(login && login.waiting));
  if (!login) return;
  const pane = login.pane || "System Settings > General > Login Items";
  el("openAtLogin").checked = login.on;
  text("loginHint", login.waiting ? "Waiting for you to allow BetterIcon in " + pane + "." : "Start BetterIcon in the menu bar when you log in.");
  el("loginRow").title = el("loginHint").textContent;
  text("loginNoticeText", "BetterIcon opens at login once you allow it in " + pane + ".");
  el("loginNoticeText").title = el("loginNoticeText").textContent;
}
function megabytes(group) {
  const mb = group.bytes / 1e6,
    size = (mb < 10 ? mb.toFixed(1) : String(Math.round(mb))) + " MB";
  return group.known ? size : group.bytes ? "at least " + size : "size unknown";
}
// Mac only: a new installation offers once to download every app icon pack and every file type icon pack.
const offerGroups = [
  ["apps", "offerApps", "All app icon packs"],
  ["files", "offerFiles", "All file type icon packs"],
];
function offer(next, downloads) {
  const shown = Boolean(next || downloads);
  el("offer").hidden = !shown;
  document.body.classList.toggle("hasOffer", shown);
  // While the chosen packs download, and afterwards until it is closed, the offer shows how the downloads go.
  el("offerAsk").hidden = Boolean(downloads) || !next;
  el("offerProgress").hidden = !downloads;
  if (downloads) {
    text("offerProgressText", downloads.line);
    el("offerProgressText").title = downloads.line;
    el("offerBar").hidden = downloads.done;
    el("offerClose").hidden = !downloads.done;
  }
  if (!next || downloads) return;
  for (const [key, box, noun] of offerGroups) {
    const group = next[key];
    el(box + "Row").hidden = !group.count;
    if (!group.count) el(box).checked = false;
    text(box + "Text", noun + " · " + group.count + (group.count === 1 ? " pack · " : " packs · ") + megabytes(group));
  }
  offerButton();
}
function offerChoice() {
  const [apps, files] = offerGroups.map(([key, box]) => el(box).checked && !el(box + "Row").hidden);
  return { apps, files };
}
function offerButton() {
  const { apps, files } = offerChoice(),
    next = model.downloadOffer,
    group = apps && files ? next.both : apps ? next.apps : files ? next.files : null;
  el("offerDownload").disabled = !group;
  text("offerDownload", group ? "Download " + megabytes(group) : "Download");
}
function packUpdateCount(count) {
  const button = el("refreshPacks"), hasUpdates = count > 0;
  if (model) model.packUpdateCount = count;
  button.classList.toggle("has-pack-updates", hasUpdates);
  if (hasUpdates) {
    text("packUpdateDescription", `${count} new or updated icon pack${count === 1 ? "" : "s"} available.`);
    button.setAttribute("aria-describedby", "packUpdateDescription");
  } else {
    button.removeAttribute("aria-describedby");
    text("packUpdateDescription", "");
  }
  if (model) packsHint();
}
// The bar appears only once an operation has lasted 150 ms, so a quick pack change finishes without it. It goes in the
// same frame as the update that usually follows.
let busyTimer = 0;
function busy(message) {
  working = Boolean(message);
  el("refreshPacks").disabled = working;
  clearTimeout(busyTimer);
  if (working) {
    el("busy").firstElementChild.textContent = message;
    if (el("busy").hidden) busyTimer = setTimeout(() => { if (working) el("busy").hidden = false; }, 150);
  } else requestAnimationFrame(() => { if (!working) el("busy").hidden = true; });
  for (const section of [el("launcher"), el("manage"), el("settings"), document.querySelector("nav"), el("offer"), el("loginNotice")])
    section.inert = working;
  for (const dialog of document.querySelectorAll("dialog[open]")) dialog.inert = working;
  if (!working) for (const dialog of document.querySelectorAll("dialog")) dialog.inert = false;
  if (working) { closeMenu(); closePackPicker(); }
}
function editor(info) {
  editorFiles = { ...info.files };
  text("editorTitle", info.edit ? "Edit icon pack" : "Create icon pack");
  el("packName").value = info.name;
  el("author").value = info.author;
  text("editorError", "");
  const rows = info.apps.map((craft) => {
    const row = make("div");
    row.className = "assignment";
    const file = make("span", editorFiles[craft] || "Unassigned");
    file.id = "file-" + craft;
    const choose = make("button", "Choose…");
    choose.type = "button";
    choose.title = "Pick an image for this. PNG, WebP, SVG and ICO work.";
    choose.onclick = () => send("pickAssignment", { craft });
    const clear = make("button", "Clear");
    clear.type = "button";
    clear.title = "Leave this out of the pack, so it keeps its original icon.";
    clear.onclick = () => {
      send("clearAssignment", { craft });
      assignment(craft, "");
    };
    const label = make("span", info.labels?.[craft] || craft);
    label.title = info.hints?.[craft] || label.textContent;
    row.append(label, file, choose, clear);
    return row;
  });
  el("assignments").replaceChildren(...rows);
  el("editor").showModal();
  el("packName").focus();
  el("packName").select();
}
function assignment(craft, name) {
  text("file-" + craft, name || "Unassigned");
}
// The shortcut as the Launcher's foot writes it out, and what the Settings page says of it.
function showShortcut(shortcut) {
  text("launcherShortcut", "Launcher shortcut · " + shortcut);
  text(
    "shortcutHint",
    shortcut === "Disabled"
      ? "The shortcut is turned off."
      : shortcut.endsWith(" (unavailable)")
        ? shortcut.slice(0, -14) + " is not available right now. Change it to see why, or to choose another combination."
        : shortcut + " opens the Launcher.",
  );
  placeFooter();
}
function hotkey(info) {
  const k = model.prefs.hotkey;
  el("keyEnabled").checked = k.enabled;
  el("modifiers").replaceChildren(
    ...["Control", "Option", "Shift", "Command"].map((label) => {
      const l = make("label");
      l.className = "check";
      const i = make("input");
      i.type = "checkbox";
      i.id = "mod-" + label;
      i.checked = k[label.toLowerCase()];
      l.title = "Hold this key down with the key below.";
      l.append(i, document.createTextNode(info.labels?.[label] || label));
      return l;
    }),
  );
  el("key").replaceChildren(...info.keys.map((k) => new Option(k, k)));
  el("key").value = k.key;
  text("keyError", "");
  text("keyStatus", info.status);
  el("hotkey").showModal();
}
function doneDialog(id) {
  if (el(id).open) el(id).close();
}
for (const id of ["editor", "hotkey"]) el(id).addEventListener("close", () => send("dialogClosed", { id }));
// Match AppKit's whole-point divider using the tab bar's measured width.
new ResizeObserver(([bar]) => {
  el("launcherTab").style.flexBasis = Math.floor(bar.contentRect.width / 2) + "px";
}).observe(el("launcherTab").parentElement);
el("launcherTab").onclick = () => requestTab("launcher");
el("manageTab").onclick = () => requestTab("manage");
el("launcherShortcut").onclick = el("shortcutChange").onclick = () => send("changeHotkey");
el("launcherSettings").onclick = el("manageSettings").onclick = openSettings;
el("settingsBack").onclick = closeSettings;
el("refreshApps").onclick = () => send("refreshApps");
el("addFolder").onclick = () => send("addFolder");
el("settingsRefreshPacks").onclick = () => send("refreshPacks");
el("restoreBuiltIn").onclick = () => send("unhide");
el("devBuilds").onchange = () => send("devBuilds", { value: el("devBuilds").checked });
el("showAllApps").onclick = () => send("showApp", {});
el("resetOrder").onclick = () => send("resetOrder");
el("devTag").onchange = () => send("devTag", { value: el("devTag").checked });
// The page repeats the status line of Manage Icons, which it covers.
new MutationObserver(() => text("settingsStatus", el("status").textContent)).observe(el("status"), { childList: true, characterData: true, subtree: true });
text("settingsStatus", el("status").textContent);
new ResizeObserver(placeFooter).observe(el("launcherShortcut").parentElement);
el("packs").onclick = () => openPackPicker("apps");
el("refreshPacks").onclick = () => send("refreshPacks");
el("filePacks").onclick = () => openPackPicker("files");
el("packs").onchange = () => send("select", { id: el("packs").value, group: "apps" });
el("applyFiles").onclick = () => send("reviewFiles", { restore: model.filePack.default });
el("restoreFiles").onclick = () => send("reviewFiles", { restore: true });
el("packs").oncontextmenu = (e) => {
  e.preventDefault();
  menu(packActions(), e.clientX, e.clientY);
};
el("filePacks").oncontextmenu = e => { e.preventDefault(); menu(packActions("files"), e.clientX, e.clientY); };
el("new").onclick = () => send("editor", { mode: "new" });
el("remove").onclick = () => send("remove", { group: "apps" });
el("removeFiles").onclick = () => send("remove", { group: "files" });
el("import").onclick = () =>
  atButton("import", [
    ["From ZIP…", () => send("import", { zip: true })],
    ["From folder…", () => send("import", { zip: false })],
  ]);
el("apply").onclick = () => send("review", { restore: model.pack.default });
el("restore").onclick = () => send("review", { restore: true });
el("names").onchange = () => send("names", { value: el("names").checked });
el("openAtLogin").onchange = () => send("openAtLogin", { value: el("openAtLogin").checked });
el("offerApps").onchange = el("offerFiles").onchange = () => offerButton();
el("offerDownload").onclick = () => send("downloadPacks", offerChoice());
el("offerLater").onclick = el("offerSlimLater").onclick = () => send("skipPacks");
el("offerChoose").onclick = () => requestTab("manage");
el("offerClose").onclick = () => send("closeDownloads");
el("loginSettings").onclick = el("loginSettingsSlim").onclick = () => send("openLoginSettings");
el("slider").oninput = () => {
  size(el("slider").value);
};
el("slider").onchange = () => send("size", { value: +el("slider").value });
el("exact").onfocus = () => el("exact").select();
el("exact").onblur = () => {
  if (model && el("exact").value !== String(model.prefs.size))
    send("size", {
      value: /^\d+$/.test(el("exact").value)
        ? Math.max(24, Math.min(model.maxSize, +el("exact").value))
        : model.prefs.size,
    });
};
el("exact").onkeydown = (e) => {
  if (e.key === "Enter") el("exact").blur();
  if (e.key === "Escape") {
    el("exact").value = model.prefs.size;
    el("exact").blur();
    e.stopPropagation();
  }
};
el("reset").onclick = () => send("size", { value: 48 });
el("appearance").onclick = () => send("appearance");
el("brand").onclick = colorMenu;
el("savePack").onclick = () => send("savePack", { name: el("packName").value, author: el("author").value });
el("saveKey").onclick = () => {
  const k = { enabled: el("keyEnabled").checked, key: el("key").value };
  for (const label of ["Control", "Option", "Shift", "Command"])
    k[label.toLowerCase()] = el("mod-" + label).checked;
  send("saveKey", k);
};
document.addEventListener("pointerdown", (e) => {
  if (!el("menu").hidden && !el("menu").contains(e.target)) closeMenu();
});
document.addEventListener("contextmenu", (e) => e.preventDefault());
document.addEventListener("keydown", (e) => {
  if (activeDialog() || working || !model || !el("packOptions").hidden) return;
  if (!el("menu").hidden) {
    if (e.key === "Escape") {
      closeMenu();
      e.preventDefault();
    }
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      const choices = [...el("menu").querySelectorAll("button:enabled")];
      const i = choices.indexOf(document.activeElement);
      choices[(i + (e.key === "ArrowDown" ? 1 : -1) + choices.length) % choices.length]?.focus();
      e.preventDefault();
    }
    return;
  }
  // On the Settings page Escape goes back, and every other key is the page's own.
  if (settingsFrom) {
    if (e.key === "Escape") {
      closeSettings();
      e.preventDefault();
    }
    return;
  }
  if (["INPUT", "SELECT"].includes(e.target.tagName) && e.key !== "Escape") return;
  if ((e.target === el("launcherShortcut") || e.target.classList?.contains("gear") || e.target.getAttribute?.("role") === "tab") &&
      (e.key === "Enter" || e.key === " ")) return;
  if (page === "manage" && e.key === "Escape") {
    requestTab("launcher");
    e.preventDefault();
    return;
  }
  const id = page === "launcher" ? "apps" : "preview";
  if (id === "apps") highlightHoveredApp(null);
  if (page === "manage" && !el("preview").contains(document.activeElement)) return;
  const items = id === "apps" ? filtered() : model.preview;
  let i = items.findIndex((item) => item.id === selected[id]);
  if (e.key === "F10" && e.shiftKey && i >= 0) {
    const r = el(id).children[i].getBoundingClientRect();
    if (!items[i].dev) tileMenu(items[i], r.left, r.top);
  } else if (e.key.startsWith("Arrow") && items.length) {
    const cols = Math.max(
      1,
      Math.floor(
        el(id).clientWidth /
          parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--cell")),
      ),
    );
    i =
      i < 0
        ? 0
        : Math.max(
            0,
            Math.min(
              items.length - 1,
              i + ({ ArrowLeft: -1, ArrowRight: 1, ArrowUp: -cols, ArrowDown: cols }[e.key] || 0),
            ),
          );
    selected[id] = items[i].id;
    // The tiles stay; only their selection changes. A grid that no longer matches the list is built again.
    const tiles = el(id).children;
    if (tiles.length === items.length && items.every((item, n) => tiles[n].dataset.key === item.id))
      for (const tile of tiles) tile.setAttribute("aria-selected", String(tile.dataset.key === selected[id]));
    else grid(id, items);
    el(id).children[i].scrollIntoView({ block: "nearest", inline: "nearest" });
  } else if (page !== "launcher") return;
  else if (e.key === "Enter" && i >= 0) send("launch", { id: items[i].id });
  else if (e.key === "Escape" && !prefix) send("hide");
  else if (
    e.key === "Escape" ||
    e.key === "Backspace" ||
    (e.key.length === 1 && !e.metaKey && !e.ctrlKey && !e.altKey)
  ) {
    if (e.key === "Escape" || (e.key === "Backspace" && (e.ctrlKey || e.metaKey))) prefix = "";
    else if (e.key === "Backspace") prefix = Array.from(prefix).slice(0, -1).join("");
    else prefix += e.key;
    selected.apps = prefix ? filtered()[0]?.id || "" : "";
    grids();
    el("apps").scrollTop = 0;
  } else return;
  e.preventDefault();
});
let zoomAt = 0,
  zoomTimer = 0;
// Control or Command with the wheel changes the icon size over the Launcher and anywhere in Manage Icons. A pack list
// and a menu are outside both pages and keep the wheel while they are open.
function zoom(e) {
  if (!(e.ctrlKey || e.metaKey) || working || !el("menu").hidden || !el("packOptions").hidden) return;
  e.preventDefault();
  if (Date.now() - zoomAt < 65 || !e.deltaY) return;
  zoomAt = Date.now();
  // As while the slider is dragged, the grid follows at once. The size is saved, and the artwork drawn at it, once
  // the wheel has stopped.
  size(Math.min(model.maxSize, Math.max(24, model.prefs.size + (e.deltaY < 0 ? 8 : -8))));
  clearTimeout(zoomTimer);
  zoomTimer = setTimeout(() => send("size", { value: model.prefs.size }), 250);
}
for (const id of ["launcher", "manage"]) el(id).addEventListener("wheel", zoom, { passive: false });
window.betterIcon = {
  update,
  // From the app's menu: the page over Manage Icons, which the app has just shown. Back goes to the tab named.
  settings: (from) => {
    if (settingsFrom || working || activeDialog()) return;
    if (page !== "manage") tab("manage", false);
    showSettings(from);
  },
  packUpdateCount,
  packPreview,
  reset,
  tab,
  busy,
  editor,
  assignment,
  hotkey,
  keyStatus: (message, shortcut) => {
    text("keyStatus", message);
    showShortcut(shortcut);
  },
  doneDialog,
  showError: (id, message) => text(id, message),
};
tab("launcher", false);
send("ready");
