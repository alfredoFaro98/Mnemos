CREATE PROCEDURE dbo.DeckImport @UserId int,@DeckId int,@Name nvarchar(120)=NULL,@Description nvarchar(500)=NULL,@NewPerDay int=20,@Cards nvarchar(max) AS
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
  IF EXISTS(SELECT 1 FROM dbo.Decks WITH(UPDLOCK,HOLDLOCK) WHERE OwnerId=@UserId AND Name=@Name) THROW 50000,N'Hai già un mazzo con questo nome. Sceglilo come destinazione o cambia nome.',1;
  INSERT dbo.Decks(OwnerId,Name,Description,NewPerDay) VALUES(@UserId,@Name,@Description,@NewPerDay);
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
