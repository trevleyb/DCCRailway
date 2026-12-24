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

// The panel editor's drawing box: how wide it is, for Fit.
export function width(box) {
    return box ? box.clientWidth : 0;
}

// The panel editor's drawing: while a stroke tool is chosen (data-draws, with touch-action: none in the CSS), a press keeps the
// pointer, so a drag that leaves the drawing still ends there. With any other tool a finger scrolls the drawing as usual.
export function editor(layer) {
    if (!layer || layer.dataset.dccEditor) return;
    layer.dataset.dccEditor = "1";
    layer.addEventListener("pointerdown", e => {
        if (layer.dataset.draws === "true") layer.setPointerCapture(e.pointerId);
    });
    // The picked piece's corner handle: the drag that follows is the drawing's, wherever it is lifted.
    layer.parentElement?.addEventListener("pointerdown", e => {
        if (e.target instanceof Element && e.target.closest(".dcc-pe-resize")) layer.setPointerCapture(e.pointerId);
    });
}

// The panel editor's palette: a drag carries the piece's key, which some browsers need before they will drag at all. What is
// dragged is picked up in Blazor (ondragstart); the drop on the drawing places it.
export function palette(box) {
    if (!box || box.dataset.dccPalette) return;
    box.dataset.dccPalette = "1";
    box.addEventListener("dragstart", e => {
        const item = e.target instanceof Element ? e.target.closest("[data-key]") : null;
        if (!item || !e.dataTransfer) return;
        e.dataTransfer.setData("text/plain", item.dataset.key);
        e.dataTransfer.effectAllowed = "copy";
    });
}
