using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ironmantle.Scripting;

/// <summary>What the game window tells its script host, one line of JSON each.</summary>
internal sealed record ToHost
{
    /// <summary>start, stop, feed, answer, form, complete, describe or check.</summary>
    public string Do { get; init; } = string.Empty;

    /// <summary>The script, or the number of the question.</summary>
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Code { get; init; } = string.Empty;

    public string[] Args { get; init; } = [];

    /// <summary>For complete: where the caret is. For describe: which item. For answer: the number of the question to Lich. For form: its number, with the control in Name and its value in Code; no name says the form was closed.</summary>
    public int At { get; init; }

    /// <summary>For start: what was right-clicked, if it came from a menu.</summary>
    public WireClicked? Clicked { get; init; }

    /// <summary>For complete: the character just typed, or empty when asked for by key.</summary>
    public string Typed { get; init; } = string.Empty;

    /// <summary>For feed: how things stand, if anything changed.</summary>
    public Snapshot? State { get; init; }

    /// <summary>For feed: game text since the last one.</summary>
    public List<string>? Lines { get; init; }

    /// <summary>For feed: the same as the game sent it, tags and all, in pieces of any size.</summary>
    public string? Raw { get; init; }

    /// <summary>For feed: the game showed a prompt.</summary>
    public bool Prompt { get; init; }
}

/// <summary>What a script host tells its game window.</summary>
internal sealed record FromHost
{
    /// <summary>ready, started, send, echo, lich, form, menu, ended, items, about or problems.</summary>
    public string Say { get; init; } = string.Empty;

    public int Id { get; init; }

    public string Text { get; init; } = string.Empty;

    /// <summary>For ended: it did not finish by itself or because it was asked to.</summary>
    public bool Failed { get; init; }

    /// <summary>For ended: the wrapper had to break it off.</summary>
    public bool Forced { get; init; }

    /// <summary>For items: where the word being completed starts. For lich: the number of the question. For form: which of the script's.</summary>
    public int Start { get; init; }

    /// <summary>For form: open, set or close. For menu: add or remove, with the menu in Name and the item in Text.</summary>
    public string Act { get; init; } = string.Empty;

    /// <summary>For opening a form.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>For adding to a menu: the script it starts.</summary>
    public string Script { get; init; } = string.Empty;

    public bool PopUp { get; init; }

    public int Width { get; init; }

    /// <summary>For form: those that are new or changed.</summary>
    public List<WireControl>? Controls { get; init; }

    public List<CodeItem>? Items { get; init; }

    public List<CodeProblem>? Problems { get; init; }

    /// <summary>For problems: what runs, but fails when something turns out to be null.</summary>
    public List<CodeProblem>? Hints { get; init; }
}

/// <summary>One control of a form, whole.</summary>
internal sealed record WireControl
{
    public string Id { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    /// <summary>The group, row, tab or tabs it is in.</summary>
    public string? In { get; init; }

    public string? Text { get; init; }

    /// <summary>In JSON.</summary>
    public string? Value { get; init; }

    public double Max { get; init; } = 100;

    public string? Note { get; init; }

    public string? Color { get; init; }

    public string? Hint { get; init; }

    public int Width { get; init; } = 1;

    public int Across { get; init; } = 1;

    public int Rows { get; init; }

    public List<string>? Choices { get; init; }

    public List<string>? Columns { get; init; }

    public bool Click { get; init; }

    public bool Disabled { get; init; }

    public bool Hidden { get; init; }

    public static string Json<T>(T value) => JsonSerializer.Serialize(value);
}

internal sealed record WireCell(string Text, string? Color = null);

internal sealed record CodeItem(string Text, string Shown, string Kind);

/// <summary>Something wrong in a script. Start and End count characters from the beginning.</summary>
internal sealed record CodeProblem(int Line, int Start, int End, string Message);

internal sealed record WireThing(string Id, string Noun, string Name, string Status = "");

/// <summary>Something that was right-clicked. Menu says what kind of thing: players, creatures or items.</summary>
internal sealed record WireClicked(string Menu, string Id, string Noun, string Name);

internal sealed record WireCreature(string Id, string Name, string Status, int Health, int MaxHealth, List<string> Flags, bool Target, bool Current);

internal sealed record WirePerson(string Id, string Name, List<string> Conditions);

internal sealed record WireGauge(double Percent, string Text);

internal sealed record WireEffect(string Name, string Group, DateTime? Ends);

internal sealed record WireWound(string Area, int Rank, bool Scar);

internal sealed record WireMember(string Name, double Health, double Mana, string RoomId, List<string> Conditions)
{
    /// <summary>Such as "120/150". Empty when the game has not said.</summary>
    public string HealthText { get; init; } = string.Empty;

    public List<WireWound> Wounds { get; init; } = [];
}

/// <summary>Everything scripts can see, as of one moment.</summary>
internal sealed record Snapshot
{
    public string Character { get; init; } = string.Empty;

    public Dictionary<string, WireGauge> Vitals { get; init; } = [];

    public WireGauge Stance { get; init; } = new(0, string.Empty);

    public WireGauge Mind { get; init; } = new(0, string.Empty);

    public WireGauge Encumbrance { get; init; } = new(0, string.Empty);

    public List<string> Conditions { get; init; } = [];

    public WireThing? Right { get; init; }

    public WireThing? Left { get; init; }

    public string Spell { get; init; } = string.Empty;

    public DateTime RoundtimeEnds { get; init; }

    public DateTime CastEnds { get; init; }

    public List<int> KnownSpells { get; init; } = [];

    public List<WireEffect> Effects { get; init; } = [];

    public List<WireWound> Wounds { get; init; } = [];

    public string RoomId { get; init; } = string.Empty;

    public string RoomTitle { get; init; } = string.Empty;

    public string RoomText { get; init; } = string.Empty;

    public List<string> Exits { get; init; } = [];

    public List<WireCreature> Creatures { get; init; } = [];

    public List<WirePerson> People { get; init; } = [];

    public List<WireThing> Loot { get; init; } = [];

    public Dictionary<string, List<WireThing>> Containers { get; init; } = [];

    public List<WireMember> Group { get; init; } = [];

    /// <summary>The names of those in the in-game group, without this character.</summary>
    public List<string> Grouped { get; init; } = [];
}

[JsonSerializable(typeof(ToHost))]
[JsonSerializable(typeof(FromHost))]
[JsonSerializable(typeof(List<List<WireCell>>))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
internal sealed partial class Wire : JsonSerializerContext
{
    public static string Write(ToHost message) => JsonSerializer.Serialize(message, Default.ToHost);

    public static string Write(FromHost message) => JsonSerializer.Serialize(message, Default.FromHost);

    public static ToHost? ReadToHost(string line) => JsonSerializer.Deserialize(line, Default.ToHost);

    public static FromHost? ReadFromHost(string line) => JsonSerializer.Deserialize(line, Default.FromHost);
}
