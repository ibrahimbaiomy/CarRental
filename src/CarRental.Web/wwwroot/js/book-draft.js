// Booking page drafts (D67): what was chosen on /book/{slug} (dates, driver, delivery and collection, addresses,
// notes) is kept in this browser's localStorage, one entry per car slug, for 24 hours, so it survives signing in,
// registering and the email-confirmation link opening in a new tab. Nothing personal goes in a URL. Cleared after
// "Send request" succeeds (the booking page calls clear) and on sign-out (forms marked data-clear-book-drafts).
// Links marked data-book-resume="<sign-in page>" (after registering or confirming the email) get the newest
// draft's booking page as their ReturnUrl. Document-level listeners, so they survive Blazor enhanced navigation.
(function () {
    const prefix = "carrental.book.";
    const maxAgeMs = 24 * 60 * 60 * 1000;

    function storage() {
        try {
            return window.localStorage;
        } catch (e) {
            return null; // storage blocked: the page still works, nothing is kept
        }
    }

    // The entry for a key when it is still fresh; stale or unreadable entries are removed.
    function fresh(store, key) {
        let entry = null;
        try {
            entry = JSON.parse(store.getItem(key));
        } catch (e) {
            entry = null;
        }

        const age = entry && typeof entry.savedAt === "number" ? Date.now() - entry.savedAt : NaN;
        if (!(age >= 0 && age <= maxAgeMs) || typeof entry.path !== "string" || !entry.data) {
            store.removeItem(key);
            return null;
        }

        return entry;
    }

    function keys(store) {
        const found = [];
        for (let i = 0; i < store.length; i++) {
            const key = store.key(i);
            if (key && key.indexOf(prefix) === 0) {
                found.push(key);
            }
        }

        return found;
    }

    function clearAll() {
        const store = storage();
        if (store) {
            keys(store).forEach(function (key) { store.removeItem(key); });
        }
    }

    // The newest fresh draft's booking page ("/book/{slug}?pickup=...&return=..."), or null.
    function newestPath() {
        const store = storage();
        if (!store) {
            return null;
        }

        let newest = null;
        keys(store).forEach(function (key) {
            const entry = fresh(store, key);
            if (entry && entry.path.indexOf("/book/") === 0 && (!newest || entry.savedAt > newest.savedAt)) {
                newest = entry;
            }
        });
        return newest ? newest.path : null;
    }

    function resumeLinks() {
        const links = document.querySelectorAll("a[data-book-resume]");
        if (links.length === 0) {
            return;
        }

        const path = newestPath();
        if (path) {
            links.forEach(function (link) {
                link.setAttribute("href", link.dataset.bookResume + "?ReturnUrl=" + encodeURIComponent(path));
            });
        }
    }

    window.bookDraft = {
        load: function (slug) {
            const store = storage();
            const entry = store ? fresh(store, prefix + slug) : null;
            return entry ? JSON.stringify(entry.data) : null;
        },
        save: function (slug, path, data) {
            const store = storage();
            if (store) {
                try {
                    store.setItem(prefix + slug, JSON.stringify({ savedAt: Date.now(), path: path, data: data }));
                } catch (e) {
                    // full or blocked: nothing is kept
                }
            }
        },
        clear: function (slug) {
            const store = storage();
            if (store) {
                store.removeItem(prefix + slug);
            }
        },
    };

    document.addEventListener("submit", function (event) {
        if (event.target instanceof HTMLFormElement && event.target.hasAttribute("data-clear-book-drafts")) {
            clearAll();
        }
    }, true);

    document.addEventListener("DOMContentLoaded", resumeLinks);
    window.addEventListener("load", function () {
        if (window.Blazor && typeof window.Blazor.addEventListener === "function") {
            window.Blazor.addEventListener("enhancedload", resumeLinks);
        }
    });
})();
