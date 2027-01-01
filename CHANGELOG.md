# Changelog

## 1.9.0

- Carica cartella: importa JSON, CSV, TSV e TXT mantenendo le sottocartelle, con anteprima per ogni mazzo, scelta dei file e cartella di destinazione.
- Importazione guidata: associazione di fronte, retro e tag anche da JSON con strutture esterne e colonne in ordine diverso; scelta dell'elenco JSON, separatore e intestazioni, riuso della mappa sui file compatibili e correzione del contenuto senza modificare gli originali. I file non supportati si escludono; le righe non valide si saltano solo dopo conferma.
- Unisci mazzi in uno nuovo o esistente; Dividi per quantità, primo tag o selezione manuale con filtro. Anteprima con nomi modificabili e conferma prima dello spostamento. Le carte conservano identità, memoria FSRS, scadenze, cronologia e sospensioni. Nell'unione si conservano anche i fronti ripetuti.
- Importazione cartella e riorganizzazione sono transazionali. Lo spostamento interrompe i collegamenti di condivisione dei mazzi coinvolti, come indicato nell'anteprima; le copie già ricevute restano agli altri utenti.
- Migrazione `008_folder_operations.sql`; 110 verifiche di integrazione e prova browser su database temporanei, con controllo desktop e mobile.

## 1.8.1

- Primo accesso: chi è di primo livello collega il vecchio amministratore con un clic, senza la vecchia password.

## 1.8.0

- Si entra con l'account di Apollo: un solo accesso, e solo per chi è abilitato a Mnemos. Password e utenti si gestiscono in Apollo; uscendo da Apollo si esce anche da Mnemos.
- Chi aveva già un utente in Mnemos lo collega al primo accesso, scrivendo un'ultima volta la vecchia password: cartelle, mazzi, quiz e progressi restano suoi e separati da quelli degli altri.
- Tolte le pagine Utenti e Cambia password.
- Database: script `007_apollo.sql`, applicato all'avvio. Aggiunge una colonna facoltativa agli utenti e tre procedure; quelle di prima restano, inutilizzate.

## 1.7.0

- Colore del tema chiaro a scelta nelle Impostazioni: Bosco, Ardesia, Sabbia o Prugna. Vale solo per questa app; il tema scuro non cambia.
- Pagina di errore con lo stile dell'app per 403, 404, 500, 503 e gli altri casi, con le indicazioni su cosa fare.

## 1.6.0

- Card distinte per mazzi e quiz: i mazzi sono una pila di carte con il numero da studiare, i quiz un foglio con l'anello dell'ultimo risultato.
- Pagina Importa: tutti i campi accettati nel JSON di mazzi e quiz, con limiti ed esempi.

## 1.5.0

- Quiz: domande a risposta singola, multipla e vero o falso, nelle stesse cartelle dei mazzi, con importazione ed esportazione in JSON e condivisione.
- Allenamento con correzione immediata e simulazione con tempo, punti tolti e correzione finale. Un tentativo interrotto si riprende.
- Risultati per argomento, ripetizione delle sole domande sbagliate e creazione facoltativa di carte dagli errori.

## 1.4.0

- Pausa per un mazzo: resta con i suoi progressi ma non è più da studiare. Alla ripresa i ripassi accumulati tornano 20 al giorno.
- "Non mostrare più" per la singola carta, anche durante lo studio.

## 1.3.1

- Albero e menu contestuale usano lo stile comune del kit di Apollo.

## 1.3.0

- Utenti: ruolo di amministratore, modifica, eliminazione, ultimo accesso, password provvisoria da cambiare al primo accesso.
- Condivisione di un mazzo con un altro utente, tramite richiesta da accettare, e aggiornamento con le carte nuove.
- Menu contestuale su cartelle e mazzi, nell'albero e nei riquadri. "Cartelle" riporta a tutti i mazzi.

## 1.2.0

- Cartelle annidate per i mazzi, con albero nella barra laterale.
- Difficile, Bene e Facile non mostrano più lo stesso intervallo: ognuno vale almeno un giorno più del precedente.

## 1.1.1

- Carte nuove: i quattro voti rimandano a 10 minuti, 1, 2 e 8 giorni.

## 1.1.0

- Pagina Importa: JSON, CSV, testo e mazzi di Anki esportati come testo, con anteprima ed errori per riga.
- Esportazione di un mazzo in JSON.
- Corretto il titolo della scheda nelle pagine interattive.

## 1.0.0

- Prima versione: accesso, mazzi, carte, studio con FSRS-6, gestione utenti.
