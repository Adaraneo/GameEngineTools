// app.js — World Observer realtime dashboard client
// All dynamic content is inserted via textContent / DOM APIs (no innerHTML),
// so engine-supplied names and narrative text can never be interpreted as markup.
"use strict";

const connection = new signalR.HubConnectionBuilder()
    .withUrl("/world")
    .withAutomaticReconnect()
    .build();

const $ = (id) => document.getElementById(id);
const SVGNS = "http://www.w3.org/2000/svg";

// ── Tiny DOM helpers ─────────────────────────────────────────────────────────
function el(tag, opts = {}, children = []) {
    const node = document.createElement(tag);
    if (opts.class) node.className = opts.class;
    if (opts.text != null) node.textContent = opts.text;
    if (opts.style) node.setAttribute("style", opts.style);
    for (const c of children) node.appendChild(c);
    return node;
}
function svgEl(tag, attrs) {
    const node = document.createElementNS(SVGNS, tag);
    for (const [k, v] of Object.entries(attrs)) node.setAttribute(k, v);
    return node;
}
function clear(node) { while (node.firstChild) node.removeChild(node.firstChild); }

// ── Shared state ──────────────────────────────────────────────────────────────
const nameById = new Map();
const locNameById = new Map();
let selectedId = null;
let last = { characters: [], edges: [], statusById: new Map() };
let lastState = null;          // most recent full pushed state (for map mode re-render)
let lastEdgeMap = new Map();   // from|to -> edge (current tick)
let prevEdgeMap = new Map();   // from|to -> edge (one tick earlier, for trend arrows)
const relHist = new Map();     // from|to -> [development score samples] (for trend + forecast)
const REL_HIST_CAP = 60;
let lastCharById = new Map();  // id -> character (current tick)
let prevCharById = new Map();  // id -> character (one tick earlier, for trend arrows)

// Per-selected-character time-series history for the live charts.
const HISTORY_MAX = 120;
let history = [];
let histId = null;

const edgeKey = (e) => e.from + "|" + e.to;
const isDead = (id) => last.statusById.get(id) === "Dead";
// Status helpers: format Dominance / Prestige as compact badges.
function statusBadge(status) {
    if (!status) return null;
    const dom = Math.round(status.dominance);
    const pre = Math.round(status.prestige);
    const span = el("span", { class: "status-badge" });
    span.appendChild(el("span", { class: "status-dom " + (dom > 60 ? "hi" : dom < 40 ? "lo" : "mid"), text: "D:" + dom }));
    span.appendChild(el("span", { class: "status-pre " + (pre > 60 ? "hi" : pre < 40 ? "lo" : "mid"), text: " P:" + pre }));
    return span;
}
// Display name of a character's partner (KinRole == Partner), or null.
const partnerNameOf = (id) => {
    for (const e of last.edges) {
        if (e.from === id && e.kinRole === "Partner") return nameById.get(e.to) || e.to.slice(0, 8);
    }
    return null;
};

// "Development" of a relationship: a 0..100 composite of bond depth (closeness/familiarity/
// trust dominate) plus commitment, communal strength, and accumulated positive history.
// Used to sort a character's relationships from most- to least-developed.
function relDevelopment(e) {
    const v = (x) => (typeof x === "number" ? x : 0);
    return 0.30 * v(e.closeness)
         + 0.20 * v(e.familiarity)
         + 0.20 * v(e.trust)
         + 0.10 * v(e.commitment)
         + 0.10 * v(e.communalStrength)
         + 0.10 * Math.min(100, v(e.positiveInteractions) * 4);
}

// Smoothed short-term trend of a relationship's development (least-squares slope over recent samples).
function relTrend(k) {
    const h = relHist.get(k);
    if (!h || h.length < 4) return { slope: 0, dir: "flat", delta: 0 };
    const n = Math.min(h.length, 16);
    const recent = h.slice(-n);
    let sx = 0, sy = 0, sxx = 0, sxy = 0;
    recent.forEach((y, i) => { sx += i; sy += y; sxx += i * i; sxy += i * y; });
    const denom = n * sxx - sx * sx;
    const slope = denom === 0 ? 0 : (n * sxy - sx * sy) / denom;
    const delta = recent[recent.length - 1] - recent[0];
    const dir = slope > 0.15 ? "up" : slope < -0.15 ? "down" : "flat";
    return { slope, dir, delta };
}

// Forecast a relationship's near-term outcome from the Rusbult model (commitment / investment /
// alternatives) + repair signals (transgression, contempt) + the development trend. All inputs
// already exist on the edge snapshot — this is inference, not new engine state.
function relForecast(e, trend) {
    const v = (x) => (typeof x === "number" ? x : 0);
    if (e.contemptuouslyDestroyed) return { text: "💔 nevratné pohrdání", cls: "fc-bad" };
    if (e.dissolutionConsidered) return { text: "⚠ ohrožený (zvažuje rozchod)", cls: "fc-bad" };
    if (v(e.commitment) < 25 && v(e.alternativeQuality) > 60) return { text: "⚠ křehký (lákají alternativy)", cls: "fc-bad" };
    if (v(e.transgressionResidue) > 40) return { text: "🩹 potřebuje usmíření", cls: "fc-warn" };
    if (v(e.commitment) > 60 && v(e.investmentSize) > 50 && v(e.alternativeQuality) < 40)
        return { text: "🔒 stabilní / oddaný", cls: "fc-good" };
    if (trend.dir === "up" && (v(e.responsiveDesire) > 40 || v(e.intimateAffinity) > 40 || v(e.sexualInterest) > 40))
        return { text: "💗 možný romantický vývoj", cls: "fc-good" };
    if (trend.dir === "up") return { text: "📈 prohlubuje se", cls: "fc-good" };
    if (trend.dir === "down") return { text: "📉 ochlazuje", cls: "fc-warn" };
    return { text: "➡ stabilní", cls: "fc-flat" };
}

// ── Controls ──────────────────────────────────────────────────────────────────
const conn = $("conn");
$("btnPlay").addEventListener("click", () => connection.invoke("Play"));
$("btnPause").addEventListener("click", () => connection.invoke("Pause"));
$("btnStep").addEventListener("click", () => connection.invoke("Step"));

const speed = $("speed");
speed.addEventListener("input", () => {
    $("speedVal").textContent = speed.value + " ms";
    connection.invoke("SetDelay", parseInt(speed.value, 10));
});

const tickmin = $("tickmin");
tickmin.addEventListener("input", () => {
    $("tickminVal").textContent = tickmin.value + " min/tik";
    connection.invoke("SetTickMinutes", parseInt(tickmin.value, 10));
});

// ── Character export / import (folder picked via the File System Access API) ──────
const toastEl = $("toast");
let toastTimer = null;
function toast(msg) {
    toastEl.textContent = msg;
    toastEl.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { toastEl.hidden = true; }, 4500);
}

// Export = one portable JSON file with complete world data (world time + every character's full
// CharacterData). Works in any browser (plain download); server uses data/npcs only as scratch.
async function exportCharacters() {
    let bundle;
    try {
        const res = await fetch("/api/characters/export");
        if (!res.ok) { toast("Export: svět ještě není připraven."); return; }
        bundle = await res.json();               // { worldTimeTicks, characters }
    } catch (e) { toast("Export selhal: " + e.message); return; }
    const files = bundle.characters || [];
    if (!files.length) { toast("Žádné postavy k exportu."); return; }

    const blob = new Blob([JSON.stringify(bundle)], { type: "application/json" });
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = "world_" + new Date().toISOString().replace(/[:.]/g, "-") + ".json";
    a.click();
    URL.revokeObjectURL(a.href);
    const charCount = files.filter((f) => f.fileName !== "_worldstate.json").length;
    toast(`Exportováno ${charCount} postav + čas a stav světa do souboru.`);
}

async function postImport(files, replace, worldTimeTicks) {
    if (!files.length && !(replace && worldTimeTicks)) { toast("Žádné platné soubory postav."); return; }
    try {
        const res = await fetch(`/api/characters/import?replace=${replace ? "true" : "false"}&worldTimeTicks=${worldTimeTicks || 0}`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify(files),
        });
        const r = await res.json();
        const timeNote = replace && worldTimeTicks ? " + čas světa obnoven" : "";
        toast(`${replace ? "Nahrazeno" : "Import"}: přijato ${r.accepted} postav${timeNote} (projeví se v příštích ticích).`);
    } catch (e) { toast("Import selhal: " + e.message); }
}

// Parses one picked file into { chars:[{fileName,json}], worldTimeTicks }. Handles: the world-time
// sidecar (_world.json), a full export bundle ({worldTimeTicks, characters}), a legacy array bundle,
// or a single CharacterData file.
function parseImportFile(name, text) {
    if (name.toLowerCase() === "_world.json") {
        try { return { chars: [], worldTimeTicks: Number(JSON.parse(text).worldTimeTicks) || 0 }; }
        catch { return { chars: [], worldTimeTicks: 0 }; }
    }
    try {
        const parsed = JSON.parse(text);
        if (Array.isArray(parsed)) {
            return { chars: parsed.filter((e) => e && e.json).map((e) => ({ fileName: e.fileName || name, json: e.json })), worldTimeTicks: 0 };
        }
        if (parsed && Array.isArray(parsed.characters)) {
            return {
                chars: parsed.characters.filter((e) => e && e.json).map((e) => ({ fileName: e.fileName || name, json: e.json })),
                worldTimeTicks: Number(parsed.worldTimeTicks) || 0,
            };
        }
    } catch { /* not JSON container — treat as a single character */ }
    return { chars: [{ fileName: name, json: text }], worldTimeTicks: 0 };
}

// Merges parsed entries ({name, text}) into { files, worldTimeTicks }.
function collectImport(entries) {
    const files = []; let worldTimeTicks = 0;
    for (const { name, text } of entries) {
        const r = parseImportFile(name, text);
        files.push(...r.chars);
        if (r.worldTimeTicks) worldTimeTicks = r.worldTimeTicks;
    }
    return { files, worldTimeTicks };
}

