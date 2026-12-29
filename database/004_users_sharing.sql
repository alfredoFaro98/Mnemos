ALTER TABLE dbo.Users ADD MustChangePassword bit NOT NULL CONSTRAINT DF_Users_MustChangePassword DEFAULT 0,LastLoginUtc datetime2 NULL;
-- Provenienza di una copia ricevuta: mazzo di origine e ultima carta già presa da lì.
ALTER TABLE dbo.Decks ADD SourceDeckId int NULL CONSTRAINT FK_Decks_Source REFERENCES dbo.Decks(Id),SourceCardId int NULL;
CREATE TABLE dbo.Shares(
 Id int IDENTITY PRIMARY KEY,
 FromUserId int NOT NULL CONSTRAINT FK_Shares_From REFERENCES dbo.Users(Id),
 ToUserId int NOT NULL CONSTRAINT FK_Shares_To REFERENCES dbo.Users(Id),
 DeckId int NOT NULL CONSTRAINT FK_Shares_Decks REFERENCES dbo.Decks(Id),
 Message nvarchar(300) NULL,
 Status tinyint NOT NULL CONSTRAINT DF_Shares_Status DEFAULT 0 CONSTRAINT CK_Shares_Status CHECK(Status IN (0,1,2)),
 CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_Shares_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
 CONSTRAINT CK_Shares_Users CHECK(FromUserId<>ToUserId),
 CONSTRAINT UQ_Shares_Deck_To UNIQUE(DeckId,ToUserId));
CREATE INDEX IX_Shares_To ON dbo.Shares(ToUserId,Status);
CREATE INDEX IX_Shares_From ON dbo.Shares(FromUserId);
GO
CREATE INDEX IX_Decks_Source ON dbo.Decks(SourceDeckId);
GO
CREATE OR ALTER PROCEDURE dbo.UserGet @UserName nvarchar(60)=NULL,@Id int=NULL AS
BEGIN SET NOCOUNT ON;
 SELECT Id,UserName,DisplayName,PasswordHash,IsAdmin,IsActive,FailedCount,LockedUntilUtc,SecurityStamp,MustChangePassword FROM dbo.Users WHERE UserName=@UserName OR Id=@Id;
END
GO
CREATE OR ALTER PROCEDURE dbo.UserList AS
BEGIN SET NOCOUNT ON;
 SELECT u.Id,u.UserName,u.DisplayName,u.IsAdmin,u.IsActive,u.LastLoginUtc,(SELECT COUNT(*) FROM dbo.Decks d WHERE d.OwnerId=u.Id) AS Decks FROM dbo.Users u ORDER BY u.DisplayName,u.Id;
END
GO
CREATE OR ALTER PROCEDURE dbo.UserCreate @UserName nvarchar(60),@DisplayName nvarchar(80),@PasswordHash nvarchar(400),@IsAdmin bit,@FirstOnly bit=0 AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRANSACTION;
 IF @FirstOnly=1 AND EXISTS(SELECT 1 FROM dbo.Users WITH(TABLOCKX,HOLDLOCK)) THROW 50000,N'La configurazione iniziale è già stata completata.',1;
 IF EXISTS(SELECT 1 FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserName=@UserName) THROW 50000,N'Nome utente già in uso.',1;
 -- La password scelta da un amministratore per un altro va cambiata al primo accesso.
 INSERT dbo.Users(UserName,DisplayName,PasswordHash,IsAdmin,MustChangePassword) VALUES(@UserName,@DisplayName,@PasswordHash,@IsAdmin,1-@FirstOnly);
 COMMIT;
END
GO
CREATE OR ALTER PROCEDURE dbo.UserSetPassword @Id int,@PasswordHash nvarchar(400),@MustChange bit=0 AS
BEGIN SET NOCOUNT ON;
 UPDATE dbo.Users SET PasswordHash=@PasswordHash,MustChangePassword=@MustChange,SecurityStamp=NEWID(),FailedCount=0,LockedUntilUtc=NULL WHERE Id=@Id;
 IF @@ROWCOUNT=0 THROW 50000,N'Utente non trovato.',1;
