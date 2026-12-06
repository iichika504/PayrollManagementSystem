// Copies an access key to the clipboard. Returns true when it worked.
window.payrollSecurity = {
    copy: async (text) => {
        try {
            await navigator.clipboard.writeText(text);
            return true;
        } catch (e) {
            try {
                const area = document.createElement('textarea');
                area.value = text;
                area.style.position = 'fixed';
                area.style.opacity = '0';
                document.body.appendChild(area);
                area.select();
                const ok = document.execCommand('copy');
                area.remove();
                return ok;
            } catch (e2) {
                return false;
            }
        }
    }
};

// Sign-in pages are plain server pages, so show/hide password and the light/dark button use plain JavaScript.
(function () {
    document.addEventListener('click', function (event) {
        var target = event.target;
        if (!target || !target.closest) return;

        var eye = target.closest('[data-toggle-password]');

        if (eye) {
            var field = eye.closest('.auth-field');
            var input = field ? field.querySelector('input') : null;

            if (input) {
                var show = input.type === 'password';
                input.type = show ? 'text' : 'password';
                eye.classList.toggle('on', show);
                eye.setAttribute('aria-pressed', show ? 'true' : 'false');
                eye.setAttribute('aria-label', show ? 'Hide password' : 'Show password');
            }

            return;
        }

        var themeButton = target.closest('[data-theme-toggle]');

        if (themeButton) {
            var next = document.documentElement.getAttribute('data-theme') === 'dark' ? 'light' : 'dark';
            document.documentElement.setAttribute('data-theme', next);

            try { localStorage.setItem('payroll-auth-theme', next); } catch (e) { }
        }
    });
})();

// Removes the loading spinner as soon as the app has appeared.
(function () {
    var splash = document.getElementById('app-loading');
    if (!splash) return;

    var finished = false;

    function finish() {
        if (finished) return;
        finished = true;
        if (splash.parentNode) splash.parentNode.removeChild(splash);
    }

    function appeared() {
        return !!document.querySelector('.app-shell, .denied-panel, #blazor-error-ui[style*="display: block"]');
    }

    if (appeared()) { finish(); return; }

    var observer = new MutationObserver(function () {
        if (appeared()) {
            observer.disconnect();
            finish();
        }
    });

    observer.observe(document.body, { childList: true, subtree: true });

    // Safety net: never leave the spinner covering the page.
    setTimeout(function () {
        observer.disconnect();
        finish();
    }, 15000);
})();