using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>What a typed script needs from the game window.</summary>
public interface IScriptHost
{
    Task SendAsync(string command);

    void Echo(string text);

    void Warn(string text);

    /// <summary>When the current roundtime ends, in UTC.</summary>
    DateTime RoundtimeEnds { get; }

    /// <summary>Starts another typed script in this one's place.</summary>
    void Chain(string command);

    void AddHighlight(HighlightRule rule);

    void RemoveHighlight(string text);
}

/// <summary>
/// Runs one Wrayth/Wizard script line by line. Everything happens on the UI thread, so game text
/// arriving between a "put" and its "waitfor" is queued and never missed.
/// </summary>
public sealed partial class TypedScriptRunner
{
    private enum Signal
    {
        Line,
        Prompt,
        Room
    }

    private sealed record Match(string Label, Func<string, bool> Test);

    /// <summary>The 16 colours scripts can name by number.</summary>
    private static readonly string[] Colors =
    [
        "#000000", "#000080", "#008000", "#008080", "#800000", "#800080", "#808000", "#C0C0C0",
        "#808080", "#0000FF", "#00FF00", "#00FFFF", "#FF0000", "#FF00FF", "#FFFF00", "#FFFFFF"
    ];

    private static readonly HashSet<string> GameVerbs =
    [
        "ambush", "attack", "cast", "channel", "evoke", "get", "hide", "incant", "kneel", "loot", "prep", "prepare", "ready",
        "release", "remove", "sheath", "sit", "skin", "stance", "stand", "store", "stow", "swap", "target", "wear", "wield"
    ];

    private const int MaxWaiting = 2000;

    private readonly IScriptHost _host;
    private readonly string[] _lines;
    private readonly Dictionary<string, int> _labels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _variables;
    private readonly List<string> _args;
    private readonly LinkedList<(Signal Kind, string Text)> _waiting = [];
    private readonly List<Match> _matches = [];
    private readonly HashSet<int> _reported = [];
    private readonly CancellationTokenSource _stop = new();
    private TaskCompletionSource? _arrived;
    private TaskCompletionSource? _paused;
    private string _saved = string.Empty;
    private double _counter;
    private int _next;

    public TypedScriptRunner(string name, string text, string arguments, Dictionary<string, string> variables, IScriptHost host)
    {
        Name = name;
        Arguments = arguments;
        _host = host;
        _variables = variables;
        _lines = text.Replace("\r", string.Empty).Split('\n').Select(line => line.Trim()).ToArray();
        _args = SplitWords().Matches(arguments).Select(match => match.Value.Trim('"')).ToList();
        for (var i = 0; i < _lines.Length; i++)
        {
            if (LabelLine().Match(_lines[i]) is { Success: true } label)
            {
                _labels.TryAdd(label.Groups[1].Value, i);
            }
        }
    }

    public string Name { get; }

    public string Arguments { get; }

    public bool IsPaused => _paused is not null;

    public void Stop()
    {
        _stop.Cancel();
        _paused?.TrySetResult();
    }

    public void TogglePause()
    {
        if (_paused is null)
        {
            _paused = new TaskCompletionSource();
            return;
        }

        var paused = _paused;
        _paused = null;
        paused.TrySetResult();
    }

    public void OnGameLine(string text) => Arrive(Signal.Line, text);

    public void OnPrompt() => Arrive(Signal.Prompt, string.Empty);

    public void OnRoomChanged() => Arrive(Signal.Room, string.Empty);

    private void Arrive(Signal kind, string text)
    {
        _waiting.AddLast((kind, text));
        if (_waiting.Count > MaxWaiting)
        {
            _waiting.RemoveFirst();
        }

        _arrived?.TrySetResult();
    }

