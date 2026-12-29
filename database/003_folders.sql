CREATE TABLE dbo.Folders(
 Id int IDENTITY PRIMARY KEY,
 OwnerId int NOT NULL CONSTRAINT FK_Folders_Users REFERENCES dbo.Users(Id),
 ParentId int NULL CONSTRAINT FK_Folders_Parent REFERENCES dbo.Folders(Id),
 Name nvarchar(100) NOT NULL,
 CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_Folders_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
 CONSTRAINT UQ_Folders_Owner_Parent_Name UNIQUE(OwnerId,ParentId,Name));
CREATE INDEX IX_Folders_Parent ON dbo.Folders(ParentId);
ALTER TABLE dbo.Decks ADD FolderId int NULL CONSTRAINT FK_Decks_Folders REFERENCES dbo.Folders(Id);
GO
-- Lo stesso nome di mazzo può ripetersi in cartelle diverse.
ALTER TABLE dbo.Decks DROP CONSTRAINT UQ_Decks_Owner_Name;
ALTER TABLE dbo.Decks ADD CONSTRAINT UQ_Decks_Owner_Folder_Name UNIQUE(OwnerId,FolderId,Name);
CREATE INDEX IX_Decks_Folder ON dbo.Decks(FolderId);
GO
CREATE PROCEDURE dbo.FolderList @UserId int AS
BEGIN SET NOCOUNT ON; SELECT Id,ParentId,Name FROM dbo.Folders WHERE OwnerId=@UserId ORDER BY Name,Id; END
GO
CREATE PROCEDURE dbo.FolderSave @UserId int,@Id int,@ParentId int=NULL,@Name nvarchar(100) AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome della cartella è obbligatorio.',1;
 BEGIN TRANSACTION;
 -- Le modifiche alle cartelle di un utente avvengono una alla volta: due spostamenti insieme potrebbero creare un ciclo.
 DECLARE @Count int=(SELECT COUNT(*) FROM dbo.Folders WITH(UPDLOCK,HOLDLOCK) WHERE OwnerId=@UserId);
 IF @ParentId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@ParentId AND OwnerId=@UserId) THROW 50000,N'Cartella superiore non trovata.',1;
 IF EXISTS(SELECT 1 FROM dbo.Folders WHERE OwnerId=@UserId AND Id<>@Id AND Name=@Name AND (ParentId=@ParentId OR (ParentId IS NULL AND @ParentId IS NULL))) THROW 50000,N'Qui c''è già una cartella con questo nome.',1;
 IF @Id=0
 BEGIN
  INSERT dbo.Folders(OwnerId,ParentId,Name) VALUES(@UserId,@ParentId,@Name);
  SET @Id=CAST(SCOPE_IDENTITY() AS int);
 END
 ELSE
 BEGIN
  DECLARE @Cursor int=@ParentId;
  WHILE @Cursor IS NOT NULL
  BEGIN
   IF @Cursor=@Id THROW 50000,N'Una cartella non può stare dentro sé stessa.',1;
   SET @Cursor=(SELECT ParentId FROM dbo.Folders WHERE Id=@Cursor);
  END;
  UPDATE dbo.Folders SET ParentId=@ParentId,Name=@Name WHERE Id=@Id AND OwnerId=@UserId;
  IF @@ROWCOUNT=0 THROW 50000,N'Cartella non trovata.',1;
 END;
 COMMIT;
 SELECT @Id AS Id;
END
GO
CREATE PROCEDURE dbo.FolderDelete @UserId int,@Id int AS
BEGIN SET NOCOUNT ON;
 IF EXISTS(SELECT 1 FROM dbo.Folders WHERE ParentId=@Id AND OwnerId=@UserId) OR EXISTS(SELECT 1 FROM dbo.Decks WHERE FolderId=@Id AND OwnerId=@UserId) THROW 50000,N'La cartella non è vuota: sposta prima mazzi e sottocartelle.',1;
 DELETE FROM dbo.Folders WHERE Id=@Id AND OwnerId=@UserId;
 IF @@ROWCOUNT=0 THROW 50000,N'Cartella non trovata.',1;
END
GO
CREATE OR ALTER PROCEDURE dbo.DeckList @UserId int,@DeckId int=NULL,@DayStartUtc datetime2,@DayEndUtc datetime2 AS
BEGIN SET NOCOUNT ON;
 SELECT d.Id,d.FolderId,d.Name,d.Description,d.NewPerDay,c.Total,c.Due,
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
 ORDER BY d.Name,d.Id;
