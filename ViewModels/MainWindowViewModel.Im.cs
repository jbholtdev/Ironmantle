using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>!im: run commands on your other characters. Does the work of ;scriptbus and ;scriptbusctl.</summary>
public sealed partial class MainWindowViewModel
{
    private const string ImPrefix = "!im";

    private static readonly string[] ImHelp =
    [
        "!im who                          characters you can reach",
        "!im <character> <command>        one character (the start of the name is enough)",
        "!im all <command>                everyone, this character too",
        "!im others <command>             everyone but this character",
        "!im current <command>            those in your in-game group now",
        "!im currentall <command>         the same, and this character too",
        "!im @<group> <command>           a saved group",
        "!im group list                   saved groups",
        "!im group who <group>",
        "!im group join <group> [name]",
        "!im group leave <group> [name]",
        "The command can be anything you could type there: look, ;go2 bank, .eg sword"
    ];

    // Waiting for the game's answer to GROUP before sending to whoever is in it.
    private (string Command, bool Self, DateTime At)? _groupQuestion;
    private readonly StringBuilder _groupAnswer = new();

    private void RunImCommand(string text)
    {
        var (word, rest) = Cut(text);
        try
        {
            switch (word.ToLowerInvariant())
            {
                case "" or "help":
                    foreach (var line in ImHelp)
                    {
                        FeedLines.Add(new FeedLineViewModel(string.Empty, line, ScriptAccentBrush) { Mono = true });
                    }

                    return;

                case "who":
                    Im(GroupMembers.Count == 0 ? "no other characters are playing." : $"reaches {Names(GroupMembers)}.");
                    return;

                case "all":
                    ImSend(GroupMembers, rest, self: true);
                    return;

                case "others":
                    ImSend(GroupMembers, rest, self: false);
                    return;

                case "current" or "currentgroup" or "currentall" or "currentgroupall":
                    if (rest.Length == 0)
                    {
                        Im("what should they do? !im current <command>");
                        return;
                    }

                    _groupQuestion = (rest, word.EndsWith("all", StringComparison.OrdinalIgnoreCase), DateTime.UtcNow);
                    _groupAnswer.Clear();
                    _ = SendRawCommandAsync("group", appendLocalEcho: false);
                    return;

                case "group":
                    RunImGroup(rest);
                    return;

                case "send":
                    (word, rest) = Cut(rest);
                    break;
            }

            if (word.StartsWith('@') || word.StartsWith("group:", StringComparison.OrdinalIgnoreCase))
            {
                ImSendToGroup(word[(word.IndexOfAny(['@', ':']) + 1)..], rest);
                return;
            }

            var everyone = GroupMembers;
            var matches = everyone.Where(member => member.Name.Equals(word, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0 && !IsMe(word))
            {
                matches = everyone.Where(member => word.Length > 0 && member.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (matches.Count > 1)
            {
                Im($"\"{word}\" could be {Names(matches)}.");
            }
            else if (matches.Count == 0 && !IsMe(word))
            {
                Im($"no character called \"{word}\" is playing. Try !im who, or !im help.");
            }
            else
            {
                ImSend(matches, rest, self: matches.Count == 0);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Im($"could not use the saved groups: {ex.Message}");
        }
    }

    private void RunImGroup(string text)
    {
        var (action, rest) = Cut(text);
        var (group, tail) = Cut(rest);
        var scripts = LichScriptsFolder;
        switch (action.ToLowerInvariant())
        {
            case "list":
                var groups = SavedGroups.Load(scripts);
                Im(groups.Count == 0 ? "no saved groups." : "groups: " + string.Join("; ", groups.Select(item => $"{item.Key} ({string.Join(", ", item.Value)})")));
                return;

            case "who" when group.Length > 0:
                var members = SavedGroups.Load(scripts).GetValueOrDefault(group) ?? [];
                var here = members.Where(name => IsMe(name) || GroupMembers.Any(member => member.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).ToList();
                Im(members.Count == 0 ? $"there is no group \"{group}\"." : $"{group}: {string.Join(", ", members)}. Playing: {(here.Count == 0 ? "nobody" : string.Join(", ", here))}.");
                return;

            case "join" or "leave" when group.Length > 0:
                var join = action.Equals("join", StringComparison.OrdinalIgnoreCase);
                var name = tail.Length > 0 ? tail : CharacterName;
                var now = SavedGroups.Change(scripts, group, name, join);
                Im($"{name} {(join ? "joined" : "left")} {group}. Members: {(now.Count == 0 ? "none" : string.Join(", ", now))}.");
                return;

            case "send" when group.Length > 0:
                ImSendToGroup(group, tail);
                return;

            // ;lb style: !im group mids look
            case not "" when rest.Length > 0 && SavedGroups.Load(scripts).ContainsKey(action):
                ImSendToGroup(action, rest);
                return;

            default:
                Im("group list, group who <group>, group join <group> [name], group leave <group> [name], or @<group> <command>.");
                return;
        }
    }

    private void ImSendToGroup(string group, string command)
    {
        var names = SavedGroups.Load(LichScriptsFolder).GetValueOrDefault(group);
        if (names is null)
        {
            Im($"there is no group \"{group}\". !im group list shows them.");
            return;
        }

        ImSend(GroupMembers.Where(member => names.Contains(member.Name, StringComparer.OrdinalIgnoreCase)).ToList(), command, self: names.Any(IsMe));
    }

    private void ImSend(IReadOnlyList<GroupMember> to, string command, bool self)
    {
        if (command.Length == 0)
        {
            Im("add the command to run.");
            return;
        }

        if (to.Count == 0 && !self)
        {
            Im("nobody there is playing.");
            return;
        }

        if (to.Count > 0)
        {
            _group.SendCommand(CharacterName, to.Select(member => member.Id), command);
        }

        var names = to.Select(member => member.Name).Concat(self ? [CharacterName] : []);
        Im($"to {string.Join(", ", names)}: {command}");
        if (self)
        {
            RunFromIm(command);
        }
    }

    private void OnGroupCommand(GroupCommand command)
    {
        // No line breaks: one message is one command.
        var text = command.Text.ReplaceLineEndings(" ").Trim();
        Im($"from {command.From}: {text}");
        RunFromIm(text);
    }

    private void RunFromIm(string command)
    {
        if (command.StartsWith(ImPrefix, StringComparison.OrdinalIgnoreCase))
        {
            // Two characters could otherwise pass one back and forth forever.
            Im("a sent command cannot itself be an !im.");
            return;
        }

        _ = SubmitAsync(command);
    }

    /// <summary>The game has answered GROUP: whichever of your characters it names are in it.</summary>
    private void FinishGroupQuestion()
    {
        if (_groupQuestion is not { } question)
        {
            return;
        }

        if (DateTime.UtcNow - question.At > TimeSpan.FromSeconds(10))
        {
            // Never run an old command because GROUP was typed later for some other reason.
            _groupQuestion = null;
            Im($"the game did not say who is in your group, so nothing was sent: {question.Command}");
            return;
        }

        // Other text can get in before the answer; keep collecting until all of it is here.
        if (GroupAnswer().Match(_groupAnswer.ToString()) is not { Success: true } answer)
        {
            return;
        }

        _groupQuestion = null;
        var members = GroupMembers.Where(member => Regex.IsMatch(answer.Value, $@"\b{Regex.Escape(member.Name)}\b")).ToList();
        ImSend(members, question.Command, question.Self);
    }

    private bool IsMe(string name) => name.Equals(CharacterName, StringComparison.OrdinalIgnoreCase);

    private static string Names(IEnumerable<GroupMember> members) => string.Join(", ", members.Select(member => member.Name));

    private void Im(string text) => AppendLines(FeedLines, ScriptAccentBrush, $"[IM] {text}");

    private static (string Word, string After) Cut(string text)
    {
        var space = text.IndexOf(' ');
        return space < 0 ? (text, string.Empty) : (text[..space], text[(space + 1)..].Trim());
    }

    // The same first and last lines ;scriptbusctl looks for.
    [GeneratedRegex(@"^(?:You are|But you are not|You are not)\b(?:(?!^(?:You are|But you are not)\b)[\s\S])*?GROUP HELP", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GroupAnswer();
}
