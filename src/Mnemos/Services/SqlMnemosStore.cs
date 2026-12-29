using System.Data;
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
        new UserSummary(Get<int>(r, "Id"), Get<string>(r, "UserName"), Get<string>(r, "DisplayName"), Get<bool>(r, "IsAdmin"), Get<bool>(r, "IsActive")));
    public Task CreateUserAsync(string userName, string displayName, string passwordHash, bool isAdmin, bool firstOnly = false) =>
        ExecuteAsync("UserCreate", ("UserName", userName), ("DisplayName", displayName), ("PasswordHash", passwordHash), ("IsAdmin", isAdmin), ("FirstOnly", firstOnly));
    public Task SetPasswordAsync(int id, string passwordHash) => ExecuteAsync("UserSetPassword", ("Id", id), ("PasswordHash", passwordHash));
    public Task SetActiveAsync(int id, bool active) => ExecuteAsync("UserSetActive", ("Id", id), ("IsActive", active));
    public Task LoginResultAsync(int id, bool success) => ExecuteAsync("UserLoginResult", ("Id", id), ("Success", success), ("NowUtc", DateTime.UtcNow));

    public async Task<IReadOnlyList<Deck>> ListDecksAsync(int userId) => await DecksAsync(userId, null);
    public async Task<Deck?> GetDeckAsync(int userId, int deckId) => (await DecksAsync(userId, deckId)).FirstOrDefault();
    public async Task<int> SaveDeckAsync(int userId, int id, string name, string? description, int newPerDay) =>
        (await QueryAsync("DeckSave", r => Get<int>(r, "Id"), ("UserId", userId), ("Id", id), ("Name", name), ("Description", description), ("NewPerDay", newPerDay)))[0];
    public Task DeleteDeckAsync(int userId, int id) => ExecuteAsync("DeckDelete", ("UserId", userId), ("Id", id));

    public async Task<CardPage> ListCardsAsync(int userId, int? deckId, string? search, int page, int pageSize = 50)
    {
        var total = 0;
        var items = await QueryAsync("CardList", r =>
        {
            total = Get<int>(r, "Total");
            return new CardRow(Get<int>(r, "Id"), Get<int>(r, "DeckId"), Get<string>(r, "DeckName"), Get<string>(r, "Front"), Get<string>(r, "Back"), Text(r, "Tags"), Date(r, "DueUtc"));
        }, ("UserId", userId), ("DeckId", deckId), ("Search", search), ("Page", page), ("PageSize", pageSize));
        return new(items, total);
    }
    public Task SaveCardAsync(int userId, int id, int deckId, string front, string back, string? tags) =>
        ExecuteAsync("CardSave", ("UserId", userId), ("Id", id), ("DeckId", deckId), ("Front", front), ("Back", back), ("Tags", tags));
    public Task DeleteCardAsync(int userId, int id) => ExecuteAsync("CardDelete", ("UserId", userId), ("Id", id));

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
        return QueryAsync("DeckList", r => new Deck(Get<int>(r, "Id"), Get<string>(r, "Name"), Text(r, "Description"), Get<int>(r, "NewPerDay"), Get<int>(r, "Total"), Get<int>(r, "Due"), Get<int>(r, "New")),
            ("UserId", userId), ("DeckId", deckId), ("DayStartUtc", day.StartUtc), ("DayEndUtc", day.EndUtc));
    }

    private static User ReadUser(SqlDataReader r) => new(Get<int>(r, "Id"), Get<string>(r, "UserName"), Get<string>(r, "DisplayName"), Get<string>(r, "PasswordHash"),
        Get<bool>(r, "IsAdmin"), Get<bool>(r, "IsActive"), Date(r, "LockedUntilUtc"), Get<Guid>(r, "SecurityStamp"));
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
