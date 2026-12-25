// The app's sounds (wwwroot/sounds): each loaded once, then played from the start each time. A browser refuses to play before
// the page has been touched (its autoplay rule): such a sound is skipped without a word. The same sound twice within
// GAP ms plays once, so a route setting many turnouts at once, or a burst of events, is not a rattle.
const GAP = 90;
const base = new URL("../sounds/", import.meta.url);
const audio = new Map();
const last = new Map();

function load(name) {
    let a = audio.get(name);
    if (!a) {
        a = new Audio(new URL(name + ".m4a", base).href);
        a.preload = "auto";
        audio.set(name, a);
    }
    return a;
}

export function play(name) {
    const now = performance.now();
    if (now - (last.get(name) ?? -Infinity) < GAP) return;
    last.set(name, now);
    const a = load(name);
    try {
        a.currentTime = 0;
        const started = a.play();
        if (started && typeof started.catch === "function") started.catch(() => { /* not touched yet, or the file is missing */ });
    } catch {
        // an audio element that cannot play here: no sound
    }
}
