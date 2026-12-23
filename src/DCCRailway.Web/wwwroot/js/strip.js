// The no-wrap strip (Components/Parts/Strip.razor): does its row of items fit, and scroll it by whole items.
// fits(element, dotnet) also watches the element: when its size changes it calls dotnet.Remeasure(), so the strip
// shows or hides its arrows and menu as the window changes.
const watched = new WeakMap();

export function fits(element, dotnet) {
    const items = element?.querySelector('.dcc-strip-items');
    if (!items) return true;
    if (dotnet && !watched.has(element) && 'ResizeObserver' in window) {
        let last = element.clientWidth;
        const observer = new ResizeObserver(() => {
            if (element.clientWidth === last) return;
            last = element.clientWidth;
            dotnet.invokeMethodAsync('Remeasure').catch(() => observer.disconnect());
        });
        observer.observe(element);
        watched.set(element, observer);
    }
    return items.scrollWidth <= items.clientWidth + 1;
}

export function scrollBy(element, count) {
    const items = element?.querySelector('.dcc-strip-items');
    if (!items) return;
    const first = items.children[0];
    const step = first ? first.getBoundingClientRect().width + 6 : 120;
    items.scrollLeft += step * count;
}
