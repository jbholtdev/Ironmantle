namespace Ironmantle.Scripting;

/// <summary>
/// A thing in the game: an item, a creature or a person. Use Ref to point the game at exactly this one:
/// await Game.Send($"get {item.Ref}").
/// </summary>
public class GameObj : IEquatable<GameObj>
{
    internal GameObj(string id, string noun, string name, string status)
    {
        Id = id;
        Noun = noun;
        Name = name;
        Status = status;
    }

    private static Snapshot Now => ScriptRun.Here.State;

    /// <summary>The game's number for it. A thing can get a new one when it changes hands.</summary>
    public string Id { get; }

    /// <summary>The one word the game knows it by, such as "sword".</summary>
    public string Noun { get; }

    /// <summary>Its name, such as "steel sword".</summary>
    public string Name { get; }

    /// <summary>What the game says about it, such as "dead" or "stunned". Often empty.</summary>
    public string Status { get; }

    /// <summary>How a command points at exactly this one: "#" and its number. For somebody in another room it is their name.</summary>
    public string Ref => Id.Length > 0 ? "#" + Id : Name;

    /// <summary>What kind of thing it is, such as "gem", "skin" or "box". From Lich's data, so empty without Lich on this PC.</summary>
    public IReadOnlyList<string> Types => ItemTypes.Of(Name, Noun);

    /// <summary>Which shops take it, such as "gemshop" or "pawnshop". From Lich's data.</summary>
    public IReadOnlyList<string> Sellable => ItemTypes.Of(Name, Noun, sellable: true);

    /// <summary>It is this kind of thing: GameObj.Loot.Where(item => item.IsType("gem")).</summary>
    public bool IsType(string type) => Types.Contains(type, StringComparer.OrdinalIgnoreCase);

    /// <summary>It is still in this room or in your hands.</summary>
    public bool IsHere => All.Any(Equals);

    /// <summary>The creatures in the room, dead ones too.</summary>
    public static IReadOnlyList<Creature> Npcs => Now.Creatures.Select(creature => new Creature(creature)).ToList();

    /// <summary>The living creatures here that you can fight.</summary>
    public static IReadOnlyList<Creature> Targets => Npcs.Where(creature => creature is { IsHostile: true, IsDead: false }).ToList();

    /// <summary>The creature you are targeting, or null.</summary>
    public static Creature? Target => Npcs.FirstOrDefault(creature => creature.IsCurrentTarget);

    /// <summary>The other people in the room.</summary>
    public static IReadOnlyList<Person> Pcs => Now.People.Select(person => new Person(person)).ToList();

    /// <summary>The things on the ground.</summary>
    public static IReadOnlyList<GameObj> Loot => Now.Loot.Select(Make).ToList();

    /// <summary>What is in your right hand, or null.</summary>
    public static GameObj? RightHand => Now.Right is { } held ? Make(held) : null;

    /// <summary>What is in your left hand, or null.</summary>
    public static GameObj? LeftHand => Now.Left is { } held ? Make(held) : null;

    /// <summary>Everything above in one list: hands, ground, creatures and people.</summary>
    public static IReadOnlyList<GameObj> All => [.. new[] { RightHand, LeftHand }.OfType<GameObj>(), .. Loot, .. Npcs, .. Pcs];

    /// <summary>The first thing here with this in its name, or null: GameObj.Find("sword").</summary>
    public static GameObj? Find(string name) => All.FirstOrDefault(thing => thing.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>What is in this container, as the game last listed it. Look in it first.</summary>
    public IReadOnlyList<GameObj> Contents => Now.Containers.GetValueOrDefault(Id)?.Select(Make).ToList() ?? [];

    /// <summary>The same thing: it has the same number.</summary>
    public bool Equals(GameObj? other) => other is not null && other.Id == Id;

    /// <inheritdoc/>
    public override bool Equals(object? other) => Equals(other as GameObj);

    /// <inheritdoc/>
    public override int GetHashCode() => Id.GetHashCode(StringComparison.Ordinal);

    /// <summary>The same thing.</summary>
    public static bool operator ==(GameObj? one, GameObj? other) => one?.Id == other?.Id;

    /// <summary>Not the same thing.</summary>
    public static bool operator !=(GameObj? one, GameObj? other) => !(one == other);

    /// <summary>Its name. For a command use Ref.</summary>
    public override string ToString() => Name;

    /// <summary>As it is now, or as much as is known of it when it is not here.</summary>
    internal static GameObj Of(WireClicked clicked)
    {
        switch (clicked.Menu)
        {
            case Menu.OfPlayers:
                var person = Now.People.Find(person => person.Id == clicked.Id || person.Name.Equals(clicked.Name, StringComparison.OrdinalIgnoreCase));
                var mate = Now.Group.Find(member => member.Name.Equals(clicked.Name, StringComparison.OrdinalIgnoreCase));
                return new Person(person ?? new WirePerson(clicked.Id, clicked.Name, mate?.Conditions ?? []));
            case Menu.OfCreatures:
                return new Creature(Now.Creatures.Find(creature => creature.Id == clicked.Id) ?? new WireCreature(clicked.Id, clicked.Name, string.Empty, 0, 0, [], false, false));
            default:
                return All.FirstOrDefault(thing => thing.Id == clicked.Id) ?? new GameObj(clicked.Id, clicked.Noun, clicked.Name, string.Empty);
        }
    }

    private static GameObj Make(WireThing thing) => new(thing.Id, thing.Noun, thing.Name, thing.Status);
}

/// <summary>A creature in the room.</summary>
public sealed class Creature : GameObj
{
    private readonly WireCreature _creature;

    internal Creature(WireCreature creature)
        : base(creature.Id, creature.Name.Split(' ')[^1], creature.Name, creature.Status) => _creature = creature;

    /// <summary>Its health, or 0 when the game does not say.</summary>
    public int Health => _creature.Health;

    /// <summary>Its health when it is well, or 0 when the game does not say.</summary>
    public int MaxHealth => _creature.MaxHealth;

    /// <summary>What the game says of its condition, such as "stunned" or "prone".</summary>
    public IReadOnlyList<string> Conditions => _creature.Flags;

    /// <summary>It is dead.</summary>
    public bool IsDead => Is("dead");

    /// <summary>It is stunned.</summary>
    public bool IsStunned => Is("stunned");

    /// <summary>It is lying down.</summary>
    public bool IsProne => Is("prone") || Is("lying down");

    /// <summary>You can fight it. A familiar or a townsman is not hostile.</summary>
    public bool IsHostile => _creature.Target;

    /// <summary>It is the one you are targeting.</summary>
    public bool IsCurrentTarget => _creature.Current;

    private bool Is(string state) => Status.Contains(state, StringComparison.OrdinalIgnoreCase) || _creature.Flags.Contains(state, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Another character in the room.</summary>
public sealed class Person : GameObj
{
    private readonly WirePerson _person;

    internal Person(WirePerson person)
        : base(person.Id, person.Name, person.Name, string.Join(", ", person.Conditions).ToLowerInvariant()) => _person = person;

    /// <summary>They are dead.</summary>
    public bool IsDead => _person.Conditions.Contains("DEAD");

    /// <summary>They are stunned.</summary>
    public bool IsStunned => _person.Conditions.Contains("STUNNED");

    /// <summary>They are caught in a web.</summary>
    public bool IsWebbed => _person.Conditions.Contains("WEBBED");

    /// <summary>They are lying down.</summary>
    public bool IsProne => _person.Conditions.Contains("PRONE");
}
