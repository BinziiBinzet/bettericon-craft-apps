"use strict";

// The two pack lists of Manage Icons. Closed, each is a button that shows the chosen pack. Opened (packOptions), it is a menu
// in place of one long list: the original icons, the user's own packs, and the creators, each with a menu of their packs, which
// opens beside it.

let packAnchor, hoverRow, hoverTimer, hoverToken = 0;
// The letters that were typed in the open list, and when the last one was. What follows it within a second goes on with them.
let typed = "", typedAt = -1000;
const typing = () => performance.now() - typedAt < 1000;
// Where the pointer is in the open list while it makes the choice, where it rests while the keys do, where it last was
// anywhere on the page, and when a key was last pressed.
let pointerPosition, pointerRested, pointerLast, keyedAt = -1000;
// The row the pointer has come to, the timer that opens a creator's packs once it has rested there, where the pointer was on
// that creator's row last, and the timer for a pointer that stops on its way to those packs.
let restRow, restTimer, restPlace, wayTimer;
// Whether the creators' packs open to the right of the list, as those of the list at the left do, and how wide the two menus
// can be together.
let opensRight, bothWide;
// While a list is open: the strip of each row whose preview came, and whether one has been shown. A row seen before
// then needs no lookup, and once a preview is showing the next row waits 60 ms instead of 180.
let previewURLs = new Map(), previewShown = false;
const previewKey = row => row.dataset.group + "\n" + row.dataset.id;

// The default pack keeps each app's own icons. In the file type list it keeps each file type's own.
function packTitle(pack, group) {
  return group === "files" && pack.default ? "Original file icons" : pack.title;
}
const inUse = (pack, group) => pack.status !== "Download" && model.applied?.[group] === pack.id;
// What a list says of a pack. In use is the one that was last applied. The closed list says only what matters for the pack
// it shows. The open one also says which packs are on this computer and which are not, and which have come since it was last
// open (fresh).
function packState(pack, group, open = false) {
  if (pack.status === "Update available" || pack.status === "No longer offered") return pack.status;
  if (inUse(pack, group)) return "In use";
  if (open && pack.fresh && pack.status === "Download") return "New";
  return pack.status === "Download" || (open && pack.status === "Downloaded") ? pack.status : "";
}
const inList = (pack, group) => (group === "files" ? pack.canFiles : pack.canApps);
// The name of a pack of the user's own stands on a field of the theme's accent. In words that is this.
const ownPack = "your own pack";
function setPackButtons(state) {
  for (const [key, pack, group] of [["packs", state.pack, "apps"], ["filePacks", state.filePack, "files"]]) {
    const button = el(key), label = document.createElement("span"), status = document.createElement("span");
    button.value = pack.id;
    const row = state.packs.find(item => item.id === pack.id) || pack;
    // A long name ends in an ellipsis. What is said of the pack stays whole.
    const said = packState(row, group);
    label.textContent = packTitle(row, group);
    label.className = row.personal ? "own" : "";
    status.textContent = said ? "  ·  " + said : "";
    status.className = "pack-status";
    button.title = label.textContent + (row.personal ? "  ·  " + ownPack : "") + status.textContent + "\n" + (group === "files"
      ? "The icons your files get from Apply file icons. Click to choose another pack; hover a name to see sample icons."
      : "The icons your apps get from Apply icons. Click to choose another pack; hover a name to see sample icons.");
    // A dot while the list has packs, or updates, that have come since it was last open.
    const fresh = state.packs.some(item => item.fresh && inList(item, group));
    button.classList.toggle("fresh", fresh);
    if (fresh) button.setAttribute("aria-describedby", "freshPacks"); else button.removeAttribute("aria-describedby");
    // Made anew only when it says something else: a click on the name goes to what was pressed.
    if ([label, status].some((part, n) => !button.children[n]?.isEqualNode(part))) button.replaceChildren(label, status);
  }
}

