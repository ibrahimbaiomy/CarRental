// BlazorKit (D65): floating panels in the browser's top layer (the popover attribute), so a panel is never cut off
// by a scrolling popup and never pushes the page. Placed under its field (above it when there is more room there),
// kept inside the screen; below 640 px a sheet along the bottom of the screen. A pointer down outside the panel and
// its field asks the component to close (CloseFromOutside).
const open = new Map();
const margin = 8;

export function openPanel(panel, anchor, component, options) {
    closePanel(panel);
    if (typeof panel.showPopover === "function") {
        panel.showPopover();
    }

    const place = () => placePanel(panel, anchor, options || {});
    // Only a scroll that can move the field re-places the panel: the panel's own scroll (it scrolls when taller
    // than the room it has) must not, or placing would reset it to the top while the user scrolls to "Done".
    const scrolled = event => {
        if (!(event.target instanceof Node && panel.contains(event.target))) {
            place();
        }
    };
    const down = event => {
        if (!panel.contains(event.target) && !anchor.contains(event.target)) {
            component.invokeMethodAsync("CloseFromOutside");
        }
    };
    window.addEventListener("scroll", scrolled, true);
    window.addEventListener("resize", place);
    document.addEventListener("pointerdown", down, true);
    open.set(panel, { place, scrolled, down });
    place();
}

export function closePanel(panel) {
    const state = open.get(panel);
    if (!state) {
        return;
    }

    window.removeEventListener("scroll", state.scrolled, true);
    window.removeEventListener("resize", state.place);
    document.removeEventListener("pointerdown", state.down, true);
    open.delete(panel);
    if (typeof panel.hidePopover === "function" && panel.isConnected) {
        try { panel.hidePopover(); } catch { /* already hidden */ }
    }
}

// options.sheet === false: never a bottom sheet (a list under a text field, where the phone keyboard sits);
// options.matchWidth: at least as wide as the field. Placing clears the height limit to measure, which would reset
// the panel's own scroll, so its scroll position is put back.
function placePanel(panel, anchor, options) {
    const scrollTop = panel.scrollTop;
    try {
        placeOnce(panel, anchor, options);
    } finally {
        panel.scrollTop = scrollTop;
    }
}

function placeOnce(panel, anchor, options) {
    const vw = document.documentElement.clientWidth;
    const vh = window.innerHeight;
    const s = panel.style;
    s.position = "fixed";
    s.margin = "0";
    s.zIndex = "1000";
    s.overflowY = "auto";

    if (vw < 640 && options.sheet !== false) {
        s.inset = "auto " + margin + "px " + margin + "px " + margin + "px";
        s.width = "auto";
        s.maxHeight = (vh - 2 * margin) + "px";
        return;
    }

    const r = anchor.getBoundingClientRect();
    s.inset = "auto";
    s.width = "";
    s.maxHeight = "";
    s.minWidth = options.matchWidth ? Math.min(r.width, vw - 2 * margin) + "px" : "";
    s.maxWidth = (vw - 2 * margin) + "px";
    const width = Math.min(panel.offsetWidth, vw - 2 * margin);
    const rtl = getComputedStyle(anchor).direction === "rtl";
    const startEdge = rtl ? r.right - width : r.left;
    s.left = Math.max(margin, Math.min(startEdge, vw - width - margin)) + "px";

    const below = vh - r.bottom - margin - 4;
    const above = r.top - margin - 4;
    const height = panel.scrollHeight;
    if (height <= below || below >= above) {
        s.top = (r.bottom + 4) + "px";
        s.maxHeight = Math.max(below, 160) + "px";
    } else {
        const shown = Math.min(height, above);
        s.top = Math.max(margin, r.top - 4 - shown) + "px";
        s.maxHeight = above + "px";
    }
}

/** Places an open panel again (its content changed size). */
export function placeOpenPanel(panel) {
    open.get(panel)?.place();
}

/** The user asked for less motion (no slideshow). */
export function prefersReducedMotion() {
    return window.matchMedia("(prefers-reduced-motion: reduce)").matches;
}

/**
 * A combobox field (DataPicker): while its list is open, the arrow keys, Enter and Escape belong to the list, so the
 * caret does not jump and no form is sent (the component itself keeps Escape from closing an enclosing popup).
 */
export function guardComboKeys(input) {
    input.addEventListener("keydown", event => {
        if (input.getAttribute("aria-expanded") === "true" && ["ArrowDown", "ArrowUp", "Enter", "Escape"].includes(event.key)) {
            event.preventDefault();
        }
    });
}
