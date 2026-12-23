// A throttle full screen (R7b, prototype §5b): keep the screen awake while driving, and fill the screen where the browser
// can. The whole page goes full screen (not the card alone), so the link banner and error toasts still show over it; the
// card's fixed overlay covers the frame. An iPhone cannot go full screen from a page: there the overlay (and the
// home-screen app) does it. When the browser leaves full screen itself (Escape, the back gesture) the card is told.
let lock = null;
let wanted = false;
let owner = null;

async function wake() {
    if (!wanted || !('wakeLock' in navigator) || document.visibilityState !== 'visible') return;
    try {
        const got = await navigator.wakeLock.request('screen');
        if (wanted) lock = got;
        else got.release().catch(() => {}); // left while the request was pending
    } catch {
        lock = null; // refused (low battery, no permission): the throttle still works
    }
}

function onVisible() {
    if (document.visibilityState === 'visible' && wanted) wake();
}

function onFullscreenChange() {
    if (!document.fullscreenElement && wanted && owner) {
        const card = owner;
        owner = null;
        card.invokeMethodAsync('BrowserLeftFullScreen').catch(() => {});
    }
}

export async function enter(card) {
    wanted = true;
    owner = card;
    document.addEventListener('visibilitychange', onVisible);
    document.addEventListener('fullscreenchange', onFullscreenChange);
    await wake();
    const standalone = window.matchMedia?.('(display-mode: standalone)').matches || navigator.standalone;
    const page = document.documentElement;
    if (!standalone && page.requestFullscreen && !document.fullscreenElement) {
        try { await page.requestFullscreen({ navigationUI: 'hide' }); } catch { /* not allowed here: the overlay is enough */ }
    }
}

export async function leave() {
    wanted = false;
    owner = null;
    document.removeEventListener('visibilitychange', onVisible);
    document.removeEventListener('fullscreenchange', onFullscreenChange);
    try { await lock?.release(); } catch { /* already gone */ }
    lock = null;
    if (document.fullscreenElement && document.exitFullscreen) {
        try { await document.exitFullscreen(); } catch { /* already out */ }
    }
}
