CREATE TABLE dbo.Quizzes(
 Id int IDENTITY PRIMARY KEY,
 OwnerId int NOT NULL CONSTRAINT FK_Quizzes_Users REFERENCES dbo.Users(Id),
 FolderId int NULL CONSTRAINT FK_Quizzes_Folders REFERENCES dbo.Folders(Id),
 Name nvarchar(120) NOT NULL,
 Description nvarchar(500) NULL,
 CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_Quizzes_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
 CONSTRAINT UQ_Quizzes_Owner_Folder_Name UNIQUE(OwnerId,FolderId,Name));
CREATE INDEX IX_Quizzes_Folder ON dbo.Quizzes(FolderId);
-- Options: elenco JSON dei testi. Correct: elenco JSON delle posizioni giuste, da 0.
CREATE TABLE dbo.Questions(
 Id int IDENTITY PRIMARY KEY,
 QuizId int NOT NULL CONSTRAINT FK_Questions_Quizzes REFERENCES dbo.Quizzes(Id),
 Text nvarchar(2000) NOT NULL,
 Options nvarchar(max) NOT NULL CONSTRAINT CK_Questions_Options CHECK(ISJSON(Options)=1),
 Correct nvarchar(100) NOT NULL CONSTRAINT CK_Questions_Correct CHECK(ISJSON(Correct)=1),
 IsMultiple bit NOT NULL,
 Explanation nvarchar(2000) NULL,
 Tags nvarchar(300) NULL);
CREATE INDEX IX_Questions_Quiz ON dbo.Questions(QuizId);
-- Un tentativo in corso ha State e nessuna data di fine: si riprende dopo aver chiuso la pagina.
CREATE TABLE dbo.QuizAttempts(
 Id int IDENTITY PRIMARY KEY,
 UserId int NOT NULL CONSTRAINT FK_QuizAttempts_Users REFERENCES dbo.Users(Id),
 QuizId int NOT NULL CONSTRAINT FK_QuizAttempts_Quizzes REFERENCES dbo.Quizzes(Id),
 IsExam bit NOT NULL,
 StartedAtUtc datetime2 NOT NULL,
 FinishedAtUtc datetime2 NULL,
 State nvarchar(max) NULL,
 Score decimal(8,2) NULL,
 MaxScore int NULL,
 Correct int NULL,
 Wrong int NULL);
CREATE INDEX IX_QuizAttempts_User_Quiz ON dbo.QuizAttempts(UserId,QuizId,FinishedAtUtc);
CREATE INDEX IX_QuizAttempts_Quiz ON dbo.QuizAttempts(QuizId);
CREATE TABLE dbo.QuizAnswers(
 AttemptId int NOT NULL CONSTRAINT FK_QuizAnswers_Attempts REFERENCES dbo.QuizAttempts(Id),
 QuestionId int NOT NULL CONSTRAINT FK_QuizAnswers_Questions REFERENCES dbo.Questions(Id),
 IsCorrect bit NOT NULL,
 CONSTRAINT PK_QuizAnswers PRIMARY KEY(AttemptId,QuestionId));
CREATE INDEX IX_QuizAnswers_Question ON dbo.QuizAnswers(QuestionId);
-- Una richiesta di condivisione riguarda un mazzo oppure un quiz.
ALTER TABLE dbo.Shares DROP CONSTRAINT UQ_Shares_Deck_To;
ALTER TABLE dbo.Shares DROP CONSTRAINT FK_Shares_Decks;
ALTER TABLE dbo.Shares ALTER COLUMN DeckId int NULL;
ALTER TABLE dbo.Shares ADD CONSTRAINT FK_Shares_Decks FOREIGN KEY(DeckId) REFERENCES dbo.Decks(Id);
ALTER TABLE dbo.Shares ADD QuizId int NULL CONSTRAINT FK_Shares_Quizzes REFERENCES dbo.Quizzes(Id);
GO
ALTER TABLE dbo.Shares ADD CONSTRAINT CK_Shares_Item CHECK((DeckId IS NULL AND QuizId IS NOT NULL) OR (DeckId IS NOT NULL AND QuizId IS NULL));
ALTER TABLE dbo.Shares ADD CONSTRAINT UQ_Shares_Item_To UNIQUE(DeckId,QuizId,ToUserId);
CREATE INDEX IX_Shares_Quiz ON dbo.Shares(QuizId);
GO
CREATE PROCEDURE dbo.QuizList @UserId int AS
BEGIN SET NOCOUNT ON;
 SELECT q.Id,q.FolderId,q.Name,q.Description,(SELECT COUNT(*) FROM dbo.Questions n WHERE n.QuizId=q.Id) AS Questions,l.Score,l.MaxScore,
  CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.QuizAttempts o WHERE o.QuizId=q.Id AND o.UserId=@UserId AND o.FinishedAtUtc IS NULL) THEN 1 ELSE 0 END AS bit) AS InProgress
 FROM dbo.Quizzes q
 OUTER APPLY(SELECT TOP(1) a.Score,a.MaxScore FROM dbo.QuizAttempts a WHERE a.QuizId=q.Id AND a.UserId=@UserId AND a.FinishedAtUtc IS NOT NULL ORDER BY a.FinishedAtUtc DESC,a.Id DESC) l
 WHERE q.OwnerId=@UserId ORDER BY q.Name,q.Id;
