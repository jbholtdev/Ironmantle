using System.Text.RegularExpressions;

namespace Ironmantle.Scripting;

/// <summary>What a script can call without naming a class first.</summary>
public static class Toolkit
{
    /// <summary>Shows a line in your own window. The game does not see it.</summary>
    public static void Echo(object? text) => ScriptRun.Here.Echo(text?.ToString() ?? string.Empty);

    /// <summary>Waits this many seconds. Write await in front of it.</summary>
    public static Task Pause(double seconds) => Task.Delay(TimeSpan.FromSeconds(Math.Max(0, seconds)), ScriptRun.Here.Token);

    /// <summary>
    /// Does something alongside the rest of the script, such as watching for one line while you wait for another:
    /// Start(async () => { ... }). The script ends when all of it has.
    /// </summary>
    public static Task Start(Func<Task> job) => ScriptRun.Here.StartJob(job);

    /// <summary>
    /// What was right-clicked, when the script was started from a menu: a Person, a Creature or an item. Null when it was
    /// started any other way. For what a script can add to the menus, see Menus.
    /// </summary>
    public static GameObj? Clicked => ScriptRun.Here.Clicked is { } clicked ? GameObj.Of(clicked) : null;

    /// <summary>Ends the script.</summary>
    public static void Exit() => ScriptRun.Here.Exit();
}

/// <summary>Talks to the game.</summary>
public static class Game
{
    /// <summary>Sends a command, as if you typed it. Lich commands such as ";go2 bank" and .scripts work too.</summary>
    public static Task Send(string command) => ScriptRun.Here.SendAsync(command);

    /// <summary>
    /// Waits for a line of the game with this text in it, and gives you the line. It also looks at lines that came
    /// since your last Send or WaitFor, so a quick answer is not missed.
    /// </summary>
    public static async Task<string> WaitFor(string text) => (await ScriptRun.Here.WaitAsync(Has(text), null))!;

    /// <summary>The same, but gives up after some seconds. Then the answer is null.</summary>
    public static Task<string?> WaitFor(string text, double seconds) => ScriptRun.Here.WaitAsync(Has(text), seconds);

    /// <summary>Waits for a line that fits the pattern, and gives you the match.</summary>
    public static async Task<Match> WaitFor(Regex pattern) => (await ScriptRun.Here.WaitAsync(Fits(pattern), null))!;

    /// <summary>The same, but gives up after some seconds. Then the answer is null.</summary>
    public static Task<Match?> WaitFor(Regex pattern, double seconds) => ScriptRun.Here.WaitAsync(Fits(pattern), seconds);

    /// <summary>Waits for the next line of the game, whatever it is.</summary>
    public static async Task<string> NextLine() => (await ScriptRun.Here.WaitAsync(line => line, null))!;

    /// <summary>
    /// Waits for the next line as the game sent it, with its tags: &lt;pushBold/&gt;, ids and all. For what the plain text
    /// leaves out. After a Send you get only what comes later.
    /// </summary>
    public static async Task<string> NextXml() => (await ScriptRun.Here.WaitAsync(line => line, null, raw: true))!;

    /// <summary>Every line from now on: await foreach (var line in Game.Lines()) { ... }.</summary>
    public static async IAsyncEnumerable<string> Lines()
    {
        while (true)
        {
            yield return await NextLine();
        }
    }

    /// <summary>Every line from now on as the game sent it, with its tags.</summary>
    public static async IAsyncEnumerable<string> Xml()
    {
        while (true)
        {
            yield return await NextXml();
        }
    }

    /// <summary>Sends a command and waits for a line with this text in it. Null if none comes in time, 5 seconds unless you say.</summary>
    public static async Task<string?> Ask(string command, string text, double seconds = 5)
    {
        await Send(command);
        return await WaitFor(text, seconds);
    }

    /// <summary>Sends a command and waits for a line that fits the pattern. Null if none comes in time, 5 seconds unless you say.</summary>
    public static async Task<Match?> Ask(string command, Regex pattern, double seconds = 5)
    {
        await Send(command);
        return await WaitFor(pattern, seconds);
    }

    private static Func<string, string?> Has(string text) => line => line.Contains(text, StringComparison.OrdinalIgnoreCase) ? line : null;

    private static Func<string, Match?> Fits(Regex pattern) => line => pattern.Match(line) is { Success: true } match ? match : null;
}

/// <summary>Your character.</summary>
public static class Me
{
    private static Snapshot Now => ScriptRun.Here.State;

    /// <summary>Your character's name.</summary>
    public static string Name => Now.Character;

    /// <summary>Health you have now.</summary>
    public static int Health => Amount("health").Now;

    /// <summary>Health when you are well.</summary>
    public static int MaxHealth => Amount("health").Most;

    /// <summary>Health, from 0 to 100.</summary>
    public static double HealthPercent => Percent("health");

    /// <summary>Mana you have now.</summary>
    public static int Mana => Amount("mana").Now;

    /// <summary>The most mana you can have.</summary>
    public static int MaxMana => Amount("mana").Most;

