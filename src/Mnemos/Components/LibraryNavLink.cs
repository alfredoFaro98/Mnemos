using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace Mnemos.Components;

/// <summary>La voce resta attiva anche nei dettagli e durante lo studio.</summary>
public sealed class LibraryNavLink : NavLink
{
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Parameter] public string Area { get; set; } = "";

    protected override bool ShouldMatch(string currentUriAbsolute)
    {
        var section = Navigation.ToBaseRelativePath(currentUriAbsolute).Split('?', '#')[0].Trim('/').Split('/')[0];
        return Area switch
        {
            "library" => section is "" or "cartelle" or "importa",
            "decks" => section is "mazzi" or "studia" or "carte",
            "quizzes" => section == "quiz",
            _ => base.ShouldMatch(currentUriAbsolute)
        };
    }
}