END
GO
CREATE OR ALTER PROCEDURE dbo.DeckSave @UserId int,@Id int,@FolderId int=NULL,@Name nvarchar(120),@Description nvarchar(500)=NULL,@NewPerDay int AS
BEGIN SET NOCOUNT ON;
 IF LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome del mazzo è obbligatorio.',1;
 IF @NewPerDay NOT BETWEEN 0 AND 999 THROW 50000,N'Le carte nuove al giorno vanno da 0 a 999.',1;
 IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella non trovata.',1;
 IF EXISTS(SELECT 1 FROM dbo.Decks WHERE OwnerId=@UserId AND Name=@Name AND Id<>@Id AND (FolderId=@FolderId OR (FolderId IS NULL AND @FolderId IS NULL))) THROW 50000,N'In questa cartella c''è già un mazzo con questo nome.',1;
 IF @Id=0
 BEGIN
  INSERT dbo.Decks(OwnerId,FolderId,Name,Description,NewPerDay) VALUES(@UserId,@FolderId,@Name,@Description,@NewPerDay);
  SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
 END
 ELSE
 BEGIN
  UPDATE dbo.Decks SET FolderId=@FolderId,Name=@Name,Description=@Description,NewPerDay=@NewPerDay WHERE Id=@Id AND OwnerId=@UserId;
  IF @@ROWCOUNT=0 THROW 50000,N'Mazzo non trovato.',1;
  SELECT @Id AS Id;
 END
END
GO
CREATE OR ALTER PROCEDURE dbo.DeckImport @UserId int,@DeckId int,@FolderId int=NULL,@Name nvarchar(120)=NULL,@Description nvarchar(500)=NULL,@NewPerDay int=20,@Cards nvarchar(max) AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 -- @Cards: [{"o":ordine,"f":"fronte","b":"retro","t":"tag"}]. DeckId 0 crea il mazzo. Tutto o niente.
 DECLARE @Rows TABLE(Position int PRIMARY KEY,Front nvarchar(2000) NOT NULL,Back nvarchar(4000) NOT NULL,Tags nvarchar(300) NULL);
 DECLARE @Total int,@Added int;
 INSERT @Rows(Position,Front,Back,Tags)
 SELECT o,f,b,t FROM OPENJSON(@Cards) WITH(o int '$.o',f nvarchar(2000) '$.f',b nvarchar(4000) '$.b',t nvarchar(300) '$.t');
 SET @Total=@@ROWCOUNT;
 IF @Total=0 THROW 50000,N'Non ci sono carte da importare.',1;
 BEGIN TRANSACTION;
 IF @DeckId=0
 BEGIN
  IF @Name IS NULL OR LTRIM(RTRIM(@Name))='' THROW 50000,N'Il nome del mazzo è obbligatorio.',1;
  IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella non trovata.',1;
  IF EXISTS(SELECT 1 FROM dbo.Decks WITH(UPDLOCK,HOLDLOCK) WHERE OwnerId=@UserId AND Name=@Name AND (FolderId=@FolderId OR (FolderId IS NULL AND @FolderId IS NULL))) THROW 50000,N'In questa cartella c''è già un mazzo con questo nome. Sceglilo come destinazione o cambia nome.',1;
  INSERT dbo.Decks(OwnerId,FolderId,Name,Description,NewPerDay) VALUES(@UserId,@FolderId,@Name,@Description,@NewPerDay);
  SET @DeckId=CAST(SCOPE_IDENTITY() AS int);
 END
 ELSE IF NOT EXISTS(SELECT 1 FROM dbo.Decks WITH(UPDLOCK,HOLDLOCK) WHERE Id=@DeckId AND OwnerId=@UserId) THROW 50000,N'Mazzo non trovato.',1;
 -- Il primo di più fronti uguali vince; quelli già nel mazzo restano come sono, con i loro progressi.
 INSERT dbo.Cards(DeckId,Front,Back,Tags)
 SELECT @DeckId,r.Front,r.Back,r.Tags FROM @Rows r
 WHERE NOT EXISTS(SELECT 1 FROM @Rows p WHERE p.Front=r.Front AND p.Position<r.Position)
  AND NOT EXISTS(SELECT 1 FROM dbo.Cards c WHERE c.DeckId=@DeckId AND c.Front=r.Front)
 ORDER BY r.Position;
 SET @Added=@@ROWCOUNT;
 COMMIT;
 SELECT @DeckId AS DeckId,@Added AS Added,@Total-@Added AS Skipped;
END
GO
