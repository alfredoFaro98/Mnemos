# Schema Mnemos

Motore: SQL Server. I file numerati di questa cartella sono la fonte di tabelle e stored procedure. L'app li incorpora e all'avvio crea il database, se manca, e applica quelli non ancora registrati in `SchemaVersions`.

Per cambiare lo schema aggiungere `002_nome.sql`, senza modificare gli script già applicati.

Tabelle: Users, Folders, Decks, Cards, CardStates (progressi per utente e carta), Reviews (storico completo), Shares (richieste di condivisione), Quizzes, Questions, QuizAttempts, QuizAnswers, SchemaVersions.