END
GO
CREATE OR ALTER PROCEDURE dbo.UserLoginResult @Id int,@Success bit,@NowUtc datetime2 AS
BEGIN SET NOCOUNT ON;
 IF @Success=1 UPDATE dbo.Users SET FailedCount=0,LockedUntilUtc=NULL,LastLoginUtc=@NowUtc WHERE Id=@Id;
 ELSE UPDATE dbo.Users SET LockedUntilUtc=CASE WHEN FailedCount+1>=5 THEN DATEADD(MINUTE,15,@NowUtc) ELSE LockedUntilUtc END,FailedCount=CASE WHEN FailedCount+1>=5 THEN 0 ELSE FailedCount+1 END WHERE Id=@Id;
END
GO
DROP PROCEDURE dbo.UserSetActive;
GO
CREATE PROCEDURE dbo.UserUpdate @Id int,@UserName nvarchar(60),@DisplayName nvarchar(80),@IsAdmin bit,@IsActive bit AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRANSACTION;
 -- Blocco sulla tabella: due amministratori che si tolgono il ruolo a vicenda non devono lasciare l'app senza amministratori.
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(TABLOCKX,HOLDLOCK) WHERE Id=@Id) THROW 50000,N'Utente non trovato.',1;
 IF EXISTS(SELECT 1 FROM dbo.Users WHERE UserName=@UserName AND Id<>@Id) THROW 50000,N'Nome utente già in uso.',1;
 IF (@IsAdmin=0 OR @IsActive=0) AND NOT EXISTS(SELECT 1 FROM dbo.Users WHERE Id<>@Id AND IsAdmin=1 AND IsActive=1) THROW 50000,N'Deve restare almeno un amministratore attivo.',1;
 -- Cambiando ruolo o stato, le sessioni già aperte dell'utente smettono di valere.
 UPDATE dbo.Users SET SecurityStamp=CASE WHEN IsAdmin<>@IsAdmin OR IsActive<>@IsActive THEN NEWID() ELSE SecurityStamp END,
  UserName=@UserName,DisplayName=@DisplayName,IsAdmin=@IsAdmin,IsActive=@IsActive WHERE Id=@Id;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.UserDelete @ActorId int,@Id int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @ActorId=@Id THROW 50000,N'Non puoi eliminare il tuo account.',1;
 BEGIN TRANSACTION;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(TABLOCKX,HOLDLOCK) WHERE Id=@ActorId AND IsAdmin=1 AND IsActive=1) THROW 50000,N'Solo un amministratore può eliminare un utente.',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE Id=@Id) THROW 50000,N'Utente non trovato.',1;
 DELETE FROM dbo.Shares WHERE FromUserId=@Id OR ToUserId=@Id OR DeckId IN (SELECT Id FROM dbo.Decks WHERE OwnerId=@Id);
 -- Le copie date ad altri restano a loro, senza più il legame con l'originale.
 UPDATE dbo.Decks SET SourceDeckId=NULL,SourceCardId=NULL WHERE SourceDeckId IN (SELECT Id FROM dbo.Decks WHERE OwnerId=@Id);
 DELETE FROM dbo.Reviews WHERE UserId=@Id OR CardId IN (SELECT c.Id FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId WHERE d.OwnerId=@Id);
 DELETE FROM dbo.CardStates WHERE UserId=@Id OR CardId IN (SELECT c.Id FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId WHERE d.OwnerId=@Id);
 DELETE FROM dbo.Cards WHERE DeckId IN (SELECT Id FROM dbo.Decks WHERE OwnerId=@Id);
 DELETE FROM dbo.Decks WHERE OwnerId=@Id;
 DELETE FROM dbo.Folders WHERE OwnerId=@Id;
 DELETE FROM dbo.Users WHERE Id=@Id;
 COMMIT;
