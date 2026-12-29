using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
namespace Mnemos.Services;

/// <summary>Accesso a SQL Server tramite stored procedure. Ogni procedura controlla che i dati siano dell'utente indicato.</summary>
public sealed class SqlMnemosStore(IConfiguration config) : IMnemosStore
{
    private readonly string connection = config.GetConnectionString("Mnemos") ?? throw new InvalidOperationException("Connection string Mnemos mancante.");

    public async Task<int> CountUsersAsync() => (await QueryAsync("UserCount", r => Get<int>(r, "Total")))[0];
    public async Task<User?> GetUserAsync(string userName) => (await QueryAsync("UserGet", ReadUser, ("UserName", userName))).FirstOrDefault();
    public async Task<User?> GetUserAsync(int id) => (await QueryAsync("UserGet", ReadUser, ("Id", id))).FirstOrDefault();
    public async Task<IReadOnlyList<UserSummary>> ListUsersAsync() => await QueryAsync("UserList", r =>
        new UserSummary(Get<int>(r, "Id"), Get<string>(r, "UserName"), Get<string>(r, "DisplayName"), Get<bool>(r, "IsAdmin"), Get<bool>(r, "IsActive"), Date(r, "LastLoginUtc"), Get<int>(r, "Decks")));
    public Task CreateUserAsync(string userName, string displayName, string passwordHash, bool isAdmin, bool firstOnly = false) =>
        ExecuteAsync("UserCreate", ("UserName", userName), ("DisplayName", displayName), ("PasswordHash", passwordHash), ("IsAdmin", isAdmin), ("FirstOnly", firstOnly));
    public Task SetPasswordAsync(int id, string passwordHash, bool mustChange) => ExecuteAsync("UserSetPassword", ("Id", id), ("PasswordHash", passwordHash), ("MustChange", mustChange));
    public Task UpdateUserAsync(int id, string userName, string displayName, bool isAdmin, bool isActive) =>
        ExecuteAsync("UserUpdate", ("Id", id), ("UserName", userName), ("DisplayName", displayName), ("IsAdmin", isAdmin), ("IsActive", isActive));
    public Task DeleteUserAsync(int actorId, int id) => ExecuteAsync("UserDelete", ("ActorId", actorId), ("Id", id));
    public Task LoginResultAsync(int id, bool success) => ExecuteAsync("UserLoginResult", ("Id", id), ("Success", success), ("NowUtc", DateTime.UtcNow));

    public async Task<IReadOnlyList<Peer>> ListPeersAsync(int userId) => await QueryAsync("UserPeers", r => new Peer(Get<int>(r, "Id"), Get<string>(r, "UserName"), Get<string>(r, "DisplayName")), ("UserId", userId));
    public async Task<int> CountSharesAsync(int userId) => (await QueryAsync("ShareCount", r => Get<int>(r, "Total"), ("UserId", userId)))[0];
    public async Task<IReadOnlyList<Share>> ListSharesAsync(int userId) => await QueryAsync("ShareList", r => new Share(Get<int>(r, "Id"), Get<bool>(r, "Incoming"), Get<string>(r, "Person"), Get<bool>(r, "IsQuiz"),
        Get<string>(r, "ItemName"), Text(r, "Description"), Get<int>(r, "Items"), Text(r, "Message"), (ShareStatus)Get<byte>(r, "Status"), Date(r, "CreatedAtUtc")!.Value), ("UserId", userId));
    public async Task<IReadOnlyList<ImportCard>> PreviewShareAsync(int userId, int id) => await QueryAsync("SharePreview", r => new ImportCard(Get<string>(r, "Front"), Get<string>(r, "Back"), null), ("UserId", userId), ("Id", id));
    public Task CreateShareAsync(int userId, int deckId, int toUserId, string? message) => ExecuteAsync("ShareCreate", ("UserId", userId), ("DeckId", deckId), ("ToUserId", toUserId), ("Message", message));
    public async Task<int> AcceptShareAsync(int userId, int id, int? folderId, string name) => (await QueryAsync("ShareAccept", r => Get<int>(r, "Id"), ("UserId", userId), ("Id", id), ("FolderId", folderId), ("Name", name)))[0];
    public Task DeclineShareAsync(int userId, int id) => ExecuteAsync("ShareDecline", ("UserId", userId), ("Id", id));
    public Task RemoveShareAsync(int userId, int id) => ExecuteAsync("ShareRemove", ("UserId", userId), ("Id", id));
    public async Task<DeckNews?> GetNewsAsync(int userId, int deckId) => (await QueryAsync("DeckNews", r => new DeckNews(Get<string>(r, "Person"), Get<int>(r, "Total")), ("UserId", userId), ("DeckId", deckId))).FirstOrDefault();
    public async Task<int> PullNewsAsync(int userId, int deckId) => (await QueryAsync("DeckPull", r => Get<int>(r, "Added"), ("UserId", userId), ("DeckId", deckId)))[0];

