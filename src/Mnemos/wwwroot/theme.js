// La chiave e il nome della funzione sono quelli che il pulsante tema di suite-ui/shell.js si aspetta.
(() => {
    function apply() {
        let theme = 'light';
        try { if (localStorage.getItem('smarthome.theme') === 'dark') theme = 'dark'; const palette = localStorage.getItem('suite-palette'); if (palette) document.documentElement.dataset.palette = palette; } catch { /* Resta il tema chiaro. */ }
        document.documentElement.dataset.theme = theme;
        document.querySelectorAll('[data-setting="theme"]').forEach(input => input.checked = input.value === theme);
    }
    apply();
    document.addEventListener('change', event => {
        if (event.target.dataset?.setting !== 'theme') return;
        try { localStorage.setItem('smarthome.theme', event.target.value); } catch { /* La scelta vale per questa visita. */ }
        document.documentElement.dataset.theme = event.target.value;
    });
    document.addEventListener('DOMContentLoaded', apply);
    window.smartHomeApplyTheme = apply;
})();
