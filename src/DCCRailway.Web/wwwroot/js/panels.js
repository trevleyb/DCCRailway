// The panels on Run trains. A panel's pieces are SVG groups with role=button: Space taps one (in Blazor), and must not also
// scroll the page, which is what a browser does with Space on anything that is not a real button.
export function install(deck) {
    deck.addEventListener("keydown", e => {
        if (e.key === " " && e.target instanceof Element && e.target.closest("svg.dcc-panel [role=button]")) e.preventDefault();
    });
}

// Whether a panel's box scrolls sideways (a panel wider than the screen): then a sideways swipe scrolls it, not moves panels.
export function scrollsSideways(box) {
    return !!box && box.scrollWidth > box.clientWidth + 1;
}

// The size a panel in the box is drawn at, 1 being one drawing unit to a CSS pixel: zooming from a fit starts there.
export function scale(box) {
    const svg = box ? box.querySelector("svg.dcc-panel") : null;
    if (!svg || !svg.viewBox || !svg.viewBox.baseVal.width) return 1;
    const r = svg.getBoundingClientRect(), vb = svg.viewBox.baseVal;
    return Math.min(r.width / vb.width, r.height / vb.height) || 1;
}

// The panel editor's drawing box: how wide it is, for Fit.
export function width(box) {
    return box ? box.clientWidth : 0;
}

// The panel editor's drawing. While a stroke tool is chosen (data-draws, with touch-action: none in the CSS), a press keeps the
// pointer, so a drag that leaves the drawing still ends there; with Select a mouse or pen press keeps it too (moving pieces, or a
// box to pick them), while a finger on empty grid still scrolls. With Select the pointer is a hand over a piece (the map of
// filled cells comes from cells()), and a closed hand while it is dragged. The arrow keys and Ctrl/⌘ A belong to the drawing
// while it has the focus: they move and pick pieces rather than scroll or select the page.
export function editor(layer) {
    if (!layer || layer.dataset.dccEditor) return;
    layer.dataset.dccEditor = "1";
    const filled = e => {
        const map = layer._dccCells;
        if (!map || layer.clientWidth === 0) return false;
        const size = layer.clientWidth / map.cols;
        const c = Math.floor(e.offsetX / size), r = Math.floor(e.offsetY / size);
        return c >= 0 && r >= 0 && c < map.cols && r < map.rows && map.bits.charCodeAt(r * map.cols + c) === 49;
    };
    const selecting = () => layer.dataset.tool === "select";
    layer.addEventListener("pointerdown", e => {
        if (layer.dataset.draws === "true" || (selecting() && e.pointerType !== "touch")) layer.setPointerCapture(e.pointerId);
        if (selecting() && filled(e)) {
            layer.dataset.dragging = "1";
            layer.style.cursor = "grabbing";
        }
    });
    layer.addEventListener("pointermove", e => {
        if (layer.dataset.dragging === "1") return;
        layer.style.cursor = selecting() && filled(e) ? "grab" : "";
    });
    const done = e => {
        delete layer.dataset.dragging;
        layer.style.cursor = selecting() && filled(e) ? "grab" : "";
    };
    layer.addEventListener("pointerup", done);
    layer.addEventListener("pointercancel", done);
    // The picked piece's corner handle: the drag that follows is the drawing's, wherever it is lifted.
    layer.parentElement?.addEventListener("pointerdown", e => {
        if (e.target instanceof Element && e.target.closest(".dcc-pe-resize")) layer.setPointerCapture(e.pointerId);
    });
    layer.closest(".dcc-editor-canvas")?.addEventListener("keydown", e => {
        if (e.target !== e.currentTarget) return;
        if (e.key.startsWith("Arrow") || ((e.ctrlKey || e.metaKey) && (e.key === "a" || e.key === "A"))) e.preventDefault();
    });
}

// Which cells of the drawing hold a piece: one character a cell, row by row, "1" where a piece's box covers it.
export function cells(layer, cols, rows, bits) {
    if (layer) layer._dccCells = { cols, rows, bits };
}

// The panel editor's palette: a drag carries the piece's key, which some browsers need before they will drag at all. What is
// dragged is picked up in Blazor (ondragstart); the drop on the drawing places it, with its top-left cell where the pointer is.
// So the drag shows the piece alone, at the size it will be on the drawing (data-cell, the item's data-w and data-h), held by
// the middle of its first cell, not the whole button with its name, held wherever it was pressed.
export function palette(box) {
    if (!box || box.dataset.dccPalette) return;
    box.dataset.dccPalette = "1";
    box.addEventListener("dragstart", e => {
        const item = e.target instanceof Element ? e.target.closest("[data-key]") : null;
        if (!item || !e.dataTransfer) return;
        e.dataTransfer.setData("text/plain", item.dataset.key);
        e.dataTransfer.effectAllowed = "copy";
        const icon = item.querySelector(".dcc-pe-icon svg");
        if (!icon || !e.dataTransfer.setDragImage) return;
        const cell = Number(item.closest("[data-cell]")?.dataset.cell) || 40;
        const w = (Number(item.dataset.w) || 1) * cell, h = (Number(item.dataset.h) || 1) * cell;
        const ghost = document.createElement("div");
        ghost.className = "dcc-pe-dragging";
        ghost.style.cssText = `position: fixed; left: -${w + 100}px; top: 0; width: ${w}px; height: ${h}px;`;
        const art = icon.cloneNode(true);
        art.setAttribute("width", String(w));
        art.setAttribute("height", String(h));
        ghost.appendChild(art);
        document.body.appendChild(ghost);
        e.dataTransfer.setDragImage(ghost, cell / 2, cell / 2);
        setTimeout(() => ghost.remove(), 0);
    });
}
