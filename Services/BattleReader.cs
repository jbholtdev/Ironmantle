using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>Somebody struck or cast at somebody. From is null when the text does not say who.</summary>
public sealed record BattleAct(string? From, string To, string? Effect);

/// <summary>
/// Works out from the story who hits whom. A line naming two sides is only a guess ("The kobold
/// stares at you."), so it counts once a roll, damage or a miss follows it. Spells are not guessed at:
/// the game's tags say which one was cast, and the library says how it looks. Creature health comes
/// from the game's own numbers, which also catch any damage the text did not explain.
/// </summary>
public sealed partial class BattleReader(GameState state)
{
    /// <summary>Your own character, wherever an id is expected.</summary>
    public const string Me = "me";

    /// <summary>Above zero: damage the text told of that the health has yet to show. Below zero: the other way round.</summary>
    private readonly Dictionary<string, int> _explained = [];
    private (string? From, string To)? _guess;
    private string? _target;
    private SpellEntry? _spell;
    private bool _castTime;

    /// <summary>Who this block's spell has been shown reaching. It can hurt the same one several times over.</summary>
    private readonly HashSet<string> _reached = [];

    public event Action<BattleAct>? Acted;

    // A flare rides on a hit. It must not trigger a second attack or cast.
    public event Action<string, string>? Flared;

    public event Action<string, int>? Damaged;

    public event Action<string, string>? Missed;

    /// <summary>Turns a linked player's name into an id the scene knows, or null for anyone else.</summary>
    public Func<string, string?> FindMember { get; set; } = _ => null;

    public void Reset()
    {
        PrepareFlares();
        _explained.Clear();
        EndBlock();
    }

    private void EndBlock()
    {
        _guess = null;
        _target = null;
        _spell = null;
        _castTime = false;
        _reached.Clear();
        _pendingFlares.Clear();
        _holyFire.Clear();
        _flareVictim = _waveFallback = _lastAttacker = null;
        _waveVictims.Clear();
    }

    /// <summary>Stands in for a spell the library does not list, so that casting it still shows.</summary>
    private static readonly SpellEntry Unlisted = new(0, string.Empty, string.Empty, ArtLibrary.AnySpell);

    /// <summary>A prepared spell is no longer ready: it was cast, or let go.</summary>
    public void OnSpellReleased(string name) => _spell = ArtLibrary.FindSpell(name) ?? Unlisted;

    /// <summary>The game started a cast roundtime, which letting a spell go does not.</summary>
    public void OnCastTime() => _castTime = true;

    /// <summary>Shows something another window saw its own character do.</summary>
    public void Show(BattleAct act) => Acted?.Invoke(act);

    public void OnLine(FeedLineViewModel line)
    {
        var (text, sides) = Read(line);
        var flare = TryFlare(text, sides);
        var damage = DamageRegex().Match(text);
        if (damage.Success)
        {
            Settle();
            var amount = int.Parse(damage.Groups[1].Success ? damage.Groups[1].Value : damage.Groups[2].Value);
            var named = sides.LastOrDefault(side => side.At < damage.Index);

            // "You hit for 12" says who struck, not who was hurt.
            var to = named.Id is null || (named.Id == Me && !HurtMeRegex().IsMatch(text)) ? _flareVictim ?? _target : named.Id;
            if (to is not null && amount > 0)
            {
                Explain(to, amount);
            }

            return;
        }

        if (flare)
        {
            return;
        }

        if (RollRegex().IsMatch(text))
        {
            Settle();
            return;
        }

        if (MissRegex().Match(text) is { Success: true } miss)
        {
            Settle();
            if ((_target ?? sides.FirstOrDefault().Id) is { } to)
            {
                Missed?.Invoke(to, MissWord(miss.Value));
            }

            return;
        }

        if (_castTime && _spell is null && sides.Count > 0 && sides[0].Id == Me && ArtLibrary.SpellNamedIn(text) is { } incanted)
        {
            _spell = incanted;
            return;
        }

        if (_castTime && _spell is null && CastRegex().IsMatch(text))
        {
            _spell = Unlisted;
        }

        if (sides.Count > 0 && (sides.Count > 1 || sides[0].Id != Me))
        {
            var from = sides[0].Id != sides[^1].Id ? sides[0].Id : null;
            _guess = (from, sides[^1].Id);
        }
    }

