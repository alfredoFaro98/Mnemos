namespace Mnemos.Services;

public interface IMnemosStore
{
    Task<int> CountUsersAsync();
    Task<User?> GetUserAsync(string userName);
    Task<User?> GetUserAsync(int id);
    Task<IReadOnlyList<UserSummary>> ListUsersAsync();
    Task CreateUserAsync(string userName, string displayName, string passwordHash, bool isAdmin, bool firstOnly = false);
    Task SetPasswordAsync(int id, string passwordHash);
    Task SetActiveAsync(int id, bool active);
    Task LoginResultAsync(int id, bool success);

    Task<IReadOnlyList<Deck>> ListDecksAsync(int userId);
    Task<Deck?> GetDeckAsync(int userId, int deckId);
    Task<int> SaveDeckAsync(int userId, int id, string name, string? description, int newPerDay);
    Task DeleteDeckAsync(int userId, int id);

    Task<CardPage> ListCardsAsync(int userId, int? deckId, string? search, int page, int pageSize = 50);
    Task SaveCardAsync(int userId, int id, int deckId, string front, string back, string? tags);
    Task DeleteCardAsync(int userId, int id);

    Task<StudyCard?> NextCardAsync(int userId, int deckId, int newLeft);
    Task SaveReviewAsync(int userId, StudyCard card, Rating rating, Memory memory, int elapsedMs);
}