END
GO
CREATE PROCEDURE dbo.QuizSave @UserId int,@Id int,@FolderId int=NULL,@Name nvarchar(120),@Description nvarchar(500)=NULL AS
BEGIN SET NOCOUNT ON;
 IF LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome del quiz è obbligatorio.',1;
 IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella non trovata.',1;
 IF EXISTS(SELECT 1 FROM dbo.Quizzes WHERE OwnerId=@UserId AND Name=@Name AND Id<>@Id AND (FolderId=@FolderId OR (FolderId IS NULL AND @FolderId IS NULL))) THROW 50000,N'In questa cartella c''è già un quiz con questo nome.',1;
 IF @Id=0
 BEGIN
  INSERT dbo.Quizzes(OwnerId,FolderId,Name,Description) VALUES(@UserId,@FolderId,@Name,@Description);
  SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
 END
 ELSE
 BEGIN
  UPDATE dbo.Quizzes SET FolderId=@FolderId,Name=@Name,Description=@Description WHERE Id=@Id AND OwnerId=@UserId;
  IF @@ROWCOUNT=0 THROW 50000,N'Quiz non trovato.',1;
  SELECT @Id AS Id;
 END
END
GO
CREATE PROCEDURE dbo.QuizDelete @UserId int,@Id int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Quizzes WHERE Id=@Id AND OwnerId=@UserId) THROW 50000,N'Quiz non trovato.',1;
 BEGIN TRANSACTION;
 DELETE FROM dbo.Shares WHERE QuizId=@Id;
 DELETE a FROM dbo.QuizAnswers a JOIN dbo.QuizAttempts t ON t.Id=a.AttemptId WHERE t.QuizId=@Id;
 DELETE FROM dbo.QuizAttempts WHERE QuizId=@Id;
 DELETE FROM dbo.Questions WHERE QuizId=@Id;
 DELETE FROM dbo.Quizzes WHERE Id=@Id;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.QuizImport @UserId int,@QuizId int,@FolderId int=NULL,@Name nvarchar(120)=NULL,@Description nvarchar(500)=NULL,@Questions nvarchar(max) AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 -- @Questions: [{"o":ordine,"q":"testo","a":"[..]","c":"[..]","m":true,"e":"spiegazione","t":"tag"}]. QuizId 0 crea il quiz. Tutto o niente.
 DECLARE @Rows TABLE(Position int PRIMARY KEY,Text nvarchar(2000) NOT NULL,Options nvarchar(max) NOT NULL,Correct nvarchar(100) NOT NULL,IsMultiple bit NOT NULL,Explanation nvarchar(2000) NULL,Tags nvarchar(300) NULL);
 DECLARE @Total int,@Added int;
 INSERT @Rows(Position,Text,Options,Correct,IsMultiple,Explanation,Tags)
 SELECT o,q,a,c,m,e,t FROM OPENJSON(@Questions) WITH(o int '$.o',q nvarchar(2000) '$.q',a nvarchar(max) '$.a',c nvarchar(100) '$.c',m bit '$.m',e nvarchar(2000) '$.e',t nvarchar(300) '$.t');
 SET @Total=@@ROWCOUNT;
 IF @Total=0 THROW 50000,N'Non ci sono domande da importare.',1;
 BEGIN TRANSACTION;
 IF @QuizId=0
 BEGIN
  IF @Name IS NULL OR LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome del quiz è obbligatorio.',1;
  IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella non trovata.',1;
  IF EXISTS(SELECT 1 FROM dbo.Quizzes WITH(UPDLOCK,HOLDLOCK) WHERE OwnerId=@UserId AND Name=@Name AND (FolderId=@FolderId OR (FolderId IS NULL AND @FolderId IS NULL))) THROW 50000,N'In questa cartella c''è già un quiz con questo nome. Sceglilo come destinazione o cambia nome.',1;
  INSERT dbo.Quizzes(OwnerId,FolderId,Name,Description) VALUES(@UserId,@FolderId,@Name,@Description);
  SET @QuizId=CAST(SCOPE_IDENTITY() AS int);
 END
 ELSE IF NOT EXISTS(SELECT 1 FROM dbo.Quizzes WITH(UPDLOCK,HOLDLOCK) WHERE Id=@QuizId AND OwnerId=@UserId) THROW 50000,N'Quiz non trovato.',1;
 INSERT dbo.Questions(QuizId,Text,Options,Correct,IsMultiple,Explanation,Tags)
 SELECT @QuizId,r.Text,r.Options,r.Correct,r.IsMultiple,r.Explanation,r.Tags FROM @Rows r
 WHERE NOT EXISTS(SELECT 1 FROM @Rows p WHERE p.Text=r.Text AND p.Position<r.Position)
  AND NOT EXISTS(SELECT 1 FROM dbo.Questions n WHERE n.QuizId=@QuizId AND n.Text=r.Text)
 ORDER BY r.Position;
 SET @Added=@@ROWCOUNT;
 COMMIT;
 SELECT @QuizId AS Id,@Added AS Added,@Total-@Added AS Skipped;