// Import = upload file(s). "Import" adds one or more characters (individual files or an export
// bundle); "Nahradit" takes one complete-data file, replaces the world and restores its clock.
let pendingReplace = false;
function importCharacters(replace) {
    if (replace && !confirm("Nahradit celý svět daty ze souboru? Stávající postavy budou odstraněny a čas světa se obnoví z exportu.")) return;
    pendingReplace = replace;
    const input = $("importFiles");
    input.multiple = !replace;          // additive = 1+ soubory; nahradit = jeden kompletní soubor
    input.value = "";
    input.click();
}

$("btnExport").addEventListener("click", exportCharacters);
$("btnImport").addEventListener("click", () => importCharacters(false));
$("btnReplace").addEventListener("click", () => importCharacters(true));
$("importFiles").addEventListener("change", async (ev) => {
    const picked = Array.from(ev.target.files || []);
    const entries = [];
    for (const file of picked) {
        if (file.name.toLowerCase().endsWith(".json")) entries.push({ name: file.name, text: await file.text() });
    }
    ev.target.value = "";
    const replace = pendingReplace; pendingReplace = false;
    const { files, worldTimeTicks } = collectImport(entries);
    await postImport(files, replace, worldTimeTicks);
});

function reflectPaused(paused) {
    $("btnStep").disabled = !paused;
    $("btnPlay").style.borderColor = paused ? "" : "var(--accent)";
    $("btnPause").style.borderColor = paused ? "var(--accent)" : "";
}

// ── Color helpers ───────────────────────────────────────────────────────────────
function heat(value) {              // 0 green → 100 red ("more is worse")
    const v = Math.max(0, Math.min(100, value));
    return `hsl(${120 - (v / 100) * 120}, 65%, 50%)`;
}
function fuel(value) { return heat(100 - value); } // "more is better"

// Short Czech label for sexual orientation.
function orientLabel(o) {
    switch (o) {
        case "Heterosexual": return "hetero";
        case "Homosexual": return "homo";
        case "Bisexual": return "bi";
        case "Asexual": return "asex";
        default: return "?";
    }
}

function barBlock(label, value, colorFn) {
    const v = Math.max(0, Math.min(100, value));
    const lbl = el("div", { class: "bar-label" }, [
        el("span", { text: label }),
        el("span", { text: value.toFixed(0) }),
    ]);
    const fill = el("span", { style: `width:${v}%;background:${colorFn(value)}` });
    return [lbl, el("div", { class: "bar" }, [fill])];
}

// ── Vitals ──────────────────────────────────────────────────────────────────────
// ── Custom hover tooltip (instant, styled, follows the cursor, live values) ──────
const tooltip = el("div", { class: "tooltip" });
tooltip.style.display = "none";
document.body.appendChild(tooltip);
let hoveredCardId = null;
let lastMouse = { x: 0, y: 0 };

function positionTooltip() {
    const pad = 14;
    const r = tooltip.getBoundingClientRect();
    let x = lastMouse.x + pad;
    let y = lastMouse.y + pad;
    if (x + r.width > window.innerWidth) x = lastMouse.x - r.width - pad;
    if (y + r.height > window.innerHeight) y = lastMouse.y - r.height - pad;
    tooltip.style.left = Math.max(0, x) + "px";
    tooltip.style.top = Math.max(0, y) + "px";
}

function fillTooltip(c) {
    clear(tooltip);
    const h = el("div", { class: "tt-name", text: `${c.name} ${c.surname}`.trim() });
    h.appendChild(el("span", { class: "tt-id", text: " #" + c.id.slice(0, 8) }));
    tooltip.appendChild(h);
    tooltip.appendChild(el("div", { class: "tt-sub", text: `${c.sex} · ${orientLabel(c.orientation)} · ${c.age} let${c.occupation ? " · " + c.occupation : ""}` }));
    tooltip.appendChild(el("div", { class: "tt-row", text: `Domov: ${c.homeLocation || "—"}` }));
    tooltip.appendChild(el("div", { class: "tt-row", text: `Lokace: ${c.location} · Akce: ${c.currentAction || "—"}` }));
    if (c.travelingTo) tooltip.appendChild(el("div", { class: "tt-row", text: `🚶 Na cestě do: ${c.travelingTo}` }));
    tooltip.appendChild(el("div", { class: "tt-h", text: "Osobnost (Big Five)" }));
    const pe = c.personality || {};
    const grid = el("div", { class: "tt-ocean" });
    for (const [lbl, v] of [
        ["Otevřenost", pe.openness], ["Svědomitost", pe.conscientiousness],
        ["Extraverze", pe.extraversion], ["Přívětivost", pe.agreeableness], ["Neuroticismus", pe.neuroticism],
    ]) {
        const row = el("div", { class: "tt-dim" });
        row.appendChild(el("span", { class: "k", text: lbl }));
        const bar = el("div", { class: "tt-bar" }, [el("span", { style: `width:${Math.round((v || 0) * 100)}%` })]);
        row.appendChild(bar);
        row.appendChild(el("span", { class: "v", text: (v ?? 0).toFixed(2) }));
        grid.appendChild(row);
    }
    tooltip.appendChild(grid);
}

function showTooltip(c) { fillTooltip(c); tooltip.style.display = "block"; positionTooltip(); }
function hideTooltip() { tooltip.style.display = "none"; }

// Card elements are reused across ticks (keyed by id) and updated in place — avoids DOM churn and
// lets the hover tooltip stay anchored to a stable element.
const cardCache = new Map();

function renderVitals(characters) {
    const root = $("vitals");
    const seen = new Set();

    for (const c of characters) {
        nameById.set(c.id, c.name);
        seen.add(c.id);

        let e = cardCache.get(c.id);
        if (!e) {
            const card = el("div", { class: "card" });
            const id = c.id; // stable for this card across ticks
            card.addEventListener("click", () => selectNode(id));
            card.addEventListener("mouseenter", () => {
                hoveredCardId = id;
                const cur = lastCharById.get(id);
                if (cur) showTooltip(cur);
            });
            card.addEventListener("mousemove", (ev) => {
                lastMouse = { x: ev.clientX, y: ev.clientY };
                if (hoveredCardId === id) positionTooltip();
            });
            card.addEventListener("mouseleave", () => {
                if (hoveredCardId === id) { hoveredCardId = null; hideTooltip(); }
            });
            const emotion = el("span", { class: "emotion" });
            const name = el("div", { class: "name" });
            const sub = el("div", { class: "sub" });
            const bars = el("div", { class: "bars-inner" });
            card.appendChild(emotion);
            card.appendChild(name);
            card.appendChild(sub);
            card.appendChild(bars);
            root.appendChild(card);
            e = { card, emotion, name, sub, bars };
            cardCache.set(c.id, e);
        }

        let cls = "card";
        if (c.status === "Dead") cls += " dead";
        if (c.id === selectedId) cls += " selected";
        e.card.className = cls;
        e.emotion.textContent = c.emotion;
        if (hoveredCardId === c.id) showTooltip(c); // live-refresh values while hovering

        clear(e.name);
        e.name.appendChild(document.createTextNode(`${c.name} ${c.surname}`.trim()));
        e.name.appendChild(el("span", { class: "cid", text: " #" + c.id.slice(0, 8) }));
        const partner = partnerNameOf(c.id);
        if (partner) e.name.appendChild(el("span", { class: "partner-badge", text: "♥ " + partner }));
        if (c.losses && c.losses.length > 0)
            e.name.appendChild(el("span", { class: "grief-badge", text: " ✦ truchlí" }));
        const sb = statusBadge(c.socialStatus);
        if (sb) e.name.appendChild(sb);

        let sub = `${c.sex} · ${orientLabel(c.orientation)}, ${c.age} let${c.occupation ? " · " + c.occupation : ""} · ${c.status}`;
        if (c.status === "Dead" && c.deathCause) sub += ` (${c.deathCause})`;
        if (c.travelingTo) sub += ` · 🚶 → ${c.travelingTo}`;
        e.sub.textContent = sub;

        if (!e.body) {
            e.body = el("div", { class: "sub body-line" });
            e.card.insertBefore(e.body, e.bars);
        }
        const bd = c.body;
        if (bd && typeof bd.weightKg === "number") {
            e.body.textContent = `${bd.weightKg.toFixed(1)} kg · BMI ${bd.bmi.toFixed(1)}`;
            e.body.classList.toggle("underweight", bd.bmi > 0 && bd.bmi < 18.5);
            e.body.style.display = "";
        } else {
            e.body.textContent = "";
            e.body.style.display = "none";
        }

        // TEMPORARY mode-1 Czech gloss of the chosen interaction (see TemporaryCzechActRealizer) —
        // a one-line quote on the card when this character is initiating an interaction this tick.
        if (!e.quote) {
            e.quote = el("div", { class: "sub quote" });
            e.card.insertBefore(e.quote, e.bars);
        }
        const utterance = c.interaction && typeof c.interaction.utterance === "string" ? c.interaction.utterance : "";
        e.quote.textContent = utterance ? "» " + utterance + " «" : "";
        e.quote.style.display = utterance ? "" : "none";

        clear(e.bars);
        for (const [lbl, val, fn] of [
            ["Stres", c.stress, heat],
            ["Nálada", c.moodBaseline, fuel],
            ["Energie", c.energy, fuel],
            ["Hlad", c.hunger, heat],
            ["Žízeň", c.thirst, heat],
        ]) {
            for (const n of barBlock(lbl, val, fn)) e.bars.appendChild(n);
        }
    }

    // Drop cards for characters no longer present.
    for (const [id, e] of cardCache) {
        if (!seen.has(id)) { e.card.remove(); cardCache.delete(id); }
    }
}

// ── Map (real geographic terrain, canvas-based / pannable / zoomable — or a plain location list) ──
let mapMode = localStorage.getItem("wo.mapMode") || "terrain";
let mapLocById = new Map(); // locationId -> {id, displayName, region, x, y} (world meters)

