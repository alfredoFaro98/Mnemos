using Microsoft.AspNetCore.Components.Web;
namespace Mnemos.Services;

/// <summary>Cartelle, mazzi e quiz di un utente, visti come un albero. Il livello principale ha id null.</summary>
public sealed class Library(IReadOnlyList<Folder> folders, IReadOnlyList<Deck> decks, IReadOnlyList<Quiz> quizzes)
{
    private readonly ILookup<int?, Folder> children = folders.ToLookup(f => f.ParentId);
    private readonly ILookup<int?, Deck> contents = decks.ToLookup(d => d.FolderId);
    private readonly ILookup<int?, Quiz> tests = quizzes.ToLookup(q => q.FolderId);
    private readonly Dictionary<int, Folder> byId = folders.ToDictionary(f => f.Id);

    public static async Task<Library> LoadAsync(IMnemosStore store, int userId) => new(await store.ListFoldersAsync(userId), await store.ListDecksAsync(userId), await store.ListQuizzesAsync(userId));
    public static string Url(int? folderId) => folderId is null ? "/" : $"cartelle/{folderId}";

    public bool IsEmpty => folders.Count + decks.Count + quizzes.Count == 0;
    public IReadOnlyList<Deck> AllDecks => decks;
    public IReadOnlyList<Quiz> AllQuizzes => quizzes;
    public Folder? Find(int? id) => id is { } key ? byId.GetValueOrDefault(key) : null;
    public IEnumerable<Folder> FoldersIn(int? id) => children[id];
    public IEnumerable<Deck> DecksIn(int? id) => contents[id];
    public IEnumerable<Deck> DecksUnder(int? id) => contents[id].Concat(children[id].SelectMany(f => DecksUnder(f.Id)));
    public IEnumerable<Quiz> QuizzesIn(int? id) => tests[id];
    public int QuizzesUnder(int? id) => tests[id].Count() + children[id].Sum(f => QuizzesUnder(f.Id));
    public bool HasContents(int? id) => children[id].Any() || contents[id].Any() || tests[id].Any();
    public int ToStudy(int? id) => DecksUnder(id).Sum(d => d.ToStudy);

    /// <summary>Dalla cartella principale a quella indicata, compresa.</summary>
    public IReadOnlyList<Folder> Path(int? id)
    {
        var path = new List<Folder>();
        for (var folder = Find(id); folder is not null; folder = Find(folder.ParentId)) path.Insert(0, folder);
        return path;
    }
    public string PathName(int? id) => string.Join(" / ", Path(id).Select(f => f.Name));
    public string FullName(Deck deck) => FullName(deck.FolderId, deck.Name);
    public string FullName(Quiz quiz) => FullName(quiz.FolderId, quiz.Name);
    private string FullName(int? folderId, string name) => folderId is null ? name : $"{PathName(folderId)} / {name}";

    /// <summary>Le cartelle da proporre in un elenco. Per spostarne una si escludono lei e le sue sottocartelle.</summary>
    public IEnumerable<(int Id, string Name)> Choices(int? moving = null) => folders.Where(f => moving is null || Path(f.Id).All(p => p.Id != moving))
        .Select(f => (f.Id, Name: PathName(f.Id))).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase);
}

/// <summary>Elemento su cui aprire il menu contestuale. Con Rename si va dritti alla rinomina.</summary>
public sealed record LibraryMenu(Folder? Folder, Deck? Deck, Quiz? Quiz, double X, double Y, bool Rename = false);

/// <summary>Collega le parti della pagina: avvisa quando cambiano cartelle, mazzi o carte e chiede il menu contestuale.</summary>
public sealed class LibraryChanges
{
    public event Action? Changed;
    public event Action<LibraryMenu>? MenuRequested;
    public void Notify() => Changed?.Invoke();
    /// <param name="item">Una Folder, un Deck o un Quiz.</param>
    public void OpenMenu(object item, MouseEventArgs e) => MenuRequested?.Invoke(new(item as Folder, item as Deck, item as Quiz, e.ClientX, e.ClientY));
    public void Key(object item, KeyboardEventArgs e) { if (e.Key == "F2") MenuRequested?.Invoke(new(item as Folder, item as Deck, item as Quiz, 0, 0, Rename: true)); }
}
