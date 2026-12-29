namespace Mnemos.Services;

public interface IMnemosStore
{
    Task<int> CountUsersAsync();
    Task<User?> GetUserAsync(string userName);
    Task<User?> GetUserAsync(int id);
    Task<IReadOnlyList<UserSummary>> ListUsersAsync();
    Task CreateUserAsync(string userName, string displayName, string passwordHash, bool isAdmin, bool firstOnly = false);
    Task SetPasswordAsync(int id, string passwordHash, bool mustChange);
    Task UpdateUserAsync(int id, string userName, string displayName, bool isAdmin, bool isActive);
    Task DeleteUserAsync(int actorId, int id);
    Task LoginResultAsync(int id, bool success);

    Task<IReadOnlyList<Peer>> ListPeersAsync(int userId);
    Task<int> CountSharesAsync(int userId);
    Task<IReadOnlyList<Share>> ListSharesAsync(int userId);
    Task<IReadOnlyList<ImportCard>> PreviewShareAsync(int userId, int id);
    Task CreateShareAsync(int userId, int deckId, int toUserId, string? message);
    Task<int> AcceptShareAsync(int userId, int id, int? folderId, string name);
    Task DeclineShareAsync(int userId, int id);
    Task RemoveShareAsync(int userId, int id);
    Task<DeckNews?> GetNewsAsync(int userId, int deckId);
    Task<int> PullNewsAsync(int userId, int deckId);

    Task<IReadOnlyList<Folder>> ListFoldersAsync(int userId);
    Task<int> SaveFolderAsync(int userId, int id, int? parentId, string name);
    Task DeleteFolderAsync(int userId, int id);

    Task<IReadOnlyList<Deck>> ListDecksAsync(int userId);
    Task<Deck?> GetDeckAsync(int userId, int deckId);
    Task<int> SaveDeckAsync(int userId, int id, int? folderId, string name, string? description, int newPerDay);
    Task DeleteDeckAsync(int userId, int id);
    /// <summary>Mette in pausa o riprende. Alla ripresa i ripassi accumulati tornano pochi al giorno.</summary>
    Task PauseDeckAsync(int userId, int id, bool paused);
    /// <summary>Aggiunge le carte a un mazzo, o a uno nuovo nella cartella indicata se deckId è 0, saltando i fronti già presenti. Tutto o niente.</summary>
    Task<ImportResult> ImportAsync(int userId, int deckId, int? folderId, string name, string? description, int newPerDay, IReadOnlyList<ImportCard> cards);

    Task<CardPage> ListCardsAsync(int userId, int? deckId, string? search, int page, int pageSize = 50);
    Task SaveCardAsync(int userId, int id, int deckId, string front, string back, string? tags);
    Task DeleteCardAsync(int userId, int id);
    Task SuspendCardAsync(int userId, int id, bool suspended);

    Task<IReadOnlyList<Quiz>> ListQuizzesAsync(int userId);
    Task<int> SaveQuizAsync(int userId, int id, int? folderId, string name, string? description);
    Task DeleteQuizAsync(int userId, int id);
    /// <summary>Aggiunge le domande a un quiz, o a uno nuovo se quizId è 0, saltando quelle già presenti. Tutto o niente.</summary>
    Task<ImportResult> ImportQuizAsync(int userId, int quizId, int? folderId, string name, string? description, IReadOnlyList<Question> questions);
    Task<IReadOnlyList<Question>> ListQuestionsAsync(int userId, int quizId);
    Task SaveQuestionAsync(int userId, int quizId, Question question);
    Task DeleteQuestionAsync(int userId, int id);
    Task<(int Id, string State)?> GetOpenAttemptAsync(int userId, int quizId);
    Task<int> StartAttemptAsync(int userId, int quizId, QuizRun run);
    Task SaveAttemptAsync(int userId, int id, QuizRun run);
    Task FinishAttemptAsync(int userId, int id, QuizResult result);
    Task DiscardAttemptAsync(int userId, int quizId);
    Task<IReadOnlyList<Attempt>> ListAttemptsAsync(int userId, int quizId);
    Task CreateQuizShareAsync(int userId, int quizId, int toUserId, string? message);
    Task<int> AcceptQuizShareAsync(int userId, int id, int? folderId, string name);

    Task<StudyCard?> NextCardAsync(int userId, int deckId, int newLeft);
    Task SaveReviewAsync(int userId, StudyCard card, Rating rating, Memory memory, int elapsedMs);
}
