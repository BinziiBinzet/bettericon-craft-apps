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
  settingsWanted = null,
  // The eye beside the Launcher's gear is open: the hidden apps are among the others, faintly. It changes only what the
  // Launcher shows, and is closed each time the window opens.
  revealHidden = false;
// Only what changes is written. A button whose content is made anew between a press and its release gets no click, and the
// page is drawn again whenever a pack arrives.
const text = (id, value) => {
  if (el(id).textContent !== value) el(id).textContent = value;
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
  else if (focus) focusPage();
  if (name === "launcher") placeFooter();
}
function focusPage() {
  (settingsFrom ? el("settingsBack") : page === "launcher" ? el("apps") : el("packs")).focus();
}
const onPage = (node) => Boolean(node?.isConnected && !node.disabled && node.getClientRects().length);
// When nothing has the focus any more, or something that is hidden or disabled: the first of these that can take it does,
// and otherwise the open dialog or the page.
function keepFocus(...wanted) {
  const now = document.activeElement,
    dialog = activeDialog();
  if (now && now !== document.body && onPage(now)) return;
  const next = wanted.find((node) => onPage(node) && (!dialog || dialog.contains(node)));
  if (next) next.focus({ preventScroll: true });
  else if (dialog) dialog.querySelector("input, button")?.focus({ preventScroll: true });
  else focusPage();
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
  // Opening the window rebuilds the grids only when a filter, a selection or the hidden apps have to go.
  const changed = prefix !== "" || selected.apps !== "" || selected.preview !== "" || revealHidden;
  prefix = "";
  revealHidden = false;
  selected.apps = "";
  selected.preview = "";
  tab(pageName || "launcher");
  if (model && changed) grids();
  else {
    highlightHoveredApp(null);
    pressApp(null);
    if (model) showEye();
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
// What had the focus before a menu opened. Keys go on there once it is closed.
let menuFrom = null;
function closeMenu() {
  const held = el("menu").contains(document.activeElement);
  el("menu").hidden = true;
  if (held && menuFrom?.isConnected) menuFrom.focus({ preventScroll: true });
  menuFrom = null;
}
// What each menu item does, shown when the pointer rests on it.
const menuTips = {
  "Customize…": "Make your own copy of this pack, then change any of its icons.",
  "Edit pack…": "Change the name, author or artwork of this pack you made.",
  "Export ZIP…": "Save this pack you made as a ZIP file to share or keep.",
  "Remove app pack": "Remove this pack. For a downloaded pack you choose: clear only its local copy, or also take it off the list.",
  "Remove file pack": "Remove this pack. For a downloaded pack you choose: clear only its local copy, or also take it off the list.",
  "Restore built-in packs": "Bring back the published packs you removed.",
  "Hide from Launcher": "Take this app off the Launcher. The eye beside Settings still shows it.",
  "Show in Launcher": "Put this app back in the Launcher.",
  "Choose icon…": "Pick an image of your own for this app.",
  "Add app…": "Choose an app for BetterIcon to give an icon to.",
  "Restore ArtCraft default": "Put this app's original icon back. You see the change before it happens.",
  "From ZIP…": "Add a pack from a ZIP file.",
  "From folder…": "Add a pack from a folder of artwork.",
  "Match app theme": "Use the dark or light BetterIcon icon to match the window's appearance.",
};
function menu(items, x, y, above = false, right = false) {
  if (working) return;
  const node = el("menu");
  if (node.hidden) menuFrom = document.activeElement;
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
// An icon chosen on a Launcher tile goes onto that app at once (now); one chosen in a pack's preview is saved in that pack.
// An app the user added, beyond ArtCraft's, has no ArtCraft default, and can leave BetterIcon again.
function tileMenu(item, x, y, launcher) {
  const items = item.dev
    ? []
    : [
        ["Choose icon…", () => send("chooseIcon", { craft: item.craft, now: Boolean(launcher) })],
        [item.added ? "Restore original icon" : "Restore ArtCraft default", () => send("review", { restore: true, only: item.craft })],
      ];
  if (launcher && item.hidden) items.push(["Show in Launcher", () => send("showApp", { key: item.key })]);
  else if (launcher) items.push(["Hide from Launcher", () => send("hideApp", { key: item.key })]);
  if (launcher && item.added && !item.dev) items.push(["Remove from BetterIcon…", () => send("removeApp", { key: item.craft })]);
  if (items.length) menu(items, x, y);
}
// An app's tile has the same id each time the tiles are made anew, so assistive technology hears of another app and of
// nothing else.
const tileIds = new Map();
function tileId(id, key) {
  const name = id + "\n" + key;
  if (!tileIds.has(name)) tileIds.set(name, id + "-tile-" + tileIds.size);
  return tileIds.get(name);
}
// The tile the keys act on.
const chosenTile = (id) => [...el(id).children].find((one) => one.dataset.key === selected[id]);
// It is told to assistive technology: the grid has the focus, not its tiles.
function tellSelected(id) {
  const area = el(id),
    tile = chosenTile(id);
  if (!tile) area.removeAttribute("aria-activedescendant");
  else if (area.getAttribute("aria-activedescendant") !== tile.id) area.setAttribute("aria-activedescendant", tile.id);
}
// The Launcher's empty space has a menu of its own: Add app…, as Settings has, while apps beyond ArtCraft are on.
// With them off there is nothing to offer, and no menu.
let beyondOn = false;
function launcherMenu(x, y) {
  if (!beyondOn) return;
  if (x === undefined) {
    const r = el("apps").getBoundingClientRect();
    x = r.left + 12;
    y = r.top + 12;
  }
  menu([["Add app…", () => send("addApp")]], x, y);
}
// The keyboard's menu: the same as a right-click opens, at the tile the keys act on, or the Launcher's own with none.
function chosenMenu(id) {
  const tile = chosenTile(id),
    item = (id === "apps" ? model.apps : model.preview).find((one) => one.id === selected[id]);
  if ((!tile || !item) && id === "apps") launcherMenu();
  if (!tile || !item) return;
  tile.scrollIntoView({ block: "nearest" });
  const r = tile.getBoundingClientRect();
  tileMenu(item, r.left, r.top, id === "apps");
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
  dragEnded = 0,
  orderSent = 0,
  // The apps changed while a button was held on one: new tiles would lose the click, or the drag.
  tilesWait = false;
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
  if (!draggedApp && pressedAt && !working && prefix === "" && !revealHidden && el("apps").children.length > 1 && Math.hypot(e.clientX - pressedAt.x, e.clientY - pressedAt.y) > 6) {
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
  orderSent = Date.now();
  send("orderApps", { keys: [...el("apps").children].map((other) => other.dataset.name) });
});
function letGo() {
  stopDrag();
  pressApp(null);
  // Changes that waited show after the click this ends with. A new order comes back from the app by itself.
  if (tilesWait) setTimeout(() => { if (tilesWait && !pressedAt) grids(); }, Date.now() - orderSent < 50 ? 500 : 0);
}
for (const released of ["pointerup", "pointercancel", "blur"]) window.addEventListener(released, letGo);
function grid(id, items) {
  const area = el(id),
    previous = area.scrollTop,
    kept = pictures(area);
  if (id === "apps") {
    highlightHoveredApp(null);
    pressApp(null);
    // The tiles are made anew, so an app that is being dragged is let go where it was.
    stopDrag();
    tilesWait = false;
  }
  const nodes = items.map((item) => {
    const b = make("button");
    b.id = tileId(id, item.id);
    b.className = "tile";
    b.type = "button";
    b.tabIndex = -1;
    b.dataset.key = item.id;
    b.dataset.craft = item.craft;
    // What the app is hidden and ordered by.
    if (item.key) b.dataset.name = item.key;
    const faint = id === "apps" && Boolean(item.hidden);
    b.classList.toggle("faint", faint);
    b.title = (item.hint || item.name) + "\n" + (faint
      ? "Click to open. Hidden from the Launcher: right-click and choose Show in Launcher."
      : item.dev
      ? "Click to open. A developer build shows the applied pack's icon for its app. Right-click to hide it, or drag it to another place."
      : id === "apps"
        ? "Click to open. Right-click to choose its icon, restore its default or hide it. Drag it to another place."
        : "Right-click to choose this app's icon or restore its default.");
    b.setAttribute("role", "option");
    b.setAttribute("aria-label", item.name + (faint ? ", hidden" : ""));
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
      tellSelected(id);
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
  tellSelected(id);
}
// The apps whose name starts with what was typed.
function filtered() {
  return model.apps.filter((app) => (revealHidden || !app.hidden) && app.name.toLowerCase().startsWith(prefix.toLowerCase()));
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
  // While a filter is typed, Return always has an app to open: the first that opens, once the one it had is gone.
  if (prefix && !visible.some((app) => app.id === selected.apps)) selected.apps = firstToOpen(visible);
  // Without the eye a hidden app is not there to act on.
  else if (!revealHidden && model.apps.some((app) => app.hidden && app.id === selected.apps)) selected.apps = "";
  showEye();
  // The foot shows what was typed, in the shortcut's place.
  const way = make("span", " · Escape shows all");
  way.className = "spare";
  el("launcherShortcut").hidden = Boolean(prefix);
  el("filter").replaceChildren(...(prefix ? ["Apps starting with ‘" + prefix + "’", way] : []));
  grid("apps", visible);
  grid("preview", model.preview);
  el("empty").hidden = visible.length !== 0;
  text(
    "empty",
    prefix
      ? "No apps match ‘" + prefix + "’. Backspace edits the filter. Escape clears it."
      : model.apps.length && model.apps.every((app) => app.hidden)
        ? "All apps are hidden. Click the eye beside Settings to see them."
        : model.emptyMessage || "No ArtCraft apps found. Open Settings to look again or to add another apps folder.",
  );
}
// The first of these apps that Return can open, or the first one when it opens none.
const firstToOpen = (apps) => (apps.find((app) => !app.hidden) || apps[0])?.id || "";
// The eye follows the hidden apps there are. Without one it is closed, and there is nothing to open it for.
function showEye() {
  const any = model.apps.some((app) => app.hidden),
    eye = el("launcherEye"),
    tip = !any ? "No hidden apps" : revealHidden ? "Hide hidden apps again" : "Show hidden apps";
  if (!any) revealHidden = false;
  eye.disabled = !any;
  if (eye.getAttribute("aria-pressed") !== String(revealHidden)) eye.setAttribute("aria-pressed", String(revealHidden));
  if (eye.title !== tip) eye.title = tip;
}
function toggleHiddenApps() {
  if (working || !model || !model.apps.some((app) => app.hidden)) return;
  revealHidden = !revealHidden;
  grids();
}
let sizeShown = "",
  // The size that is being chosen with the slider or the wheel, until it is on its way to be saved.
  sizing = 0;
function size(value) {
  const number = Math.max(24, Math.min(model.maxSize, Math.round(Number(value) || model.prefs.size)));
  model.prefs.size = number;
  el("slider").value = number;
  // A size being typed is left alone: the page is also drawn again when a pack arrives.
  if (document.activeElement !== el("exact") || el("exact").value === sizeShown) {
    sizeShown = String(number);
    el("exact").value = sizeShown;
  }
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
  const gen = ++viewGeneration,
    held = document.activeElement;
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
  el("applyFiles").title = files.default
    ? "Put your files' original icons back. You see the list before anything changes."
    : "Give your files the chosen file type pack's icons. You see the list before anything changes.";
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
  // A pack that also has art for apps beyond ArtCraft's says so: its icons for the apps the user added, and the apps it
  // has art for that are not added here (pack.beyond).
  const beyond = model.preview.filter((item) => item.added).length + (pack.beyond || 0);
  text(
    "detail",
    pack.default
      ? "Original icons for your installed apps."
      : counted(model.preview.length, "icon", "icons") + (beyond ? " + " + beyond + " beyond ArtCraft" : "") + " / " + kind(pack),
  );
  el("remove").disabled = pack.default;
  el("restore").hidden = pack.default;
  el("names").checked = p.names;
  el("slider").max = model.maxSize;
  size(sizing || p.size);
  text("apply", pack.default ? "Restore ArtCraft defaults…" : "Apply icons…");
  el("apply").title = pack.default
    ? "Put every app's original icon back. You see the list before anything changes."
    : "Give your apps the chosen pack's icons. You see the list before anything changes.";
  text("version", "Better Icon for ArtCraft version " + model.version);
  el("version").href = model.projectURL;
  showShortcut(model.shortcut);
  const variant = p.variant === "auto" ? (model.dark ? "dark" : "light") : p.variant;
  const brand = model.brands[p.color + "_" + variant];
  if (el("brand").firstElementChild.getAttribute("src") !== brand) el("brand").firstElementChild.src = brand;
  el("brand").title = "Choose BetterIcon's own icon and colors.";
  if (el("appearance").dataset.shown !== p.theme) {
    el("appearance").dataset.shown = p.theme;
    el("appearance").innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true">' + glyphs[p.theme] + "</svg>";
  }
  const nextTheme = appearanceOrder[(appearanceOrder.indexOf(p.theme) + 1) % 3];
  el("appearance").title = p.theme + " appearance. Click to switch to " + nextTheme + ".";
  el("settingsVersion").href = model.projectURL;
  updateOffer(model.appUpdate);
  loginItem(model.loginItem);
  settings(model.settings || {});
  offer(model.downloadOffer, model.downloads);
  if (pressedAt) tilesWait = true;
  else grids();
  if (gen === viewGeneration && model.status) {
    // After work the line is written also when it says the same as before, so it is announced.
    if (worked) el("status").textContent = model.status;
    else text("status", model.status);
    worked = false;
  }
  // What had the focus can be gone now, as the button that removed a pack is.
  if (held && held !== document.body && !working) keepFocus();
}
// Mac only: whether macOS opens BetterIcon at login. The box shows what macOS says. While macOS waits for the user to
// allow it, a note under the tabs says where, in both tabs.
// What the Settings page shows of the app's state: how many apps and packs it knows, and the rows that apply. The two
// developer build switches are there while a developer build is installed, and the row for another apps folder where
// the app offers one.
const counted = (n, one, many) => (n === 1 ? "1 " + one : n + " " + many);
function settings(s) {
  const builds = s.devBuilds;
  el("devBuildsRow").hidden = el("devTagRow").hidden = !builds;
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
  beyondSettings(s.beyond);
  packsHint();
}
// Icons beyond ArtCraft's apps: off until the switch is turned on, and then for the apps the user adds. The section is
// there only while it is on. Each added app has a row with Remove…, which uninstalls nothing.
function beyondSettings(beyond) {
  beyondOn = Boolean(beyond && beyond.on);
  el("beyondRow").hidden = !beyond;
  el("beyondSettings").hidden = !beyond || !beyond.on;
  if (!beyond) return;
  el("beyond").checked = beyond.on;
  text("beyondHint", beyond.on
    ? "BetterIcon also changes the icons of the apps you add under Beyond ArtCraft, and lists the expanded icon packs."
    : "BetterIcon changes only ArtCraft apps. Turn this on to add other apps and to list the expanded icon packs, which have icons for many of them.");
  const apps = beyond.apps || [];
  text("addedAppsHint", apps.length
    ? counted(apps.length, "app.", "apps.") + " Each has a tile in the Launcher, and packs can have an icon for it and one for the files it opens."
    : beyond.none || "Add any app. It gets a tile in the Launcher, and packs can have an icon for it and one for the files it opens.");
  el("addedApps").replaceChildren(...apps.map((app) => {
    const row = make("div");
    row.className = "option added-app";
    row.dataset.key = app.key;
    const words = make("div");
    const name = make("span", app.name);
    name.className = "option-name";
    const hint = make("span", "BetterIcon stops changing its icon and gives it back as it was. The app stays installed.");
    hint.className = "option-hint";
    words.append(name, hint);
    const remove = make("button", "Remove…");
    remove.type = "button";
    remove.setAttribute("aria-label", "Remove " + app.name + " from BetterIcon");
    remove.title = "BetterIcon leaves " + app.name + " alone again. Nothing is uninstalled.";
    remove.onclick = () => send("removeApp", { key: app.key });
    row.append(words, remove);
    return row;
  }));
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
// BetterIcon's own updates: Update available beside the version while a newer release is offered, and the Settings rows.
function updateOffer(offer) {
  const shown = Boolean(offer && offer.offered),
    full = "Better Icon for ArtCraft version " + model.version,
    brief = "BetterIcon " + model.version;
  for (const id of ["updateNote", "settingsUpdateNote"]) {
    el(id).hidden = !shown;
    if (shown && el(id).title !== offer.tip) el(id).title = offer.tip;
  }
  el("manage").querySelector("footer").classList.toggle("update", shown);
  fitVersion();
  text("settingsVersion", shown ? brief : full);
  const u = (model.settings || {}).updates;
  el("updatesRow").hidden = el("checkNowRow").hidden = !u;
  el("newVersionRow").hidden = !u || !u.version;
  if (!u) return;
  el("checkUpdates").checked = u.on;
  el("checkUpdates").disabled = working;
  text("updatesHint", u.hint);
  // Check now works while the checks are on. While a question is under way it says so, and another press adds none.
  text("checkNowHint", u.checkNowHint);
  text("checkNow", u.checking ? "Checking…" : "Check now");
  el("checkNow").disabled = working || !u.on || !u.checkable;
  if (u.version) {
    text("newVersionName", u.version);
    text("newVersionHint", u.versionHint);
  }
}
// The version takes its short form beside the note where the whole one leaves too little room, as on a small window.
function fitVersion() {
  if (!model) return;
  const foot = el("manage").querySelector("footer");
  text("version", "Better Icon for ArtCraft version " + model.version);
  if (!el("updateNote").hidden && foot.scrollWidth > foot.clientWidth) text("version", "BetterIcon " + model.version);
}
new ResizeObserver(fitVersion).observe(el("manage").querySelector("footer"));
// What is new since this version, the choices, and how the update goes. The app writes every line; null closes it.
let updateState = null;
function updateDialog(s) {
  const dialog = el("update");
  if (!s) {
    updateState = null;
    if (dialog.open) dialog.close();
    return;
  }
  const before = updateState;
  updateState = s;
  text("updateHeading", s.heading);
  text("updateSince", s.since);
  if (!before || JSON.stringify(before.notes) !== JSON.stringify(s.notes) || before.notesState !== s.notesState) releaseNotes(s.notes, s.notesState);
  const message = s.message || null;
  el("updateMessage").hidden = !message;
  el("updateMessage").classList.toggle("error", Boolean(message && message.failure));
  if (message) text("updateMessage", message.text);
  const working = Boolean(s.step);
  el("updateChoices").hidden = working;
  el("updateWork").hidden = !working;
  for (const [id, label, tip, shown] of [
    ["updateNow", s.now, s.nowTip, s.now],
    ["updateLater", s.later, s.laterTip, true],
    ["updateSkip", s.skip, s.skipTip, s.skip],
  ]) {
    el(id).hidden = !shown;
    if (label) text(id, label);
    if (tip !== undefined && el(id).title !== tip) el(id).title = tip;
  }
  if (working) {
    text("updateStep", s.step.text);
    const bar = el("updateBar");
    if (s.step.done < 0) bar.removeAttribute("value");
    else bar.value = Math.min(1000, s.step.done);
    el("updateCancel").hidden = !s.step.stoppable;
  }
  if (!dialog.open) {
    openDialog("update");
    (s.step ? el("updateCancel") : el("updateNow").hidden ? el("updateLater") : el("updateNow")).focus();
  } else if (Boolean(before && before.step) !== working || (s.focus && s.focus !== before?.focus)) {
    // The buttons that had the keys went away, or what has just happened is to be heard with the one that takes them.
    (working ? (s.step.stoppable ? el("updateCancel") : el("updateNotes")) : el("updateNow").hidden ? el("updateLater") : el("updateNow")).focus();
  } else if (working && !s.step.stoppable && document.activeElement === el("updateCancel")) el("updateNotes").focus();
}
// The notes of each release since this version, newest first. The app gives them as blocks of plain runs: nothing in
// them is taken as markup.
function releaseNotes(notes, state) {
  const area = el("updateNotes"),
    nodes = [];
  const runs = (node, list) => {
    for (const run of list || []) {
      let part = document.createTextNode(run.text);
      for (const [on, tag] of [[run.code, "code"], [run.italic, "em"], [run.bold, "strong"]]) {
        if (!on) continue;
        const wrap = make(tag);
        wrap.append(part);
        part = wrap;
      }
      node.append(part);
    }
    return node;
  };
  const some = (notes || []).filter((note) => note.blocks && note.blocks.length);
  if (!some.length) nodes.push(make("p", state || ""));
  for (const note of some) {
    if (some.length > 1) nodes.push(make("h2", note.version));
    let list = null;
    for (const block of note.blocks) {
      if (block.level > 0 && !block.heading) {
        if (!list) nodes.push((list = make("ul")));
        const point = runs(make("li"), block.runs);
        if (block.level > 1) point.style.marginLeft = (block.level - 1) * 18 + "px";
        list.append(point);
        continue;
      }
      list = null;
      nodes.push(runs(make(block.heading ? "h3" : "p"), block.runs));
    }
  }
  area.replaceChildren(...nodes);
  area.scrollTop = 0;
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
  const held = el("offer").contains(document.activeElement);
  drawOffer(next, downloads);
  // A button that was pressed and is gone gives its focus to the page.
  if (held) keepFocus();
}
function drawOffer(next, downloads) {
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
let busyTimer = 0,
  // What had the focus as the work began. The page takes no input meanwhile, which takes the focus away.
  busyFrom = null,
  // Whether there was work since the status line was written.
  worked = false;
function busy(message) {
  if (message && !working) {
    const list = el("packOptions");
    closeMenu();
    closePackPicker(list === document.activeElement);
    busyFrom = document.activeElement === document.body ? null : document.activeElement;
    worked = true;
  }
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
  if (working) return;
  for (const dialog of document.querySelectorAll("dialog")) dialog.inert = false;
  const from = busyFrom;
  busyFrom = null;
  if (from) keepFocus(from, from.closest("dialog") ? dialogFrom : null);
}
// What had the focus before a dialog opened. It is given back when work that began in the dialog has closed it.
let dialogFrom = null;
function openDialog(id) {
  dialogFrom = document.activeElement === document.body ? null : document.activeElement;
  el(id).showModal();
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
  openDialog("editor");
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
  openDialog("hotkey");
}
function doneDialog(id) {
  if (el(id).open) el(id).close();
}
for (const id of ["editor", "hotkey", "update"]) {
  el(id).addEventListener("close", () => send("dialogClosed", { id }));
  el(id).querySelector("button[value=cancel]").onclick = () => doneDialog(id);
}
// While an update runs, Escape is its Cancel, and nothing once the update can no longer be stopped. Otherwise it is Later.
el("update").addEventListener("cancel", (e) => {
  if (!updateState?.step) return;
  e.preventDefault();
  if (updateState.step.stoppable) send("updateCancel");
});
el("update").querySelector("form").onsubmit = (e) => {
  e.preventDefault();
  if (!updateState?.step && !el("updateNow").hidden) send("updateNow");
};
el("updateSkip").onclick = () => send("updateSkip");
el("updateCancel").onclick = () => send("updateCancel");
el("updatePage").onclick = (e) => {
  e.preventDefault();
  send("updatePage");
};
el("updateNote").onclick = el("settingsUpdateNote").onclick = el("whatsNew").onclick = () => send("openUpdate");
el("checkUpdates").onchange = () => send("checkUpdates", { value: el("checkUpdates").checked });
el("checkNow").onclick = () => send("checkNow");
// Help, beside each gear and at the right of the Settings page's foot: the guide on GitHub.
el("launcherHelp").onclick = el("manageHelp").onclick = el("settingsHelp").onclick = () => send("openHelp");
// Match AppKit's whole-point divider using the tab bar's measured width.
new ResizeObserver(([bar]) => {
  el("launcherTab").style.flexBasis = Math.floor(bar.contentRect.width / 2) + "px";
}).observe(el("launcherTab").parentElement);
el("launcherTab").onclick = () => requestTab("launcher");
el("manageTab").onclick = () => requestTab("manage");
el("launcherShortcut").onclick = el("shortcutChange").onclick = () => send("changeHotkey");
el("launcherSettings").onclick = el("manageSettings").onclick = openSettings;
el("launcherEye").onclick = toggleHiddenApps;
el("settingsBack").onclick = closeSettings;
el("refreshApps").onclick = () => send("refreshApps");
el("addFolder").onclick = () => send("addFolder");
el("settingsRefreshPacks").onclick = () => send("refreshPacks");
el("restoreBuiltIn").onclick = () => send("unhide");
el("devBuilds").onchange = () => send("devBuilds", { value: el("devBuilds").checked });
el("beyond").onchange = () => send("beyond", { value: el("beyond").checked });
el("addApp").onclick = () => send("addApp");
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
el("slider").onpointerdown = () => { sizing = model ? model.prefs.size : 0; };
el("slider").oninput = () => {
  size(el("slider").value);
  if (sizing) sizing = model.prefs.size;
};
el("slider").onchange = () => send("size", { value: +el("slider").value });
// The change comes after the button is let go.
for (const released of ["pointerup", "pointercancel", "blur"]) window.addEventListener(released, () => setTimeout(() => { if (!zoomTimer) sizing = 0; }));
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
// Save, by its button or by Return in a field. The dialog stays open until the app has saved, with what was typed and chosen.
el("editor").querySelector("form").onsubmit = (e) => {
  e.preventDefault();
  send("savePack", { name: el("packName").value, author: el("author").value });
};
el("hotkey").querySelector("form").onsubmit = (e) => {
  e.preventDefault();
  const k = { enabled: el("keyEnabled").checked, key: el("key").value };
  for (const label of ["Control", "Option", "Shift", "Command"])
    k[label.toLowerCase()] = el("mod-" + label).checked;
  send("saveKey", k);
};
document.addEventListener("pointerdown", (e) => {
  if (!el("menu").hidden && !el("menu").contains(e.target)) closeMenu();
});
let pressedLast = -1000;
document.addEventListener("pointerdown", () => { pressedLast = performance.now(); }, true);
document.addEventListener("contextmenu", (e) => e.preventDefault());
// The system's own key for a menu, Control-Return on a Mac, asks the list that has the focus and not the tile. A
// right-click between the Launcher's tiles asks for the Launcher's own menu.
for (const id of ["apps", "preview"])
  el(id).addEventListener("contextmenu", (e) => {
    if (e.target !== el(id)) return;
    if (performance.now() - pressedLast > 500) chosenMenu(id);
    else if (id === "apps" && !working && !activeDialog()) launcherMenu(e.clientX, e.clientY);
  });
// Return held down presses once. What has the focus after that is another control.
document.addEventListener("keydown", (e) => {
  if (e.repeat && e.key === "Enter") {
    e.preventDefault();
    e.stopPropagation();
  }
}, true);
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
  // Return and Space are the focused button's own. A tile is no such button: its grid has the keys.
  const control = e.target.closest?.("button, a");
  if (control && !control.classList.contains("tile") && (e.key === "Enter" || e.key === " ")) return;
  // Escape gives up a drag and leaves the window and the order as they are.
  if (draggedApp) {
    if (e.key === "Escape") {
      stopDrag();
      pressApp(null);
    }
    e.preventDefault();
    return;
  }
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
  if (((e.key === "F10" && e.shiftKey) || e.key === "ContextMenu") && (i >= 0 || id === "apps")) chosenMenu(id);
  else if (e.key.startsWith("Arrow") && items.length) {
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
    tellSelected(id);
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
    selected.apps = prefix ? firstToOpen(filtered()) : "";
    // What is typed is the Launcher's, so the keys go on there, whatever had the focus.
    el("apps").focus({ preventScroll: true });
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
  sizing = model.prefs.size;
  clearTimeout(zoomTimer);
  zoomTimer = setTimeout(() => {
    zoomTimer = sizing = 0;
    send("size", { value: model.prefs.size });
  }, 250);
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
  updateDialog,
  showError: (id, message) => text(id, message),
};
tab("launcher", false);
send("ready");
