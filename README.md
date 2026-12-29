# Mnemos

Flashcard con ripasso programmato. Blazor Interactive Server su .NET 10 e SQL Server, grafica del kit di Apollo.

## Avvio

Servono .NET SDK 10 e SQL Server attivo.

```powershell
powershell -ExecutionPolicy Bypass -File D:\Mnemos\scripts\start-local.ps1 -Open
```

Apre http://localhost:5081. Al primo avvio l'app crea il database `Mnemos` e chiede di creare l'account amministratore. Log in `logs/`.

La connessione usa `localhost` e l'autenticazione di Windows; per cambiarla modificare `ConnectionStrings:Mnemos` in `src/Mnemos/appsettings.json`, senza inserire password nel repository.

## Funzioni

- Mazzi privati per utente, con limite giornaliero di carte nuove.
- Carte con fronte, retro e tag; ricerca in tutti i mazzi.
- Studio con FSRS-6 e parametri predefiniti. Spazio mostra la risposta, 1-4 la valutano. Il giorno cambia alla mezzanotte del server.
- Account creati dall'amministratore, password salvate come hash, blocco di 15 minuti dopo cinque tentativi errati.

## Struttura

`Services/Fsrs.cs` contiene l'algoritmo, senza dipendenze. `Services/SqlMnemosStore.cs` chiama le stored procedure, che controllano sempre il proprietario dei dati. `wwwroot/suite-ui` è una copia del kit: le modifiche si fanno in `apollo/ui-kit`.

## Verifica

```powershell
dotnet run --project D:\Mnemos\tests\Mnemos.Integration
```

Crea un database temporaneo, prova schema, accessi, permessi e ripassi, poi lo elimina.

## Backup e accesso da altri dispositivi

Il backup da fare è quello del database `Mnemos`. L'app ascolta solo su localhost: per aprirla dal telefono serve un reverse proxy con HTTPS, perché c'è un login.

## Apollo

Mnemos è collegata ad Apollo nella categoria Studio, con controllo `/health` e pulsanti play/stop. Parte soltanto su richiesta dalla card o con Avvia spenti; all’accesso a Windows si avvia solo Apollo. La sincronizzazione degli asset del kit è registrata in `apollo/ui-kit/targets.json`.

Il titolo delle schede segue la convenzione comune **Mnemos · Pagina**, con nome PWA `Mnemos`. La fonte è `apollo/ui-kit/pwa-targets.json`; `identity.js` e i metadati vengono distribuiti con `scripts/sync-suite-ui.ps1` di Apollo.
