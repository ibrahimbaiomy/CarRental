// /cars filter panel (D64), progressive enhancement: when makes are ticked, show only the models of the
// selected makes (all models when no make is ticked) and untick models that no longer match. Without
// JavaScript the server does the same after "Search". The "Sort by" select reloads the list on change. Document-level listeners, so they keep working
// after Blazor enhanced navigation replaces the page content.
(function () {
    function update(form) {
        const makes = Array.from(form.querySelectorAll("input[name='make']:checked"))
            .map(function (input) { return input.value.toLowerCase(); });

        form.querySelectorAll("[data-model-option]").forEach(function (option) {
            let optionMakes = [];
            try {
                optionMakes = JSON.parse(option.dataset.makes || "[]");
            } catch (e) {
                optionMakes = [];
            }

            const offered = makes.length === 0 || optionMakes.some(function (make) {
                return makes.indexOf(String(make).toLowerCase()) >= 0;
            });
            option.hidden = !offered;
            if (!offered) {
                const input = option.querySelector("input[name='model']");
                if (input) {
                    input.checked = false;
                }
            }
        });
    }

    document.addEventListener("change", function (event) {
        const sort = event.target;
        if (sort && sort.hasAttribute && sort.hasAttribute("data-car-sort") && sort.form) {
            // Same as sending the form, but the default order is left out of the address.
            const query = new URLSearchParams(new FormData(sort.form));
            if (sort.value === "") {
                query.delete("sort");
            }

            const text = query.toString();
            window.location.href = sort.form.action + (text ? "?" + text : "");
        }
    });

    document.addEventListener("change", function (event) {
        const input = event.target;
        if (!input || input.name !== "make" || !input.form || !input.form.hasAttribute("data-car-filters")) {
            return;
        }

        update(input.form);
    });
})();
