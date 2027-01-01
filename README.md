# Mnemos

Flashcard con ripasso programmato e quiz. Blazor Interactive Server su .NET 10 e SQL Server, grafica del kit di Apollo.

## Avvio

Servono .NET SDK 10 e SQL Server attivo.

```powershell
powershell -ExecutionPolicy Bypass -File D:\Mnemos\scripts\start-local.ps1 -Open
```

Apre http://localhost:5081. Al primo avvio l'app crea il database `Mnemos`. Serve Apollo acceso: l'accesso passa da lì. Log in `logs/`.

La connessione usa `localhost` e l'autenticazione di Windows; per cambiarla modificare `ConnectionStrings:Mnemos` in `src/Mnemos/appsettings.json`, senza inserire password nel repository.

## Funzioni

- Libreria comune per mazzi e quiz, con cartelle condivise tra i due tipi di contenuto. Le voci Mazzi e Quiz mostrano le rispettive raccolte in tutte le cartelle; Cerca carte è nella pagina Mazzi e Importa nelle pagine della libreria.
- Mazzi privati per utente, con limite giornaliero di carte nuove.
- Cartelle annidate, con albero nella barra laterale e carte da studiare per cartella. Si elimina solo una cartella vuota. Lo stesso nome di mazzo può ripetersi in cartelle diverse.
- Carte con fronte, retro e tag; ricerca in tutti i mazzi.
- Importazione da JSON, CSV, testo incollato ed esportazioni di testo di Anki, con anteprima. I fronti già presenti nel mazzo vengono saltati; massimo 5000 carte per volta. Esportazione in JSON dalla pagina del mazzo.
- **Carica cartella**, dalla Libreria e dalla pagina Mazzi: sceglie una cartella del PC e importa i file JSON, CSV, TSV e TXT conservando la struttura delle sottocartelle. Le cartelle vuote non vengono trasferite. Massimo 200 file, 5 MB per file, 50 MB totali e 50.000 carte per operazione, fino a 5000 per file. I quiz si importano dalla pagina Importa.
- Anteprima guidata per ciascun file: elenco JSON anche annidato, campi per fronte/retro/tag, separatore e intestazione delle colonne. La stessa associazione si può applicare ai file compatibili. Il contenuto si può correggere per l'importazione (fino a 500.000 caratteri), senza modificare il file originale. Ogni anteprima richiede conferma; le carte non valide si correggono o si escludono esplicitamente. I documenti senza coppie domanda/risposta non vengono trasformati automaticamente in flashcard.
- Se si ricarica una cartella, si riutilizzano le cartelle esistenti: per ogni file si sceglie se aggiungere carte al mazzo omonimo saltando i fronti presenti, o creare un nuovo mazzo rinominandolo in caso di conflitto. L'intera selezione viene salvata in un'unica transazione.
- **Unisci** e **Dividi**, dalla pagina di ogni mazzo e dal suo menu; Unisci mazzi è anche nella Libreria. Unione in un mazzo nuovo o esistente, divisione per quantità in ordine di creazione, primo tag o selezione manuale con filtro. Anteprima dei nomi e delle quantità prima della conferma; opzione per rimuovere le origini rimaste vuote. Massimo 50.000 carte e 200 mazzi per operazione. Si preservano carte e progressi; nell'unione i fronti ripetuti restano entrambi. Dividendo per tag, una carta con più tag va nel primo e quelle senza tag nel gruppo dedicato.
- La riorganizzazione interrompe le condivisioni e gli aggiornamenti collegati ai mazzi coinvolti, con avviso nell'anteprima; le copie già date ad altri restano. I nuovi mazzi hanno un limite giornaliero e uno stato di pausa scelti nell'anteprima; per la divisione sono proposti quelli dell'origine, per l'unione in un mazzo esistente valgono quelli della destinazione.
- Studio con FSRS-6 e parametri predefiniti. Al primo voto una carta nuova torna dopo 10 minuti, 1, 2 o 8 giorni. Spazio mostra la risposta, 1-4 la valutano. Il giorno cambia alla mezzanotte del server.
- Pausa di un mazzo e carte da non mostrare più, senza perdere i progressi. Alla ripresa i ripassi accumulati tornano 20 al giorno, dai più a rischio di essere dimenticati.
- Quiz indipendenti dai mazzi, nelle stesse cartelle: allenamento o simulazione a tempo, ripresa di un tentativo interrotto, risultati per tag. Gli errori possono diventare carte. Si importano in JSON, come mostrato nella pagina Importa.
- Condivisione di un mazzo tramite richiesta. Chi accetta riceve una copia indipendente e può prendere le carte aggiunte in seguito all'originale, finché chi l'ha mandato non lo interrompe. I progressi non si condividono.
- Accesso con l'account di Apollo, che decide chi è abilitato e gestisce password e utenti. Chi aveva già un utente in Mnemos lo collega al primo accesso con la vecchia password; se non ce n'è nessuno, il primo a entrare deve essere di primo livello. Togliendo l'abilitazione l'accesso si chiude entro mezzo minuto e i dati restano.

## Struttura

`Services/Fsrs.cs` contiene l'algoritmo, senza dipendenze. `Services/CardImport.cs` e `Services/QuizImport.cs` leggono i formati di importazione. `Services/Quiz.cs` contiene lo svolgimento e la correzione dei quiz. `Services/SqlMnemosStore.cs` chiama le stored procedure, che controllano sempre il proprietario dei dati. `SuiteAccounts.cs` è l'accesso tramite Apollo, uguale in tutte le app collegate; `Services/UserStore.cs` salva gli utenti. `wwwroot/suite-ui` è una copia del kit: le modifiche si fanno in `apollo/ui-kit`.

## Verifica

```powershell
dotnet run --project D:\Mnemos\tests\Mnemos.Integration
```

Crea un database temporaneo, prova schema, accessi, permessi, ripassi, importazione, cartelle, condivisioni, pausa e quiz, poi lo elimina.

Le 110 verifiche comprendono importazione guidata, cartelle annidate, rollback dell'intera selezione e conservazione dei progressi dopo unione e divisione. Il test browser si trova in [tests/Mnemos.UiHost/README.md](tests/Mnemos.UiHost/README.md) e usa un altro database effimero.

## Backup e accesso da altri dispositivi

Il backup da fare è quello del database `Mnemos`. L'app ascolta solo su localhost: per aprirla dal telefono serve un reverse proxy con HTTPS, perché c'è un login.

## Apollo

Mnemos è collegata ad Apollo nella categoria Studio, con controllo `/health` e pulsanti play/stop. Parte soltanto su richiesta dalla card o con Avvia spenti; all’accesso a Windows si avvia solo Apollo. La sincronizzazione degli asset del kit è registrata in `apollo/ui-kit/targets.json`.

Il titolo delle schede segue la convenzione comune **Mnemos · Pagina**, con nome PWA `Mnemos`. La fonte è `apollo/ui-kit/pwa-targets.json`; `identity.js` e i metadati vengono distribuiti con `scripts/sync-suite-ui.ps1` di Apollo.

## Accesso privato tramite Tailscale

Configurazione locale/remota, login Apollo e verifica senza database: [docs/TAILSCALE.md](docs/TAILSCALE.md).