    /// <summary>Mana, from 0 to 100.</summary>
    public static double ManaPercent => Percent("mana");

    /// <summary>Stamina you have now.</summary>
    public static int Stamina => Amount("stamina").Now;

    /// <summary>The most stamina you can have.</summary>
    public static int MaxStamina => Amount("stamina").Most;

    /// <summary>Spirit you have now.</summary>
    public static int Spirit => Amount("spirit").Now;

    /// <summary>The most spirit you can have.</summary>
    public static int MaxSpirit => Amount("spirit").Most;

    /// <summary>Your stance as the game words it, such as "defensive (100%)".</summary>
    public static string Stance => Now.Stance.Text;

    /// <summary>How full your mind is, from 0 to 100.</summary>
    public static double MindPercent => Now.Mind.Percent;

    /// <summary>Your load as the game words it, such as "None" or "Light".</summary>
    public static string Encumbrance => Now.Encumbrance.Text;

    /// <summary>What is in your right hand, or null.</summary>
    public static GameObj? RightHand => GameObj.RightHand;

    /// <summary>What is in your left hand, or null.</summary>
    public static GameObj? LeftHand => GameObj.LeftHand;

    /// <summary>The spell you have ready, or empty.</summary>
    public static string PreparedSpell => Now.Spell;

    /// <summary>Seconds of roundtime left.</summary>
    public static double Roundtime => ScriptRun.Left(Now.RoundtimeEnds);

    /// <summary>Seconds of cast roundtime left.</summary>
    public static double CastRoundtime => ScriptRun.Left(Now.CastEnds);

    /// <summary>Waits until you are out of roundtime. After a Send it first waits for the game's answer.</summary>
    public static Task WaitForRoundtime() => ScriptRun.Here.WaitForRoundtimeAsync(state => state.RoundtimeEnds);

    /// <summary>Waits until you are out of both roundtime and cast roundtime.</summary>
    public static Task WaitForCastRoundtime() => ScriptRun.Here.WaitForRoundtimeAsync(state => state.CastEnds > state.RoundtimeEnds ? state.CastEnds : state.RoundtimeEnds);

    /// <summary>You are standing.</summary>
    public static bool IsStanding => !IsKneeling && !IsSitting && !IsProne;

    /// <summary>You are kneeling.</summary>
    public static bool IsKneeling => Is("KNEELING");

    /// <summary>You are sitting.</summary>
    public static bool IsSitting => Is("SITTING");

    /// <summary>You are lying down.</summary>
    public static bool IsProne => Is("PRONE");

    /// <summary>You are stunned.</summary>
    public static bool IsStunned => Is("STUNNED");

    /// <summary>You are caught in a web.</summary>
    public static bool IsWebbed => Is("WEBBED");

    /// <summary>You are dead.</summary>
    public static bool IsDead => Is("DEAD");

    /// <summary>You are bleeding.</summary>
    public static bool IsBleeding => Is("BLEEDING");

    /// <summary>You are poisoned.</summary>
    public static bool IsPoisoned => Is("POISONED");

    /// <summary>You are diseased.</summary>
    public static bool IsDiseased => Is("DISEASED");

    /// <summary>You are hidden.</summary>
    public static bool IsHidden => Is("HIDDEN");

    /// <summary>You are invisible.</summary>
    public static bool IsInvisible => Is("INVISIBLE");

    /// <summary>You are in a group.</summary>
    public static bool IsGrouped => Is("JOINED");

    /// <summary>You know this spell, by number. The game lists your spells at login.</summary>
    public static bool Knows(int spell) => Now.KnownSpells.Contains(spell);

    /// <summary>Spells, buffs, debuffs and cooldowns on you.</summary>
    public static IReadOnlyList<Effect> Effects => Now.Effects.Select(effect => new Effect(effect)).ToList();

    /// <summary>There is an effect with this name on you, such as "Spirit Shield". Cooldowns do not count.</summary>
    public static bool Has(string effect) => Effects.Any(on => !on.IsCooldown && on.Name.Equals(effect, StringComparison.OrdinalIgnoreCase) && on.Seconds > 0);

    /// <summary>Your wounds and scars.</summary>
    public static IReadOnlyList<Wound> Wounds => Now.Wounds.Select(wound => new Wound(wound.Area, wound.Rank, wound.Scar)).ToList();

    private static bool Is(string state) => Now.Conditions.Contains(state);

    private static double Percent(string vital) => Now.Vitals.GetValueOrDefault(vital)?.Percent ?? 0;

    private static (int Now, int Most) Amount(string vital) => Amounts(Now.Vitals.GetValueOrDefault(vital)?.Text ?? string.Empty);

    /// <summary>"120/150" as two numbers, or 0 and 0.</summary>
    internal static (int Now, int Most) Amounts(string text)
    {
        var parts = text.Split('/');
        return parts.Length == 2 && int.TryParse(parts[0], out var now) && int.TryParse(parts[1], out var most) ? (now, most) : (0, 0);
    }
}

/// <summary>Something on you: a spell, buff, debuff or cooldown.</summary>
public sealed class Effect
{
    private readonly WireEffect _effect;

