// Saves a file produced on the server to the user's computer.
window.downloadFileFromStream = async (fileName, contentStreamReference) => {
    const arrayBuffer = await contentStreamReference.arrayBuffer();
    const blob = new Blob([arrayBuffer]);
    const url = URL.createObjectURL(blob);

    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName ?? '';
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();

    URL.revokeObjectURL(url);
};

// Small helpers used by the app shell.
window.payrollUi = {
    prefersDark: () => window.matchMedia('(prefers-color-scheme: dark)').matches,
    setClass: (name, on) => document.documentElement.classList.toggle(name, !!on),
    loadFont: (family) => {
        if (!family || family === 'System UI') return;

        const id = 'app-font-' + family.replace(/\s+/g, '-').toLowerCase();
        if (document.getElementById(id)) return;

        const link = document.createElement('link');
        link.id = id;
        link.rel = 'stylesheet';
        link.href = 'https://fonts.googleapis.com/css2?family='
            + family.trim().replace(/\s+/g, '+')
            + ':wght@400;500;600;700&display=swap';
        document.head.appendChild(link);
    }
};

// Per-device preferences: theme mode, density, animations and sidebar state.
window.payrollPrefs = {
    get: (key) => {
        try { return localStorage.getItem('payroll-' + key); } catch (e) { return null; }
    },
    set: (key, value) => {
        try { localStorage.setItem('payroll-' + key, value); } catch (e) { }
    }
};