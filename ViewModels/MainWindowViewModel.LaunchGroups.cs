using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Models;

namespace Ironmantle.ViewModels;

/// <summary>Starts every Quick play character of a group: one here, the rest in windows of their own.</summary>
public partial class MainWindowViewModel
{
    private const string QuickOption = "--quick=";

    /// <summary>Tests put something else here.</summary>
    internal Action<QuickLogin> OpenWindowFor { get; set; } = null!;

    /// <summary>Between two logins, so they do not all reach the login server at once.</summary>
    internal TimeSpan LaunchGap { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The character another window opened this one for.</summary>
    public string? RequestedQuickCharacter { get; private set; }

    public IReadOnlyList<LaunchGroup> LaunchGroups { get; private set; } = [];

    public IAsyncRelayCommand<LaunchGroup?> PlayGroupCommand { get; private set; } = null!;

    private void InitializeLaunchGroups()
    {
        OpenWindowFor = StartWindowFor;
        PlayGroupCommand = new AsyncRelayCommand<LaunchGroup?>(PlayGroupAsync);
    }

    private void ShowLaunchGroups()
    {
        LaunchGroups = QuickLogins
            .SelectMany(quick => quick.Groups.Select(name => (Name: name, Quick: quick)))
            .GroupBy(pair => pair.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new LaunchGroup(group.Key, group.Select(pair => pair.Quick).ToList()))
            .ToList();
        OnPropertyChanged(nameof(LaunchGroups));
    }

    /// <summary>Saves the group names typed on the cards.</summary>
    public void SaveQuickLoginGroups()
    {
        var edited = QuickLogins.Where(quick => quick.GroupsEdited).ToList();
        if (edited.Count == 0)
        {
            return;
        }

        ChangeLoginSettings(settings =>
        {
            foreach (var quick in edited)
            {
                foreach (var match in settings.Quick.Where(quick.IsSameAs))
                {
                    match.Groups = quick.Groups;
                }
            }
        });
    }

    private async Task PlayGroupAsync(LaunchGroup? group)
    {
        if (group is null || IsLoginBusy)
        {
            return;
        }

        var playing = GroupMembers.Select(member => member.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var connected = _client?.IsConnected == true;
        if (connected)
        {
            playing.Add(CharacterName);
        }

        // The game allows one character per account at a time; a second one would throw the first out.
        var accounts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var quick in QuickLogins.Where(quick => playing.Contains(quick.CharacterName)))
        {
            accounts.TryAdd(quick.AccountName, quick.CharacterName);
        }

        var start = new List<QuickLogin>();
        var skipped = new List<string>();
        foreach (var quick in group.Members)
        {
            if (playing.Contains(quick.CharacterName))
            {
                skipped.Add($"{quick.CharacterName} is already playing.");
            }
            else if (!accounts.TryAdd(quick.AccountName, quick.CharacterName))
            {
                skipped.Add($"{quick.CharacterName} was not started: {accounts[quick.AccountName]} is on the same account.");
            }
            else
            {
                start.Add(quick);
            }
        }

        if (start.Count == 0)
        {
            StatusLine = string.Join(" ", skipped);
            return;
        }

        // A window that is already playing keeps its character.
        var here = connected ? Task.CompletedTask : PlayQuickLoginAsync(start[0]);
        try
        {
            var first = connected;
            foreach (var quick in connected ? start : start.Skip(1))
            {
                if (!first)
                {
                    await Task.Delay(LaunchGap, _lifetime.Token);
                }

                first = false;
                try
                {
                    OpenWindowFor(quick);
                }
                catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
                {
                    skipped.Add($"Could not open a window for {quick.CharacterName}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // This window was closed, so the rest are not wanted either.
            return;
        }

        await here;
        if (skipped.Count > 0)
        {
            // After what this window's own login said, which may be why it failed.
            StatusLine = string.Join(" ", connected ? skipped : skipped.Prepend(StatusLine));
            foreach (var line in skipped)
            {
                AppendLines(FeedLines, WarningBrush, $"* {line}");
            }
        }
        else if (connected)
        {
            StatusLine = $"Opened {start.Count} more {(start.Count == 1 ? "window" : "windows")}.";
        }
    }

    /// <summary>The new window looks the character up in the saved list, so neither account nor password is on its command line.</summary>
    private void StartWindowFor(QuickLogin quick)
    {
        var program = Environment.ProcessPath ?? throw new InvalidOperationException("Ironmantle does not know where it is installed.");
        var start = new ProcessStartInfo(program) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        }

        start.ArgumentList.Add($"{QuickOption}{quick.GameCode}:{quick.CharacterName}");
        foreach (var (option, value) in new[] { ("--lich-path=", _startupOptions.LichPath), ("--ruby-path=", _startupOptions.RubyPath), ("--temp-data-dir=", _startupOptions.TempDataDir) })
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                start.ArgumentList.Add(option + value);
            }
        }

        using var window = Process.Start(start);
    }

    /// <summary>Plays the character another window opened this one for.</summary>
    private void PlayRequestedQuickLogin(IReadOnlyList<string> args)
    {
        if (args.FirstOrDefault(arg => arg.StartsWith(QuickOption, StringComparison.OrdinalIgnoreCase)) is not { } wanted)
        {
            return;
        }

        var parts = wanted[QuickOption.Length..].Split(':', 2);
        var quick = parts.Length == 2
            ? QuickLogins.FirstOrDefault(quick => quick.GameCode.Equals(parts[0], StringComparison.OrdinalIgnoreCase) && quick.CharacterName.Equals(parts[1], StringComparison.OrdinalIgnoreCase))
            : null;
        if (quick is null)
        {
            StatusLine = $"{parts[^1]} is not in Quick play.";
            return;
        }

        RequestedQuickCharacter = quick.CharacterName;

        _ = PlayQuickLoginAsync(quick);
    }
}