// ---- What stands in the open list ----
// Its rows are those of packs (data-id), and those of creators, who have a menu of their own. All of them are there while the
// list is open, also those of the menus that don't show.
const menuRows = menu => [...menu.querySelectorAll('[role^="menuitem"]')];
const packsOf = row => document.getElementById(row.getAttribute("aria-controls"));
const creatorOf = menu => el("packOptions").querySelector(`[aria-controls="${menu.id}"]`);
// The creator whose packs show.
const shownCreator = () => el("packOptions").querySelector('[aria-expanded="true"]');
// A row has a name, and at its right what there is to say of it.
function menuRow(role, name) {
  const row = make("div");
  row.setAttribute("role", role);
  row.tabIndex = -1;
  row.append(make("span", name), make("span"));
  return row;
}
function packRow(pack, name, group) {
  const row = menuRow("menuitemradio", name);
  row.setAttribute("aria-checked", String(packAnchor.value === pack.id));
  if (pack.personal) row.firstChild.className = "own";
  row.dataset.id = pack.id;
  // The file type list previews a pack's file artwork, not its app icons.
  row.dataset.group = group;
  row.dataset.fresh = String(Boolean(pack.fresh));
  row.onclick = () => {
    closePackPicker(true);
    send("select", { id: pack.id, group });
  };
  return row;
}
// Between two parts that have rows is a line.
function packMenu(name, ...parts) {
  const menu = make("div");
  menu.className = "packs";
  menu.tabIndex = -1;
  menu.setAttribute("role", "menu");
  menu.setAttribute("aria-label", name);
  for (const rows of parts) if (rows.length) menu.append(...(menu.children.length ? [make("hr")] : []), ...rows);
  return menu;
}
// The list itself, and after it the menu of each creator. Creators with a single pack share the last of them. The packs of so few
// stand in the list.
const fewCreators = 3;
function packMenus(packs, group) {
  const { compare } = new Intl.Collator(undefined, { sensitivity: "base", numeric: true }),
    title = pack => packTitle(pack, group),
    rows = (some, name) => [...some].sort((one, other) => compare(name(one), name(other))).map(pack => packRow(pack, name(pack), group)),
    creators = new Map(), menus = [];
  for (const pack of packs.filter(one => !one.default && !one.personal)) {
    // A name in other letters is the same creator's. A pack without one stands for itself.
    const key = pack.author.toLowerCase() || pack.id;
    creators.set(key, [...(creators.get(key) || []), pack]);
  }
  const creator = (name, ...parts) => {
    const row = menuRow("menuitem", name), menu = packMenu(name, ...parts);
    menu.id = "creator-" + menus.push(menu);
    menu.hidden = true;
    row.setAttribute("aria-haspopup", "menu");
    row.setAttribute("aria-expanded", "false");
    row.setAttribute("aria-controls", menu.id);
    // Assistive technology presses without a pointer. The keys then go in, as with Return.
    row.onclick = e => (e.detail ? showPacks(row) : goToRow(firstRow(menu)));
    return row;
  };
  const all = [...creators.values()], single = all.filter(theirs => theirs.length === 1).flat(),
    // Under a creator's name a pack needs only its own. The expanded ones follow the others.
    last = all.filter(theirs => theirs.length > 1).sort(([one], [other]) => compare(one.author, other.author)).map(theirs =>
      creator(theirs[0].author, ...[false, true].map(expanded => rows(theirs.filter(pack => Boolean(pack.expanded) === expanded), pack => pack.name))));
  last.push(...(single.length > fewCreators ? [creator("More creators", rows(single, title))] : rows(single, title)));
  return [packMenu(group === "files" ? "File type icon packs" : "App icon packs", rows(packs.filter(pack => pack.default), title), rows(packs.filter(pack => pack.personal), title), last), ...menus];
}
// What the rows say follows the app: a pack that has just arrived says so. The rows stay, and with them the choice and the
// place each menu is scrolled to.
function refreshPackRows() {
  const list = el("packOptions");
  if (list.hidden) return;
  const known = new Map(model.packs.map(pack => [pack.id, pack]));
  for (const row of list.querySelectorAll("[data-id]")) {
    const pack = known.get(row.dataset.id), { group } = row.dataset;
    if (!pack) continue;
    // What was new when the list opened stays so while it is open.
    describeRow(row, packState({ ...pack, fresh: row.dataset.fresh === "true" }, group, true), pack.personal && ownPack);
    row.dataset.preview = String(group === "files" ? pack.hasFilePreview : pack.hasPreview);
  }
  // A creator's row says what there is to know of the packs before one sees them, or how many they are.
  for (const row of list.querySelectorAll("[aria-controls]")) {
    const theirs = menuRows(packsOf(row)), count = counted(theirs.length, "pack", "packs"),
      used = theirs.some(one => known.has(one.dataset.id) && inUse(known.get(one.dataset.id), one.dataset.group)),
      news = ["New", "Update available"].filter(word => theirs.some(one => one.lastChild.textContent === word));
    const said = [...(used ? ["In use"] : []), ...news].join(" · ");
    describeRow(row, said || count, said && count);
  }
  for (const menu of list.children) tellCut(menu);
}
// Assistive technology hears in words what the others see by the color or by looking on.
function describeRow(row, said, ...more) {
  const [name, state] = row.children, words = [name.textContent, ...more, said].filter(Boolean).join(", ");
  if (state.textContent !== said) state.textContent = said;
  if (row.getAttribute("aria-label") !== words) row.setAttribute("aria-label", words);
}
// A name that ends in an ellipsis is told whole where the pointer rests, and so is what the color says.
function tellCut(menu) {
  if (!menu.hidden) for (const row of menuRows(menu)) {
    const name = row.firstChild, tip = name.className ? name.textContent + "  ·  " + ownPack : name.scrollWidth > name.clientWidth ? name.textContent : "";
    if (row.title !== tip) row.title = tip;
  }
}

