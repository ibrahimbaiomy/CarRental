// Prints one invoice sheet (Session 6) without the page around it: the sheet is copied into a hidden
// iframe with the page's stylesheets, language and direction, printed, then removed. No ids are involved.
window.invoicePrint = function (elementId, title) {
    const sheet = document.getElementById(elementId);
    if (!sheet) {
        return;
    }

    const frame = document.createElement('iframe');
    frame.setAttribute('aria-hidden', 'true');
    frame.style.cssText = 'position:fixed;width:0;height:0;border:0;';
    document.body.appendChild(frame);

    const root = document.documentElement;
    // The stylesheets and the theme's colour variables (an inline <style> in the head, D63).
    const links = Array.from(document.querySelectorAll('link[rel="stylesheet"]'))
        .map(l => '<link rel="stylesheet" href="' + l.href + '">').join('')
        + Array.from(document.head.querySelectorAll('style'))
            .map(s => '<style>' + s.textContent + '</style>').join('');
    const doc = frame.contentDocument;
    doc.open();
    doc.write('<!doctype html><html lang="' + root.lang + '" dir="' + root.dir + '" data-theme="' + (root.dataset.theme || '') + '"><head><meta charset="utf-8"><title></title>'
        + links + '</head><body class="invoice-print">' + sheet.outerHTML + '</body></html>');
    doc.close();
    doc.title = title || document.title; // the browser's suggested PDF file name

    const win = frame.contentWindow;
    const print = () => {
        win.focus();
        win.print();
        setTimeout(() => frame.remove(), 1000);
    };
    if (doc.readyState === 'complete') {
        print();
    } else {
        win.addEventListener('load', print, { once: true });
    }
};
