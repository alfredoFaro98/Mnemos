// Un tasto preme il pulsante che lo dichiara in data-hotkey. Nei campi di testo e sui controlli resta l'uso normale.
document.addEventListener('keydown', event => {
    if (event.repeat || event.ctrlKey || event.altKey || event.metaKey) return;
    if (event.target.closest?.('input,textarea,select')) return;
    if (event.key === ' ' && event.target.closest?.('a,button')) return;
    // Invio su un link o su un altro pulsante fa quello che dice il pulsante; sulle risposte di un quiz va avanti.
    if (event.key === 'Enter' && event.target.closest?.('a,button:not([data-hotkey])')) return;
    // Su una risposta appena cliccata Invio non deve toglierla, neanche se non c'è un pulsante pronto a riceverlo.
    if (event.key === 'Enter' && event.target.closest?.('[role=radio],[role=checkbox]')) event.preventDefault();
    const button = [...document.querySelectorAll('[data-hotkey]')].find(b => b.dataset.hotkey === event.key);
    if (!button || button.disabled) return;
    event.preventDefault();
    button.click();
});

window.mnemos = {
    folderPaths(input) {
        return Array.from(input?.files ?? [], file => file.webkitRelativePath || file.name);
    },
    showDialog(dialog) {
        if (!dialog?.isConnected || dialog.open) return;
        dialog.showModal();
        const input = dialog.querySelector('input,select');
        input?.focus();
        input?.select?.();
    },
    focusMenu(menu) { menu?.querySelector?.('[role=menuitem]:not(:disabled)')?.focus(); }
};
document.addEventListener('keydown', event => {
    const menu = event.target.closest?.('[role=menu]');
    if (!menu || !['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const items = [...menu.querySelectorAll('[role=menuitem]:not(:disabled)')], index = items.indexOf(document.activeElement);
    const next = event.key === 'Home' ? 0 : event.key === 'End' ? items.length - 1 : index + (event.key === 'ArrowDown' ? 1 : -1);
    items[(next + items.length) % items.length].focus();
});
