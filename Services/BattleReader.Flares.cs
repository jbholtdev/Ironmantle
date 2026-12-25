using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ironmantle.Services;

public sealed partial class BattleReader
{
    private readonly Dictionary<string, Regex?> _flarePatterns = new(StringComparer.Ordinal);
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

    private Regex? FlarePattern(string pattern)
    {
        if (_flarePatterns.TryGetValue(pattern, out var cached)) return cached;
        try
        {
            // NonBacktracking keeps the time in step with the line's length, so there is no time limit: the
            // first use is slow on a busy computer, and giving up would lose the flare.
            // The game puts two spaces between sentences; a pattern may have been written with one.
            return _flarePatterns[pattern] = new Regex(SentenceGapRegex().Replace(pattern, " +"),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return _flarePatterns[pattern] = null;
        }
    }

    [GeneratedRegex(@"(?<=[.!?]) +(?=[A-Z])")]
    private static partial Regex SentenceGapRegex();

    private bool TryFlare(string text, List<(string Id, int At)> sides)
    {
        if (text.Length < 10 || text.Length > 2048 || !ArtLibrary.MayFlare(text)) return false;
        foreach (var rule in ArtLibrary.CombatTriggers)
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
                if (FlarePattern(pattern)?.Match(text) is not { Success: true } match) continue;

                string? Resolve(Group group)
                {
                    if (!group.Success) return null;
                    // "slashes the kobold leg!" can match as little as "the", so the link may start just after.
                    foreach (var side in sides)
                        if (side.At >= group.Index && side.At <= group.Index + group.Length + 1)
                            return side.Id;
                    var name = group.Value.Trim();
                    if (name.Equals("you", StringComparison.OrdinalIgnoreCase)) return Me;
                    var foes = state.Creatures.Where(f => name.Equals(f.Name, StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(" " + f.Name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    return foes.Length == 1 ? foes[0].Id : FindMember(name);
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
                    _flareVictim = target;
                }
                if (target is not null) Flared?.Invoke(target, rule.Effect);
                return true;
            }
        }
        return false;
    }
}
