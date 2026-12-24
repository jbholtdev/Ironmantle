using System.Text.Json.Serialization;

namespace Ironmantle.Models;

/// <summary>Colours text in the game window wherever it appears.</summary>
public sealed record HighlightRule
{
    public string Text { get; init; } = string.Empty;

    /// <summary>#RRGGBB, or null to leave the text's own colour.</summary>
    public string? Color { get; init; }

    public string? Background { get; init; }

    public bool WholeLine { get; init; }

    public bool IgnoreCase { get; init; }

    public bool WholeWord { get; init; }

    public string? Sound { get; init; }

    /// <summary>A person's name rather than game text.</summary>
    public bool IsName { get; init; }

    /// <summary>
    /// Matches as a name: a whole word starting with a capital, so Tre never colours a tree. Wrayth's list
    /// of names can hold whole phrases, and those match like any other text.
    /// </summary>
    [JsonIgnore]
    public bool MatchesAsName => IsName && !Text.Trim().Contains(' ');

    /// <summary>
    /// The same text can be listed once for the line and once for the words, so both are part of the identity.
    /// </summary>
    public bool Replaces(HighlightRule other) =>
        Text == other.Text && WholeLine == other.WholeLine && IgnoreCase == other.IgnoreCase;
}
