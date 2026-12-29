CREATE TABLE dbo.Users(
 Id int IDENTITY PRIMARY KEY,
 UserName nvarchar(60) NOT NULL CONSTRAINT UQ_Users_UserName UNIQUE,
 DisplayName nvarchar(80) NOT NULL,
 PasswordHash nvarchar(400) NOT NULL,
 IsAdmin bit NOT NULL,
 IsActive bit NOT NULL CONSTRAINT DF_Users_IsActive DEFAULT 1,
 FailedCount int NOT NULL CONSTRAINT DF_Users_FailedCount DEFAULT 0,
 LockedUntilUtc datetime2 NULL,
 SecurityStamp uniqueidentifier NOT NULL CONSTRAINT DF_Users_SecurityStamp DEFAULT NEWID(),
 CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_Users_CreatedAtUtc DEFAULT SYSUTCDATETIME());
CREATE TABLE dbo.Decks(
 Id int IDENTITY PRIMARY KEY,
 OwnerId int NOT NULL CONSTRAINT FK_Decks_Users REFERENCES dbo.Users(Id),
 Name nvarchar(120) NOT NULL,
 Description nvarchar(500) NULL,
 NewPerDay int NOT NULL CONSTRAINT DF_Decks_NewPerDay DEFAULT 20 CONSTRAINT CK_Decks_NewPerDay CHECK(NewPerDay BETWEEN 0 AND 999),
 CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_Decks_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
 CONSTRAINT UQ_Decks_Owner_Name UNIQUE(OwnerId,Name));
CREATE TABLE dbo.Cards(
 Id int IDENTITY PRIMARY KEY,
 DeckId int NOT NULL CONSTRAINT FK_Cards_Decks REFERENCES dbo.Decks(Id),
 Front nvarchar(2000) NOT NULL,
 Back nvarchar(4000) NOT NULL,
 Tags nvarchar(300) NULL,
 CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_Cards_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
 UpdatedAtUtc datetime2 NOT NULL CONSTRAINT DF_Cards_UpdatedAtUtc DEFAULT SYSUTCDATETIME());
CREATE INDEX IX_Cards_Deck ON dbo.Cards(DeckId);
-- I progressi sono per utente E carta: un mazzo condiviso in futuro non richiede di spostare i dati.
-- State: 1 apprendimento, 2 ripasso, 3 riapprendimento. Una carta senza riga e nuova.
CREATE TABLE dbo.CardStates(
 UserId int NOT NULL CONSTRAINT FK_CardStates_Users REFERENCES dbo.Users(Id),
 CardId int NOT NULL CONSTRAINT FK_CardStates_Cards REFERENCES dbo.Cards(Id),
 State tinyint NOT NULL CONSTRAINT CK_CardStates_State CHECK(State IN (1,2,3)),
 Step int NULL,
 Stability float NOT NULL,
 Difficulty float NOT NULL,
 DueUtc datetime2 NOT NULL,
 LastReviewUtc datetime2 NOT NULL,
 Reps int NOT NULL,
 Lapses int NOT NULL,
 CONSTRAINT PK_CardStates PRIMARY KEY(UserId,CardId));
CREATE INDEX IX_CardStates_Due ON dbo.CardStates(UserId,DueUtc) INCLUDE(State);
CREATE INDEX IX_CardStates_Card ON dbo.CardStates(CardId);
CREATE TABLE dbo.Reviews(
 Id bigint IDENTITY PRIMARY KEY,
 UserId int NOT NULL CONSTRAINT FK_Reviews_Users REFERENCES dbo.Users(Id),
 CardId int NOT NULL CONSTRAINT FK_Reviews_Cards REFERENCES dbo.Cards(Id),
 Rating tinyint NOT NULL CONSTRAINT CK_Reviews_Rating CHECK(Rating BETWEEN 1 AND 4),
 StateBefore tinyint NOT NULL,
 Stability float NOT NULL,
 Difficulty float NOT NULL,
 DueUtc datetime2 NOT NULL,
 ReviewedAtUtc datetime2 NOT NULL,
 ElapsedMs int NOT NULL);