    public async Task<IReadOnlyList<Folder>> ListFoldersAsync(int userId) => await QueryAsync("FolderList", r => new Folder(Get<int>(r, "Id"), r["ParentId"] as int?, Get<string>(r, "Name")), ("UserId", userId));
    public async Task<int> SaveFolderAsync(int userId, int id, int? parentId, string name) =>
        (await QueryAsync("FolderSave", r => Get<int>(r, "Id"), ("UserId", userId), ("Id", id), ("ParentId", parentId), ("Name", name)))[0];
    public Task DeleteFolderAsync(int userId, int id) => ExecuteAsync("FolderDelete", ("UserId", userId), ("Id", id));

    public async Task<IReadOnlyList<Deck>> ListDecksAsync(int userId) => await DecksAsync(userId, null);
    public async Task<Deck?> GetDeckAsync(int userId, int deckId) => (await DecksAsync(userId, deckId)).FirstOrDefault();
    public async Task<int> SaveDeckAsync(int userId, int id, int? folderId, string name, string? description, int newPerDay) =>
        (await QueryAsync("DeckSave", r => Get<int>(r, "Id"), ("UserId", userId), ("Id", id), ("FolderId", folderId), ("Name", name), ("Description", description), ("NewPerDay", newPerDay)))[0];
    public Task DeleteDeckAsync(int userId, int id) => ExecuteAsync("DeckDelete", ("UserId", userId), ("Id", id));
    public Task PauseDeckAsync(int userId, int id, bool paused) =>
        ExecuteAsync("DeckPause", ("UserId", userId), ("Id", id), ("Paused", paused), ("NowUtc", DateTime.UtcNow), ("DayEndUtc", StudyDay.Today.EndUtc));

    public async Task<ImportResult> ImportAsync(int userId, int deckId, int? folderId, string name, string? description, int newPerDay, IReadOnlyList<ImportCard> cards) =>
        (await QueryAsync("DeckImport", r => new ImportResult(Get<int>(r, "DeckId"), Get<int>(r, "Added"), Get<int>(r, "Skipped")),
            ("UserId", userId), ("DeckId", deckId), ("FolderId", folderId), ("Name", name), ("Description", description), ("NewPerDay", newPerDay),
            ("Cards", JsonSerializer.Serialize(cards.Select((c, i) => new { o = i, f = c.Front, b = c.Back, t = c.Tags })))))[0];

    public async Task<CardPage> ListCardsAsync(int userId, int? deckId, string? search, int page, int pageSize = 50)
    {
        var total = 0;
        var items = await QueryAsync("CardList", r =>
        {
            total = Get<int>(r, "Total");
            return new CardRow(Get<int>(r, "Id"), Get<int>(r, "DeckId"), Get<string>(r, "DeckName"), Get<string>(r, "Front"), Get<string>(r, "Back"), Text(r, "Tags"), Date(r, "DueUtc"), Get<bool>(r, "IsSuspended"));
        }, ("UserId", userId), ("DeckId", deckId), ("Search", search), ("Page", page), ("PageSize", pageSize));
        return new(items, total);
    }
    public Task SaveCardAsync(int userId, int id, int deckId, string front, string back, string? tags) =>
        ExecuteAsync("CardSave", ("UserId", userId), ("Id", id), ("DeckId", deckId), ("Front", front), ("Back", back), ("Tags", tags));
    public Task DeleteCardAsync(int userId, int id) => ExecuteAsync("CardDelete", ("UserId", userId), ("Id", id));
    public Task SuspendCardAsync(int userId, int id, bool suspended) => ExecuteAsync("CardSuspend", ("UserId", userId), ("Id", id), ("Suspended", suspended));

