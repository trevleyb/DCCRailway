// R13: a list table's rows by keyboard. Space and the arrow keys on a row pick and move (the page does that); here they are kept
// from scrolling the page. focusRow() moves the focus to the row the arrows picked.
export function keys(table) {
    if (!table || table.dccKeys) return;
    table.dccKeys = true;
    table.addEventListener("keydown", e => {
        if (e.target instanceof HTMLTableRowElement && (e.key === " " || e.key === "ArrowDown" || e.key === "ArrowUp")) e.preventDefault();
    });
}

export function focusRow(table, id) {
    const row = table && [...table.querySelectorAll("tbody tr")].find(r => r.dataset.id === id);
    if (row) row.focus();
}