CREATE INDEX IX_Reviews_User_Date ON dbo.Reviews(UserId,ReviewedAtUtc) INCLUDE(CardId,StateBefore);
CREATE INDEX IX_Reviews_Card ON dbo.Reviews(CardId);
GO
CREATE PROCEDURE dbo.UserCount AS
BEGIN SET NOCOUNT ON; SELECT COUNT(*) AS Total FROM dbo.Users; END
GO
CREATE PROCEDURE dbo.UserGet @UserName nvarchar(60)=NULL,@Id int=NULL AS
BEGIN SET NOCOUNT ON;
 SELECT Id,UserName,DisplayName,PasswordHash,IsAdmin,IsActive,FailedCount,LockedUntilUtc,SecurityStamp FROM dbo.Users WHERE UserName=@UserName OR Id=@Id;
END
GO
CREATE PROCEDURE dbo.UserList AS
BEGIN SET NOCOUNT ON; SELECT Id,UserName,DisplayName,IsAdmin,IsActive FROM dbo.Users ORDER BY DisplayName,Id; END
GO
CREATE PROCEDURE dbo.UserCreate @UserName nvarchar(60),@DisplayName nvarchar(80),@PasswordHash nvarchar(400),@IsAdmin bit,@FirstOnly bit=0 AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRANSACTION;
 -- Il blocco sulla tabella impedisce a due configurazioni iniziali contemporanee di creare due amministratori.
 IF @FirstOnly=1 AND EXISTS(SELECT 1 FROM dbo.Users WITH(TABLOCKX,HOLDLOCK)) THROW 50000,N'La configurazione iniziale è già stata completata.',1;
 IF EXISTS(SELECT 1 FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserName=@UserName) THROW 50000,N'Nome utente già in uso.',1;
 INSERT dbo.Users(UserName,DisplayName,PasswordHash,IsAdmin) VALUES(@UserName,@DisplayName,@PasswordHash,@IsAdmin);
 COMMIT;
END
GO
CREATE PROCEDURE dbo.UserSetPassword @Id int,@PasswordHash nvarchar(400) AS
BEGIN SET NOCOUNT ON;
 UPDATE dbo.Users SET PasswordHash=@PasswordHash,SecurityStamp=NEWID(),FailedCount=0,LockedUntilUtc=NULL WHERE Id=@Id;
 IF @@ROWCOUNT=0 THROW 50000,N'Utente non trovato.',1;
END
GO
CREATE PROCEDURE dbo.UserSetActive @Id int,@IsActive bit AS
BEGIN SET NOCOUNT ON;
 IF @IsActive=0 AND EXISTS(SELECT 1 FROM dbo.Users WHERE Id=@Id AND IsAdmin=1) THROW 50000,N'Un amministratore non può essere disattivato.',1;
 UPDATE dbo.Users SET IsActive=@IsActive,SecurityStamp=NEWID() WHERE Id=@Id;
 IF @@ROWCOUNT=0 THROW 50000,N'Utente non trovato.',1;
END
GO
CREATE PROCEDURE dbo.UserLoginResult @Id int,@Success bit,@NowUtc datetime2 AS
BEGIN SET NOCOUNT ON;
 -- Cinque tentativi errati bloccano l'accesso per quindici minuti.
 IF @Success=1 UPDATE dbo.Users SET FailedCount=0,LockedUntilUtc=NULL WHERE Id=@Id;
 ELSE UPDATE dbo.Users SET LockedUntilUtc=CASE WHEN FailedCount+1>=5 THEN DATEADD(MINUTE,15,@NowUtc) ELSE LockedUntilUtc END,FailedCount=CASE WHEN FailedCount+1>=5 THEN 0 ELSE FailedCount+1 END WHERE Id=@Id;
