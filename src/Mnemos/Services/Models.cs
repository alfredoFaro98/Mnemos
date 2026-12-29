namespace Mnemos.Services;

public enum Rating { Again = 1, Hard = 2, Good = 3, Easy = 4 }
public enum CardState { New = 0, Learning = 1, Review = 2, Relearning = 3 }

/// <summary>Memoria di una carta per un utente. Le date sono sempre in UTC.</summary>
public sealed record Memory(CardState State, int? Step, double Stability, double Difficulty, DateTime DueUtc, DateTime LastReviewUtc);

public sealed record User(int Id, string UserName, string DisplayName, string PasswordHash, bool IsAdmin, bool IsActive, DateTime? LockedUntilUtc, Guid SecurityStamp, bool MustChangePassword);
public sealed record UserSummary(int Id, string UserName, string DisplayName, bool IsAdmin, bool IsActive, DateTime? LastLoginUtc, int Decks);
public sealed record Peer(int Id, string UserName, string DisplayName);
public enum ShareStatus { Pending = 0, Accepted = 1, Declined = 2 }
/// <summary>Una richiesta di condivisione: Person è chi l'ha mandata se è in arrivo, altrimenti chi la riceve.</summary>
public sealed record Share(int Id, bool Incoming, string Person, bool IsQuiz, string ItemName, string? Description, int Items, string? Message, ShareStatus Status, DateTime CreatedAtUtc);
/// <summary>Carte aggiunte da chi ha condiviso il mazzo e non ancora prese.</summary>
public sealed record DeckNews(string Person, int Total);
public sealed record Deck(int Id, string Name, string? Description, int NewPerDay, int Total, int Due, int New, int? FolderId, bool IsPaused)
{
    public int ToStudy => Due + New;
}
public sealed record Folder(int Id, int? ParentId, string Name);
public sealed record CardRow(int Id, int DeckId, string DeckName, string Front, string Back, string? Tags, DateTime? DueUtc, bool IsSuspended);
public sealed record CardPage(IReadOnlyList<CardRow> Items, int Total);
public sealed record StudyCard(int Id, string Front, string Back, string? Tags, Memory? Memory, int Reps, int Lapses);

/// <summary>Il giorno di studio segue la mezzanotte locale del server.</summary>
public readonly record struct StudyDay(DateTime StartUtc, DateTime EndUtc)
{
    public static StudyDay Today => new(DateTime.Today.ToUniversalTime(), DateTime.Today.AddDays(1).ToUniversalTime());
}

/// <summary>Errore con un messaggio che si può mostrare all'utente.</summary>
public sealed class UserException(string message) : Exception(message);
