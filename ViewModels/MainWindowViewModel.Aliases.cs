using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>An alias as the Aliases page lists it.</summary>
public sealed class AliasRowViewModel(Alias alias, string note)
{
    public Alias Alias { get; } = alias;

    public string Trigger => Alias.Trigger;

    public string Commands { get; } = alias.Commands.ReplaceLineEndings("  |  ");

    public string Note { get; } = note;
}

/// <summary>Aliases: one list for every character and one for this character.</summary>
public sealed partial class MainWindowViewModel
{
    private string _aliasScope = AllCharacters;
    private AliasRowViewModel? _selectedAlias;
    private string _aliasTrigger = string.Empty;
    private string _aliasCommands = string.Empty;
    private string _aliasFilter = string.Empty;
    private string _aliasNote = string.Empty;

    public ObservableCollection<string> AliasScopes { get; } = [AllCharacters];

    public ObservableCollection<AliasRowViewModel> AliasRows { get; } = [];

    public IRelayCommand OpenProfileAliasesCommand { get; private set; } = null!;

    public IRelayCommand NewAliasCommand { get; private set; } = null!;

    public IRelayCommand SaveAliasCommand { get; private set; } = null!;

    public IRelayCommand RemoveAliasCommand { get; private set; } = null!;

    public IRelayCommand CopyLichAliasesCommand { get; private set; } = null!;

    public bool IsAliasesSectionVisible => _profileSection == ProfileSection.Aliases;

    public string AliasScope
    {
        get => _aliasScope;
        set
        {
            if (value is not null && SetProperty(ref _aliasScope, value))
            {
                ShowAliases();
                ClearAlias();
            }
        }
    }

    public string AliasFilter
    {
        get => _aliasFilter;
        set
        {
            if (SetProperty(ref _aliasFilter, value ?? string.Empty))
            {
                ShowAliases();
            }
        }
    }

    public AliasRowViewModel? SelectedAlias
    {
        get => _selectedAlias;
        set
        {
            if (!SetProperty(ref _selectedAlias, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasSelectedAlias));
            if (value?.Alias is { } alias)
            {
                AliasTrigger = alias.Trigger;
                AliasCommands = alias.Commands;
                AliasNote = string.Empty;
            }
        }
    }

    public bool HasSelectedAlias => SelectedAlias is not null;

    public string AliasTrigger
    {
        get => _aliasTrigger;
        set => SetProperty(ref _aliasTrigger, value ?? string.Empty);
    }

    public string AliasCommands
    {
        get => _aliasCommands;
        set => SetProperty(ref _aliasCommands, value ?? string.Empty);
    }

    public string AliasNote
    {
        get => _aliasNote;
        private set => SetProperty(ref _aliasNote, value);
    }

    private string? AliasCharacter => AliasScope == AllCharacters ? null : AliasScope;