END
GO
CREATE PROCEDURE dbo.DeckList @UserId int,@DeckId int=NULL,@DayStartUtc datetime2,@DayEndUtc datetime2 AS
BEGIN SET NOCOUNT ON;
 SELECT d.Id,d.Name,d.Description,d.NewPerDay,c.Total,c.Due,
  CASE WHEN c.Fresh<l.NewLeft THEN c.Fresh ELSE l.NewLeft END AS New
 FROM dbo.Decks d
 CROSS APPLY(SELECT COUNT(k.Id) AS Total,
   COALESCE(SUM(CASE WHEN s.DueUtc<@DayEndUtc THEN 1 ELSE 0 END),0) AS Due,
   COALESCE(SUM(CASE WHEN k.Id IS NOT NULL AND s.CardId IS NULL THEN 1 ELSE 0 END),0) AS Fresh
  FROM dbo.Cards k LEFT JOIN dbo.CardStates s ON s.CardId=k.Id AND s.UserId=@UserId WHERE k.DeckId=d.Id) c
 CROSS APPLY(SELECT COUNT(*) AS Done FROM dbo.Reviews r JOIN dbo.Cards k ON k.Id=r.CardId
  WHERE k.DeckId=d.Id AND r.UserId=@UserId AND r.StateBefore=0 AND r.ReviewedAtUtc>=@DayStartUtc) t
 CROSS APPLY(SELECT CASE WHEN d.NewPerDay>t.Done THEN d.NewPerDay-t.Done ELSE 0 END AS NewLeft) l
 WHERE d.OwnerId=@UserId AND (@DeckId IS NULL OR d.Id=@DeckId)
 ORDER BY d.Name;
END
GO
CREATE PROCEDURE dbo.DeckSave @UserId int,@Id int,@Name nvarchar(120),@Description nvarchar(500)=NULL,@NewPerDay int AS
BEGIN SET NOCOUNT ON;
 IF LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome del mazzo è obbligatorio.',1;
 IF @NewPerDay NOT BETWEEN 0 AND 999 THROW 50000,N'Le carte nuove al giorno vanno da 0 a 999.',1;
 IF EXISTS(SELECT 1 FROM dbo.Decks WHERE OwnerId=@UserId AND Name=@Name AND Id<>@Id) THROW 50000,N'Hai già un mazzo con questo nome.',1;
 IF @Id=0
 BEGIN
  INSERT dbo.Decks(OwnerId,Name,Description,NewPerDay) VALUES(@UserId,@Name,@Description,@NewPerDay);
  SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
 END
 ELSE
 BEGIN
  UPDATE dbo.Decks SET Name=@Name,Description=@Description,NewPerDay=@NewPerDay WHERE Id=@Id AND OwnerId=@UserId;
  IF @@ROWCOUNT=0 THROW 50000,N'Mazzo non trovato.',1;
  SELECT @Id AS Id;
 END
END
GO
CREATE PROCEDURE dbo.DeckDelete @UserId int,@Id int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Decks WHERE Id=@Id AND OwnerId=@UserId) THROW 50000,N'Mazzo non trovato.',1;
 BEGIN TRANSACTION;
 DELETE r FROM dbo.Reviews r JOIN dbo.Cards c ON c.Id=r.CardId WHERE c.DeckId=@Id;
 DELETE s FROM dbo.CardStates s JOIN dbo.Cards c ON c.Id=s.CardId WHERE c.DeckId=@Id;
 DELETE FROM dbo.Cards WHERE DeckId=@Id;
 DELETE FROM dbo.Decks WHERE Id=@Id;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.CardList @UserId int,@DeckId int=NULL,@Search nvarchar(100)=NULL,@Page int=1,@PageSize int=50 AS
BEGIN SET NOCOUNT ON;
 -- CHARINDEX cerca il testo alla lettera: % e _ non diventano caratteri jolly.
 SELECT c.Id,c.DeckId,d.Name AS DeckName,c.Front,c.Back,c.Tags,s.DueUtc,COUNT(*) OVER() AS Total
 FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId LEFT JOIN dbo.CardStates s ON s.CardId=c.Id AND s.UserId=@UserId
 WHERE d.OwnerId=@UserId AND (@DeckId IS NULL OR c.DeckId=@DeckId)
  AND (@Search IS NULL OR CHARINDEX(@Search,c.Front)>0 OR CHARINDEX(@Search,c.Back)>0 OR CHARINDEX(@Search,c.Tags)>0)
 ORDER BY c.Id DESC OFFSET (@Page-1)*@PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