    /// <summary>Runs to the end. Returns false if it was stopped.</summary>
    public async Task<bool> RunAsync()
    {
        try
        {
            for (var steps = 1; _next < _lines.Length; steps++)
            {
                if (_paused is { } paused)
                {
                    await paused.Task;
                }

                _stop.Token.ThrowIfCancellationRequested();
                if (steps % 200 == 0)
                {
                    // A script that loops without waiting must not freeze the window.
                    await Task.Delay(15, _stop.Token);
                }

                var at = _next++;
                if (!await StepAsync(_lines[at], at))
                {
                    break;
                }
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<bool> StepAsync(string raw, int at)
    {
        if (raw.Length == 0 || raw[0] == '#' || LabelLine().IsMatch(raw))
        {
            return true;
        }

        var line = Fill(raw);
        var space = line.IndexOf(' ');
        var word = (space < 0 ? line : line[..space]).ToLowerInvariant();
        var rest = space < 0 ? string.Empty : line[(space + 1)..].Trim();

        if (word.StartsWith("if_", StringComparison.Ordinal) && int.TryParse(word.AsSpan(3), out var wanted))
        {
            return wanted > _args.Count || wanted < 1 || rest.Length == 0 || await StepAsync(rest, at);
        }

        switch (word)
        {
            case "put":
                await PutAsync(rest);
                return !rest.StartsWith('.');

            case "echo":
                _host.Echo(rest);
                return true;

            case "pause":
                var seconds = double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out var given) ? given : 1;
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 86400)), _stop.Token);
                return true;

            case "wait":
                await UntilAsync(Signal.Prompt, _ => true);
                return true;

            case "waitfor":
                await UntilAsync(Signal.Line, text => text.Contains(rest, StringComparison.OrdinalIgnoreCase));
                return true;

            case "waitforre":
                var awaited = Pattern(rest);
                await UntilAsync(Signal.Line, awaited.IsMatch);
                return true;

            case "move":
                await PutAsync(rest);
                await UntilAsync(Signal.Room, _ => true);
                return true;

            case "nextroom":
                await UntilAsync(Signal.Room, _ => true);
                return true;

            case "match":
            case "matchre":
                var (label, what) = Halves(rest);
                if (word == "match")
                {
                    _matches.Add(new Match(label, text => text.Contains(what, StringComparison.OrdinalIgnoreCase)));
                }
                else
                {
                    var pattern = Pattern(what);
                    _matches.Add(new Match(label, pattern.IsMatch));
                }

                return true;

            case "matchwait":
                return await MatchWaitAsync(rest, at);

            case "goto":
                return Goto(rest, at);

            case "exit":
                return false;

            case "counter":
                Count(rest);
                return true;

            case "save":
                _saved = rest;
                return true;

            case "shift":
                if (_args.Count > 0)
                {
                    _args.RemoveAt(0);
                }

                return true;

            case "setvariable":
                var (name, value) = Halves(rest);
                _variables[name] = value;
                return true;

            case "deletevariable":
                _variables.Remove(rest);
                return true;

            case "addtohighlightstrings" or "addtohighlightnames":
                AddHighlight(rest, word.EndsWith("names", StringComparison.Ordinal));
                return true;

            case "deletefromhighlightstrings" or "deletefromhighlightnames":
                _host.RemoveHighlight(Option(rest, "string") ?? Option(rest, "name") ?? rest);
                return true;

            // Some scripts leave out "put". Others are full of notes and pasted room text, which must not be sent.
            case var verb when GameVerbs.Contains(verb):
                await PutAsync(line);
                return true;

            default:
                Report(at, $"line {at + 1} skipped, not a script command: {raw}");
                return true;
        }
    }

    private async Task PutAsync(string command)
    {
        // Sending during roundtime only gets "...wait 2 seconds".
        while (_host.RoundtimeEnds - DateTime.UtcNow is { TotalMilliseconds: > 0 } left)
        {
            await Task.Delay(left + TimeSpan.FromMilliseconds(50), _stop.Token);
        }

        _waiting.Clear();
        if (command.StartsWith('.'))
        {
            _host.Chain(command);
        }
        else if (command.Length > 0)
        {
            await _host.SendAsync(command);
        }
    }

    private async Task UntilAsync(Signal kind, Func<string, bool> test)
    {
        while (true)
        {
            while (_waiting.First is { } first)
            {
                _waiting.RemoveFirst();
                if (first.Value.Kind == kind && test(first.Value.Text))
                {
                    return;
                }
            }

            await ArriveAsync(Timeout.InfiniteTimeSpan);
        }
    }

    private async Task<bool> ArriveAsync(TimeSpan limit)
    {
        // Never continue inside the text reader that sets this off.
        _arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await _arrived.Task.WaitAsync(limit, _stop.Token);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            _arrived = null;
        }
    }

    private async Task<bool> MatchWaitAsync(string limit, int at)
    {
        if (_matches.Count == 0)
        {
            Report(at, $"line {at + 1}: matchwait with nothing to match");
            return true;
        }

        var ends = double.TryParse(limit, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
            ? DateTime.UtcNow.AddSeconds(seconds)
            : (DateTime?)null;
        while (true)
        {
            while (_waiting.First is { } first)
            {
                _waiting.RemoveFirst();
                if (first.Value.Kind == Signal.Line && _matches.FirstOrDefault(match => match.Test(first.Value.Text)) is { } hit)
                {
                    _matches.Clear();
                    return Goto(hit.Label, at);
                }
            }

            var left = ends is { } end ? end - DateTime.UtcNow : Timeout.InfiniteTimeSpan;
            if ((ends is not null && left <= TimeSpan.Zero) || !await ArriveAsync(left))
            {
                _matches.Clear();
                return true;
            }
        }
    }

    private bool Goto(string label, int at)
    {
        if (_labels.TryGetValue(label.TrimEnd(':'), out var target) || _labels.TryGetValue("labelerror", out target))
        {
            _next = target + 1;
            return true;
        }

        _host.Warn($".{Name} stopped at line {at + 1}: there is no label \"{label}\".");
        return false;
    }

    private void Count(string rest)
    {
        var (verb, number) = Halves(rest);
        var amount = double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var given)
            ? given
            : verb.Equals("set", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
        _counter = verb.ToLowerInvariant() switch
        {
            "set" => amount,
            "add" => _counter + amount,
            "subtract" => _counter - amount,
            "multiply" => _counter * amount,
            "divide" when amount != 0 => Math.Truncate(_counter / amount),
            _ => _counter
        };
    }

    /// <summary>%0 is everything typed after the name, %1 to %9 single words, %c the counter, %s the saved text.</summary>
    private string Fill(string line) => line.Contains('%')
        ? Token().Replace(line, token =>
        {
            if (token.Groups[1].Success)
            {
                var index = token.Groups[1].Value[0] - '0';
                return index == 0 ? string.Join(' ', _args) : index <= _args.Count ? _args[index - 1] : string.Empty;
            }

            var name = token.Groups[2].Value;
            if (_variables.TryGetValue(name, out var value))
            {
                return value;
            }

            return name.ToLowerInvariant() switch
            {
                "c" => _counter.ToString(CultureInfo.InvariantCulture),
                "s" => _saved,
                _ => token.Value
            };
        })
        : line;

    private void AddHighlight(string rest, bool isName)
    {
        if (Option(rest, "string") is not { Length: > 0 } text)
        {
            return;
        }

        string? Color(string option) => Option(rest, option) is not { } value ? null
            : value.StartsWith('#') ? value
            : int.TryParse(value, out var index) && index >= 0 && index < Colors.Length ? Colors[index]
            : null;
        bool On(string option) => string.Equals(Option(rest, option), "true", StringComparison.OrdinalIgnoreCase);
        _host.AddHighlight(new HighlightRule
        {
            Text = text,
            Color = Color("foreColor"),
            Background = Color("backColor"),
            IgnoreCase = On("caseInsensitive"),
            WholeWord = !On("notOnWordBoundary"),
            WholeLine = On("highlightEntireLine"),
            IsName = isName
        });
    }

    private static string? Option(string text, string name)
    {
        var found = Regex.Match(text, $@"\b{name}=(?:""([^""]*)""|(\S+))", RegexOptions.IgnoreCase);
        return found.Success ? found.Groups[1].Value + found.Groups[2].Value : null;
    }

    private static Regex Pattern(string text)
    {
        var slashed = SlashedPattern().Match(text);
        var (body, options) = slashed.Success
            ? (slashed.Groups[1].Value, slashed.Groups[2].Value.Contains('i', StringComparison.OrdinalIgnoreCase) ? RegexOptions.IgnoreCase : RegexOptions.None)
            : (text, RegexOptions.IgnoreCase);
        try
        {
            return new Regex(body, options, TimeSpan.FromMilliseconds(200));
        }
        catch (ArgumentException)
        {
            return new Regex(Regex.Escape(body), options);
        }
    }

    private static (string Head, string Tail) Halves(string text)
    {
        var parts = text.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return (parts.ElementAtOrDefault(0) ?? string.Empty, parts.ElementAtOrDefault(1) ?? string.Empty);
    }

    private void Report(int at, string text)
    {
        if (_reported.Add(at))
        {
            _host.Warn($".{Name} {text}");
        }
    }

    [GeneratedRegex(@"^([^\s:#]+):\s*$")]
    private static partial Regex LabelLine();

    [GeneratedRegex(@"""[^""]*""|\S+")]
    private static partial Regex SplitWords();

    [GeneratedRegex(@"%(?:(\d)(?:%(?!\w))?|([A-Za-z_]\w*)%?)")]
    private static partial Regex Token();

    [GeneratedRegex(@"^/(.*)/(\w*)$")]
    private static partial Regex SlashedPattern();
}