END
GO
CREATE PROCEDURE dbo.QuestionList @UserId int,@QuizId int AS
BEGIN SET NOCOUNT ON;
 -- LastWrong: sbagliata o lasciata in bianco l'ultima volta che è capitata.
 SELECT n.Id,n.Text,n.Options,n.Correct,n.IsMultiple,n.Explanation,n.Tags,CAST(CASE WHEN l.IsCorrect=0 THEN 1 ELSE 0 END AS bit) AS LastWrong
 FROM dbo.Questions n JOIN dbo.Quizzes q ON q.Id=n.QuizId
 OUTER APPLY(SELECT TOP(1) a.IsCorrect FROM dbo.QuizAnswers a JOIN dbo.QuizAttempts t ON t.Id=a.AttemptId WHERE a.QuestionId=n.Id AND t.UserId=@UserId ORDER BY t.FinishedAtUtc DESC,t.Id DESC) l
 WHERE n.QuizId=@QuizId AND q.OwnerId=@UserId ORDER BY n.Id;
END
GO
CREATE PROCEDURE dbo.QuestionSave @UserId int,@QuizId int,@Id int,@Text nvarchar(2000),@Options nvarchar(max),@Correct nvarchar(100),@IsMultiple bit,@Explanation nvarchar(2000)=NULL,@Tags nvarchar(300)=NULL AS
BEGIN SET NOCOUNT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Quizzes WHERE Id=@QuizId AND OwnerId=@UserId) THROW 50000,N'Quiz non trovato.',1;
 IF @Id=0 INSERT dbo.Questions(QuizId,Text,Options,Correct,IsMultiple,Explanation,Tags) VALUES(@QuizId,@Text,@Options,@Correct,@IsMultiple,@Explanation,@Tags);
 ELSE
 BEGIN
  UPDATE dbo.Questions SET Text=@Text,Options=@Options,Correct=@Correct,IsMultiple=@IsMultiple,Explanation=@Explanation,Tags=@Tags WHERE Id=@Id AND QuizId=@QuizId;
  IF @@ROWCOUNT=0 THROW 50000,N'Domanda non trovata.',1;
 END
END
GO
CREATE PROCEDURE dbo.QuestionDelete @UserId int,@Id int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Questions n JOIN dbo.Quizzes q ON q.Id=n.QuizId WHERE n.Id=@Id AND q.OwnerId=@UserId) THROW 50000,N'Domanda non trovata.',1;
 BEGIN TRANSACTION;
 DELETE FROM dbo.QuizAnswers WHERE QuestionId=@Id;
 DELETE FROM dbo.Questions WHERE Id=@Id;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.AttemptOpen @UserId int,@QuizId int AS
BEGIN SET NOCOUNT ON;
 SELECT TOP(1) t.Id,t.State FROM dbo.QuizAttempts t JOIN dbo.Quizzes q ON q.Id=t.QuizId WHERE t.UserId=@UserId AND t.QuizId=@QuizId AND q.OwnerId=@UserId AND t.FinishedAtUtc IS NULL ORDER BY t.Id DESC;