// -- Elevation → color ramp (same stops as TerrainEditor's TerrainColorRamp.cs, ported to JS) --
const LAND_STOPS = [
    [0.00, [0xE8, 0xDC, 0xAE]], // beach
    [0.08, [0x7F, 0xAE, 0x5E]], // lowland green
    [0.30, [0xA8, 0xB2, 0x5A]], // upland green / olive
    [0.55, [0xB9, 0x8A, 0x55]], // brown hills
    [0.78, [0x8F, 0x83, 0x78]], // gray-brown mountains
    [0.92, [0xC9, 0xC5, 0xC0]], // bare rock
    [1.00, [0xF5, 0xF5, 0xF5]], // snow
];
const DEEP_WATER = [0x0A, 0x1A, 0x4F];
const SHORE_WATER = [0x4F, 0x9B, 0xC9];
const LAND_CEILING_FLOOR_M = 150.0;

function lerpColor(a, b, t) {
    t = Math.max(0, Math.min(1, t));
    return [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
}
function sampleLandStops(t) {
    for (let i = 1; i < LAND_STOPS.length; i++) {
        if (t <= LAND_STOPS[i][0]) {
            const [t0, c0] = LAND_STOPS[i - 1], [t1, c1] = LAND_STOPS[i];
            return lerpColor(c0, c1, t1 > t0 ? (t - t0) / (t1 - t0) : 0);
        }
    }
    return LAND_STOPS[LAND_STOPS.length - 1][1];
}
function elevationColor(h, gridMin, gridMax) {
    if (h < 0) {
        const floor = Math.min(gridMin, -10.0);
        const t = floor < 0 ? (h - floor) / (0 - floor) : 0;
        return lerpColor(DEEP_WATER, SHORE_WATER, t);
    }
    const ceiling = Math.max(gridMax, LAND_CEILING_FLOOR_M);
    return sampleLandStops(h / ceiling);
}

// -- Tile cache: server tile (elevation grid, Int16 meters) -> offscreen canvas (1px/cell) --
const tileCache = new Map(); // tileId -> { originX, originY, cellSizeMeters, width, height, canvas }
let tileFetchTimer = null;

function buildTileCanvas(tile) {
    const w = tile.width, h = tile.height;
    const off = document.createElement("canvas");
    off.width = w; off.height = h;
    const octx = off.getContext("2d");
    const img = octx.createImageData(w, h);
    let gridMin = Infinity, gridMax = -Infinity;
    for (const v of tile.elevations) { if (v < gridMin) gridMin = v; if (v > gridMax) gridMax = v; }
    if (!isFinite(gridMin)) { gridMin = 0; gridMax = 0; }
    for (let row = 0; row < h; row++) {
        // Source row 0 = southernmost sample (OriginY); flip vertically so the image reads north-up.
        const imgRow = h - 1 - row;
        for (let col = 0; col < w; col++) {
            const [r, g, b] = elevationColor(tile.elevations[row * w + col], gridMin, gridMax);
            const di = (imgRow * w + col) * 4;
            img.data[di] = r; img.data[di + 1] = g; img.data[di + 2] = b; img.data[di + 3] = 255;
        }
    }
    octx.putImageData(img, 0, 0);
    return off;
}

function currentWorldBounds() {
    const halfW = mapCanvas.width / 2 / mapView.scale;
    const halfH = mapCanvas.height / 2 / mapView.scale;
    return { minX: mapView.x - halfW, maxX: mapView.x + halfW, minY: mapView.y - halfH, maxY: mapView.y + halfH };
}

function scheduleTileFetch() {
    clearTimeout(tileFetchTimer);
    tileFetchTimer = setTimeout(fetchVisibleTiles, 250);
}

async function fetchVisibleTiles() {
    const b = currentWorldBounds();
    const url = `/api/terrain/tiles?minX=${b.minX.toFixed(1)}&minY=${b.minY.toFixed(1)}&maxX=${b.maxX.toFixed(1)}&maxY=${b.maxY.toFixed(1)}`;
    let tiles;
    try {
        const res = await fetch(url);
        if (!res.ok) return;
        tiles = await res.json();
    } catch (e) { return; } // transient — the next viewport change retries
    let added = false;
    for (const t of tiles || []) {
        if (tileCache.has(t.id)) continue;
        tileCache.set(t.id, { originX: t.originX, originY: t.originY, cellSizeMeters: t.cellSizeMeters, width: t.width, height: t.height, canvas: buildTileCanvas(t) });
        added = true;
    }
    if (added) drawMap();
}

// -- Viewport (world-meters center + pixels-per-meter scale) --
const mapCanvas = $("mapcanvas");
const mapCtx = mapCanvas.getContext("2d");
let mapView = { x: 0, y: 0, scale: 1 };
let mapViewInit = false;
let mapDragging = false;
let mapDragStart = null;
let mapDragMoved = false;
let lastCharScreenPos = []; // [{id, sx, sy}] — populated by drawMap, used for click hit-testing

function resizeCanvasToDisplay() {
    const rect = mapCanvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    const w = Math.max(1, Math.round(rect.width * dpr));
    const h = Math.max(1, Math.round(rect.height * dpr));
    if (mapCanvas.width !== w || mapCanvas.height !== h) { mapCanvas.width = w; mapCanvas.height = h; }
}
function worldToScreen(x, y) {
    const cx = mapCanvas.width / 2, cy = mapCanvas.height / 2;
    return { x: cx + (x - mapView.x) * mapView.scale, y: cy - (y - mapView.y) * mapView.scale };
}
function screenToWorld(sx, sy) {
    const cx = mapCanvas.width / 2, cy = mapCanvas.height / 2;
    return { x: mapView.x + (sx - cx) / mapView.scale, y: mapView.y - (sy - cy) / mapView.scale };
}

function initMapView() {
    const locs = (lastState && lastState.mapLocations) || [];
    resizeCanvasToDisplay();
    if (!locs.length) { mapView = { x: 0, y: 0, scale: 1 }; mapViewInit = true; return; }
    const xs = locs.map((l) => l.x), ys = locs.map((l) => l.y);
    const minX = Math.min(...xs), maxX = Math.max(...xs), minY = Math.min(...ys), maxY = Math.max(...ys);
    mapView.x = (minX + maxX) / 2;
    mapView.y = (minY + maxY) / 2;
    const spanX = Math.max(80, (maxX - minX) * 1.4), spanY = Math.max(80, (maxY - minY) * 1.4);
    mapView.scale = Math.max(0.01, Math.min(mapCanvas.width / spanX, mapCanvas.height / spanY));
    mapViewInit = true;
}

function drawMap() {
    resizeCanvasToDisplay();
    // Resizing the canvas (inside resizeCanvasToDisplay, whenever the display size actually
    // changed) resets 2D context state per spec — including imageSmoothingEnabled — so this has
    // to be re-asserted every draw, not just once at startup.
    mapCtx.imageSmoothingEnabled = false;
    mapCtx.fillStyle = "#0a1a2f";
    mapCtx.fillRect(0, 0, mapCanvas.width, mapCanvas.height);

    for (const tile of tileCache.values()) {
        const topLeft = worldToScreen(tile.originX, tile.originY + tile.height * tile.cellSizeMeters);
        const w = tile.width * tile.cellSizeMeters * mapView.scale;
        const h = tile.height * tile.cellSizeMeters * mapView.scale;
        mapCtx.drawImage(tile.canvas, topLeft.x, topLeft.y, w, h);
    }

    lastCharScreenPos = [];
    if (!lastState) return;

    mapCtx.strokeStyle = "rgba(220,220,230,0.55)";
    mapCtx.lineWidth = 1;
    for (const c of lastState.mapConnections || []) {
        const a = mapLocById.get(c.from), b = mapLocById.get(c.to);
        if (!a || !b) continue;
        mapCtx.beginPath();
        if (c.path && c.path.length >= 4) {
            // Terrain-aware route from RoadMapService — flat x,y,x,y,... world-meters pairs.
            const p0 = worldToScreen(c.path[0], c.path[1]);
            mapCtx.moveTo(p0.x, p0.y);
            for (let i = 2; i < c.path.length; i += 2) {
                const p = worldToScreen(c.path[i], c.path[i + 1]);
                mapCtx.lineTo(p.x, p.y);
            }
        } else {
            // Path not computed yet (or pathfinding failed) — straight line until it lands.
            const pa = worldToScreen(a.x, a.y), pb = worldToScreen(b.x, b.y);
            mapCtx.moveTo(pa.x, pa.y); mapCtx.lineTo(pb.x, pb.y);
        }
        mapCtx.stroke();
    }

    mapCtx.font = "9px sans-serif";
    mapCtx.textAlign = "center";
    for (const l of lastState.mapLocations || []) {
        const p = worldToScreen(l.x, l.y);
        mapCtx.fillStyle = (l.region || "").toLowerCase() === "nature" ? "#4caf6a" : "#6da3ff";
        mapCtx.beginPath(); mapCtx.arc(p.x, p.y, 3, 0, Math.PI * 2); mapCtx.fill();
        mapCtx.fillStyle = "#e7ebf3";
        const label = l.displayName.length > 16 ? l.displayName.slice(0, 15) + "…" : l.displayName;
        mapCtx.fillText(label, p.x, p.y - 6);
    }

    mapCtx.font = "11px sans-serif";
    for (const gr of lastState.graves || []) {
        const loc = mapLocById.get(gr.locationId);
        if (!loc) continue;
        const p = worldToScreen(loc.x, loc.y);
        mapCtx.fillStyle = gr.isGrave ? "#c9c5c0" : "#e05555";
        mapCtx.fillText(gr.isGrave ? "+" : "☠", p.x, p.y + 16);
    }

    // Cluster co-located characters so their dots don't fully overlap.
    const byLoc = new Map();
    for (const c of lastState.characters) { const arr = byLoc.get(c.location) || []; arr.push(c.id); byLoc.set(c.location, arr); }

    for (const c of lastState.characters) {
        let wx, wy;
        const from = c.travelFromId && mapLocById.get(c.travelFromId);
        const to = c.travelToId && mapLocById.get(c.travelToId);
        if (c.travelProgress != null && from && to) {
            const t = c.travelProgress;
            wx = from.x + (to.x - from.x) * t;
            wy = from.y + (to.y - from.y) * t;
        } else {
            const loc = mapLocById.get(c.location);
            if (!loc) continue;
            const peers = byLoc.get(c.location) || [c.id];
            const i = peers.indexOf(c.id);
            const ring = peers.length > 1 ? 4 : 0; // meters
            const ang = peers.length > 1 ? (i / peers.length) * Math.PI * 2 : 0;
            wx = loc.x + Math.cos(ang) * ring;
            wy = loc.y + Math.sin(ang) * ring;
        }
        const p = worldToScreen(wx, wy);
        lastCharScreenPos.push({ id: c.id, sx: p.x, sy: p.y });

        mapCtx.beginPath();
        mapCtx.arc(p.x, p.y, c.id === selectedId ? 6 : 4.5, 0, Math.PI * 2);
        mapCtx.fillStyle = c.status === "Dead" ? "#c0392b" : (c.sex === "Female" ? "#ff6fa5" : "#5aa9ff");
        mapCtx.globalAlpha = c.status === "Dead" ? 0.55 : 1;
        mapCtx.fill();
        mapCtx.globalAlpha = 1;
        if (c.id === selectedId) { mapCtx.strokeStyle = "#fff"; mapCtx.lineWidth = 2; mapCtx.stroke(); }
    }
}

// Text fallback: locations and who is standing in each (from the dynamic occupied list).
function renderMapList(state) {
    const root = $("maplist");
    clear(root);
    for (const l of state.locations || []) {
        const box = el("div", { class: "loc" });
        box.appendChild(el("div", { class: "loc-name", text: l.displayName }));
        if (l.characterIds.length) {
            for (const id of l.characterIds) {
                box.appendChild(el("div", { class: isDead(id) ? "occupant dead" : "occupant", text: "• " + (nameById.get(id) || id.slice(0, 8)) }));
            }
        } else { box.appendChild(el("div", { class: "empty", text: "prázdno" })); }
        root.appendChild(box);
    }
}

function renderMap(state) {
    mapLocById = new Map((state.mapLocations || []).map((l) => [l.id, l]));
    if (mapMode === "list") {
        $("mapcanvas-wrap").hidden = true;
        $("maplist").hidden = false;
        renderMapList(state);
        return;
    }
    $("mapcanvas-wrap").hidden = false;
    $("maplist").hidden = true;
    if (!mapViewInit) { initMapView(); scheduleTileFetch(); }
    drawMap();
}

// -- Pan (drag) + zoom (wheel) --
mapCanvas.addEventListener("mousedown", (ev) => {
    mapDragging = true;
    mapDragMoved = false;
    mapCanvas.classList.add("dragging");
    mapDragStart = { sx: ev.clientX, sy: ev.clientY, vx: mapView.x, vy: mapView.y };
});
window.addEventListener("mousemove", (ev) => {
    if (!mapDragging) return;
    const dxPx = ev.clientX - mapDragStart.sx, dyPx = ev.clientY - mapDragStart.sy;
    if (Math.abs(dxPx) + Math.abs(dyPx) > 3) mapDragMoved = true;
    const dpr = window.devicePixelRatio || 1;
    mapView.x = mapDragStart.vx - (dxPx * dpr) / mapView.scale;
    mapView.y = mapDragStart.vy + (dyPx * dpr) / mapView.scale;
    drawMap();
});
window.addEventListener("mouseup", () => {
    if (!mapDragging) return;
    mapDragging = false;
    mapCanvas.classList.remove("dragging");
    if (mapDragMoved) scheduleTileFetch();
});
mapCanvas.addEventListener("wheel", (ev) => {
    ev.preventDefault();
    resizeCanvasToDisplay();
    const rect = mapCanvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    const sx = (ev.clientX - rect.left) * dpr, sy = (ev.clientY - rect.top) * dpr;
    const before = screenToWorld(sx, sy);
    mapView.scale = Math.max(0.002, Math.min(50, mapView.scale * Math.exp(-ev.deltaY * 0.001)));
    const after = screenToWorld(sx, sy);
    mapView.x += before.x - after.x;
    mapView.y += before.y - after.y;
    drawMap();
    scheduleTileFetch();
}, { passive: false });
mapCanvas.addEventListener("click", (ev) => {
    if (mapDragMoved) return;
    const rect = mapCanvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    const sx = (ev.clientX - rect.left) * dpr, sy = (ev.clientY - rect.top) * dpr;
    let best = null, bestDist = 14 * dpr;
    for (const p of lastCharScreenPos) {
        const d = Math.hypot(p.sx - sx, p.sy - sy);
        if (d < bestDist) { bestDist = d; best = p; }
    }
    if (best) selectNode(best.id);
});
window.addEventListener("resize", () => {
    if (mapMode === "list") return;
    resizeCanvasToDisplay();
    drawMap();
});
$("btnMapReset").addEventListener("click", () => {
    mapViewInit = false;
    initMapView();
    drawMap();
    scheduleTileFetch();
});

// Mode switch (persisted).
(function wireMapMode() {
    const sel = $("mapMode");
    sel.value = mapMode;
    sel.addEventListener("change", () => {
        mapMode = sel.value;
        localStorage.setItem("wo.mapMode", mapMode);
        if (lastState) renderMap(lastState);
    });
})();

// ── Relationship graph ──────────────────────────────────────────────────────────
function renderGraph() {
    const { characters, edges } = last;
    const svg = $("graph");
    clear(svg);
    const cx = 200, cy = 200, r = 150;
    const n = characters.length || 1;
    const pos = new Map();
    characters.forEach((c, i) => {
        const a = (i / n) * Math.PI * 2 - Math.PI / 2;
        pos.set(c.id, { x: cx + r * Math.cos(a), y: cy + r * Math.sin(a) });
    });

    // Classify each edge so partner / strong bonds read at a glance.
    //  tier 2 = partner (KinRole), 1 = strong (high closeness/commitment), 0 = ordinary.
    const tierOf = (e) => {
        if (e.kinRole === "Partner") return 2;
        if (e.closeness >= 60 || e.commitment >= 50) return 1;
        return 0;
    };
    // Draw ordinary first, strong, then partner on top so the important bonds aren't buried.
    const ordered = edges.slice().sort((a, b) => tierOf(a) - tierOf(b));
    const hearts = [];
    const trendMarks = []; // predicted direction markers for strongly-moving bonds

    for (const e of ordered) {
        const p = pos.get(e.from), q = pos.get(e.to);
        if (!p || !q) continue;
        const dead = isDead(e.from) || isDead(e.to);
        const tier = tierOf(e);
        const baseW = 0.5 + (e.closeness / 100) * 4;
        let cls = "edge-line";
        let width = baseW;
        let opacity = 0.15 + (e.closeness / 100) * 0.75;
        if (dead) {
            cls += " dead"; opacity = 0.25;
        } else if (tier === 2) {
            cls += " partner"; width = Math.max(3.5, baseW); opacity = 0.95;
        } else if (tier === 1) {
            cls += " strong"; width = Math.max(2.2, baseW); opacity = Math.max(0.7, opacity);
        }
        svg.appendChild(svgEl("line", {
            class: cls,
            x1: p.x, y1: p.y, x2: q.x, y2: q.y,
            "stroke-width": width,
            "stroke-opacity": opacity,
        }));

        // One heart per partner pair (dedupe the reciprocal edge), placed at the line midpoint.
        if (!dead && tier === 2 && e.from < e.to) {
            hearts.push({ x: (p.x + q.x) / 2, y: (p.y + q.y) / 2 });
        }

        // Predicted direction: mark strongly deepening (▲) or cooling (▼) bonds.
        if (!dead && e.from < e.to) {
            const tr = relTrend(edgeKey(e));
            if (tr.dir !== "flat" && Math.abs(tr.slope) >= 0.4) {
                trendMarks.push({
                    x: p.x + (q.x - p.x) * 0.38,
                    y: p.y + (q.y - p.y) * 0.38,
                    up: tr.dir === "up",
                });
            }
        }
    }

    for (const h of hearts) {
        const heart = svgEl("text", { class: "edge-heart", x: h.x, y: h.y });
        heart.textContent = "♥";
        svg.appendChild(heart);
    }

    for (const m of trendMarks) {
        const mark = svgEl("text", { class: "edge-trend " + (m.up ? "up" : "down"), x: m.x, y: m.y });
        mark.textContent = m.up ? "▲" : "▼";
        svg.appendChild(mark);
    }

    for (const c of characters) {
        const p = pos.get(c.id);
        const dead = c.status === "Dead";
        let dotClass = "node-dot";
        if (dead) dotClass += " dead";
        if (c.id === selectedId) dotClass += " selected";

        const dot = svgEl("circle", { class: dotClass, cx: p.x, cy: p.y, r: 7 });
        dot.addEventListener("click", () => selectNode(c.id));
        svg.appendChild(dot);

        const left = p.x < cx;
        const label = svgEl("text", {
            class: dead ? "node-label dead" : "node-label",
            x: p.x + (left ? -10 : 10),
            y: p.y + 4,
            "text-anchor": left ? "end" : "start",
        });
        label.textContent = dead ? c.name + " ✝" : c.name;
        label.addEventListener("click", () => selectNode(c.id));
        svg.appendChild(label);
    }
}

function selectNode(id) {
    selectedId = (selectedId === id) ? null : id; // click again to deselect
    history = [];
    histId = selectedId;
    if (selectedId) {
        const cur = last.characters.find((x) => x.id === selectedId);
        if (cur) history.push(cur);
    }
    renderVitals(last.characters);
    renderGraph();
    renderDetail();
}

// ── Relationship detail (evolution) ─────────────────────────────────────────────
const DIMENSIONS = [
    ["Sympatie", "like"],
    ["Důvěra", "trust"],
    ["Blízkost", "closeness"],
    ["Respekt", "respect"],
    ["Pohodlí", "comfort"],
    ["Známost", "familiarity"],
    ["Komunální síla", "communalStrength"],
    ["Směnná síla", "exchangeStrength"],
    ["Intimita", "intimateAffinity"],
    ["Sexuální zájem", "sexualInterest"],
    ["Estetická přitažlivost", "aestheticAttraction"],
    ["Fyzická přitažlivost", "physicalAttraction"],
    ["Responzivní touha", "responsiveDesire"],
    ["Závazek", "commitment"],
    ["Investice", "investmentSize"],
    ["Kvalita alternativ", "alternativeQuality"],
    ["Reziduum prohřešků", "transgressionResidue"],
    ["Vnímaná dominance", "perceivedDominance"],
    ["Vnímaná prestiž", "perceivedPrestige"],
];

// Czech label for a kinship role (KinRole enum).
function kinLabel(k) {
    switch (k) {
        case "Partner": return "partner";
        case "Parent": return "rodič";
        case "Child": return "dítě";
        case "Sibling": return "sourozenec";
        case "Grandparent": return "prarodič";
        case "Grandchild": return "vnouče";
        default: return null;
    }
}

function trendSpan(val, prevVal) {
    let arrow = "·", cls = "trend-flat";
    if (prevVal !== undefined && prevVal !== null) {
        const d = val - prevVal;
        if (d > 0.05) { arrow = "▲"; cls = "trend-up"; }
        else if (d < -0.05) { arrow = "▼"; cls = "trend-down"; }
    }
    return el("span", { class: cls, text: arrow });
}

function dimRow(label, val, prevVal, decimals = 1) {
    const row = el("div", { class: "rel-dim" });
    row.appendChild(el("span", { class: "k", text: label }));
    const v = el("span", { class: "v" });
    v.appendChild(document.createTextNode(val.toFixed(decimals) + " "));
    v.appendChild(trendSpan(val, prevVal));
    row.appendChild(v);
    return row;
}

function section(title, rows) {
    const box = el("div", { class: "detail-section" });
    box.appendChild(el("h4", { text: title }));
    const grid = el("div", { class: "rel-dims" });
    for (const r of rows) grid.appendChild(r);
    box.appendChild(grid);
    return box;
}

// Build trend rows from [label, accessor, decimals, key] specs. Rows whose metric `key` is
// currently charted are skipped (shown as a chart instead), and missing values are skipped.
function accRows(c, p, specs) {
    const rows = [];
    for (const [label, acc, dec, key] of specs) {
        if (key && selectedKeys.has(key)) continue;
        const v = acc(c);
        if (v === undefined || v === null) continue;
        rows.push(dimRow(label, v, acc(p), dec ?? 1));
    }
    return rows;
}
function appendSection(box, title, c, p, specs) {
    const rows = accRows(c, p, specs);
    if (rows.length) box.appendChild(section(title, rows));
}

// ── Live sparkline charts ───────────────────────────────────────────────────────
// Full catalogue of chartable metrics; the user picks which to draw (persisted).
const METRIC_CATALOG = [
    // Psychika
    { k: "psy.valence", g: "Psychika", label: "Valence", get: (c) => c?.valence, min: -1, max: 1 },
    { k: "psy.arousal", g: "Psychika", label: "Arousal", get: (c) => c?.arousal, min: 0, max: 1 },
    { k: "psy.dominance", g: "Psychika", label: "Dominance", get: (c) => c?.dominance, min: 0, max: 1 },
    { k: "psy.stress", g: "Psychika", label: "Stres", get: (c) => c?.stress, min: 0, max: 100 },
    { k: "psy.mood", g: "Psychika", label: "Nálada", get: (c) => c?.moodBaseline, min: 0, max: 100 },
    { k: "psy.cog", g: "Psychika", label: "Kogn. zátěž", get: (c) => c?.cognitiveLoad, min: 0, max: 100 },
    { k: "psy.nSocial", g: "Psychika", label: "Potřeba sociální", get: (c) => c?.needSocial, min: 0, max: 100 },
    { k: "psy.nIntim", g: "Psychika", label: "Potřeba intimita", get: (c) => c?.needIntimacy, min: 0, max: 100 },
    { k: "psy.nAch", g: "Psychika", label: "Potřeba výkon", get: (c) => c?.needAchievement, min: 0, max: 100 },
    { k: "psy.nCare", g: "Psychika", label: "Potřeba péče", get: (c) => c?.needCare, min: 0, max: 100 },
    { k: "psy.nSafe", g: "Psychika", label: "Potřeba bezpečí", get: (c) => c?.needSafety, min: 0, max: 100 },
    // Fyziologie
    { k: "phys.energy", g: "Fyziologie", label: "Energie", get: (c) => c?.energy, min: 0, max: 100 },
    { k: "phys.hunger", g: "Fyziologie", label: "Hlad", get: (c) => c?.hunger, min: 0, max: 100 },
    { k: "phys.thirst", g: "Fyziologie", label: "Žízeň", get: (c) => c?.thirst, min: 0, max: 100 },
    { k: "phys.pain", g: "Fyziologie", label: "Bolest", get: (c) => c?.pain, min: 0, max: 100 },
    { k: "phys.immune", g: "Fyziologie", label: "Imunita", get: (c) => c?.immuneLoad, min: 0, max: 100 },
    { k: "phys.cortisol", g: "Fyziologie", label: "Kortizol", get: (c) => c?.cortisol, min: 0, max: 100 },
    { k: "phys.allostatic", g: "Fyziologie", label: "Alost. zátěž", get: (c) => c?.allostaticLoad, min: 0, max: 100 },
    { k: "phys.fatigue", g: "Fyziologie", label: "Fyz. únava", get: (c) => c?.physicalFatigue, min: 0, max: 100 },
    { k: "phys.sleepDebt", g: "Fyziologie", label: "Spánkový dluh", get: (c) => c?.sleepDebtHours },
    { k: "phys.temp", g: "Fyziologie", label: "Teplota Δ", get: (c) => c?.bodyTempDelta },
    { k: "phys.sam", g: "Fyziologie", label: "Akutní arousal", get: (c) => c?.physio?.acuteArousal, min: 0, max: 100 },
    { k: "phys.processS", g: "Fyziologie", label: "Spánkový tlak", get: (c) => c?.physio?.processS, min: 0, max: 1 },
    // Pudy
    { k: "drv.rest", g: "Pudy", label: "Odpočinek", get: (c) => c?.drives?.rest, min: 0, max: 100 },
    { k: "drv.food", g: "Pudy", label: "Jídlo", get: (c) => c?.drives?.food, min: 0, max: 100 },
    { k: "drv.water", g: "Pudy", label: "Voda", get: (c) => c?.drives?.water, min: 0, max: 100 },
    { k: "drv.belong", g: "Pudy", label: "Sounáležitost", get: (c) => c?.drives?.belonging, min: 0, max: 100 },
    { k: "drv.comp", g: "Pudy", label: "Kompetence", get: (c) => c?.drives?.competence, min: 0, max: 100 },
    { k: "drv.intim", g: "Pudy", label: "Intimita", get: (c) => c?.drives?.intimacy, min: 0, max: 100 },
    // Hodnoty (Schwartz)
    { k: "val.benev", g: "Hodnoty", label: "Benevolence", get: (c) => c?.values?.benevolence, min: 0, max: 1 },
    { k: "val.univ", g: "Hodnoty", label: "Univerzalismus", get: (c) => c?.values?.universalism, min: 0, max: 1 },
    { k: "val.selfdir", g: "Hodnoty", label: "Samostatnost", get: (c) => c?.values?.selfDirection, min: 0, max: 1 },
    { k: "val.stim", g: "Hodnoty", label: "Stimulace", get: (c) => c?.values?.stimulation, min: 0, max: 1 },
    { k: "val.hedon", g: "Hodnoty", label: "Hédonismus", get: (c) => c?.values?.hedonism, min: 0, max: 1 },
    { k: "val.achiev", g: "Hodnoty", label: "Úspěch", get: (c) => c?.values?.achievement, min: 0, max: 1 },
    { k: "val.power", g: "Hodnoty", label: "Moc", get: (c) => c?.values?.power, min: 0, max: 1 },
    { k: "val.secur", g: "Hodnoty", label: "Bezpečí", get: (c) => c?.values?.security, min: 0, max: 1 },
    { k: "val.conf", g: "Hodnoty", label: "Konformita", get: (c) => c?.values?.conformity, min: 0, max: 1 },
    { k: "val.trad", g: "Hodnoty", label: "Tradice", get: (c) => c?.values?.tradition, min: 0, max: 1 },
    // Zájmy (RIASEC)
    { k: "int.real", g: "Zájmy", label: "Realistické", get: (c) => c?.interests?.realistic, min: 0, max: 1 },
    { k: "int.inv", g: "Zájmy", label: "Investigativní", get: (c) => c?.interests?.investigative, min: 0, max: 1 },
    { k: "int.art", g: "Zájmy", label: "Umělecké", get: (c) => c?.interests?.artistic, min: 0, max: 1 },
    { k: "int.soc", g: "Zájmy", label: "Sociální", get: (c) => c?.interests?.social, min: 0, max: 1 },
    { k: "int.ent", g: "Zájmy", label: "Podnikavé", get: (c) => c?.interests?.enterprising, min: 0, max: 1 },
    { k: "int.conv", g: "Zájmy", label: "Konvenční", get: (c) => c?.interests?.conventional, min: 0, max: 1 },
    // Sebepojetí
    { k: "self.esteem", g: "Sebepojetí", label: "Sebevědomí", get: (c) => c?.self?.selfEsteem, min: 0, max: 1 },
    { k: "self.discr", g: "Sebepojetí", label: "Sebe-diskrepance", get: (c) => c?.self?.selfDiscrepancy, min: 0, max: 1 },
    // Biologie (cykly) — accessors are null-safe; absent for characters without the sub-state
    { k: "bio.testo", g: "Biologie", label: "Testosteron", get: (c) => c?.bio?.testosterone, min: 0, max: 100 },
    { k: "bio.estradiol", g: "Biologie", label: "Estradiol", get: (c) => c?.bio?.cycle?.estradiol, min: 0, max: 100 },
    { k: "bio.progest", g: "Biologie", label: "Progesteron", get: (c) => c?.bio?.cycle?.progesterone, min: 0, max: 100 },
    { k: "bio.cycPain", g: "Biologie", label: "Cyklus: bolest", get: (c) => c?.bio?.cycle?.symptomPain, min: 0, max: 100 },
    { k: "bio.cycBreast", g: "Biologie", label: "Cyklus: citlivost prsou", get: (c) => c?.bio?.cycle?.symptomBreastTender, min: 0, max: 100 },
    { k: "bio.cycBloat", g: "Biologie", label: "Cyklus: nadýmání", get: (c) => c?.bio?.cycle?.symptomBloat, min: 0, max: 100 },
    { k: "bio.cycLibido", g: "Biologie", label: "Cyklus: libido ×", get: (c) => c?.bio?.cycle?.libidoMod, min: 0.5, max: 1.5 },
    { k: "bio.nutCal", g: "Biologie", label: "Nutrice: kalorie", get: (c) => c?.bio?.nutrition?.calories, min: 0, max: 100 },
    { k: "bio.nutVitD", g: "Biologie", label: "Nutrice: vitamin D", get: (c) => c?.bio?.nutrition?.vitaminD, min: 0, max: 100 },
    { k: "bio.nutIron", g: "Biologie", label: "Nutrice: železo", get: (c) => c?.bio?.nutrition?.iron, min: 0, max: 100 },
    { k: "bio.nutProtein", g: "Biologie", label: "Nutrice: bílkoviny", get: (c) => c?.bio?.nutrition?.protein, min: 0, max: 100 },
    { k: "bio.nutGlucose", g: "Biologie", label: "Nutrice: glukóza", get: (c) => c?.bio?.nutrition?.bloodGlucose, min: 0, max: 100 },
];

const DEFAULT_METRICS = [
    "psy.valence", "psy.arousal", "psy.dominance", "psy.stress", "psy.mood", "psy.cog",
    "phys.energy", "phys.hunger", "phys.thirst", "phys.cortisol", "phys.allostatic", "phys.immune",
];

function loadSelectedKeys() {
    try {
        const s = JSON.parse(localStorage.getItem("wo.chartMetrics"));
        if (Array.isArray(s) && s.length) return new Set(s);
    } catch (e) { /* ignore */ }
    return new Set(DEFAULT_METRICS);
}
function saveSelectedKeys() {
    try { localStorage.setItem("wo.chartMetrics", JSON.stringify([...selectedKeys])); } catch (e) { /* ignore */ }
}
let selectedKeys = loadSelectedKeys();

function sparkline(label, series, lo, hi) {
    const wrap = el("div", { class: "spark" });
    const head = el("div", { class: "spark-head" });
    head.appendChild(el("span", { class: "spark-label", text: label }));
    const cur = series.length ? series[series.length - 1] : null;
    head.appendChild(el("span", { class: "spark-val", text: cur == null ? "—" : cur.toFixed(2) }));
    wrap.appendChild(head);

    const W = 100, H = 30;
    const svg = svgEl("svg", { class: "spark-svg", viewBox: `0 0 ${W} ${H}`, preserveAspectRatio: "none" });
    if (series.length >= 2) {
        let mn = lo, mx = hi;
        if (mn === undefined || mx === undefined) { mn = Math.min(...series); mx = Math.max(...series); }
        if (mx - mn < 1e-9) mx = mn + 1;
        const n = series.length;
        const pts = series.map((v, i) => {
            const x = (i / (n - 1)) * W;
            const y = H - ((v - mn) / (mx - mn)) * H;
            return `${x.toFixed(1)},${y.toFixed(1)}`;
        }).join(" ");
        svg.appendChild(svgEl("polyline", { class: "spark-line", points: pts, fill: "none" }));
    }
    wrap.appendChild(svg);
    return wrap;
}

function renderCharts() {
    const box = el("div", { class: "detail-section" });
    box.appendChild(el("h4", { text: `Vývoj v čase (${history.length} vzorků)` }));
    const grid = el("div", { class: "chart-grid" });
    const chosen = METRIC_CATALOG.filter((m) => selectedKeys.has(m.k));
    if (!chosen.length) {
        grid.appendChild(el("div", { class: "rel-detail-hint", text: "Žádná metrika nevybraná — viz ⚙ Metriky grafů." }));
    }
    for (const m of chosen) {
        const series = history.map(m.get).filter((v) => typeof v === "number");
        grid.appendChild(sparkline(m.label, series, m.min, m.max));
    }
    box.appendChild(grid);
    return box;
}

// Named metric presets, persisted in localStorage as { name: [keys] }.
function loadPresets() {
    try { return JSON.parse(localStorage.getItem("wo.chartPresets")) || {}; } catch (e) { return {}; }
}
function savePresets(p) {
    try { localStorage.setItem("wo.chartPresets", JSON.stringify(p)); } catch (e) { /* ignore */ }
}
function applySelection(keys) {
    selectedKeys = new Set(keys);
    saveSelectedKeys();
    buildMetricPicker();
    renderDetail();
}

// Static metrics picker (built once + on explicit actions; not wiped by the per-tick re-render).
function buildMetricPicker() {
    const body = document.getElementById("metric-picker-body");
    if (!body) return;
    clear(body);

    // Toolbar: select all / clear all / save preset
    const tb = el("div", { class: "mp-toolbar" });
    const allBtn = el("button", { class: "mp-btn", text: "Vše" });
    allBtn.type = "button";
    allBtn.addEventListener("click", () => applySelection(METRIC_CATALOG.map((m) => m.k)));
    const noneBtn = el("button", { class: "mp-btn", text: "Nic" });
    noneBtn.type = "button";
    noneBtn.addEventListener("click", () => applySelection([]));
    const nameInp = document.createElement("input");
    nameInp.type = "text";
    nameInp.placeholder = "název presetu";
    nameInp.className = "mp-name";
    const saveBtn = el("button", { class: "mp-btn", text: "Uložit preset" });
    saveBtn.type = "button";
    saveBtn.addEventListener("click", () => {
        const name = nameInp.value.trim();
        if (!name) return;
        const p = loadPresets();
        p[name] = [...selectedKeys];
        savePresets(p);
        nameInp.value = "";
        buildMetricPicker();
    });
    tb.appendChild(allBtn);
    tb.appendChild(noneBtn);
    tb.appendChild(nameInp);
    tb.appendChild(saveBtn);
    body.appendChild(tb);

    // Saved presets (apply / delete)
    const presets = loadPresets();
    const names = Object.keys(presets);
    if (names.length) {
        const pr = el("div", { class: "mp-presets" });
        for (const name of names) {
            const chip = el("span", { class: "mp-preset" });
            const apply = el("button", { class: "mp-preset-apply", text: name });
            apply.type = "button";
            apply.title = "použít preset";
            apply.addEventListener("click", () => applySelection(presets[name]));
            const del = el("button", { class: "mp-preset-del", text: "×" });
            del.type = "button";
            del.title = "smazat preset";
            del.addEventListener("click", () => {
                const p = loadPresets();
                delete p[name];
                savePresets(p);
                buildMetricPicker();
            });
            chip.appendChild(apply);
            chip.appendChild(del);
            pr.appendChild(chip);
        }
        body.appendChild(pr);
    }

    // Grouped checkboxes
    const groupsWrap = el("div", { class: "mp-groups" });
    const groups = new Map();
    for (const m of METRIC_CATALOG) {
        if (!groups.has(m.g)) groups.set(m.g, []);
        groups.get(m.g).push(m);
    }
    for (const [g, items] of groups) {
        const gd = el("div", { class: "mp-group" });
        gd.appendChild(el("div", { class: "mp-group-title", text: g }));
        const wrap = el("div", { class: "mp-items" });
        for (const m of items) {
            const lab = el("label", { class: "mp-item" });
            const cb = document.createElement("input");
            cb.type = "checkbox";
            cb.checked = selectedKeys.has(m.k);
            cb.addEventListener("change", () => {
                if (cb.checked) selectedKeys.add(m.k); else selectedKeys.delete(m.k);
                saveSelectedKeys();
                renderDetail();
            });
            lab.appendChild(cb);
            lab.appendChild(document.createTextNode(" " + m.label));
            wrap.appendChild(lab);
        }
        gd.appendChild(wrap);
        groupsWrap.appendChild(gd);
    }
    body.appendChild(groupsWrap);
}

function renderDetail() {
    const box = $("rel-detail");
    clear(box);

    if (!selectedId) {
        box.appendChild(el("div", { class: "rel-detail-hint", text: "Klikni na postavu (v grafu nebo ve Vitálech) a uvidíš její pohyb, fyziologii, psychiku a vývoj vztahů." }));
        return;
    }

    const c = last.characters.find((x) => x.id === selectedId);
    const p = prevCharById.get(selectedId);

    const h = el("h3", { text: (c ? c.name : nameById.get(selectedId) || selectedId.slice(0, 8)) });
    if (isDead(selectedId)) h.appendChild(el("span", { class: "dead-badge", text: "✝ mrtvá" }));
    const detailPartner = partnerNameOf(selectedId);
    if (detailPartner) h.appendChild(el("span", { class: "partner-badge", text: "♥ partner: " + detailPartner }));
    box.appendChild(h);

    if (isDead(selectedId) && c?.deathCause) {
        box.appendChild(el("div", { class: "death-cause", text: "☠ Důvod úmrtí: " + c.deathCause }));
    }

    if (c) {
        // Live charts of selected metrics
        box.appendChild(renderCharts());

        // Chosen interaction this tick
        if (c.interaction) {
            const tgt = c.interaction.targetId ? (nameById.get(c.interaction.targetId) || c.interaction.targetId.slice(0, 8)) : "—";
            const iRows = [row("Akt", c.interaction.act), row("S kým", tgt)];
            // TEMPORARY mode-1 Czech gloss of the act (see TemporaryCzechActRealizer) — the sentence
            // itself, shown above the structured dump.
            if (typeof c.interaction.utterance === "string" && c.interaction.utterance) {
                const ur = el("div", { class: "rel-dim wide" });
                ur.appendChild(el("span", { class: "k", text: "Říká" }));
                ur.appendChild(el("span", { class: "v", text: "»" + c.interaction.utterance + "«" }));
                iRows.push(ur);
            }
            if (c.interaction.content) {
                const cr = el("div", { class: "rel-dim wide" });
                cr.appendChild(el("span", { class: "k", text: "Obsah" }));
                cr.appendChild(el("span", { class: "v", text: c.interaction.content }));
                iRows.push(cr);
            }
            box.appendChild(section("Zvolená interakce", iRows));
        }

        // Dialogue log — the running conversation: what this character said (→) and heard (←).
        if (Array.isArray(c.recentDialogue) && c.recentDialogue.length) {
            const feed = el("div", { class: "dialogue-feed" });
            for (const line of c.recentDialogue) {
                const ln = el("div", { class: "dlg-line " + (line.outgoing ? "dlg-out" : "dlg-in") });
                ln.appendChild(el("span", { class: "dlg-who", text: (line.outgoing ? "→ " : "← ") + line.other }));
                ln.appendChild(el("span", { class: "dlg-text", text: "»" + line.text + "«" }));
                ln.appendChild(el("span", { class: "dlg-time", text: line.time }));
                feed.appendChild(ln);
            }
            box.appendChild(section("Rozhovory", [feed]));
        }

        // Dialogue: how this character subjectively read an act said to it — shown only when its
        // interpretation diverged from the objective act (the "unreliable witness").
        if (c.heardInterpretation) {
            box.appendChild(section("Slyšel a vyložil si", [row("Interpretace", c.heardInterpretation)]));
        }

        // Movement
        const trailNames = (c.trail || []).map((id) => locNameById.get(id) || id);
        const trailRow = el("div", { class: "rel-dim wide" });
        trailRow.appendChild(el("span", { class: "k", text: "Stopa" }));
        trailRow.appendChild(el("span", { class: "v", text: trailNames.length ? trailNames.join(" → ") : "—" }));
        box.appendChild(section("Pohyb", [
            row("Lokace", c.location),
            row("Akce", c.currentAction || "—"),
            row("Na cestě do", c.travelingTo || "—"),
            row("Povolání", c.occupation || "—"),
            trailRow,
        ]));

        // Physiology (full) — metrics already drawn as charts are omitted here (4th item = metric key).
        appendSection(box, "Fyziologie", c, p, [
            ["Energie", (x) => x?.energy, 1, "phys.energy"], ["Hlad", (x) => x?.hunger, 1, "phys.hunger"], ["Žízeň", (x) => x?.thirst, 1, "phys.thirst"],
            ["Bolest", (x) => x?.pain, 1, "phys.pain"], ["Spánkový dluh (h)", (x) => x?.sleepDebtHours, 1, "phys.sleepDebt"], ["Imunita", (x) => x?.immuneLoad, 1, "phys.immune"],
            ["Kortizol", (x) => x?.cortisol, 1, "phys.cortisol"], ["Alostatická zátěž", (x) => x?.allostaticLoad, 1, "phys.allostatic"], ["Fyz. únava", (x) => x?.physicalFatigue, 1, "phys.fatigue"],
            ["Tělesná teplota Δ°C", (x) => x?.bodyTempDelta, 2, "phys.temp"], ["Akutní arousal (SAM)", (x) => x?.physio?.acuteArousal, 1, "phys.sam"],
            ["Zotavovací dluh (h)", (x) => x?.physio?.recoveryDebtHours], ["Spánková setrvačnost (h)", (x) => x?.physio?.sleepInertiaHours, 2],
            ["Chronická bolest (dny)", (x) => x?.physio?.chronicPainDays], ["Cirkadiánní posun (h)", (x) => x?.physio?.circadianPhaseShiftHours, 2],
            ["Spánkový tlak (Process S)", (x) => x?.physio?.processS, 3, "phys.processS"],
        ]);

        // Body (energy stores); BMI under 18.5 is marked by text colour only.
        if (c.body && typeof c.body.weightKg === "number") {
            const b = c.body;
            const bmiRow = row("BMI", b.bmi.toFixed(1));
            if (b.bmi > 0 && b.bmi < 18.5) bmiRow.classList.add("underweight");
            box.appendChild(section("Tělo", [
                row("Váha (kg)", b.weightKg.toFixed(1)),
                bmiRow,
                row("Tuk (%)", b.bodyFatPct.toFixed(1)),
                row("Tuk (kg)", b.fatKg.toFixed(1)),
                row("Libová hmota (kg)", b.leanKg.toFixed(1)),
                row("Obsah střev (kcal)", b.gutKcal.toFixed(0)),
            ]));
        }

        // Psychology (full)
        const psyRows = accRows(c, p, [
            ["Valence", (x) => x?.valence, 2, "psy.valence"], ["Arousal", (x) => x?.arousal, 2, "psy.arousal"], ["Dominance", (x) => x?.dominance, 2, "psy.dominance"],
            ["Stres", (x) => x?.stress, 1, "psy.stress"], ["Nálada", (x) => x?.moodBaseline, 1, "psy.mood"], ["Kognitivní zátěž", (x) => x?.cognitiveLoad, 1, "psy.cog"],
            ["Potřeba: sociální", (x) => x?.needSocial, 1, "psy.nSocial"], ["Potřeba: intimita", (x) => x?.needIntimacy, 1, "psy.nIntim"],
            ["Potřeba: výkon", (x) => x?.needAchievement, 1, "psy.nAch"], ["Potřeba: péče", (x) => x?.needCare, 1, "psy.nCare"], ["Potřeba: bezpečí", (x) => x?.needSafety, 1, "psy.nSafe"],
        ]);
        psyRows.unshift(row("Emoce", c.emotion));
        if (c.sicknessWithdraw) psyRows.push(row("Nemocenské stažení", "ano"));
        box.appendChild(section("Psychika", psyRows));

        // Behavior drives
        appendSection(box, "Pudy (chování)", c, p, [
            ["Odpočinek", (x) => x?.drives?.rest, 1, "drv.rest"], ["Jídlo", (x) => x?.drives?.food, 1, "drv.food"], ["Voda", (x) => x?.drives?.water, 1, "drv.water"],
            ["Sounáležitost", (x) => x?.drives?.belonging, 1, "drv.belong"], ["Kompetence", (x) => x?.drives?.competence, 1, "drv.comp"], ["Intimita", (x) => x?.drives?.intimacy, 1, "drv.intim"],
        ]);

        // Biology (cycles) — only the sub-states that apply to this character
        const bio = c.bio || {};
        const bioRows = [];
        if (typeof bio.testosterone === "number") {
            bioRows.push(...accRows(c, p, [["Testosteron", (x) => x?.bio?.testosterone, 1, "bio.testo"]]));
        }
        if (bio.cycle) {
            bioRows.push(row("Fáze cyklu", bio.cycle.phase));
            bioRows.push(row("Den v cyklu", bio.cycle.dayInCycle));
            bioRows.push(row("Ovulační okno", bio.cycle.ovulationWindow ? "ano" : "ne"));
            bioRows.push(...accRows(c, p, [
                ["Estradiol", (x) => x?.bio?.cycle?.estradiol, 1, "bio.estradiol"],
                ["Progesteron", (x) => x?.bio?.cycle?.progesterone, 1, "bio.progest"],
                ["Bolest (cyklus)", (x) => x?.bio?.cycle?.symptomPain, 1, "bio.cycPain"],
                ["Citlivost prsou", (x) => x?.bio?.cycle?.symptomBreastTender, 1, "bio.cycBreast"],
                ["Nadýmání", (x) => x?.bio?.cycle?.symptomBloat, 1, "bio.cycBloat"],
                ["Libido (×)", (x) => x?.bio?.cycle?.libidoMod, 2, "bio.cycLibido"],
            ]));
            if (bio.cycle.pmddActive) bioRows.push(row("PMDD", "aktivní"));
            bioRows.push(row("Délka cyklu", bio.cycle.currentCycleLength));
        }
        if (bio.nutrition) {
            bioRows.push(...accRows(c, p, [
                ["Kalorie", (x) => x?.bio?.nutrition?.calories, 1, "bio.nutCal"],
                ["Vitamin D", (x) => x?.bio?.nutrition?.vitaminD, 1, "bio.nutVitD"],
                ["Železo", (x) => x?.bio?.nutrition?.iron, 1, "bio.nutIron"],
                ["Bílkoviny", (x) => x?.bio?.nutrition?.protein, 1, "bio.nutProtein"],
                ["Glukóza", (x) => x?.bio?.nutrition?.bloodGlucose, 1, "bio.nutGlucose"],
                ["Od jídla (h)", (x) => x?.bio?.nutrition?.postMealHours, 1],
            ]));
        }
        if (bioRows.length) box.appendChild(section("Biologie (cykly)", bioRows));

        // Reproduction
        const rr = c.reproduction || {};
        const reproRows = [row("Antikoncepce", rr.contraception || "—")];
        if (rr.fertileWindow) reproRows.push(row("Plodné okno", "ano"));
        if (rr.pregnant) {
            reproRows.push(row("Těhotná", `ano · ${rr.trimester}. trimestr`));
            reproRows.push(row("Dní těhotná", rr.daysPregnant));
            reproRows.push(row("Do porodu (dní)", rr.dueInDays));
            reproRows.push(row("Zjištěno", rr.discovered ? "ano" : "ne"));
            reproRows.push(row("Druhý rodič", rr.otherParent || "—"));
        }
        if (rr.postpartum) {
            reproRows.push(row("Po porodu", `${rr.postpartumPhase} · ${rr.postpartumDays} dní`));
        }
        box.appendChild(section("Reprodukce", reproRows));

        // Pantry / inventory — carried food & drink with remaining freshness (food-economy Tier 1)
        if (c.pantry && c.pantry.length > 0) {
            const panRows = [];
            for (const it of c.pantry) {
                panRows.push(dimRow(it.displayName, Math.round(it.freshness * 100), undefined));
            }
            box.appendChild(section(`Spíž (${c.pantry.length})`, panRows));
        }

        // Social status (Dominance + Prestige — two orthogonal axes, never collapsed)
        if (c.socialStatus) {
            const ss = c.socialStatus;
            const ssRows = [
                dimRow("Dominance", ss.dominance, undefined),
                dimRow("Prestiž", ss.prestige, undefined),
                dimRow("Stabilita hierarchie", ss.hierarchyStability * 100, undefined),
            ];
            box.appendChild(section("Emergentní status", ssRows));
        }

        // Bereavement — active grief losses
        if (c.losses && c.losses.length > 0) {
            const berRows = [];
            for (const loss of c.losses) {
                const nm = loss.deceasedName || loss.deceasedId.slice(0, 8);
                const kinTxt = loss.kinRole && loss.kinRole !== "None" ? ` (${loss.kinRole})` : "";
                berRows.push(row("Zemřel/a" + kinTxt, nm));
                berRows.push(dimRow("Intenzita žalu", loss.griefIntensity, undefined));
                berRows.push(row("Trajektorie", loss.trajectory));
                berRows.push(row("Pouto", loss.bond));
                berRows.push(row("Pohřben/a", loss.buried ? "ano" : "ne"));
            }
            box.appendChild(section("Truchlení (DPM)", berRows));
        }

        // Self-concept
        appendSection(box, "Sebepojetí", c, p, [
            ["Sebevědomí", (x) => x?.self?.selfEsteem, 3, "self.esteem"], ["Sebe-diskrepance", (x) => x?.self?.selfDiscrepancy, 3, "self.discr"],
            ["Vnímaná otevřenost", (x) => x?.self?.perceivedOpenness, 3], ["Vnímaná svědomitost", (x) => x?.self?.perceivedConscientiousness, 3],
            ["Vnímaná extraverze", (x) => x?.self?.perceivedExtraversion, 3], ["Vnímaná přívětivost", (x) => x?.self?.perceivedAgreeableness, 3],
            ["Vnímaný neuroticismus", (x) => x?.self?.perceivedNeuroticism, 3],
        ]);

        // Values (Schwartz)
        appendSection(box, "Hodnoty (Schwartz)", c, p, [
            ["Benevolence", (x) => x?.values?.benevolence, 3, "val.benev"], ["Univerzalismus", (x) => x?.values?.universalism, 3, "val.univ"],
            ["Samostatnost", (x) => x?.values?.selfDirection, 3, "val.selfdir"], ["Stimulace", (x) => x?.values?.stimulation, 3, "val.stim"],
            ["Hédonismus", (x) => x?.values?.hedonism, 3, "val.hedon"], ["Úspěch", (x) => x?.values?.achievement, 3, "val.achiev"],
            ["Moc", (x) => x?.values?.power, 3, "val.power"], ["Bezpečí", (x) => x?.values?.security, 3, "val.secur"],
            ["Konformita", (x) => x?.values?.conformity, 3, "val.conf"], ["Tradice", (x) => x?.values?.tradition, 3, "val.trad"],
        ]);

        // Interests (RIASEC)
        appendSection(box, "Zájmy (RIASEC)", c, p, [
            ["Realistické", (x) => x?.interests?.realistic, 3, "int.real"], ["Investigativní", (x) => x?.interests?.investigative, 3, "int.inv"],
            ["Umělecké", (x) => x?.interests?.artistic, 3, "int.art"], ["Sociální", (x) => x?.interests?.social, 3, "int.soc"],
            ["Podnikavé", (x) => x?.interests?.enterprising, 3, "int.ent"], ["Konvenční", (x) => x?.interests?.conventional, 3, "int.conv"],
        ]);
    }

    // Relationships — sorted by how developed the bond is (deepest first).
    const outgoing = last.edges
        .filter((e) => e.from === selectedId)
        .sort((a, b) => relDevelopment(b) - relDevelopment(a));
    const relBox = el("div", { class: "detail-section" });
    relBox.appendChild(el("h4", { text: "Vztahy (od nejrozvinutějšího)" }));
    if (!outgoing.length) {
        relBox.appendChild(el("div", { class: "rel-detail-hint", text: "Zatím žádné výrazné vztahy." }));
    } else {
        for (const e of outgoing) {
            const k = edgeKey(e);
            const prev = prevEdgeMap.get(k);
            const trend = relTrend(k);
            const forecast = relForecast(e, trend);
            const arrow = trend.dir === "up" ? "↗" : trend.dir === "down" ? "↘" : "→";
            const t = el("div", { class: "rel-target" });
            const nm = el("div", { class: "rel-name", text: "→ " + (nameById.get(e.to) || e.to.slice(0, 8)) });
            const kin = kinLabel(e.kinRole);
            if (kin) nm.appendChild(el("span", { class: "pic", text: " · " + kin }));
            nm.appendChild(el("span", { class: "pic " + (trend.dir === "up" ? "trend-up" : trend.dir === "down" ? "trend-down" : "trend-flat"), text: ` · rozvoj: ${Math.round(relDevelopment(e))} ${arrow}` }));
            nm.appendChild(el("span", { class: "pic", text: " · interakcí: " + e.positiveInteractions }));
            if (e.contemptuouslyDestroyed) nm.appendChild(el("span", { class: "pic flag-bad", text: " · pohrdání" }));
            if (e.dissolutionConsidered) nm.appendChild(el("span", { class: "pic flag-bad", text: " · zvažuje rozchod" }));
            t.appendChild(nm);

            // Prediction badge — inferred near-term outcome from Rusbult model + repair signals + trend.
            t.appendChild(el("div", { class: "rel-forecast " + forecast.cls, text: "🔮 " + forecast.text }));

            // Mutuality — compare this bond (A→B) with the reciprocal (B→A).
            const recip = lastEdgeMap.get(e.to + "|" + e.from);
            const myDev = Math.round(relDevelopment(e));
            if (!recip) {
                t.appendChild(el("div", { class: "rel-mutual fc-warn", text: `↔ jednostranný — neopětováno (ty ${myDev})` }));
            } else {
                const theirDev = Math.round(relDevelopment(recip));
                const diff = myDev - theirDev;
                let mu, cls;
                if (Math.abs(diff) <= 15) { mu = `vzájemný ≈ (ty ${myDev} / on ${theirDev})`; cls = "fc-good"; }
                else if (diff > 15) { mu = `jednostranný — investuješ víc (ty ${myDev} / on ${theirDev})`; cls = "fc-warn"; }
                else { mu = `jednostranný — druhý víc (ty ${myDev} / on ${theirDev})`; cls = "fc-warn"; }
                t.appendChild(el("div", { class: "rel-mutual " + cls, text: "↔ " + mu }));
            }

            const dims = el("div", { class: "rel-dims" });
            for (const [label, key] of DIMENSIONS) {
                dims.appendChild(dimRow(label, e[key], prev ? prev[key] : undefined));
            }
            t.appendChild(dims);

            // Development trajectory over recent ticks (auto-scaled).
            const hist = relHist.get(k);
            if (hist && hist.length >= 2) t.appendChild(sparkline("Vývoj vztahu", hist, undefined, undefined));

            relBox.appendChild(t);
        }
    }
    box.appendChild(relBox);
}

// A plain label/value row (no trend) for textual fields.
function row(label, value) {
    const r = el("div", { class: "rel-dim" });
    r.appendChild(el("span", { class: "k", text: label }));
    r.appendChild(el("span", { class: "v", text: String(value) }));
    return r;
}

// ── Incoming messages ──────────────────────────────────────────────────────────
let speedSynced = false;
connection.on("Tick", (state) => {
    $("clock").textContent = state.time;
    if (typeof state.elapsed === "string") $("elapsed").textContent = "⏱ " + state.elapsed;
    if (typeof state.realElapsed === "string") $("realElapsed").textContent = "🕒 " + state.realElapsed;
    reflectPaused(state.paused);

    // Reflect the server's configured tempo in the sliders, once.
    if (!speedSynced && typeof state.delayMs === "number") {
        speed.value = state.delayMs;
        $("speedVal").textContent = state.delayMs + " ms";
        if (typeof state.tickMinutes === "number") {
            tickmin.value = state.tickMinutes;
            $("tickminVal").textContent = state.tickMinutes + " min/tik";
        }
        speedSynced = true;
    }

    const statusById = new Map(state.characters.map((c) => [c.id, c.status]));
    for (const c of state.characters) nameById.set(c.id, c.name);
    for (const l of state.locations) locNameById.set(l.id, l.displayName);

    // Shift trend history: previous ← last current, then capture new current.
    prevEdgeMap = lastEdgeMap;
    lastEdgeMap = new Map(state.edges.map((e) => [edgeKey(e), e]));

    // Accumulate each edge's development trajectory (for trend + forecast in the detail panel).
    for (const e of state.edges) {
        const k = edgeKey(e);
        let h = relHist.get(k);
        if (!h) { h = []; relHist.set(k, h); }
        h.push(relDevelopment(e));
        if (h.length > REL_HIST_CAP) h.shift();
    }
    prevCharById = lastCharById;
    lastCharById = new Map(state.characters.map((c) => [c.id, c]));
    last = { characters: state.characters, edges: state.edges, statusById };

    // Accumulate the selected character's history for the charts.
    if (selectedId) {
        if (histId !== selectedId) { history = []; histId = selectedId; }
        const cur = lastCharById.get(selectedId);
        if (cur) {
            history.push(cur);
            if (history.length > HISTORY_MAX) history.shift();
        }
    }

    const total = state.characters.length;
    const alive = state.characters.filter((c) => c.status !== "Dead").length;
    $("popcount").textContent = `👥 ${total} (živých ${alive})`;

    lastState = state;
    renderVitals(state.characters);
    renderMap(state);
    renderGraph();
    renderDetail();
});

const feed = $("feed");
connection.on("Narrative", (entry) => {
    const li = el("li", { class: entry.priority });
    li.appendChild(el("span", { class: "t", text: entry.time }));
    li.appendChild(document.createTextNode(entry.text));
    feed.prepend(li);
    while (feed.childElementCount > 200) feed.removeChild(feed.lastChild);
});

// ── Connection lifecycle ───────────────────────────────────────────────────────
connection.onreconnecting(() => { conn.textContent = "připojuji…"; });
connection.onreconnected(() => { conn.textContent = "připojeno"; });
connection.onclose(() => { conn.textContent = "odpojeno"; });

buildMetricPicker();

connection.start()
    .then(() => { conn.textContent = "připojeno"; })
    .catch((err) => { conn.textContent = "chyba spojení"; console.error(err); });