// ---- Where the menus and the samples stand ----
// All of it is inside the window. The list lines up with its button and opens the creators' packs towards the other side of the
// window, and the sample icons stand beyond them, so that they cover neither menu. sampleWide: how wide the samples are, and how
// small they get beside long names where the window is smaller than usual and the two menus have less than menusWide.
const menuEdge = 8, menuSeam = 3, sampleGap = 5, menusWide = 590, sampleWide = { apps: [250, 180], files: [214, 145] };
// As wide as the widest row asks for, between these widths, and as high as the rows, up to high. Then it scrolls. It stays as
// wide while it is open, whatever its rows say by then.
function sizeMenu(menu, least, most, high) {
  Object.assign(menu.style, { width: "", minWidth: least + "px", maxWidth: most + "px", maxHeight: high + "px" });
  menu.classList.remove("scrolls");
  menu.classList.toggle("scrolls", menu.scrollHeight > menu.clientHeight + 1);
  menu.style.width = Math.ceil(menu.getBoundingClientRect().width) + "px";
  return menu.getBoundingClientRect();
}
function placeList(menu, group) {
  const box = packAnchor.getBoundingClientRect(), below = innerHeight - box.bottom - menuSeam - menuEdge, above = box.top - menuSeam - menuEdge;
  opensRight = box.left + box.right < innerWidth;
  // The list goes by what the two menus have beside whole samples. The packs of a creator can take more in a small window: the names of
  // many differ only at their end. In a narrow page, as with a system's large text, the samples give way first.
  const room = (opensRight ? innerWidth - box.left : box.right) - menuEdge, [whole, least] = sampleWide[group], wide = Math.max(room - whole - sampleGap, Math.min(room, 400));
  bothWide = Math.max(wide, Math.min(room - least - sampleGap, menusWide));
  // Under its button, or over it where not all rows have room below and there is more above.
  const up = sizeMenu(menu, 0, wide, innerHeight).height > below && above > below;
  // It is as wide as its button where the packs of a creator have room beside that. Otherwise it gets less than half: only what
  // is said of the creators takes more, and a long name of the user's own ends in an ellipsis.
  const creators = menuRows(menu).filter(packsOf).map(row => row.firstChild.offsetWidth + row.lastChild.offsetWidth + 54),
    most = Math.min(Math.max(wide / 2, wide - 215), Math.max(wide * 0.46, ...creators));
  sizeMenu(menu, Math.min(most, Math.max(170, Math.min(box.width, 360, wide - 345))), most, up ? above : below);
  Object.assign(menu.style, { left: opensRight ? box.left + "px" : "auto", right: opensRight ? "auto" : innerWidth - box.right + "px",
    top: up ? "auto" : box.bottom + menuSeam + "px", bottom: up ? innerHeight - box.top + menuSeam + "px" : "auto" });
}
// A creator's packs beside the list, the first one beside the creator, and with the chosen one in view.
function showPacks(row) {
  if (row === shownCreator()) return;
  hidePacks();
  const menu = packsOf(row), list = row.parentElement.getBoundingClientRect(), box = row.getBoundingClientRect(), chosen = menu.querySelector('[aria-checked="true"]');
  row.setAttribute("aria-expanded", "true");
  menu.hidden = false;
  const { width, height } = sizeMenu(menu, 0, Math.min(480, bothWide - list.width + menuSeam), innerHeight - 2 * menuEdge);
  menu.style.left = (opensRight ? Math.min(list.right - menuSeam, innerWidth - menuEdge - width) : Math.max(list.left + menuSeam - width, menuEdge)) + "px";
  menu.style.top = Math.max(menuEdge, Math.min(box.top - 5, innerHeight - menuEdge - height)) + "px";
  menu.scrollTop = 0;
  if (chosen) showItem(chosen, true);
  tellCut(menu);
}
function hidePacks() {
  const row = shownCreator();
  if (!row) return;
  row.setAttribute("aria-expanded", "false");
  packsOf(row).hidden = true;
}