    /// <summary>The game finished answering: nothing after this belongs to what came before.</summary>
    public void OnPrompt()
    {
        var fallback = _guess?.To ?? _target ?? state.CurrentTargetId;
        FinishFlares(fallback);
        while (_holyFire.TryDequeue(out var victim))
            if ((victim ?? fallback) is { } id)
                Flared?.Invoke(id, "flareholyfire");
        if (_waveFallback is not null && _waveVictims.Count == 0)
            Flared?.Invoke(_waveFallback, "flarerusalkan");

        // Plenty of spells never roll, but they were still cast. One that is ready now was only prepared.
        if (_castTime && _reached.Count == 0 && _spell is not null && state.PreparedSpell.Length == 0)
        {
            var aimed = _guess is { From: Me } guess ? guess.To : null;
            var to = aimed ?? (_spell.Type == "Attack" ? state.CurrentTargetId : Me);
            if (to is not null)
            {
                Acted?.Invoke(new BattleAct(Me, to, ArtLibrary.EffectOf(_spell)));
            }
        }

        // Damage the health has not caught up with yet still counts: it may come with a later prompt.
        foreach (var id in _explained.Where(pair => pair.Value <= 0).Select(pair => pair.Key).ToList())
        {
            _explained.Remove(id);
        }

        EndBlock();
    }

    /// <summary>The game's own health for a creature. Anything the text has not accounted for is shown now.</summary>
    public void OnHealth(string id, CreatureVitals before, CreatureVitals now)
    {
        if (before.Max <= 0 || now.Max != before.Max)
        {
            return;
        }

        // The same health is often sent several times over; only a drop means anything.
        var drop = before.Health - now.Health;
        if (drop <= 0)
        {
            if (drop < 0)
            {
                _explained.Remove(id);
            }

            return;
        }

        var balance = _explained.GetValueOrDefault(id);
        _explained[id] = balance - drop;
        if (drop - Math.Max(0, balance) is > 0 and var unexplained)
        {
            Damaged?.Invoke(id, unexplained);
        }
    }

    private void Explain(string to, int amount)
    {
        // Below zero means the health arrived before the text did, and has been shown.
        var balance = _explained.GetValueOrDefault(to);
        _explained[to] = balance < 0 ? Math.Min(0, balance + amount) : amount + balance;
        if (balance >= 0)
        {
            Damaged?.Invoke(to, amount);
        }
    }

    private void Settle()
    {
        if (_guess is not { } guess)
        {
            return;
        }

        _guess = null;
        _target = guess.To;
        _lastAttacker = guess.From;
        _flareVictim = null;

        // Each creature a spell reaches shows it.
        var effect = _castTime && (guess.From is null or Me) ? _spell : null;
        if (effect is not null && !_reached.Add(guess.To))
        {
            return;
        }

        Acted?.Invoke(effect is null ? new BattleAct(guess.From, guess.To, null) : new BattleAct(Me, guess.To, ArtLibrary.EffectOf(effect)));
        FinishFlares(guess.To);
    }

    private (string Text, List<(string Id, int At)> Sides) Read(FeedLineViewModel line)
    {
        var text = new StringBuilder();
        var sides = new List<(string Id, int At)>();
        foreach (var segment in line.Segments)
        {
            if (segment is FeedLinkSegmentViewModel { ObjectId.Length: > 0 } link)
            {
                var id = state.Creatures.Any(foe => foe.Id == link.ObjectId) ? link.ObjectId : FindMember(link.Text);
                if (id is not null)
                {
                    sides.Add((id, text.Length));
                }
            }
            else
            {
                sides.AddRange(YouRegex().Matches(segment.Text).Select(match => (Me, text.Length + match.Index)));
            }

            text.Append(segment.Text);
        }

        return (text.ToString(), sides);
    }

    private static string MissWord(string text) => text.ToLowerInvariant() switch
    {
        var word when word.Contains("evade") || word.Contains("dodge") => "evaded",
        var word when word.Contains("block") => "blocked",
        var word when word.Contains("parr") => "parried",
        var word when word.Contains("ward") => "warded",
        _ => "miss"
    };

    [GeneratedRegex(@"(\d+) (?:points? of )?damage\b|(\d+) hits!")]
    private static partial Regex DamageRegex();

    [GeneratedRegex(@"^\s*(?:AS|CS|UAF|UDF|MB): |^\s*\[S[MS]R result")]
    private static partial Regex RollRegex();

    [GeneratedRegex(@"^\s*You (?:gesture|channel)\b")]
    private static partial Regex CastRegex();

    [GeneratedRegex(@"\b(?:clean miss|close miss|nowhere close|warded off|evades?|dodges?|blocks?|parry|parries)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MissRegex();

    [GeneratedRegex(@"\byou\b.{0,40}\bfor \d|\byou (?:take|suffer|receive|are)\b|\bYou (?:take|suffer|receive|are)\b")]
    private static partial Regex HurtMeRegex();

    [GeneratedRegex(@"\b[Yy]ou(?:r|rself)?\b")]
    private static partial Regex YouRegex();
}