END
GO
CREATE OR ALTER PROCEDURE dbo.DeckDelete @UserId int,@Id int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Decks WHERE Id=@Id AND OwnerId=@UserId) THROW 50000,N'Mazzo non trovato.',1;
 BEGIN TRANSACTION;
 DELETE FROM dbo.Shares WHERE DeckId=@Id;
 UPDATE dbo.Decks SET SourceDeckId=NULL,SourceCardId=NULL WHERE SourceDeckId=@Id;
 DELETE r FROM dbo.Reviews r JOIN dbo.Cards c ON c.Id=r.CardId WHERE c.DeckId=@Id;
 DELETE s FROM dbo.CardStates s JOIN dbo.Cards c ON c.Id=s.CardId WHERE c.DeckId=@Id;
 DELETE FROM dbo.Cards WHERE DeckId=@Id;
 DELETE FROM dbo.Decks WHERE Id=@Id;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.UserPeers @UserId int AS
BEGIN SET NOCOUNT ON; SELECT Id,UserName,DisplayName FROM dbo.Users WHERE IsActive=1 AND Id<>@UserId ORDER BY DisplayName,Id; END
GO
CREATE PROCEDURE dbo.ShareCreate @UserId int,@DeckId int,@ToUserId int,@Message nvarchar(300)=NULL AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Decks WHERE Id=@DeckId AND OwnerId=@UserId) THROW 50000,N'Mazzo non trovato.',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Cards WHERE DeckId=@DeckId) THROW 50000,N'Il mazzo è vuoto: aggiungi almeno una carta prima di condividerlo.',1;
 IF @ToUserId=@UserId OR NOT EXISTS(SELECT 1 FROM dbo.Users WHERE Id=@ToUserId AND IsActive=1) THROW 50000,N'Utente non trovato.',1;
 BEGIN TRANSACTION;
 DECLARE @Status tinyint=(SELECT Status FROM dbo.Shares WITH(UPDLOCK,HOLDLOCK) WHERE DeckId=@DeckId AND ToUserId=@ToUserId);
 IF @Status=0 THROW 50000,N'Gli hai già inviato questo mazzo: aspetta la risposta.',1;
 IF @Status=1 AND EXISTS(SELECT 1 FROM dbo.Decks WHERE OwnerId=@ToUserId AND SourceDeckId=@DeckId) THROW 50000,N'Ha già questo mazzo: può prendere da solo le carte nuove.',1;
 DELETE FROM dbo.Shares WHERE DeckId=@DeckId AND ToUserId=@ToUserId;
 INSERT dbo.Shares(FromUserId,ToUserId,DeckId,Message) VALUES(@UserId,@ToUserId,@DeckId,@Message);
 COMMIT;
END
GO
CREATE PROCEDURE dbo.ShareCount @UserId int AS
BEGIN SET NOCOUNT ON; SELECT COUNT(*) AS Total FROM dbo.Shares WHERE ToUserId=@UserId AND Status=0; END
GO
CREATE PROCEDURE dbo.ShareList @UserId int AS
BEGIN SET NOCOUNT ON;
 -- Ricevute ancora da valutare, e tutte quelle inviate.
 SELECT s.Id,CAST(CASE WHEN s.ToUserId=@UserId THEN 1 ELSE 0 END AS bit) AS Incoming,u.DisplayName AS Person,s.DeckId,d.Name AS DeckName,d.Description,
  (SELECT COUNT(*) FROM dbo.Cards c WHERE c.DeckId=d.Id) AS Cards,s.Message,s.Status,s.CreatedAtUtc
 FROM dbo.Shares s JOIN dbo.Decks d ON d.Id=s.DeckId JOIN dbo.Users u ON u.Id=CASE WHEN s.ToUserId=@UserId THEN s.FromUserId ELSE s.ToUserId END
 WHERE (s.ToUserId=@UserId AND s.Status=0) OR s.FromUserId=@UserId
 ORDER BY s.CreatedAtUtc DESC,s.Id DESC;