// ---- The choice ----
// The one row Return takes: it alone is filled, and it has the keys, which tells assistive technology of it. The packs of a
// creator don't stay beside another row of the list.
function chooseRow(row) {
  const creator = shownCreator();
  if (creator && creator !== row && creator.parentElement === row.parentElement) hidePacks();
  el("packOptions").querySelector(".choice")?.classList.remove("choice");
  row.classList.add("choice");
  row.focus({preventScroll: true});
}
// To a row that can be out of view, or in a menu that doesn't show.
function goToRow(row, middle = false) {
  const creator = creatorOf(row.parentElement);
  if (creator) showPacks(creator);
  chooseRow(row);
  showItem(row, middle);
}
// Where the keys come into a menu: at the chosen pack, or at the first one.
const firstRow = menu => menu.querySelector('[aria-checked="true"]') || menuRows(menu)[0];
// keep leaves the shown strip in place, for one that will take its place at once.
function clearPackHover(keep = false) {
  clearTimeout(hoverTimer);
  hoverToken++;
  hoverRow = null;
  if (keep) return;
  const image = el("hoverPreview");
  image.onload = null;
  el("packHover").hidden = true;
  image.removeAttribute("src");
}
// The row that a typed letter goes to: the next one whose name begins with it, and after the last one the first again. Letters that are
// typed quickly are the beginning of one name.
function typedRow(rows, at, letter) {
  const next = (begin, from) => [...rows.slice(from), ...rows.slice(0, from)].find((row) => row.firstChild.textContent.toLowerCase().startsWith(begin));
  typed = typing() ? typed + letter : letter;
  typedAt = performance.now();
  return (typed.length > 1 && next(typed, at)) || next((typed = letter), at + 1);
}
// The keys go back to the button with focus, and wherever the list had them until now.
function closePackPicker(focus = false) {
  const list = document.getElementById("packOptions");
  if (!list || list.hidden) return;
  const held = list.contains(document.activeElement);
  leaveRow();
  list.hidden = true;
  clearPackHover();
  previewURLs = new Map();
  previewShown = false;
  pointerPosition = pointerRested = null;
  packAnchor.setAttribute("aria-expanded", "false");
  if (focus || held) packAnchor.focus({preventScroll: true});
}
function requestPackPreview(row) {
  if (row === hoverRow) return;
  const known = row && row.dataset.preview === "true" ? previewURLs.get(previewKey(row)) : undefined;
  // A strip seen before takes the last one's place at once. Otherwise the last row's artwork never stands beside this
  // row, and goes as the pointer arrives.
  clearPackHover(Boolean(known) && previewShown);
  if (!row) return;
  hoverRow = row;
  if (row.dataset.preview !== "true") return;
  const token = hoverToken;
  if (known && previewShown) { packPreview(row.dataset.id, token, known); return; }
  hoverTimer = setTimeout(() => known ? packPreview(row.dataset.id, token, known)
    : send("previewPack", { id: row.dataset.id, token, group: row.dataset.group }), previewShown ? 60 : 180);
}
function packPreview(id, token, url) {
  if (token !== hoverToken || !hoverRow || hoverRow.dataset.id !== id || el("packOptions").hidden) return;
  previewURLs.set(previewKey(hoverRow), url);
  const image = el("hoverPreview"), card = el("packHover");
  image.onload = () => {
    if (token !== hoverToken || !hoverRow || !image.naturalWidth) return;
    const menu = hoverRow.parentElement.getBoundingClientRect(), room = (opensRight ? innerWidth - menu.right : menu.left) - sampleGap - menuEdge;
    // Where there is hardly any room beside the menu it shows no samples.
    if (room < 100) return;
    previewShown = true;
    // A strip is at most 204 by 64. An app pack's square preview is 240 by 240, and the box takes its size.
    card.classList.toggle("square", image.naturalHeight > 64);
    const author = model.packs.find(item => item.id === id)?.author;
    el("hoverCredit").textContent = author ? "Created by " + author : "";
    card.style.maxWidth = room + "px";
    card.hidden = false;
    card.style.left = (opensRight ? menu.right + sampleGap : menu.left - sampleGap - card.offsetWidth) + "px";
    card.style.top = Math.max(menuEdge, Math.min(hoverRow.getBoundingClientRect().top, innerHeight - card.offsetHeight - menuEdge)) + "px";
  };
  // The same address again raises no load event.
  if (image.getAttribute("src") === url && image.complete && image.naturalWidth) image.onload();
  else image.src = url;
}
// It opens where the user is: at the chosen pack, or at its creator.
function openPackPicker(group) {
  const anchor = el(group === "files" ? "filePacks" : "packs"), list = el("packOptions");
  if (packAnchor === anchor && !list.hidden) { closePackPicker(true); return; }
  closePackPicker();
  closeMenu();
  packAnchor = anchor;
  const packs = model.packs.filter(pack => inList(pack, group));
  if (!packs.length) return;
  list.replaceChildren(...packMenus(packs, group));
  list.hidden = false;
  refreshPackRows();
  if (packs.some(pack => pack.fresh)) send("packsSeen", { group });
  const menu = list.firstChild, chosen = list.querySelector('[aria-checked="true"]'), creator = chosen && creatorOf(chosen.parentElement);
  creator?.classList.add("chosen");
  placeList(menu, group);
  tellCut(menu);
  anchor.setAttribute("aria-expanded", "true");
  // A list that opens under a resting pointer keeps the pack in use as its choice until the pointer moves.
  pointerRested = pointerLast || [-1, -1];
  goToRow(creator || chosen || firstRow(menu), true);
}
// The pointer rests on no creator any more.
function leaveRow() {
  clearTimeout(restTimer);
  clearTimeout(wayTimer);
  restRow = restPlace = null;
}
document.addEventListener("DOMContentLoaded", () => {
  const list = el("packOptions");
  const rowAt = (x, y) => {
    const node = document.elementFromPoint(x, y)?.closest('[role^="menuitem"]');
    return node && list.contains(node) ? node : null;
  };
  // The row under the pointer is the one Return takes and the one previewed, also when the list scrolls under it. A creator's
  // packs open once the pointer has rested there for a moment, and sooner where those of another one have just been seen.
  const takeRow = () => {
    clearTimeout(wayTimer);
    const row = rowAt(...pointerPosition), creator = row && packsOf(row) ? row : null, wait = shownCreator() ? 60 : 160;
    if (row) chooseRow(row);
    requestPackPreview(row);
    restPlace = creator && pointerPosition;
    if (row === restRow) return;
    clearTimeout(restTimer);
    restRow = row;
    if (creator) restTimer = setTimeout(showPacks, wait, creator);
  };
  // From a creator to the packs beside it the pointer crosses the rows of others. It is on its way there while it is between
  // its last place on the creator's row and that whole menu.
  const onTheWay = (row, x, y) => {
    const creator = shownCreator();
    if (!creator || !restPlace || !row || row === creator || row.parentElement !== creator.parentElement) return false;
    const box = packsOf(creator).getBoundingClientRect(), [fromX, fromY] = restPlace, part = (x - fromX) / ((opensRight ? box.left : box.right) - fromX);
    return part > 0 && y > fromY + (box.top - fromY) * part - 4 && y < fromY + (box.bottom - fromY) * part + 4;
  };
  document.addEventListener("pointermove", e => { pointerLast = [e.clientX, e.clientY]; }, {capture: true, passive: true});
  for (const type of ["keydown", "keyup"]) document.addEventListener(type, () => { keyedAt = performance.now(); }, true);
  // WebKit also reports a pointer that rests, when the list opens or a key scrolls it under the pointer: where the pointer
  // was, or soon after the key where the page had not seen it yet.
  const rests = e => pointerRested && ((pointerRested[0] === e.clientX && pointerRested[1] === e.clientY) || (e.isTrusted && performance.now() - keyedAt < 250));
  const heard = e => { pointerRested = null; pointerPosition = [e.clientX, e.clientY]; };
  list.onpointermove = e => {
    if (rests(e)) { pointerRested = [e.clientX, e.clientY]; return; }
    heard(e);
    clearTimeout(wayTimer);
    // Where it stops on its way it has come to the row that is there.
    if (onTheWay(rowAt(...pointerPosition), ...pointerPosition)) wayTimer = setTimeout(takeRow, 300);
    else takeRow();
  };
  list.onpointerover = list.onpointermove;
  // A pointer that rests leaves too, where the packs of a creator close under it. While the keys make the choice that changes
  // nothing.
  list.onpointerleave = () => {
    if (!pointerPosition) return;
    pointerPosition = null;
    leaveRow();
    clearPackHover();
  };
  list.addEventListener("scroll", () => { if (pointerPosition) takeRow(); }, true);
  // A press and the wheel are the pointer's, also right after a key and where it rested: the row that is pressed, or that the
  // wheel brings under the pointer, is the choice.
  list.onpointerdown = e => { heard(e); takeRow(); };
  list.addEventListener("wheel", heard, {passive: true});
  list.onkeydown = e => {
    const row = list.querySelector(".choice"), menu = row.parentElement, packs = packsOf(row);
    const rows = menuRows(menu), at = rows.indexOf(row), screen = Math.max(1, Math.floor(menu.clientHeight / row.offsetHeight) - 1);
    // Out of a creator's packs, back to the creator.
    const back = () => { const creator = shownCreator(); hidePacks(); return creator; };
    let next;
    // WebKitGTK has no name for Tab with Shift.
    if (e.code === "Tab") { closePackPicker(true); return; }
    if (e.key === "Escape") { if (!(next = back())) closePackPicker(true); }
    // Held down, Space goes into a creator's packs and chooses none of them, as Return does.
    else if (e.key === "Enter" || (e.key === " " && !typing())) { if (packs) next = firstRow(packs); else if (!e.repeat) row.click(); }
    // The same two keys where the packs open to the left. They do nothing where there are none to go to or to leave.
    else if (e.key === "ArrowRight") next = packs && firstRow(packs);
    else if (e.key === "ArrowLeft") next = back();
    else if (e.key === "Home") next = rows[0];
    else if (e.key === "End") next = rows.at(-1);
    else if (e.key === "ArrowDown") next = rows[at + 1] || row;
    else if (e.key === "ArrowUp") next = rows[at - 1] || row;
    else if (e.key === "PageDown") next = rows[Math.min(at + screen, rows.length - 1)];
    else if (e.key === "PageUp") next = rows[Math.max(at - screen, 0)];
    else if (e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) next = typedRow(rows, at, e.key.toLowerCase());
    else return;
    e.preventDefault();
    e.stopPropagation();
    if (next) {
      pointerRested = pointerPosition || pointerRested;
      pointerPosition = null;
      leaveRow();
      goToRow(next);
      requestPackPreview(next);
    }
  };
  for (const [button, group] of [["packs","apps"],["filePacks","files"]]) {
    el(button).addEventListener("keydown", e => {
      if (e.key === "ArrowDown" || e.key === "ArrowUp") {e.preventDefault(); openPackPicker(group);}
    });
  }
  document.addEventListener("pointerdown", e => {
    if (!list.hidden && !list.contains(e.target) && !packAnchor.contains(e.target)) closePackPicker();
  });
  window.addEventListener("resize", () => closePackPicker());
});