END
GO
CREATE PROCEDURE dbo.AttemptStart @UserId int,@QuizId int,@IsExam bit,@StartedAtUtc datetime2,@State nvarchar(max) AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Quizzes WHERE Id=@QuizId AND OwnerId=@UserId) THROW 50000,N'Quiz non trovato.',1;
 BEGIN TRANSACTION;
 -- Un solo tentativo aperto per quiz: ricominciare abbandona quello lasciato a metà.
 DELETE FROM dbo.QuizAttempts WHERE UserId=@UserId AND QuizId=@QuizId AND FinishedAtUtc IS NULL;
 INSERT dbo.QuizAttempts(UserId,QuizId,IsExam,StartedAtUtc,State) VALUES(@UserId,@QuizId,@IsExam,@StartedAtUtc,@State);
 DECLARE @Id int=CAST(SCOPE_IDENTITY() AS int);
 COMMIT;
 SELECT @Id AS Id;
END
GO
CREATE PROCEDURE dbo.AttemptSave @UserId int,@Id int,@State nvarchar(max) AS
BEGIN SET NOCOUNT ON;
 UPDATE dbo.QuizAttempts SET State=@State WHERE Id=@Id AND UserId=@UserId AND FinishedAtUtc IS NULL;
 IF @@ROWCOUNT=0 THROW 50000,N'Questo tentativo è già concluso o è stato ricominciato altrove.',1;
END
GO
CREATE PROCEDURE dbo.AttemptFinish @UserId int,@Id int,@FinishedAtUtc datetime2,@Score decimal(8,2),@MaxScore int,@Correct int,@Wrong int,@Answers nvarchar(max) AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRANSACTION;
 UPDATE dbo.QuizAttempts SET FinishedAtUtc=@FinishedAtUtc,State=NULL,Score=@Score,MaxScore=@MaxScore,Correct=@Correct,Wrong=@Wrong WHERE Id=@Id AND UserId=@UserId AND FinishedAtUtc IS NULL;
 IF @@ROWCOUNT=0 THROW 50000,N'Questo tentativo è già concluso o è stato ricominciato altrove.',1;
 INSERT dbo.QuizAnswers(AttemptId,QuestionId,IsCorrect)
 SELECT @Id,j.q,j.c FROM OPENJSON(@Answers) WITH(q int '$.q',c bit '$.c') j JOIN dbo.Questions n ON n.Id=j.q JOIN dbo.QuizAttempts t ON t.Id=@Id AND t.QuizId=n.QuizId;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.AttemptDiscard @UserId int,@QuizId int AS
BEGIN SET NOCOUNT ON; DELETE FROM dbo.QuizAttempts WHERE UserId=@UserId AND QuizId=@QuizId AND FinishedAtUtc IS NULL; END
GO
CREATE PROCEDURE dbo.AttemptList @UserId int,@QuizId int AS
BEGIN SET NOCOUNT ON;
 SELECT TOP(10) Id,IsExam,StartedAtUtc,FinishedAtUtc,Score,MaxScore,Correct,Wrong FROM dbo.QuizAttempts WHERE UserId=@UserId AND QuizId=@QuizId AND FinishedAtUtc IS NOT NULL ORDER BY FinishedAtUtc DESC,Id DESC;
END
GO
CREATE PROCEDURE dbo.QuizShareCreate @UserId int,@QuizId int,@ToUserId int,@Message nvarchar(300)=NULL AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Quizzes WHERE Id=@QuizId AND OwnerId=@UserId) THROW 50000,N'Quiz non trovato.',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Questions WHERE QuizId=@QuizId) THROW 50000,N'Il quiz è vuoto: aggiungi almeno una domanda prima di condividerlo.',1;
 IF @ToUserId=@UserId OR NOT EXISTS(SELECT 1 FROM dbo.Users WHERE Id=@ToUserId AND IsActive=1) THROW 50000,N'Utente non trovato.',1;
 BEGIN TRANSACTION;
 IF EXISTS(SELECT 1 FROM dbo.Shares WITH(UPDLOCK,HOLDLOCK) WHERE QuizId=@QuizId AND ToUserId=@ToUserId AND Status=0) THROW 50000,N'Gli hai già inviato questo quiz: aspetta la risposta.',1;
 DELETE FROM dbo.Shares WHERE QuizId=@QuizId AND ToUserId=@ToUserId;
 INSERT dbo.Shares(FromUserId,ToUserId,QuizId,Message) VALUES(@UserId,@ToUserId,@QuizId,@Message);
 COMMIT;