    internal Effect(WireEffect effect) => _effect = effect;

    /// <summary>Its name.</summary>
    public string Name => _effect.Name;

    /// <summary>Seconds left. Infinity if it does not run out.</summary>
    public double Seconds => _effect.Ends is { } end ? ScriptRun.Left(end) : double.PositiveInfinity;

    /// <summary>It is harmful.</summary>
    public bool IsDebuff => _effect.Group == "Debuffs";

    /// <summary>It is an ability you have to wait for.</summary>
    public bool IsCooldown => _effect.Group == "Cooldowns";

    /// <summary>Its name.</summary>
    public override string ToString() => Name;
}

/// <summary>A wound or scar. Rank is 1 to 3.</summary>
/// <param name="Area">Where, such as "rightArm" or "nsys".</param>
/// <param name="Rank">How bad, from 1 to 3.</param>
/// <param name="IsScar">An old one.</param>
public sealed record Wound(string Area, int Rank, bool IsScar);

/// <summary>The room you are in.</summary>
public static class Room
{
    private static Snapshot Now => ScriptRun.Here.State;

    /// <summary>The game's own number for the room. Lich's number is a different one.</summary>
    public static string Id => Now.RoomId;

    /// <summary>The room's name.</summary>
    public static string Title => Now.RoomTitle;

    /// <summary>What the room looks like.</summary>
    public static string Description => Now.RoomText;

    /// <summary>Ways out on the compass, such as "n" and "out".</summary>
    public static IReadOnlyList<string> Exits => Now.Exits;

    /// <summary>The creatures here, dead ones too.</summary>
    public static IReadOnlyList<Creature> Creatures => GameObj.Npcs;

    /// <summary>The other people here.</summary>
    public static IReadOnlyList<Person> People => GameObj.Pcs;

    /// <summary>What lies on the ground.</summary>
    public static IReadOnlyList<GameObj> Loot => GameObj.Loot;

    /// <summary>Waits until you are in another room.</summary>
    public static Task WaitForMove()
    {
        var before = Id;
        return ScriptRun.Here.UntilAsync(state => state.RoomId != before);
    }
}

/// <summary>Your other characters with an Ironmantle open on this PC, and who is in your in-game group.</summary>
public static class Group
{
    /// <summary>Your other characters with an Ironmantle open on this PC, in your in-game group or not.</summary>
    public static IReadOnlyList<GroupMate> Members => ScriptRun.Here.State.Group.Select(member => new GroupMate(member)).ToList();

    /// <summary>One of them by name, or null.</summary>
    public static GroupMate? Find(string name) => Members.FirstOrDefault(member => member.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The names of everyone else in your in-game group, with an Ironmantle here or not.</summary>
    public static IReadOnlyList<string> Names => ScriptRun.Here.State.Grouped;

    /// <summary>Somebody with this name is in your in-game group.</summary>
    public static bool Has(string name) => Names.Contains(name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>One of your other characters.</summary>
public sealed class GroupMate
{
    private readonly WireMember _member;

    internal GroupMate(WireMember member) => _member = member;

    /// <summary>Their name.</summary>
    public string Name => _member.Name;

    /// <summary>Health, from 0 to 100.</summary>
    public double HealthPercent => _member.Health;

    /// <summary>Health they have now. 0 when the game has not said, and then MaxHealth is 0 too.</summary>
    public int Health => Me.Amounts(_member.HealthText).Now;

    /// <summary>Health when they are well, or 0 when the game has not said.</summary>
    public int MaxHealth => Me.Amounts(_member.HealthText).Most;

    /// <summary>Their wounds and scars.</summary>
    public IReadOnlyList<Wound> Wounds => _member.Wounds.Select(wound => new Wound(wound.Area, wound.Rank, wound.Scar)).ToList();

    /// <summary>Mana, from 0 to 100.</summary>
    public double ManaPercent => _member.Mana;

    /// <summary>The game's number for the room they are in.</summary>
    public string RoomId => _member.RoomId;

    /// <summary>They are in the same room as you.</summary>
    public bool IsHere => RoomId.Length > 0 && RoomId == ScriptRun.Here.State.RoomId;

    /// <summary>They are stunned.</summary>
    public bool IsStunned => _member.Conditions.Contains("STUNNED");

    /// <summary>They are caught in a web.</summary>
    public bool IsWebbed => _member.Conditions.Contains("WEBBED");

    /// <summary>They are lying down.</summary>
    public bool IsProne => _member.Conditions.Contains("PRONE");

    /// <summary>They are dead.</summary>
    public bool IsDead => _member.Conditions.Contains("DEAD");

    /// <summary>They are bleeding.</summary>
    public bool IsBleeding => _member.Conditions.Contains("BLEEDING");

    /// <summary>They are overexerted.</summary>
    public bool IsOverexerted => _member.Conditions.Contains("OVEREXERTED");

    /// <summary>They are in your in-game group.</summary>
    public bool IsGrouped => Group.Has(Name);

    /// <summary>Their name.</summary>
    public override string ToString() => Name;
}