END
GO
CREATE PROCEDURE dbo.CardSave @UserId int,@Id int,@DeckId int,@Front nvarchar(2000),@Back nvarchar(4000),@Tags nvarchar(300)=NULL AS
BEGIN SET NOCOUNT ON;
 IF LTRIM(RTRIM(@Front))='' OR LTRIM(RTRIM(@Back))='' THROW 50000,N'Compila fronte e retro.',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Decks WHERE Id=@DeckId AND OwnerId=@UserId) THROW 50000,N'Mazzo non trovato.',1;
 IF @Id=0 INSERT dbo.Cards(DeckId,Front,Back,Tags) VALUES(@DeckId,@Front,@Back,@Tags);
 ELSE
 BEGIN
  UPDATE c SET DeckId=@DeckId,Front=@Front,Back=@Back,Tags=@Tags,UpdatedAtUtc=SYSUTCDATETIME()
  FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId WHERE c.Id=@Id AND d.OwnerId=@UserId;
  IF @@ROWCOUNT=0 THROW 50000,N'Carta non trovata.',1;
 END
END
GO
CREATE PROCEDURE dbo.CardDelete @UserId int,@Id int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId WHERE c.Id=@Id AND d.OwnerId=@UserId) THROW 50000,N'Carta non trovata.',1;
 BEGIN TRANSACTION;
 DELETE FROM dbo.Reviews WHERE CardId=@Id;
 DELETE FROM dbo.CardStates WHERE CardId=@Id;
 DELETE FROM dbo.Cards WHERE Id=@Id;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.StudyNext @UserId int,@DeckId int,@NewLeft int,@NowUtc datetime2,@DayEndUtc datetime2 AS
BEGIN SET NOCOUNT ON;
 -- Prima le carte in apprendimento scadute, poi i ripassi di oggi, poi le nuove; infine quelle in apprendimento che scadono oggi.
 SELECT TOP(1) c.Id,c.Front,c.Back,c.Tags,s.State,s.Step,s.Stability,s.Difficulty,s.DueUtc,s.LastReviewUtc,COALESCE(s.Reps,0) AS Reps,COALESCE(s.Lapses,0) AS Lapses
 FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId LEFT JOIN dbo.CardStates s ON s.CardId=c.Id AND s.UserId=@UserId
 CROSS APPLY(SELECT CASE WHEN s.State IN (1,3) AND s.DueUtc<=@NowUtc THEN 1 WHEN s.State=2 AND s.DueUtc<@DayEndUtc THEN 2 WHEN s.CardId IS NULL AND @NewLeft>0 THEN 3 WHEN s.State IN (1,3) AND s.DueUtc<@DayEndUtc THEN 4 END AS Priority) p
 WHERE c.DeckId=@DeckId AND d.OwnerId=@UserId AND p.Priority IS NOT NULL
 ORDER BY p.Priority,s.DueUtc,c.Id;
END
GO
CREATE PROCEDURE dbo.ReviewSave @UserId int,@CardId int,@ExpectedReps int,@Rating tinyint,@State tinyint,@Step int=NULL,@Stability float,@Difficulty float,@DueUtc datetime2,@Lapses int,@NowUtc datetime2,@ElapsedMs int AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId WHERE c.Id=@CardId AND d.OwnerId=@UserId) THROW 50000,N'Carta non trovata.',1;
 BEGIN TRANSACTION;
 DECLARE @Reps int,@Before tinyint;
 SELECT @Reps=Reps,@Before=State FROM dbo.CardStates WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@UserId AND CardId=@CardId;
 -- Un doppio clic o una seconda scheda non devono contare lo stesso ripasso due volte.
 IF COALESCE(@Reps,0)<>@ExpectedReps THROW 50000,N'Questa carta è già stata valutata altrove.',1;
 IF @Reps IS NULL
  INSERT dbo.CardStates(UserId,CardId,State,Step,Stability,Difficulty,DueUtc,LastReviewUtc,Reps,Lapses) VALUES(@UserId,@CardId,@State,@Step,@Stability,@Difficulty,@DueUtc,@NowUtc,1,@Lapses);
 ELSE
  UPDATE dbo.CardStates SET State=@State,Step=@Step,Stability=@Stability,Difficulty=@Difficulty,DueUtc=@DueUtc,LastReviewUtc=@NowUtc,Reps=Reps+1,Lapses=@Lapses WHERE UserId=@UserId AND CardId=@CardId;
 INSERT dbo.Reviews(UserId,CardId,Rating,StateBefore,Stability,Difficulty,DueUtc,ReviewedAtUtc,ElapsedMs) VALUES(@UserId,@CardId,@Rating,COALESCE(@Before,0),@Stability,@Difficulty,@DueUtc,@NowUtc,@ElapsedMs);
 COMMIT;
END
GO
