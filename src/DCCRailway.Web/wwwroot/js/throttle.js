// A throttle full screen (R7b, prototype §5b): keep the screen awake while driving, and fill the screen where the browser
// can (an iPhone cannot make an element full screen; there the card's fixed overlay, and the home-screen app, do it).
let lock = null;
let wanted = false;

async function wake() {
    if (!wanted || !('wakeLock' in navigator) || document.visibilityState !== 'visible') return;
    try {
        lock = await navigator.wakeLock.request('screen');
    } catch {
        lock = null; // refused (low battery, no permission): the throttle still works
    }
}

function onVisible() {
    if (document.visibilityState === 'visible' && wanted) wake();
}

export async function enter(element) {
    wanted = true;
    document.addEventListener('visibilitychange', onVisible);
    await wake();
    const standalone = window.matchMedia?.('(display-mode: standalone)').matches || navigator.standalone;
    if (!standalone && element?.requestFullscreen && !document.fullscreenElement) {
        try { await element.requestFullscreen({ navigationUI: 'hide' }); } catch { /* not allowed here: the overlay is enough */ }
    }
}

export async function leave() {
    wanted = false;
    document.removeEventListener('visibilitychange', onVisible);
    try { await lock?.release(); } catch { /* already gone */ }
    lock = null;
    if (document.fullscreenElement && document.exitFullscreen) {
        try { await document.exitFullscreen(); } catch { /* already out */ }
    }
}
