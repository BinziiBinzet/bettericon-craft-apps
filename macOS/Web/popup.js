"use strict";
const el = (id) => document.getElementById(id);
const send = (action, data = {}) => window.webkit.messageHandlers.betterIcon.postMessage({ action, ...data });
// Each BetterIcon app icon, in menu order. The app takes its colors from the chosen one.
const styles = [
  ["clay", "Clay"], ["copper", "Copper"], ["mauve", "Mauve"], ["ochre", "Ochre"], ["sage", "Sage"],
  ["slate", "Slate"], ["stone", "Stone"], ["teal", "Teal"], ["cobalt", "Cobalt"], ["crimson", "Crimson"], ["emerald", "Emerald"],
  ["fuchsia", "Fuchsia"], ["tangerine", "Tangerine"], ["violet", "Violet"], ["grayscale", "Grayscale"], ["contrast", "High contrast"],
];
const appearanceOrder = ["Dark", "Light", "System"];
const selected = { apps: "", preview: "" };
let model,
  page = "launcher",
  prefix = "",
  editorFiles = {},
  working = false,
  // The Launcher's apps wait too. While the work is light they can be found and opened (busy).
  blocked = false,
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
  endSize();
  if (name !== page) forgetResult();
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
  endSize();
  settingsFrom = from === "manage" ? "manage" : "launcher";
  lookedFrom = false;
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
function requestTab(name) {
  if (name !== page) send("tab", { name });
}
function reset(pageName) {
  if (activeDialog()) return;
  settingsWanted = null;
  document.body.classList.remove("tabbed");
  forgetResult();
  prefix = "";
  revealHidden = false;
  selected.apps = "";
  selected.preview = "";
  tab(pageName || "launcher");
  highlightHoveredApp(null);
  pressApp(null);
  if (model) grids();
}
// The app names the sizes it gives pictures in (iconSteps). The next larger one is asked for, so most new icon sizes ask for
// nothing: the picture there is gets drawn at another size.
function iconURL(base, size) {
  const pixels = Math.min(4096, Math.round(size * window.devicePixelRatio));
  return base + "?size=" + (model.iconSteps?.find((step) => step >= pixels) || pixels);
}
// The picture of a tile. A grid is built again whenever something in it changes, as after a new icon size, and a new
// picture shows nothing until its artwork has loaded. So a tile takes the picture it showed before (kept, by tile). The next
// one, at another size or of other artwork, loads apart from the page and takes that picture's place once it is ready to paint.
function picture(kept, key, base) {
  const url = iconURL(base, model.prefs.size),
    old = kept.get(key),
    img = old && old.complete && old.naturalWidth ? old : blankPicture();
  kept.delete(key);
  if (img !== old) firstPicture(img, url);
  else changePicture(img, url);
  return img;
}
function blankPicture() {
  const img = make("img");
  img.alt = "";
  img.draggable = false;
  return img;
}
// Artwork can fail to load once and be there a moment later. It is asked for a second time, and a tile that still has no
// picture shows an empty frame.
const pictureAgain = 1000;
function firstPicture(img, url) {
  img.onerror = () => {
    img.onerror = () => img.closest(".tile")?.classList.add("noArt");
    setTimeout(() => {
      if (!img.isConnected) return;
      // WebKit gives the same address on the same picture its first failure again, without asking for it.
      img.removeAttribute("src");
      img.src = url;
    }, pictureAgain);
  };
  img.onload = () => {
    img.removeAttribute("style");
    img.closest(".tile")?.classList.remove("noArt");
  };
  img.src = url;
  // WebKitGTK never paints a WebP that it began to draw while too little of the file was there.
  if (document.documentElement.dataset.gtk && !img.complete) img.style.visibility = "hidden";
}
// The picture there is stays until the next one can be painted.
function changePicture(img, url) {
  if (img.getAttribute("src") === url) delete img.dataset.next;
  else if (img.dataset.next !== url) {
    img.dataset.next = url;
    nextPicture(img, url, true);
  }
}
// One that never loads leaves it there, and a tile the empty frame where it was of other artwork: the next state of the app asks
// again.
function nextPicture(img, url, again) {
  const next = blankPicture(),
    artwork = (address) => address.split("?")[0],
    // A later size, or a grid without this tile, leaves the kept picture to them.
    wanted = () => img.dataset.next === url && img.isConnected,
    settled = () => {
      if (!wanted()) return;
      const tile = img.closest(".tile");
      if (next.naturalWidth) img.replaceWith(next);
      else if (again) setTimeout(() => wanted() && nextPicture(img, url, false), pictureAgain);
      else if (!tile || artwork(img.src) === artwork(url)) delete img.dataset.next;
      else {
        img.replaceWith(next);
        tile.classList.add("noArt");
      }
    };
  next.src = url;
  (next.decode ? next.decode() : new Promise((done, failed) => ((next.onload = done), (next.onerror = failed)))).then(settled, settled);
}
// The pictures a grid shows now, by tile.
const pictures = (area) => new Map([...area.children].map((tile) => [tile.dataset.key, tile.firstElementChild]));
// The menu at the end of a pack list: what can be done with the pack it shows, then what brings another one. An item that
// does not apply is left out.
function packActions(group = "apps") {
  const files = group === "files",
    p = files ? model.filePack : model.pack,
    button = files ? "fileMenu" : "packMenu";
  return [
    p.personal && ["Edit pack…", () => send("editor", { mode: "edit", group })],
    !p.default && ["Customize…", () => send("editor", { mode: "customize", group })],
    p.personal && ["Export ZIP…", () => send("export", { group })],
    !p.default && canRestore(group) && [files ? "Restore file icons…" : "Restore app defaults…", () => send(files ? "reviewFiles" : "review", { restore: true })],
    !p.default && ["Remove pack…", () => send("remove", { group })],
    !p.default && [],
    ["New pack…", () => send("editor", { mode: "new" })],
    ["Import…", () => atEnd(button, [
      ["From ZIP…", () => send("import", { zip: true })],
      ["From folder…", () => send("import", { zip: false })],
    ])],
  ].filter(Boolean);
}
// Whether BetterIcon has changed icons on that side that can be put back, and whether it has changed those of one app.
const canRestore = (group) => model.canRestore?.[group] !== false;
const canRestoreApp = (craft) => model.canRestore?.crafts?.includes(craft) !== false;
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
  "Hide from Launcher": "Take this app off the Launcher. The eye beside Settings still shows it.",
  "Show in Launcher": "Put this app back in the Launcher.",
  "Change icon now…": "Pick an image of your own for this app. Its icon changes at once.",
  "Edit icon in pack…": "Change this app's icon in the pack you are looking at. Your app keeps its icon until you apply the pack.",
  "Restore app defaults…": "Put your apps' original icons back. You see what changes first.",
  "Restore file icons…": "Put your files' original icons back. You see the list before anything changes.",
  "Remove pack…": "For a downloaded pack you choose: clear only its local copy, or also take it off the list. A pack you made is deleted. Icons you applied stay.",
  "New pack…": "Make your own icon pack from your own artwork.",
  "Import…": "Add an icon pack from a ZIP file or a folder of artwork.",
  "Add app…": "Choose an app for BetterIcon to give an icon to.",
  "Restore ArtCraft default": "Put this app's original icon back. It changes at once.",
  "Restore original icon": "Put this app's original icon back. It changes at once.",
  "Restore ArtCraft default…": "Put this app's original icon back. You see the change before it happens.",
  "Restore original icon…": "Put this app's own icon back. You see the change before it happens.",
  "Remove from BetterIcon…": "BetterIcon leaves this app alone again and gives it its own icon back. Nothing is uninstalled.",
  "From ZIP…": "Add a pack from a ZIP file.",
  "From folder…": "Add a pack from a folder of artwork.",
  "Match app theme": "Use the dark or light BetterIcon icon to match the window's appearance.",
};
// An item is its label, what it does, whether it can be chosen, which an app's icon can't while there is nothing to put back,
// its picture, and whether it is the one in use among several, as a color is. An empty one is a line. pairs: the first item has a row
// of its own, and the others stand in two columns.
function menu(items, x, y, above = false, right = false, pairs = false) {
  if (working) return;
  const node = el("menu");
  if (node.hidden) menuFrom = document.activeElement;
  node.replaceChildren();
  node.classList.toggle("pairs", pairs);
  node.classList.remove("scrolls");
  node.hidden = false;
  for (const [label, action, enabled = true, icon, checked] of items) {
    if (!label) {
      node.append(make("hr"));
      continue;
    }
    const b = make("button");
    b.type = "button";
    b.setAttribute("role", checked !== undefined ? "menuitemradio" : "menuitem");
    if (checked !== undefined) b.setAttribute("aria-checked", String(Boolean(checked)));
    if (icon) {
      const img = make("img");
      img.src = icon;
      img.alt = "";
      b.append(img);
    }
    b.append(document.createTextNode(label));
    b.title = !enabled ? "There is nothing to restore for this app." : menuTips[label] || (icon ? "Use this as BetterIcon's own icon." : "");
    b.disabled = !enabled;
    if (checked) b.className = "chosen";
    b.onclick = () => {
      closeMenu();
      action();
    };
    node.append(b);
  }
  node.style.maxHeight = (above ? Math.max(95, y - 12) : innerHeight - 24) + "px";
  // Only a menu that is too long to show whole keeps room for a scroll bar.
  node.classList.toggle("scrolls", node.scrollHeight > node.clientHeight);
  const w = node.offsetWidth,
    h = node.offsetHeight;
  node.style.left = Math.max(9, Math.min(right ? x - w : x, innerWidth - w - 9)) + "px";
  node.style.top = Math.max(8, Math.min(above ? y - h : y, innerHeight - h - 9)) + "px";
  // The one in use stands in the middle of a menu that is too long to show whole.
  focusItem(node.querySelector("button.chosen") || node.querySelector("button:enabled"), true);
}
// A menu item with the focus is always in view.
function focusItem(item, middle = false) {
  if (!item) return;
  item.focus({ preventScroll: true });
  showItem(item, middle);
}
// Only the menu scrolls for its item, never the page, and to its very ends.
function showItem(item, middle) {
  const node = item.parentElement,
    top = item.offsetTop - 5,
    bottom = item.offsetTop + item.offsetHeight + 5 - node.clientHeight;
  if (middle) node.scrollTop = (top + bottom) / 2;
  else if (top < node.scrollTop) node.scrollTop = top;
  else if (bottom > node.scrollTop) node.scrollTop = bottom;
}
// Under a button at the end of a row: the menu ends where the button does.
function atEnd(id, items) {
  const r = el(id).getBoundingClientRect();
  menu(items, r.right, r.bottom + 2, false, true);
}
// BetterIcon's own icons, over their button: under Match app theme a row for each color, dark at the left and light at the right.
function colorMenu() {
  const p = model.prefs,
    r = el("brand").getBoundingClientRect(),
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
  menu(items, r.right, r.top - 3, true, true, true);
}
// A developer build has no icon of its own to choose or restore: its tile follows its app's, and can only be renamed and hidden.
// A name and hiding are the Launcher's: a pack's preview shows artwork, not the apps to launch.
// An icon chosen on a Launcher tile goes onto that app at once (now), and so does the app's own one that is asked back there. One
// chosen in a pack's preview is saved in that pack, and to restore there asks first. The items say so. An app the user added, beyond
// ArtCraft's, has no ArtCraft default, and can leave BetterIcon again.
function tileMenu(item, x, y, launcher) {
  const act = launcher ? askLauncher : send,
    own = item.added ? "Restore original icon" : "Restore ArtCraft default",
    items = item.dev
      ? []
      : [
          [launcher ? "Change icon now…" : "Edit icon in pack…", () => act("chooseIcon", { craft: item.craft, now: Boolean(launcher) })],
          [launcher ? own : own + "…", () => (launcher ? act("restoreIcon", { craft: item.craft }) : act("review", { restore: true, only: item.craft })), canRestoreApp(item.craft)],
        ];

  if (launcher) items.push(["Rename…", () => askLauncher("renameApp", { key: item.key })]);
  if (launcher && item.hidden) items.push(["Show in Launcher", () => askLauncher("showApp", { key: item.key })]);
  else if (launcher) items.push(["Hide from Launcher", () => askLauncher("hideApp", { key: item.key })]);
  if (launcher && item.added && !item.dev) items.push(["Remove from BetterIcon…", () => askLauncher("removeApp", { key: item.craft })]);
  if (items.length) menu(items, x, y);
}
// Whether a tile brings its app's window forward while the app is open: the setting of the apps that can (Settings,
// Launcher). macOS does it by itself.
const switching = () => Boolean(model.settings?.switching);
// A tile opens its app. again asks for another window of an app that is open, where its tile would switch to it.
function openApp(item, again = false) {
  askLauncher("launch", again && switching() ? { id: item.id, again } : { id: item.id });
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
// It is marked, and told to assistive technology: the grid has the focus, not its tiles.
function tellSelected(id) {
  const area = el(id),
    tile = chosenTile(id);
  for (const one of area.children) one.setAttribute("aria-selected", String(one === tile));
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
  menu([["Add app…", () => askLauncher("addApp")]], x, y);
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
  const tile = blocked || e.button !== 0 || e.ctrlKey ? null : e.target.closest(".tile");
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
  const tile = blocked ? null : e.target.closest(".tile");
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
  askLauncher("orderApps", { keys: [...el("apps").children].map((other) => other.dataset.name) });
});
function letGo() {
  stopDrag();
  pressApp(null);
  // Changes that waited show after the click this ends with. A new order comes back from the app by itself.
  if (tilesWait) setTimeout(() => { if (tilesWait && !pressedAt) grids(); }, Date.now() - orderSent < 50 ? 500 : 0);
}
for (const released of ["pointerup", "pointercancel", "blur"]) window.addEventListener(released, letGo);
// The app sends its whole state whenever anything has happened. A grid that shows these items already, each with its picture
// at this size and with no other one on its way, stays as it is.
const lastShown = {};
function shows(area, items) {
  const now = JSON.stringify([items, switching()]),
    same = lastShown[area.id] === now && area.children.length === items.length && items.every((item, n) => {
      const tile = area.children[n],
        img = tile.firstElementChild;
      return tile.dataset.key === item.id && !tile.classList.contains("noArt") && !img.dataset.next && img.getAttribute("src") === iconURL(item.image, model.prefs.size);
    });
  lastShown[area.id] = now;
  return same;
}
function grid(id, items) {
  const area = el(id);
  if (shows(area, items)) return tellSelected(id);
  const previous = area.scrollTop,
    kept = pictures(area),
    framed = [...area.querySelectorAll(".noArt")].map((tile) => tile.dataset.key),
    lit = id === "apps" && hoveredApp;
  if (id === "apps") {
    highlightHoveredApp(null);
    pressApp(null);
    // The tiles are made anew, so an app that is being dragged is let go where it was.
    stopDrag();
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
    // A tile without a picture keeps its frame until it has one: it is asked for again each time.
    b.classList.toggle("noArt", framed.includes(item.id));
    b.title = (item.hint || item.name) + "\n" + (faint
      ? "Click to open. Hidden from the Launcher: right-click and choose Show in Launcher."
      : item.dev
      ? "Click to open. A developer build shows the applied pack's icon for its app. Right-click to rename or hide it, or drag it to another place."
      : id === "apps"
        ? "Click to open. Right-click to change its icon, restore its own, rename it or hide it. Drag it to another place."
        : "Right-click to edit this app’s icon in the pack or restore its own.");
    b.setAttribute("role", "option");
    // Two apps can have one name: where each is tells them apart.
    b.setAttribute("aria-label", item.name + (item.where ? ", " + item.where : "") + (faint ? ", hidden" : ""));
    b.append(picture(kept, item.id, item.image), make("span", item.name));
    // A developer build carries a small pill over the lower right corner of its icon (body.noDevTag hides it).
    if (item.dev) {
      const pill = make("i", "dev");
      pill.className = "devTag";
      pill.setAttribute("aria-hidden", "true");
      b.classList.add("dev");
      b.append(pill);
    }
    const select = () => {
      selected[id] = item.id;
      tellSelected(id);
      area.focus({ preventScroll: true });
    };
    b.onclick = id === "apps" ? e => {
      // Letting go of a dragged app is not a click on the app under the pointer.
      if (blocked || e.button !== 0 || e.ctrlKey || Date.now() - dragEnded < 300) return;
      select();
      if (e.detail <= 1) openApp(item, e.shiftKey);
    } : select;
    b.oncontextmenu = (e) => {
      e.preventDefault();
      if (working) return;
      select();
      tileMenu(item, e.clientX, e.clientY, id === "apps");
    };
    return b;
  });
  area.replaceChildren(...nodes);
  area.scrollTop = previous;
  tellSelected(id);
  // A pointer that rests tells nothing: the app that is under it now is lit, as the one before was.
  if (lit && pointerLast) highlightHoveredApp(document.elementFromPoint(...pointerLast)?.closest("#apps .tile") || null);
}
// The apps with what was typed anywhere in their names. Those whose name begins with it come first, then those with a word
// that does, then the others, each in the Launcher's order: Return opens the first.
function filtered() {
  const shown = model.apps.filter((app) => revealHidden || !app.hidden);
  if (!prefix) return shown;
  return shown
    .map((app) => [app, placeFound(app)])
    .filter(([, place]) => place >= 0)
    .sort((one, other) => one[1] - other[1])
    .map(([app]) => app);
}
// Where what was typed is in a tile's name. An app that has it only in its own name, which the user replaced, comes last.
function placeFound(app) {
  const place = matchPlace(app.name, prefix);
  return place < 0 && app.own && matchPlace(app.own, prefix) >= 0 ? 4 : place;
}
// Where a name has what was typed: 0 at its start, 1 at the start of a later word (also of the Craft in PhotoCraft), 2
// inside a word, 3 for several words that are each somewhere in it, as "adobe cloud" is in Adobe Creative Cloud. -1: nowhere.
// The Windows app has the same rule (LauncherForm.MatchPlace).
function matchPlace(name, typed) {
  // A sigma at the end of a word is a sigma, and a dotted capital I is an I. toLowerCase writes the first of them itself.
  const plain = (text) => text.replace(/\u03c2/g, "\u03c3").replace(/\u0130/g, "I");
  name = plain(name);
  const all = plain(name.toLowerCase()),
    wanted = plain(plain(typed).toLowerCase()).trim();
  let at = all.indexOf(wanted);
  if (at === 0) return 0;
  if (at > 0) {
    for (; at > 0; at = all.indexOf(wanted, at + 1)) {
      const hump = all.length === name.length && name[at] !== all[at] && name[at - 1] === all[at - 1];
      if (hump || !/[\p{L}\p{N}]/u.test(all[at - 1])) return 1;
    }
    return 2;
  }
  const words = wanted.split(/\s+/);
  return words.length > 1 && words.every((word) => all.includes(word)) ? 3 : -1;
}
// The file type pack's artwork, beside the app pack's. It is a preview only.
function fileTiles() {
  const area = el("filePreview"),
    files = model.filePreview || [];
  if (shows(area, files)) return;
  const kept = pictures(area);
  const tiles = files.map((file) => {
    const tile = make("div");
    tile.className = "tile";
    tile.dataset.key = file.name;
    tile.setAttribute("role", "listitem");
    tile.title = file.hint || file.name;
    tile.append(picture(kept, file.name, file.image), make("span", file.name));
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
  tilesWait = false;
  const visible = filtered();
  // While a filter is typed, Return always has an app to open: the first that opens, once the one it had is gone.
  if (prefix && !visible.some((app) => app.id === selected.apps)) selected.apps = firstToOpen(visible);
  // Without the eye a hidden app is not there to act on.
  else if (!revealHidden && model.apps.some((app) => app.hidden && app.id === selected.apps)) selected.apps = "";
  showEye();
  launcherFoot();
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
// What was begun on the Launcher ends there: its result stands in the shortcut's place at the foot for a while. The status
// line is in Manage Icons. The app counts how often it writes that line (statusCount), and sends what it wrote without the
// progress of downloads (statusLine): the same words can be a result twice, and a pack that arrives is none. launcherAsked
// is the count from when the Launcher last asked the app for something, or from when work began beside the window: its words
// stand there too, wherever it was begun.
let launcherAsked = null,
  launcherResult = "",
  resultTimer = 0;
const resultStays = 9000;
function askLauncher(action, data = {}) {
  forgetResult();
  launcherAsked = model.statusCount || 0;
  send(action, data);
}
function forgetResult() {
  clearTimeout(resultTimer);
  // While work goes on beside the window its result is still to come.
  if (!model?.work) launcherAsked = null;
  if (!launcherResult) return;
  launcherResult = "";
  if (model) launcherFoot();
}
function tellResult(line) {
  if (launcherAsked === null || page !== "launcher" || settingsFrom || !line) return;
  // What follows at once, as an icon that was saved and then went onto the app, takes its place.
  launcherResult = line;
  keepResult();
  launcherFoot();
}
function keepResult() {
  clearTimeout(resultTimer);
  if (launcherResult) resultTimer = setTimeout(endResult, resultStays);
}
// Nobody has read what came while another program was in front: it stays as long again once this window is back.
function endResult() {
  if (document.hasFocus()) forgetResult();
  else addEventListener("focus", keepResult, { once: true });
}
// The Launcher's foot: such a result, else what was typed, else what goes on beside the window, else the shortcut. A letter
// that is typed forgets the result.
function launcherFoot() {
  const line = el("filter"),
    way = make("span", " · Escape shows all"),
    told = launcherResult || (!prefix && model.work) || "",
    parts = told ? [told] : prefix ? ["Apps matching ‘" + prefix + "’", way] : [];
  way.className = "spare";
  el("launcherShortcut").hidden = parts.length > 0;
  line.title = told;
  line.classList.toggle("told", Boolean(told));
  line.classList.toggle("result", Boolean(launcherResult));
  // It is read out when it changes, and not each time the page is drawn again.
  if (line.textContent !== parts.map((part) => part.textContent ?? part).join("")) line.replaceChildren(...parts);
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
  sizing = 0,
  // The size the app has saved.
  sizeSaved = 0,
  // The size from before the change that is being made: Escape goes back to it. The change lasts until something other than
  // the size row is used, or, over the grids, until the wheel has stopped. 0 while there is none.
  sizeBefore = 0,
  // The slider is held, the size it was taken at, and whether Escape has given its drag up.
  sliderHeld = false,
  sizeHeld = 0,
  sizeDropped = false;
const usualSize = 48;
const sizeBegins = () => { if (model && !sizeBefore) sizeBefore = model.prefs.size; };
function endSize() {
  if (!sliderHeld) sizeBefore = 0;
}
function saveSize(value) {
  sizeSaved = value;
  send("size", { value });
}
// Escape while a size is being chosen. False when nothing has changed, and Escape does what it does otherwise.
function giveUpSize() {
  // A drag goes back to where it began. What a change before it began with is left to the next Escape.
  const before = sliderHeld ? sizeHeld : sizeBefore;
  if (!before || (!sliderHeld && !zoomTimer && model.prefs.size === before)) return false;
  clearTimeout(zoomTimer);
  zoomTimer = sizing = 0;
  if (before === sizeBefore) sizeBefore = 0;
  zoomAlone = false;
  // A slider that is still held goes on following the pointer. What it does until it is let go counts for nothing.
  sizeDropped = sliderHeld;
  size(before);
  if (sizeSaved !== before) saveSize(before);
  return true;
}
function size(value) {
  const number = Math.max(24, Math.min(model.maxSize, Math.round(Number(value) || model.prefs.size)));
  model.prefs.size = number;
  if (+el("slider").value !== number) el("slider").value = number;
  // Reset is there while there is something to reset. While the size is being dragged the row keeps its shape: the slider
  // would slip away under the pointer.
  if (!sliderHeld && !zoomTimer) el("reset").hidden = number === usualSize;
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
// What an app that doesn't know them yet leaves out of its state.
function completeState() {
  model.work ||= "";
  for (const pack of [...model.packs, model.pack, model.filePack]) {
    if (pack.name !== undefined) continue;
    if (pack.personal) pack.title = pack.title.replace(/ \(personal\)$/, "");
    pack.name = pack.author ? pack.title.replace(" / " + pack.author, "") : pack.title;
  }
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
  completeState();
  const p = model.prefs,
    pack = model.pack,
    files = model.filePack;
  document.documentElement.dataset.dark = String(model.dark);
  applyTheme(model.theme);
  document.body.classList.toggle("iconOnly", !p.names);
  // The pill on developer builds is on until it is turned off in the app's menu.
  document.body.classList.toggle("noDevTag", p.devTag === false);
  setPackButtons(model);
  refreshPackRows();
  // Each side has one button. With the first entry of its list chosen, which are the original icons, it goes back to them, and
  // it is there only while that can be done. It has the accent color while its list shows a pack that is not in use; the one
  // in use can be applied again, as for an app that is new.
  for (const [id, chosen, group] of [["apply", pack, "apps"], ["applyFiles", files, "files"]]) {
    el(id).hidden = chosen.default && !canRestore(group);
    el(id).classList.toggle("primary", !chosen.default && model.applied?.[group] !== chosen.id);
  }
  text("applyFiles", files.default ? "Restore original file icons…" : "Apply file icons…");
  el("applyFiles").title = files.default
    ? "Put your files' original icons back. You see the list before anything changes."
    : "Give your files the chosen file type pack's icons. You see the list before anything changes.";
  // A pack can draw nothing but file types outside BetterIcon's list. What it has then comes as fileSummary.
  el("applyFiles").disabled = !files.default && !model.fileCount && !model.fileSummary;
  // On the Mac a pack's file icons can cover whole folders, which BetterIcon then keeps up to date.
  const folders = model.fileFolders || [],
    drawn = model.fileSummary || counted(model.fileCount, "file type", "file types");
  text(
    "fileDetail",
    (files.default
      ? "Original file icons from your installed apps."
      : model.fileSummary || model.fileCount !== 1 ? "Icons for " + drawn[0].toLowerCase() + drawn.slice(1) : "An icon for 1 file type") +
      (folders.length ? " · " + folders.length + (folders.length === 1 ? " folder" : " folders") + " kept up to date" : ""),
  );
  el("fileDetail").title = folders.join("\n");
  // A pack can have icons only for apps that are not added here. It then draws nothing, and the app says so in the
  // preview's place (previewNote). Apply icons is there as long as it can offer to add those apps (applyOffers).
  el("apply").disabled = !pack.default && !model.preview.length && !model.applyOffers;
  text("previewNote", model.previewNote || "");
  el("previewNote").hidden = !model.previewNote;
  el("preview").hidden = Boolean(model.previewNote);
  const [line, tip] = packCount(pack);
  text("detail", line);
  el("detail").title = tip;
  el("names").checked = p.names;
  if (+el("slider").max !== model.maxSize) el("slider").max = model.maxSize;
  sizeSaved = p.size;
  size(sizing || p.size);
  text("apply", pack.default ? "Restore ArtCraft defaults…" : "Apply icons…");
  el("apply").title = pack.default
    ? "Put every app's original icon back. You see the list before anything changes."
    : "Give your apps the chosen pack's icons. You see the list before anything changes.";
  el("version").href = model.projectURL;
  showShortcut(model.shortcut);
  el("brand").title = "Choose BetterIcon's own icon and colors.";
  if (el("appearance").dataset.shown !== p.theme) {
    el("appearance").dataset.shown = p.theme;
    el("appearance").innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true">' + glyphs[p.theme] + "</svg>";
    el("appearance").setAttribute("aria-label", "Appearance: " + p.theme);
  }
  const nextTheme = appearanceOrder[(appearanceOrder.indexOf(p.theme) + 1) % 3];
  el("appearance").title = p.theme + " appearance. Click to switch to " + nextTheme + ".";
  el("settingsVersion").href = model.projectURL;
  updateOffer(model.appUpdate);
  loginItem(model.loginItem);
  searchNotice(model.search);
  settings(model.settings || {});
  lookRow(Boolean(model.looking));
  offer(model.downloadOffer, model.downloads);
  takeFootSize(p.footerSize || usualFoot);
  showWork();
  if (model.work) launcherAsked ??= model.statusCount || 0;
  if (launcherAsked !== null && launcherAsked !== (model.statusCount || 0)) {
    launcherAsked = model.statusCount || 0;
    tellResult(model.statusLine);
  }
  launcherFoot();
  if (pressedAt) tilesWait = true;
  else grids();
  // Last: the pictures of the Launcher are asked for before these.
  fileTiles();
  if (gen === viewGeneration) {
    // It is empty until something has happened. After work the line is written also when it says the same as before, so it
    // is announced.
    if (worked) el("status").textContent = statusWords();
    else text("status", statusWords());
    worked = false;
  }
  // What had the focus can be gone now, as the button that removed a pack is.
  if (held && held !== document.body && !working) keepFocus();
}
// The status line of Manage Icons has the newest of two: what goes on beside the window, and what came of something. A result
// stays until the work has other words, and with the work its own words go. The app counts its results (statusCount).
let workSaid = "",
  resultsSeen = 0,
  workNewest = false;
function statusWords() {
  const results = model.statusCount || 0;
  if (model.work !== workSaid) workNewest = Boolean(model.work);
  if (results !== resultsSeen && model.statusLine) workNewest = false;
  workSaid = model.work;
  resultsSeen = results;
  return workNewest ? model.work : model.status || "";
}
// While it goes on a thin bar runs along the foot of the page that is open. It comes as late as the bar of what holds the
// window (busy), and not while that one shows.
let workTimer = 0,
  workShown = false;
function showWork() {
  if (!model.work) {
    clearTimeout(workTimer);
    workTimer = 0;
    workShown = false;
  } else workTimer ||= setTimeout(() => { workShown = true; showWork(); }, 150);
  for (const bar of document.querySelectorAll(".work")) bar.hidden = !workShown || !el("busy").hidden;
}
// Look now is off while BetterIcon looks, and has the keys again afterwards where it had them: they are at Back meanwhile.
let lookedFrom = false;
function lookRow(looking) {
  const button = el("lookAgain"),
    had = document.activeElement === button;
  text("lookAgain", looking ? "Looking…" : "Look now");
  if (button.disabled === looking) return;
  button.disabled = looking;
  if (looking && had) keepFocus();
  if (!looking && lookedFrom) document.activeElement === el("settingsBack") ? button.focus({ preventScroll: true }) : keepFocus(button);
  lookedFrom = looking && had;
}
// What the Settings page shows of the app's state: how many apps and packs it knows, and the rows that apply. The two
// developer build switches are there while a developer build is installed, and the row for another apps folder where
// the app offers one.
const counted = (n, one, many) => (n === 1 ? "1 " + one : n + " " + many);
// The line under the app pack list, and its tooltip: how many of the user's apps the pack draws, and what it has in all. The
// user's apps are those of the Launcher, the hidden ones too, without developer builds. pack.beyond is how many apps that
// are not added here it has an icon for. A pack that draws nothing here says so in the preview's place.
function packCount(pack) {
  if (pack.default) return ["Original icons for your installed apps.", ""];
  if (model.previewNote) return ["", ""];
  const drawn = new Set(model.preview.map((item) => item.craft)),
    mine = model.apps.filter((app) => !app.dev),
    count = mine.filter((app) => drawn.has(app.craft)).length,
    all = mine.length,
    others = model.preview.filter((item) => item.added).length + (pack.beyond || 0),
    own = model.preview.filter((item) => !item.added).length;
  const line = !count
    ? all > 1 ? "No icon for any of your " + all + " apps" : all ? "No icon for your app" : counted(own + others, "icon", "icons")
    : count === all
      ? all === 1 ? "An icon for your app" : "Icons for all " + all + " of your apps"
      : (count === 1 ? "An icon" : "Icons") + " for " + count + " of your " + all + " apps";
  const has = [own && counted(own, "icon", "icons") + " for ArtCraft's apps", others && (own ? others : counted(others, "icon", "icons")) + " for other apps"].filter(Boolean);
  return [line, has.length ? "The pack has " + has.join(" and ") + "." : ""];
}
function settings(s) {
  const builds = s.devBuilds;
  el("switchingRow").hidden = s.switching === undefined;
  el("switching").checked = Boolean(s.switching);
  el("devBuildsRow").hidden = el("devTagRow").hidden = !builds;
  el("orderRow").hidden = !s.ordered;
  if (builds) {
    el("devBuilds").checked = builds.shown;
    el("devTag").checked = builds.tag;
    el("devTag").disabled = !builds.shown;
  }
  text("appsHint", counted(s.apps || 0, "app", "apps") + " and " + counted(s.packs || 0, "pack", "packs") + ". BetterIcon also looks by itself.");
  el("removedRow").hidden = !s.removedPacks;
  text("removedHint", counted(s.removedPacks || 0, "pack you took off the lists.", "packs you took off the lists."));
  el("folderRow").hidden = !s.folder;
  if (s.folder) {
    text("folderName", s.folder.name);
    text("folderHint", s.folder.hint);
    el("folderRow").title = s.folder.hint;
    el("addFolder").setAttribute("aria-label", s.folder.name);
  }
  beyondSettings(s.beyond);
  updateRow(s.updates);
  // A row is there only while it can do something, and a group only with a row.
  for (const group of document.querySelectorAll("#settings .options > section:not(#beyondSettings)"))
    group.hidden = [...group.querySelectorAll(".option")].every((row) => row.hidden);
}
// Icons beyond ArtCraft's apps: off until the switch is turned on, and then for the apps the user adds. The section is
// there only while it is on. Each added app has a row with Remove…, which uninstalls nothing.
function beyondSettings(beyond) {
  beyondOn = Boolean(beyond && beyond.on);
  el("beyondRow").hidden = !beyond;
  el("beyondSettings").hidden = !beyond || !beyond.on;
  if (!beyond) return;
  el("beyond").checked = beyond.on;
  const apps = beyond.apps || [];
  text("addedAppsCount", apps.length ? counted(apps.length, "app.", "apps.") : beyond.none || "None yet.");
  if (!apps.length) addedShown = false;
  el("showAdded").hidden = !apps.length;
  el("addedApps").hidden = !addedShown;
  text("showAdded", addedShown ? "Hide" : "Show");
  el("showAdded").setAttribute("aria-expanded", String(addedShown));
  // A row stays while its app does: the page is drawn again with every pack that arrives, and a new row would lose the
  // keyboard's place and a press that is under way. First the rows whose app is gone, then the new ones: moving a row would
  // take the focus from it too.
  // While there is work, as when an app is removed, no control has the focus: busyFrom gets it back afterwards.
  const list = el("addedApps"),
    held = (working ? busyFrom : document.activeElement)?.closest?.(".added-app"),
    wanted = new Set(apps.map((app) => app.key)),
    rows = new Map([...list.children].map((one) => [one.dataset.key, one]));
  if (held && !wanted.has(held.dataset.key)) {
    let next = held.nextElementSibling;
    while (next && !wanted.has(next.dataset.key)) next = next.nextElementSibling;
    if (!next) for (next = held.previousElementSibling; next && !wanted.has(next.dataset.key); ) next = next.previousElementSibling;
    const button = next?.querySelector("button") || el("addApp");
    if (working) busyFrom = button;
    else button.focus({ preventScroll: true });
  }
  for (const one of [...list.children]) if (!wanted.has(one.dataset.key)) one.remove();
  apps.forEach((app, place) => {
    const one = rows.get(app.key) || addedRow(app.key);
    nameRow(one, app.name);
    if (list.children[place] !== one) list.insertBefore(one, list.children[place] || null);
  });
}
// The added apps can be many. Their rows stay folded until they are asked for.
let addedShown = false;
function addedRow(key) {
  const row = make("div");
  row.className = "option added-app";
  row.dataset.key = key;
  const name = make("span"),
    remove = make("button", "Remove…");
  name.className = "option-name";
  remove.type = "button";
  remove.onclick = () => send("removeApp", { key });
  row.append(name, remove);
  return row;
}
function nameRow(row, title) {
  const name = row.querySelector(".option-name"),
    remove = row.querySelector("button");
  if (name.textContent === title) return;
  name.textContent = title;
  remove.setAttribute("aria-label", "Remove " + title + " from BetterIcon");
  remove.title = "BetterIcon leaves " + title + " alone again. Nothing is uninstalled.";
}
// BetterIcon's own updates: Update available beside the version while a newer release is offered.
function updateOffer(offer) {
  const shown = Boolean(offer && offer.offered);
  for (const id of ["updateNote", "settingsUpdateNote"]) {
    el(id).hidden = !shown;
    if (shown && el(id).title !== offer.tip) el(id).title = offer.tip;
  }
  el("manage").querySelector("footer").classList.toggle("update", shown);
}
// Their row in Settings: the switch, how things stand, and the button for the next step. Check now works while the checks
// are on. While a question is under way it says so, and another press adds none.
function updateRow(u) {
  el("updatesRow").hidden = !u;
  if (!u) return;
  el("checkUpdates").checked = u.on;
  el("checkUpdates").disabled = working;
  text("updatesHint", u.line || "");
  el("whatsNew").hidden = !u.version;
  el("checkNow").hidden = Boolean(u.version);
  text("checkNow", u.checking ? "Checking…" : "Check now");
  el("checkNow").disabled = working || !u.on || !u.checkable;
}
// ---- The feet ----
// The text and the buttons at the bottom of the window have one size for all three pages, in percent (Settings, Footer size).
// Where a window is too small for that they are as large as it allows, and no smaller than usual: the version takes its short
// form then, and the shortcut wraps.
const usualFoot = 100,
  foot = (page) => el(page).querySelector("footer"),
  versionText = (short) => (short ? "BetterIcon " : "Better Icon for ArtCraft version ") + model.version;
// A button is 40 pixels at 100%, with BetterIcon's icon of 28 in it or a drawing of 26. They lie in its middle on whole pixels
// at every size.
const footPicture = (percent) => Math.round((28 * percent) / 100);
const footButton = (percent) => footPicture(percent) + 2 * Math.round((6 * percent) / 100);
function sizeFoot(page, percent) {
  const { style, dataset } = foot(page),
    button = footButton(percent);
  if (dataset.size === String(percent)) return;
  dataset.size = percent;
  style.setProperty("--foot", percent / 100);
  style.setProperty("--button", button + "px");
  style.setProperty("--picture", footPicture(percent) + "px");
  style.setProperty("--glyph", button - 2 * Math.round((7 * percent) / 100) + "px");
}
// How wide words are at a size of the foot, and how high in so much room: measured apart from the page, since a foot that
// doesn't show has no size of its own.
const ruler = make("span");
ruler.id = "ruler";
ruler.setAttribute("aria-hidden", "true");
document.body.append(ruler);
function measured(words, pixels, room) {
  Object.assign(ruler.style, { fontSize: pixels + "px", maxWidth: room ? room + "px" : "none", whiteSpace: room ? "normal" : "nowrap" });
  text("ruler", words);
  return { width: ruler.scrollWidth, height: ruler.offsetHeight };
}
function fitFeet() {
  if (!model) return;
  fitLauncherFoot();
  fitManageFoot();
}
// The Launcher's foot has the chosen size where the shortcut stands whole beside the eye and the gear, in two lines at most,
// where there is room for a word or two of a result, and where a row of icons of the usual size stays above it.
function fitLauncherFoot() {
  const page = el("launcher"),
    { paddingTop, paddingBottom } = getComputedStyle(page),
    row = usualSize + 16 + (model.prefs.names ? 34 : 0),
    high = page.clientHeight - parseFloat(paddingTop) - parseFloat(paddingBottom) - row - 6,
    // Help steps aside in the narrowest Launcher, so the shortcut keeps room beside the eye and the gear. It is still in Manage
    // Icons and on the Settings page.
    narrow = (percent) => innerWidth <= 3.8 * percent;
  if (!page.clientWidth) return;
  let percent = footSize;
  for (; percent > usualFoot; percent -= 10) {
    const button = footButton(percent),
      room = page.clientWidth - 36 - 6 - (narrow(percent) ? 2 : 3) * (button + 8),
      pixels = (14 * percent) / 100,
      shortcut = measured(el("launcherShortcut").textContent, pixels, room);
    if (shortcut.width <= room && Math.max(button, shortcut.height) <= high && shortcut.height < 3.5 * pixels && measured("Launcher shortcut", pixels).width <= room) break;
  }
  sizeFoot("launcher", percent);
  foot("launcher").classList.toggle("narrow", narrow(percent));
}
// The foot of Manage Icons has it where the version fits beside the note and the four buttons, in its short form if the whole
// one doesn't. Settings, which is shown over Manage Icons, has the same size.
function fitManageFoot() {
  const note = !el("updateNote").hidden,
    fits = (short, percent) => {
      const part = percent / 100,
        beside = 4 * (footButton(percent) + 8) + (note ? measured(el("updateNote").textContent, 12 * part).width + 20 * part + 8 : 0);
      return measured(versionText(short), 14 * part).width + beside < el("popup").clientWidth - 16 - 48;
    };
  let percent = footSize;
  while (percent > usualFoot && !fits(true, percent)) percent -= 10;
  for (const page of ["manage", "settings"]) sizeFoot(page, percent);
  text("version", versionText(!fits(false, percent)));
  showBrand(footPicture(percent));
  fitSettingsFoot(percent, note);
}
// The words of the status line come first in the foot of Settings. In a larger one the version makes room for them, so that
// they stand in two lines at most, and for what stands beside it.
function fitSettingsFoot(percent, note) {
  const line = foot("settings"),
    version = el("settingsVersion"),
    fits = () => el("settingsStatus").offsetHeight < (3 * 14 * percent) / 100 && line.scrollWidth <= line.clientWidth;
  version.hidden = false;
  text("settingsVersion", versionText(note));
  if (percent <= usualFoot) return;
  if (!fits()) text("settingsVersion", versionText(true));
  if (!fits()) version.hidden = true;
}
// BetterIcon's own icon, in the pixels it has: the small one there is of each color, and where that is too small the large one
// that is in use (brand).
function showBrand(pixels) {
  const { color, variant } = model.prefs,
    small = model.brands[color + "_" + (variant === "auto" ? (model.dark ? "dark" : "light") : variant)],
    address = model.brand && pixels * devicePixelRatio > 32 ? iconURL(model.brand, pixels) : small,
    img = el("brand").firstElementChild;
  if (img.naturalWidth) changePicture(img, address);
  else if (img.getAttribute("src") !== address) img.src = address;
}
for (const page of ["launcher", "manage", "settings"]) new ResizeObserver(fitFeet).observe(el(page));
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
// Whether the system opens BetterIcon at login, in the place the app names (place): the menu bar, or the tray on Linux. The box shows
// what the system says. While macOS waits for the user to allow it, a note under the tabs says where, in both tabs.
function loginItem(login) {
  el("loginRow").hidden = !login;
  el("loginNotice").hidden = !login || !login.waiting;
  document.body.classList.toggle("hasLoginNote", Boolean(login && login.waiting));
  if (!login) return;
  const pane = login.pane || "System Settings > General > Login Items";
  el("openAtLogin").checked = login.on;
  text("loginHint", login.waiting ? "Waiting for you to allow BetterIcon in " + pane + "." : "");
  el("loginRow").title = el("loginHint").textContent || "Start BetterIcon in the " + (login.place || "menu bar") + " when you log in.";
  text("loginNoticeText", "BetterIcon opens at login once you allow it in " + pane + ".");
  el("loginNoticeText").title = el("loginNoticeText").textContent;
}
// Mac only: looking for apps goes on beside everything else. A folder can keep it waiting for as long as macOS asks the
// user about it, or a disk doesn't answer. It is named then, and can be skipped for this run. search is { on, slow: [{ id,
// name }], skipped: [{ id, name }] }.
function searchNotice(search) {
  const slow = search?.slow || [],
    skipped = search?.skipped || [],
    folders = slow.length ? slow : skipped,
    named = folders.map((folder) => folder.name).join(" and "),
    note = el("searchNotice"),
    button = el("searchAct");
  document.body.classList.toggle("hasSearchNote", folders.length > 0);
  if (!folders.length) {
    const held = note.contains(document.activeElement);
    note.hidden = true;
    if (held) keepFocus();
    return;
  }
  text("searchText", slow.length ? "Still looking for apps in " + named + ". macOS may be asking whether BetterIcon can open it." : "BetterIcon skipped " + named + ".");
  el("searchText").title = el("searchText").textContent;
  text("searchAct", slow.length ? (slow.length === 1 ? "Skip this folder" : "Skip these folders") : "Try again");
  button.title = slow.length ? "Go on without these apps until BetterIcon starts again or you choose Look now in Settings." : "Look for apps there again.";
  button.onclick = () => { for (const { id } of folders) send(slow.length ? "skipFolder" : "retryFolder", { id }); };
  note.hidden = false;
}
function megabytes(group) {
  const mb = group.bytes / 1e6,
    size = (mb < 10 ? mb.toFixed(1) : String(Math.round(mb))) + " MB";
  return group.known ? size : group.bytes ? "at least " + size : "size unknown";
}
// Mac only: a new installation offers once to download every app icon pack and every file type icon pack.
// The expanded packs are none of them: each is downloaded when it is chosen.
const offerGroups = [
  ["apps", "offerApps", "Standard app icon packs"],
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

// The bar appears only once an operation has lasted 150 ms, so a quick pack change finishes without it. It goes in the
// same frame as the update that usually follows.
let busyTimer = 0,
  // What had the focus as the work began. The page takes no input meanwhile, which takes the focus away.
  busyFrom = null,
  // Whether there was work since the status line was written.
  worked = false;
// light: a pack downloads, or BetterIcon only looks for something. The Launcher's apps can then be found and opened, and the
// tabs, Back and Escape lead there. All else waits, as everything does while icons change.
function busy(message, light) {
  if (message && !working) {
    closeMenu();
    closePackPicker();
    worked = true;
  }
  // Light work can become other work, while the user types.
  if (message && document.activeElement !== document.body) busyFrom = document.activeElement;
  working = Boolean(message);
  blocked = working && !light;

  clearTimeout(busyTimer);
  if (working) {
    el("busy").firstElementChild.textContent = message;
    if (el("busy").hidden) busyTimer = setTimeout(() => showBusy(true), 150);
  } else requestAnimationFrame(() => showBusy(false));
  for (const way of [el("launcher"), document.querySelector("nav"), el("settings")]) way.inert = blocked;
  for (const section of [...document.querySelectorAll("#launcher footer button, #settings > :not(header)"), el("manage"), el("offer"), el("loginNotice")])
    section.inert = working;
  for (const dialog of document.querySelectorAll("dialog[open]")) dialog.inert = working;
  if (working) {
    // The grid gets the keys back as soon as the work left is light. Whatever still waits can't take them.
    if (document.activeElement === document.body) busyFrom?.focus({ preventScroll: true });
    return;
  }
  for (const dialog of document.querySelectorAll("dialog")) dialog.inert = false;
  const from = busyFrom;
  busyFrom = null;
  if (from) keepFocus(from, from.closest("dialog") ? dialogFrom : null);
}
function showBusy(shown) {
  if (shown !== working) return;
  el("busy").hidden = !shown;
  if (model) showWork();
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
    row.dataset.craft = craft;
    const file = make("span", editorFiles[craft] || "Not assigned");
    file.id = "file-" + craft;
    const label = make("span", info.labels?.[craft] || craft);
    label.title = info.hints?.[craft] || label.textContent;
    // The buttons say whose they are: a list of 128 with one name each would tell nobody which is which.
    const choose = make("button", "Choose…");
    choose.type = "button";
    choose.title = "Pick an image for this. PNG, WebP, SVG and ICO work.";
    choose.setAttribute("aria-label", "Choose artwork for " + label.textContent);
    choose.setAttribute("aria-describedby", file.id);
    choose.onclick = () => send("pickAssignment", { craft });
    const clear = make("button", "Clear");
    clear.type = "button";
    clear.title = "Leave this out of the pack, so it keeps its own icon.";
    clear.setAttribute("aria-label", "Clear artwork for " + label.textContent);
    clear.disabled = !editorFiles[craft];
    clear.onclick = () => {
      send("clearAssignment", { craft });
      assignment(craft, "");
    };
    row.append(label, file, choose, clear);
    return row;
  });
  el("assignments").replaceChildren(...rows);
  el("findItem").value = "";
  el("assignedOnly").checked = false;
  narrowRows();
  openDialog("editor");
  el("packName").focus();
  el("packName").select();
}
function assignment(craft, name) {
  editorFiles[craft] = name || "";
  text("file-" + craft, name || "Not assigned");
  const [choose, clear] = rowButtons(el("file-" + craft).parentElement);
  // The button that was just pressed has nothing left to do: the keys go on beside it.
  const held = document.activeElement === clear;
  clear.disabled = !name;
  if (held && clear.disabled) focusRow(choose);
}
// The editor's list has 128 rows and more. What is typed above it, and the box beside that, leave out the rows that do not
// fit: they are hidden and stay in the pack. The keyboard reaches the list as one stop: the arrow keys go through it.
const rowButtons = (row) => [...row.querySelectorAll("button")];
const rowsShown = () => [...el("assignments").children].filter((row) => !row.hidden);
function narrowRows() {
  const wanted = el("findItem").value.trim().toLowerCase(),
    assigned = el("assignedOnly").checked;
  for (const row of el("assignments").children) {
    const { craft } = row.dataset;
    row.hidden = !(row.firstElementChild.textContent.toLowerCase().includes(wanted) || craft.toLowerCase() === wanted) || (assigned && !editorFiles[craft]);
  }
  const shown = rowsShown();
  text("noItems", shown.length ? "" : assigned && !wanted ? "Nothing has artwork yet." : "No app or file type fits.");
  el("noItems").hidden = shown.length > 0;
  el("assignments").hidden = !shown.length;
  stopAt(shown.length ? rowButtons(shown[0])[0] : null);
  el("assignments").scrollTop = 0;
}
// The one button of the list that Tab goes to.
function stopAt(button) {
  for (const other of el("assignments").querySelectorAll("button")) if (other.tabIndex !== -1) other.tabIndex = -1;
  if (button) button.tabIndex = 0;
}
function focusRow(button) {
  stopAt(button);
  button.focus();
}
el("assignments").addEventListener("focusin", (e) => { if (e.target.matches("button") && e.target.tabIndex === -1) stopAt(e.target); });
el("assignments").addEventListener("keydown", (e) => {
  const row = e.target.closest(".assignment"),
    shown = rowsShown(),
    at = shown.indexOf(row);
  if (at < 0 || e.altKey || e.ctrlKey || e.metaKey) return;
  const second = rowButtons(row).indexOf(e.target);
  let next = null;
  if (e.key === "ArrowDown") next = shown[Math.min(at + 1, shown.length - 1)];
  else if (e.key === "ArrowUp") next = shown[Math.max(at - 1, 0)];
  else if (e.key === "Home") next = shown[0];
  else if (e.key === "End") next = shown[shown.length - 1];
  else if (e.key === "ArrowLeft") focusRow(rowButtons(row)[0]);
  else if (e.key === "ArrowRight") {
    if (!rowButtons(row)[1].disabled) focusRow(rowButtons(row)[1]);
  } else return;
  // The same button of the other row, or its Choose… where there is nothing to clear.
  if (next) focusRow(rowButtons(next)[second === 1 && !rowButtons(next)[1].disabled ? 1 : 0]);
  e.preventDefault();
});
el("findItem").oninput = el("assignedOnly").onchange = narrowRows;
el("findItem").onkeydown = (e) => {
  // Return saves the pack from the fields above. Here it goes to the first row that fits.
  if (e.key === "Enter") {
    const first = rowsShown()[0];
    if (first) focusRow(rowButtons(first)[0]);
    e.preventDefault();
  } else if (e.key === "Escape" && el("findItem").value) {
    el("findItem").value = "";
    narrowRows();
    e.preventDefault();
    e.stopPropagation();
  } else if (e.key === "ArrowDown" && rowsShown().length) {
    focusRow(rowButtons(rowsShown()[0])[0]);
    e.preventDefault();
  }
};
// The shortcut as the Launcher's foot writes it out, and what the Settings page says of it.
function showShortcut(shortcut) {
  text("launcherShortcut", "Launcher shortcut · " + shortcut);
  text(
    "shortcutHint",
    shortcut.endsWith(" (unavailable)")
      ? shortcut.slice(0, -14) + " is not available right now. Change it to see why, or to choose another combination."
      : shortcut,
  );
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
// The name of one tile. An empty one stands for the app's own.
function rename(info) {
  el("rename").dataset.key = info.key;
  text("renameTitle", "Rename " + info.own);
  text("renameHint", "Only BetterIcon shows this name. Leave it empty to go back to " + info.own + ".");
  text("renameError", "");
  el("tileName").value = info.name;
  openDialog("rename");
  el("tileName").select();
}
function doneDialog(id) {
  if (el(id).open) el(id).close();
}
for (const id of ["editor", "hotkey", "rename", "update"]) {
  el(id).addEventListener("close", () => send("dialogClosed", { id }));
  el(id).querySelector("button[value=cancel]").onclick = () => doneDialog(id);
}
// While what a dialog holds is being saved, Escape leaves it open: when that fails, the dialog says why.
for (const id of ["editor", "hotkey"]) el(id).addEventListener("cancel", (e) => { if (working) e.preventDefault(); });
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
el("lookAgain").onclick = () => send("lookAgain");
el("switching").onchange = () => send("switching", { value: el("switching").checked });
el("addFolder").onclick = () => send("addFolder");
el("showRemoved").onclick = () => send("unhide");
el("showAdded").onclick = () => {
  addedShown = !addedShown;
  beyondSettings(model.settings.beyond);
};
el("devBuilds").onchange = () => send("devBuilds", { value: el("devBuilds").checked });
el("beyond").onchange = () => send("beyond", { value: el("beyond").checked });
el("addApp").onclick = () => send("addApp");
el("resetOrder").onclick = () => send("resetOrder");
el("devTag").onchange = () => send("devTag", { value: el("devTag").checked });
// The page repeats the status line of Manage Icons, which it covers.
new MutationObserver(() => {
  text("settingsStatus", el("status").textContent);
  fitFeet();
}).observe(el("status"), { childList: true, characterData: true, subtree: true });
text("settingsStatus", el("status").textContent);
el("packs").onclick = () => openPackPicker("apps");
el("packMenu").onclick = () => atEnd("packMenu", packActions());
el("fileMenu").onclick = () => atEnd("fileMenu", packActions("files"));
el("filePacks").onclick = () => openPackPicker("files");
el("packs").onchange = () => send("select", { id: el("packs").value, group: "apps" });
el("applyFiles").onclick = () => send("reviewFiles", { restore: model.filePack.default });

el("packs").oncontextmenu = (e) => {
  e.preventDefault();
  menu(packActions(), e.clientX, e.clientY);
};
el("filePacks").oncontextmenu = e => { e.preventDefault(); menu(packActions("files"), e.clientX, e.clientY); };

el("apply").onclick = () => send("review", { restore: model.pack.default });

el("names").onchange = () => send("names", { value: el("names").checked });
el("openAtLogin").onchange = () => send("openAtLogin", { value: el("openAtLogin").checked });
el("offerApps").onchange = el("offerFiles").onchange = () => offerButton();
el("offerDownload").onclick = () => send("downloadPacks", offerChoice());
el("offerLater").onclick = el("offerSlimLater").onclick = () => send("skipPacks");
el("offerChoose").onclick = () => requestTab("manage");
el("offerClose").onclick = () => send("closeDownloads");
el("loginSettings").onclick = el("loginSettingsSlim").onclick = () => send("openLoginSettings");
el("slider").onpointerdown = () => {
  sizing = sizeHeld = model ? model.prefs.size : 0;
  sizeBegins();
  sliderHeld = true;
  sizeDropped = false;
};
// A key that is held changes the size many times a second. What it comes to is saved once it is let go, as after a drag.
let sizeKeyHeld = false;
el("slider").onkeydown = (e) => {
  if (e.key !== "Escape" && e.key !== "Tab") sizeBegins();
  sizeKeyHeld = e.repeat;
};
el("slider").onkeyup = el("slider").onblur = () => {
  if (!sliderHeld && !zoomTimer) sizing = 0;
  if (!sizeKeyHeld) return;
  sizeKeyHeld = false;
  if (sizeSaved !== model.prefs.size) saveSize(model.prefs.size);
};
el("slider").oninput = () => {
  if (sizeDropped) {
    el("slider").value = model.prefs.size;
    return;
  }
  size(el("slider").value);
  if (sizing || sizeKeyHeld) sizing = model.prefs.size;
};
el("slider").onchange = () => {
  if (sizeDropped) el("slider").value = model.prefs.size;
  else if (!sizeKeyHeld) saveSize(+el("slider").value);
};
// The change comes after the button is let go.
for (const released of ["pointerup", "pointercancel", "blur"])
  window.addEventListener(released, () =>
    setTimeout(() => {
      if (!zoomTimer) sizing = 0;
      const held = sliderHeld;
      sliderHeld = sizeDropped = false;
      // Reset comes or goes once the slider is let go.
      if (held && model) size(model.prefs.size);
    }),
  );
// The change is made for good once anything beside the size row is used.
for (const elsewhere of ["pointerdown", "focusin"])
  document.addEventListener(elsewhere, (e) => { if (!el("slider").parentElement.contains(e.target)) endSize(); }, true);
// ---- Footer size, on the Settings page ----
// The size that is shown, the one that was saved last, and whether the app has yet to tell of that: its states until then are
// from before.
let footSize = usualFoot,
  footSaved = usualFoot,
  footSent = false,
  // As with the icon size: the size from before the change that is being made, which Escape goes back to, and the one the
  // slider was taken at while it is held. 0 while there is none. footDropped: Escape has given that drag up. footKey: a key is
  // held that changes the size.
  footBefore = 0,
  footHeld = 0,
  footDropped = false,
  footKey = false;
function takeFootSize(told) {
  if (told === footSaved) footSent = false;
  else if (!footSent && footSize === footSaved) footSize = footSaved = told;
  showFootSize();
}
function showFootSize() {
  const slider = el("footerSize"),
    words = footSize + "%";
  if (+slider.value !== footSize) slider.value = footSize;
  slider.style.setProperty("--fraction", (footSize - slider.min) / (slider.max - slider.min) * 100 + "%");
  slider.setAttribute("aria-valuetext", words);
  text("footerHint", "The text and buttons at the bottom of the window: " + words);
  fitFeet();
}
// It is saved once: when the slider is let go, or the key.
function saveFootSize() {
  if (footHeld || footKey || footSize === footSaved) return;
  footSaved = footSize;
  footSent = true;
  send("footerSize", { value: footSize });
}
// Escape, as giveUpSize.
function giveUpFootSize() {
  const before = footHeld || footBefore;
  if (!before || (!footHeld && before === footSize)) return false;
  if (before === footBefore) footBefore = 0;
  footDropped = Boolean(footHeld);
  footSize = before;
  showFootSize();
  saveFootSize();
  return true;
}
el("footerSize").onpointerdown = () => {
  footBefore ||= footSize;
  footHeld = footSize;
  footDropped = false;
};
el("footerSize").onkeydown = (e) => {
  if (e.key === "Escape" || e.key === "Tab") return;
  footBefore ||= footSize;
  footKey = true;
};
el("footerSize").oninput = () => {
  if (!footDropped) footSize = +el("footerSize").value;
  showFootSize();
};
// Assistive technology changes it with neither.
el("footerSize").onchange = saveFootSize;
el("footerSize").onkeyup = el("footerSize").onblur = () => {
  footKey = false;
  saveFootSize();
};
// What the slider comes to when it is let go comes after the button.
for (const released of ["pointerup", "pointercancel", "blur"])
  window.addEventListener(released, () =>
    setTimeout(() => {
      footHeld = 0;
      footDropped = false;
      saveFootSize();
    }),
  );
for (const elsewhere of ["pointerdown", "focusin"])
  document.addEventListener(elsewhere, (e) => { if (e.target !== el("footerSize")) footBefore = 0; }, true);
el("exact").onfocus = () => el("exact").select();
el("exact").onblur = () => {
  if (!model || el("exact").value === String(model.prefs.size)) return;
  // What does not count as a size gives way to the one there is.
  saveSize(/^\d+$/.test(el("exact").value) ? Math.max(24, Math.min(model.maxSize, +el("exact").value)) : model.prefs.size);
};
el("exact").onkeydown = (e) => {
  // Return is the user's word for this size.
  if (e.key === "Enter") {
    el("exact").blur();
    endSize();
  }
  // What was typed goes first. With nothing typed, Escape is the page's.
  if (e.key === "Escape" && el("exact").value !== String(model.prefs.size)) {
    sizeShown = String(model.prefs.size);
    el("exact").value = sizeShown;
    el("exact").select();
    e.preventDefault();
    e.stopPropagation();
  }
};
el("reset").onclick = () => {
  sizeBegins();
  saveSize(usualSize);
};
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
el("rename").querySelector("form").onsubmit = (e) => {
  e.preventDefault();
  askLauncher("nameApp", { key: el("rename").dataset.key, name: el("tileName").value });
};
document.addEventListener("pointerdown", (e) => {
  document.body.classList.remove("tabbed");
  if (!el("menu").hidden && !el("menu").contains(e.target)) closeMenu();
});
// Whether the keyboard is what moves through the page. The Launcher's grid has the focus from the start, and shows it only then.
document.addEventListener("keydown", (e) => { if (e.code === "Tab") document.body.classList.add("tabbed"); }, true);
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
// Where a key leads in an open menu, by the places of its items: the one it is at, how many there are, and whether all but the first
// stand in pairs. Up and Down then stay in their column, and go round by way of the first item. Left and Right lead across.
function menuPlace(key, at, count, pairs) {
  if (key === "Home") return 0;
  if (key === "End") return count - 1;
  const step = pairs && at > 0 ? 2 : 1;
  if (key === "ArrowDown") return at + step < count ? at + step : 0;
  if (key === "ArrowUp") return at === 0 ? count - (pairs ? 2 : 1) : at < 0 ? count - 1 : Math.max(at - step, 0);
  if (pairs && at > 0 && (key === "ArrowLeft" || key === "ArrowRight")) return at % 2 ? at + 1 : at - 1;
}
document.addEventListener("keydown", (e) => {
  if (activeDialog() || blocked || !model || !el("packOptions").hidden) return;
  if (!el("menu").hidden) {
    if (e.key === "Escape") {
      closeMenu();
      e.preventDefault();
    }
    // Tab leaves the menu, and goes on from the button it was opened with. WebKitGTK has no name for Tab with Shift.
    if (e.code === "Tab") closeMenu();
    const choices = [...el("menu").querySelectorAll("button:enabled")],
      next = choices[menuPlace(e.key, choices.indexOf(document.activeElement), choices.length, el("menu").classList.contains("pairs"))];
    if (next) {
      focusItem(next);
      e.preventDefault();
    }
    return;
  }
  // Escape takes back the size that is being chosen, and leaves everything else to the next press.
  if (e.key === "Escape" && (giveUpSize() || giveUpFootSize())) {
    e.preventDefault();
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
  // The arrows and the menu key are the grid's wherever the keys were, and take them there: Return then opens the app that
  // is lit, and not the button that had them.
  if (id === "apps" && (e.key.startsWith("Arrow") || e.key === "ContextMenu" || (e.key === "F10" && e.shiftKey))) el("apps").focus({ preventScroll: true });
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
    if (tiles.length !== items.length || items.some((item, n) => tiles[n].dataset.key !== item.id)) grid(id, items);
    tellSelected(id);
    el(id).children[i].scrollIntoView({ block: "nearest", inline: "nearest" });
  } else if (page !== "launcher") return;
  else if (e.key === "Enter" && i >= 0) openApp(items[i], e.shiftKey);
  else if (e.key === "Escape" && !prefix) send("hide");
  // A name does not begin with a space, and all apps would be gone for it.
  else if (e.key === " " && !prefix) {}
  else if (
    e.key === "Escape" ||
    e.key === "Backspace" ||
    (e.key.length === 1 && !e.metaKey && !e.ctrlKey && !e.altKey)
  ) {
    forgetResult();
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
  zoomTimer = 0,
  // The wheel began the change, which ends with it.
  zoomAlone = false;
// Control or Command with the wheel changes the icon size over the Launcher and anywhere in Manage Icons. A pack list
// and a menu are outside both pages and keep the wheel while they are open.
function zoom(e) {
  if (!(e.ctrlKey || e.metaKey) || !el("menu").hidden || !el("packOptions").hidden) return;
  e.preventDefault();
  if (working || Date.now() - zoomAt < 65 || !e.deltaY) return;
  zoomAt = Date.now();
  // As while the slider is dragged, the grid follows at once. The size is saved, and the artwork drawn at it, once
  // the wheel has stopped.
  if (!sizeBefore) zoomAlone = true;
  sizeBegins();
  size(Math.min(model.maxSize, Math.max(24, model.prefs.size + (e.deltaY < 0 ? 8 : -8))));
  sizing = model.prefs.size;
  clearTimeout(zoomTimer);
  zoomTimer = setTimeout(() => {
    zoomTimer = sizing = 0;
    saveSize(model.prefs.size);
    if (zoomAlone) endSize();
    zoomAlone = false;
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

  packPreview,
  reset,
  tab,
  busy,
  editor,
  assignment,
  hotkey,
  rename,
  keyStatus: (message, shortcut) => {
    text("keyStatus", message);
    showShortcut(shortcut);
    fitFeet();
  },
  doneDialog,
  updateDialog,
  // How the search for apps goes, between two updates of everything.
  search: (state) => {
    if (!model) return;
    model.search = state;
    searchNotice(state);
  },
  showError: (id, message) => {
    text(id, message);
    // What was begun on the Launcher can fail without a new state of the app.
    if (id === "status") tellResult(message);
  },
};
tab("launcher", false);
send("ready");
