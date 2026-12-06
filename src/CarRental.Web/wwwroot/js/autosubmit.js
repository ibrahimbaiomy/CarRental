// Progressive enhancement for Static SSR forms (D1): a field marked data-autosubmit re-sends its form
// through the form's [data-autosubmit-button] (for example "Update price" on /book), so the page shows
// the new values without a manual click. Without JavaScript the button does the same job.
//   data-autosubmit="change": send on change (checkboxes, selects).
//   data-autosubmit="blur":   send when the field is left after a change (date inputs fire "change"
//                             while the user is still typing the parts of the date).
//   window.autosubmit.send(element): the same from code (the /book date picker sends when it closes, D65).
(function () {
    const changed = new WeakSet();

    function send(field) {
        const form = field.form || (field.closest ? field.closest("form") : null);
        if (!form) {
            return;
        }

        const button = form.querySelector("[data-autosubmit-button]");
        if (button && typeof form.requestSubmit === "function") {
            form.requestSubmit(button);
        } else if (button) {
            button.click();
        }
    }

    document.addEventListener("change", function (event) {
        const field = event.target.closest ? event.target.closest("[data-autosubmit]") : null;
        if (!field) {
            return;
        }

        if (field.dataset.autosubmit === "blur" && document.activeElement === field) {
            changed.add(field);
            return;
        }

        send(field);
    });

    document.addEventListener("focusout", function (event) {
        const field = event.target;
        if (field && changed.has(field)) {
            changed.delete(field);
            send(field);
        }
    });
    window.autosubmit = { send: send };
})();
