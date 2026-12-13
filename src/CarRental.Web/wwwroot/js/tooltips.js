// Shared tooltips (UI guidelines §1.7): every daisyUI `.tooltip[data-tip]` shows its text in one element in the
// browser's top layer (popover="manual"), so no sticky table header, scrolling table card or dropdown can cover or
// clip it. Placed above the element, flipped below when there is no room above, and kept inside the screen; lined
// up with the element's end edge (left in Arabic, right in English), toward the content. Shown on pointer hover and
// keyboard focus, hidden on leave, blur, click, scroll and Escape. Document-level listeners, so they work across
// Blazor renders and enhanced navigation; html.top-tooltips turns off daisyUI's own CSS tooltip. Without
// JavaScript daisyUI's tooltip stays as it was.
(function () {
    const gap = 6;
    const margin = 8;
    let tip = null;
    let anchor = null;

    document.documentElement.classList.add("top-tooltips");

    function element() {
        if (tip && tip.isConnected) {
            return tip;
        }
        tip = document.createElement("div");
        tip.className = "app-tooltip";
        tip.setAttribute("popover", "manual");
        tip.setAttribute("role", "tooltip");
        tip.setAttribute("aria-hidden", "true"); // the buttons carry the same text as their aria-label
        document.body.appendChild(tip);
        return tip;
    }

    function show(target) {
        const text = target.getAttribute("data-tip");
        if (!text) {
            hide();
            return;
        }
        const el = element();
        anchor = target;
        el.textContent = text;
        el.dir = document.documentElement.dir || "ltr";
        if (el.matches(":popover-open")) {
            el.hidePopover(); // shown again, so it stacks above a dropdown opened since
        }
        el.showPopover();
        place(el, target);
    }

    function place(el, target) {
        const box = target.getBoundingClientRect();
        const width = el.offsetWidth;
        const height = el.offsetHeight;
        const rtl = getComputedStyle(target).direction === "rtl";

        // Above, or below when the top of the screen is too close.
        let top = box.top - gap - height;
        if (top < margin) {
            top = box.bottom + gap;
        }

        // The tooltip's end edge on the element's end edge, so it grows toward the content; kept on screen.
        let left = rtl ? box.left : box.right - width;
        left = Math.min(Math.max(left, margin), window.innerWidth - margin - width);

        el.style.top = `${Math.round(top)}px`;
        el.style.left = `${Math.round(left)}px`;
    }

    function hide() {
        anchor = null;
        if (tip && tip.matches(":popover-open")) {
            tip.hidePopover();
        }
    }

    function owner(node) {
        return node instanceof Element ? node.closest(".tooltip[data-tip]") : null;
    }

    // pointermove too: after a scroll or click hid it, the tooltip comes back while the pointer stays on the button.
    function onPointer(event) {
        if (event.pointerType === "touch") {
            return; // phones have no hover; the row menus show labels there
        }
        const target = owner(event.target);
        if (target && target !== anchor) {
            show(target);
        } else if (!target && anchor) {
            hide();
        }
    }
    document.addEventListener("pointerover", onPointer);
    document.addEventListener("pointermove", onPointer, { passive: true });
    document.addEventListener("focusin", function (event) {
        const target = owner(event.target);
        if (target && event.target.matches(":focus-visible")) {
            show(target);
        }
    });
    document.addEventListener("focusout", function (event) {
        if (anchor && owner(event.target) === anchor) {
            hide();
        }
    });
    document.addEventListener("pointerdown", hide, true);
    document.addEventListener("keydown", function (event) {
        if (event.key === "Escape") {
            hide();
        }
    });
    window.addEventListener("scroll", hide, true);
    window.addEventListener("resize", hide);
})();
