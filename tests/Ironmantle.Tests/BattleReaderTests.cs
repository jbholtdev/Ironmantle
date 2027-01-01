using Avalonia.Headless.XUnit;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class BattleReaderTests
{
    private const string Ally = "<a exist='-1' noun='Brielle'>Brielle</a>";
    private const string Foe = "<pushBold/>a <a exist='31' noun='troll'>forest troll</a><popBold/>";
    private const string Roll = "  AS: +424 vs DS: +137 with AvD: +35 + d100 roll: +11 = +333";
    private const string Hit = "   ... and hits for 46 points of damage!";
    private const string Prompt = "<prompt>&gt;</prompt>";
    private const string Ready = "<spell>Spirit Warding I</spell>";
    private const string Cast = "<spell>None</spell><castTime value='123'/>";

    private readonly GameStreamReader _reader;
    private readonly List<BattleAct> _acts = [];
    private readonly List<(string Id, int Amount)> _damage = [];

    public BattleReaderTests()
    {
        var state = new GameState();
        var battle = new BattleReader(state) { FindMember = name => name == "Brielle" ? "ally" : null };
        _reader = new GameStreamReader(state);
        _reader.LineReady += (stream, line) =>
        {
            if (stream.Length == 0) battle.OnLine(line);
        };
        _reader.PromptSeen += battle.OnPrompt;
        _reader.CreatureRead += battle.OnHealth;
        _reader.CastTimeStarted += battle.OnCastTime;
        _reader.SpellReleased += battle.OnSpellReleased;
        battle.Acted += _acts.Add;
        battle.Damaged += (id, amount) => _damage.Add((id, amount));
        Feed($"<component id='room objs'>You also see {Foe}.</component>", "<crtrStatus exist='31' health='150' maxhealth='150'/>");
    }

    private void Feed(params string[] lines) => _reader.Feed(string.Join('\n', lines) + "\n");

    [AvaloniaTheory]
    [InlineData("You gesture at " + Ally + ".")]
    [InlineData("You channel toward " + Ally + ".")]
    [InlineData("You cast Spirit Warding I on Brielle.")]
    public void An_ally_buff_survives_other_mentions_and_a_selected_enemy(string direction)
    {
        Feed("<dialogData id='combat'><dropDownBox id='dDBTarget' content_value='#31'/></dialogData>",
            Ready, Prompt, Cast, direction, $"{Ally} is surrounded by a pale glow.", $"You glance at {Foe}.", Prompt);
        Assert.Equal(new BattleAct(BattleReader.Me, "ally", ArtLibrary.AnySpell), Assert.Single(_acts));
    }

    [AvaloniaFact]
    public void A_gesture_before_the_cast_tags_is_remembered_for_only_one_prompt()
    {
        Feed(Ready, Prompt, $"You gesture at {Ally}.", Cast, Prompt, Ready, Prompt, Cast, "You gesture.", Prompt);
        Assert.Equal(["ally", BattleReader.Me], _acts.Select(act => act.To));
    }

    [AvaloniaFact]
    public void An_explicit_self_buff_ignores_a_later_enemy_mention()
    {
        Feed(Ready, Prompt, Cast, "You gesture at yourself.", $"You notice {Foe}.", Prompt);
        Assert.Equal(new BattleAct(BattleReader.Me, BattleReader.Me, ArtLibrary.AnySpell), Assert.Single(_acts));
    }

    [AvaloniaTheory]
    [InlineData("You gesture at <a exist='-9' noun='Jessa'>Jessa</a>.")]
    [InlineData("You gesture at Jessa.")]
    [InlineData("You gesture at " + Ally + ".\nYour spell fizzles!")]
    [InlineData("You gesture at " + Ally + ".\n<nav rm='14'/>")]
    public void Unresolved_failed_or_left_behind_buffs_do_not_fall_back_to_the_caster(string direction)
    {
        Feed(Ready, Prompt, Cast, direction, $"You glance at {Ally}.", Prompt);
        Assert.Empty(_acts);
    }

    [AvaloniaFact]
    public void A_preparation_or_a_release_without_cast_time_does_not_cast()
    {
        Feed(Ready, "<castTime value='123'/>", $"You gesture at {Ally}.", Prompt,
            "<spell>None</spell>", Prompt, $"You gesture at {Ally}.", Prompt);
        Assert.Empty(_acts);
    }

    [AvaloniaFact]
    public void An_area_spell_reaches_each_creature_once_and_keeps_all_damage()
    {
        const string other = "<pushBold/>a <a exist='32' noun='orc'>dark orc</a><popBold/>";
        Feed($"<component id='room objs'>You also see {Foe} and {other}.</component>",
            "<spell>Cone of Elements</spell>", Prompt, Cast, $"You gesture at {Foe}.", Roll, Hit,
            $"You weave twin beams of fire and water at {other}!", Roll, Hit, Hit, Prompt);
        Assert.Equal(["31", "32"], _acts.Select(act => act.To));
        Assert.All(_acts, act => Assert.NotNull(act.Effect));
        Assert.Equal([("31", 46), ("32", 46), ("32", 46)], _damage);
    }

    [AvaloniaTheory]
    [InlineData("You rush", "Pearly light flares up suddenly from within you, lending strength and focus to your attack!", BattleReader.Me)]
    [InlineData(Ally + " rushes", "Pearly light flares up suddenly from within " + Ally + "!", "ally")]
    public void An_attack_bonus_does_not_replace_the_victim(string attack, string bonus, string id)
    {
        Feed($"{attack} {Foe}!", bonus, Roll, Hit, "<crtrStatus exist='31' health='104' maxhealth='150'/>");
        Assert.Equal(new BattleAct(id, "31", null), Assert.Single(_acts));
        Assert.Equal([("31", 46)], _damage);
    }

    [AvaloniaTheory]
    [InlineData("you smoothly reverse the direction of your blade and slash again!")]
    [InlineData(Ally + " smoothly reverses the direction of her blade and slashes again!")]
    public void An_unnamed_follow_up_does_not_repeat_the_health_drop_over_the_attacker(string again)
    {
        Feed("<crtrStatus exist='31' health='104' maxhealth='150'/>", "[SMR result: 365 (Open d100: 172)]",
            $"Flowing with deadly grace, {again}", Roll, Hit);
        Assert.Equal([("31", 46)], _damage);
    }

    [AvaloniaFact]
    public void A_second_strike_uses_the_same_victim()
    {
        Feed($"{Ally} swings at {Foe}!", Roll, Hit, $"Surprisingly, {Ally} manages to effortlessly reverse her momentum and strike again!", Roll, Hit);
        Assert.Equal([("31", 46), ("31", 46)], _damage);
    }

    [AvaloniaFact]
    public void A_creature_struck_in_your_flurry_is_the_victim()
    {
        Feed($"{Foe} is struck in your flurry of sweeping strikes!", Roll, Hit);
        Assert.Equal(new BattleAct(BattleReader.Me, "31", null), Assert.Single(_acts));
        Assert.Equal([("31", 46)], _damage);
    }

    [AvaloniaFact]
    public void A_killing_blow_can_follow_removal_from_the_room_list()
    {
        Feed("<component id='room objs'>Nothing.</component>", $"{Ally} swings at {Foe}!", Roll, Hit);
        Assert.Equal([("31", 46)], _damage);
    }

    [AvaloniaFact]
    public void Follow_up_damage_stays_on_the_named_flare_victim()
    {
        Feed($"{Ally} appears to gain succor from the unnatural energy!",
            $"Consumed by the hallowed flames, {Foe} is ravaged for 59 points of damage!", "... 15 points of damage!");
        Assert.Equal([("31", 59), ("31", 15)], _damage);
    }

    [AvaloniaFact]
    public void A_benefit_to_the_wielder_does_not_redirect_flare_damage()
    {
        Feed($" ** Needles of electric light spark from <a exist='-1'>Brielle's</a> fingertips, dancing towards {Foe}!  {Ally} appears briefly revitalized! **",
            "... 10 points of damage!");
        Assert.Equal([("31", 10)], _damage);
    }

    [AvaloniaFact]
    public void An_ally_named_as_the_hitter_is_not_the_victim()
    {
        Feed($"{Ally} swings at {Foe}!", Roll, $"{Ally} hits for 46 points of damage!");
        Assert.Equal([("31", 46)], _damage);
    }

    [AvaloniaFact]
    public void Incoming_damage_still_reaches_you_and_allies()
    {
        Feed($"{Foe} swings at you!", Roll, Hit, "<prompt>&gt;</prompt>",
            $"{Foe} swings at {Ally}!", Roll, Hit, "<prompt>&gt;</prompt>",
            $"{Ally} is buffeted by the formless black waves.", "... 10 points of damage!", "<prompt>&gt;</prompt>",
            $"Cerulean flames reach for {Ally}!", "... 1 point of damage!");
        Assert.Equal([(BattleReader.Me, 46), ("ally", 46), ("ally", 10), ("ally", 1)], _damage);
    }
}
