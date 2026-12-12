// Staff area app shell (UI guidelines §3.1): only the main content area scrolls, so after a navigation to another
// staff page the layout puts that area back at the top (the browser only resets the window's scroll).
window.appShell = {
    toTop: function (id) {
        const main = document.getElementById(id);
        if (main) {
            main.scrollTop = 0;
        }
    },
};