    public async Task<IReadOnlyList<Quiz>> ListQuizzesAsync(int userId) => await QueryAsync("QuizList", r => new Quiz(Get<int>(r, "Id"), Get<string>(r, "Name"), Text(r, "Description"), Get<int>(r, "Questions"), r["FolderId"] as int?,
        r["Score"] is decimal score ? QuizResult.PercentOf(score, Get<int>(r, "MaxScore")) : null, Get<bool>(r, "InProgress")), ("UserId", userId));
    public async Task<int> SaveQuizAsync(int userId, int id, int? folderId, string name, string? description) =>
        (await QueryAsync("QuizSave", r => Get<int>(r, "Id"), ("UserId", userId), ("Id", id), ("FolderId", folderId), ("Name", name), ("Description", description)))[0];
    public Task DeleteQuizAsync(int userId, int id) => ExecuteAsync("QuizDelete", ("UserId", userId), ("Id", id));
    public async Task<ImportResult> ImportQuizAsync(int userId, int quizId, int? folderId, string name, string? description, IReadOnlyList<Question> questions) =>
        (await QueryAsync("QuizImport", r => new ImportResult(Get<int>(r, "Id"), Get<int>(r, "Added"), Get<int>(r, "Skipped")),
            ("UserId", userId), ("QuizId", quizId), ("FolderId", folderId), ("Name", name), ("Description", description),
            ("Questions", JsonSerializer.Serialize(questions.Select((q, i) => new { o = i, q = q.Text, a = JsonSerializer.Serialize(q.Options), c = JsonSerializer.Serialize(q.Correct), m = q.IsMultiple, e = q.Explanation, t = q.Tags })))))[0];
    public async Task<IReadOnlyList<Question>> ListQuestionsAsync(int userId, int quizId) => await QueryAsync("QuestionList", r => new Question(Get<int>(r, "Id"), Get<string>(r, "Text"),
        JsonSerializer.Deserialize<string[]>(Get<string>(r, "Options"))!, JsonSerializer.Deserialize<int[]>(Get<string>(r, "Correct"))!, Get<bool>(r, "IsMultiple"), Text(r, "Explanation"), Text(r, "Tags"), Get<bool>(r, "LastWrong")),
        ("UserId", userId), ("QuizId", quizId));
    public Task SaveQuestionAsync(int userId, int quizId, Question question) => question.Problem() is { } problem
        ? throw new UserException($"Controlla la domanda: {problem}.")
        : ExecuteAsync("QuestionSave", ("UserId", userId), ("QuizId", quizId), ("Id", question.Id), ("Text", question.Text), ("Options", JsonSerializer.Serialize(question.Options)),
            ("Correct", JsonSerializer.Serialize(question.Correct)), ("IsMultiple", question.IsMultiple), ("Explanation", question.Explanation), ("Tags", question.Tags));
    public Task DeleteQuestionAsync(int userId, int id) => ExecuteAsync("QuestionDelete", ("UserId", userId), ("Id", id));
    public async Task<(int Id, string State)?> GetOpenAttemptAsync(int userId, int quizId)
    {
        var rows = await QueryAsync("AttemptOpen", r => (Get<int>(r, "Id"), Get<string>(r, "State")), ("UserId", userId), ("QuizId", quizId));
        return rows.Count == 0 ? null : rows[0];
    }
    public async Task<int> StartAttemptAsync(int userId, int quizId, QuizRun run) =>
        (await QueryAsync("AttemptStart", r => Get<int>(r, "Id"), ("UserId", userId), ("QuizId", quizId), ("IsExam", run.IsExam), ("StartedAtUtc", run.StartedAtUtc), ("State", run.Serialize())))[0];
    public Task SaveAttemptAsync(int userId, int id, QuizRun run) => ExecuteAsync("AttemptSave", ("UserId", userId), ("Id", id), ("State", run.Serialize()));
    public Task FinishAttemptAsync(int userId, int id, QuizResult result) => ExecuteAsync("AttemptFinish", ("UserId", userId), ("Id", id), ("FinishedAtUtc", DateTime.UtcNow), ("Score", result.Score), ("MaxScore", result.MaxScore),
        ("Correct", result.Correct), ("Wrong", result.Wrong), ("Answers", JsonSerializer.Serialize(result.Answers.Select(a => new { q = a.Question.Id, c = a.IsCorrect == true }))));
    public Task DiscardAttemptAsync(int userId, int quizId) => ExecuteAsync("AttemptDiscard", ("UserId", userId), ("QuizId", quizId));
    public async Task<IReadOnlyList<Attempt>> ListAttemptsAsync(int userId, int quizId) => await QueryAsync("AttemptList", r => new Attempt(Get<int>(r, "Id"), Get<bool>(r, "IsExam"), Date(r, "StartedAtUtc")!.Value, Date(r, "FinishedAtUtc")!.Value,
        Get<decimal>(r, "Score"), Get<int>(r, "MaxScore"), Get<int>(r, "Correct"), Get<int>(r, "Wrong")), ("UserId", userId), ("QuizId", quizId));
    public Task CreateQuizShareAsync(int userId, int quizId, int toUserId, string? message) => ExecuteAsync("QuizShareCreate", ("UserId", userId), ("QuizId", quizId), ("ToUserId", toUserId), ("Message", message));
    public async Task<int> AcceptQuizShareAsync(int userId, int id, int? folderId, string name) => (await QueryAsync("QuizShareAccept", r => Get<int>(r, "Id"), ("UserId", userId), ("Id", id), ("FolderId", folderId), ("Name", name)))[0];