END
GO
CREATE OR ALTER PROCEDURE dbo.ShareList @UserId int AS
BEGIN SET NOCOUNT ON;
 -- Ricevute ancora da valutare, e tutte quelle inviate.
 SELECT s.Id,CAST(CASE WHEN s.ToUserId=@UserId THEN 1 ELSE 0 END AS bit) AS Incoming,CAST(CASE WHEN s.QuizId IS NULL THEN 0 ELSE 1 END AS bit) AS IsQuiz,u.DisplayName AS Person,
  COALESCE(d.Name,q.Name) AS ItemName,COALESCE(d.Description,q.Description) AS Description,
  CASE WHEN s.QuizId IS NULL THEN (SELECT COUNT(*) FROM dbo.Cards c WHERE c.DeckId=s.DeckId) ELSE (SELECT COUNT(*) FROM dbo.Questions n WHERE n.QuizId=s.QuizId) END AS Items,s.Message,s.Status,s.CreatedAtUtc
 FROM dbo.Shares s LEFT JOIN dbo.Decks d ON d.Id=s.DeckId LEFT JOIN dbo.Quizzes q ON q.Id=s.QuizId JOIN dbo.Users u ON u.Id=CASE WHEN s.ToUserId=@UserId THEN s.FromUserId ELSE s.ToUserId END
 WHERE (s.ToUserId=@UserId AND s.Status=0) OR s.FromUserId=@UserId
 ORDER BY s.CreatedAtUtc DESC,s.Id DESC;
END
GO
CREATE OR ALTER PROCEDURE dbo.SharePreview @UserId int,@Id int AS
BEGIN SET NOCOUNT ON;
 SELECT TOP(3) x.Front,x.Back FROM dbo.Shares s
 CROSS APPLY(SELECT c.Id,c.Front,c.Back FROM dbo.Cards c WHERE c.DeckId=s.DeckId UNION ALL SELECT n.Id,n.Text,N'' FROM dbo.Questions n WHERE n.QuizId=s.QuizId) x
 WHERE s.Id=@Id AND s.ToUserId=@UserId AND s.Status=0 ORDER BY x.Id;
END
GO
CREATE OR ALTER PROCEDURE dbo.ShareAccept @UserId int,@Id int,@FolderId int=NULL,@Name nvarchar(120) AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome del mazzo è obbligatorio.',1;
 IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella non trovata.',1;
 BEGIN TRANSACTION;
 DECLARE @Source int=(SELECT DeckId FROM dbo.Shares WITH(UPDLOCK,HOLDLOCK) WHERE Id=@Id AND ToUserId=@UserId AND Status=0 AND DeckId IS NOT NULL);
 IF @Source IS NULL THROW 50000,N'Questa richiesta non è più disponibile.',1;
 IF EXISTS(SELECT 1 FROM dbo.Decks WHERE OwnerId=@UserId AND Name=@Name AND (FolderId=@FolderId OR (FolderId IS NULL AND @FolderId IS NULL))) THROW 50000,N'In questa cartella c''è già un mazzo con questo nome.',1;
 DECLARE @Last int=(SELECT MAX(Id) FROM dbo.Cards WHERE DeckId=@Source),@New int;
 INSERT dbo.Decks(OwnerId,FolderId,Name,Description,NewPerDay,SourceDeckId,SourceCardId) SELECT @UserId,@FolderId,@Name,Description,NewPerDay,Id,COALESCE(@Last,0) FROM dbo.Decks WHERE Id=@Source;
 SET @New=CAST(SCOPE_IDENTITY() AS int);
 INSERT dbo.Cards(DeckId,Front,Back,Tags) SELECT @New,Front,Back,Tags FROM dbo.Cards WHERE DeckId=@Source AND Id<=@Last ORDER BY Id;
 UPDATE dbo.Shares SET Status=1 WHERE Id=@Id;
 COMMIT;
 SELECT @New AS Id;
