ALTER TABLE dbo.Decks ADD IsPaused bit NOT NULL CONSTRAINT DF_Decks_IsPaused DEFAULT 0;
ALTER TABLE dbo.Cards ADD IsSuspended bit NOT NULL CONSTRAINT DF_Cards_IsSuspended DEFAULT 0;
GO
CREATE OR ALTER PROCEDURE dbo.DeckList @UserId int,@DeckId int=NULL,@DayStartUtc datetime2,@DayEndUtc datetime2 AS
BEGIN SET NOCOUNT ON;
 SELECT d.Id,d.FolderId,d.Name,d.Description,d.NewPerDay,d.IsPaused,c.Total,
  CASE WHEN d.IsPaused=1 THEN 0 ELSE c.Due END AS Due,
  CASE WHEN d.IsPaused=1 THEN 0 WHEN c.Fresh<l.NewLeft THEN c.Fresh ELSE l.NewLeft END AS New
 FROM dbo.Decks d
 CROSS APPLY(SELECT COUNT(k.Id) AS Total,
   COALESCE(SUM(CASE WHEN s.DueUtc<@DayEndUtc AND k.IsSuspended=0 THEN 1 ELSE 0 END),0) AS Due,
   COALESCE(SUM(CASE WHEN k.IsSuspended=0 AND s.CardId IS NULL THEN 1 ELSE 0 END),0) AS Fresh
  FROM dbo.Cards k LEFT JOIN dbo.CardStates s ON s.CardId=k.Id AND s.UserId=@UserId WHERE k.DeckId=d.Id) c
 CROSS APPLY(SELECT COUNT(*) AS Done FROM dbo.Reviews r JOIN dbo.Cards k ON k.Id=r.CardId
  WHERE k.DeckId=d.Id AND r.UserId=@UserId AND r.StateBefore=0 AND r.ReviewedAtUtc>=@DayStartUtc) t
 CROSS APPLY(SELECT CASE WHEN d.NewPerDay>t.Done THEN d.NewPerDay-t.Done ELSE 0 END AS NewLeft) l
 WHERE d.OwnerId=@UserId AND (@DeckId IS NULL OR d.Id=@DeckId)
 ORDER BY d.Name,d.Id;
END
GO
CREATE OR ALTER PROCEDURE dbo.CardList @UserId int,@DeckId int=NULL,@Search nvarchar(100)=NULL,@Page int=1,@PageSize int=50 AS
BEGIN SET NOCOUNT ON;
 -- CHARINDEX cerca il testo alla lettera: % e _ non diventano caratteri jolly.
 SELECT c.Id,c.DeckId,d.Name AS DeckName,c.Front,c.Back,c.Tags,c.IsSuspended,s.DueUtc,COUNT(*) OVER() AS Total
 FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId LEFT JOIN dbo.CardStates s ON s.CardId=c.Id AND s.UserId=@UserId
 WHERE d.OwnerId=@UserId AND (@DeckId IS NULL OR c.DeckId=@DeckId)
  AND (@Search IS NULL OR CHARINDEX(@Search,c.Front)>0 OR CHARINDEX(@Search,c.Back)>0 OR CHARINDEX(@Search,c.Tags)>0)
 ORDER BY c.Id DESC OFFSET (@Page-1)*@PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;
END
GO
CREATE OR ALTER PROCEDURE dbo.StudyNext @UserId int,@DeckId int,@NewLeft int,@NowUtc datetime2,@DayEndUtc datetime2 AS
BEGIN SET NOCOUNT ON;
 -- Prima le carte in apprendimento scadute, poi i ripassi di oggi, poi le nuove; infine quelle in apprendimento che scadono oggi.
 SELECT TOP(1) c.Id,c.Front,c.Back,c.Tags,s.State,s.Step,s.Stability,s.Difficulty,s.DueUtc,s.LastReviewUtc,COALESCE(s.Reps,0) AS Reps,COALESCE(s.Lapses,0) AS Lapses
 FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId LEFT JOIN dbo.CardStates s ON s.CardId=c.Id AND s.UserId=@UserId
 CROSS APPLY(SELECT CASE WHEN s.State IN (1,3) AND s.DueUtc<=@NowUtc THEN 1 WHEN s.State=2 AND s.DueUtc<@DayEndUtc THEN 2 WHEN s.CardId IS NULL AND @NewLeft>0 THEN 3 WHEN s.State IN (1,3) AND s.DueUtc<@DayEndUtc THEN 4 END AS Priority) p
 WHERE c.DeckId=@DeckId AND d.OwnerId=@UserId AND d.IsPaused=0 AND c.IsSuspended=0 AND p.Priority IS NOT NULL
 ORDER BY p.Priority,s.DueUtc,c.Id;
END
GO
CREATE PROCEDURE dbo.DeckPause @UserId int,@Id int,@Paused bit,@NowUtc datetime2,@DayEndUtc datetime2 AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRANSACTION;
 DECLARE @Was bit=(SELECT IsPaused FROM dbo.Decks WITH(UPDLOCK,HOLDLOCK) WHERE Id=@Id AND OwnerId=@UserId);
 IF @Was IS NULL THROW 50000,N'Mazzo non trovato.',1;
 UPDATE dbo.Decks SET IsPaused=@Paused WHERE Id=@Id;
 IF @Was=1 AND @Paused=0
 BEGIN
  -- I ripassi accumulati tornano venti al giorno, prima quelli più a rischio: conta il tempo passato rispetto alla stabilità.
  -- LastReviewUtc non cambia, quindi FSRS tiene conto di tutta l'attesa.
  ;WITH Late AS(SELECT s.DueUtc,ROW_NUMBER() OVER(ORDER BY DATEDIFF(MINUTE,s.LastReviewUtc,@NowUtc)/s.Stability DESC,s.CardId) AS Position
   FROM dbo.CardStates s JOIN dbo.Cards c ON c.Id=s.CardId WHERE c.DeckId=@Id AND s.UserId=@UserId AND c.IsSuspended=0 AND s.DueUtc<@DayEndUtc)
  UPDATE Late SET DueUtc=DATEADD(DAY,(Position-1)/20,@NowUtc) WHERE Position>20;
 END;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.CardSuspend @UserId int,@Id int,@Suspended bit AS
BEGIN SET NOCOUNT ON;
 UPDATE c SET IsSuspended=@Suspended FROM dbo.Cards c JOIN dbo.Decks d ON d.Id=c.DeckId WHERE c.Id=@Id AND d.OwnerId=@UserId;
 IF @@ROWCOUNT=0 THROW 50000,N'Carta non trovata.',1;
END
GO
