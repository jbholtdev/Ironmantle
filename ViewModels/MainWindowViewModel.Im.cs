using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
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
        "!im inventory                    opens this character's Inventory window (or !im inv)",
        "!im injured                      who is hurt, and where",
        "!im state [character]            everyone in one short line each, for scripts",
        "!im state help                   what those lines mean, and how a script gets them",
        "!im all <command>                everyone, this character too",
        "!im others <command>             everyone but this character",
        "!im current <command>            those in your in-game group now",
        "!im currentall <command>         the same, and this character too",
        "!im @<group> <command>           a saved group",
        "!im group list                   saved groups",
        "!im group who <group>",
        "!im group join <group> [name]",
        "!im group leave <group> [name]",
        "!im log unified_window true      logs the Unified Story panel, with times (false stops it)",
        "!im alias add <name>=<command>   an alias for this character",
        "!im alias remove <name>",
        "!im alias list",
        "  Put --global after add or remove for all characters. In a command,",
        "  \\? is whatever you type after the name, and \\r starts another command.",
        "!im variable $container=blue backpack   set a value for this character",
        "!im variable --global $container=cloak  set a default for all characters",
        "!im variable list                       show shared and personal values",
        "!im variable remove [--global] $container",
        "  In commands and aliases, each recipient uses their own value first.",
        "  Type $$ for a literal $. Names ignore case. Unknown names stay as typed.",
        "The command can be anything you could type there: look, ;go2 bank, .eg sword"
    ];

    private void RunImCommand(string text, bool playerCommand)
    {
        var (word, rest) = Cut(text);
        try
        {
            switch (word.ToLowerInvariant())
            {
                case "" or "help":
                    ImList(ImHelp);
                    return;

                case "who":
                    Im(GroupMembers.Count == 0 ? "no other characters are playing." : $"reaches {Names(GroupMembers)}.");
                    return;

                // With more after it, it is somebody whose name starts like that.
                case "inventory" or "inv" when rest.Length == 0:
                    OpenInventoryCommand.Execute(null);
                    return;

                case "injured" or "hurt":
                    ImInjured();
                    return;

                case "state":
                    ImState(rest);
                    return;

                case "all":
                    ImSend(GroupMembers, rest, self: true, playerCommand);
                    return;

                case "others":
                    ImSend(GroupMembers, rest, self: false, playerCommand);
                    return;

                case "current" or "currentgroup" or "currentall" or "currentgroupall":
                    if (rest.Length == 0)
                    {
                        Im("what should they do? !im current <command>");
                        return;
                    }

                    ImSendToParty(rest, word.EndsWith("all", StringComparison.OrdinalIgnoreCase), playerCommand);
                    return;

                case "group":
                    RunImGroup(rest, playerCommand);
                    return;

                case "variable":
                    RunImVariable(rest);
                    return;

                case "alias":
                    RunImAlias(rest);
                    return;

                // Otherwise it is somebody whose name starts like that.
                case "log" when rest.Length == 0 || rest.StartsWith("unified", StringComparison.OrdinalIgnoreCase):
                    RunImLog(rest);
                    return;

                case "send":
                    (word, rest) = Cut(rest);
                    break;
            }

            if (word.StartsWith('@') || word.StartsWith("group:", StringComparison.OrdinalIgnoreCase))
            {
                ImSendToGroup(word[(word.IndexOfAny(['@', ':']) + 1)..], rest, playerCommand);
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
                ImSend(matches, rest, self: matches.Count == 0, playerCommand);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Im($"that did not work: {ex.Message}");
        }
    }

    private void RunImLog(string rest)
    {
        var (what, value) = Cut(rest);
        var on = value.ToLowerInvariant() switch { "true" or "on" => true, "false" or "off" => false, _ => (bool?)null };
        if (!what.Equals("unified_window", StringComparison.OrdinalIgnoreCase) || (on is null && value.Length > 0))
        {
            Im("try !im log unified_window true, or false.");
            return;
        }

        if (on is { } wanted)
        {
            LogUnified = wanted;
        }

        if (on is { } asked && LogUnified != asked)
        {
            Im(LogNote);
        }
        else if (!LogUnified)
        {
            Im("the Unified Story is not logged.");
        }
        else
        {
            Im($"the Unified Story is logged with times, in {(_hudCharacter is { Length: > 0 } character ? StoryLog.PathFor(_logs.Home, character, "unified", DateTime.Now, false) : _logs.Home)}.{(_readsUnified ? string.Empty : " It starts when you open the Unified Story panel.")}");
        }
    }

    private void ImList(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            FeedLines.Add(new FeedLineViewModel(string.Empty, line, ScriptAccentBrush) { Mono = true });
        }
    }

    private void ImState(string who)
    {
        if (who.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            ImList(GroupState.Help);
            return;
        }

        var shown = _group.Everyone().Where(member => member.Name.StartsWith(who, StringComparison.OrdinalIgnoreCase)).ToList();
        if (shown.Count == 0)
        {
            Im(who.Length == 0 ? "nobody is playing." : $"no character called \"{who}\" is playing.");
            return;
        }

        ImList(shown.Select(member => GroupState.Encode(member, DateTime.UtcNow)));
    }

    private void ImInjured()
    {
        var anyone = false;
        foreach (var member in _group.Everyone())
        {
            var troubles = member.Injuries
                .OrderBy(injury => injury.Scar)
                .ThenByDescending(injury => injury.Rank)
                .Select(injury => $"{Controls.Paperdoll.ShortName(injury.Area)} {(injury.Scar ? "scar" : "wound")} {injury.Rank}")
                .ToList();
            if (GroupState.MissingHealth(member) is > 0 and var missing)
            {
                troubles.Add($"missing {missing} health");
            }

            troubles.AddRange(member.Indicators.Where(name => name is "DEAD" or "BLEEDING" or "POISONED" or "DISEASED").Select(name => name.ToLowerInvariant()));
            if (troubles.Count > 0)
            {
                anyone = true;
                Im($"{member.Name}: {string.Join(", ", troubles)}");
            }
        }

        if (!anyone)
        {
            Im("nobody is hurt.");
        }
    }

    private void RunImGroup(string text, bool playerCommand)
    {
        var (action, rest) = Cut(text);
        var (group, tail) = Cut(rest);
        var scripts = LichScriptsFolder;
        switch (action.ToLowerInvariant())
        {
            case "list":
                var groups = SavedGroups.Load(scripts);
                if (groups.Count == 0)
                {
                    Im("no saved groups. !im group join <group> starts one.");
                    return;
                }

                Im("saved groups, and how many of each are playing:");
                ImList(SavedGroups.Describe(groups, GroupMembers.Select(member => member.Name).Append(CharacterName)));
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
                ReadSavedNames();
                GroupChanged?.Invoke();
                Im($"{name} {(join ? "joined" : "left")} {group}. Members: {(now.Count == 0 ? "none" : string.Join(", ", now))}.");
                return;

            case "send" when group.Length > 0:
                ImSendToGroup(group, tail, playerCommand);
                return;

            // ;lb style: !im group mids look
            case not "" when rest.Length > 0 && SavedGroups.Load(scripts).ContainsKey(action):
                ImSendToGroup(action, rest, playerCommand);
                return;

            default:
                Im("group list, group who <group>, group join <group> [name], group leave <group> [name], or @<group> <command>.");
                return;
        }
    }

    private void ImSendToGroup(string group, string command, bool playerCommand)
    {
        var names = SavedGroups.Load(LichScriptsFolder).GetValueOrDefault(group);
        if (names is null)
        {
            Im($"there is no group \"{group}\". !im group list shows them.");
            return;
        }

        ImSend(GroupMembers.Where(member => names.Contains(member.Name, StringComparer.OrdinalIgnoreCase)).ToList(), command, self: names.Any(IsMe), playerCommand);
    }

    private void ImSend(IReadOnlyList<GroupMember> to, string command, bool self, bool playerCommand)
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
            _group.SendCommand(CharacterName, to.Select(member => member.Id), command, playerCommand);
        }

        var names = to.Select(member => member.Name).Concat(self ? [CharacterName] : []);
        Im($"to {string.Join(", ", names)}: {command}");
        if (self)
        {
            RunFromIm(command, playerCommand);
        }
    }

    private void OnGroupCommand(GroupCommand command)
    {
        // No line breaks: one message is one command.
        var text = command.Text.ReplaceLineEndings(" ").Trim();
        Im($"from {command.From}: {text}");
        RunFromIm(text, command.PlayerCommand);
    }

    private void RunFromIm(string command, bool playerCommand)
    {
        // Each character uses its own aliases, which may hide an !im.
        var lines = ExpandAlias(command);
        if (lines.Any(line => line.StartsWith(ImPrefix, StringComparison.OrdinalIgnoreCase)))
        {
            // Two characters could otherwise pass one back and forth forever.
            Im("a sent command cannot itself be an !im.");
            return;
        }

        _ = RunAllAsync();

        async Task RunAllAsync()
        {
            foreach (var line in lines)
            {
                await RunCommandAsync(line, playerCommand);
            }
        }
    }

    private void ImSendToParty(string command, bool self, bool playerCommand) => AskParty(names =>
    {
        if (names is null)
        {
            Im($"the game did not say who is in your group, so nothing was sent: {command}");
            return;
        }

        ImSend(GroupMembers.Where(member => names.Contains(member.Name, StringComparer.OrdinalIgnoreCase)).ToList(), command, self, playerCommand);
    });

    private bool IsMe(string name) => name.Equals(CharacterName, StringComparison.OrdinalIgnoreCase);

    private static string Names(IEnumerable<GroupMember> members) => string.Join(", ", members.Select(member => member.Name));

    private void Im(string text) => AppendLines(FeedLines, ScriptAccentBrush, $"[IM] {text}");

    private static (string Word, string After) Cut(string text)
    {
        var space = text.IndexOf(' ');
        return space < 0 ? (text, string.Empty) : (text[..space], text[(space + 1)..].Trim());
    }
}