    public async Task<StudyCard?> NextCardAsync(int userId, int deckId, int newLeft) => (await QueryAsync("StudyNext", r =>
    {
        var due = Date(r, "DueUtc");
        var memory = due is null ? null : new Memory((CardState)Get<byte>(r, "State"), r["Step"] as int?, Get<double>(r, "Stability"), Get<double>(r, "Difficulty"), due.Value, Date(r, "LastReviewUtc")!.Value);
        return new StudyCard(Get<int>(r, "Id"), Get<string>(r, "Front"), Get<string>(r, "Back"), Text(r, "Tags"), memory, Get<int>(r, "Reps"), Get<int>(r, "Lapses"));
    }, ("UserId", userId), ("DeckId", deckId), ("NewLeft", newLeft), ("NowUtc", DateTime.UtcNow), ("DayEndUtc", StudyDay.Today.EndUtc))).FirstOrDefault();

    public Task SaveReviewAsync(int userId, StudyCard card, Rating rating, Memory memory, int elapsedMs) =>
        ExecuteAsync("ReviewSave", ("UserId", userId), ("CardId", card.Id), ("ExpectedReps", card.Reps), ("Rating", (byte)rating),
            ("State", (byte)memory.State), ("Step", memory.Step), ("Stability", memory.Stability), ("Difficulty", memory.Difficulty), ("DueUtc", memory.DueUtc),
            ("Lapses", card.Lapses + (card.Memory?.State == CardState.Review && rating == Rating.Again ? 1 : 0)), ("NowUtc", memory.LastReviewUtc), ("ElapsedMs", elapsedMs));

    private Task<List<Deck>> DecksAsync(int userId, int? deckId)
    {
        var day = StudyDay.Today;
        return QueryAsync("DeckList", r => new Deck(Get<int>(r, "Id"), Get<string>(r, "Name"), Text(r, "Description"), Get<int>(r, "NewPerDay"), Get<int>(r, "Total"), Get<int>(r, "Due"), Get<int>(r, "New"), r["FolderId"] as int?, Get<bool>(r, "IsPaused")),
            ("UserId", userId), ("DeckId", deckId), ("DayStartUtc", day.StartUtc), ("DayEndUtc", day.EndUtc));
    }

    private static User ReadUser(SqlDataReader r) => new(Get<int>(r, "Id"), Get<string>(r, "UserName"), Get<string>(r, "DisplayName"), Get<string>(r, "PasswordHash"),
        Get<bool>(r, "IsAdmin"), Get<bool>(r, "IsActive"), Date(r, "LockedUntilUtc"), Get<Guid>(r, "SecurityStamp"), Get<bool>(r, "MustChangePassword"));
    private static T Get<T>(SqlDataReader r, string name) => (T)r[name];
    private static string? Text(SqlDataReader r, string name) => r[name] as string;
    private static DateTime? Date(SqlDataReader r, string name) => r[name] is DateTime value ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : null;

    private async Task<List<T>> QueryAsync<T>(string procedure, Func<SqlDataReader, T> read, params (string Name, object? Value)[] args)
    {
        try
        {
            await using var c = new SqlConnection(connection);
            await c.OpenAsync();
            await using var command = Command(c, procedure, args);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<T>();
            while (await reader.ReadAsync()) rows.Add(read(reader));
            return rows;
        }
        catch (SqlException ex) when (ex.Number == 50000) { throw new UserException(ex.Message); }
    }

    private Task ExecuteAsync(string procedure, params (string Name, object? Value)[] args) => QueryAsync(procedure, _ => 0, args);

    private static SqlCommand Command(SqlConnection c, string procedure, (string Name, object? Value)[] args)
    {
        var command = new SqlCommand("dbo." + procedure, c) { CommandType = CommandType.StoredProcedure };
        foreach (var (name, value) in args)
        {
            // datetime2 esplicito: il tipo dedotto, datetime, arrotonda ai 3 ms.
            if (value is DateTime date) command.Parameters.Add("@" + name, SqlDbType.DateTime2).Value = date;
            else command.Parameters.AddWithValue("@" + name, value ?? DBNull.Value);
        }
        return command;
    }
}