    private void InitializeAliases()
    {
        OpenProfileAliasesCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Aliases));
        NewAliasCommand = new RelayCommand(ClearAlias);
        SaveAliasCommand = new RelayCommand(SaveAlias);
        RemoveAliasCommand = new RelayCommand(RemoveAlias);
        CopyLichAliasesCommand = new RelayCommand(CopyLichAliases);
        ReloadAliases();
    }

    /// <summary>Offers the list of whoever is playing now, and opens on it.</summary>
    private void ReloadAliases()
    {
        var character = GetHotkeyCharacterScope();
        if (character is not null && !AliasScopes.Contains(character))
        {
            AliasScopes.Add(character);
        }

        if (AliasScope != AllCharacters && AliasScope != character)
        {
            AliasScope = AllCharacters;
        }

        foreach (var other in AliasScopes.Where(scope => scope != AllCharacters && scope != character).ToList())
        {
            AliasScopes.Remove(other);
        }

        ShowAliases();
    }

    private void ClearAlias()
    {
        SelectedAlias = null;
        AliasTrigger = string.Empty;
        AliasCommands = string.Empty;
        AliasNote = string.Empty;
    }

    private List<Alias> ReadAliases(string? character)
    {
        try
        {
            return Aliases.Load(character);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AliasNote = $"Could not read the aliases for {character ?? "all characters"}: {ex.Message}";
            return [];
        }
    }

    private void ShowAliases()
    {
        var own = AliasCharacter is null && GetHotkeyCharacterScope() is { } character ? ReadAliases(character) : [];
        AliasRows.Clear();
        foreach (var alias in ReadAliases(AliasCharacter)
                     .Where(alias => (alias.Trigger + "\n" + alias.Commands).Contains(AliasFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                     .OrderBy(alias => alias.Trigger, StringComparer.OrdinalIgnoreCase))
        {
            AliasRows.Add(new AliasRowViewModel(alias, own.Any(mine => Aliases.Same(mine.Trigger, alias.Trigger)) ? $"{GetHotkeyCharacterScope()} has its own" : string.Empty));
        }

        SelectedAlias = null;
    }

    private void SaveAlias()
    {
        if (Aliases.Clean(AliasTrigger, AliasCommands) is not { } alias)
        {
            AliasNote = string.IsNullOrWhiteSpace(AliasTrigger) ? "Enter what you want to type." : string.IsNullOrWhiteSpace(AliasCommands) ? "Enter what should be sent." : "!im is Ironmantle's own command, so it cannot be an alias.";
            return;
        }

        if (!ChangeAliases(() => Aliases.Save(AliasCharacter, alias, SelectedAlias?.Alias)))
        {
            return;
        }

        SelectedAlias = AliasRows.FirstOrDefault(row => row.Alias == alias);
        AliasNote = $"Saved. Type {alias.Trigger} to use it.";
    }

    private void RemoveAlias()
    {
        if (SelectedAlias?.Alias is { } alias && ChangeAliases(() => Aliases.Remove(AliasCharacter, alias)))
        {
            ClearAlias();
            AliasNote = $"Removed {alias.Trigger}.";
        }
    }

    /// <summary>Copies every character's list at once. An alias that is here already stays as it is.</summary>
    private void CopyLichAliases()
    {
        if (LichAliases.Find() is not { } path)
        {
            AliasNote = "No Lich aliases were found on this computer.";
            return;
        }

        try
        {
            var lists = LichAliases.Read(path);
            var (shared, own, people) = (0, 0, 0);
            foreach (var (name, list) in lists.Where(item => item.Value.Count > 0))
            {
                var added = Aliases.AddNew(name.Length == 0 ? null : name, list);
                shared += name.Length == 0 ? added : 0;
                own += name.Length == 0 ? 0 : added;
                people += name.Length > 0 && added > 0 ? 1 : 0;
            }

            ShowAliases();
            var skipped = lists.Values.Sum(list => list.Count) - shared - own;
            AliasNote = shared + own == 0 ? "Everything in Lich is here already."
                : $"Copied {shared} for all characters and {own} for {people} {(people == 1 ? "character" : "characters")}." + (skipped > 0 ? $" Left out {skipped} that were here already or empty." : string.Empty);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            ShowAliases();
            AliasNote = $"Could not copy the aliases from Lich: {ex.Message}";
        }
    }

    /// <summary>!im alias: the same lists from the command line. They are this character's unless --global is given.</summary>
    private void RunImAlias(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var action = words.FirstOrDefault()?.ToLowerInvariant() ?? "list";
        var rest = text.Length > action.Length ? text[action.Length..].Trim() : string.Empty;
        var character = GetHotkeyCharacterScope();
        if (rest.StartsWith("--global", StringComparison.OrdinalIgnoreCase) && (rest.Length == 8 || rest[8] == ' '))
        {
            rest = rest[8..].Trim();
            character = null;
        }

        var whose = character ?? "all characters";
        var at = rest.IndexOf('=');
        switch (action)
        {
            case "list":
                foreach (var scope in new[] { null, GetHotkeyCharacterScope() }.Distinct())
                {
                    var list = Aliases.Load(scope).OrderBy(alias => alias.Trigger, StringComparer.OrdinalIgnoreCase).ToList();
                    Im($"aliases for {scope ?? "all characters"}: {(list.Count == 0 ? "none" : list.Count)}");
                    foreach (var alias in list)
                    {
                        FeedLines.Add(new FeedLineViewModel(string.Empty, $"  {alias.Trigger} = {alias.Commands.Replace("\n", @"\r")}", ScriptAccentBrush) { Mono = true });
                    }
                }

                return;

            case "add" or "set" when at > 0 && Aliases.Clean(rest[..at], rest[(at + 1)..]) is { } alias:
                var old = Aliases.Load(character).Find(item => Aliases.Same(item.Trigger, alias.Trigger));
                Aliases.Save(character, alias, null);
                Im($"alias {(old is null ? "saved" : "changed")} for {whose}: {alias.Trigger} = {alias.Commands.Replace("\n", @"\r")}");
                break;

            case "remove" or "delete" or "rem" or "del" when rest.Length > 0:
                if (Aliases.Load(character).Find(item => Aliases.Same(item.Trigger, rest)) is not { } gone)
                {
                    var other = character is not null && Aliases.Load(null).Any(item => Aliases.Same(item.Trigger, rest));
                    Im($"{whose} {(character is null ? "have" : "has")} no alias \"{rest}\".{(other ? $" There is one for all characters: !im alias remove --global {rest}" : string.Empty)}");
                    return;
                }

                Aliases.Remove(character, gone);
                Im($"alias removed for {whose}: {gone.Trigger}");
                break;

            default:
                Im("alias add <name>=<command>, alias remove <name>, or alias list. Add --global after add or remove for all characters.");
                return;
        }

        ShowAliases();
    }

    private bool ChangeAliases(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AliasNote = $"Could not save: {ex.Message}";
            return false;
        }

        ShowAliases();
        return true;
    }

    /// <summary>The commands to run for one the player gave.</summary>
    private List<string> ExpandAlias(string command)
    {
        try
        {
            return Aliases.Expand(GetHotkeyCharacterScope(), command);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppendLines(StatusLines, WarningBrush, $"Could not read your aliases: {ex.Message}");
            return [command];
        }
    }
}
