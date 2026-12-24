"use strict";

let packAnchor, hoverRow, hoverTimer, hoverToken = 0;
// The letters that were typed in the open list, and when the last one was. What follows it within a second goes on with them.
let typed = "", typedAt = -1000;
const typing = () => performance.now() - typedAt < 1000;
// Where the pointer is in the open list while it makes the choice, where it rests while the keys do, where it last was
// anywhere on the page, and when a key was last pressed.
let pointerPosition, pointerRested, pointerLast, keyedAt = -1000;
// While a list is open: the strip of each row whose preview came, and whether one has been shown. A row seen before
// then needs no lookup, and once a preview is showing the next row waits 60 ms instead of 180.
let previewURLs = new Map(), previewShown = false;
const previewKey = row => row.dataset.group + "\n" + row.dataset.id;

// The default pack keeps each app's own icons. In the file type list it keeps each file type's own.
function packTitle(pack, group) {
  return group === "files" && pack.default ? "Original file icons" : pack.title;
}
// What a list says of a pack. In use is the one that was last applied. The closed list says only what matters for the pack
// it shows. The open one also says which packs are on this computer and which are not, and which have come since it was last
// open (fresh).
function packState(pack, group, open = false) {
  if (pack.status === "Update available" || pack.status === "No longer offered") return pack.status;
  if (pack.status !== "Download" && model.applied?.[group] === pack.id) return "In use";
  if (open && pack.fresh && pack.status === "Download") return "New";
  return pack.status === "Download" || (open && pack.status === "Downloaded") ? pack.status : "";
}
const inList = (pack, group) => (group === "files" ? pack.canFiles : pack.canApps);
function setPackButtons(state) {
  for (const [key, pack, group] of [["packs", state.pack, "apps"], ["filePacks", state.filePack, "files"]]) {
    const button = el(key), label = document.createElement("span"), status = document.createElement("span");
    button.value = pack.id;
    const row = state.packs.find(item => item.id === pack.id) || pack;
    // A long name ends in an ellipsis. What is said of the pack stays whole.
    const said = packState(row, group);
    label.textContent = packTitle(row, group);
    status.textContent = said ? "  ·  " + said : "";
    status.className = "pack-status";
    button.title = label.textContent + status.textContent + "\n" + (group === "files"
      ? "The icons your files get from Apply file icons. Click to choose another pack; hover a name to see sample icons."
      : "The icons your apps get from Apply icons. Click to choose another pack; hover a name to see sample icons.");
    // A dot while the list has packs, or updates, that have come since it was last open.
    const fresh = state.packs.some(item => item.fresh && inList(item, group));
    button.classList.toggle("fresh", fresh);
    if (fresh) button.setAttribute("aria-describedby", "freshPacks"); else button.removeAttribute("aria-describedby");
    // Made anew only when it says something else: a click on the name goes to what was pressed.
    if ([label, status].some((part, n) => button.children[n]?.textContent !== part.textContent)) button.replaceChildren(label, status);
  }
}
// The states in an open list follow the app: a pack that has just arrived says so. The rows stay, and with them the choice
// and the place the list is scrolled to.
function refreshPackRows() {
  const list = el("packOptions");
  if (list.hidden) return;
  for (const row of list.children) {
    const pack = model.packs.find(item => item.id === row.dataset.id);
    if (!pack) continue;
    // What was new when the list opened stays so while it is open.
    const said = packState({ ...pack, fresh: row.dataset.fresh === "true" }, row.dataset.group, true);
    if (row.lastElementChild.textContent !== said) row.lastElementChild.textContent = said;
    row.dataset.preview = String(row.dataset.group === "files" ? pack.hasFilePreview : pack.hasPreview);
  }
}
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
// The one row Return takes: it alone is filled, and assistive technology is told of it.
function chooseRow(row) {
  const list = el("packOptions");
  list.querySelector(".choice")?.classList.remove("choice");
  row.classList.add("choice");
  list.setAttribute("aria-activedescendant", row.id);
}
// The row that a typed letter goes to: the next one whose name begins with it, and after the last one the first again. Letters that are
// typed quickly are the beginning of one name.
function typedRow(rows, at, letter) {
  const next = (begin, from) => [...rows.slice(from), ...rows.slice(0, from)].find((row) => row.firstChild.data.toLowerCase().startsWith(begin));
  typed = typing() ? typed + letter : letter;
  typedAt = performance.now();
  return (typed.length > 1 && next(typed, at)) || next((typed = letter), at + 1);
}
function closePackPicker(focus = false) {
  const list = document.getElementById("packOptions");
  if (!list || list.hidden) return;
  list.hidden = true;
  clearPackHover();
  previewURLs = new Map();
  previewShown = false;
  pointerPosition = pointerRested = null;
  packAnchor.setAttribute("aria-expanded", "false");
  if (focus) packAnchor.focus();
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
    previewShown = true;
    // A strip is at most 204 by 64. An app pack's square preview is 240 by 240, and the box takes its size.
    card.classList.toggle("square", image.naturalHeight > 64);
    const author = model.packs.find(item => item.id === id)?.author;
    el("hoverCredit").textContent = author ? "Created by " + author : "";
    card.hidden = false;
    const width = card.offsetWidth, height = card.offsetHeight;
    const list = el("packOptions").getBoundingClientRect(), row = hoverRow.getBoundingClientRect();
    let left = list.right + 5, top = row.top;
    if (left + width > innerWidth) {
      left = list.left - width - 5;
      if (left < 4) {
        left = Math.max(4, Math.min(list.right - width, innerWidth - width - 4));
        top = row.bottom + 4;
        if (top + height > innerHeight) top = row.top - height - 3;
      }
    }
    card.style.left = Math.max(4, left) + "px";
    card.style.top = Math.max(4, Math.min(top, innerHeight - height - 4)) + "px";
  };
  // The same address again raises no load event.
  if (image.getAttribute("src") === url && image.complete && image.naturalWidth) image.onload();
  else image.src = url;
}
function openPackPicker(group) {
  const anchor = el(group === "files" ? "filePacks" : "packs"), list = el("packOptions");
  if (packAnchor === anchor && !list.hidden) { closePackPicker(true); return; }
  closePackPicker();
  closeMenu();
  packAnchor = anchor;
  const options = model.packs.filter(p => inList(p, group));
  list.replaceChildren(...options.map((pack, index) => {
    const row = document.createElement("div");
    row.id = "pack-option-" + index;
    row.setAttribute("role", "option");
    row.setAttribute("aria-selected", String(anchor.value === pack.id));
    row.dataset.id = pack.id;
    // The file type list previews a pack's file artwork, not its app icons.
    row.dataset.group = group;
    row.dataset.preview = String(group === "files" ? pack.hasFilePreview : pack.hasPreview);
    row.dataset.fresh = String(Boolean(pack.fresh));
    row.append(document.createTextNode(packTitle(pack, group)));
    const flag = document.createElement("span");
    flag.textContent = packState(pack, group, true);
    row.append(flag);
    row.onclick = () => {
      closePackPicker(true);
      send("select", { id: pack.id, group });
    };
    return row;
  }));
  if (!list.children.length) return;
  if (options.some(pack => pack.fresh)) send("packsSeen", { group });
  list.setAttribute("aria-label", group === "files" ? "File type icon packs" : "App icon packs");
  const pos = anchor.getBoundingClientRect();
  const below = innerHeight - pos.bottom - 8, above = pos.top - 8, up = below < 160 && above > below;
  const width = Math.min(Math.max(260, pos.width), 480, innerWidth - 12);
  Object.assign(list.style, {left: Math.max(6, Math.min(pos.left, innerWidth - width - 6)) + "px",
    width: width + "px", maxHeight: Math.min(300, Math.max(90, up ? above : below)) + "px",
    top: up ? "auto" : pos.bottom + 3 + "px", bottom: up ? innerHeight - pos.top + 3 + "px" : "auto"});
  list.hidden = false;
  anchor.setAttribute("aria-expanded", "true");
  // A list that opens under a resting pointer keeps the pack in use as its choice until the pointer moves.
  pointerRested = pointerLast || [-1, -1];
  const current = list.querySelector('[aria-selected="true"]') || list.firstElementChild;
  chooseRow(current);
  current.scrollIntoView({block: "nearest"});
  list.focus({preventScroll: true});
}
document.addEventListener("DOMContentLoaded", () => {
  const list = el("packOptions");
  const rowAt = (x, y) => {
    const node = document.elementFromPoint(x, y)?.closest('[role="option"]');
    return node && list.contains(node) ? node : null;
  };
  // The row under the pointer is the one Return takes and the one previewed, also when the list scrolls under it.
  const takeRow = () => {
    const row = rowAt(...pointerPosition);
    if (row) chooseRow(row);
    requestPackPreview(row);
  };
  document.addEventListener("pointermove", e => { pointerLast = [e.clientX, e.clientY]; }, {capture: true, passive: true});
  for (const type of ["keydown", "keyup"]) document.addEventListener(type, () => { keyedAt = performance.now(); }, true);
  // WebKit also reports a pointer that rests, when the list opens or a key scrolls it under the pointer: where the pointer
  // was, or soon after the key where the page had not seen it yet.
  const rests = e => pointerRested && ((pointerRested[0] === e.clientX && pointerRested[1] === e.clientY) || (e.isTrusted && performance.now() - keyedAt < 250));
  list.onpointermove = e => {
    if (rests(e)) { pointerRested = [e.clientX, e.clientY]; return; }
    pointerRested = null;
    pointerPosition = [e.clientX, e.clientY];
    takeRow();
  };
  list.onpointerover = list.onpointermove;
  list.onpointerleave = () => { pointerPosition = null; clearPackHover(); };
  list.onscroll = () => { if (pointerPosition) takeRow(); };
  // The wheel is the pointer's: the row it brings under the pointer is the choice, also after a key.
  list.addEventListener("wheel", e => { pointerRested = null; pointerPosition = [e.clientX, e.clientY]; }, {passive: true});
  list.onkeydown = e => {
    const row = document.getElementById(list.getAttribute("aria-activedescendant"));
    const rows = [...list.children], at = rows.indexOf(row), screen = Math.max(1, Math.floor(list.clientHeight / (row?.offsetHeight || 30)) - 1);
    let next;
    // WebKitGTK has no name for Tab with Shift.
    if (e.key === "Escape" || e.code === "Tab") { closePackPicker(true); if (e.code === "Tab") return; }
    else if (e.key === "Enter" || (e.key === " " && !typing())) row?.click();
    else if (e.key === "Home") next = list.firstElementChild;
    else if (e.key === "End") next = list.lastElementChild;
    else if (e.key === "ArrowDown") next = row?.nextElementSibling || row;
    else if (e.key === "ArrowUp") next = row?.previousElementSibling || row;
    else if (e.key === "PageDown") next = rows[Math.min(at + screen, rows.length - 1)];
    else if (e.key === "PageUp") next = rows[Math.max(at - screen, 0)];
    else if (e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) next = typedRow(rows, at, e.key.toLowerCase());
    else return;
    e.preventDefault();
    e.stopPropagation();
    if (next) {
      pointerRested = pointerPosition || pointerRested;
      pointerPosition = null;
      chooseRow(next);
      next.scrollIntoView({block: "nearest"});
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
