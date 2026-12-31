using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Ironmantle.Services;

public sealed partial class BattleReader
{
    /// <summary>Most a line of the story waits for each pattern. The effect is skipped after that.</summary>
    private static readonly TimeSpan FlareLimit = TimeSpan.FromMilliseconds(10);

    private static readonly ConcurrentDictionary<string, Regex?> FlarePatterns = new(StringComparer.Ordinal);
    private static IReadOnlyList<CombatTrigger>? _prepared;
    private readonly List<string> _pendingFlares = [];
    private readonly Queue<string?> _holyFire = new();
    private readonly HashSet<string> _waveVictims = [];
    private string? _waveFallback, _lastAttacker, _flareVictim;

    private void FinishFlares(string? fallback)
    {
        if (fallback is not null)
            foreach (var effect in _pendingFlares)
                Flared?.Invoke(fallback, effect);
        _pendingFlares.Clear();
    }

    /// <summary>
    /// Building the patterns takes a while, so it is done off to the side. Effects are only decoration:
    /// until a pattern is ready, the flares it finds are skipped and the story does not wait.
    /// </summary>
    private static void PrepareFlares() => _ = Task.Run(() =>
    {
        var rules = ArtLibrary.CombatTriggers;
        if (ReferenceEquals(rules, _prepared))
        {
            return;
        }

        _prepared = rules;
        foreach (var pattern in rules.Where(rule => rule?.Patterns is not null).SelectMany(rule => rule.Patterns))
        {
            if (!string.IsNullOrEmpty(pattern) && !FlarePatterns.ContainsKey(pattern))
            {
                FlarePatterns[pattern] = BuildFlare(pattern);
            }
        }
    });

    private static Regex? BuildFlare(string pattern)
    {
        try
        {
            // The game puts two spaces between sentences; a pattern may have been written with one.
            var regex = new Regex(SentenceGapRegex().Replace(pattern, " +"),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, FlareLimit);

            // The first search is the slow one, so have it here, on something close to the real line.
            try
            {
                regex.IsMatch(NotLiteralRegex().Replace(pattern, "x"));
            }
            catch (RegexMatchTimeoutException)
            {
                // Busy already. It gets quicker with use.
            }

            return regex;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"\\[a-z]\+?|\\|\(\?<\w+>|[()?|]|\.[+*]\??|\[[^\]]*\]\+?")]
    private static partial Regex NotLiteralRegex();

    [GeneratedRegex(@"(?<=[.!?]) +(?=[A-Z])")]
    private static partial Regex SentenceGapRegex();

    /// <summary>
    /// Null when it takes too long. The clock .NET uses for that moves in steps of about 16 ms, so a step
    /// in the middle of a quick search looks like the limit. That search gets a second try.
    /// </summary>
    private static Match? Find(Regex regex, string text)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            return regex.Match(text);
        }
        catch (RegexMatchTimeoutException) when (Stopwatch.GetElapsedTime(start) < FlareLimit)
        {
            try
            {
                return regex.Match(text);
            }
            catch (RegexMatchTimeoutException)
            {
                return null;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    // Without an object link, "a big ugly kobold" can match both that foe and "kobold".
    // Prefer the longest complete name. Two of the same kind still need a link.
    internal string? FlareFoe(string name)
    {
        var longest = 0;
        string? id = null;
        foreach (var foe in state.Creatures)
        {
            var length = foe.Name.Length;
            if (length == 0 || length < longest || !name.EndsWith(foe.Name, StringComparison.OrdinalIgnoreCase)
                || (name.Length > length && name[name.Length - length - 1] != ' '))
                continue;

            id = length > longest ? foe.Id : null;
            longest = length;
        }
        return id;
    }

    private bool TryFlare(string text, List<(string Id, int At)> sides)
    {
        if (text.Length < 10 || text.Length > 2048 || !ArtLibrary.MayFlare(text)) return false;
        var rules = ArtLibrary.CombatTriggers;
        if (!ReferenceEquals(rules, _prepared))
        {
            PrepareFlares();
        }

        foreach (var rule in rules)
        {
            if (rule is not { Patterns: not null, Effect: { Length: > 0 }, Hints: not null }) continue;
            // Literal words from the patterns keep ordinary game lines cheap.
            var possible = false;
            foreach (var hint in rule.Hints)
                if (!string.IsNullOrEmpty(hint) && text.Contains(hint, StringComparison.OrdinalIgnoreCase))
                {
                    possible = true;
                    break;
                }
            if (!possible) continue;

            foreach (var pattern in rule.Patterns)
            {
                if (string.IsNullOrEmpty(pattern)) continue;
                if (FlarePatterns.GetValueOrDefault(pattern) is not { } regex || Find(regex, text) is not { Success: true } match) continue;

                string? Resolve(Group group)
                {
                    if (!group.Success) return null;
                    // "slashes the kobold leg!" can match as little as "the", so the link may start just after.
                    foreach (var side in sides)
                        if (side.At >= group.Index && side.At <= group.Index + group.Length + 1)
                            return side.Id;
                    var name = group.Value.Trim();
                    if (name.Equals("you", StringComparison.OrdinalIgnoreCase)) return Me;
                    return FlareFoe(name) ?? FindMember(name);
                }

                var source = match.Groups["attacker"];
                var victim = match.Groups["target"];
                var target = rule.Recipient switch
                {
                    "me" => Me,
                    "source" => source.Success ? Resolve(source) : Me,
                    _ when victim.Success => Resolve(victim),
                    _ => _guess?.To ?? _target
                };
                if (rule.Effect == "flarerusalkan")
                {
                    // A single armor wave can knock down several different attackers.
                    if (!victim.Success)
                    {
                        _waveVictims.Clear();
                        _waveFallback = (_guess?.From ?? _lastAttacker) is { } attacker && attacker != Me
                            ? attacker : state.CurrentTargetId;
                        return true;
                    }
                    if (target is null || !_waveVictims.Add(target)) return true;
                }
                if (rule.Effect == "flareholyfire")
                {
                    // Wait for the named damage line, or use the swing if the flames miss.
                    if (!victim.Success)
                    {
                        _holyFire.Enqueue(target);
                        return true;
                    }
                    if (_holyFire.TryDequeue(out var prior)) target ??= prior;
                }
                if (rule.Recipient == "target" && rule.Effect != "flarerusalkan")
                {
                    if (target is null && !victim.Success)
                    {
                        _pendingFlares.Add(rule.Effect);
                        return true;
                    }
                    // A preceding critical description can mention somebody else ("showering
                    // you with gore"). Don't let Settle replace the flare's explicit victim.
                    if (victim.Success && target is not null) _guess = null;
                    _flareVictim = target;
                }
                if (target is not null) Flared?.Invoke(target, rule.Effect);
                return true;
            }
        }
        return false;
    }
}
