// Password show/hide (UI guidelines §7, Shared/PasswordReveal.razor). The account pages are static SSR, so this is
// a document-level listener (it survives Blazor enhanced navigation) on buttons marked data-password-toggle; no
// inline handlers. html.js reveals the buttons, so without JavaScript the field just stays masked. The field is
// masked again before its form is submitted, so browsers still offer to save the password.
(function () {
    document.documentElement.classList.add("js");

    function set(button, show) {
        const input = button.closest("[data-password-field]")?.querySelector("input");
        if (!input) {
            return;
        }
        input.type = show ? "text" : "password";
        button.setAttribute("aria-pressed", show ? "true" : "false");
        button.setAttribute("aria-label", button.getAttribute(show ? "data-label-hide" : "data-label-show"));
        button.querySelector('[data-when="hidden"]').hidden = show;
        button.querySelector('[data-when="shown"]').hidden = !show;
    }

    document.addEventListener("click", function (event) {
        const button = event.target instanceof Element ? event.target.closest("[data-password-toggle]") : null;
        if (button) {
            set(button, button.getAttribute("aria-pressed") !== "true");
        }
    });

    document.addEventListener("submit", function (event) {
        if (event.target instanceof HTMLFormElement) {
            event.target.querySelectorAll('[data-password-toggle][aria-pressed="true"]').forEach(b => set(b, false));
        }
    }, true);
})();
