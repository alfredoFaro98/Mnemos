-- Importazione della selezione completa in una sola transazione. Le cartelle già esistenti si riutilizzano.
CREATE PROCEDURE dbo.FolderImport @UserId int,@FolderId int=NULL,@Decks nvarchar(max) AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRY
  BEGIN TRANSACTION;
  DECLARE @Lock int=(SELECT COUNT(*) FROM dbo.Folders WITH(UPDLOCK,HOLDLOCK) WHERE OwnerId=@UserId);
  SET @Lock=(SELECT COUNT(*) FROM dbo.Decks WITH(UPDLOCK,HOLDLOCK) WHERE OwnerId=@UserId);
  IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella di destinazione non trovata.',1;
  DECLARE @Files TABLE(Position int PRIMARY KEY,Body nvarchar(max));
  INSERT @Files SELECT CONVERT(int,[key]),value FROM OPENJSON(@Decks);
  IF (SELECT COUNT(*) FROM @Files) NOT BETWEEN 1 AND 200 THROW 50000,N'Scegli da 1 a 200 file.',1;
  DECLARE @Results TABLE(DeckId int,Added int,Skipped int);
  DECLARE @Index int=0,@Body nvarchar(max),@Parent int,@Segment nvarchar(max),@Next int,@Step int,@Path nvarchar(max),@Name nvarchar(max),@Mode nvarchar(20),@Description nvarchar(max),@PerDay int,@Cards nvarchar(max),@Deck int;
  WHILE @Index<(SELECT COUNT(*) FROM @Files)
  BEGIN
   SELECT @Body=Body FROM @Files WHERE Position=@Index;
   SELECT @Path=JSON_QUERY(@Body,'$.path'),@Name=JSON_VALUE(@Body,'$.name'),@Mode=JSON_VALUE(@Body,'$.mode'),@Description=JSON_VALUE(@Body,'$.description'),@PerDay=TRY_CONVERT(int,JSON_VALUE(@Body,'$.newPerDay')),@Cards=JSON_QUERY(@Body,'$.cards');
   IF @Name IS NULL OR LEN(LTRIM(RTRIM(@Name))) NOT BETWEEN 1 AND 120 OR @Mode IS NULL OR @Mode NOT IN ('new','append') OR @PerDay IS NULL OR @PerDay NOT BETWEEN 0 AND 999 OR LEN(@Description)>500 THROW 50000,N'Controlla nome, modalità e impostazioni del mazzo.',1;
   IF (SELECT COUNT(*) FROM OPENJSON(@Cards)) NOT BETWEEN 1 AND 5000 THROW 50000,N'Un file deve contenere da 1 a 5000 carte.',1;
   IF @Path IS NULL OR (SELECT COUNT(*) FROM OPENJSON(@Path))>30 THROW 50000,N'Percorso non valido o troppo profondo.',1;
   SET @Parent=@FolderId; SET @Step=0;
   WHILE @Step<(SELECT COUNT(*) FROM OPENJSON(@Path))
   BEGIN
    SELECT @Segment=value FROM OPENJSON(@Path) WHERE CONVERT(int,[key])=@Step;
    IF LEN(LTRIM(RTRIM(@Segment))) NOT BETWEEN 1 AND 100 OR @Segment IN (N'.',N'..') OR CHARINDEX('/',@Segment)>0 OR CHARINDEX(N'\',@Segment)>0 THROW 50000,N'Nome di cartella non valido.',1;
    SET @Next=NULL;
    SELECT @Next=Id FROM dbo.Folders WHERE OwnerId=@UserId AND Name=@Segment AND (ParentId=@Parent OR ParentId IS NULL AND @Parent IS NULL);
    IF @Next IS NULL
    BEGIN
     INSERT dbo.Folders(OwnerId,ParentId,Name) VALUES(@UserId,@Parent,@Segment);
     SET @Next=CONVERT(int,SCOPE_IDENTITY());
    END;
    SET @Parent=@Next; SET @Step+=1;
   END;
   SET @Deck=0;
   SELECT @Deck=Id FROM dbo.Decks WHERE OwnerId=@UserId AND Name=@Name AND (FolderId=@Parent OR FolderId IS NULL AND @Parent IS NULL);
   IF @Deck<>0 AND @Mode='new' THROW 50000,N'Esiste già un mazzo con questo nome nella cartella. Rinominalo o scegli Aggiungi carte.',1;
   INSERT @Results EXEC dbo.DeckImport @UserId=@UserId,@DeckId=@Deck,@FolderId=@Parent,@Name=@Name,@Description=@Description,@NewPerDay=@PerDay,@Cards=@Cards;
   SET @Index+=1;
  END;
  COMMIT;
  SELECT DeckId,Added,Skipped FROM @Results;
 END TRY
 BEGIN CATCH
  IF @@TRANCOUNT>0 ROLLBACK;
  THROW;
 END CATCH;
END
GO
-- Cambia solo DeckId: identità, memoria FSRS, sospensione e cronologia della carta restano inalterate.
CREATE PROCEDURE dbo.DeckReorganize @UserId int,@Sources nvarchar(max),@FolderId int=NULL,@NewPerDay int,@Paused bit,@RemoveEmpty bit,@Groups nvarchar(max) AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRY
  BEGIN TRANSACTION;
  DECLARE @Lock int=(SELECT COUNT(*) FROM dbo.Decks WITH(UPDLOCK,HOLDLOCK) WHERE OwnerId=@UserId);
  DECLARE @Source TABLE(Id int PRIMARY KEY);
  INSERT @Source SELECT DISTINCT CONVERT(int,value) FROM OPENJSON(@Sources);
  IF (SELECT COUNT(*) FROM @Source) NOT BETWEEN 1 AND 200 OR EXISTS(SELECT 1 FROM @Source s LEFT JOIN dbo.Decks d ON d.Id=s.Id AND d.OwnerId=@UserId WHERE d.Id IS NULL) THROW 50000,N'Un mazzo di origine non è disponibile.',1;
  IF @FolderId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Folders WHERE Id=@FolderId AND OwnerId=@UserId) THROW 50000,N'Cartella non trovata.',1;
  IF @NewPerDay NOT BETWEEN 0 AND 999 THROW 50000,N'Le carte nuove al giorno vanno da 0 a 999.',1;
  DECLARE @Plans TABLE(Position int PRIMARY KEY,TargetId int,Name nvarchar(max),Cards nvarchar(max));
  INSERT @Plans SELECT CONVERT(int,j.[key]),p.target,p.name,p.cards FROM OPENJSON(@Groups) j CROSS APPLY OPENJSON(j.value) WITH(target int,name nvarchar(max),cards nvarchar(max) AS JSON) p;
  IF (SELECT COUNT(*) FROM @Plans) NOT BETWEEN 1 AND 200 THROW 50000,N'Scegli da 1 a 200 destinazioni.',1;
  IF EXISTS(SELECT 1 FROM @Plans WHERE TargetId IS NULL OR TargetId<0 OR TargetId=0 AND (Name IS NULL OR LEN(LTRIM(RTRIM(Name))) NOT BETWEEN 1 AND 120)) THROW 50000,N'Nome di destinazione non valido.',1;
  IF EXISTS(SELECT 1 FROM @Plans p LEFT JOIN dbo.Decks d ON d.Id=p.TargetId AND d.OwnerId=@UserId WHERE p.TargetId<>0 AND d.Id IS NULL) THROW 50000,N'Mazzo di destinazione non trovato.',1;
  DECLARE @Moves TABLE(CardId int,Position int);
  INSERT @Moves SELECT CONVERT(int,j.value),p.Position FROM @Plans p CROSS APPLY OPENJSON(p.Cards) j;
  IF (SELECT COUNT(*) FROM @Moves) NOT BETWEEN 1 AND 50000 OR EXISTS(SELECT CardId FROM @Moves GROUP BY CardId HAVING COUNT(*)>1) THROW 50000,N'Le carte devono comparire una sola volta nel piano.',1;
  IF EXISTS(SELECT 1 FROM @Plans p WHERE NOT EXISTS(SELECT 1 FROM @Moves m WHERE m.Position=p.Position)) THROW 50000,N'Una destinazione non contiene carte.',1;
  IF EXISTS(SELECT 1 FROM @Moves m LEFT JOIN dbo.Cards c WITH(UPDLOCK,HOLDLOCK) ON c.Id=m.CardId LEFT JOIN @Source s ON s.Id=c.DeckId WHERE s.Id IS NULL) THROW 50000,N'Le carte sono cambiate: aggiorna l''anteprima.',1;
  -- Le condivisioni restano legate ai mazzi: spostare carte cambierebbe il materiale degli altri utenti.
  -- Il distacco è esplicito nell'anteprima e riguarda solo i mazzi effettivamente coinvolti.
  DECLARE @Affected TABLE(Id int PRIMARY KEY);
  INSERT @Affected SELECT Id FROM @Source UNION SELECT TargetId FROM @Plans WHERE TargetId<>0;
  DELETE FROM dbo.Shares WHERE DeckId IN(SELECT Id FROM @Affected);
  UPDATE dbo.Decks SET SourceDeckId=NULL,SourceCardId=NULL WHERE Id IN(SELECT Id FROM @Affected) OR SourceDeckId IN(SELECT Id FROM @Affected);
  DECLARE @Results TABLE(DeckId int,Name nvarchar(120),Cards int);
  DECLARE @Index int=0,@Target int,@Name nvarchar(max),@Count int;
  WHILE @Index<(SELECT COUNT(*) FROM @Plans)
  BEGIN
   SELECT @Target=TargetId,@Name=Name FROM @Plans WHERE Position=@Index;
   IF @Target=0
   BEGIN
    IF EXISTS(SELECT 1 FROM dbo.Decks WHERE OwnerId=@UserId AND Name=@Name AND (FolderId=@FolderId OR FolderId IS NULL AND @FolderId IS NULL)) THROW 50000,N'Un nome di destinazione è già usato. Modifica i nomi nell''anteprima.',1;
    INSERT dbo.Decks(OwnerId,FolderId,Name,NewPerDay,IsPaused) VALUES(@UserId,@FolderId,@Name,@NewPerDay,@Paused);
    SET @Target=CONVERT(int,SCOPE_IDENTITY());
   END;
   UPDATE c SET DeckId=@Target FROM dbo.Cards c JOIN @Moves m ON m.CardId=c.Id AND m.Position=@Index;
   SET @Count=@@ROWCOUNT;
   INSERT @Results SELECT @Target,Name,@Count FROM dbo.Decks WHERE Id=@Target;
   SET @Index+=1;
  END;
  IF @RemoveEmpty=1 DELETE d FROM dbo.Decks d JOIN @Source s ON s.Id=d.Id WHERE NOT EXISTS(SELECT 1 FROM dbo.Cards c WHERE c.DeckId=d.Id) AND NOT EXISTS(SELECT 1 FROM @Results r WHERE r.DeckId=d.Id);
  COMMIT;
  SELECT DeckId,Name,Cards FROM @Results;
 END TRY
 BEGIN CATCH
  IF @@TRANCOUNT>0 ROLLBACK;
  THROW;
 END CATCH;
END
GO
