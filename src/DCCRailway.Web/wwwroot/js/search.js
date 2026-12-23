// The search row (Shell/SearchRow.razor): ⌘K or Ctrl K anywhere focuses its box; focus(box) for the phone's Find button.
let listening = null;

export function listen(input) {
    if (listening) document.removeEventListener('keydown', listening);
    listening = event => {
        if ((event.metaKey || event.ctrlKey) && !event.altKey && !event.shiftKey && event.key.toLowerCase() === 'k') {
            event.preventDefault();
            input.focus();
            input.select();
        }
    };
    document.addEventListener('keydown', listening);
}

export function stop() {
    if (listening) document.removeEventListener('keydown', listening);
    listening = null;
}

export function focus(input) {
    input?.focus();
}

export function isMac() {
    const platform = navigator.userAgentData?.platform ?? navigator.platform ?? '';
    return /mac|iphone|ipad/i.test(platform);
}