END
GO
CREATE PROCEDURE dbo.QuizShareAccept @UserId int,@Id int,@FolderId int=NULL,@Name nvarchar(120) AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome del quiz è obbligatorio.',1;
 IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella non trovata.',1;
 BEGIN TRANSACTION;
 DECLARE @Source int=(SELECT QuizId FROM dbo.Shares WITH(UPDLOCK,HOLDLOCK) WHERE Id=@Id AND ToUserId=@UserId AND Status=0),@New int;
 IF @Source IS NULL THROW 50000,N'Questa richiesta non è più disponibile.',1;
 IF EXISTS(SELECT 1 FROM dbo.Quizzes WHERE OwnerId=@UserId AND Name=@Name AND (FolderId=@FolderId OR (FolderId IS NULL AND @FolderId IS NULL))) THROW 50000,N'In questa cartella c''è già un quiz con questo nome.',1;
 INSERT dbo.Quizzes(OwnerId,FolderId,Name,Description) SELECT @UserId,@FolderId,@Name,Description FROM dbo.Quizzes WHERE Id=@Source;
 SET @New=CAST(SCOPE_IDENTITY() AS int);
 INSERT dbo.Questions(QuizId,Text,Options,Correct,IsMultiple,Explanation,Tags) SELECT @New,Text,Options,Correct,IsMultiple,Explanation,Tags FROM dbo.Questions WHERE QuizId=@Source ORDER BY Id;
 UPDATE dbo.Shares SET Status=1 WHERE Id=@Id;
 COMMIT;
 SELECT @New AS Id;
END
GO
CREATE OR ALTER PROCEDURE dbo.FolderDelete @UserId int,@Id int AS
BEGIN SET NOCOUNT ON;
 IF EXISTS(SELECT 1 FROM dbo.Folders WHERE ParentId=@Id AND OwnerId=@UserId) OR EXISTS(SELECT 1 FROM dbo.Decks WHERE FolderId=@Id AND OwnerId=@UserId) OR EXISTS(SELECT 1 FROM dbo.Quizzes WHERE FolderId=@Id AND OwnerId=@UserId) THROW 50000,N'La cartella non è vuota: sposta prima mazzi, quiz e sottocartelle.',1;
 DELETE FROM dbo.Folders WHERE Id=@Id AND OwnerId=@UserId;
 IF @@ROWCOUNT=0 THROW 50000,N'Cartella non trovata.',1;
END
GO
CREATE OR ALTER PROCEDURE dbo.UserDelete @ActorId int,@Id int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @ActorId=@Id THROW 50000,N'Non puoi eliminare il tuo account.',1;
 BEGIN TRANSACTION;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(TABLOCKX,HOLDLOCK) WHERE Id=@ActorId AND IsAdmin=1 AND IsActive=1) THROW 50000,N'Solo un amministratore può eliminare un utente.',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE Id=@Id) THROW 50000,N'Utente non trovato.',1;
 DELETE FROM dbo.Shares WHERE FromUserId=@Id OR ToUserId=@Id OR DeckId IN (SELECT Id FROM dbo.Decks WHERE OwnerId=@Id) OR QuizId IN (SELECT Id FROM dbo.Quizzes WHERE OwnerId=@Id);
 -- Le copie date ad altri restano a loro, senza più il legame con l'originale.
 UPDATE dbo.Decks SET SourceDeckId=NULL,SourceCardId=NULL WHERE SourceDeckId IN (SELECT Id FROM dbo.Decks WHERE OwnerId=@Id);
 DELETE FROM dbo.Reviews WHERE UserId=@Id OR CardId IN (SELECT c.Id FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId WHERE d.OwnerId=@Id);
 DELETE FROM dbo.CardStates WHERE UserId=@Id OR CardId IN (SELECT c.Id FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId WHERE d.OwnerId=@Id);
 DELETE FROM dbo.Cards WHERE DeckId IN (SELECT Id FROM dbo.Decks WHERE OwnerId=@Id);
 DELETE FROM dbo.Decks WHERE OwnerId=@Id;
 DELETE a FROM dbo.QuizAnswers a JOIN dbo.QuizAttempts t ON t.Id=a.AttemptId JOIN dbo.Quizzes q ON q.Id=t.QuizId WHERE q.OwnerId=@Id OR t.UserId=@Id;
 DELETE t FROM dbo.QuizAttempts t JOIN dbo.Quizzes q ON q.Id=t.QuizId WHERE q.OwnerId=@Id OR t.UserId=@Id;
 DELETE FROM dbo.Questions WHERE QuizId IN (SELECT Id FROM dbo.Quizzes WHERE OwnerId=@Id);
 DELETE FROM dbo.Quizzes WHERE OwnerId=@Id;
 DELETE FROM dbo.Folders WHERE OwnerId=@Id;
 DELETE FROM dbo.Users WHERE Id=@Id;
 COMMIT;
END
GO
