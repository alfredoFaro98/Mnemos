# Mnemos

Flashcard con ripasso programmato e quiz. Blazor Interactive Server su .NET 10 e SQL Server, grafica del kit di Apollo.

## Avvio

Servono .NET SDK 10 e SQL Server attivo.

```powershell
powershell -ExecutionPolicy Bypass -File D:\Mnemos\scripts\start-local.ps1 -Open
```

Apre http://localhost:5081. Al primo avvio l'app crea il database `Mnemos` e chiede di creare l'account amministratore. Log in `logs/`.

La connessione usa `localhost` e l'autenticazione di Windows; per cambiarla modificare `ConnectionStrings:Mnemos` in `src/Mnemos/appsettings.json`, senza inserire password nel repository.

## Funzioni

- Libreria comune per mazzi e quiz, con cartelle condivise tra i due tipi di contenuto. Le voci Mazzi e Quiz mostrano le rispettive raccolte in tutte le cartelle; Cerca carte è nella pagina Mazzi e Importa nelle pagine della libreria.
- Mazzi privati per utente, con limite giornaliero di carte nuove.
- Cartelle annidate, con albero nella barra laterale e carte da studiare per cartella. Si elimina solo una cartella vuota. Lo stesso nome di mazzo può ripetersi in cartelle diverse.
- Carte con fronte, retro e tag; ricerca in tutti i mazzi.
- Importazione da JSON, CSV, testo incollato ed esportazioni di testo di Anki, con anteprima. I fronti già presenti nel mazzo vengono saltati; massimo 5000 carte per volta. Esportazione in JSON dalla pagina del mazzo.
- Studio con FSRS-6 e parametri predefiniti. Al primo voto una carta nuova torna dopo 10 minuti, 1, 2 o 8 giorni. Spazio mostra la risposta, 1-4 la valutano. Il giorno cambia alla mezzanotte del server.
- Pausa di un mazzo e carte da non mostrare più, senza perdere i progressi. Alla ripresa i ripassi accumulati tornano 20 al giorno, dai più a rischio di essere dimenticati.
- Quiz indipendenti dai mazzi, nelle stesse cartelle: allenamento o simulazione a tempo, ripresa di un tentativo interrotto, risultati per tag. Gli errori possono diventare carte. Si importano in JSON, come mostrato nella pagina Importa.
- Condivisione di un mazzo tramite richiesta. Chi accetta riceve una copia indipendente e può prendere le carte aggiunte in seguito all'originale, finché chi l'ha mandato non lo interrompe. I progressi non si condividono.
- Account creati dagli amministratori, con password provvisoria da cambiare al primo accesso. Ne resta sempre almeno uno attivo. Password salvate come hash, blocco di 15 minuti dopo cinque tentativi errati.

## Struttura

`Services/Fsrs.cs` contiene l'algoritmo, senza dipendenze. `Services/CardImport.cs` e `Services/QuizImport.cs` leggono i formati di importazione. `Services/Quiz.cs` contiene lo svolgimento e la correzione dei quiz. `Services/SqlMnemosStore.cs` chiama le stored procedure, che controllano sempre il proprietario dei dati. `wwwroot/suite-ui` è una copia del kit: le modifiche si fanno in `apollo/ui-kit`.

## Verifica

```powershell
dotnet run --project D:\Mnemos\tests\Mnemos.Integration
```

Crea un database temporaneo, prova schema, accessi, permessi, ripassi, importazione, cartelle, condivisioni, pausa e quiz, poi lo elimina.

## Backup e accesso da altri dispositivi

Il backup da fare è quello del database `Mnemos`. L'app ascolta solo su localhost: per aprirla dal telefono serve un reverse proxy con HTTPS, perché c'è un login.

## Apollo

Mnemos è collegata ad Apollo nella categoria Studio, con controllo `/health` e pulsanti play/stop. Parte soltanto su richiesta dalla card o con Avvia spenti; all’accesso a Windows si avvia solo Apollo. La sincronizzazione degli asset del kit è registrata in `apollo/ui-kit/targets.json`.

Il titolo delle schede segue la convenzione comune **Mnemos · Pagina**, con nome PWA `Mnemos`. La fonte è `apollo/ui-kit/pwa-targets.json`; `identity.js` e i metadati vengono distribuiti con `scripts/sync-suite-ui.ps1` di Apollo.
