-- Collegamento agli account di Apollo. Le procedure User* di prima restano, inutilizzate, salvo UserCount e UserPeers.
ALTER TABLE dbo.Users ADD ApolloId uniqueidentifier NULL;
GO
CREATE UNIQUE INDEX UX_Users_ApolloId ON dbo.Users(ApolloId) WHERE ApolloId IS NOT NULL;
GO
CREATE PROCEDURE dbo.AccountList @Id int=NULL AS
BEGIN SET NOCOUNT ON;
 SELECT Id,ApolloId,UserName,DisplayName,PasswordHash,IsAdmin,IsActive,FailedCount,LockedUntilUtc,SecurityStamp,MustChangePassword,LastLoginUtc,CreatedAtUtc FROM dbo.Users WHERE @Id IS NULL OR Id=@Id ORDER BY DisplayName,Id;
END
GO
CREATE PROCEDURE dbo.AccountCreate @ApolloId uniqueidentifier,@UserName nvarchar(60),@DisplayName nvarchar(80),@IsAdmin bit,@First bit AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 BEGIN TRANSACTION;
 IF @First=1 AND EXISTS(SELECT 1 FROM dbo.Users WITH(TABLOCKX,HOLDLOCK)) THROW 50000,N'La configurazione iniziale è già stata completata.',1;
 IF EXISTS(SELECT 1 FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserName=@UserName) THROW 50000,N'Nome utente già in uso.',1;
 INSERT dbo.Users(ApolloId,UserName,DisplayName,PasswordHash,IsAdmin) VALUES(@ApolloId,@UserName,@DisplayName,N'',@IsAdmin);
 SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
 COMMIT;
END
GO
CREATE PROCEDURE dbo.AccountSave @Id int,@ApolloId uniqueidentifier=NULL,@UserName nvarchar(60),@DisplayName nvarchar(80),@PasswordHash nvarchar(400),@IsAdmin bit,@IsActive bit,@FailedCount int,@LockedUntilUtc datetime2=NULL,@MustChangePassword bit,@LastLoginUtc datetime2=NULL AS
BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;
 IF EXISTS(SELECT 1 FROM dbo.Users WHERE UserName=@UserName AND Id<>@Id) THROW 50000,N'Nome utente già in uso.',1;
 UPDATE dbo.Users SET ApolloId=@ApolloId,UserName=@UserName,DisplayName=@DisplayName,PasswordHash=@PasswordHash,IsAdmin=@IsAdmin,IsActive=@IsActive,FailedCount=@FailedCount,LockedUntilUtc=@LockedUntilUtc,MustChangePassword=@MustChangePassword,LastLoginUtc=@LastLoginUtc WHERE Id=@Id;
 IF @@ROWCOUNT=0 THROW 50000,N'Utente non trovato.',1;
END
