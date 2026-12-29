// Un tasto preme il pulsante che lo dichiara in data-hotkey. Nei campi di testo e sui controlli resta l'uso normale.
document.addEventListener('keydown', event => {
    if (event.repeat || event.ctrlKey || event.altKey || event.metaKey) return;
    if (event.target.closest?.('input,textarea,select')) return;
    if (event.key === ' ' && event.target.closest?.('a,button')) return;
    const button = [...document.querySelectorAll('[data-hotkey]')].find(b => b.dataset.hotkey === event.key);
    if (!button || button.disabled) return;
    event.preventDefault();
    button.click();
});
