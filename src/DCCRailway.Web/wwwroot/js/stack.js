// R12: the stacked throttles on Run trains. The track scrolls sideways one throttle at a time (CSS scroll-snap), so a swipe moves
// between them; when it comes to rest, the page is told which throttle shows so the dots follow. show() scrolls to one (a dot, or
// one just added) and notes it as shown, so a swipe straight back from it is still told. R13: follow() tells the page when another
// tab changes the list of throttles; a page that has gone away is never called (its reference is dropped quietly).
const at = track => Math.round(track.scrollLeft / Math.max(1, track.clientWidth));
const quietly = call => { try { call().catch(() => {}); } catch { /* the page is gone */ } };

export function watch(track, page) {
    track.dccShown = at(track);
    let timer;
    track.addEventListener("scroll", () => {
        clearTimeout(timer);
        timer = setTimeout(() => {
            if (!track.isConnected) return;
            const now = at(track);
            if (now === track.dccShown) return;
            track.dccShown = now;
            quietly(() => page.invokeMethodAsync("Shown", now));
        }, 90);
    }, { passive: true });
}

export function show(track, index) {
    track.dccShown = index;
    const smooth = !matchMedia("(prefers-reduced-motion: reduce)").matches;
    track.scrollTo({ left: index * track.clientWidth, behavior: smooth ? "smooth" : "auto" });
}

let following = null;
export function follow(page) {
    unfollow();
    following = e => { if (e.key === "dcc.throttle.list") quietly(() => page.invokeMethodAsync("ListChangedAsync")); };
    window.addEventListener("storage", following);
}

export function unfollow() {
    if (following) window.removeEventListener("storage", following);
    following = null;
}
