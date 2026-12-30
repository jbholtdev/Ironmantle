using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Models;
using Ironmantle.Scripting;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>
/// C# scripts, started by typing #name. All of this character's run in one process of their own, which gets the
/// game's text and state from here and sends back what the scripts want done.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>A script stops within a second or two, one way or another. If not, its process goes.</summary>
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(4);

    /// <summary>Starting the process takes a moment, so it is kept for a while after the last script.</summary>
    private static readonly TimeSpan IdleHost = TimeSpan.FromMinutes(2);

    private static readonly char[] ArgumentBreaks = [' ', '\t'];

    private sealed record CSharpScript(int Id, string Name, string Arguments);

    private readonly List<CSharpScript> _csharp = [];
    private readonly List<string> _linesForScripts = [];
    private ScriptHostProcess? _scriptHost;
    private int _lastScriptId;
    private bool _stateForScripts;
    private bool _promptForScripts;
    private bool _scriptFeedQueued;
    private bool _hostWasForced;

    /// <summary>Forms that are open, by script and by the script's own number for them.</summary>
    private readonly Dictionary<(int Script, int Form), ScriptPanel> _forms = [];

    /// <summary>For tests: the process that runs the scripts.</summary>
    internal int? ScriptHostId => _scriptHost?.Id;

    /// <summary>The Advanced setting. Off, no process for scripts is ever started, not even for the editor.</summary>
    public bool CSharpScriptsOn
    {
        get => CSharpScripts.On;
        set
        {
            try
            {
                CSharpScripts.Set(value);
                AdvancedNote = string.Empty;
                HeedCSharpSwitch();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AdvancedNote = $"Could not save: {ex.Message}";
            }

            OnCSharpSwitched();
        }
    }

    public string BuiltInScriptsTip => CSharpScripts.On
        ? "Type .name or #name to start one. Esc stops a .name script, #kill name a C# one."
        : "Type .name to start one. Esc stops it.";

    private void OnCSharpSwitched()
    {
        OnPropertyChanged(nameof(CSharpScriptsOn));
        OnPropertyChanged(nameof(NewScriptIsCSharp));
        OnPropertyChanged(nameof(BuiltInScriptsTip));
    }

    /// <summary>While they are off, words after a # go to the game as typed, unless they name a script you have.</summary>
    private static bool IsCSharpCommand(string command) =>
        command.Length > 1 && command[0] == '#' && char.IsLetter(command[1]) &&
        (CSharpScripts.On || (command[1..].Split(' ')[0] is var name && NameRegex().IsMatch(name) && CSharpScripts.Exists(name)));

    /// <summary>It may have been turned off in another window.</summary>
    private void HeedCSharpSwitch()
    {
        if (_scriptHost is not null && !CSharpScripts.On)
        {
            CloseScriptHost("C# scripts were turned off. Ended");
        }
    }

    /// <summary>To the Scripts page, ready for the name of a new one.</summary>
    public IRelayCommand AddCSharpScriptCommand { get; private set; } = null!;

    private void InitializeCSharp()
    {
        AddCSharpScriptCommand = new RelayCommand(() =>
        {
            OpenProfileScriptsCommand.Execute(null);
            ShowTypedScripts = true;
            NewScriptIsCSharp = true;
            AddScriptCommand.Execute(null);
        });
        Game.Changed += _ => _stateForScripts = true;
        GroupChanged += QueueScriptFeed;
    }

    /// <summary>"#kill name" and "#kill all" stop scripts, unless you have a script called kill.</summary>
    private void RunCSharpCommand(string commandLine)
    {
        var parts = commandLine.Split(' ', 2, StringSplitOptions.TrimEntries);
        var rest = parts.ElementAtOrDefault(1) ?? string.Empty;
        if (parts[0].Equals("kill", StringComparison.OrdinalIgnoreCase) && !CSharpScripts.Exists("kill"))
        {
            var name = rest.TrimStart('#');
            var some = _csharp.Where(script => name.Equals("all", StringComparison.OrdinalIgnoreCase) || script.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (some.Count == 0)
            {
                AppendLines(FeedLines, WarningBrush, name.Length == 0 ? "Say which: #kill name, or #kill all." : $"#{name} is not running.");
            }

            some.ForEach(StopCSharpScript);
            return;
        }

        StartCSharpScript(parts[0], rest);
    }

    private void StartCSharpScript(string name, string arguments, WireClicked? clicked = null)
    {
        if (!CSharpScripts.Exists(name))
        {
            AppendLines(FeedLines, WarningBrush, $"There is no #{name} script. Add one on the Scripts page.");
            return;
        }

        if (OwnName is null)
        {
            AppendLines(FeedLines, WarningBrush, $"Not connected, so #{name} was not started.");
            return;
        }

        LaunchCSharp(name, arguments, CSharpScripts.PathFor(name), clicked);
    }

    internal void LaunchCSharp(string name, string arguments, string path, WireClicked? clicked = null)
    {
        if (!CSharpScripts.On)
        {
            AppendLines(FeedLines, WarningBrush, $"C# scripts are turned off, so #{name} was not started. Turn them on under Menu > Game menu > Advanced.");
            return;
        }

        string code;
        try
        {
            code = File.ReadAllText(path);
            if (_scriptHost is null)
            {
                // Both come from other threads, and may come after this host was given up.
                ScriptHostProcess? host = null;
                host = new ScriptHostProcess(
                    message => Dispatcher.UIThread.Post(() => OnScriptHost(host, message)),
                    why => Dispatcher.UIThread.Post(() => OnScriptHostEnded(host, why)),
                    LichScriptsFolder is { } folder ? Path.GetFullPath(Path.Combine(folder, "..", "data")) : null);
                _scriptHost = host;
                _hostWasForced = false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            AppendLines(FeedLines, WarningBrush, $"Could not start #{name}: {ex.Message}");
            return;
        }

        // One of each. Starting it again starts it over.
        _csharp.Where(script => script.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList().ForEach(StopCSharpScript);
        var started = new CSharpScript(++_lastScriptId, name, arguments);
        _csharp.Add(started);
        _stateForScripts = true;
        FeedScripts();
        _scriptHost.Tell(new ToHost { Do = "start", Id = started.Id, Name = name, Code = code, Args = arguments.Split(ArgumentBreaks, StringSplitOptions.RemoveEmptyEntries), Clicked = clicked });
        AppendLines(StatusLines, ScriptAccentBrush, $"[#{name} started. #kill {name} stops it.]");
        ShowRunning();
    }

    private void StopCSharpScript(CSharpScript script)
    {
        if (_scriptHost is not { } host)
        {
            return;
        }

        host.Tell(new ToHost { Do = "stop", Id = script.Id });
        DispatcherTimer.RunOnce(
            () =>
            {
                if (ReferenceEquals(host, _scriptHost) && _csharp.Contains(script))
                {
                    CloseScriptHost($"#{script.Name} would not stop, so all C# scripts were ended");
                }
            },
            StopWait);
    }

    /// <summary>For when the character goes: nothing is said about it.</summary>
    private void StopCSharpScripts()
    {
        _csharp.Clear();
        CloseForms(null);
        CloseScriptHost(null);
    }

    private void CloseScriptHost(string? why)
    {
        var host = _scriptHost;
        _scriptHost = null;
        host?.Dispose();
        _linesForScripts.Clear();
        _askedLich.Clear();
        if (_csharp.Count > 0 && why is not null)
        {
            AppendLines(FeedLines, WarningBrush, $"[{why}: {string.Join(", ", _csharp.Select(script => "#" + script.Name))}.]");
        }

        _csharp.Clear();
        CloseForms(null);
        ShowRunning();
    }

    private void OnScriptHostEnded(ScriptHostProcess? host, string why)
    {
        if (ReferenceEquals(host, _scriptHost))
        {
            CloseScriptHost($"The C# scripts crashed, because {why}. Ended");
        }
    }

    private void OnScriptHost(ScriptHostProcess? host, FromHost message)
    {
        if (!ReferenceEquals(host, _scriptHost) || _csharp.Find(script => script.Id == message.Id) is not { } script)
        {
            return;
        }

        switch (message.Say)
        {
            case "send":
                _ = RunCommandAsync(message.Text.ReplaceLineEndings(" ").Trim());
                break;
            case "echo":
                AppendLines(FeedLines, ScriptAccentBrush, message.Text);
                break;
            case "lich" when IsThroughLich:
                _ = SendRawCommandAsync(Scripting.Lich.Command(AskNumber(script.Id, message.Start), message.Text), appendLocalEcho: false);
                break;
            case "lich":
                host!.Tell(new ToHost { Do = "answer", Id = script.Id, At = message.Start, Code = "{\"error\":\"this character is not signed in through Lich\"}" });
                break;
            case "form":
                OnForm(host!, script, message);
                break;
            case "menu":
                OnMenu(script, message);
                break;
            case "ended":
                _csharp.Remove(script);
                CloseForms(script.Id);
                _hostWasForced |= message.Forced;
                AppendLines(
                    message.Failed ? FeedLines : StatusLines,
                    message.Failed ? WarningBrush : ScriptAccentBrush,
                    message.Failed ? $"[#{script.Name} failed: {message.Text}]" : message.Forced ? $"[#{script.Name} was broken off.]" : $"[#{script.Name} ended.]");
                ShowRunning();
                RestScriptHost();
                break;
        }
    }

    private void OnForm(ScriptHostProcess host, CSharpScript script, FromHost message)
    {
        var key = (script.Id, message.Start);
        if (message.Act == "open")
        {
            void Tell(string control, object? value) => host.Tell(new ToHost { Do = "form", Id = script.Id, At = message.Start, Name = control, Code = WireControl.Json(value) });
            var form = new ScriptPanel($"#{script.Name.ToLowerInvariant()}/{message.Name}", message.Text, "#" + script.Name, Tell)
            {
                PopUp = message.PopUp,
                Width = message.Width > 0 ? message.Width : 380,
                ClosedByPlayer = () =>
                {
                    if (_forms.Remove(key, out var gone))
                    {
                        CloseScriptPanel(gone);
                        Tell(string.Empty, null);
                    }
                }
            };
            _forms[key] = form;
            Put(form);
            OpenScriptPanel(form);
        }
        else if (_forms.TryGetValue(key, out var form))
        {
            Put(form);
            if (message.Act == "close")
            {
                _forms.Remove(key);
                CloseScriptPanel(form);
            }
        }

        void Put(ScriptPanel form) => message.Controls?.ForEach(control => form.Put(control.Id, ScriptControl.From(control)));
    }

    /// <summary>Those of one script, or all of them.</summary>
    private void CloseForms(int? script)
    {
        foreach (var (key, form) in _forms.Where(form => script is null || form.Key.Script == script).ToList())
        {
            _forms.Remove(key);
            CloseScriptPanel(form);
        }
    }

    /// <summary>Breaking a script off can leave the process in a bad state, so that one is not used again once it is free.</summary>
    private void RestScriptHost()
    {
        if (_csharp.Count > 0 || _scriptHost is not { } host)
        {
            return;
        }

        if (_hostWasForced)
        {
            CloseScriptHost(null);
            return;
        }

        var last = _lastScriptId;
        DispatcherTimer.RunOnce(
            () =>
            {
                if (ReferenceEquals(host, _scriptHost) && _csharp.Count == 0 && last == _lastScriptId)
                {
                    CloseScriptHost(null);
                }
            },
            IdleHost);
    }

    private readonly Dictionary<int, (int Script, int Question)> _askedLich = [];
    private int _lastAskedLich;

    private int AskNumber(int script, int question)
    {
        _askedLich[++_lastAskedLich] = (script, question);
        return _lastAskedLich;
    }

    /// <summary>Lich's answer to a script. True keeps it out of the story.</summary>
    private bool TakeLichAnswer(string text)
    {
        if (Scripting.Lich.ReadReply(text) is not { } reply)
        {
            return false;
        }

        if (_askedLich.Remove(reply.Number, out var asked))
        {
            _scriptHost?.Tell(new ToHost { Do = "answer", Id = asked.Script, At = asked.Question, Code = reply.Json });
        }

        return true;
    }

    // ---- what scripts get to know ---------------------------------------------------------

    private void HearForScripts(string text)
    {
        if (_csharp.Count > 0)
        {
            _linesForScripts.Add(text);
        }
    }

    private void QueueScriptFeed()
    {
        _stateForScripts = true;
        if (_scriptFeedQueued || _csharp.Count == 0)
        {
            return;
        }

        _scriptFeedQueued = true;
        DispatcherTimer.RunOnce(
            () =>
            {
                _scriptFeedQueued = false;
                FeedScripts();
            },
            TimeSpan.FromMilliseconds(100));
    }

    /// <summary>After each piece of game text. State and lines go together, so a script that sees a line sees what came with it.</summary>
    private void FeedScripts(string? raw = null)
    {
        if (_scriptHost is { } host && _csharp.Count > 0 && (_stateForScripts || raw is not null || _promptForScripts || _linesForScripts.Count > 0))
        {
            host.Tell(new ToHost { Do = "feed", State = _stateForScripts ? TakeSnapshot() : null, Lines = [.. _linesForScripts], Raw = raw, Prompt = _promptForScripts });
        }

        _linesForScripts.Clear();
        _stateForScripts = _promptForScripts = false;
    }

    internal Snapshot TakeSnapshot()
    {
        static WireGauge Of(Gauge gauge) => new(gauge.Percent, gauge.Text);
        static WireThing? Held(HeldItem? item) => item is null ? null : new WireThing(item.Id, item.Noun, item.Name);
        var creatures = Game.Creatures.Concat(Game.Hazards).Select(foe => foe.Id).ToHashSet();
        return new Snapshot
        {
            Character = CharacterName,
            Vitals = Game.Vitals.ToDictionary(vital => vital.Key, vital => Of(vital.Value)),
            Stance = Of(Game.Stance),
            Mind = Of(Game.Mind),
            Encumbrance = Of(Game.Encumbrance),
            Conditions = [.. Game.Indicators],
            Right = Held(Game.RightItem),
            Left = Held(Game.LeftItem),
            Spell = Game.PreparedSpell,
            RoundtimeEnds = Game.RoundtimeEnds,
            CastEnds = Game.CastEnds,
            KnownSpells = [.. Game.KnownSpells],
            Effects = Game.Effects.SelectMany(group => group.Value.Select(effect => new WireEffect(effect.Name, group.Key, effect.EndsAt))).ToList(),
            Wounds = Game.Injuries.Select(injury => new WireWound(injury.Key, injury.Value.Rank, injury.Value.Scar)).ToList(),
            RoomId = Game.RoomId,
            RoomTitle = Game.RoomTitle,
            RoomText = string.Concat(Game.RoomParts.GetValueOrDefault("desc")?.Segments.Select(segment => segment.Text) ?? []).Trim(),
            Exits = [.. Game.Exits],
            Creatures = Game.Creatures.Select(foe =>
            {
                var vitals = Game.CreatureStates.GetValueOrDefault(foe.Id, CreatureVitals.Unknown);
                return new WireCreature(foe.Id, foe.Name, foe.Status, vitals.Health, vitals.Max, [.. vitals.Flags], foe.IsTarget, foe.IsCurrent);
            }).ToList(),
            People = PeopleHere().Select(person => new WirePerson(person.Id, person.Name, [.. person.States])).ToList(),
            Loot = Game.RoomParts.GetValueOrDefault("objs")?.Segments.OfType<FeedLinkSegmentViewModel>()
                .Where(link => link.ObjectId is { Length: > 0 } id && !creatures.Contains(id))
                .Select(link => new WireThing(link.ObjectId!, link.Noun ?? string.Empty, link.Text.Trim())).ToList() ?? [],
            Containers = Game.Containers.ToDictionary(container => container.Key, container => container.Value.Select(item => new WireThing(item.Id, item.Name.Split(' ')[^1], item.Name)).ToList()),
            Group = GroupMembers.Select(member => new WireMember(member.Name, member.Health, member.Mana, member.RoomId, [.. member.Indicators])
            {
                HealthText = member.HealthText,
                Wounds = member.Injuries.Select(injury => new WireWound(injury.Area, injury.Rank, injury.Scar)).ToList()
            }).ToList(),
            Grouped = _party.Where(name => !IsMe(name) && !_leftBehind.ContainsKey(name)).Order(StringComparer.OrdinalIgnoreCase).ToList()
        };
    }
}