END
GO
CREATE PROCEDURE dbo.SharePreview @UserId int,@Id int AS
BEGIN SET NOCOUNT ON;
 SELECT TOP(3) c.Front,c.Back FROM dbo.Shares s JOIN dbo.Cards c ON c.DeckId=s.DeckId WHERE s.Id=@Id AND s.ToUserId=@UserId AND s.Status=0 ORDER BY c.Id;
END
GO
CREATE PROCEDURE dbo.ShareAccept @UserId int,@Id int,@FolderId int=NULL,@Name nvarchar(120) AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome del mazzo è obbligatorio.',1;
 IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella non trovata.',1;
 BEGIN TRANSACTION;
 DECLARE @Source int=(SELECT DeckId FROM dbo.Shares WITH(UPDLOCK,HOLDLOCK) WHERE Id=@Id AND ToUserId=@UserId AND Status=0);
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
CREATE PROCEDURE dbo.ShareDecline @UserId int,@Id int AS
BEGIN SET NOCOUNT ON;
 UPDATE dbo.Shares SET Status=2 WHERE Id=@Id AND ToUserId=@UserId AND Status=0;
 IF @@ROWCOUNT=0 THROW 50000,N'Questa richiesta non è più disponibile.',1;
END
GO
CREATE PROCEDURE dbo.ShareRemove @UserId int,@Id int AS
BEGIN SET NOCOUNT ON;
 -- In attesa annulla l'invio; già accettata interrompe gli aggiornamenti. La copia resta a chi l'ha ricevuta.
 DELETE FROM dbo.Shares WHERE Id=@Id AND FromUserId=@UserId;
 IF @@ROWCOUNT=0 THROW 50000,N'Condivisione non trovata.',1;
END
GO
CREATE PROCEDURE dbo.DeckNews @UserId int,@DeckId int AS
BEGIN SET NOCOUNT ON;
 SELECT u.DisplayName AS Person,(SELECT COUNT(*) FROM dbo.Cards c WHERE c.DeckId=d.SourceDeckId AND c.Id>d.SourceCardId AND NOT EXISTS(SELECT 1 FROM dbo.Cards m WHERE m.DeckId=d.Id AND m.Front=c.Front)) AS Total
 FROM dbo.Decks d JOIN dbo.Shares s ON s.DeckId=d.SourceDeckId AND s.ToUserId=d.OwnerId AND s.Status=1 JOIN dbo.Users u ON u.Id=s.FromUserId
 WHERE d.Id=@DeckId AND d.OwnerId=@UserId;
END
GO
CREATE PROCEDURE dbo.DeckPull @UserId int,@DeckId int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRANSACTION;
 DECLARE @Source int,@From int,@Last int,@Added int;
 SELECT @Source=d.SourceDeckId,@From=d.SourceCardId FROM dbo.Decks d WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Shares s ON s.DeckId=d.SourceDeckId AND s.ToUserId=d.OwnerId AND s.Status=1 WHERE d.Id=@DeckId AND d.OwnerId=@UserId;
 IF @Source IS NULL THROW 50000,N'Questo mazzo non riceve più aggiornamenti.',1;
 SET @Last=COALESCE((SELECT MAX(Id) FROM dbo.Cards WHERE DeckId=@Source),@From);
 IF @Last<@From SET @Last=@From;
 -- Solo le carte aggiunte dopo l'ultima volta: quelle modificate o eliminate da chi ha ricevuto il mazzo restano come le ha lasciate.
 INSERT dbo.Cards(DeckId,Front,Back,Tags) SELECT @DeckId,c.Front,c.Back,c.Tags FROM dbo.Cards c
 WHERE c.DeckId=@Source AND c.Id>@From AND c.Id<=@Last AND NOT EXISTS(SELECT 1 FROM dbo.Cards m WHERE m.DeckId=@DeckId AND m.Front=c.Front) ORDER BY c.Id;
 SET @Added=@@ROWCOUNT;
 UPDATE dbo.Decks SET SourceCardId=@Last WHERE Id=@DeckId;
 COMMIT;
 SELECT @Added AS Added;
END
GO
