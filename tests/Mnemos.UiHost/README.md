# Verifica browser

Host riservato ai test, con database `Mnemos_Ui_<guid>` creato all'avvio ed eliminato alla chiusura ordinata. Non legge né modifica il database Mnemos dell'utente. L'accesso di prova esiste solo in questo progetto e ascolta su loopback, porta 5092.

Dal repository:

```powershell
dotnet run --project tests/Mnemos.UiHost --artifacts-path .local/ui-test --no-launch-profile
```

In un secondo terminale, con il pacchetto Node `playwright` e Chromium installati:

```powershell
node tests/Mnemos.UiHost/check-ui.cjs
Invoke-RestMethod http://127.0.0.1:5092/__test/stop -Method Post
```

Se Playwright è installato altrove, impostare `MNEMOS_PLAYWRIGHT_MODULE` al suo percorso. `MNEMOS_SOURCE` può indicare esplicitamente `src/Mnemos`.

La prova carica una cartella reale con sottocartella, CSV invertito, JSON danneggiato corretto nell'editor e file non supportato. Controlla anteprime e conferme, importazione, divisione in parti, successiva unione e numero finale di carte, divisione manuale filtrata e per tag, associazione manuale di campi con nomi arbitrari, errori JavaScript e assenza di scorrimento orizzontale a 390 px. Le immagini desktop/mobile e i file di prova restano in `.local/ui-results`.

Ogni esecuzione completa richiede un nuovo avvio dell'host per avere un database vuoto.
